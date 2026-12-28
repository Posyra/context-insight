using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Everywhere.Extensions;
using Everywhere.I18N;
using Everywhere.Mods.Api;
using Everywhere.Views;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;
using ShadUI;

namespace Posyra.ContextInsight;

/// <summary>One closable, restorable workspace per activation. The host owns both drawers and the tab strip.</summary>
internal sealed class InsightWorkspace : IDisposable
{
    public const string TabId = "posyra.context-insight.tab.inspector";
    private readonly SessionEngine _engine;
    private readonly object _templateMarker = new();
    private readonly IChatRightSidebar _sidebar;
    private readonly IChatUIRegistry _ui;
    private readonly Border? _titleBar;
    private readonly ChatActionContribution _action;
    private readonly IDisposable _template, _extension;
    private IDisposable? _tab, _width, _splitter, _inset, _starter;
    private double _reserved;
    private Border? _content;
    private SidebarView? _view;
    private int _fixedWidth;
    private bool _disposed;

    public InsightWorkspace(IChatApi chat, SessionEngine engine)
    {
        _engine = engine;
        _sidebar = chat.RightSidebar;
        _ui = chat.UI;
        _titleBar = engine.Window.FindControl<Border>("RightSidebarTitleBarBorder");
        var title = new DynamicLocaleKey(I18N.LocaleKey.ContextInsight_ChatTitle);
        _action = new ChatActionContribution
        {
            Id = "posyra.context-insight.toggle",
            TitleKey = title,
            IconFactory = _ => Brand.Mark(18),
            DefaultPinHint = ChatExtensionPinHint.Pinned,
            SupportedSurfaces = new HashSet<ChatSurfaceKind> { ChatSurfaceKind.PrimaryWindow, ChatSurfaceKind.OverflowMenu },
            IsToggle = true,
            Command = new RelayCommand(Toggle),
            AttachInteraction = (_, control) =>
            {
                control.Name = "ContextInsightOpen";
                return control.Bind(AutomationProperties.NameProperty, title);
            }
        };
        _extension = chat.UI.Contribute(ChatSlotIds.TitleBarExtensions, _action);
        try
        {
            // API 1.1 owns the responsive empty state. Avoid installing on older hosts
            // or replacing strategy cards supplied by the user and other mods.
            const string footer = "empty-state.footer";
            if (_ui.TryGetZoneHost(footer) is not null)
                _starter = _ui.Contribute(footer, new ChatViewContribution
                {
                    Id = "posyra.context-insight.budget", TitleKey = title,
                    SupportedSurfaces = new HashSet<ChatSurfaceKind> { ChatSurfaceKind.PrimaryWindow },
                    ViewFactory = _ => CreateStarter()
                }, ChatSlotPlacement.AtOrder(200));
            _template = _sidebar.RegisterTabTemplate(new("posyra.context-insight.inspector", _action.TitleKey,
                Descriptor, IconFactory: _ =>
                {
                    var icon = Brand.Mark(15);
                    icon.Tag = _templateMarker;
                    return icon;
                }));
            _sidebar.IsOpenedChanged += OpenedChanged;
            _sidebar.ActiveTabChanged += TabChanged;
            _sidebar.TabClosed += Closed;
            _engine.Window.AddHandler(InputElement.KeyDownEvent, Shortcut, RoutingStrategies.Bubble);
            _engine.Window.SizeChanged += OnSizeChanged;
            if (_titleBar is not null) _titleBar.SizeChanged += OnSizeChanged;
            _engine.InspectStepRequested += Inspect;
            _engine.NavigateRequested += Navigate;
            _tab = _sidebar.OpenTab(Descriptor(), shouldActivate: false);
            Sync();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private ChatSurfaceViewLease CreateStarter()
    {
        var title = new DynamicLocaleKey(I18N.LocaleKey.ContextInsight_StartBudget);
        var label = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var capacity = Kit.Text(null, 12, K.Muted);
        var button = new Button
        {
            Name = "ContextInsightStart", Content = Kit.Row(6, Brand.Mark(16), label, capacity),
            HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 30, Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(9)
        };
        button.Classes.Add("Ghost");
        button.Classes.Add("Compact");
        var models = _engine.Window.ViewModel.Settings.Model;
        int? lastLimit = null;
        capacity.IsVisible = false;
        void Refresh()
        {
            if (_disposed) return;
            var limit = models.SelectedCustomAssistant?.Configuration.ContextLimit;
            if (lastLimit == limit) return;
            lastLimit = limit;
            capacity.Text = limit is > 0 ? Fmt.Tokens(limit.Value) : null;
            capacity.IsVisible = limit is > 0;
        }
        void Show(object? sender, RoutedEventArgs args) => Navigate("overview");
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => _engine.OnUi(Refresh);
        var leases = new CompositeDisposable
        {
            button.Bind(AutomationProperties.NameProperty, title), label.Bind(TextBlock.TextProperty, title)
        };
        _engine.Changed += Refresh;
        button.Click += Show;
        models.PropertyChanged += Changed;
        Refresh();
        leases.Add(Disposable.Create(() =>
        {
            _engine.Changed -= Refresh;
            button.Click -= Show;
            models.PropertyChanged -= Changed;
        }));
        return new(button, leases);
    }

    private ChatRightSidebarTabDescriptor Descriptor() => new(TabId, _action.TitleKey, CreateView,
        IconFactory: _ => TabIcon(), KeepAliveWhenInactive: true,
        ShouldAutoOpenInExpanded: _engine.Settings.AutoOpenSidebar);

    private static Control TabIcon()
    {
        var icon = Brand.Mark(16);
        // The host scrolls multiple tabs horizontally. Limit only this tab to one viewport,
        // allowing the native ellipsis to trim long translations before it clips the close button.
        IDisposable? fit = null;
        icon.AttachedToVisualTree += (_, _) =>
        {
            if (icon.FindAncestorOfType<Button>() is not { } button ||
                button.FindAncestorOfType<ScrollViewer>() is not { } viewport ||
                viewport.Content is not Panel tabs || button.Parent != tabs) return;
            fit = button.Bind(Control.MaxWidthProperty, viewport.GetObservable(Control.BoundsProperty)
                .Select(bounds => bounds.Width > 0 ? Math.Max(64, Math.Floor(bounds.Width)) : double.PositiveInfinity),
                BindingPriority.Template);
        };
        icon.DetachedFromVisualTree += (_, _) => { fit?.Dispose(); fit = null; };
        return icon;
    }

    private ChatSurfaceViewLease CreateView(ChatSurfaceContext surface)
    {
        var content = new Border { Name = "ContextInsightDrawer" };
        _content = content;
        if (_titleBar is null) content.SizeChanged += OnSizeChanged;
        Rebuild();
        return new(content, Disposable.Create(() =>
        {
            if (_titleBar is null) content.SizeChanged -= OnSizeChanged;
            content.Child = null;
            if (_content != content) return;
            _view?.Dispose();
            _view = null;
            _content = null;
            SetWidth(0);
            Reserve(0);
        }));
    }

    public void Rebuild(bool useDefault = false)
    {
        if (_content is null || _disposed) return;
        var current = useDefault ? null : _view?.SelectedTab;
        _view?.Dispose();
        // Forward navigation after activation so the very first command reaches a lazily created view.
        _view = new SidebarView(_engine, current, embedded: true);
        _content.Child = _view.Root;
        Sync();
    }

    public void UpdateAutoOpen()
    {
        // A closed tab stays closed. Refresh the immutable descriptor without taking another tab's focus.
        if (!_sidebar.Tabs.Any(t => t.Id == TabId)) return;
        var wasActive = _sidebar.ActiveTabId == TabId;
        var wasOpen = _sidebar.IsOpened;
        var selected = _view?.SelectedTab;
        _sidebar.CloseTab(TabId);
        _tab = _sidebar.OpenTab(Descriptor(), shouldActivate: wasOpen && wasActive);
        if (selected is { } index && _view is not null) _view.SelectTab(index);
        Sync();
    }

    private void Closed(object? sender, string id)
    {
        if (id != TabId) return;
        _tab?.Dispose();
        _tab = null;
        Sync();
    }

    private void OpenedChanged(object? sender, bool opened) => Sync();
    private void TabChanged(object? sender, string? id) => Sync();
    private bool IsShowing => _sidebar.IsOpened && _sidebar.ActiveTabId == TabId;

    public void Sync()
    {
        if (_disposed) return;
        var visible = IsShowing;
        _action.IsChecked = visible;
        if (_content is not null) _content.IsVisible = visible;
        SetWidth(visible && _engine.Settings.LockSidebarWidth ? _engine.Settings.SidebarWidth : 0);
        FitTabStrip();
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs args) => FitTabStrip();

    private void FitTabStrip()
    {
        // In Compact mode the macOS history toggle sits beside the traffic lights, above
        // the overlay. Reserve just the part that would obscure the start of the tab strip.
        var window = _engine.Window;
        var left = _ui.TryGetSlotControl(ChatSlotIds.BuiltInLeftSidebarToggle);
        // The tab stays on the strip while another workspace owns the content and width.
        if (!_disposed && _sidebar.IsOpened && window.Morphology == ChatWindowMorphology.Compact &&
            (_titleBar ?? _content) is { Bounds.Width: > 0 } content && left is { IsEffectivelyVisible: true } &&
            (_sidebar.ActiveTabId == TabId || _sidebar.Tabs.Any(t => t.Id == TabId)) &&
            left.TranslatePoint(new Point(left.Bounds.Width, 0), window) is { } end)
        {
            var available = window.ClientSize.Width - content.Bounds.Width;
            Reserve(Math.Max(0, Math.Ceiling(end.X - available)));
        }
        else Reserve(0);
    }

    private void Reserve(double width)
    {
        if (_reserved == width) return;
        _inset?.Dispose();
        _inset = null;
        _reserved = 0;
        if (width <= 0 || _ui.TryGetZoneHost(ChatSlotIds.RightSidebarTabs) is not { } tabs) return;
        // Inset the viewport, since a margin on its content scrolls out of sight with the tabs.
        Control strip = tabs.Parent is ScrollViewer scroll && scroll.Content == tabs ? scroll : tabs;
        var margin = strip.Margin;
        _inset = strip.SetValue(Control.MarginProperty, new Thickness(margin.Left + width, margin.Top,
            margin.Right, margin.Bottom), BindingPriority.Animation);
        _reserved = width;
    }

    private void SetWidth(int width)
    {
        if (_fixedWidth == width) return;
        // API 1.0 owns display mode and resizing, but exposes no per-tab width. Lease only the
        // requested width and splitter while this tab is visible, never the history drawer or its state.
        var state = _engine.Window.ViewModel.PersistentState;
        var saved = state.ChatWindowRightSidebarDrawerWidth;
        try
        {
            _width?.Dispose(); _width = null;
            _splitter?.Dispose(); _splitter = null;
            _fixedWidth = 0;
            if (width == 0 || _engine.Window.FindControl<Drawer>("RightSidebarDrawer") is not { } drawer) return;
            _splitter = drawer.SetValue(Drawer.SplitterSizeProperty, 0d, BindingPriority.Animation);
            _width = drawer.SetValue(Drawer.DrawerWidthProperty, (double)width, BindingPriority.Animation);
            _fixedWidth = width;
        }
        finally
        {
            if (state.ChatWindowRightSidebarDrawerWidth != saved) state.ChatWindowRightSidebarDrawerWidth = saved;
        }
    }

    private void Shortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled || !_engine.Settings.EnableInsightShortcut || e.Key != Key.I ||
            !e.KeyModifiers.IsApplicationShortcutModifierOnly(KeyModifiers.Shift)) return;
        Toggle();
        e.Handled = true;
    }

