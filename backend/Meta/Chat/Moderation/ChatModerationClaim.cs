namespace Meta.Chat.Moderation;

internal sealed record ChatModerationClaim(ChatMessage Message, DateTime LeaseUntil);
