using System.Collections.Immutable;
using System.ComponentModel;
using Avalonia;
using Avalonia.Threading;
using Everywhere.Automation;
using Everywhere.Chat;
using Everywhere.Common;
using Everywhere.Harness;
using Everywhere.Modding.Abstractions;
using Everywhere.Statistics;
using Everywhere.Views;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

internal sealed record CostSummary(double? Usd, int Priced, int Requests)
{
    public static readonly CostSummary None = new(null, 0, 0);
}

/// <summary>Everything a view needs about the active conversation, frozen at one instant.</summary>
internal sealed record SessionSnapshot(Guid? ChatId, string Title, WindowInsight Window, SessionAnalysis Analysis, SessionHistory? History,
    ImmutableArray<Insight> Insights, CostSummary Cost, bool Loading, bool Busy, bool CanCompact, string? Notice, long Version)
{
    public static readonly WindowInsight NoWindow = new(null, "Unavailable", null, null, null, null, null, null, null, false, null);
    public static readonly SessionSnapshot Empty = new(null, string.Empty, NoWindow, SessionAnalysis.Empty(Guid.Empty), null, [], CostSummary.None,
        false, false, false, null, 0);
    public double? Occupied => !Window.AwaitingMeasurement && Window.Used is >= 0 && Window.Capacity is > 0 ? (double)Window.Used.Value / Window.Capacity.Value : null;

    /// <summary>The steps of the turn that owns an assistant node.</summary>
    public (TurnInfo Turn, ImmutableArray<StepInfo> Steps)? TurnOf(Guid assistantNode)
    {
        var step = Analysis.Steps.LastOrDefault(s => s.NodeId == assistantNode);
        if (step is null || step.Turn >= Analysis.Turns.Length) return null;
        return (Analysis.Turns[step.Turn], [.. Analysis.Steps.Where(s => s.Turn == step.Turn)]);
    }
}

/// <summary>
/// One chat window's live reading. Host objects are touched on the UI thread or through published snapshots;
/// analysis and database reads run in the background and only immutable results come back.
/// </summary>
internal sealed class SessionEngine
{
    private readonly ChatWindow _window;
    private readonly IChatContextManager _manager;
    private readonly SessionStatisticsStore _store;
    private readonly ConversationAnalyzer _analyzer;
    private readonly PrefixProvider _prefix;
    private readonly string _dbPath, _cacheDirectory;
    private readonly CancellationTokenSource _stop;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private RootChatContext? _root;
    private SessionPricing? _rates;
    private Task<StatsBatch>? _read;
    private Task<SessionAnalysis?>? _analysis;
    private SessionAnalysis _latest = SessionAnalysis.Empty(Guid.Empty);
    private SessionHistory? _history;
    private Stamp? _stamp;
    private DateTimeOffset _nextRead, _nextAnalysis;
    private int _generation, _dirty = 1;
    private long _version;
    private volatile bool _stopped;
    private bool _forceRead, _couldCompact, _merged;
    private string? _notice;

    public SessionEngine(ChatWindow window, InsightSettings settings, IModContext context, TokenCounter counter, PrefixProvider prefix)
    {
        _window = window; _manager = window.ViewModel.ChatContextManager; Settings = settings; _prefix = prefix;
        _dbPath = Path.Combine(RuntimeConstants.WritableFolderPath, "db", "statistics.db");
        _cacheDirectory = RuntimeConstants.CacheFolderPath;
        _store = new SessionStatisticsStore(Path.GetDirectoryName(_dbPath)!);
        _analyzer = new ConversationAnalyzer(counter, NestedUsage);
        DataDirectory = context.DataDirectory;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(context.Stopping);
    }

    /// <summary>A detached engine for previews and tests: it shows the snapshots it is given and touches no host object.</summary>
    internal SessionEngine(InsightSettings settings, string dataDirectory)
    {
        Settings = settings; DataDirectory = dataDirectory;
        _window = null!; _manager = null!; _store = null!; _analyzer = null!; _prefix = null!;
        _dbPath = _cacheDirectory = string.Empty;
        _stop = new CancellationTokenSource();
    }

