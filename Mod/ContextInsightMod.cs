using System.ComponentModel;
using System.Runtime.Loader;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Everywhere.Chat.Plugins;
using Everywhere.I18N;
using Everywhere.Modding.Abstractions;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Tools;
using Posyra.ContextInsight.Ui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Posyra.ContextInsight;

/// <summary>Entry point. Attaches one engine and its surfaces per chat window, the main-window page and the chat tool.</summary>
public sealed class ContextInsightMod : IMod, IAsyncDisposable
{
    private readonly Dictionary<ChatWindow, (SessionEngine Engine, ChatSurfaces Surfaces)> _windows = [];
    private const string SurfaceChannel = "posyra.context-insight/surface/v1";
    private readonly HashSet<BubbleSurface> _bubbles = [];
    private readonly List<Task> _closing = [];
    private readonly TokenCounter _counter = new();
    private readonly ActivityIndex _activity = new();
    private IModContext? _context;
    private SettingsRegistration? _preferences;
    private PrefixProvider? _prefix;
    private IDisposable? _onWindowOpened, _onInputLoaded, _onWindowActive;
    private ILogger? _logger;
    private InspectContextPlugin? _tool;
    private IAsyncDisposable? _toolHandle;
    private DashboardMount? _dashboard;
    private ShowcaseMount? _showcase;
    private Task _configuration = Task.CompletedTask;
    private bool _isStopping;

