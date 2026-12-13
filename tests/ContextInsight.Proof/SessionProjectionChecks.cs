using System.Collections.Immutable;
using System.Diagnostics;
using Everywhere.Statistics;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Proof;

internal static class SessionProjectionChecks
{
    public static void Run(SessionAnalysis raw, Action<bool, string> check)
    {
        const int count = 2500, group = 10;
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        var steps = ImmutableArray.CreateBuilder<StepInfo>(count);
        var turns = ImmutableArray.CreateBuilder<TurnInfo>(count / group);
        var requests = new List<RequestInsight>(count);
        var events = new List<TimelineEvent>(count);
        var original = raw.Steps[0];
        var ledger = Scenario.Snapshot(raw).History!;
        var total = 0L;
        Guid node = default;
        for (var i = 0; i < count; i++)
        {
            if (i % group == 0) turns.Add(new(i / group, Guid.NewGuid(), start.AddSeconds(i * 2), i, group, "hidden", false));
            if (i % (group / 2) == 0) node = Guid.NewGuid();
            var id = Guid.NewGuid();
            var at = start.AddSeconds(i * 2);
            var context = Mix.Zero.Add(Cat.User, 120).Add(Cat.ToolResults, 9 * i);
            steps.Add(original with { NodeId = node, Turn = i / group, Index = i, IndexInTurn = i % group,
                Started = at, Finished = at.AddSeconds(1), Context = context });
            var usage = new UsageTotals(context.Total + 100, 15, 210, 40, context.Total + 310, 0.5);
            requests.Add(new(node, Scenario.Model, at, usage) { InvocationId = id });
            total += usage.Total!.Value;
            events.Add(new($"event-{i}", TimelineLane.Model, node, id, at, at.AddSeconds(1), TimelineOutcome.Succeeded)
                { Tokens = usage, Name = Scenario.Model, Purpose = StatisticsModelInvocationPurpose.ChatResponse });
        }
        var analysis = SessionAnalysis.Empty(raw.ChatId) with { Steps = steps.MoveToImmutable(), Turns = turns.MoveToImmutable(), Revision = 1 };
        ledger = ledger with { Requests = requests, Timeline = new(events) };
        var clock = Stopwatch.StartNew();
        var matched = SessionProjection.Build(analysis, ledger, null, false, default, collectAttribution: true);
        var elapsed = clock.Elapsed.TotalMilliseconds;
        check(matched.Analysis.Billed.Total == total && matched.Analysis.Steps.All(s => s.Actual?.Input == s.InputMix.Total) &&
            matched.Replies.Count == count / (group / 2) && matched.Replies.Values.All(r => !r.Metrics.EstimatedInput && r.Steps.Length == group) &&
            ReferenceEquals(matched.Replies[analysis.Steps[0].NodeId], matched.Replies[analysis.Steps[5].NodeId]),
            "2,500 requests reconcile exactly and multiple assistant nodes share a single turn summary");
        var index = new RequestIndex();
        index.Remember(matched.Attribution!);
        var version = index.Version;
        index.Remember(RequestIndex.Prepare(matched.Analysis, default));
        check(version == index.Version && index.Snapshot()[analysis.ChatId].Requests.Values.Sum(m => m.Total) == total,
            "replayed numeric request attribution is idempotent across identical refreshes");
        index.Clear();
        check(index.Snapshot().IsEmpty, "disabling cross-session composition clears every numeric assignment");
        var nodes = matched.Replies.Keys.ToArray();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        long read = 0;
        for (var n = 0; n < 200; n++)
            foreach (var key in nodes) read += matched.Replies[key].Metrics.Output;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        check(read == 200L * nodes.Length * group * 210 && bytes < 1024, $"100,000 indexed footer reads allocate {bytes} managed bytes");
        Console.WriteLine($"INFO  Matched {count} synthetic requests and built reply summaries in {elapsed:0.0} ms");
        var foreign = SessionProjection.Build(raw, ledger with { ChatId = Guid.NewGuid() }, null, true, default);
        check(foreign.History is null && foreign.Analysis == raw && foreign.Cost == CostSummary.None,
            "cross-chat results cannot supply another conversation's prices or history");
        try { SessionProjection.Build(analysis, ledger, null, true, new CancellationToken(true)); check(false, "pre-canceled session"); }
        catch (OperationCanceledException) { check(true, "canceled reconciliation exits before pricing and indexing"); }
    }
}
