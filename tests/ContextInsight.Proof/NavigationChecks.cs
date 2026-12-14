using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Everywhere.Statistics;
using Everywhere.Configuration;
using ShadUI;
using Everywhere.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Everywhere.Chat;
using Everywhere.Modding.Testing;
using Everywhere.Views;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Proof;

internal static class NavigationChecks
{
    public static async Task RunAsync(IModTestContext host, ChatWindow window, string output, Action<bool, string> check)
    {
        var manager = window.ViewModel.ChatContextManager;
        var saved = manager.CreateChat(isTemporary: false);
        await saved.DispatchAsync(() =>
        {
            saved.Data.StartTurn(new UserChatMessage("Test conversation", []));
            var assistant = new AssistantChatMessage();
            assistant.AddSpan(new AssistantChatMessageTextSpan("Test reply"));
            assistant.FinishedAt = DateTimeOffset.UtcNow;
            saved.Data.Append(assistant);
        });
        await manager.FlushPendingChatAsync(saved, CancellationToken.None);
        var id = saved.Data.Metadata.Id;
        var turnId = await host.Services.GetRequiredService<IStatisticsRecorder>().RecordTurnAsync(saved.Data, null, StatisticsTurnKind.Send);
        check(turnId.HasValue, "isolated host recorded the saved chat in its statistics database");
        var other = manager.CreateChat(isTemporary: true);
        var options = window.ViewModel.Settings.ChatWindow;
        var alwaysNew = options.AlwaysStartNewChat;
        var query = manager.HistorySearchQuery;
        using var navigator = new ChatNavigator(host.Services, CancellationToken.None);
        try
        {
            options.AlwaysStartNewChat = true;
            manager.HistorySearchQuery = "unrelated search string";
            window.Hide();
            await host.DrainUIAsync();
            check(saved.Data.Metadata.IsPersisted && !manager.AllHistory.SelectMany(s => s.Items).Any(m => m.Id == id),
                "saved chat is outside the materialized history");
            var missing = await navigator.OpenAsync(Guid.NewGuid());
            check(missing == ChatOpenResult.Missing && !window.IsVisible && manager.Current == other,
                "missing chat preserves current selection and visibility");
            var waiting = navigator.OpenAsync(id);
            var intervening = manager.CreateChat(isTemporary: true);
            check(await waiting == ChatOpenResult.Superseded && manager.Current == intervening && !window.IsVisible,
                "a user selection during an outstanding card lookup wins without revealing the chat window");
            var first = navigator.OpenAsync(id);
            var second = navigator.OpenAsync(Guid.NewGuid());
            check(await first == ChatOpenResult.Superseded && await second == ChatOpenResult.Missing &&
                manager.Current == intervening && !window.IsVisible, "rapid card clicks cancel stale opens and preserve the last intent");
            await TapCardAsync(host, window, id, output, check);
            manager.CreateChat(isTemporary: true);
            window.Hide();
            await host.DrainUIAsync();
            var result = await navigator.OpenAsync(id);
            check(result == ChatOpenResult.Opened && window.IsVisible && manager.CurrentMetadata?.Id == id,
                $"hidden window opens the requested conversation with always-new enabled ({result})");
            check(manager.HistorySearchQuery == "unrelated search string", "opening a chat preserves the history search");
            manager.CreateChat(isTemporary: true);
            await manager.ArchiveAsync(saved.Data.Metadata);
            var archived = await navigator.OpenAsync(id);
            check(archived == ChatOpenResult.Opened && manager.CurrentMetadata is { IsArchived: true } selected && selected.Id == id,
                $"archived chat opens without restoring it ({archived})");
        }
        finally
        {
            options.AlwaysStartNewChat = alwaysNew;
            manager.HistorySearchQuery = query;
        }
    }

