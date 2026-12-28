using System.Security;
using Everywhere.AI;
using Everywhere.Chat;
using Everywhere.Harness;

namespace Posyra.ContextInsight.Core;

/// <summary>Non-sensitive request properties that affect which history blocks the host can replay.</summary>
internal sealed record RequestFormat(string? Dialect, bool? AcceptsImages = null, bool? IncludesReasoning = null,
    bool SupportsResultBlocks = false)
{
    public static readonly RequestFormat Unknown = new(Dialect: null);

    public static RequestFormat From(Assistant? assistant)
    {
        if (assistant is null) return Unknown;
        var configuration = assistant.Configuration;
        var dialect = configuration.Schema switch
        {
            ModelProviderSchema.OpenAI => "openai",
            ModelProviderSchema.OpenAIResponses => "openai-responses",
            ModelProviderSchema.Anthropic => "anthropic",
            ModelProviderSchema.Google => "gemini",
            ModelProviderSchema.GoogleInteractions => "gemini-interactions",
            ModelProviderSchema.Mistral => "mistral",
            ModelProviderSchema.Ollama => "ollama",
            _ => null
        };
        return new(dialect, configuration.InputModalities.SupportsImage,
            assistant.EffectiveSchemaOptions is OpenAIOptions options ? options.IncludeReasoningContent : null,
            dialect is "openai-responses" or "anthropic" or "gemini-interactions");
    }
}

/// <summary>Only visible text and presence flags cross the reasoning projection boundary.</summary>
internal readonly record struct ReasoningProjection(bool IsReplayable, bool IsProtected, bool IsReadable)
{
    public static ReasoningProjection Read(AssistantChatMessageReasoningSpan span, RequestFormat format, string? model = null)
    {
        var metadata = span.Metadata;
        var isRedacted = metadata.TryGetValue(ReasoningMetadata.IsRedactedKey, out var redacted) && redacted is true;
        var hasLegacy = metadata.TryGetValue("ProtectedData", out var old) && old is string { Length: > 0 };
        var hasSignature = hasLegacy || metadata.TryGetValue(ReasoningMetadata.ProtectedDataKey, out var value) && value is string { Length: > 0 };
        var hasProtection = isRedacted || hasSignature ||
            metadata.TryGetValue(ReasoningMetadata.GeminiStepKey, out var step) && step is not null;
        var source = metadata.TryGetValue(ReasoningMetadata.DialectKey, out var dialect) ? dialect as string : null;
        source ??= hasLegacy ? "anthropic" : null;
        var isReadable = !isRedacted && span.ReasoningMarkdownBuilder.Length > 0;
        var target = format.Dialect;
        if (target == "anthropic" && model?.Contains("claude", StringComparison.OrdinalIgnoreCase) == true && !hasSignature)
            return new(false, hasProtection, isReadable);
        if (target == "openai" && format.IncludesReasoning == false) return new(false, hasProtection, isReadable);
        if (target is not null && !string.Equals(source, target, StringComparison.Ordinal))
        {
            // Only plain-text adapters accept a foreign, non-redacted summary. A signature is never text.
            var canForwardSummary = isReadable && target is "openai" or "mistral" or "ollama";
            return new(canForwardSummary, hasProtection && !canForwardSummary, isReadable);
        }
        return new(hasProtection || isReadable, hasProtection, isReadable);
    }
}

internal static class PromptProjection
{
    // The official host compiles multiline attachment templates with native line endings.
    // A universal mod is built once, so choose the separators at runtime without rewriting the payload.
    public static string FileReference(FileAttachment file) => string.Join(Environment.NewLine,
        $"<Attachment type=\"file\" name=\"{SecurityElement.Escape(Path.GetFileName(file.FilePath))}\" " +
        $"path=\"{SecurityElement.Escape(file.FilePath)}\" mimeType=\"{SecurityElement.Escape(file.MimeType)}\" " +
        $"description=\"{SecurityElement.Escape(file.Description)}\">",
        "File reference only. Use the relevant tool to inspect it if needed.", "</Attachment>");

    public static string Attachment(ChatAttachment attachment) => attachment switch
    {
        TextSelectionAttachment selection => string.Join(Environment.NewLine,
            $"<Attachment type=\"text-selection\"{(selection.IsTextIncomplete ? " incomplete=\"true\"" : "")}>",
            "<Text>", selection.Text, "</Text>", "<AssociatedElement>",
            selection.Content?.ToString() ?? "omitted due to duplicate", "</AssociatedElement>", "</Attachment>"),
        VisualElementAttachment visual => string.Join(Environment.NewLine,
            "<Attachment type=\"visual-element\">", visual.Content?.ToString() ?? "omitted due to duplicate", "</Attachment>"),
        TextAttachment text => string.Join(Environment.NewLine, "<Attachment type=\"text\">", text.Text, "</Attachment>"),
        ModAttachment mod when !string.IsNullOrWhiteSpace(mod.FallbackPrompt) => string.Join(Environment.NewLine,
            $"<Attachment type=\"{SecurityElement.Escape(mod.TypeId)}\">", mod.FallbackPrompt, "</Attachment>"),
        FileAttachment file => FileReference(file),
        _ => string.Empty
    };

    public static string MissingResult(string? id)
    {
        return $"Error: No result found for function call ID '{id}'. " +
            "The tool may have been interrupted before returning (for example due to an error, cancellation, or host restart), " +
            "so partial side effects may already exist. Verify state before retrying.";
    }
}
