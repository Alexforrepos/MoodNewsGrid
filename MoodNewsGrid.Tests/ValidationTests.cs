using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Infrastructure.Services;

namespace MoodNewsGrid.Tests;

public sealed class ValidationTests
{
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:password@example.invalid/")]
    [InlineData("")]
    public void SourceUrlRejectsUnsafeOrRelativeLinks(string value)
    {
        Assert.False(NewsSourcePolicy.TryGetHttpUrl(value, out _));
    }

    [Fact]
    public void SourceUrlCanonicalizesFragment()
    {
        Assert.True(NewsSourcePolicy.TryGetHttpUrl("https://example.invalid/news#section", out var url));
        Assert.Equal("https://example.invalid/news", url);
    }

    [Fact]
    public void ProviderQuotaIsThreadSafeAndBounded()
    {
        var quota = new LlmRequestBudget();
        var successes = Enumerable.Range(0, 50).AsParallel().Count(_ => quota.TryConsume(7));
        Assert.Equal(7, successes);
        Assert.False(quota.TryConsume(7));
        Assert.False(quota.TryConsume(0));
        Assert.False(quota.TryConsume(1001));
    }
}
