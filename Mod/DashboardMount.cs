using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;
using Everywhere.ViewModels;
using Everywhere.Views;
using Everywhere.Views.Pages;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Posyra.ContextInsight;

/// <summary>Owns exactly one dashboard root. The built-in Home route, history, icon and title remain host-owned.</summary>
internal sealed class DashboardMount(IServiceProvider services, CancellationToken stop, ILogger logger, ActivityIndex? activity = null) : IAsyncDisposable
{
    private IDisposable? _homeContent;
    private IAsyncDisposable? _navigation;
    private DashboardPage? _page;
    private (bool Enabled, bool Replace, bool Chinese)? _applied;

    public async Task ConfigureAsync(InsightSettings settings)
    {
        Dispatcher.UIThread.VerifyAccess();
        var requested = (settings.ShowDashboard, settings.ReplaceHome, Core.Tr.Chinese);
        if (_applied == requested) return;
        await ClearAsync();
        if (stop.IsCancellationRequested || !settings.ShowDashboard) return;
        var main = services.GetService<MainViewModel>();
        if (main is null) return;
        var page = new DashboardPage(settings, services, stop, activity: activity) { Name = "ContextInsightDashboard" };
        try
        {
            // A styled-property lease restores the exact original object and binding on disposal.
            // A different template or another mod's replacement must not be overwritten.
            if (settings.ReplaceHome)
            {
                var home = main.Items.Select(item => item.Route).OfType<HomePage>().FirstOrDefault() ??
                    services.GetServices<IMainViewNavigationItem>().OfType<HomePage>().FirstOrDefault();
                if (home?.Content is DockPanel original && home.FindControl<Grid>("Footer") is { } footer && original.Children.Contains(footer))
                    _homeContent = home.SetValue(ContentControl.ContentProperty, page, BindingPriority.Animation);
                else
                    logger.LogInformation("The original Home surface is unavailable. Using a separate Context Insight page.");
            }
            if (_homeContent is null) _navigation = main.RegisterNavigationItem(page);
            _page = page;
            _applied = requested;
        }
        catch
        {
            _homeContent?.Dispose();
            _homeContent = null;
            page.Dispose();
            throw;
        }
    }

    private async Task ClearAsync()
    {
        _applied = null;
        var navigation = _navigation;
        _navigation = null;
        var page = _page;
        _page = null;
        _homeContent?.Dispose();
        _homeContent = null;
        try { if (navigation is not null) await navigation.DisposeAsync(); }
        finally { if (page is not null) await page.DisposeAsync(); }
    }

    public ValueTask DisposeAsync() => new(ClearAsync());
}
