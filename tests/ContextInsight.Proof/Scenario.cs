using System.Collections.Immutable;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;
using Everywhere.I18N;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Proof;

/// <summary>A deterministic synthetic conversation that exercises every category, event and activity kind.</summary>
internal static class Scenario
{
    public const string Model = "demo-sonnet-4", Other = "demo-flash-2";

    public static PrefixContent Prefix()
    {
        var skills = "<skills>\n" + string.Join('\n', Enumerable.Range(1, 6).Select(i => $"- skill-{i}: Guidance for task family {i}. Read SKILL.md before use.")) + "\n</skills>";
        var system = "You are a helpful assistant named \"Everywhere\".\nYou assist users directly on their screens.\n\n<SystemInformation>\nOS: macOS 27\nLanguage: zh-Hans\n</SystemInformation>\n\n" +
            skills + "\n\n<FormatInstructions>\n" + Lorem(90) + "\n</FormatInstructions>\n\n<ToolCallingInstructions>\n" + Lorem(160) + "\n</ToolCallingInstructions>";
        string[] names = ["execute_in_terminal", "read_file", "apply_patch", "search_files", "search_file_content", "web_search", "web_extract", "run_subagent", "view_image",
            "manage_todo", "query_visual", "mod__describe_context", "mcp__search_issues", "mcp__list_pulls", "mcp__search_docs"];
        var tools = names.Select((n, i) => new ToolSchema(n, "Tool " + n + ". " + Lorem(18 + i * 7),
            "{\"type\":\"object\",\"properties\":{" + string.Join(',', Enumerable.Range(0, 2 + i % 5).Select(k => $"\"arg{k}\":{{\"type\":\"string\",\"description\":\"{Lorem(8)}\"}}")) + "}}")).ToArray();
        return new(PrefixSource.Observed, system, tools, Model: Model, ContextLimit: 200_000);
    }

    public static string Lorem(int words)
    {
        string[] bag = ["context", "window", "token", "request", "assistant", "tool", "result", "prompt", "cache", "turn", "step", "file", "patch", "build", "测试", "上下文", "压缩", "统计"];
        var random = new Random(words * 31 + 7);
        return string.Join(' ', Enumerable.Range(0, words).Select(_ => bag[random.Next(bag.Length)]));
    }

    private static FunctionCallChatMessage Call(string name, string plugin, Dictionary<string, object?> args, object? result, double seconds, bool error = false)
    {
        var message = new FunctionCallChatMessage(TablerIconKind.Tool, new DirectLocaleKey(name));
        var id = Guid.NewGuid().ToString("N");
        message.AddCall(new ToolCallRecord(name, plugin, id, args));
        message.AddResult(new ToolResultRecord(name, plugin, id, error ? new ToolContentResult { Blocks = [new ToolContentBlock.Text("Error: " + result)], IsError = true } : result));
        message.FinishedAt = message.CreatedAt.AddSeconds(seconds);
        return message;
    }

