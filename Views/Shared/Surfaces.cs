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
        _recentTitle.Text = Tr.Of($"最近 {n} 步增量", n == 1 ? "Last step" : $"Last {n} steps");
        _recent.IsHitTestVisible = Engine.CanNavigate("timeline");
        var recentKey = (a.ChatId, a.Steps, Palette.Accessible, _first);
        if (!recentKey.Equals(_recentKey))
        {
            _recentKey = recentKey;
            var first = _first;
            _recent.TipOf = i => { var step = a.Steps[first + i]; return $"{Shared.StepName(a, step.Index)}\nΔ {Fmt.Signed(step.InputDelta.Total, false)} → ≈{Fmt.Exact(step.InputMix.Total)}"; };
            _recent.Set([.. a.Steps.Skip(first).Select(x => new TimelineBar(string.Empty, x.InputDelta, null, [], x.Turn))], true);
        }
        var countKey = (a.ChatId, a.ToolCalls, a.Commands.Length, a.Files.Length, a.References.SkillCount, a.References.ServerCount, a.Agents.Length, a.Events.Length, settings.ShowTools, settings.ShowActivity, settings.ShowSidebar, settings.ShowFleet);
        if (countKey.Equals(_countKey)) return;
        _countKey = countKey;
        var chips = Wrap(5);
        void Add(string text, Color color, TablerIconKind icon, string target)
        {
            var chip = Chip(text, color, icon);
            chips.Children.Add(Engine.CanNavigate(target) ? Clickable(chip, () => Engine.Navigate(target), 1, text) : chip);
        }
        if (settings.ShowTools) Add(Tr.Of($"工具 {a.ToolCalls}", Fmt.EnglishCount(a.ToolCalls, "tool")), Palette.Amber, TablerIconKind.Tool, "activity:tools");
        Add(Tr.Of($"命令 {a.Commands.Length}", Fmt.EnglishCount(a.Commands.Length, "command")), Palette.Slate, TablerIconKind.Terminal2, "activity:commands");
        Add(Tr.Of($"文件 {a.Files.Length}", Fmt.EnglishCount(a.Files.Length, "file")), Palette.Green, TablerIconKind.Files, "activity:files");
        if (a.References.SkillCount is > 0 and var skills)
            Add(Tr.Of($"技能 {skills}", skills == 1 ? "1 skill" : $"{skills} skills"), Palette.Violet, TablerIconKind.Book2, "activity:references");
        if (settings.ShowTools && a.References.ServerCount is > 0 and var servers)
            Add($"MCP {servers}", Palette.Teal, TablerIconKind.Mcp, "activity:references");
        if (settings.ShowFleet && a.Agents.Length > 0) Add(Tr.Of($"子代理 {a.Agents.Length}", Fmt.EnglishCount(a.Agents.Length, "subagent")), Palette.Indigo, TablerIconKind.Robot, "fleet");
        if (a.Events.Length > 0) Add(Tr.Of($"事件 {a.Events.Length}", Fmt.EnglishCount(a.Events.Length, "event")), Palette.Red, TablerIconKind.Bolt, "activity:events");
        _counts.Child = chips;
    }
}

/// <summary>The summary under a reply. It expands into the turn's steps, usage and timing.</summary>
internal sealed class FooterView : LiveSurface
{
    private readonly Guid _node;
    private readonly MetricStrip _summary = new(15);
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
        var line = Cols("Auto,*,Auto", 6, Brand.Mark(15), _summary, _chevron);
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
        if (!s.Replies.TryGetValue(_node, out var reply))
        {
            _summary.Items.Clear();
            _summary.Items.Add(Text(Tr.Of("本轮统计待记录", "Turn statistics pending"), 11.5, K.Muted));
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
        var (steps, metrics) = reply;
        var key = (steps[^1], steps.Length, metrics, settings.ShowCache, settings.ShowCostEstimates, settings.ShowPerformance,
            settings.ShowTools, settings.ShowReasoning, settings.ShowSidebar, settings.ShowTimeline, settings.ShowBrowser,
            settings.ShowFooterChart, settings.AllowContentPreview, Fmt.Compact, Palette.Accessible);
        if (!key.Equals(_key))
        {
            _key = key;
            _summary.Items.Clear();
            _summary.Add(string.Empty, Input(metrics), TablerIconKind.ArrowUp, Tr.Of("输入词元", "Input tokens"));
            _summary.Add(string.Empty, Output(metrics), TablerIconKind.ArrowDown, Tr.Of("输出词元", "Output tokens"));
            if (settings.ShowCache && metrics.CacheRatio is { } ratio)
                _summary.Add(Tr.Of("缓存", "Cache"), Fmt.Percent(ratio, 0), tip: CacheNote(metrics, steps.Length));
            _summary.Add(string.Empty, Tr.Of($"{steps.Length} 步", Fmt.EnglishCount(steps.Length, "step")), TablerIconKind.Stack2);
            if (settings.ShowTools && metrics.Tools > 0)
                _summary.Add(string.Empty, Tr.Of($"{metrics.Tools} 次工具", Fmt.EnglishCount(metrics.Tools, "tool")), TablerIconKind.Tool);
            if (settings.ShowPerformance)
            {
                if (metrics.Elapsed is { } elapsed) _summary.Add(string.Empty, Fmt.Duration(elapsed), TablerIconKind.Clock);
                if (metrics.Throughput is { } rate) _summary.Add(string.Empty, Fmt.Rate(rate), TablerIconKind.Bolt);
            }
            if (settings.ShowCostEstimates && metrics.Usd is { } usd)
                _summary.Add(string.Empty, Fmt.Usd(usd), TablerIconKind.Coins, CostNote(metrics, steps.Length));
        }
        if (!_open || key.Equals(_detailKey)) return;
        _detailKey = key;
        _detail.Child = Detail(s.Analysis, steps, metrics);
    }

