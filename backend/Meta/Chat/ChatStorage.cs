using System.Data;
using Common.Extensions;
using Npgsql;
using NpgsqlTypes;

namespace Meta.Chat;

public sealed class ChatStorage(IDbSource database)
{
    internal const string MessageColumns = "id, name, message, is_admin, sent_at, client_id, image IS NOT NULL";

    public const int RecentLimit = 100;
    public const int HistoryBatchSize = 50;

    public async Task<ChatListenerActivity?> ReadListenerActivity(string clientId, CancellationToken cancellation)
    {
        const string sql = """
            SELECT name, sent_at, (
                SELECT sent_at FROM radio_chat
                WHERE client_id = $1 AND NOT is_admin ORDER BY id LIMIT 1
            )
            FROM radio_chat
            WHERE client_id = $1 AND NOT is_admin ORDER BY id DESC LIMIT 1
            """;

        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = clientId });
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        return await reader.ReadAsync(cancellation)
            ? new ChatListenerActivity(ChatNames.GuestDisplayName(reader.GetString(0)), reader.GetDateTime(2), reader.GetDateTime(1))
            : null;
    }

    internal async Task<ChatSnapshot> ReadSnapshot(long? removalVersion, CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellation);
        var page = await ReadPage(connection, transaction,
            $"SELECT {MessageColumns} FROM radio_chat ORDER BY id DESC LIMIT $1",
            RecentLimit, true, cancellation);

        if (removalVersion is null)
        {
            await using var latest = new NpgsqlCommand("SELECT coalesce(max(version), 0) FROM radio_chat_removal", connection, transaction);
            var version = (long)(await latest.ExecuteScalarAsync(cancellation))!;
            return new ChatSnapshot(page, version, []);
        }

        await using var command = new NpgsqlCommand("""
            SELECT version, message_id FROM radio_chat_removal WHERE version > $1 ORDER BY version
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = removalVersion.Value });

        var removed = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        while (await reader.ReadAsync(cancellation))
        {
            removalVersion = reader.GetInt64(0);
            removed.Add(reader.GetInt64(1));
        }

        return new ChatSnapshot(page, removalVersion.Value, removed.AsReadOnly());
    }

    public Task<ChatPage> ReadBefore(long id, CancellationToken cancellation)
    {
        return ReadPage(
            $"SELECT {MessageColumns} FROM radio_chat WHERE id < $2 ORDER BY id DESC LIMIT $1",
            HistoryBatchSize, true, cancellation, id);
    }

    public Task<ChatPage> ReadAfter(long id, CancellationToken cancellation)
    {
        return ReadPage(
            $"SELECT {MessageColumns} FROM radio_chat WHERE id > $2 ORDER BY id LIMIT $1",
            HistoryBatchSize, false, cancellation, id);
    }

    public async Task<ChatImage?> ReadImage(long id, CancellationToken cancellation)
    {
        const string sql = "SELECT image FROM radio_chat WHERE id = $1 AND is_admin AND image IS NOT NULL";
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = id });
        return await command.ExecuteScalarAsync(cancellation) is byte[] bytes ? ChatImage.FromBytes(bytes) : null;
    }

    internal async Task<ChatMessage> Append(string name, string text, bool isAdmin, string? clientId, ChatImage? image,
        CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);

        // Сериализуем выдачу идентификаторов и коммиты, чтобы курсор не пропускал сообщения.
        await using var writeLock = new NpgsqlCommand("LOCK TABLE radio_chat IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
        await writeLock.ExecuteNonQueryAsync(cancellation);

        await using var command = new NpgsqlCommand($"""
            INSERT INTO radio_chat (name, message, is_admin, client_id, image, moderation_due)
            VALUES ($1, $2, $3, $4, $5, CASE WHEN $2 <> '' THEN clock_timestamp() END)
            RETURNING {MessageColumns}
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = name });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = text });
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = isAdmin });
        command.Parameters.Add(new NpgsqlParameter<string?> { NpgsqlDbType = NpgsqlDbType.Text, TypedValue = clientId });
        command.Parameters.Add(new NpgsqlParameter<byte[]?> { NpgsqlDbType = NpgsqlDbType.Bytea, TypedValue = image?.Bytes });

        ChatMessage message;
        await using (var reader = await command.ExecuteReaderAsync(cancellation))
        {
            if (!await reader.ReadAsync(cancellation))
                throw new InvalidOperationException("The chat insert did not return a message.");

            message = ReadMessage(reader);
        }

        await transaction.CommitAsync(cancellation);
        return message;
    }

    internal async Task<bool> Remove(long id, DateTime? moderationLease, CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);

        // Версии удаления должны становиться видимыми в порядке коммитов.
        await using var writeLock = new NpgsqlCommand("LOCK TABLE radio_chat_removal IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
        await writeLock.ExecuteNonQueryAsync(cancellation);

        await using var command = new NpgsqlCommand("""
            WITH removed AS (
                DELETE FROM radio_chat
                WHERE id = $1 AND ($2::timestamptz IS NULL OR moderation_due = $2)
                RETURNING id
            )
            INSERT INTO radio_chat_removal (message_id) SELECT id FROM removed
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<DateTime?> { NpgsqlDbType = NpgsqlDbType.TimestampTz, TypedValue = moderationLease });
        var removed = await command.ExecuteNonQueryAsync(cancellation) != 0;
        await transaction.CommitAsync(cancellation);
        return removed;
    }

    private async Task<ChatPage> ReadPage(string query, int limit, bool descending, CancellationToken cancellation, long? id = null)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        return await ReadPage(connection, null, query, limit, descending, cancellation, id);
    }

    private static async Task<ChatPage> ReadPage(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        string query, int limit, bool descending, CancellationToken cancellation, long? id = null)
    {
        await using var command = new NpgsqlCommand(query, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = limit + 1 });

        if (id is { } cursor)
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = cursor });

        var messages = new List<ChatMessage>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellation);

        while (messages.Count < limit && await reader.ReadAsync(cancellation))
            messages.Add(ReadMessage(reader));

        var hasMore = messages.Count == limit && await reader.ReadAsync(cancellation);

        if (descending)
            messages.Reverse();

        return new ChatPage(messages.AsReadOnly(), hasMore);
    }

    internal static ChatMessage ReadMessage(NpgsqlDataReader reader)
    {
        var name = reader.GetString(1);
        var isAdmin = reader.GetBoolean(3);
        return new ChatMessage(reader.GetInt64(0), isAdmin ? name : ChatNames.GuestDisplayName(name), reader.GetString(2),
            isAdmin, reader.GetDateTime(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetBoolean(6));
    }
}
