using Avalonia;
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

/// <summary>Opens any request and lists what it carried, category by category, down to the text of each item.</summary>
internal sealed class BrowserPage : IPage
{
    private const int PageSize = 30;
    private readonly SessionEngine _engine;
    private readonly ComboBox _picker = new() { MinHeight = 28, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
    private readonly Segmented _baseline;
    private readonly MetricStrip _summary = new(13);
    private readonly Border _attribution = new();
    private readonly Button _previous, _next;
    private readonly Segmented _mode;
    private WindowReading _reading = WindowReading.Empty;
    private BrowserMode Mode => (BrowserMode)_mode.Selected;
    private int _limit = PageSize;
    private readonly StackBar _bar = new(10);
    private readonly StackPanel _list = Col(6);
    private readonly HashSet<string> _openItems = [];
    private readonly bool[] _openCats = new bool[Cats.Count];
    private readonly int[] _limits = Enumerable.Repeat(PageSize, Cats.Count).ToArray();
    private readonly string?[] _queries = new string?[Cats.Count];
    private readonly Dictionary<Cat, (Disclosure View, object Key)> _sections = [];
    private bool _showAdded = true, _showRemoved = true, _showAlignment;
    private SessionAnalysis _analysis = SessionAnalysis.Empty(Guid.Empty);
    private int _request = -1; // -1 follows the head
    private bool _syncing;
    private object? _key;
    public Control Root { get; }

    public BrowserPage(SessionEngine engine)
    {
        _engine = engine;
        _picker.Classes.Add("Compact");
        _picker.Named("BrowserRequest");
        _baseline = new Segmented([Tr.Of("比前步", "Step"), Tr.Of("比前轮", "Turn")], engine.Settings.BrowserCompareTurn ? 1 : 0,
            stretch: true, fontSize: 11) { Width = 106 };
        _baseline.Named("BrowserBaseline").Tip(Tr.Of("比较上一步或上一轮的最后一步。", "Compare with the previous step or the last step of the previous turn."));
        _mode = new Segmented([Tr.Of("分类", "Groups"), Tr.Of("顺序", "Order"), Tr.Of("变化", "Diff"), Tr.Of("大小", "Size")],
            (int)engine.Settings.DefaultBrowserMode, stretch: true, fontSize: 11.5);
        _mode.Named("BrowserMode");
        _previous = IconButton(TablerIconKind.ChevronLeft, Tr.Of("上一步", "Previous step")).Named("PreviousRequest");
        _next = IconButton(TablerIconKind.ChevronRight, Tr.Of("下一步", "Next step")).Named("NextRequest");
        _previous.Click += (_, _) => ShowRequest((_request < 0 ? _analysis.Head : _request) - 1);
        _next.Click += (_, _) => ShowRequest(_request + 1);
        _picker.SelectionChanged += (_, _) =>
        {
            if (!_syncing) ShowRequest(_picker.SelectedIndex <= 0 ? -1 : _analysis.Head - _picker.SelectedIndex);
        };
        _mode.Changed += _ => { _limit = PageSize; Render(); };
        _baseline.Changed += _ => { _limit = PageSize; Render(); };
        var head = Card(Col(9, Header(TablerIconKind.ListDetails, Tr.Of("上下文", "Items"), _baseline, Palette.Blue),
            Cols("Auto,*,Auto", 4, _previous, _picker, _next), _summary, _bar, _attribution, _mode), 11);
        Root = Col(10, head.Enter(0), _list.Enter(1));
    }

    public void ShowRequest(int index)
    {
        _request = index < 0 || index >= _analysis.Head ? -1 : index;
        _limit = PageSize;
        _syncing = true;
        _picker.SelectedIndex = _request < 0 ? 0 : _analysis.Head - _request;
        _syncing = false;
        _key = null;
        Render();
    }

    public void Update(SessionSnapshot snapshot)
    {
        var previous = _analysis;
        _analysis = snapshot.Analysis;
        _reading = snapshot.Reading;
        if (previous.Head != _analysis.Head || previous.ChatId != _analysis.ChatId)
        {
            if (previous.ChatId != _analysis.ChatId) { _request = -1; _openItems.Clear(); _sections.Clear(); _list.Children.Clear(); Array.Clear(_queries); Array.Fill(_limits, PageSize); }
            if (_request >= _analysis.Head) _request = -1;
            _syncing = true;
            var names = new List<string> { Shared.StepName(_analysis, _analysis.Head) };
            for (var i = _analysis.Head - 1; i >= 0; i--) names.Add(Shared.StepName(_analysis, i));
            _picker.ItemsSource = names;
            _picker.SelectedIndex = _request < 0 ? 0 : Math.Clamp(_analysis.Head - _request, 0, names.Count - 1);
            _syncing = false;
        }
        Render();
    }

    private void Render()
    {
        var a = _analysis;
        var request = _request < 0 ? a.Head : Math.Min(_request, a.Head);
        var settings = _engine.Settings;
        var key = (a.Items, a.Steps, request, _baseline.Selected, Mode, _limit, _reading, Palette.Accessible,
            settings.AllowContentPreview, settings.ShowEmptyCategories, settings.ShowReasoning);
        if (key.Equals(_key)) return;
        _key = key;
        var diff = RequestComparison.At(a, request, _baseline.Selected == 1);
        var mix = diff.Current;
        _previous.IsEnabled = request > 0;
        _next.IsEnabled = request < a.Head;
        _picker.Tip(request < a.Head ? Fmt.Stamp(a.Steps[request].Started) : null);
        _summary.Items.Clear();
        _summary.Add(Tr.Of("本地", "Local"), Fmt.Approx(mix.Total));
        if (request < a.Head && a.Steps[request].Actual?.Input is { } actual)
            _summary.Add(Tr.Of("上报", "Reported"), Fmt.Tokens(actual));
        if (request == a.Head && _reading.IsAnchored)
            _summary.Add(Tr.Of("校准", "Adjusted"), Fmt.Approx(_reading.NextEstimate));
        if (diff.Baseline >= 0) _summary.Add("Δ", Fmt.Signed(diff.Delta), tip: Shared.StepName(a, diff.Baseline));
        _bar.Set(Shared.Parts(mix));
        ShowAttribution(a, request);
        if (Mode != BrowserMode.Groups)
        {
            _sections.Clear();
            _list.Children.Clear();
            if (Mode == BrowserMode.Changes) Changes(diff);
            else _list.Children.Add(Ordered(diff.Present, Mode == BrowserMode.Size));
            return;
        }
        if (_sections.Count == 0) _list.Children.Clear();
        var groups = diff.Present.ToLookup(item => item.Cat);
        var added = diff.Added.ToLookup(item => item.Cat);
        var removed = diff.Removed.ToLookup(item => item.Cat);
        foreach (var cat in Cats.All)
        {
            if (cat is Cat.Auxiliary or Cat.Residual) continue;
            var items = groups[cat].ToArray();
            var entered = diff.Baseline >= 0 ? added[cat].Count() : 0;
            var left = removed[cat].Count();
            var delta = diff.Baseline < 0 ? 0 : mix[cat] - diff.Previous[cat];
            if (items.Length == 0 && left == 0 && !settings.ShowEmptyCategories)
            {
                if (_sections.Remove(cat, out var empty) && empty.View.Root.Parent is Control parent) _list.Children.Remove(parent);
                continue;
            }
            var sectionKey = (request, diff.Baseline, a.Items, settings.AllowContentPreview, Palette.Accessible);
            if (_sections.TryGetValue(cat, out var existing) && existing.Key.Equals(sectionKey)) continue;
            var view = Section(cat, items, mix, entered, left, delta);
            if (existing.View is not null) _list.Children[_list.Children.IndexOf(existing.View.Root.Parent as Control ?? existing.View.Root)] = Wrapped(view);
            else _list.Children.Insert(_sections.Keys.Count(key => key < cat), Wrapped(view));
            _sections[cat] = (view, sectionKey);
        }
        if (_sections.Count == 0) _list.Children.Add(Empty(TablerIconKind.ListDetails, Tr.Of("暂无已加载的内容", "No content loaded")));

        static Border Wrapped(Disclosure d) { var card = Card(d.Root, 4); card.CornerRadius = new CornerRadius(11); return card; }
    }

    private void ShowAttribution(SessionAnalysis a, int request)
    {
        _attribution.Child = null;
        if (request < a.Head && a.Steps[request] is { Actual.Input: > 0 } step)
        {
            var raw = step.Context;
            var adjusted = step.InputMix;
            var difference = adjusted.Total - raw.Total;
            var label = Tr.Of("输入对账", "Input alignment");
            var header = Cols("*,Auto", 6, Text(label, 11.5, K.Ink, FontWeight.Medium), Num(Fmt.Signed(difference), 11.5));
            var details = new Disclosure(header, () =>
            {
                var note = Tr.Of("下方条目按本地分词显示。这里按服务商上报的输入总量校准各类占比，无法直接归因的部分单独显示。",
                    "Items show local counts. These estimates reconcile to reported input, with any unassigned remainder shown separately.");
                var correction = step.ToolAdjustment > 0 ? Pair(Tr.Of("工具校准增量", "Tool adjustment"), Fmt.Approx(step.ToolAdjustment),
                    Tr.Of("同一回复内的连续读数，含工具格式和分词差异。", "Consecutive readings within one reply, including tool framing and tokenizer differences.")) : null;
                return Col(6, Shared.Legend(adjusted, raw), correction, Text(note, 11, K.Muted, wrap: true));
            }, _showAlignment);
            details.Toggled += open => _showAlignment = open;
            _attribution.Child = details.Root.Named("InputAlignment");
        }
        else if (a.Prefix.Source is PrefixSource.Configured or PrefixSource.Stored or PrefixSource.Unavailable)
            _attribution.Child = Text(Shared.Source(a.Prefix.Source), 11, K.Muted, wrap: true).Tip(a.Prefix.Note);
        _attribution.IsVisible = _attribution.Child is not null;
    }

    private Disclosure Section(Cat cat, ContextItem[] items, Mix mix, int added, int removed, long delta)
    {
        var name = Text(Tr.Name(cat), 12.5, K.Ink, FontWeight.SemiBold);
        var count = Text(Tr.Of($"{items.Length} 项", items.Length == 1 ? "1 item" : $"{items.Length} items"), 11, K.Muted);
        var left = Wrap(5, Dot(Palette.Of(cat), 9, 3), name, count);
        if (added > 0) left.Children.Add(Chip($"+{added}", Palette.Green));
        if (removed > 0) left.Children.Add(Chip($"−{removed}", Palette.Red));
        var right = Row(6);
        if (delta != 0) right.Children.Add(Chip(Fmt.Signed(delta), delta > 0 ? Palette.Green : Palette.Red));
        right.Children.Add(Num(Fmt.Approx(mix[cat]), 12, FontWeight.Medium));
        var share = Num(Fmt.Percent(mix.Share(cat), 0), 11.5, FontWeight.Normal, K.Muted);
        share.MinWidth = 34; share.TextAlignment = TextAlignment.Right;
        right.Children.Add(share);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        var header = new AdaptivePair(left, right, 273, 0.46, 4);
        header.Opacity = items.Length == 0 ? 0.55 : 1;
        var index = (int)cat;
        var view = new Disclosure(header, () =>
        {
            if (items.Length != 0 || removed == 0) return Body(cat, items);
            var changes = Action(Tr.Of("查看已移除条目", "Show removed items"), icon: TablerIconKind.ArrowRight);
            changes.Click += (_, _) => _mode.Select((int)BrowserMode.Changes);
            return changes;
        }, _openCats[index] && items.Length > 0, 6);
        view.Toggled += open => _openCats[index] = open;
        return view;
    }

    private Control Body(Cat cat, ContextItem[] all)
    {
        var index = (int)cat;
        var host = new Border();
        var body = Col(4);
        body.Margin = new Thickness(0, 2, 4, 6);
        if (_engine.Settings.AllowContentPreview && all.Length > 8)
        {
            var search = new TextBox { PlaceholderText = Tr.Of("按名称或摘要筛选…", "Filter by name or summary…"), Text = _queries[index], FontSize = 12, MinHeight = 28, Padding = new Thickness(8, 3) };
            search.TextChanged += (_, _) => { _queries[index] = search.Text; _limits[index] = PageSize; Fill(); };
            body.Children.Add(search);
        }
        if (cat == Cat.Tools && all.Length > 1)
        {
            var sort = new Segmented([Tr.Of("按大小", "By size"), Tr.Of("按名称", "By name")], _engine.Settings.ToolSortByName ? 1 : 0, null, false, 11) { HorizontalAlignment = HorizontalAlignment.Left };
            sort.Changed += i => { _engine.Settings.ToolSortByName = i == 1; Fill(); };
            body.Children.Add(sort);
        }
        body.Children.Add(host);
        Fill();
        return body;

        void Fill()
        {
            IEnumerable<ContextItem> items = all;
            if (_queries[index] is { Length: > 0 } q)
                items = items.Where(i => i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Detail?.Contains(q, StringComparison.OrdinalIgnoreCase) == true || i.Tag?.Contains(q, StringComparison.OrdinalIgnoreCase) == true);
            items = cat switch
            {
                Cat.Tools => _engine.Settings.ToolSortByName ? items.OrderBy(i => i.Title, StringComparer.Ordinal) : items.OrderByDescending(i => i.Tokens),
                Cat.System or Cat.Skills => items,
                _ => items.Reverse()
            };
            var filtered = items.ToArray();
            var rows = Col(1);
            foreach (var item in filtered.Take(_limits[index])) rows.Children.Add(ItemRow(item, true));
            if (filtered.Length > _limits[index])
            {
                var more = Action(Tr.Of($"显示更多（剩余 {filtered.Length - _limits[index]}）", $"Show more ({filtered.Length - _limits[index]} left)"));
                more.Click += (_, _) => { _limits[index] += PageSize * 2; Fill(); };
                rows.Children.Add(more);
            }
            if (filtered.Length == 0) rows.Children.Add(Text(Tr.Of("没有匹配的条目。", "Nothing matches."), 11.5, K.Muted).Margin(6, 6));
            host.Child = rows;
        }
    }

    private Control ItemRow(ContextItem item, bool showTime, int? position = null)
    {
        if (!_engine.Settings.AllowContentPreview)
            return Pair(Tr.Name(item.Cat), item.Measured || item.Tokens > 0 ? Fmt.Approx(item.Tokens) : Tr.Of("未计量", "Unmeasured")).Margin(8, 3, 8, 3);
        var left = Wrap(5);
        left.VerticalAlignment = VerticalAlignment.Center;
        if (position is { } p) left.Children.Add(Text($"#{p}", 10.5, K.Muted).Tip(Tr.Of("在提示词中的位置", "Position in the prompt")));
        if (position is not null) left.Children.Add(Dot(Palette.Of(item.Cat), 7, 2));
        if (item.Ok == false) left.Children.Add(Dot(Palette.Red, 7, 4).Tip(Tr.Of("调用失败", "Failed")));
        var named = item.Kind is ItemKind.ToolCall or ItemKind.ToolResult or ItemKind.SkillLoad or ItemKind.ToolSchema;
        if (named) left.Children.Add(Tag(item.Title));
        var caption = Text(named ? item.Detail : item.Detail is { Length: > 0 } d && item.Kind is not ItemKind.PromptSection ? d : item.Title, 11.5, K.Ink);
        var right = Row(6);
        if (item.Tag is { Length: > 0 } tag && item.Kind == ItemKind.ToolSchema) right.Children.Add(Chip(tag, tag == "builtin" ? Palette.Slate : tag == "mod" ? Palette.Indigo : Palette.Teal));
        if (showTime && item.Time is { } time) right.Children.Add(Text(Fmt.Clock(time), 10.5, K.Muted));
        right.Children.Add(Num(item.Measured || item.Tokens > 0 ? Fmt.Approx(item.Tokens) : Tr.Of("未测", "n/a"), 11.5, FontWeight.Medium, item.Measured ? K.Ink : K.Muted));
        caption.Tip(caption.Text);
        Control header;
        if (named)
        {
            header = Cols("*,Auto", 5, left, right);
            if (!string.IsNullOrWhiteSpace(caption.Text)) header = Col(3, header, caption);
        }
        else
        {
            header = left.Children.Count == 0
                ? Cols("*,Auto", 5, caption, right)
                : Cols("Auto,*,Auto", 5, left, caption, right);
        }
        if (item.Load is null) { header.Margin = new Thickness(25, 5, 6, 5); return header; }
        var view = new Disclosure(header, () => Content(item), _openItems.Contains(item.Key), 19);
        view.Toggled += open => { if (open) _openItems.Add(item.Key); else _openItems.Remove(item.Key); };
        return view.Root;
    }

    private Control Content(ContextItem item)
    {
        var previewChars = _engine.Settings.BrowserPreviewChars;
        if (!_engine.Settings.AllowContentPreview) return new Panel();
        ItemContent? content;
        try { content = item.Load?.Invoke(); } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { content = null; }
        if (content is null) return Text(Tr.Of("内容已不可用。", "The content is no longer available."), 11.5, K.Muted).Margin(0, 4);
        var panel = Col(6);
        if (content.Fields is { Count: > 0 } fields)
        {
            var table = new Grid { ColumnDefinitions = new ColumnDefinitions("0.33*,0.67*"), ColumnSpacing = 10, RowSpacing = 3 };
            for (var r = 0; r < Math.Min(fields.Count, 32); r++)
            {
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var value = fields[r].Value;
                var cell = new SelectableTextBlock { Text = value.Length > 600 ? TextPages.Slice(value, 0, 600) + "…" : value, FontSize = 11, FontFamily = MonoFont, TextWrapping = TextWrapping.Wrap };
                cell.Bind(TextBlock.ForegroundProperty, K.Ink);
                var name = Text(fields[r].Key, 11, K.Muted, FontWeight.Medium).Tip(fields[r].Key);
                name.VerticalAlignment = VerticalAlignment.Top;
                table.Children.Add(name.At(0, r)); table.Children.Add(cell.At(1, r));
            }
            panel.Children.Add(Inset(table, 8, 8));
        }
        if (content.Text.Length > 0) panel.Children.Add(TextPages.Preview(content.Text, previewChars, () => _engine.Settings.AllowContentPreview));
        if (content.Note is not null) panel.Children.Add(Text(content.Note, 10.5, K.Muted, wrap: true));
        panel.Margin = new Thickness(0, 2, 4, 8);
        return panel;
    }

    private void Changes(RequestComparison diff)
    {
        if (diff.Baseline < 0)
            _list.Children.Add(Text(Tr.Of("首个请求，以下为初始内容。", "Initial contents of the first request."), 11, K.Muted, wrap: true));
        if (diff.Added.Length == 0 && diff.Removed.Length == 0)
            _list.Children.Add(Empty(TablerIconKind.ListDetails, Tr.Of("内容没有变化", "No changes")));
        // Show removals first so compaction remains obvious even with a very large new input.
        if (diff.Removed.Length > 0) _list.Children.Add(ChangeList(diff.Removed, false));
        if (diff.Added.Length > 0) _list.Children.Add(ChangeList(diff.Added, true));
    }

    private Control ChangeList(ContextItem[] source, bool added)
    {
        var label = added ? Tr.Of("新增", "Added") : Tr.Of("移除", "Removed");
        var total = source.Sum(i => (long)i.Tokens);
        var heading = Header(added ? TablerIconKind.Plus : TablerIconKind.Minus, $"{label}  {source.Length}",
            Num(Fmt.Signed(added ? total : -total), 12), added ? Palette.Green : Palette.Red);
        var group = new Disclosure(heading, Build, added ? _showAdded : _showRemoved);
        group.Toggled += open => { if (added) _showAdded = open; else _showRemoved = open; };
        return Card(group.Root, 6).Named(added ? "AddedItems" : "RemovedItems");

        Control Build()
        {
            var rows = Col(4);
            var sorted = source.OrderByDescending(i => i.Tokens).ToArray();
            var shown = 0;
            var more = Action(Tr.Of("显示更多", "Show more"), "Secondary");
            more.Click += (_, _) => Append(PageSize);
            Append(4);
            return rows.Margin(6, 4, 6, 4);

            void Append(int page)
            {
                rows.Children.Remove(more);
                var end = Math.Min(shown + page, sorted.Length);
                for (; shown < end; shown++)
                {
                    var item = sorted[shown];
                    rows.Children.Add(Col(2, Row(6, Dot(Palette.Of(item.Cat), 7), Text(Tr.Name(item.Cat), 11, K.Muted)), ItemRow(item, true), Rule()));
                }
                if (shown < sorted.Length) rows.Children.Add(more);
            }
        }
    }

    private Control Ordered(ContextItem[] present, bool largest)
    {
        var rows = Col(3);
        var indexed = present.Select((item, index) => (item, index));
        foreach (var (item, index) in (largest ? indexed.OrderByDescending(x => x.item.Tokens) : indexed).Take(_limit))
            rows.Children.Add(ItemRow(item, false, index + 1));
        More(rows, present.Length);
        var strip = new SpanStrip(9);
        var spans = new List<SpanStrip.Span>(present.Length);
        double cursor = 0;
        foreach (var item in present) { spans.Add(new(cursor, cursor + item.Tokens, Palette.Of(item.Cat))); cursor += item.Tokens; }
        strip.Set(spans, cursor);
        var label = largest ? Tr.Of("按占用从大到小排列，序号为原请求位置。", "Largest first. Numbers indicate original positions.") :
            Tr.Of("按请求顺序排列，色带宽度表示估算占用。", "Prompt order. Band widths show estimated sizes.");
        return Card(Col(8, Text(label, 11, K.Muted, wrap: true), strip, rows), 10);
    }

    private void More(StackPanel rows, int count)
    {
        if (count <= _limit) return;
        var more = Action(Tr.Of($"显示更多（剩余 {count - _limit}）", $"Show more ({count - _limit} left)"), "Secondary");
        more.Click += (_, _) => { _limit += PageSize; Render(); };
        rows.Children.Add(more);
    }
}
