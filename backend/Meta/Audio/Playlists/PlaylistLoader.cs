using System.Text.Json;
using Common;
using Common.Extensions;
using Infrastructure;
using Microsoft.Extensions.Logging;
using SoundCloudExplode;
using SoundCloudExplode.Exceptions;
using SoundCloudExplode.Tracks;
using Meta.Operations;
using Meta.Media;

namespace Meta.Audio;

public interface IPlaylistLoader
{
    Task<TrackCheck> Check(string? input, CancellationToken cancellationToken);
    Task<PlaylistSyncResult> Fetch(PlaylistData playlist, IOperationProgress progress);
    Task<IReadOnlyList<PlaylistSyncResult>> FetchAll(IOperationProgress progress);
    Task<PlaylistLoadResult> Load(PlaylistData playlist, IOperationProgress progress);
    Task<PlaylistLoadResult> LoadAll(IOperationProgress progress);
    Task<SongDownloadResult> DownloadSong(long id, SongState state, Track? track = null, CancellationToken cancellationToken = default);
    Task<SongImportResult> ImportAudio(
        long id,
        Stream stream,
        SongAudioSource source = SongAudioSource.Unknown,
        string? youTubeUrl = null,
        CancellationToken cancellationToken = default);
}

public sealed record SongDownloadResult(long? SoundCloudDurationMs, TimeSpan? LocalDuration);

public sealed record SongImportResult(
    long Id,
    string Author,
    string Name,
    long? DurationMs,
    bool IsValid,
    SongAudioSource AudioSource,
    string YouTubeUrl,
    bool IsLoadingOverridden,
    Guid[] AnnouncementPlaylists);

public partial class PlaylistLoader : IPlaylistLoader
{
    public PlaylistLoader(
        IOrleans orleans,
        SoundCloudClient soundCloud,
        IPlaylistsCollection playlists,
        ISongsCollection songs,
        IMetaDataCache metadataCache,
        IMediaStorage mediaStorage,
        ISoundCloudSessionProbe sessionProbe,
        HttpClient http,
        ILogger<PlaylistLoader> logger)
    {
        _orleans = orleans;
        _soundCloud = soundCloud;
        _playlists = playlists;
        _songs = songs;
        _metadataCache = metadataCache;
        _mediaStorage = mediaStorage;
        _sessionProbe = sessionProbe;
        _http = http;
        _logger = logger;
    }

    private static readonly TimeSpan DurationTolerance = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _fetchLock = new(1, 1);
    private readonly HttpClient _http;
    private readonly ILogger<PlaylistLoader> _logger;
    private readonly IMediaStorage _mediaStorage;
    private readonly IMetaDataCache _metadataCache;
    private readonly IOrleans _orleans;
    private readonly IPlaylistsCollection _playlists;
    private readonly ISongsCollection _songs;
    private readonly ISoundCloudSessionProbe _sessionProbe;
    private readonly SoundCloudClient _soundCloud;

    public async Task<PlaylistSyncResult> Fetch(PlaylistData playlist, IOperationProgress progress)
    {
        if (playlist.Id == YouTubePlaylist.Id)
        {
            progress.Log("The YouTube playlist is managed manually.");
            progress.SetStatus(OperationStatus.Failed);
            return new PlaylistSyncResult(playlist.Id, playlist.Name, false, [], [], []);
        }

        progress.SetStatus(OperationStatus.InProgress);

        await MarkInvalidShortTracks(
            progress,
            state => state.Playlists.Contains(playlist.Id));

        var result = await FetchPlaylist(playlist, progress);
        progress.SetStatus(OperationStatus.Success);
        return result;
    }

