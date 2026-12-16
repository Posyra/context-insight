using Avalonia.Controls;
using Avalonia.Layout;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

internal sealed partial class DashboardPage
{
    private readonly Border _profiles = new();
    private int _hourMetric;

    private void RenderProfiles()
    {
        var showHours = _settings.ShowActiveHours && _stats.Query.Length != 1 && _stats.Calls > 0;
        var showComposition = _settings.ShowContextComposition && _stats.MatchedCalls > 0;
        _profiles.IsVisible = showHours || showComposition;
        if (!_profiles.IsVisible) { _profiles.Child = null; return; }
        var grid = new FlowGrid { MinColumnWidth = 392, MaxColumns = 2, Gap = 13, BalanceRows = true };
        if (showHours) grid.Children.Add(HourCard());
        if (showComposition) grid.Children.Add(CompositionCard());
        _profiles.Child = grid;
    }

    private Border HourCard()
    {
        var chart = new WeekProfile { InspectOnPause = true }.Named("WeekProfile");
        var note = Text(null, 11.5, K.Muted, wrap: true);
        var selector = new Segmented([Tr.Of("词元", "Tokens"), Tr.Of("请求", "Calls")], _hourMetric, stretch: true)
            { Width = 120, HorizontalAlignment = HorizontalAlignment.Right };
        selector.Changed += i => { _hourMetric = i; Paint(); };
        if (_settings.ShowSessions) chart.Picked += index => FilterBy(new(Group.Hour, index.ToString(), WeekProfile.SlotName(index)));
        Paint();
        var head = Header(TablerIconKind.Clock, Tr.Of("活跃时段", "Active hours"), selector, Palette.Indigo);
        return Card(Col(10, head, chart, note), 16);

        void Paint()
        {
            var peak = chart.Set(_stats.WeekdayHours, _hourMetric == 1);
            if (peak < 0) { note.Text = Tr.Of("暂无上报用量。", "No reported usage."); return; }
            var cell = _stats.WeekdayHours[peak];
            note.Text = Tr.Of($"高峰在{WeekProfile.SlotName(peak)}，{cell.Calls:N0} 次请求使用 {Fmt.Tokens(cell.Tokens)} 词元。",
                $"Peak at {WeekProfile.SlotName(peak)} with {cell.Calls:N0} requests and {Fmt.Tokens(cell.Tokens)} tokens.");
            note.Describe(Tr.Of("按本机时区的请求开始时刻统计。选择方格可查看相应会话。",
                "Based on the local start time of each request. Select a cell to see related chats."));
        }
    }

    private Border CompositionCard()
    {
        var mix = _stats.Attributed;
        var share = _stats.Tokens > 0 ? (double)mix.Total / _stats.Tokens : 0;
        var header = Header(TablerIconKind.Stack2, Tr.Of("跨会话组成", "Context across chats"),
            Chip(Tr.Of($"覆盖 {Fmt.Percent(share)}", $"{Fmt.Percent(share)} covered"), Palette.Teal), Palette.Teal);
        var bar = new StackBar(10) { InspectOnPause = true };
        bar.Set(Shared.Parts(mix));
        var parts = Cats.All.Where(c => mix[c] > 0).OrderByDescending(c => mix[c]).ToArray();
        var legend = Col(0);
        foreach (var cat in parts.Take(5)) legend.Children.Add(Item(cat));
        if (parts.Length > 5)
            legend.Children.Add(new Disclosure(Text(Tr.Of($"其余 {parts.Length - 5} 类", $"{parts.Length - 5} more categories"), 11, K.Muted),
                () => Col(0, [.. parts.Skip(5).Select(Item)])).Root);
        var note = Text(Tr.Of($"本次启用后已核对 {_stats.MatchedCalls:N0} / {_stats.Calls:N0} 次请求，共 {Fmt.Tokens(mix.Total)} 词元。",
            $"Matched {_stats.MatchedCalls:N0} of {_stats.Calls:N0} requests since enabling, totaling {Fmt.Tokens(mix.Total)} tokens."), 11.5, K.Muted, wrap: true);
        note.Describe(Tr.Of("仅汇总已查看分支中同时有输入和输出读数的请求。占比按这些请求的用量计算。",
            "Includes only viewed requests with both input and output. Shares use the matched total."));
        return Card(Col(9, header, bar, legend, note), 16).Named("ContextComposition");

        Control Item(Cat cat)
        {
            var name = Tr.Name(cat);
            var line = Legend(Palette.Of(cat), name, Fmt.Approx(mix[cat]), Fmt.Percent(mix.Share(cat)));
            return _settings.ShowSessions ? Clickable(line, () => FilterBy(new(Group.Category, cat.ToString(), name)), 3, animateHover: false)
                .Describe(Tr.Of($"查看含{name}的会话", $"View chats with {name}")).Named($"Category.{cat}") : line;
        }
    }
}
