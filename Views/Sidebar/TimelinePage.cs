using System.Collections.Immutable;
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

/// <summary>How the window grew request by request, with a pinned step explained underneath.</summary>
internal sealed class TimelinePage : IPage
{
    private readonly SessionEngine _engine;
    private readonly TimelineChart _chart = new() { Height = 208 };
    private readonly Segmented _grain, _mode, _curve;
    private readonly Border _detail = new(), _events = new(), _empty = new();
    private readonly StackPanel _body;
    private readonly Button _overview;
    private SessionSnapshot _snapshot = SessionSnapshot.Empty;
    private int _pinned = -1, _eventFilter;
    private bool _fit;
    private object? _barKey, _detailKey, _eventKey;
    public Control Root { get; }

    public TimelinePage(SessionEngine engine)
    {
        _engine = engine;
        var s = engine.Settings;
        _grain = new Segmented([Tr.Of("步骤", "Step"), Tr.Of("轮次", "Turn")], s.TimelineByTurn ? 1 : 0);
        _mode = new Segmented([Tr.Of("总量", "Total"), Tr.Of("增量", "Delta")], s.TimelineDelta ? 1 : 0);
        _curve = new Segmented([Tr.Of("时长", "Time"), Tr.Of("速度", "Speed"), Tr.Of("缓存", "Cache"), Tr.Of("无", "Off")], Math.Clamp(s.TimelineCurve, 0, 3));
        _overview = IconButton(TablerIconKind.ArrowsHorizontal, Tr.Of("总览：把整段会话压进面板宽度", "Overview: fit the whole session"));
        _overview.Click += (_, _) => { _fit = !_fit; _overview.Classes.Set("Secondary", _fit); _overview.Classes.Set("Ghost", !_fit); _barKey = null; Render(true); };
        _grain.Changed += _ => { _pinned = -1; _barKey = null; Render(true); };
        _mode.Changed += _ => { _barKey = null; Render(true); };
        _curve.Changed += _ => { _barKey = null; Render(false); };
        _chart.Picked += index => { _pinned = index; _detailKey = null; Render(false); };
        var toolbar = Wrap(6, _grain, _mode, _curve, _overview);
        var chartCard = Card(Col(8, Header(TablerIconKind.ChartBar, Tr.Of("上下文时间线", "Context timeline"), null, Palette.Teal), toolbar, _chart,
            Text(Tr.Of("点击柱子固定该步；Shift+滚轮或拖动可平移。", "Click a bar to pin it. Shift+wheel or drag to pan."), 10.5, K.Muted, wrap: true)));
        _body = Col(10, chartCard.Enter(0), _detail.Enter(1), _events.Enter(2));
        _empty.Child = Empty(TablerIconKind.ChartBar, Tr.Of("还没有模型请求", "No model requests yet"), Tr.Of("发送一条消息后，这里会逐步画出上下文的增长。", "Send a message and the growth of the context is drawn here."));
        Root = new Panel { Children = { _body, _empty } };
    }

    public void Pin(int stepIndex)
    {
        if (_grain.Selected == 1) _grain.Select(0, false);
        _pinned = stepIndex; _barKey = null; _detailKey = null;
        Render(false);
        _chart.Select(stepIndex);
    }

    public void Update(SessionSnapshot snapshot) { _snapshot = snapshot; Render(false); }

    private bool ByTurn => _grain.Selected == 1;

