using System.Net;
using Infrastructure;
using Meta.Audio;
using Meta.Media;
using Meta.Operations;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SoundCloudExplode;
using Xunit;

namespace Tests.Meta.Audio;

public class PlaylistLoaderTests
{
    [Theory]
    [InlineData("[{\"id\":42}]", 1, false)]
    [InlineData("[]", 0, true)]
    public async Task Fetch_UsesPlaylistTrackIdsToRemoveMembership(string tracks, int trackCount, bool removed)
    {
        var (loader, playlist, song, http) = CreateLoader(tracks, trackCount);
        using (http)
        {
            await loader.Fetch(playlist, Substitute.For<IOperationProgress>());

            await song.Received(removed ? 1 : 0).RemoveFromPlaylist(playlist.Id);
            await song.DidNotReceive().RemoveFromPlaylist(Arg.Is<Guid>(id => id != playlist.Id));
        }
    }

    [Fact]
    public async Task Fetch_IncompleteTrackList_LeavesMembershipIntact()
    {
        var (loader, playlist, song, http) = CreateLoader("[]", 1);
        using (http)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => loader.Fetch(playlist, Substitute.For<IOperationProgress>()));

            await song.DidNotReceive().RemoveFromPlaylist(Arg.Any<Guid>());
        }
    }

    private static (PlaylistLoader Loader, PlaylistData Playlist, ISong Song, HttpClient Http) CreateLoader(
        string tracks, int trackCount)
    {
        var playlist = new PlaylistData
        {
            Id = Guid.NewGuid(),
            Name = "Playlist",
            Url = "https://soundcloud.com/artist/sets/playlist"
        };
        var state = new SongState { Playlists = [playlist.Id, Guid.NewGuid()] };
        var songs = Substitute.For<ISongsCollection>();
        var entries = new Dictionary<long, SongState> { [42L] = state };
        songs.GetEnumerator().Returns(_ => entries.AsEnumerable().GetEnumerator());

        var song = Substitute.For<ISong>();
        var orleans = Substitute.For<IOrleans>();
        orleans.Grains.GetGrain<ISong>(42L).Returns(song);

        var playlistJson = $$"""{"id":1,"kind":"playlist","track_count":{{trackCount}},"tracks":{{tracks}}}""";
        var http = new HttpClient(new SoundCloudHandler(playlistJson));
        var loader = new PlaylistLoader(
            orleans, new SoundCloudClient("test", http), Substitute.For<IPlaylistsCollection>(), songs,
            Substitute.For<IMetaDataCache>(), Substitute.For<IMediaStorage>(), Substitute.For<ISoundCloudSessionProbe>(),
            http, NullLogger<PlaylistLoader>.Instance);

        return (loader, playlist, song, http);
    }

    private sealed class SoundCloudHandler(string playlistJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = request.RequestUri?.AbsolutePath switch
            {
                "/resolve" => playlistJson,
                "/tracks" => "[]",
                _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
            };

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
