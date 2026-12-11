using Common.Extensions;
using Npgsql;

namespace Meta.Listeners;

public sealed class ListenerTags(IDbSource database)
{
    public const int MaxTagLength = 64;

    public static async Task CreateTable(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS radio_listener_tag (
                client_id text PRIMARY KEY,
                tag text NOT NULL CHECK (char_length(tag) BETWEEN 1 AND 64)
            )
            """, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadAll(CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand("SELECT client_id, tag FROM radio_listener_tag", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);

        while (await reader.ReadAsync(cancellation))
            tags.Add(reader.GetString(0), reader.GetString(1));

        return tags;
    }

    public async Task<string?> Read(string clientId, CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand("SELECT tag FROM radio_listener_tag WHERE client_id = $1", connection);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = clientId });
        return (string?)await command.ExecuteScalarAsync(cancellation);
    }

    public async Task Save(string clientId, string tag, CancellationToken cancellation)
    {
        var value = tag.Trim();

        if (value.Length > MaxTagLength)
            throw new ArgumentOutOfRangeException(nameof(tag));

        const string upsert = """
            INSERT INTO radio_listener_tag (client_id, tag) VALUES ($1, $2)
            ON CONFLICT (client_id) DO UPDATE SET tag = EXCLUDED.tag
            """;

        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand(value.Length == 0
            ? "DELETE FROM radio_listener_tag WHERE client_id = $1"
            : upsert, connection);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = clientId });

        if (value.Length > 0)
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = value });

        await command.ExecuteNonQueryAsync(cancellation);
    }
}
