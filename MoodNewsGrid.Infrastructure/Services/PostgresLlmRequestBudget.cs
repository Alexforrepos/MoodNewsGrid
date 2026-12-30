using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Infrastructure.Data;
using Npgsql;

namespace MoodNewsGrid.Infrastructure.Services;

/// <summary>Atomically committed UTC-day attempt quota. Provider calls are never issued if quota cannot be reserved.</summary>
public sealed class PostgresLlmRequestBudget(
    IDbContextFactory<AppDbContext> factory,
    TimeProvider clock,
    ILogger<PostgresLlmRequestBudget> logger) : ILlmRequestBudget
{
    public async Task<LlmQuotaSnapshot> GetStatusAsync(int limit, CancellationToken ct = default)
    {
        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        await using var db = await factory.CreateDbContextAsync(ct);
        var count = await db.LlmDailyUsage.AsNoTracking()
            .Where(x => x.UtcDay == day).Select(x => (int?)x.Attempts).SingleOrDefaultAsync(ct) ?? 0;
        return new LlmQuotaSnapshot(day, count, Math.Clamp(limit, 0, 1000));
    }

    public async Task<bool> TryConsumeAsync(int limit, CancellationToken ct = default)
    {
        if (limit is < 1 or > 1000) return false;
        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            // This separate context commits the attempt even when the rewrite transaction fails.
            // The unique day key and conditional UPDATE let PostgreSQL serialize competing workers.
            // Count attempts before sending a provider request; failed or timed-out attempts also count.
            var affected = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "LlmDailyUsage" ("UtcDay", "Attempts")
                VALUES ({day}, 1)
                ON CONFLICT ("UtcDay") DO UPDATE
                    SET "Attempts" = "LlmDailyUsage"."Attempts" + 1
                    WHERE "LlmDailyUsage"."Attempts" < {limit}
                """, ct);
            return affected == 1;
        }
        catch (NpgsqlException ex)
        {
            logger.LogWarning("Could not reserve provider attempt: {ErrorType}", ex.GetType().Name);
            throw new LlmUnavailableException("Не удалось проверить дневной лимит. Генерация временно остановлена.");
        }
    }
}
