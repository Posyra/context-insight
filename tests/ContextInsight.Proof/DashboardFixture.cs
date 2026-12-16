using Posyra.ContextInsight.Services;
using Microsoft.Data.Sqlite;

namespace Posyra.ContextInsight.Proof;

/// <summary>Reproducible visual data. No real chat titles or content are needed to test the dashboard.</summary>
internal sealed class DashboardFixture(string directory)
{
    public string DatabaseDirectory { get; } = Path.Combine(directory, "db");
    public string CacheDirectory { get; } = Path.Combine(directory, "cache");
    public GlobalStatisticsStore Store => new(DatabaseDirectory, CacheDirectory);
    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.Today);

    private const string Schema = """
        CREATE TABLE TurnEvents(Id TEXT PRIMARY KEY, ChatContextId TEXT, CreatedAt INTEGER, AssistantChatNodeId TEXT);
        CREATE TABLE ModelInvocationEvents(Id TEXT PRIMARY KEY, ChatContextId TEXT, TurnEventId TEXT, AssistantChatNodeId TEXT,
            Purpose INTEGER, ModelId TEXT, StartedAt INTEGER, FinishedAt INTEGER, IsSuccess INTEGER, IsCanceled INTEGER,
            InputTokenCount INTEGER, CachedInputTokenCount INTEGER, OutputTokenCount INTEGER, ReasoningTokenCount INTEGER,
            TotalTokenCount INTEGER, GenerationSeconds REAL, DeviceId INTEGER);
        CREATE TABLE ToolInvocationEvents(Id TEXT PRIMARY KEY, ChatContextId TEXT, TurnEventId TEXT, ModelInvocationEventId TEXT,
            PluginKey TEXT, FunctionName TEXT, Status INTEGER, StartedAt INTEGER, FinishedAt INTEGER);
        CREATE TABLE VisualContextEvents(Id TEXT PRIMARY KEY, ChatContextId TEXT, TurnEventId TEXT, Source INTEGER,
            CreatedAt INTEGER, ElementCount INTEGER, ScreenshotCount INTEGER, ImageCount INTEGER);
        """;

    public void Create(bool small = false, int sessions = 40)
    {
        Directory.CreateDirectory(DatabaseDirectory);
        Directory.CreateDirectory(CacheDirectory);
        using var metadata = Open("chat-v2.db");
        using var data = Open("statistics.db");
        Execute(metadata, "CREATE TABLE Chats(Id TEXT PRIMARY KEY, Topic TEXT, UpdatedAt INTEGER, ArchivedAt INTEGER, IsPinned INTEGER, IsTemporary INTEGER)");
        Execute(data, Schema);
        File.WriteAllText(Path.Combine(CacheDirectory, "models-dev.json"), """
            {"Version":1,"Providers":{"demo":{"models":{
            "atlas-3":{"id":"atlas-3","name":"Atlas 3","cost":{"input":2.5,"output":10,"cache_read":0.25}},
            "lumen-2":{"id":"lumen-2","name":"Lumen 2","cost":{"input":3,"output":15,"cache_read":0.3}},
            "lyra-mini":{"id":"lyra-mini","name":"Lyra Mini","cost":{"input":0.3,"output":1.2,"cache_read":0.03}},
            "local":{"id":"local","name":"Local","cost":{"input":0,"output":0,"cache_read":0}}}}}}
            """);
        var ids = Enumerable.Range(0, small ? 4 : Math.Max(4, sessions)).Select(_ => Guid.NewGuid()).ToArray();
        string[] titles = ["桌面助手交互优化", "数据看板设计与评审", "分析长会话的输入变化", "整理周报与发布计划", "模型响应性能对比", "跨平台打包与回归测试", "阅读项目文档", "工作区文件整理", "检查图表的显示效果", "测试文件处理流程", "优化图片资源加载", "会议记录与待办事项"];
        if (!Core.Tr.Chinese) titles = ["Desktop shortcuts", "Review dashboard design", "Long conversations", "Weekly plan",
            "Model latency", "Cross-platform build", "Project documentation", "Organize the workspace", "Chart rendering",
            "File tools", "Image loading", "Meeting notes"];
        for (var i = 0; i < ids.Length; i++)
        {
            Execute(metadata, "INSERT INTO Chats VALUES ($p0,$p1,$p2,$p3,$p4,$p5)", ids[i], titles[i % titles.Length] + (i >= titles.Length ? $" ({i + 1})" : ""),
                Local(0, 0), i == 1 || i % 11 == 9 ? Local(0, 0) : null, i % 9 == 0, i == ids.Length - 1);
        }
        // The small fixture deliberately keeps the older metadata shape without creation dates.
        if (!small)
        {
            Execute(metadata, "ALTER TABLE Chats ADD COLUMN CreatedAt INTEGER");
            for (var i = 0; i < ids.Length; i++)
                Execute(metadata, "UPDATE Chats SET CreatedAt = $p0 WHERE Id = $p1", Local(-i / 8, 1), ids[i]);
        }
        if (small)
        {
            var first = Guid.NewGuid();
            var yesterday = Local(-1, 13);
            var at = Local(0, 0);
            Turn(first, ids[0], yesterday);
            Request(ids[0], first, "atlas-3", 0, yesterday, 10, 1000, 800, 100, 40);
            Request(ids[0], first, "local", 0, at, 10, 1500, 500, 200, 60);
            Request(Guid.NewGuid(), first, "lumen-2", 3, at, 7, 250, 255, 50, 90);
            Request(Guid.NewGuid(), first, "lyra-mini", 6, at, 3, 100, 0, 20, 0);
            Request(ids[1], null, "unpriced", 0, at, 3, 20, 0, 30, 0, canceled: true);
            Request(ids[2], null, "unpriced", 0, at, 4, 0, 0, 0, 0, failed: true);
            Request(ids[3], null, "unpriced", 0, at, 0, 20, 0, 50, 0);
            Request(Guid.NewGuid(), null, "unpriced", 0, at, 3, 100, 0, 50, 0);
            Tool(Guid.NewGuid(), first, "read_file", 0, at, 3);
            Execute(data, "INSERT INTO VisualContextEvents VALUES ($p0,$p1,$p2,2,$p3,8,1,2)", Guid.NewGuid(), Guid.NewGuid(), first, at);
            Tool(ids[0], first, "search_files", 5, at, 1);
            Tool(ids[0], first, "run_subagent", 4, at, 0);
            return;
        }
        var random = new Random(812);
        string[] models = ["atlas-3", "lumen-2", "lyra-mini", "local", "orbit-long-context-reasoning-preview"];
        string[] tools = ["read_file", "execute_in_terminal", "search_file_content", "apply_patch", "web_search", "view_image", "run_subagent", "manage_todo", "query_visual"];
        int[] purposes = [0, 0, 0, 1, 2, 3, 5, 6];
        using var tx = data.BeginTransaction();
        for (var day = -160; day <= 0; day++)
        {
            if (day < -5 && random.Next(10) < 2) continue;
            var intensity = 4 + random.Next(20) + (int)(6 * (Math.Sin(day * 0.51) + 1));
            for (var j = 0; j < intensity; j++)
            {
                var id = ids[day == 0 && j > intensity - 5 ? intensity - j - 1 : random.Next(ids.Length - 1)];
                var turn = Guid.NewGuid();
                var at = Local(day, random.Next(7, 23)) + TimeSpan.FromMinutes(random.Next(1, 55)).Ticks;
                if (day == 0) at = DateTimeOffset.UtcNow.AddMinutes(-random.Next(2, Math.Max(3, (int)DateTime.Now.TimeOfDay.TotalMinutes))).UtcTicks;
                Turn(turn, id, at);
                var n = random.Next(1, 7);
                for (var step = 0; step < n; step++)
                {
                    var purpose = step == 0 ? 0 : purposes[random.Next(purposes.Length)];
                    var model = models[(int)(Math.Pow(random.NextDouble(), 1.9) * models.Length)];
                    var length = random.Next(7, 35);
                    var i = random.Next(1010, 92000);
                    var o = random.Next(101, 1200);
                    var start = at + TimeSpan.FromSeconds(44 * step).Ticks;
                    var owner = purpose == 3 ? Guid.NewGuid() : id;
                    Request(owner, turn, model, purpose, start, length, i, (int)(i * (0.34 + random.NextDouble() * 0.65)), o, (int)(o * random.NextDouble()), random.Next(52) == 0, random.Next(110) == 0);
                    if (step > 0) Tool(owner, turn, tools[(int)(Math.Pow(random.NextDouble(), 1.7) * tools.Length)], random.Next(40) == 0 ? 4 : 0,
                        start + TimeSpan.FromSeconds(length).Ticks, random.Next(1, 11));
                }
                if (j % 4 == 0) Execute(data, "INSERT INTO VisualContextEvents VALUES ($p0,$p1,$p2,2,$p3,8,1,2)", Guid.NewGuid(), id, turn, at);
            }
        }
        tx.Commit();

        void Turn(Guid turn, Guid id, long at) => Execute(data, "INSERT INTO TurnEvents VALUES ($p0,$p1,$p2,NULL)", turn, id, at);
        void Request(Guid id, Guid? turn, string model, int purpose, long at, int seconds, int input, int cached, int output, int reasoning,
            bool failed = false, bool canceled = false) => Execute(data,
                "INSERT INTO ModelInvocationEvents VALUES ($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10,$p11,$p12,$p13,$p14,$p15,1)",
                Guid.NewGuid(), id, turn, Guid.NewGuid(), purpose, model, at, seconds > 0 ? at + TimeSpan.FromSeconds(seconds).Ticks : null,
                !failed && !canceled && seconds > 0, canceled, input, cached, output, reasoning, input + output, seconds * 0.82);
        void Tool(Guid id, Guid? turn, string name, int status, long at, int length) => Execute(data,
            "INSERT INTO ToolInvocationEvents VALUES ($p0,$p1,$p2,NULL,'builtin',$p3,$p4,$p5,$p6)", Guid.NewGuid(), id, turn, name, status, at,
            length == 0 ? null : at + TimeSpan.FromSeconds(length).Ticks);
    }

    public static void Check(string profile, Action<bool, string> check)
    {
        var fixture = new DashboardFixture(Path.Combine(profile, "query"));
        fixture.Create(true);
        var store = fixture.Store;
        var query = new DashboardQuery(DashboardRange.Today, null, fixture.Today, 12);
        var day = store.Read(query, CancellationToken.None);
        check(day.Notice is null && day.Calls == 7 && day.Tokens == 2390 && day.Days.Sum(d => d.Tokens) == day.Tokens && day.Hours.Sum(h => h.Tokens) == day.Tokens,
            $"dashboard day, hour and usage buckets conserve {day.Tokens} tokens across {day.Calls} calls");
        check(day.Chats.Length == 3 && day.Quality.UnlinkedRequests == 2 && day.Chats.Count(c => c.Archived) == 1,
            "only retained chat metadata creates cards, including archived chats");
        var parent = day.Chats.Single(c => c.SubagentCalls > 0);
        check(parent.Calls == 3 && parent.Tools == 3 && parent.Tokens == 2120 && parent.LastWindow == 1700 && parent.Model == "local" &&
            parent.Models.Count == 3 && parent.ToolNames.Contains("read_file"), "explicit owners include nested tools and approvals without replacing the conversational model");
        check(day.Quality is { Canceled: 1, Unfinished: 1, Succeeded: 4 } && day.Failures == 1 && day.ToolFailures == 0 &&
            day.Quality.ActiveSeconds == 10, "unfinished and canceled requests are distinct and concurrent activity is counted once");
        check(day.Reasoning <= day.Output && day.Cached <= day.Input && day.Priced == 1 && parent.Priced == 1 && day.Usd == 0,
            $"unpriced and zero-price requests are distinct ({day.Priced} priced)");
        var yesterday = store.Read(query with { Day = fixture.Today.AddDays(-1) }, CancellationToken.None);
        check(yesterday.Chats.Single().Id == parent.Id && yesterday.Calls == 1 && day.Previous?.Tokens == yesterday.Tokens && yesterday.Tokens == 1100 && yesterday.Usd > 0,
            "calendar selection includes conversations active that day even after later requests");
        var all = store.Read(query with { Range = DashboardRange.All }, CancellationToken.None);
        check(all.Tokens == day.Tokens + yesterday.Tokens && all.Models.Sum(m => m.Tokens) == all.Tokens && all.Purposes.Sum(m => m.Tokens) == all.Tokens,
            "all-time model and purpose rankings add up to the ledger");
        var perSession = new SessionStatisticsStore(fixture.DatabaseDirectory);
        var chat = perSession.Read(parent.Id, CancellationToken.None);
        var card = all.Chats.Single(c => c.Id == parent.Id);
        check(chat.Notice is null && chat.Calls == card.Calls && chat.Tools.Sum(t => t.Calls) == card.Tools &&
            chat.Tokens.Total == card.Tokens && chat.Requests.Select(r => r.InvocationId).Distinct().Count() == card.Calls &&
            chat.VisualEvents == 1 && chat.Requests.Count(r => r.Purpose is Everywhere.Statistics.StatisticsModelInvocationPurpose.SubagentResponse) == 1,
            "session and dashboard count each nested model, tool, approval and capture once");
        check(perSession.Read(parent.Id, CancellationToken.None, includeNested: false).Calls == 2,
            "a direct nested report can be scoped to only the calling chat");
        using (var scoped = fixture.Open("statistics.db"))
        {
            var nestedId = Guid.NewGuid();
            Execute(scoped, "UPDATE ModelInvocationEvents SET ChatContextId=$p0 WHERE Purpose=3", nestedId);
            Execute(scoped, "UPDATE ToolInvocationEvents SET ChatContextId=$p0 WHERE FunctionName='read_file'", nestedId);
            Execute(scoped, "UPDATE ModelInvocationEvents SET TurnEventId=$p0 WHERE ModelId='unpriced'", Guid.NewGuid());
            check(perSession.Read(nestedId, CancellationToken.None) is { Calls: 0, Tools.Count: 0 } &&
                perSession.Read(nestedId, CancellationToken.None, includeNested: false) is { Calls: 1, Tools.Count: 1 } &&
                perSession.Read(day.Chats.Single(c => c.Archived).Id, CancellationToken.None).Calls == 1,
                "an explicit owner takes precedence, with direct chat fallback for orphaned turn IDs");
            Execute(scoped, "UPDATE ModelInvocationEvents SET InputTokenCount=0, OutputTokenCount=0 WHERE Purpose=6");
            Execute(scoped, "UPDATE ModelInvocationEvents SET TotalTokenCount=0 WHERE ModelId='local'");
            var partial = store.Read(query, CancellationToken.None);
            var details = perSession.Read(parent.Id, CancellationToken.None);
            check(partial.Tokens == day.Tokens && partial.Usage is { Unsplit: 120, CacheReports: 1, CacheInput: 1500, Reports: 6 } &&
                partial.CacheHit is { } share && Math.Abs(share - 1d / 3) < 1e-6 &&
                details.UsageCoverage == store.Read(query with { Range = DashboardRange.All }, CancellationToken.None).Chats.Single(c => c.Id == parent.Id).Usage,
                "partial reports use only paired cache values, retain total-only usage and reconstruct missing totals");
            var ledger = UsageReconciliation.Match(Core.SessionAnalysis.Empty(parent.Id), details,
                SessionPricing.Read(fixture.CacheDirectory), out var pricing);
            check(ledger.Billed.Total == details.UsageCoverage!.Value.Total && pricing.Priced == 2 && pricing.Usd == yesterday.Usd,
                "even with no loaded branch, all known tokens and only unambiguous prices reach the session ledger");
            Execute(scoped, "UPDATE ModelInvocationEvents SET TurnEventId=NULL,CachedInputTokenCount=150,ReasoningTokenCount=40 WHERE Purpose=3");
            Execute(scoped, "UPDATE ToolInvocationEvents SET TurnEventId=NULL WHERE FunctionName='read_file'");
            var roots = new ActivityIndex();
            var observedStore = new GlobalStatisticsStore(fixture.DatabaseDirectory, fixture.CacheDirectory, roots);
            var allTime = query with { Range = DashboardRange.All };
            var withoutLink = observedStore.Read(allTime, default);
            roots.RememberChildren(parent.Id, [nestedId]);
            var withLink = observedStore.Read(allTime, default);
            var restored = perSession.Read(parent.Id, default, childIds: [nestedId]);
            var linkedCard = withLink.Chats.Single(c => c.Id == parent.Id);
            check(restored.Notice is null && restored.Calls == card.Calls && restored.Tools.Sum(t => t.Calls) == card.Tools &&
                restored.UsageCoverage == linkedCard.Usage && linkedCard.Tools == card.Tools && withLink.Tokens == withoutLink.Tokens &&
                withoutLink.Quality.UnlinkedRequests == withLink.Quality.UnlinkedRequests + 1,
                "known agent identities recover legacy rows with no turn link, preserving whole-database totals");
            var branch = Core.SessionAnalysis.Empty(parent.Id) with
            {
                Agents = [new(nestedId, "task", 0, 0, DateTimeOffset.Now, null, false, false, Core.Mix.Zero, 1, 1,
                    0, 0, 0, 0, null, "", "", 1) { ReportTokens = 12 }]
            };
            var resolved = UsageReconciliation.Match(branch, restored, SessionPricing.Read(fixture.CacheDirectory), out _);
            check(resolved.Agents.Single() is { Input: 250, Cached: 150, Output: 50, Reasoning: 40, LastWindow: 300,
                RecordedTokens: 300, UsdCost: > 0, Requests: 1, Priced: 1, ReportTokens: 12, Model: "lumen-2" } &&
                resolved.Billed.Total == restored.Tokens.Total,
                "an agent's own usage, price and returned report remain separate without billing it twice");
            var oldRequest = restored.Requests.First(r => r.InvocationId.HasValue);
            roots.Requests.Remember(new(parent.Id, DateTimeOffset.UtcNow,
                new Dictionary<Guid, Core.Mix> { [oldRequest.InvocationId!.Value] = Core.Mix.Zero.Add(Core.Cat.User, 42) }));
            check(observedStore.Read(allTime, default).MatchedCalls == 0,
                "a stale numerical breakdown cannot be applied to a request with a different recorded total");
            roots.RememberChildren(Guid.NewGuid(), [nestedId]);
            check(observedStore.Read(allTime, default).Quality.UnlinkedRequests == withoutLink.Quality.UnlinkedRequests,
                "ambiguous child identity never guesses a parent");
        }
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try { store.Read(query, canceled.Token); check(false, "pre-canceled query"); }
        catch (OperationCanceledException) { check(true, "pre-canceled query performs no database work"); }
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var spring = new DateOnly(2026, 3, 8);
        var fall = new DateOnly(2026, 11, 1);
        long Duration(DateOnly date) => DashboardQuery.Midnight(date.AddDays(1), zone) - DashboardQuery.Midnight(date, zone);
        check(Duration(spring) == 23 * TimeSpan.TicksPerHour && Duration(fall) == 25 * TimeSpan.TicksPerHour, "calendar boundaries handle both DST transitions");
    }

    private long Local(int days, int hours) => Today.AddDays(days).ToDateTime(new TimeOnly(hours, 0), DateTimeKind.Local).ToUniversalTime().Ticks;
    private SqliteConnection Open(string name)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(DatabaseDirectory, name), Pooling = false }.ToString());
        db.Open();
        return db;
    }

    private static void Execute(SqliteConnection db, string sql, params object?[] values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"$p{i}", values[i] ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
