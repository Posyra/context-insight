using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Everywhere.Common;
using Everywhere.Common.Notification;
using Everywhere.I18N;
using Everywhere.Messages;
using Everywhere.ViewModels;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>The Home and standalone views share one dashboard and one cancellable reader.</summary>
internal sealed partial class DashboardPage : Border, IMainViewNavigationTopLevelItem, IDisposable, IAsyncDisposable
{
    public int Index => 45;
    public TablerIconKind Icon => TablerIconKind.ChartDonut;
    public IDynamicLocaleKey TitleKey { get; } = new DirectLocaleKey(Tr.Of("上下文洞察", "Context Insight"));
    public string RouteKey { get; }

    private readonly InsightSettings _settings;
    private readonly ChatNavigator _navigator;
    private readonly ILogger? _logger;
    private readonly CancellationToken _stop;
    private readonly GlobalStatisticsStore _store;
    private readonly DispatcherTimer _timer = new();
    private readonly StackPanel _body = Col(16);
    private readonly TextBlock _status = Text(null, 12, K.Muted, wrap: true);
    private readonly TextBlock _date = Text(null, 12, K.Muted, wrap: true);
    private readonly MetricStrip _updated = new();
    private readonly Segmented _range;
    private readonly Button _resetDay, _refresh;
    private readonly Border _notice = new();
    private readonly Border _emptyRange = new() { IsVisible = false };
    private readonly WrapPanel _shortcuts = Wrap(4);
    private Button? _start;
    private readonly Border _kpis = new(), _breakdowns = new(), _rankings = new();
    private readonly Border _observed = new() { IsVisible = false };
    private readonly AdaptivePair _hero;
    private ActivityIndex.Scope _activityScope;
    private readonly ScrollViewer _scroll;
    private GlobalStats _stats = GlobalStats.Empty;
    private CancellationTokenSource? _reader;
    private Task _refreshLoop = Task.CompletedTask;
    private DashboardStamp? _stamp;
    private DashboardQuery _requestedQuery;
    private DateOnly? _day;
    private bool _isAttached, _isDisposed, _isPending, _forceRead, _hasResult, _settingsQueued;
    private int _request;
    private long _lastScroll;

    public DashboardPage(string modId, InsightSettings settings, IServiceProvider services, CancellationToken stop,
        GlobalStatisticsStore? store = null, ActivityIndex? activity = null)
    {
        RouteKey = modId;
        _settings = settings;
        _stop = stop;
        _navigator = new ChatNavigator(services, stop);
        _logger = services.GetService<ILoggerFactory>()?.CreateLogger(RouteKey);
        _store = store ?? new GlobalStatisticsStore(Path.Combine(RuntimeConstants.WritableFolderPath, "db"), RuntimeConstants.CacheFolderPath, activity);
        _range = new Segmented([Tr.Of("今天", "Today"), Tr.Of("7 天", "7 days"), Tr.Of("30 天", "30 days"), Tr.Of("全部", "All")],
            (int)settings.DashboardDefaultRange, stretch: true, fontSize: 12) { MinHeight = 32, MaxWidth = 316 };
        _range.Named("Range");
        _date.Named("Period");
        _range.VerticalAlignment = VerticalAlignment.Center;
        _range.Changed += i =>
        {
            _day = null;
            _settings.DashboardDefaultRange = (DashboardRange)i;
            ResetFilter();
            Reload();
        };
        _resetDay = Action(Tr.Of("退出单日", "Clear day"), "Secondary", TablerIconKind.X);
        _resetDay.Click += (_, _) => SelectDay(null);
        _resetDay.Named("ClearDay");
        _resetDay.IsVisible = false;
        _refresh = IconButton(TablerIconKind.Refresh, Tr.Of("刷新统计", "Refresh statistics"), 16).Named("Reload");
        _refresh.Click += (_, _) => Reload();
        _status.IsVisible = false;
        _status.Named("DashboardStatus");
        _notice.IsVisible = false;
        _hero = new AdaptivePair(TrendCard(), CalendarCard(), 832, 0.575).Named("Overview");
        var header = HeaderRow(services);
        var footer = new AdaptivePair(_updated, _shortcuts, 530, 0.54, 6);
        _body.Children.AddRange([header, _notice, _status, _emptyRange.Named("EmptyRange"), _hero.Enter(), _kpis.Enter(1), _breakdowns.Enter(2),
            _profiles.Named("UsageProfiles").Enter(3), _rankings.Enter(3), _observed.Named("Observed").Enter(4), SessionSection(), footer]);
        _body.HorizontalAlignment = HorizontalAlignment.Stretch;
        _body.Named("DashboardBody");
        _scroll = Scroll(_body).Named("DashboardScroll");
        _scroll.ScrollChanged += ScrollChanged;
        Child = _scroll;
        _timer.Tick += Tick;
        _settings.PropertyChanged += OptionsChanged;
        AttachedToVisualTree += Attached;
        DetachedFromVisualTree += Detached;
        SizeChanged += Resized;
        Resized(this, null);
        ApplyOptions();
    }

