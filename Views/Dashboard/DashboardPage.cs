using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Automation;
using Microsoft.Extensions.Logging;
using Everywhere.Common;
using Everywhere.I18N;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>Lays children out in equal columns; the column count follows the available width.</summary>
internal sealed class FlowGrid : Panel
{
    public double MinColumnWidth { get; init; } = 300;
    public double Gap { get; init; } = 12;
    public int MaxColumns { get; init; } = 4;

    private int Columns(double width) => Math.Clamp((int)Math.Floor((width + Gap) / (MinColumnWidth + Gap)), 1, MaxColumns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? MinColumnWidth * 2 + Gap : availableSize.Width;
        var columns = Columns(width);
        var cell = (width - Gap * (columns - 1)) / columns;
        double total = 0, row = 0; var index = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            child.Measure(new Size(cell, double.PositiveInfinity));
            row = Math.Max(row, child.DesiredSize.Height);
            if (++index % columns == 0) { total += row + Gap; row = 0; }
        }
        if (index % columns != 0) total += row + Gap;
        return new Size(width, Math.Max(0, total - Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var cell = (finalSize.Width - Gap * (columns - 1)) / columns;
        var visible = Children.Where(c => c.IsVisible).ToArray();
        double y = 0;
        for (var start = 0; start < visible.Length; start += columns)
        {
            var count = Math.Min(columns, visible.Length - start);
            var height = 0d;
            for (var i = 0; i < count; i++) height = Math.Max(height, visible[start + i].DesiredSize.Height);
            for (var i = 0; i < count; i++) visible[start + i].Arrange(new Rect(i * (cell + Gap), y, cell, height));
            y += height + Gap;
        }
        return finalSize;
    }
}

/// <summary>The cross-session page in the main window: totals, trends, breakdowns and every conversation.</summary>
internal sealed class DashboardPage : Border, IMainViewNavigationTopLevelItem, IDisposable
{
    private readonly InsightSettings _settings;
    private readonly ChatNavigator _navigator;
    private readonly ILogger? _logger;
    private readonly CancellationToken _stop;
    private readonly GlobalStatisticsStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly Segmented _range, _heatMetric, _sort;
    private readonly FlowGrid _kpis = new() { MinColumnWidth = 150, MaxColumns = 6, Gap = 10 }, _sessions = new() { MinColumnWidth = 300, MaxColumns = 3 };
    private readonly BarsChart _usage = new() { Height = 170 };
    private readonly HeatmapChart _heat = new() { Height = 150 };
    private readonly DonutChart _tokens = new(104), _time = new(104);
    private readonly Border _tokenLegend = new(), _timeLegend = new(), _purposes = new(), _models = new(), _tools = new(), _speed = new();
    private readonly TextBlock _status = Text(null, 11.5, K.Muted), _sessionCount = Text(null, 11.5, K.Muted);
    private readonly TextBox _search = new() { PlaceholderText = Tr.Of("搜索标题或模型…", "Search titles or models…"), FontSize = 12.5, MinHeight = 30, Padding = new Thickness(10, 4), MinWidth = 220 };
    private readonly CheckBox _archived = new() { Content = Tr.Of("含归档", "Archived"), FontSize = 12 };
    private GlobalStats _stats = GlobalStats.Empty;
    private Task<GlobalStats>? _read;
    private DateOnly? _day;
    private int _shown = 30;
    private bool _first = true;

    /// <summary>Lets a preview read statistics from another profile.</summary>
    internal static string? DatabaseDirectoryOverride, CacheDirectoryOverride;

    public int Index => 45;
    public TablerIconKind Icon => TablerIconKind.ChartDonut;
    public IDynamicLocaleKey TitleKey { get; } = new DirectLocaleKey(Tr.Of("上下文洞察", "Context Insight"));
    public string RouteKey => "posyra.context-insight";

