namespace Meta.Chat;

public sealed class ChatService(
    ChatStorage storage,
    ChatFeed feed,
    ChatCooldown cooldown)
{
    public const int NameLimit = 32;
    public const int MessageLimit = 500;
    public const string GuestName = "Слушатель";
    public const string AdminName = "Админ";

    public async Task<ChatSendStatus> SendGuest(string sender, string? name, string? text, CancellationToken cancellation)
    {
        name = name?.Trim();

        if (string.IsNullOrEmpty(name))
            name = GuestName;

        if (name.Length > NameLimit || name.Any(char.IsControl)
                                    || name.Equals(AdminName, StringComparison.OrdinalIgnoreCase)
                                    || name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return ChatSendStatus.Invalid;
        }

        return await Send(sender, name, text, false, cancellation);
    }

    public Task<ChatSendStatus> SendAdmin(string? text, CancellationToken cancellation)
    {
        return Send(AdminName, AdminName, text, true, cancellation);
    }

    public async Task DeleteUserMessage(long id, CancellationToken cancellation)
    {
        if (await storage.Remove(id, moderationLease: null, cancellation))
            feed.Announce(id);
    }

    private async Task<ChatSendStatus> Send(string sender, string name, string? text, bool isAdmin, CancellationToken cancellation)
    {
        text = text?.Trim();

        if (string.IsNullOrEmpty(text) || text.Length > MessageLimit || text.Any(char.IsControl))
            return ChatSendStatus.Invalid;

        if (!cooldown.TryAcquire(sender))
            return ChatSendStatus.RateLimited;

        var message = await storage.Append(name, text, isAdmin, cancellation);
        feed.Announce(message.Id);
        return ChatSendStatus.Sent;
    }
}
