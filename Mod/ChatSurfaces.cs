using System.ComponentModel;
using System.Reactive.Disposables;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Everywhere.I18N;
using Everywhere.Mods.Api;
using Everywhere.Views;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Views;
using ShadUI;

namespace Posyra.ContextInsight;

/// <summary>Reversible chat contributions. Each realized view owns only its own subscriptions.</summary>
internal sealed class ChatSurfaces : IDisposable
{
    private readonly IChatApi _chat;
    private readonly SessionEngine _engine;
    private readonly ChatMessageItemsControl? _messages;
    private InsightWorkspace? _workspace;
    private IDisposable? _command, _ring, _summary, _statistics, _meter;
    private Visual? _footerTabStop;
    private bool _disposed;

    public ChatSurfaces(IChatApi chat, SessionEngine engine)
    {
        _chat = chat;
        _engine = engine;
        _messages = engine.Window.FindControl<ChatMessageItemsControl>("ChatMessages");
        if (_messages is not null) _messages.PropertyChanged += OnMessagePropertyChanged;
        engine.Settings.PropertyChanged += OnSettings;
        try { Configure(); }
        catch { Dispose(); throw; }
    }

    public bool OpenWorkspace()
    {
        if (_disposed || _workspace is null) return false;
        _workspace.Reveal();
        return true;
    }

    private void OnSettings(object? sender, PropertyChangedEventArgs e) => _engine.OnUi(() =>
    {
        if (_disposed) return;
        if (e.PropertyName == nameof(InsightSettings.ExpandFooters)) Release(ref _statistics);
        if (e.PropertyName == nameof(InsightSettings.AutoOpenSidebar)) _workspace?.UpdateAutoOpen();
        Configure();
        if (e.PropertyName is nameof(InsightSettings.ShowTimeline) or nameof(InsightSettings.ShowBrowser) or
            nameof(InsightSettings.ShowActivity) or nameof(InsightSettings.ShowFleet) or nameof(InsightSettings.ShowDiagnostics) or nameof(InsightSettings.ShowRequestList) or
            nameof(InsightSettings.ShowTools) or nameof(InsightSettings.ShowPerformance) or nameof(InsightSettings.ShowCache) or
            nameof(InsightSettings.ShowReasoning) or nameof(InsightSettings.ShowCostEstimates) or nameof(InsightSettings.AllowContentPreview) or
            nameof(InsightSettings.ShowPolicyEditor) or nameof(InsightSettings.AllowReportExport) or nameof(InsightSettings.ShowCompactAction) or
            nameof(InsightSettings.TimelineByTurn) or nameof(InsightSettings.TimelineDelta) or nameof(InsightSettings.TimelineCurveMetric) or
            nameof(InsightSettings.TimelineOverviewSteps) or nameof(InsightSettings.DefaultBrowserMode) or nameof(InsightSettings.BrowserCompareTurn) or
            nameof(InsightSettings.DefaultTab) or nameof(InsightSettings.BrowserPreviewChars) or nameof(InsightSettings.ShowEmptyCategories) or
            nameof(InsightSettings.RecentSteps) or nameof(InsightSettings.EnableAnimations) or nameof(InsightSettings.UseAccessiblePalette) or
            nameof(InsightSettings.CompactNumbers))
            _workspace?.Rebuild(e.PropertyName == nameof(InsightSettings.DefaultTab));
    });

    public void Rebuild()
    {
        if (_disposed) return;
        _workspace?.Rebuild();
        Release(ref _command);
        Release(ref _statistics);
        Release(ref _summary);
        Release(ref _ring);
        Release(ref _meter);
        Configure();
    }

