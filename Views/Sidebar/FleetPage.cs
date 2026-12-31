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
internal sealed class FleetPage(SessionEngine engine, bool bubble = false) : IPage
{
    private readonly Border _host = new();
    private bool _canOpen;
    private object? _key;
    public Control Root => _host;

    public void Update(SessionSnapshot s)
    {
        var a = s.Analysis;
        _canOpen = a.Agents.Any(x => x.BranchNodes is not null) && engine.CanOpenAgent(bubble);
        var key = (a.Agents, s.Reading, s.Busy, s.Title, s.Window.Model, a.Steps.Length, a.ToolCalls, s.History?.UsageCoverage, _canOpen);
        if (key.Equals(_key)) return;
        var first = _key is null;
        _key = key;
        var agents = LaunchOrder(a);
        var tiles = new FlowGrid { Gap = 6, MinColumnWidth = 80, MaxColumns = 4, BalanceRows = true };
        var used = agents.Sum(x => x.RecordedTokens ?? x.Input + x.Output);
        tiles.Children.Add(StatTile(Tr.Of("智能体", "Agents"), (agents.Length + 1).ToString()));
        tiles.Children.Add(StatTile(Tr.Of("运行中", "Running"), (agents.Count(x => x.Running) + (s.Busy ? 1 : 0)).ToString(), null, Palette.Green));
        tiles.Children.Add(StatTile(Tr.Of("子代理步数", "Agent steps"), agents.Sum(x => x.Steps).ToString(), null, Palette.Teal));
        tiles.Children.Add(StatTile(Tr.Of("子代理词元", "Agent tokens"), Fmt.Tokens(used > 0 || agents.Length == 0 ? used : null), null, Palette.Violet,
            Tr.Of("子代理请求的累计用量，可能已包含在会话累计值内。", "Cumulative agent usage. It can already be part of the session total.")));
        var list = Col(9, tiles, AgentCard(Tr.Of("主智能体", "Main agent"), s.Title, s.Busy, false, s.Reading.Parts,
            s.Reading.IsReported ? s.Reading.Used : null, s.Reading.Capacity, a.Head, a.ToolCalls, s.Window.Model, null));
        if (agents.Length == 0)
            list.Children.Add(Empty(TablerIconKind.Robot, Tr.Of("本会话没有子代理", "No subagents in this chat"),
                Tr.Of("助手调用子代理后，这里会显示各自的上下文、用量与回报。", "Each subagent's context, usage and report will appear here.")));
        else
        {
            var text = Tr.Of("子代理用量统计其自身请求。主会话只接收工具回报，两个数字不相加。",
                "Each agent uses its own context. Only its returned report enters the parent prompt. Do not add the two figures.");
            list.Children.Add(Text(text, 11, K.Muted, wrap: true).Margin(3, 0, 3));
        }
        var index = 0;
        foreach (var agent in agents)
        {
            var card = AgentCard(agent.Title, agent.Brief, agent.Running, agent.Failed, agent.Context, agent.LastWindow,
                agent.ContextLimit, agent.Steps, agent.Tools, agent.Model, agent);
            list.Children.Add(first ? card.Enter(Math.Min(7, ++index)) : card);
        }
        _host.Child = list;
    }

    private static AgentInfo[] LaunchOrder(SessionAnalysis analysis)
    {
        var children = analysis.Agents.OrderBy(agent => agent.Started).ToLookup(agent => agent.ParentChatId ?? analysis.ChatId);
        var order = new List<AgentInfo>(analysis.Agents.Length);
        var seen = new HashSet<Guid> { analysis.ChatId };
        Visit(analysis.ChatId);
        foreach (var agent in analysis.Agents)
            if (seen.Add(agent.ChatId)) order.Add(agent);
        return [.. order];

        void Visit(Guid parent)
        {
            foreach (var child in children[parent])
            {
                if (!seen.Add(child.ChatId)) continue;
                order.Add(child);
                Visit(child.ChatId);
            }
        }
    }

