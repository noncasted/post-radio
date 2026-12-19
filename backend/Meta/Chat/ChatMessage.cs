using System.Text.Json.Serialization;

namespace Meta.Chat;

public sealed record ChatMessage(long Id, string Name, string Text, bool IsAdmin, DateTime SentAt,
    [property: JsonIgnore] string? ClientId = null, bool HasImage = false);
