using Common.Extensions;
using Npgsql;

namespace Meta.Chat;

public sealed class ChatStorage(IDbSource database)
{
    public const int RecentLimit = 100;
    public const int HistoryBatchSize = 50;

    public Task<ChatPage> ReadRecent(CancellationToken cancellation = default)
    {
        return ReadPage(
            "SELECT id, name, message, is_admin, sent_at FROM radio_chat ORDER BY id DESC LIMIT $1",
            RecentLimit, true, cancellation);
    }

    public Task<ChatPage> ReadBefore(long id, CancellationToken cancellation)
    {
        return ReadPage(
            "SELECT id, name, message, is_admin, sent_at FROM radio_chat WHERE id < $2 ORDER BY id DESC LIMIT $1",
            HistoryBatchSize, true, cancellation, id);
    }

    public Task<ChatPage> ReadAfter(long id, CancellationToken cancellation)
    {
        return ReadPage(
            "SELECT id, name, message, is_admin, sent_at FROM radio_chat WHERE id > $2 ORDER BY id LIMIT $1",
            HistoryBatchSize, false, cancellation, id);
    }

    internal async Task<ChatMessage> Append(string name, string text, bool isAdmin, CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);

        // Сериализуем выдачу идентификаторов и коммиты, чтобы курсор не пропускал сообщения.
        await using var writeLock = new NpgsqlCommand("LOCK TABLE radio_chat IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
        await writeLock.ExecuteNonQueryAsync(cancellation);

        await using var command = new NpgsqlCommand("""
            INSERT INTO radio_chat (name, message, is_admin) VALUES ($1, $2, $3)
            RETURNING id, name, message, is_admin, sent_at
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = name });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = text });
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = isAdmin });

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

    private async Task<ChatPage> ReadPage(string query, int limit, bool descending, CancellationToken cancellation, long? id = null)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand(query, connection);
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

    private static ChatMessage ReadMessage(NpgsqlDataReader reader)
    {
        return new ChatMessage(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
            reader.GetBoolean(3), reader.GetDateTime(4));
    }
}
