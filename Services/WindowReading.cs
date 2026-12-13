using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

/// <summary>The last request and the projected next prompt describe different points in time.</summary>
internal sealed record WindowReading(Mix Parts, long Used, string Source, long? LastInput, long? LastOutput, long? Capacity,
    long NextEstimate, bool IsAnchored)
{
    public static readonly WindowReading Empty = new(Mix.Zero, 0, "Local", null, null, null, 0, false);
    public long? LastCached { get; init; }
    public long? LastReasoning { get; init; }
    public DateTimeOffset? MeasuredAt { get; init; }
    public double? Ratio => Capacity is > 0 ? (double)Used / Capacity.Value : null;
    public bool IsReported => Source is "ProviderReported" or "Ledger";

    public static WindowReading Resolve(SessionAnalysis analysis, WindowInsight live, bool useHistory = true)
    {
        var current = analysis.Current;
        var local = current.Total;
        var last = analysis.Steps.LastOrDefault();
        var reset = live.AwaitingMeasurement || analysis.Events.Any(e => e.Kind is EventKind.Compaction or EventKind.Prune && e.Step >= analysis.Head);
        if (reset) return new(current, local, "AfterReset", null, null, live.Capacity, local, false);

        // A policy can drop earlier rounds even when a large new message hides the decrease in total.
        var droppedHistory = analysis.Coverage.RoundLimited && analysis.Items.Any(i => i.From < analysis.Head && i.To == analysis.Head);
        var ledger = useHistory && last?.Actual is { Input: > 0, Output: >= 0, IsSuccess: true } actual && SameModel(actual, live)
            ? actual : null;
        var used = live.Used is > 0 ? live.Used.Value : Sum(live.Input, live.Output);
        var newerLedger = ledger?.Finished is { } finished && live.MeasuredAt is { } measured && (finished - measured).TotalSeconds > 1;
        if (live.Source == "ProviderReported" && used > 0 && !newerLedger)
        {
            // The host uses zero when a provider omitted a bucket. A total-only response cannot be
            // assigned to a particular role, even if the previous request has a complete split.
            var input = PositiveWithin(live.Input, used);
            var output = PositiveWithin(live.Output, used);
            if (output is { } o && input is null) input = used - o;
            if (input is { } i) output = Math.Min(output ?? used - i, used - i);
            var step = FindStep(analysis, live, input, output);
            var sameReport = step?.Actual is { IsSuccess: true } match && match.Input == input && match.Output == output;
            var reasoning = PositiveWithin(live.Reasoning, output) ?? (sameReport ? step!.Actual!.Reasoning : null);
            var cached = PositiveWithin(live.Cached, input) ?? (sameReport ? step!.Actual!.Cached : null);
            return Report(step, input, output, used, cached, reasoning, live.MeasuredAt, live.Source);
        }
        if (ledger is { Input: { } ledgerInput, Output: { } ledgerOutput } && Sum(ledgerInput, ledgerOutput) is > 0 and var total)
            return Report(last, ledgerInput, ledgerOutput, total, ledger.Cached, ledger.Reasoning, ledger.Finished, "Ledger");
        if (live.Source == "Estimated" && used > 0)
            return new(UsageReconciliation.AlignInput(current, used, 0), used, "Estimated", null, null, live.Capacity, local, false);
        return new(current, local, "Local", null, null, live.Capacity, local, false);

        WindowReading Report(StepInfo? step, long? input, long? output, long total, long? cached, long? reasoning,
            DateTimeOffset? at, string source)
        {
            var prompt = UsageReconciliation.AlignInput(step?.Context ?? Mix.Zero, input ?? 0, step?.ReplayUpperBound ?? 0);
            var generated = UsageReconciliation.ProjectOutput(step, output ?? 0, reasoning);
            var parts = prompt.Plus(generated).Add(Cat.Residual, total - prompt.Total - generated.Total);
            var delta = step is null ? -1 : local - step.Context.Total;
            var anchored = step is not null && step == last && !droppedHistory && input is > 0 && delta >= 0 && input <= long.MaxValue - delta;
            return new(parts, total, source, input, output, live.Capacity, anchored ? input!.Value + delta : local, anchored)
                { LastCached = cached, LastReasoning = reasoning, MeasuredAt = at };
        }
    }

    private static long? PositiveWithin(long? value, long? budget) => value is > 0 && budget is > 0 ? Math.Min(value.Value, budget.Value) : null;
    private static long Sum(long? input, long? output) => input is >= 0 && output is >= 0 && input <= long.MaxValue - output ? input.Value + output.Value : 0;
    private static bool SameModel(StepActual? actual, WindowInsight live) => string.IsNullOrEmpty(live.Model) || string.IsNullOrEmpty(actual?.Model) ||
        string.Equals(live.Model, actual.Model, StringComparison.OrdinalIgnoreCase);

    private static StepInfo? FindStep(SessionAnalysis analysis, WindowInsight live, long? input, long? output)
    {
        if (input is null) return null;
        for (var i = analysis.Head - 1; i >= 0; i--)
        {
            var step = analysis.Steps[i];
            if (live.MeasuredAt is { } time)
            {
                if (time < step.Started) continue;
                if (step.Finished is { } end && (time - end).TotalSeconds > 1) return null;
            }
            if (!SameModel(step.Actual, live)) return null;
            if (step.Actual is not { } actual) return step;
            if (actual.Input == input && actual.Output == output) return step;
            // If the ledger has not caught up, the live reading can still identify the step by time.
            return live.MeasuredAt.HasValue && step.Finished.HasValue ? step : null;
        }
        return null;
    }
}
