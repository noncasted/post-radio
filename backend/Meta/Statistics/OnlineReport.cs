using Cluster.Monitoring.Online;

namespace Meta.Statistics;

public sealed record OnlineReport(int RecordedDays, int Peak, int Unique, IReadOnlyList<OnlinePeriod> Periods);