    public async ValueTask InitializeAsync(IModContext context, CancellationToken cancellationToken)
    {
        _context = context;
        _logger = context.Services.GetRequiredService<ILoggerFactory>().CreateLogger(context.ModId);
        context.Register(LocaleManager.RegisterProvider(typeof(ContextInsightMod).Assembly,
            static () => new ResourceManagerLocaleResourceProvider(
                $"{typeof(ContextInsightMod).Namespace}.I18N.Strings", typeof(ContextInsightMod).Assembly)));
        _dashboard = new DashboardMount(context, _logger, _activity);
        _preferences = await SettingsRegistration.OpenAsync(context, cancellationToken).ConfigureAwait(false);
        _prefix = new PrefixProvider(context.DataDirectory, context.Services, context.Stopping);
        var settings = _preferences.Settings;
        ApplySettings(settings);
        settings.PropertyChanged += SettingsChanged;
        WeakReferenceMessenger.Default.Register<ContextInsightMod, LocaleChangedMessage>(this, static (mod, _) => mod.LanguageChanged());
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            // Host XAML may start framework timers during a live install. They must resolve
            // host assemblies through the application's default context.
            using var frameworkContext = AssemblyLoadContext.EnterContextualReflection(null);
            cancellationToken.ThrowIfCancellationRequested();
            _showcase = new ShowcaseMount(context, _logger);
            // The host prewarms and hides its chat window; Show() raises WindowOpened even when the
            // preloaded tree does not raise Loaded again. Subscribe before enumerating open windows.
            _onWindowOpened = Window.WindowOpenedEvent.AddClassHandler<ChatWindow>((w, _) => Attach(w), RoutingStrategies.Direct, true);
            _onWindowActive = WindowBase.IsActiveProperty.Changed.AddClassHandler<ChatWindow>((w, _) => { if (w.IsActive) Attach(w); });
            _onInputLoaded = Control.LoadedEvent.AddClassHandler<ChatInputArea>((area, _) => { if (TopLevel.GetTopLevel(area) is ChatWindow w) Attach(w); }, RoutingStrategies.Direct, true);
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                foreach (var window in desktop.Windows.OfType<ChatWindow>().ToArray()) Attach(window);
            // Use only runtime, Avalonia and host types across collectible mod contexts.
            WeakReferenceMessenger.Default.Register<ContextInsightMod, Tuple<ChatWindow, string, Action<Control, IDisposable>>, string>(
                this, SurfaceChannel, static (mod, request) => mod.Provide(request.Item1, request.Item2, request.Item3));
            InvalidateSurfaces();
            _configuration = ConfigureAsync(Task.CompletedTask, settings);
            await _configuration;
        });
    }

    private void Provide(ChatWindow window, string target, Action<Control, IDisposable> accept)
    {
        if (!Dispatcher.UIThread.CheckAccess() || _isStopping || _context is not { Stopping.IsCancellationRequested: false } context ||
            _preferences?.Settings is not { ShowInChatlet: true, ShowSidebar: true } settings ||
            !ReferenceEquals(window, context.Services.GetService<ChatWindow>())) return;
        if (target.StartsWith("command:", StringComparison.Ordinal))
        {
            var model = window.ViewModel;
            if (!settings.EnableContextCommand || !model.CanEdit || model.SelectedStrategy is not null || model.ChatAttachments.Count != 0 ||
                target[8..] != model.ChatInputAreaText || ContextCommand.Target(model.ChatInputAreaText) is not { } tab) return;
            target = tab;
            if (!settings.IsTabVisible(Array.IndexOf(new[] { "overview", "timeline", "browser", "activity", "fleet", "diagnostics" }, tab))) target = "overview";
        }
        if (target is not ("meter" or "overview" or "timeline" or "browser" or "activity" or "fleet" or "diagnostics")) return;
        using var framework = AssemblyLoadContext.EnterContextualReflection(null);
        if (!_windows.ContainsKey(window)) Attach(window);
        if (!_windows.TryGetValue(window, out var entry) || target != "meter" && !entry.Engine.CanNavigate(target)) return;
        var view = new BubbleSurface(entry.Engine, target, lease => _bubbles.Remove(lease));
        _bubbles.Add(view);
        try { accept(view.Root, view); }
        catch { view.Dispose(); throw; }
    }

    private void InvalidateSurfaces(ChatWindow? closed = null)
    {
        var old = _bubbles.Where(x => closed is null || ReferenceEquals(closed, x.Window)).ToArray();
        foreach (var surface in old) surface.Dispose();
        WeakReferenceMessenger.Default.Send(_isStopping || closed is not null ? "detached" : "refresh", SurfaceChannel);
    }

    private void ApplySettings(InsightSettings settings)
    {
        _activity.Configure(ActivityIndex.Scope.From(settings));
        if (!settings.ShowDashboard || !settings.ShowContextComposition) _activity.Requests.Clear();
        Anim.Enabled = settings.EnableAnimations;
        Palette.Accessible = settings.UseAccessiblePalette;
        Fmt.Compact = settings.CompactNumbers;
        Tr.Chinese = LocaleManager.CurrentLocale is LocaleName.ZhHans or LocaleName.ZhHant or LocaleName.ZhHantHk;
    }

    private void LanguageChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isStopping || _preferences is null) return;
            var settings = _preferences.Settings;
            ApplySettings(settings);
            _showcase?.Relocalize();
            InvalidateSurfaces();
            foreach (var (engine, surfaces) in _windows.Values)
            {
                surfaces.Rebuild();
                engine.Refresh();
            }
            _configuration = ConfigureAsync(_configuration, settings);
        });
    }

    private void SettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not InsightSettings settings) return;
        if (e.PropertyName is nameof(InsightSettings.CalibrateToolUsage) or nameof(InsightSettings.EstimateImages)) _activity.Requests.Clear();
        ApplySettings(settings);
        Dispatcher.UIThread.Post(() => { if (!_isStopping) InvalidateSurfaces(); });
        if (e.PropertyName is not (nameof(InsightSettings.ShowDashboard) or nameof(InsightSettings.ReplaceHome) or nameof(InsightSettings.EnableAssistantTool))) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isStopping) _configuration = ConfigureAsync(_configuration, settings);
        });
    }

    private async Task ConfigureAsync(Task previous, InsightSettings settings)
    {
        await previous;
        if (_isStopping || _context is not { } context || context.Stopping.IsCancellationRequested || _prefix is not { } prefix) return;
        using var frameworkContext = AssemblyLoadContext.EnterContextualReflection(null);
        try
        {
            if (settings.EnableAssistantTool && _toolHandle is null)
            {
                _tool = new InspectContextPlugin(_counter, prefix, settings);
                _toolHandle = context.Services.GetRequiredService<IChatPluginManager>().RegisterChatPlugin(_tool);
            }
            else if (!settings.EnableAssistantTool) await RemoveToolAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _logger?.LogWarning(error, "Could not update the context tool registration.");
        }
        if (_isStopping || _dashboard is null) return;
        try { await _dashboard.ConfigureAsync(settings); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _logger?.LogWarning(error, "Could not update the dashboard registration.");
        }
    }

    private async ValueTask RemoveToolAsync()
    {
        var handle = _toolHandle;
        var tool = _tool;
        _toolHandle = null;
        _tool = null;
        try { if (handle is not null) await handle.DisposeAsync(); }
        finally { tool?.Dispose(); }
    }

    private void Attach(ChatWindow window)
    {
        if (_context is not { } context || context.Stopping.IsCancellationRequested || _preferences is null || _prefix is null) return;
        using var frameworkContext = AssemblyLoadContext.EnterContextualReflection(null);
        if (_windows.TryGetValue(window, out var active))
        {
            active.Surfaces.Configure();
            return;
        }
        var engine = new SessionEngine(window, _preferences.Settings, context, _counter, _prefix, _activity);
        var surfaces = new ChatSurfaces(window, engine, message => _logger?.LogWarning("{Detail}", message));
        _windows.Add(window, (engine, surfaces));
        window.Closed += Closed;
        engine.Start();
        _logger?.LogInformation("Context Insight attached to the host chat window.");
    }

    private void Closed(object? sender, EventArgs args)
    {
        if (sender is not ChatWindow window || !_windows.Remove(window, out var entry)) return;
        window.Closed -= Closed;
        InvalidateSurfaces(window);
        entry.Surfaces.Dispose();
        entry.Engine.Detach();
        _closing.RemoveAll(t => t.IsCompletedSuccessfully);
        _closing.Add(entry.Engine.StopAsync());
    }

    public async ValueTask DisposeAsync()
    {
        if (_context is null) return;
        _isStopping = true;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        var exiting = _context.StopReason == ModStopReason.Exit;
        if (_preferences is not null) _preferences.Settings.PropertyChanged -= SettingsChanged;
        try
        {
            if (!exiting)
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    using var frameworkContext = AssemblyLoadContext.EnterContextualReflection(null);
                    InvalidateSurfaces();
                    if (_showcase is not null) await _showcase.DisposeAsync();
                    _onWindowOpened?.Dispose(); _onWindowOpened = null;
                    _onInputLoaded?.Dispose(); _onInputLoaded = null;
                    _onWindowActive?.Dispose(); _onWindowActive = null;
                    foreach (var (window, entry) in _windows)
                    {
                        window.Closed -= Closed;
                        entry.Surfaces.Dispose(); entry.Engine.Detach();
                    }
                    await _configuration;
                    try { if (_dashboard is not null) await _dashboard.DisposeAsync(); }
                    finally { Brand.Release(); await RemoveToolAsync(); }
                });
            await Task.WhenAll(_windows.Values.Select(entry => entry.Engine.StopAsync()).Concat(_closing)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (exiting && _context.Stopping.IsCancellationRequested) { }
        finally
        {
            if (_preferences is not null) await _preferences.DisposeAsync().ConfigureAwait(false);
            _activity.Clear();
            _context = null; _preferences = null; _prefix = null; _windows.Clear(); _closing.Clear();
            _toolHandle = null; _dashboard = null; _showcase = null; _tool = null; _logger = null;
        }
    }
}