    private Border AgentCard(string title, string? brief, bool running, bool failed, Mix context, long? used, long? limit,
        int steps, int tools, string? model, AgentInfo? agent)
    {
        var settings = engine.Settings;
        var status = running ? Chip(Tr.Of("运行中", "Running"), Palette.Green, TablerIconKind.PlayerPlay)
            : agent?.Canceled == true ? Chip(Tr.Of("已停止", "Stopped"), Palette.Slate, TablerIconKind.PlayerStop)
            : failed ? Chip(Tr.Of("失败", "Failed"), Palette.Red, TablerIconKind.AlertTriangle)
            : agent?.Partial == true ? Chip(Tr.Of("部分加载", "Partial"), Palette.Orange, TablerIconKind.Clock)
            : Chip(Tr.Of("已完成", "Done"), Palette.Slate, TablerIconKind.Check);
        var avatar = agent is null ? (Control)Brand.Mark(27) : new Border
        {
            Width = 27, Height = 27, CornerRadius = new CornerRadius(9), Background = Palette.Solid(Palette.Fade(Palette.Teal, 0.14)),
            Child = new TablerIcon { Kind = TablerIconKind.Robot, Size = 16, Width = 16, Height = 16 }.Tint(TablerIconBase.ForegroundProperty, Palette.Teal)
        };
        var name = Text(title, 12.5, K.Ink, FontWeight.SemiBold).Tip(title);
        var body = Col(7, Cols("Auto,*,Auto", 8, avatar, Col(1, name, model is null ? null : Text(model, 10.5, K.Muted).Tip(model)), status));
        if (settings.AllowContentPreview && brief is { Length: > 0 })
        {
            var preview = Text(brief, 11.5, K.Muted, wrap: true);
            preview.MaxLines = 2;
            preview.TextTrimming = TextTrimming.CharacterEllipsis;
            body.Children.Add(preview);
        }
        var total = used ?? context.Total;
        var bar = new StackBar(8);
        var parts = UsageReconciliation.AlignInput(context, used, 0);
        bar.Set(Shared.Parts(parts), limit ?? 0);
        var size = (used is null ? "≈" : string.Empty) + Fmt.Tokens(total) +
            (limit is > 0 ? $" / {Fmt.Tokens(limit)}  ({Fmt.Percent((double)total / limit.Value)})" : string.Empty);
        var window = new Disclosure(Cols("*,Auto", 5, Text(used is null ? Tr.Of("预计输入", "Input estimate") : Tr.Of("最近窗口", "Last window"), 11.5, K.Muted),
            Num(size, 11.5)), () => Shared.Legend(parts));
        if (agent?.Partial == true)
            body.Children.Add(Text(Tr.Of("仅统计已加载的内容。打开子代理对话可查看当前分支。",
                "Only loaded content is counted. Open the agent chat to inspect this branch."), 11, K.Muted, wrap: true));
        if (agent?.Partial != true || used is not null) body.Children.Add(Col(1, bar, window.Root));
        var counts = new MetricStrip(13);
        if (agent is { BranchNodes: not null, Turns: > 0 }) counts.Add(Tr.Of("轮次", "Turns"), agent.Turns.ToString());
        if (agent?.Partial != true || steps > 0)
        {
            counts.Add(Tr.Of("步骤", "Steps"), steps.ToString());
            if (settings.ShowTools) counts.Add(Tr.Of("工具", "Tools"), tools.ToString());
            if (agent is not null && settings.ShowPerformance) counts.Add(Tr.Of("耗时", "Time"), Fmt.Duration(agent.Seconds));
        }
        if (counts.Items.Count > 0) body.Children.Add(counts);
        if (agent is not null)
        {
            var usage = new MetricStrip(13);
            if (agent.Input > 0) usage.Add(Tr.Of("输入", "In"), Fmt.Tokens(agent.Input));
            if (agent.Output > 0) usage.Add(Tr.Of("输出", "Out"), Fmt.Tokens(agent.Output));
            if (settings.ShowReasoning && agent.Reasoning > 0) usage.Add(Tr.Of("其中推理", "Reasoning"), Fmt.Tokens(agent.Reasoning));
            if (settings.ShowCache && agent.CacheRatio is { } cache) usage.Add(Tr.Of("缓存", "Cache"), Fmt.Percent(cache));
            if (settings.ShowCostEstimates && agent.UsdCost is { } cost)
                usage.Add(Tr.Of("估价", "Est."), Fmt.Usd(cost), tip: Tr.Of($"已计价 {agent.Priced} / {agent.Requests} 次请求", $"{agent.Priced} / {agent.Requests} priced"));
            if (usage.Items.Count > 0) body.Children.Add(usage);
            if (agent.ReportTokens > 0)
                body.Children.Add(Pair(Tr.Of("回传给上级", "To parent"), Fmt.Approx(agent.ReportTokens), Tr.Of("当前分支已回传的报告合计，含后台完成通知。", "Total estimated reports on this branch, including background completions.")));
            if (settings.AllowContentPreview && agent.Report.Length > 0)
                body.Children.Add(new Disclosure(Text(Tr.Of("回报摘要", "Report excerpt"), 11.5, K.Ink, FontWeight.Medium), () =>
                    TextPages.Preview(agent.Report, settings.BrowserPreviewChars, () => settings.AllowContentPreview)).Root);
            if (_canOpen && agent.BranchNodes is not null)
            {
                var open = Action(Tr.Of("打开子代理对话", "Open agent chat"), "Secondary", TablerIconKind.Messages).Named("OpenAgent");
                open.HorizontalAlignment = HorizontalAlignment.Left;
                var revision = engine.Snapshot.Analysis.Revision;
                open.Click += (_, _) => engine.OpenAgent(agent, revision, bubble);
                body.Children.Add(open);
            }
            if (agent.ParentStep >= 0 && engine.CanNavigate("timeline"))
            {
                var go = Action(Tr.Of($"定位到主会话第 {agent.ParentStep + 1} 步", $"Go to main step {agent.ParentStep + 1}"), "Ghost", TablerIconKind.Target);
                go.Click += (_, _) => engine.InspectStep(agent.ParentStep);
                go.HorizontalAlignment = HorizontalAlignment.Left;
                body.Children.Add(go);
            }
        }
        var card = Card(body, 12);
        card.Margin = new Thickness(Math.Min(agent?.Depth ?? 0, 3) * 9, 0, 0, 0);
        return card;
    }
}