    public static ChatData Build(ChatData? target = null, bool useExampleAnswers = false)
    {
        var data = target ?? new ChatData();
        data.Metadata.Rename(Tr.Of("修复构建失败并重构统计模块", "Repair the build and update usage reports"));
        var random = new Random(20261212);
        string[] files = ["/Users/demo/app/src/Core/Analyzer.cs", "/Users/demo/app/src/Core/Model.cs", "/Users/demo/app/src/Ui/Charts/Donut.cs", "/Users/demo/app/README.md",
            "/Users/demo/app/tests/AnalyzerTests.cs", "/Users/demo/.everywhere/skills/release/SKILL.md", "/Users/demo/app/build.sh"];
        string[] commands = ["cd ~/app && dotnet build -c Release 2>&1 | tail -20", "git status --short; git diff --stat", "rg -n \"TODO\" src | head -40", "dotnet test --filter Analyzer",
            "ls -la src/Core && wc -l src/Core/*.cs", "FOO=1 ./build.sh Release", "python3 scripts/report.py > out.md"];
        string[] prompts = ["这个仓库构建失败了，帮我找出原因并修复。", "很好。顺便把统计模块重构一下，补上单元测试。", "查一下 tiktoken o200k 的官方说明，确认估算口径。",
            "把图表的动画做得更顺滑，然后跑一遍全部测试。", "最后生成一份变更说明。"];
        string[] examples =
        [
            "构建已恢复。空会话没有工具记录，原来的统计代码直接读取了列表的第一项。我补上了空列表处理，并增加了回归测试。",
            "我把用量汇总和界面渲染拆开了。现在可以单独测试计数逻辑，切换页面也能复用已经算好的结果。",
            "本地分词适合比较各部分的大小。同一段工具输出在不同模型上的实际开销可能不同，建议同时保留服务商上报和本地估算。",
            "图表会从上一次显示的数值平滑过渡到新值。关闭动画后，曲线与数字会直接更新。\n\n浅色、深色和窄窗口的布局检查均已通过。",
            "### 本次更新\n\n- 主页增加用量趋势和活跃日历，可以按日期找回会话。\n- 回复下方可展开本轮明细，查看每一步增长了多少。\n- 压缩后可以逐项比较保留、新增和移除的内容。"
        ];
        if (useExampleAnswers && !Tr.Chinese)
        {
            prompts = ["Find and fix the build failure.", "Separate the statistics from the UI and add tests.",
                "Check which tokenizer the model uses.", "Smooth out the charts and run the tests.", "Write the release notes."];
            examples =
            [
                "The build passes. New chats have no tool calls yet, so the summary now handles an empty list.",
                "The usage report can now be tested without a window. Changing tabs reuses the same totals.",
                "Local token counts help compare parts of a prompt. I kept the provider measurement alongside the estimate.",
                "The line chart now eases into its new values. With motion off, it updates immediately.\n\nThe light, dark and narrow layouts passed.",
                "### Release notes\n\n- Use the activity calendar on Home to open chats from a busy day.\n- Expand a reply to see how much each request added.\n- Compare added, retained and removed items after compaction."
            ];
        }
        ChatMessageNode? compactAnchor = null;
        for (var turn = 0; turn < prompts.Length; turn++)
        {
            IReadOnlyList<ChatAttachment> attachments = turn == 0 ? [new TextAttachment(new DirectLocaleKey("build.log"), Lorem(420))] : [];
            data.StartTurn(new UserChatMessage(prompts[turn], attachments));
            var assistant = new AssistantChatMessage();
            var clock = assistant.CreatedAt.AddSeconds(1.2);
            var steps = 3 + random.Next(5);
            for (var s = 0; s < steps; s++)
            {
                var think = new AssistantChatMessageReasoningSpan(Lorem(30 + random.Next(120))) { CreatedAt = clock };
                clock = clock.AddSeconds(1 + random.NextDouble() * 4); think.FinishedAt = clock;
                assistant.AddSpan(think);
                if (s == steps - 1)
                {
                    var words = 60 + random.Next(160);
                    var answer = new AssistantChatMessageTextSpan(useExampleAnswers ? examples[turn] : "已完成本轮任务。" + Lorem(words)) { CreatedAt = clock };
                    clock = clock.AddSeconds(2 + random.NextDouble() * 5); answer.FinishedAt = clock;
                    assistant.AddSpan(answer);
                    break;
                }
                var pick = (turn * 7 + s * 3 + random.Next(3)) % 9;
                var file = files[random.Next(files.Length)];
                var seconds = 0.2 + random.NextDouble() * (pick == 1 ? 18 : 2.5);
                var call = pick switch
                {
                    0 or 5 => Call("read_file", "builtin.file_system", new() { ["path"] = pick == 5 ? files[5] : file }, Lorem(300 + random.Next(2600)), seconds),
                    1 => Call("execute_in_terminal", "builtin.terminal", new() { ["description"] = Tr.Of("运行构建并查看结果", "Build and check the result"), ["command"] = commands[random.Next(commands.Length)] }, Lorem(120 + random.Next(900)), seconds, random.Next(6) == 0),
                    2 => Call("apply_patch", "builtin.file_system", new() { ["patch"] = $"*** Begin Patch\n*** Update File: {file}\n@@\n-old line\n-old line 2\n+new line\n+new line 2\n+new line 3\n*** Add File: {files[4]}\n+test\n+test 2\n*** End Patch" }, "Patch applied successfully.", seconds),
                    3 => Call("search_file_content", "builtin.file_system", new() { ["path"] = "/Users/demo/app/src", ["pattern"] = "TokenCounter" }, Lorem(200 + random.Next(500)), seconds),
                    4 => Call("web_search", "builtin.web", new() { ["query"] = "o200k_base tokenizer context window" }, Lorem(600), seconds),
                    6 => Call("web_extract", "builtin.web", new() { ["urls"] = new[] { "https://example.com/docs/tokenizer", "https://example.com/blog/context" } }, Lorem(1800), seconds),
                    7 => Subagent(random, seconds * 6),
                    _ => Call("execute_in_terminal", "builtin.terminal", new() { ["description"] = Tr.Of("查看改动", "Review changes"), ["command"] = commands[1] }, Lorem(160), seconds)
                };
                var span = new AssistantChatMessageFunctionCallSpan(call) { CreatedAt = clock };
                if (s == 0 && turn is 0 or 2 or 4)
                {
                    var server = turn == 2 ? "Docs" : "GitHub";
                    var plugin = turn == 2 ? "mcp.12345678-1111-7000-8000-000000000001" : "mcp.12345678-1111-7000-8000-000000000002";
                    var tool = turn switch { 0 => "search_issues", 2 => "search_docs", _ => "list_pulls" };
                    var remote = Call("mcp__" + tool, plugin, new(), "Sample results", 0.25);
                    remote.HeaderKey = new AggregateDynamicLocaleKey([new DirectLocaleKey(server), new DirectLocaleKey(tool)], " / ");
                    span.Add(remote);
                }
                if (s == 1 && turn == 1)
                    span.Add(Call("read_file", "builtin.file_system", new() { ["path"] = "/Users/demo/.agents/skills/code-review/SKILL.md" }, "Review guide", 0.15));
                clock = clock.AddSeconds(0.4 + seconds); span.FinishedAt = clock;
                assistant.AddSpan(span);
            }
            assistant.FinishedAt = clock;
            assistant.UsageDetails.InputTokenCount = 42_000 + turn * 18_000;
            assistant.UsageDetails.OutputTokenCount = 1800;
            var node = data.Append(assistant);
            if (turn == 1) compactAnchor = node;
            if (turn == 2 && compactAnchor is not null)
            {
                var compression = new ContextCompressionChatMessage(compactAnchor.Id, Model, ContextCompressionTrigger.Automatic, 162_400, 200_000);
                compression.Complete(Tr.Of("用户要求修复构建并重构统计模块。已定位到 Analyzer.cs 的空引用，补丁已应用，测试通过。", "Fixed the null reference in Analyzer.cs. Build and tests pass.") + Lorem(140), false, DateTimeOffset.UtcNow);
                data.Append(compression);
            }
        }
        return data;
    }

