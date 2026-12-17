using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Everywhere.Chat;
using Everywhere.Modding.Testing;
using Everywhere.Views;
using Microsoft.Extensions.AI;

namespace Posyra.ContextInsight.Proof;

internal static class BubbleChecks
{
    private const string Channel = "posyra.context-insight/surface/v1";
    private static (Control view, IDisposable lease)? Get(ChatWindow chat, string target)
    {
        (Control, IDisposable)? result = null;
        WeakReferenceMessenger.Default.Send(Tuple.Create(chat, target,
            new Action<Control, IDisposable>((control, lifetime) => result = (control, lifetime))), Channel);
        return result;
    }

    public static async Task RunAsync(IModTestContext host, ChatWindow chat, Action<bool, string> check)
    {
        check(Get(chat, "command:/context") is null && Get(chat, "other") is null, "the bridge rejects unknown pages and disabled local commands");
        var (meter, stopMeter) = Get(chat, "meter")!.Value;
        var (details, stopPage) = Get(chat, "timeline")!.Value;
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { details, meter } };
        Grid.SetRow(meter, 1);
        var bubble = new Window { Width = 338, Height = 425, Content = grid };
        chat.Hide();
        bubble.Show();
        await host.DrainUIAsync();
        bubble.UpdateLayout();
        var percent = meter.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "ContextInsightBubblePercent");
        check(percent.Text == "8.9%" && details is { Bounds.Width: > 240 and <= 338 } &&
            details.GetVisualDescendants().OfType<ScrollViewer>().Any(), "a 338px bubble mounts the live ring and the real scrollable sidebar page");
        async Task SelectTab(string zh, string en)
        {
            var tab = details.GetVisualDescendants().OfType<Border>().Single(c => c.Focusable &&
                (AutomationProperties.GetName(c) == zh || AutomationProperties.GetName(c) == en));
            tab.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await host.DrainUIAsync();
            bubble.UpdateLayout();
        }
        await SelectTab("活动", "Activity");
        await SelectTab("引用", "References");
        var names = details.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => AutomationProperties.GetAutomationId(t) == "ContextInsight.ReferenceName").Select(t => t.Text).ToArray();
        check(names.Contains("code-review") && names.Contains("GitHub") && names.Contains("Docs"),
            "the packaged bubble shows skill and MCP references while its parent chat is hidden");
        var current = chat.ViewModel.ChatContextManager.Current;
        async Task Report(int input)
        {
            var usage = new ChatUsageDetails();
            usage.Update(new Microsoft.Extensions.AI.ChatResponse(new Microsoft.Extensions.AI.ChatMessage(ChatRole.Assistant, "ok"))
                { Usage = new UsageDetails { InputTokenCount = input, CachedInputTokenCount = 15_900, OutputTokenCount = 620, TotalTokenCount = input + 620 } });
            await current.ReportContextUsageAsync(usage, Scenario.Model, 200_000);
        }
        await Report(39_380);
        for (var i = 0; i < 40 && percent.Text != "20%"; i++) { await Task.Delay(75); await host.DrainUIAsync(); }
        check(percent.Text == "20%" && !chat.IsVisible, "live usage changes while the full chat is hidden");
        await Report(17_100);
        grid.Children.Clear();
        stopPage.Dispose(); stopMeter.Dispose(); stopMeter.Dispose();
        check(details is Border { Child: null } && meter is Border { Child: null }, "both bubble leases detach and release their contents independently");
        bubble.Content = null;
        bubble.Close();
        chat.Show();
        await host.DrainUIAsync();
    }
}
