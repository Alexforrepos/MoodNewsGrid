using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Infrastructure.Services;

namespace MoodNewsGrid.Tests;

public sealed class ProviderTests
{
    [Fact]
    public async Task DisabledOrUnconfiguredLlmNeverSendsRequest()
    {
        var handler = new Handler(_ => throw new InvalidOperationException("Unexpected request"));
        using var http = new HttpClient(handler);
        var options = new LlmOptions { Enabled = false, ApiKey = "fake-test", Model = "fake/model" };
        var service = new LlmMoodRewriter(http, options, new LlmRequestBudget());
        await Assert.ThrowsAsync<LlmUnavailableException>(() => service.RewriteAsync("Test", "Text", Mood.Ironic));
        options.Enabled = true;
        options.ApiKey = "";
        await Assert.ThrowsAsync<LlmUnavailableException>(() => service.RewriteAsync("Test", "Text", Mood.Ironic));
        options.ApiKey = "fake-test";
        options.BaseUrl = "https://example.invalid/api/v1";
        await Assert.ThrowsAsync<LlmUnavailableException>(() => service.RewriteAsync("Test", "Text", Mood.Ironic));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task RequestQuotaStopsSecondProviderCall()
    {
        var handler = new Handler(_ => Json(HttpStatusCode.OK, """{"choices":[{"message":{"content":"Example"},"finish_reason":"stop"}]}"""));
        using var http = new HttpClient(handler);
        var options = new LlmOptions { Enabled = true, ApiKey = "fake-test", Model = "fake/model", DailyRequestLimit = 1 };
        var service = new LlmMoodRewriter(http, options, new LlmRequestBudget());
        Assert.Equal("Example", await service.RewriteAsync("Test", "Text", Mood.Ironic));
        await Assert.ThrowsAsync<LlmUnavailableException>(() => service.RewriteAsync("Test", "Text", Mood.Ironic));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ProviderRateLimitDoesNotExposeResponseBody()
    {
        var handler = new Handler(_ => {
            var reply = Json(HttpStatusCode.TooManyRequests, """{"error":"private-provider-payload"}""");
            reply.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(5));
            return reply;
        });
        using var http = new HttpClient(handler);
        var service = new LlmMoodRewriter(http, LiveOptions(), new LlmRequestBudget());
        var ex = await Assert.ThrowsAsync<LlmRateLimitException>(() => service.RewriteAsync("Test", "Text", Mood.Joyful));
        Assert.Equal(TimeSpan.FromSeconds(5), ex.RetryAfter);
        Assert.DoesNotContain("private-provider-payload", ex.Message);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"\"}}]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"cut\"},\"finish_reason\":\"length\"}]}")]
    public async Task InvalidProviderContentFailsSafely(string body)
    {
        using var http = new HttpClient(new Handler(_ => Json(HttpStatusCode.OK, body)));
        var service = new LlmMoodRewriter(http, LiveOptions(), new LlmRequestBudget());
        await Assert.ThrowsAsync<LlmUnavailableException>(() => service.RewriteAsync("Test", "Text", Mood.Joyful));
    }

    [Fact]
    public async Task RssRemovesMarkupAndDeduplicatesLinks()
    {
        const string xml = """
            <rss version="2.0"><channel><title>Feed</title><link>https://example.invalid</link><description>test</description>
              <item><title>News</title><link>https://example.invalid/a</link><description><![CDATA[<p>Hello &amp; world</p>]]></description></item>
              <item><title>Duplicate</title><link>https://example.invalid/a#fragment</link><description>x</description></item>
              <item><title>Unsafe</title><link>javascript:alert(1)</link><description>x</description></item>
            </channel></rss>
            """;
        using var http = new HttpClient(new Handler(_ => Json(HttpStatusCode.OK, xml)));
        var fetcher = new RssNewsFetcher(http, Sources(), NullLogger<RssNewsFetcher>.Instance);
        var item = Assert.Single((await fetcher.FetchLatestAsync()).Items);
        Assert.Equal("Hello & world", item.OriginalText);
        Assert.Equal("https://example.invalid/a", item.SourceUrl);
    }

    [Fact]
    public async Task RssRejectsDtdAndPropagatesCancellation()
    {
        const string xml = """<!DOCTYPE rss [<!ENTITY x "unsafe">]><rss version="2.0"><channel><title>&x;</title></channel></rss>""";
        using var http = new HttpClient(new Handler(_ => Json(HttpStatusCode.OK, xml)));
        var fetcher = new RssNewsFetcher(http, Sources(), NullLogger<RssNewsFetcher>.Instance);
        var failed = await fetcher.FetchLatestAsync();
        Assert.Empty(failed.Items);
        Assert.False(Assert.Single(failed.Sources).Available);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetcher.FetchLatestAsync(cts.Token));
    }

    private static LlmOptions LiveOptions() => new() { Enabled = true, ApiKey = "fake-test", Model = "fake/model" };
    private static IEnumerable<RssFeedSource> Sources() => new[] { new RssFeedSource { Name = "Test", Url = "https://example.invalid/feed" } };
    private static HttpResponseMessage Json(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> response) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(response(request));
        }
    }
}
