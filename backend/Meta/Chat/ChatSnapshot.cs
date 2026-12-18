namespace Meta.Chat;

public sealed record ChatSnapshot(ChatPage Page, long RemovalVersion, IReadOnlyList<long> RemovedIds);
