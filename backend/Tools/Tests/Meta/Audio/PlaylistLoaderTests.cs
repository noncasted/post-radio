using System.Net;
using FluentAssertions;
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
    [Fact]
    public async Task Fetch_YouTube_RejectsSoundCloudSyncWithoutChangingMembership()
    {
        var (loader, _, song, http) = CreateLoader("[]", 0);
        using (http)
        {
            var playlist = new PlaylistData { Id = YouTubePlaylist.Id, Name = "YouTube", Url = string.Empty };
            var result = await loader.Fetch(playlist, new OperationProgress());

            result.Success.Should().BeFalse();
            await song.DidNotReceive().RemoveFromPlaylist(Arg.Any<Guid>());
        }
    }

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

    [Fact]
    public async Task FetchAll_NewTrackInTwoPlaylists_MarksForLaterAnnouncement()
    {
        const string tracks = """[{"id":42,"kind":"track","title":"Test","duration":60000,"permalink_url":"https://soundcloud.com/artist/test"}]""";
        var (loader, _, song, http) = CreateLoader(tracks, 1, tracks);
        using (http)
        {
            var results = await loader.FetchAll(Substitute.For<IOperationProgress>());

            results.Should().HaveCount(2).And.OnlyContain(result => result.PlaylistId != YouTubePlaylist.Id);
            await song.Received(2).UpdateData(Arg.Is<SongData>(data => data.Id == 42), Arg.Any<Guid?>(), true);
        }
    }

    private static (PlaylistLoader Loader, PlaylistData Playlist, ISong Song, HttpClient Http) CreateLoader(
        string tracks, int trackCount, string resolvedTracks = "[]")
    {
        var playlist = new PlaylistData
        {
            Id = Guid.NewGuid(),
            Name = "Playlist",
            Url = "https://soundcloud.com/artist/sets/playlist"
        };
        var playlists = Substitute.For<IPlaylistsCollection>();
        var sources = new Dictionary<Guid, PlaylistState>
        {
            [YouTubePlaylist.Id] = new() { Name = "YouTube" },
            [playlist.Id] = new() { Name = "First", Url = playlist.Url },
            [Guid.NewGuid()] = new() { Name = "Second", Url = playlist.Url + "-2" }
        };
        playlists.GetEnumerator().Returns(_ => sources.AsEnumerable().GetEnumerator());
        var state = new SongState { Playlists = [playlist.Id, YouTubePlaylist.Id] };
        var songs = Substitute.For<ISongsCollection>();
        var entries = new Dictionary<long, SongState>();
        if (resolvedTracks == "[]")
            entries.Add(42L, state);
        songs.GetEnumerator().Returns(_ => entries.AsEnumerable().GetEnumerator());

        var song = Substitute.For<ISong>();
        var orleans = Substitute.For<IOrleans>();
        orleans.Grains.GetGrain<ISong>(42L).Returns(song);

        var playlistJson = $$"""{"id":1,"kind":"playlist","track_count":{{trackCount}},"tracks":{{tracks}}}""";
        var http = new HttpClient(new SoundCloudHandler(playlistJson, resolvedTracks));
        var loader = new PlaylistLoader(
            orleans, new SoundCloudClient("test", http), playlists, songs,
            Substitute.For<IMetaDataCache>(), Substitute.For<IMediaStorage>(), Substitute.For<ISoundCloudSessionProbe>(),
            http, NullLogger<PlaylistLoader>.Instance);

        return (loader, playlist, song, http);
    }

    private sealed class SoundCloudHandler(string playlistJson, string resolvedTracks) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = request.RequestUri?.AbsolutePath switch
            {
                "/resolve" => playlistJson,
                "/tracks" => resolvedTracks,
                _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
            };

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
