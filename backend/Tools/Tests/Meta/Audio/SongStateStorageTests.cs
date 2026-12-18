using FluentAssertions;
using Infrastructure.State;
using Meta.Audio;
using Newtonsoft.Json.Linq;
using Tests.Fixtures;
using Xunit;

namespace Tests.Meta.Audio;

// SongState.IsValid defaults to true, so a false that the serializer leaves out reads back as true: the old
// serializer (DefaultValueHandling.Ignore) lost every invalid mark that way. The state must keep the key and the value.
[Collection(nameof(OrleansIntegrationCollection))]
public class SongStateStorageTests(OrleansTestClusterFixture fixture)
    : IntegrationTestBase<OrleansTestClusterFixture>(fixture)
{
    [Fact]
    public void Serializer_InvalidSong_WritesIsValidFalse()
    {
        var serializer = GetSiloService<IStateSerializer>();

        var json = serializer.Serialize(new SongState { IsValid = false });

        JObject.Parse(json).Value<bool?>(nameof(SongState.IsValid)).Should().BeFalse(
            "a missing key would read back as the initializer value true");
        serializer.Deserialize<SongState>(json).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task SetValid_False_StoredAsFalse()
    {
        const long songId = 42;
        var song = GrainFactory.GetGrain<ISong>(songId);

        await song.SetValid(false);

        var identity = SongIdentity(songId);
        var raw = await Storage.ReadRawJson(identity);
        JObject.Parse(raw).Value<bool?>(nameof(SongState.IsValid)).Should().BeFalse();
        (await Storage.Read<SongState>(identity)).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task SetValid_FalseThenTrue_StoredAsTrue()
    {
        const long songId = 43;
        var song = GrainFactory.GetGrain<ISong>(songId);

        await song.SetValid(false);
        await song.SetValid(true);

        (await Storage.Read<SongState>(SongIdentity(songId))).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateData_StalePlaylistList_KeepsRemovedMembershipOutOfStorage()
    {
        const long songId = 44;
        var removedPlaylist = Guid.NewGuid();
        var keptPlaylist = Guid.NewGuid();
        var song = GrainFactory.GetGrain<ISong>(songId);
        await song.AddToPlaylist(removedPlaylist);
        await song.AddToPlaylist(keptPlaylist);

        var staleData = await song.GetData();
        await song.RemoveFromPlaylist(removedPlaylist);
        await song.UpdateData(staleData, keptPlaylist);

        var stored = await Storage.Read<SongState>(SongIdentity(songId));
        stored.Playlists.Should().Equal(keptPlaylist);
    }

    [Fact]
    public async Task CompleteDownload_NewSong_PersistsPendingFlagAndReturnsBothPlaylistsOnce()
    {
        const long id = 45;
        var song = GrainFactory.GetGrain<ISong>(id);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var data = SongMetadataMerge.MergeFetchedNew(id, null, first, "url", "author", "title", null, DateTime.UtcNow);
        await song.UpdateData(data, first, newlyFetched: true);
        await song.UpdateData(data, second);
        (await Storage.Read<SongState>(SongIdentity(id))).PendingAnnouncement.Should().BeTrue();

        (await song.CompleteDownload(TimeSpan.FromSeconds(30))).Should().BeEmpty();
        (await song.CompleteDownload(TimeSpan.FromMinutes(2))).Should().BeEquivalentTo([first, second]);
        (await Storage.Read<SongState>(SongIdentity(id))).PendingAnnouncement.Should().BeFalse();
        (await song.CompleteDownload(TimeSpan.FromMinutes(2))).Should().BeEmpty();
    }

    [Fact]
    public async Task CompleteImport_YouTubeAfterFailedDownload_AnnouncesOnceAndLocksAudio()
    {
        const long id = 46;
        var song = GrainFactory.GetGrain<ISong>(id);
        var playlist = Guid.NewGuid();
        var data = SongMetadataMerge.MergeFetchedNew(id, null, playlist, "url", "author", "title", null, DateTime.UtcNow);
        await song.UpdateData(data, playlist, newlyFetched: true);
        await song.SetValid(false);
        await song.SetSnipped(true);

        (await song.CompleteImport(TimeSpan.FromSeconds(31), SongAudioSource.YouTube, "abcdefghijk")).Should().BeEmpty();
        (await song.CompleteImport(TimeSpan.FromSeconds(105), SongAudioSource.YouTube, "abcdefghijk")).Should().Equal(playlist);
        (await song.CompleteImport(TimeSpan.FromSeconds(105), SongAudioSource.YouTube, "abcdefghijk")).Should().BeEmpty();

        var state = await Storage.Read<SongState>(SongIdentity(id));
        state.IsLoadingOverridden.Should().BeTrue();
        state.PendingAnnouncement.Should().BeFalse();
        state.IsValid.Should().BeTrue();
        state.IsSnipped.Should().BeFalse();
        state.AudioSource.Should().Be(SongAudioSource.YouTube);
        state.YouTubeUrl.Should().Be("https://www.youtube.com/watch?v=abcdefghijk");
    }

    [Fact]
    public async Task LabelYandexMusic_OnlyMatchesImportedAudioAndPreservesMembership()
    {
        const long id = 47;
        var song = GrainFactory.GetGrain<ISong>(id);
        var playlist = Guid.NewGuid();
        await song.AddToPlaylist(playlist);
        await song.CompleteDownload(TimeSpan.FromSeconds(125));
        (await song.TryLabelYandexMusic(123, 125000)).Should().BeFalse();

        await song.CompleteImport(TimeSpan.FromSeconds(125), SongAudioSource.Unknown, null);
        (await song.TryLabelYandexMusic(123, 124000)).Should().BeFalse();
        (await song.TryLabelYandexMusic(123, 125000)).Should().BeTrue();
        (await song.TryLabelYandexMusic(123, 125000)).Should().BeTrue();
        (await song.TryLabelYandexMusic(456, 125000)).Should().BeFalse();

        var state = await Storage.Read<SongState>(SongIdentity(id));
        state.AudioSource.Should().Be(SongAudioSource.YandexMusic);
        state.YandexMusicTrackId.Should().Be(123);
        state.Playlists.Should().Equal(playlist);
        state.IsLoadingOverridden.Should().BeTrue();
        state.PendingAnnouncement.Should().BeFalse();
        (await song.GetData()).YandexMusicTrackId.Should().Be(123);

        await song.CompleteImport(TimeSpan.FromSeconds(125), SongAudioSource.YouTube, "abcdefghijk");
        (await song.TryLabelYandexMusic(123, 125000)).Should().BeFalse();
        (await song.GetData()).YandexMusicTrackId.Should().BeNull();
    }

    [Fact]
    public async Task YouTubeMembership_Toggle_PreservesDateSourceAndOtherPlaylists()
    {
        const long id = 48;
        var original = Guid.NewGuid();
        var song = GrainFactory.GetGrain<ISong>(id);
        var added = DateTime.UnixEpoch.AddDays(1);
        var data = SongMetadataMerge.MergeFetchedNew(id, null, original, "url", "author", "title", null, added);
        await song.UpdateData(data, original);
        await song.CompleteDownload(TimeSpan.FromMinutes(2));

        await song.AddToPlaylist(YouTubePlaylist.Id);
        await song.AddToPlaylist(YouTubePlaylist.Id);

        var selected = await Storage.Read<SongState>(SongIdentity(id));
        selected.Playlists.Should().Equal(original, YouTubePlaylist.Id);
        selected.AddDate.Should().Be(added);
        selected.AudioSource.Should().Be(SongAudioSource.SoundCloud);

        await song.RemoveFromPlaylist(YouTubePlaylist.Id);
        var removed = await Storage.Read<SongState>(SongIdentity(id));
        removed.Playlists.Should().Equal(original);
        removed.AddDate.Should().Be(added);
    }

    private DirectStorage Storage => GetSiloService<DirectStorage>();

    private StateIdentity SongIdentity(long songId)
    {
        var info = GetSiloService<IGrainStatesRegistry>().Get<SongState>();

        return new StateIdentity { Key = songId, Type = info.Name, TableName = info.TableName, Extension = null };
    }
}