    internal bool IsPreview => _manager is null;
    internal void Preview(SessionSnapshot snapshot) { Snapshot = snapshot; Changed?.Invoke(); }

    public InsightSettings Settings { get; }
    public string DataDirectory { get; }
    public SessionSnapshot Snapshot { get; private set; } = SessionSnapshot.Empty;
    public ChatWindow Window => _window;
    public event Action? Changed;
    /// <summary>Raised when another surface asks the sidebar to show a request.</summary>
    public event Action<int>? InspectStepRequested;
    public event Action<string>? NavigateRequested;

    public void InspectNode(Guid assistantNode)
    {
        if (Snapshot.Analysis.Steps.LastOrDefault(s => s.NodeId == assistantNode) is { } step) InspectStepRequested?.Invoke(step.Index);
    }
    public void InspectStep(int index) => InspectStepRequested?.Invoke(index);
    public void Navigate(string target) => NavigateRequested?.Invoke(target);

    public void Start()
    {
        if (_manager is INotifyPropertyChanged notify) notify.PropertyChanged += ManagerChanged;
        Settings.PropertyChanged += SettingsChanged;
        _window.PropertyChanged += WindowChanged;
        _tick.Tick += Tick;
        SelectCurrent();
        if (_window.IsVisible) _tick.Start();
    }

    public void OnUi(Action work)
    {
        if (_stopped || _stop.IsCancellationRequested) return;
        if (Dispatcher.UIThread.CheckAccess()) work();
        else Dispatcher.UIThread.Post(() => { if (!_stopped && !_stop.IsCancellationRequested) work(); });
    }