    public async Task<IReadOnlyList<PlaylistSyncResult>> FetchAll(IOperationProgress progress)
    {
        progress.SetStatus(OperationStatus.InProgress);
        await MarkInvalidShortTracks(progress, _ => true);

        progress.Log("Scanning all playlists for tracks...");

        var playlists = _playlists
                        .Where(kv => kv.Key != YouTubePlaylist.Id)
                        .Select(kv => new PlaylistData
                        {
                            Id = kv.Key,
                            Url = kv.Value.Url,
                            Name = kv.Value.Name
                        })
                        .ToList();

        progress.Log($"Found {playlists.Count} playlist(s).");
        progress.SetProgress(0f);

        var results = new List<PlaylistSyncResult>();
        var fetched = 0;
        var failed = 0;

        for (var i = 0; i < playlists.Count; i++)
        {
            var playlist = playlists[i];
            var playlistName = string.IsNullOrWhiteSpace(playlist.Name) ? playlist.Url : playlist.Name;

            try
            {
                progress.Log($"Fetching {i + 1} / {playlists.Count}: {playlistName}");
                results.Add(await FetchPlaylist(playlist, progress));
                fetched++;
            }
            catch (Exception e)
            {
                failed++;
                results.Add(new PlaylistSyncResult(playlist.Id, playlist.Name, false, [], [], []));

                _logger.LogError(e,
                    "[Audio] [Songs] Failed to fetch playlist {PlaylistId} ({PlaylistName})",
                    playlist.Id,
                    playlistName);
                progress.Log($"Failed {i + 1} / {playlists.Count}: {playlistName}: {e.Message}");
            }

            progress.SetProgress((i + 1) / (float)Math.Max(1, playlists.Count));
        }

        progress.Log($"Fetch complete: {fetched} playlist(s), {failed} failed.");
        progress.SetStatus(OperationStatus.Success);
        return results;
    }

    public async Task<PlaylistLoadResult> Load(PlaylistData playlist, IOperationProgress progress)
    {
        progress.SetStatus(OperationStatus.InProgress);
        progress.Log("Scanning playlist for songs that are not playable...");

        var pending = _songs
                      .Where(kv => kv.Value.Playlists.Contains(playlist.Id) && IsLoadCandidate(kv.Value))
                      .Select(kv => (Id: kv.Key, State: kv.Value))
                      .ToList();

        progress.Log($"Found {pending.Count} song(s) to download: {DescribeCandidates(pending)}.");
        return await LoadPending(pending,
            progress,
            (state, e) => _logger.LogError(e,
                "[Audio] [Playlist] Failed to download {Author} - {Name} (playlist {PlaylistId})",
                state.Author, state.Name, playlist.Id));
    }

    public async Task<PlaylistLoadResult> LoadAll(IOperationProgress progress)
    {
        progress.SetStatus(OperationStatus.InProgress);
        progress.Log("Scanning all songs for audio that is not playable...");

        var pending = _songs
                      .Where(kv => IsLoadCandidate(kv.Value))
                      .Select(kv => (Id: kv.Key, State: kv.Value))
                      .ToList();

        progress.Log($"Found {pending.Count} song(s) to download: {DescribeCandidates(pending)}.");
        return await LoadPending(pending,
            progress,
            (state, e) => _logger.LogError(e,
                "[Audio] [Songs] Failed to download {Author} - {Name}", state.Author, state.Name));
    }

