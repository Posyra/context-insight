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

internal interface IPage
{
    Control Root { get; }
    void Update(SessionSnapshot snapshot);
}

internal static class Shared
{
    public static string CacheCoverage(UsageSummary usage) => Tr.Of(
        $"{usage.CacheReports:N0} / {usage.Calls:N0} 次请求有可核对的缓存量。只用这些请求的输入计算命中率，历史记录中的零值可能表示未上报。",
        $"Cache counts available for {usage.CacheReports:N0} of {usage.Calls:N0} calls. Only paired inputs are used. Stored zeros may mean missing data.");

    public static string UsageCoverage(UsageSummary usage)
    {
        if (usage.Reports == 0) return Tr.Of("尚无可用的用量上报。", "No usage reports yet.");
        var mean = Fmt.Tokens(usage.Total / usage.Reports);
        return Tr.Of($"{usage.Reports:N0} / {usage.Calls:N0} 次请求有上报，平均 {mean} 词元",
            $"{usage.Reports:N0} of {usage.Calls:N0} calls reported usage, {mean} tokens on average");
    }

    public static DonutChart.Slice[] TokenSlices(UsageSummary usage, InsightSettings settings)
    {
        var slices = new List<DonutChart.Slice>(5);
        void Add(string name, long tokens, Color color)
        {
            if (tokens > 0) slices.Add(new(name, tokens, color, $"{name}\n{Fmt.Exact(tokens)}   {Fmt.Percent((double)tokens / usage.Total)}"));
        }
        if (settings.ShowCache && usage.Cached > 0)
        {
            Add(Tr.Of("缓存输入", "Cached"), usage.Cached, Palette.Of(Cat.ToolResults));
            Add(Tr.Of("其他输入", "Other input"), usage.Input - usage.Cached, Palette.Of(Cat.Answer));
        }
        else Add(Tr.Of("输入", "Input"), usage.Input, Palette.Of(Cat.Answer));
        if (settings.ShowReasoning && usage.Reasoning > 0)
        {
            Add(Tr.Of("推理输出", "Reasoning"), usage.Reasoning, Palette.Of(Cat.Reasoning));
            Add(Tr.Of("其他输出", "Other output"), usage.Output - usage.Reasoning, Palette.Of(Cat.ToolCalls));
        }
        else Add(Tr.Of("输出", "Output"), usage.Output, Palette.Of(Cat.ToolCalls));
        Add(Tr.Of("未拆分用量", "Unsplit"), usage.Unsplit, Palette.Of(Cat.Residual));
        return [.. slices];
    }

    public static StackBar.Part[] Parts(Mix mix, double scale = 1) =>
        [.. Cats.All.Where(c => mix[c] > 0).Select(c => new StackBar.Part(Tr.Name(c), mix[c] * scale, Palette.Of(c),
            $"{Tr.Name(c)}\n≈{Fmt.Exact(mix[c])}  ({Fmt.Percent(mix.Share(c))})"))];

    /// <summary>One legend line per category. With a baseline each line also shows what changed.</summary>
    public static StackPanel Legend(Mix mix, Mix? baseline = null, bool hideEmpty = true)
    {
        var panel = Col(0);
        foreach (var c in Cats.All)
        {
            var value = mix[c];
            var delta = baseline is { } b ? value - b[c] : 0;
            if (hideEmpty && value == 0 && delta == 0) continue;
            panel.Children.Add(Kit.Legend(Palette.Of(c), Tr.Name(c), Fmt.Approx(value), Fmt.Percent(mix.Share(c), 0),
                delta != 0 ? Fmt.Signed(delta) : null, delta > 0 ? Palette.Green : Palette.Red, value == 0));
        }
        return panel;
    }

    public static Color Of(Severity s) => s switch { Severity.Critical => Palette.Red, Severity.Warn => Palette.Amber, Severity.Good => Palette.Green, _ => Palette.Blue };

    public static TablerIconKind Icon(EventKind k) => k switch
    {
        EventKind.Compaction or EventKind.CompactionFailed => TablerIconKind.Scissors, EventKind.Prune => TablerIconKind.Eraser,
        EventKind.Inject => TablerIconKind.Plus, EventKind.SkillLoad => TablerIconKind.Book2, EventKind.ModelSwitch => TablerIconKind.Switch3,
        EventKind.Subagent => TablerIconKind.Robot, EventKind.Steer => TablerIconKind.MessageForward, EventKind.BackgroundJob => TablerIconKind.Clock,
        EventKind.Error => TablerIconKind.AlertTriangle, _ => TablerIconKind.PlayerStop
    };

    public static (string Label, Color Color) Pressure(SessionSnapshot s, int warningPercent)
    {
        var w = s.Window;
        if (w.AwaitingMeasurement) return (Tr.Of("压缩后待测", "Compacted"), Palette.Slate);
        if (s.Occupied is not { } used) return (w.Used is >= 0 ? Tr.Of("容量未知", "No limit") : Tr.Of("待测量", "Not measured"), Palette.Slate);
        if (used >= 1) return (Tr.Of("窗口已满", "Full"), Palette.Red);
        if (w.CompressionPercent is { } p && used >= p / 100d) return (Tr.Of("已达压缩线", "Compact soon"), Palette.Red);
        if (used >= warningPercent / 100d) return (Tr.Of("占用偏高", "High"), Palette.Amber);
        return (Tr.Of("余量充足", "Healthy"), Palette.Green);
    }