    // Exercise the real host route, the packaged mod and the pointer path, not just the navigator service.
    private static async Task TapCardAsync(IModTestContext host, ChatWindow chat, Guid id, string output, Action<bool, string> check)
    {
        // The SDK sets up an offline container but omits the process-wide locator that the
        // host's UserProfilePresenter static initializer requires. Supply it only during construction.
        var locator = typeof(MainView).Assembly.GetType("Everywhere.Common.ServiceLocator")?.GetField("_serviceProvider",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var previous = locator?.GetValue(null);
        MainView view;
        try
        {
            if (previous is null) locator?.SetValue(null, host.Services);
            view = host.Services.GetRequiredService<MainView>();
        }
        finally { locator?.SetValue(null, previous); }
        var main = host.Services.GetRequiredService<MainViewModel>();
        var home = MountChecks.Home(host);
        var parent = new Window { Content = view, Width = 1430, Height = 850 };
        try
        {
            parent.Show();
            main.NavigateTo(home);
            Button? Card() => parent.GetVisualDescendants().OfType<Button>().FirstOrDefault(c =>
                AutomationProperties.GetAutomationId(c) == $"ContextInsight.Chat.{id:N}");
            async Task Drain(int count)
            {
                for (var n = 0; n < count; n++) { await host.DrainUIAsync(); await Task.Delay(30); }
                parent.UpdateLayout();
            }
            // The unload check must run after the async state machine holding the package's
            // controls has returned. Locals in Debug builds can otherwise pin the collectible assembly.
            async Task ClickHomeCardAsync()
            {
                await Drain(20);
                for (var i = 0; i < 100 && Card() is null; i++) await Drain(1);
                var card = Card();
                check(card is not null && home.IsEffectivelyVisible, "packaged Home lists the saved chat while host history is filtered");
                if (card is null)
                {
                    foreach (var item in parent.GetVisualDescendants().OfType<TextBlock>().Where(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.DashboardStatus"))
                        Console.WriteLine("      Dashboard status: " + item.Text);
                    return;
                }
                var scroll = parent.GetVisualDescendants().OfType<ScrollViewer>().Single(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.DashboardScroll");
                scroll.ScrollToEnd();
                await Drain(18);
                var point = card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), parent);
                var dashboard = (Control)home.Content!;
                var edge = dashboard.TranslatePoint(new Point(dashboard.Bounds.Width, 0), parent);
                check(point.HasValue && parent.Bounds.Contains(point.Value) && edge is not null && edge.Value.X <= parent.ClientSize.Width + 1 &&
                    scroll.Extent.Width <= scroll.Viewport.Width + 1, "host main view keeps the full dashboard inside the right edge");
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)parent.ClientSize.Width, (int)parent.ClientSize.Height), new Vector(96, 96));
                bitmap.Render(parent);
                bitmap.Save(Path.Combine(output, "main-window.png"), PngBitmapEncoderOptions.Default);
                if (point is not { } position) return;
                parent.MouseMove(position);
                parent.MouseDown(position, MouseButton.Left);
                parent.MouseUp(position, MouseButton.Left);
                for (var n = 0; n < 120 && (!chat.IsVisible || chat.ViewModel.ChatContextManager.CurrentMetadata?.Id != id); n++) await Drain(1);
                check(chat.IsVisible && chat.ViewModel.ChatContextManager.CurrentMetadata?.Id == id,
                    "a pointer click on the packaged Home card opens the selected chat without creating a new one");
            }
            await Drain(12);
            await SupportCardAsync(host, parent, home.ViewModel, output, Drain, check);
            await ClickHomeCardAsync();
            await ShowcaseChecks.RunAsync(host, main, parent, output, Drain, check);
        }
        finally { parent.Close(); parent.Content = null; }
    }

    private static async Task SupportCardAsync(IModTestContext host, Window parent, HomePageViewModel vm, string output,
        Func<int, Task> drain, Action<bool, string> check)
    {
        var support = parent.GetVisualDescendants().OfType<SmoothBorder>().FirstOrDefault(c => c.Classes.Contains("HomeCard"));
        var buttons = support?.GetVisualDescendants().OfType<Button>().ToArray() ?? [];
        var dismiss = buttons.FirstOrDefault(b => b.Command == vm.DismissSupportCardCommand);
        check(support?.IsEffectivelyVisible == true && vm.IsSupportCardVisible && dismiss is not null &&
            buttons.Any(b => b.Command == vm.OpenUriCommand && b.CommandParameter is Uri { Host: "github.com" }) &&
            buttons.Any(b => b.Flyout is MenuFlyout { Items.Count: 2 }),
            "native Star command, sponsor choices and dismiss action are available on the actual Home route");
        if (support is null || dismiss is null) return;
        using (var image = new RenderTargetBitmap(new PixelSize((int)parent.ClientSize.Width, (int)parent.ClientSize.Height), new Vector(96, 96)))
        {
            image.Render(parent);
            image.Save(Path.Combine(output, "home-support.png"), PngBitmapEncoderOptions.Default);
        }
        var point = dismiss.TranslatePoint(new Rect(dismiss.Bounds.Size).Center, parent)!.Value;
        parent.MouseMove(point);
        parent.MouseDown(point, MouseButton.Left);
        parent.MouseUp(point, MouseButton.Left);
        await drain(5);
        check(!support.IsVisible && !vm.IsSupportCardVisible && host.Services.GetRequiredService<PersistentState>().IsHomeSupportCardDismissed,
            "one click uses Everywhere's persistent support preference and removes the empty row");
    }
}
