using System.Net;
using FluentAssertions;
using Frontend;
using Meta.Media;
using MetaGateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Tests.Frontend;

public class SuggestionTests
{
    [Fact]
    public async Task Suggestions_ThroughProxy_KeepMusicLinksAndImageFilesPrivate()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var inbox = new SuggestionInbox(Options.Create(new MediaStorageOptions { RootPath = root.FullName }));
            var builder = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0"]);
            builder.Services.AddSingleton(inbox);
            await using var meta = builder.Build();
            meta.MapGroup("/api/radio").MapSuggestions();
            await meta.StartAsync(token);

            await using var site = FrontendHost.Build(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                Args = ["--PublicRadio:Enabled=true", "--urls=http://127.0.0.1:0", $"--services:meta:http:0={meta.Urls.Single()}"]
            });
            await site.StartAsync(token);
            using var client = new HttpClient { BaseAddress = new Uri(site.Urls.Single() + "/api/radio/suggestions/") };
            const string link = "https://example.org/song?a=1&b=2";
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

            (await client.PostAsync("music", new StringContent(link), token)).StatusCode.Should().Be(HttpStatusCode.Created);
            (await client.PostAsync("image", new ByteArrayContent(png), token)).StatusCode.Should().Be(HttpStatusCode.Created);
            (await client.PostAsync("image", new StringContent(link), token)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
            (await client.PostAsync("music", new ByteArrayContent(png), token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await client.PostAsync("music", new StringContent("javascript:alert(1)"), token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await client.PostAsync("music", new StringContent(link), token)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

            var items = inbox.List();
            items.Should().HaveCount(2);
            var music = items.Single(file => file.Extension == ".txt");
            var image = items.Single(file => file.Extension == ".png");
            (await File.ReadAllTextAsync(music.FullName, token)).Should().Be(link);
            inbox.MediaPath(music.Name).Should().BeNull();
            inbox.MediaPath("../" + image.Name).Should().BeNull();
            (await File.ReadAllBytesAsync(inbox.MediaPath(image.Name)!, token)).Should().Equal(png);
            (await client.GetAsync(image.Name, token)).StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
            inbox.Delete(image.Name);
            inbox.List().Should().ContainSingle();
        }
        finally
        {
            root.Delete(true);
        }
    }
}
