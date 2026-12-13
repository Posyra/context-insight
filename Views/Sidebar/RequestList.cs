using Avalonia.Controls;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>A content-free, paged explanation of the requests included in session totals.</summary>
internal sealed class RequestList
{
    private readonly SessionEngine _engine;
    private readonly Disclosure _fold;
    private readonly TextBlock _count = Text(null, 11.5, K.Muted);
    private SessionAnalysis? _analysis;
    private SessionHistory? _history;
    private Filter _filter;
    public Border Root { get; }

    private enum Filter { All, Steps, Related, Unlinked, Failed }

    public RequestList(SessionEngine engine)
    {
        _engine = engine;
        _fold = new Disclosure(Header(TablerIconKind.ListDetails, Tr.Of("逐次请求明细", "Request details"), _count, Palette.Blue), Build);
        _fold.Header.Named("RequestListToggle");
        Root = Card(_fold.Root, 8).Named("RequestList");
    }

    public void Update(SessionAnalysis analysis, SessionHistory? history)
    {
        Root.IsVisible = _engine.Settings.ShowRequestList && history is { Requests.Count: > 0 } && history.ChatId == analysis.ChatId;
        if (_analysis?.ChatId != analysis.ChatId || !Root.IsVisible)
        {
            _fold.Set(false, false);
            _filter = Filter.All;
        }
        if (Root.IsVisible && ReferenceEquals(_history, history) && _analysis?.Steps == analysis.Steps) return;
        _analysis = Root.IsVisible ? analysis : null;
        _history = Root.IsVisible ? history : null;
        _count.Text = _history?.Requests.Count.ToString("N0");
        _fold.Invalidate();
    }

    private Control Build()
    {
        if (_analysis is not { } branch || _history is not { } history) return new Border();
        var entries = RequestLedger.Read(branch, history);
        var chips = Wrap(4);
        var results = new Border();
        int linked = 0, related = 0, failed = 0;
        foreach (var e in entries)
        {
            if (e.Step.HasValue) linked++;
            if (e.Related) related++;
            if (e.Outcome is TimelineOutcome.Failed or TimelineOutcome.Canceled) failed++;
        }
        void Refresh()
        {
            chips.Children.Clear();
            void Add(Filter option, string title, int n, Color color) => chips.Children.Add(FilterChip($"{title} {n:N0}", color, option == _filter,
                () => { _filter = option; Refresh(); }).Named("Requests" + option));
            Add(Filter.All, Tr.Of("全部", "All"), entries.Length, Palette.Slate);
            Add(Filter.Steps, Tr.Of("已定位", "Linked"), linked, Palette.Blue);
            Add(Filter.Related, Tr.Of("辅助和子代理", "Other tasks"), related, Palette.Teal);
            Add(Filter.Unlinked, Tr.Of("未关联", "Unlinked"), entries.Length - linked - related, Palette.Amber);
            Add(Filter.Failed, Tr.Of("失败或取消", "Failed or canceled"), failed, Palette.Red);
            var selected = _filter switch
            {
                Filter.Steps => entries.Where(e => e.Step.HasValue).ToArray(),
                Filter.Related => entries.Where(e => e.Related).ToArray(),
                Filter.Unlinked => entries.Where(e => e.Unlinked).ToArray(),
                Filter.Failed => entries.Where(e => e.Outcome is TimelineOutcome.Failed or TimelineOutcome.Canceled).ToArray(),
                _ => entries
            };
            results.Child = PagedRows.Create(selected.Length, i => RowFor(branch, selected[i]), scope: "Ledger");
        }
        Refresh();
        var hint = _engine.CanNavigate("timeline") && linked > 0
            ? Tr.Of("按请求时间倒序排列。点击已定位的记录可查看步骤。其他记录保留在累计用量中。",
                "Newest first. Select a linked request to inspect its step. Other records still count toward usage.")
            : Tr.Of("按请求时间倒序排列。累计用量包含未关联到当前分支的请求。",
                "Newest first. Usage totals include requests outside the current branch.");
        return Col(8, Text(hint, 11, K.Muted, wrap: true), chips, results).Margin(4, 6);
    }

