using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Everywhere.Configuration;
using Everywhere.I18N;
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
        state.ChatWindowHistoryDrawerWidth = 437;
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
        await Settle(12);
        bool AtWidth(double value) => Math.Abs(shell.Bounds.Width - value) < 1 && Math.Abs(drawer.DrawerWidth - value) < 1 &&
            Math.Abs(state.ChatWindowHistoryDrawerWidth - value) < 1;
        check(AtWidth(437), $"the original 437px history width also applies to insights ({shell.Bounds.Width}/{drawer.DrawerWidth}/{state.ChatWindowHistoryDrawerWidth})");
        async Task Swap(Pane to, string test)
        {
            var size = shell.Bounds.Size;
            var start = shell.TranslatePoint(default, chat)!.Value;
            var stable = true;
            void Watch(object? sender, SizeChangedEventArgs e) => stable &= Math.Abs(e.NewSize.Width - size.Width) < 1;
            shell.SizeChanged += Watch;
            try
            {
                Click(tabs, to == Pane.History ? 0.74 : 0.26);
                await Expect(to, test);
                await Settle(10);
                var left = shell.TranslatePoint(default, chat)!.Value.X;
                check(stable && Math.Abs(left - start.X) < 1 && Math.Abs(shell.Bounds.Width - size.Width) < 1,
                    $"no transient resize when switching to {to} (left {start.X:0} → {left:0}, width {size.Width:0} → {shell.Bounds.Width:0})");
            }
            finally { shell.SizeChanged -= Watch; }
        }
        await Swap(Pane.History, "drawer history tab updates the title bar");
        var language = LocaleManager.CurrentLocale == LocaleName.En ? "en" : "zh-Hans";
        Render($"shared-history-{language}");
        await Swap(Pane.Insights, "drawer insight tab updates the title bar");
        Render($"shared-insights-{language}");
        var divider = drawer.GetVisualDescendants().OfType<GridSplitter>().Single(c => c.Name == "PART_Splitter");
        var grip = divider.TranslatePoint(new Rect(divider.Bounds.Size).Center, chat)!.Value;
        chat.MouseMove(grip);
        chat.MouseDown(grip, MouseButton.Left);
        chat.MouseMove(grip.WithX(grip.X + 17), RawInputModifiers.LeftMouseButton);
        chat.MouseMove(grip.WithX(grip.X + 42), RawInputModifiers.LeftMouseButton);
        chat.MouseUp(grip.WithX(grip.X + 42), MouseButton.Left);
        await Settle(6);
        var dragged = state.ChatWindowHistoryDrawerWidth;
        check(dragged is > 370 and < 425 && AtWidth(dragged), $"the native splitter saves a width chosen in insights ({dragged})");
        await Swap(Pane.History, "history keeps the resized insights width");
        state.ChatWindowHistoryDrawerWidth = 447;
        await Settle(5);
        await Swap(Pane.Insights, "insights keeps the new full history width");
        check(AtWidth(447), "switching tabs never substitutes the legacy 360px preference");
        await CheckSharedSizeAsync();
        async Task CheckSharedSizeAsync()
        {
            var originalSize = chat.ClientSize;
            var registry = host.Services.GetRequiredService<IModSettingsRegistry>();
            var items = ((SettingsItemsControl)registry.CreateView(PackageChecks.ModId)!).ItemsSource!.OfType<SettingsGroupItem>()
                .SelectMany(g => g.Children ?? []).ToArray();
            async Task Change(string key, object value)
            {
                items.Single(i => i.HeaderKey is DynamicLocaleKey { Key: string label } && label == "ContextInsight_" + key)
                    .SetCurrentValue(SettingsItem.ValueProperty, value);
                await Settle(5);
            }
            async Task Resize(double width)
            {
                chat.Width = width;
                chat.PlatformImpl!.Resize(new Size(width, originalSize.Height), WindowResizeReason.User);
                await Settle(14);
            }
            await Resize(420);
            check(drawer.DisplayMode == DrawerDisplayMode.Overlay && shell.Bounds.Width <= chat.ClientSize.Width - 31 &&
                state.ChatWindowHistoryDrawerWidth == 447, $"narrow windows cap the visible drawer only ({shell.Bounds.Width}/{chat.ClientSize.Width})");
            await Swap(Pane.History, "history also stays on the right in a narrow window");
            await Swap(Pane.Insights, "the narrow insight tab keeps the same overlay");
            await Resize(originalSize.Width);
            check(drawer.DisplayMode == DrawerDisplayMode.Inline && AtWidth(447), "expanding the window restores the full shared width");
            await Change("SidebarWidth", 512);
            check(AtWidth(447), "editing a dormant fixed preference does not resize a live drawer");
            await Change("LockSidebarWidth", true);
            check(Math.Abs(shell.Bounds.Width - 512) < 1 && state.ChatWindowHistoryDrawerWidth == 447,
                $"a fixed width can exceed the native maximum without overwriting it ({shell.Bounds.Width}/{state.ChatWindowHistoryDrawerWidth})");
            await Swap(Pane.History, "the lock applies to history");
            await Resize(468);
            check(shell.Bounds.Width == 436 && state.ChatWindowHistoryDrawerWidth == 447,
                $"a locked panel fits a smaller window and preserves the native width ({shell.Bounds.Width}/{state.ChatWindowHistoryDrawerWidth})");
            await Swap(Pane.Insights, "a locked panel in a compact chat");
            await Resize(originalSize.Width);
            check(shell.Bounds.Width == 512 && state.ChatWindowHistoryDrawerWidth == 447,
                $"a wide lock returns at the original window size ({shell.Bounds.Width}/{state.ChatWindowHistoryDrawerWidth})");
            await Swap(Pane.History, "a locked panel in a large chat");
            await Change("SidebarWidth", 317);
            await Swap(Pane.Insights, "the lock applies to insights");
            check(Math.Abs(shell.Bounds.Width - 317) < 1 && state.ChatWindowHistoryDrawerWidth == 447, "fixed width updates from either tab");
            await Change("LockSidebarWidth", false);
            check(AtWidth(447) && drawer.DrawerMaxWidth == 450 && drawer.SplitterSize == 1, "unlock restores the remembered width and native splitter");
            await Change("SidebarWidth", 360);
        }
        Shortcut(Key.H);
        await Expect(Pane.History, "native history shortcut switches away from insights");
        check(AtWidth(447), "native keyboard navigation keeps the shared width");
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
        check(AtWidth(447), "the title bar and an external reopen retain the shared width");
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

        var inspector = chat.GetVisualDescendants().OfType<Border>().Single(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.Sidebar");
        Border Tab(string zh, string en) => inspector.GetVisualDescendants().OfType<Border>().Single(c => c.Focusable &&
            (AutomationProperties.GetName(c) == zh || AutomationProperties.GetName(c) == en));
        IEnumerable<Border> Find(string id) => inspector.GetVisualDescendants().OfType<Border>()
            .Where(c => AutomationProperties.GetAutomationId(c) == "ContextInsight." + id);
        Click(Tab("活动", "Activity"));
        await Settle(12);
        Click(Tab("引用", "References"));
        await Settle(12);
        Click(Find("McpGroup").First());
        await Settle(12);
        check(Find("SkillGroup").Count() == 2 && Find("McpGroup").Count() == 2 && Find("ReferenceLocate").Count() == 2,
            "pointer navigation in the packaged chat drawer opens the selected branch's reference history");
        Render($"chat-references-{language}");
        Click(Find("ReferenceLocate").Last());
        await Settle(12);
        check(inspector.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible &&
            (t.Text?.StartsWith("第 1 轮  第 1/", StringComparison.Ordinal) == true || t.Text?.StartsWith("Turn 1, step 1/", StringComparison.Ordinal) == true)),
            "the oldest MCP call opens its pre-compaction timeline step in the mounted drawer");
        Click(Tab("概览", "Overview"));
        await Settle(12);
    }
}
