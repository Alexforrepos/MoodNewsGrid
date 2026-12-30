using Microsoft.EntityFrameworkCore;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Infrastructure.Data;
using MoodNewsGrid.Infrastructure.Services;

namespace MoodNewsGrid.Tests;

public sealed class NewsServiceTests
{
    [Fact]
    public async Task RefreshDeduplicatesAndRejectsUnsafeSourceUrls()
    {
        var dbOptions = Options();
        await using var db = new AppDbContext(dbOptions);
        var fetch = new FakeFetcher(new[] { Item("https://example.invalid/a#x"), Item("https://example.invalid/a#y"), Item("javascript:alert(1)") });
        var service = Service(db, fetch, new CountingRewriter(), new NewsOperationGate());
        Assert.Equal(1, (await service.RefreshNewsAsync()).Added);
        Assert.Equal(0, (await service.RefreshNewsAsync()).Added);
        Assert.Single(await db.NewsItems.ToListAsync());
    }

    [Fact]
    public async Task PagesAndFiltersAreBoundedAndDoNotGenerate()
    {
        await using var db = new AppDbContext(Options());
        var items = Enumerable.Range(0, 15).Select(i => Item($"https://example.invalid/{i}", i < 5 ? "A" : "B")).ToArray();
        var provider = new CountingRewriter();
        var service = Service(db, new FakeFetcher(items), provider, new NewsOperationGate());
        await service.RefreshNewsAsync();
        var p1 = await service.GetPageAsync(1, null, null);
        var p2 = await service.GetPageAsync(999, null, null);
        Assert.Equal(15, p1.TotalCount);
        Assert.Equal(12, p1.Items.Count);
        Assert.Equal(2, p2.Page);
        Assert.Equal(3, p2.Items.Count);
        Assert.Equal(5, (await service.GetPageAsync(1, null, "A")).TotalCount);
        Assert.Equal(0, (await service.GetPageAsync(1, "zzzz", null)).TotalCount);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task ConcurrentMissesShareOneProviderCallAndCache()
    {
        var options = Options();
        var fetch = new FakeFetcher(new[] { Item("https://example.invalid/a") });
        var gate = new NewsOperationGate();
        var provider = new CountingRewriter();
        Guid id;
        await using (var seed = new AppDbContext(options))
        {
            var service = Service(seed, fetch, provider, gate);
            await service.RefreshNewsAsync();
            id = await seed.NewsItems.Select(n => n.Id).SingleAsync();
            await service.GetOrCreateRewriteAsync(id, Mood.Neutral);
            Assert.Empty(await seed.NewsRewrites.ToListAsync());
        }
        await using var db1 = new AppDbContext(options);
        await using var db2 = new AppDbContext(options);
        var first = Service(db1, fetch, provider, gate);
        var second = Service(db2, fetch, provider, gate);
        var pair = await Task.WhenAll(first.GetOrCreateRewriteAsync(id, Mood.Joyful), second.GetOrCreateRewriteAsync(id, Mood.Joyful));
        Assert.Equal(pair[0].Id, pair[1].Id);
        Assert.Equal(1, provider.Calls);
        await second.GetOrCreateRewriteAsync(id, Mood.Joyful);
        Assert.Equal(1, provider.Calls);
        Assert.Single(await db2.NewsRewrites.ToListAsync());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => second.GetOrCreateRewriteAsync(id, (Mood)999));
    }

    private static DbContextOptions<AppDbContext> Options() =>
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private static NewsItem Item(string url, string source = "Test") =>
        new() { Title = "Пример 12", OriginalText = "Условный текст.", SourceUrl = url, SourceName = source, PublishedAt = DateTimeOffset.UtcNow };
    private static NewsService Service(AppDbContext db, INewsFetcher f, IMoodRewriter r, NewsOperationGate gate) =>
        new(db, f, r, new RegexFactChecker(), gate, new NewsFeedState());

    private sealed class FakeFetcher(IReadOnlyList<NewsItem> items) : INewsFetcher
    {
        public Task<NewsFetchBatch> FetchLatestAsync(CancellationToken ct = default) => Task.FromResult(new NewsFetchBatch(items, new[] { new FeedStatus("Test", FeedOutcome.Success, items.Count) }));
    }

    internal sealed class CountingRewriter : IMoodRewriter
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public async Task<string> RewriteAsync(string title, string? originalText, Mood mood, CancellationToken ct = default)
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(25, ct);
            return title + ". " + originalText;
        }
    }
}
