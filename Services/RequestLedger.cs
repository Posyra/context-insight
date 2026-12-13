using Everywhere.Statistics;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

internal enum RequestLink { Step, Agent, Auxiliary, Attempt, Unfinished, MissingNode, OutsideBranch, MissingSpan }

/// <summary>A statistical record can exist without any surviving text in the selected branch.</summary>
internal readonly record struct LedgerEntry(RequestInsight Request, TimelineOutcome Outcome, RequestLink Link,
    int? Step, double? Seconds)
{
    public bool Related => Link is RequestLink.Agent or RequestLink.Auxiliary;
    public bool Unlinked => Step is null && !Related;
}

internal static class RequestLedger
{
    /// <summary>Build on demand, newest first. No label, invocation order or time-based guesses.</summary>
    public static LedgerEntry[] Read(SessionAnalysis branch, SessionHistory history)
    {
        if (history.ChatId != branch.ChatId || history.Requests.Count == 0) return [];
        var nodes = new HashSet<Guid>();
        var linked = new Dictionary<Guid, int>();
        foreach (var step in branch.Steps)
        {
            nodes.Add(step.NodeId);
            if (step.Actual is { } actual) linked.TryAdd(actual.InvocationId, step.Index);
        }
        var entries = new LedgerEntry[history.Requests.Count];
        for (var i = 0; i < entries.Length; i++)
        {
            var request = history.Requests[entries.Length - 1 - i];
            var call = request.InvocationId is { } id
                ? history.Timeline.ForRequest(id).FirstOrDefault(e => e.Lane == TimelineLane.Model) : null;
            var outcome = call?.Outcome ?? (request.Succeeded ? TimelineOutcome.Succeeded : TimelineOutcome.Unknown);
            int? step = request.InvocationId is { } key && linked.TryGetValue(key, out var index) ? index : null;
            var link = request switch
            {
                _ when step.HasValue => RequestLink.Step,
                { Purpose: StatisticsModelInvocationPurpose.SubagentResponse } => RequestLink.Agent,
                { OriginChatId: { } origin } when origin != branch.ChatId => RequestLink.Agent,
                { Purpose: not (null or StatisticsModelInvocationPurpose.ChatResponse or StatisticsModelInvocationPurpose.ContinueResponse) } => RequestLink.Auxiliary,
                _ when outcome is TimelineOutcome.Running => RequestLink.Unfinished,
                _ when outcome is TimelineOutcome.Canceled or TimelineOutcome.Failed => RequestLink.Attempt,
                { NodeId: null } => RequestLink.MissingNode,
                { NodeId: { } node } when !nodes.Contains(node) => RequestLink.OutsideBranch,
                _ => RequestLink.MissingSpan
            };
            entries[i] = new(request, outcome, link, step, call?.DurationSeconds);
        }
        return entries;
    }
}
