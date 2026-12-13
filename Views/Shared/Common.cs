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
    public static StackBar.Part[] Parts(Mix mix, double scale = 1) =>
        [.. Cats.All.Where(c => mix[c] > 0).Select(c => new StackBar.Part(Tr.Name(c), mix[c] * scale, Palette.Of(c),
            $"{Tr.Name(c)} · ≈{Fmt.Exact(mix[c])} · {Fmt.Percent(mix.Share(c))}"))];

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
        if (index >= a.Head) return Tr.Of("当前 · 下一次请求", "Current · next request");
        var s = a.Steps[index];
        var count = a.Turns.Length > s.Turn ? a.Turns[s.Turn].StepCount : 0;
        return Tr.Of($"第 {s.Turn + 1} 轮 · 第 {s.IndexInTurn + 1}/{count} 步", $"Turn {s.Turn + 1} · step {s.IndexInTurn + 1}/{count}");
    }
}

/// <summary>The current window at a glance: usage against capacity, the category bar and its legend.</summary>
internal sealed class ContextCard
{
    private readonly TextBlock _used = Num(Fmt.None, 24), _limit = Text(null, 11.5, K.Muted), _percent = Num(Fmt.None, 24), _foot = Text(null, 10.5, K.Muted, wrap: true);
    private readonly Border _badge = new();
    private readonly StackBar _bar = new(12);
    private readonly Border _legend = new();
    private (Mix, long?, long?, int?, bool, string?)? _key;
    private double _shownUsed, _shownPercent;
    public Border Root { get; }

    public ContextCard(bool compact = false)
    {
        _percent.HorizontalAlignment = HorizontalAlignment.Right;
        _limit.Margin = new Thickness(0, 0, 0, 3); _limit.VerticalAlignment = VerticalAlignment.Bottom;
        var caption = Text(Tr.Of("窗口占用", "of window"), 10.5, K.Muted).Right();
        var head = Cols("Auto,*,Auto", 6, Col(0, Row(5, _used, _limit)), new Panel(), Col(0, _percent, caption));
        var title = Header(TablerIconKind.Stack2, Tr.Of("当前上下文", "Current context"), _badge, Palette.Indigo);
        Root = Card(Col(compact ? 8 : 10, title, head, _bar, _legend, _foot), compact ? 12 : 14);
    }

    public void Update(SessionSnapshot s, int warningPercent)
    {
        var w = s.Window; var mix = s.Analysis.Current;
        var key = (mix, w.Used, w.Capacity, w.CompressionPercent, w.AwaitingMeasurement, w.Source);
        if (_key == key) return;
        _key = key;
        var estimate = mix.Total;
        var used = w.AwaitingMeasurement || w.Used is null ? estimate : w.Used.Value;
        var ratio = w.Capacity is > 0 ? (double)used / w.Capacity.Value : (double?)null;
        Anim.Count(_used, _shownUsed, used, v => (w.Used is null || w.AwaitingMeasurement ? "≈" : string.Empty) + Fmt.Tokens((long)v));
        _shownUsed = used;
        _limit.Text = w.Capacity is > 0 ? $"/ {Fmt.Tokens(w.Capacity)} tokens" : "tokens";
        Anim.Count(_percent, _shownPercent, ratio ?? 0, v => ratio is null ? Fmt.None : Fmt.Percent(v));
        _shownPercent = ratio ?? 0;
        var (label, color) = Shared.Pressure(s, warningPercent);
        _badge.Child = Chip(label, color, strong: true);
        // The filled length follows the measured occupancy; the split inside it follows the estimate.
        var scale = estimate > 0 ? (double)used / estimate : 1;
        var threshold = w.CompressionPercent is { } p ? p / 100d : -1;
        _bar.Set(Shared.Parts(mix, scale), w.Capacity ?? 0, threshold, threshold);
        _legend.Child = Shared.Legend(mix);
        var parts = new List<string> { Tr.Of($"估算合计 ≈{Fmt.Tokens(estimate)}", $"Estimated ≈{Fmt.Tokens(estimate)}") };
        if (w.Used is { } actual && !w.AwaitingMeasurement) parts.Add(Tr.Of($"实测 {Fmt.Tokens(actual)}", $"measured {Fmt.Tokens(actual)}"));
        if (ratio is { } r && threshold > 0 && w.Capacity is { } cap && r < threshold)
            parts.Add(Tr.Of($"距自动压缩 {Fmt.Tokens((long)(cap * threshold) - used)}", $"{Fmt.Tokens((long)(cap * threshold) - used)} to compaction"));
        if (w.MeasuredAt is { } at) parts.Add(Fmt.Clock(at));
        _foot.Text = string.Join(" · ", parts);
        _foot.Tip(Tr.Of("条形图按模型完整窗口绘制，斜线区为自动压缩预留；类别拆分为本地估算，填充长度取服务商实测。",
            "The bar spans the whole model window; the hatched zone is reserved for automatic compaction. The split is a local estimate, the filled length is measured."));
    }
}