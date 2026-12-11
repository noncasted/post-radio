namespace Meta.Statistics;

internal sealed class PlaylistPlaybackTotals(Guid playlistId)
{
    private readonly Dictionary<DateOnly, PlaybackPlaylistDay> _days = new();
    private int _listeners;
    private TimeSpan _total;

    public void AddListener(IEnumerable<PlaybackSlice> slices)
    {
        _listeners++;

        foreach (var day in slices.GroupBy(slice => DateOnly.FromDateTime(slice.Start)))
        {
            var duration = TimeSpan.FromTicks(day.Sum(slice => (slice.End - slice.Start).Ticks));
            var previous = _days.GetValueOrDefault(day.Key);

            _days[day.Key] = new PlaybackPlaylistDay(day.Key,
                (previous?.Listeners ?? 0) + 1, (previous?.Total ?? TimeSpan.Zero) + duration);
            _total += duration;
        }
    }

    public PlaybackPlaylist Build()
    {
        return new PlaybackPlaylist(playlistId, _listeners, _total, _days.Values.OrderBy(day => day.Date).ToArray());
    }
}