    private void Render(bool restart)
    {
        var a = _snapshot.Analysis;
        var has = a.Steps.Length > 0;
        _body.IsVisible = has; _empty.IsVisible = !has;
        if (!has) return;
        var bars = Bars(a);
        var barKey = (a.Steps, ByTurn, _mode.Selected, _curve.Selected, _fit, Palette.Accessible);
        if (!barKey.Equals(_barKey))
        {
            _barKey = barKey;
            _chart.FitAll = _fit || bars.Length > _engine.Settings.TimelineOverviewSteps;
            _chart.CurveFormat = _curve.Selected switch { 0 => v => Fmt.Duration(v), 1 => v => v.ToString("0"), _ => v => v.ToString("0") + "%" };
            _chart.TipOf = i => Tip(a, i);
            _chart.Set(bars, _mode.Selected == 1, restart);
        }
        var index = Math.Clamp(_pinned < 0 ? bars.Length - 1 : _pinned, 0, bars.Length - 1);
        if (_chart.Selected != index) _chart.Select(index, _pinned >= 0);
        var detailKey = (a.Steps, index, ByTurn, _engine.Settings.ShowCostEstimates);
        if (!detailKey.Equals(_detailKey)) { _detailKey = detailKey; _detail.Child = ByTurn ? TurnDetail(a, index) : StepDetail(a, index); }
        var eventKey = (a.Events, _eventFilter);
        if (!eventKey.Equals(_eventKey)) { _eventKey = eventKey; _events.Child = EventList(a); }
    }

    private double? Metric(StepInfo s) => _curve.Selected switch
    {
        0 => s.Seconds,
        1 => s.Actual?.Throughput is { } v and <= 1000 ? v : null, // faster readings are stream buffering, not generation
        2 => s.Actual?.CacheRatio * 100,
        _ => null
    };

    private TimelineBar[] Bars(SessionAnalysis a)
    {
        var delta = _mode.Selected == 1;
        if (!ByTurn) return [.. a.Steps.Select(s => new TimelineBar(Shared.StepName(a, s.Index), delta ? s.InputDelta : s.InputMix, Metric(s), s.Flags, s.Turn))];
        var list = new List<TimelineBar>();
        var previous = Mix.Zero;
        foreach (var turn in a.Turns)
        {
            if (turn.StepCount == 0) continue;
            var steps = a.Steps.Slice(turn.FirstStep, turn.StepCount);
            var last = steps[^1];
            double? curve = _curve.Selected == 0 ? steps.Sum(s => s.Seconds ?? 0) : Metric(last);
            list.Add(new(Tr.Of($"第 {turn.Index + 1} 轮", $"Turn {turn.Index + 1}"), delta ? last.InputMix.Minus(previous) : last.InputMix, curve,
                [.. steps.SelectMany(s => s.Flags).Distinct()], turn.Index));
            previous = last.InputMix;
        }
        return [.. list];
    }

    private string Tip(SessionAnalysis a, int index)
    {
        if (ByTurn)
        {
            var turns = a.Turns.Where(t => t.StepCount > 0).ToArray();
            if (index >= turns.Length) return string.Empty;
            var last = a.Steps[turns[index].FirstStep + turns[index].StepCount - 1];
            return Tr.Of($"第 {turns[index].Index + 1} 轮 · {turns[index].StepCount} 步\n≈{Fmt.Exact(last.InputMix.Total)} 词元\n{turns[index].UserBrief}",
                $"Turn {turns[index].Index + 1} · {turns[index].StepCount} steps\n≈{Fmt.Exact(last.InputMix.Total)} tokens\n{turns[index].UserBrief}");
        }
        var s = a.Steps[index];
        var lines = new List<string> { Shared.StepName(a, index) + " · " + Fmt.Clock(s.Started), $"≈{Fmt.Exact(s.InputMix.Total)}  (Δ {Fmt.Signed(s.InputDelta.Total, false)})" };
        if (s.Actual is { } actual) lines.Add(Tr.Of($"实际输入 {Fmt.Exact(actual.Input)} · 输出 {Fmt.Exact(actual.Output)}", $"Actual in {Fmt.Exact(actual.Input)} · out {Fmt.Exact(actual.Output)}"));
        foreach (var flag in s.Flags) lines.Add("⚑ " + Tr.Name(flag));
        return string.Join('\n', lines);
    }

