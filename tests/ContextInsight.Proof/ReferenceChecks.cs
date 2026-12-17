using System.Runtime.CompilerServices;
using System.Text.Json;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;
using Everywhere.I18N;
using Everywhere.Terminal;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Proof;

internal static class ReferenceChecks
{
    private const string FilePlugin = "builtin.file_system";
    private const string First = "mcp.01234567-0000-7000-8000-000000000001";
    private const string Second = "mcp.01234567-0000-7000-8000-000000000002";
    private const string Skipped = "Skipped because the user sent a steering message.";
    private const string Denied = "Tool execution was denied by approval. Reason: test";

    public static void Run(TokenCounter counter, Action<bool, string> check)
    {
        using var chat = new ChatData();
        var analyzer = new ConversationAnalyzer(counter);
        CheckTerminalReads(analyzer, check);
        var prefix = Scenario.Prefix() with
        {
            McpServerNames = new Dictionary<string, string> { [First] = "Renamed", [Second] = "Docs", ["mcp.unused"] = "Unused" }
        };
        var start = chat.StartTurn(new UserChatMessage("Mention a SKILL.md and mcp__query without using either.", []));
        check(analyzer.Analyze(chat, prefix).References == ActivityReferences.Empty,
            "mentions, advertised skills, configured servers and tool declarations do not count as references");

        var reply = new AssistantChatMessage();
        var file = Call("read_file", FilePlugin, "instructions", "SKILL.md");
        file.DisplaySink.Add(new ChatPluginFileReferencesDisplayBlock(new ChatPluginFileReference("/skills/release/SKILL.md")));
        Add(reply, file);
        Add(reply, Call("read_file", FilePlugin, "part two", "file:///skills/release/SKILL.md"));
        Add(reply, Call("read_file", FilePlugin, "instructions", JsonSerializer.SerializeToElement(@"C:\skills\release\SKILL.md")));
        Add(reply, Call("read_file", FilePlugin, "resource", "/skills/release/references/guide.md"));
        Add(reply, Call("read_file", FilePlugin, Denied, "/skills/denied/SKILL.md"));
        Add(reply, Call("read_file", FilePlugin, Skipped, "/skills/skipped/SKILL.md"));
        Add(reply, Call("read_file", FilePlugin, Error(), "/skills/failed/SKILL.md"));
        Add(reply, Call("read_file", FilePlugin, null, "/skills/pending/SKILL.md"));
        Add(reply, Call("read_file", "mod.example", "custom", "/skills/other/SKILL.md"));
        Add(reply, Call("execute_in_terminal", "builtin.terminal", "ok", "/skills/unused/SKILL.md"));

        var parallel = new AssistantChatMessageFunctionCallSpan(Call("mcp__query", First, "ok", server: "Docs"));
        parallel.Add(Call("mcp__query_1", Second, Error()));
        reply.AddSpan(parallel);
        Add(reply, Call("mcp__query", First, "ok"));
        Add(reply, Call("mcp__list__all", null, "ok", resultPlugin: First));
        Add(reply, Call("mcp__lookup", Second, null));
        Add(reply, Call("mcp__unknown", null, "old result"));
        Add(reply, Call("mcp__not_found", null, "not found", error: true));
        Add(reply, Call("mcp__ignored", "mcp.denied", Denied));
        Add(reply, Call("mcp__ignored", "mcp.skipped", Skipped));
        Add(reply, Call("mod__lookup", "mod.docs", "ok"));
        Add(reply, Call("mcp__local", "builtin.example", "ok"));
        var answer = chat.Append(reply);
        var analysis = analyzer.Analyze(chat, prefix);
        var references = analysis.References;
        check(references is { SkillCount: 2, SkillLoads: 3 } && references.Skills.All(g => g.Name == "release") &&
            references.Skills.Single(g => g.Source == "/skills/release/SKILL.md").Uses.Select(u => u.Step).SequenceEqual([0, 1]) &&
            analysis.Events.Count(e => e.Kind == EventKind.SkillLoad) == analysis.SkillLoads &&
            analysis.Items.Count(i => i.Kind == ItemKind.SkillLoad) == analysis.SkillLoads,
            "group repeated skill reads by resolved path across file URIs and Windows paths, excluding failures, denials and resources");
        var docs = references.Servers.Single(g => g.Source == First);
        var other = references.Servers.Single(g => g.Source == Second);
        check(references is { ServerCount: 2, McpCalls: 6, UnassignedCalls: 1 } && docs.Name == "Docs" && other.Name == "Docs" &&
            docs.Uses.Select(u => u.Tool).SequenceEqual(["query", "query", "list__all"]) && docs.Uses[0].Step == other.Uses[0].Step &&
            other.Uses.Select(u => u.Ok).SequenceEqual([false, null]) && references.Unassigned.Single().Tool == "unknown",
            "MCP calls use stable plugin keys, saved titles and result fallback, separating aliases, errors, pending and unattributed calls");
        check(analysis.ToolCalls == analysis.Items.Count(i => i.Kind == ItemKind.ToolCall) &&
            Enumerable.Range(0, analysis.Head + 1).All(i => analysis.MixAt(i).Total == analysis.ItemsAt(i).Sum(item => (long)item.Tokens)),
            "reference grouping leaves the full tool log and each request total intact");
        var masked = SessionProjection.Build(analysis, null, null, false, default).Analysis.References;
        check(masked is { SkillCount: 2, SkillLoads: 3, ServerCount: 2, McpCalls: 6, UnassignedCalls: 1 } &&
            masked.Skills.IsEmpty && masked.Servers.IsEmpty && masked.Unassigned.IsEmpty && references.Skills.Length == 2,
            "privacy projection drops every reference label, identifier, path and drill-down while preserving counts");

        var compact = new ContextCompressionChatMessage(answer.Id, "test", ContextCompressionTrigger.Manual, 1000, 1000);
        compact.Complete("summary", false, DateTimeOffset.UtcNow);
        chat.Append(compact);
        chat.StartTurn(new UserChatMessage("continue", []));
        var next = new AssistantChatMessage();
        Add(next, Call("read_file", "mcp.archive", "ok", "/wrong/SKILL.md"));
        chat.Append(next);
        var replay = analyzer.Analyze(chat, PrefixContent.None);
        check(replay.References is { SkillLoads: 3, ServerCount: 3, McpCalls: 7 } &&
            replay.References.Servers.First().Name == "archive" && replay.References.Servers.Single(g => g.Source == First).Name == "Docs" &&
            replay.References.Servers.Single(g => g.Source == Second).Name.EndsWith("00000002", StringComparison.Ordinal) &&
            replay.ItemsAt(replay.Head).All(i => i.Kind != ItemKind.SkillLoad),
            "a cold replay keeps pre-compaction references and historical MCP labels without treating a remote read_file as a local skill");
        var sibling = chat.Append(start, new AssistantChatMessage());
        var alternate = analyzer.Analyze(chat, prefix);
        chat.SelectChild(start, answer);
        check(sibling != answer && alternate.References == ActivityReferences.Empty && analyzer.Analyze(chat, prefix).References.McpCalls == 7,
            "changing the selected branch removes and restores only that branch's references without double counting");
    }

