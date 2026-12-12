using System.Collections.Immutable;
using Posyra.ContextInsight.Core;
using Microsoft.Data.Sqlite;

namespace Posyra.ContextInsight.Services;

internal sealed record GlobalDay(DateOnly Day, long Tokens, int Calls, int Sessions, double Usd);

internal sealed record GlobalChat(Guid Id, string Title, DateTimeOffset Updated, bool Archived, bool Pinned, bool Known)
{
    public int Turns { get; set; }
    public int Calls { get; set; }
    public int Tools { get; set; }
    public int SubagentCalls { get; set; }
    public long Input { get; set; }
    public long Cached { get; set; }
    public long Output { get; set; }
    public long Reasoning { get; set; }
    /// <summary>Input of the latest conversational request, the closest stored reading of the current context size.</summary>
    public long LastInput { get; set; }
    public long LastAt { get; set; }
    public double Seconds { get; set; }
    public double Usd { get; set; }
    public int Priced { get; set; }
    public string? Model { get; set; }
    public long Tokens => Input + Output;
}

internal sealed record GlobalBucket(string Name)
{
    public int Calls { get; set; }
    public int Failures { get; set; }
    public long Tokens { get; set; }
    public double Seconds { get; set; }
    public double Usd { get; set; }
}

internal sealed record GlobalStats(DateTimeOffset From, ImmutableArray<GlobalDay> Days, ImmutableArray<GlobalChat> Chats, ImmutableArray<GlobalBucket> Models,
    ImmutableArray<GlobalBucket> Purposes, ImmutableArray<GlobalBucket> Tools, IReadOnlyDictionary<DateOnly, (double Tokens, double Sessions)> Heat,
    long Input, long Cached, long Output, long Reasoning, int Calls, int Failures, int Turns, int ToolCalls, int ToolFailures,
    double WaitSeconds, double GenerationSeconds, double ToolSeconds, double Usd, int Priced, string? Notice)
{
    public static readonly GlobalStats Empty = new(default, [], [], [], [], [], new Dictionary<DateOnly, (double, double)>(), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null);
    public long Tokens => Input + Output;
    public double? CacheHit => Input > 0 ? (double)Cached / Input : null;
    public double? Throughput => GenerationSeconds > 0.5 ? Output / GenerationSeconds : null;
}

/// <summary>Aggregates the host's content-free statistics across every conversation, read-only.</summary>
internal sealed class GlobalStatisticsStore(string databaseDirectory, string cacheDirectory)
{
    private const long TicksPerDay = TimeSpan.TicksPerDay;
    private static readonly string[] PurposeNames = ["chat", "continue", "title", "subagent", "backfill", "compaction", "approval"];

    public static string PurposeLabel(string key) => key switch
    {
        "chat" => Tr.Of("对话回复", "Chat replies"), "continue" => Tr.Of("继续回复", "Continued replies"), "title" => Tr.Of("标题生成", "Title generation"),
        "subagent" => Tr.Of("子代理", "Subagents"), "backfill" => Tr.Of("历史回填", "Backfill"), "compaction" => Tr.Of("上下文压缩", "Compaction"),
        "approval" => Tr.Of("工具审批", "Tool approval"), _ => key
    };