    public static string ReadingSource(WindowReading reading) => reading.Source switch
    {
        "ProviderReported" => Tr.Of("服务商上报", "Provider"),
        "Ledger" => Tr.Of("上次请求记录", "Last request"),
        "Estimated" => Tr.Of("宿主估算", "Host estimate"),
        "AfterReset" => Tr.Of("压缩后重估", "Recalculated"),
        _ => Tr.Of("本地估算", "Local estimate")
    };

    public static string Source(PrefixSource source) => source switch
    {
        PrefixSource.Live => Tr.Of("本轮生成快照", "Live request"), PrefixSource.Observed => Tr.Of("最近一次生成快照", "Last observed request"),
        PrefixSource.Stored => Tr.Of("已保存的计数", "Stored counts"), PrefixSource.Configured => Tr.Of("按助手配置估算", "Assistant configuration"),
        _ => Tr.Of("不可用", "Unavailable")
    };

    public static string StepName(SessionAnalysis a, int index)
    {
        if (index >= a.Head) return Tr.Of("当前（下次请求）", "Current (next request)");
        var s = a.Steps[index];
        var count = a.Turns.Length > s.Turn ? a.Turns[s.Turn].StepCount : 0;
        return Tr.Of($"第 {s.Turn + 1} 轮  第 {s.IndexInTurn + 1}/{count} 步", $"Turn {s.Turn + 1}, step {s.IndexInTurn + 1}/{count}");
    }
}

/// <summary>A shared, width-constrained reading used by the drawer and the composer flyout.</summary>
internal sealed class ContextCard
{
    private readonly TextBlock _used = Num(Fmt.None, 24).Named("WindowUsed");
    private readonly TextBlock _percent = Num(Fmt.None, 23).Named("WindowPercent");
    private readonly TextBlock _limit = Text(null, 11, K.Muted, wrap: true);
    private readonly MetricStrip _foot = new(13);
    private readonly TextBlock _source = Text(null, 11, K.Muted, wrap: true);
    private readonly Border _badge = new();
    private readonly StackBar _bar = new(12);
    private readonly Border _legend = new();
    private object? _key;
    private double _shownUsed, _shownPercent;
    private IDisposable? _valueMotion, _ratioMotion;
    public Border Root { get; }

    public ContextCard(bool compact = false, Control? action = null)
    {
        _source.TextAlignment = TextAlignment.Right;
        var head = new Grid { ColumnDefinitions = new("1.35*,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 6, RowSpacing = 1 };
        head.Children.Add(FitNumber(_used).At(0));
        head.Children.Add(FitNumber(_percent, true).At(1));
        head.Children.Add(_limit.At(0, 1));
        head.Children.Add(_source.At(1, 1));
        var title = Header(TablerIconKind.Stack2, Tr.Of("当前上下文", "Context"), _badge, Palette.Indigo);
        var body = Col(compact ? 8 : 10, title, head, _bar, _legend, Rule(), _foot);
        if (action is not null) body.Children.Add(action);
        Root = Card(body, compact ? 12 : 14).Named("ContextCard");
    }

    public void Update(SessionSnapshot s, int warningPercent)
    {
        var w = s.Window;
        var reading = s.Reading;
        var key = (reading, w.CompressionPercent, warningPercent, Palette.Accessible, Fmt.Compact, Tr.Chinese);
        if (key.Equals(_key)) return;
        _key = key;
        var used = reading.Used;
        var ratio = reading.Ratio;
        var prefix = reading.IsReported ? string.Empty : "≈";
        _valueMotion?.Dispose();
        _ratioMotion?.Dispose();
        _valueMotion = Anim.Count(_used, _shownUsed, used, v => prefix + Fmt.Tokens((long)v));
        _shownUsed = used;
        _limit.Text = reading.Capacity is > 0 ? $"/ {Fmt.Tokens(reading.Capacity)} tokens" : Tr.Of("窗口容量未知", "Unknown limit");
        _ratioMotion = Anim.Count(_percent, _shownPercent, ratio ?? 0, v => ratio is null ? Fmt.None : Fmt.Percent(v));
        _shownPercent = ratio ?? 0;
        _source.Text = Shared.ReadingSource(reading);
        var (label, color) = Shared.Pressure(s, warningPercent);
        _badge.Child = Chip(label, color, strong: true);
        var threshold = w.CompressionPercent is { } p && reading.Capacity is > 0 ? p / 100d : -1;
        _bar.Set(Shared.Parts(reading.Parts), reading.Capacity ?? 0, threshold, threshold);
        _legend.Child = Shared.Legend(reading.Parts);
        _foot.Items.Clear();
        if (reading.IsReported)
            _foot.Add(Tr.Of("下次输入", "Next input"), Fmt.Approx(reading.NextEstimate));
        if (threshold > 0 && reading.Capacity is { } cap)
        {
            var margin = (long)Math.Floor(cap * threshold) - used;
            if (margin > 0) _foot.Add(Tr.Of("距压缩线", "To threshold"), Fmt.Tokens(margin));
            else _foot.Add(Tr.Of("已达压缩线", "Threshold reached"), $"{w.CompressionPercent}%");
        }
        if (_foot.Items.Count == 0)
            _foot.Items.Add(Text(Tr.Of("尚无模型窗口读数，按本地可见内容估算。", "Estimated from the visible prompt until usage is available."), 11, K.Muted, wrap: true));
        _foot.Tip(Tr.Of("上次请求的输入与输出合计决定窗口占用。分类为估算，差额含请求封装、分词差异或无法直接测量的内容。下次输入会随新增内容变化。",
            "The last input plus output sets occupancy. The split is estimated. Residuals can include framing, tokenizer differences and opaque content. The next input can change."));
        _used.Tip($"{Fmt.Exact(used)} / {Fmt.Exact(reading.Capacity)} tokens");
    }
}
