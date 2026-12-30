using MoodNewsGrid.Infrastructure.Services;

namespace MoodNewsGrid.Tests;

public sealed class FactCheckerTests
{
    private readonly RegexFactChecker checker = new();

    [Fact]
    public void NumericSubstringIsNotAMatch()
    {
        var r = checker.Check("Посетителей было 12.", "Посетителей было 120.");
        Assert.False(r.Passed);
        Assert.Contains(r.MissingFacts, x => x.Contains("12"));
        Assert.Contains(r.MissingFacts, x => x.Contains("120"));
    }

    [Fact]
    public void NewNumberAndQuoteAreFlagged()
    {
        var r = checker.Check("Было 5 участников.", "Было 5 участников и 7 гостей. «Новая цитата».");
        Assert.False(r.Passed);
        Assert.Contains(r.MissingFacts, x => x.Contains("новое число"));
        Assert.Contains(r.MissingFacts, x => x.Contains("новая цитата"));
    }

    [Fact]
    public void PreservingTextualTokensPassesHeuristic()
    {
        var r = checker.Check("В городе Москва прошло 12 встреч. «Итоги готовы».",
            "В городе Москва прошли 12 встреч. «Итоги готовы».");
        Assert.True(r.Passed);
    }
}
