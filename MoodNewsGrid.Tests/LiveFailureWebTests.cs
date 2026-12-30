using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Core.Models;
using MoodNewsGrid.Infrastructure.Data;

namespace MoodNewsGrid.Tests;

public sealed class LiveFailureWebTests
{
    [Fact]
    public async Task RateLimitedProviderShowsOriginalWithoutSavingFakeRewrite()
    {
        var provider = new RateLimitedRewriter();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMoodRewriter>();
            services.AddSingleton<IMoodRewriter>(provider);
        }));
        using var http = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Guid id;
        using (var scope = factory.Services.CreateScope())
            id = await scope.ServiceProvider.GetRequiredService<AppDbContext>().NewsItems.Select(n => n.Id).FirstAsync();
        var path = $"/News/Details/{id}?mood=Joyful";
        var page = await http.GetStringAsync(path);
        var token = WebUtility.HtmlDecode(Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        using var result = await http.PostAsync($"/News/Generate/{id}?mood=Joyful", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        var detail = WebUtility.HtmlDecode(await http.GetStringAsync(path));
        Assert.Contains("Лимит провайдера исчерпан", detail);
        Assert.Contains("Исходный анонс", detail);
        Assert.Contains("Показать демоверсию", detail);
        Assert.Equal(1, provider.Calls);
        using var check = factory.Services.CreateScope();
        Assert.Empty(await check.ServiceProvider.GetRequiredService<AppDbContext>().NewsRewrites.ToListAsync());
    }

    private sealed class RateLimitedRewriter : IMoodRewriter
    {
        public int Calls { get; private set; }
        public Task<string> RewriteAsync(string title, string? originalText, Mood mood, CancellationToken ct = default)
        {
            Calls++;
            throw new LlmRateLimitException("Limit", TimeSpan.FromSeconds(3));
        }
    }
}