    internal IDisposable? RetainSupportCard(Everywhere.Views.Pages.HomePage home) => HomeSupportCard.Find(home, _body);

    private Control HeaderRow(IServiceProvider services)
    {
        var header = Text(Tr.Of("上下文洞察", "Context Insight"), 25, K.Ink, FontWeight.SemiBold, true);
        var home = services.GetService<HomePageViewModel>();
        var main = services.GetService<MainViewModel>();
        var start = Action(Tr.Of("开始聊天", "Start chat"), "Primary", TablerIconKind.MessageCirclePlus).Named("StartChat");
        start.Command = home?.StartChatCommand;
        start.CornerRadius = new CornerRadius(11);
        start.Padding = new Thickness(13, 7);
        var preferences = IconButton(TablerIconKind.Adjustments, Tr.Of("自定义洞察", "Customize insights"), 17).Named("Preferences");
        preferences.Click += (_, _) => main?.NavigateTo(MainViewNavigateMessage.ToMod(RouteKey));
        var actions = Wrap(6, preferences, _refresh, start);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.VerticalAlignment = VerticalAlignment.Center;
        _start = start;
        if (home is not null)
        {
            var welcome = Action(Tr.Of("欢迎页", "Welcome"), icon: TablerIconKind.Home);
            welcome.Command = home.OpenWelcomeDialogCommand;
            var changes = Action(Tr.Of("更新日志", "What's new"), icon: TablerIconKind.Sparkles);
            changes.Command = home.OpenChangeLogCommand;
            _shortcuts.Children.AddRange([welcome, changes]);
            _shortcuts.HorizontalAlignment = HorizontalAlignment.Right;
        }
        if (home is not null && _settings.ReplaceHome)
        {
            // Keep the host's actionable notices available when its original Home content is suspended.
            var messages = new ItemsControl
            {
                ItemsSource = home.Notifications,
                ItemTemplate = new FuncDataTemplate<DynamicNotification>((message, _) =>
                {
                    var dismiss = IconButton(TablerIconKind.X, Tr.Of("关闭通知", "Dismiss notification"));
                    dismiss.Command = message.DismissCommand;
                    dismiss.CommandParameter = message;
                    dismiss.IsVisible = message.CanDismiss;
                    var action = Action(message.ActionButtonContentKey?.ToString() ?? string.Empty, "Secondary");
                    action.Command = message.ActionCommand;
                    action.IsVisible = message.ActionCommand is not null;
                    return Inset(Cols("Auto,*,Auto,Auto", 8, Kit.Icon(TablerIconKind.Bell, 16, K.Accent),
                        Text(message.ContentKey.ToString(), 12, K.Ink, wrap: true), action, dismiss), 10).Margin(0, 0, 0, 5);
                })
            };
            _notice.Child = messages;
            _notice.IsVisible = messages.ItemCount > 0;
            messages.PropertyChanged += (_, change) =>
            {
                if (change.Property == ItemsControl.ItemCountProperty) _notice.IsVisible = messages.ItemCount > 0;
            };
        }
        var title = Cols("Auto,*", 12, Brand.Mark(42), Col(2, header, Wrap(7, _date, _resetDay)));
        var controls = new AdaptivePair(_range, actions, 504, 0.53, 8);
        return new AdaptivePair(title, controls, 833, 0.37, 10);
    }

