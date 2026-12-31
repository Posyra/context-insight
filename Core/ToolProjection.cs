using System.Reflection;
using System.Security;
using System.Text.Json;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;
using Everywhere.Prompting.Documents;

namespace Posyra.ContextInsight.Core;

/// <summary>Replays text blocks without resolving managed files or reading a remote image.</summary>
internal static class ToolProjection
{
    // The host exposes the portable notification preview, but its saved rich result is internal.
    // Read only that record. Never fetch a running job's transient delta or resolve a file path.
    private static readonly PropertyInfo? SavedResult = typeof(BackgroundJobNotificationChatMessage)
        .GetProperty("ResultRecord", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    public static (string Text, IEnumerable<PromptImage?> Images) Notification(
        BackgroundJobNotificationChatMessage job, RequestFormat format, string? workingDirectory)
    {
        if (SavedResult?.GetValue(job) is not ToolResultRecord record) return (job.ToString(), []);
        if (record.Result is not ToolContentResult rich)
            return (job.ToString(), record.Result is ViewImageFunctionResult or VisualAttachmentFunctionResult ? Images(record, format) : []);

        // Completions are one user message. Even connectors with plain tool results can receive
        // inline images here. Include unavailable/omitted notices inside the escaped body once.
        var inline = format with { SupportsResultBlocks = true };
        var body = Blocks(rich, record, inline, workingDirectory, job);
        var text = new BackgroundJobNotificationChatMessage(job.JobId, job.ToolName, job.Label,
            job.IsSuccess, body, null, job.CreatedAt).ToString();
        return (text, inline.AcceptsImages == false ? [] : Images(record, inline).Select(image => image?.Missing == true ? null : image));
    }

    public static string Text(ToolResultRecord record, RequestFormat format, string? workingDirectory)
    {
        try
        {
            var modelValue = record.Result is ChatFunctionResult structured ? structured.Value : record.Result;
            return modelValue switch
            {
                null => string.Empty,
                string s => s,
                PromptNode node => node.ToString(),
                ToolContentResult rich => Blocks(rich, record, format, workingDirectory),
                FileAttachment file => PromptProjection.FileReference(file),
                // A direct non-file attachment also has a separate, wrapped user content block.
                ChatAttachment attachment => attachment.ToString() ?? string.Empty,
                JsonElement { ValueKind: JsonValueKind.Undefined } => string.Empty,
                JsonElement json => json.GetRawText(),
                System.Collections.IEnumerable list => TokenCounter.JsonValue(list),
                _ => modelValue.ToString() ?? string.Empty
            };
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException) { return string.Empty; }
    }

    // Follow ToolResultRecord.IsMcp for wire projection, including legacy records with no server ID.
    // Activity attribution is deliberately stricter: a wire prefix alone cannot identify a server.
    private static bool ReferencesOnly(ToolResultRecord record) =>
        record.PluginName == "mcp" || record.PluginName?.StartsWith("mcp.", StringComparison.Ordinal) == true ||
        record.FunctionName?.StartsWith(McpChatPluginSnapshot.NamespacePrefix, StringComparison.Ordinal) == true;

    private static string Blocks(ToolContentResult rich, ToolResultRecord record, RequestFormat format, string? workingDirectory,
        BackgroundJobNotificationChatMessage? job = null)
    {
        var files = record.Files;
        var referencesOnly = ReferencesOnly(record);
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(job?.ErrorMessage)) lines.Add(job.ErrorMessage);
        foreach (var block in rich.Blocks)
        {
            switch (block)
            {
                case ToolContentBlock.Text { Value.Length: > 0 } text: lines.Add(text.Value); break;
                case ToolContentBlock.Json json: lines.Add(json.Value.GetRawText()); break;
                case ToolContentBlock.SpillOutput spill: lines.Add(ToolOutputWriter.FormatSpillBlock(spill, workingDirectory)); break;
                case ToolContentBlock.Uri { Address.Length: > 0 } uri when referencesOnly || !RemoteImage(uri, format): lines.Add(uri.Address); break;
                case ToolContentBlock.File file when (uint)file.Index < (uint)files.Length:
                    var attachment = files[file.Index].Attachment;
                    if (!attachment.IsImage) lines.Add($"Tool attachment: {attachment.MimeType}");
                    else if (referencesOnly) lines.Add(string.IsNullOrEmpty(attachment.FilePath)
                        ? "Tool image unavailable on this device."
                        : $"Image ({attachment.MimeType}, view_image): {attachment.FilePath}");
                    else if (job is not null && string.IsNullOrEmpty(attachment.FilePath)) lines.Add("Tool image unavailable on this device.");
                    else if (job is not null && format.AcceptsImages == false) lines.Add("Tool image omitted.");
                    else if (!format.SupportsResultBlocks && !string.IsNullOrEmpty(attachment.FilePath))
                        lines.Add("See the accompanying tool image.");
                    break;
            }
        }
        // The host materializes structured fallbacks at capture or legacy deserialization time.
        if (rich.IsError is true && !format.SupportsResultBlocks) lines.Add("The tool reported an error.");
        return string.Join('\n', lines);
    }

