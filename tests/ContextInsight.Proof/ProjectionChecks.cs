using Everywhere.Chat;
using Everywhere.Harness;
using Everywhere.I18N;
using Posyra.ContextInsight.Core;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Proof;

internal static class ProjectionChecks
{
    public static void Run(TokenCounter counter, Action<bool, string> check)
    {
        var analyzer = new ConversationAnalyzer(counter);
        using (var stopped = new ChatData())
        {
            stopped.StartTurn(new UserChatMessage("stop", []));
            var partial = new AssistantChatMessage { IsCanceled = true, FinishedAt = DateTimeOffset.UtcNow.AddSeconds(1) };
            partial.AddSpan(new AssistantChatMessageTextSpan("first"));
            stopped.Append(partial);
            stopped.StartTurn(new UserChatMessage("continue", []));
            var success = new AssistantChatMessage { FinishedAt = DateTimeOffset.UtcNow.AddSeconds(2) };
            success.AddSpan(new AssistantChatMessageTextSpan("second"));
            stopped.Append(success);
            var branch = analyzer.Analyze(stopped, PrefixContent.None);
            check(branch.Steps.Length == 2 && branch.Steps[0].Flags.Contains(EventKind.Canceled) &&
                !branch.Steps[1].Flags.Contains(EventKind.Canceled) && branch.Events.Single(e => e.Kind == EventKind.Canceled).Step == 0,
                "a stopped partial reply flags its own span, never the next turn");
        }
        var format = new RequestFormat("openai-responses", true, true, true);
        var prefix = new PrefixContent(PrefixSource.Stored, null, [], 320, 240, 2, "gpt-4o", ContextLimit: 8192, SkillTokens: 99, Format: format);
        using var chat = new ChatData();
        var file = new FileAttachment(new DirectLocaleKey("image"), "demo.png", "", "image/png");
        chat.StartTurn(new UserChatMessage("Question", [file]));
        var answer = new AssistantChatMessage();
        var metadata = MetadataDictionary.Empty.SetItem(ReasoningMetadata.DialectKey, format.Dialect)
            .SetItem(ReasoningMetadata.ProtectedDataKey, "never-serialize-or-tokenize-this");
        answer.AddSpan(new AssistantChatMessageReasoningSpan { Metadata = metadata });
        answer.AddSpan(new AssistantChatMessageReasoningSpan("visible summary") { Metadata = metadata });
        answer.AddSpan(new AssistantChatMessageReasoningSpan("must not display")
            { Metadata = metadata.SetItem(ReasoningMetadata.IsRedactedKey, true) });
        var group = new FunctionCallChatMessage(TablerIconKind.Tool, new DirectLocaleKey("tool"));
        group.AddCall(new ToolCallRecord("view_image", "builtin.essential", "a", new Dictionary<string, object?> { ["paths"] = new[] { "demo.png" } }));
        group.AddResult(new ToolResultRecord("view_image", "builtin.essential", "a",
            new ViewImageFunctionResult([new ViewImageItem.Success("demo.png", file, 1024, 1024, null, null)])));
        group.FinishedAt = DateTimeOffset.UtcNow;
        answer.AddSpan(new AssistantChatMessageFunctionCallSpan(group));
        answer.AddSpan(new AssistantChatMessageTextSpan("done"));
        answer.FinishedAt = DateTimeOffset.UtcNow;
        var node = chat.Append(answer);
        var first = analyzer.Analyze(chat, prefix);
        check(first.Current[Cat.System] == 320 && first.Current[Cat.Skills] == 99 && first.Current[Cat.Tools] == 240,
            "restored system, skill catalog and tool counts stay separate");
        check(first.Coverage.ProtectedBlocks == 3 && first.Current[Cat.Reasoning] == TokenCounter.Count("visible summary") &&
            first.Items.Where(i => i.IsProtected).Count(i => i.Load is not null) == 1 &&
            first.Items.Where(i => i.IsProtected).All(i => i.Load?.Invoke()?.Text is null or "visible summary"),
            "redacted and protected reasoning never exposes or tokenizes private data");
        check(first.Coverage.Images == 1 && first.Items.Count(i => i.Kind == ItemKind.ImageReference) == 1 &&
            first.Current[Cat.Media] == 765 && first.Steps[0].Context[Cat.Media] == 0, "image references differ from image blocks and retain occurrence boundaries");
        var other = analyzer.Analyze(chat, prefix with { Format = new("anthropic") });
        check(other.Current[Cat.Reasoning] == 0 && other.Coverage.OmittedReasoning == 3 && other.Steps[0].OutReasoning > 0,
            "foreign protected reasoning is excluded from replay but preserves generated usage");
        var plain = analyzer.Analyze(chat, prefix with { Format = new("openai", IncludesReasoning: true) });
        check(plain.Current[Cat.Reasoning] == TokenCounter.Count("visible summary") && plain.Coverage.ProtectedBlocks == 0,
            "plain-text dialects retain only readable foreign summaries");
        chat.Append(new ChatImageOffloadMessage([new(node.Id, 3, 0)], DateTimeOffset.UtcNow));
        var offloaded = analyzer.Analyze(chat, prefix);
        check(offloaded.Current[Cat.Media] == 0 && offloaded.Steps[^1].Context[Cat.Media] == 765 && offloaded.Coverage.OffloadedImages == 1,
            "image offload only affects later requests");
        check(ImageEstimate.Tokens("unknown", 1024, 1024) is null && ImageEstimate.Tokens("gpt-4o", null, 480) is null &&
            ImageEstimate.Tokens("gemini-2.5-flash", 768, 769) == 516 && ImageEstimate.Tokens("claude-sonnet-4-5", 1024, 1024) == 1369,
            "image formulas apply only to supported models and known dimensions");
        check(ImageEstimate.Tokens("Qwen/Qwen4-35B-A3B", 1024, 1024) == 1026 &&
            ImageEstimate.Tokens("qwen4-35b-a3b", 4096, 4096) == 2502 && ImageEstimate.Tokens("qwen3-vl-plus", 1, 201) is null &&
            ImageEstimate.Tokens("qwen2.5-vl", 280, 280) == 102, "Qwen merged patches respect area, aspect and boundary tokens");
        check(ImageEstimate.Tokens("claude-sonnet-4-5", 1920, 1080) == 1560 && ImageEstimate.Tokens("claude-opus-4-7", 1920, 1080) == 2691 &&
            ImageEstimate.Tokens("claude-fable-5", 3840, 2160) == 4784 && ImageEstimate.Tokens("claude-3-5-sonnet", 1920, 1080) == 1560,
            "standard and high-resolution Claude limits follow the model version");
        check(ImageEstimate.Tokens("gpt-5.4", 2048, 2048) == 3000 && ImageEstimate.Tokens("gpt-4.1-mini-2025-04-14", 1024, 1024) == 1659 &&
            ImageEstimate.Tokens("gpt-6-astra", 6000, 6000) is null && ImageEstimate.Tokens("gemini-3-pro-preview", 1024, 1024) == 1120,
            "model snapshots, patch budgets and default Gemini resolution retain distinct estimates");
        var limited = analyzer.Analyze(Scenario.Build(), Scenario.Prefix() with { MaxContextRounds = 0 });
        check(limited.Coverage.RoundLimited && Enumerable.Range(0, limited.Head + 1).All(i =>
            limited.ItemsAt(i).Sum(item => (long)item.Tokens) == limited.MixAt(i).Total && limited.ItemsAt(i).All(item =>
                item.NodeId is null || item.Kind is ItemKind.Summary or ItemKind.RetainedUser || item.Turn == limited.Steps[Math.Min(i, limited.Head - 1)].Turn)),
            "round limits and compression are applied at every historical step");
        using var truncated = new ChatData();
        var longRequest = Scenario.Lorem(600);
        var user = truncated.StartTurn(new UserChatMessage(longRequest, []));
        var summary = new ContextCompressionChatMessage(user.Id, "test", ContextCompressionTrigger.Manual, 500, 1000);
        summary.Complete("summary", false, DateTimeOffset.UtcNow);
        truncated.Append(summary);
        var replay = analyzer.Analyze(truncated, prefix with { ContextLimit = 1000 });
        var retained = replay.ItemsAt(replay.Head).Single(i => i.Kind == ItemKind.RetainedUser);
        var visible = retained.Load?.Invoke()?.Text;
        check(visible?.Length < longRequest.Length && retained.Tokens == TokenCounter.Count(visible) &&
            replay.Events.Single(e => e.Kind == EventKind.Compaction).TokenDelta == replay.Current.Total - 659 - TokenCounter.Count(longRequest),
            "truncated retention shows exactly the replayed text and reconciles the compaction delta");
        var source = new object();
        check(counter.CountText(source, "aaaaaaaa") != counter.CountText(source, "1#2#3#4#"), "equal-length edits invalidate cached token counts");
        var sections = ConversationAnalyzer.Run_SplitPrompt("preamble\n<open>\nkeep me\n<skills size=\"2\">list</skills>\nafter");
        check(sections.Count == 3 && sections[0].Text.Contains("keep me") && sections[1].Name == "skills", "unclosed prompt markup cannot swallow unstructured text");
    }
}
