namespace Meta.Chat;

public sealed record ChatMessage(long Id, string Name, string Text, bool IsAdmin, DateTime SentAt);
