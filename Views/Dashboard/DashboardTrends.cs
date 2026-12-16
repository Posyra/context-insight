using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

internal sealed partial class DashboardPage
{
    private readonly UsageTrend _trend = new() { InspectOnPause = true };
    private readonly HeatmapChart _heat = new() { InspectOnPause = true };
    private readonly Border _trendSelector = new() { MaxWidth = 207, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Segmented _heatMetric = new([Tr.Of("用量", "Tokens"), Tr.Of("会话", "Chats"), Tr.Of("请求", "Calls")],
        stretch: true, fontSize: 11) { MinWidth = 150, MaxWidth = 180, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _total = Num(null, 34);
    private readonly MetricStrip _trendDetail = new(18);
    private readonly TextBlock _activeDays = Num(null, 34);
    private readonly TextBlock _streak = Text(null, 11.5, K.Muted, wrap: true);
    private readonly Border _delta = new();
    private Border _trendCard = null!, _calendarCard = null!;
    private int _metric;
    private bool? _allowsCost;
    private IDisposable? _totalAnimation;
    private double? _lastTotal;

    private Border TrendCard()
    {
        var head = new AdaptivePair(Header(TablerIconKind.ChartLine, Tr.Of("用量趋势", "Usage trend"), tint: Palette.Blue),
            _trendSelector, 277, 0.39, 6);
        _trend.Named("UsageTrend");
        _trend.Picked += day => SelectDay(day);
        var headline = Cols("*,Auto", 6, FitNumber(_total), _delta);
        _delta.VerticalAlignment = VerticalAlignment.Center;
        _trendCard = Card(Col(9, head, headline, _trend, _trendDetail), 18).Named("TrendCard");
        return _trendCard;
    }

    private Border CalendarCard()
    {
        _heatMetric.Named("CalendarMetric");
        var head = new AdaptivePair(Header(TablerIconKind.Calendar, Tr.Of("活跃日历", "Activity"), tint: Palette.Teal),
            _heatMetric, 277, 0.39, 6);
        _heatMetric.Changed += _ => RenderCalendar();
        _heat.Named("Calendar");
        _heat.Picked += SelectDay;
        _heat.TipOf = (day, _) =>
        {
            var d = _stats.Calendar.GetValueOrDefault(day);
            return $"{day:yyyy-MM-dd}\n" + Tr.Of($"{Fmt.Exact(d?.Tokens ?? 0)} 词元\n{d?.Calls ?? 0} 次请求，{d?.Sessions ?? 0} 个会话",
                $"{Fmt.Exact(d?.Tokens ?? 0)} tokens\n{d?.Calls ?? 0} requests, {d?.Sessions ?? 0} chats");
        };
        var subheading = Text(Tr.Of("个活跃日", "active days"), 13, K.Muted, FontWeight.Medium);
        subheading.VerticalAlignment = VerticalAlignment.Bottom;
        var headline = Row(4, _activeDays, subheading.Margin(0, 0, 0, 6));
        var key = Row(4, Text(Tr.Of("少", "Less"), 10.5, K.Muted));
        foreach (var level in new[] { 0.14, 0.34, 0.54, 0.76, 1 })
            key.Children.Add(Dot(Palette.Fade(Palette.Accessible ? Palette.Blue : Palette.Teal, level), 10, 3));
        key.Children.Add(Text(Tr.Of("多", "More"), 10.5, K.Muted));
        _heat.Height = _trend.Height;
        _calendarCard = Card(Col(9, head, headline, _heat, Cols("*,Auto", 8, _streak, key)), 18).Named("CalendarCard");
        return _calendarCard;
    }

    private void UpdateMetricOptions()
    {
        if (_allowsCost == _settings.ShowCostEstimates) return;
        _allowsCost = _settings.ShowCostEstimates;
        var options = new List<string> { Tr.Of("词元", "Tokens"), Tr.Of("请求", "Calls") };
        if (_settings.ShowCostEstimates) options.Add(Tr.Of("费用", "Cost"));
        if (_metric >= options.Count) { _metric = 0; _lastTotal = null; }
        var metric = new Segmented(options, _metric, stretch: true, fontSize: 11).Named("TrendMetric");
        metric.Changed += value => { _metric = value; _lastTotal = null; RenderTrend(); };
        _trendSelector.MinWidth = options.Count * 51;
        _trendSelector.Child = metric;
    }

    private void RenderTrend()
    {
        var s = _stats;
        var isPriced = s.Priced > 0 && s.Priced == s.Calls;
        var baseline = s.Previous;
        var metric = _metric;
        double? total = metric switch { 0 => s.Tokens, 1 => s.Calls, _ => s.Priced > 0 ? s.Usd : null };
        double? prior = baseline is null ? null : metric switch
        {
            0 => baseline.Tokens, 1 => baseline.Calls,
            _ => isPriced && baseline.Priced == baseline.Calls ? baseline.Usd : null
        };
        var color = metric switch { 1 => Palette.Violet, 2 => Palette.Teal, _ => Palette.Blue };
        string Display(double value) => metric == 2 ? Fmt.Usd(value) : Fmt.Tokens((long)Math.Round(value));
        _totalAnimation?.Dispose();
        if (total is { } current)
        {
            _totalAnimation = Anim.Count(_total, _lastTotal ?? 0, current, Display);
            _total.Describe(metric == 2 ? Fmt.Usd(current) : Fmt.Exact((long)current));
        }
        else { _total.Text = Fmt.None; _total.Describe(null); }
        _lastTotal = total;
        _delta.Child = null;
        if (prior is > 0 && total is { } value)
        {
            var fraction = (value - prior.Value) / prior.Value;
            var change = fraction == 0 ? "0%" : (fraction > 0 ? "+" : "−") + Fmt.Percent(Math.Abs(fraction));
            var caption = Tr.Of("环比", "vs prior");
            _delta.Child = Chip($"{caption}  {change}", color, strong: true).Describe(Tr.Of(
                $"上一个等长日历区间  {Display(prior.Value)}\n今天只统计到当前时间。",
                $"Previous calendar period  {Display(prior.Value)}\nToday is still in progress."));
        }
        _trendDetail.Items.Clear();
        switch (metric)
        {
            case 0:
                _trendDetail.Add(Tr.Of("输入", "Input"), Fmt.Tokens(s.Input), TablerIconKind.ArrowUp);
                _trendDetail.Add(Tr.Of("输出", "Output"), Fmt.Tokens(s.Output), TablerIconKind.ArrowDown);
                _trendDetail.Add(Tr.Of("请求", "Calls"), Fmt.Tokens(s.Calls));
                break;
            case 1:
                _trendDetail.Add(Tr.Of("模型", "Models"), s.Models.Length.ToString(), TablerIconKind.Cpu);
                _trendDetail.Add(Tr.Of("用途", "Purposes"), s.Purposes.Length.ToString());
                _trendDetail.Add(Tr.Of("轮次", "Turns"), Fmt.Tokens(s.Turns));
                break;
            default:
                _trendDetail.Items.Add(Text(PriceCoverage(s.Priced, s.Calls), 11.5, K.Muted, wrap: true));
                break;
        }
        var samples = TrendSamples(s, metric);
        _trend.Set(samples, color, v => metric == 2 ? Fmt.Usd(v) : Fmt.Tokens((long)Math.Round(v), true));
    }

    internal static UsageTrend.Sample[] TrendSamples(GlobalStats stats, int metric)
    {
        var query = stats.Query;
        if (query.Today == default) return [];
        var samples = new List<UsageTrend.Sample>();
        var now = DateTime.Now;
        UsageTrend.Sample Point(string caption, string period, long tokens, int calls, int priced, double cost, DateOnly? day = null)
        {
            double? value = metric switch { 0 => tokens, 1 => calls, _ => calls > 0 && priced == 0 ? null : cost };
            var tip = $"{period}\n" + Tr.Of($"{Fmt.Exact(tokens)} 词元，{Fmt.Exact(calls)} 次请求", $"{Fmt.Exact(tokens)} tokens, {Fmt.Exact(calls)} requests");
            if (metric == 2) tip += $"\n{Fmt.Usd(value)}  ({PriceCoverage(priced, calls)})";
            return new(caption, value, tip, day);
        }
        if (query.Length == 1)
        {
            for (var h = 0; h < stats.Hours.Length; h++)
            {
                var hour = stats.Hours[h];
                var sample = Point($"{h:00}h", $"{query.End:yyyy-MM-dd}  {h:00}:00", hour.Tokens, hour.Calls, hour.Priced, hour.Usd);
                if (query.End == DateOnly.FromDateTime(now) && h > now.Hour && hour.Calls == 0)
                    sample = sample with { Value = null, Tip = string.Empty };
                samples.Add(sample);
            }
        }
        else
        {
            var first = query.Length.HasValue ? query.Start : stats.Days.Length > 0 ? stats.Days[0].Day : query.End;
            var days = query.End.DayNumber - first.DayNumber + 1;
            var stride = days switch { <= 62 => 1, <= 365 => 7, _ => (int)Math.Ceiling(days / 60d) };
            // Iterate recorded days, not every empty day in a potentially very old archive.
            var index = 0;
            for (var start = first.DayNumber; start <= query.End.DayNumber; start += stride)
            {
                var day = DateOnly.FromDayNumber(start);
                var last = DateOnly.FromDayNumber(Math.Min(start + stride - 1, query.End.DayNumber));
                long tokens = 0;
                var calls = 0;
                var priced = 0;
                var cost = 0d;
                while (index < stats.Days.Length && stats.Days[index].Day <= last)
                {
                    var d = stats.Days[index++];
                    tokens += d.Tokens;
                    calls += d.Calls;
                    cost += d.Usd;
                    priced += stats.Calendar.GetValueOrDefault(d.Day)?.Priced ?? 0;
                }
                var period = stride == 1 ? $"{day:yyyy-MM-dd}" : $"{day:yyyy-MM-dd} – {last:yyyy-MM-dd}";
                samples.Add(Point(day.ToString(days > 365 ? "yy.MM" : "MM.dd"), period, tokens, calls, priced, cost, stride == 1 ? day : null));
            }
        }
        return [.. samples];
    }

    private void RenderCalendar()
    {
        var s = _stats;
        if (s.Query.Today == default) return;
        var today = s.Query.Today;
        var days = s.Calendar.Where(p => p.Key >= s.Query.CalendarStart && p.Key <= today).ToDictionary(p => p.Key, p => p.Value);
        var values = days.ToDictionary(p => p.Key, p => _heatMetric.Selected switch { 0 => (double)p.Value.Tokens, 1 => p.Value.Sessions, _ => p.Value.Calls });
        _heat.Set(values, today, s.Query.Weeks, s.Query.Day);
        var active = days.Values.Count(d => d.IsActive);
        var streak = DashboardMetrics.Streak(days, today);
        var clipped = streak > 0 && (days.TryGetValue(today, out var current) && current.IsActive ? today : today.AddDays(-1)).AddDays(1 - streak) == s.Query.CalendarStart;
        var marker = clipped ? "+" : string.Empty;
        _activeDays.Text = active.ToString();
        _streak.Text = Tr.Of($"近 {s.Query.Weeks} 周，连续活跃 {streak}{marker} 天", $"{s.Query.Weeks} weeks, {streak}{marker}-day streak");
        _streak.Describe(Tr.Of("日历独立展示近期活动，选择日期可查看当日数据。", "The calendar shows recent activity independently of the selected range. Choose a day to inspect it."));
    }

    private static string PriceCoverage(int priced, int total) => Tr.Of($"本地估价覆盖 {priced:N0} / {total:N0} 次请求", $"Local prices for {priced:N0} of {total:N0} requests");
}
