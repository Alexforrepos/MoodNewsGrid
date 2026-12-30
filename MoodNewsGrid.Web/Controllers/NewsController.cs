using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Web.Models;

namespace MoodNewsGrid.Web.Controllers;

public sealed class NewsController(INewsService newsService, NewsRuntime runtime) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(Mood mood = Mood.Neutral, int page = 1,
        string? search = null, string? source = null, CancellationToken ct = default)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(mood)) return BadRequest();
        search = (search ?? "").Trim();
        source = (source ?? "").Trim();
        if (search.Length > 100 || source.Length > 200) return BadRequest();
        var news = await newsService.GetPageAsync(page, search, source, ct);
        var sources = await newsService.GetSourcesAsync(ct);
        return View(new NewsIndexViewModel(news, mood, search, source, sources, runtime.IsDemo));
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, Mood mood = Mood.Neutral, CancellationToken ct = default)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(mood)) return BadRequest();
        var item = await newsService.GetByIdAsync(id, ct);
        if (item is null) return NotFound();
        var rewrite = mood == Mood.Neutral ? null : item.Rewrites.FirstOrDefault(r => r.Mood == mood);
        return View(new NewsDetailViewModel(item, mood, rewrite, runtime.IsDemo));
    }

    [HttpPost]
    [EnableRateLimiting("generate")]
    public async Task<IActionResult> Generate(Guid id, Mood mood, CancellationToken ct)
    {
        if (!ModelState.IsValid || mood == Mood.Neutral || !Enum.IsDefined(mood)) return BadRequest();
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
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        try
        {
            var added = await newsService.RefreshNewsAsync(ct);
            TempData["Success"] = added > 0 ? $"Новых материалов: {added}." : "Новых материалов нет.";
        }
        catch (NewsFetchUnavailableException)
        {
            TempData["Warning"] = "Источники временно недоступны. Уже сохранённые материалы остались в ленте.";
        }
        return RedirectToAction(nameof(Index));
    }
}
