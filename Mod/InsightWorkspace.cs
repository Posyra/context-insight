using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
    private readonly IChatRightSidebar _sidebar;
    private readonly ChatActionContribution _action;
    private readonly IDisposable _template, _extension;
    private IDisposable? _tab, _width, _splitter, _inset, _starter;
    private Border? _content;
    private SidebarView? _view;
    private int _fixedWidth;
    private bool _disposed;

    public InsightWorkspace(IChatApi chat, SessionEngine engine)
    {
        _engine = engine;
        _sidebar = chat.RightSidebar;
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
            // The host owns the launch tiles, including their keyboard focus and removal.
            _starter = chat.UI.Contribute(ChatSlotIds.EmptyStateFooter, new ChatViewContribution
            {
                Id = "posyra.context-insight.budget", TitleKey = title,
                SupportedSurfaces = new HashSet<ChatSurfaceKind> { ChatSurfaceKind.PrimaryWindow },
                ViewFactory = _ => CreateStarter()
            }, ChatSlotPlacement.AtOrder(200));
            _template = _sidebar.RegisterTabTemplate(new("posyra.context-insight.inspector", _action.TitleKey,
                Descriptor, IconFactory: _ => Brand.Mark(22)));
            _sidebar.IsOpenedChanged += OpenedChanged;
            _sidebar.ActiveTabChanged += TabChanged;
            _sidebar.TabClosed += Closed;
            _engine.Window.AddHandler(InputElement.KeyDownEvent, Shortcut, RoutingStrategies.Bubble);
            _inset = SidebarHeaderInset.Attach(chat);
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
        var viewModel = _engine.Window.ViewModel;
        int? lastLimit = null;
        capacity.IsVisible = false;
        void Refresh()
        {
            if (_disposed) return;
            var limit = viewModel.SelectedCustomAssistant?.Configuration.ContextLimit;
            if (lastLimit == limit) return;
            lastLimit = limit;
            capacity.Text = limit is > 0 ? Fmt.Tokens(limit.Value) : null;
            capacity.IsVisible = limit is > 0;
        }
        void Show(object? sender, RoutedEventArgs args) => Navigate("overview");
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName is null or "" or nameof(viewModel.SelectedCustomAssistant)) _engine.OnUi(Refresh);
        }
        var leases = new CompositeDisposable
        {
            button.Bind(AutomationProperties.NameProperty, title), label.Bind(TextBlock.TextProperty, title)
        };
        _engine.Changed += Refresh;
        button.Click += Show;
        viewModel.PropertyChanged += Changed;
        Refresh();
        leases.Add(Disposable.Create(() =>
        {
            _engine.Changed -= Refresh;
            button.Click -= Show;
            viewModel.PropertyChanged -= Changed;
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
            // With one tab the host measures the title against the available space. Binding
            // it to the resulting viewport would lock in every temporary width reduction.
            IDisposable? multiple = null;
            void UpdateLimit(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs? args)
            {
                if (tabs.Children.Count > 1)
                    multiple ??= button.Bind(Control.MaxWidthProperty, viewport.GetObservable(Control.BoundsProperty)
                        .Select(bounds => bounds.Width > 0 ? Math.Max(64, Math.Floor(bounds.Width)) : double.PositiveInfinity),
                        BindingPriority.Template);
                else
                {
                    multiple?.Dispose();
                    multiple = null;
                }
            }
            tabs.Children.CollectionChanged += UpdateLimit;
            UpdateLimit(null, null);
            fit = Disposable.Create(() =>
            {
                tabs.Children.CollectionChanged -= UpdateLimit;
                multiple?.Dispose();
            });
        };
        icon.DetachedFromVisualTree += (_, _) => { fit?.Dispose(); fit = null; };
        return icon;
    }

    private ChatSurfaceViewLease CreateView(ChatSurfaceContext surface)
    {
        var content = new Border { Name = "ContextInsightDrawer" };
        _content = content;
        Rebuild();
        return new(content, Disposable.Create(() =>
        {
            content.Child = null;
            if (_content != content) return;
            _view?.Dispose();
            _view = null;
            _content = null;
            SetWidth(0);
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
    }

    private void SetWidth(int width)
    {
        if (_fixedWidth == width) return;
        // The host owns display mode and resizing, but exposes no per-tab width. Lease only the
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
        _inset?.Dispose();
        _engine.InspectStepRequested -= Inspect;
        _engine.NavigateRequested -= Navigate;
        _sidebar.IsOpenedChanged -= OpenedChanged;
        _sidebar.ActiveTabChanged -= TabChanged;
        _sidebar.TabClosed -= Closed;
        SetWidth(0);
        _tab?.Dispose();
        _template?.Dispose(); // Also removes tabs reopened from the native start page.
        _starter?.Dispose();
        _extension.Dispose();
    }
}