    private Control StepDetail(SessionAnalysis a, int index)
    {
        var s = a.Steps[index];
        var turn = a.Turns.Length > s.Turn ? a.Turns[s.Turn] : null;
        var chips = Wrap(5);
        void Add(string text, Color color, string? tip = null) => chips.Children.Add(Chip(text, color).Tip(tip));
        if (s.Actual is { } u)
        {
            Add(Tr.Of($"实际输入 {Fmt.Tokens(u.Input)}", $"Actual in {Fmt.Tokens(u.Input)}"), Palette.Blue, Tr.Of("服务商上报的本次请求输入词元，含缓存命中。", "Provider-reported input tokens of this request, cached tokens included."));
            Add(Tr.Of($"输出 {Fmt.Tokens(u.Output)}", $"Out {Fmt.Tokens(u.Output)}"), Palette.Pink);
            if (u.Reasoning is > 0 && _engine.Settings.ShowReasoning) Add(Tr.Of($"其中推理 {Fmt.Tokens(u.Reasoning)}", $"Reasoning {Fmt.Tokens(u.Reasoning)}"), Palette.Violet);
            if (_engine.Settings.ShowCache && u.CacheRatio is { } hit) Add(Tr.Of($"缓存 {Fmt.Percent(hit)}", $"Cache {Fmt.Percent(hit)}"), Palette.Teal, Tr.Of("缓存读取 ÷ 本次输入。", "Cache reads ÷ this request's input."));
            if (_engine.Settings.ShowPerformance && u.Throughput is { } speed and <= 1000) Add(Fmt.Rate(speed), Palette.Violet, Tr.Of("输出词元 ÷ 生成时间（首个输出到完成）。", "Output tokens ÷ generation time (first output to completion)."));
            if (_engine.Settings.ShowPerformance && u.TimeToFirstToken is { } wait) Add(Tr.Of($"首字 {Fmt.Duration(wait)}", $"TTFT {Fmt.Duration(wait)}"), Palette.Slate);
            if (u.Retries > 0) Add(Tr.Of($"重试 {u.Retries} 次", $"{u.Retries} retries"), Palette.Amber);
        }
        else Add(Tr.Of($"估算输出 ≈{Fmt.Tokens(s.OutputEstimate)}", $"Est. out ≈{Fmt.Tokens(s.OutputEstimate)}"), Palette.Pink, Tr.Of("统计库中没有与此步匹配的请求记录。", "No request record matched this step."));
        if (_engine.Settings.ShowPerformance && s.Seconds is { } seconds) Add(Tr.Of($"耗时 {Fmt.Duration(seconds)}", $"{Fmt.Duration(seconds)}"), Palette.Slate, Tr.Of("模型活跃时间，不含工具执行与等待确认。", "Model-active time, excluding tool runs and approvals."));
        if (_engine.Settings.ShowTools && s.ToolCount > 0) Add(Tr.Of($"工具 {s.ToolCount} · {Fmt.Duration(s.ToolSeconds)}", $"{s.ToolCount} tools · {Fmt.Duration(s.ToolSeconds)}"), Palette.Teal);
        if (s.UsdCost is { } cost && _engine.Settings.ShowCostEstimates) Add(Fmt.Usd(cost), Palette.Green);
        foreach (var flag in s.Flags) Add(Tr.Name(flag), Palette.Of(flag));

        var previous = index > 0 ? a.Steps[index - 1].InputMix : (Mix?)null;
        var bar = new StackBar(10);
        bar.Set(Shared.Parts(s.InputMix));
        var browse = Action(Tr.Of("浏览此步上下文", "Browse this request"), "Secondary", TablerIconKind.ListDetails);
        browse.IsVisible = _engine.Settings.ShowBrowser;
        browse.Click += (_, _) => _engine.Navigate($"browser:{index}");
        var title = Cols("*,Auto", 8, Col(1, Text(Shared.StepName(a, index), 13, K.Ink, FontWeight.SemiBold), Text(s.Actual?.Model ?? string.Empty, 11, K.Muted)),
            Row(6, Chip($"Δ {Fmt.Signed(s.InputDelta.Total)}", s.InputDelta.Total >= 0 ? Palette.Green : Palette.Red, strong: true), Text(Fmt.Clock(s.Started), 11, K.Muted)));
        var body = Col(9, title, chips);
        if (_engine.Settings.AllowContentPreview && turn is { UserBrief.Length: > 0 }) body.Children.Add(Brief(Tr.Of("用户", "User"), turn.UserBrief));
        if (_engine.Settings.AllowContentPreview && s.InBrief.Length > 0) body.Children.Add(Brief(Tr.Of("输入", "In"), s.InBrief));
        if (_engine.Settings.AllowContentPreview && s.ResponseBrief.Length > 0) body.Children.Add(Brief(Tr.Of("回复", "Response"), s.ResponseBrief));
        body.Children.Add(bar);
        body.Children.Add(Shared.Legend(s.InputMix, previous));
        if (s.Actual?.Input is { } input)
            body.Children.Add(Text(Tr.Of($"本地重放 {Fmt.Exact(s.Context.Total)} · 输入差值 {Fmt.Signed(input - s.Context.Total)}。分类已按上报输入校准。",
                $"Local replay {Fmt.Exact(s.Context.Total)} · difference {Fmt.Signed(input - s.Context.Total)}. Categories are aligned to reported input."), 11, K.Muted, wrap: true));
        body.Children.Add(browse);
        browse.HorizontalAlignment = HorizontalAlignment.Left;
        return Card(body);
    }

