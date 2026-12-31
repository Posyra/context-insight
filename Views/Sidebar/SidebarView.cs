using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>The insight drawer beside the chat: a header, six animated tabs and a status line.</summary>
internal sealed class SidebarView : IDisposable
{
    private static readonly string[] Keys = ["overview", "timeline", "browser", "activity", "fleet", "diagnostics"];
    private readonly SessionEngine _engine;
    private readonly bool _bubble;
    private readonly IPage?[] _pages = new IPage?[Keys.Length];
    private readonly ScrollViewer?[] _scrolls = new ScrollViewer?[Keys.Length];
    private readonly long[] _seen = new long[Keys.Length];
    private readonly PageHost _host = new();
    private readonly Segmented _tabs;
    private readonly int[] _visible;
    public int SelectedTab => _tab;
    private readonly TextBlock _subtitle = Text(null, 11, K.Muted), _status = Text(null, 11, K.Muted, wrap: true);
    private readonly Border _busy = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Background = Palette.Solid(Palette.Green) };
    private readonly Button _compact, _pin;
    private readonly Border _exportNotice = new() { IsVisible = false };
    private (Guid? Chat, long Revision) _exportBranch;
    private int _tab;
    private bool _disposed;
    public Border Root { get; } = new() { ClipToBounds = true };

    public SidebarView(SessionEngine engine, int? initial = null, bool embedded = false, bool bubble = false)
    {
        _engine = engine;
        _bubble = bubble;
        var settings = engine.Settings;
        _visible = [.. Enumerable.Range(0, Keys.Length).Where(settings.IsTabVisible)];
        _tab = initial ?? (int)settings.DefaultTab;
        if (!settings.IsTabVisible(_tab)) _tab = 0;
        Array.Fill(_seen, -1L);
        Root.Named("Sidebar");
        var title = Text(Tr.Of("上下文洞察", "Context Insight"), 15, K.Ink, FontWeight.SemiBold);
        var refresh = IconButton(TablerIconKind.Refresh, Tr.Of("刷新统计", "Refresh"));
        refresh.Click += (_, _) => _engine.Refresh();
        _compact = IconButton(TablerIconKind.ArrowsMinimize, Tr.Of("压缩上下文", "Compact context"));
        _compact.Click += (_, _) => _engine.Compact();
        var export = IconButton(TablerIconKind.Download, Tr.Of("导出会话报告", "Export session report"));
        export.IsVisible = settings.AllowReportExport;
        _compact.IsVisible = settings.ShowCompactAction;
        export.Click += async (_, _) => await ExportAsync(export);
        _pin = IconButton(TablerIconKind.Pin, Tr.Of("用帧贴固定用量快照", "Pin a usage snapshot with Framelet")).Named("PinUsage");
        _pin.IsVisible = false;
        _pin.Click += (_, _) => PinReading();
        var tile = Brand.Mark(33);
        var header = Cols("Auto,*,Auto", 9, tile, Col(0, title, Cols("Auto,*", 4, _busy, _subtitle)), Row(1, _pin, _compact, export, refresh));
        header.Margin = new Thickness(14, 12, 10, 8);

        string[] labels = [Tr.Of("概览", "Overview"), Tr.Of("时间线", "Timeline"), Tr.Of("浏览", "Browse"),
            Tr.Of("活动", "Activity"), Tr.Of("编队", "Agents"), Tr.Of("诊断", "Health")];
        TablerIconKind[] icons = [TablerIconKind.ChartDonut, TablerIconKind.ChartBar, TablerIconKind.ListDetails,
            TablerIconKind.Bolt, TablerIconKind.Robot, TablerIconKind.Ruler2];
        _tabs = new Segmented([.. _visible.Select(i => labels[i])], Array.IndexOf(_visible, _tab), [.. _visible.Select(i => icons[i])], true, 11.5)
        {
            Margin = new Thickness(12, 0, 12, 8), IsVisible = _visible.Length > 1
        };
        _tabs.Changed += i => Select(_visible[i]);

        var foot = new Border { Padding = new Thickness(14, 6), BorderThickness = new Thickness(0, 1, 0, 0), Child = _status, IsVisible = false };
        foot.Bind(Border.BorderBrushProperty, K.Line60);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        layout.Children.Add(header.At(0, 0)); layout.Children.Add(_tabs.At(0, 1)); layout.Children.Add(_host.At(0, 2)); layout.Children.Add(foot.At(0, 3));
        layout.Children.Add(_exportNotice.At(0, 4));
        Root.Child = layout;

        _engine.Changed += Changed;
        if (!embedded)
        {
            _engine.InspectStepRequested += ShowStep;
            _engine.NavigateRequested += Navigate;
        }
        Root.AttachedToVisualTree += (_, _) =>
        {
            Show(_tab, 0);
            Refresh();
            // Native agent details load turn bodies lazily. Replay once on return, never force I/O on open.
            if (_tab == 4 && engine.Snapshot.Analysis.Agents.Any(a => a.Partial)) engine.Refresh();
        };
        Root.PropertyChanged += (_, e) => { if (e.Property == Visual.IsVisibleProperty && Root.IsVisible) Refresh(); };
    }

    private IPage Page(int index) => _pages[index] ??= index switch
    {
        0 => new OverviewPage(_engine), 1 => new TimelinePage(_engine), 2 => new BrowserPage(_engine), 3 => new ActivityPage(_engine),
        4 => new FleetPage(_engine, _bubble), _ => new DiagnosticsPage(_engine)
    };

    public void SelectTab(int index)
    {
        if (index >= 0 && index < Keys.Length && _engine.Settings.IsTabVisible(index)) Navigate(Keys[index]);
    }

    private void Select(int index) { var direction = index > _tab ? 1 : -1; Show(index, direction); }

    private void Show(int index, int direction)
    {
        _tab = index;
        var page = Page(index);
        var scroll = _scrolls[index] ??= WrapPage(page);
        _host.Show(scroll, direction);
        Refresh();
    }

    private static ScrollViewer WrapPage(IPage page)
    {
        page.Root.Margin = new Thickness(12, 2, 14, 16);
        return Scroll(page.Root);
    }

    private void Changed()
    {
        if (_disposed) return;
        if (Dispatcher.UIThread.CheckAccess()) Refresh(); else Dispatcher.UIThread.Post(Refresh, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        if (_disposed || !Root.IsEffectivelyVisible) return;
        var s = _engine.Snapshot;
        if ((s.ChatId, s.Analysis.Revision) != _exportBranch || s.Loading) { _exportNotice.IsVisible = false; _exportNotice.Child = null; }
        _subtitle.Text = s.ChatId is null ? Tr.Of("暂无活动会话", "No active chat") : s.Window.Model ?? s.Title;
        _subtitle.Tip(s.Title);
        _busy.IsVisible = s.Busy;
        _compact.IsEnabled = s.CanCompact;
        _pin.IsVisible = !_engine.IsPreview && !s.Loading && s.ChatId.HasValue && s.Reading.Used > 0 && CanPin();
        _status.Text = s.Notice ?? (s.Loading ? Tr.Of("正在读取…", "Loading…") : null);
        ((Border)_status.Parent!).IsVisible = !string.IsNullOrEmpty(_status.Text);
        if (_seen[_tab] == s.Version) return;
        _seen[_tab] = s.Version;
        Page(_tab).Update(s);
    }

    private static bool CanPin()
    {
        var available = false;
        try
        {
            WeakReferenceMessenger.Default.Send(Tuple.Create("can-pin-usage", new Action(() => available = true)), "posyra.framelet/actions/v1");
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
        return available;
    }

    private void PinReading()
    {
        if (_disposed || _engine.IsPreview || _engine.Snapshot is not { ChatId: { } chat, Reading: { Used: > 0 } reading } snapshot ||
            !CanPin() || !_engine.CanShare(snapshot)) return;
        var received = false;
        try
        {
            WeakReferenceMessenger.Default.Send(Tuple.Create(chat, reading.Used, reading.Capacity ?? 0L, reading.IsReported,
                new Action(() => received = true)), "posyra.framelet/pin-usage/v1");
        }
        catch (Exception error) when (error is not OutOfMemoryException) { /* A companion can unload at any time. */ }
        if (!received) _pin.IsVisible = false;
    }

    public void ShowStep(int index)
    {
        if (!_engine.Settings.ShowTimeline) return;
        _tabs.Select(Array.IndexOf(_visible, 1), false); Show(1, 1);
        (Page(1) as TimelinePage)?.Pin(index);
    }

    public void Navigate(string target)
    {
        var parts = target.Split(':');
        var index = Array.IndexOf(Keys, parts[0]);
        if (index < 0 || !_engine.Settings.IsTabVisible(index)) return;
        var direction = index >= _tab ? 1 : -1;
        _tabs.Select(Array.IndexOf(_visible, index), false); Show(index, direction);
        if (parts.Length > 1 && int.TryParse(parts[1], out var step))
        {
            if (Page(index) is BrowserPage browser) browser.ShowRequest(step);
            else if (Page(index) is TimelinePage timeline) timeline.Pin(step);
        }
        else if (parts.Length > 1 && Page(index) is ActivityPage activity)
        {
            activity.ShowSection(parts[1]);
            _scrolls[index]?.ScrollToHome();
        }
    }

    private async Task ExportAsync(Button button)
    {
        if (!_engine.Settings.AllowReportExport) return;
        button.IsEnabled = false;
        var snapshot = _engine.Snapshot;
        string? folder = null;
        string status;
        try
        {
            folder = await _engine.ExportAsync();
            status = folder is null ? Tr.Of("当前没有可导出的内容。", "Nothing to export yet.") : Tr.Of("已保存 Markdown 和 CSV", "Saved Markdown and CSV");
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            status = Tr.Of("无法写入导出目录，请检查权限和剩余空间。", "Could not save reports. Check permissions and available space.");
        }
        finally { button.IsEnabled = true; }
        if (_disposed || !_engine.Settings.AllowReportExport || !_engine.CanShare(_engine.Snapshot) ||
            snapshot.ChatId != _engine.Snapshot.ChatId || snapshot.Analysis.Revision != _engine.Snapshot.Analysis.Revision) return;
        _exportBranch = (snapshot.ChatId, snapshot.Analysis.Revision);
        var text = Text(status, 11.5, K.Ink, wrap: true);
        var open = IconButton(TablerIconKind.Folder, Tr.Of("打开导出目录", "Open export folder")).Named("OpenExport");
        open.IsVisible = folder is not null;
        open.Click += async (_, _) =>
        {
            if (folder is null || TopLevel.GetTopLevel(open) is not { } top) return;
            try { if (await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder))) return; }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException) { }
            text.Text = folder;
        };
        var dismiss = IconButton(TablerIconKind.X, Tr.Of("关闭提示", "Dismiss"));
        dismiss.Click += (_, _) => { _exportNotice.IsVisible = false; _exportNotice.Child = null; };
        _exportNotice.Child = Inset(Cols("*,Auto,Auto", 4, text, open, dismiss), 8).Margin(10, 3, 10, 8);
        _exportNotice.IsVisible = true;
    }

    public void Dispose()
    {
        _disposed = true;
        _engine.Changed -= Changed;
        _engine.InspectStepRequested -= ShowStep;
        _engine.NavigateRequested -= Navigate;
        foreach (var scroll in _scrolls) if (scroll is not null) scroll.Content = null;
        Root.Child = null;
    }
}

