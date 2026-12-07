namespace Meta.Statistics;

internal sealed class ListeningIntervals(TimeSpan sessionGap)
{
    private DateTime _end;
    private TimeSpan _sessionTime;

    public TimeSpan Total { get; private set; }

    public void Add(DateTime start, DateTime end, List<TimeSpan> completedSessions)
    {
        if (_end != default && start - _end > sessionGap)
            Finish(completedSessions);

        var uncoveredStart = start > _end ? start : _end;

        if (end <= uncoveredStart)
            return;

        var duration = end - uncoveredStart;
        Total += duration;
        _sessionTime += duration;
        _end = end;
    }

    public void Finish(List<TimeSpan> completedSessions)
    {
        if (_sessionTime == TimeSpan.Zero)
            return;

        completedSessions.Add(_sessionTime);
        _sessionTime = TimeSpan.Zero;
    }
}
