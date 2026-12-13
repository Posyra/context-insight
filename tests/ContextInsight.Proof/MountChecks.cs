using Avalonia.Controls;
using Everywhere.Configuration;
using Everywhere.I18N;
using Everywhere.Modding.Testing;
using Everywhere.ViewModels;
using Everywhere.Views;
using Everywhere.Views.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Posyra.ContextInsight.Proof;

internal static class MountChecks
{
    public static HomePage Home(IModTestContext host) => host.Services.GetServices<IMainViewNavigationItem>().OfType<HomePage>().Single();

    public static async Task RunAsync(IModTestContext host, object? original, Action<bool, string> check)
    {
        var registry = host.Services.GetRequiredService<IModSettingsRegistry>();
        var view = registry.CreateView("posyra.context-insight") as SettingsItemsControl;
        var groups = view?.ItemsSource?.OfType<SettingsGroupItem>().ToArray() ?? [];
        var items = groups.SelectMany(g => g.Children ?? []).ToArray();
        check(groups.Length == 6 && items.Length >= 50, $"native settings surface exposes {items.Length} preferences in {groups.Length} groups");
        check(LocaleManager.TryGetString("ContextInsight_ReplaceHome", LocaleName.ZhHans, out var zh) && zh.Contains("主页") &&
            LocaleManager.TryGetString("ContextInsight_ReplaceHome", LocaleName.En, out var en) && en.Contains("Home") &&
            items.All(i => i.HeaderKey.ToString()?.StartsWith("ContextInsight_") == false), "group and preference labels resolve through the installed language resources");
        var main = host.Services.GetRequiredService<MainViewModel>();
        var home = Home(host);
        bool Replaced() => home.Content is Control { Name: "ContextInsightDashboard" };
        int Separate() => main.Items.Count(i => i.Tag as string == "posyra.context-insight");
        check(Replaced() && Separate() == 0 && main.Items.Any(i => ReferenceEquals(i.Route, home)), "default dashboard preserves the original Home navigation item");
        async Task SetAsync(string name, bool value)
        {
            var item = items.Single(i => i.HeaderKey is DynamicLocaleKey { Key: string key } && key == "ContextInsight_" + name);
            item.SetCurrentValue(SettingsItem.ValueProperty, value);
            for (var pass = 0; pass < 4; pass++) { await host.DrainUIAsync(); await Task.Delay(20); }
        }
        await SetAsync("ReplaceHome", false);
        check(ReferenceEquals(home.Content, original) && Separate() == 1, "turning off replacement restores Home and adds one separate tab");
        await SetAsync("ShowDashboard", false);
        check(ReferenceEquals(home.Content, original) && Separate() == 0, "disabling the dashboard clears its navigation contribution");
        await SetAsync("ShowDashboard", true);
        await SetAsync("ReplaceHome", true);
        check(Replaced() && Separate() == 0, "turning replacement back on removes the standalone route");
    }
}
