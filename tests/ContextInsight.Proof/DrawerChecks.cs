using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Everywhere.Chat;
using Everywhere.Configuration;
using Everywhere.I18N;
using Everywhere.Modding.Testing;
using Everywhere.Views;
using Microsoft.Extensions.DependencyInjection;
using ShadUI;

namespace Posyra.ContextInsight.Proof;

internal static class DrawerChecks
{
    // Native and mod tabs share the same strip in API 1.2. Avoid loading a second mod API assembly.
    private static IDisposable OpenCompanionTab(ChatWindow chat) => chat.RightSidebar.OpenTab(new(
        "fixture.tab.sibling", new DirectLocaleKey("Another workspace"), () => (new Border { Name = "FixtureSidebar" }, null), Order: 90));

    public static async Task StartersAsync(IModTestContext host, ChatWindow chat, string output, Action<bool, string> check)
    {
        var starter = chat.FindControl<Control>("ChatEmptyStateView");
        for (var i = 0; i < 12; i++) { await host.DrainUIAsync(); await Task.Delay(35); }
        var button = chat.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => b.Name == "ContextInsightStart");
        var draft = chat.ViewModel.ChatContextManager.Current.Input.ActiveDraft;
        var original = draft.Text;
        check(button is { IsEffectivelyVisible: true } && button.GetVisualAncestors().OfType<Panel>()
            .Any(c => c.Name == "EmptyStateFooterPanel") && starter is not null && starter.GetVisualDescendants().OfType<ItemsControl>()
            .Any(c => c.Name == "EmptyStateStrategiesItemsControl"), "the official empty-state footer preserves starter strategies");
        if (button is null) return;
        button.BringIntoView();
        await host.DrainUIAsync();
        using var image = new RenderTargetBitmap(new PixelSize((int)chat.ClientSize.Width, (int)chat.ClientSize.Height), new Vector(96, 96));
        image.Render(chat);
        image.Save(Path.Combine(output, "chat-budget-start.png"), PngBitmapEncoderOptions.Default);
        var drawer = chat.FindControl<Drawer>("RightSidebarDrawer")!;
        drawer.IsOpened = false;
        await host.DrainUIAsync();
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await host.DrainUIAsync();
        check(drawer.IsOpened && draft.Text == original && !chat.ViewModel.ChatContextManager.Current.Data.HasHistory,
            "the empty-state budget link opens the inspector without changing or sending the draft");
    }

    public static async Task HoverBeforeUnloadAsync(IModTestContext host, ChatWindow chat, Action<bool, string> check)
    {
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
        check(refresh.IsPointerOver && !ToolTip.GetServiceEnabled(refresh) && ToolTip.GetTip(refresh) is string, $"pointer rests on the sidebar refresh button at unload (tooltip open: {ToolTip.GetIsOpen(refresh)})");
    }

    public static async Task RunAsync(IModTestContext host, ChatWindow chat, string output, Action<bool, string> check)
    {
        var drawer = chat.FindControl<Drawer>("RightSidebarDrawer")!;
        var history = chat.FindControl<Drawer>("LeftSidebarDrawer")!;
        var logo = chat.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "ContextInsightOpen");
        var state = host.Services.GetRequiredService<PersistentState>();
        var shell = chat.FindControl<SmoothBorder>("RightSidebarRootBorder")!;
        var content = chat.FindControl<Border>("RightSidebarContentHost")!;
        var tabs = chat.FindControl<StackPanel>("RightSidebarTabsPanel")!;
        var plus = chat.FindControl<Button>("RightSidebarNewTabButton")!;
        var language = LocaleManager.CurrentLocale == LocaleName.En ? "en" : "zh-Hans";
        Button? TabButton() => tabs.Children.OfType<Button>().SingleOrDefault(b => b.Name == "PART_RightTab_" + InsightWorkspace.TabId);
        bool Showing() => drawer.IsOpened && logo.IsChecked == true && content.Child is Border { Name: "ContextInsightDrawer" };
        check(chat.Morphology == ChatWindowMorphology.Expanded && Showing() && TabButton() is not null && plus.IsVisible,
            "expanded mode auto-opens the SDK tab and exposes its restore template");
        check(logo.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null) &&
            logo.GetVisualAncestors().OfType<Panel>().Any(p => p.Name == "TitleBarExtensionsHost"),
            "the pinnable logo is hosted by the native extensions area");
        async Task Settle(int frames = 3)
        {
            for (var n = 0; n < frames; n++) { await host.DrainUIAsync(); await Task.Delay(30); }
            chat.UpdateLayout();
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
        var registry = host.Services.GetRequiredService<IModSettingsRegistry>();
        var items = ((SettingsItemsControl)registry.CreateView(PackageChecks.ModId)!).ItemsSource!.OfType<SettingsGroupItem>()
            .SelectMany(g => g.Children ?? []).ToArray();
        async Task Change(string key, object value)
        {
            items.Single(i => i.HeaderKey is DynamicLocaleKey { Key: string label } && label == "ContextInsight_" + key)
                .SetCurrentValue(SettingsItem.ValueProperty, value);
            await Settle(5);
        }
        var originalSize = chat.ClientSize;
        async Task Resize(double width)
        {
            chat.Width = width;
            chat.PlatformImpl!.Resize(new Size(width, originalSize.Height), WindowResizeReason.User);
            await Settle(14);
        }
        if (!Showing()) { Click(logo); await Settle(11); }
        state.ChatWindowHistoryDrawerWidth = 275;
        state.ChatWindowRightSidebarDrawerWidth = 398;
        state.IsChatWindowHistoryOpened = true;
        await Settle(14);
        check(Showing() && history.IsOpened && drawer.DisplayMode == DrawerDisplayMode.Inline &&
            history.DisplayMode == DrawerDisplayMode.Inline && chat.FindControl<DockPanel>("BuiltInHistoryPanel")!.IsVisible,
            "the left history panel and right inspector coexist in Expanded mode");
        Render($"shared-history-{language}");
        Shortcut(Key.H);
        await Settle(12);
        check(Showing() && !history.IsOpened && !state.IsChatWindowHistoryOpened, "the native history shortcut leaves the inspector open");
        var kept = content.Child;
        Click(logo);
        await Settle(12);
        check(!drawer.IsOpened && logo.IsChecked == false && !history.IsOpened && content.Child is null,
            "the title action closes only the inspector and detaches its content");
        Click(logo);
        await Settle(12);
        check(Showing() && ReferenceEquals(kept, content.Child), "reopening reuses the active inspector and its page state");
        Render($"shared-insights-{language}");
        bool AtWidth(double value) => Math.Abs(shell.Bounds.Width - value) < 1 && Math.Abs(drawer.DrawerWidth - value) < 1;
        check(AtWidth(398) && state.ChatWindowHistoryDrawerWidth == 275, $"the native right width is independent ({shell.Bounds.Width})");
        var divider = drawer.GetVisualDescendants().OfType<Thumb>().Single(c => c.Name == "PART_Splitter" && c.TemplatedParent == drawer);
        var grip = divider.TranslatePoint(new Rect(divider.Bounds.Size).Center, chat)!.Value;
        chat.MouseMove(grip);
        chat.MouseDown(grip, MouseButton.Left);
        chat.MouseMove(grip.WithX(grip.X + 17), RawInputModifiers.LeftMouseButton);
        chat.MouseMove(grip.WithX(grip.X + 42), RawInputModifiers.LeftMouseButton);
        chat.MouseUp(grip.WithX(grip.X + 42), MouseButton.Left);
        await Settle(6);
        var dragged = state.ChatWindowRightSidebarDrawerWidth;
        check(dragged is > 310 and < 390 && AtWidth(dragged) && state.ChatWindowHistoryDrawerWidth == 275,
            $"only the right divider persists a drag ({dragged})");
        state.ChatWindowRightSidebarDrawerWidth = 409;
        await Change("SidebarWidth", 512);
        check(AtWidth(409), "editing the dormant width leaves the live splitter alone");
        await Change("LockSidebarWidth", true);
        check(AtWidth(512) && state.ChatWindowRightSidebarDrawerWidth == 409 && drawer.SplitterSize == 0,
            $"a per-tab lock preserves the host width ({shell.Bounds.Width}/{state.ChatWindowRightSidebarDrawerWidth})");
        await Resize(468);
        check(chat.Morphology == ChatWindowMorphology.Compact && drawer.DisplayMode == DrawerDisplayMode.Overlay &&
            shell.Bounds.Width <= chat.ClientSize.Width && state.ChatWindowRightSidebarDrawerWidth == 409 && Showing(),
            $"Compact mode constrains the overlay ({shell.Bounds.Width}/{chat.ClientSize.Width})");
        var toggle = chat.FindControl<ToggleButton>("HistoryButton")!;
        var scroller = chat.FindControl<ScrollViewer>("RightSidebarTabsScrollViewer")!;
        var rightToggle = chat.FindControl<ToggleButton>("RightSidebarToggleButton")!;
        void CheckCompactTitle()
        {
            var toggleEnd = toggle.TranslatePoint(new Point(toggle.Bounds.Width, 0), chat)!.Value.X;
            var tabStart = TabButton()!.TranslatePoint(default, chat)!.Value.X;
            var tabEnd = TabButton()!.TranslatePoint(new Point(TabButton()!.Bounds.Width, 0), chat)!.Value.X;
            var addStart = plus.TranslatePoint(default, chat)!.Value.X;
            check(Showing() && tabStart > toggleEnd && tabEnd <= addStart + .5,
                $"at {chat.ClientSize.Width:0} the visible tab clears history and + ({toggleEnd:0} < {tabStart:0}–{tabEnd:0} <= {addStart:0})");
        }
        CheckCompactTitle();
        Render($"chat-compact-{language}");
        foreach (var width in new[] { 400, 412, 500, 568, 640, 468 })
        {
            await Resize(width);
            CheckCompactTitle();
            if (width == 400)
            {
                var naturalWidth = TabButton()!.Bounds.Width;
                Render($"chat-minimum-{language}");
                // Also model a wide system button group or additional right-side actions even
                // when the current desktop happens to have room for the entire localized title.
                using (scroller.SetValue(Control.MaxWidthProperty, 105d, Avalonia.Data.BindingPriority.Animation))
                {
                    await Settle();
                    var closeButton = TabButton()!.GetVisualDescendants().OfType<Button>().Single();
                    var end = closeButton.TranslatePoint(new Point(closeButton.Bounds.Width, 0), scroller)!.Value.X;
                    check(scroller.Bounds.Width <= 105 && scroller.Offset.X == 0 && end > 0 && end <= scroller.Bounds.Width &&
                        TabButton()!.Bounds.Width <= scroller.Bounds.Width,
                        $"the native title trims before the close button is clipped ({end:0} <= {scroller.Bounds.Width:0})");
                }
                await Settle();
                CheckCompactTitle();
                check(Math.Abs(TabButton()!.Bounds.Width - naturalWidth) < 1,
                    $"a temporary title constraint never leaves a permanent ellipsis ({naturalWidth:0} → {TabButton()!.Bounds.Width:0})");
                using (OpenCompanionTab(chat))
                {
                    await Settle(12);
                    var buttonEnd = toggle.TranslatePoint(new Point(toggle.Bounds.Width, 0), chat)!.Value.X;
                    var clipStart = scroller.TranslatePoint(default, chat)!.Value.X;
                    check(drawer.IsOpened && content.Child is Border { Name: "FixtureSidebar" } && logo.IsChecked == false &&
                        drawer.DrawerWidth == 409 && drawer.SplitterSize == 1 && clipStart > buttonEnd,
                        $"switching tabs releases the width while protecting the whole visible strip ({clipStart:0} > {buttonEnd:0})");
                    await Change("AutoOpenSidebar", false);
                    check(content.Child is Border { Name: "FixtureSidebar" } && drawer.DrawerWidth == 409 && tabs.Children.Count == 2,
                        "changing inspector auto-open leaves a companion tab active and its divider free");
                    await Change("AutoOpenSidebar", true);
                    scroller.Offset = new Vector(65, 0);
                    await Settle();
                    clipStart = scroller.TranslatePoint(default, chat)!.Value.X;
                    check(scroller.Offset.X > 0 && clipStart > buttonEnd,
                        $"the scrolling viewport clears the history icon at offset {scroller.Offset.X:0} ({clipStart:0} > {buttonEnd:0})");
                }
                await Settle(12);
                check(Showing() && drawer.SplitterSize == 0 && scroller.Offset.X == 0,
                    "closing the companion restores the locked inspector and removes unnecessary scrolling");
            }
            Click(rightToggle);
            await Settle(12);
            check(!drawer.IsOpened && logo.IsChecked == false && drawer.DrawerWidth == 409 && drawer.SplitterSize == 1 &&
                tabs.Margin.Left == 0 && scroller.Margin.Left == 0,
                $"dismissing the overlay at {width} releases the width, splitter and tab inset");
            if (width == 468) break;
            Click(rightToggle);
            await Settle(12);
            CheckCompactTitle();
        }
        await Resize(originalSize.Width);
        check(!drawer.IsOpened && !history.IsOpened, "widening after an explicit close respects the host's session preference");
        Click(logo);
        await Settle(12);
        check(AtWidth(512) && Showing(), "reopening restores the tab-specific width");
        await Change("SidebarWidth", 317);
        check(AtWidth(317) && state.ChatWindowRightSidebarDrawerWidth == 409, "the live width lock updates without overwriting the saved width");
        await Change("LockSidebarWidth", false);
        check(AtWidth(409) && drawer.SplitterSize == 1, "unlock restores the remembered right width and native splitter");
        // Changing auto-open above replaced the immutable tab descriptor and its initial view.
        var beforeLauncher = content.Child;
        Button Launcher() => content.GetVisualDescendants().OfType<Button>().Single(b =>
            b is { DataContext: ChatRightSidebarTemplate { Id: "posyra.context-insight.inspector" } } && b.Classes.Contains("Launcher"));
        Click(plus);
        await Settle(8);
        var tile = Launcher();
        check(drawer.IsOpened && !Showing() && TabButton() is not null && tile.IsEffectivelyVisible && tile.Focusable &&
            tile.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null) &&
            AutomationProperties.GetName(tile) == AutomationProperties.GetName(logo),
            "the native start page offers a named, focusable launch tile while the inspector is inactive");
        Render($"chat-sidebar-start-{language}");
        Click(tile);
        await Settle(10);
        check(Showing() && tabs.Children.Count == 1 && ReferenceEquals(beforeLauncher, content.Child),
            "the start tile reactivates the existing inspector without duplicating its tab or rebuilding its page");
        Click(TabButton()!.GetVisualDescendants().OfType<Button>().Single());
        await Settle(8);
        check(TabButton() is null && content.Child is null && !drawer.IsOpened && rightToggle.IsVisible && logo.IsChecked == false,
            "closing the only tab releases the inspector and leaves the native sidebar toggle available");
        await Resize(400);
        Click(rightToggle);
        await Settle(12);
        var historyEnd = toggle.TranslatePoint(new Point(toggle.Bounds.Width, 0), chat)!.Value.X;
        var headerStart = scroller.TranslatePoint(default, chat)!.Value.X;
        var launcher = Launcher();
        check(drawer.IsOpened && TabButton() is null && launcher.IsEffectivelyVisible &&
            headerStart > historyEnd && scroller.Bounds.Width > 0 && scroller.Offset.X == 0,
            $"with no inspector tab, the new-tab page still clears history ({headerStart:0} > {historyEnd:0})");
        Render($"chat-launcher-compact-{language}");
        using (OpenCompanionTab(chat))
        {
            await Settle(8);
            check(TabButton() is null && content.Child is Border { Name: "FixtureSidebar" } &&
                scroller.TranslatePoint(default, chat)!.Value.X > historyEnd,
                "a standalone companion tab remains readable while the inspector is closed");
        }
        await Settle(8);
        launcher = Launcher();
        Click(launcher);
        await Settle(10);
        CheckCompactTitle();
        await Resize(originalSize.Width);
        check(scroller.Margin.Left == 0, "the expanded strip restores its original margin after launching a compact tab");
        check(Showing() && tabs.Children.Count == 1 && !ReferenceEquals(beforeLauncher, content.Child),
            "opening the sidebar with no tabs offers a fresh inspector from the start page");
        Click(TabButton()!.GetVisualDescendants().OfType<Button>().Single());
        await Settle(6);
        Click(logo);
        await Settle(12);
        check(Showing() && tabs.Children.Count == 1, "the title action reopens a closed tab exactly once");
        Shortcut(Key.F, KeyModifiers.Control | KeyModifiers.Shift);
        await Settle(12);
        check(history.IsOpened && Showing(), "native history search opens on the left and keeps the inspector selected");
        Shortcut(Key.F, KeyModifiers.Control | KeyModifiers.Shift);
        state.IsChatWindowHistoryOpened = false;
        await Settle(14);
        chat.MouseMove(new Point(430, 120));
        await Settle(12);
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
        using var locator = HostViewServices.Install(host);
        var draft = chat.ViewModel.ChatContextManager.Current.Input.ActiveDraft;
        var original = draft.Text;
        var question = language == "en" ? "How much context is left for the next turn?" : "下一轮还有多少可用的上下文？";
        draft.Text = question;
        var attach = inspector.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "ContextInsight.AttachUsage");
        attach.BringIntoView();
        await Settle(9);
        Click(attach);
        await Settle(9);
        var usage = draft.Attachments.OfType<ModAttachment>().SingleOrDefault();
        check(usage is { TypeId: "posyra.context-insight:usage", IsEphemeralInDraft: false, FallbackPrompt: { } summary } &&
            summary.Contains("17720") && !summary.Contains("demo-sonnet") && !summary.Contains(question) &&
            !usage.PayloadJson.Contains("demo-sonnet") && !usage.PayloadJson.Contains(question) && usage.PayloadJson.Length < 220 &&
            chat.GetVisualDescendants().OfType<ModAttachmentContentHost>().Any(c => c.Attachment == usage && c.Child != c.FallbackContent),
            "the sidebar attaches only the visible numeric usage snapshot to the active draft");
        if (usage is not null)
        {
            Render($"chat-usage-attachment-{language}");
            Click(attach);
            await Settle();
            check(draft.Attachments is [ModAttachment] && draft.Text == question,
                "clicking the usage action twice keeps the same draft and one attachment");
            draft.RemoveAttachment(usage);
        }
        draft.Text = original;
        await Change("AllowReportExport", false);
        check(!chat.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetAutomationId(b) == "ContextInsight.AttachUsage"),
            "the report export preference also hides the attachment action");
        await Change("AllowReportExport", true);
    }
}
