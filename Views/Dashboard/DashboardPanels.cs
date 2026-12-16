using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

internal sealed partial class DashboardPage
{
    private enum Group { Model, Purpose, Tool, Skill, Program, Category, Hour }
    private sealed record BucketFilter(Group Group, string Key, string Label);

    private void RenderMetrics()
    {
        var s = _stats;
        var list = new FlowGrid { MinColumnWidth = 148, MaxColumns = 6, BalanceRows = true, Gap = 11 };
        void Add(TablerIconKind icon, string label, Color accent, string value, string detail, string? tip = null)
        {
            var tile = Col(5, Header(icon, label, tint: accent), FitNumber(Num(value, 23)), Text(detail, 11, K.Muted, wrap: true));
            list.Children.Add(Card(tile, 13).Describe(tip));
        }
        Add(TablerIconKind.MessageCircle, Tr.Of("活跃会话", "Active chats"), Palette.Indigo, Fmt.Exact(s.Chats.Length),
            Tr.Of($"共 {Fmt.Tokens(s.Turns)} 个轮次", $"{Fmt.Tokens(s.Turns)} turns"),
            Tr.Of("统计所选日期内有活动且仍保留在本机的会话，包含已归档项。", "Retained chats with activity in the period, including archived chats."));
        Add(TablerIconKind.Cpu, Tr.Of("模型请求", "Requests"), Palette.Blue, Fmt.Exact(s.Calls),
            Tr.Of($"使用 {s.Models.Length} 个模型", $"Across {s.Models.Length} models"),
            Tr.Of("所有用途的请求，包含标题、压缩、子代理和工具审批。", "Includes titles, compaction, subagents and tool approvals."));
        if (_settings.ShowCache)
            Add(TablerIconKind.Database, Tr.Of("缓存命中", "Cache hit"), Palette.Teal, Fmt.Percent(s.CacheHit),
                s.CacheHit.HasValue ? Tr.Of($"复用 {Fmt.Tokens(s.Cached)} 词元", $"{Fmt.Tokens(s.Cached)} reused") : Tr.Of("未记录缓存量", "No cache counts"),
                Shared.CacheCoverage(s.Usage));
        if (_settings.ShowTools)
            Add(TablerIconKind.Tool, Tr.Of("工具调用", "Tool calls"), Palette.Amber, Fmt.Exact(s.ToolCalls),
                Tr.Of($"{s.Tools.Length} 种工具，{s.ToolFailures} 次失败", $"{s.Tools.Length} tools, {s.ToolFailures} failed"));
        if (_settings.ShowPerformance)
            Add(TablerIconKind.Clock, Tr.Of("活跃时长", "Active time"), Palette.Violet, Fmt.Duration(s.Quality.ActiveSeconds),
                Tr.Of("已合并重叠时段", "Overlaps merged"), Tr.Of("合并已完成的模型请求与工具执行区间，排除间隔。", "Union of finished model and tool intervals, excluding idle gaps."));
        if (_settings.ShowCostEstimates)
            Add(TablerIconKind.Coins, Tr.Of("预估费用", "Est. cost"), Palette.Green, Fmt.Usd(s.Priced > 0 ? s.Usd : null),
                Tr.Of($"已计价 {s.Priced:N0} / {s.Calls:N0}", $"{s.Priced:N0} / {s.Calls:N0} priced"),
                Tr.Of("仅累计本地价目表能计价的请求。实际扣费以服务商账单为准。", "Only requests covered by the local catalog. Check your provider's bill for actual charges."));
        _kpis.Child = list;
    }