    public async Task<SongDownloadResult> DownloadSong(
        long id,
        SongState state,
        Track? track = null,
        CancellationToken cancellationToken = default)
    {
        if (IsLoadingOverridden(id, state))
            throw new SongLoadingOverriddenException(id);

        _logger.LogInformation("[Audio] Downloading {Author} {Name}", state.Author, state.Name);

        track ??= await _soundCloud.Tracks.GetAsync(state.Url, cancellationToken)
                  ?? throw new InvalidOperationException($"SoundCloud track not found: {state.Url}");

        _logger.LogInformation(
            "[Audio] Download source for {SongId} {Author} - {Name}: {TranscodingAvailability}",
            id,
            state.Author,
            state.Name,
            FormatTranscodingAvailability(track));

        using var response = await OpenAudio(track, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await _mediaStorage.SaveAudio(id, stream, cancellationToken);

        var localDuration = await AudioDurationReader.TryReadDuration(_mediaStorage.GetAudioPath(id), cancellationToken);
        return new SongDownloadResult(GetTrackDurationMs(track), localDuration);
    }

    public async Task<SongImportResult> ImportAudio(
        long id,
        Stream stream,
        SongAudioSource source = SongAudioSource.Unknown,
        string? youTubeUrl = null,
        CancellationToken cancellationToken = default)
    {
        if (!_songs.TryGetValue(id, out var state))
            throw new InvalidOperationException($"Song {id} is not in the collection");

        if (source == SongAudioSource.YouTube
            && string.IsNullOrWhiteSpace(SongAudioSourceParser.NormalizeYouTubeUrl(youTubeUrl)))
        {
            throw new InvalidOperationException("YouTube import requires a youtube video url.");
        }

        await _mediaStorage.SaveAudio(id, stream, cancellationToken);

        var localDuration = await AudioDurationReader.TryReadDuration(_mediaStorage.GetAudioPath(id), cancellationToken);
        var durationMs = ToDurationMs(localDuration);
        var isValid = AudioTrackValidation.IsValidLocalDuration(localDuration);
        var grain = _orleans.GetGrain<ISong>(id);

        var memberships = await grain.CompleteImport(localDuration, source, youTubeUrl);

        _logger.LogInformation(
            "[Audio] Imported {SongId} {Author} - {Name}: duration={Duration}, valid={IsValid}, source={Source}, loadingOverridden=true",
            id,
            state.Author,
            state.Name,
            FormatDuration(localDuration),
            isValid,
            source);

        return new SongImportResult(
            id,
            state.Author,
            state.Name,
            durationMs,
            isValid,
            source,
            source == SongAudioSource.YouTube
                ? SongAudioSourceParser.NormalizeYouTubeUrl(youTubeUrl)
                : string.Empty,
            true,
            memberships);
    }

    public static long? ToDurationMs(TimeSpan? duration)
    {
        return duration.HasValue
            ? (long)Math.Round(duration.Value.TotalMilliseconds)
            : null;
    }

    public static long? GetTrackDurationMs(Track? track)
    {
        if (track == null)
            return null;

        return track.FullDuration is > 0
            ? track.FullDuration
            : track.Duration is > 0
                ? track.Duration
                : null;
    }

    private async Task<PlaylistSyncResult> FetchPlaylist(PlaylistData playlist, IOperationProgress progress)
    {
        await _fetchLock.WaitAsync();

        try
        {
            return await SyncPlaylist(playlist, progress);
        }
        finally
        {
            _fetchLock.Release();
        }
    }

    private async Task<PlaylistSyncResult> SyncPlaylist(PlaylistData playlist, IOperationProgress progress)
    {
        progress.Log("Fetching playlist tracks...");

        var tracks = new List<Track>();

        await foreach (var track in _soundCloud.Playlists.GetTracksAsync(playlist.Url))
            tracks.Add(track);

        progress.Log($"Received {tracks.Count} tracks from playlist.");

        var toRemove = await FindRemovedSongs(playlist, tracks);
        var toCreate = new List<SongData>();
        var toUpdate = new List<SongData>();

        foreach (var track in tracks)
        {
            var author = track.PublisherMetadata is { Artist: not null }
                ? track.PublisherMetadata.Artist
                : string.Empty;
            var name = track.Title ?? string.Empty;
            var url = track.PermalinkUrl?.ToString() ?? string.Empty;
            var localDuration = await ReadLocalDuration(track.Id);
            _metadataCache.TryGet(track.Id, out var cached);

            if (_songs.TryGetValue(track.Id, out var existing))
            {
                var merged = SongMetadataMerge.MergeFetchedExisting(
                    track.Id,
                    existing,
                    cached,
                    playlist.Id,
                    url,
                    author,
                    name,
                    localDuration,
                    DateTime.UtcNow);

                if (SongMetadataMerge.HasChanges(existing, merged))
                    toUpdate.Add(merged);

                continue;
            }

            toCreate.Add(SongMetadataMerge.MergeFetchedNew(
                track.Id,
                cached,
                playlist.Id,
                url,
                author,
                name,
                localDuration,
                DateTime.UtcNow));
        }

        progress.Log($"Creating {toCreate.Count} new song grains...");
        progress.SetProgress(0f);

        for (var i = 0; i < toCreate.Count; i++)
        {
            var data = toCreate[i];
            var grain = _orleans.GetGrain<ISong>(data.Id);
            await grain.UpdateData(data, playlist.Id, newlyFetched: true);

            progress.SetProgress(i / (float)Math.Max(1, toCreate.Count));
            progress.Log($"Created {i + 1} / {toCreate.Count}: {data.Author} - {data.Name}");
        }

        progress.Log($"Updating {toUpdate.Count} existing song grains...");
        progress.SetProgress(0f);

        for (var i = 0; i < toUpdate.Count; i++)
        {
            var data = toUpdate[i];
            var grain = _orleans.GetGrain<ISong>(data.Id);
            await grain.UpdateData(data, playlist.Id);

            progress.SetProgress(i / (float)Math.Max(1, toUpdate.Count));
            progress.Log($"Updated {i + 1} / {toUpdate.Count}: {data.Author} - {data.Name} (valid={data.IsValid})");
        }

        foreach (var id in toRemove)
            await _orleans.GetGrain<ISong>(id).RemoveFromPlaylist(playlist.Id);

        progress.Log($"Fetch complete: {toCreate.Count} new, {toUpdate.Count} updated, {toRemove.Length} removed from playlist.");
        return new PlaylistSyncResult(playlist.Id, playlist.Name, true, toCreate.Select(t => t.Id).ToArray(),
            toUpdate.Select(t => t.Id).ToArray(), toRemove);
    }

    private async Task<long[]> FindRemovedSongs(PlaylistData playlist, IReadOnlyList<Track> tracks)
    {
        var fetchedIds = tracks.Select(track => track.Id).ToHashSet();
        var missingIds = _songs
                         .Where(kv => kv.Value.Playlists.Contains(playlist.Id) && !fetchedIds.Contains(kv.Key))
                         .Select(kv => kv.Key)
                         .ToArray();

        if (missingIds.Length == 0)
            return [];

        var source = await _soundCloud.Playlists.GetAsync(playlist.Url);
        if (source is not { Id: > 0, Tracks: { } sourceTracks }
            || source.TrackCount != sourceTracks.Count
            || sourceTracks.Any(track => track.Id <= 0))
        {
            throw new InvalidOperationException("SoundCloud returned an incomplete playlist track list.");
        }

        var sourceIds = sourceTracks.Select(track => track.Id).ToHashSet();
        return missingIds.Where(id => !sourceIds.Contains(id)).ToArray();
    }

    private async Task<PlaylistLoadResult> LoadPending(
        IReadOnlyList<(long Id, SongState State)> pending,
        IOperationProgress progress,
        Action<SongState, Exception> logError)
    {
        progress.SetProgress(0f);

        if (pending.Count > 0)
            await LogSessionInfo(pending[0].Id, progress);

        var additions = new PlaylistLoadResult();
        var downloaded = 0;
        var invalid = 0;
        var failed = 0;
        var snipped = 0;

        for (var i = 0; i < pending.Count; i++)
        {
            var (id, state) = pending[i];

            try
            {
                if (IsLoadingOverridden(id, state))
                    throw new SongLoadingOverriddenException(id);

                var result = await DownloadSong(id, state);
                var isValid = AudioTrackValidation.IsValidLocalDuration(result.LocalDuration);
                var memberships = await _orleans.GetGrain<ISong>(id).CompleteDownload(result.LocalDuration);
                foreach (var playlistId in memberships)
                {
                    if (_playlists.TryGetValue(playlistId, out var playlist))
                        additions.Add(id, playlistId, playlist.Name, state.Author, state.Name);
                }

                additions.Record(id, state, isValid ? "loaded" : "invalid", ToDurationMs(result.LocalDuration));
                if (!isValid)
                {
                    invalid++;
                    progress.Log($"Invalid short audio {i + 1} / {pending.Count}: {state.Author} - {state.Name} ({FormatDuration(result.LocalDuration)}). Marked invalid.");
                }
                else
                {
                    downloaded++;
                    progress.Log($"Loaded {i + 1} / {pending.Count}: {state.Author} - {state.Name}");
                }
            }
            catch (SongLoadingOverriddenException)
            {
                additions.Record(id, state, "overridden");
                progress.Log(
                    $"Skipped {i + 1} / {pending.Count}: {state.Author} - {state.Name}. Loading overridden; local audio kept.");
            }
            catch (SoundCloudSnippedTrackException e)
            {
                additions.Record(id, state, "preview");
                snipped++;

                await _orleans.GetGrain<ISong>(id).SetValid(false);
                await _orleans.GetGrain<ISong>(id).SetSnipped(true);
                _logger.LogWarning(
                    "[Audio] [Songs] SoundCloud served a preview only for {Author} - {Name}: {Policy}; {Diagnostics}",
                    state.Author, state.Name, e.Policy, e.Diagnostics);
                progress.Log($"Snipped {i + 1} / {pending.Count}: {state.Author} - {state.Name} ({e.Policy}). Preview only for this session; kept as retry candidate.");
            }
            catch (TrackUnavailableException)
            {
                additions.Record(id, state, "unavailable");
                failed++;
                await _orleans.GetGrain<ISong>(id).SetValid(false);
                progress.Log($"Unavailable {i + 1} / {pending.Count}: {state.Author} - {state.Name}. Marked invalid.");
            }
            catch (Exception e)
            {
                additions.Record(id, state, "failed");
                failed++;

                logError(state, e);
                await _orleans.GetGrain<ISong>(id).SetValid(false);
                progress.Log($"Failed {i + 1} / {pending.Count}: {state.Author} - {state.Name}: {e.Message}. Marked invalid.");
            }

            progress.SetProgress((i + 1) / (float)Math.Max(1, pending.Count));
        }

        progress.Log($"Load complete: {downloaded} downloaded, {invalid} invalid, {snipped} snipped, {failed} failed.");

        if (snipped > 0)
            progress.Log($"{snipped} track(s) returned a preview only. SoundCloud restricts them for the current session, not permanently: set Audio:SoundCloudAuthorization (an \"OAuth <token>\" header from an account allowed to stream them) and/or Audio:Socks5Proxy, then retry.");

        progress.SetStatus(OperationStatus.Success);
        return additions;
    }

    private async Task MarkInvalidShortTracks(
        IOperationProgress progress,
        Func<SongState, bool> filter)
    {
        var candidates = _songs
                         .Where(kv => kv.Value.IsValid && filter(kv.Value))
                         .Select(kv => (Id: kv.Key, State: kv.Value))
                         .ToList();

        if (candidates.Count == 0)
            return;

        progress.Log($"Checking {candidates.Count} currently valid track(s) for short audio...");

        var markedInvalid = 0;
        var refreshed = 0;

        foreach (var (id, state) in candidates)
        {
            if (!state.IsLoaded)
            {
                if (AudioTrackValidation.IsValidLocalDurationMs(state.DurationMs))
                    continue;

                if (!state.DurationMs.HasValue)
                    continue;

                await _orleans.GetGrain<ISong>(id).SetValid(false);
                markedInvalid++;
                progress.Log($"Marked invalid short metadata: {FormatLabel(id, state)} ({FormatDuration(state.DurationMs)} < {FormatDuration(AudioTrackValidation.MinimumPlayableDuration)}).");
                continue;
            }

            var localDuration = await ReadLocalDuration(id);
            var durationMs = ToDurationMs(localDuration);
            var isValid = AudioTrackValidation.IsValidLocalDuration(localDuration);

            if (isValid)
            {
                if (state.DurationMs != durationMs)
                {
                    await _orleans.GetGrain<ISong>(id).SetAudioData(true, durationMs, true);
                    refreshed++;
                }

                continue;
            }

            await _orleans.GetGrain<ISong>(id).SetAudioData(true, durationMs, false);
            markedInvalid++;
            progress.Log($"Marked invalid loaded audio: {FormatLabel(id, state)} ({FormatDuration(localDuration)} < {FormatDuration(AudioTrackValidation.MinimumPlayableDuration)}).");
        }

        if (markedInvalid > 0 || refreshed > 0)
            progress.Log($"Short audio validation complete: {markedInvalid} invalid, {refreshed} duration(s) refreshed.");
    }

    private bool IsLoadingOverridden(long id, SongState state)
    {
        if (state.IsLoadingOverridden)
            return true;

        return _songs.TryGetValue(id, out var live) && live.IsLoadingOverridden;
    }

    private static bool IsLoadCandidate(SongState state)
    {
        return AudioTrackValidation.IsLoadCandidate(
            state.IsLoaded,
            state.IsValid,
            state.DurationMs,
            state.IsLoadingOverridden);
    }

    private static string DescribeCandidates(IReadOnlyList<(long Id, SongState State)> pending)
    {
        var neverLoaded = pending.Count(p => !p.State.IsLoaded);
        var tooShort = pending.Count(p => p.State.IsLoaded
                                          && !AudioTrackValidation.IsValidLocalDurationMs(p.State.DurationMs));
        var invalid = pending.Count(p => p.State.IsLoaded
                                         && !p.State.IsValid
                                         && AudioTrackValidation.IsValidLocalDurationMs(p.State.DurationMs));

        return $"{neverLoaded} never loaded, {tooShort} stored below {FormatDuration(AudioTrackValidation.MinimumPlayableDuration)}, {invalid} marked invalid";
    }

    // Logged once per run so a scan result can be read against the session it
    // ran under: the same track downloads or comes back as a preview depending
    // on whether SoundCloud sees an authorized session.
    private async Task LogSessionInfo(long probeTrackId, IOperationProgress progress)
    {
        var session = await _sessionProbe.Describe(probeTrackId);

        _logger.LogInformation("[Audio] [Session] SoundCloud session: {Session}", session);
        progress.Log($"SoundCloud session: {session}");
    }

    private async Task<TimeSpan?> ReadLocalDuration(long id, CancellationToken cancellationToken = default)
    {
        return await AudioDurationReader.TryReadDuration(_mediaStorage.GetAudioPath(id), cancellationToken);
    }

    private static string FormatLabel(long id, SongState state)
    {
        var author = string.IsNullOrWhiteSpace(state.Author) ? "Unknown" : state.Author;
        var name = string.IsNullOrWhiteSpace(state.Name) ? "Untitled" : state.Name;
        return $"{author} - {name} #{id}";
    }

    private static string FormatDuration(long? durationMs)
    {
        return durationMs.HasValue
            ? FormatDuration(TimeSpan.FromMilliseconds(durationMs.Value))
            : FormatDuration((TimeSpan?)null);
    }

    private static string FormatDuration(TimeSpan duration) => FormatDuration((TimeSpan?)duration);

    private static string FormatDuration(TimeSpan? duration)
    {
        if (!duration.HasValue)
            return "missing";

        return duration.Value.TotalHours >= 1
            ? duration.Value.ToString(@"h\:mm\:ss")
            : duration.Value.ToString(@"m\:ss");
    }

    private async Task<string?> GetDownloadUrlAsync(Track track, CancellationToken cancellationToken)
    {
        var transcoding = SelectProgressiveTranscoding(track);
        if (transcoding == null)
        {
            // A snipped track is restricted for this session rather than broken,
            // so it is reported separately and stays a retry candidate.
            if (SoundCloudTrackPolicy.IsSnippedTrack(track))
                throw new SoundCloudSnippedTrackException(
                    SoundCloudTrackPolicy.Describe(track),
                    FormatTranscodingAvailability(track));

            throw new TrackUnavailableException(
                $"No non-snipped progressive transcodings found ({FormatTranscodingAvailability(track)})");
        }

        if (transcoding.Url == null)
            return null;

        var uri = new UriBuilder(transcoding.Url)
        {
            Query = "client_id=" + Uri.EscapeDataString(_soundCloud.ClientId)
        }.Uri;

        using var response = await _http.GetAsync(uri, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Response status code does not indicate success: {(int)response.StatusCode} ({response.StatusCode}).");

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("url", out var urlElement))
            return null;

        var url = urlElement.GetString();
        if (url?.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) == true)
            throw new TrackUnavailableException("Selected SoundCloud transcoding is HLS, not a direct audio file");

        return url;
    }

