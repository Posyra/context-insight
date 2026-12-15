using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Everywhere.Modding.Abstractions;
using Everywhere.ViewModels;
using Everywhere.Views;
using Everywhere.Views.Modding;
using Everywhere.Views.Pages;
using Posyra.ContextInsight.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Posyra.ContextInsight;

/// <summary>Contributes a local gallery to our own overview without changing the host's Markdown policy.</summary>
internal sealed class ShowcaseMount : IAsyncDisposable
{
    private readonly IModContext _context;
    private readonly ILogger _logger;
    private readonly IDisposable _loaded;
    private readonly List<Task> _decoders = [];
    private Panel? _detail;
    private ShowcaseView? _view;

    public ShowcaseMount(IModContext context, ILogger logger)
    {
        _context = context;
        _logger = logger;
        _loaded = Control.LoadedEvent.AddClassHandler<Panel>((pane, _) =>
        {
            if (pane.Name == "OverviewReadmePane") Attach(pane);
        }, RoutingStrategies.Direct, true);
        // The user may have enabled this mod from an already open details page.
        if (context.Services.GetService<MainViewModel>()?.Items.Select(i => i.Route).OfType<ModPage>()
                .FirstOrDefault()?.ActiveDetailView is ModDetailPage { IsLoaded: true } current &&
            current.GetVisualDescendants().OfType<Panel>().FirstOrDefault(p => p.Name == "OverviewReadmePane") is { } pane)
            Attach(pane);
    }

    // A single detail shell can switch between remote/loading/error and installed
    // templates. Follow its live overview pane, not the shell's original name scope.
    private void Attach(Panel pane)
    {
        if (_context.Stopping.IsCancellationRequested || ReferenceEquals(_detail, pane) ||
            pane.FindAncestorOfType<ModDetailPage>() is not { } page || !OwnsOverview(page, pane.DataContext) ||
            pane.Children is not [ConditionalContentControl readme] ||
            pane.FindAncestorOfType<TabControl>() is not { } tabs || tabs.Parent is not Grid body) return;
        Release();
        _view = new ShowcaseView(pane, readme, body, tabs, Path.Combine(_context.InstallationDirectory, "docs", "images"), _logger);
        _detail = pane;
        pane.Unloaded += Unloaded;
        pane.DataContextChanged += ContextChanged;
    }

    // Canary .41 moved the nested detail types out of ModPageViewModel, changing
    // even the return type of get_ActiveDetail. Read only the two public values
    // common to both hosts. A missing or foreign template keeps its native README.
    private bool OwnsOverview(ModDetailPage page, object? state)
    {
        if (state is null || state.GetType().Assembly != typeof(ModPageViewModel).Assembly) return false;
        var active = typeof(ModPageViewModel).GetProperty("ActiveDetail")?.GetValue(page.ViewModel);
        return ReferenceEquals(active, state) && state.GetType().GetProperty("TargetModId")?.GetValue(state) is string id &&
            id == _context.ModId;
    }

    public void Relocalize()
    {
        if (_detail is not { } current) return;
        Release();
        Attach(current);
    }

    private void ContextChanged(object? sender, EventArgs args)
    {
        if (sender is not Panel pane) return;
        Release();
        if (pane.IsLoaded) Attach(pane);
    }

    private void Unloaded(object? sender, RoutedEventArgs args) => Release();

    private void Release()
    {
        if (_detail is not null)
        {
            _detail.Unloaded -= Unloaded;
            _detail.DataContextChanged -= ContextChanged;
        }
        _detail = null;
        if (_view is null) return;
        _decoders.RemoveAll(t => t.IsCompletedSuccessfully);
        _decoders.Add(_view.Detach());
        _view = null;
    }

    public ValueTask DisposeAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        _loaded.Dispose();
        Release();
        return new(Task.WhenAll(_decoders));
    }
}
