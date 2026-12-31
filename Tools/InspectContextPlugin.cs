using System.ComponentModel;
using System.Text;
using DynamicData;
using Everywhere.Chat;
using Everywhere.Chat.Permissions;
using Everywhere.Chat.Plugins;
using Everywhere.Common;
using Everywhere.Harness;
using Everywhere.I18N;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Tools;

/// <summary>Lets the assistant read its own context report, the counterpart of a <c>/context</c> command.</summary>
internal sealed class InspectContextPlugin : ModChatPlugin
{
    private readonly TokenCounter _counter;
    private readonly PrefixProvider _prefix;
    private readonly InsightSettings _settings;

    public override IDynamicLocaleKey HeaderKey { get; } = new DirectLocaleKey(Tr.Of("上下文洞察", "Context Insight"));
    public override IDynamicLocaleKey DescriptionKey { get; } = new DirectLocaleKey(Tr.Of("读取发起调用的会话的上下文构成、用量与活动。", "Reads the context composition, usage and activity of the calling chat."));
    public override TablerIconKind? Icon => TablerIconKind.ChartDonut;

    public InspectContextPlugin(TokenCounter counter, PrefixProvider prefix, InsightSettings settings) : base("inspect_context")
    {
        _counter = counter; _prefix = prefix; _settings = settings;
        _functionsSource.Add(new NativeChatFunction(DescribeAsync, ChatFunctionPermissions.FileRead));
    }

    [ChatFunction("describe_context")]
    [Description("Report the calling chat's context window: occupancy, estimated composition by category, recent steps, heaviest tools, and usage totals. " +
                 "Use it to decide whether to compact, delegate to a subagent, or avoid re-reading large files. The optional lookback limits the listed recent steps.")]
    private async Task<string> DescribeAsync([FromChatServices] ChatContext chatContext, int lookback = 8, CancellationToken cancellationToken = default)
    {
        if (!_settings.EnableAssistantTool) return "Context reporting is disabled.";
        var id = chatContext.Data.Metadata.Id;
        var revision = chatContext.Data.BranchRevision;
        var window = _prefix.Usage.Read(chatContext);
        var start = _prefix.Capture(chatContext, null, null, window.ContextLimit ?? 0);
        var (analysis, history) = await Task.Run(async () =>
        {
            var prefix = await _prefix.ResolveAsync(chatContext, start, _settings.SavePrefixCounts, cancellationToken).ConfigureAwait(false);
            prefix = prefix with { EstimateImages = _settings.EstimateImages };
            var a = new ConversationAnalyzer(_counter).Analyze(chatContext.Data, prefix, cancellationToken);
            var h = new SessionStatisticsStore(Path.Combine(RuntimeConstants.WritableFolderPath, "db")).Read(id, cancellationToken, includeNested: chatContext is RootChatContext, childIds: a.ChildIds);
            return (UsageReconciliation.Match(a, h, null, out _, cancellationToken, _settings.CalibrateToolUsage), h);
        }, cancellationToken).ConfigureAwait(false);
        if (!_settings.EnableAssistantTool) return "Context reporting is disabled.";
        if (analysis.Revision != revision || chatContext.Data.BranchRevision != revision)
            return "The conversation branch changed while reading the report. Request a fresh reading.";
        return Describe(analysis, history, window, Math.Clamp(lookback, 1, 40), _settings);
    }

