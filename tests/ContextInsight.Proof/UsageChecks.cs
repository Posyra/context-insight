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
                Record(approval, 0.8, approvalUsage, purpose: (StatisticsModelInvocationPurpose)6), Record(next, 1.6, secondUsage)])
        };
        var protectedItems = raw.Items.Select(i => i.OutputOf == 0 && i.Cat == Cat.Reasoning ? i with { IsProtected = true } : i).ToImmutableArray();
        var matched = UsageReconciliation.Match(raw with { Items = protectedItems }, history, null, out _);
        check(matched.Steps[0].Actual is { Retries: 1 } actual && actual.InvocationId == invocation &&
            matched.Steps[1].Actual?.InvocationId == next && matched.Steps[0].Generated is { } generated &&
            generated.Total == 400 && generated[Cat.Reasoning] == 350, "failed attempts and approvals never shift or inflate conversational usage");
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
        check(!WindowReading.Resolve(sample, window with { Model = "other" }).IsAnchored &&
            !WindowReading.Resolve(sample, live with { AwaitingMeasurement = true }).IsAnchored &&
            !WindowReading.Resolve(sample, window, false).IsAnchored, "measurement resets, model changes and disabled history reject stale anchors");
        var full = Scenario.WithActuals(raw);
        check(full.Steps.All(step => step.InputMix.Total == step.Actual!.Input && step.Generated?.Total == step.Actual.Output) &&
            full.Steps.Sum(step => step.InputDelta.Total) == full.Steps[^1].InputMix.Total,
            "all measured request and generated totals reconcile through model changes and compression");
    }
}