    private static Transcoding? SelectProgressiveTranscoding(Track track)
    {
        var expectedDurationMs = GetTrackDurationMs(track);
        var transcodings = track.Media?.Transcodings
                           ?.Where(transcoding => IsUsableTranscoding(transcoding, expectedDurationMs))
                           .ToList();

        if (transcodings == null || transcodings.Count == 0)
            return null;

        return transcodings.FirstOrDefault(IsSqMp3Progressive)
               ?? transcodings.FirstOrDefault(IsMp3Progressive)
               ?? transcodings.FirstOrDefault(IsProgressive);
    }

    private static bool IsUsableTranscoding(Transcoding transcoding, long? expectedDurationMs)
    {
        if (transcoding.Snipped || transcoding.Url == null || !IsProgressive(transcoding))
            return false;

        return !expectedDurationMs.HasValue
               || !transcoding.Duration.HasValue
               || Math.Abs(transcoding.Duration.Value - expectedDurationMs.Value) <= DurationTolerance.TotalMilliseconds;
    }

    private static string FormatTranscodingAvailability(Track track)
    {
        var expectedDurationMs = GetTrackDurationMs(track);
        var transcodings = track.Media?.Transcodings?.ToList() ?? [];

        if (transcodings.Count == 0)
            return $"trackDuration={FormatDuration(expectedDurationMs)}, total=0";

        var progressive = transcodings.Count(IsProgressive);
        var hls = transcodings.Count(IsHls);
        var snipped = transcodings.Count(transcoding => transcoding.Snipped);
        var missingUrl = transcodings.Count(transcoding => transcoding.Url == null);
        var durationMismatch = transcodings.Count(transcoding => HasTranscodingDurationMismatch(transcoding, expectedDurationMs));
        var usable = transcodings.Count(transcoding => IsUsableTranscoding(transcoding, expectedDurationMs));
        var sample = string.Join(", ", transcodings.Take(5).Select(FormatTranscoding));

        return $"trackDuration={FormatDuration(expectedDurationMs)}, total={transcodings.Count}, progressive={progressive}, hls={hls}, snipped={snipped}, missingUrl={missingUrl}, durationMismatch={durationMismatch}, usable={usable}, sample=[{sample}]";
    }

