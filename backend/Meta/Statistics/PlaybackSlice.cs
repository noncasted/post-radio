namespace Meta.Statistics;

internal readonly record struct PlaybackSlice(Guid ListenerId, Guid PlaylistId, DateTime Start, DateTime End);
