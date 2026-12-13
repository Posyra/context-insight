using System.Collections.Immutable;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

/// <summary>Each missing input or output falls back independently. Ratio denominators require paired reports.</summary>
internal readonly record struct TurnMetrics(long Input, long Output, long Reasoning, bool EstimatedInput, bool EstimatedOutput,
    double? CacheRatio, int CacheReports, int Tools, double ToolSeconds, double? Elapsed, double? Throughput, double? Usd, int Priced)
{
    public static TurnMetrics From(ImmutableArray<StepInfo> steps)
    {
        long input = 0, output = 0, reasoning = 0, cached = 0, cacheInput = 0, samples = 0;
        double generation = 0, cost = 0, toolSeconds = 0;
        double? elapsed = null;
        int cacheReports = 0, priced = 0, tools = 0;
        var estimatedInput = false;
        var estimatedOutput = false;
        foreach (var step in steps)
        {
            var actual = step.Actual;
            var generated = actual?.Output ?? step.OutputEstimate;
            estimatedInput |= actual?.Input is null;
            estimatedOutput |= actual?.Output is null;
            input += actual?.Input ?? step.Context.Total;
            output += generated;
            reasoning += Math.Clamp(actual?.Reasoning ?? step.OutReasoning, 0, generated);
            if (actual is { Input: > 0, Cached: >= 0 } && actual.Cached <= actual.Input)
            {
                cached += actual.Cached.Value;
                cacheInput += actual.Input.Value;
                cacheReports++;
            }
            if (actual is { Output: > 0, GenerationSeconds: > 0.05, IsSuccess: true } && actual.Throughput is <= 1000)
            {
                samples += actual.Output.Value;
                generation += actual.GenerationSeconds.Value;
            }
            if (step.UsdCost is { } amount) { cost += amount; priced++; }
            if (step.Seconds.HasValue || step.ToolSeconds > 0)
                elapsed = (elapsed ?? 0) + (step.Seconds ?? 0) + step.ToolSeconds;
            tools += step.ToolCount;
            toolSeconds += step.ToolSeconds;
        }
        return new(input, output, reasoning, estimatedInput, estimatedOutput, cacheInput > 0 ? (double)cached / cacheInput : null,
            cacheReports, tools, toolSeconds, elapsed, generation > 0 ? samples / generation : null, priced > 0 ? cost : null, priced);
    }
}
