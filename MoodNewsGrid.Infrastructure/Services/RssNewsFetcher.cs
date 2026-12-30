using System.Net;
using System.ServiceModel.Syndication;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Extensions.Logging;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;

namespace MoodNewsGrid.Infrastructure.Services;

public sealed class RssFeedSource
{
    public required string Name { get; init; }
    public required string Url { get; init; }
}

public sealed partial class RssNewsFetcher(
    HttpClient httpClient, IEnumerable<RssFeedSource> feeds, ILogger<RssNewsFetcher> logger) : INewsFetcher
{
    private const int MaxFeedBytes = 2 * 1024 * 1024;
    public async Task<IReadOnlyList<NewsItem>> FetchLatestAsync(CancellationToken ct = default)
    {
        var result = new Dictionary<string, NewsItem>(StringComparer.Ordinal);
        var succeeded = 0;
        foreach (var feed in feeds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!Uri.TryCreate(feed.Url, UriKind.Absolute, out var endpoint) ||
                    endpoint.Scheme != Uri.UriSchemeHttps || endpoint.UserInfo.Length != 0)
                    continue;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                using var response = await httpClient.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaxFeedBytes)
                    throw new InvalidDataException("RSS response too large.");
                await response.Content.LoadIntoBufferAsync(MaxFeedBytes, timeout.Token);
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    MaxCharactersInDocument = MaxFeedBytes, MaxCharactersFromEntities = 0
                });
                var syndicationFeed = SyndicationFeed.Load(reader);
                if (syndicationFeed is null) continue;
                succeeded++;
                foreach (var item in syndicationFeed.Items.Take(20))
                {
                    var title = Text(item.Title?.Text ?? "");
                    if (string.IsNullOrWhiteSpace(title)) continue;
                    var link = item.Links.Where(l => string.IsNullOrEmpty(l.RelationshipType) || l.RelationshipType == "alternate")
                        .Select(l => l.Uri?.ToString())
                        .FirstOrDefault(v => NewsSourcePolicy.TryGetHttpUrl(v, out _));
                    if (!NewsSourcePolicy.TryGetHttpUrl(link, out var url)) continue;
                    var summary = Text(item.Summary?.Text ?? title);
                    result.TryAdd(url, new NewsItem
                    {
                        Title = title, OriginalText = string.IsNullOrWhiteSpace(summary) ? title : summary,
                        SourceUrl = url, SourceName = feed.Name,
                        PublishedAt = item.PublishDate != default ? item.PublishDate.ToUniversalTime() : DateTimeOffset.UtcNow
                    });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or XmlException or InvalidDataException or OperationCanceledException or FormatException or RegexMatchTimeoutException)
            {
                logger.LogWarning("RSS source {Source} unavailable ({Reason})", feed.Name, ex.GetType().Name);
            }
        }
        if (succeeded == 0) throw new NewsFetchUnavailableException();
        return result.Values.ToArray();
    }

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Tags();
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Spaces();
    private static string Text(string input) =>
        Spaces().Replace(Tags().Replace(WebUtility.HtmlDecode(input), " "), " ").Trim();
}
