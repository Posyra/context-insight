using System.Collections.Immutable;
using Everywhere.Statistics;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

/// <summary>
/// Keeps the local reconstruction intact. Provider readings constrain a separate, additive breakdown.
/// A generation's reasoning count is never evidence that the next request replays the full amount.
/// </summary>
internal static class UsageReconciliation
{
    public static SessionAnalysis Match(SessionAnalysis analysis, SessionHistory? history, SessionPricing? rates, out CostSummary cost,
        CancellationToken token = default, bool calibrateTools = true)
    {
        cost = CostSummary.None;
        if (history is null || history.ChatId != analysis.ChatId) return analysis;
        var prices = new Dictionary<Guid, double>();
        var usd = 0d;
        var priced = 0;
        foreach (var request in history.Requests)
        {
            token.ThrowIfCancellationRequested();
            if (rates?.Estimate(request) is not { } amount) continue;
            usd += amount;
            priced++;
            if (request.InvocationId is { } id) prices[id] = amount;
        }
        cost = new(priced > 0 ? usd : null, priced, history.Requests.Count);

        var events = analysis.Events.ToBuilder();
        var steps = analysis.Steps.ToBuilder();
        string? lastModel = null;
        foreach (var group in analysis.Steps.GroupBy(s => s.NodeId))
        {
            token.ThrowIfCancellationRequested();
            var calls = history.Timeline.ForTurn(group.Key).Where(IsConversation).ToArray();
            var cursor = 0;
            var retries = 0;
            var lastIndex = group.Last().Index;
            foreach (var step in group)
            {
                token.ThrowIfCancellationRequested();
                TimelineEvent? call = null;
                while (cursor < calls.Length)
                {
                    var candidate = calls[cursor];
                    // A missing row or a missing span must not shift every subsequent reading.
                    if (step.Finished is { } end && (candidate.Started - end).TotalSeconds > 1) break;
                    cursor++;
                    if (candidate.Outcome is TimelineOutcome.Failed or TimelineOutcome.Canceled)
                    {
                        var terminal = candidate.Outcome == TimelineOutcome.Canceled ? EventKind.Canceled : EventKind.Error;
                        if (step.Index != lastIndex || cursor != calls.Length || !step.Flags.Contains(terminal))
                        {
                            retries++;
                            continue;
                        }
                    }
                    if (candidate.Finished is { } finished && (step.Started - finished).TotalSeconds > 1)
                    {
                        retries = 0;
                        continue;
                    }
                    call = candidate;
                    break;
                }
                if (call is null) continue;
                var u = call.Tokens;
                if (call.RequestId is not { } id) continue;
                var actual = new StepActual(id, call.Name ?? string.Empty, u?.Input, u?.Cached, u?.Output, u?.Reasoning,
                    call.DurationSeconds, u?.GenerationSeconds, retries) { Finished = call.Finished, ReportedTotal = u?.Total, IsSuccess = call.Outcome == TimelineOutcome.Succeeded };
                retries = 0;
                steps[step.Index] = step with { Actual = actual, UsdCost = prices.TryGetValue(id, out var amount) ? amount : null };
                if (lastModel is not null && actual.Model.Length > 0 && actual.Model != lastModel)
                {
                    events.Add(new(EventKind.ModelSwitch, call.Started, step.Index, step.Turn, $"{lastModel} → {actual.Model}",
                        Tr.Of("模型变更可能影响前缀复用。", "A model change can affect prefix reuse."), null, step.NodeId));
                    steps[step.Index] = steps[step.Index] with { Flags = step.Flags.Add(EventKind.ModelSwitch) };
                }
                if (actual.Model.Length > 0) lastModel = actual.Model;
            }
        }
        var matched = analysis with
        {
            Steps = steps.ToImmutable(), Events = [.. events.OrderBy(e => e.Time)],
            Agents = MatchAgents(analysis.Agents, history.Requests, prices)
        };
        return Reconcile(matched, history.Requests, token, calibrateTools);
    }

