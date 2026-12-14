using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Everywhere.Configuration;
using Everywhere.Modding.Testing;
using Everywhere.Views;
using Microsoft.Extensions.DependencyInjection;
using ShadUI;

namespace Posyra.ContextInsight.Proof;

internal static class DrawerChecks
{
    private enum Pane { Closed, Insights, History }

    public static async Task HoverBeforeUnloadAsync(IModTestContext host, ChatWindow chat, Action<bool, string> check)
    {
        // The headless host has no desktop lifetime enumerating already open windows.
        // Exercise reopening the existing chat after the packaged mod was re-enabled.
        chat.Hide();
        chat.Show();
        await host.DrainUIAsync();
        chat.UpdateLayout();
        var logo = chat.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "ContextInsightOpen");
        if (logo.IsChecked != true)
        {
            var point = logo.TranslatePoint(new Rect(logo.Bounds.Size).Center, chat)!.Value;
            chat.MouseMove(point); chat.MouseDown(point, MouseButton.Left); chat.MouseUp(point, MouseButton.Left);
        }
        for (var i = 0; i < 12; i++) { await host.DrainUIAsync(); await Task.Delay(40); }
        var sidebar = chat.GetVisualDescendants().OfType<Border>().Single(x => AutomationProperties.GetAutomationId(x) == "ContextInsight.Sidebar");
        var refresh = sidebar.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) is "刷新统计" or "Refresh");
        var position = refresh.TranslatePoint(new Rect(refresh.Bounds.Size).Center, chat)!.Value;
        chat.MouseMove(position);
        for (var i = 0; i < 13; i++) { await host.DrainUIAsync(); await Task.Delay(45); }
        check(refresh.IsPointerOver, $"pointer rests on the sidebar refresh button at unload (tooltip open: {ToolTip.GetIsOpen(refresh)})");
    }

    public static async Task RunAsync(IModTestContext host, ChatWindow chat, string output, Action<bool, string> check)
    {
        var drawer = ((Panel)chat.Content!).Children.OfType<ResponsiveDrawer>().Single();
        var history = chat.FindControl<ToggleButton>("HistoryButton")!;
        var logo = chat.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "ContextInsightOpen");
        var state = host.Services.GetRequiredService<PersistentState>();
        var header = (Grid)chat.FindControl<SmoothBorder>("HistoryRootBorder")!.Child!;
        var historySlot = header.Children.Single(c => c.Name == "ContextInsightHistory");
        var sidebar = header.Children.Single(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.Sidebar");
        var tabs = header.Children.Single(c => c.Name == "ContextInsightTab");
        check(logo.Content is Image { Source: not null } && logo.Bounds.Size == history.Bounds.Size,
            "the new title-bar logo and the host history button share a hit-target size");
        async Task Settle(int frames = 3)
        {
            for (var n = 0; n < frames; n++) { await host.DrainUIAsync(); await Task.Delay(30); }
            chat.UpdateLayout();
        }
        async Task Expect(Pane target, string reason)
        {
            await Settle();
            var visible = target != Pane.Closed;
            var valid = drawer.IsOpened == visible && state.IsChatWindowHistoryOpened == visible &&
                logo.IsChecked == (target == Pane.Insights) && history.IsChecked == (target == Pane.History) &&
                (!visible || (sidebar.IsVisible == (target == Pane.Insights) && historySlot.IsVisible == (target == Pane.History)));
            check(valid, $"{reason} -> {target}");
            if (!valid) Console.WriteLine($"      drawer={drawer.IsOpened}, persisted={state.IsChatWindowHistoryOpened}, insights={logo.IsChecked}, history={history.IsChecked}, sidebar={sidebar.IsVisible}, historySlot={historySlot.IsVisible}");
        }
        void Click(Control target, double fraction = 0.5)
        {
            var position = target.TranslatePoint(new Point(target.Bounds.Width * fraction, target.Bounds.Height / 2), chat)!.Value;
            chat.MouseMove(position);
            chat.MouseDown(position, MouseButton.Left);
            chat.MouseUp(position, MouseButton.Left);
        }
        void Shortcut(Key key, KeyModifiers modifiers = KeyModifiers.Control) => chat.RaiseEvent(new KeyEventArgs
            { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
        void Render(string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)chat.ClientSize.Width, (int)chat.ClientSize.Height), new Vector(96, 96));
            image.Render(chat);
            image.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        if (!drawer.IsOpened || !sidebar.IsVisible) Click(logo);
        await Expect(Pane.Insights, "opening insights selects only the logo");
        var shell = chat.FindControl<SmoothBorder>("HistoryRootBorder")!;
        check(header.Background is null && shell.Background is Avalonia.Media.ISolidColorBrush { Color.A: 255 } &&
              shell.CornerRadius.TopLeft > 0 && shell.BorderThickness.Top > 0,
            "the opaque drawer backdrop follows the host's top-left arc without a square overpaint");
        Click(history);
        await Expect(Pane.History, "the history button switches the visible drawer in one click");
        await Settle(13);
        Render("chat-history");
        state.ChatWindowHistoryDrawerWidth = 317;
        await Settle();
        Click(history);
        await Expect(Pane.Closed, "clicking active history hides both panes");
        Click(logo);
        await Expect(Pane.Insights, "the logo opens a closed drawer");
        Click(logo);
        await Expect(Pane.Closed, "clicking the active logo hides both panes");
        Click(history);
        await Expect(Pane.History, "history opens after insights were hidden");
        Click(logo);
        await Expect(Pane.Insights, "logo switches directly from history");
        check(Math.Abs(drawer.DrawerWidth - 360) < 1 && Math.Abs(state.ChatWindowHistoryDrawerWidth - 317) < 1,
            $"insights width {drawer.DrawerWidth} is independent from stored history width {state.ChatWindowHistoryDrawerWidth}");
        await Settle(15);
        Click(tabs, 0.74);
        await Expect(Pane.History, "drawer history tab updates the title bar");
        check(Math.Abs(drawer.DrawerWidth - 317) < 1, $"history recovers the last user width ({drawer.DrawerWidth})");
        await Settle(15);
        Click(tabs, 0.26);
        await Expect(Pane.Insights, "drawer insight tab updates the title bar");
        Shortcut(Key.H);
        await Expect(Pane.History, "native history shortcut switches away from insights");
        Shortcut(Key.H);
        await Expect(Pane.Closed, "native shortcut closes active history");
        Click(logo);
        await Settle();
        Shortcut(Key.F, KeyModifiers.Control | KeyModifiers.Shift);
        await Expect(Pane.History, "native search opens the correct pane");
        Shortcut(Key.F, KeyModifiers.Control | KeyModifiers.Shift);
        await Settle();
        Click(logo);
        await Settle();
        drawer.SetCurrentValue(Drawer.IsOpenedProperty, false);
        await Expect(Pane.Closed, "overlay dismiss clears both active controls");
        state.IsChatWindowHistoryOpened = true;
        await Expect(Pane.History, "external host state still controls its own history pane");
        Click(logo);
        await Expect(Pane.Insights, "the native two-way binding survives repeated switches");
        chat.MouseMove(new Point(430, 120));
        await Settle(16);
        // Exercise the actual hosted footer template, not just an unconstrained standalone preview.
        var footer = chat.GetVisualDescendants().OfType<Border>().Where(c => c.Name == "ContextInsightTurn" && c.IsEffectivelyVisible)
            .Where(c => c.TranslatePoint(default, chat) is { Y: > 80 } point && point.Y < chat.ClientSize.Height - 160)
            .OrderBy(c => c.TranslatePoint(default, chat)!.Value.Y).LastOrDefault();
        if (footer is { Child: StackPanel { Children: [Border pill, ..] } })
        {
            Click(pill);
            chat.MouseMove(new Point(430, 120));
            await Settle(18);
            var detail = footer.GetVisualDescendants().OfType<Border>()
                .SingleOrDefault(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.TurnDetail");
            var area = chat.FindControl<ChatInputArea>("ChatInputArea")!;
            var left = detail?.TranslatePoint(default, chat)?.X ?? -1;
            var right = detail?.TranslatePoint(new Point(detail.Bounds.Width, 0), chat)?.X ?? -1;
            var inputLeft = area.TranslatePoint(default, chat)!.Value.X;
            var inputRight = area.TranslatePoint(new Point(area.Bounds.Width, 0), chat)!.Value.X;
            check(detail?.IsEffectivelyVisible == true && Math.Abs(left - inputLeft) <= 12 && Math.Abs(right - inputRight) <= 12,
                $"hosted turn detail spans the composer column ({left:0}–{right:0}, composer {inputLeft:0}–{inputRight:0})");
            Render(Everywhere.I18N.LocaleManager.CurrentLocale == Everywhere.I18N.LocaleName.En ? "chat-expanded-en" : "chat-expanded");
            pill.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Settle(12);
        }
        else check(false, "visible hosted turn summary");
    }
}
