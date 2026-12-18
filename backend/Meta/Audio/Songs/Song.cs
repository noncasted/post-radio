using Common;
using Infrastructure;
using Infrastructure.State;
using Shared;
using Newtonsoft.Json;

namespace Meta.Audio;

public interface ISong : IGrainWithIntegerKey
{
    Task UpdateData(SongData data, Guid? playlistId = null, bool newlyFetched = false);
    Task<SongData> GetData();
    Task AddToPlaylist(Guid playlistId);
    Task RemoveFromPlaylist(Guid playlistId);
    Task SetLoaded(bool loaded);
    Task<Guid[]> CompleteDownload(TimeSpan? localDuration);
    Task SetAudioData(bool loaded, long? durationMs, bool isValid);
    Task SetValid(bool isValid);
    Task SetSnipped(bool isSnipped);
    Task<bool> TryLabelYandexMusic(long trackId, long durationMs);
    Task SetAudioSource(SongAudioSource source, string? youTubeUrl);
    Task<Guid[]> CompleteImport(TimeSpan? localDuration, SongAudioSource source, string? youTubeUrl);
}

[GenerateSerializer]
public class SongData
{
    [Id(0)] public required long Id { get; init; }
    [Id(1)] public required IReadOnlyList<Guid> Playlists { get; init; }
    [Id(2)] public required string Url { get; init; }
    [Id(3)] public required string Author { get; init; }
    [Id(4)] public required string Name { get; init; }
    [Id(5)] public required DateTime AddDate { get; init; }
    [Id(6)] public required bool IsLoaded { get; init; }
    [Id(7)] public long? DurationMs { get; init; }
    [Id(8)] public required bool IsValid { get; init; }

    // True when SoundCloud served only a snipped preview (policy SNIP) to the
    // current session. Unlike IsValid this is not a permanent verdict: the same
    // track becomes downloadable once the request runs under a session that is
    // allowed to stream it, so snipped tracks stay worth retrying.
    [Id(9)] public bool IsSnipped { get; init; }
    [Id(10)] public SongAudioSource AudioSource { get; init; }
    [Id(11)] public string YouTubeUrl { get; init; } = string.Empty;

    // True when audio was imported outside the SoundCloud loader (local client,
    // YouTube fallback, console upload). Load/redownload must not overwrite it.
    [Id(12)] public bool IsLoadingOverridden { get; init; }
    [Id(13)] public long? YandexMusicTrackId { get; init; }
}

[GenerateSerializer]
[GrainState(Table = "songs", State = "song", Lookup = "Song", Key = GrainKeyType.Integer)]
public class SongState : IDirectStateValue
{
    [Id(0)] public string Url { get; set; } = string.Empty;
    [Id(1)] public List<Guid> Playlists { get; set; } = new();
    [Id(2)] public string Author { get; set; } = string.Empty;
    [Id(3)] public string Name { get; set; } = string.Empty;
    [Id(4)] public DateTime AddDate { get; set; }
    [Id(5)] public bool IsLoaded { get; set; }
    [Id(6)] public long? DurationMs { get; set; }
    [Id(7)] public bool IsValid { get; set; } = true;
    [Id(8)] public bool IsSnipped { get; set; }
    [Id(9)] public SongAudioSource AudioSource { get; set; }
    [Id(10)] public string YouTubeUrl { get; set; } = string.Empty;
    [Id(11)] public bool IsLoadingOverridden { get; set; }

    [Id(12), JsonProperty] public bool PendingAnnouncement { get; private set; }

    [Id(13), JsonProperty] public long? YandexMusicTrackId { get; private set; }

    public int Version => 0;

    public bool TryLabelYandexMusic(long trackId, long durationMs)
    {
        if (trackId <= 0 || !IsLoadingOverridden || !IsLoaded || !IsValid || DurationMs != durationMs)
            return false;

        if (AudioSource is not (SongAudioSource.Unknown or SongAudioSource.YandexMusic)
            || (YandexMusicTrackId.HasValue && YandexMusicTrackId != trackId))
            return false;

        SetAudioSource(SongAudioSource.YandexMusic, null, trackId);
        return true;
    }

    public void SetAudioSource(SongAudioSource source, string? youTubeUrl, long? yandexMusicTrackId = null)
    {
        AudioSource = source;
        YandexMusicTrackId = source == SongAudioSource.YandexMusic ? yandexMusicTrackId : null;
        YouTubeUrl = source == SongAudioSource.YouTube
            ? SongAudioSourceParser.NormalizeYouTubeUrl(youTubeUrl)
            : string.Empty;
    }

    public void MarkNewTrack() => PendingAnnouncement = true;

    public Guid[] CompleteDownload(TimeSpan? localDuration) =>
        CompleteAudio(localDuration, SongAudioSource.SoundCloud, null, imported: false);

    public Guid[] CompleteImport(TimeSpan? localDuration, SongAudioSource source, string? youTubeUrl) =>
        CompleteAudio(localDuration, source, youTubeUrl, imported: true);

