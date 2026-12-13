using System.Security;
using System.Text.Json;
using Everywhere.Chat;
using Everywhere.Harness;
using Everywhere.Prompting.Documents;

namespace Posyra.ContextInsight.Core;

/// <summary>Replays text blocks without resolving managed files or reading a remote image.</summary>
internal static class ToolProjection
{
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
                ToolContentResult rich => Blocks(rich, record.Files, format, workingDirectory),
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

    private static string Blocks(ToolContentResult rich, ToolResultFile[] files, RequestFormat format, string? workingDirectory)
    {
        var lines = new List<string>();
        foreach (var block in rich.Blocks)
        {
            switch (block)
            {
                case ToolContentBlock.Text text: lines.Add(text.Value); break;
                case ToolContentBlock.Json json: lines.Add(json.Value.GetRawText()); break;
                case ToolContentBlock.SpillOutput spill: lines.Add(ToolOutputWriter.FormatSpillBlock(spill, workingDirectory)); break;
                case ToolContentBlock.Uri uri when !RemoteImage(uri, format): lines.Add(uri.Address); break;
                case ToolContentBlock.File file when (uint)file.Index < (uint)files.Length:
                    var attachment = files[file.Index].Attachment;
                    if (!attachment.IsImage) lines.Add($"Tool attachment: {attachment.MimeType}");
                    else if (!format.SupportsResultBlocks && !string.IsNullOrEmpty(attachment.FilePath))
                        lines.Add("See the accompanying tool image.");
                    break;
            }
        }
        // StructuredContent and protocol metadata are alternatives or transport-only fields.
        if (rich.IsError is true && !format.SupportsResultBlocks) lines.Add("The tool reported an error.");
        return string.Join('\n', lines);
    }

    private static bool RemoteImage(ToolContentBlock.Uri uri, RequestFormat format) =>
        format.SupportsResultBlocks && format.AcceptsImages == true && uri.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true &&
        Uri.TryCreate(uri.Address, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps;

    /// <summary>Yield even unavailable files so later occurrence indexes match the host's offload records.</summary>
    public static IEnumerable<PromptImage> Images(ToolResultRecord record, RequestFormat format)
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
                foreach (var block in rich.Blocks)
                {
                    if (block is ToolContentBlock.File file && (uint)file.Index < (uint)record.Files.Length && record.Files[file.Index].Attachment is { IsImage: true } image)
                        yield return new(Tr.Of("工具图像", "Tool image"), image, record.CallId, Inline: format.SupportsResultBlocks || string.IsNullOrEmpty(image.FilePath));
                    if (block is ToolContentBlock.Uri uri && RemoteImage(uri, format))
                        yield return new(Tr.Of("远程图像", "Remote image"), null, record.CallId, Inline: true, Remote: uri);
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