    private void ManagerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IChatContextManager.Current) or nameof(IChatContextManager.CurrentMetadata)) OnUi(SelectCurrent);
    }
    private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => OnUi(() => { _nextRead = default; Publish(); });
    private void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_stopped || e.Property != Visual.IsVisibleProperty) return;
        if (_window.IsVisible) { _tick.Start(); SelectCurrent(); Refresh(); } else _tick.Stop();
    }
    private void MarkDirty(object? sender, EventArgs e) => Interlocked.Exchange(ref _dirty, 1);
    private void RootChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The host publishes and clears even short generations in its own domain; copy the prefix while it is visible.
        if (e.PropertyName == nameof(ChatContext.GenerationContext) && sender is RootChatContext root) _prefix.Observe(root);
        Interlocked.Exchange(ref _dirty, 1);
    }

    private void SelectCurrent()
    {
        var next = _manager.Current;
        if (ReferenceEquals(next, _root)) return;
        Unsubscribe();
        _root = next;
        next.ContextUsage.PropertyChanged += MarkDirty;
        next.PropertyChanged += RootChanged;
        next.Data.BranchChanged += MarkDirty;
        next.Data.DurableChanged += MarkDirty;
        _prefix.Observe(next);
        _generation++;
        _history = null; _stamp = null; _notice = null; _merged = false;
        _latest = SessionAnalysis.Empty(next.Data.Metadata.Id);
        _forceRead = true; _nextRead = default; _nextAnalysis = default;
        Interlocked.Exchange(ref _dirty, 1);
        Publish(); // clear the previous chat immediately
    }

    private void Unsubscribe()
    {
        if (_root is null) return;
        _root.ContextUsage.PropertyChanged -= MarkDirty;
        _root.PropertyChanged -= RootChanged;
        _root.Data.BranchChanged -= MarkDirty;
        _root.Data.DurableChanged -= MarkDirty;
    }

    private ContextUsageSnapshot? NestedUsage(ChatData data)
    {
        try { return _root is { } root && !ReferenceEquals(root.Data, data) ? root.GetNested(data).ContextUsage.Snapshot : null; }
        catch (Exception e) when (e is KeyNotFoundException or ObjectDisposedException or InvalidOperationException) { return null; }
    }

    public bool CanCompact => !_stopped && _root is { IsBusy: false } root && root.Data.HasHistory &&
        _window.ViewModel.Settings.Model.SelectedCustomAssistant is not null && _window.ViewModel.CompactContextCommand.CanExecute(null);

    private WindowInsight LiveWindow()
    {
        var s = _root?.ContextUsage.Snapshot ?? ContextUsageSnapshot.NotMeasured;
        var assistant = _window.ViewModel.Settings.Model.SelectedCustomAssistant;
        var model = s.ModelId ?? assistant?.Configuration.ModelId;
        long? limit = s.ContextLimit;
        if (limit is null && assistant?.Configuration is { ContextLimit: > 0 } config && model == config.ModelId) limit = config.ContextLimit;
        var threshold = ContextUsageSnapshot.NormalizeCompressionThresholdPercentage(_root?.GenerationContext?.ContextCompressionThreshold ??
            assistant?.ContextCompressionThreshold ?? ContextUsageSnapshot.DefaultCompressionThresholdPercentage);
        return new(model, s.Kind.ToString(), s.TotalTokenCount, limit, s.CachedInputTokenCount, s.InputTokenCount,
            s.OutputTokenCount, s.ReasoningTokenCount, s.UpdatedAt, s.IsCompactedAwaitingMeasurement, threshold);
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_stopped || _stop.IsCancellationRequested) return;
        SelectCurrent();
        if (_root is not { } root) return;
        var now = DateTimeOffset.UtcNow;
        var changed = false;
        var id = root.Data.Metadata.Id;

        if (_read is { IsCompleted: true } read)
        {
            _read = null;
            if (read.IsCompletedSuccessfully && read.Result is { } batch && batch.Generation == _generation)
            {
                _rates = batch.Prices ?? _rates;
                if (batch.History is { } history && history.ChatId == id)
                {
                    _stamp = history.Notice is null ? batch.Stamp : null;
                    _history = history; _notice = LocalNotice(history.Notice); _merged = false; changed = true;
                }
            }
            else if (read.IsFaulted) { _ = read.Exception; _notice = Tr.Of("读取统计库失败，可点击刷新重试。", "Could not read the statistics database. Refresh to retry."); changed = true; }
        }
        if (_analysis is { IsCompleted: true } done)
        {
            _analysis = null;
            if (done.IsCompletedSuccessfully && done.Result is { } analysis && analysis.ChatId == id) { _latest = analysis; _merged = false; changed = true; }
            else if (done.IsFaulted) _ = done.Exception;
        }

        if (_analysis is null && now >= _nextAnalysis && Interlocked.Exchange(ref _dirty, 0) != 0)
        {
            // Streaming updates arrive many times per second; a short pause between passes keeps them cheap.
            _nextAnalysis = now.AddMilliseconds(root.IsBusy ? 900 : 200);
            var settings = _window.ViewModel.Settings;
            var window = LiveWindow();
            var prefix = _prefix.Resolve(root, settings.Model.SelectedCustomAssistant, settings.Plugin.ToolEnablementRulesets, (int)Math.Min(int.MaxValue, window.Capacity ?? 0));
            var data = root.Data;
            var token = _stop.Token;
            _analysis = Task.Run(() =>
            {
                try
                {
                    var result = _analyzer.Analyze(data, prefix, token);
                    _prefix.Remember(result.ChatId, result.Prefix);
                    return result;
                }
                catch (OperationCanceledException) { return null; }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException) { Interlocked.Exchange(ref _dirty, 1); return null; }
            }, token);
        }

        if (_read is null && (_forceRead || now >= _nextRead))
        {
            var generation = _generation; var previous = _forceRead ? null : _stamp; var prices = _rates; var stamp0 = _stamp; var token = _stop.Token;
            _forceRead = false;
            _nextRead = now.AddSeconds(Settings.RefreshSeconds);
            _read = Task.Run(() =>
            {
                var stamp = Stamp.Read(_dbPath, _cacheDirectory);
                if (stamp == previous) return new StatsBatch(generation, stamp, null, prices);
                var rates = prices is null || stamp0?.PriceTime != stamp.PriceTime ? SessionPricing.Read(_cacheDirectory) : prices;
                return new StatsBatch(generation, stamp, _store.Read(id, token), rates);
            }, token);
        }

        var canCompact = CanCompact;
        var live = LiveWindow();
        if (changed || !_merged || live != Snapshot.Window || canCompact != _couldCompact || root.IsBusy != Snapshot.Busy) { _couldCompact = canCompact; Publish(); }
    }

    private void Publish()
    {
        var root = _root;
        var window = root is null ? SessionSnapshot.NoWindow : LiveWindow();
        var history = _history is { } h && h.ChatId == root?.Data.Metadata.Id ? h : null;
        var analysis = Merge(_latest, history, out var cost);
        _merged = true;
        var insights = analysis.Steps.Length > 0 || analysis.Current.Total > 0 ? InsightRules.Evaluate(analysis, window, Settings.WarningPercent) : [];
        var title = root?.Data.Metadata.ActualTopic ?? string.Empty;
        Snapshot = new(root?.Data.Metadata.Id, title, window, analysis, history, insights, cost,
            _analysis is not null && analysis.Revision < 0 || _read is not null && history is null, root?.IsBusy == true, CanCompact, _notice, ++_version);
        Changed?.Invoke();
    }

    /// <summary>Attaches provider-reported usage to the steps reconstructed from messages.</summary>
    private SessionAnalysis Merge(SessionAnalysis analysis, SessionHistory? history, out CostSummary cost)
    {
        cost = CostSummary.None;
        if (history is null) return analysis;
        var rates = _rates;
        double usd = 0; int priced = 0;
        foreach (var request in history.Requests)
            if (rates?.Estimate(request) is { } amount) { usd += amount; priced++; }
        cost = new(priced > 0 ? usd : null, priced, history.Requests.Count);
        if (analysis.Steps.Length == 0) return analysis;

        var calls = history.Timeline.Events.Where(e => e.Lane == TimelineLane.Model && e.NodeId.HasValue && e.RequestId.HasValue &&
            e.Purpose is null or StatisticsModelInvocationPurpose.ChatResponse or StatisticsModelInvocationPurpose.ContinueResponse)
            .GroupBy(e => e.NodeId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(e => e.Started).ToArray());
        var steps = analysis.Steps.ToBuilder();
        var events = analysis.Events.ToBuilder();
        string? lastModel = null;
        foreach (var group in analysis.Steps.GroupBy(s => s.NodeId))
        {
            if (!calls.TryGetValue(group.Key, out var list)) continue;
            var cursor = 0; var retries = 0;
            foreach (var step in group)
            {
                // Failed attempts precede the request that produced this step's output.
                while (cursor < list.Length && list[cursor].Outcome is TimelineOutcome.Failed or TimelineOutcome.Canceled &&
                       (cursor + 1 < list.Length || list[cursor].Tokens?.Output is null)) { cursor++; retries++; }
                if (cursor >= list.Length) break;
                var call = list[cursor++];
                var u = call.Tokens;
                var actual = new StepActual(call.RequestId!.Value, call.Name ?? string.Empty, u?.Input, u?.Cached, u?.Output, u?.Reasoning,
                    call.DurationSeconds, u?.GenerationSeconds, retries);
                retries = 0;
                double? price = u is not null && rates?.Estimate(new RequestInsight(step.NodeId, actual.Model, call.Started, u)) is { } p ? p : null;
                steps[step.Index] = step with { Actual = actual, UsdCost = price };
                if (lastModel is not null && actual.Model.Length > 0 && actual.Model != lastModel)
                {
                    events.Add(new(EventKind.ModelSwitch, call.Started, step.Index, step.Turn, $"{lastModel} → {actual.Model}",
                        Tr.Of("切换模型会使之前的前缀缓存失效。", "Switching models invalidates the earlier prefix cache."), null, step.NodeId));
                    steps[step.Index] = steps[step.Index] with { Flags = steps[step.Index].Flags.Add(EventKind.ModelSwitch) };
                }
                if (actual.Model.Length > 0) lastModel = actual.Model;
            }
        }
        return analysis with { Steps = steps.ToImmutable(), Events = [.. events.OrderBy(e => e.Time)] };
    }

    public void Refresh() => OnUi(() =>
    {
        if (IsPreview) return;
        _forceRead = true; _nextAnalysis = default;
        Interlocked.Exchange(ref _dirty, 1);
        Tick(null, EventArgs.Empty);
    });

    public void Compact()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!IsPreview && CanCompact && ReferenceEquals(_manager.Current, _root)) _window.ViewModel.CompactContextCommand.Execute(null);
    }

    /// <summary>Loads the bodies of every turn on the branch so the estimate can cover them.</summary>
    public async Task LoadAllAsync()
    {
        if (_root is not { } root) return;
        try
        {
            foreach (var turn in root.Data.SelectedTurns) await root.EnsureTurnLoadedAsync(turn, _stop.Token);
            await root.EnsureTurnLoadedAsync(null, _stop.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or ObjectDisposedException) { }
        Interlocked.Exchange(ref _dirty, 1);
    }

    internal sealed record AssistantPolicy(Guid Id, string Name, int Threshold, VisualContextLengthLimit VisualBudget, int MaxRounds);
    public AssistantPolicy? CurrentPolicy =>
        !IsPreview && _window.ViewModel.Settings.Model.SelectedCustomAssistant is { } a
            ? new(a.Id, a.Name ?? a.Configuration.ModelId ?? Tr.Of("当前助手", "Current assistant"), a.ContextCompressionThreshold, a.VisualContextLengthLimit, a.MaxContextRounds) : null;

    public string ApplyPolicy(AssistantPolicy original, int threshold, VisualContextLengthLimit budget)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_stopped || _root?.IsBusy != false) return Tr.Of("请在当前轮结束后再应用。", "Apply after the current turn finishes.");
        var assistant = _window.ViewModel.Settings.Model.SelectedCustomAssistant;
        if (assistant is null || CurrentPolicy != original) return Tr.Of("助手或策略已变更，请重新打开后再应用。", "The assistant or its policy changed. Reopen and try again.");
        if (threshold is < ContextUsageSnapshot.MinimumCompressionThresholdPercentage or > ContextUsageSnapshot.MaximumCompressionThresholdPercentage || !Enum.IsDefined(budget))
            return Tr.Of("取值超出宿主支持的范围。", "The value is outside the range the host supports.");
        assistant.ContextCompressionThreshold = threshold;
        assistant.VisualContextLengthLimit = budget;
        Refresh();
        return Tr.Of($"已更新「{assistant.Name}」的策略。", $"Updated the policy of “{assistant.Name}”.");
    }

    private static string? LocalNotice(string? notice) => notice switch
    {
        null => null,
        "Statistics database is busy." => Tr.Of("统计库正在写入，稍后自动重试。", "The statistics database is busy; retrying shortly."),
        "Some statistics are unavailable in this database schema." => Tr.Of("此版本的统计库仅提供部分字段。", "This statistics schema provides only some fields."),
        "Statistics database is unavailable." => Tr.Of("尚无统计库，实际用量将在首次请求后出现。", "No statistics database yet. Actual usage appears after the first request."),
        _ => Tr.Of("统计库暂不可读。", "The statistics database is not readable right now.")
    };

    public void Detach()
    {
        _tick.Stop(); _tick.Tick -= Tick;
        _window.PropertyChanged -= WindowChanged;
        Settings.PropertyChanged -= SettingsChanged;
        if (_manager is INotifyPropertyChanged notify) notify.PropertyChanged -= ManagerChanged;
        Unsubscribe();
        _root = null;
        Changed = null; InspectStepRequested = null; NavigateRequested = null;
    }

    public async Task StopAsync()
    {
        _stopped = true;
        await _stop.CancelAsync().ConfigureAwait(false);
        try { await Task.WhenAll(_read ?? Task.CompletedTask, _analysis ?? Task.CompletedTask).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        finally { _stop.Dispose(); }
    }

    private sealed record StatsBatch(int Generation, Stamp Stamp, SessionHistory? History, SessionPricing? Prices);
    private sealed record Stamp(long DbTime, long WalTime, long WalBytes, long PriceTime)
    {
        public static Stamp Read(string db, string cache)
        {
            var wal = new FileInfo(db + "-wal");
            return new(File.GetLastWriteTimeUtc(db).Ticks, wal.LastWriteTimeUtc.Ticks, wal.Exists ? wal.Length : 0,
                File.GetLastWriteTimeUtc(Path.Combine(cache, "models-dev.json")).Ticks);
        }
    }
}