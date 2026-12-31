using System.Reflection;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;
using Everywhere.I18N;
using Everywhere.Statistics;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Proof;

internal static class SubagentChecks
{
    private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Run(TokenCounter counter, Action<bool, string> check)
    {
        var analyzer = new ConversationAnalyzer(counter, _ => ContextUsageSnapshot.NotMeasured with
            { ModelId = "selected-child-only", TotalTokenCount = 777, ContextLimit = 8000 });
        using var parent = new ChatData();
        var question = parent.StartTurn(new UserChatMessage("First task", []));
        var spawn = new AssistantChatMessage();
        var first = parent.Append(spawn);
        var child = NewChild(first);
        typeof(ChatData).GetMethod("AttachSubagent", Internal)!.Invoke(parent, [child]);
        var initial = Reply(child, "initial report", 100);
        Manage(spawn, "spawn", child, initial, "first request", $"agentId: {child.Metadata.Id:D}\ninitial report");
        var prompt = parent.StartTurn(new UserChatMessage("Continue", []));
        var follow = new AssistantChatMessage();
        var second = parent.Append(follow);
        var extra = Reply(child, "second report", 160);
        Manage(follow, "continue", child, extra, "second request", "The tool call 'manage_subagent' moved to background execution (job_id: bg-1). Wait.");
        var background = new BackgroundJobNotificationChatMessage("bg-1", "manage_subagent", "Research", true,
            $"agentId: {child.Metadata.Id:D}\nsecond report");
        parent.Append(background);
        var stop = new AssistantChatMessage();
        parent.Append(stop);
        Manage(stop, "stop", child, null, "", "Subagent is not running.");
        var full = analyzer.Analyze(parent, PrefixContent.None);
        var reports = full.Items.Where(i => i.Kind == ItemKind.AgentReport).ToArray();
        check(full.Agents is [{ Turns: 2, Steps: 2, Input: 260, Report: "second report", Brief: "second request", LastWindow: 777,
                Partial: false, Running: false, Failed: false }] && full.ChildIds.SequenceEqual([child.Metadata.Id]) &&
            full.Events.Count(e => e.Kind == EventKind.Subagent) == 3,
            "spawn, continuation and stop share one persistent agent with one complete accounting of its child turns");
        check(reports.Length == 2 && reports.Last().Load?.Invoke()?.Text == background.ToString() &&
            full.Agents.Single().ReportTokens == reports.Sum(i => i.Tokens) && full.Current[Cat.AgentResults] == reports.Sum(i => (long)i.Tokens) &&
            full.Items.Count(i => i.Kind == ItemKind.ToolResult) == 2 && full.Events.Count(e => e.Kind == EventKind.BackgroundJob) == 1,
            "only direct reports and settled background replies enter agent results, not handoff receipts or stop notices");
        check(full.CountsOnly().Agents is [{ Brief: "", Report: "" } redacted] && redacted.Title != child.Metadata.Topic &&
            Enumerable.Range(0, full.Head + 1).All(i => full.ItemsAt(i).Sum(t => (long)t.Tokens) == full.MixAt(i).Total),
            "reusable agent reports obey content privacy and every historical prompt still reconciles");

        // A child may have a newer UI selection on another device or on a sibling parent branch.
        var alternative = new AssistantChatMessage();
        parent.Append(prompt, alternative);
        Manage(alternative, "stop", child, null, "", "No activity.");
        var reduced = analyzer.Analyze(parent, PrefixContent.None);
        check(reduced.Agents is [{ Turns: 1, Input: 100, LastWindow: null, Model: null, Report: "initial report" }] &&
            child.SelectedNodes[^1] == extra && reduced.Agents.Single().Context.Total < full.Agents.Single().Context.Total,
            "switching the parent to a sibling excludes the child's unrelated tail and live reading without changing the execution path");
        var history = Scenario.Snapshot(full).History! with
        {
            Requests = [Request(initial.Id, 120), Request(extra.Id, 250), Request(null, 500)]
        };
        var firstBranch = UsageReconciliation.Match(reduced, history, null, out _);
        var secondBranch = UsageReconciliation.Match(full, history, null, out _);
        check(firstBranch.Agents is [{ RecordedTokens: 120, Requests: 1 }] && secondBranch.Agents is [{ RecordedTokens: 370, Requests: 2 }] &&
            firstBranch.Billed.Total == 870 && secondBranch.Billed.Total == 870,
            "child cards include only matching branch nodes while the session ledger retains every billed request once");
        parent.SelectChild(prompt, second);
        check(analyzer.Analyze(parent, PrefixContent.None).Agents is [{ Turns: 2, Report: "second report" }],
            "returning to the continuation restores its latest report");
        parent.Append(question, new AssistantChatMessage());
        check(analyzer.Analyze(parent, PrefixContent.None).Agents.IsEmpty,
            "a branch before spawn has no agent or child reports");
        parent.SelectChild(question, first);
        var finalCall = new AssistantChatMessage();
        parent.StartTurn(new UserChatMessage("Stop", []));
        parent.Append(finalCall);
        var canceled = Reply(child, "", 0, canceled: true);
        Manage(finalCall, "continue", child, canceled, "canceled", new ToolContentResult
            { IsError = true, Blocks = [new ToolContentBlock.Text("Stopped")] });
        check(analyzer.Analyze(parent, PrefixContent.None).Agents is [{ Canceled: true, Report: "" }],
            "a stopped follow-up does not inherit the previous invocation's successful answer");

        RequestInsight Request(Guid? node, long total) => new(node, "linked-model", DateTimeOffset.UtcNow,
            new(total - 10, 5, 10, 2, total, 0.2))
        {
            InvocationId = Guid.NewGuid(), OriginChatId = child.Metadata.Id,
            Purpose = StatisticsModelInvocationPurpose.SubagentResponse, Succeeded = true
        };
    }