    public GlobalStats Read(DateTimeOffset from, int heatDays, CancellationToken token)
    {
        var path = Path.Combine(databaseDirectory, "statistics.db");
        if (!File.Exists(path)) return GlobalStats.Empty with { Notice = Tr.Of("尚无统计库。", "No statistics database yet.") };
        try
        {
            var chats = ReadChats(token);
            var rates = SessionPricing.Read(cacheDirectory);
            using var db = Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            var fromTicks = from.UtcTicks;

            var turnOwner = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            int turns = 0;
            using (var c = Command(db, tx, "SELECT Id, ChatContextId, CreatedAt FROM TurnEvents"))
            using (var r = c.ExecuteReader())
                while (r.Read())
                {
                    if (!Guid.TryParse(r.GetString(1), out var chat)) continue;
                    turnOwner[r.GetString(0)] = chat;
                    if (r.GetInt64(2) < fromTicks) continue;
                    turns++; Chat(chat).Turns++;
                }

            var titles = new Dictionary<Guid, string>();
            using (var c = Command(db, tx, "SELECT ChatContextId, Topic FROM TopicEvents WHERE Topic IS NOT NULL"))
            using (var r = c.ExecuteReader())
                while (r.Read()) if (Guid.TryParse(r.GetString(0), out var chat)) titles[chat] = r.GetString(1);

            var days = new Dictionary<DateOnly, (long Tokens, int Calls, HashSet<Guid> Sessions, double Usd)>();
            var models = new Dictionary<string, GlobalBucket>(StringComparer.OrdinalIgnoreCase);
            var purposes = new Dictionary<string, GlobalBucket>();
            long input = 0, cached = 0, output = 0, reasoning = 0; int calls = 0, failures = 0, priced = 0; double wait = 0, generation = 0, usd = 0;
            var zone = TimeZoneInfo.Local;
            using (var c = Command(db, tx, """
                SELECT ChatContextId, TurnEventId, Purpose, ModelId, StartedAt, FinishedAt, IsSuccess, IsCanceled,
                       InputTokenCount, CachedInputTokenCount, OutputTokenCount, ReasoningTokenCount, GenerationSeconds
                FROM ModelInvocationEvents WHERE StartedAt >= $from
                """))
            {
                c.Parameters.AddWithValue("$from", fromTicks);
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    token.ThrowIfCancellationRequested();
                    var purpose = r.GetInt32(2);
                    var model = r.IsDBNull(3) ? string.Empty : r.GetString(3);
                    var started = r.GetInt64(4);
                    long i = r.GetInt64(8), ch = Math.Min(r.GetInt64(9), r.GetInt64(8)), o = r.GetInt64(10), re = Math.Min(r.GetInt64(11), r.GetInt64(10));
                    var gen = r.IsDBNull(12) ? 0 : r.GetDouble(12);
                    var seconds = r.IsDBNull(5) ? 0 : Math.Max(0, TimeSpan.FromTicks(r.GetInt64(5) - started).TotalSeconds);
                    var failed = !r.IsDBNull(5) && !r.GetBoolean(6) && !r.GetBoolean(7);
                    calls++; if (failed) failures++;
                    input += i; cached += ch; output += o; reasoning += re;
                    generation += gen; wait += Math.Max(0, seconds - gen);
                    double cost = 0;
                    if (i + o > 0 && rates.Estimate(new RequestInsight(null, model, default, new UsageTotals(i, ch, o, re, i + o, gen > 0 ? gen : null))) is { } amount)
                    { cost = amount; usd += amount; priced++; }

                    var own = !r.IsDBNull(0) && Guid.TryParse(r.GetString(0), out var id) ? id : Guid.Empty;
                    var owner = purpose == 3 && !r.IsDBNull(1) && turnOwner.TryGetValue(r.GetString(1), out var parent) ? parent : own;
                    if (owner != Guid.Empty)
                    {
                        var chat = Chat(owner);
                        chat.Calls++; chat.Input += i; chat.Cached += ch; chat.Output += o; chat.Reasoning += re; chat.Seconds += seconds; chat.Usd += cost;
                        if (cost > 0) chat.Priced++;
                        if (purpose == 3) chat.SubagentCalls++;
                        if (purpose is 0 or 1 && started >= chat.LastAt && i > 0) { chat.LastAt = started; chat.LastInput = i; chat.Model = model; }
                    }
                    var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(new DateTime(started, DateTimeKind.Utc), zone));
                    var d = days.TryGetValue(day, out var existing) ? existing : (0, 0, [], 0);
                    if (owner != Guid.Empty) d.Sessions.Add(owner);
                    days[day] = (d.Tokens + i + o, d.Calls + 1, d.Sessions, d.Usd + cost);
                    Add(models, model.Length > 0 ? model : "?", i + o, seconds, failed, cost);
                    Add(purposes, purpose >= 0 && purpose < PurposeNames.Length ? PurposeNames[purpose] : purpose.ToString(), i + o, seconds, failed, cost);
                }
            }

