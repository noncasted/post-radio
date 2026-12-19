using System.Net;
using FluentAssertions;
using Frontend;
using MetaGateway;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Tests.Frontend;

public class PausedSiteTests
{
    [Fact]
    public async Task Site_ByDefault_OnlyServesNoticeOnRadioDomains()
    {
        var token = TestContext.Current.CancellationToken;
        await using var app = FrontendHost.Build(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            Args = ["--urls=http://127.0.0.1:0"]
        });
        await app.StartAsync(token);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        foreach (var host in new[] { "post-radio.ru", "www.post-radio.ru", "post-radio.com", "www.post-radio.com" })
        {
            client.DefaultRequestHeaders.Host = host;
            using var response = await client.GetAsync("/", token);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Headers.CacheControl!.NoStore.Should().BeTrue();
            var page = await response.Content.ReadAsStringAsync(token);
            page.Should().Contain("Проект временно приостановлен").And.Contain("https://t.me/posttradio")
                .And.NotContain("<script").And.NotContain("<audio");
            (await client.GetStringAsync("/index.html", token)).Should().Be(page);
        }

        foreach (var path in new[] { "/radio.html", "/js/radio-player.js", "/pictures/", "/pictures/index.html", "/pictures/gallery.js" })
            (await client.GetAsync(path, token)).StatusCode.Should().Be(HttpStatusCode.NotFound, path);

        await AssertApiClosed(client, token);
        foreach (var host in new[] { "pictures.post-radio.ru", "pictures.post-radio.com" })
        {
            client.DefaultRequestHeaders.Host = host;
            (await client.GetAsync("/", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.GetAsync("/index.html", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await client.GetAsync("/ready", token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Meta_ByDefault_RejectsDirectRadioAndChatRequests()
    {
        var token = TestContext.Current.CancellationToken;
        await using var app = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0"]).Build();
        MetaHost.MapPublicEndpoints(app);
        await app.StartAsync(token);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        await AssertApiClosed(client, token);
    }

    private static async Task AssertApiClosed(HttpClient client, CancellationToken token)
    {
        foreach (var path in new[] { "songs", "songs/1/stream", "pictures", "media/audio/1", "media/images/test.jpg",
                     "chat/stream", "chat/messages/1/image" })
            (await client.GetAsync("/api/radio/" + path, token)).StatusCode.Should().Be(HttpStatusCode.NotFound, path);

        foreach (var path in new[] { "chat/messages", "presence/beat", "suggestions/music" })
            (await client.PostAsync("/api/radio/" + path, null, token)).StatusCode.Should().Be(HttpStatusCode.NotFound, path);
    }
}
