using System.Collections.Immutable;
using System.ComponentModel;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Everywhere.Automation;
using Everywhere.Chat;
using Everywhere.Common;
using Everywhere.Harness;
using Everywhere.Modding.Abstractions;
using Everywhere.Views;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

internal sealed record CostSummary(double? Usd, int Priced, int Requests)
{
    public static readonly CostSummary None = new(null, 0, 0);
}

/// <summary>Everything a view needs about the active conversation, frozen at one instant.</summary>
internal sealed record SessionSnapshot(Guid? ChatId, string Title, WindowInsight Window, SessionAnalysis Analysis, SessionHistory? History,
    ImmutableArray<Insight> Insights, CostSummary Cost, bool Loading, bool Busy, bool CanCompact, string? Notice, long Version, WindowReading Reading,
    IReadOnlyDictionary<Guid, ReplySummary> Replies)
{
    public static readonly WindowInsight NoWindow = new(null, "Unavailable", null, null, null, null, null, null, null, false, null);
    public static readonly SessionSnapshot Empty = new(null, string.Empty, NoWindow, SessionAnalysis.Empty(Guid.Empty), null, [], CostSummary.None,
        false, false, false, null, 0, WindowReading.Empty, ImmutableDictionary<Guid, ReplySummary>.Empty);
    public double? Occupied => Reading.Ratio;

}

/// <summary>
/// One chat window's live reading. Host objects are touched on the UI thread or through published snapshots;
/// analysis and database reads run in the background and only immutable results come back.
/// </summary>
internal sealed class SessionEngine
{
    private readonly ChatWindow _window;
    private readonly IModContext? _context;
    private readonly UsageAttachment? _usage;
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
    private Task<string?>? _export;
    private readonly ActivityIndex? _activity;
    private ImmutableArray<Guid> _childIds = [];
    private readonly List<NestedChatContext> _watched = [];
    private Task<AnalysisBatch>? _analysis;
    private Task<SessionProjection>? _matching;
    private SessionProjection _projection = SessionProjection.Empty(Guid.Empty);
    private int _matchingGeneration;
    private string? _matchNotice;
    private int _analysisGeneration;
    private long _analysisRevision;
    private string? _analysisNotice;
    private SessionAnalysis _latest = SessionAnalysis.Empty(Guid.Empty);
    private SessionHistory? _history;
    private Stamp? _stamp;
    private DateTimeOffset _nextRead, _nextAnalysis;
    private int _generation, _dirty = 1;
    private long _version;
    private volatile bool _stopped;
    private bool _forceRead, _couldCompact, _needsMatch;
    private string? _notice;

