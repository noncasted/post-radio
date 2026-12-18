namespace Meta.Statistics;

public sealed record PlaybackPlaylist(Guid Id, int Listeners, TimeSpan Total, IReadOnlyList<PlaybackPlaylistDay> Days);
