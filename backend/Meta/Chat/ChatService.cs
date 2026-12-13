using Cluster.Configs;
using System.Text.RegularExpressions;

namespace Meta.Chat;

public sealed class ChatService(
    ChatStorage storage,
    ChatFeed feed,
    ChatCooldown cooldown,
    IFrontendConfig frontend)
{
    public const int NameLimit = 32;
    public const int MessageLimit = 500;
    public const string GuestName = "Слушатель";
    public string AdminName => frontend.Value.AdminName;

    private static readonly Regex InvisibleCharacters = new(
        @"[\p{Cf}\u034f\ufe00-\ufe0f]");

    public async Task<ChatSendStatus> SendGuest(string sender, string? clientId, string? name, string? text,
        CancellationToken cancellation)
    {
        name = name?.Trim();

        if (string.IsNullOrEmpty(name))
            name = GuestName;

        if (name.Length > NameLimit || name.Any(char.IsControl) || IsReservedName(name))
            return ChatSendStatus.Invalid;

        return await Send(sender, clientId, name, text, false, null, cancellation);
    }

    public Task<ChatSendStatus> SendAdmin(string? text, CancellationToken cancellation, ChatImage? image = null)
    {
        var name = AdminName;
        return Send(name, null, name, text, true, image, cancellation);
    }

    public async Task DeleteMessage(long id, CancellationToken cancellation)
    {
        if (await storage.Remove(id, moderationLease: null, cancellation))
            feed.Announce(id);
    }

    public static bool IsValidAdminName(string name)
    {
        var visible = VisibleName(name);
        return name.Length <= NameLimit && !name.Any(char.IsControl) &&
            visible.Length > 0 && !visible.Equals(GuestName, StringComparison.OrdinalIgnoreCase) &&
            !ChatLinks.ContainsLink(InvisibleCharacters.Replace(name, ""));
    }

    private static string VisibleName(string name) =>
        string.Concat(InvisibleCharacters.Replace(name, "").Where(character => !char.IsWhiteSpace(character)));

    private bool IsReservedName(string name)
    {
        var visibleName = VisibleName(name);
        return visibleName.Equals(VisibleName(AdminName), StringComparison.OrdinalIgnoreCase)
            || visibleName.Contains(FrontendOptions.DefaultAdminName, StringComparison.OrdinalIgnoreCase)
            || visibleName.Contains("Aдмин", StringComparison.OrdinalIgnoreCase)
            || visibleName.Contains("Admin", StringComparison.OrdinalIgnoreCase)
            || visibleName.Contains("Аdmin", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<ChatSendStatus> Send(string sender, string? clientId, string name, string? text, bool isAdmin,
        ChatImage? image, CancellationToken cancellation)
    {
        text = text?.Trim() ?? "";

        if ((text.Length == 0 && image is null) || text.Length > MessageLimit || text.Any(char.IsControl))
            return ChatSendStatus.Invalid;

        if (ChatSymbolArt.ContainsDrawing(text))
            return ChatSendStatus.SymbolArtBlocked;

        if (ChatLinks.ContainsLink(InvisibleCharacters.Replace(name, "")) ||
            ChatLinks.ContainsLink(InvisibleCharacters.Replace(text, "")))
            return ChatSendStatus.LinkBlocked;

        if (!isAdmin && !cooldown.TryAcquire(sender))
            return ChatSendStatus.RateLimited;

        var message = await storage.Append(name, text, isAdmin, clientId, image, cancellation);
        feed.Announce(message.Id);
        return ChatSendStatus.Sent;
    }
}
