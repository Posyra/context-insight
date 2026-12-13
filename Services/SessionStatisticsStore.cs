using System.Runtime.CompilerServices;
using Everywhere.Statistics;
using Microsoft.Data.Sqlite;

[assembly: InternalsVisibleTo("ContextInsight.Proof")]

namespace Posyra.ContextInsight.Services;

/// <summary>Reads one consistent snapshot of the host's content-free statistics for a single chat.</summary>
internal sealed class SessionStatisticsStore(string databaseDirectory)
{
    private static readonly UsageTotals UnknownUsage = new(null, null, null, null, null, null);
    // The shared count fields are non-nullable. The formatter and exporter reserve negatives for unavailable counts.
    private const int UnknownCount = -1;
    private readonly string _databasePath = Path.Combine(databaseDirectory, "statistics.db");

    public SessionHistory Read(Guid chatId, CancellationToken token, bool includeNested = true, IReadOnlyList<Guid>? childIds = null)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(_databasePath)) return Unavailable(chatId, "Statistics database is unavailable.");

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private,
                Pooling = false,
                DefaultTimeout = 1
            }.ToString());
            connection.Open();
            // A deferred transaction takes a read snapshot even when the host is appending to its WAL.
            using var transaction = connection.BeginTransaction(deferred: true);
            var upperId = chatId.ToString("D").ToUpperInvariant();
            var lowerId = chatId.ToString("D");
            var incompleteSchema = false;

            HashSet<string> ColumnNames(string table)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"PRAGMA table_info({table})";
                using var reader = command.ExecuteReader();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (reader.Read()) names.Add(reader.GetString(1));
                return names;
            }

            var turnColumns = ColumnNames("TurnEvents");
            var matchOwners = includeNested && turnColumns.Contains("Id") && turnColumns.Contains("ChatContextId");
            var childParameters = includeNested && childIds is { Count: > 0 }
                ? childIds.SelectMany((id, i) => new[] { ($"$child{i}u", id.ToString("D").ToUpperInvariant()), ($"$child{i}l", id.ToString("D")) }).ToArray()
                : [];
            var contextIds = "$upper, $lower" + string.Concat(childParameters.Select(p => "," + p.Item1));
            List<T> ReadRows<T>(string select, Func<SqliteDataReader, T> project, out bool available, bool hasTurn = false)
            {
                token.ThrowIfCancellationRequested();
                available = true;
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                // A nested request carries its own chat ID but belongs to the parent's execution.
                // Match the dashboard's COALESCE(turn.ChatContextId, event.ChatContextId) using
                // both the host's TurnEventId and ChatContextId indexes instead of scanning events.
                command.CommandText = select + (matchOwners && hasTurn ? $"""
                     AS ev WHERE ev.TurnEventId IN (SELECT Id FROM TurnEvents WHERE ChatContextId IN ($upper, $lower))
                       OR (ev.ChatContextId IN ({contextIds}) AND NOT EXISTS (
                           SELECT 1 FROM TurnEvents AS t WHERE t.Id = ev.TurnEventId AND t.ChatContextId IS NOT NULL))
                    """ : " WHERE ChatContextId IN ($upper, $lower)");
                if (matchOwners && hasTurn)
                    foreach (var (key, value) in childParameters) command.Parameters.AddWithValue(key, value);
                command.Parameters.AddWithValue("$upper", upperId);
                command.Parameters.AddWithValue("$lower", lowerId);
                var rows = new List<T>();
                try
                {
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        token.ThrowIfCancellationRequested();
                        rows.Add(project(reader));
                    }
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 1 &&
                    (ex.Message.Contains("no such table:", StringComparison.OrdinalIgnoreCase) ||
                     ex.Message.Contains("no such column:", StringComparison.OrdinalIgnoreCase)))
                {
                    // A missing table or scope column makes only this source unavailable.
                    available = false;
                    incompleteSchema = true;
                }

                return rows;
            }

            var turns = ReadRows($"SELECT Id, {(turnColumns.Contains("AssistantChatNodeId") ? "AssistantChatNodeId" : "NULL")}, CreatedAt FROM TurnEvents",
                r => new TurnRow(r.GetGuid(0), OptionalGuid(r, 1), Timestamp(r, 2)), out _);
            var purposeColumn = ColumnNames("ModelInvocationEvents").Contains("Purpose") ? "Purpose" : "NULL";
            var models = ReadRows($"""
                SELECT Id, TurnEventId, AssistantChatNodeId, ModelId, StartedAt, FinishedAt, IsSuccess, IsCanceled,
                       InputTokenCount, CachedInputTokenCount, OutputTokenCount, ReasoningTokenCount,
                       TotalTokenCount, GenerationSeconds, {purposeColumn}, ChatContextId
                FROM ModelInvocationEvents
                """, ReadModel, out var modelsAvailable, hasTurn: true);
            var toolGuid = ColumnNames("ToolInvocationEvents").Contains("Id");
            var tools = ReadRows($"""
                SELECT TurnEventId, ModelInvocationEventId, PluginKey, FunctionName, Status, StartedAt, FinishedAt, {(toolGuid ? "Id" : "rowid")}
                FROM ToolInvocationEvents
                """, r => new ToolCall(EventKey("tool", r, 7, toolGuid), OptionalGuid(r, 0), OptionalGuid(r, 1), OptionalText(r, 2), OptionalText(r, 3),
                    (StatisticsToolInvocationStatus)r.GetInt32(4), ReadInterval(r, 5)), out var toolsAvailable, hasTurn: true);
            var visualColumns = ColumnNames("VisualContextEvents");
            string VisualColumn(string name) => visualColumns.Contains(name) ? name : "NULL";
            var visualGuid = visualColumns.Contains("Id");
            var visual = ReadRows($"""
                SELECT {(visualGuid ? "Id" : "rowid")}, {VisualColumn("TurnEventId")}, {VisualColumn("Source")}, {VisualColumn("CreatedAt")},
                       ElementCount, ScreenshotCount, ImageCount
                FROM VisualContextEvents
                """, r => new VisualRow(EventKey("visual", r, 0, visualGuid), OptionalGuid(r, 1), r.IsDBNull(2) ? null : r.GetInt32(2),
                    r.IsDBNull(3) ? null : Timestamp(r, 3), r.GetInt64(4), r.GetInt64(5), r.GetInt64(6)), out var visualAvailable, hasTurn: visualColumns.Contains("TurnEventId"));
            if (visualAvailable && (!visualColumns.Contains("Source") || !visualColumns.Contains("CreatedAt"))) incompleteSchema = true;
            transaction.Commit();
            token.ThrowIfCancellationRequested();

            var (turnInsights, requestInsights, timeline) = BuildTurnDetails(turns, models, tools, visual, modelsAvailable, toolsAvailable, token);
            var toolInsights = tools.GroupBy(t => (t.Plugin, t.Function)).Select(group =>
            {
                token.ThrowIfCancellationRequested();
                // Cumulative invocation-seconds per tool, including concurrent invocations of that tool.
                return new SessionTool(group.First().Name ?? "—", group.Count(), SumDuration(group), group.Count(t => t.Failed));
            }).OrderByDescending(t => t.Seconds).ThenBy(t => t.Name, StringComparer.Ordinal).ToArray();
            var days = models.GroupBy(m => DateOnly.FromDateTime(m.Time.Start.LocalDateTime)).Select(group =>
                new SessionDay(group.Key, SumTokens(group.Select(m => m.Usage.Total)), group.Count()))
                .OrderBy(d => d.Day).ToArray();

            var result = new SessionHistory(chatId, turnInsights, SumUsage(models), modelsAvailable ? models.Count : UnknownCount,
                modelsAvailable ? models.Count(m => m.Failed) : UnknownCount, modelsAvailable ? models.Count(m => m.Canceled) : UnknownCount,
                toolInsights, days, visualAvailable ? visual.Count : UnknownCount, visualAvailable ? visual.Sum(v => v.Elements) : UnknownCount,
                visualAvailable ? visual.Sum(v => v.Screenshots) : UnknownCount, visualAvailable ? visual.Sum(v => v.Images) : UnknownCount,
                incompleteSchema ? "Some statistics are unavailable in this database schema." : null)
            {
                Requests = requestInsights, Timeline = timeline,
                VisualSources = visual.Where(v => v.Source.HasValue && v.Created.HasValue).GroupBy(v => v.Source!.Value)
                    .Select(g => new VisualSource(g.Key, g.Count(), g.Sum(v => v.Elements), g.Sum(v => v.Screenshots), g.Sum(v => v.Images),
                        g.Max(v => v.Created!.Value))).OrderByDescending(v => v.Latest).ThenBy(v => v.Source).ToArray(),
                UsageCoverage = modelsAvailable ? UsageSummary.Measure(requestInsights, token) : null,
                Timing = modelsAvailable && toolsAvailable ? SessionTiming.Measure(models.Select(m => new ActivitySpan(m.Time.Start, m.Time.End, false))
                    .Concat(tools.Select(t => new ActivitySpan(t.Time.Start, t.Time.End, true))), token) : null
            };
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (SqliteException ex)
        {
            token.ThrowIfCancellationRequested();
            return Unavailable(chatId, ex.SqliteErrorCode is 5 or 6
                ? "Statistics database is busy."
                : "Statistics database could not be read.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or
                                   InvalidCastException or OverflowException or ArgumentOutOfRangeException)
        {
            token.ThrowIfCancellationRequested();
            return Unavailable(chatId, "Statistics database could not be read.");
        }
    }

    private static (Dictionary<Guid, TurnInsight> Turns, RequestInsight[] Requests, SessionTimeline Timeline) BuildTurnDetails(
        List<TurnRow> turns, List<ModelCall> models, List<ToolCall> tools, List<VisualRow> visual,
        bool modelsAvailable, bool toolsAvailable, CancellationToken token)
    {
        var declaredNodes = turns.Where(t => t.NodeId.HasValue).ToDictionary(t => t.Id, t => t.NodeId!.Value);
        var nodeByModel = new Dictionary<Guid, Guid?>();
        // Live turn rows often lack AssistantChatNodeId. A turn-only tool link is usable when all
        // of the node evidence for that turn agrees. Compression or branching can make it ambiguous.
        var nodeByTurn = declaredNodes.ToDictionary(p => p.Key, p => (Guid?)p.Value);
        foreach (var model in models)
        {
            token.ThrowIfCancellationRequested();
            var node = model.NodeId;
            if (node is null && model.TurnId is { } declaredTurn && declaredNodes.TryGetValue(declaredTurn, out var declaredNode))
                node = declaredNode;
            nodeByModel.Add(model.Id, node);
            if (model.TurnId is not { } turnId || node is null) continue;
            if (!nodeByTurn.TryAdd(turnId, node) && nodeByTurn[turnId] != node) nodeByTurn[turnId] = null;
        }

        var modelsByNode = models.ToLookup(m => nodeByModel[m.Id]);
        Guid? TurnNode(Guid? turn) => turn is { } id ? nodeByTurn.GetValueOrDefault(id) : null;
        // Resolve each tool event once. Its invocation link is more specific than its turn link.
        var toolsByNode = tools.ToLookup(t => t.InvocationId is { } modelId ? nodeByModel.GetValueOrDefault(modelId) : TurnNode(t.TurnId));
        var anchors = turns.Where(t => t.NodeId.HasValue).ToLookup(t => t.NodeId!.Value, t => t.Created);
        var nodes = declaredNodes.Values.Concat(nodeByModel.Values.Where(n => n.HasValue).Select(n => n!.Value)).Distinct();
        var result = new Dictionary<Guid, TurnInsight>();
        foreach (var node in nodes)
        {
            token.ThrowIfCancellationRequested();
            var requests = modelsByNode[node].ToArray();
            var calls = toolsByNode[node].ToArray();
            var intervals = requests.Select(m => m.Time).Concat(calls.Select(t => t.Time)).ToArray();
            var started = anchors[node].Concat(intervals.Select(i => i.Start)).Min();
            // Observed wall span includes gaps and tools. Any still-open interval leaves the end unknown.
            double? elapsed = intervals.Length > 0 && intervals.All(i => i.Complete)
                ? (intervals.Max(i => i.End!.Value) - started).TotalSeconds : null;
            // Only a single known model identity can price the summed usage of this node.
            var model = requests.FirstOrDefault()?.Model;
            if (requests.Any(r => r.Model != model)) model = null;
            result.Add(node, new TurnInsight(node, started, model ?? string.Empty, SumUsage(requests),
                modelsAvailable ? requests.Length : UnknownCount, toolsAvailable ? calls.Length : UnknownCount,
                modelsAvailable ? requests.Count(m => m.Failed) : UnknownCount, modelsAvailable ? requests.Count(m => m.Canceled) : UnknownCount, elapsed,
                toolsAvailable ? ToolWallSeconds(calls) : null) { InProgress = intervals.Any(i => i.End is null) });
        }

        // Retain each request's model and independent usage report for pricing mixed-model turns
        // and auxiliary calls without an assistant node. There is no per-tool billing record.
        var requestInsights = models.OrderBy(m => m.Time.Start).ThenBy(m => m.Id)
            .Select(m => new RequestInsight(nodeByModel[m.Id], m.Model ?? string.Empty, m.Time.Start, m.Usage)
            { InvocationId = m.Id, Purpose = m.Purpose, OriginChatId = m.Origin, Succeeded = m.Outcome == TimelineOutcome.Succeeded }).ToArray();
        var events = new List<TimelineEvent>(models.Count + tools.Count + visual.Count);
        foreach (var model in models)
        {
            token.ThrowIfCancellationRequested();
            events.Add(new TimelineEvent($"model.{model.Id:N}", TimelineLane.Model, nodeByModel[model.Id], model.Id,
                model.Time.Start, model.Time.End, model.Outcome) { Name = model.Model, Tokens = model.Usage, Purpose = model.Purpose,
                    ExecutionTurnId = model.TurnId });
        }
        foreach (var node in toolsByNode)
        foreach (var tool in node)
        {
            token.ThrowIfCancellationRequested();
            Guid? request = tool.InvocationId is { } id && nodeByModel.ContainsKey(id) ? id : null;
            events.Add(new TimelineEvent(tool.Id, TimelineLane.Tool, node.Key, request, tool.Time.Start, tool.Time.End, tool.Outcome)
                { Name = tool.Name, ToolStatus = tool.Time.End.HasValue ? tool.Status : null,
                    ExecutionTurnId = tool.InvocationId.HasValue && !request.HasValue ? null : tool.TurnId });
        }
        foreach (var capture in visual)
        {
            token.ThrowIfCancellationRequested();
            if (capture.Created is not { } at || capture.Source is not { } source) continue;
            events.Add(new TimelineEvent(capture.Id, TimelineLane.Visual, TurnNode(capture.TurnId), null, at, null, TimelineOutcome.Recorded)
                { Visual = new((StatisticsVisualContextSource)source, capture.Elements, capture.Screenshots, capture.Images), ExecutionTurnId = capture.TurnId });
        }
        return (result, requestInsights, new SessionTimeline(events));
    }

    private static ModelCall ReadModel(SqliteDataReader r)
    {
        var time = ReadInterval(r, 4);
        var canceled = time.End.HasValue && r.GetBoolean(7);
        var failed = time.End.HasValue && !canceled && !r.GetBoolean(6);
        var usage = LedgerUsage.Read(r, 8);
        return new ModelCall(r.GetGuid(0), OptionalGuid(r, 1), OptionalGuid(r, 2), OptionalText(r, 3), time, failed, canceled, usage,
            r.IsDBNull(14) ? null : (StatisticsModelInvocationPurpose)r.GetInt32(14), OptionalGuid(r, 15));
    }

    private static UsageTotals SumUsage(IReadOnlyCollection<ModelCall> calls) => calls.Count == 0 ? UnknownUsage : new(
        SumTokens(calls.Select(m => m.Usage.Input)), SumTokens(calls.Select(m => m.Usage.Cached)),
        SumTokens(calls.Select(m => m.Usage.Output)), SumTokens(calls.Select(m => m.Usage.Reasoning)),
        SumTokens(calls.Select(m => m.Usage.Total)), SumSeconds(calls.Select(m => m.Usage.GenerationSeconds)));

    private static long? SumTokens(IEnumerable<long?> values)
    {
        long sum = 0;
        foreach (var value in values)
        {
            if (value is not { } count) continue;
            if (count > long.MaxValue - sum) return null;
            sum += count;
        }
        return sum > 0 ? sum : null;
    }

    private static double? SumSeconds(IEnumerable<double?> values)
    {
        double sum = 0;
        foreach (var value in values)
        {
            if (value is not { } seconds) return null;
            sum += seconds;
        }
        return double.IsFinite(sum) ? sum : null;
    }

    private static double? SumDuration(IEnumerable<ToolCall> calls) => SumSeconds(calls.Select(t =>
        t.Time.Complete ? (double?)(t.Time.End!.Value - t.Time.Start).TotalSeconds : null));

    private static double? ToolWallSeconds(ToolCall[] calls)
    {
        // Union of the intervals during which at least one attributed tool was running.
        long coveredTicks = 0;
        long coveredThrough = 0;
        foreach (var time in calls.Select(t => t.Time).OrderBy(i => i.Start))
        {
            if (!time.Complete) return null;
            var end = time.End!.Value.UtcTicks;
            if (end <= coveredThrough) continue;
            coveredTicks += end - Math.Max(coveredThrough, time.Start.UtcTicks);
            coveredThrough = end;
        }
        return TimeSpan.FromTicks(coveredTicks).TotalSeconds;
    }

    // StatisticsDbContext.DateTimeOffsetToTicksConverter stores DateTimeOffset.UtcTicks (year 0001 epoch).
    private static DateTimeOffset Timestamp(SqliteDataReader r, int ordinal) => new(r.GetInt64(ordinal), TimeSpan.Zero);
    private static Interval ReadInterval(SqliteDataReader r, int start) =>
        new(Timestamp(r, start), r.IsDBNull(start + 1) ? null : Timestamp(r, start + 1));
    private static Guid? OptionalGuid(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetGuid(i);
    private static string EventKey(string lane, SqliteDataReader r, int i, bool guid) => guid ? $"{lane}.{r.GetGuid(i):N}"
        : FormattableString.Invariant($"{lane}.row-{r.GetInt64(i)}");
    private static string? OptionalText(SqliteDataReader r, int i)
    {
        var text = r.IsDBNull(i) ? null : r.GetString(i);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static SessionHistory Unavailable(Guid chatId, string notice) =>
        new(chatId, new Dictionary<Guid, TurnInsight>(), UnknownUsage, UnknownCount, UnknownCount, UnknownCount, [], [],
            UnknownCount, UnknownCount, UnknownCount, UnknownCount, notice);

    private sealed record TurnRow(Guid Id, Guid? NodeId, DateTimeOffset Created);
    private sealed record VisualRow(string Id, Guid? TurnId, int? Source, DateTimeOffset? Created, long Elements, long Screenshots, long Images);
    private readonly record struct Interval(DateTimeOffset Start, DateTimeOffset? End)
    {
        public bool Complete => End >= Start;
    }
    private sealed record ModelCall(Guid Id, Guid? TurnId, Guid? NodeId, string? Model, Interval Time,
        bool Failed, bool Canceled, UsageTotals Usage, StatisticsModelInvocationPurpose? Purpose, Guid? Origin)
    {
        public TimelineOutcome Outcome => Time.End is null ? TimelineOutcome.Running : Canceled ? TimelineOutcome.Canceled :
            Failed ? TimelineOutcome.Failed : TimelineOutcome.Succeeded;
    }
    private sealed record ToolCall(string Id, Guid? TurnId, Guid? InvocationId, string? Plugin, string? Function,
        StatisticsToolInvocationStatus Status, Interval Time)
    {
        public string? Name => Plugin is null ? Function : Function is null ? Plugin : $"{Plugin}.{Function}";
        // At StartToolInvocationAsync the host sets a provisional Error status, even for successful calls.
        public TimelineOutcome Outcome => Time.End is null ? TimelineOutcome.Running : Status switch
        {
            StatisticsToolInvocationStatus.Success => TimelineOutcome.Succeeded,
            StatisticsToolInvocationStatus.Canceled => TimelineOutcome.Canceled,
            StatisticsToolInvocationStatus.Denied or StatisticsToolInvocationStatus.Disabled or
                StatisticsToolInvocationStatus.NotFound or StatisticsToolInvocationStatus.Error => TimelineOutcome.Failed,
            _ => TimelineOutcome.Unknown
        };
        public bool Failed => Outcome == TimelineOutcome.Failed;
    }
}