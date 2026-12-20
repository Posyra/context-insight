using Avalonia;
using Avalonia.Markup.Xaml.Styling;

namespace Posyra.ContextInsight.Proof;

/// <summary>Installs the chat window's control themes into a headless application. Generated from the earlier acceptance fixture.</summary>
internal static class ChatThemes
{
    public static void Install(Application app)
    {
        var baseUri = new Uri("avares://Everywhere.Core/App.axaml");
        // Testing beta.5 already installs the shared chat control themes.
        foreach (var item in new[] { "Chat/ChatPluginUserInterfaceHost", "Chat/ChatSubagentView", "Controls/GlowBorder" })
            app.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri) { Source = new Uri($"avares://Everywhere.Core/Views/{item}.axaml") });
        foreach (var item in new[] { "avares://LiveMarkdown.Avalonia/Styles.axaml", "avares://Everywhere.Core/Assets/AvaloniaEditStyles.axaml",
            "avares://Everywhere.Core/Views/Controls/PromptTemplateTextBlock.axaml" })
            app.Styles.Add(new StyleInclude(baseUri) { Source = new Uri(item) });
    }
}