    // Recreate the durable display block without a PTY or an actual command invocation.
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern ChatPluginTerminalDisplayBlock TerminalBlock(ShellType shell, string command, DateTimeOffset createdAt);

    private static void CheckTerminalReads(ConversationAnalyzer analyzer, Action<bool, string> check)
    {
        using var chat = new ChatData();
        chat.StartTurn(new UserChatMessage("Read the guide", []));
        var reply = new AssistantChatMessage();
        Add(reply, Call("read_file", FilePlugin, "instructions", "/skills/release/SKILL.md"));
        Run("/bin/cat -- '/skills/release/SKILL.md'", ShellType.Zsh);
        Run(@"Get-Content -LiteralPath 'C:\Program Files\skills\review\SKILL.md' -Raw", ShellType.PowerShell);
        Run("cat /skills/missing/SKILL.md", exit: 1);
        Run("cat /skills/incomplete/SKILL.md", exit: null);
        Run("cat /skills/stopped/SKILL.md", canceled: true);
        Run("cat /skills/mismatch/SKILL.md", recorded: "true");
        Run("cat /skills/hidden/SKILL.md | head");
        Run("echo /skills/other/SKILL.md");
        Run("cat /skills/$name/SKILL.md");
        Run("cat /skills/*/SKILL.md");
        Run("cat /skills/other/SKILL.md; true");
        Run("cat /skills/multi/SKILL.md /skills/second/SKILL.md");
        Run("cat /skills/other/NO_SKILL.md");
        chat.Append(reply);
        var a = analyzer.Analyze(chat, PrefixContent.None);
        check(a.References is { SkillCount: 2, SkillLoads: 3 } && a.References.Skills[0] is { Name: "review", Uses: [{ Tool: "Get-Content" }] } &&
            a.References.Skills[1].Uses.Select(u => u.Tool).SequenceEqual([null, "cat"]) && a.Files.Length == 2,
            "only completed, successful single-file cat and Get-Content commands with literal paths add skill references");
        check(a.Events.Count(e => e.Kind == EventKind.SkillLoad && e.TokenDelta is null) == 2 &&
            a.Current[Cat.Skills] == a.Items.Single(i => i.Kind == ItemKind.SkillLoad).Tokens &&
            a.Commands.Length == 13 && a.Current.Total == a.ItemsAt(a.Head).Sum(i => (long)i.Tokens),
            "terminal reads remain in command history and their output is never charged to skills a second time");

        void Run(string command, ShellType shell = ShellType.Bash, int? exit = 0, bool canceled = false, string? recorded = null)
        {
            var call = new FunctionCallChatMessage(TablerIconKind.Terminal2, new DirectLocaleKey("Terminal"));
            call.AddCall(new ToolCallRecord("execute_in_terminal", "builtin.terminal", "test", new Dictionary<string, object?> { ["command"] = command }));
            var block = TerminalBlock(shell, recorded ?? command, call.CreatedAt);
            block.Complete(exit, isCancelled: canceled);
            call.DisplaySink.Add(block);
            call.AddResult(new ToolResultRecord("execute_in_terminal", "builtin.terminal", "test", "output"));
            Add(reply, call);
        }
    }

    private static ToolContentResult Error() => new() { IsError = true, Blocks = [new ToolContentBlock.Text("failed")] };

    private static void Add(AssistantChatMessage reply, FunctionCallChatMessage group) =>
        reply.AddSpan(new AssistantChatMessageFunctionCallSpan(group));

    private static FunctionCallChatMessage Call(string name, string? plugin, object? result, object? path = null,
        string? server = null, string? resultPlugin = null, bool error = false)
    {
        var tool = new DirectLocaleKey(name);
        var group = new FunctionCallChatMessage(TablerIconKind.Tool,
            server is null ? tool : new AggregateDynamicLocaleKey([new DirectLocaleKey(server), tool], " / ")) { IsBusy = result is null };
        var id = Guid.NewGuid().ToString("N");
        group.AddCall(new ToolCallRecord(name, plugin, id, new Dictionary<string, object?> { ["path"] = path }));
        if (result is not null) group.AddResult(new ToolResultRecord(name, resultPlugin ?? plugin, id, result));
        if (error) group.ErrorMessageKey = new DirectLocaleKey("error");
        return group;
    }
}
