using Npgsql;

namespace Meta.Chat;

public static class ChatTable
{
    public static async Task Create(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS radio_chat (
                id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                name text NOT NULL,
                message text NOT NULL,
                is_admin boolean NOT NULL,
                sent_at timestamptz NOT NULL DEFAULT clock_timestamp()
            );
            ALTER TABLE radio_chat ADD COLUMN IF NOT EXISTS moderation_due timestamptz;
            ALTER TABLE radio_chat ADD COLUMN IF NOT EXISTS client_id text;
            ALTER TABLE radio_chat ADD COLUMN IF NOT EXISTS image bytea CHECK (image IS NULL OR is_admin);
            CREATE INDEX IF NOT EXISTS ix_radio_chat_moderation_due ON radio_chat (moderation_due, id)
                WHERE moderation_due IS NOT NULL;
            CREATE INDEX IF NOT EXISTS ix_radio_chat_listener ON radio_chat (client_id, id)
                WHERE NOT is_admin AND client_id IS NOT NULL;
            CREATE TABLE IF NOT EXISTS radio_chat_removal (
                version bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                message_id bigint NOT NULL
            );
            """, connection);

        await command.ExecuteNonQueryAsync();
    }
}