/// <summary>Headline numbers for the session: the window, what to watch, token and time breakdowns.</summary>
internal sealed class OverviewPage : IPage
{
    private readonly SessionEngine _engine;
    private readonly ContextCard _context;
    private readonly Button? _attach;
    private readonly TextBlock? _attachmentStatus;
    private (Guid? Chat, long Revision) _attachmentBranch;
    private readonly Border _insights = new(), _tiles = new(), _tokenLegend = new(), _timeLegend = new(), _tokenNote = new(), _timeNote = new();
    private readonly TextBlock _usageCoverage = Text(null, 11, K.Muted, wrap: true);
    private readonly Ui.Charts.DonutChart _tokens = new(92), _time = new(92);
    private readonly Ui.Charts.SpanStrip _strip = new(7);
    private readonly Ui.Charts.TimelineChart _recent = new() { Compact = true, Height = 54 };
    private readonly Border _insightCard, _recentCard, _tokenCard, _timeCard;
    private readonly Border _attribution = new();
    private ImmutableArray<Insight> _insightKey;
    private object? _tileKey, _tokenKey, _timeKey, _recentKey;
    public Control Root { get; }

    public OverviewPage(SessionEngine engine)
    {
        _engine = engine;
        if (engine.Settings.AllowReportExport && !engine.IsPreview)
        {
            _attach = Action(Tr.Of("附加用量快照到草稿", "Attach usage to draft"), "Outline", TablerIconKind.Paperclip).Named("AttachUsage");
            _attach.HorizontalAlignment = HorizontalAlignment.Stretch;
            _attach.Tip(Tr.Of("仅附加用量和轮次数字，不包含对话正文、文件名或模型名称。",
                "Includes counts only. No chat text, file names or model names."));
            _attachmentStatus = Text(null, 11, K.Muted, wrap: true).Named("UsageStatus");
            _attachmentStatus.IsVisible = false;
            _attach.Click += (_, _) =>
            {
                _attachmentStatus.Text = engine.AttachUsage();
                _attachmentStatus.IsVisible = true;
            };
            _context = new ContextCard(action: Col(4, _attach, _attachmentStatus));
        }
        else _context = new ContextCard();
        _insightCard = Card(Col(8, Header(TablerIconKind.Bulb, Tr.Of("值得关注", "Worth a look"), null, Palette.Amber), _insights));
        _tokenCard = Card(Col(10, Header(TablerIconKind.Coins, Tr.Of("Token 统计", "Token stats"), _tokenNote, Palette.Blue),
            new AdaptivePair(_tokens, _tokenLegend, 259, 0.36, 10), _usageCoverage));
        _tokenLegend.VerticalAlignment = _timeLegend.VerticalAlignment = VerticalAlignment.Center;
        _timeCard = Card(Col(10, Header(TablerIconKind.Clock, Tr.Of("耗时统计", "Timing stats"), _timeNote, Palette.Violet),
            new AdaptivePair(_time, _timeLegend, 259, 0.36, 10), _strip));
        var open = Action(Tr.Of("时间线", "Timeline"), "Ghost", TablerIconKind.ArrowRight);
        open.Click += (_, _) => _engine.Navigate("timeline");
        var n = engine.Settings.RecentSteps;
        open.IsVisible = engine.Settings.ShowTimeline;
        _recentCard = Card(Col(8, Header(TablerIconKind.ChartBar, Tr.Of($"最近 {n} 步增量", $"Last {n} steps"), open, Palette.Teal), _recent));
        _recent.Picked += index => { if (_recent.Tag is int first) _engine.InspectStep(first + index); };
        Root = Col(10, _context.Root.Enter(0), _insightCard.Enter(1), _tiles.Enter(2), _tokenCard.Enter(3), _attribution.Enter(4), _timeCard.Enter(5), _recentCard.Enter(6));
    }