    private static string Input(TurnMetrics m) => m.EstimatedInput ? Fmt.Approx(m.Input) : Fmt.Tokens(m.Input);
    private static string Output(TurnMetrics m) => m.EstimatedOutput ? Fmt.Approx(m.Output) : Fmt.Tokens(m.Output);
    private static string CacheNote(TurnMetrics m, int count) => Tr.Of($"{m.CacheReports} / {count} 步有缓存读数", $"Cache counts for {m.CacheReports} of {count} steps");
    private static string CostNote(TurnMetrics m, int count) => Tr.Of($"已计价 {m.Priced} / {count} 步", $"{m.Priced} of {count} priced");

    private Control Detail(SessionAnalysis a, System.Collections.Immutable.ImmutableArray<StepInfo> steps, TurnMetrics metrics)
    {
        var settings = Engine.Settings;
        var last = steps[^1];
        var tiles = new FlowGrid { MinColumnWidth = 102, MaxColumns = 5, Gap = 7, BalanceRows = true };
        void Tile(string caption, string value, string? note, Color color, string? tip = null) =>
            tiles.Children.Add(StatTile(caption, value, note, color, tip));
        Tile(Tr.Of("输入", "Input"), Input(metrics), settings.ShowCache && metrics.CacheRatio is { } ratio
            ? Tr.Of($"缓存 {Fmt.Percent(ratio, 0)}", $"Cache {Fmt.Percent(ratio, 0)}") : null, Palette.Blue,
            Tr.Of("各步输入之和，含重复传入的上下文。缺少上报的步骤使用本地估算。", "Sum of inputs including repeated context. Unreported steps use local estimates.") +
            (settings.ShowCache ? "\n" + CacheNote(metrics, steps.Length) : ""));
        Tile(Tr.Of("输出", "Output"), Output(metrics), settings.ShowReasoning && metrics.Output > 0 && metrics.Reasoning > 0
            ? Tr.Of($"推理 {Fmt.Percent((double)metrics.Reasoning / metrics.Output, 0)}", $"Reasoning {Fmt.Percent((double)metrics.Reasoning / metrics.Output, 0)}") : null, Palette.Pink);
        static long WindowSize(StepInfo step) => step.InputMix.Total + (step.Actual?.Output ?? step.OutputEstimate);
        var window = WindowSize(last);
        var change = window - (steps[0].Index > 0 ? WindowSize(a.Steps[steps[0].Index - 1]) : 0);
        Tile(Tr.Of("最近窗口", "Last window"), last.Actual is { Input: not null, Output: not null } ? Fmt.Tokens(window) : Fmt.Approx(window),
            $"Δ {Fmt.Signed(change)}", Palette.Indigo, Tr.Of("末步的输入加输出，以及相对上一轮结束时的变化。", "Last input plus output, compared with the previous turn's last request."));
        if (settings.ShowPerformance)
            Tile(Tr.Of("耗时", "Time"), Fmt.Duration(metrics.Elapsed), settings.ShowTools && metrics.Tools > 0
                ? Tr.Of($"工具 {Fmt.Duration(metrics.ToolSeconds)}", $"Tools {Fmt.Duration(metrics.ToolSeconds)}") : null, Palette.Violet);
        if (settings.ShowCostEstimates && metrics.Usd is { } usd)
            Tile(Tr.Of("预估费用", "Est. cost"), Fmt.Usd(usd), CostNote(metrics, steps.Length), Palette.Green);

        var body = Col(8, tiles);
        if (settings.ShowFooterChart && steps.Length > 1)
        {
            var chart = new TimelineChart { Compact = true, Height = 48, IsHitTestVisible = Engine.CanNavigate("timeline") };
            chart.TipOf = i => $"{Shared.StepName(a, steps[i].Index)}\nΔ {Fmt.Signed(steps[i].InputDelta.Total, false)}" +
                (settings.AllowContentPreview ? $"\n{steps[i].ResponseBrief}" : string.Empty);
            chart.Picked += i => Engine.InspectStep(steps[i].Index);
            chart.Set([.. steps.Select(x => new TimelineBar(string.Empty, x.InputDelta, null, [], x.Turn))], true);
            body.Children.Add(Col(3, Text(Engine.CanNavigate("timeline") ? Tr.Of("逐步增量（点击查看请求）", "Growth per step (select a request)") : Tr.Of("逐步增量", "Growth"), 11, K.Muted, wrap: true), chart));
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