    public SessionEngine(ChatWindow window, InsightSettings settings, IModContext context, TokenCounter counter, PrefixProvider prefix, ActivityIndex activity)
    {
        _window = window; _manager = window.ViewModel.ChatContextManager; Settings = settings; _prefix = prefix; _activity = activity;
        _dbPath = Path.Combine(RuntimeConstants.WritableFolderPath, "db", "statistics.db");
        _cacheDirectory = RuntimeConstants.CacheFolderPath;
        _store = new SessionStatisticsStore(Path.GetDirectoryName(_dbPath)!);
        _analyzer = new ConversationAnalyzer(counter, NestedUsage);
        DataDirectory = context.DataDirectory;
        _context = context;
        _usage = new UsageAttachment();
        if (context.Services.GetService(typeof(IModAttachmentRegistry)) is IModAttachmentRegistry registry)
            context.Register(registry.Register(context, _usage));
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

    private int _embeddedCount;
    private object? _embeddedOwner;
    private Action<string>? _embeddedNavigate;
    private Action<int>? _embeddedStep;

    // The native window is hidden while Chatlet is open. Keep a single timer and a
    // single analysis pipeline, even when both the meter and a detail page are mounted.
    public void EmbeddedSurface(bool active, object owner, Action<string>? navigate, Action<int>? step)
    {
        if (active)
        {
            if (navigate is not null) (_embeddedOwner, _embeddedNavigate, _embeddedStep) = (owner, navigate, step);
            if (++_embeddedCount == 1 && !_window.IsVisible) { _tick.Start(); SelectCurrent(); Refresh(); }
        }
        else
        {
            if (ReferenceEquals(owner, _embeddedOwner)) (_embeddedOwner, _embeddedNavigate, _embeddedStep) = (null, null, null);
            if (--_embeddedCount == 0 && !_window.IsVisible) _tick.Stop();
        }
    }

    public void InspectStep(int index)
    {
        if (Settings.ShowSidebar && Settings.ShowTimeline) (_embeddedStep ?? InspectStepRequested)?.Invoke(index);
    }

    public bool CanNavigate(string target)
    {
        if (!Settings.ShowSidebar) return false;
        return target.Split(':', 2)[0] switch
        {
            "overview" => true, "timeline" => Settings.ShowTimeline, "browser" => Settings.ShowBrowser,
            "activity" => Settings.ShowActivity && (target != "activity:tools" || Settings.ShowTools),
            "fleet" => Settings.ShowFleet, "diagnostics" => Settings.ShowDiagnostics, _ => false
        };
    }

    public void Navigate(string target)
    {
        if (CanNavigate(target)) (_embeddedNavigate ?? NavigateRequested)?.Invoke(target);
    }

    public void Start()
    {
        if (_manager is INotifyPropertyChanged notify) notify.PropertyChanged += ManagerChanged;
        Settings.PropertyChanged += SettingsChanged;
        _window.PropertyChanged += WindowChanged;
        _window.ViewModel.PropertyChanged += AssistantChanged;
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
    private void AssistantChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(_window.ViewModel.SelectedCustomAssistant)) return;
        // A switch can leave the model, capacity and current usage entirely unchanged.
        // Discard in-flight projections of the previous assistant's prompt and tools.
        OnUi(() =>
        {
            SelectCurrent();
            _generation++;
            _nextAnalysis = default;
            _forceRead |= _read is not null;
            _needsMatch = false;
            _projection = SessionProjection.Empty(_manager.Current.Data.Metadata.Id);
            _latest = _projection.Analysis;
            Interlocked.Exchange(ref _dirty, 1);
            Publish();
        });
    }
    private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => OnUi(() =>
    {
        if (e.PropertyName is nameof(InsightSettings.SavePrefixCounts) or nameof(InsightSettings.EstimateImages)
            or nameof(InsightSettings.ShowSkillRanking) or nameof(InsightSettings.ShowProgramRanking) or nameof(InsightSettings.AllowContentPreview)
            or nameof(InsightSettings.ShowTools)
            or nameof(InsightSettings.ShowRankings) or nameof(InsightSettings.ShowDashboard) or nameof(InsightSettings.ShowContextComposition))
            Interlocked.Exchange(ref _dirty, 1);
        if (e.PropertyName == nameof(InsightSettings.RefreshSeconds)) _nextRead = default;
        if (e.PropertyName == nameof(InsightSettings.CalibrateToolUsage)) _needsMatch = true;
        if (e.PropertyName == nameof(InsightSettings.AllowContentPreview))
        {
            _needsMatch = true;
            if (!Settings.AllowContentPreview && _projection.Preview)
            {
                var clean = _projection.Analysis.CountsOnly();
                _projection = _projection with { Analysis = clean, Replies = ReplySummary.Index(clean), Preview = false };
            }
        }
        Publish();
    });
    private void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_stopped || e.Property != Visual.IsVisibleProperty) return;
        if (_window.IsVisible) { _tick.Start(); SelectCurrent(); Refresh(); } else if (_embeddedCount == 0) _tick.Stop();
    }
    private void MarkDirty(object? sender, EventArgs e) => Interlocked.Exchange(ref _dirty, 1);
    private void UsageChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Bind the measurement on the host's mutation thread before a new selection can arrive.
        if (_root is { } root && ReferenceEquals(sender, root.ContextUsage)) _prefix.Usage.Observe(root);
        MarkDirty(sender, e);
    }

    private void BranchChanged(object? sender, EventArgs e)
    {
        MarkDirty(sender, e);
        OnUi(() =>
        {
            if (sender is not ChatData data || _root?.Data != data || _projection.Analysis.Revision == data.BranchRevision) return;
            _nextAnalysis = default;
            _matchNotice = _analysisNotice = null;
            if (Snapshot.Loading && Snapshot.Analysis.Revision < 0) return;
            Publish();
        });
    }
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
        next.ContextUsage.PropertyChanged += UsageChanged;
        next.PropertyChanged += RootChanged;
        next.Data.BranchChanged += BranchChanged;
        next.Data.DurableChanged += MarkDirty;
        _prefix.Observe(next);
        _generation++;
        _history = null; _stamp = null; _notice = _analysisNotice = _matchNotice = null;
        _needsMatch = false; _childIds = [];
        _projection = SessionProjection.Empty(next.Data.Metadata.Id);
        _latest = _projection.Analysis;
        _forceRead = true; _nextRead = default; _nextAnalysis = default;
        Interlocked.Exchange(ref _dirty, 1);
        Publish(); // clear the previous chat immediately
    }

    private void Unsubscribe()
    {
        StopWatchingAgents();
        if (_root is null) return;
        _root.ContextUsage.PropertyChanged -= UsageChanged;
        _root.PropertyChanged -= RootChanged;
        _root.Data.BranchChanged -= BranchChanged;
        _root.Data.DurableChanged -= MarkDirty;
    }

    private void WatchAgents(RootChatContext root, ImmutableArray<Guid> ids)
    {
        StopWatchingAgents();
        // A reusable child no longer owns a display block that forwards durable changes to the parent.
        foreach (var id in ids)
        {
            if (SubagentBranch.Find(root.Data, id) is not { IsDisposed: false } data) continue;
            NestedChatContext agent;
            try { agent = root.GetNested(data); }
            catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException) { continue; }
            agent.ContextUsage.PropertyChanged += MarkDirty;
            agent.PropertyChanged += MarkDirty;
            data.BranchChanged += MarkDirty;
            data.DurableChanged += MarkDirty;
            data.Metadata.PropertyChanged += MarkDirty;
            _watched.Add(agent);
        }
        if (_watched.Count > 0) Interlocked.Exchange(ref _dirty, 1);
    }

    private void StopWatchingAgents()
    {
        foreach (var agent in _watched)
        {
            agent.ContextUsage.PropertyChanged -= MarkDirty;
            agent.PropertyChanged -= MarkDirty;
            agent.Data.BranchChanged -= MarkDirty;
            agent.Data.DurableChanged -= MarkDirty;
            agent.Data.Metadata.PropertyChanged -= MarkDirty;
        }
        _watched.Clear();
    }

    public bool CanOpenAgent(bool bubble) => !IsPreview && !_stopped && Settings.AllowContentPreview &&
        _root is { HasSubagents: true } root && (bubble ? AskChatlet(root.Data.Metadata.Id, Guid.Empty) : _window.IsVisible);

    public void OpenAgent(AgentInfo agent, long revision, bool bubble)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (IsPreview || _stopped || _stop.IsCancellationRequested || !Settings.AllowContentPreview || agent.BranchNodes is null ||
            _root is not { HasSubagents: true, Data.IsDisposed: false } root || root.Data.Metadata.Id != agent.ParentChatId ||
            root.Data.BranchRevision != revision || Snapshot.Analysis.Revision != revision || _manager.CaptureNavigationSnapshot() is not { WasSwitching: false } navigation ||
            navigation.Context != root || !Snapshot.Analysis.Agents.Any(a => a.ChatId == agent.ChatId)) return;
        // The host verifies membership once more and resolves the last linked turn on this branch.
        // A bubble must let its owner transfer focus and restore the draft before revealing the chat.
        if (bubble) AskChatlet(root.Data.Metadata.Id, agent.ChatId);
        else if (_window.IsVisible) _window.OpenSubagent(agent.ChatId);
    }

    private bool AskChatlet(Guid chat, Guid agent)
    {
        var accepted = false;
        try
        {
            WeakReferenceMessenger.Default.Send(Tuple.Create(_window, chat, agent, new Action(() => accepted = true)),
                "posyra.chatlet/open-subagent/v1");
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
        return accepted;
    }

    private ContextUsageSnapshot? NestedUsage(ChatData data)
    {
        try { return _root is { } root && !ReferenceEquals(root.Data, data) ? _prefix.Usage.Read(root.GetNested(data)) : null; }
        catch (Exception e) when (e is KeyNotFoundException or ObjectDisposedException or InvalidOperationException) { return null; }
    }

    public bool CanCompact => !_stopped && _root is { IsBusy: false } root && root.Data.HasHistory &&
        _window.ViewModel.SelectedCustomAssistant is not null && _window.ViewModel.CompactContextCommand.CanExecute(null);

    private WindowInsight LiveWindow()
    {
        var s = _root is { } root ? _prefix.Usage.Read(root) : ContextUsageSnapshot.NotMeasured;
        var assistant = _window.ViewModel.SelectedCustomAssistant;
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
        if (_stopped || _stop.IsCancellationRequested || (_embeddedCount == 0 && !Settings.ShowSidebar && !Settings.EnhanceRing && !Settings.ShowFooters && ActivityIndex.Scope.From(Settings) == default && !(Settings.ShowDashboard && Settings.ShowContextComposition))) return;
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
                    _notice = LocalNotice(history.Notice);
                    // A busy writer must not erase the last complete reading or its price estimates.
                    if (history.Calls >= 0 || _history is null) { _history = history; _needsMatch = true; }
                    changed = true;
                }
            }
            else if (read.IsFaulted) { _ = read.Exception; _notice = Tr.Of("读取统计库失败，可点击刷新重试。", "Could not read the statistics database. Refresh to retry."); changed = true; }
        }
        if (_analysis is { IsCompleted: true } done)
        {
            _analysis = null;
            if (done.IsCompletedSuccessfully && _analysisGeneration == _generation && done.Result.Analysis is { } analysis && analysis.ChatId == id)
            {
                if (analysis.Revision == _analysisRevision && analysis.Revision == root.Data.BranchRevision)
                {
                    _activity?.Update(done.Result.Activity);
                    var children = analysis.ChildIds;
                    if (!_childIds.AsSpan().SequenceEqual(children.AsSpan()))
                    {
                        _childIds = children;
                        WatchAgents(root, children);
                        _forceRead = true;
                    }
                    if (!root.Data.Metadata.IsTemporary) _activity?.RememberChildren(id, children);
                    _latest = analysis; _needsMatch = true; _analysisNotice = null; changed = true;
                }
                else Interlocked.Exchange(ref _dirty, 1);
            }
            else if (done.IsFaulted)
            {
                _ = done.Exception;
                _analysisNotice = Tr.Of("暂时无法重放当前分支，请刷新重试。", "Could not replay this branch. Refresh to retry.");
                changed = true;
            }
        }

        if (_analysis is null && now >= _nextAnalysis && Interlocked.Exchange(ref _dirty, 0) != 0)
        {
            // Streaming updates arrive many times per second; a short pause between passes keeps them cheap.
            _nextAnalysis = now.AddMilliseconds(root.IsBusy ? 900 : 200);
            var revision = _analysisRevision = root.Data.BranchRevision;
            var settings = _window.ViewModel.Settings;
            var window = LiveWindow();
            var captured = _prefix.Capture(root, _window.ViewModel.SelectedCustomAssistant, settings.Plugin.ToolEnablementRulesets, (int)Math.Min(int.MaxValue, window.Capacity ?? 0));
            var data = root.Data;
            var token = _stop.Token;
            var saveCounts = Settings.SavePrefixCounts;
            var estimateImages = Settings.EstimateImages;
            var mcpNames = Settings.AllowContentPreview && Settings.ShowTools ? _prefix.CaptureMcpNames() : null;
            _analysisGeneration = _generation;
            var scope = ActivityIndex.Scope.From(Settings);
            var temporary = data.Metadata.IsTemporary;
            _analysis = Task.Run(async () =>
            {
                var prefix = await _prefix.ResolveAsync(root, captured, saveCounts, token).ConfigureAwait(false);
                var result = _analyzer.Analyze(data, prefix with { EstimateImages = estimateImages, McpServerNames = mcpNames }, token);
                if (saveCounts && Settings.SavePrefixCounts && revision == result.Revision && revision == data.BranchRevision)
                    _prefix.Remember(data, result.Prefix, prefix.AssistantId);
                return new AnalysisBatch(result, ActivityIndex.Prepare(result, temporary, scope));
            }, token);
        }

        if (_read is null && (_forceRead || now >= _nextRead))
        {
            var generation = _generation; var previous = _forceRead ? null : _stamp; var prices = _rates; var stamp0 = _stamp; var token = _stop.Token;
            _forceRead = false;
            var children = _childIds;
            _nextRead = now.AddSeconds(Settings.RefreshSeconds);
            _read = Task.Run(() =>
            {
                var stamp = Stamp.Read(_dbPath, _cacheDirectory);
                if (stamp == previous) return new StatsBatch(generation, stamp, null, prices);
                var rates = prices is null || stamp0?.PriceTime != stamp.PriceTime ? SessionPricing.Read(_cacheDirectory) : prices;
                return new StatsBatch(generation, stamp, _store.Read(id, token, childIds: children), rates);
            }, token);
        }

        changed |= ReconcilePending();
        var canCompact = CanCompact;
        var live = LiveWindow();
        if (changed || live != Snapshot.Window || canCompact != _couldCompact || root.IsBusy != Snapshot.Busy) { _couldCompact = canCompact; Publish(); }
    }

    private bool CollectAttribution => Settings.ShowDashboard && Settings.ShowContextComposition && _root?.Data.Metadata.IsTemporary == false;

    private bool ReconcilePending()
    {
        var changed = false;
        if (_matching is { IsCompleted: true } finished)
        {
            _matching = null;
            if (finished.IsFaulted) _ = finished.Exception;
            if (_matchingGeneration == _generation && !_needsMatch)
            {
                if (finished.IsCompletedSuccessfully && finished.Result.Preview == Settings.AllowContentPreview &&
                    IsSelected(finished.Result.Analysis))
                {
                    _projection = finished.Result;
                    if (CollectAttribution && _projection.Attribution is { } batch) _activity?.Requests.Remember(batch);
                    _matchNotice = null;
                    changed = true;
                }
                else if (finished.IsFaulted)
                {
                    _matchNotice = Tr.Of("暂时无法核对请求记录，请刷新重试。", "Could not reconcile requests. Refresh to retry.");
                    changed = true;
                }
            }
        }
        // At most one worker. A burst of ledger and streaming updates collapses into the latest pair.
        if (_needsMatch && _matching is null && IsSelected(_latest))
        {
            _needsMatch = false;
            _matchingGeneration = _generation;
            var analysis = _latest;
            var history = _history;
            var rates = _rates;
            var preview = Settings.AllowContentPreview;
            var token = _stop.Token;
            var collect = CollectAttribution;
            var calibrate = Settings.CalibrateToolUsage;
            _matching = Task.Run(() => SessionProjection.Build(analysis, history, rates, preview, token, collect, calibrate), token);
        }
        return changed;
    }

    private void Publish()
    {
        var root = _root;
        var window = root is null ? SessionSnapshot.NoWindow : LiveWindow();
        var view = _projection;
        var pending = !IsSelected(view.Analysis);
        // Appending a turn may retain the previous view while loading. Switching to a sibling
        // must clear its predecessor's titles, reply summaries and detail loaders immediately.
        if (pending && root is not null && view.Analysis.Revision >= 0)
        {
            var path = root.Data.SelectedNodes;
            var end = view.Analysis.Coverage.Nodes;
            if (end >= path.Count || path[end].Id != view.Analysis.TailId) view = SessionProjection.Empty(root.Data.Metadata.Id);
        }
        var analysis = view.Analysis;
        var history = view.History;
        var reading = WindowReading.Resolve(analysis, window, Settings.UseHistoryMeasurement);
        var insights = Settings.ShowHints && (analysis.Steps.Length > 0 || analysis.Current.Total > 0)
            ? InsightRules.Evaluate(analysis, window, Settings.WarningPercent, reading) : [];
        var title = Settings.AllowContentPreview ? root?.Data.Metadata.ActualTopic ?? string.Empty : string.Empty;
        Snapshot = new(root?.Data.Metadata.Id, title, window, analysis, history, insights, view.Cost,
            pending || _read is not null && history is null,
            root?.IsBusy == true, CanCompact, _analysisNotice ?? _matchNotice ?? _notice, ++_version, reading, view.Replies);
        Changed?.Invoke();
    }

    private bool IsSelected(SessionAnalysis analysis) => _root is { Data.IsDisposed: false } root &&
        analysis.ChatId == root.Data.Metadata.Id && analysis.Revision == root.Data.BranchRevision;

    public bool CanShare(SessionSnapshot snapshot) => !_stopped && !_stop.IsCancellationRequested && !snapshot.Loading &&
        ReferenceEquals(snapshot, Snapshot) && IsSelected(snapshot.Analysis) &&
        _manager.CaptureNavigationSnapshot() is { WasSwitching: false } navigation && navigation.Context == _root;

    public Task<string?> ExportAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        var snapshot = Snapshot;
        if (!Settings.AllowReportExport || _export is { IsCompleted: false } || !CanShare(snapshot)) return Task.FromResult<string?>(null);
        var token = _stop.Token;
        var root = _root!;
        return _export = Task.Run(() => SessionReport.WriteAsync(DataDirectory, snapshot, Settings, token,
            () => ReferenceEquals(root, Volatile.Read(ref _root)) && !root.Data.IsDisposed &&
                  snapshot.Analysis.Revision == root.Data.BranchRevision), token);
    }

    public void Refresh() => OnUi(() =>
    {
        if (IsPreview) return;
        _forceRead = true; _nextAnalysis = default;
        Interlocked.Exchange(ref _dirty, 1);
        Tick(null, EventArgs.Empty);
    });

    public string AttachUsage()
    {
        var snapshot = Snapshot;
        if (_stopped || _context is null || _usage is null || _context.Stopping.IsCancellationRequested || !Settings.AllowReportExport ||
            _root is not { } root || root.Data.Metadata.IsArchived || !CanShare(snapshot) ||
            !_window.ViewModel.CanEdit || snapshot.Reading.Used <= 0)
            return Tr.Of("请等待当前会话的用量就绪。", "Wait for the current chat’s usage to load.");
        var draft = root.Input.ActiveDraft;
        if (draft.Attachments.Count >= _window.ViewModel.PersistentState.MaxChatAttachmentCount)
            return Tr.Of("草稿附件已满。", "Attachment limit reached.");
        var attachment = _usage.Snapshot(_context, snapshot);
        return CanShare(snapshot) && ReferenceEquals(draft, root.Input.ActiveDraft) && _window.ViewModel.TryAddAttachment(attachment)
            ? Tr.Of("已附加到草稿，仅包含用量数字。", "Added to draft. Counts only.")
            : Tr.Of("请先移除草稿中已有的用量快照。", "Remove the previous snapshot first.");
    }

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
        !IsPreview && _window.ViewModel.SelectedCustomAssistant is { } a
            ? new(a.Id, a.Name ?? a.Configuration.ModelId ?? Tr.Of("当前助手", "Current assistant"), a.ContextCompressionThreshold, a.VisualContextLengthLimit, a.MaxContextRounds) : null;

    public string ApplyPolicy(AssistantPolicy original, int threshold, VisualContextLengthLimit budget)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_stopped || _root?.IsBusy != false || _manager.CaptureNavigationSnapshot() is not { WasSwitching: false } navigation ||
            navigation.Context != _root) return Tr.Of("请在当前轮结束后再应用。", "Apply after the current turn finishes.");
        var assistant = _window.ViewModel.SelectedCustomAssistant;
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
        _window.ViewModel.PropertyChanged -= AssistantChanged;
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
        try { await Task.WhenAll(_read ?? Task.CompletedTask, _analysis ?? Task.CompletedTask,
            _matching ?? Task.CompletedTask, _export ?? Task.CompletedTask).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { }
        finally { _stop.Dispose(); }
    }

    private sealed record AnalysisBatch(SessionAnalysis Analysis, ActivityIndex.Sample? Activity);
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