    private Control TurnDetail(SessionAnalysis a, int index)
    {
        var turns = a.Turns.Where(t => t.StepCount > 0).ToArray();
        if (index >= turns.Length) return new Panel();
        var turn = turns[index];
        var steps = a.Steps.Where(s => s.Turn == turn.Index).ToArray();
        var last = steps[^1];
        var before = steps[0].Index > 0 ? a.Steps[steps[0].Index - 1].InputMix : (Mix?)null;
        var chips = Wrap(5,
            Chip(Tr.Of($"{steps.Length} 步", $"{steps.Length} steps"), Palette.Teal),
            Chip(Tr.Of($"输入 {Fmt.Tokens(steps.Sum(s => s.Actual?.Input ?? 0))}", $"In {Fmt.Tokens(steps.Sum(s => s.Actual?.Input ?? 0))}"), Palette.Blue).Tip(Tr.Of("轮内各次请求的输入之和；同一段上下文每步都会重新发送。", "Sum over the turn's requests; the same context is re-sent on every step.")),
            Chip(Tr.Of($"输出 {Fmt.Tokens(steps.Sum(s => s.Actual?.Output ?? s.OutputEstimate))}", $"Out {Fmt.Tokens(steps.Sum(s => s.Actual?.Output ?? s.OutputEstimate))}"), Palette.Pink),
            Chip(Tr.Of($"耗时 {Fmt.Duration(steps.Sum(s => (s.Seconds ?? 0) + s.ToolSeconds))}", Fmt.Duration(steps.Sum(s => (s.Seconds ?? 0) + s.ToolSeconds))), Palette.Slate),
            Chip(Tr.Of($"工具 {steps.Sum(s => s.ToolCount)}", $"{steps.Sum(s => s.ToolCount)} tools"), Palette.Teal));
        if (_engine.Settings.ShowCostEstimates && steps.Any(s => s.UsdCost.HasValue)) chips.Children.Add(Chip(Fmt.Usd(steps.Sum(s => s.UsdCost ?? 0)), Palette.Green));
        if (turn.Steered) chips.Children.Add(Chip(Tr.Of("含轮内追加", "Steered"), Palette.Blue));
        var bar = new StackBar(10);
        bar.Set(Shared.Parts(last.InputMix));
        var title = Cols("*,Auto", 8, Text(Tr.Of($"第 {turn.Index + 1} 轮", $"Turn {turn.Index + 1}"), 13, K.Ink, FontWeight.SemiBold), Text(Fmt.Stamp(turn.Started), 11, K.Muted));
        return Card(Col(9, title, chips, _engine.Settings.AllowContentPreview && turn.UserBrief.Length > 0 ? Brief(Tr.Of("用户", "User"), turn.UserBrief) : null, bar, Shared.Legend(last.InputMix, before)));
    }

