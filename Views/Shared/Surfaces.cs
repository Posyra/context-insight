using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Animation;
using Avalonia.Threading;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>Subscribes a surface to the engine only while its root is in the visual tree.</summary>
internal abstract class LiveSurface : IDisposable
{
    protected readonly SessionEngine Engine;
    private bool _attached, _disposed;
    public Border Root { get; } = new();

    protected LiveSurface(SessionEngine engine)
    {
        Engine = engine;
        Root.AttachedToVisualTree += Attached;
        Root.DetachedFromVisualTree += Detached;
    }

    private void Attached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_attached || _disposed) return;
        _attached = true;
        Engine.Changed += Changed;
        Update(Engine.Snapshot);
    }

    private void Detached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (!_attached) return;
        _attached = false;
        Engine.Changed -= Changed;
    }

    private void Changed()
    {
        if (Dispatcher.UIThread.CheckAccess()) { if (_attached) Update(Engine.Snapshot); }
        else Dispatcher.UIThread.Post(() => { if (_attached) Update(Engine.Snapshot); }, DispatcherPriority.Background);
    }

    protected abstract void Update(SessionSnapshot snapshot);

    public virtual void Dispose()
    {
        _disposed = true;
        Root.AttachedToVisualTree -= Attached;
        Root.DetachedFromVisualTree -= Detached;
        if (_attached) Engine.Changed -= Changed;
        _attached = false;
        Root.Child = null;
    }
}

/// <summary>The enriched flyout of the native context ring: window, recent growth and activity counts.</summary>
internal sealed class RingView : LiveSurface
{
    private readonly ContextCard _context = new(true);
    private readonly TimelineChart _recent = new() { Compact = true, Height = 46 };
    private readonly Border _counts = new(), _recentCard;
    private readonly Button _open;
    private readonly TextBlock _recentTitle = Text(null, 11.5, K.Muted, FontWeight.Medium, true);
    private readonly ScrollViewer _scroll;
    private object? _countKey, _recentKey;
    private int _first;

    public RingView(SessionEngine engine) : base(engine)
    {
        Root.Named("Ring");
        _open = Action(Tr.Of("打开洞察", "Open insights"), "Ghost", TablerIconKind.LayoutSidebarRight);
        _open.Click += (_, _) => Engine.Navigate("overview");
        _recentCard = Card(Col(6, Cols("*,Auto", 6, _recentTitle, _open), _recent), 12);
        _recent.Picked += i => Engine.InspectStep(_first + i);
        _scroll = Scroll(Col(8, _context.Root, _recentCard, _counts));
        _scroll.MaxHeight = 560;
        Root.Child = _scroll;
        Root.Margin = new Thickness(0, 0, 0, 6);
    }

    public void SetAvailableHeight(double height) => _scroll.MaxHeight = height > 0 ? Math.Clamp(height - 140, 160, 620) : 560;

