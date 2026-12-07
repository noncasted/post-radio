namespace Meta.Statistics;

public sealed record PlaybackListener(Guid Id, int Sessions, TimeSpan Total, IReadOnlyList<Guid> Playlists);