    private static bool HasTranscodingDurationMismatch(Transcoding transcoding, long? expectedDurationMs)
    {
        return expectedDurationMs.HasValue
               && transcoding.Duration.HasValue
               && Math.Abs(transcoding.Duration.Value - expectedDurationMs.Value) > DurationTolerance.TotalMilliseconds;
    }

    private static string FormatTranscoding(Transcoding transcoding)
    {
        var protocol = string.IsNullOrWhiteSpace(transcoding.Format?.Protocol)
            ? "unknown"
            : transcoding.Format.Protocol;
        var mime = string.IsNullOrWhiteSpace(transcoding.Format?.MimeType)
            ? "unknown"
            : transcoding.Format.MimeType;
        var quality = string.IsNullOrWhiteSpace(transcoding.Quality)
            ? "unknown"
            : transcoding.Quality;
        var url = transcoding.Url == null ? "missing-url" : "has-url";

        return $"{protocol}/{mime}/{quality}/duration={FormatDuration(transcoding.Duration)}/snipped={transcoding.Snipped}/{url}";
    }

    private static bool IsSqMp3Progressive(Transcoding transcoding)
    {
        return string.Equals(transcoding.Quality, "sq", StringComparison.OrdinalIgnoreCase)
               && IsMp3Progressive(transcoding);
    }

    private static bool IsMp3Progressive(Transcoding transcoding)
    {
        return IsProgressive(transcoding)
               && transcoding.Format?.MimeType?.Contains("audio/mpeg", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool IsProgressive(Transcoding transcoding)
    {
        return string.Equals(transcoding.Format?.Protocol, "progressive", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHls(Transcoding transcoding)
    {
        return string.Equals(transcoding.Format?.Protocol, "hls", StringComparison.OrdinalIgnoreCase);
    }

}
