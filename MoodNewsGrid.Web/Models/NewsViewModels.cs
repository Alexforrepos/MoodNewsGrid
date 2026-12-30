using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;

namespace MoodNewsGrid.Web.Models;

public sealed record NewsRuntime(bool IsDemo);

public static class MoodLabels
{
    public static string Label(Mood mood) => mood switch
    {
        Mood.Neutral => "Оригинал",
        Mood.Joyful => "Оптимизм",
        Mood.Sad => "Меланхолия",
        Mood.Ironic => "Ирония",
        Mood.Dramatic => "Драма",
        _ => "Оригинал"
    };
}

public sealed record NewsIndexViewModel(
    NewsPage Page, Mood Mood, string Search, string Source, IReadOnlyList<string> Sources, bool IsDemo);

public sealed record NewsDetailViewModel(NewsItem Item, Mood Mood, NewsRewrite? Rewrite, bool IsDemo);