    internal static string Describe(SessionAnalysis a, SessionHistory? history, ContextUsageSnapshot window, int lookback, InsightSettings settings)
    {
        var sb = new StringBuilder();
        var mix = a.Current;
        var reading = WindowReading.Resolve(a, new(window.ModelId, window.Kind.ToString(), window.TotalTokenCount, window.ContextLimit,
            window.CachedInputTokenCount, window.InputTokenCount, window.OutputTokenCount, window.ReasoningTokenCount,
            window.UpdatedAt, window.IsCompactedAwaitingMeasurement, null), settings.UseHistoryMeasurement);
        sb.AppendLine("# Context report").AppendLine();
        sb.AppendLine($"Window ({reading.Source}): {Fmt.Exact(reading.Used)} / {Fmt.Exact(reading.Capacity)} tokens ({Fmt.Percent(reading.Ratio)}).");
        sb.AppendLine($"Projected next input: ≈{reading.NextEstimate:N0} tokens.");
        if (reading.IsReported)
            sb.AppendLine($"Last measurement: {Fmt.Exact(reading.LastInput)} input, {Fmt.Exact(reading.LastOutput)} output, {Fmt.Exact(reading.LastReasoning)} reasoning within output. Unassigned: {Fmt.Exact(reading.Parts[Cat.Residual])}.");
        sb.AppendLine($"Model: {window.ModelId ?? a.Prefix.Model ?? "unknown"}\n- turns {a.Turns.Length}\n- model requests {a.Steps.Length}\n- tool calls {a.ToolCalls} ({a.FailedTools} failed)\n- subagents {a.Agents.Length}");
        sb.AppendLine();
        sb.AppendLine("## Estimated composition of the next prompt");
        foreach (var c in Cats.All)
            if (mix[c] > 0) sb.AppendLine($"- {English(c)}: ≈{mix[c]:N0} ({mix.Share(c):P0})");
        sb.AppendLine($"- Total: ≈{mix.Total:N0} (local reconstruction using the host tokenizer and supported image dimensions)");
        if (a.Coverage.ProtectedBlocks > 0)
            sb.AppendLine($"- Protected reasoning: {a.Coverage.ProtectedBlocks} blocks. Only visible summaries are tokenized. Generated reasoning is part of output.");
        if (settings.ShowTools && a.Tools.Length > 0)
        {
            sb.AppendLine().AppendLine("## Tools across the loaded branch");
            foreach (var t in a.Tools.OrderByDescending(t => t.ResultTokens + t.ArgTokens).Take(6))
                sb.AppendLine($"- {t.Name}: {t.Calls} calls, ≈{t.ResultTokens + t.ArgTokens:N0} argument and result tokens" + (t.Failures > 0 ? $", {t.Failures} failed" : string.Empty));
        }
        if (a.Steps.Length > 0)
        {
            sb.AppendLine().AppendLine("## Recent requests");
            foreach (var s in a.Steps.TakeLast(lookback))
                sb.AppendLine($"- turn {s.Turn + 1} step {s.IndexInTurn + 1}: context ≈{s.Context.Total:N0} (Δ {s.Delta.Total:+#,0;-#,0;0})" +
                    (s.Actual is { } actual ? $", actual in {Fmt.Exact(actual.Input)} / out {Fmt.Exact(actual.Output)}" + (actual.CacheRatio is { } hit ? $", cache {hit:P0}" : string.Empty) : string.Empty) +
                    (s.ToolCount > 0 ? $", {s.ToolCount} tool calls" : string.Empty));
        }
        var compactions = a.Events.Count(e => e.Kind == EventKind.Compaction);
        if (compactions > 0) sb.AppendLine().AppendLine($"Compactions so far: {compactions}.");
        var repeated = settings.AllowContentPreview && settings.AllowAssistantFileNames
            ? a.Files.Where(f => f.Reads >= 2).OrderByDescending(f => f.Reads).Take(4).ToArray() : [];
        if (repeated.Length > 0)
        {
            sb.AppendLine().AppendLine("## Files read more than once");
            foreach (var f in repeated) sb.AppendLine($"- {f.Name.Replace('\r', ' ').Replace('\n', ' ')}: {f.Reads} reads");
        }
        if (history is { Calls: > 0, UsageCoverage: { } coverage })
            sb.AppendLine().AppendLine($"Session ledger: {coverage.Reports:N0}/{coverage.Calls:N0} model calls reported usage, {coverage.Total:N0} tokens. " +
                $"Input {coverage.Input:N0}, cache hit {Fmt.Percent(coverage.CacheHit)}, output {coverage.Output:N0}, unsplit {coverage.Unsplit:N0}.");
        if (a.Coverage.Unloaded > 0) sb.AppendLine().AppendLine($"Note: {a.Coverage.Unloaded} history nodes are not loaded and are missing from the estimate.");
        return sb.ToString().TrimEnd();
    }

    private static string English(Cat c) => c switch
    {
        Cat.System => "System prompt", Cat.Tools => "Tool schemas", Cat.User => "User messages", Cat.Injected => "Injected context", Cat.Skills => "Skill injections",
        Cat.Reasoning => "Reasoning", Cat.Answer => "Answers", Cat.ToolCalls => "Tool calls", Cat.ToolResults => "Tool results",
        Cat.Attachments => "Attachments and references", Cat.Summary => "Compaction summaries",
        Cat.Reminders => "Runtime reminders", Cat.AgentResults => "Subagent reports",
        Cat.Media => "Image input", Cat.Residual => "Request difference", Cat.Auxiliary => "Other requests", _ => c.ToString()
    };
}
