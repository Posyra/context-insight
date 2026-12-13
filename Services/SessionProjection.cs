using System.Collections.Immutable;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

internal sealed record ReplySummary(ImmutableArray<StepInfo> Steps, TurnMetrics Metrics)
{
    /// <summary>All assistant nodes in a turn share one slice and one rollup.</summary>
    public static IReadOnlyDictionary<Guid, ReplySummary> Index(SessionAnalysis analysis, CancellationToken token = default)
    {
        var result = new Dictionary<Guid, ReplySummary>(analysis.Turns.Length);
        foreach (var turn in analysis.Turns)
        {
            token.ThrowIfCancellationRequested();
            if (turn.StepCount == 0) continue;
            var steps = analysis.Steps.Slice(turn.FirstStep, turn.StepCount);
            var summary = new ReplySummary(steps, TurnMetrics.From(steps));
            foreach (var step in steps) result[step.NodeId] = summary;
        }
        return result;
    }
}

/// <summary>One completed match, including the exact ledger used for its per-request prices.</summary>
internal sealed record SessionProjection(SessionAnalysis Analysis, SessionHistory? History, CostSummary Cost,
    IReadOnlyDictionary<Guid, ReplySummary> Replies, bool Preview)
{
    public RequestIndex.Batch? Attribution { get; init; }

    public static SessionProjection Empty(Guid id) => new(SessionAnalysis.Empty(id), null, CostSummary.None,
        ImmutableDictionary<Guid, ReplySummary>.Empty, false);

    public static SessionProjection Build(SessionAnalysis source, SessionHistory? history, SessionPricing? rates,
        bool preview, CancellationToken token, bool collectAttribution = false, bool calibrateTools = true)
    {
        token.ThrowIfCancellationRequested();
        if (history?.ChatId != source.ChatId) history = null;
        var analysis = UsageReconciliation.Match(source, history, rates, out var cost, token, calibrateTools);
        if (!preview) analysis = analysis.CountsOnly();
        return new(analysis, history, cost, ReplySummary.Index(analysis, token), preview)
        { Attribution = collectAttribution ? RequestIndex.Prepare(analysis, token) : null };
    }
}
