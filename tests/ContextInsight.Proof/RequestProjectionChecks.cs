using System.Reflection;
using System.Text.Json;
using Everywhere.AI;
using Everywhere.Chat;
using Everywhere.Harness;
using Everywhere.I18N;
using Everywhere.StrategyEngine;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;
using AI = Microsoft.Extensions.AI;

namespace Posyra.ContextInsight.Proof;

/// <summary>Compare replayed content to the installed host's public request builder without calling a provider.</summary>
internal static class RequestProjectionChecks
{
    public static async Task RunAsync(TokenCounter counter, Action<bool, string> check)
    {
        using var chat = new ChatData();
        var renderer = new Renderer();
        var assembler = new ConversationAnalyzer(counter);
        using var selection = new TextSelectionAttachment("first\nsecond\r\nthird", isTextIncomplete: true);
        var file = new FileAttachment(new DirectLocaleKey("file"), "notes & examples.txt", string.Empty, "text/plain", "A < B");
        var snapshot = new ModAttachment(new DirectLocaleKey("source"), "sample:a&b", TablerIconKind.File,
            payloadJson: "{\"private\":1234}", fallbackPrompt: "Visible snapshot\r\nonly");
        var opaque = new ModAttachment(new DirectLocaleKey("empty"), "sample:opaque", TablerIconKind.File,
            payloadJson: "{\"private\":5678}", fallbackPrompt: "  ");
        var request = new UserStrategyChatMessage("Question", [new TextAttachment(new DirectLocaleKey("test"), "Hello & world"), selection, file, snapshot, opaque],
            new Strategy { Id = "proof", NameKey = new DirectLocaleKey("test"), Body = "Rewrite the input" });
        var user = chat.StartTurn(request);
        var reply = new AssistantChatMessage();
        var image = new FileAttachment(new DirectLocaleKey("test"), "preview & image.png", string.Empty, "image/png");
        var preview = new ViewImageItem.Success("original.png", image, 800, 480, 1600, 960);
        var view = new ToolResultRecord("view_image", "tools", "v1", new ViewImageFunctionResult([preview, preview]));
        var parallel = Calls(view);
        parallel.Add(Function(new ToolResultRecord("get_file_info", "tools", "info", "metadata")));
        reply.AddSpan(parallel);
        using var document = JsonDocument.Parse("{\"v\":42}");
        var rich = new ToolContentResult
        {
            IsError = true,
            Blocks = [new ToolContentBlock.Text("one"), new ToolContentBlock.Json(document.RootElement),
                new ToolContentBlock.Uri("https://example.invalid/preview.png", "image/png"),
                new ToolContentBlock.File(0), new ToolContentBlock.File(1),
                new ToolContentBlock.SpillOutput("out.txt", "preview", "first", "last", 4500, 4200, ToolOutputRetentionMode.HeadAndTail)]
        };
        var result = new ToolResultRecord("query_visual", "tools", "rich", rich)
            { Files = [new ToolResultFile("mock", "text/plain"), new ToolResultFile("missing", "image/png")] };
        reply.AddSpan(Calls(result));
        reply.AddSpan(Calls(new ToolResultRecord("run_subagent", "tools", "sub", "Child report")));
        reply.AddSpan(Calls(new ToolResultRecord("read_file", "tools", "skill-resource", "example"), "skills/proof/examples/demo.txt"));
        reply.AddSpan(Calls(new ToolResultRecord("read_file", "tools", "skill", "instructions"), @"C:\skills\proof\SKILL.md"));
        reply.AddSpan(new AssistantChatMessageTextSpan("Done."));
        reply.FinishedAt = DateTimeOffset.UtcNow;
        var answer = chat.Append(reply);
        var format = new RequestFormat("openai", false, false);
        var prefix = new PrefixContent(PrefixSource.Observed, "system", [], Model: "gpt-4o", Format: format)
        {
            RenderedStrategies = new Dictionary<Guid, string> { [user.Id] = Renderer.Head }, Reminders = ["Remember the selection."]
        };
        var offline = assembler.Analyze(chat, prefix);
        var host = await ChatHistoryBuilder.CaptureModelInputAsync(renderer, "system", [request, reply], Modalities.Text, null,
            targetDialect: "openai");
        var promptTexts = host.History.SelectMany(m => m.Contents.OfType<AI.TextContent>()).Select(t => t.Text).ToArray();
        var projectedUser = string.Concat(offline.Items.Where(i => i.NodeId == user.Id && i.Kind is ItemKind.Strategy or ItemKind.UserText)
            .Select(i => i.Load?.Invoke()?.Text));
        check(promptTexts.Contains(projectedUser) && projectedUser == Renderer.Head + "Question",
            "strategy injection and user text match the rendered request");
        var attachments = offline.Items.Where(i => i.NodeId == user.Id &&
            i.Kind is ItemKind.Attachment or ItemKind.ModAttachment).Select(i => i.Load?.Invoke()?.Text).OfType<string>().ToArray();
        check(attachments.Length == 4 && attachments.SequenceEqual(promptTexts.Where(t => t.StartsWith("<Attachment ", StringComparison.Ordinal))) &&
            attachments[0].Contains("Hello & world") && attachments[1].Contains(selection.Text, StringComparison.Ordinal),
            "text, mixed-newline selection and file wrappers match the host byte for byte");
        var descriptions = offline.Items.Where(i => i.Kind == ItemKind.ImageReference).Take(2).Select(i => i.Load?.Invoke()?.Text).ToArray();
        check(descriptions.Length == 2 && descriptions.SequenceEqual(promptTexts.Where(t => t.StartsWith("<Image ", StringComparison.Ordinal))),
            "each image reference matches the native host on the target platform");
        var modItems = offline.Items.Where(i => i.Kind == ItemKind.ModAttachment).ToArray();
        check(offline.Coverage.ModAttachments == 2 && modItems.Length == 2 && modItems.All(i => !i.Measured) &&
            modItems[0].Tokens == TokenCounter.Count(attachments[3]) && attachments[3].Contains("sample:a&amp;b") &&
            attachments[3].Contains("Visible snapshot\r\nonly") && modItems[1].Tokens == 0 && modItems[1].Load is null &&
            attachments.All(t => !t.Contains("private")), "mod attachments count only the host fallback, never opaque payloads or header text");
        check(offline.Items.Count(i => i.Kind == ItemKind.AttachmentFrame) == 2 && offline.Current[Cat.Media] == 0 && offline.Current[Cat.Attachments] > 0 &&
            offline.Current[Cat.Reminders] == TokenCounter.Count(prefix.Reminders[0]) && offline.Current[Cat.AgentResults] == TokenCounter.Count("Child report") + 4,
            "one wrapper per tool span, text-only image references, reminders and subagent reports are separate");
        check(offline.SkillLoads == 1 && offline.Files.Any(f => f.Name == "SKILL.md"), "skill resource reads do not inflate skill loads and Windows paths work on Unix");
        var actual = host.History.SelectMany(m => m.Contents.OfType<AI.FunctionResultContent>()).Single(f => f.CallId == "rich").Result?.ToString();
        var projection = ToolProjection.Text(result, format, null);
        check(actual == projection.Replace("Tool attachment: text/plain\n", "Tool attachment: text/plain\nTool image unavailable on this device.\n") &&
            projection.Split("{\"v\":42}").Length == 2, "mixed tool blocks match provider text without duplicating protocol data");
        var blockFormat = format with { AcceptsImages = true, SupportsResultBlocks = true };
        await CheckMcpReferencesAsync(assembler, renderer, prefix with { Format = blockFormat }, check);
        await CheckNotificationsAsync(assembler, renderer, prefix, check);
        var withImages = assembler.Analyze(chat, prefix with { Format = blockFormat });
        var projected = ToolProjection.Text(result, blockFormat, "workspace");
        check(!projected.Contains("https:") && !projected.Contains("The tool reported an error") && projected.Contains(Path.Combine("workspace", "out.txt")) &&
            withImages.Coverage.Images == 3 && withImages.Items.Count(i => i.Kind == ItemKind.ImageCaption) == 2,
            "native tool blocks omit transport-only fields and preserve image occurrence order");
        chat.Append(new ChatImageOffloadMessage([new(answer.Id, 0, 0), new(answer.Id, 1, 0)], DateTimeOffset.UtcNow));
        var pruned = assembler.Analyze(chat, prefix with { Format = blockFormat });
        var retained = pruned.ItemsAt(pruned.Head).ToArray();
        check(retained.Count(i => i.Kind == ItemKind.Image) == 1 && retained.Any(i => i.Kind == ItemKind.ImageReference &&
                i.Load?.Invoke()?.Text.Contains("Image omitted to fit") == true) && retained.Any(i => i.Kind == ItemKind.ImageReference &&
                i.Load?.Invoke()?.Text == "https://example.invalid/preview.png") && pruned.Current.Total == retained.Sum(i => (long)i.Tokens) &&
            pruned.Events.Single(e => e.Kind == EventKind.Prune).TokenDelta == pruned.Current.Total - withImages.Current.Total,
            "offload replaces only the selected pixels and captions with the right omission text or URL");
        var cycle = retained.Where(i => i.NodeId == answer.Id && i.Key.StartsWith($"{answer.Id:N}.0.", StringComparison.Ordinal)).ToArray();
        check(cycle.Select(i => i.Kind).SequenceEqual([ItemKind.ToolCall, ItemKind.ToolCall, ItemKind.ToolResult, ItemKind.ToolResult,
            ItemKind.AttachmentFrame, ItemKind.ImageReference, ItemKind.ImageCaption, ItemKind.Image, ItemKind.AttachmentFrame]) &&
            cycle[4].Load!()!.Text.StartsWith("<Extra", StringComparison.Ordinal) && cycle[^1].Load!()!.Text.StartsWith("</Extra", StringComparison.Ordinal),
            "parallel calls precede all results and omission captions remain inside the host attachment envelope");
        var checkpoint = new ContextCompressionChatMessage(user.Id, "test", ContextCompressionTrigger.Manual, 500, 1000);
        checkpoint.Complete("summary", false, DateTimeOffset.UtcNow);
        chat.Append(checkpoint);
        var after = assembler.Analyze(chat, prefix with { Format = blockFormat, ContextLimit = 1000 });
        var ordered = after.ItemsAt(after.Head).ToArray();
        check(ordered[0].Kind == ItemKind.PromptSection && ordered[1].Kind == ItemKind.RetainedUser && ordered[2].Kind == ItemKind.Summary &&
            ordered[3].Kind == ItemKind.ToolCall && ordered[^1].Kind == ItemKind.RuntimeReminder &&
            ordered.Sum(i => (long)i.Tokens) == after.Current.Total,
            "the summary follows retained instructions and precedes its live suffix, with reminders last");
        var unsigned = new AssistantChatMessageReasoningSpan("visible")
            { Metadata = MetadataDictionary.Empty.SetItem(ReasoningMetadata.DialectKey, "anthropic") };
        check(!ReasoningProjection.Read(unsigned, new("anthropic"), "claude-sonnet-4-5").IsReplayable &&
            ReasoningProjection.Read(unsigned, new("anthropic"), "other").IsReplayable, "Claude filters unsigned thoughts while compatible third-party routes retain them");
        check(Cats.All.All(c => Tr.Name(c) != c.ToString() && Palette.Of(c).A > 0) && Cats.All.Length == Cats.Count,
            "every category has a localized label and color");
    }

