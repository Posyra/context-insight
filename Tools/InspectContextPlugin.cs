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
        var id = chatContext.Data.Metadata.Id;
        var window = chatContext.ContextUsage.Snapshot;
        var start = _prefix.Capture(chatContext, null, null, window.ContextLimit ?? 0);
        var (analysis, history) = await Task.Run(async () =>
        {
            var prefix = await _prefix.ResolveAsync(chatContext, start, _settings.SavePrefixCounts, cancellationToken).ConfigureAwait(false);
            prefix = prefix with { EstimateImages = _settings.EstimateImages };
            var a = new ConversationAnalyzer(_counter).Analyze(chatContext.Data, prefix, cancellationToken);
            var h = new SessionStatisticsStore(Path.Combine(RuntimeConstants.WritableFolderPath, "db")).Read(id, cancellationToken, includeNested: chatContext is RootChatContext);
            return (UsageReconciliation.Match(a, h, null, out _), h);
        }, cancellationToken).ConfigureAwait(false);
        return Describe(analysis, history, window, Math.Clamp(lookback, 1, 40), chatContext.Data.Metadata.ActualTopic);
    }

    internal static string Describe(SessionAnalysis a, SessionHistory? history, ContextUsageSnapshot window, int lookback, string? title)
    {
        var sb = new StringBuilder();
        var mix = a.Current;
        sb.AppendLine($"# Context report{(string.IsNullOrWhiteSpace(title) ? string.Empty : " — " + title)}");
        sb.AppendLine();
        var used = window.TotalTokenCount; var limit = window.ContextLimit;
        sb.AppendLine(used is { } u
            ? $"Window: {u:N0} / {(limit is > 0 ? limit.Value.ToString("N0") : "unknown")} tokens" + (limit is > 0 ? $" ({(double)u / limit.Value:P1} used, {window.Kind})" : $" ({window.Kind})")
            : $"Window: not measured yet (limit {(limit is > 0 ? limit.Value.ToString("N0") : "unknown")}); estimated next prompt ≈{mix.Total:N0} tokens");
        sb.AppendLine($"Model: {window.ModelId ?? a.Prefix.Model ?? "unknown"}\n- turns {a.Turns.Length}\n- model requests {a.Steps.Length}\n- tool calls {a.ToolCalls} ({a.FailedTools} failed)\n- subagents {a.Agents.Length}");
        sb.AppendLine();
        sb.AppendLine("## Estimated composition of the next prompt");
        foreach (var c in Cats.All)
            if (mix[c] > 0) sb.AppendLine($"- {English(c)}: ≈{mix[c]:N0} ({mix.Share(c):P0})");
        sb.AppendLine($"- Total: ≈{mix.Total:N0} (local reconstruction using the host tokenizer and supported image dimensions)");
        if (a.Coverage.ProtectedBlocks > 0)
            sb.AppendLine($"- Protected reasoning: {a.Coverage.ProtectedBlocks} blocks. Only visible summaries are tokenized. Generated reasoning is part of output.");
        if (a.Steps.LastOrDefault() is { Actual.Input: > 0 } last)
            sb.AppendLine($"- Last request: {last.Actual.Input:N0} input, {Fmt.Exact(last.Actual.Output)} output, {Fmt.Exact(last.Actual.Reasoning)} reasoning within output. Unattributed input: {last.InputMix[Cat.Residual]:N0}.");
        if (a.Tools.Length > 0)
        {
            sb.AppendLine().AppendLine("## Tools by context cost");
            foreach (var t in a.Tools.OrderByDescending(t => t.ResultTokens + t.ArgTokens).Take(6))
                sb.AppendLine($"- {t.Name}: {t.Calls} calls, ≈{t.ResultTokens + t.ArgTokens:N0} tokens in context" + (t.Failures > 0 ? $", {t.Failures} failed" : string.Empty));
        }
        if (a.Steps.Length > 0)
        {
            sb.AppendLine().AppendLine("## Recent requests");
            foreach (var s in a.Steps.TakeLast(lookback))
                sb.AppendLine($"- turn {s.Turn + 1} step {s.IndexInTurn + 1}: context ≈{s.Context.Total:N0} (Δ {s.Delta.Total:+#,0;-#,0;0})" +
                    (s.Actual is { } actual ? $", actual in {actual.Input:N0} / out {actual.Output:N0}" + (actual.CacheRatio is { } hit ? $", cache {hit:P0}" : string.Empty) : string.Empty) +
                    (s.ToolCount > 0 ? $", {s.ToolCount} tool calls" : string.Empty));
        }
        var compactions = a.Events.Count(e => e.Kind == EventKind.Compaction);
        if (compactions > 0) sb.AppendLine().AppendLine($"Compactions so far: {compactions}.");
        var repeated = a.Files.Where(f => f.Reads >= 2).OrderByDescending(f => f.Reads).Take(4).ToArray();
        if (repeated.Length > 0)
        {
            sb.AppendLine().AppendLine("## Files read more than once");
            foreach (var f in repeated) sb.AppendLine($"- {f.Path}: {f.Reads} reads");
        }
        if (history is { Calls: > 0 })
            sb.AppendLine().AppendLine($"Session ledger: {history.Calls:N0} model calls, input {Fmt.Exact(history.Tokens.Input)}, cached {Fmt.Exact(history.Tokens.Cached)}, output {Fmt.Exact(history.Tokens.Output)}.");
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
