using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Proof;

internal static class CalibrationChecks
{
    public static void Run(SessionAnalysis source, Action<bool, string> check)
    {
        var baseline = Mix.Zero.Add(Cat.System, 1000);
        var added = Mix.Zero.Add(Cat.ToolCalls, 100).Add(Cat.ToolResults, 500);
        var model = Scenario.Model;
        var node = source.Steps[0].NodeId;
        StepActual Actual(long input) => new(Guid.NewGuid(), model, input, null, 230, 100, 2, 1, 0);
        var first = source.Steps[0] with
        {
            Context = baseline, Delta = baseline, OutReasoning = 0, OutAnswer = 0, OutToolCalls = 100, ToolCount = 1,
            Actual = Actual(1100), Flags = []
        };
        var second = source.Steps[1] with
        {
            Context = baseline.Plus(added), Delta = added, NodeId = node, Actual = Actual(2130), Flags = []
        };
        ContextItem Item(ItemKind kind, Cat category, int amount, int? generated = null) =>
            new(kind.ToString(), category, kind, "", null, amount, true, 1, ContextItem.Open, generated, 0, null, node, true, null);
        var call = Item(ItemKind.ToolCall, Cat.ToolCalls, 100, 0);
        var result = Item(ItemKind.ToolResult, Cat.ToolResults, 500);
        var thought = Item(ItemKind.Thinking, Cat.Reasoning, 0, 0) with { IsProtected = true, Measured = false };
        var input = source with { Steps = [first, second], Items = [call, result, thought], Events = [], Current = second.Context };
        SessionAnalysis Run(SessionAnalysis a, bool enabled = true) => UsageReconciliation.Reconcile(a, [], calibrateTools: enabled);
        var calibrated = Run(input);
        var raw = Run(input, false);
        var step = calibrated.Steps[1];
        var mix = step.InputMix;
        check(mix[Cat.ToolCalls] == 130 && mix[Cat.ToolResults] == 800 && mix[Cat.Reasoning] == 100 &&
            mix[Cat.Residual] == 100 && step.ToolAdjustment == 330 && step.Context == second.Context,
            "a known tool-only exchange reconciles arguments, results and protected reasoning without absorbing the prefix gap");
        check(raw.Steps[1].ToolAdjustment == 0 && raw.Steps[1].InputMix[Cat.Residual] == 430 &&
            raw.Billed.Total == calibrated.Billed.Total && step.InputDelta.Total == 1030 && mix.Total == 2130,
            "disabling tool calibration preserves measured totals and local item counts");
        var reading = WindowReading.Resolve(calibrated, SessionSnapshot.NoWindow);
        check(reading.Parts == mix.Plus(step.Generated!.Value) && reading.Parts.Total == reading.Used,
            "the composer, sidebar and request browser use the same calibrated input");
        var changed = Run(input with { Steps = [first, second with { Actual = Actual(2130) with { Model = "different" } }] });
        check(changed.Steps[1].ToolAdjustment == 0 && changed.Steps[1].ReplayUpperBound == 0,
            "a model switch blocks both tool inference and private replay credit from the earlier model");
        var exclusions = new[]
        {
            input with { Items = [call, result, thought, Item(ItemKind.Image, Cat.Media, 0)] },
            input with { Items = [call, result, thought, Item(ItemKind.Notice, Cat.Reminders, 5) with { From = 0, To = 1 }] },
            input with { Steps = [first, second with { Flags = [EventKind.Compaction] }] },
            input with { Steps = [first, second with { Actual = Actual(6000) }] },
            input with { Steps = [first, second with { Actual = Actual(2130) with { Retries = 1 } }] },
            input with { Steps = [first, second with { NodeId = Guid.NewGuid() }] },
            input with { Steps = [first, second with { Actual = null }] },
            input with { Steps = [first with { Actual = Actual(1100) with { IsSuccess = false } }, second] }
        };
        check(exclusions.All(a => Run(a).Steps[1].ToolAdjustment == 0),
            "attachments, eviction, compaction, outliers, retries, new replies and missing or failed readings retain uncertainty");
    }
}
