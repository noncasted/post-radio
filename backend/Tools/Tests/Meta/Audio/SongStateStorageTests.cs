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

    private DirectStorage Storage => GetSiloService<DirectStorage>();

    private StateIdentity SongIdentity(long songId)
    {
        var info = GetSiloService<IGrainStatesRegistry>().Get<SongState>();

        return new StateIdentity { Key = songId, Type = info.Name, TableName = info.TableName, Extension = null };
    }
}
