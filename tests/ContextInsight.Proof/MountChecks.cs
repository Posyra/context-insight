using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using ShadUI;
using Avalonia.Input;
using Avalonia.VisualTree;
using Everywhere.Chat.Plugins;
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
        var view = registry.CreateView(PackageChecks.ModId) as SettingsItemsControl;
        var groups = view?.ItemsSource?.OfType<SettingsGroupItem>().ToArray() ?? [];
        var items = groups.SelectMany(g => g.Children ?? []).ToArray();
        check(groups.Length == 6 && items.Length >= 50, $"native settings surface exposes {items.Length} preferences in {groups.Length} groups");
        check(LocaleManager.TryGetString("ContextInsight_ReplaceHome", LocaleName.ZhHans, out var zh) && zh.Contains("主页") &&
            LocaleManager.TryGetString("ContextInsight_ReplaceHome", LocaleName.En, out var en) && en.Contains("Home") &&
            items.All(i => i.HeaderKey.ToString()?.StartsWith("ContextInsight_") == false), "group and preference labels resolve through the installed language resources");
        var main = host.Services.GetRequiredService<MainViewModel>();
        var home = Home(host);
        bool Replaced() => home.Content is Control { Name: "ContextInsightDashboard" };
        int Separate() => main.Items.Count(i => i.Tag as string == PackageChecks.ModId);
        check(Replaced() && Separate() == 0 && main.Items.Any(i => ReferenceEquals(i.Route, home)), "default dashboard preserves the original Home navigation item");
        async Task SetAsync(string name, bool value)
        {
            var item = items.Single(i => i.HeaderKey is DynamicLocaleKey { Key: string key } && key == "ContextInsight_" + name);
            item.SetCurrentValue(SettingsItem.ValueProperty, value);
            for (var pass = 0; pass < 4; pass++) { await host.DrainUIAsync(); await Task.Delay(20); }
        }
        var top = home.FindControl<UniformGrid>("TopCardsUniformGrid")!;
        var source = (StackPanel)top.Parent!;
        var card = home.GetLogicalDescendants().OfType<SmoothBorder>().SingleOrDefault(c => c.Classes.Contains("HomeCard"));
        check(card is not null && card.Parent is StackPanel parent && parent.Children.IndexOf(card) == 1 &&
            card.GetLogicalDescendants().OfType<Button>().Any(b => b.Flyout is MenuFlyout),
            "replacement keeps the original support card directly below the dashboard header");
        await SetAsync("ReplaceHome", false);
        check(ReferenceEquals(home.Content, original) && Separate() == 1, "turning off replacement restores Home and adds one separate tab");
        check(card is not null && source.Children[source.Children.IndexOf(top) - 1] == card,
            "standalone mode returns the original card to its exact position above the KPIs");
        await SetAsync("ShowDashboard", false);
        check(ReferenceEquals(home.Content, original) && Separate() == 0, "disabling the dashboard clears its navigation contribution");
        await SetAsync("ShowDashboard", true);
        await SetAsync("ReplaceHome", true);
        check(Replaced() && Separate() == 0, "turning replacement back on removes the standalone route");
        check(card is not null && home.GetLogicalDescendants().OfType<SmoothBorder>().Count(c => ReferenceEquals(c, card)) == 1,
            "repeated Home switching borrows one card without cloning native actions");
    }

    public static async Task CheckChatSettingsAsync(IModTestContext host, ChatWindow chat, Action<bool, string> check)
    {
        var registry = host.Services.GetRequiredService<IModSettingsRegistry>();
        var items = ((SettingsItemsControl)registry.CreateView(PackageChecks.ModId)!).ItemsSource!.OfType<SettingsGroupItem>()
            .SelectMany(g => g.Children ?? []).ToArray();
        async Task SetAsync(string name, bool value)
        {
            var item = items.Single(i => i.HeaderKey is DynamicLocaleKey { Key: string key } && key == "ContextInsight_" + name);
            item.SetCurrentValue(SettingsItem.ValueProperty, value);
            for (var pass = 0; pass < 3; pass++) { await host.DrainUIAsync(); await Task.Delay(35); }
        }
        var plugins = host.Services.GetRequiredService<IChatPluginManager>();
        bool HasTool() => plugins.NativePlugins.Any(p => p.GetType().Name == "InspectContextPlugin");
        bool Has(string name) => chat.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name);
        await SetAsync("EnhanceRing", false);
        var panel = (Panel)chat.FindControl<ChatInputArea>("ChatInputArea")!.TrailingContent!;
        check(panel.Children.OfType<Button>().Any(c => c.Content is ShadUI.ProgressRing), "ring enhancement can be disabled independently");
        await SetAsync("EnhanceRing", true);
        await SetAsync("ShowSidebar", false);
        check(!Has("ContextInsightDrawer") && !Has("ContextInsightOpen") && Has("ContextInsightTurn"), "sidebar removal preserves footers");
        await SetAsync("ShowSidebar", true);
        var messages = chat.FindControl<ChatMessageItemsControl>("ChatMessages")!;
        var stop = KeyboardNavigation.GetTabOnceActiveElement(messages) as Control;
        check(stop?.GetVisualAncestors().OfType<Control>().Any(c => c.Name == "ContextInsightTurn") == true,
            "message list remembers the clicked summary for keyboard navigation");
        await SetAsync("ShowFooters", false);
        check(Has("ContextInsightDrawer") && !Has("ContextInsightTurn"), "disabling reply statistics restores native footer slots");
        check(KeyboardNavigation.GetTabOnceActiveElement(messages) is null, "removing footers releases the detached keyboard target");
        var native = messages.GetRealizedContainers().First();
        KeyboardNavigation.SetTabOnceActiveElement(messages, native);
        await SetAsync("ShowFooters", true);
        await SetAsync("ShowFooters", false);
        check(ReferenceEquals(KeyboardNavigation.GetTabOnceActiveElement(messages), native), "removing footers preserves the host keyboard target");
        messages.ClearValue(KeyboardNavigation.TabOnceActiveElementProperty);
        await SetAsync("ShowFooters", true);
        await SetAsync("EnableAssistantTool", false);
        check(!HasTool(), "disabling the assistant tool removes it from discovery");
        await SetAsync("EnableAssistantTool", true);
        check(HasTool(), "re-enabling the assistant tool restores its registration");
        await CheckLocalCommandAsync(host, chat, SetAsync, check);
    }

    private static async Task CheckLocalCommandAsync(IModTestContext host, ChatWindow chat, Func<string, bool, Task> set,
        Action<bool, string> check)
    {
        var input = chat.FindControl<ChatInputArea>("ChatInputArea")!;
        var button = chat.FindControl<Button>("PART_PrimaryComposerButton")!;
        var logo = chat.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "ContextInsightOpen");
        var model = chat.ViewModel;
        var draft = model.ChatInputAreaText;
        var native = input.Command;
        var send = button.Command;
        var icon = button.Content;
        var data = model.ChatContextManager.Current.Data;
        var revision = data.BranchRevision;
        bool Restored() => ReferenceEquals(native, input.Command) && ReferenceEquals(button.Command, send) && ReferenceEquals(button.Content, icon);
        bool Local() => !ReferenceEquals(native, input.Command) && ReferenceEquals(input.Command, button.Command) && button.Content is Image;
        async Task Settle()
        {
            for (var i = 0; i < 6; i++) { await host.DrainUIAsync(); await Task.Delay(40); }
            chat.UpdateLayout();
        }
        void Shortcut() => chat.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.I,
            KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
        try
        {
            model.ChatInputAreaText = "/context";
            await Settle();
            check(Restored(), "local commands leave the native composer unchanged by default");
            await set("EnableInsightShortcut", true);
            var wasOpen = logo.IsChecked;
            Shortcut();
            await Settle();
            check(wasOpen != logo.IsChecked, "the optional insight shortcut toggles the same drawer as the logo");
            await set("EnableContextCommand", true);
            check(Local(), "an exact local command leases both the keyboard and primary button actions");
            model.ChatInputAreaText = "/context browse";
            await Settle();
            if (Local()) input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter,
                KeyModifiers = input.SendKeyMode == Everywhere.Chat.ChatSendKeyMode.CtrlEnter ? KeyModifiers.Control : KeyModifiers.None });
            await Settle();
            check(Restored() && logo.IsChecked == true && string.IsNullOrEmpty(model.ChatInputAreaText) &&
                chat.GetVisualDescendants().OfType<ComboBox>().Any(box => box.IsEffectivelyVisible && AutomationProperties.GetAutomationId(box) == "ContextInsight.BrowserRequest"),
                "the host submit key opens the requested inspector tab and restores the native commands");
            model.ChatInputAreaText = "/context";
            await Settle();
            if (Local() && button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), chat) is { } point)
            {
                chat.MouseMove(point); chat.MouseDown(point, MouseButton.Left); chat.MouseUp(point, MouseButton.Left);
                chat.MouseMove(new Point(430, 120));
            }
            await Settle();
            check(Restored() && string.IsNullOrEmpty(model.ChatInputAreaText) && data.BranchRevision == revision,
                "the primary button opens local context without adding a chat message");
            model.ChatInputAreaText = "/context is a literal in this example";
            await Settle();
            check(Restored(), "ordinary text starting with a command is never intercepted");
            model.ChatInputAreaText = "/context";
            await Settle();
            using (input.SetValue(ChatInputArea.LeadingContentProperty, new Border(), BindingPriority.Animation))
                check(Restored(), "a draft with a strategy keeps its original submit behavior");
            using (input.SetValue(ChatInputArea.ChatAttachmentItemsSourceProperty,
                [new Everywhere.Chat.TextAttachment(new DirectLocaleKey("test"), "fixture")], BindingPriority.Animation))
                check(Restored(), "an attachment prevents a plain command from consuming the draft");
            model.ChatInputAreaText = string.Empty;
            await Settle();
            using (button.SetValue(ContentControl.ContentProperty, new Border(), BindingPriority.Animation))
            {
                model.ChatInputAreaText = "/context";
                await Settle();
                check(ReferenceEquals(native, input.Command) && ReferenceEquals(button.Command, send) && button.Content is Border,
                    "a modified composer button is left entirely to the other mod");
            }
            await set("EnableContextCommand", false);
            check(Restored() && model.ChatInputAreaText == "/context", "disabling local commands preserves the draft and restores button content");
        }
        finally
        {
            model.ChatInputAreaText = draft;
            await set("EnableInsightShortcut", false);
            await set("EnableContextCommand", false);
        }
    }
}
