using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Infrastructure.Data;
using MoodNewsGrid.Infrastructure.Services;

namespace MoodNewsGrid.Tests;

public sealed class FeedStatusTests
{
    [Fact]
    public async Task RefresherBoundsParallelismAndPreservesPartialSuccess()
    {
        var feeds = Enumerable.Range(0, 6).Select(i => new RssFeedSource {
            Name = "Source " + i, Url = $"https://example.invalid/{i}"
        }).ToArray();
        using var handler = new ConcurrentHandler();
        using var http = new HttpClient(handler);
        var fetcher = new RssNewsFetcher(http, feeds, NullLogger<RssNewsFetcher>.Instance);
        var result = await fetcher.FetchLatestAsync();
        Assert.Equal(6, result.Sources.Count);
        Assert.Equal(5, result.Sources.Count(s => s.Available));
        Assert.Single(result.Sources, s => !s.Available);
        Assert.Equal(5, result.Items.Count);
        Assert.InRange(handler.Peak, 2, 3);
    }

    [Fact]
    public async Task AllUnavailableMaintainsExistingNewsAndUpdatesStatus()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.NewsItems.Add(new NewsItem { Title = "Saved", OriginalText = "Saved source", SourceUrl = "https://example.invalid/a",
            SourceName = "Old source", PublishedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var state = new NewsFeedState();
        var service = new NewsService(db, new UnavailableFetcher(), new DemoMoodRewriter(), new RegexFactChecker(),
            new NewsOperationGate(), state);
        var report = await service.RefreshNewsAsync();
        Assert.Equal(0, report.Added);
        Assert.Equal(0, report.SuccessfulSources);
        Assert.Equal(1, report.FailedSources);
        Assert.Equal(report, state.Latest);
        Assert.Single(await db.NewsItems.ToListAsync());
    }

    [Fact]
    public async Task OldestAndNewestSortDiffer()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var fetcher = new DemoNewsFetcher();
        var service = new NewsService(db, fetcher, new DemoMoodRewriter(), new RegexFactChecker(), new NewsOperationGate(), new NewsFeedState());
        await service.RefreshNewsAsync();
        var ascending = await service.GetPageAsync(1, null, null, NewsSort.Oldest);
        var descending = await service.GetPageAsync(1, null, null, NewsSort.Newest);
        Assert.Equal(ascending.Items.First().Id, descending.Items.Last().Id);
        Assert.True(ascending.Items.First().PublishedAt < ascending.Items.Last().PublishedAt);
    }

    private sealed class UnavailableFetcher : INewsFetcher
    {
        public Task<NewsFetchBatch> FetchLatestAsync(CancellationToken ct = default) =>
            Task.FromResult(new NewsFetchBatch(Array.Empty<NewsItem>(), new[] { new FeedStatus("Broken", FeedOutcome.Unavailable, 0) }));
    }

    private sealed class ConcurrentHandler : HttpMessageHandler
    {
        private int active, peak;
        public int Peak => Volatile.Read(ref peak);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref active);
            while (true)
            {
                var old = Volatile.Read(ref peak);
                if (n <= old || Interlocked.CompareExchange(ref peak, n, old) == old) break;
            }
            try
            {
                await Task.Delay(50, ct);
                var id = request.RequestUri!.AbsolutePath.Trim('/');
                if (id == "2") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                var rss = $"<rss version=\"2.0\"><channel><title>Fixture</title><link>https://example.invalid</link><description>Fixture</description><item><title>News {id}</title><link>https://example.invalid/article/{id}</link><description>Example</description></item></channel></rss>";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(rss, Encoding.UTF8, "application/rss+xml") };
            }
            finally { Interlocked.Decrement(ref active); }
        }
    }
}
