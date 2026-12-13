using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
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
    private readonly TextBlock _summary = Text(null, 11.5, K.Muted, wrap: true);
    private readonly StackBar _bar = new(10);
    private readonly StackPanel _list = Col(6);
    private readonly Button _dna;
    private readonly HashSet<string> _openItems = [];
    private readonly bool[] _openCats = new bool[Cats.Count];
    private readonly int[] _limits = Enumerable.Repeat(PageSize, Cats.Count).ToArray();
    private readonly string?[] _queries = new string?[Cats.Count];
    private readonly Dictionary<Cat, (Disclosure View, object Key)> _sections = [];
    private SessionAnalysis _analysis = SessionAnalysis.Empty(Guid.Empty);
    private int _request = -1; // -1 follows the head
    private bool _flat, _syncing;
    private object? _key;
    public Control Root { get; }

    public BrowserPage(SessionEngine engine)
    {
        _engine = engine;
        _picker.Classes.Add("Compact");
        _baseline = new Segmented([Tr.Of("比前步", "vs step"), Tr.Of("比前轮", "vs turn")], engine.Settings.BrowserCompareTurn ? 1 : 0);
        _dna = Action("DNA", "Ghost", TablerIconKind.Dna2).Tip(Tr.Of("DNA 模式：按模型读取顺序平铺全部条目，最新在上。", "DNA mode: every item in prompt order, newest first."));
        _dna.Click += (_, _) => { _flat = !_flat; _dna.Classes.Set("Secondary", _flat); _dna.Classes.Set("Ghost", !_flat); _key = null; Render(); };
        _picker.SelectionChanged += (_, _) => { if (_syncing) return; _request = _picker.SelectedIndex <= 0 ? -1 : _analysis.Head - _picker.SelectedIndex; _key = null; Render(); };
        _baseline.Changed += _ => { _key = null; Render(); };
        var head = Card(Col(9, Header(TablerIconKind.ListDetails, Tr.Of("上下文浏览器", "Context browser"), _dna, Palette.Blue),
            Cols("*,Auto", 8, _picker, _baseline), _summary, _bar));
        Root = Col(10, head.Enter(0), _list.Enter(1));
    }

    public void ShowRequest(int index)
    {
        _request = index < 0 || index >= _analysis.Head ? -1 : index;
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
        if (previous.Head != _analysis.Head || previous.ChatId != _analysis.ChatId)
        {
            if (previous.ChatId != _analysis.ChatId) { _request = -1; _openItems.Clear(); _sections.Clear(); _list.Children.Clear(); Array.Clear(_queries); Array.Fill(_limits, PageSize); }
            _syncing = true;
            var names = new List<string> { Shared.StepName(_analysis, _analysis.Head) };
            for (var i = _analysis.Head - 1; i >= 0; i--) names.Add($"{Shared.StepName(_analysis, i)} · {Fmt.Clock(_analysis.Steps[i].Started)}");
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
        var mix = a.MixAt(request);
        var compare = Baseline(a, request);
        var key = (a.Items, a.Steps, request, compare, _flat, Palette.Accessible, _engine.Settings.AllowContentPreview, _engine.Settings.ShowEmptyCategories);
        if (key.Equals(_key)) return;
        _key = key;
        var actual = request < a.Head ? a.Steps[request].Actual?.Input : null;
        _summary.Text = Tr.Of($"估算合计 ≈{Fmt.Tokens(mix.Total)}", $"Estimated ≈{Fmt.Tokens(mix.Total)}") + (actual is { } n ? Tr.Of($" · 实际 {Fmt.Tokens(n)}", $" · actual {Fmt.Tokens(n)}") : string.Empty) +
            (a.Prefix.Source is PrefixSource.Configured or PrefixSource.Stored or PrefixSource.Unavailable ? " · " + Shared.Source(a.Prefix.Source) : string.Empty);
        _summary.Tip(a.Prefix.Note);
        _bar.Set(Shared.Parts(mix));
        var present = a.Items.Where(i => i.PresentAt(request)).ToArray();
        if (_flat) { _sections.Clear(); _list.Children.Clear(); _list.Children.Add(Flat(present)); return; }
        if (_list.Children.Count > 0 && _sections.Count == 0) _list.Children.Clear();

        var baseMix = compare >= 0 ? a.MixAt(compare) : (Mix?)null;
        foreach (var cat in Cats.All)
        {
            if (cat is Cat.Auxiliary or Cat.Residual) continue;
            var items = present.Where(i => i.Cat == cat).ToArray();
            var added = compare >= 0 ? a.Items.Count(i => i.Cat == cat && i.From > compare && i.From <= request && i.PresentAt(request)) : 0;
            var removed = compare >= 0 ? a.Items.Count(i => i.Cat == cat && i.PresentAt(compare) && !i.PresentAt(request)) : 0;
            var delta = baseMix is { } b ? mix[cat] - b[cat] : 0;
            if (items.Length == 0 && removed == 0 && !_engine.Settings.ShowEmptyCategories)
            {
                if (_sections.Remove(cat, out var empty) && empty.View.Root.Parent is Control parent) _list.Children.Remove(parent);
                continue;
            }
            var sectionKey = (items.Length, mix[cat], added, removed, delta, request, mix.Total, a.Revision, a.Items);
            if (_sections.TryGetValue(cat, out var existing) && existing.Key.Equals(sectionKey)) continue;
            var view = Section(cat, items, mix, added, removed, delta);
            if (existing.View is not null) _list.Children[_list.Children.IndexOf(existing.View.Root.Parent as Control ?? existing.View.Root)] = Wrapped(view);
            else _list.Children.Insert(_sections.Keys.Count(key => key < cat), Wrapped(view));
            _sections[cat] = (view, sectionKey);
        }

        static Border Wrapped(Disclosure d) { var card = Card(d.Root, 4); card.CornerRadius = new CornerRadius(11); return card; }
    }

    private int Baseline(SessionAnalysis a, int request)
    {
        if (request <= 0) return -1;
        if (_baseline.Selected == 0) return request - 1;
        var turn = request >= a.Head ? a.Steps.Length > 0 ? a.Steps[^1].Turn : 0 : a.Steps[request].Turn;
        var first = a.Turns.Length > turn ? a.Turns[turn].FirstStep : 0;
        return first - 1;
    }

    private Disclosure Section(Cat cat, ContextItem[] items, Mix mix, int added, int removed, long delta)
    {
        var name = Text(Tr.Name(cat), 12.5, K.Ink, FontWeight.SemiBold);
        var count = Text(Tr.Of($"{items.Length} 项", $"{items.Length} items"), 11, K.Muted);
        var left = Wrap(5, Dot(Palette.Of(cat), 9, 3), name, count);
        if (added > 0) left.Children.Add(Chip($"+{added}", Palette.Green));
        if (removed > 0) left.Children.Add(Chip($"−{removed}", Palette.Red));
        var right = Row(6);
        if (delta != 0) right.Children.Add(Chip(Fmt.Signed(delta), delta > 0 ? Palette.Green : Palette.Red));
        right.Children.Add(Num(Fmt.Approx(mix[cat]), 12, FontWeight.Medium));
        var share = Num(Fmt.Percent(mix.Share(cat), 0), 11.5, FontWeight.Normal, K.Muted);
        share.MinWidth = 34; share.TextAlignment = TextAlignment.Right;
        right.Children.Add(share);
        var header = new FlowGrid { MinColumnWidth = 122, MaxColumns = 2, Gap = 4, BalanceRows = true };
        right.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.AddRange([left, right]);
        header.Opacity = items.Length == 0 ? 0.55 : 1;
        var index = (int)cat;
        var view = new Disclosure(header, () => Body(cat, items), _openCats[index] && items.Length > 0, 6);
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
        var header = Col(3, Cols("*,Auto", 5, left, right), caption);
        caption.IsVisible = !string.IsNullOrWhiteSpace(caption.Text);
        caption.Tip(caption.Text);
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
            var table = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, RowSpacing = 3 };
            for (var r = 0; r < fields.Count; r++)
            {
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var value = fields[r].Value;
                var cell = new SelectableTextBlock { Text = value.Length > 600 ? value[..600] + "…" : value, FontSize = 11, FontFamily = MonoFont, TextWrapping = TextWrapping.Wrap };
                cell.Bind(TextBlock.ForegroundProperty, K.Ink);
                var name = Text(fields[r].Key, 11, K.Muted, FontWeight.Medium);
                name.VerticalAlignment = VerticalAlignment.Top;
                table.Children.Add(name.At(0, r)); table.Children.Add(cell.At(1, r));
            }
            panel.Children.Add(Inset(table, 8, 8));
        }
        var full = content.Text;
        var lines = full.Length == 0 ? 0 : full.AsSpan().Count('\n') + 1;
        var viewer = new SelectableTextBlock { Text = full.Length > previewChars ? full[..previewChars] : full, FontSize = 11, FontFamily = MonoFont, TextWrapping = TextWrapping.Wrap };
        viewer.Bind(TextBlock.ForegroundProperty, K.Ink);
        var copy = IconButton(TablerIconKind.Copy, Tr.Of("复制全文", "Copy all"), 13);
        copy.Click += async (_, _) => { if (_engine.Settings.AllowContentPreview && TopLevel.GetTopLevel(copy)?.Clipboard is { } clipboard) try { await clipboard.SetTextAsync(full); } catch (InvalidOperationException) { } };
        var meta = Row(8, Text(Tr.Of($"{lines:N0} 行 · {full.Length:N0} 字符", $"{lines:N0} lines · {full.Length:N0} chars"), 10.5, K.Muted));
        var bar = Cols("*,Auto", 6, meta, copy);
        var scroller = new ScrollViewer { Content = viewer, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var box = Col(4, bar, scroller);
        if (full.Length > previewChars)
        {
            var all = Action(Tr.Of($"显示全部（已显示前 {previewChars:N0} 个字符）", $"Show all (first {previewChars:N0} chars shown)"));
            all.Click += (_, _) => { viewer.Text = full; all.IsVisible = false; };
            box.Children.Add(all);
        }
        if (full.Length > 0) panel.Children.Add(Inset(box, 8, 8));
        if (content.Note is not null) panel.Children.Add(Text(content.Note, 10.5, K.Muted, wrap: true));
        panel.Margin = new Thickness(0, 2, 4, 8);
        return panel;
    }

    private Control Flat(ContextItem[] present)
    {
        var rows = Col(1);
        var limit = 160;
        for (var i = present.Length - 1; i >= 0 && limit-- > 0; i--) rows.Children.Add(ItemRow(present[i], false, i + 1));
        if (present.Length > 160) rows.Children.Add(Text(Tr.Of($"仅显示最新的 160 项，共 {present.Length} 项。", $"Showing the newest 160 of {present.Length} items."), 11, K.Muted).Margin(6, 6));
        var strip = new SpanStrip(9);
        var spans = new List<SpanStrip.Span>(present.Length);
        double cursor = 0;
        foreach (var item in present) { spans.Add(new(cursor, cursor + item.Tokens, Palette.Of(item.Cat))); cursor += item.Tokens; }
        strip.Set(spans, cursor);
        return Card(Col(8, Text(Tr.Of("按模型读取顺序的色带，下方列表为其倒排（最新在上）。", "The ribbon follows prompt order; the list below is reversed, newest first."), 11, K.Muted, wrap: true), strip, rows), 10);
    }
}