    protected override void Update(SessionSnapshot s)
    {
        var a = s.Analysis;
        _context.Update(s, Engine.Settings.WarningPercent);
        var settings = Engine.Settings;
        _first = Math.Max(0, a.Steps.Length - settings.RecentSteps);
        _open.IsVisible = settings.ShowSidebar;
        _recentCard.IsVisible = settings.ShowRingTrend && a.Steps.Length > 0;
        _counts.IsVisible = settings.ShowRingActivity;
        var n = a.Steps.Length - _first;
        _recentTitle.Text = Tr.Of($"最近 {n} 步增量", $"Last {n} steps");
        _recent.IsHitTestVisible = Engine.CanNavigate("timeline");
        var recentKey = (a.ChatId, a.Steps, Palette.Accessible, _first);
        if (!recentKey.Equals(_recentKey))
        {
            _recentKey = recentKey;
            var first = _first;
            _recent.TipOf = i => { var step = a.Steps[first + i]; return $"{Shared.StepName(a, step.Index)}\nΔ {Fmt.Signed(step.InputDelta.Total, false)} → ≈{Fmt.Exact(step.InputMix.Total)}"; };
            _recent.Set([.. a.Steps.Skip(first).Select(x => new TimelineBar(string.Empty, x.InputDelta, null, [], x.Turn))], true);
        }
        var countKey = (a.ChatId, a.ToolCalls, a.Commands.Length, a.Files.Length, a.SkillLoads, a.Agents.Length, a.Events.Length, settings.ShowTools, settings.ShowActivity, settings.ShowSidebar, settings.ShowFleet);
        if (countKey.Equals(_countKey)) return;
        _countKey = countKey;
        var chips = Wrap(5);
        void Add(string text, Color color, TablerIconKind icon, string target)
        {
            var chip = Chip(text, color, icon);
            chips.Children.Add(Engine.CanNavigate(target) ? Clickable(chip, () => Engine.Navigate(target), 1, text) : chip);
        }
        if (settings.ShowTools) Add(Tr.Of($"工具 {a.ToolCalls}", $"{a.ToolCalls} tools"), Palette.Amber, TablerIconKind.Tool, "activity:tools");
        Add(Tr.Of($"命令 {a.Commands.Length}", $"{a.Commands.Length} commands"), Palette.Slate, TablerIconKind.Terminal2, "activity:commands");
        Add(Tr.Of($"文件 {a.Files.Length}", $"{a.Files.Length} files"), Palette.Green, TablerIconKind.Files, "activity:files");
        if (a.SkillLoads > 0) Add(Tr.Of($"技能 {a.SkillLoads}", $"{a.SkillLoads} skills"), Palette.Orange, TablerIconKind.Book2, "activity:events");
        if (settings.ShowFleet && a.Agents.Length > 0) Add(Tr.Of($"子代理 {a.Agents.Length}", $"{a.Agents.Length} subagents"), Palette.Indigo, TablerIconKind.Robot, "fleet");
        if (a.Events.Length > 0) Add(Tr.Of($"事件 {a.Events.Length}", $"{a.Events.Length} events"), Palette.Red, TablerIconKind.Bolt, "activity:events");
        _counts.Child = chips;
    }
}

/// <summary>The summary under a reply. It expands into the turn's steps, usage and timing.</summary>
internal sealed class FooterView : LiveSurface
{
    private readonly Guid _node;
    private readonly TextBlock _summary = Text(null, 11.5, K.Ink, wrap: true);
    private readonly TablerIcon _chevron = Icon(TablerIconKind.ChevronDown, 12);
    private readonly Border _detail = new() { IsVisible = false, Margin = new Thickness(0, 6, 0, 2) };
    private readonly Border _pill;
    private bool _open, _initialized;
    private object? _key, _detailKey;

