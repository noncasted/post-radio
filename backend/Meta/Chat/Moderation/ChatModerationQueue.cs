using Common.Extensions;
using Npgsql;

namespace Meta.Chat.Moderation;

public sealed class ChatModerationQueue(IDbSource database)
{
    internal async Task<List<ChatModerationClaim>> Claim(long publishedThrough, CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand("""
            WITH pending AS (
                SELECT id FROM radio_chat
                WHERE moderation_due <= now() AND id <= $2
                ORDER BY moderation_due, id
                LIMIT $1
                FOR UPDATE SKIP LOCKED
            )
            UPDATE radio_chat AS chat
            SET moderation_due = clock_timestamp() + interval '30 seconds'
            FROM pending WHERE chat.id = pending.id
            RETURNING chat.id, name, message, is_admin, sent_at, client_id, moderation_due
            """, connection);
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = ModerationCapacity.Limit });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = publishedThrough });

        var claims = new List<ChatModerationClaim>();
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        while (await reader.ReadAsync(cancellation))
            claims.Add(new ChatModerationClaim(ChatStorage.ReadMessage(reader), reader.GetDateTime(6)));

        return claims;
    }

    internal async Task Complete(ChatModerationClaim claim, CancellationToken cancellation)
    {
        await using var connection = await database.Value.OpenConnectionAsync(cancellation);
        await using var command = new NpgsqlCommand("""
            UPDATE radio_chat SET moderation_due = NULL WHERE id = $1 AND moderation_due = $2
            """, connection);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = claim.Message.Id });
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = claim.LeaseUntil });
        await command.ExecuteNonQueryAsync(cancellation);
    }
}