    private static bool RemoteImage(ToolContentBlock.Uri uri, RequestFormat format)
    {
        if (!format.SupportsResultBlocks || format.AcceptsImages != true ||
            uri.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true ||
            !Uri.TryCreate(uri.Address, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps) return false;
        // The native projection falls back to a link when the AI connector rejects a MIME type.
        try { _ = new Microsoft.Extensions.AI.UriContent(address, uri.MediaType); return true; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Null reserves an MCP occurrence for old offload records without counting an image.</summary>
    public static IEnumerable<PromptImage?> Images(ToolResultRecord record, RequestFormat format)
    {
        // The host unwraps structured results for rich blocks, but additional attachments
        // are selected from the persisted result itself.
        var result = record.Result is ChatFunctionResult { Value: ToolContentResult blocks } ? blocks : record.Result;
        switch (result)
        {
            case ViewImageFunctionResult views:
                foreach (var item in views.Items.OfType<ViewImageItem.Success>())
                    yield return new(item.Name, item.Preview, record.CallId, item);
                break;
            case VisualAttachmentFunctionResult { Content: { IsImage: true } shot }:
                yield return new(Tr.Of("界面截图", "Screenshot"), shot, record.CallId);
                break;
            case ToolContentResult rich:
                var referencesOnly = ReferencesOnly(record);
                foreach (var block in rich.Blocks)
                {
                    if (block is ToolContentBlock.File file && (uint)file.Index < (uint)record.Files.Length && record.Files[file.Index].Attachment is { IsImage: true } image)
                        yield return referencesOnly ? null : new(Tr.Of("工具图像", "Tool image"), image, record.CallId, Inline: format.SupportsResultBlocks || string.IsNullOrEmpty(image.FilePath));
                    if (block is ToolContentBlock.Uri uri && RemoteImage(uri, format))
                        yield return referencesOnly ? null : new(Tr.Of("远程图像", "Remote image"), null, record.CallId, Inline: true, Remote: uri);
                }
                break;
        }
    }
}

/// <summary>Image data and the descriptive text accompanying it have different lifetimes.</summary>
internal sealed record PromptImage(string Name, FileAttachment? File, string? CallId, ViewImageItem.Success? Preview = null,
    bool Inline = false, ToolContentBlock.Uri? Remote = null)
{
    public bool Missing => File is { FilePath.Length: 0 };
    public string Detail => Preview is { } v ? $"{v.Width}×{v.Height}" : File?.MimeType ?? Remote?.MediaType ?? string.Empty;

    public string? Caption(bool accepted, bool offloaded)
    {
        if (Remote is not null) return offloaded ? Remote.Address : null;
        if (Missing) return "Tool image unavailable on this device.";
        if (Inline || File is null) return !accepted || offloaded ? "Tool image omitted." : null;
        var size = Preview is { } p ? $" pixels=\"{p.Width}x{p.Height}\"" : string.Empty;
        var original = Preview is { OriginalWidth: { } w, OriginalHeight: { } h } ? $" originalPixels=\"{w}x{h}\"" : string.Empty;
        var source = Preview is { } view ? $" sourcePath=\"{SecurityElement.Escape(view.SourcePath)}\"" : string.Empty;
        var call = CallId is null ? string.Empty : $" callId=\"{SecurityElement.Escape(CallId)}\"";
        var status = !accepted ? "Image not provided: this model does not accept image input." : offloaded
            ? "Image omitted to fit the request. If needed, use view_image on the path, with fewer images or a smaller crop." : "Image follows.";
        return string.Join(Environment.NewLine,
            $"<Image path=\"{SecurityElement.Escape(File.FilePath)}\" mimeType=\"{SecurityElement.Escape(File.MimeType)}\"{source}{call}{size}{original}>",
            SecurityElement.Escape(status), "</Image>");
    }
}
