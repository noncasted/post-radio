using Cluster.Monitoring.Online;

namespace Meta.Statistics;

public sealed class OnlineHistory(IOnlineDaysStore store)
{
    public const int MaxDays = 365;

    public async Task<OnlineReport> Read(DateOnly from, DateOnly through, bool hourly)
    {
        var days = await store.Read(from.DayNumber, through.DayNumber);
        var users = new HashSet<Guid>();

        foreach (var day in days)
            users.UnionWith(day.Users);

        var periods = new List<OnlinePeriod>();
        var byDay = days.ToDictionary(day => day.Day);

        for (var number = from.DayNumber; number <= through.DayNumber; number++)
        {
            var date = DateOnly.FromDayNumber(number).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var day = byDay.GetValueOrDefault(number);

            if (hourly == false)
            {
                periods.Add(new OnlinePeriod { Start = date, Peak = day?.Peak ?? 0, UniqueUsers = day?.Users.Count ?? 0 });
                continue;
            }

            var lastHour = date.Date == DateTime.UtcNow.Date ? DateTime.UtcNow.Hour : 23;

            for (var hour = 0; hour <= lastHour; hour++)
            {
                var value = day?.FindHour(hour);
                periods.Add(new OnlinePeriod
                {
                    Start = date.AddHours(hour),
                    Peak = value?.Peak ?? 0,
                    UniqueUsers = value?.UniqueUsers ?? 0
                });
            }
        }

        return new OnlineReport(days.Count, days.Count == 0 ? 0 : days.Max(day => day.Peak), users.Count, periods);
    }
}
