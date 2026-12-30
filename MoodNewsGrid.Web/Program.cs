using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Infrastructure.Data;
using MoodNewsGrid.Infrastructure.Services;
using MoodNewsGrid.Web.Models;

var builder = WebApplication.CreateBuilder(args);

var mode = builder.Configuration["News:Mode"] ?? "Demo";
var demo = mode.Equals("Demo", StringComparison.OrdinalIgnoreCase);
if (!demo && !mode.Equals("Live", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("News:Mode must be Demo or Live.");
builder.Services.AddSingleton(new NewsRuntime(demo));
builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("generate", o =>
    {
        o.PermitLimit = demo ? 60 : 4;
        o.Window = TimeSpan.FromMinutes(1);
        o.QueueLimit = 0;
    });
    options.AddFixedWindowLimiter("refresh", o =>
    {
        o.PermitLimit = demo ? 20 : 2;
        o.Window = TimeSpan.FromMinutes(1);
        o.QueueLimit = 0;
    });
});
builder.Services.AddSingleton<NewsOperationGate>();
builder.Services.AddScoped<IFactChecker, RegexFactChecker>();
builder.Services.AddScoped<INewsService, NewsService>();

if (demo)
{
    builder.Services.AddDbContext<AppDbContext>(opt => opt.UseInMemoryDatabase("moodnews-demo"));
    builder.Services.AddSingleton<INewsFetcher, DemoNewsFetcher>();
    builder.Services.AddSingleton<IMoodRewriter, DemoMoodRewriter>();
}
else
{
    var connection = builder.Configuration.GetConnectionString("Default");
    if (string.IsNullOrWhiteSpace(connection))
        throw new InvalidOperationException("Set ConnectionStrings:Default for Live mode.");
    builder.Services.AddDbContext<AppDbContext>(opt => opt.UseNpgsql(connection));
    builder.Services.AddSingleton<IEnumerable<RssFeedSource>>(_ => new List<RssFeedSource>
    {
        new() { Name = "Lenta.ru", Url = "https://lenta.ru/rss/news" },
        new() { Name = "РИА Новости", Url = "https://ria.ru/export/rss2/archive/index.xml" },
        new() { Name = "Habr", Url = "https://habr.com/ru/rss/all/all/" }
    });
    builder.Services.AddHttpClient<INewsFetcher, RssNewsFetcher>(c => c.Timeout = TimeSpan.FromSeconds(20))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.Configure<LlmOptions>(builder.Configuration.GetSection("Llm"));
    builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<LlmOptions>>().Value);
    builder.Services.AddSingleton<LlmRequestBudget>();
    builder.Services.AddHttpClient<IMoodRewriter, LlmMoodRewriter>(c => c.Timeout = TimeSpan.FromSeconds(40))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
}

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (demo)
        await scope.ServiceProvider.GetRequiredService<INewsService>().RefreshNewsAsync();
    else
        await db.Database.MigrateAsync();
}

app.UseExceptionHandler("/error");
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'none'; style-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.Map("/error", () => Results.Problem("Не удалось обработать запрос. Попробуйте позднее.", statusCode: 500));
app.MapGet("/health", async (AppDbContext db, NewsRuntime runtime, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "healthy", mode = runtime.IsDemo ? "demo" : "live" })
        : Results.StatusCode(503));
app.MapControllerRoute("default", "{controller=News}/{action=Index}/{id?}");
app.Run();

public partial class Program { }
