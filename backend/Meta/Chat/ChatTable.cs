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
            """, connection);

        await command.ExecuteNonQueryAsync();
    }
}
