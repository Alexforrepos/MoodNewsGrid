using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MoodNewsGrid.Core.Interfaces;
using MoodNewsGrid.Infrastructure.Data;

namespace MoodNewsGrid.Tests;

public sealed class WebFlowTests
{
    [Fact]
    public async Task BrowseNeverCallsProvider_ExplicitPostCallsOnce_RepeatUsesCache()
    {
        var provider = new NewsServiceTests.CountingRewriter();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMoodRewriter>();
            services.AddSingleton<IMoodRewriter>(provider);
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Guid id;
        using (var scope = factory.Services.CreateScope())
            id = await scope.ServiceProvider.GetRequiredService<AppDbContext>().NewsItems.Select(n => n.Id).FirstAsync();
        var index = await client.GetStringAsync("/News?mood=Joyful");
        Assert.Contains("Демонстрация", index);
        Assert.Contains("Версии ещё нет", index);
        var detailPath = $"/News/Details/{id}?mood=Joyful";
        var page = await client.GetStringAsync(detailPath);
        Assert.Contains("Показать демоверсию", WebUtility.HtmlDecode(page));
        Assert.Equal(0, provider.Calls);
        var generatePath = $"/News/Generate/{id}?mood=Joyful";
        using var noCsrf = await client.PostAsync(generatePath, new FormUrlEncodedContent(Array.Empty<KeyValuePair<string,string>>()));
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        var token = WebUtility.HtmlDecode(Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        Assert.False(string.IsNullOrWhiteSpace(token));
        for (var i = 0; i < 2; i++)
        {
            using var response = await client.PostAsync(generatePath, new FormUrlEncodedContent(new Dictionary<string,string> { ["__RequestVerificationToken"] = token }));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            var result = await client.GetStringAsync(detailPath);
            Assert.Contains("Из кэша", result);
        }
        Assert.Equal(1, provider.Calls);
        var health = await client.GetStringAsync("/health");
        Assert.Contains("demo", health);
    }
}
