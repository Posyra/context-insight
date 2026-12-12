using Everywhere.Statistics;

namespace Posyra.ContextInsight.Services;

internal enum TimelineLane { Model, Tool, Visual }
internal enum TimelineOutcome { Succeeded, Failed, Canceled, Running, Recorded, Unknown }
internal sealed record TimelineVisual(StatisticsVisualContextSource Source, long Elements, long Screenshots, long Images);

/// <summary>One host statistics row. A tool's RequestId is present only for a matched invocation in this chat.</summary>
internal sealed record TimelineEvent(string Id, TimelineLane Lane, Guid? NodeId, Guid? RequestId,
    DateTimeOffset Started, DateTimeOffset? Finished, TimelineOutcome Outcome)
{
    public string? Name { get; init; }
    public UsageTotals? Tokens { get; init; }
    public StatisticsModelInvocationPurpose? Purpose { get; init; }
    public StatisticsToolInvocationStatus? ToolStatus { get; init; }
    public TimelineVisual? Visual { get; init; }
    public Guid? ExecutionTurnId { get; init; }
    public double? DurationSeconds => Finished >= Started ? (Finished.Value - Started).TotalSeconds : null;
}

/// <summary>Chronological views of the same immutable event objects. Only model records own token usage.</summary>
internal sealed class SessionTimeline
{
    public static readonly SessionTimeline Empty = new([]);
    private readonly ILookup<Guid?, TimelineEvent> _byRequest;
    private readonly ILookup<Guid?, TimelineEvent> _byNode;
    private readonly ILookup<Guid, TimelineEvent> _byExecution;
    public IReadOnlyList<TimelineEvent> Events { get; }

    public SessionTimeline(IEnumerable<TimelineEvent> events)
    {
        var ordered = events.OrderBy(e => e.Started).ThenBy(e => e.Lane).ThenBy(e => e.Id, StringComparer.Ordinal).ToArray();
        Events = ordered;
        _byRequest = ordered.Where(e => e.RequestId.HasValue).ToLookup(e => e.RequestId);
        _byNode = ordered.ToLookup(e => e.NodeId);
        _byExecution = ordered.Where(e => e.ExecutionTurnId.HasValue).ToLookup(e => e.ExecutionTurnId!.Value);
    }

    public IEnumerable<TimelineEvent> ForRequest(Guid invocationId) => _byRequest[invocationId];
    public IEnumerable<TimelineEvent> ForTurn(Guid? assistantNodeId) => _byNode[assistantNodeId];
    public IEnumerable<TimelineEvent> ForReplyExecution(Guid node)
    {
        var direct = _byNode[node];
        var ids = direct.Where(e => e.ExecutionTurnId.HasValue).Select(e => e.ExecutionTurnId!.Value).Distinct().ToArray();
        if (ids.Length == 0) return direct;
        // The host may split an assistant response into multiple nodes at a compaction or steer.
        // Reunite only explicit execution keys. Equal model names and adjacent timestamps are insufficient.
        return direct.Where(e => !e.ExecutionTurnId.HasValue).Concat(ids.SelectMany(id => _byExecution[id]))
            .OrderBy(e => e.Started).ThenBy(e => e.Lane).ThenBy(e => e.Id, StringComparer.Ordinal);
    }
    public bool HasUnassigned => _byNode.Contains(null);
}

internal static class TimelineOverlap
{
    // Each result counts the other positive-length intervals intersecting this event, not a peak concurrency.
    // Half-open intervals can touch without overlapping. Open calls keep an unknown end; a capture is a point.
    public static int[] Count(IReadOnlyList<TimelineEvent> events)
    {
        var starts = new List<long>(events.Count);
        var ends = new List<long>(events.Count);
        foreach (var item in events)
        {
            if (End(item) is not { } end) continue;
            starts.Add(item.Started.UtcTicks);
            ends.Add(end);
        }
        starts.Sort();
        ends.Sort();
        var results = new int[events.Count];
        for (var i = 0; i < events.Count; i++)
        {
            if (End(events[i]) is not { } end) continue;
            results[i] = Before(starts, end) - Before(ends, events[i].Started.UtcTicks + 1) - 1;
        }
        return results;
    }

    private static long? End(TimelineEvent item) => item.Outcome == TimelineOutcome.Running ? long.MaxValue :
        item.Finished > item.Started ? item.Finished.Value.UtcTicks : null;

    private static int Before(List<long> sorted, long target)
    {
        int low = 0, high = sorted.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (sorted[mid] < target) low = mid + 1;
            else high = mid;
        }
        return low;
    }
}