    private void Attached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_isDisposed) return;
        _isAttached = true;
        ConfigureTimer();
        Reload(false);
    }

    private void Detached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        _timer.Stop();
        _reader?.Cancel();
    }

    private void Resized(object? sender, SizeChangedEventArgs? e)
    {
        var width = Bounds.Width;
        var side = width switch { < 520 => 12d, < 940 => 20d, _ => 28d };
        _body.Margin = new Thickness(side, width < 520 ? 14 : 21, side + 3, 28);
        _body.Spacing = width < 520 ? 11 : 15;
        _range.HorizontalAlignment = width is >= 570 and < 890 ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
    }

    private void OptionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isDisposed || _settingsQueued) return;
        if (e.PropertyName is not (null or nameof(InsightSettings.DashboardDefaultRange) or nameof(InsightSettings.DashboardRefreshSeconds)
            or nameof(InsightSettings.DashboardPageSize) or nameof(InsightSettings.IncludeArchived) or nameof(InsightSettings.ShowHomeActions)
            or nameof(InsightSettings.ShowDashboardKpis) or nameof(InsightSettings.ShowUsageTrend) or nameof(InsightSettings.ShowHeatmap)
            or nameof(InsightSettings.HeatmapWeeks) or nameof(InsightSettings.ShowBreakdowns) or nameof(InsightSettings.ShowRankings)
            or nameof(InsightSettings.RankingLimit) or nameof(InsightSettings.ShowReliability) or nameof(InsightSettings.ShowSessions)
            or nameof(InsightSettings.SessionGrouping) or nameof(InsightSettings.CompactSessionList) or nameof(InsightSettings.ShowWorkspaces)
            or nameof(InsightSettings.ShowCostEstimates) or nameof(InsightSettings.ShowCache) or nameof(InsightSettings.ShowReasoning)
            or nameof(InsightSettings.ShowPerformance) or nameof(InsightSettings.ShowTools) or nameof(InsightSettings.CompactNumbers)
            or nameof(InsightSettings.ShowActiveHours) or nameof(InsightSettings.ShowContextComposition)
            or nameof(InsightSettings.ShowSkillRanking) or nameof(InsightSettings.ShowProgramRanking) or nameof(InsightSettings.AllowContentPreview)
            or nameof(InsightSettings.UseAccessiblePalette) or nameof(InsightSettings.EnhanceRing) or nameof(InsightSettings.ShowFooters)
            or nameof(InsightSettings.ShowSidebar) or nameof(InsightSettings.ShowBrowser))) return;
        _settingsQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _settingsQueued = false;
            if (_isDisposed) return;
            var previous = _activityScope;
            ApplyOptions();
            if (previous != _activityScope)
            {
                _observed.IsVisible = false;
                _observed.Child = null;
                if (_filter?.Group is Group.Skill or Group.Program) ResetFilter();
            }
            if ((!_settings.ShowContextComposition && _filter?.Group == Group.Category) ||
                (!_settings.ShowActiveHours && _filter?.Group == Group.Hour)) ResetFilter();
            // Conceal existing titles immediately, even if the database is temporarily unavailable.
            if (!_settings.AllowContentPreview && _hasResult && _settings.ShowSessions) RenderSessions(false);
            if (AllHidden || !_hasResult || previous != _activityScope || Query() != _requestedQuery || _stats.Query != Query()) Reload();
            else if (_hasResult && _stats.Query == _requestedQuery) Render(false);
        });
    }

    // The refresh timer follows preferences, not temporarily empty data. The first request must
    // bring an empty Home to life even if the user has hidden the session list.
    private bool WantsMetrics => _settings.ShowUsageTrend || _settings.ShowHeatmap || _settings.ShowDashboardKpis ||
        _settings.ShowBreakdowns || _settings.ShowReliability || _settings.ShowActiveHours ||
        _settings.ShowContextComposition || _settings.ShowRankings;
    private bool AllHidden => !WantsMetrics && !_settings.ShowSessions;

    private void ApplyOptions()
    {
        if (_start is not null) _start.IsVisible = _settings.ShowHomeActions && _start.Command is not null;
        _shortcuts.IsVisible = _settings.ShowHomeActions && _shortcuts.Children.Count > 0;
        if (_range.Selected != (int)_settings.DashboardDefaultRange) _day = null;
        _range.Select((int)_settings.DashboardDefaultRange, false);
        SetPanelVisibility();
        _activityScope = ActivityIndex.Scope.From(_settings);
        if (_filter is { Group: Group.Tool } && !_settings.ShowTools ||
            _filter?.Group is Group.Model or Group.Purpose or Group.Tool or Group.Skill or Group.Program && !_settings.ShowRankings) ResetFilter();
        if (!_settings.ShowContextComposition && !_settings.ShowActiveHours) { _profiles.IsVisible = false; _profiles.Child = null; }
        UpdateMetricOptions();
        UpdateSessionOptions();
        ConfigureTimer();
    }

    private void SetPanelVisibility()
    {
        var empty = _stats.Calls == 0 && _stats.ToolCalls == 0 && _stats.Quality.VisualCaptures == 0;
        _emptyRange.IsVisible = empty && WantsMetrics && _stats.Notice is null;
        _trendCard.IsVisible = !empty && _settings.ShowUsageTrend;
        _calendarCard.IsVisible = _settings.ShowHeatmap && (!empty || _stats.Calendar.Values.Any(day => day.Calls > 0));
        _hero.IsVisible = _trendCard.IsVisible || _calendarCard.IsVisible;
        _kpis.IsVisible = !empty && _settings.ShowDashboardKpis;
        _breakdowns.IsVisible = !empty && (_settings.ShowBreakdowns || _settings.ShowReliability);
        _rankings.IsVisible = !empty && _settings.ShowRankings;
        _sessionSection.IsVisible = _settings.ShowSessions && (!empty || !_stats.Chats.IsEmpty || !WantsMetrics);
    }

    private void ConfigureTimer()
    {
        _timer.Stop();
        if (!_isAttached || AllHidden || _settings.DashboardRefreshSeconds == 0) return;
        _timer.Interval = TimeSpan.FromSeconds(_settings.DashboardRefreshSeconds);
        _timer.Start();
    }

    private DashboardQuery Query() => new((DashboardRange)_range.Selected, _day, DateOnly.FromDateTime(DateTime.Today), _settings.HeatmapWeeks);

    private void SelectDay(DateOnly? day)
    {
        _day = day;
        ResetFilter();
        Reload();
    }

    private void ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.Y != 0) _lastScroll = Environment.TickCount64;
    }

    // Database reads already happen in the background. Postpone only a passive
    // result that would rebuild the dashboard during a wheel or inertial scroll.
    // One existing read operation owns the wait. Never schedule work per wheel tick.
    private async Task WaitForScrollAsync(CancellationToken token)
    {
        while (_lastScroll != 0 && Environment.TickCount64 - _lastScroll < 180)
        {
            var remaining = Math.Clamp(180 - (Environment.TickCount64 - _lastScroll), 1, 180);
            await Task.Delay((int)remaining, token);
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_isAttached && IsEffectivelyVisible && _refreshLoop.IsCompleted && TopLevel.GetTopLevel(this) is not Window { WindowState: WindowState.Minimized }) Reload(false);
    }

    private void Reload(bool force = true)
    {
        if (!_isAttached || _isDisposed || _stop.IsCancellationRequested) return;
        if (AllHidden)
        {
            _isPending = false;
            _reader?.Cancel();
            _request++;
            SetStatus(Tr.Of("已隐藏所有统计组件。可在模组设置中重新开启。", "All dashboard sections are hidden. Show them in mod settings."));
            return;
        }
        _requestedQuery = Query();
        _isPending = true;
        _forceRead |= force;
        _request++;
        if (!_refreshLoop.IsCompleted) { _reader?.Cancel(); return; }
        _refreshLoop = ReadLoopAsync();
    }

    private async Task ReadLoopAsync()
    {
        while (_isPending && !_isDisposed && _isAttached && !_stop.IsCancellationRequested)
        {
            var serial = _request;
            var query = _requestedQuery;
            var shouldCheckStamp = !_forceRead && _hasResult && _stats.Query == query;
            _isPending = _forceRead = false;
            using var reader = CancellationTokenSource.CreateLinkedTokenSource(_stop);
            _reader = reader;
            var token = reader.Token;
            if (!shouldCheckStamp) _refresh.IsEnabled = false;
            if (!_hasResult) SetStatus(Tr.Of("正在读取本机统计…", "Reading local statistics…"));
            try
            {
                var last = _stamp;
                var (stamp, result) = await Task.Run(() =>
                {
                    var stamp = _store.Stamp();
                    return (stamp, shouldCheckStamp && last == stamp ? null : _store.Read(query, token));
                }, token);
                if (result is null) continue;
                if (shouldCheckStamp) await WaitForScrollAsync(token);
                if (serial != _request || token.IsCancellationRequested || _isDisposed || !_isAttached) continue;
                _stamp = result.Notice is null ? stamp : null;
                SetStatus(result.Notice);
                if (_hasResult && result.Notice is not null && result.Calls == 0 && _stats.Query == result.Query) continue;
                _stats = result;
                Render(!_hasResult);
                _hasResult = true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _logger?.LogWarning("Dashboard refresh failed ({ErrorType}).", error.GetType().Name);
                SetStatus(Tr.Of("统计刷新失败，请稍后重试。", "Could not update statistics. Try again shortly."));
            }
            finally { _reader = null; _refresh.IsEnabled = true; }
        }
    }

    private void SetStatus(string? message)
    {
        _status.Text = message;
        _status.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private void Render(bool initial)
    {
        var query = _stats.Query;
        SetStatus(_stats.Notice);
        _date.Text = query.Length switch
        {
            1 => query.End.ToString(Tr.Chinese ? "yyyy 年 M 月 d 日" : "MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture),
            null => Tr.Of("全部历史记录", "All recorded activity"),
            _ => $"{query.Start:yyyy.MM.dd}  —  {query.End:yyyy.MM.dd}"
        };
        _resetDay.IsVisible = query.Day.HasValue;
        SetPanelVisibility();
        _emptyRange.Child = _emptyRange.IsVisible ? EmptyRange() : null;
        if (_trendCard.IsVisible) RenderTrend();
        if (_calendarCard.IsVisible) RenderCalendar();
        if (_kpis.IsVisible) RenderMetrics();
        if (_breakdowns.IsVisible) RenderBreakdowns();
        RenderProfiles();
        if (!_emptyRange.IsVisible && !_profiles.IsVisible && !_hero.IsVisible && !_kpis.IsVisible && !_breakdowns.IsVisible && !_rankings.IsVisible &&
            !_sessionSection.IsVisible && _stats.Notice is null)
            SetStatus(Tr.Of("此范围暂时没有可显示的时段或组成。可切换到多日范围，或打开有用量记录的会话。",
                "No hourly profile or matched composition is available here. Try a longer range or open a chat with reported usage."));
        if (_rankings.IsVisible) RenderRanks();
        RenderObserved();
        if (_settings.ShowSessions) RenderSessions(initial);
        var at = DateTime.Now;
        _updated.Items.Clear();
        _updated.Add(Tr.Of("本机统计更新于", "Last local update"), at.ToString("HH:mm:ss"), TablerIconKind.Clock);
        if (_stats.Quality.Devices > 0) _updated.Add(Tr.Of("记录设备", "Recorded devices"), _stats.Quality.Devices.ToString());
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _totalAnimation?.Dispose();
        _navigator.Dispose();
        _reader?.Cancel();
        _timer.Stop();
        _timer.Tick -= Tick;
        _scroll.ScrollChanged -= ScrollChanged;
        _settings.PropertyChanged -= OptionsChanged;
        AttachedToVisualTree -= Attached;
        DetachedFromVisualTree -= Detached;
        SizeChanged -= Resized;
        _sessionSection.RemoveHandler(Button.ClickEvent, OpenSession);
        ClearCards();
        _notice.Child = null;
        Child = null;
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();
        await _refreshLoop;
    }
}
