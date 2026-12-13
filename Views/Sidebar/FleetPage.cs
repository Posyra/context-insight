using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Everywhere.Automation;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>The agent family of this chat: the main agent and every subagent it launched.</summary>
internal sealed class FleetPage(SessionEngine engine) : IPage
{
    private readonly Border _host = new();
    private object? _key;
    public Control Root => _host;

    public void Update(SessionSnapshot s)
    {
        var a = s.Analysis;
        var key = (a.Agents, a.Current, s.Window.Used, s.Busy);
        if (key.Equals(_key)) return;
        var first = _key is null;
        _key = key;
        var agents = a.Agents;
        var rates = engine.Settings.ShowCostEstimates;
        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 6 };
        tiles.Children.Add(StatTile(Tr.Of("智能体", "Agents"), (agents.Length + 1).ToString()).At(0));
        tiles.Children.Add(StatTile(Tr.Of("运行中", "Running"), (agents.Count(x => x.Running) + (s.Busy ? 1 : 0)).ToString(), null, Palette.Green).At(1));
        tiles.Children.Add(StatTile(Tr.Of("子代理步数", "Sub steps"), agents.Sum(x => x.Steps).ToString(), null, Palette.Teal).At(2));
        tiles.Children.Add(StatTile(Tr.Of("子代理词元", "Sub tokens"), Fmt.Tokens(agents.Sum(x => x.Input + x.Output)), null, Palette.Violet,
            Tr.Of("子代理各次请求的输入与输出之和（服务商上报）。", "Sum of provider-reported input and output over all subagent requests.")).At(3));
        var list = Col(8, tiles, AgentCard(Tr.Of("主智能体", "Main agent"), s.Title, s.Busy, false, a.Current, s.Window.Used, s.Window.Capacity,
            Tr.Of($"{a.Steps.Length} 步   {a.ToolCalls} 次工具", $"{a.Steps.Length} steps   {a.ToolCalls} tools"), s.Window.Model, null, null, 0, null));
        if (agents.Length == 0)
            list.Children.Add(Empty(TablerIconKind.Robot, Tr.Of("本会话没有子代理", "No subagents in this chat"),
                Tr.Of("助手调用 run_subagent 后，每个子代理的上下文、用量与回报会显示在这里。", "When the assistant calls run_subagent, each subagent's context, usage and report appears here.")));
        var index = 0;
        foreach (var agent in agents.OrderBy(x => x.Started))
        {
            var meta = Tr.Of($"{agent.Steps} 步   {agent.Tools} 次工具   {Fmt.Duration(agent.Seconds)}", $"{agent.Steps} steps   {agent.Tools} tools   {Fmt.Duration(agent.Seconds)}");
            var usage = agent.Input + agent.Output > 0 ? Tr.Of($"输入 {Fmt.Tokens(agent.Input)}   输出 {Fmt.Tokens(agent.Output)}" + (agent.Input > 0 ? $"   缓存 {Fmt.Percent((double)agent.Cached / agent.Input, 0)}" : string.Empty),
                $"in {Fmt.Tokens(agent.Input)}   out {Fmt.Tokens(agent.Output)}" + (agent.Input > 0 ? $"   cache {Fmt.Percent((double)agent.Cached / agent.Input, 0)}" : string.Empty)) : null;
            var card = AgentCard(agent.Title, agent.Brief, agent.Running, agent.Failed, agent.Context, agent.LastInput, agent.ContextLimit, meta, agent.Model, usage,
                agent.Report, agent.Depth, () => engine.InspectStep(agent.ParentStep));
            list.Children.Add(first ? card.Enter(++index) : card);
        }
        _ = rates;
        _host.Child = list;
    }

    private static Border AgentCard(string title, string? brief, bool running, bool failed, Mix context, long? used, long? limit, string meta, string? model,
        string? usage, string? report, int depth, Action? locate)
    {
        var status = running ? Chip(Tr.Of("运行中", "Running"), Palette.Green, TablerIconKind.PlayerPlay) : failed ? Chip(Tr.Of("失败", "Failed"), Palette.Red, TablerIconKind.AlertTriangle)
            : Chip(Tr.Of("已完成", "Done"), Palette.Slate, TablerIconKind.Check);
        var avatar = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Background = Palette.Solid(Palette.Fade(depth == 0 ? Palette.Indigo : Palette.Teal, 0.16)),
            Child = new TablerIcon { Kind = depth == 0 ? TablerIconKind.Sparkles : TablerIconKind.Robot, Size = 15, Width = 15, Height = 15, Foreground = Palette.Solid(depth == 0 ? Palette.Indigo : Palette.Teal) } };
        var name = Text(title, 12.5, K.Ink, FontWeight.SemiBold);
        var body = Col(7, Cols("Auto,*,Auto", 8, avatar, Col(0, name, Text(model ?? string.Empty, 10.5, K.Muted)), status));
        if (brief is { Length: > 0 }) { var b = Text(brief, 11.5, K.Muted, wrap: true); b.MaxLines = 2; b.TextTrimming = TextTrimming.CharacterEllipsis; body.Children.Add(b); }
        var total = used ?? context.Total;
        var bar = new StackBar(8);
        bar.Set(Shared.Parts(context, context.Total > 0 && used is > 0 ? (double)used.Value / context.Total : 1), limit ?? 0);
        body.Children.Add(bar);
        var size = (used is null ? "≈" : string.Empty) + Fmt.Tokens(total) + (limit is > 0 ? $" / {Fmt.Tokens(limit)}  ({Fmt.Percent((double)total / limit.Value)})" : string.Empty);
        body.Children.Add(Cols("*,Auto", 8, Text(meta, 11, K.Muted), Num(size, 11.5, FontWeight.Medium)));
        if (usage is not null) body.Children.Add(Text(usage, 11, K.Muted));
        if (report is { Length: > 0 })
            body.Children.Add(new Disclosure(Text(Tr.Of("最终回报", "Final report"), 11.5, K.Ink, FontWeight.Medium), () =>
            {
                var text = new SelectableTextBlock { Text = report, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
                text.Bind(TextBlock.ForegroundProperty, K.Ink);
                return Inset(text, 8, 8).Margin(0, 2, 0, 4);
            }).Root);
        if (locate is not null)
        {
            var go = Action(Tr.Of("定位到发起它的那一步", "Locate the launching step"), "Ghost", TablerIconKind.Target);
            go.Click += (_, _) => locate(); go.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(go);
        }
        var card = Card(body, 12);
        card.Margin = new Thickness(Math.Min(depth, 3) * 12, 0, 0, 0);
        return card;
    }
}