    private Control RowFor(SessionAnalysis branch, LedgerEntry entry)
    {
        var request = entry.Request;
        var tokens = request.Tokens;
        var settings = _engine.Settings;
        var reason = entry.Link switch
        {
            RequestLink.Step => Shared.StepName(branch, entry.Step!.Value),
            RequestLink.Agent => Tr.Of("子代理请求", "Subagent"),
            RequestLink.Auxiliary => GlobalStatisticsStore.PurposeLabel(GlobalStatisticsStore.Purpose(request.Purpose!.Value)),
            RequestLink.Attempt => Tr.Of("未产生保留回复的尝试", "Attempt without a retained reply"),
            RequestLink.Unfinished => Tr.Of("没有完成记录", "No completion recorded"),
            RequestLink.OutsideBranch => Tr.Of("当前分支未加载此回复", "Reply outside the loaded branch"),
            RequestLink.MissingNode => Tr.Of("缺少回复标识", "No reply ID"),
            _ => Tr.Of("没有匹配的回复片段", "No matching reply span")
        };
        var (status, color) = entry.Outcome switch
        {
            TimelineOutcome.Succeeded => (Tr.Of("成功", "Success"), Palette.Teal),
            TimelineOutcome.Failed => (Tr.Of("失败", "Failed"), Palette.Red),
            TimelineOutcome.Canceled => (Tr.Of("取消", "Canceled"), Palette.Amber),
            TimelineOutcome.Running => (Tr.Of("未完成", "Unfinished"), Palette.Amber),
            _ => (Tr.Of("已记录", "Recorded"), Palette.Slate)
        };
        var header = Cols("Auto,*", 6, Chip(status, color), Text(reason, 11.5, K.Ink, FontWeight.Medium, wrap: true));
        var stamp = request.Started.ToLocalTime().ToString("MM-dd HH:mm:ss");
        var model = Text(string.IsNullOrWhiteSpace(request.Model) ? Fmt.None : request.Model, 11, K.Muted).Tip(request.Model);
        var info = new MetricStrip(13);
        if (tokens.Input.HasValue) info.Add(string.Empty, Fmt.Tokens(tokens.Input), TablerIconKind.ArrowUp, Tr.Of("输入", "Input"));
        if (tokens.Output.HasValue) info.Add(string.Empty, Fmt.Tokens(tokens.Output), TablerIconKind.ArrowDown, Tr.Of("输出", "Output"));
        if (tokens.Total is null) info.Add(string.Empty, Tr.Of("未上报用量", "No usage reported"));
        else if (tokens.Total > tokens.Input.GetValueOrDefault() + tokens.Output.GetValueOrDefault())
            info.Add(Tr.Of("合计", "Total"), Fmt.Tokens(tokens.Total));
        if (settings.ShowCache && tokens.Cached is > 0) info.Add(Tr.Of("缓存", "Cache"), Fmt.Tokens(tokens.Cached));
        if (settings.ShowReasoning && tokens.Reasoning is > 0) info.Add(Tr.Of("推理", "Reasoning"), Fmt.Tokens(tokens.Reasoning));
        if (settings.ShowPerformance && entry.Seconds is { } seconds) info.Add(string.Empty, Fmt.Duration(seconds), TablerIconKind.Clock);
        var row = Col(4, header, Cols("*,Auto", 5, model, Text(stamp, 10.5, K.Muted)), info);
        var content = entry.Step is { } step && _engine.CanNavigate("timeline")
            ? (Control)Clickable(row, () => _engine.InspectStep(step), 6).Named("GoToLedgerStep") : row.Margin(6, 5);
        return Col(3, content, Rule());
    }
}