    private void RenderBreakdowns()
    {
        var s = _stats;
        var quality = s.Quality;
        var list = new FlowGrid { MinColumnWidth = 347, MaxColumns = 3, BalanceRows = true, Gap = 13 };
        if (_settings.ShowBreakdowns)
        {
            var tokens = Shared.TokenSlices(s.Usage, _settings);
            var tail = Text(Shared.UsageCoverage(s.Usage), 11, K.Muted, wrap: true);
            list.Children.Add(RingCard(TablerIconKind.ChartDonut, Tr.Of("词元构成", "Token mix"), Palette.Blue, tokens,
                Fmt.Tokens(s.Tokens, true), Tr.Of("总用量", "tokens"), value => Fmt.Tokens((long)value), tail));
            if (_settings.ShowPerformance)
            {
                DonutChart.Slice[] times = [new(Tr.Of("请求等待", "Waiting"), s.WaitSeconds, Palette.Blue),
                    new(Tr.Of("模型生成", "Generating"), s.GenerationSeconds, Palette.Violet),
                    new(Tr.Of("工具执行", "Tools"), s.ToolSeconds, Palette.Teal)];
                var latency = Text(Tr.Of($"等待 P50 {Fmt.Duration(quality.WaitMedian)}    P95 {Fmt.Duration(quality.WaitP95)}    {Fmt.Rate(s.Throughput)}",
                    $"Wait P50 {Fmt.Duration(quality.WaitMedian)}    P95 {Fmt.Duration(quality.WaitP95)}    {Fmt.Rate(s.Throughput)}"), 11, K.Muted, wrap: true)
                    .Describe(Tr.Of($"{quality.WaitSamples:N0} 次有效请求。等待按请求总时长减生成时长估计。", $"{quality.WaitSamples:N0} measured requests. Wait is elapsed time less generation time."));
                list.Children.Add(RingCard(TablerIconKind.Clock, Tr.Of("累计耗时", "Cumulative time"), Palette.Violet, times,
                    Fmt.Duration(times.Sum(t => t.Value)), Tr.Of("含并行", "summed"), v => Fmt.Duration(v), latency));
            }
        }
        if (_settings.ShowReliability)
        {
            var bar = new StackBar(8) { InspectOnPause = true };
            bar.Set([new(Tr.Of("成功", "Succeeded"), quality.Succeeded, Palette.Teal), new(Tr.Of("失败", "Failed"), s.Failures, Palette.Red),
                new(Tr.Of("取消", "Canceled"), quality.Canceled, Palette.Amber), new(Tr.Of("未完成", "Unfinished"), quality.Unfinished, Palette.Slate)]);
            var coverage = Text(Tr.Of($"视觉采集 {quality.VisualCaptures:N0} 次，{quality.Screenshots:N0} 张截图，{quality.Images:N0} 张图像",
                $"{quality.VisualCaptures:N0} captures, {quality.Screenshots:N0} screenshots, {quality.Images:N0} images"), 11, K.Muted, wrap: true);
            coverage.Describe(Tr.Of($"识别 {quality.Elements:N0} 个界面元素。{quality.UnlinkedRequests:N0} 次请求无可打开的本机会话。",
                $"{quality.Elements:N0} interface elements. {quality.UnlinkedRequests:N0} requests have no local chat to open."));
            var status = Col(8, Header(TablerIconKind.Checklist, Tr.Of("请求状态", "Request health"), tint: Palette.Teal),
                Cols("*,Auto", 8, FitNumber(Num(Fmt.Percent(quality.SuccessRate(s.Failures)), 24)), Text(Tr.Of("成功率", "Success rate"), 11.5, K.Muted)),
                bar, Pair(Tr.Of("成功 / 失败", "Succeeded / failed"), $"{quality.Succeeded:N0} / {s.Failures:N0}"),
                Pair(Tr.Of("取消 / 未完成", "Canceled / unfinished"), $"{quality.Canceled:N0} / {quality.Unfinished:N0}")
                    .Describe(Tr.Of("取消和未完成的请求不参与成功率。", "Canceled and unfinished requests are excluded from the success rate.")), coverage);
            list.Children.Add(Card(status, 16));
        }
        _breakdowns.Child = list;
    }

