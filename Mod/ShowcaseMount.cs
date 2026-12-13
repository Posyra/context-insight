using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
    private ModDetailPage? _detail;
    private ShowcaseView? _view;

    public ShowcaseMount(IModContext context, ILogger logger)
    {
        _context = context;
        _logger = logger;
        _loaded = Control.LoadedEvent.AddClassHandler<ModDetailPage>((page, _) => Attach(page), RoutingStrategies.Direct, true);
        // The user may have enabled this mod from an already open details page.
        if (context.Services.GetService<MainViewModel>()?.Items.Select(i => i.Route).OfType<ModPage>()
                .FirstOrDefault()?.ActiveDetailView is ModDetailPage { IsLoaded: true } current) Attach(current);
    }

    private void Attach(ModDetailPage page)
    {
        if (_context.Stopping.IsCancellationRequested || page.Mod.Id != _context.ModId || ReferenceEquals(_detail, page)) return;
        if (page.FindControl<Panel>("OverviewReadmePane") is not { Children: [ConditionalContentControl readme] } pane ||
            page.Content is not DockPanel root || root.Children.OfType<Grid>().FirstOrDefault() is not { } body ||
            body.Children.OfType<TabControl>().FirstOrDefault() is not { } tabs) return;
        Release();
        _view = new ShowcaseView(pane, readme, body, tabs, Path.Combine(_context.InstallationDirectory, "docs", "images"), _logger);
        _detail = page;
        page.Unloaded += Unloaded;
    }

    public void Relocalize()
    {
        if (_detail is not { } current) return;
        Release();
        Attach(current);
    }

    private void Unloaded(object? sender, RoutedEventArgs args) => Release();

    private void Release()
    {
        if (_detail is not null) _detail.Unloaded -= Unloaded;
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
