namespace Console.Statistics;

internal static class DurationFormat
{
    public static string Display(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
            return $"{(long)duration.TotalHours:N0}h {duration.Minutes:D2}m";

        if (duration.TotalMinutes >= 1)
            return $"{duration.Minutes}m {duration.Seconds:D2}s";

        return $"{duration.Seconds}s";
    }
}
