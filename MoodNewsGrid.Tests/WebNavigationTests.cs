using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MoodNewsGrid.Tests;

public sealed class WebNavigationTests
{
    [Fact]
    public async Task InvalidMoodAndOverlongSearchReturn400()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var http = factory.CreateClient();
        using var invalid = await http.GetAsync("/News?mood=999");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var search = await http.GetAsync("/News?search=" + new string('x', 101));
        Assert.Equal(HttpStatusCode.BadRequest, search.StatusCode);
    }

    [Fact]
    public async Task PagesSendLocalOnlySecurityHeaders()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var http = factory.CreateClient();
        using var response = await http.GetAsync("/News");
        response.EnsureSuccessStatusCode();
        Assert.Contains("script-src 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task MissingArticleReturns404AndGenerationIsNotGet()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var http = factory.CreateClient();
        using var notFound = await http.GetAsync("/News/Details/" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        using var generate = await http.GetAsync("/News/Generate/" + Guid.NewGuid() + "?mood=Joyful");
        Assert.True(generate.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound);
    }
}
