using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;

namespace MoodNewsGrid.Infrastructure.Services;

/// <summary>Fictional offline examples. No external news, networks or LLM requests.</summary>
public sealed class DemoNewsFetcher : INewsFetcher
{
    public Task<IReadOnlyList<NewsItem>> FetchLatestAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var entries = new (string Title, string Text, string Source)[]
        {
            ("Город Лунный Берег открыл новую библиотеку", "В вымышленном городе Лунный Берег открыли библиотеку. В ней 1200 книг и 3 читальных зала.", "Городской вестник"),
            ("В парке завершился фестиваль фонарей", "На вымышленном фестивале участвовали 18 мастерских. Посетители увидели световые композиции и выставку рисунков.", "Культурная лента"),
            ("Лаборатория Северного острова испытала новый датчик", "Воображаемая исследовательская группа проверила 12 датчиков температуры за 2 дня. Результаты записали в общий журнал.", "Научный журнал"),
            ("В городе заработал маршрут электробуса", "В вымышленном городе открыли маршрут с 8 остановками. Первый рейс состоялся утром.", "Городской вестник"),
            ("Команда школьников собрала робота для учебного турнира", "В условном учебном турнире участвовали 6 команд. Роботы выполняли задания на точность.", "Научный журнал"),
            ("Музей представил выставку старинных часов", "В вымышленном музее выставили 24 экспоната. Для посетителей подготовили экскурсии.", "Культурная лента"),
            ("Мастерская открыла курс по ремонту велосипедов", "В условной мастерской стартовал курс из 4 занятий. Участники узнают, как обслуживать велосипед.", "Городской вестник"),
            ("Исследователи измерили освещённость в школьной теплице", "В демонстрационном исследовании использовали 5 приборов. Измерения проводили в течение недели.", "Научный журнал")
        };
        IReadOnlyList<NewsItem> result = entries.Select((entry, i) => new NewsItem
        {
            Title = entry.Title, OriginalText = entry.Text,
            SourceName = entry.Source,
            SourceUrl = $"https://example.invalid/demo/{i + 1}",
            PublishedAt = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero).AddHours(-i)
        }).ToArray();
        return Task.FromResult(result);
    }
}

public sealed class DemoMoodRewriter : IMoodRewriter
{
    public Task<string> RewriteAsync(string title, string? originalText, Mood mood, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var style = mood switch
        {
            Mood.Joyful => "Посмотрим на эту новость с оптимизмом.",
            Mood.Sad => "Прочитаем эту историю в более задумчивом тоне.",
            Mood.Ironic => "Представим новость с лёгкой иронической интонацией.",
            Mood.Dramatic => "Представим эту новость с драматической интонацией.",
            _ => ""
        };
        // Keep the source facts unchanged; this is a local style illustration, not generated AI output.
        return Task.FromResult($"{style}\n\n{title}.\n{originalText}".Trim());
    }
}