            var tools = new Dictionary<string, GlobalBucket>(StringComparer.Ordinal);
            int toolCalls = 0, toolFailures = 0; double toolSeconds = 0;
            using (var c = Command(db, tx, "SELECT ChatContextId, FunctionName, Status, StartedAt, FinishedAt FROM ToolInvocationEvents WHERE StartedAt >= $from"))
            {
                c.Parameters.AddWithValue("$from", fromTicks);
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    token.ThrowIfCancellationRequested();
                    var name = r.IsDBNull(1) ? "?" : r.GetString(1);
                    var status = r.GetInt32(2);
                    var seconds = r.IsDBNull(4) ? 0 : Math.Max(0, TimeSpan.FromTicks(r.GetInt64(4) - r.GetInt64(3)).TotalSeconds);
                    var failed = !r.IsDBNull(4) && status is 1 or 2 or 3 or 4;
                    toolCalls++; toolSeconds += seconds; if (failed) toolFailures++;
                    Add(tools, name, 0, seconds, failed, 0);
                    if (!r.IsDBNull(0) && Guid.TryParse(r.GetString(0), out var id) && chats.TryGetValue(id, out var chat)) chat.Tools++;
                }
            }

            // The activity grid always covers the same span, whatever range the totals use.
            var heat = new Dictionary<DateOnly, (double, double)>();
            var offset = zone.GetUtcOffset(DateTime.UtcNow).Ticks;
            using (var c = Command(db, tx, """
                SELECT (StartedAt + $offset) / $day, SUM(InputTokenCount + OutputTokenCount), COUNT(DISTINCT ChatContextId)
                FROM ModelInvocationEvents WHERE StartedAt >= $from GROUP BY 1
                """))
            {
                c.Parameters.AddWithValue("$offset", offset); c.Parameters.AddWithValue("$day", TicksPerDay);
                c.Parameters.AddWithValue("$from", DateTimeOffset.UtcNow.AddDays(-heatDays - 1).UtcTicks);
                using var r = c.ExecuteReader();
                while (r.Read()) heat[DateOnly.FromDayNumber((int)r.GetInt64(0))] = (r.IsDBNull(1) ? 0 : r.GetInt64(1), r.GetInt64(2));
            }
            tx.Commit();

            var active = chats.Values.Where(c => c.Calls > 0 || c.Turns > 0).Select(c => c.Known || !titles.TryGetValue(c.Id, out var t) ? c : c with { Title = t })
                .Where(c => c.Known || c.Turns > 0).OrderByDescending(c => c.LastAt).ToImmutableArray();
            return new(from, [.. days.OrderBy(p => p.Key).Select(p => new GlobalDay(p.Key, p.Value.Tokens, p.Value.Calls, p.Value.Sessions.Count, p.Value.Usd))], active,
                [.. models.Values.OrderByDescending(b => b.Tokens)], [.. purposes.Values.OrderByDescending(b => b.Tokens)], [.. tools.Values.OrderByDescending(b => b.Calls)], heat,
                input, cached, output, reasoning, calls, failures, turns, toolCalls, toolFailures, wait, generation, toolSeconds, usd, priced, null);

            GlobalChat Chat(Guid id)
            {
                if (!chats.TryGetValue(id, out var chat)) chats[id] = chat = new(id, Tr.Of("未命名会话", "Untitled chat"), default, false, false, false);
                return chat;
            }
        }
        catch (SqliteException e)
        {
            return GlobalStats.Empty with { Notice = e.SqliteErrorCode is 5 or 6 ? Tr.Of("统计库正在写入，稍后重试。", "The statistics database is busy; try again shortly.") : Tr.Of("统计库暂不可读。", "The statistics database is not readable.") };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidCastException)
        {
            return GlobalStats.Empty with { Notice = Tr.Of("统计库暂不可读。", "The statistics database is not readable.") };
        }
    }

    private static void Add(Dictionary<string, GlobalBucket> map, string name, long tokens, double seconds, bool failed, double usd)
    {
        if (!map.TryGetValue(name, out var bucket)) map[name] = bucket = new(name);
        bucket.Calls++; bucket.Tokens += tokens; bucket.Seconds += seconds; bucket.Usd += usd;
        if (failed) bucket.Failures++;
    }

    /// <summary>Conversation titles and flags from the chat store. Message payloads are never read.</summary>
    private Dictionary<Guid, GlobalChat> ReadChats(CancellationToken token)
    {
        var chats = new Dictionary<Guid, GlobalChat>();
        var path = Path.Combine(databaseDirectory, "chat-v2.db");
        if (!File.Exists(path)) return chats;
        try
        {
            using var db = Open(path);
            using var c = db.CreateCommand();
            c.CommandText = "SELECT Id, Topic, UpdatedAt, ArchivedAt, IsPinned, IsTemporary FROM Chats";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                token.ThrowIfCancellationRequested();
                if (!Guid.TryParse(r.GetString(0), out var id) || r.GetBoolean(5)) continue;
                var title = r.IsDBNull(1) || string.IsNullOrWhiteSpace(r.GetString(1)) ? Tr.Of("未命名会话", "Untitled chat") : r.GetString(1);
                chats[id] = new(id, title, Time(r.GetInt64(2)), !r.IsDBNull(3), r.GetBoolean(4), true);
            }
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidCastException or FormatException) { }
        return chats;
    }

    private static DateTimeOffset Time(long value) => value switch
    {
        > 100_000_000_000_000_000 and < 3_200_000_000_000_000_000 => new DateTimeOffset(value, TimeSpan.Zero),
        > 100_000_000_000 => DateTimeOffset.FromUnixTimeMilliseconds(value),
        > 0 => DateTimeOffset.FromUnixTimeSeconds(value),
        _ => default
    };

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 1 }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction tx, string sql)
    {
        var command = db.CreateCommand();
        command.Transaction = tx; command.CommandText = sql;
        return command;
    }
}