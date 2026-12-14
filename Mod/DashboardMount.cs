using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;
using Everywhere.Modding.Abstractions;
using Everywhere.ViewModels;
using Everywhere.Views;
using Everywhere.Views.Pages;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Posyra.ContextInsight;

/// <summary>Owns exactly one dashboard root. The built-in Home route, history, icon and title remain host-owned.</summary>
internal sealed class DashboardMount(IModContext context, ILogger logger, ActivityIndex activity) : IAsyncDisposable
{
    private IDisposable? _homeContent, _supportCard;
    private IAsyncDisposable? _navigation;
    private DashboardPage? _page;
    private (bool Enabled, bool Replace, bool Chinese)? _applied;

    public async Task ConfigureAsync(InsightSettings settings)
    {
        Dispatcher.UIThread.VerifyAccess();
        var requested = (settings.ShowDashboard, settings.ReplaceHome, Core.Tr.Chinese);
        if (_applied == requested) return;
        await ClearAsync();
        if (context.Stopping.IsCancellationRequested || !settings.ShowDashboard) return;
        var services = context.Services;
        var main = services.GetService<MainViewModel>();
        if (main is null) return;
        var page = new DashboardPage(context.ModId, settings, services, context.Stopping, activity: activity)
        {
            Name = "ContextInsightDashboard"
        };
        try
        {
            // A styled-property lease restores the exact original object and binding on disposal.
            // A different template or another mod's replacement must not be overwritten.
            if (settings.ReplaceHome)
            {
                var home = main.Items.Select(item => item.Route).OfType<HomePage>().FirstOrDefault() ??
                    services.GetServices<IMainViewNavigationItem>().OfType<HomePage>().FirstOrDefault();
                if (home?.Content is DockPanel original && home.FindControl<Grid>("Footer") is { } footer && original.Children.Contains(footer))
                {
                    _supportCard = page.RetainSupportCard(home);
                    _homeContent = home.SetValue(ContentControl.ContentProperty, page, BindingPriority.Animation);
                }
                else
                    logger.LogInformation("The original Home surface is unavailable. Using a separate Context Insight page.");
            }
            if (_homeContent is null) _navigation = main.RegisterNavigationItem(page);
            _page = page;
            _applied = requested;
        }
        catch
        {
            RestoreHome();
            page.Dispose();
            throw;
        }
    }

    private void RestoreHome()
    {
        _supportCard?.Dispose();
        _supportCard = null;
        _homeContent?.Dispose();
        _homeContent = null;
    }

    private async Task ClearAsync()
    {
        _applied = null;
        var navigation = _navigation;
        _navigation = null;
        var page = _page;
        _page = null;
        RestoreHome();
        try { if (navigation is not null) await navigation.DisposeAsync(); }
        finally { if (page is not null) await page.DisposeAsync(); }
    }

    public ValueTask DisposeAsync() => new(ClearAsync());
}