    private static FunctionCallChatMessage Subagent(Random random, double seconds)
    {
        var child = new ChatData();
        child.Metadata.Rename(Tr.Of("调研分词器口径", "Compare tokenizers"));
        child.StartTurn(new UserChatMessage(Tr.Of("调研 o200k_base 与各厂商分词器的差异，给出结论。", "Check provider tokenizer differences.") + Lorem(40), []));
        var reply = new AssistantChatMessage();
        reply.AddSpan(new AssistantChatMessageReasoningSpan(Lorem(80)));
        reply.AddSpan(new AssistantChatMessageFunctionCallSpan(Call("web_search", "builtin.web", new() { ["query"] = "tokenizer differences" }, Lorem(900), 1.4)));
        reply.AddSpan(new AssistantChatMessageFunctionCallSpan(Call("read_file", "builtin.file_system", new() { ["path"] = "/Users/demo/app/docs/tokens.md" }, Lorem(1400), 0.3)));
        reply.AddSpan(new AssistantChatMessageTextSpan(Tr.Of("结论：估算口径一致，差异在 3% 以内。", "The estimates for this sample differ by less than 3%.") + Lorem(70)));
        reply.FinishedAt = reply.CreatedAt.AddSeconds(seconds);
        reply.UsageDetails.InputTokenCount = 9_300 + random.Next(4000); reply.UsageDetails.CachedInputTokenCount = 6_100; reply.UsageDetails.OutputTokenCount = 640;
        child.Append(reply);
        var call = Call("run_subagent", "builtin.essential", new() { ["title"] = Tr.Of("调研分词器口径", "Compare tokenizers"), ["prompt"] = Tr.Of("调研 o200k_base 与各厂商分词器的差异。", "Check provider tokenizers.") }, Tr.Of("结论：估算口径一致，差异在 3% 以内。", "The estimates for this sample differ by less than 3%."), seconds);
        call.DisplaySink.Add(new ChatPluginSubagentDisplayBlock(child));
        return call;
    }

