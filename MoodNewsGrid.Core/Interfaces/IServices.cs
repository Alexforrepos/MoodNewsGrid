using MoodNewsGrid.Core.Models;

namespace MoodNewsGrid.Core.Interfaces;

public interface INewsFetcher
{
    Task<NewsFetchBatch> FetchLatestAsync(CancellationToken ct = default);
}

public interface IMoodRewriter
{
    Task<string> RewriteAsync(string title, string? originalText, Mood mood, CancellationToken ct = default);
}

public interface IFactChecker
{
    FactCheckResult Check(string originalText, string rewrittenText);
}

// This is a textual heuristic, not a verifier of external facts.
public record FactCheckResult(bool Passed, IReadOnlyList<string> MissingFacts);

public record NewsPage(IReadOnlyList<NewsItem> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
}

public interface INewsService
{
    Task<NewsRefreshReport> RefreshNewsAsync(CancellationToken ct = default);
    Task<NewsPage> GetPageAsync(int page, string? search, string? source, NewsSort sort = NewsSort.Newest, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetSourcesAsync(CancellationToken ct = default);
    Task<NewsItem?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<NewsRewrite> GetOrCreateRewriteAsync(Guid newsItemId, Mood mood, CancellationToken ct = default);
}
