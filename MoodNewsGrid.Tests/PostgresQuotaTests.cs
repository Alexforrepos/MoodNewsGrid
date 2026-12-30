using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Infrastructure.Data;
using MoodNewsGrid.Infrastructure.Services;
using Npgsql;

namespace MoodNewsGrid.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MOODNEWS_TEST_POSTGRES")))
            Skip = "Run scripts/postgres-tests.py for an isolated PostgreSQL.";
    }
}

public sealed class PostgresQuotaTests
{
    [PostgresFact]
    public async Task AtomicQuotaPersistsAcrossContextsAndResetsOnUtcDay()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("MOODNEWS_TEST_POSTGRES")!);
        // Prevent accidentally migrating an ordinary application DB.
        Assert.StartsWith("moodnews_test_", connection.Database);
        Assert.Equal("127.0.0.1", connection.Host);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
        var day = new DateTimeOffset(2040, 1, 1, 23, 59, 0, TimeSpan.Zero);
        await using (var setup = new AppDbContext(options))
            await setup.Database.MigrateAsync();

        async Task<bool> Reserve(DateTimeOffset now, int limit)
        {
            await using var db = new AppDbContext(options);
            var quota = new PostgresLlmRequestBudget(new TestFactory(options), new FixedClock(now), NullLogger<PostgresLlmRequestBudget>.Instance);
            return await quota.TryConsumeAsync(limit);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Reserve(day, 5)));
        Assert.Equal(5, results.Count(x => x));
        Assert.False(await Reserve(day, 5)); // fresh context and budget object still observe persisted count
        var status = await new PostgresLlmRequestBudget(new TestFactory(options), new FixedClock(day), NullLogger<PostgresLlmRequestBudget>.Instance).GetStatusAsync(5);
        Assert.Equal(5, status.Used);
        Assert.Equal(0, status.Remaining);
        await using (var verify = new AppDbContext(options))
        {
            var counter = await verify.LlmDailyUsage.AsNoTracking().SingleAsync(x => x.UtcDay == DateOnly.FromDateTime(day.UtcDateTime));
            Assert.Equal(5, counter.Attempts);
        }
        var tomorrow = day.AddMinutes(2);
        Assert.True(await Reserve(tomorrow, 5));
        Assert.False(await Reserve(tomorrow, 0));
    }

    [PostgresFact]
    public async Task UpgradePreservesExistingArticlesAndRewrites()
    {
        var opts = TestOptions();
        await using var db = new AppDbContext(opts);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20260810144443_InitialCreate");
        var item = new NewsItem { Title = "Migration example", OriginalText = "Original 12", SourceUrl = "https://example.invalid/" + Guid.NewGuid(), SourceName = "Test", PublishedAt = DateTimeOffset.UtcNow };
        db.NewsItems.Add(item);
        var rewrite = new NewsRewrite { NewsItemId = item.Id, Mood = Mood.Joyful, RewrittenText = "Original 12", FactsCheckPassed = true };
        db.NewsRewrites.Add(rewrite);
        await db.SaveChangesAsync();
        await db.Database.MigrateAsync();
        await using var verify = new AppDbContext(opts);
        Assert.Equal("Original 12", (await verify.NewsItems.AsNoTracking().SingleAsync(n => n.Id == item.Id)).OriginalText);
        Assert.Equal("Original 12", (await verify.NewsRewrites.AsNoTracking().SingleAsync(r => r.Id == rewrite.Id)).RewrittenText);
        Assert.Empty(await verify.LlmDailyUsage.ToListAsync());
    }

    [PostgresFact]
    public async Task SeparateGateInstancesStillShareOneDatabaseRewrite()
    {
        var opts = TestOptions();
        Guid id;
        await using (var setup = new AppDbContext(opts))
        {
            await setup.Database.MigrateAsync();
            var item = new NewsItem { Title = "Synthetic 12", OriginalText = "Test", SourceUrl = "https://example.invalid/" + Guid.NewGuid(), SourceName = "Test", PublishedAt = DateTimeOffset.UtcNow };
            setup.NewsItems.Add(item);
            await setup.SaveChangesAsync();
            id = item.Id;
        }
        var provider = new NewsServiceTests.CountingRewriter();
        async Task<Guid> Generate()
        {
            await using var db = new AppDbContext(opts);
            var service = new NewsService(db, new DemoNewsFetcher(), provider, new RegexFactChecker(), new NewsOperationGate(), new NewsFeedState());
            return (await service.GetOrCreateRewriteAsync(id, Mood.Joyful)).Id;
        }
        var result = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Generate()));
        Assert.Single(result.Distinct());
        Assert.Equal(1, provider.Calls);
    }

    [PostgresFact]
    public async Task QuotaAttemptSurvivesSeparateRewriteTransactionRollback()
    {
        var opts = TestOptions();
        var day = new DateTimeOffset(2041, 1, 1, 12, 0, 0, TimeSpan.Zero);
        await using var rewriteDb = new AppDbContext(opts);
        await rewriteDb.Database.MigrateAsync();
        await using (var transaction = await rewriteDb.Database.BeginTransactionAsync())
        {
            var quota = new PostgresLlmRequestBudget(new TestFactory(opts), new FixedClock(day), NullLogger<PostgresLlmRequestBudget>.Instance);
            Assert.True(await quota.TryConsumeAsync(1));
            await transaction.RollbackAsync();
        }
        var after = new PostgresLlmRequestBudget(new TestFactory(opts), new FixedClock(day), NullLogger<PostgresLlmRequestBudget>.Instance);
        Assert.False(await after.TryConsumeAsync(1));
    }

    [PostgresFact]
    public async Task ConcurrentRefreshAcrossIndependentGatesDoesNotDuplicateArticles()
    {
        var opts = TestOptions();
        await using (var setup = new AppDbContext(opts)) await setup.Database.MigrateAsync();
        async Task<NewsRefreshReport> Refresh()
        {
            await using var db = new AppDbContext(opts);
            var service = new NewsService(db, new DemoNewsFetcher(), new DemoMoodRewriter(),
                new RegexFactChecker(), new NewsOperationGate(), new NewsFeedState());
            return await service.RefreshNewsAsync();
        }
        var reports = await Task.WhenAll(Refresh(), Refresh());
        Assert.Equal(8, reports.Sum(r => r.Added));
        await using var verify = new AppDbContext(opts);
        Assert.Equal(8, await verify.NewsItems.CountAsync(n => n.SourceUrl.StartsWith("https://example.invalid/demo/")));
    }

    private static DbContextOptions<AppDbContext> TestOptions()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("MOODNEWS_TEST_POSTGRES")!);
        Assert.StartsWith("moodnews_test_", connection.Database);
        Assert.Equal("127.0.0.1", connection.Host);
        return new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
    }

    private sealed class TestFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
