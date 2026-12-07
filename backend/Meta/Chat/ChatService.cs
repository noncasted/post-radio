using Infrastructure;
using Meta.Chat.Moderation;
using Microsoft.Extensions.Logging;

namespace Meta.Chat;

public sealed class ChatService(
    ChatStorage storage,
    ChatFeed feed,
    ChatModeration moderation,
    ChatCooldown cooldown,
    IMessaging messaging,
    ILogger<ChatService> logger)
{
    public const int NameLimit = 32;
    public const int MessageLimit = 500;
    public const string GuestName = "Слушатель";
    public const string AdminName = "Админ";

    internal static readonly RuntimeChannelId UpdatesChannel = new("radio-chat");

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

    private async Task<ChatSendStatus> Send(string sender, string name, string? text, bool isAdmin, CancellationToken cancellation)
    {
        text = text?.Trim();

        if (string.IsNullOrEmpty(text) || text.Length > MessageLimit || text.Any(char.IsControl))
            return ChatSendStatus.Invalid;

        if (!cooldown.TryAcquire(sender))
            return ChatSendStatus.RateLimited;

        var verdict = await moderation.Check(name, text, cancellation);
        if (verdict != ChatSendStatus.Sent)
            return verdict;

        var message = await storage.Append(name, text, isAdmin, cancellation);

        feed.Refresh();
        try
        {
            await messaging.RuntimeChannel.Publish(UpdatesChannel, message.Id).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception exception)
        {
            // Сообщение уже в истории. Другие процессы увидят его при восстановлении снимка.
            logger.LogWarning(exception, "Could not announce chat message {MessageId}", message.Id);
        }

        return ChatSendStatus.Sent;
    }
}
