using System.ComponentModel;
using System.Runtime.Loader;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Everywhere.Chat.Plugins;
using Everywhere.I18N;
using Everywhere.Modding.Abstractions;
using Everywhere.ViewModels;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Tools;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Posyra.ContextInsight;

/// <summary>Entry point. Attaches one engine and its surfaces per chat window, the main-window page and the chat tool.</summary>
public sealed class ContextInsightMod : IMod, IAsyncDisposable
{
    private readonly Dictionary<ChatWindow, (SessionEngine Engine, ChatSurfaces Surfaces)> _windows = [];
    private readonly List<Task> _closing = [];
    private readonly TokenCounter _counter = new();
    private IModContext? _context;
    private SettingsRegistration? _preferences;
    private PrefixProvider? _prefix;
    private IDisposable? _onWindowOpened, _onInputLoaded, _onWindowActive;
    private ILogger? _logger;
    private InspectContextPlugin? _tool;
    private IAsyncDisposable? _toolHandle, _pageHandle;
    private DashboardPage? _page;

    public async ValueTask InitializeAsync(IModContext context, CancellationToken cancellationToken)
    {
        _context = context;
        _logger = context.Services.GetRequiredService<ILoggerFactory>().CreateLogger("posyra.context-insight");
        _preferences = await SettingsRegistration.OpenAsync(context, cancellationToken).ConfigureAwait(false);
        _prefix = new PrefixProvider(context.DataDirectory, context.Services, context.Stopping);
        var settings = _preferences.Settings;
        ApplySettings(settings);
        settings.PropertyChanged += SettingsChanged;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            // Host XAML may start framework timers during a live install. They must resolve
            // host assemblies through the application's default context.
            using var frameworkContext = AssemblyLoadContext.EnterContextualReflection(null);
            cancellationToken.ThrowIfCancellationRequested();
            // The host prewarms and hides its chat window; Show() raises WindowOpened even when the
            // preloaded tree does not raise Loaded again. Subscribe before enumerating open windows.
            _onWindowOpened = Window.WindowOpenedEvent.AddClassHandler<ChatWindow>((w, _) => Attach(w), RoutingStrategies.Direct, true);
            _onWindowActive = WindowBase.IsActiveProperty.Changed.AddClassHandler<ChatWindow>((w, _) => { if (w.IsActive) Attach(w); });
            _onInputLoaded = Control.LoadedEvent.AddClassHandler<ChatInputArea>((area, _) => { if (TopLevel.GetTopLevel(area) is ChatWindow w) Attach(w); }, RoutingStrategies.Direct, true);
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                foreach (var window in desktop.Windows.OfType<ChatWindow>().ToArray()) Attach(window);
            var prefix = _prefix;
            _tool = new InspectContextPlugin(_counter, chat => prefix.Resolve(chat.Root, null, null, chat.ContextUsage.Snapshot.ContextLimit ?? 0));
            _toolHandle = context.Services.GetRequiredService<IChatPluginManager>().RegisterChatPlugin(_tool);
            UpdatePage(settings);
        });
    }

    private static void ApplySettings(InsightSettings settings)
    {
        Anim.Enabled = settings.EnableAnimations;
        Palette.Accessible = settings.UseAccessiblePalette;
        Fmt.Compact = settings.CompactNumbers;
        try { Tr.Chinese = LocaleManager.CurrentLocale.ToString().StartsWith("Zh", StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException) { }
    }

    private void SettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not InsightSettings settings) return;
        ApplySettings(settings);
        if (e.PropertyName == nameof(InsightSettings.ShowDashboard) && _context is { Stopping.IsCancellationRequested: false })
            Dispatcher.UIThread.Post(() => UpdatePage(settings));
    }

    private void UpdatePage(InsightSettings settings)
    {
        if (_context is not { } context || context.Stopping.IsCancellationRequested) return;
        try
        {
            if (settings.ShowDashboard && _pageHandle is null && context.Services.GetService<MainViewModel>() is { } main)
            {
                _page = new DashboardPage(settings, context.Services, context.Stopping);
                _pageHandle = main.RegisterNavigationItem(_page);
            }
            else if (!settings.ShowDashboard && _pageHandle is { } handle)
            {
                _pageHandle = null;
                var page = _page; _page = null;
                _ = RemoveAsync(handle, page);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            _logger?.LogWarning(e, "The Context Insight page could not be registered.");
        }

        static async Task RemoveAsync(IAsyncDisposable handle, DashboardPage? page)
        {
            await handle.DisposeAsync();
            page?.Dispose();
        }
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
        var engine = new SessionEngine(window, _preferences.Settings, context, _counter, _prefix);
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
        entry.Surfaces.Dispose();
        entry.Engine.Detach();
        _closing.RemoveAll(t => t.IsCompletedSuccessfully);
        _closing.Add(entry.Engine.StopAsync());
    }

    public async ValueTask DisposeAsync()
    {
        if (_context is null) return;
        var exiting = _context.StopReason == ModStopReason.Exit;
        if (_preferences is not null) _preferences.Settings.PropertyChanged -= SettingsChanged;
        try
        {
            if (!exiting)
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    using var frameworkContext = AssemblyLoadContext.EnterContextualReflection(null);
                    _onWindowOpened?.Dispose(); _onWindowOpened = null;
                    _onInputLoaded?.Dispose(); _onInputLoaded = null;
                    _onWindowActive?.Dispose(); _onWindowActive = null;
                    foreach (var (window, entry) in _windows)
                    {
                        window.Closed -= Closed;
                        entry.Surfaces.Dispose(); entry.Engine.Detach();
                    }
                    if (_pageHandle is not null) await _pageHandle.DisposeAsync();
                    _page?.Dispose();
                    if (_toolHandle is not null) await _toolHandle.DisposeAsync();
                    _tool?.Dispose();
                });
            await Task.WhenAll(_windows.Values.Select(entry => entry.Engine.StopAsync()).Concat(_closing).Append(_prefix?.DrainAsync() ?? Task.CompletedTask)).ConfigureAwait(false);
        }
        finally
        {
            if (_preferences is not null) await _preferences.DisposeAsync().ConfigureAwait(false);
            _context = null; _preferences = null; _prefix = null; _windows.Clear(); _closing.Clear();
            _toolHandle = null; _pageHandle = null; _tool = null; _page = null; _logger = null;
        }
    }
}