/// <summary>Where the numbers come from, how complete they are, and the assistant's context policy.</summary>
internal sealed class DiagnosticsPage : IPage
{
    private readonly SessionEngine _engine;
    private readonly Border _measure = new(), _coverage = new(), _ledger = new();
    private readonly Border _policy;
    private object? _key;
    public Control Root { get; }

    public DiagnosticsPage(SessionEngine engine)
    {
        _engine = engine;
        _policy = Card(new Disclosure(Header(TablerIconKind.Adjustments, Tr.Of("当前助手的上下文策略", "Assistant context policy"), null, Palette.Violet), PolicyEditor).Root, 8);
        _policy.IsVisible = engine.Settings.ShowPolicyEditor;
        var privacy = Text(Tr.Of("本页所有估算都在本机完成。插件只读访问宿主的统计库与会话元数据，落盘的只有计数，不保存提示词、消息或工具输出。",
            "All estimates are computed locally. The mod reads the host statistics and chat metadata read-only and stores counts only — never prompts, messages or tool output."), 11, K.Muted, wrap: true);
        Root = Col(10, _measure.Enter(0), _coverage.Enter(1), _ledger.Enter(2), _policy.Enter(3), privacy.Enter(4));
    }

    public void Update(SessionSnapshot s)
    {
        var a = s.Analysis; var w = s.Window; var h = s.History;
        var key = (w, s.Reading, a.Coverage, a.Prefix, h?.Calls, h?.Failures, s.Cost, a.Steps.Length);
        if (key.Equals(_key)) return;
        _key = key;
        var source = Shared.ReadingSource(s.Reading);
        _measure.Child = Card(Col(6, Header(TablerIconKind.Ruler2, Tr.Of("窗口测量", "Window measurement"), null, Palette.Blue),
            Pair(Tr.Of("模型", "Model"), w.Model ?? Fmt.None), Pair(Tr.Of("数据来源", "Source"), source), Pair(Tr.Of("测量时间", "Measured at"), Fmt.Clock(w.MeasuredAt ?? a.Steps.LastOrDefault()?.Actual?.Finished)),
            Pair(Tr.Of("已用 / 容量", "Used / limit"), $"{Fmt.Exact(s.Reading.Used)} / {Fmt.Exact(w.Capacity)}"),
            Pair(Tr.Of("输入（其中缓存）", "Input (cached)"), $"{Fmt.Exact(s.Reading.LastInput)} ({Fmt.Exact(w.Cached)})"), Pair(Tr.Of("输出（其中推理）", "Output (reasoning)"), $"{Fmt.Exact(s.Reading.LastOutput)} ({Fmt.Exact(w.Reasoning)})"),
            Pair(Tr.Of("自动压缩线", "Compaction threshold"), w.CompressionPercent is { } p ? $"{p}%" : Fmt.None), Pair(Tr.Of("占用预警线", "Warning threshold"), $"{_engine.Settings.WarningPercent}%")));

        var matched = a.Steps.Count(x => x.Actual is not null);
        var last = a.Steps.LastOrDefault(x => x.Actual?.Input is > 0);
        var body = Col(6, Header(TablerIconKind.Checklist, Tr.Of("估算覆盖", "Estimate coverage"), null, Palette.Teal),
            Pair(Tr.Of("系统提示与工具定义", "Prompt and tools"), Shared.Source(a.Prefix.Source)),
            Pair(Tr.Of("分支节点 / 未加载", "Branch nodes / unloaded"), $"{a.Coverage.Nodes} / {a.Coverage.Unloaded}"),
            Pair(Tr.Of("未计量条目（图像等）", "Unmeasured items (images…)"), $"{a.Coverage.Unmeasured} ({a.Coverage.Images})"),
            Pair(Tr.Of("步骤与请求记录匹配", "Steps matched to requests"), $"{matched} / {a.Steps.Length}"));
        if (last is not null) body.Children.Add(Pair(Tr.Of("最近一步 估算 / 实际", "Last step est. / actual"), $"{Fmt.Exact(last.Context.Total)} / {Fmt.Exact(last.Actual!.Input)}",
            Tr.Of("估算使用宿主同款分词器（o200k_base），有尺寸且已匹配模型的图像按预览尺寸估算；不同厂商的分词会有差异。", "Estimates use the host tokenizer (o200k_base) and known image dimensions. Vendor tokenizers and framing differ.")));
        body.Children.Add(Pair(Tr.Of("保护片段 / 未回传", "Protected / skipped"), $"{a.Coverage.ProtectedBlocks} / {a.Coverage.OmittedReasoning}"));
        body.Children.Add(Pair(Tr.Of("图像块 / 已卸载", "Images / offloaded"), $"{a.Coverage.Images} / {a.Coverage.OffloadedImages}"));
        body.Children.Add(Pair(Tr.Of("下次输入预估", "Projected input"), Fmt.Approx(s.Reading.NextEstimate)));
        if (last is not null)
        {
            var replay = Math.Max(0, last.InputMix[Cat.Reasoning] - last.Context[Cat.Reasoning]);
            if (replay > 0) body.Children.Add(Pair(Tr.Of("推理回传估算", "Possible reasoning replay"), Fmt.Approx(replay)));
            body.Children.Add(Pair(Tr.Of("最近请求差额", "Last residual"), Fmt.Exact(last.InputMix[Cat.Residual])));
            var drift = a.Steps.Where(step => step.Actual?.Input > 0).TakeLast(20)
                .Select(step => Math.Abs((double)step.Context.Total / step.Actual!.Input!.Value - 1)).Order().ToArray();
            if (drift.Length > 0) body.Children.Add(Pair(Tr.Of("近 20 步原始偏差中位数", "Median raw error (20 steps)"),
                Fmt.Percent((drift[(drift.Length - 1) / 2] + drift[drift.Length / 2]) / 2)));
        }
        if (a.Prefix.Note is { } note) body.Children.Add(Text(note, 11, K.Muted, wrap: true));
        if (a.Coverage.RoundLimited) body.Children.Add(Text(Tr.Of("助手设置了历史轮数上限，较早的轮次不会进入下一次请求。", "The assistant limits history rounds; older turns are not sent."), 11, K.Muted, wrap: true));
        if (a.Coverage.Unloaded > 0)
        {
            var load = Action(Tr.Of("加载全部历史并重新估算", "Load all history and re-estimate"), "Secondary", TablerIconKind.Download);
            load.Click += async (_, _) => { load.IsEnabled = false; await _engine.LoadAllAsync(); load.IsEnabled = true; };
            load.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(load);
        }
        _coverage.Child = Card(body);

        _ledger.Child = Card(Col(6, Header(TablerIconKind.Database, Tr.Of("会话调用记录", "Session ledger"), null, Palette.Slate),
            Pair(Tr.Of("模型调用（含辅助调用）", "Model calls (incl. auxiliary)"), h is { Calls: >= 0 } ? h.Calls.ToString() : Fmt.None,
                Tr.Of("包含标题生成、工具审批、上下文压缩等辅助请求。", "Includes title generation, tool approval and compaction requests.")),
            Pair(Tr.Of("失败 / 取消", "Failed / canceled"), h is { Failures: >= 0 } ? $"{h.Failures} / {h.Cancellations}" : Fmt.None),
            _engine.Settings.ShowCostEstimates ? Pair(Tr.Of("已计价请求", "Priced requests"), $"{s.Cost.Priced} / {s.Cost.Requests}") : null, _engine.Settings.ShowCostEstimates ? Pair(Tr.Of("预估费用", "Estimated cost"), Fmt.Usd(s.Cost.Usd)) : null,
            Pair(Tr.Of("视觉采集事件", "Visual captures"), h is { VisualEvents: >= 0 } ? h.VisualEvents.ToString() : Fmt.None),
            Pair(Tr.Of("数据目录", "Data directory"), "…/" + Path.GetFileName(_engine.DataDirectory), _engine.DataDirectory)));
    }