    private static ChatData NewChild(ChatMessageNode owner) => (ChatData)typeof(ChatData)
        .GetMethod("NewSubagent", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [Tr.Of("资料核对", "Research"), owner.Id])!;

    private static ChatMessageNode Reply(ChatData child, string text, int input, bool canceled = false)
    {
        child.StartTurn(new UserChatMessage("Task", []));
        var answer = new AssistantChatMessage { FinishedAt = DateTimeOffset.UtcNow.AddSeconds(1), IsCanceled = canceled };
        if (text.Length > 0) answer.AddSpan(new AssistantChatMessageTextSpan(text));
        answer.UsageDetails.InputTokenCount = input;
        answer.UsageDetails.OutputTokenCount = input > 0 ? 20 : 0;
        return child.Append(answer);
    }

    private static void Manage(AssistantChatMessage owner, string action, ChatData child, ChatMessageNode? assistant, string prompt, object result)
    {
        const string tool = "manage_subagent", plugin = "builtin.essential";
        var args = new Dictionary<string, object?> { ["action"] = action, ["prompt"] = prompt };
        if (action == "spawn") args["title"] = child.Metadata.Topic;
        else args["agentId"] = child.Metadata.Id;
        var id = Guid.NewGuid().ToString("N");
        var call = new FunctionCallChatMessage(TablerIconKind.Robot, new DirectLocaleKey("Task"));
        call.AddCall(new ToolCallRecord(tool, plugin, id, args));
        if (assistant is not null)
        {
            var reference = typeof(ChatPluginDisplayBlock).Assembly.GetType("Everywhere.Chat.Plugins.ChatPluginSubagentReferenceBlock", true)!;
            call.DisplaySink.Add((ChatPluginDisplayBlock)Activator.CreateInstance(reference, child.Metadata.Id, assistant.Turn!.Id)!);
        }
        call.AddResult(new ToolResultRecord(tool, plugin, id, result));
        call.FinishedAt = DateTimeOffset.UtcNow;
        owner.AddSpan(new AssistantChatMessageFunctionCallSpan(call));
        owner.FinishedAt = DateTimeOffset.UtcNow;
    }
}
