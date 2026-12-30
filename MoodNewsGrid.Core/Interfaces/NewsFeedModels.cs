using MoodNewsGrid.Core.Models;

namespace MoodNewsGrid.Core.Interfaces;

public enum FeedOutcome { Success, Unavailable }

public sealed record FeedStatus(string Source, FeedOutcome Outcome, int Items)
{
    public bool Available => Outcome == FeedOutcome.Success;
}

public sealed record NewsFetchBatch(IReadOnlyList<NewsItem> Items, IReadOnlyList<FeedStatus> Sources);

public sealed record NewsRefreshReport(
    int Added, int FetchedUnique, IReadOnlyList<FeedStatus> Sources, DateTimeOffset CompletedAt)
{
    public int SuccessfulSources => Sources.Count(s => s.Available);
    public int FailedSources => Sources.Count(s => !s.Available);
}

public enum NewsSort { Newest, Oldest }
