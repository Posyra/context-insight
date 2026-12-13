using System.Collections.Immutable;
using Everywhere.Statistics;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Proof;

internal static class UsageChecks
{
    public static void Run(SessionAnalysis raw, Action<bool, string> check)
    {
        var local = Mix.Zero.Add(Cat.User, 50).Add(Cat.Tools, 30).Add(Cat.System, 15);
        var increased = UsageReconciliation.AlignInput(local, 200, 75);
        check(increased.Total == 200 && increased[Cat.Reasoning] == 75 && increased[Cat.Residual] == 30,
            "only the positive gap can cover potentially replayed private reasoning");
        check(UsageReconciliation.AlignInput(local, null, 1000) == local &&
            UsageReconciliation.AlignInput(local, 106, 500)[Cat.Reasoning] == 11,
            "no measurement means no inferred private tokens and no over-allocation");
        var random = new Random(14);
        var exact = true;
        for (var i = 0; i < 2000; i++)
        {
            var mix = Mix.From([.. Cats.All.Select(_ => random.NextInt64(0, 100000))]);
            var budget = random.NextInt64(0, 1000000);
            var result = UsageReconciliation.AlignInput(mix, budget, random.Next(0, 999));
            exact &= result.Total == budget && Cats.All.All(c => result[c] >= 0);
        }
        check(exact, "2,000 randomized attribution budgets reconcile without negative categories");

        var first = raw.Steps[0];
        var second = raw.Steps[1];
        var output = 400L;
        var invocation = Guid.NewGuid();
        var approval = Guid.NewGuid();
        var next = Guid.NewGuid();
        var firstUsage = new UsageTotals(first.Context.Total, 0, output, 350, first.Context.Total + output, 1.4);
        var secondUsage = new UsageTotals(second.Context.Total + 800, 320, 30, 25, second.Context.Total + 830, 0.72);
        var approvalUsage = new UsageTotals(200, 100, 10, 2, 210, 0.2);
        var start = first.Started;
        TimelineEvent Record(Guid id, double offset, UsageTotals? usage, TimelineOutcome outcome = TimelineOutcome.Succeeded,
            StatisticsModelInvocationPurpose purpose = StatisticsModelInvocationPurpose.ChatResponse) =>
            new($"model.{id:N}", TimelineLane.Model, first.NodeId, id, start.AddSeconds(offset), start.AddSeconds(offset + 0.7), outcome)
            { Name = Scenario.Model, Tokens = usage, Purpose = purpose };
        var history = Scenario.Snapshot(raw).History! with
        {
            Requests = [new(first.NodeId, Scenario.Model, start, firstUsage) { InvocationId = invocation },
                new(first.NodeId, Scenario.Model, start, approvalUsage) { InvocationId = approval },
                new(first.NodeId, Scenario.Model, start, secondUsage) { InvocationId = next }],
            Timeline = new([Record(Guid.NewGuid(), -1.5, null, TimelineOutcome.Failed), Record(invocation, 0, firstUsage),
                Record(approval, 0.8, approvalUsage, purpose: StatisticsModelInvocationPurpose.ToolApproval),
                Record(next, Math.Max(1.6, (second.Started - start).TotalSeconds), secondUsage)])
        };
        var protectedItems = raw.Items.Select(i => i.OutputOf == 0 && i.Cat == Cat.Reasoning ? i with { IsProtected = true } : i).ToImmutableArray();
        var matched = UsageReconciliation.Match(raw with { Items = protectedItems }, history, null, out _);
        check(matched.Steps[0].Actual is { Retries: 1 } actual && actual.InvocationId == invocation &&
            matched.Steps[1].Actual?.InvocationId == next && matched.Steps[0].Generated is { } generated &&
            generated.Total == 400 && generated[Cat.Reasoning] == 350, "failed attempts and approvals never shift or inflate conversational usage");
        var one = raw with { Steps = [first], Items = [], Events = [] };
        var partial = history with
        {
            Timeline = new([Record(invocation, 0, firstUsage, TimelineOutcome.Failed)]),
            Requests = [new(first.NodeId, Scenario.Model, start, firstUsage) { InvocationId = invocation }]
        };
        var notReplayed = UsageReconciliation.Match(one, partial, null, out _);
        check(notReplayed.Steps[0].Actual is null && notReplayed.Billed[Cat.Auxiliary] == firstUsage.Total,
            "a failed attempt with partial usage stays in the ledger, never on a successful reply");
        var interrupted = UsageReconciliation.Match(one with { Steps = [first with { Flags = [EventKind.Canceled] }] },
            partial with { Timeline = new([Record(invocation, 0, firstUsage, TimelineOutcome.Canceled)]) }, null, out _);
        check(interrupted.Steps[0].Actual is { IsSuccess: false } && interrupted.Billed.Total == firstUsage.Total &&
            !WindowReading.Resolve(interrupted, SessionSnapshot.NoWindow).IsReported,
            "a matching partial cancellation is counted once without becoming a window anchor");
        var stopped = UsageReconciliation.Match(one, partial with { Timeline = new([
            Record(invocation, 0, null, TimelineOutcome.Running) with { Finished = null }]) }, null, out _);
        check(stopped.Steps[0].Actual is null, "unfinished calls cannot stand in for a measurement");
        var earlier = UsageReconciliation.Match(one, partial with { Timeline = new([
            Record(next, -60, secondUsage), Record(invocation, 0, firstUsage)]) }, null, out _);
        check(earlier.Steps[0].Actual?.InvocationId == invocation, "an older orphan on the same node cannot steal the next step");
        check(matched.Billed.Total == firstUsage.Total + secondUsage.Total + approvalUsage.Total && matched.Billed[Cat.Auxiliary] == 210,
            "ledger totals count each reported request once, including auxiliary calls");
        check(matched.Steps[1].InputMix.Total == secondUsage.Input &&
            matched.Steps[1].InputMix[Cat.Reasoning] == Math.Max(first.OutReasoning, 350) &&
            matched.Steps.Take(2).Sum(x => x.InputDelta.Total) == secondUsage.Input,
            "visible summaries are not double counted and calibrated deltas accumulate exactly");
        var mixedTurn = TurnMetrics.From([matched.Steps[0], second]);
        check(mixedTurn.EstimatedInput && mixedTurn.EstimatedOutput && mixedTurn.Input == firstUsage.Input + second.Context.Total &&
            mixedTurn.Output == firstUsage.Output + second.OutputEstimate && mixedTurn.CacheReports == 1 && mixedTurn.CacheRatio == 0,
            "turn rollups keep available counts and explicitly estimate missing steps");
        var unmeasured = TurnMetrics.From([first, second]);
        check(unmeasured.CacheRatio is null && unmeasured.Throughput is null && unmeasured.Usd is null,
            "missing cache, speed and cost readings stay unavailable");
        var sample = matched with { Steps = [.. matched.Steps.Take(2)], Events = [], Current = second.Context.Add(Cat.Answer, 100) };
        var window = SessionSnapshot.NoWindow with { Model = Scenario.Model, Capacity = 200000 };
        var reading = WindowReading.Resolve(sample, window);
        check(reading.Source == "Ledger" && reading.Used == secondUsage.Total && reading.Parts.Total == reading.Used &&
            reading.NextEstimate == secondUsage.Input + 100, "reopened chat separates the last measured window from the next prompt");
        var live = window with { Source = "ProviderReported", Used = 20000, Input = 18000, Output = 2000, Reasoning = 1200 };
        var reported = WindowReading.Resolve(sample, live);
        check(reported.Used == 20000 && reported.Parts.Total == 20000 && reported.Source == "ProviderReported",
            "live provider totals take precedence over old statistics");
        check(!reported.IsAnchored && reported.NextEstimate == sample.Current.Total &&
            reported.Parts[Cat.Residual] == 18800 && reported.Parts[Cat.Reasoning] == 1200,
            "unmatched live readings preserve reported reasoning and cannot borrow an old step's prompt");
        var beforeWrite = sample with
        {
            Steps = [sample.Steps[0], sample.Steps[1] with { Actual = null, Generated = null, Attributed = null }]
        };
        var current = WindowReading.Resolve(beforeWrite, live with { Cached = 16800 });
        check(current is { IsAnchored: true, NextEstimate: 18100, LastCached: 16800, LastReasoning: 1200 } &&
            current.Parts[Cat.Reasoning] == first.OutReasoning + sample.Steps[1].ReplayUpperBound + 1200 && current.Parts.Total == 20000,
            "a live measurement constrains output and the next input while its ledger write is pending");
        var clocked = sample with
        {
            Steps = [sample.Steps[0], sample.Steps[1] with { Started = start.AddSeconds(2), Finished = start.AddSeconds(4) }]
        };
        var overlapping = WindowReading.Resolve(clocked, live with { MeasuredAt = start.AddSeconds(3) });
        check(overlapping.IsAnchored && overlapping.NextEstimate == 18100 && overlapping.LastReasoning == 1200 &&
            overlapping.Parts[Cat.Reasoning] == current.Parts[Cat.Reasoning],
            "a fresh timed reading supersedes the previous generated split without scaling reported reasoning");
        var stale = WindowReading.Resolve(clocked, live with { MeasuredAt = start.AddMinutes(-1) });
        check(stale.Source == "Ledger" && stale.MeasuredAt == sample.Steps[1].Actual!.Finished && stale.LastCached == secondUsage.Cached &&
            stale.LastReasoning == secondUsage.Reasoning, "an older live snapshot cannot overwrite a later matched ledger row");
        var onlyTotal = WindowReading.Resolve(sample, live with { Input = 0, Output = 0, Cached = 0, Reasoning = 0 });
        check(onlyTotal.Parts[Cat.Residual] == onlyTotal.Used && !onlyTotal.IsAnchored && onlyTotal.LastInput is null,
            "total-only readings never invent a split");
        var missingTotal = WindowReading.Resolve(beforeWrite, live with { Used = 0, Reasoning = 4000, Cached = 25000 });
        check(missingTotal is { Used: 20000, LastCached: 18000, LastReasoning: 2000 } && missingTotal.Parts.Total == 20000,
            "missing totals and excess subsets remain bounded by measured input and output");
        var trimmed = sample with { Coverage = sample.Coverage with { RoundLimited = true },
            Items = [sample.Items[0] with { From = 0, To = sample.Head }] };
        check(!WindowReading.Resolve(trimmed, window).IsAnchored,
            "round pruning invalidates a projection even when more new text masks the drop");
        var uncovered = UsageReconciliation.ProjectOutput(null, 100, 77);
        check(uncovered[Cat.Residual] == 23 && uncovered[Cat.Reasoning] == 77 && uncovered.Total == 100,
            "unavailable generated content cannot become visible answer tokens");
        check(!WindowReading.Resolve(sample, window with { Model = "other" }).IsAnchored &&
            !WindowReading.Resolve(sample, live with { AwaitingMeasurement = true }).IsAnchored &&
            !WindowReading.Resolve(sample, window, false).IsAnchored, "measurement resets, model changes and disabled history reject stale anchors");
        var totalOnlyHistory = history with
        {
            Timeline = new([Record(invocation, 0, firstUsage with { Input = null, Output = null, Cached = null, Reasoning = null })]),
            Requests = [history.Requests[0]]
        };
        var opaque = UsageReconciliation.Match(raw with { Steps = [first], Events = [], Items = [] }, totalOnlyHistory, null, out _);
        var opaqueReading = WindowReading.Resolve(opaque, window);
        check(opaque.Billed[Cat.Residual] == firstUsage.Total && opaqueReading.Parts[Cat.Residual] == firstUsage.Total &&
            opaqueReading.Source == "Ledger" && !opaqueReading.IsAnchored,
            "a matched total-only record is preserved in both the window and cumulative usage");
        var split = new UsageSummary().Add(firstUsage).Add(secondUsage).Add(new(50, null, null, null, 200, null));
        check(split.Total == firstUsage.Total + secondUsage.Total + 200 && split.Unsplit == 150 && split.CacheReports == 2 &&
            split.CacheInput == firstUsage.Input + secondUsage.Input && split.ReasoningShare is > 0 &&
            new[] { true, false }.All(cache => new[] { true, false }.All(thinking =>
                Views.Shared.TokenSlices(split, new() { ShowReasoning = thinking, ShowCache = cache }).Sum(s => s.Value) == split.Total)),
            "hiding any cache or reasoning component never changes the chart total");
        var full = Scenario.WithActuals(raw);
        check(full.Steps.All(step => step.InputMix.Total == step.Actual!.Input && step.Generated?.Total == step.Actual.Output) &&
            full.Steps.Sum(step => step.InputDelta.Total) == full.Steps[^1].InputMix.Total,
            "all measured request and generated totals reconcile through model changes and compression");
    }
}
