using System.Net;
using FluentAssertions;
using Frontend;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Tests.Frontend;

public class PublicSiteTests
{
    [Fact]
    public async Task PublicHosts_ShareLimitByClientAddress_BehindProxy()
    {
        await using var app = FrontendHost.Build(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            Args = ["--PublicRadio:Enabled=true", "--urls=http://127.0.0.1:0", "--services:meta:http:0=http://localhost",
                "--forwardedHeaders_enabled=true", "--Logging:LogLevel:Default=Warning"]
        });
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.1");
        client.DefaultRequestHeaders.Host = "post-radio.ru";
        (await client.GetStringAsync("/")).Should().Contain("id=\"picture-link\"");
        client.DefaultRequestHeaders.Host = "pictures.post-radio.ru";
        (await client.GetStringAsync("/")).Should().Contain("id=\"viewer\"");
        client.DefaultRequestHeaders.Host = "pictures.post-radio.com";
        (await client.GetStringAsync("/")).Should().Contain("id=\"viewer\"");

        for (var i = 3; i < 49; i++)
        {
            using var response = await client.GetAsync("/pictures/gallery.css");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        client.DefaultRequestHeaders.Host = "post-radio.com";
        using var blocked = await client.GetAsync("/api/radio/pictures");
        blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        blocked.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(5));
        using var health = await client.GetAsync("/ready");
        health.StatusCode.Should().Be(HttpStatusCode.OK);

        client.DefaultRequestHeaders.Remove("X-Forwarded-For");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.2");
        using var other = await client.GetAsync("/");
        other.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
