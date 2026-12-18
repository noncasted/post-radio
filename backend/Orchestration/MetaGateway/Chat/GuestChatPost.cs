using System.Text.Json.Serialization;

namespace MetaGateway.Chat;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GuestChatPost(string? Name, string? Text);
