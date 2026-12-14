using System.ComponentModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Everywhere.Views;
using Everywhere.Extensions;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Posyra.ContextInsight.Views;
using ShadUI;

namespace Posyra.ContextInsight;

// The element names belong to ChatWindow.axaml of the host range declared in the manifest.
// Every edit is local to one chat window and has a matching reversal in Dispose.
internal sealed class ChatSurfaces : IDisposable
{
    private readonly ChatWindow _window;
    private readonly SessionEngine _engine;
    private readonly Action<string> _log;
    private readonly HashSet<string> _reported = [];
    private readonly Dictionary<ChatPresentationRowPresenter, FooterMount> _footers = [];
    private DrawerPanel? _drawer;
    private RingPanel? _ring;
    private ContextCommand? _localCommand;
    private ChatMessageItemsControl? _messages;
    private Visual? _footerTabStop;
    private bool _disposed;

    public ChatSurfaces(ChatWindow window, SessionEngine engine, Action<string> log)
    {
        _window = window; _engine = engine; _log = log;
        window.Opened += OnOpened;
        window.Loaded += OnLoaded;
        engine.Settings.PropertyChanged += OnSettings;
        Configure();
    }

    private void OnOpened(object? sender, EventArgs e) => Configure();
    private void OnLoaded(object? sender, RoutedEventArgs e) => Configure();
    private void OnSettings(object? sender, PropertyChangedEventArgs e) => _engine.OnUi(() =>
    {
        if (_disposed) return;
        if (e.PropertyName is nameof(InsightSettings.ExpandFooters)) UntrackRows();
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
            _drawer?.RecreateSidebar(e.PropertyName == nameof(InsightSettings.DefaultTab));
    });

    public void Rebuild()
    {
        if (_disposed) return;
        _localCommand?.Dispose(); _localCommand = null;
        _drawer?.Dispose(); _drawer = null;
        _ring?.Dispose(); _ring = null;
        UntrackRows();
        Configure();
    }

    internal void Configure()
    {
        if (_disposed) return;
        var settings = _engine.Settings;
        if (settings.ShowSidebar)
        {
            var root = _window.FindControl<SmoothBorder>("HistoryRootBorder");
            if (_drawer is not null && !_drawer.IsMounted(root)) { _drawer.Dispose(); _drawer = null; }
            if (_drawer is null && root is { Child: DockPanel history } border && _window.FindControl<ToggleButton>("HistoryButton") is { } historyButton)
            {
                // ResponsiveDrawer.DrawerContent can be outside the visual tree while closed.
                var drawer = (_window.Content as Panel)?.Children.OfType<ResponsiveDrawer>().FirstOrDefault();
                if (drawer is not null) _drawer = new DrawerPanel(_window, drawer, border, history, historyButton, _engine);
            }
            else _drawer?.Configure();
        }
        else { _drawer?.Dispose(); _drawer = null; }

        if (_drawer is not null && settings.EnableContextCommand && _window.FindControl<ChatInputArea>("ChatInputArea") is { } composer &&
            _window.FindControl<Button>("PART_PrimaryComposerButton") is { } send)
        {
            if (_localCommand?.IsMounted(composer, send) != true)
            {
                _localCommand?.Dispose();
                _localCommand = new(_window, composer, send, _engine);
            }
        }
        else { _localCommand?.Dispose(); _localCommand = null; }

        if (settings.EnhanceRing)
        {
            var input = _window.FindControl<ChatInputArea>("ChatInputArea");
            if (_ring is not null && !_ring.IsMounted(input?.TrailingContent as Panel)) { _ring.Dispose(); _ring = null; }
            if (_ring is null && input?.TrailingContent is Panel trailing &&
                trailing.Children.OfType<Button>().FirstOrDefault(b => b.Content is ProgressRing &&
                    b.Classes.Contains("Rounded") && b.Flyout is Flyout { Content: StackPanel flyout } &&
                    flyout.Children.OfType<Button>().Any(c => ReferenceEquals(c.Command, _window.ViewModel.CompactContextCommand) ||
                        c.Command is null && c.Classes.Contains("Secondary") && c.Classes.Contains("Compact"))) is { } button &&
                button.Flyout is Flyout { Content: StackPanel panel })
                _ring = new RingPanel(_window, input, trailing, button, panel, _engine);
        }
        else { _ring?.Dispose(); _ring = null; }

        var currentMessages = _window.FindControl<ChatMessageItemsControl>("ChatMessages");
        if (_messages is not null && !ReferenceEquals(currentMessages, _messages)) UntrackRows();
        if (settings.ShowFooters && _messages is null && currentMessages is { } messages)
        {
            _messages = messages;
            messages.ContainerPrepared += Prepared;
            messages.ContainerClearing += Clearing;
            messages.PropertyChanged += OnMessagePropertyChanged;
            foreach (var presenter in messages.GetRealizedContainers().OfType<ChatPresentationRowPresenter>()) Track(presenter);
        }
        else if (!settings.ShowFooters) UntrackRows();

        if (!_window.IsLoaded) return;
        if (settings.ShowSidebar && _drawer is null) ReportOnce("The chat drawer layout of this host did not match.");
        if (settings.EnhanceRing && _ring is null) ReportOnce("The context ring layout of this host did not match.");
        if (settings.ShowFooters && _messages is null) ReportOnce("The reply list layout of this host did not match.");
    }