    private static Grid Brief(string label, string text)
    {
        var tag = new Border { Child = Text(label, 10.5, K.Muted), Padding = new Thickness(6, 2), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), MinWidth = 40, VerticalAlignment = VerticalAlignment.Top };
        ((TextBlock)tag.Child!).HorizontalAlignment = HorizontalAlignment.Center;
        tag.Bind(Border.BorderBrushProperty, K.Line60);
        var value = Text(text, 11.5, K.Ink, wrap: true);
        value.MaxLines = 3; value.TextTrimming = TextTrimming.CharacterEllipsis;
        return Cols("Auto,*", 8, tag, value);
    }

    private static readonly EventKind[][] Filters =
    [
        [], [EventKind.Inject, EventKind.SkillLoad, EventKind.BackgroundJob, EventKind.Steer], [EventKind.Compaction, EventKind.CompactionFailed], [EventKind.Prune],
        [EventKind.ModelSwitch], [EventKind.Subagent, EventKind.Error, EventKind.Canceled]
    ];

    private Control EventList(SessionAnalysis a)
    {
        string[] names = [Tr.Of("全部", "All"), Tr.Of("注入", "Inject"), Tr.Of("压缩", "Compact"), Tr.Of("剪枝", "Prune"), Tr.Of("切换", "Switch"), Tr.Of("其他", "Other")];
        Color[] colors = [Palette.Slate, Palette.Green, Palette.Red, Palette.Violet, Palette.Slate, Palette.Indigo];
        var chips = Wrap(5);
        for (var i = 0; i < names.Length; i++)
        {
            var filter = i;
            var count = i == 0 ? a.Events.Length : a.Events.Count(e => Filters[filter].Contains(e.Kind));
            var chip = Chip($"{names[i]} {count}", colors[i], strong: i == _eventFilter);
            chip.Opacity = i == _eventFilter ? 1 : 0.7; chip.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            chip.PointerPressed += (_, _) => { _eventFilter = filter; Render(false); };
            chips.Children.Add(chip);
        }
        var list = Col(1);
        var shown = a.Events.Where(e => _eventFilter == 0 || Filters[_eventFilter].Contains(e.Kind)).Reverse().Take(60).ToArray();
        foreach (var e in shown) list.Children.Add(EventRow(e, () => Pin(Math.Min(e.Step, a.Steps.Length - 1))));
        if (shown.Length == 0) list.Children.Add(Text(Tr.Of("没有此类事件。", "No events of this kind."), 11.5, K.Muted).Margin(4, 8));
        return Card(Col(8, Header(TablerIconKind.Bolt, Tr.Of("上下文事件", "Context events"), null, Palette.Amber), chips, list));
    }

    internal static Control EventRow(ContextEvent e, Action onClick)
    {
        var color = Palette.Of(e.Kind);
        var icon = new TablerIcon { Kind = Shared.Icon(e.Kind), Size = 13, Width = 13, Height = 13, Foreground = Palette.Solid(color), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        var text = Col(1, Text(e.Title, 12, K.Ink, FontWeight.Medium));
        var meta = Tr.Of($"第 {e.Turn + 1} 轮 · 第 {e.Step + 1} 步 · {Fmt.Clock(e.Time)}", $"Turn {e.Turn + 1} · step {e.Step + 1} · {Fmt.Clock(e.Time)}");
        text.Children.Add(Text(e.Detail is { Length: > 0 } ? $"{e.Detail} · {meta}" : meta, 10.5, K.Muted, wrap: true));
        var grid = Cols("Auto,Auto,*,Auto", 7, icon, Chip(Tr.Name(e.Kind), color), text);
        ((Control)grid.Children[1]).VerticalAlignment = VerticalAlignment.Top;
        if (e.TokenDelta is { } delta && delta != 0) grid.Children.Add(Colored(Fmt.Signed(delta), delta > 0 ? Palette.Amber : Palette.Green, 11.5, FontWeight.SemiBold).At(3));
        return Clickable(grid, onClick, 5);
    }
}
