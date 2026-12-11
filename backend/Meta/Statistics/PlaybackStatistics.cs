namespace Meta.Statistics;

public sealed class PlaybackStatistics(PlaybackHistory history)
{
    private static readonly TimeSpan _sessionGap = TimeSpan.FromMinutes(3);
    private const int ListenersInReport = 50;

    public async Task<ListenerPlayback> ReadListener(Guid listenerId, CancellationToken cancellationToken)
    {
        var listening = new ListeningIntervals(_sessionGap);
        var completedSessions = new List<TimeSpan>();
        var playlists = new Dictionary<Guid, TimeSpan>();
        DateTime? firstPlayedAt = null;
        DateTime? lastPlayedAt = null;
        Guid? lastPlaylist = null;

        await foreach (var slice in history.ReadListener(listenerId, cancellationToken))
        {
            listening.Add(slice.Start, slice.End, completedSessions);
            playlists[slice.PlaylistId] = playlists.GetValueOrDefault(slice.PlaylistId) + (slice.End - slice.Start);
            firstPlayedAt ??= slice.Start;

            if (lastPlayedAt is null || slice.End > lastPlayedAt)
            {
                lastPlayedAt = slice.End;
                lastPlaylist = slice.PlaylistId;
            }
        }

        listening.Finish(completedSessions);
        var ranking = playlists.Select(playlist => new ListenerPlaylistPlayback(playlist.Key, playlist.Value))
                               .OrderByDescending(playlist => playlist.Total).ThenBy(playlist => playlist.Id).ToArray();

        return new ListenerPlayback(firstPlayedAt, lastPlayedAt, lastPlaylist, completedSessions.Count, listening.Total, ranking);
    }

    public async Task<PlaybackReport> Read(DateOnly from, DateOnly through, CancellationToken cancellationToken)
    {
        var durations = new List<TimeSpan>();
        var playlists = new Dictionary<Guid, PlaylistPlaybackTotals>();
        var topListeners = new PriorityQueue<PlaybackListener, (TimeSpan, Guid)>();
        var slices = new List<PlaybackSlice>();
        var listenerCount = 0;
        var listenersWithMultipleSessions = 0;
        var total = TimeSpan.Zero;

        await foreach (var slice in history.Read(from, through, cancellationToken))
        {
            if (slices.Count > 0 && slices[0].ListenerId != slice.ListenerId)
                CompleteListener();

            slices.Add(slice);
        }

        if (slices.Count > 0)
            CompleteListener();

        durations.Sort();

        return new PlaybackReport(
            from,
            through,
            listenerCount,
            listenersWithMultipleSessions,
            durations.Count,
            total,
            durations.Count == 0 ? TimeSpan.Zero : total / durations.Count,
            Median(durations),
            durations.Count == 0 ? TimeSpan.Zero : durations[^1],
            Distribute(durations),
            playlists.Values.Select(playlist => playlist.Build()).OrderByDescending(row => row.Total).ThenBy(row => row.Id).ToArray(),
            topListeners.UnorderedItems.Select(item => item.Element)
                        .OrderByDescending(row => row.Total).ThenBy(row => row.Id).ToArray());

        void CompleteListener()
        {
            var id = slices[0].ListenerId;
            var listening = new ListeningIntervals(_sessionGap);
            var firstSession = durations.Count;

            foreach (var slice in slices)
                listening.Add(slice.Start, slice.End, durations);

            listening.Finish(durations);
            var sessionCount = durations.Count - firstSession;
            var playlistIds = new List<Guid>();

            foreach (var playlist in slices.GroupBy(slice => slice.PlaylistId))
            {
                playlistIds.Add(playlist.Key);

                if (playlists.TryGetValue(playlist.Key, out var totals) == false)
                {
                    totals = new PlaylistPlaybackTotals(playlist.Key);
                    playlists.Add(playlist.Key, totals);
                }

                totals.AddListener(playlist);
            }

            listenerCount++;

            if (sessionCount > 1)
                listenersWithMultipleSessions++;

            total += listening.Total;
            var listener = new PlaybackListener(id, sessionCount, listening.Total, playlistIds);
            topListeners.Enqueue(listener, (listener.Total, listener.Id));

            if (topListeners.Count > ListenersInReport)
                topListeners.Dequeue();

            slices.Clear();
        }
    }

    private static TimeSpan Median(List<TimeSpan> durations)
    {
        if (durations.Count == 0)
            return TimeSpan.Zero;

        var middle = durations.Count / 2;

        return durations.Count % 2 == 0
            ? durations[middle - 1] + (durations[middle] - durations[middle - 1]) / 2
            : durations[middle];
    }

    private static IReadOnlyList<int> Distribute(List<TimeSpan> durations)
    {
        var buckets = new int[4];

        foreach (var duration in durations)
        {
            var index = duration.TotalMinutes switch
            {
                < 5 => 0,
                < 15 => 1,
                < 60 => 2,
                _ => 3
            };

            buckets[index]++;
        }

        return buckets;
    }
}