    private Control PolicyEditor()
    {
        if (_engine.CurrentPolicy is not { } initial) return Text(Tr.Of("请先在输入区选择一个助手。", "Select an assistant in the composer first."), 11.5, K.Muted).Margin(6, 6);
        var threshold = new NumericUpDown { Minimum = 5, Maximum = 95, Increment = 1, FormatString = "0", Value = initial.Threshold, MinHeight = 30 };
        var values = Enum.GetValues<VisualContextLengthLimit>();
        var modes = new ComboBox { ItemsSource = values.Select(v => v.ToString()).ToArray(), SelectedIndex = Array.IndexOf(values, initial.VisualBudget), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 30 };
        var note = Text(Tr.Of($"影响使用「{initial.Name}」的所有会话，从下一次请求生效。", $"Affects every chat that uses “{initial.Name}”, from the next request."), 11, K.Muted, wrap: true);
        var apply = Action(Tr.Of("应用到此助手", "Apply to this assistant"), "Secondary");
        apply.HorizontalAlignment = HorizontalAlignment.Left;
        apply.Click += (_, _) =>
        {
            if (threshold.Value is not { } n || modes.SelectedIndex < 0) return;
            note.Text = _engine.ApplyPolicy(initial, (int)n, values[modes.SelectedIndex]);
            if (_engine.CurrentPolicy is { } current && current.Id == initial.Id) initial = current;
        };
        return Col(6, Text(Tr.Of("自动压缩阈值（%）", "Automatic compaction threshold (%)"), 11.5, K.Muted), threshold, Text(Tr.Of("视觉上下文详略", "Visual context detail"), 11.5, K.Muted), modes,
            Pair(Tr.Of("历史轮数上限", "History round limit"), initial.MaxRounds < 0 ? Tr.Of("不限", "Unlimited") : initial.MaxRounds.ToString()), apply, note).Margin(6, 4, 6, 8);
    }
}

