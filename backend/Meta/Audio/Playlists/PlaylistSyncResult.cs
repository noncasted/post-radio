namespace Meta.Audio;

public sealed record PlaylistSyncResult(Guid PlaylistId, string Name, bool Success, long[] Created, long[] Updated, long[] Removed);
