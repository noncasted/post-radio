using System.Net;
using Cluster.Configs;
using Cluster.Deploy;
using Cluster.Monitoring.Online;
using FluentAssertions;
using Meta.Audio;
using Meta.Chat;
using Meta.Statistics;
using MetaGateway;
using MetaGateway.Presence;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Tests.Frontend;

public class PrivateRadioTests
{
    [Theory]
    [InlineData("hide.post-radio.ru", "hide.post-radio.com")]
    [InlineData("hide.post-radio.com", "hide.post-radio.ru")]
    public async Task PrivateRadio_RequiresSessionForPlayerAssetsAndApi(string host, string otherHost)
    {
        var token = TestContext.Current.CancellationToken;
        var key = Guid.NewGuid().ToString();
        var builder = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0", "--PrivateRadio:Enabled=true",
            $"--CONSOLE_TOKEN={key}", "--Logging:LogLevel:Default=Warning"]);
        builder.AddPrivateRadio();
        var config = Substitute.For<IFrontendConfig>();
        config.Value.Returns(new FrontendOptions());
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton<ChatStorage>();
        builder.Services.AddSingleton<ChatService>();
        builder.Services.AddSingleton<ChatFeed>();
        builder.Services.AddSingleton<PlaybackHistory>();
        builder.Services.AddSingleton(Substitute.For<IPlaylistsCollection>());
        builder.Services.AddSingleton(Substitute.For<IListenerPresence>());
        builder.Services.AddSingleton(Substitute.For<IDeploymentState<OnlineStatsLiveData>>());
        builder.Services.AddSingleton(TimeProvider.System);
        await using var app = builder.Build();
        MetaHost.MapPublicEndpoints(app);
        await app.StartAsync(token);

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(app.Urls.Single())
        };
        client.DefaultRequestHeaders.Host = host;
        client.DefaultRequestHeaders.Add("Origin", $"https://{host}");
        var login = await client.GetStringAsync("/", token);
        login.Should().Contain("type=\"password\"").And.Contain("method=\"post\"").And.NotContain(key).And.NotContain("<audio");

        foreach (var path in new[] { "/js/radio-player.js", "/api/radio/options", "/api/radio/chat/stream",
                     "/api/radio/songs/1/stream", "/api/radio/media/audio/1", "/api/radio/media/images/test.jpg" })
            (await client.GetAsync(path, token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, path);

        (await client.PostAsync("/api/radio/chat/messages", null, token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Remove("Origin");
        using var missingOrigin = await Login(key);
        missingOrigin.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        client.DefaultRequestHeaders.Add("Origin", $"https://{otherHost}");
        using var otherOrigin = await Login(key);
        otherOrigin.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", $"https://{host}");
        using var invalid = await Login("wrong");
        invalid.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        invalid.Headers.Contains("Set-Cookie").Should().BeFalse();
        using var success = await Login(key);
        success.StatusCode.Should().Be(HttpStatusCode.Redirect);
        success.Headers.Location!.OriginalString.Should().Be("/");
        var cookie = success.Headers.GetValues("Set-Cookie").Single();
        cookie.Should().Contain("__Host-PrivateRadio=").And.Contain("httponly").And.Contain("secure")
            .And.Contain("samesite=strict").And.NotContain(key);

        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        using var page = await client.GetAsync("/", token);
        page.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await page.Content.ReadAsStringAsync(token)).Should().Contain("id=\"start-radio\"").And.NotContain(key);
        (await client.GetAsync("/js/radio-player.js", token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/radio/options", token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/pictures/index.html", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", "__Host-PrivateRadio=invalid");
        (await client.GetAsync("/api/radio/options", token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Host = "meta.post-radio.ru";
        (await client.GetAsync("/api/radio/options", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        Task<HttpResponseMessage> Login(string value) =>
            client.PostAsync("/login", new FormUrlEncodedContent([new KeyValuePair<string, string>("key", value)]), token);
    }
}
