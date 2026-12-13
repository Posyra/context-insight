using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

/// <summary>
/// Two consecutive inputs with the same prefix isolate a single tool exchange. Reserve the
/// entire previous output before estimating result overhead. Never learn from mixed additions,
/// missing measurements, model changes or evictions. The raw reconstruction stays unchanged.
/// </summary>
internal sealed class ToolCalibration
{
    [Flags] private enum Change : byte { None = 0, Other = 1, Eviction = 2, Result = 4 }
    private readonly Change[] _changes;
    private long _calls, _results;

    public ToolCalibration(SessionAnalysis analysis)
    {
        _changes = new Change[analysis.Head];
        foreach (var item in analysis.Items)
        {
            if ((uint)item.To < (uint)_changes.Length) _changes[item.To] |= Change.Eviction;
            if ((uint)item.From >= (uint)_changes.Length) continue;
            _changes[item.From] |= item switch
            {
                { Kind: ItemKind.ToolResult, Cat: Cat.ToolResults, Measured: true } => Change.Result,
                { Kind: ItemKind.ToolCall or ItemKind.Answer or ItemKind.Thinking } => Change.None,
                _ => Change.Other
            };
        }
    }

    public Mix Apply(StepInfo previous, StepInfo step, Mix aligned)
    {
        var balance = aligned[Cat.Residual];
        var change = _changes[step.Index];
        if (balance <= 0 || (change & Change.Eviction) != 0 ||
            previous.Actual is not { IsSuccess: true, Input: > 0, Output: > 0 } prior ||
            step.Actual is not { IsSuccess: true, Input: > 0 } current ||
            string.IsNullOrEmpty(current.Model) || !string.Equals(prior.Model, current.Model, StringComparison.OrdinalIgnoreCase) ||
            step.Flags.Contains(EventKind.Compaction) || step.Flags.Contains(EventKind.Prune))
        {
            _calls = _results = 0;
            return aligned;
        }

        if (change == Change.Result && previous.NodeId == step.NodeId && previous.ToolCount > 0 && current.Retries == 0 &&
            step.Delta[Cat.ToolCalls] == previous.OutToolCalls && step.Delta[Cat.Answer] == previous.OutAnswer)
        {
            var growth = current.Input.Value - prior.Input.Value;
            var result = step.Delta[Cat.ToolResults];
            var output = prior.Output.Value;
            // Reject outliers rather than attributing a newly injected prompt to a tiny tool result.
            // This is a guard on observations, not a fixed conversion factor for any model.
            if (result > 0 && growth >= output && growth - output <= 3 * result)
            {
                _results += Math.Max(0, growth - output - result);
                // Only a pure tool call with a reported reasoning subset can be isolated this way.
                if (previous.OutAnswer == 0 && previous.OutToolCalls > 0 && prior.Reasoning is >= 0 and var reasoning &&
                    output - reasoning <= 3L * previous.OutToolCalls)
                    _calls += Math.Max(0, output - reasoning - previous.OutToolCalls);
            }
        }

        _calls = Math.Min(_calls, balance);
        _results = Math.Min(_results, balance - _calls);
        return aligned.Add(Cat.Residual, -(_calls + _results)).Add(Cat.ToolCalls, _calls).Add(Cat.ToolResults, _results);
    }
}