/// <summary>Writes a Markdown report and a per-step CSV of the current session into the mod data directory.</summary>
internal static class SessionReport
{
    public static async Task<string?> WriteAsync(string directory, SessionSnapshot s)
    {
        if (s.ChatId is not { } id || s.Analysis.Steps.Length == 0 && s.Analysis.Current.Total == 0) return null;
        try
        {
            var folder = Path.Combine(directory, "exports");
            Directory.CreateDirectory(folder);
            var stem = Path.Combine(folder, $"context-{id:N}");
            await File.WriteAllTextAsync(stem + "-report.md", Markdown(s), new UTF8Encoding(false)).ConfigureAwait(false);
            await File.WriteAllTextAsync(stem + "-steps.csv", Csv(s.Analysis), new UTF8Encoding(true)).ConfigureAwait(false);
            return stem + "-report.md";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string Markdown(SessionSnapshot s)
    {
        var a = s.Analysis; var w = s.Window; var sb = new StringBuilder();
        sb.AppendLine($"# Context Insight — {s.Title}").AppendLine();
        sb.AppendLine($"- Chat: `{s.ChatId}`").AppendLine($"- Exported: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}").AppendLine($"- Model: {w.Model ?? "—"}");
        sb.AppendLine($"- Window: {Fmt.Exact(s.Reading.Used)} / {Fmt.Exact(w.Capacity)} tokens ({Fmt.Percent(s.Occupied)})");
        sb.AppendLine($"- Turns: {a.Turns.Length}\n- Steps: {a.Steps.Length}\n- Tool calls: {a.ToolCalls} ({a.FailedTools} failed)\n- Subagents: {a.Agents.Length}");
        sb.AppendLine($"- Estimated cost: {Fmt.Usd(s.Cost.Usd)} (priced {s.Cost.Priced}/{s.Cost.Requests} requests)").AppendLine();
        sb.AppendLine("## Current context (estimated)").AppendLine().AppendLine("| Category | Tokens | Share |").AppendLine("| --- | ---: | ---: |");
        foreach (var c in Cats.All) sb.AppendLine($"| {Tr.Name(c)} | {Fmt.Exact(a.Current[c])} | {Fmt.Percent(a.Current.Share(c))} |");
        sb.AppendLine($"| **Total** | **{Fmt.Exact(a.Current.Total)}** | |").AppendLine();
        sb.AppendLine($"Window source: {s.Reading.Source}. Projected input: ≈{s.Reading.NextEstimate:N0}. Protected blocks: {a.Coverage.ProtectedBlocks}. Unloaded nodes: {a.Coverage.Unloaded}.").AppendLine();
        if (a.Billed.Total > 0)
        {
            sb.AppendLine("## Attributed usage").AppendLine();
            foreach (var cat in Cats.All.Where(c => a.Billed[c] > 0)) sb.AppendLine($"- {Tr.Name(cat)}  {Fmt.Exact(a.Billed[cat])}");
            sb.AppendLine($"- Total  {Fmt.Exact(a.Billed.Total)}").AppendLine();
        }
        sb.AppendLine("## Timing").AppendLine();
        var t = a.Timing;
        sb.AppendLine($"- Waiting {Fmt.Duration(t.Waiting)}\n- Thinking {Fmt.Duration(t.Thinking)}\n- Answering {Fmt.Duration(t.Answering)}\n- Tool args {Fmt.Duration(t.ToolArgs)}\n- Tool runs {Fmt.Duration(t.ToolRuns)}\n- Other {Fmt.Duration(t.Other)}").AppendLine();
        if (a.Tools.Length > 0)
        {
            sb.AppendLine("## Tools").AppendLine().AppendLine("| Tool | Calls | Failed | Context tokens | Seconds |").AppendLine("| --- | ---: | ---: | ---: | ---: |");
            foreach (var tool in a.Tools) sb.AppendLine($"| {tool.Name} | {tool.Calls} | {tool.Failures} | {Fmt.Exact(tool.ResultTokens + tool.ArgTokens)} | {tool.Seconds.ToString("0.#", CultureInfo.InvariantCulture)} |");
            sb.AppendLine();
        }
        if (a.Events.Length > 0)
        {
            sb.AppendLine("## Events").AppendLine();
            foreach (var e in a.Events) sb.AppendLine($"- {e.Time.ToLocalTime():HH:mm:ss}  **{Tr.Name(e.Kind)}**  {e.Title}" + (e.TokenDelta is { } d ? $" ({Fmt.Signed(d, false)})" : string.Empty));
            sb.AppendLine();
        }
        if (s.Insights.Length > 0)
        {
            sb.AppendLine("## Insights").AppendLine();
            foreach (var i in s.Insights) sb.AppendLine($"- **{i.Title}** — {i.Detail}");
        }
        return sb.ToString();
    }

    internal static string Csv(SessionAnalysis a)
    {
        var sb = new StringBuilder("Step,Turn,StepInTurn,StartedAt,Model,EstimatedContext,Delta," + string.Join(',', Cats.All.Select(c => "Est" + c)) +
            ",ActualInput,ActualCached,ActualOutput,ActualReasoning,Seconds,GenerationSeconds,ToolCount,ToolSeconds,UsdCost,AttributedInput,AttributedDelta,Retries," +
            string.Join(',', Cats.All.Select(c => "Attributed" + c)) + "\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var s in a.Steps)
        {
            sb.Append(s.Index + 1).Append(',').Append(s.Turn + 1).Append(',').Append(s.IndexInTurn + 1).Append(',').Append(s.Started.ToString("O", inv)).Append(',')
                .Append(Cell(s.Actual?.Model)).Append(',').Append(s.Context.Total).Append(',').Append(s.Delta.Total);
            foreach (var c in Cats.All) sb.Append(',').Append(s.Context[c]);
            sb.Append(',').Append(s.Actual?.Input).Append(',').Append(s.Actual?.Cached).Append(',').Append(s.Actual?.Output).Append(',').Append(s.Actual?.Reasoning)
                .Append(',').Append(s.Seconds?.ToString("0.###", inv)).Append(',').Append(s.Actual?.GenerationSeconds?.ToString("0.###", inv))
                .Append(',').Append(s.ToolCount).Append(',').Append(s.ToolSeconds.ToString("0.###", inv)).Append(',').Append(s.UsdCost?.ToString("0.######", inv))
                .Append(',').Append(s.InputMix.Total).Append(',').Append(s.InputDelta.Total).Append(',').Append(s.Actual?.Retries);
            foreach (var c in Cats.All) sb.Append(',').Append(s.InputMix[c]);
            sb.Append('\n');
        }
        return sb.ToString();

        static string Cell(string? text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (text[0] is '=' or '+' or '-' or '@') text = "'" + text; // keep spreadsheets from evaluating it
            return text.IndexOfAny([',', '"', '\n', '\r']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }
}
