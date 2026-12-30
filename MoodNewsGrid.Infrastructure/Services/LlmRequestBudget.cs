using MoodNewsGrid.Core.Interfaces;

namespace MoodNewsGrid.Infrastructure.Services;

public sealed record LlmQuotaSnapshot(DateOnly UtcDay, int Used, int Limit)
{
    public int Remaining => Math.Max(0, Limit - Used);
}

public interface ILlmRequestBudget
{
    Task<bool> TryConsumeAsync(int limit, CancellationToken ct = default);
    Task<LlmQuotaSnapshot> GetStatusAsync(int limit, CancellationToken ct = default);
}

/// <summary>In-memory budget for isolated tests. Live uses PostgreSQL instead.</summary>
public sealed class LlmRequestBudget : ILlmRequestBudget
{
    private readonly object sync = new();
    private readonly TimeProvider clock;
    private DateOnly day;
    private int requests;

    public LlmRequestBudget(TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        day = DateOnly.FromDateTime(this.clock.GetUtcNow().UtcDateTime);
    }

    public Task<bool> TryConsumeAsync(int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(TryConsume(limit));
    }

    public Task<LlmQuotaSnapshot> GetStatusAsync(int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (sync)
        {
            var utc = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            return Task.FromResult(new LlmQuotaSnapshot(utc, day == utc ? requests : 0, Math.Clamp(limit, 0, 1000)));
        }
    }

    public bool TryConsume(int limit)
    {
        if (limit < 1 || limit > 1000) return false;
        lock (sync)
        {
            var utc = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            if (utc != day) { day = utc; requests = 0; }
            if (requests >= limit) return false;
            requests++;
            return true;
        }
    }
}
