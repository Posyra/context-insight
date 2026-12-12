using Avalonia;
using Avalonia.Markup.Xaml.Styling;

namespace Posyra.ContextInsight.Proof;

/// <summary>Installs the chat window's control themes into a headless application. Generated from the earlier acceptance fixture.</summary>
internal static class ChatThemes
{
    public static void Install(Application app)
    {
        var baseUri = new Uri("avares://Everywhere.Core/App.axaml");
        foreach (var item in new[] { "Chat/ActivityMarker", "Chat/ChatActionBubble", "Chat/ChatActivityPreviewPresenter", "Chat/ChatAttachmentItemsControl",
            "Chat/ChatAssistantPromptSelector", "Chat/ChatCustomAssistantSelector", "Chat/ToolApprovalSelector", "Chat/SoftwareUpdateButton", "Chat/ChatInputArea",
            "Chat/ChatMessageControl", "Chat/ChatMessageItemsControl", "Chat/ChatPluginDisplayBlockPresenter", "Chat/ChatPluginUserInterfaceHost", "Chat/ChatPresentationRowPresenter",
            "Chat/ChatSubagentView", "Chat/ChatTextEditor", "Controls/ConditionalContentControl", "Controls/KeyboardShortcutLabel", "Controls/GlowBorder", "Controls/Evy", "Controls/IconPresenter" })
            app.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri) { Source = new Uri($"avares://Everywhere.Core/Views/{item}.axaml") });
        foreach (var item in new[] { "avares://LiveMarkdown.Avalonia/Styles.axaml", "avares://Everywhere.Core/Assets/AvaloniaEditStyles.axaml",
            "avares://Everywhere.Core/Views/Chat/ChatMessageOperationPanel.axaml", "avares://Everywhere.Core/Views/Controls/PromptTemplateTextBlock.axaml" })
            app.Styles.Add(new StyleInclude(baseUri) { Source = new Uri(item) });
    }
}