    private static ImmutableArray<AgentInfo> MatchAgents(ImmutableArray<AgentInfo> agents, IReadOnlyList<RequestInsight> requests,
        IReadOnlyDictionary<Guid, double> prices)
    {
        if (agents.IsEmpty) return agents;
        var byAgent = requests.Where(r => r.OriginChatId.HasValue).ToLookup(r => r.OriginChatId!.Value);
        var result = agents.ToBuilder();
        for (var index = 0; index < agents.Length; index++)
        {
            var agent = agents[index];
            UsageSummary usage = default;
            RequestInsight? last = null;
            var cost = 0d;
            var priced = 0;
            foreach (var request in byAgent[agent.ChatId])
            {
                // One reusable ID can own several incompatible histories. The session ledger keeps
                // all rows, but a branch card can claim only invocations tied to its assistant nodes.
                if (agent.BranchNodes is { } nodes && (request.NodeId is not { } node || !nodes.Contains(node))) continue;
                usage = usage.Add(request.Tokens);
                if (request.InvocationId is { } id && prices.TryGetValue(id, out var amount)) { priced++; cost += amount; }
                // Earlier turns still contribute to the total. Only an identified latest reply
                // can restore the current window of a reusable agent after a partial history load.
                if (agent.BranchNodes is not null && agent.LatestAssistantId != request.NodeId) continue;
                if (!request.Succeeded || request.Tokens.Total is not > 0 || last?.Started > request.Started) continue;
                if (request.Purpose is StatisticsModelInvocationPurpose.SubagentResponse or StatisticsModelInvocationPurpose.ChatResponse or
                    StatisticsModelInvocationPurpose.ContinueResponse) last = request;
            }
            if (usage.Reports == 0) continue;
            result[index] = agent with
            {
                Input = usage.Input, Cached = usage.Cached, Output = usage.Output, Reasoning = usage.Reasoning,
                RecordedTokens = usage.Total, CacheRatio = usage.CacheHit, Requests = usage.Calls,
                Model = agent.Model ?? last?.Model, LastWindow = agent.LastWindow ?? last?.Tokens.Total,
                Priced = priced, UsdCost = priced > 0 ? cost : null
            };
        }
        return result.ToImmutable();
    }

    private static bool IsConversation(TimelineEvent e) => e.Lane == TimelineLane.Model && e.NodeId.HasValue && e.RequestId.HasValue &&
        e.Outcome is TimelineOutcome.Succeeded or TimelineOutcome.Canceled or TimelineOutcome.Failed &&
        e.Purpose is null or StatisticsModelInvocationPurpose.ChatResponse or StatisticsModelInvocationPurpose.ContinueResponse;

    public static SessionAnalysis Reconcile(SessionAnalysis analysis, IReadOnlyList<RequestInsight> requests,
        CancellationToken token = default, bool calibrateTools = true)
    {
        // One range event per generating request, even for several protected blocks in the same response.
        var changes = new List<(string Model, long Delta)>?[analysis.Head + 1];
        var bounds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in analysis.Items.Where(i => i.IsProtected && i.OutputOf.HasValue).GroupBy(i => i.OutputOf!.Value))
        {
            var generated = analysis.Steps[group.Key];
            if (generated.Actual is not { IsSuccess: true, Reasoning: > 0 } report) continue;
            var possible = Math.Max(0, Math.Min(report.Reasoning.Value, report.Output ?? long.MaxValue) - generated.OutReasoning);
            var start = group.Min(i => i.From);
            var end = group.Max(i => i.To);
            if (end <= start || possible == 0) continue;
            (changes[start] ??= []).Add((report.Model, possible));
            if (end <= analysis.Head) (changes[end] ??= []).Add((report.Model, -possible));
        }

