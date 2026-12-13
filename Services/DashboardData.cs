namespace Posyra.ContextInsight.Services;

internal sealed record DashboardStamp((long, long) Statistics, (long, long) StatisticsWal, (long, long) Chats,
    (long, long) ChatsWal, (long, long) Prices, long ActivityVersion);

/// <summary>Local-calendar boundaries are converted independently to honor DST and historical offsets.</summary>
internal readonly record struct DashboardQuery(DashboardRange Range, DateOnly? Day, DateOnly Today, int Weeks)
{
    public DateOnly End => Day ?? Today;
    public int? Length => Day.HasValue ? 1 : Range switch { DashboardRange.Today => 1, DashboardRange.Week => 7, DashboardRange.Month => 30, _ => null };
    public DateOnly Start => Length is { } days ? End.AddDays(1 - days) : DateOnly.MinValue;
    public DateOnly Previous => Length is { } days ? Start.AddDays(-days) : DateOnly.MinValue;
    public DateOnly CalendarStart => Today.AddDays(-((int)Today.DayOfWeek + 6) % 7 - 7 * (Math.Clamp(Weeks, 4, 52) - 1));
    public bool Contains(DateOnly date) => date >= Start && date <= End;
    public bool ContainsPrevious(DateOnly date) => Length.HasValue && date >= Previous && date < Start;

    public static long Midnight(DateOnly day, TimeZoneInfo zone)
    {
        if (day == DateOnly.MinValue) return 0;
        var time = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(time)) time = time.AddMinutes(1);
        return TimeZoneInfo.ConvertTimeToUtc(time, zone).Ticks;
    }
}

internal readonly record struct HourUsage(long Tokens, int Calls)
{
    public static int Index(DateTime local) => ((int)local.DayOfWeek + 6) % 7 * 24 + local.Hour;
    public HourUsage Add(long tokens) => new(checked(Tokens + tokens), Calls + 1);
}

internal sealed class DayTotals
{
    public long Tokens { get; set; }
    public int Calls { get; set; }
    public int Sessions => _owners.Count;
    public bool IsActive => Calls > 0 || Sessions > 0;
    public int Priced { get; set; }
    public double Usd { get; set; }
    private readonly HashSet<Guid> _owners = [];
    public void Visit(Guid chat) { if (chat != Guid.Empty) _owners.Add(chat); }
}

internal sealed record DashboardComparison(long Tokens, int Calls, int Sessions, double Usd, int Priced);
internal sealed record DashboardQuality(int Succeeded, int Canceled, int Unfinished, int WaitSamples, double? WaitMedian,
    double? WaitP95, double? Throughput, double ActiveSeconds, int VisualCaptures, long Elements, long Screenshots, long Images,
    int Devices, int UnlinkedRequests)
{
    public static readonly DashboardQuality Empty = new(0, 0, 0, 0, null, null, null, 0, 0, 0, 0, 0, 0, 0);
    public double? SuccessRate(int failures) => Succeeded + failures > 0 ? (double)Succeeded / (Succeeded + failures) : null;
}

internal static class DashboardMetrics
{
    public static double? Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 0) return null;
        var index = Math.Clamp(percentile, 0, 1) * (sorted.Count - 1);
        var left = (int)index;
        var a = sorted[left];
        return a + (sorted[(int)Math.Ceiling(index)] - a) * (index - left);
    }

    public static int Streak(IReadOnlyDictionary<DateOnly, DayTotals> calendar, DateOnly today)
    {
        var days = 0;
        var end = calendar.TryGetValue(today, out var current) && current.IsActive ? today : today.AddDays(-1);
        while (calendar.TryGetValue(end.AddDays(-days), out var value) && value.IsActive) days++;
        return days;
    }
}
