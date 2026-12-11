using System.Runtime.CompilerServices;
using Common.Extensions;
using Npgsql;

namespace Meta.Statistics;

public sealed class PlaybackHistory(IDbSource database)
{
    public static async Task CreateTable(NpgsqlConnection connection)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS radio_playback_day (
                day date NOT NULL,
                listener_id uuid NOT NULL,
                playlist_id uuid NOT NULL,
                playback tstzmultirange NOT NULL,
                PRIMARY KEY (day, listener_id, playlist_id)
            );
            CREATE INDEX IF NOT EXISTS ix_radio_playback_day_listener ON radio_playback_day (listener_id);
            """;

        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task Record(Guid listenerId, Guid playlistId, DateTime start, DateTime end,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO radio_playback_day (day, listener_id, playlist_id, playback)
            SELECT d.day, @listener, @playlist, tstzmultirange(tstzrange(
                greatest(@start, d.day::timestamp AT TIME ZONE 'UTC'),
                least(@end, (d.day + 1)::timestamp AT TIME ZONE 'UTC'), '[)'))
            FROM (
                SELECT (@start AT TIME ZONE 'UTC')::date AS day
                UNION
                SELECT ((@end - interval '1 microsecond') AT TIME ZONE 'UTC')::date
            ) d
            ORDER BY d.day
            ON CONFLICT (day, listener_id, playlist_id)
            DO UPDATE SET playback = radio_playback_day.playback + EXCLUDED.playback
            """;

        await using var connection = await database.Value.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("listener", listenerId);
        command.Parameters.AddWithValue("playlist", playlistId);
        command.Parameters.AddWithValue("start", start);
        command.Parameters.AddWithValue("end", end);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal async IAsyncEnumerable<PlaybackSlice> Read(DateOnly from, DateOnly through,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT listener_id, playlist_id, lower(slice), upper(slice)
            FROM radio_playback_day
            CROSS JOIN LATERAL unnest(playback) AS intervals(slice)
            WHERE day BETWEEN @from AND @through
            ORDER BY listener_id, lower(slice), upper(slice)
            """;

        await using var command = new NpgsqlCommand(sql);
        command.Parameters.AddWithValue("from", from);
        command.Parameters.AddWithValue("through", through);

        await foreach (var slice in Read(command, cancellationToken))
            yield return slice;
    }

    internal async IAsyncEnumerable<PlaybackSlice> ReadListener(Guid listenerId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT listener_id, playlist_id, lower(slice), upper(slice)
            FROM radio_playback_day
            CROSS JOIN LATERAL unnest(playback) AS intervals(slice)
            WHERE listener_id = $1
            ORDER BY lower(slice), upper(slice), playlist_id
            """;

        await using var command = new NpgsqlCommand(sql);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = listenerId });

        await foreach (var slice in Read(command, cancellationToken))
            yield return slice;
    }

    private async IAsyncEnumerable<PlaybackSlice> Read(NpgsqlCommand command,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellationToken);
        command.Connection = connection;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
            yield return new PlaybackSlice(reader.GetGuid(0), reader.GetGuid(1), reader.GetDateTime(2), reader.GetDateTime(3));
    }
}