        var actuals = new HashSet<Guid>();
        var billed = Mix.Zero;
        var previous = Mix.Zero;
        var calibration = calibrateTools && analysis.Head > 1 ? new ToolCalibration(analysis) : null;
        var steps = analysis.Steps.ToBuilder();
        for (var i = 0; i < steps.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (changes[i] is { } adjustments)
                foreach (var (model, delta) in adjustments) bounds[model] = bounds.GetValueOrDefault(model) + delta;
            var step = steps[i];
            var potential = bounds.GetValueOrDefault(step.Actual?.Model ?? analysis.Prefix.Model ?? string.Empty);
            var input = AlignInput(step.Context, step.Actual?.Input, potential);
            if (i > 0 && calibration is not null) input = calibration.Apply(steps[i - 1], step, input);
            var output = ProjectOutput(step, step.Actual?.Output, step.Actual?.Reasoning);
            steps[i] = step with { Attributed = input, AttributedDelta = input.Minus(previous), Generated = output, ReplayUpperBound = potential };
            previous = input;
            if (step.Actual is not { } reported || !actuals.Add(reported.InvocationId)) continue;
            if (reported.Input is > 0) billed = billed.Plus(input);
            if (reported.Output is > 0) billed = billed.Plus(output);
            var unsplit = reported.ReportedTotal.GetValueOrDefault() - reported.Input.GetValueOrDefault() - reported.Output.GetValueOrDefault();
            if (unsplit > 0) billed = billed.Add(Cat.Residual, unsplit);
        }
        foreach (var request in requests)
        {
            if (request.InvocationId is { } id && !actuals.Add(id)) continue;
            // Assistant nodes may be shared with an approval or a compression. Keep those requests
            // separate from the branch's conversational steps, even when the model IDs agree.
            var tokens = request.Tokens.Total ?? (request.Tokens.Input ?? 0) + (request.Tokens.Output ?? 0);
            if (tokens > 0) billed = billed.Add(Cat.Auxiliary, tokens);
        }
        return analysis with { Steps = steps.ToImmutable(), Billed = billed };
    }

    public static Mix AlignInput(Mix local, long? reported, long possibleReasoning)
    {
        if (reported is not >= 0) return local;
        var difference = reported.Value - local.Total;
        if (difference < 0) return Scale(local, reported.Value);
        var protectedEstimate = Math.Clamp(possibleReasoning, 0L, difference);
        return local.Add(Cat.Reasoning, protectedEstimate).Add(Cat.Residual, difference - protectedEstimate);
    }

    // Preserve the reported subset before sharing the remaining output among visible categories.
    // Scaling the entire mix afterwards would silently change the reported reasoning count.
    internal static Mix ProjectOutput(StepInfo? step, long? output, long? reasoning)
    {
        var total = Math.Max(0, output ?? step?.OutputEstimate ?? 0);
        var thinking = Math.Clamp(reasoning ?? step?.OutReasoning ?? 0, 0, total);
        var content = Mix.Zero.Add(Cat.Answer, step?.OutAnswer ?? 0).Add(Cat.ToolCalls, step?.OutToolCalls ?? 0);
        return Scale(content, total - thinking).Add(Cat.Reasoning, thinking);
    }

    /// <summary>Cumulative integer rounding guarantees nonnegative buckets and exact conservation.</summary>
    private static Mix Scale(Mix source, long target)
    {
        var total = source.Total;
        if (total == target) return source;
        if (target == 0) return Mix.Zero;
        if (total == 0) return Mix.Zero.Add(Cat.Residual, target);
        var result = new long[Cats.Count];
        var cumulative = 0L;
        var assigned = 0L;
        foreach (var category in Cats.All)
        {
            cumulative += source[category];
            var through = (long)decimal.Round((decimal)cumulative / total * target, 0, MidpointRounding.AwayFromZero);
            result[(int)category] = through - assigned;
            assigned = through;
        }
        return Mix.From(result);
    }
}