    private static Border RingCard(TablerIconKind icon, string heading, Color accent, DonutChart.Slice[] slices,
        string center, string caption, Func<double, string> format, Control tail)
    {
        var ring = new DonutChart(107) { InspectOnPause = true, Thickness = 0.145, HorizontalAlignment = HorizontalAlignment.Center };
        ring.Set(slices, center, caption);
        var total = slices.Sum(t => t.Value);
        var legend = Col(2);
        legend.VerticalAlignment = VerticalAlignment.Center;
        foreach (var part in slices)
            legend.Children.Add(Legend(part.Color, part.Label, format(part.Value), Fmt.Percent(total > 0 ? part.Value / total : null)).Describe(part.Tip));
        return Card(Col(12, Header(icon, heading, tint: accent), new AdaptivePair(ring, legend, 294, 0.35, 10), tail), 16);
    }

    private void RenderRanks()
    {
        var grid = new FlowGrid { MinColumnWidth = 294, MaxColumns = 3, BalanceRows = true, Gap = 13 };
        grid.Children.Add(Ranking(Group.Model, TablerIconKind.Cpu, Tr.Of("模型用量", "Models"), Palette.Blue, _stats.Models));
        grid.Children.Add(Ranking(Group.Purpose, TablerIconKind.Category, Tr.Of("请求用途", "By purpose"), Palette.Indigo, _stats.Purposes));
        if (_settings.ShowTools) grid.Children.Add(Ranking(Group.Tool, TablerIconKind.Tool, Tr.Of("工具调用", "Tool calls"), Palette.Amber, _stats.Tools));
        _rankings.Child = grid;
    }

    private void RenderObserved()
    {
        var observed = _stats.Observed;
        var skills = _activityScope.Skills && !observed.Skills.IsEmpty;
        var programs = _activityScope.Programs && !observed.Programs.IsEmpty;
        _observed.IsVisible = skills || programs;
        if (!_observed.IsVisible) { _observed.Child = null; return; }
        var grid = new FlowGrid { MinColumnWidth = 298, MaxColumns = 2, Gap = 13 };
        if (skills) grid.Children.Add(Ranking(Group.Skill, TablerIconKind.Book2, Tr.Of("技能加载", "Skills loaded"), Palette.Violet, observed.Skills));
        if (programs) grid.Children.Add(Ranking(Group.Program, TablerIconKind.Terminal2, Tr.Of("程序调用", "Programs dispatched"), Palette.Teal, observed.Programs));
        var note = Text(Tr.Of($"本次启用后已查看 {observed.Chats} / {_stats.Chats.Length} 个会话，仅统计已加载的分支。",
            $"Viewed {observed.Chats} of {_stats.Chats.Length} chats since enablement. Only loaded branches are included."), 11.5, K.Muted, wrap: true);
        note.Describe(Tr.Of($"其中 {observed.Partial} 个会话只覆盖部分内容。按读取 SKILL.md 和派发程序的次数统计，无法解析的动态命令会跳过。名称仅保存在内存中。",
            $"{observed.Partial} partially loaded chats. Counts SKILL.md reads and program dispatches. Dynamic names are skipped. Names stay in memory."));
        _observed.Child = Col(8, grid, note);
    }

