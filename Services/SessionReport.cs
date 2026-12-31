using System.Globalization;
using System.Text;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;

namespace Posyra.ContextInsight.Services;

internal readonly record struct ReportOptions(bool IncludeLabels, bool IncludeCost)
{
    public static ReportOptions From(InsightSettings settings) =>
        new(settings.AllowContentPreview && settings.IncludeReportLabels, settings.ShowCostEstimates);
}

/// <summary>A single immutable session, written as a pair of local files. Never evaluate content loaders.</summary>
internal static class SessionReport
{
    public static async Task<string?> WriteAsync(string directory, SessionSnapshot snapshot, InsightSettings settings, CancellationToken token,
        Func<bool>? stillCurrent = null)
    {
        token.ThrowIfCancellationRequested();
        if (!settings.AllowReportExport || snapshot.ChatId is null ||
            snapshot.Analysis is { Steps.IsEmpty: true, Current.Total: 0, Billed.Total: 0 }) return null;
        var options = ReportOptions.From(settings);
        var parent = Path.Combine(directory, "exports");
        var name = $"context-{DateTimeOffset.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        var staging = Path.Combine(parent, "." + name);
        var finished = Path.Combine(parent, name);
        try
        {
            Directory.CreateDirectory(staging);
            await File.WriteAllTextAsync(Path.Combine(staging, "report.md"), Markdown(snapshot, options), new UTF8Encoding(false), token).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, "steps.csv"), Csv(snapshot.Analysis, options, token), new UTF8Encoding(true), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!settings.AllowReportExport || options != ReportOptions.From(settings) || stillCurrent?.Invoke() == false) return null;
            Directory.Move(staging, finished);
            return finished;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static string Markdown(SessionSnapshot s, ReportOptions options)
    {
        var a = s.Analysis;
        var reading = s.Reading;
        var sb = new StringBuilder();
        sb.Append("# ").Append(Tr.Of("上下文洞察", "Context Insight"));
        if (options.IncludeLabels && !string.IsNullOrWhiteSpace(s.Title)) sb.Append(" — ").Append(Escape(s.Title));
        sb.AppendLine().AppendLine().AppendLine($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}").AppendLine();
        sb.AppendLine(Tr.Of("| 指标 | 数值 |", "| Metric | Value |")).AppendLine("| --- | ---: |");
        Metric(Tr.Of("模型", "Model"), Escape(s.Window.Model ?? Fmt.None));
        Metric(Tr.Of("最近窗口", "Latest window"), $"{Fmt.Exact(reading.Used)} / {Fmt.Exact(reading.Capacity)} ({Fmt.Percent(s.Occupied)})");
        Metric(Tr.Of("读数来源", "Source"), reading.Source);
        Metric(Tr.Of("下次输入预估", "Projected input"), Fmt.Approx(reading.NextEstimate, false));
        Metric(Tr.Of("轮次 / 步骤", "Turns / steps"), $"{a.Turns.Length} / {a.Head}");
        Metric(Tr.Of("工具调用 / 失败", "Tool calls / failures"), $"{a.ToolCalls} / {a.FailedTools}");
        Metric(Tr.Of("子代理", "Subagents"), a.Agents.Length.ToString());
        Metric(Tr.Of("受保护片段 / 未加载节点", "Protected blocks / unloaded nodes"), $"{a.Coverage.ProtectedBlocks} / {a.Coverage.Unloaded}");
        if (s.History?.UsageCoverage is { } usage)
        {
            Metric(Tr.Of("有用量记录的请求", "Usage coverage"), $"{usage.Reports} / {usage.Calls}");
            Metric(Tr.Of("已记录用量", "Recorded usage"), Fmt.Exact(usage.Total));
            Metric(Tr.Of("缓存命中", "Cache hit"), Fmt.Percent(usage.CacheHit));
            Metric(Tr.Of("推理占输出比例", "Reasoning share of output"), Fmt.Percent(usage.ReasoningShare));
        }
        if (options.IncludeCost) Metric(Tr.Of("预估费用 / 已计价请求", "Estimated cost / priced requests"),
            $"{Fmt.Usd(s.Cost.Usd)} ({s.Cost.Priced}/{s.Cost.Requests})");
        sb.AppendLine().AppendLine(Tr.Of("## 上下文组成", "## Context composition")).AppendLine();
        sb.AppendLine(Tr.Of("| 成分 | 最近窗口 | 下次输入（本地估算） | 累计用量归因 |", "| Category | Latest window | Next input (local) | Attributed usage |"))
            .AppendLine("| --- | ---: | ---: | ---: |");
        foreach (var c in Cats.All)
            if (reading.Parts[c] != 0 || a.Current[c] != 0 || a.Billed[c] != 0)
                Row(Tr.Name(c), reading.Parts[c], a.Current[c], a.Billed[c]);
        Row(Tr.Of("**合计**", "**Total**"), reading.Parts.Total, a.Current.Total, a.Billed.Total);
        sb.AppendLine().AppendLine(Tr.Of("组成按可见条目估算。窗口和累计上报分别对账。缓存包含在输入中，推理包含在输出中。",
            "Category amounts are estimates. The last window and cumulative usage reconcile separately. Input includes cache reads. Output includes reasoning."));
        var time = a.Timing;
        sb.AppendLine().AppendLine(Tr.Of("## 分支耗时", "## Branch timing")).AppendLine();
        sb.AppendLine(Tr.Of("| 阶段 | 时长 |", "| Stage | Duration |")).AppendLine("| --- | ---: |");
        Metric(Tr.Of("等待", "Waiting"), Fmt.Duration(time.Waiting));
        Metric(Tr.Of("推理", "Reasoning"), Fmt.Duration(time.Thinking));
        Metric(Tr.Of("回答", "Answering"), Fmt.Duration(time.Answering));
        Metric(Tr.Of("工具参数", "Tool arguments"), Fmt.Duration(time.ToolArgs));
        Metric(Tr.Of("工具执行", "Tool execution"), Fmt.Duration(time.ToolRuns));
        Metric(Tr.Of("其他开销", "Other"), Fmt.Duration(time.Other));
        if (options.IncludeLabels && !s.Insights.IsEmpty)
        {
            sb.AppendLine().AppendLine(Tr.Of("## 值得关注", "## Highlights")).AppendLine();
            foreach (var insight in s.Insights) sb.AppendLine($"- **{Escape(insight.Title)}**  {Escape(insight.Detail)}");
        }
        if (a.Tools.Length > 0)
        {
            sb.AppendLine().AppendLine(Tr.Of("## 工具", "## Tools")).AppendLine()
                .AppendLine(Tr.Of("| 名称 | 调用 | 失败 | 参数与结果估算 | 秒 |", "| Tool | Calls | Failed | Estimated arguments and results | Seconds |"))
                .AppendLine("| --- | ---: | ---: | ---: | ---: |");
            foreach (var t in a.Tools) sb.AppendLine($"| {Escape(t.Name)} | {t.Calls} | {t.Failures} | {Fmt.Exact(t.ResultTokens + t.ArgTokens)} | {t.Seconds.ToString("0.###", CultureInfo.InvariantCulture)} |");
        }
        if (!a.Events.IsEmpty)
        {
            sb.AppendLine().AppendLine(Tr.Of("## 事件", "## Events")).AppendLine();
            foreach (var e in a.Events)
            {
                sb.Append($"- {e.Time.ToLocalTime():yyyy-MM-dd HH:mm:ss}  **{Tr.Name(e.Kind)}**");
                if (options.IncludeLabels) sb.Append("  ").Append(Escape(e.Title));
                if (e.TokenDelta is { } delta) sb.Append($" ({Fmt.Signed(delta, false)})");
                sb.AppendLine();
            }
        }
        return sb.ToString();

        void Metric(string name, string value) => sb.AppendLine($"| {name} | {value} |");
        void Row(string name, long window, long next, long billed) =>
            sb.AppendLine($"| {name} | {Fmt.Exact(window)} | {Fmt.Exact(next)} | {Fmt.Exact(billed)} |");
    }

    private static string Escape(string text)
    {
        var output = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsControl(c)) { output.Append(' '); continue; }
            if (c is '\\' or '|' or '[' or ']' or '`' or '*' or '_' or '<' or '>' or '!') output.Append('\\');
            output.Append(c);
        }
        return output.ToString();
    }

    internal static string Csv(SessionAnalysis a, ReportOptions options, CancellationToken token = default)
    {
        var sb = new StringBuilder("Step,Turn,StepInTurn,StartedAt,Model,EstimatedContext,Delta," + string.Join(',', Cats.All.Select(c => "Est" + c)) +
            ",ActualInput,ActualCached,ActualOutput,ActualReasoning,Seconds,GenerationSeconds,ToolCount,ToolSeconds" + (options.IncludeCost ? ",UsdCost" : "") +
            ",AttributedInput,AttributedDelta,Retries," + string.Join(',', Cats.All.Select(c => "Attributed" + c)) +
            ",ReportedTotal,GeneratedReasoning,GeneratedAnswer,GeneratedToolCalls,GeneratedResidual\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var s in a.Steps)
        {
            token.ThrowIfCancellationRequested();
            sb.Append(s.Index + 1).Append(',').Append(s.Turn + 1).Append(',').Append(s.IndexInTurn + 1).Append(',').Append(s.Started.ToString("O", inv)).Append(',')
                .Append(Cell(s.Actual?.Model)).Append(',').Append(s.Context.Total).Append(',').Append(s.Delta.Total);
            foreach (var c in Cats.All) sb.Append(',').Append(s.Context[c]);
            sb.Append(',').Append(s.Actual?.Input).Append(',').Append(s.Actual?.Cached).Append(',').Append(s.Actual?.Output).Append(',').Append(s.Actual?.Reasoning)
                .Append(',').Append(s.Seconds?.ToString("0.###", inv)).Append(',').Append(s.Actual?.GenerationSeconds?.ToString("0.###", inv))
                .Append(',').Append(s.ToolCount).Append(',').Append(s.ToolSeconds.ToString("0.###", inv));
            if (options.IncludeCost) sb.Append(',').Append(s.UsdCost?.ToString("0.######", inv));
            sb.Append(',').Append(s.InputMix.Total).Append(',').Append(s.InputDelta.Total).Append(',').Append(s.Actual?.Retries);
            foreach (var c in Cats.All) sb.Append(',').Append(s.InputMix[c]);
            var output = s.Generated ?? UsageReconciliation.ProjectOutput(s, s.Actual?.Output, s.Actual?.Reasoning);
            sb.Append(',').Append(s.Actual?.ReportedTotal).Append(',').Append(output[Cat.Reasoning]).Append(',').Append(output[Cat.Answer])
                .Append(',').Append(output[Cat.ToolCalls]).Append(',').Append(output[Cat.Residual]).Append('\n');
        }
        return sb.ToString();

        static string Cell(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (text[0] is '=' or '+' or '-' or '@') text = "'" + text;
            return text.IndexOfAny([',', '"']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }
}
