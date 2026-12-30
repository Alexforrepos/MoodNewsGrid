using Microsoft.EntityFrameworkCore;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Infrastructure.Data;
using Npgsql;

namespace MoodNewsGrid.Infrastructure.Services;

public sealed class NewsService(
    AppDbContext db,
    INewsFetcher fetcher,
    IMoodRewriter rewriter,
    IFactChecker factChecker,
    NewsOperationGate gate, NewsFeedState state) : INewsService
{
    private const int PageSize = 12;

    public async Task<NewsRefreshReport> RefreshNewsAsync(CancellationToken ct = default)
    {
        await gate.Refresh.WaitAsync(ct);
        try
        {
            var batch = await fetcher.FetchLatestAsync(ct);
            var fetched = batch.Items;
            NewsRefreshReport Report(int added, int fetchedUnique)
            {
                var report = new NewsRefreshReport(added, fetchedUnique, batch.Sources.ToArray(), DateTimeOffset.UtcNow);
                state.Record(report);
                return report;
            }
            var candidates = new Dictionary<string, NewsItem>(StringComparer.Ordinal);
            foreach (var item in fetched)
            {
                if (!NewsSourcePolicy.TryGetHttpUrl(item.SourceUrl, out var url) ||
                    string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.SourceName))
                    continue;
                item.SourceUrl = url;
                item.Title = Limit(item.Title.Trim(), 1000);
                item.SourceName = Limit(item.SourceName.Trim(), 200);
                item.OriginalText = Limit(item.OriginalText.Trim(), 6000);
                item.PublishedAt = item.PublishedAt.ToUniversalTime();
                item.FetchedAt = item.FetchedAt.ToUniversalTime();
                candidates.TryAdd(url, item);
            }
            if (candidates.Count == 0) return Report(0, 0);
            // Lock only during DB merge, not while contacting RSS sources.
            await using var transaction = db.Database.IsNpgsql()
                ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct)
                : null;
            if (transaction is not null)
            {
                var refreshLock = BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes("moodnews:refresh")));
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({refreshLock})", ct);
            }
            var urls = candidates.Keys.ToArray();
            var existing = (await db.NewsItems.AsNoTracking()
                .Where(n => urls.Contains(n.SourceUrl)).Select(n => n.SourceUrl).ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);
            var added = candidates.Values.Where(n => !existing.Contains(n.SourceUrl)).ToList();
            if (added.Count == 0) return Report(0, candidates.Count);
            db.NewsItems.AddRange(added);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return Report(added.Count, candidates.Count);
        }
        finally { gate.Refresh.Release(); }
    }

    public async Task<NewsPage> GetPageAsync(int page, string? search, string? source, NewsSort sort = NewsSort.Newest, CancellationToken ct = default)
    {
        var query = db.NewsItems.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = Limit(search.Trim(), 100).ToLowerInvariant();
            query = query.Where(n => n.Title.ToLower().Contains(term) ||
                n.OriginalText.ToLower().Contains(term));
        }
        if (!string.IsNullOrWhiteSpace(source))
            query = query.Where(n => n.SourceName == source);
        var total = await query.CountAsync(ct);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)PageSize)));
        var including = query.Include(n => n.Rewrites);
        var ordered = sort == NewsSort.Oldest ? including.OrderBy(n => n.PublishedAt) : including.OrderByDescending(n => n.PublishedAt);
        var items = await ordered.ThenBy(n => n.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        foreach (var item in items) Recheck(item);
        return new NewsPage(items, page, PageSize, total);
    }

    public async Task<IReadOnlyList<string>> GetSourcesAsync(CancellationToken ct = default)
        => await db.NewsItems.AsNoTracking().Select(n => n.SourceName).Distinct().OrderBy(n => n).ToListAsync(ct);

    public async Task<NewsItem?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var item = await db.NewsItems.AsNoTracking().Include(n => n.Rewrites).FirstOrDefaultAsync(n => n.Id == id, ct);
        if (item is not null) Recheck(item);
        return item;
    }

    private void Recheck(NewsItem item)
    {
        foreach (var rewrite in item.Rewrites.Where(r => r.Mood != Mood.Neutral))
        {
            var check = factChecker.Check(item.Title + "\n" + item.OriginalText, rewrite.RewrittenText);
            rewrite.FactsCheckPassed = check.Passed;
            rewrite.FactsCheckIssues = check.MissingFacts.Count > 0 ? string.Join("; ", check.MissingFacts) : null;
        }
    }

    public async Task<NewsRewrite> GetOrCreateRewriteAsync(Guid newsItemId, Mood mood, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(mood)) throw new ArgumentOutOfRangeException(nameof(mood));
        var mutex = gate.For(newsItemId, (int)mood);
        await mutex.WaitAsync(ct);
        try
        {
            var existing = await db.NewsRewrites.AsNoTracking()
                .FirstOrDefaultAsync(r => r.NewsItemId == newsItemId && r.Mood == mood, ct);
            if (existing is not null && mood != Mood.Neutral) return existing;

            // Database-scoped advisory lock protects the same cache key across web instances.
            // ReadCommitted is intentional: after waiting, see the previous worker's committed rewrite.
            await using var transaction = mood != Mood.Neutral && db.Database.IsNpgsql()
                ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct)
                : null;
            if (transaction is not null)
            {
                var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{newsItemId:N}:{(int)mood}"));
                var lockKey = BinaryPrimitives.ReadInt64LittleEndian(hash);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey})", ct);
                existing = await db.NewsRewrites.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.NewsItemId == newsItemId && r.Mood == mood, ct);
                if (existing is not null) return existing;
            }

            var item = await db.NewsItems.AsNoTracking().FirstOrDefaultAsync(n => n.Id == newsItemId, ct)
                ?? throw new KeyNotFoundException("Новость не найдена.");
            // A neutral view is simply the source excerpt; never generate or persist a rewrite.
            if (mood == Mood.Neutral)
                return new NewsRewrite { NewsItemId = item.Id, Mood = mood, RewrittenText = item.OriginalText, FactsCheckPassed = true };

            var rewrittenText = await rewriter.RewriteAsync(item.Title, item.OriginalText, mood, ct);
            if (string.IsNullOrWhiteSpace(rewrittenText)) throw new LlmUnavailableException("Провайдер вернул пустой текст.");
            var original = item.Title + "\n" + item.OriginalText;
            var check = factChecker.Check(original, rewrittenText);
            var rewrite = new NewsRewrite
            {
                NewsItemId = item.Id, Mood = mood, RewrittenText = rewrittenText,
                FactsCheckPassed = check.Passed,
                FactsCheckIssues = check.MissingFacts.Count > 0 ? string.Join("; ", check.MissingFacts) : null,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.NewsRewrites.Add(rewrite);
            try
            {
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Defensive fallback for older instances that do not take the advisory lock.
                if (transaction is not null) await transaction.RollbackAsync(ct);
                db.Entry(rewrite).State = EntityState.Detached;
                return await db.NewsRewrites.AsNoTracking()
                    .SingleAsync(r => r.NewsItemId == item.Id && r.Mood == mood, ct);
            }
            return rewrite;
        }
        finally { mutex.Release(); }
    }

    private static string Limit(string value, int limit) => value.Length <= limit ? value : value[..limit];
}
