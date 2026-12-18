using Infrastructure;
using Meta.Audio;
using Meta.Operations;
using Meta.Telegram;
using Microsoft.AspNetCore.Mvc;

namespace ConsoleGateway;

public sealed class ConsoleAudioEndpoints
{
    private readonly SemaphoreSlim _sync = new(1, 1);
    private readonly SemaphoreSlim _checks = new(2, 2);

    public void Map(WebApplication app)
    {
        var group = app.MapGroup("/console/api/audio").WithMetadata(this);
        group.MapPost("/check", Check).WithMetadata(new RequestSizeLimitAttribute(65536));
        group.MapGet("/{id:long}/source", GetSource);
        group.MapPut("/{id:long}/yandex-music", LabelYandexMusic);
        group.MapPost("/fetch", Fetch);
        group.MapPost("/load", Load);
    }

    private static IResult GetSource(long id, ISongsCollection songs)
    {
        if (!songs.TryGetValue(id, out var song))
            return Results.NotFound();

        return Results.Ok(new
        {
            Id = id,
            AudioSource = song.AudioSource.ToString(),
            song.YandexMusicTrackId,
            song.DurationMs,
            song.IsLoadingOverridden
        });
    }

    private static async Task<IResult> LabelYandexMusic(
        long id, YandexMusicRequest request, ISongsCollection songs, IOrleans orleans)
    {
        if (request.TrackId <= 0 || request.DurationMs <= 0)
            return Results.BadRequest(new { error = "Expected a positive trackId and durationMs." });

        if (!songs.TryGetValue(id, out _))
            return Results.NotFound();

        var song = orleans.Client.GetGrain<ISong>(id);
        if (!await song.TryLabelYandexMusic(request.TrackId, request.DurationMs))
            return Results.Conflict(new { error = "Check imported audio, duration and existing source." });

        return Results.NoContent();
    }

    private async Task<IResult> Check(CheckRequest request, IPlaylistLoader loader, CancellationToken ct)
    {
        var urls = request.Url == null ? request.Urls : request.Urls == null ? [request.Url] : null;
        if (urls is not { Length: >= 1 and <= 25 })
            return Results.BadRequest(new { error = "Provide url or 1 to 25 urls." });

        if (!await _checks.WaitAsync(0, ct))
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);

        try
        {
            var results = new List<TrackCheck>();
            var cache = new Dictionary<string, TrackCheck>();
            foreach (var url in urls)
            {
                ct.ThrowIfCancellationRequested();
                var key = url ?? "";
                if (!cache.TryGetValue(key, out var item))
                    cache[key] = item = await loader.Check(url, ct);
                results.Add(item);
            }

            return Results.Ok(results);
        }
        finally
        {
            _checks.Release();
        }
    }

    private Task<IResult> Fetch(Guid? playlistId, IPlaylistsCollection playlists, IPlaylistLoader loader) =>
        Run(playlistId, playlists, async (playlist, progress) => {
            IReadOnlyList<PlaylistSyncResult> results = playlist == null
                ? await loader.FetchAll(progress)
                : [await loader.Fetch(playlist, progress)];
            return Results.Ok(results);
        });

    private Task<IResult> Load(Guid? playlistId, IPlaylistsCollection playlists, IPlaylistLoader loader,
        TelegramAnnouncements announcements) =>
        Run(playlistId, playlists, async (playlist, progress) => {
            var result = playlist == null ? await loader.LoadAll(progress) : await loader.Load(playlist, progress);
            await announcements.SongsAdded(result);
            return Results.Ok(new { tracks = result.Attempts, newTracks = result.Count });
        });

    private async Task<IResult> Run(Guid? playlistId, IPlaylistsCollection playlists,
        Func<PlaylistData?, OperationProgress, Task<IResult>> action)
    {
        PlaylistData? playlist = null;
        if (playlistId is { } id)
        {
            if (!playlists.TryGetValue(id, out var state))
                return Results.NotFound();

            playlist = new PlaylistData { Id = id, Name = state.Name, Url = state.Url };
        }

        if (!await _sync.WaitAsync(0))
            return Results.Conflict(new { error = "Audio sync already running." });

        try
        {
            return await action(playlist, new OperationProgress());
        }
        finally
        {
            _sync.Release();
        }
    }

    public sealed record YandexMusicRequest(long TrackId, long DurationMs);
    public sealed record CheckRequest(string? Url, string?[]? Urls);
}