    private void Toggle()
    {
        if (_disposed) return;
        if (IsShowing) _sidebar.IsOpened = false;
        else Reveal();
    }

    public void Reveal()
    {
        if (_disposed) return;
        if (!_sidebar.ActivateTab(TabId)) _tab = _sidebar.OpenTab(Descriptor());
        Sync();
    }

    private void Navigate(string target)
    {
        Reveal();
        _view?.Navigate(target);
    }

    private void Inspect(int step)
    {
        Reveal();
        _view?.ShowStep(step);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine.Window.RemoveHandler(InputElement.KeyDownEvent, Shortcut);
        _engine.Window.SizeChanged -= OnSizeChanged;
        if (_titleBar is not null) _titleBar.SizeChanged -= OnSizeChanged;
        Reserve(0);
        _engine.InspectStepRequested -= Inspect;
        _engine.NavigateRequested -= Navigate;
        _sidebar.IsOpenedChanged -= OpenedChanged;
        _sidebar.ActiveTabChanged -= TabChanged;
        _sidebar.TabClosed -= Closed;
        SetWidth(0);
        _tab?.Dispose();
        _template?.Dispose(); // Also removes tabs reopened from the host's + menu.
        // The SDK clears the + menu on close. Avalonia 12.2 can still remember the last
        // focused menu item (and its template callback) on the reusable flyout presenter.
        // Release only our own bookmark, without moving keyboard focus or removing other tabs.
        if (_engine.Window.FindControl<Button>("RightSidebarNewTabButton") is { } add &&
            FlyoutBase.GetAttachedFlyout(add) is MenuFlyout menu)
        {
            bool IsMine(MenuItem item) => item.Icon is Control icon && icon.Tag == _templateMarker;
            if (menu.Popup.Child is MenuFlyoutPresenter presenter)
            {
                foreach (var property in AvaloniaPropertyRegistry.Instance.GetRegisteredAttached(presenter.GetType()))
                {
                    if (property != KeyboardNavigation.TabOnceActiveElementProperty &&
                        (property.OwnerType != typeof(FocusManager) || property.Name != "FocusedElement")) continue;
                    if (presenter.GetValue(property) is MenuItem last && IsMine(last)) presenter.ClearValue(property);
                }
            }
            foreach (var item in menu.Items.OfType<MenuItem>().Where(IsMine).ToArray())
                menu.Items.Remove(item);
            if (menu.Items.Count == 0 && menu.IsOpen) menu.Hide();
        }
        _starter?.Dispose();
        _extension.Dispose();
    }
}
