namespace Meta.Chat;

public sealed record ChatPage(IReadOnlyList<ChatMessage> Messages, bool HasMore)
{
    public long LastId => Messages.Count == 0 ? 0 : Messages[^1].Id;
}