/// <summary>Where the numbers come from, how complete they are, and the assistant's context policy.</summary>
internal sealed class DiagnosticsPage : IPage
{
    private readonly SessionEngine _engine;
    private readonly Border _measure = new(), _coverage = new(), _ledger = new();
    private readonly Disclosure _policy;
    private Guid? _policyAssistant;
    private readonly RequestList _requests;
    private object? _key;
    public Control Root { get; }

    public DiagnosticsPage(SessionEngine engine)
    {
        _engine = engine;
        _requests = new(engine);
        _policy = new Disclosure(Header(TablerIconKind.Adjustments, Tr.Of("当前助手的上下文策略", "Assistant context policy"), null, Palette.Violet), PolicyEditor);
        _policy.Header.Named("PolicyEditor");
        var policy = Card(_policy.Root, 8);
        policy.IsVisible = engine.Settings.ShowPolicyEditor;
        var privacy = Text(Tr.Of("本页所有估算都在本机完成。插件只读访问宿主的统计库与会话元数据，落盘的只有计数，不保存提示词、消息或工具输出。",
            "All estimates are computed locally. The mod reads the host statistics and chat metadata read-only and stores counts only — never prompts, messages or tool output."), 11, K.Muted, wrap: true);
        Root = Col(10, _measure.Enter(0), _coverage.Enter(1), _ledger.Enter(2), _requests.Root.Enter(3), policy.Enter(4), privacy.Enter(5));
    }

    public void Update(SessionSnapshot s)
    {
        var a = s.Analysis; var w = s.Window; var h = s.History;
        _requests.Update(a, h);
        var assistant = _engine.CurrentPolicy?.Id;
        if (_policyAssistant != assistant)
        {
            _policyAssistant = assistant;
            _policy.Invalidate();
        }
        var key = (w, s.Reading, a.Coverage, a.Prefix, h?.Calls, h?.Failures, h?.Cancellations, s.Cost, a.Steps, _engine.Settings.WarningPercent);
        if (key.Equals(_key)) return;
        _key = key;
        var source = Shared.ReadingSource(s.Reading);
        _measure.Child = Card(Col(6, Header(TablerIconKind.Ruler2, Tr.Of("窗口测量", "Window measurement"), null, Palette.Blue),
            Pair(Tr.Of("模型", "Model"), w.Model ?? Fmt.None), Pair(Tr.Of("数据来源", "Source"), source), Pair(Tr.Of("测量时间", "Measured at"), Fmt.Clock(s.Reading.MeasuredAt)),
            Pair(Tr.Of("已用 / 容量", "Used / limit"), $"{Fmt.Exact(s.Reading.Used)} / {Fmt.Exact(w.Capacity)}"),
            Pair(Tr.Of("输入（其中缓存）", "Input (cached)"), $"{Fmt.Exact(s.Reading.LastInput)} ({Fmt.Exact(s.Reading.LastCached)})"), Pair(Tr.Of("输出（其中推理）", "Output (reasoning)"), $"{Fmt.Exact(s.Reading.LastOutput)} ({Fmt.Exact(s.Reading.LastReasoning)})"),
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
            if (last.ToolAdjustment > 0) body.Children.Add(Pair(Tr.Of("工具校准增量", "Tool adjustment"), Fmt.Approx(last.ToolAdjustment),
                Tr.Of("依据同一模型连续两次请求的输入差与上次输出估算，可能含工具封装和分词差异。",
                    "Estimated from consecutive inputs and the preceding output of the same model. May include framing and tokenizer differences.")));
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
            _engine.Settings.AllowContentPreview ? Pair(Tr.Of("数据目录", "Data directory"), "…/" + Path.GetFileName(_engine.DataDirectory), _engine.DataDirectory) : null));
    }

    private Control PolicyEditor()
    {
        if (_engine.CurrentPolicy is not { } initial) return Text(Tr.Of("请先在输入区选择一个助手。", "Select an assistant in the composer first."), 11.5, K.Muted).Margin(6, 6);
        var threshold = new NumericUpDown { Minimum = 5, Maximum = 95, Increment = 1, FormatString = "0", Value = initial.Threshold, MinHeight = 30 }.Named("PolicyThreshold");
        var values = Enum.GetValues<VisualContextLengthLimit>();
        var modes = new ComboBox { ItemsSource = values.Select(v => v.ToString()).ToArray(), SelectedIndex = Array.IndexOf(values, initial.VisualBudget), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 30 };
        var note = Text(Tr.Of($"影响使用「{initial.Name}」的所有会话，从下一次请求生效。", $"Affects every chat that uses “{initial.Name}”, from the next request."), 11, K.Muted, wrap: true);
        var apply = Action(Tr.Of("应用到此助手", "Apply to this assistant"), "Secondary").Named("ApplyPolicy");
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