    /// <summary>Gives every step a plausible provider report so views that need actual usage have data.</summary>
    public static SessionAnalysis WithActuals(SessionAnalysis a)
    {
        var random = new Random(7);
        var steps = a.Steps.ToBuilder();
        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            var model = i is >= 9 and < 13 ? Other : Model;
            var input = (long)(s.Context.Total * 1.06) + 240;
            var cached = s.IndexInTurn == 0 || i == 9 || i == 13 ? (long)(input * 0.35) : (long)(input * (0.9 + random.NextDouble() * 0.08));
            var output = s.OutputEstimate + 20;
            var generation = Math.Max(0.4, output / (60 + random.NextDouble() * 80));
            var actual = new StepActual(Guid.NewGuid(), model, input, cached, output, s.OutReasoning, generation + 0.6 + random.NextDouble() * 2.5, generation, i == 5 ? 1 : 0);
            var flags = i is 9 or 13 ? s.Flags.Add(EventKind.ModelSwitch) : s.Flags;
            steps[i] = s with { Actual = actual, UsdCost = (input - cached) * 3e-6 + cached * 3e-7 + output * 15e-6, Flags = flags };
        }
        var events = a.Events.Add(new(EventKind.ModelSwitch, a.Steps[Math.Min(9, a.Steps.Length - 1)].Started, Math.Min(9, a.Steps.Length - 1), 1, $"{Model} → {Other}", "切换模型会使之前的前缀缓存失效。", null, null));
        return UsageReconciliation.Reconcile(a with { Steps = steps.ToImmutable(), Events = [.. events.OrderBy(e => e.Time)] }, []);
    }

    public static SessionSnapshot Snapshot(SessionAnalysis analysis)
    {
        long input = analysis.Steps.Sum(s => s.Actual?.Input ?? 0), cached = analysis.Steps.Sum(s => s.Actual?.Cached ?? 0), output = analysis.Steps.Sum(s => s.Actual?.Output ?? 0),
            reasoning = analysis.Steps.Sum(s => s.Actual?.Reasoning ?? 0);
        var n = analysis.Steps.Length;
        var coverage = new UsageSummary(n, n, input, cached, output, reasoning, 0, n, input, n, output);
        var history = new SessionHistory(analysis.ChatId, new Dictionary<Guid, TurnInsight>(), new UsageTotals(input, cached, output, reasoning, input + output, 320), n + 9, 1, 0, [], [], 3, 240, 2, 2, null)
        { UsageCoverage = coverage };
        var last = analysis.Steps.LastOrDefault();
        var window = last?.Actual is { } report
            ? new WindowInsight(report.Model, "ProviderReported", report.Input + report.Output, 200_000, report.Cached,
                report.Input, report.Output, report.Reasoning, last.Finished, false, 80)
            : SessionSnapshot.NoWindow with { Model = Model, Capacity = 200_000, CompressionPercent = 80 };
        var cost = new CostSummary(analysis.Steps.Sum(s => s.UsdCost ?? 0) + 0.031, n + 6, n + 9);
        return new(analysis.ChatId, analysis.Title, window, analysis, history, InsightRules.Evaluate(analysis, window, 70), cost, false, false, true, null, 1, WindowReading.Resolve(analysis, window), ReplySummary.Index(analysis));
    }
}