using System.Collections.Immutable;
using Everywhere.Statistics;
using Posyra.ContextInsight.Core;
using Microsoft.Data.Sqlite;

namespace Posyra.ContextInsight.Services;

internal sealed record GlobalDay(DateOnly Day, long Tokens, int Calls, int Sessions, double Usd);

internal sealed record GlobalChat(Guid Id, string Title, DateTimeOffset Updated, bool Archived, bool Pinned)
{
    public DateOnly? WorkspaceDay { get; init; }
    // Match RootChatContext's UTC workspace convention without probing or creating folders.
    public string? Workspace => WorkspaceDay is { } day
        ? $"workspaces/{day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)}/{Id.ToString("N")[^12..]}" : null;
    public int Turns { get; set; }
    public int Calls { get; set; }
    public int Tools { get; set; }
    public int Failures { get; set; }
    public int SubagentCalls { get; set; }
    public UsageSummary Usage { get; set; }
    public long LastInput { get; set; }
    public long LastWindow { get; set; }
    public long LastAt { get; set; }
    public long WindowAt { get; set; }
    public double Seconds { get; set; }
    public double Usd { get; set; }
    public int Priced { get; set; }
    public string? Model { get; set; }
    public long Tokens => Usage.Total;
    public HashSet<string> Models { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Purposes { get; } = new(StringComparer.Ordinal);
    public HashSet<string> ToolNames { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Skills { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Programs { get; } = new(StringComparer.Ordinal);
    public HashSet<int> ActiveHours { get; } = [];
    public Mix Attributed { get; set; }
    public HashSet<DateOnly> Days { get; } = [];
}

internal sealed record GlobalBucket(string Name)
{
    public int Calls { get; set; }
    public int Failures { get; set; }
    public long Tokens { get; set; }
    public double Seconds { get; set; }
    public double Usd { get; set; }
    public int Priced { get; set; }
    public long LastAt { get; set; }
}

internal sealed record GlobalStats
{
    public static readonly GlobalStats Empty = new();
    public DashboardQuery Query { get; init; }
    public ImmutableArray<GlobalDay> Days { get; init; } = [];
    public ImmutableArray<GlobalChat> Chats { get; init; } = [];
    public ImmutableArray<GlobalBucket> Models { get; init; } = [];
    public ImmutableArray<GlobalBucket> Purposes { get; init; } = [];
    public ImmutableArray<GlobalBucket> Tools { get; init; } = [];
    public IReadOnlyDictionary<DateOnly, DayTotals> Calendar { get; init; } = new Dictionary<DateOnly, DayTotals>();
    public ImmutableArray<DayTotals> Hours { get; init; } = [];
    public ImmutableArray<HourUsage> WeekdayHours { get; init; } = [];
    public Mix Attributed { get; init; }
    public int MatchedCalls { get; init; }
    public ActivityRanks Observed { get; init; } = ActivityRanks.Empty;
    public DashboardQuality Quality { get; init; } = DashboardQuality.Empty;
    public DashboardComparison? Previous { get; init; }
    public UsageSummary Usage { get; init; }
    public long Input => Usage.Input;
    public long Cached => Usage.Cached;
    public long Output => Usage.Output;
    public long Reasoning => Usage.Reasoning;
    public int Calls { get; init; }
    public int Failures { get; init; }
    public int Turns { get; init; }
    public int ToolCalls { get; init; }
    public int ToolFailures { get; init; }
    public double WaitSeconds { get; init; }
    public double GenerationSeconds { get; init; }
    public double ToolSeconds { get; init; }
    public double Usd { get; init; }
    public int Priced { get; init; }
    public string? Notice { get; init; }
    public long Tokens => Usage.Total;
    public double? CacheHit => Usage.CacheHit;
    public double? Throughput => Quality.Throughput;
}

/// <summary>Reads only counters, event identifiers, and locally retained chat titles and flags.</summary>
internal sealed class GlobalStatisticsStore(string databaseDirectory, string cacheDirectory, ActivityIndex? activity = null)
{
    private SessionPricing? _prices;
    private DateTime _priceStamp;

    public DashboardStamp Stamp()
    {
        static (long Modified, long Length) FileStamp(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? (info.LastWriteTimeUtc.Ticks, info.Length) : default;
        }
        var stats = Path.Combine(databaseDirectory, "statistics.db");
        var chats = Path.Combine(databaseDirectory, "chat-v2.db");
        return new(FileStamp(stats), FileStamp(stats + "-wal"), FileStamp(chats), FileStamp(chats + "-wal"),
            FileStamp(Path.Combine(cacheDirectory, "models-dev.json")), activity?.Version ?? 0);
    }

    public static string PurposeLabel(string key) => key switch
    {
        "chat" => Tr.Of("对话回复", "Chat replies"), "continue" => Tr.Of("继续回复", "Continued replies"),
        "title" => Tr.Of("标题生成", "Title generation"), "subagent" => Tr.Of("子代理", "Subagents"),
        "backfill" => Tr.Of("历史回填", "Backfill"), "compaction" => Tr.Of("上下文压缩", "Compaction"),
        "approval" => Tr.Of("工具审批", "Tool approval"), _ => Tr.Of($"其他用途（{key}）", $"Other purpose ({key})")
    };

    internal static string Purpose(StatisticsModelInvocationPurpose purpose) => purpose switch
    {
        StatisticsModelInvocationPurpose.ChatResponse => "chat", StatisticsModelInvocationPurpose.ContinueResponse => "continue",
        StatisticsModelInvocationPurpose.TopicGeneration => "title", StatisticsModelInvocationPurpose.SubagentResponse => "subagent",
        StatisticsModelInvocationPurpose.Backfill => "backfill", StatisticsModelInvocationPurpose.ContextCompression => "compaction",
        StatisticsModelInvocationPurpose.ToolApproval => "approval", _ => ((int)purpose).ToString()
    };

    public GlobalStats Read(DashboardQuery query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = Path.Combine(databaseDirectory, "statistics.db");
        if (!File.Exists(path)) return GlobalStats.Empty with { Query = query };
        try
        {
            var chats = ReadChats(token, out var hasMetadata);
            var stamp = File.GetLastWriteTimeUtc(Path.Combine(cacheDirectory, "models-dev.json"));
            if (_prices is null || stamp != _priceStamp)
            {
                _prices = SessionPricing.Read(cacheDirectory);
                _priceStamp = stamp;
            }
            using var db = Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            var result = Aggregate(db, tx, query, chats, _prices, activity?.ParentMap(), activity?.Requests.Snapshot(), token);
            tx.Commit();
            if (activity is not null && hasMetadata) result = result with { Observed = activity.Rank(result, token) };
            return hasMetadata ? result : result with { Notice = Tr.Of("会话目录不可用，仍可查看汇总数据。", "Chat list unavailable. Totals are still available.") };
        }
        catch (SqliteException error) when (error.SqliteErrorCode is 5 or 6)
        {
            return GlobalStats.Empty with { Query = query, Notice = Tr.Of("统计库正在写入，请稍后刷新。", "Statistics are busy. Refresh shortly.") };
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException or FormatException or InvalidCastException or OverflowException or ArgumentOutOfRangeException)
        {
            token.ThrowIfCancellationRequested();
            return GlobalStats.Empty with { Query = query, Notice = Tr.Of("暂时无法读取统计数据。", "Statistics are temporarily unavailable.") };
        }
    }

    private static GlobalStats Aggregate(SqliteConnection db, SqliteTransaction tx, DashboardQuery query,
        Dictionary<Guid, GlobalChat> chats, SessionPricing rates, Dictionary<Guid, Guid>? parents,
        IReadOnlyDictionary<Guid, RequestIndex.Batch>? assignments, CancellationToken token)
    {
        var zone = TimeZoneInfo.Local;
        var start = DashboardQuery.Midnight(query.Start, zone);
        var end = DashboardQuery.Midnight(query.End.AddDays(1), zone);
        var previous = DashboardQuery.Midnight(query.Previous, zone);
        var first = Math.Min(previous, DashboardQuery.Midnight(query.CalendarStart, zone));
        var stop = DashboardQuery.Midnight(query.Today.AddDays(1), zone);
        var calendar = new Dictionary<DateOnly, DayTotals>();
        var hours = Enumerable.Range(0, 24).Select(_ => new DayTotals()).ToArray();
        var baseline = new DayTotals();
        var weekdayHours = new HourUsage[7 * 24];
        var attributed = Mix.Zero;
        var matchedCalls = 0;
        var models = new Dictionary<string, GlobalBucket>(StringComparer.OrdinalIgnoreCase);
        var purposes = new Dictionary<string, GlobalBucket>();
        var tools = new Dictionary<string, GlobalBucket>();
        var deviceIds = new HashSet<long>();
        var spans = new List<ActivitySpan>();
        var waits = new List<double>();
        var turns = 0;
        var calls = 0;
        var succeeded = 0;
        var failures = 0;
        var canceled = 0;
        var unfinished = 0;
        var unlinked = 0;
        var priced = 0;
        UsageSummary usage = default;
        var usd = 0d;
        var wait = 0d;
        var generation = 0d;
        var sampledOutput = 0L;
        var sampledSeconds = 0d;

        DayTotals Day(DateOnly date)
        {
            if (!calendar.TryGetValue(date, out var totals)) calendar[date] = totals = new DayTotals();
            return totals;
        }

        Guid Owner(SqliteDataReader row, int turnOwnerColumn)
        {
            var id = Id(row, 0);
            return row.IsDBNull(turnOwnerColumn) && !chats.ContainsKey(id) && parents is not null &&
                parents.TryGetValue(id, out var parent) && parent != Guid.Empty ? parent : id;
        }

        GlobalChat? Visit(Guid id, DateOnly date, long time)
        {
            if (!chats.TryGetValue(id, out var chat)) return null;
            Day(date).Visit(id);
            if (time >= previous && time < start) baseline.Visit(id);
            if (time < start || time >= end) return null;
            chat.Days.Add(date);
            chat.LastAt = Math.Max(chat.LastAt, time);
            return chat;
        }

        // Explicit turn links include nested calls and their tool approvals. Deleted and temporary
        // chats remain part of aggregate usage, but are never reconstructed from stale topic events.
        using (var command = Query("SELECT ChatContextId, CreatedAt FROM TurnEvents WHERE CreatedAt >= $from AND CreatedAt < $to", first, stop))
        using (var r = command.ExecuteReader())
        {
            while (r.Read())
            {
                token.ThrowIfCancellationRequested();
                var time = r.GetInt64(1);
                var chat = Visit(Id(r, 0), DateOnly.FromDateTime(Local(time)), time);
                if (time < start || time >= end) continue;
                turns++;
                if (chat is not null) chat.Turns++;
            }
        }

        using (var command = Query("""
            SELECT coalesce(t.ChatContextId, m.ChatContextId), m.Purpose, m.ModelId, m.StartedAt, m.FinishedAt,
                   m.IsSuccess, m.IsCanceled, m.InputTokenCount, m.CachedInputTokenCount, m.OutputTokenCount,
                   m.ReasoningTokenCount, m.TotalTokenCount, m.GenerationSeconds, m.DeviceId, t.ChatContextId, m.Id
            FROM ModelInvocationEvents AS m LEFT JOIN TurnEvents AS t ON t.Id = m.TurnEventId
            WHERE m.StartedAt >= $from AND m.StartedAt < $to
            """, first, stop))
        using (var r = command.ExecuteReader())
        {
            while (r.Read())
            {
                token.ThrowIfCancellationRequested();
                var id = Owner(r, 14);
                var purpose = (StatisticsModelInvocationPurpose)r.GetInt32(1);
                var model = r.IsDBNull(2) || string.IsNullOrWhiteSpace(r.GetString(2)) ? Tr.Of("模型未记录", "Model not recorded") : r.GetString(2);
                var at = r.GetInt64(3);
                var local = Local(at);
                var date = DateOnly.FromDateTime(local);
                var chat = Visit(id, date, at);
                var report = LedgerUsage.Read(r, 7);
                var i = report.Input.GetValueOrDefault();
                var o = report.Output.GetValueOrDefault();
                var tokens = report.Total.GetValueOrDefault();
                var day = Day(date);
                day.Tokens += tokens;
                day.Calls++;
                if (at < previous || at >= end) continue;
                var amount = tokens > 0 ? rates.Estimate(new RequestInsight(null, model, default, report)) : null;
                day.Usd += amount ?? 0;
                if (amount.HasValue) day.Priced++;
                if (at < start)
                {
                    baseline.Tokens += tokens;
                    baseline.Calls++;
                    baseline.Usd += amount ?? 0;
                    if (amount.HasValue) baseline.Priced++;
                    continue;
                }
                deviceIds.Add(r.GetInt64(13));
                var seconds = Seconds(r, 4, at);
                var isCanceled = !r.IsDBNull(4) && r.GetBoolean(6);
                var hasFailed = !r.IsDBNull(4) && !r.GetBoolean(5) && !isCanceled;
                if (r.IsDBNull(4)) unfinished++;
                else if (isCanceled) canceled++;
                else if (hasFailed) failures++;
                else succeeded++;
                if (seconds > 0)
                {
                    spans.Add(new(new(at, TimeSpan.Zero), new(r.GetInt64(4), TimeSpan.Zero), false));
                    var gen = Math.Min(report.GenerationSeconds.GetValueOrDefault(), seconds);
                    generation += gen;
                    wait += seconds - gen;
                    if (gen > 0 && !hasFailed && !isCanceled) waits.Add(seconds - gen);
                    if (gen >= 0.1 && o > 0 && o / gen <= 1000)
                    {
                        sampledOutput += o;
                        sampledSeconds += gen;
                    }
                }
                calls++;
                usage = usage.Add(report);
                if (amount.HasValue) { usd += amount.Value; priced++; }
                var slot = HourUsage.Index(local);
                weekdayHours[slot] = weekdayHours[slot].Add(tokens);
                var hour = hours[local.Hour];
                hour.Tokens += tokens;
                hour.Calls++;
                hour.Usd += amount ?? 0;
                if (amount.HasValue) hour.Priced++;
                var key = Purpose(purpose);
                Add(models, model, tokens, seconds, hasFailed, amount, at);
                Add(purposes, key, tokens, seconds, hasFailed, amount, at);
                if (chat is null) { unlinked++; continue; }
                hour.Visit(id);
                chat.ActiveHours.Add(slot);
                if (assignments is not null && assignments.TryGetValue(id, out var batch) &&
                    batch.Requests.TryGetValue(Id(r, 15), out var classified) && classified.Total == tokens && tokens > 0)
                {
                    attributed = attributed.Plus(classified);
                    chat.Attributed = chat.Attributed.Plus(classified);
                    matchedCalls++;
                }
                chat.Calls++;
                chat.Usage = chat.Usage.Add(report);
                chat.Seconds += seconds;
                chat.Usd += amount ?? 0;
                if (hasFailed) chat.Failures++;
                if (amount.HasValue) chat.Priced++;
                if (purpose == StatisticsModelInvocationPurpose.SubagentResponse) chat.SubagentCalls++;
                chat.Models.Add(model);
                chat.Purposes.Add(key);
                if (purpose is StatisticsModelInvocationPurpose.ChatResponse or StatisticsModelInvocationPurpose.ContinueResponse &&
                    at >= chat.WindowAt && i > 0 && o > 0 && !hasFailed && !isCanceled && !r.IsDBNull(4))
                {
                    chat.WindowAt = at;
                    chat.LastInput = i;
                    chat.LastWindow = tokens;
                    chat.Model = model;
                }
            }
        }

        var toolCalls = 0;
        var toolFailures = 0;
        var toolSeconds = 0d;
        using (var command = Query("""
            SELECT coalesce(t.ChatContextId, x.ChatContextId), x.FunctionName, x.Status, x.StartedAt, x.FinishedAt, t.ChatContextId
            FROM ToolInvocationEvents AS x LEFT JOIN TurnEvents AS t ON t.Id = x.TurnEventId
            WHERE x.StartedAt >= $from AND x.StartedAt < $to
            """, first, stop))
        using (var r = command.ExecuteReader())
        {
            while (r.Read())
            {
                token.ThrowIfCancellationRequested();
                var at = r.GetInt64(3);
                var chat = Visit(Owner(r, 5), DateOnly.FromDateTime(Local(at)), at);
                if (at < start || at >= end) continue;
                var name = r.IsDBNull(1) ? Tr.Of("工具未记录", "Tool not recorded") : r.GetString(1);
                var status = (StatisticsToolInvocationStatus)r.GetInt32(2);
                var seconds = Seconds(r, 4, at);
                var hasFailed = !r.IsDBNull(4) && status is StatisticsToolInvocationStatus.Error or StatisticsToolInvocationStatus.Denied or
                    StatisticsToolInvocationStatus.Disabled or StatisticsToolInvocationStatus.NotFound;
                toolCalls++;
                toolSeconds += seconds;
                if (hasFailed) toolFailures++;
                if (seconds > 0) spans.Add(new(new(at, TimeSpan.Zero), new(r.GetInt64(4), TimeSpan.Zero), true));
                Add(tools, name, 0, seconds, hasFailed, null, at);
                if (chat is null) continue;
                chat.Tools++;
                chat.ToolNames.Add(name);
                if (hasFailed) chat.Failures++;
            }
        }

        var captures = 0;
        long elements = 0, screenshots = 0, images = 0;
        using (var command = Query("""
            SELECT count(*), coalesce(sum(ElementCount), 0), coalesce(sum(ScreenshotCount), 0), coalesce(sum(ImageCount), 0)
            FROM VisualContextEvents WHERE CreatedAt >= $from AND CreatedAt < $to
            """, start, end))
        {
            try
            {
                using var r = command.ExecuteReader();
                if (r.Read()) { captures = r.GetInt32(0); elements = Count(r, 1); screenshots = Count(r, 2); images = Count(r, 3); }
            }
            catch (SqliteException error) when (error.SqliteErrorCode == 1 && error.Message.Contains("no such", StringComparison.OrdinalIgnoreCase)) { }
        }
        waits.Sort();
        var timing = SessionTiming.Measure(spans, token);
        var quality = new DashboardQuality(succeeded, canceled, unfinished, waits.Count, DashboardMetrics.Percentile(waits, 0.5),
            DashboardMetrics.Percentile(waits, 0.95), sampledSeconds > 0 ? sampledOutput / sampledSeconds : null,
            timing.Active, captures, elements, screenshots, images, deviceIds.Count, unlinked);
        return new GlobalStats
        {
            Query = query, Calendar = calendar, Hours = [.. hours], Quality = quality,
            WeekdayHours = [.. weekdayHours], Attributed = attributed, MatchedCalls = matchedCalls,
            Previous = query.Length.HasValue ? new(baseline.Tokens, baseline.Calls, baseline.Sessions, baseline.Usd, baseline.Priced) : null,
            Days = [.. calendar.Where(p => query.Contains(p.Key)).OrderBy(p => p.Key)
                .Select(p => new GlobalDay(p.Key, p.Value.Tokens, p.Value.Calls, p.Value.Sessions, p.Value.Usd))],
            Chats = [.. chats.Values.Where(c => c.LastAt > 0).OrderByDescending(c => c.LastAt)],
            Models = [.. models.Values.OrderByDescending(b => b.Tokens).ThenBy(b => b.Name, StringComparer.Ordinal)],
            Purposes = [.. purposes.Values.OrderByDescending(b => b.Tokens)], Tools = [.. tools.Values.OrderByDescending(b => b.Calls)],
            Usage = usage, Calls = calls, Turns = turns, Failures = failures,
            ToolCalls = toolCalls, ToolFailures = toolFailures, WaitSeconds = wait, GenerationSeconds = generation, ToolSeconds = toolSeconds,
            Usd = usd, Priced = priced
        };

        DateTime Local(long ticks) => TimeZoneInfo.ConvertTimeFromUtc(new DateTime(ticks, DateTimeKind.Utc), zone);
        SqliteCommand Query(string sql, long from, long to)
        {
            var command = db.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$from", from);
            command.Parameters.AddWithValue("$to", to);
            return command;
        }
    }

    private static long Count(SqliteDataReader row, int index) => row.IsDBNull(index) ? 0 : Math.Max(0, row.GetInt64(index));
    private static Guid Id(SqliteDataReader row, int index) => !row.IsDBNull(index) && Guid.TryParse(row.GetString(index), out var id) ? id : Guid.Empty;
    private static double Seconds(SqliteDataReader row, int end, long at) => row.IsDBNull(end) ? 0 : Math.Max(0, (row.GetInt64(end) - at) / (double)TimeSpan.TicksPerSecond);

    private static void Add(Dictionary<string, GlobalBucket> map, string name, long tokens, double seconds, bool failed, double? usd, long at)
    {
        if (!map.TryGetValue(name, out var bucket)) map[name] = bucket = new(name);
        bucket.Calls++;
        bucket.Tokens += tokens;
        bucket.Seconds += seconds;
        bucket.LastAt = Math.Max(bucket.LastAt, at);
        if (usd.HasValue) { bucket.Usd += usd.Value; bucket.Priced++; }
        if (failed) bucket.Failures++;
    }

    private Dictionary<Guid, GlobalChat> ReadChats(CancellationToken token, out bool hasMetadata)
    {
        var chats = new Dictionary<Guid, GlobalChat>();
        var path = Path.Combine(databaseDirectory, "chat-v2.db");
        hasMetadata = false;
        if (!File.Exists(path)) return chats;
        try
        {
            using var db = Open(path);
            using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Chats') WHERE name='CreatedAt' COLLATE NOCASE";
            var creation = command.ExecuteScalar() is 1L ? "CreatedAt" : "NULL";
            command.CommandText = $"SELECT Id, Topic, UpdatedAt, ArchivedAt, IsPinned, {creation} FROM Chats WHERE IsTemporary = 0";
            using var r = command.ExecuteReader();
            while (r.Read())
            {
                token.ThrowIfCancellationRequested();
                var id = Id(r, 0);
                if (id == Guid.Empty) continue;
                var title = r.IsDBNull(1) || string.IsNullOrWhiteSpace(r.GetString(1)) ? Tr.Of("未命名会话", "Untitled chat") : r.GetString(1);
                var ticks = r.IsDBNull(5) ? 0 : r.GetInt64(5);
                chats[id] = new(id, title, new(r.GetInt64(2), TimeSpan.Zero), !r.IsDBNull(3), r.GetBoolean(4))
                {
                    WorkspaceDay = ticks > 0 && ticks <= DateTime.MaxValue.Ticks ? DateOnly.FromDateTime(new DateTime(ticks, DateTimeKind.Utc)) : null
                };
            }
            hasMetadata = true;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidCastException or FormatException or ArgumentOutOfRangeException) { }
        return chats;
    }

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 1
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }
}
