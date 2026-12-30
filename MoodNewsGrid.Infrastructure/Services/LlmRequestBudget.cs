namespace MoodNewsGrid.Infrastructure.Services;

/// <summary>Per-process UTC day quota for actual provider attempts; claims no cross-process persistence.</summary>
public sealed class LlmRequestBudget
{
    private readonly object sync = new();
    private DateOnly day = DateOnly.FromDateTime(DateTime.UtcNow);
    private int requests;
    public bool TryConsume(int limit)
    {
        if (limit < 1 || limit > 1000) return false;
        lock (sync)
        {
            var utc = DateOnly.FromDateTime(DateTime.UtcNow);
            if (utc != day) { day = utc; requests = 0; }
            if (requests >= limit) return false;
            requests++;
            return true;
        }
    }
}
