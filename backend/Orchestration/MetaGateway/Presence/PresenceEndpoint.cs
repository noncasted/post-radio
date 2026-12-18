using Meta.Audio;
using Meta.Statistics;

namespace MetaGateway.Presence;

internal static class PresenceEndpoint
{
    private const int MaxSampleMs = 120_000;

    public static async Task<IResult> Receive(
        IListenerPresence listenerPresence,
        PlaybackHistory playback,
        IPlaylistsCollection playlists,
        TimeProvider time,
        ILogger<PlaybackHistory> logger,
        HttpContext context)
    {
        var headers = context.Request.Headers;
        var clientId = headers["X-Radio-Client-Id"].ToString();

        if (headers["X-Radio-Playback-Only"] != "1")
            listenerPresence.Touch(clientId);

        if (Guid.TryParse(headers["X-Radio-Playlist-Id"], out var playlistId) == false ||
            int.TryParse(headers["X-Radio-Played-Ms"], out var milliseconds) == false ||
            milliseconds is <= 0 or > MaxSampleMs ||
            (playlistId != Guid.Empty && playlists.TryGetValue(playlistId, out _) == false) ||
            ListenerPresence.ToListenerId(clientId) is not { } listenerId)
            return Results.NoContent();

        var now = time.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var end = long.TryParse(headers["X-Radio-Playback-End-Ms"], out var endMs) &&
                  endMs >= nowMs - MaxSampleMs && endMs <= nowMs + MaxSampleMs
            ? DateTimeOffset.FromUnixTimeMilliseconds(Math.Min(endMs, nowMs))
            : now;

        try
        {
            await playback.Record(listenerId, playlistId, end.UtcDateTime.AddMilliseconds(-milliseconds),
                end.UtcDateTime, context.RequestAborted);
        }
        catch (Npgsql.NpgsqlException exception)
        {
            logger.LogError(exception, "Could not record radio playback");
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Results.NoContent();
    }
}
