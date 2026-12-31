using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Configuration;
using Everywhere.Database;
using Everywhere.Harness;
using Everywhere.I18N;
using Everywhere.Modding.Testing;
using Everywhere.Statistics;
using Everywhere.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Everywhere.Views;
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

    private sealed class Fixture(string path) : IDbContextFactory<ChatV2DbContext>
    {
        private readonly DbContextOptions<ChatV2DbContext> _options = new DbContextOptionsBuilder<ChatV2DbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()).Options;
        public ChatV2DbContext CreateDbContext() => new(_options);
    }

    public static async Task CheckStorageAsync(string directory, TokenCounter counter, Action<bool, string> check)
    {
        var factory = new Fixture(Path.Combine(directory, "agent-checks.db"));
        // The native migrations install deferred parent/child foreign keys missing from EnsureCreated.
        await using (var db = factory.CreateDbContext()) await db.Database.MigrateAsync();
        var store = new ChatTurnStorage(factory);
        using var parent = new ChatData();
        parent.StartTurn(new UserChatMessage("Start", []));
        var spawn = new AssistantChatMessage();
        var first = parent.Append(spawn);
        var child = NewChild(first);
        typeof(ChatData).GetMethod("AttachSubagent", Internal)!.Invoke(parent, [child]);
        var initial = Reply(child, "first report", 100);
        Manage(spawn, "spawn", child, initial, "initial task", "first report");
        parent.StartTurn(new UserChatMessage("Follow up", []));
        var follow = new AssistantChatMessage();
        parent.Append(follow);
        var next = Reply(child, "second report", 160);
        Manage(follow, "continue", child, next, "follow-up task", "second report");
        var batch = ChatWriteBatch.Capture(parent).Batch;
        await store.SaveChatContextAsync(batch);
        using var cold = await store.GetChatContextAsync(ChatMetadataMapper.Materialize(batch.Metadata.Snapshot));
        var nested = SubagentBranch.Find(cold, child.Metadata.Id)!;
        var analyzer = new ConversationAnalyzer(counter);
        SessionAnalysis Read() => analyzer.Analyze(cold, PrefixContent.None);
        async Task Load(ChatData data, ChatTurn turn)
        {
            var messages = await store.LoadMessagesAsync(cold.Metadata.Id, turn.Id, default);
            foreach (var (id, message) in messages)
                if (data.FindNode(id)?.TryLoadMessage(message) != true) (message as IDisposable)?.Dispose();
        }
        check(Read().Agents is [{ Partial: true, ParentStep: -1, Steps: 0, Report: "" }] &&
            nested.SelectedNodes.Skip(1).All(n => !n.IsMessageLoaded),
            "a cold SQLite graph lists only the visible child title without forcing any conversation body to load");
        using var earlier = await store.GetChatContextAsync(ChatMetadataMapper.Materialize(batch.Metadata.Snapshot));
        var agent = SubagentBranch.Find(earlier, child.Metadata.Id)!;
        await Load(earlier, earlier.SelectedTurns[0]);
        foreach (var turn in agent.SelectedTurns) await Load(agent, turn);
        var partial = analyzer.Analyze(earlier, PrefixContent.None);
        check(partial.Agents is
            [{ Partial: true, Report: "", Brief: "", Turns: 1, Input: 100, LastWindow: null, Running: false, Failed: false, Canceled: false }],
            "a later unloaded parent reply prevents the earlier linked report from appearing as the last known outcome");
        RequestInsight Request(ChatMessageNode node, long total) => new(node.Id, "agent-model", node.CreatedAt,
            new(total - 10, 5, 10, 2, total, 0.2))
        {
            InvocationId = Guid.NewGuid(), OriginChatId = agent.Metadata.Id,
            Purpose = StatisticsModelInvocationPurpose.SubagentResponse, Succeeded = true
        };
        var history = Scenario.Snapshot(partial).History! with { Requests = [Request(initial, 120), Request(next, 250)] };
        var incomplete = UsageReconciliation.Match(partial, history, null, out _);
        check(incomplete.Agents is [{ RecordedTokens: 120, Model: null, LastWindow: null, Partial: true }] && incomplete.Billed.Total == 370,
            "earlier ledger rows contribute to usage without becoming the latest model or window while a parent reference is unknown");
        await Load(earlier, earlier.SelectedTurns[^1]);
        check(analyzer.Analyze(earlier, PrefixContent.None).Agents is [{ Partial: false, Turns: 2, Input: 260, Report: "second report" }],
            "loading the later parent reference reveals the cached continuation without guessing from the child selection");
        await Load(cold, cold.SelectedTurns[^1]);
        check(Read().Agents is [{ Partial: true, Turns: 2, Report: "" } a] && a.BranchNodes?.SetEquals([initial.Id, next.Id]) == true,
            "the latest parent reference selects both child turns from topology while the earlier parent body is unloaded");
        await Load(nested, nested.SelectedTurns[^1]);
        check(Read().Agents is [{ Partial: true, Turns: 2, Steps: 1, Input: 160, Report: "second report" }],
            "loading one child turn counts only that turn and marks the estimate incomplete");
        check(UsageReconciliation.Match(Read(), history, null, out _).Agents is
            [{ Partial: true, Model: "agent-model", RecordedTokens: 370, LastWindow: 250 }],
            "the exact latest reference restores its window even when an earlier child body remains unloaded");
        await Load(cold, cold.SelectedTurns[0]);
        await Load(nested, nested.SelectedTurns[0]);
        var loaded = Read();
        check(loaded.Agents is [{ Partial: false, Turns: 2, Steps: 2, Input: 260, Report: "second report" }] &&
            loaded.Current == analyzer.Analyze(parent, PrefixContent.None).Current &&
            !cold.PersistenceDirtyState.HasChanges && !nested.PersistenceDirtyState.HasChanges,
            "a fully restored SQLite graph matches live replay without writing a child choice or mutating the stored conversation");
    }

    public static async Task CheckSidebarAsync(IModTestContext host, ChatWindow window, string output, Action<bool, string> check)
    {
        using var services = HostViewServices.Install(host);
        var state = host.Services.GetRequiredService<PersistentState>();
        var savedWidth = state.ChatWindowRightSidebarDrawerWidth;
        state.ChatWindowRightSidebarDrawerWidth = 526;
        var manager = window.ViewModel.ChatContextManager;
        var root = manager.CreateChat(isTemporary: true);
        var parent = root.Data;
        var (question, first, child) = await root.DispatchAsync(() =>
        {
            var question = parent.StartTurn(new UserChatMessage(Tr.Of("帮我核对本周简报里引用的资料。", "Check the sources cited in this week’s briefing."), []));
            var spawn = new AssistantChatMessage();
            var first = parent.Append(spawn);
            var child = NewChild(first);
            var initial = Tr.Of("按原文顺序列出所有出处。", "List the sources in order of appearance.");
            var result = Tr.Of("共找到 12 条引用，其中 8 条为研究论文，4 条为统计公报。", "Found 12 citations, including eight papers and four statistical bulletins.");
            var start = Reply(child, result, 400, prompt: initial);
            Manage(spawn, "spawn", child, start, initial, result);
            spawn.AddSpan(new AssistantChatMessageTextSpan(Tr.Of("简报中有 12 条引用，来自研究论文和统计公报。", "The briefing has 12 citations from research papers and statistical bulletins.")));
            typeof(RootChatContext).GetMethod("AttachSubagent", Internal)!.Invoke(root, [child]);
            parent.StartTurn(new UserChatMessage(Tr.Of("排除重复项。", "Remove duplicates."), []));
            var follow = new AssistantChatMessage();
            parent.Append(follow);
            var request = Tr.Of("按标题和发布日期复核，合并重复引用。", "Check titles and dates, then merge duplicate citations.");
            var summary = Tr.Of("第 7 和第 11 条分别重复了第 2 和第 4 条。合并后剩下 10 个独立来源。", "Citations 7 and 11 repeat 2 and 4 respectively, leaving ten distinct sources.");
            var continued = Reply(child, summary, 650, prompt: request);
            Manage(follow, "continue", child, continued, request, summary);
            follow.AddSpan(new AssistantChatMessageTextSpan(Tr.Of("已合并两条重复引用，保留 10 个独立来源。", "Merged two duplicates, leaving ten distinct sources.")));
            return (question, first, child);
        });
        var draft = root.Input.ActiveDraft;
        draft.Text = Tr.Of("再核对一次。", "Check once more.");
        var input = draft.Text;
        var inspector = window.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "ContextInsight.Sidebar");
        void Select(string zh, string en) => inspector.GetVisualDescendants().OfType<Border>()
            .Single(b => b.Focusable && (AutomationProperties.GetName(b) == zh || AutomationProperties.GetName(b) == en))
            .RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Button? Open() => inspector.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(b => AutomationProperties.GetAutomationId(b) == "ContextInsight.OpenAgent");
        async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 90; i++)
            {
                await host.DrainUIAsync();
                if (condition()) return;
                await Task.Delay(50);
            }
        }
        void Shot(string name)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height), new Vector(96, 96));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(output, $"{name}-{(LocaleManager.CurrentLocale == LocaleName.En ? "en" : "zh-Hans")}.png"), PngBitmapEncoderOptions.Default);
        }
        Select("编队", "Agents");
        await Wait(() => Open() is { IsEffectivelyVisible: true });
        check(Open() is not null && parent.SelectedTurns.Count == 2 && child.SelectedTurns.Count == 2,
            "the active branch exposes one native Open agent chat action for both invocations");
        var title = Tr.Of("已复核的资料", "Reviewed sources");
        await root.DispatchAsync(() => child.Metadata.Rename(title));
        await Wait(() => inspector.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == title));
        check(inspector.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == title),
            "renaming a reusable agent updates its card without a new parent message or manual refresh");
        await Task.Delay(550);
        await host.DrainUIAsync();
        Shot("chat-agents");
        var branch = parent.BranchRevision;
        Open()!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => window.GetVisualDescendants().OfType<ChatSubagentSidebar>().Any());
        var sidebar = window.GetVisualDescendants().OfType<ChatSubagentSidebar>().Single();
        await Wait(() => sidebar.GetVisualDescendants().OfType<ChatMessageItemsControl>().Any());
        check(sidebar.GetVisualDescendants().OfType<ChatMessageItemsControl>().Any(v => v.IsReadonly && v.ChatContext?.Data == child) &&
            manager.Current == root && parent.BranchRevision == branch && draft.Text == input,
            "Open agent chat reveals the host's read-only conversation while preserving the parent branch and unsent draft");
        await Task.Delay(400);
        await host.DrainUIAsync();
        Shot("chat-agent-detail");
        var childTab = window.RightSidebar.ActiveTabId!;
        var plus = window.FindControl<Button>("RightSidebarNewTabButton")!;
        plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => window.GetVisualDescendants().OfType<Button>().Count(b => b.DataContext is ChatRightSidebarTemplate) == 2);
        var tiles = window.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is ChatRightSidebarTemplate).ToArray();
        check(tiles.Length == 2 && tiles.All(b => b.IsEffectivelyVisible && b.Focusable),
            "the shared native start page displays the inspector and built-in subagent launchers together");
        Shot("chat-agent-launchers");
        tiles.Single(b => b.DataContext is ChatRightSidebarTemplate { Id: "posyra.context-insight.inspector" })
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => Open() is { IsEffectivelyVisible: true });
        var stale = Open()!;
        window.RightSidebar.CloseTab(childTab);
        await root.DispatchAsync(() => parent.Append(question, new AssistantChatMessage()));
        stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(() => Open() is null);
        check(Open() is null && window.RightSidebar.ActiveTabId == InsightWorkspace.TabId && draft.Text == input,
            "a stale action cannot open a child after switching the parent branch");
        await root.DispatchAsync(() => parent.SelectChild(question, first));
        await Wait(() => Open() is not null);
        check(Open() is not null, "restoring the parent branch restores one live child action");
        Select("概览", "Overview");
        var latest = (AssistantChatMessage)child.SelectedNodes[^1].Message;
        bool Running() => inspector.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Tr.Of("1 个运行中", "1 running"));
        await root.DispatchAsync(() => { latest.IsBusy = true; latest.FinishedAt = default; });
        await Wait(Running);
        check(Running(), "the overview reflects an agent running even when the number of agents is unchanged");
        await root.DispatchAsync(() => { latest.IsBusy = false; latest.FinishedAt = DateTimeOffset.UtcNow; });
        await Wait(() => !Running());
        check(!Running(), "the overview clears the running marker on completion without a parent update");
        state.ChatWindowRightSidebarDrawerWidth = savedWidth;
        draft.Text = string.Empty;
    }

    private static ChatData NewChild(ChatMessageNode owner) => (ChatData)typeof(ChatData)
        .GetMethod("NewSubagent", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [Tr.Of("资料核对", "Research"), owner.Id])!;

    private static ChatMessageNode Reply(ChatData child, string text, int input, bool canceled = false, string prompt = "Task")
    {
        child.StartTurn(new UserChatMessage(prompt, []));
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
        call.FinishedAt = call.CreatedAt.AddSeconds(1);
        owner.AddSpan(new AssistantChatMessageFunctionCallSpan(call));
        owner.FinishedAt = call.FinishedAt.AddSeconds(1);
    }
}