    private Guid[] CompleteAudio(TimeSpan? localDuration, SongAudioSource source, string? youTubeUrl, bool imported)
    {
        IsLoaded = true;
        DurationMs = PlaylistLoader.ToDurationMs(localDuration);
        IsValid = AudioTrackValidation.IsValidLocalDuration(localDuration);
        if (!imported || IsValid)
            IsSnipped = false;
        SetAudioSource(source, youTubeUrl);
        if (imported)
            IsLoadingOverridden = true;

        if (!PendingAnnouncement || !IsValid || localDuration <= AudioTrackValidation.MinimumPlayableDuration)
            return [];

        PendingAnnouncement = false;
        return Playlists.ToArray();
    }
}

public class Song : Grain, ISong
{
    public Song(
        [State] State<SongState> state,
        IStateCollection<long, SongState> collection)
    {
        _state = state;
        _collection = collection;
    }

    private readonly State<SongState> _state;
    private readonly IStateCollection<long, SongState> _collection;

    public async Task UpdateData(SongData data, Guid? playlistId = null, bool newlyFetched = false)
    {
        var updated = await _state.Update(s => {
            if (newlyFetched && s.AddDate == default)
                s.MarkNewTrack();

            s.Url = data.Url;
            s.Author = data.Author;
            s.Name = data.Name;
            if (playlistId is { } id && !s.Playlists.Contains(id))
            {
                s.Playlists.Add(id);
                s.AddDate = data.AddDate;
            }
            s.IsLoaded = data.IsLoaded;
            s.DurationMs = data.DurationMs;
            s.IsValid = data.IsValid;
            s.IsSnipped = data.IsSnipped;
            s.SetAudioSource(data.AudioSource, data.YouTubeUrl, data.YandexMusicTrackId);
            s.IsLoadingOverridden = data.IsLoadingOverridden;
        });

        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }

    public async Task<SongData> GetData()
    {
        var state = await _state.ReadValue();

        return new SongData
        {
            Id = this.GetPrimaryKeyLong(),
            Url = state.Url,
            Author = state.Author,
            Name = state.Name,
            Playlists = state.Playlists,
            AddDate = state.AddDate,
            IsLoaded = state.IsLoaded,
            DurationMs = state.DurationMs,
            IsValid = state.IsValid,
            IsSnipped = state.IsSnipped,
            AudioSource = state.AudioSource,
            YandexMusicTrackId = state.YandexMusicTrackId,
            YouTubeUrl = state.YouTubeUrl,
            IsLoadingOverridden = state.IsLoadingOverridden
        };
    }

    public async Task SetLoaded(bool loaded)
    {
        var updated = await _state.Update(s => s.IsLoaded = loaded);
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }

    public async Task<Guid[]> CompleteDownload(TimeSpan? localDuration)
    {
        Guid[] memberships = [];
        var updated = await _state.Update(s => { memberships = s.CompleteDownload(localDuration); });
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
        return memberships;
    }

    public async Task SetAudioData(bool loaded, long? durationMs, bool isValid)
    {
        var updated = await _state.Update(s => {
            s.IsLoaded = loaded;
            s.DurationMs = durationMs;
            s.IsValid = isValid;
        });
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }

    public async Task SetValid(bool isValid)
    {
        var updated = await _state.Update(s => {
            s.IsValid = isValid;
        });
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }

    public async Task SetSnipped(bool isSnipped)
    {
        var updated = await _state.Update(s => {
            s.IsSnipped = isSnipped;
        });
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }

    public async Task<bool> TryLabelYandexMusic(long trackId, long durationMs)
    {
        var applied = false;
        var updated = await _state.Update(s => { applied = s.TryLabelYandexMusic(trackId, durationMs); });
        if (applied)
            await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);

        return applied;
    }

    public async Task SetAudioSource(SongAudioSource source, string? youTubeUrl)
    {
        var updated = await _state.Update(s => s.SetAudioSource(source, youTubeUrl));
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }

    public async Task<Guid[]> CompleteImport(TimeSpan? localDuration, SongAudioSource source, string? youTubeUrl)
    {
        Guid[] memberships = [];
        var updated = await _state.Update(s => { memberships = s.CompleteImport(localDuration, source, youTubeUrl); });
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
        return memberships;
    }

    public async Task AddToPlaylist(Guid playlistId)
    {
        var updated = await _state.Update(s => {
            if (s.Playlists.Contains(playlistId))
                return;

            s.Playlists.Add(playlistId);
            if (playlistId != YouTubePlaylist.Id)
                s.AddDate = DateTime.UtcNow;
        });

        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }

    public async Task RemoveFromPlaylist(Guid playlistId)
    {
        var updated = await _state.Update(s => s.Playlists.Remove(playlistId));
        await _collection.OnUpdated(this.GetPrimaryKeyLong(), updated);
    }
}