    public FooterView(SessionEngine engine, Guid assistantNode) : base(engine)
    {
        _node = assistantNode;
        Root.Named($"Footer.{assistantNode:N}");
        _chevron.RenderTransformOrigin = RelativePoint.Center;
        _chevron.RenderTransform = TransformOperations.Parse("rotate(0deg)");
        if (Anim.Enabled) _chevron.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Anim.Standard), Easing = Anim.Spring }];
        var line = Cols("Auto,*,Auto", 6, Icon(TablerIconKind.ChartDonut, 13, K.Accent), _summary, _chevron);
        _pill = Clickable(line, Toggle, 6, Tr.Of("展开本轮的逐步统计", "Expand this turn's step statistics"));
        _pill.HorizontalAlignment = HorizontalAlignment.Stretch;
        _pill.CornerRadius = new CornerRadius(9);
        Root.Child = Col(0, _pill, _detail);
        Root.Margin = new Thickness(0, 2);
    }

    private void Toggle()
    {
        _open = !_open;
        _chevron.RenderTransform = TransformOperations.Parse(_open ? "rotate(180deg)" : "rotate(0deg)");
        if (_open) { _detailKey = null; Update(Engine.Snapshot); }
        Anim.Reveal(_detail, _open);
    }

    protected override void Update(SessionSnapshot s)
    {
        Root.IsVisible = Engine.Settings.ShowFooters;
        if (!Root.IsVisible) return;
        var settings = Engine.Settings;
        if (s.TurnOf(_node) is not var (_, steps) || steps.Length == 0)
        {
            _summary.Text = Tr.Of("本轮统计待记录", "Turn statistics pending");
            _pill.IsEnabled = false; _chevron.IsVisible = false;
            _detail.IsVisible = _open = false; _detail.Child = null; _key = _detailKey = null;
            return;
        }
        _pill.IsEnabled = true; _chevron.IsVisible = true;
        if (!_initialized)
        {
            _initialized = true;
            _open = settings.ExpandFooters;
            _detail.IsVisible = _open;
            if (_open) _chevron.RenderTransform = TransformOperations.Parse("rotate(180deg)");
        }
        var key = (steps[^1], steps.Length, settings.ShowCache, settings.ShowCostEstimates, settings.ShowPerformance, settings.ShowTools, settings.ShowReasoning, settings.ShowSidebar, settings.ShowTimeline, settings.ShowBrowser, settings.ShowFooterChart, Fmt.Compact, Palette.Accessible);
        if (!key.Equals(_key))
        {
            _key = key;
            long input = steps.Sum(x => x.Actual?.Input ?? 0), cached = steps.Sum(x => x.Actual?.Cached ?? 0), output = steps.Sum(x => x.Actual?.Output ?? x.OutputEstimate);
            var parts = new List<string>();
            if (input > 0) parts.Add($"↑ {Fmt.Tokens(input)}");
            parts.Add((steps.Any(x => x.Actual?.Output is not null) ? "↓ " : "↓ ≈") + Fmt.Tokens(output));
            if (settings.ShowCache && input > 0) parts.Add(Tr.Of($"缓存 {Fmt.Percent((double)cached / input, 0)}", $"cache {Fmt.Percent((double)cached / input, 0)}"));
            parts.Add(Tr.Of($"{steps.Length} 步", $"{steps.Length} steps"));
            var tools = steps.Sum(x => x.ToolCount);
            if (settings.ShowTools && tools > 0) parts.Add(Tr.Of($"{tools} 次工具", $"{tools} tools"));
            if (settings.ShowPerformance)
            {
                parts.Add(Fmt.Duration(steps.Sum(x => (x.Seconds ?? 0) + x.ToolSeconds)));
                var timed = steps.Where(x => x.Actual is { Output: > 0, GenerationSeconds: > 0.05 }).ToArray();
                if (timed.Length > 0)
                {
                    var rate = timed.Sum(x => (double)x.Actual!.Output!.Value) / timed.Sum(x => x.Actual!.GenerationSeconds!.Value);
                    if (rate <= 1000) parts.Add(Fmt.Rate(rate));
                }
            }
            if (settings.ShowCostEstimates && steps.Any(x => x.UsdCost.HasValue)) parts.Add(Fmt.Usd(steps.Sum(x => x.UsdCost ?? 0)));
            _summary.Text = string.Join("  ·  ", parts);
        }
        if (!_open || key.Equals(_detailKey)) return;
        _detailKey = key;
        _detail.Child = Detail(s.Analysis, steps);
    }

    private Control Detail(SessionAnalysis a, System.Collections.Immutable.ImmutableArray<StepInfo> steps)
    {
        var settings = Engine.Settings;
        long input = steps.Sum(x => x.Actual?.Input ?? 0), cached = steps.Sum(x => x.Actual?.Cached ?? 0), output = steps.Sum(x => x.Actual?.Output ?? x.OutputEstimate),
            reasoning = steps.Sum(x => x.Actual?.Reasoning ?? x.OutReasoning);
        var last = steps[^1];
        var tiles = new FlowGrid { MinColumnWidth = 102, MaxColumns = 5, Gap = 7, BalanceRows = true };
        void Tile(string caption, string value, string? note, Color color, string? tip = null) =>
            tiles.Children.Add(StatTile(caption, value, note, color, tip));
        Tile(Tr.Of("输入", "Input"), Fmt.Tokens(input), settings.ShowCache && input > 0 ? Tr.Of($"缓存 {Fmt.Percent((double)cached / input, 0)}", $"cache {Fmt.Percent((double)cached / input, 0)}") : null, Palette.Blue,
            Tr.Of("本轮各次请求的输入之和。每一步都会重新发送此前的上下文，因此会大于窗口占用。", "Sum over this turn's requests. Every step re-sends the earlier context, so this exceeds the window size."));
        Tile(Tr.Of("输出", "Output"), Fmt.Tokens(output), settings.ShowReasoning && output > 0 ? Tr.Of($"思考 {Fmt.Percent((double)reasoning / output, 0)}", $"reasoning {Fmt.Percent((double)reasoning / output, 0)}") : null, Palette.Pink);
        Tile(Tr.Of("上下文", "Context"), last.Actual?.Input is { } actual ? Fmt.Tokens(actual) : Fmt.Approx(last.InputMix.Total), $"Δ {Fmt.Signed(last.InputMix.Total - (steps[0].Index > 0 ? a.Steps[steps[0].Index - 1].InputMix.Total : 0))}", Palette.Indigo,
            Tr.Of("本轮最后一次请求的输入，以及相对上一轮结束时的变化。", "Input of the turn's last request and its change since the previous turn."));
        if (settings.ShowPerformance)
            Tile(Tr.Of("耗时", "Time"), Fmt.Duration(steps.Sum(x => (x.Seconds ?? 0) + x.ToolSeconds)), Tr.Of($"工具 {Fmt.Duration(steps.Sum(x => x.ToolSeconds))}", $"tools {Fmt.Duration(steps.Sum(x => x.ToolSeconds))}"), Palette.Violet);
        if (settings.ShowCostEstimates && steps.Any(x => x.UsdCost.HasValue)) Tile(Tr.Of("费用", "Cost"), Fmt.Usd(steps.Sum(x => x.UsdCost ?? 0)), Tr.Of("估算", "estimated"), Palette.Green);

        var body = Col(8, tiles);
        if (settings.ShowFooterChart && steps.Length > 1)
        {
            var chart = new TimelineChart { Compact = true, Height = 48, IsHitTestVisible = Engine.CanNavigate("timeline") };
            chart.TipOf = i => $"{Shared.StepName(a, steps[i].Index)}\nΔ {Fmt.Signed(steps[i].InputDelta.Total, false)} · {steps[i].ResponseBrief}";
            chart.Picked += i => Engine.InspectStep(steps[i].Index);
            chart.Set([.. steps.Select(x => new TimelineBar(string.Empty, x.InputDelta, null, [], x.Turn))], true);
            body.Children.Add(Col(3, Text(Engine.CanNavigate("timeline") ? Tr.Of("逐步增量 · 点击查看请求", "Growth · select a request") : Tr.Of("逐步增量", "Growth"), 11, K.Muted, wrap: true), chart));
        }
        var bar = new StackBar(8);
        bar.Set(Shared.Parts(last.InputMix));
        if (settings.ShowFooterChart) body.Children.Add(bar);
        var locate = Action(Tr.Of("在时间线中查看", "View in timeline"), "Ghost", TablerIconKind.ArrowRight);
        locate.Click += (_, _) => Engine.InspectStep(last.Index);
        var browse = Action(Tr.Of("浏览上下文", "Browse context"), "Ghost", TablerIconKind.ListDetails);
        browse.Click += (_, _) => Engine.Navigate($"browser:{last.Index}");
        locate.IsVisible = Engine.CanNavigate("timeline");
        browse.IsVisible = Engine.CanNavigate("browser");
        if (locate.IsVisible || browse.IsVisible) body.Children.Add(Wrap(4, locate, browse));
        return Card(body, 12).Named("TurnDetail");
    }
}
