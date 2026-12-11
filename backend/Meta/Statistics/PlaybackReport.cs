namespace Meta.Statistics;

public sealed record PlaybackReport(
    DateOnly From,
    DateOnly Through,
    int Listeners,
    int ListenersWithMultipleSessions,
    int Sessions,
    TimeSpan Total,
    TimeSpan Average,
    TimeSpan Median,
    TimeSpan Longest,
    IReadOnlyList<int> SessionLengths,
    IReadOnlyList<PlaybackPlaylist> Playlists,
    IReadOnlyList<PlaybackListener> TopListeners);