    private static async Task CheckNotificationsAsync(ConversationAnalyzer analyzer, Renderer renderer, PrefixContent prefix, Action<bool, string> check)
    {
        using var data = new ChatData();
        var question = new UserChatMessage("Check", []);
        data.StartTurn(question);
        const string url = "https://example.invalid/report.png";
        var result = new ToolResultRecord("lookup", "mcp.docs", "b1", new ToolContentResult
        {
            Blocks = [new ToolContentBlock.Text("</background-job>"), new ToolContentBlock.File(0),
                new ToolContentBlock.File(1), new ToolContentBlock.File(2), new ToolContentBlock.Uri(url, "image/png")], IsError = true
        }) { Files = [new ToolResultFile("notes", "text/plain"), new ToolResultFile("pending", "image/png"), new ToolResultFile("local", "image/png")] };
        result.Files[2].Attachment.FilePath = "synced.png";
        static BackgroundJobNotificationChatMessage Wake(string id, ToolResultRecord record)
        {
            var job = new BackgroundJobNotificationChatMessage(id, "lookup", "Report & notes", false, "portable preview", "Error <background-job/>");
            typeof(BackgroundJobNotificationChatMessage).GetProperty("ResultRecord", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(job, record);
            return job;
        }
        var mcp = Wake("bg-1", result);
        var native = Wake("bg-2", result with { PluginName = "builtin.essential" });
        data.Append(mcp);
        var answer = data.Append(native);
        var actual = await ChatHistoryBuilder.CaptureModelInputAsync(renderer, "", [question, mcp, native], Modalities.Text, null);
        var notices = analyzer.Analyze(data, prefix).Items.Where(i => i.Kind == ItemKind.Notice).Select(i => i.Load!()!.Text).ToArray();
        check(notices.Length == 2 && notices.SequenceEqual(actual.History.TakeLast(2).Select(m => m.Text)) &&
            notices[0].Contains("Image (image/png, view_image): synced.png") && notices[1].Contains("Tool image omitted.") &&
            notices.All(t => t.Contains("Error &lt;background-job/>\n&lt;/background-job>\nTool attachment: text/plain\nTool image unavailable on this device.")),
            "settled background results preserve the native escaped body, MCP references and unavailable notices byte for byte");

        // Both local files are now absent, so capture only the remote URI without any network or disk access.
        result.Files[2].Attachment.FilePath = "";
        var visual = prefix with { Format = prefix.Format! with { AcceptsImages = true } };
        var host = await ChatHistoryBuilder.CaptureModelInputAsync(renderer, "", [question, mcp, native], Modalities.Text | Modalities.Image,
            null, supportsToolResultBlocks: false);
        var measured = analyzer.Analyze(data, visual);
        check(host.SentImages.SequenceEqual([new ChatImageOccurrence(answer.Id, 0, 2)]) && measured.Coverage.Images == 1 &&
            measured.Items.Single(i => i.Kind == ItemKind.Image).NodeId == answer.Id &&
            measured.Items.Count(i => i.Kind == ItemKind.Notice && i.Load!()!.Text.Contains(url)) == 1 &&
            measured.CountsOnly().Items.All(i => i.Load is null),
            "background images use the user message format on text-only tool connectors and keep MCP links private in counts-only mode");
        data.Append(new ChatImageOffloadMessage(host.SentImages.ToArray(), DateTimeOffset.UtcNow));
        var pruned = analyzer.Analyze(data, visual);
        check(pruned.Coverage.OffloadedImages == 1 && pruned.ItemsAt(pruned.Head).Single(i => i.Kind == ItemKind.ImageReference).Load!()!.Text == url &&
            pruned.ItemsAt(pruned.Head).Sum(i => (long)i.Tokens) == pruned.Current.Total,
            "background image pruning restores the original URL in the correct notification and reconciles the prompt");
    }

    private static async Task CheckMcpReferencesAsync(ConversationAnalyzer analyzer, Renderer renderer, PrefixContent prefix, Action<bool, string> check)
    {
        using var data = new ChatData();
        var question = new UserChatMessage("Preview", []);
        data.StartTurn(question);
        var reply = new AssistantChatMessage();
        const string remote = "https://example.invalid/reference.png";
        var file = new ToolResultFile("local", "image/png");
        var mcp = new ToolResultRecord("lookup", "mcp.docs", "m1", new ToolContentResult
        {
            Blocks = [new ToolContentBlock.Text("first"), new ToolContentBlock.Text(""), new ToolContentBlock.Uri(remote, "image/png"),
                new ToolContentBlock.File(0), new ToolContentBlock.File(1), new ToolContentBlock.Text("last")]
        }) { Files = [file, new ToolResultFile("missing", "image/png")] };
        var span = Calls(mcp);
        span.Add(Function(new ToolResultRecord("native", "builtin.essential", "n1", new ToolContentResult
            { Blocks = [new ToolContentBlock.Uri("https://example.invalid/native.png", "image/png")] })));
        reply.AddSpan(span);
        reply.FinishedAt = DateTimeOffset.UtcNow;
        var answer = data.Append(reply);
        var missing = analyzer.Analyze(data, prefix);
        file.Attachment.FilePath = "synced.png";
        var host = await ChatHistoryBuilder.CaptureModelInputAsync(renderer, "", [question, reply], Modalities.Text | Modalities.Image,
            null, supportsToolResultBlocks: true);
        var hostRefs = host.History.SelectMany(m => m.Contents.OfType<AI.FunctionResultContent>()).Single(r => r.CallId == "m1");
        var text = string.Join('\n', ((IEnumerable<AI.AIContent>)hostRefs.Result!).OfType<AI.TextContent>().Select(t => t.Text));
        var restored = analyzer.Analyze(data, prefix);
        var item = restored.Items.Single(i => i.Kind == ItemKind.ToolResult && i.Title == "lookup");
        check(text == $"first\n{remote}\nImage (image/png, view_image): synced.png\nTool image unavailable on this device.\nlast" &&
            item.Load?.Invoke()?.Text == text && item.Tokens == TokenCounter.Count(text) + 4 &&
            item.Tokens != missing.Items.Single(i => i.Key == item.Key).Tokens && restored.Coverage.Images == 1 &&
            host.SentImages.SequenceEqual([new ChatImageOccurrence(answer.Id, 0, 3)]),
            "MCP images remain link or view_image references after a sync, reserving the native image index without charging pixels");
        check(ToolProjection.Text(mcp with { PluginName = "mcp" }, prefix.Format!, null) == text &&
            ToolProjection.Text(mcp with { PluginName = null, FunctionName = "mcp__legacy" }, new("openai", false), null) == text,
            "legacy MCP result identifiers retain exactly the same image references on text-only connectors");
        data.Append(new ChatImageOffloadMessage(host.SentImages.ToArray(), DateTimeOffset.UtcNow));
        var pruned = analyzer.Analyze(data, prefix);
        check(pruned.Coverage.OffloadedImages == 1 && !pruned.ItemsAt(pruned.Head).Any(i => i.Kind == ItemKind.Image) &&
            pruned.ItemsAt(pruned.Head).Single(i => i.Key == item.Key).Tokens == item.Tokens,
            "old offload positions remove native pixels while retaining all MCP text references");
    }

    private static AssistantChatMessageFunctionCallSpan Calls(ToolResultRecord result, string? path = null) => new(Function(result, path));

    private static FunctionCallChatMessage Function(ToolResultRecord result, string? path = null)
    {
        var call = new FunctionCallChatMessage(TablerIconKind.Tool, new DirectLocaleKey("tool"));
        call.AddCall(new ToolCallRecord(result.FunctionName!, result.PluginName!, result.CallId!,
            path is null ? new Dictionary<string, object?>() : new Dictionary<string, object?> { ["path"] = path }));
        call.AddResult(result);
        call.FinishedAt = DateTimeOffset.UtcNow;
        return call;
    }

    private sealed class Renderer : IPromptRenderer
    {
        public const string Head = "Resolved instructions\n<UserRequestStart>\n";
        public string RenderSystemPrompt(string prompt) => prompt;
        public string RenderStrategyUserPrompt(string strategyBody, string? userInput, PreprocessorResult? preprocessorResult) => Head + userInput;
    }
}