    public DashboardPage(InsightSettings settings, IServiceProvider services, CancellationToken stop)
    {
        _settings = settings; _stop = stop;
        _navigator = new ChatNavigator(services, stop);
        _logger = (services.GetService(typeof(ILoggerFactory)) as ILoggerFactory)?.CreateLogger("posyra.context-insight");
        _store = new GlobalStatisticsStore(DatabaseDirectoryOverride ?? Path.Combine(RuntimeConstants.WritableFolderPath, "db"), CacheDirectoryOverride ?? RuntimeConstants.CacheFolderPath);
        _range = new Segmented([Tr.Of("今天", "Today"), Tr.Of("近 7 天", "7 days"), Tr.Of("近 30 天", "30 days"), Tr.Of("全部", "All")], (int)settings.DashboardDefaultRange);
        _heatMetric = new Segmented([Tr.Of("Token", "Tokens"), Tr.Of("会话", "Sessions")], 0, null, false, 11);
        _sort = new Segmented([Tr.Of("最近更新", "Recent"), Tr.Of("Token 总量", "Tokens"), Tr.Of("当前上下文", "Context"), Tr.Of("费用", "Cost")], 0, null, false, 11.5);
        _range.Changed += i => { _settings.DashboardDefaultRange = (DashboardRange)i; _day = null; _heat.ClearPick(); Reload(); };
        _heatMetric.Changed += _ => RenderHeat();
        _sort.Changed += _ => RenderSessions();
        _search.TextChanged += (_, _) => { _shown = 30; RenderSessions(); };
        _archived.IsCheckedChanged += (_, _) => RenderSessions();
        _heat.Picked += day => { _day = day; RenderSessions(); };
        _heat.TipOf = (day, value) => $"{day:yyyy-MM-dd}\n" + (_heatMetric.Selected == 0 ? Tr.Of($"{Fmt.Tokens((long)value, false)} 词元", $"{Fmt.Tokens((long)value, false)} tokens") : Tr.Of($"{value:0} 个会话", $"{value:0} sessions"));
        _usage.FormatB = v => Fmt.Usd(v);

        var refresh = IconButton(TablerIconKind.Refresh, Tr.Of("刷新", "Refresh"));
        refresh.Click += (_, _) => Reload();
        var title = Col(2, Text(Tr.Of("上下文洞察", "Context Insight"), 22, K.Ink, FontWeight.SemiBold),
            Text(Tr.Of("跨会话的用量、耗时与活动总览。数据来自本机统计库，仅读取计数。", "Usage, timing and activity across every conversation. Read from the local statistics database; counts only."), 12, K.Muted));
        var head = Cols("*,Auto,Auto", 10, title, _range, refresh);
        var usageCard = Card(Col(8, Header(TablerIconKind.ChartBar, Tr.Of("近 7 天用量", "Last 7 days"), Row(10, Row(4, Dot(Palette.Blue), Text("Token", 11, K.Muted)), Row(4, Dot(Palette.Green), Text(Tr.Of("费用", "Cost"), 11, K.Muted))), Palette.Blue), _usage));
        var heatCard = Card(Col(8, Header(TablerIconKind.Calendar, Tr.Of("活跃度", "Activity"), _heatMetric, Palette.Teal), _heat,
            Text(Tr.Of("点击某一天可筛选下方的会话。", "Click a day to filter the sessions below."), 10.5, K.Muted)));
        var tokenCard = Card(Col(10, Header(TablerIconKind.Coins, Tr.Of("Token 统计", "Token stats"), null, Palette.Blue), Cols("Auto,*", 14, _tokens, _tokenLegend)));
        var timeCard = Card(Col(10, Header(TablerIconKind.Clock, Tr.Of("耗时统计", "Timing stats"), _speed, Palette.Violet), Cols("Auto,*", 14, _time, _timeLegend)));
        _tokenLegend.VerticalAlignment = _timeLegend.VerticalAlignment = VerticalAlignment.Center;
        var purposeCard = Card(Col(8, Header(TablerIconKind.Category, Tr.Of("用途分布", "By purpose"), null, Palette.Indigo), _purposes));
        var modelCard = Card(Col(8, Header(TablerIconKind.Cpu, Tr.Of("模型", "Models"), null, Palette.Pink), _models));
        var toolCard = Card(Col(8, Header(TablerIconKind.Tool, Tr.Of("工具调用", "Tool calls"), null, Palette.Amber), _tools));
        var charts = new FlowGrid { MinColumnWidth = 380, MaxColumns = 2 };
        charts.Children.AddRange([usageCard.Enter(1), heatCard.Enter(2), tokenCard.Enter(3), timeCard.Enter(4)]);
        var lists = new FlowGrid { MinColumnWidth = 280, MaxColumns = 3 };
        lists.Children.AddRange([purposeCard.Enter(5), modelCard.Enter(6), toolCard.Enter(7)]);
        var sessionHead = Cols("Auto,Auto,*,Auto,Auto", 10, Text(Tr.Of("会话", "Sessions"), 16, K.Ink, FontWeight.SemiBold), _sessionCount, _search, _archived, _sort);
        var body = Col(14, head, _status, _kpis.Enter(0), charts, lists, sessionHead, _sessions);
        body.Margin = new Thickness(28, 24, 28, 32);
        body.MaxWidth = 1500;
        Child = Scroll(body);

        AttachedToVisualTree += (_, _) => { Reload(); _timer.Start(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        _timer.Tick += Tick;
    }

    private void Tick(object? sender, EventArgs e) { if (IsEffectivelyVisible && _read is null) Reload(); }

    private DateTimeOffset From()
    {
        var midnight = new DateTimeOffset(DateTime.Today);
        return _range.Selected switch { 0 => midnight, 1 => midnight.AddDays(-6), 2 => midnight.AddDays(-29), _ => DateTimeOffset.MinValue.AddDays(2) };
    }

    private async void Reload()
    {
        if (_stop.IsCancellationRequested || _read is not null) return;
        var from = From(); var token = _stop;
        _status.Text = _first ? Tr.Of("正在读取统计…", "Reading statistics…") : null;
        try
        {
            _read = Task.Run(() => _store.Read(from, 26 * 7, token), token);
            var stats = await _read;
            if (token.IsCancellationRequested) return;
            _stats = stats;
            _status.Text = stats.Notice;
            Render();
        }
        catch (OperationCanceledException) { }
        finally { _read = null; }
    }

    private void Render()
    {
        var s = _stats;
        _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
        _kpis.Children.Clear();
        void Kpi(string caption, string value, string? note, Color color, string? tip = null)
        {
            var tile = Card(Stat(caption, value, note, color, 22), 14).Tip(tip);
            _kpis.Children.Add(_first ? tile.Enter(_kpis.Children.Count) : tile);
        }
        Kpi(Tr.Of("活跃会话", "Active sessions"), s.Chats.Length.ToString(), Tr.Of($"其中已归档 {s.Chats.Count(c => c.Archived)} 个", $"{s.Chats.Count(c => c.Archived)} archived"), Palette.Indigo);
        Kpi(Tr.Of("Token 消耗", "Tokens"), Fmt.Tokens(s.Tokens), Tr.Of($"轮次 {s.Turns} · 请求 {s.Calls}", $"{s.Turns} turns · {s.Calls} requests"), Palette.Blue,
            Tr.Of("所选范围内全部模型请求的输入与输出之和，含子代理、工具审批、标题生成等辅助请求。", "Input plus output of every model request in range, including subagents, tool approval and title generation."));
        Kpi(Tr.Of("预估费用", "Est. cost"), _settings.ShowCostEstimates ? Fmt.Usd(s.Usd) : Fmt.None, Tr.Of($"已计价 {s.Priced}/{s.Calls} 次请求", $"priced {s.Priced}/{s.Calls} requests"), Palette.Green,
            Tr.Of("按本地 models.dev 价目逐请求估算；未收录的模型不计价。以服务商账单为准。", "Estimated per request from the local models.dev catalog; unknown models are not priced. Your provider's bill is authoritative."));
        Kpi(Tr.Of("缓存命中", "Cache hit"), Fmt.Percent(s.CacheHit), Tr.Of($"缓存 {Fmt.Tokens(s.Cached)}", $"{Fmt.Tokens(s.Cached)} cached"), Palette.Teal);
        Kpi(Tr.Of("工具调用", "Tool calls"), Fmt.Tokens(s.ToolCalls), Tr.Of($"执行 {Fmt.Duration(s.ToolSeconds)} · 失败 {s.ToolFailures}", $"{Fmt.Duration(s.ToolSeconds)} · {s.ToolFailures} failed"), Palette.Amber);
        Kpi(Tr.Of("模型活跃时长", "Model time"), Fmt.Duration(s.WaitSeconds + s.GenerationSeconds), Tr.Of($"失败请求 {s.Failures}", $"{s.Failures} failed requests"), Palette.Violet);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var byDay = s.Days.ToDictionary(d => d.Day);
        _usage.Set([.. Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).Select(day =>
        {
            var d = byDay.GetValueOrDefault(day);
            return new BarsChart.Column(day.ToString("MM-dd"), d?.Tokens ?? 0, _settings.ShowCostEstimates ? d?.Usd : null,
                $"{day:yyyy-MM-dd}\n{Fmt.Tokens(d?.Tokens ?? 0, false)} tokens · {d?.Calls ?? 0} requests · {Fmt.Usd(d?.Usd ?? 0)}");
        })]);
        RenderHeat();

        double fresh = Math.Max(0, s.Input - s.Cached), answer = Math.Max(0, s.Output - s.Reasoning);
        (string, double, Color)[] tokenRows = [(Tr.Of("缓存输入", "Cached input"), s.Cached, Palette.Teal), (Tr.Of("未缓存输入", "Fresh input"), fresh, Palette.Blue),
            (Tr.Of("模型思考", "Reasoning"), s.Reasoning, Palette.Violet), (Tr.Of("模型回复", "Answers"), answer, Palette.Pink)];
        double tokenTotal = s.Tokens;
        _tokens.Set([.. tokenRows.Select(r => new DonutChart.Slice(r.Item1, r.Item2, r.Item3, $"{r.Item1} · {Fmt.Exact((long)r.Item2)}"))], Fmt.Tokens(s.Tokens), Tr.Of("Token 用量", "tokens"));
        _tokenLegend.Child = Col(1, [.. tokenRows.Select(r => (Control)Kit.Legend(r.Item3, r.Item1, Fmt.Tokens((long)r.Item2), Fmt.Percent(tokenTotal > 0 ? r.Item2 / tokenTotal : null)))]);
        (string, double, Color)[] timeRows = [(Tr.Of("模型等待（首字前）", "Waiting (before first token)"), s.WaitSeconds, Palette.Blue), (Tr.Of("模型生成", "Generating"), s.GenerationSeconds, Palette.Violet),
            (Tr.Of("工具执行", "Tool runs"), s.ToolSeconds, Palette.Teal)];
        var timeTotal = timeRows.Sum(r => r.Item2);
        _time.Set([.. timeRows.Select(r => new DonutChart.Slice(r.Item1, r.Item2, r.Item3, $"{r.Item1} · {Fmt.Duration(r.Item2)}"))], Fmt.Duration(timeTotal), Tr.Of("活跃时长", "active"));
        _timeLegend.Child = Col(1, [.. timeRows.Select(r => (Control)Kit.Legend(r.Item3, r.Item1, Fmt.Duration(r.Item2), Fmt.Percent(timeTotal > 0 ? r.Item2 / timeTotal : null)))]);
        _speed.Child = s.Throughput is { } tps ? Chip(Tr.Of($"输出速度 {Fmt.Rate(tps)}", $"Output {Fmt.Rate(tps)}"), Palette.Violet) : null;

        _purposes.Child = Ranks(s.Purposes.Select(b => (GlobalStatisticsStore.PurposeLabel(b.Name), (double)b.Tokens, $"{Fmt.Tokens(b.Tokens)} · ×{Fmt.Tokens(b.Calls)}",
            Tr.Of($"{b.Calls} 次请求 · {Fmt.Tokens(b.Tokens, false)} 词元 · {Fmt.Duration(b.Seconds)} · {Fmt.Usd(b.Usd)}", $"{b.Calls} requests · {Fmt.Tokens(b.Tokens, false)} tokens · {Fmt.Duration(b.Seconds)} · {Fmt.Usd(b.Usd)}"))));
        _models.Child = Ranks(s.Models.Select(b => (b.Name, (double)b.Tokens, $"{Fmt.Tokens(b.Tokens)} · {Fmt.Usd(b.Usd)}",
            Tr.Of($"{b.Calls} 次请求 · 失败 {b.Failures} · {Fmt.Duration(b.Seconds)}", $"{b.Calls} requests · {b.Failures} failed · {Fmt.Duration(b.Seconds)}"))));
        _tools.Child = Ranks(s.Tools.Select(b => (b.Name, (double)b.Calls, $"×{Fmt.Tokens(b.Calls)}" + (b.Failures > 0 ? Tr.Of($" · 失败 {b.Failures}", $" · {b.Failures} failed") : string.Empty),
            Tr.Of($"累计执行 {Fmt.Duration(b.Seconds)}", $"{Fmt.Duration(b.Seconds)} in total"))));
        RenderSessions();
        _first = false;
    }

    private static readonly Color[] Wheel = [Palette.Blue, Palette.Amber, Palette.Green, Palette.Pink, Palette.Violet, Palette.Teal, Palette.Orange, Palette.Indigo];

    private static Control Ranks(IEnumerable<(string Name, double Value, string Right, string Tip)> rows)
    {
        var all = rows.ToArray();
        if (all.Length == 0) return Text(Tr.Of("所选范围内没有记录。", "Nothing in this range."), 11.5, K.Muted).Margin(4, 10);
        var top = Math.Max(1e-9, all.Max(r => r.Value));
        var list = Col(0);
        for (var i = 0; i < Math.Min(9, all.Length); i++) list.Children.Add(ActivityPage.Rank(Wheel[i % Wheel.Length], all[i].Name, all[i].Right, all[i].Value / top, all[i].Tip));
        if (all.Length > 9) list.Children.Add(Text(Tr.Of($"另有 {all.Length - 9} 项", $"{all.Length - 9} more"), 10.5, K.Muted).Margin(4, 4));
        return list;
    }

    private void RenderHeat()
    {
        var metric = _heatMetric.Selected;
        _heat.Set(_stats.Heat.ToDictionary(p => p.Key, p => metric == 0 ? p.Value.Tokens : p.Value.Sessions), DateOnly.FromDateTime(DateTime.Today), 26);
    }

    private void RenderSessions()
    {
        IEnumerable<GlobalChat> chats = _stats.Chats;
        if (_archived.IsChecked != true) chats = chats.Where(c => !c.Archived);
        if (_search.Text is { Length: > 0 } q) chats = chats.Where(c => c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Model?.Contains(q, StringComparison.OrdinalIgnoreCase) == true);
        if (_day is { } day) chats = chats.Where(c => c.LastAt > 0 && DateOnly.FromDateTime(new DateTime(c.LastAt, DateTimeKind.Utc).ToLocalTime()) == day);
        chats = _sort.Selected switch { 1 => chats.OrderByDescending(c => c.Tokens), 2 => chats.OrderByDescending(c => c.LastInput), 3 => chats.OrderByDescending(c => c.Usd), _ => chats.OrderByDescending(c => c.LastAt) };
        var all = chats.ToArray();
        _sessionCount.Text = _day is { } d ? $"{all.Length} · {d:MM-dd}" : all.Length.ToString();
        _sessions.Children.Clear();
        var index = 0;
        foreach (var chat in all.Take(_shown)) _sessions.Children.Add(_first ? SessionCard(chat).Enter(8 + index++) : SessionCard(chat));
        if (all.Length > _shown)
        {
            var more = Action(Tr.Of($"显示更多（剩余 {all.Length - _shown}）", $"Show more ({all.Length - _shown} left)"), "Secondary");
            more.Click += (_, _) => { _shown += 30; RenderSessions(); };
            _sessions.Children.Add(more);
        }
        if (all.Length == 0) _sessions.Children.Add(Empty(TablerIconKind.MessageCircle, Tr.Of("没有符合条件的会话", "No matching sessions")));
    }

    private Control SessionCard(GlobalChat chat)
    {
        var ring = new DonutChart(58) { Thickness = 0.17 };
        ring.Set([new(Tr.Of("缓存输入", "Cached"), chat.Cached, Palette.Teal), new(Tr.Of("未缓存输入", "Fresh"), Math.Max(0, chat.Input - chat.Cached), Palette.Blue),
            new(Tr.Of("思考", "Reasoning"), chat.Reasoning, Palette.Violet), new(Tr.Of("回复", "Answers"), Math.Max(0, chat.Output - chat.Reasoning), Palette.Pink)],
            Fmt.Tokens(chat.LastInput), Tr.Of("上下文", "context"));
        var title = Text(chat.Title, 13, K.Ink, FontWeight.SemiBold);
        var when = chat.LastAt > 0 ? Fmt.Ago(new DateTimeOffset(chat.LastAt, TimeSpan.Zero)) : Fmt.None;
        var chips = Row(5, chat.Model is { Length: > 0 } m ? Tag(m) : null, chat.Pinned ? Chip(Tr.Of("置顶", "Pinned"), Palette.Amber) : null,
            chat.Archived ? Chip(Tr.Of("已归档", "Archived"), Palette.Slate) : null, chat.SubagentCalls > 0 ? Chip(Tr.Of("含子代理", "Subagents"), Palette.Indigo) : null);
        var facts = Col(1, Pair(Tr.Of("轮次 / 请求", "Turns / requests"), $"{chat.Turns} / {chat.Calls}"), Pair(Tr.Of("Token 总量", "Tokens"), Fmt.Tokens(chat.Tokens)),
            Pair(Tr.Of("缓存命中", "Cache hit"), Fmt.Percent(chat.Input > 0 ? (double)chat.Cached / chat.Input : null, 0)));
        if (_settings.ShowCostEstimates) facts.Children.Add(Pair(Tr.Of("预估费用", "Est. cost"), chat.Priced > 0 ? Fmt.Usd(chat.Usd) : Fmt.None));
        var body = Col(8, Cols("*,Auto", 8, title, Text(when, 11, K.Muted)), chips, Cols("Auto,*", 14, ring, facts));
        var note = Text(null, 11, K.Muted, wrap: true);
        note.IsVisible = false;
        body.Children.Add(note);
        var card = new Button
        {
            Content = body, Padding = new Thickness(14), CornerRadius = new CornerRadius(14),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            BorderThickness = new Thickness(1), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        card.Classes.Add("Ghost");
        card.Bind(Button.BackgroundProperty, K.Card).Bind(Button.BorderBrushProperty, K.Line60);
        card.Named($"Chat.{chat.Id:N}");
        AutomationProperties.SetName(card, Tr.Of($"打开会话 {chat.Title}", $"Open chat {chat.Title}"));
        card.Click += async (_, _) =>
        {
            note.Text = Tr.Of("正在打开会话…", "Opening chat…");
            note.IsVisible = true;
            try
            {
                note.Text = await _navigator.OpenAsync(chat.Id) switch
                {
                    ChatOpenResult.Missing => Tr.Of("本机已没有这条会话，仅保留用量统计。", "Only usage records remain on this device."),
                    ChatOpenResult.Failed => Tr.Of("加载会话失败，请重试。", "Could not load this chat. Try again."),
                    _ => null
                };
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _logger?.LogWarning("Chat navigation failed ({ErrorType}).", error.GetType().Name);
                note.Text = Tr.Of("无法打开会话，请刷新后重试。", "Could not open the chat. Refresh and try again.");
            }
            note.IsVisible = !string.IsNullOrEmpty(note.Text);
        };
        return card.Tip(Tr.Of("在聊天窗口中打开此会话", "Open in the chat window"));
    }

    public void Dispose()
    {
        _navigator.Dispose();
        _timer.Stop(); _timer.Tick -= Tick;
        Child = null;
    }
}
