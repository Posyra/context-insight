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
    public static SessionAnalysis Match(SessionAnalysis analysis, SessionHistory? history, SessionPricing? rates, out CostSummary cost)
    {
        cost = CostSummary.None;
        if (history is null || history.ChatId != analysis.ChatId) return analysis;
        var prices = new Dictionary<Guid, double>();
        var usd = 0d;
        var priced = 0;
        foreach (var request in history.Requests)
        {
            if (rates?.Estimate(request) is not { } amount) continue;
            usd += amount;
            priced++;
            if (request.InvocationId is { } id) prices[id] = amount;
        }
        cost = new(priced > 0 ? usd : null, priced, history.Requests.Count);
        if (analysis.Steps.IsEmpty) return analysis;

        var events = analysis.Events.ToBuilder();
        var steps = analysis.Steps.ToBuilder();
        var candidates = history.Timeline.Events.Where(IsConversation).ToLookup(e => e.NodeId);
        string? lastModel = null;
        foreach (var group in analysis.Steps.GroupBy(s => s.NodeId))
        {
            var calls = candidates[group.Key].ToArray();
            var cursor = 0;
            var retries = 0;
            foreach (var step in group)
            {
                while (cursor < calls.Length && calls[cursor].Outcome is TimelineOutcome.Failed or TimelineOutcome.Canceled &&
                       (cursor + 1 < calls.Length || calls[cursor].Tokens?.Output is null))
                {
                    cursor++;
                    retries++;
                }
                if (cursor >= calls.Length) break;
                var call = calls[cursor];
                // Never shift every subsequent reading backwards when a span predates a missing ledger row.
                if (step.Finished is { } end && call.Started > end.AddSeconds(1)) continue;
                cursor++;
                var u = call.Tokens;
                if (call.RequestId is not { } id) continue;
                var actual = new StepActual(id, call.Name ?? string.Empty, u?.Input, u?.Cached, u?.Output, u?.Reasoning,
                    call.DurationSeconds, u?.GenerationSeconds, retries) { Finished = call.Finished, IsSuccess = call.Outcome == TimelineOutcome.Succeeded };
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
        var matched = analysis with { Steps = steps.ToImmutable(), Events = [.. events.OrderBy(e => e.Time)] };
        return Reconcile(matched, history.Requests);
    }

    private static bool IsConversation(TimelineEvent e) => e.Lane == TimelineLane.Model && e.NodeId.HasValue && e.RequestId.HasValue &&
        e.Purpose is null or StatisticsModelInvocationPurpose.ChatResponse or StatisticsModelInvocationPurpose.ContinueResponse;

    public static SessionAnalysis Reconcile(SessionAnalysis analysis, IReadOnlyList<RequestInsight> requests)
    {
        // One range event per generating request, even for several protected blocks in the same response.
        var changes = new long[analysis.Head + 1];
        foreach (var group in analysis.Items.Where(i => i.IsProtected && i.OutputOf.HasValue).GroupBy(i => i.OutputOf!.Value))
        {
            var generated = analysis.Steps[group.Key];
            if (generated.Actual is not { Reasoning: > 0 } report) continue;
            var possible = Math.Max(0, Math.Min(report.Reasoning.Value, report.Output ?? long.MaxValue) - generated.OutReasoning);
            var start = group.Min(i => i.From);
            var end = group.Max(i => i.To);
            if (end <= start || possible == 0) continue;
            changes[start] += possible;
            if (end <= analysis.Head) changes[end] -= possible;
        }

        var actuals = new HashSet<Guid>();
        var billed = Mix.Zero;
        var previous = Mix.Zero;
        var potential = 0L;
        var steps = analysis.Steps.ToBuilder();
        for (var i = 0; i < steps.Count; i++)
        {
            potential += changes[i];
            var step = steps[i];
            var input = AlignInput(step.Context, step.Actual?.Input, potential);
            var output = Output(step);
            steps[i] = step with { Attributed = input, AttributedDelta = input.Minus(previous), Generated = output };
            previous = input;
            if (step.Actual is not { } reported || !actuals.Add(reported.InvocationId)) continue;
            if (reported.Input is > 0) billed = billed.Plus(input);
            if (reported.Output is > 0) billed = billed.Plus(output);
        }
        foreach (var request in requests)
        {
            if (request.InvocationId is { } id && !actuals.Add(id)) continue;
            // Assistant nodes may be shared with an approval or a compression. Keep those requests
            // separate from the branch's conversational steps, even when the model IDs agree.
            var tokens = (request.Tokens.Input ?? 0) + (request.Tokens.Output ?? 0);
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

    private static Mix Output(StepInfo step)
    {
        var reported = step.Actual;
        var total = reported?.Output ?? step.OutputEstimate;
        var thinking = Math.Clamp(reported?.Reasoning ?? step.OutReasoning, 0, total);
        var content = Mix.Zero.Add(Cat.Answer, step.OutAnswer).Add(Cat.ToolCalls, step.OutToolCalls);
        var rest = total - thinking;
        var other = content.Total > 0 ? Scale(content, rest) : Mix.Zero.Add(Cat.Residual, rest);
        return other.Add(Cat.Reasoning, thinking);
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

/// <summary>The last request and the projected next prompt describe different points in time.</summary>
internal sealed record WindowReading(Mix Parts, long Used, string Source, long? LastInput, long? LastOutput, long? Capacity,
    long NextEstimate, bool IsAnchored)
{
    public double? Ratio => Capacity is > 0 ? (double)Used / Capacity.Value : null;
    public bool IsReported => Source is "ProviderReported" or "Ledger";

    public static WindowReading Resolve(SessionAnalysis analysis, WindowInsight live, bool useHistory = true)
    {
        var last = analysis.Steps.LastOrDefault();
        var actual = last?.Actual;
        var hasReset = live.AwaitingMeasurement || analysis.Events.Any(e => e.Kind is EventKind.Compaction or EventKind.Prune && e.Step >= analysis.Head);
        var matchesModel = string.IsNullOrEmpty(live.Model) || string.IsNullOrEmpty(actual?.Model) ||
            string.Equals(live.Model, actual.Model, StringComparison.OrdinalIgnoreCase);
        var hasAnchor = !hasReset && useHistory && matchesModel && last is not null && actual is { Input: > 0, IsSuccess: true };
        var next = analysis.Current.Total;
        if (hasAnchor && last is not null && actual?.Input is { } anchor && analysis.Current.Total >= last.Context.Total)
            next = anchor + (analysis.Current.Total - last.Context.Total);
        if (!hasReset && live is { Used: > 0 } && live.Source == "ProviderReported")
        {
            var input = live.Input ?? (live.Output is { } output ? Math.Max(0, live.Used.Value - output) : null);
            var matchesStep = matchesModel && last is not null && (actual is null || actual.Input == input) &&
                (live.MeasuredAt is null || last.Started <= live.MeasuredAt.Value.AddSeconds(1));
            var parts = matchesStep && last is not null && input is > 0
                ? UsageReconciliation.AlignInput(last.Context, input, Math.Max(0, last.InputMix[Cat.Reasoning] - last.Context[Cat.Reasoning]))
                    .Plus(UsageReconciliation.AlignInput(last.Generated ?? GeneratedFallback(last, live), live.Output, 0))
                : analysis.Current;
            return new(UsageReconciliation.AlignInput(parts, live.Used, 0), live.Used.Value, live.Source, input, live.Output, live.Capacity, next, hasAnchor);
        }
        if (hasAnchor && last is not null && actual is { Input: { } i, Output: { } o })
        {
            var parts = last.InputMix.Plus(last.Generated ?? GeneratedFallback(last, live));
            return new(UsageReconciliation.AlignInput(parts, i + o, 0), i + o, "Ledger", i, o, live.Capacity, next, true);
        }
        if (!hasReset && live is { Source: "Estimated", Used: > 0 })
            return new(UsageReconciliation.AlignInput(analysis.Current, live.Used, 0), live.Used.Value, "Estimated", null, null, live.Capacity, next, false);
        return new(analysis.Current, analysis.Current.Total, hasReset ? "AfterReset" : "Local", null, null, live.Capacity, analysis.Current.Total, false);
    }

    private static Mix GeneratedFallback(StepInfo step, WindowInsight live)
    {
        var reasoning = Math.Clamp(live.Reasoning ?? step.OutReasoning, 0, live.Output ?? int.MaxValue);
        return Mix.Zero.Add(Cat.Reasoning, reasoning).Add(Cat.Answer, step.OutAnswer).Add(Cat.ToolCalls, step.OutToolCalls);
    }
}
