using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Everywhere.AI;
using Everywhere.Chat;
using Everywhere.Modding.Testing;
using Everywhere.Views;

namespace Posyra.ContextInsight.Proof;

/// <summary>Exercise the packaged mod against the real assistant selection and policy controls.</summary>
internal static class AssistantChecks
{
    public static async Task RunAsync(IModTestContext host, ChatWindow chat, Action<bool, string> check)
    {
        using var services = HostViewServices.Install(host);
        var vm = chat.ViewModel;
        var models = vm.Settings.Model;
        var saved = models.SelectedCustomAssistantId;
        var primary = Assistant("Primary", 71, 100_000);
        var alternate = Assistant("Alternate", 53, 150_000);
        var draft = vm.ChatContextManager.CreateChat(isTemporary: true);
        try
        {
            models.CustomAssistants.Add(primary);
            models.CustomAssistants.Add(alternate);
            vm.SelectedCustomAssistant = primary;
            await Wait(() => Budget() == "100k");
            check(Budget() == "100k" && models.SelectedCustomAssistant == primary,
                "blank chat budget follows the effective assistant and its default context limit");
            await draft.DispatchAsync(() => draft.Data.StartTurn(new UserChatMessage("Synthetic assistant settings", [])));
            vm.SelectedCustomAssistant = alternate;
            await Wait(() => draft.Data.Metadata.CustomAssistantId == alternate.Id);
            var inspector = chat.GetVisualDescendants().OfType<Border>().Single(b => Id(b, "Sidebar"));
            var health = inspector.GetVisualDescendants().OfType<Border>().Single(b => b.Focusable && AutomationProperties.GetName(b) is "诊断" or "Health");
            Activate(health);
            await Wait(() => Within<Border>("PolicyEditor") is not null);
            Activate(Within<Border>("PolicyEditor")!);
            await Wait(() => Threshold()?.Value == 53);
            check(Threshold()?.Value == 53 && vm.SelectedCustomAssistant == alternate && models.SelectedCustomAssistant == primary,
                "the selected conversation's assistant supplies the policy when its model matches the global default");
            var oldApply = Within<Button>("ApplyPolicy")!;
            Threshold()!.Value = 55;
            vm.SelectedCustomAssistant = primary;
            await Wait(() => Threshold()?.Value == 71);
            oldApply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(Threshold()?.Value == 71 && primary.ContextCompressionThreshold == 71 && alternate.ContextCompressionThreshold == 53,
                "an expanded policy editor follows an assistant switch and a detached Apply button cannot edit either policy");
            vm.SelectedCustomAssistant = alternate;
            await Wait(() => Threshold()?.Value == 53 && draft.Data.Metadata.CustomAssistantId == alternate.Id);
            Threshold()!.Value = 66;
            Within<Button>("ApplyPolicy")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(alternate.ContextCompressionThreshold == 66 && primary.ContextCompressionThreshold == 71 && models.SelectedCustomAssistant == primary,
                "a policy change updates only the conversation's effective assistant and preserves the global selection");
            models.CustomAssistants.Remove(alternate);
            await Wait(() => Threshold()?.Value == 71);
            check(Threshold()?.Value == 71 && vm.SelectedCustomAssistant == primary,
                "deleting a conversation-specific assistant refreshes the open policy editor with the host fallback");
            Activate(Within<Border>("PolicyEditor")!);
            Activate(inspector.GetVisualDescendants().OfType<Border>().Single(b => b.Focusable && AutomationProperties.GetName(b) is "概览" or "Overview"));

            T? Within<T>(string id) where T : Control => inspector.GetVisualDescendants().OfType<T>().SingleOrDefault(item => Id(item, id));
            NumericUpDown? Threshold() => Within<NumericUpDown>("PolicyThreshold");
        }
        finally
        {
            models.CustomAssistants.Remove(alternate);
            models.CustomAssistants.Remove(primary);
            models.SelectedCustomAssistantId = saved;
            await host.DrainUIAsync();
        }

        async Task Wait(Func<bool> done)
        {
            for (var i = 0; i < 65; i++)
            {
                await host.DrainUIAsync();
                if (done()) return;
                await Task.Delay(30);
            }
        }
        string? Budget() => chat.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => b.Name == "ContextInsightStart")?
            .GetVisualDescendants().OfType<TextBlock>().LastOrDefault(t => t.IsEffectivelyVisible)?.Text;
        static bool Id(Control control, string id) => AutomationProperties.GetAutomationId(control) == "ContextInsight." + id;
        static void Activate(Control control) => control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        static CustomAssistant Assistant(string name, int threshold, int limit) => new()
        {
            Name = name, ContextCompressionThreshold = threshold,
            Configuration = new AdvancedAssistantConfiguration
            {
                Schema = ModelProviderSchema.OpenAI, Endpoint = "https://example.invalid/v1", ModelId = "example-shared",
                ContextLimit = limit, InputModalities = Modalities.Text
            }
        };
    }
}
