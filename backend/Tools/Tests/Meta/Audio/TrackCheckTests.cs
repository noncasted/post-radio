using System.Net;
using FluentAssertions;
using Infrastructure;
using Meta.Audio;
using Meta.Media;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SoundCloudExplode;
using Xunit;

namespace Tests.Meta.Audio;

public class TrackCheckTests
{
    [Theory]
    [InlineData("https://m.soundcloud.com/artist/track?si=123", "https://soundcloud.com/artist/track")]
    [InlineData("https://soundcloud.com/artist/sets/playlist", null)]
    [InlineData("http://soundcloud.com/artist/track", null)]
    [InlineData("https://soundcloud.com.example.org/artist/track", null)]
    [InlineData("https://soundcloud.com@localhost/test/test", null)]
    [InlineData("https://soundcloud.com/artist/%2F", null)]
    [InlineData(null, null)]
    public void TrackUrl_OnlyAcceptsSoundCloudTrackLinks(string? input, string? expected) =>
        PlaylistLoader.TrackUrl(input).Should().Be(expected);

    [Theory]
    [InlineData("progressive", 60, "available")]
    [InlineData("progressive", 31, "too_short")]
    [InlineData("progressive", 40, "incomplete")]
    [InlineData("hls", 60, "no_progressive")]
    [InlineData("snip", 30, "preview")]
    public async Task Check_UsesDownloadedDurationWithoutSaving(string protocol, int seconds, string expected)
    {
        using var http = new HttpClient(new Handler(protocol, seconds));
        var storage = Substitute.For<IMediaStorage>();
        var loader = new PlaylistLoader(Substitute.For<IOrleans>(), new SoundCloudClient("test", http),
            Substitute.For<IPlaylistsCollection>(), Substitute.For<ISongsCollection>(), Substitute.For<IMetaDataCache>(),
            storage, Substitute.For<ISoundCloudSessionProbe>(), http, NullLogger<PlaylistLoader>.Instance);

        var result = await loader.Check("https://soundcloud.com/artist/track", CancellationToken.None);

        result.Status.Should().Be(expected);
        result.Available.Should().Be(expected == "available");
        result.Id.Should().Be(42);
        storage.ReceivedCalls().Should().BeEmpty();
    }

    private sealed class Handler(string protocol, int seconds) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = $$$"""
                {"id":42,"kind":"track","duration":60000,"title":"Test","policy":"{{{(protocol == "snip" ? "SNIP" : "ALLOW")}}}",
                 "media":{"transcodings":[{"url":"https://api.soundcloud.com/transcoding","duration":60000,
                 "format":{"protocol":"{{{protocol}}}","mime_type":"audio/mpeg"}}]}}
                """;
            HttpContent content = request.RequestUri!.AbsolutePath switch
            {
                "/resolve" => new StringContent(json),
                "/transcoding" => new StringContent("""{"url":"https://media.sndcdn.com/song"}"""),
                "/song" => new ByteArrayContent([0,0,0,8,102,116,121,112, 0,0,0,36,109,111,111,118,
                    0,0,0,28,109,118,104,100, 0,0,0,0,0,0,0,0,0,0,0,0, 0,0,0,1, 0,0,0,(byte)seconds]),
                _ => throw new InvalidOperationException()
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
