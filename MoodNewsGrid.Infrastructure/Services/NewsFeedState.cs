using MoodNewsGrid.Core.Interfaces;

namespace MoodNewsGrid.Infrastructure.Services;

/// <summary>Latest completed refresh in the running process, never fetched from GET.</summary>
public sealed class NewsFeedState
{
    private NewsRefreshReport? latest;
    public NewsRefreshReport? Latest => Volatile.Read(ref latest);
    public void Record(NewsRefreshReport report) => Volatile.Write(ref latest, report);
}
