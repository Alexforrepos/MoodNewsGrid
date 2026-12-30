using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Web.Models;
using MoodNewsGrid.Infrastructure.Services;

namespace MoodNewsGrid.Web.Controllers;

public sealed class NewsController(INewsService newsService, NewsRuntime runtime, NewsFeedState feedState, ILlmRequestBudget budget) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(Mood mood = Mood.Neutral, int page = 1,
        string? search = null, string? source = null, NewsSort sort = NewsSort.Newest, CancellationToken ct = default)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(mood) || !Enum.IsDefined(sort)) return BadRequest();
        search = (search ?? "").Trim();
        source = (source ?? "").Trim();
        if (search.Length > 100 || source.Length > 200) return BadRequest();
        var news = await newsService.GetPageAsync(page, search, source, sort, ct);
        var sources = await newsService.GetSourcesAsync(ct);
        return View(new NewsIndexViewModel(news, mood, search, source, sources, sort, feedState.Latest, runtime.IsDemo));
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, Mood mood = Mood.Neutral, CancellationToken ct = default)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(mood)) return BadRequest();
        var item = await newsService.GetByIdAsync(id, ct);
        if (item is null) return NotFound();
        var rewrite = mood == Mood.Neutral ? null : item.Rewrites.FirstOrDefault(r => r.Mood == mood);
        var quota = !runtime.IsDemo && runtime.CanGenerate && mood != Mood.Neutral
            ? await budget.GetStatusAsync(runtime.DailyLimit, ct)
            : null;
        return View(new NewsDetailViewModel(item, mood, rewrite, runtime.IsDemo, runtime.CanGenerate, quota));
    }

    [HttpPost]
    [EnableRateLimiting("generate")]
    public async Task<IActionResult> Generate(Guid id, Mood mood, CancellationToken ct)
    {
        if (!ModelState.IsValid || mood == Mood.Neutral || !Enum.IsDefined(mood)) return BadRequest();
        if (!runtime.CanGenerate)
        {
            TempData["Warning"] = "Генерация выключена или не настроена в Live-режиме.";
            return RedirectToAction(nameof(Details), new { id, mood });
        }
        try
        {
            await newsService.GetOrCreateRewriteAsync(id, mood, ct);
            TempData["Success"] = "Версия готова и сохранена в кэше.";
        }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (LlmRateLimitException ex)
        {
            TempData["Warning"] = ex.RetryAfter is { } delay && delay.TotalSeconds > 0
                ? $"Лимит провайдера исчерпан. Повторите позже (примерно {Math.Ceiling(delay.TotalSeconds)} с)."
                : "Лимит провайдера исчерпан. Попробуйте позднее.";
        }
        catch (LlmUnavailableException ex) { TempData["Warning"] = ex.Message; }
        return RedirectToAction(nameof(Details), new { id, mood });
    }

    [HttpPost]
    [EnableRateLimiting("refresh")]
    public async Task<IActionResult> Refresh(Mood mood = Mood.Neutral, string? search = null,
        string? source = null, NewsSort sort = NewsSort.Newest, CancellationToken ct = default)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(mood) || !Enum.IsDefined(sort) ||
            (search?.Length ?? 0) > 100 || (source?.Length ?? 0) > 200)
            return BadRequest();
        var report = await newsService.RefreshNewsAsync(ct);
        if (report.SuccessfulSources == 0)
            TempData["Warning"] = "Все источники временно недоступны. Уже сохранённые материалы остались в ленте.";
        else
        {
            TempData["Success"] = report.Added > 0 ? $"Новых материалов: {report.Added}." : "Новых материалов нет.";
            if (report.FailedSources > 0)
                TempData["Warning"] = $"Не удалось обновить источники: {report.FailedSources}. Остальные обновлены.";
        }
        return RedirectToAction(nameof(Index), new { mood, search, source, sort });
    }
}
