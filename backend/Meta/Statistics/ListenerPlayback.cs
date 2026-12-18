namespace Meta.Statistics;

public sealed record ListenerPlayback(
    DateTime? FirstPlayedAt,
    DateTime? LastPlayedAt,
    Guid? LastPlaylistId,
    int Sessions,
    TimeSpan Total,
    IReadOnlyList<ListenerPlaylistPlayback> Playlists);