    private Control Ranking(Group group, TablerIconKind icon, string name, Color color, IReadOnlyList<GlobalBucket> all)
    {
        var body = Col(1);
        var title = Header(icon, name, Tag(all.Count.ToString()), color);
        var limit = _settings.RankingLimit;
        var byCalls = group is Group.Tool or Group.Skill or Group.Program || all.All(b => b.Tokens == 0);
        var total = all.Sum(b => byCalls ? b.Calls : b.Tokens);
        var ranked = byCalls ? all.OrderByDescending(b => b.Calls) : all.AsEnumerable();
        foreach (var bucket in ranked.Take(limit))
        {
            var label = group == Group.Purpose ? GlobalStatisticsStore.PurposeLabel(bucket.Name) : bucket.Name;
            var amount = byCalls ? bucket.Calls : bucket.Tokens;
            var share = total == 0 ? 0d : (double)amount / total;
            var observed = group is Group.Skill or Group.Program;
            var details = observed ? Tr.Of($"{bucket.Calls:N0} 次", $"{bucket.Calls:N0} times")
                : Tr.Of($"{bucket.Calls:N0} 次调用，失败 {bucket.Failures:N0} 次", $"{bucket.Calls:N0} calls, {bucket.Failures:N0} failed");
            if (!observed && _settings.ShowPerformance) details += $"  ({Fmt.Duration(bucket.Seconds)})";
            if (bucket.LastAt > 0) details += "\n" + Tr.Of("最近一次  ", "Last recorded  ") + new DateTimeOffset(bucket.LastAt, TimeSpan.Zero).LocalDateTime.ToString("g");
            if (group is Group.Model or Group.Purpose && _settings.ShowCostEstimates) details += $"\n{Fmt.Usd(bucket.Priced > 0 ? bucket.Usd : null)}  ({PriceCoverage(bucket.Priced, bucket.Calls)})";
            var item = Text(label, 12.5, K.Ink, FontWeight.Medium);
            var measure = Num(byCalls ? $"×{Fmt.Tokens(amount)}" : Fmt.Tokens(amount), 12.5);
            var fraction = Num(Fmt.Percent(share), 11, FontWeight.Normal, K.Muted);
            fraction.MinWidth = 43;
            fraction.TextAlignment = TextAlignment.Right;
            var track = new Grid
            {
                Height = 4,
                ColumnDefinitions = [new ColumnDefinition(share, GridUnitType.Star), new ColumnDefinition(1 - share, GridUnitType.Star)]
            };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Palette.Solid(Palette.Fade(color, 0.1)) }.At(0, 0, 2));
            if (share > 0) track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Palette.Solid(Palette.Fade(color, 0.83)) });
            var line = observed && bucket.LastAt > 0
                ? Cols("*,Auto,Auto,Auto", 9, item, Text(Fmt.Ago(new DateTimeOffset(bucket.LastAt, TimeSpan.Zero)), 11, K.Muted), measure, fraction)
                : Cols("*,Auto,Auto", 6, item, measure, fraction);
            var row = Col(5, line, track);
            var tip = $"{label}\n{details}";
            if (_settings.ShowSessions)
            {
                var filter = new BucketFilter(group, bucket.Name, label);
                tip += "\n" + Tr.Of("查看关联会话", "View related chats");
                var link = Clickable(row, () => FilterBy(filter), 6, animateHover: false).Describe(tip).Named($"Rank.{group}.{body.Children.Count}");
                AutomationProperties.SetName(link, Tr.Of($"筛选与 {label} 相关的会话", $"Filter chats by {label}"));
                body.Children.Add(link);
            }
            else body.Children.Add(row.Margin(6, 5, 6, 5).Describe(tip));
        }
        if (all.Count == 0) body.Children.Add(Empty(icon, Tr.Of("此时段暂无记录", "No activity in this period")));
        if (all.Count > limit)
        {
            var more = new Disclosure(Text(Tr.Of($"还有 {all.Count - limit} 项", $"{all.Count - limit} more"), 11, K.Muted), () =>
            {
                var items = Col(6);
                foreach (var b in ranked.Skip(limit))
                {
                    var label = group == Group.Purpose ? GlobalStatisticsStore.PurposeLabel(b.Name) : b.Name;
                    var pair = Pair(label, byCalls ? $"×{Fmt.Tokens(b.Calls)}" : Fmt.Tokens(b.Tokens));
                    items.Children.Add(_settings.ShowSessions ? Clickable(pair, () => FilterBy(new(group, b.Name, label)), 5, animateHover: false) : pair);
                }
                return items;
            });
            body.Children.Add(more.Root);
        }
        return Card(Col(9, title, body), 14);
    }
}