    public void Update(SessionSnapshot s)
    {
        var a = s.Analysis; var settings = _engine.Settings;
        _context.Update(s, settings.WarningPercent);
        if (_attach is not null && _attachmentStatus is not null)
        {
            _attach.IsVisible = settings.AllowReportExport && s.Reading.Used > 0;
            _attach.IsEnabled = !s.Loading && s.ChatId is not null;
            if (_attachmentBranch != (s.ChatId, s.Analysis.Revision) || !_attach.IsVisible || s.Loading) _attachmentStatus.IsVisible = false;
            _attachmentBranch = (s.ChatId, s.Analysis.Revision);
        }
        _insightCard.IsVisible = settings.ShowHints && s.Insights.Length > 0;
        _tiles.IsVisible = settings.ShowSessionMetrics;
        _tokenCard.IsVisible = settings.ShowTokenStats;
        _timeCard.IsVisible = settings.ShowPerformance;
        _recentCard.IsVisible = settings.ShowRecent && a.Steps.Length > 1;
        _attribution.IsVisible = settings.ShowTokenStats && a.Billed.Total > 0;
        if (_attribution.IsVisible && !a.Billed.Equals(_attribution.Tag))
        {
            _attribution.Tag = a.Billed;
            var mix = a.Billed;
            var bar = new Ui.Charts.StackBar(9);
            bar.Set(Shared.Parts(mix));
            var disclosure = new Disclosure(Header(TablerIconKind.ChartDonut, Tr.Of("累计用量归因", "Attributed usage"),
                Num(Fmt.Tokens(mix.Total), 12), Palette.Indigo), () => Col(6, Shared.Legend(mix),
                Text(Tr.Of("输入按每次请求分别对账。其他请求含辅助调用和未匹配到当前分支的记录。",
                    "Inputs are aligned per request. Other requests include auxiliary calls and records outside this branch."), 11, K.Muted, wrap: true)));
            _attribution.Child = Card(Col(4, disclosure.Root, bar), 10);
        }

        if (!s.Insights.Equals(_insightKey))
        {
            _insightKey = s.Insights;
            var list = Col(2);
            foreach (var insight in s.Insights.Take(5))
            {
                var target = insight.Target;
                var row = Cols("Auto,*", 8, Dot(Shared.Of(insight.Severity), 7, 4).Margin(0, 5), Col(1, Text(insight.Title, 12, K.Ink, FontWeight.Medium, true), Text(insight.Detail, 11, K.Muted, wrap: true)));
                ((Control)row.Children[0]).VerticalAlignment = VerticalAlignment.Top;
                list.Children.Add(target is null || !_engine.CanNavigate(target) ? row : Clickable(row, () => _engine.Navigate(target), 5));
            }
            _insights.Child = list;
        }

        var compactions = a.Events.Count(e => e.Kind == EventKind.Compaction);
        var running = a.Agents.Count(x => x.Running);
        var tileKey = (a.Turns.Length, a.Steps.Length, a.ToolCalls, a.Tools.Length, a.FailedTools, a.Agents.Length, running,
            compactions, a.Events.Length, s.Cost, a.SkillLoads, a.Files.Length, a.References.ServerCount);
        if (!tileKey.Equals(_tileKey))
        {
            _tileKey = tileKey;
            var grid = new FlowGrid { MinColumnWidth = 83, Gap = 7, MaxColumns = 3, BalanceRows = true };
            void Tile(string caption, string value, string? note, Color color, string target, string? tip = null)
            {
                var content = Stat(caption, value, note, color, 17);
                var tile = _engine.CanNavigate(target) ? Clickable(content, () => _engine.Navigate(target), 9, tip) : Inset(content, 9).Tip(tip);
                grid.Children.Add(tile.Bind(Border.BackgroundProperty, K.Inset));
            }
            Tile(Tr.Of("轮次", "Turns"), a.Turns.Length.ToString(), Tr.Of($"{a.Steps.Length} 步", Fmt.EnglishCount(a.Steps.Length, "step")), Palette.Teal, "timeline");
            if (settings.ShowTools) Tile(Tr.Of("工具调用", "Tool calls"), a.ToolCalls.ToString(), a.FailedTools > 0 ? Tr.Of($"{a.FailedTools} 次失败", $"{a.FailedTools} failed") : Tr.Of($"{a.Tools.Length} 种", Fmt.EnglishCount(a.Tools.Length, "tool")), Palette.Blue, "activity:tools");
            if (settings.ShowFleet) Tile(Tr.Of("子代理", "Subagents"), a.Agents.Length.ToString(), running > 0 ? Tr.Of($"{running} 个运行中", $"{running} running") : null, Palette.Indigo, "fleet");
            Tile(Tr.Of("压缩", "Compactions"), compactions.ToString(), Tr.Of($"{a.Events.Length} 个事件", Fmt.EnglishCount(a.Events.Length, "event")), Palette.Red, "activity:events");
            var references = a.References;
            var note = settings.ShowTools && references.ServerCount > 0 ? Tr.Of($"{references.ServerCount} 个 MCP 服务器",
                Fmt.EnglishCount(references.ServerCount, "MCP server")) : Tr.Of($"{a.Files.Length} 个文件", Fmt.EnglishCount(a.Files.Length, "file"));
            Tile(Tr.Of("技能加载", "Skill loads"), a.SkillLoads.ToString(), note, Palette.Orange, "activity:references");
            if (settings.ShowCostEstimates) Tile(Tr.Of("预估费用", "Est. cost"), settings.ShowCostEstimates ? Fmt.Usd(s.Cost.Usd) : Fmt.None, s.Cost.Requests > 0 ? Tr.Of($"已计价 {s.Cost.Priced}/{s.Cost.Requests}", $"priced {s.Cost.Priced}/{s.Cost.Requests}") : null, Palette.Green, "diagnostics",
                Tr.Of("按本地 models.dev 价目逐请求估算，含标题生成、工具审批等辅助调用；以服务商账单为准。", "Estimated per request from the local models.dev catalog, including auxiliary calls. Your provider's bill is authoritative."));
            _tiles.Child = grid;
        }

        var usage = s.History?.UsageCoverage ?? default;
        var tokenKey = (usage, settings.ShowCache, settings.ShowReasoning, Palette.Accessible);
        if (!tokenKey.Equals(_tokenKey))
        {
            _tokenKey = tokenKey;
            var rows = Shared.TokenSlices(usage, settings);
            _tokens.Set(rows, usage.Total > 0 ? Fmt.Tokens(usage.Total) : Fmt.None, Tr.Of("累计用量", "tokens"));
            _tokenLegend.Child = Col(0, [.. rows.Select(row => (Control)Kit.Legend(row.Color, row.Label, Fmt.Tokens((long)row.Value),
                Fmt.Percent(row.Value / usage.Total, 0)).Tip(row.Tip))]);
            _usageCoverage.Text = Shared.UsageCoverage(usage);
            _tokenNote.Child = usage.CacheHit is { } hit && settings.ShowCache
                ? Chip(Tr.Of($"缓存命中 {Fmt.Percent(hit)}", $"Cache hit {Fmt.Percent(hit)}"), Palette.Teal).Tip(Shared.CacheCoverage(usage)) : null;
        }

        var timing = a.Timing;
        var speed = a.Steps.Where(x => x.Actual is { Output: > 0, GenerationSeconds: > 0.05 }).ToArray();
        var tps = speed.Length > 0 ? speed.Sum(x => (double)x.Actual!.Output!.Value) / speed.Sum(x => x.Actual!.GenerationSeconds!.Value) : (double?)null;
        var timeKey = (timing, tps, a.Steps.Length);
        if (!timeKey.Equals(_timeKey))
        {
            _timeKey = timeKey;
            (string, double, Color)[] rows = [(Tr.Of("模型等待", "Waiting"), timing.Waiting, Palette.Blue), (Tr.Of("模型思考", "Thinking"), timing.Thinking, Palette.Violet),
                (Tr.Of("模型回复", "Answering"), timing.Answering, Palette.Pink), (Tr.Of("工具参数", "Tool args"), timing.ToolArgs, Palette.Amber),
                (Tr.Of("工具执行", "Tool runs"), timing.ToolRuns, Palette.Teal), (Tr.Of("其他开销", "Other"), timing.Other, Palette.Slate)];
            _time.Set([.. rows.Select(r => new Ui.Charts.DonutChart.Slice(r.Item1, r.Item2, r.Item3, $"{r.Item1}\n{Fmt.Duration(r.Item2)}   {Fmt.Percent(timing.Total > 0 ? r.Item2 / timing.Total : null)}"))],
                Fmt.Duration(timing.Total), Tr.Of("活跃时长", "active"));
            _timeLegend.Child = Col(0, [.. rows.Where(r => r.Item2 > 0 || r.Item1 == rows[0].Item1).Select(r => (Control)Kit.Legend(r.Item3, r.Item1, Fmt.Duration(r.Item2), Fmt.Percent(timing.Total > 0 ? r.Item2 / timing.Total : null, 0)))]);
            _timeNote.Child = tps is { } v && settings.ShowPerformance ? Chip(Tr.Of($"输出速度 {Fmt.Rate(v)}", $"Output {Fmt.Rate(v)}"), Palette.Violet) : null;
            var spans = new List<Ui.Charts.SpanStrip.Span>();
            double cursor = 0;
            foreach (var step in a.Steps)
            {
                var model = step.Seconds ?? 0; var tools = step.ToolSeconds;
                if (model > 0) spans.Add(new(cursor, cursor + model, step.OutReasoning > step.OutAnswer ? Palette.Violet : Palette.Blue));
                cursor += model;
                if (tools > 0) spans.Add(new(cursor, cursor + tools, Palette.Teal));
                cursor += tools;
            }
            _strip.IsVisible = cursor > 0;
            _strip.Set(spans, cursor);
        }

        var first = Math.Max(0, a.Steps.Length - settings.RecentSteps);
        var recentKey = (a.ChatId, a.Steps, Palette.Accessible, first);
        if (!recentKey.Equals(_recentKey))
        {
            _recentKey = recentKey;
            _recent.Tag = first;
            _recent.TipOf = i => { var step = a.Steps[first + i]; return $"{Shared.StepName(a, step.Index)}\nΔ {Fmt.Signed(step.InputDelta.Total, false)} → ≈{Fmt.Exact(step.InputMix.Total)}"; };
            _recent.Set([.. a.Steps.Skip(first).Select(x => new Ui.Charts.TimelineBar(string.Empty, x.InputDelta, null, [], x.Turn))], true);
        }
    }
}