    private void ReportOnce(string text) { if (_reported.Add(text)) _log(text); }
    private void Prepared(object? sender, ContainerPreparedEventArgs e) { if (e.Container is ChatPresentationRowPresenter p) Track(p); }
    private void Clearing(object? sender, ContainerClearingEventArgs e)
    {
        if (e.Container is ChatPresentationRowPresenter p && _footers.Remove(p, out var mount)) mount.Dispose();
    }
    private void Track(ChatPresentationRowPresenter p)
    {
        if (!_footers.ContainsKey(p) && p.Content is TurnFooterPresentationRow row) _footers.Add(p, new FooterMount(p, row, _engine));
    }

    // The host list remembers its last focused descendant across virtualized rows. A recycled
    // footer or a rebuilt chart must not leave the list pointing into a retired mod assembly.
    private void OnMessagePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != KeyboardNavigation.TabOnceActiveElementProperty) return;
        if (_footerTabStop is { } previous) previous.DetachedFromVisualTree -= FooterTabStopDetached;
        _footerTabStop = null;
        if (e.NewValue is not Visual target || target.FindAncestorOfType<ChatPresentationRowPresenter>() is not { } row ||
            !_footers.TryGetValue(row, out var mount) || !mount.Contains(target)) return;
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

    private void UntrackRows()
    {
        if (_messages is { } list)
        {
            list.ContainerPrepared -= Prepared;
            list.ContainerClearing -= Clearing;
            list.PropertyChanged -= OnMessagePropertyChanged;
            ReleaseFooterTabStop();
            _messages = null;
        }
        foreach (var mount in _footers.Values) mount.Dispose();
        _footers.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine.Settings.PropertyChanged -= OnSettings;
        _window.Opened -= OnOpened;
        _window.Loaded -= OnLoaded;
        UntrackRows();
        _localCommand?.Dispose();
        _ring?.Dispose();
        _drawer?.Dispose();
    }

    private sealed class DrawerPanel : IDisposable
    {
        private readonly ChatWindow _window;
        private readonly ResponsiveDrawer _drawer;
        private readonly SmoothBorder _border;
        private readonly DockPanel _history;
        private readonly Grid _wrapper = new() { Name = "ContextInsightDrawer", RowDefinitions = new("Auto,*") };
        private readonly Border _historySlot = new();
        private SidebarView _sidebar;
        private readonly SessionEngine _engine;
        private readonly Segmented _mode;
        private readonly ToggleButton _open = new()
        {
            Name = "ContextInsightOpen", Content = Brand.Mark(20), FlowDirection = FlowDirection.LeftToRight,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        private readonly ToggleButton _historyButton;
        private readonly Panel? _tools;
        private IDisposable? _widthLease, _modeLease, _responsiveLease, _maxWidthLease, _splitterLease;
        private readonly double _nativeMaxWidth;
        private int _fixedWidth;
        private double _appliedMaxWidth;
        private readonly List<IDisposable> _toolbarStyles = [];
        private IDisposable? _historyMask;
        private bool _showInsights, _changing, _restoreHistory, _firstOpen = true;

        public bool IsMounted(SmoothBorder? root) => ReferenceEquals(root, _border) && ReferenceEquals(_border.Child, _wrapper);

        public DrawerPanel(ChatWindow window, ResponsiveDrawer drawer, SmoothBorder border, DockPanel history, ToggleButton historyButton, SessionEngine engine)
        {
            _window = window; _drawer = drawer; _border = border; _history = history; _historyButton = historyButton; _engine = engine;
            _nativeMaxWidth = _appliedMaxWidth = drawer.DrawerMaxWidth;
            _sidebar = new SidebarView(engine);
            _historySlot.Name = "ContextInsightHistory";
            _engine.InspectStepRequested += Reveal;
            _engine.NavigateRequested += RevealTarget;
            UpdateBackdrop(null, EventArgs.Empty);
            _window.ActualThemeVariantChanged += UpdateBackdrop;
            _mode = new Segmented([Tr.Of("上下文洞察", "Insights"), Tr.Of("会话历史", "History")], 0, null, true) { Name = "ContextInsightTab", Margin = new Thickness(12, 10, 12, 4) };
            _mode.Changed += ModeChanged;
            _wrapper.Children.Add(_mode);
            _border.Child = null;
            _historySlot.Child = history;
            Grid.SetRow(_historySlot, 1); Grid.SetRow(_sidebar.Root, 1);
            _wrapper.Children.Add(_historySlot); _wrapper.Children.Add(_sidebar.Root);
            _border.Child = _wrapper;

            _tools = (historyButton.Parent as Control)?.Parent as StackPanel;
            if (_tools is not null)
            {
                _open.Classes.Add("TitleBar");
                AutomationProperties.SetName(_open, Tr.Of("上下文洞察", "Context Insight"));
                ToolTip.SetTip(_open, Tr.Of("上下文洞察", "Context Insight"));
                WindowDecorationProperties.SetElementRole(_open, WindowDecorationsElementRole.User);
                _open.Click += ToggleInsights;
                _tools.Children.Insert(Math.Max(0, _tools.Children.IndexOf((Control)historyButton.Parent!)), _open);
            }
            _historyButton.Click += HistoryClicked;
            _drawer.PropertyChanged += DrawerChanged;
            _window.AddHandler(InputElement.KeyDownEvent, HostShortcut, RoutingStrategies.Bubble, true);
            Configure();
            SelectPane(false, _drawer.IsOpened);
            _window.Opened += FirstOpen;
            _window.SizeChanged += Resized;
            if (_window.IsVisible) FirstOpen(null, EventArgs.Empty);
        }

        private void FirstOpen(object? sender, EventArgs e)
        {
            if (!_firstOpen) return;
            _firstOpen = false;
            if (_engine.Settings.AutoOpenSidebar && _window.ClientSize.Width >= 860) SelectPane(true, true);
            else SelectPane(false, _drawer.IsOpened);
        }

        private void ModeChanged(int index) => SelectPane(index == 0, true);
        private void ToggleInsights(object? sender, RoutedEventArgs e) => SelectPane(true, !(_showInsights && _drawer.IsOpened));
        private void RevealTarget(string target) => SelectPane(true, true);
        private void Reveal(int step) => SelectPane(true, true);

        private void HistoryClicked(object? sender, RoutedEventArgs e)
        {
            // The native ToggleButton already handles opening/closing history when it owns the pane.
            if (_showInsights) SelectPane(false, true);
        }

        private void HostShortcut(object? sender, KeyEventArgs e)
        {
            // The host processes its shortcuts first. Keep its history/search commands and focus logic.
            if (!e.Handled && _engine.Settings.EnableInsightShortcut && e.Key == Key.I &&
                e.KeyModifiers.IsApplicationShortcutModifierOnly(KeyModifiers.Shift))
            {
                SelectPane(true, !(_showInsights && _drawer.IsOpened));
                e.Handled = true;
                return;
            }
            if (!_showInsights) return;
            if (e.Key == Key.H && e.KeyModifiers.IsApplicationShortcutModifierOnly() ||
                e.Key == Key.F && e.KeyModifiers.IsApplicationShortcutModifierOnly(KeyModifiers.Shift)) SelectPane(false, true);
        }

        private void DrawerChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
        {
            if (_changing || change.Property != Drawer.IsOpenedProperty) return;
            // A native opening always requests history. Closing by backdrop or gesture clears both checks.
            SelectPane(!_drawer.IsOpened && _showInsights, _drawer.IsOpened);
        }

        private void SelectPane(bool insights, bool opened)
        {
            if (_changing) return;
            _changing = true;
            try
            {
                if (insights && opened && (!_showInsights || !_drawer.IsOpened)) _restoreHistory = _drawer.IsOpened;
                _showInsights = insights;
                _sidebar.Root.IsVisible = insights;
                _historySlot.IsVisible = !insights;
                _mode.Select(insights ? 0 : 1, false);
                // The host binds the history check and the drawer to one preference. Mask only
                // the former while insights are visible, keeping both original bindings intact.
                if (insights && opened)
                    _historyMask ??= _historyButton.SetValue(ToggleButton.IsCheckedProperty, false, BindingPriority.Animation);
                else { _historyMask?.Dispose(); _historyMask = null; }
                // Applying the check mask can propagate through an existing TwoWay binding.
                // Write the requested open state after changing the mask, even on direct swaps.
                if (_drawer.IsOpened != opened) _drawer.SetCurrentValue(Drawer.IsOpenedProperty, opened);
                _open.IsChecked = insights && opened;
            }
            finally { _changing = false; }
        }

        private void UpdateBackdrop(object? sender, EventArgs e)
        {
            // The drawer can float over messages in narrow windows. An opaque surface keeps text from showing through.
            var theme = _window.ActualThemeVariant;
            var fallback = theme == ThemeVariant.Dark ? Color.FromRgb(31, 32, 35) : Color.FromRgb(249, 248, 246);
            object? value = null;
            Application.Current?.TryGetResource("WindowBackgroundColor", theme, out value);
            var color = value switch { Color c => c, ISolidColorBrush b => b.Color, _ => fallback };
            foreach (var style in _toolbarStyles) style.Dispose();
            _toolbarStyles.Clear();
            // The host owns the responsive corner radius and stroke. Paint the opaque
            // backing on that same smooth path so a square child cannot cover its arc.
            var backdrop = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            _toolbarStyles.Add(_border.SetValue(SmoothBorder.BackgroundProperty, backdrop, BindingPriority.Animation)!);
            var accent = Res.Color(_window, K.Accent, Palette.Blue);
            var selection = Palette.Solid(Palette.Fade(accent, theme == ThemeVariant.Dark ? 0.32 : 0.18));
            var foreground = Palette.Solid(theme == ThemeVariant.Dark ? Palette.Lerp(accent, Colors.White, 0.35) : accent);
            foreach (var button in new[] { _open, _historyButton })
            {
                _toolbarStyles.Add(button.SetValue(ButtonAssist.CheckedBackgroundProperty, selection, BindingPriority.Animation)!);
                _toolbarStyles.Add(button.SetValue(ButtonAssist.CheckedForegroundProperty, foreground, BindingPriority.Animation)!);
                _toolbarStyles.Add(button.SetValue(TemplatedControl.CornerRadiusProperty, new CornerRadius(10), BindingPriority.Animation)!);
            }
        }

        private void Resized(object? sender, SizeChangedEventArgs e) => UpdateWidth();
        public void Configure() => SetFixedWidth(_engine.Settings.LockSidebarWidth ? _engine.Settings.SidebarWidth : 0);

        private void SetFixedWidth(int fixedWidth)
        {
            if (_fixedWidth == fixedWidth) { UpdateWidth(); return; }
            // Only an explicit lock overrides the native two-way width. Keep the user's
            // splitter position intact, including when a 560px lock exceeds the host maximum.
            var state = _window.ViewModel.PersistentState;
            var saved = state.ChatWindowHistoryDrawerWidth;
            try
            {
                _widthLease?.Dispose(); _widthLease = null;
                _splitterLease?.Dispose(); _splitterLease = null;
                _fixedWidth = fixedWidth;
                if (fixedWidth > 0)
                {
                    // Raise the maximum before setting the width. ShadUI immediately
                    // writes a clamped column size back through SetCurrentValue.
                    UpdateWidth();
                    _splitterLease = _drawer.SetValue(Drawer.SplitterSizeProperty, 0d, BindingPriority.Animation);
                    _widthLease = _drawer.SetValue(Drawer.DrawerWidthProperty, (double)fixedWidth, BindingPriority.Animation);
                }
                else
                {
                    _drawer.SetCurrentValue(Drawer.DrawerWidthProperty, saved);
                    UpdateWidth();
                }
            }
            finally
            {
                if (state.ChatWindowHistoryDrawerWidth != saved) state.ChatWindowHistoryDrawerWidth = saved;
            }
        }

        public void RecreateSidebar(bool useDefaultTab)
        {
            var current = _sidebar.SelectedTab;
            _wrapper.Children.Remove(_sidebar.Root);
            _sidebar.Dispose();
            _sidebar = new SidebarView(_engine, useDefaultTab ? null : current);
            _sidebar.Root.IsVisible = _showInsights;
            _wrapper.Children.Add(_sidebar.Root.At(0, 1));
        }

        private void UpdateWidth()
        {
            // Both tabs live in one drawer. Neither a tab change nor a keyboard shortcut
            // should rewrite its width, swap layout modes or collapse the splitter column.
            var available = _window.ClientSize.Width;
            // Do not change the layout mode in the middle of a native splitter drag.
            var overlay = available > 0 && available < Math.Max(860, _fixedWidth + 500);
            if (overlay)
            {
                _responsiveLease ??= _drawer.SetValue(ResponsiveDrawer.ResponsiveWidthProperty, 0d, BindingPriority.Animation);
                _modeLease ??= _drawer.SetValue(Drawer.DisplayModeProperty, DrawerDisplayMode.Overlay, BindingPriority.Animation);
            }
            // Clamp the overlay's rendered size, never the remembered width. Release the
            // temporary cap before rebuilding the host's inline splitter on expansion.
            var maximum = Math.Max(_nativeMaxWidth, _fixedWidth);
            if (overlay) maximum = Math.Min(maximum, Math.Max(_drawer.DrawerMinWidth, available - 32));
            if (maximum != _appliedMaxWidth)
            {
                _maxWidthLease?.Dispose();
                _maxWidthLease = maximum == _nativeMaxWidth ? null : _drawer.SetValue(Drawer.DrawerMaxWidthProperty, maximum, BindingPriority.Animation);
                _appliedMaxWidth = maximum;
            }
            if (!overlay)
            {
                _modeLease?.Dispose(); _modeLease = null;
                _responsiveLease?.Dispose(); _responsiveLease = null;
            }
        }

        public void Dispose()
        {
            _window.Opened -= FirstOpen;
            _window.SizeChanged -= Resized;
            _window.ActualThemeVariantChanged -= UpdateBackdrop;
            _engine.InspectStepRequested -= Reveal;
            _engine.NavigateRequested -= RevealTarget;
            _mode.Changed -= ModeChanged;
            _drawer.PropertyChanged -= DrawerChanged;
            _historyButton.Click -= HistoryClicked;
            _window.RemoveHandler(InputElement.KeyDownEvent, HostShortcut);
            _open.Click -= ToggleInsights;
            if (_showInsights && _drawer.IsOpened) _drawer.SetCurrentValue(Drawer.IsOpenedProperty, _restoreHistory);
            _historyMask?.Dispose();
            foreach (var style in _toolbarStyles) style.Dispose();
            _tools?.Children.Remove(_open);
            if (_fixedWidth > 0) SetFixedWidth(0);
            _maxWidthLease?.Dispose();
            _modeLease?.Dispose(); _responsiveLease?.Dispose();
            if (ReferenceEquals(_border.Child, _wrapper)) { _border.Child = null; _historySlot.Child = null; _border.Child = _history; }
            _wrapper.Children.Clear();
            _sidebar.Dispose();
        }
    }

    private sealed class RingPanel : IDisposable
    {
        private readonly ChatWindow _window;
        private readonly SessionEngine _engine;
        private readonly Button _button;
        private readonly ChatInputArea _input;
        private readonly Panel _trailing;
        private readonly StackPanel _popup;
        private readonly ProgressRing _native;
        private readonly Grid _glyph = new() { Width = 27, Height = 27, IsHitTestVisible = false };
        private readonly DonutChart _inner = new(17) { Thickness = 0.2, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _pill = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _percent = Kit.Num(null, 11, FontWeight.Medium).Named("RingPercent");
        private readonly RingView _view;
        private readonly List<IDisposable> _leases = [];
        private IDisposable? _width;
        private double _appliedWidth;
        private (Mix, bool)? _lastMix;

        public bool IsMounted(Panel? trailing) => trailing?.Children.Contains(_button) == true &&
            ReferenceEquals(_button.Content, _pill) && ReferenceEquals((_button.Flyout as Flyout)?.Content, _popup) && _popup.Children.Contains(_view.Root);

        public RingPanel(ChatWindow window, ChatInputArea input, Panel trailing, Button button, StackPanel popup, SessionEngine engine)
        {
            _input = input; _trailing = trailing;
            _window = window; _button = button; _popup = popup; _engine = engine; _native = (ProgressRing)button.Content!;
            _view = new RingView(engine);
            _view.Root.Name = "ContextInsightRing";
            // Only the host's leading description block is replaced. Preserve any contributed actions.
            foreach (var old in popup.Children.TakeWhile(c => c is TextBlock).OfType<TextBlock>().Take(8))
                _leases.Add(old.SetValue(Visual.IsVisibleProperty, false, BindingPriority.Animation)!);
            _trailing.Children.CollectionChanged += TrailingChanged;
            _input.SizeChanged += Resized;
            Resize(window.ClientSize);
            window.SizeChanged += Resized;
            _leases.Add(button.SetValue(Layoutable.WidthProperty, double.NaN, BindingPriority.Animation)!);
            _leases.Add(button.SetValue(TemplatedControl.PaddingProperty, new Thickness(6, 0), BindingPriority.Animation)!);
            _leases.Add(_native.SetValue(ProgressRing.SizeProperty, 27d, BindingPriority.Animation)!);
            _leases.Add(button.SetValue(ToolTip.TipProperty, Tr.Of("上下文窗口：点击查看构成、最近增量与活动", "Context window: composition, recent growth and activity"), BindingPriority.Animation)!);
            AutomationProperties.SetName(_pill, Tr.Of("上下文洞察", "Context Insight"));
            popup.Children.Insert(0, _view.Root); // the native compact button stays last
            button.Content = null; _glyph.Children.Add(_native); _glyph.Children.Add(_inner);
            _pill.Children.Add(_glyph); _pill.Children.Add(_percent); button.Content = _pill;
            engine.Changed += Update;
            Update();
        }

        private void Resized(object? sender, SizeChangedEventArgs e) => Resize(_window.ClientSize);
        private void TrailingChanged(object? sender, NotifyCollectionChangedEventArgs e) => FitComposer();

        private void FitComposer()
        {
            var available = _input.Bounds.Width > 0 ? _input.Bounds.Width : _window.ClientSize.Width;
            // Speech inserts its button immediately before the native send/stop slots. Never replace
            // TrailingContent or reserve an absolute screen position for the ring.
            var extras = _trailing.Children.Where(c => c.IsVisible && !ReferenceEquals(c, _button))
                .Sum(c => Math.Max(32, c.DesiredSize.Width));
            _percent.IsVisible = _engine.Settings.ShowRingPercent && available - extras >= 460;
        }

        private void Resize(Size size)
        {
            var width = size.Width > 0 ? Math.Clamp(Math.Floor(size.Width - 54), 220, 380) : 380;
            if (_appliedWidth != width)
            {
                _appliedWidth = width;
                _width?.Dispose();
                _width = _popup.SetValue(Layoutable.WidthProperty, width, BindingPriority.Animation);
            }
            _view.SetAvailableHeight(size.Height);
            FitComposer();
        }

        private void Update()
        {
            var s = _engine.Snapshot;
            _percent.Text = Fmt.Percent(s.Occupied);
            FitComposer();
            var key = (s.Reading.Parts, Palette.Accessible);
            if (_lastMix == key) return;
            _lastMix = key;
            _inner.Set([.. Cats.All.Where(c => s.Reading.Parts[c] > 0).Select(c => new DonutChart.Slice(Tr.Name(c), s.Reading.Parts[c], Palette.Of(c)))], string.Empty, string.Empty);
        }

        public void Dispose()
        {
            _engine.Changed -= Update;
            _window.SizeChanged -= Resized;
            _input.SizeChanged -= Resized;
            _trailing.Children.CollectionChanged -= TrailingChanged;
            _popup.Children.Remove(_view.Root);
            _view.Dispose();
            _width?.Dispose();
            if (ReferenceEquals(_button.Content, _pill)) { _button.Content = null; _glyph.Children.Remove(_native); _button.Content = _native; }
            _glyph.Children.Clear();
            foreach (var lease in _leases) lease.Dispose();
        }
    }

    private sealed class FooterMount : IDisposable
    {
        public bool Contains(Visual target) => _view?.Root.IsVisualAncestorOf(target) == true;

        private readonly ChatPresentationRowPresenter _presenter;
        private readonly TurnFooterPresentationRow _row;
        private readonly SessionEngine _engine;
        private StackPanel? _root;
        private FooterView? _view;
        private IDisposable? _nativeVisibility;
        private Guid _node;

        public FooterMount(ChatPresentationRowPresenter presenter, TurnFooterPresentationRow row, SessionEngine engine)
        {
            _presenter = presenter; _row = row; _engine = engine;
            row.PropertyChanged += RowChanged;
            presenter.TemplateApplied += TemplateApplied;
            presenter.LayoutUpdated += FindRoot;
            FindRoot(null, EventArgs.Empty);
        }

        private void RowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TurnFooterPresentationRow.AssistantNode)) Bind();
        }

        private void TemplateApplied(object? sender, TemplateAppliedEventArgs e)
        {
            Clear();
            _presenter.LayoutUpdated -= FindRoot; _presenter.LayoutUpdated += FindRoot;
        }

        private void FindRoot(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(_presenter.Content, _row)) return;
            var panel = _presenter.GetVisualDescendants().OfType<StackPanel>().FirstOrDefault(p =>
                ReferenceEquals(p.DataContext, _row) && p.Children.FirstOrDefault() is ConditionalContentControl);
            if (panel is null) return;
            _presenter.LayoutUpdated -= FindRoot;
            _root = panel;
            _nativeVisibility = panel.Children[0].SetValue(Visual.IsVisibleProperty, false, BindingPriority.Animation);
            Bind();
        }

        private void Bind()
        {
            if (_root is null || (_view is not null && _node == _row.AssistantNode.Id)) return;
            if (_view is not null) { _root.Children.Remove(_view.Root); _view.Dispose(); }
            _node = _row.AssistantNode.Id;
            _view = new FooterView(_engine, _node);
            _view.Root.Name = "ContextInsightTurn";
            _root.Children.Insert(0, _view.Root);
        }

        private void Clear()
        {
            if (_view is not null) { _root?.Children.Remove(_view.Root); _view.Dispose(); }
            _nativeVisibility?.Dispose(); _nativeVisibility = null;
            _view = null; _root = null;
        }

        public void Dispose()
        {
            _row.PropertyChanged -= RowChanged;
            _presenter.TemplateApplied -= TemplateApplied;
            _presenter.LayoutUpdated -= FindRoot;
            Clear();
        }
    }
}