    private void Configure()
    {
        var settings = _engine.Settings;
        var ui = _chat.UI;
        if (settings.ShowSidebar)
        {
            _workspace ??= new InsightWorkspace(_chat, _engine);
            _workspace.Sync();
        }
        else { _workspace?.Dispose(); _workspace = null; }

        if (settings.ShowSidebar && settings.EnableContextCommand)
            _command ??= ui.DecorateSlot(ChatSlotIds.BuiltInComposerSubmit,
                new ChatSlotDecorator("posyra.context-insight.command", d =>
                    d.Control is Button button && _engine.Window.FindControl<ChatInputArea>("ChatInputArea") is { } input
                        ? new ContextCommand(_engine.Window, input, button, _engine) : Disposable.Empty));
        else Release(ref _command);

        if (settings.EnhanceRing)
        {
            _ring ??= ui.DecorateSlot(ChatSlotIds.BuiltInComposerContextUsage,
                new ChatSlotDecorator("posyra.context-insight.ring", d =>
                    d.Control is Button { Content: ProgressRing native } button &&
                    ui.TryGetZoneHost(ChatSlotIds.ComposerTrailing) is { } trailing &&
                    _engine.Window.FindControl<ChatInputArea>("ChatInputArea") is { } input
                        ? new RingDecoration(_engine, input, trailing, button, native) : Disposable.Empty));
            _summary ??= Replace(ChatSlotIds.BuiltInContextUsageSummary, "summary", _ =>
                RingDecoration.Summary(_engine, ui.TryGetSlotControl(ChatSlotIds.BuiltInContextUsageSummary)?.Parent as Panel));
        }
        else { Release(ref _summary); Release(ref _ring); }

        if (settings.ShowFooters)
            _statistics ??= Replace(ChatSlotIds.BuiltInTranscriptStatistics, "turn", surface =>
                surface.DataItem is TurnFooterPresentationRow row ? new FooterMount(row, _engine).Lease : new(new Border()));
        else Release(ref _statistics);

        if (settings.ShowInChatlet && settings.ShowSidebar)
            _meter ??= ui.Contribute("posyra.context-insight.meter", new ChatViewContribution
            {
                Id = "posyra.context-insight.meter.reading",
                TitleKey = new DynamicLocaleKey(I18N.LocaleKey.ContextInsight_ChatTitle),
                SupportedSurfaces = new HashSet<ChatSurfaceKind> { ChatSurfaceKind.Capsule, ChatSurfaceKind.Custom },
                ViewFactory = surface =>
                {
                    if (surface.Window != _engine.Window) return new(new Border());
                    var meter = new BubbleSurface(_engine, "meter", static _ => { });
                    return new(meter.Root, meter);
                }
            });
        else Release(ref _meter);
    }

    private IDisposable Replace(string target, string name, Func<ChatSurfaceContext, ChatSurfaceViewLease> factory)
    {
        var id = "posyra.context-insight." + name;
        // Yield to other mods' explicit overrides. The host restores the next layer and owns recycling.
        return _chat.UI.OverrideSlot(target, new ChatSlotOverride(id, new ChatViewContribution
        {
            Id = id, TitleKey = new DynamicLocaleKey(I18N.LocaleKey.ContextInsight_ChatTitle), ViewFactory = factory
        }, Priority: -100));
    }

    // Release only a keyboard bookmark pointing inside a retired footer, including a rebuilt chart.
    private void OnMessagePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != KeyboardNavigation.TabOnceActiveElementProperty) return;
        if (_footerTabStop is { } previous) previous.DetachedFromVisualTree -= FooterTabStopDetached;
        _footerTabStop = null;
        if (e.NewValue is not Visual target || !target.GetVisualAncestors().OfType<Border>().Any(b => b.Name == "ContextInsightTurn")) return;
        _footerTabStop = target;
        target.DetachedFromVisualTree += FooterTabStopDetached;
    }

    private void FooterTabStopDetached(object? sender, VisualTreeAttachmentEventArgs e) => ReleaseFooterTabStop();

    private void ReleaseFooterTabStop()
    {
        if (_footerTabStop is not { } target) return;
        target.DetachedFromVisualTree -= FooterTabStopDetached;
        _footerTabStop = null;
        if (_messages is { } list && ReferenceEquals(KeyboardNavigation.GetTabOnceActiveElement(list), target))
            list.ClearValue(KeyboardNavigation.TabOnceActiveElementProperty);
    }

    private static void Release(ref IDisposable? lease)
    {
        lease?.Dispose();
        lease = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine.Settings.PropertyChanged -= OnSettings;
        if (_messages is not null) _messages.PropertyChanged -= OnMessagePropertyChanged;
        ReleaseFooterTabStop();
        Release(ref _meter);
        Release(ref _statistics);
        Release(ref _summary);
        Release(ref _ring);
        Release(ref _command);
        _workspace?.Dispose();
        _workspace = null;
    }

    private sealed class FooterMount : IDisposable
    {
        private readonly TurnFooterPresentationRow _row;
        private readonly SessionEngine _engine;
        private readonly Border _root = new();
        private FooterView? _view;
        public ChatSurfaceViewLease Lease => new(_root, this);

        public FooterMount(TurnFooterPresentationRow row, SessionEngine engine)
        {
            _row = row;
            _engine = engine;
            _row.PropertyChanged += RowChanged;
            Bind();
        }

        private void RowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TurnFooterPresentationRow.AssistantNode)) Bind();
        }

        private void Bind()
        {
            _view?.Dispose();
            _view = new FooterView(_engine, _row.AssistantNode.Id);
            _view.Root.Name = "ContextInsightTurn";
            _root.Child = _view.Root;
        }

        public void Dispose()
        {
            _row.PropertyChanged -= RowChanged;
            _root.Child = null;
            _view?.Dispose();
        }
    }
}
