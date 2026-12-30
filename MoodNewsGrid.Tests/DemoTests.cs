using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Infrastructure.Services;

namespace MoodNewsGrid.Tests;

public sealed class DemoTests
{
    [Fact]
    public async Task EveryFictionalArticleHasDistinctVariantsWithPreservedFactTokens()
    {
        var articles = (await new DemoNewsFetcher().FetchLatestAsync()).Items;
        Assert.Equal(8, articles.Count);
        var provider = new DemoMoodRewriter();
        var checker = new RegexFactChecker();
        foreach (var article in articles)
        {
            var variants = new HashSet<string>();
            foreach (var mood in Enum.GetValues<Mood>().Where(m => m != Mood.Neutral))
            {
                var text = await provider.RewriteAsync(article.Title, article.OriginalText, mood);
                Assert.True(variants.Add(text));
                var checkedText = checker.Check(article.Title + "\n" + article.OriginalText, text);
                Assert.True(checkedText.Passed, article.Title + ": " + string.Join("; ", checkedText.MissingFacts));
            }
        }
    }
}
