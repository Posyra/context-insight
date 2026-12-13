using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>What the agent did: events, files, commands, tools and web access, each with its own filters.</summary>
internal sealed class ActivityPage : IPage
{
    private static readonly string[] Keys = ["events", "files", "commands", "tools", "web"];
    private readonly SessionEngine _engine;
    private readonly Segmented _tabs;
    private readonly int[] _visible;
    private readonly PageHost _host = new();
    private readonly Border[] _sections = [new(), new(), new(), new(), new()];
    private readonly object?[] _keys = new object?[5], _data = new object?[5];
    private SessionAnalysis _a = SessionAnalysis.Empty(Guid.Empty);
    private int _fileFilter, _fileSort, _commandFilter, _commandSort, _toolSort;
    private string? _fileQuery, _commandQuery;
    public Control Root { get; }

    public ActivityPage(SessionEngine engine)
    {
        _engine = engine;
        _fileSort = Math.Clamp(engine.Settings.FileSort, 0, 3);
        _visible = engine.Settings.ShowTools ? [0, 1, 2, 3, 4] : [0, 1, 2, 4];
        string[] labels = [Tr.Of("事件", "Events"), Tr.Of("文件", "Files"), Tr.Of("命令", "Commands"), Tr.Of("工具", "Tools"), Tr.Of("网络", "Web")];
        TablerIconKind[] icons = [TablerIconKind.Bolt, TablerIconKind.Files, TablerIconKind.Terminal2, TablerIconKind.Tool, TablerIconKind.World];
        _tabs = new Segmented([.. _visible.Select(i => labels[i])], 0, [.. _visible.Select(i => icons[i])], true);
        _tabs.Changed += i => { _host.Show(_sections[_visible[i]], 1); Render(); };
        _host.Show(_sections[0], 0);
        Root = Col(10, _tabs, _host);
    }

    public void ShowSection(string key)
    {
        var index = Array.IndexOf(Keys, key);
        var position = Array.IndexOf(_visible, index);
        if (position < 0) return;
        _tabs.Select(position, false); _host.Show(_sections[index], 1); Render();
    }

    public void Update(SessionSnapshot snapshot) { _a = snapshot.Analysis; Render(); }

    private void Render()
    {
        var i = _visible[_tabs.Selected];
        object key = i switch
        {
            0 => _a.Events, 1 => (_a.Files, _fileFilter, _fileSort, _fileQuery), 2 => (_a.Commands, _commandFilter, _commandSort, _commandQuery),
            3 => (_a.Tools, _toolSort), _ => _a.Web
        };
        if (key.Equals(_keys[i])) return;
        object data = i switch { 0 => _a.Events, 1 => _a.Files, 2 => _a.Commands, 3 => _a.Tools, _ => _a.Web };
        var sameData = _keys[i] is not null && data.Equals(_data[i]);
        _keys[i] = key; _data[i] = data;
        // Typing in a filter keeps its text box alive: only the list below it is replaced.
        if (sameData && i is 1 or 2 && _sections[i].Child is Border { Tag: Border slot }) { slot.Child = i == 1 ? FileRows() : CommandRows(); return; }
        _sections[i].Child = i switch { 0 => Events(), 1 => Files(), 2 => Commands(), 3 => Tools(), _ => Web() };
    }

    private Border Filter(string text, Color color, bool active, Action pick)
    {
        var chip = Chip(text, color, strong: active);
        chip.Opacity = active ? 1 : 0.68; chip.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        chip.PointerPressed += (_, _) => pick();
        return chip;
    }

    /// <summary>A ranked line with a proportional underline.</summary>
    internal static Control Rank(Color color, string name, string right, double fraction, string? tip = null)
    {
        var line = new Grid { ColumnDefinitions = [new ColumnDefinition(Math.Clamp(fraction, 0.02, 1), GridUnitType.Star), new ColumnDefinition(1 - Math.Clamp(fraction, 0.02, 1), GridUnitType.Star)], Height = 2 };
        line.Children.Add(new Border { Background = Palette.Solid(Palette.Fade(color, 0.75)), CornerRadius = new CornerRadius(1) });
        var label = Text(name, 11.5); label.FontFamily = MonoFont;
        return Col(3, Cols("Auto,*,Auto", 7, Dot(color, 7, 4), label, Num(right, 11.5, FontWeight.Medium)), line).Margin(4, 4, 4, 2).Tip(tip);
    }

    private static readonly Color[] Wheel = [Palette.Amber, Palette.Blue, Palette.Green, Palette.Pink, Palette.Violet, Palette.Teal, Palette.Orange, Palette.Indigo];

    // ---- events ---------------------------------------------------------------------------------------------

    private Control Events()
    {
        if (_a.Events.Length == 0) return Card(Empty(TablerIconKind.Bolt, Tr.Of("暂无上下文事件", "No context events"), Tr.Of("注入、压缩、剪枝、切换模型和子代理都会记录在这里。", "Injections, compactions, prunes, model switches and subagents are logged here.")));
        var counts = _a.Events.GroupBy(e => e.Kind).OrderByDescending(g => g.Count());
        var chips = Wrap(5, [.. counts.Select(g => (Control)Chip($"{Tr.Name(g.Key)} {g.Count()}", Palette.Of(g.Key)))]);
        var list = Col(1);
        foreach (var e in _a.Events.Reverse().Take(120)) list.Children.Add(TimelinePage.EventRow(e, () => _engine.InspectStep(Math.Min(e.Step, Math.Max(0, _a.Steps.Length - 1)))));
        return Card(Col(8, Header(TablerIconKind.Bolt, Tr.Of("上下文事件", "Context events"), Text($"{_a.Events.Length}", 11.5, K.Muted), Palette.Amber), chips, list));
    }

    // ---- files ----------------------------------------------------------------------------------------------

    private Control Files()
    {
        if (_a.Files.Length == 0) return Card(Empty(TablerIconKind.Files, Tr.Of("还没有文件活动", "No file activity"), Tr.Of("读取、写入、搜索和查看图像都会按文件汇总。", "Reads, writes, searches and image views are grouped per file.")));
        var totals = Row(8, Text(Tr.Of($"{_a.Files.Length} 个文件", $"{_a.Files.Length} files"), 11.5, K.Muted),
            Colored($"+{_a.Files.Sum(f => f.Added)}", Palette.Green, 11.5, FontWeight.SemiBold), Colored($"−{_a.Files.Sum(f => f.Removed)}", Palette.Red, 11.5, FontWeight.SemiBold));
        (string, Color, Func<FileActivity, bool>)[] filters =
        [
            (Tr.Of("全部", "All"), Palette.Blue, _ => true), (Tr.Of("读取", "Read"), Palette.Slate, f => f.Reads > 0), (Tr.Of("写入", "Written"), Palette.Green, f => f.Writes > 0),
            (Tr.Of("搜索", "Searched"), Palette.Amber, f => f.Searches > 0), (Tr.Of("图像", "Images"), Palette.Pink, f => f.Images > 0)
        ];
        var chips = Wrap(5);
        for (var i = 0; i < filters.Length; i++)
        {
            var index = i;
            chips.Children.Add(Filter($"{filters[i].Item1} {_a.Files.Count(filters[i].Item3)}", filters[i].Item2, _fileFilter == i, () => { _fileFilter = index; _keys[1] = null; Render(); }));
        }
        var search = new TextBox { PlaceholderText = Tr.Of("按路径筛选…", "Filter by path…"), Text = _fileQuery, FontSize = 12, MinHeight = 28, Padding = new Thickness(8, 3) };
        search.TextChanged += (_, _) => { _fileQuery = search.Text; Render(); };
        var sort = new Segmented([Tr.Of("最活跃", "Active"), Tr.Of("按行数", "Lines"), Tr.Of("最新", "Latest"), Tr.Of("按路径", "Path")], _fileSort, null, false, 11) { HorizontalAlignment = HorizontalAlignment.Left };
        sort.Changed += i => { _fileSort = i; _engine.Settings.FileSort = i; Render(); };
        var slot = new Border { Child = FileRows() };
        var card = Card(Col(8, Header(TablerIconKind.Files, Tr.Of("文件活动", "File activity"), totals, Palette.Green), chips, search, sort, slot));
        card.Tag = slot;
        return card;
    }

    private Control FileRows()
    {
        Func<FileActivity, bool>[] filters = [_ => true, f => f.Reads > 0, f => f.Writes > 0, f => f.Searches > 0, f => f.Images > 0];
        IEnumerable<FileActivity> files = _a.Files.Where(filters[_fileFilter]);
        if (_fileQuery is { Length: > 0 } q) files = files.Where(f => f.Path.Contains(q, StringComparison.OrdinalIgnoreCase));
        files = _fileSort switch
        {
            0 => files.OrderByDescending(f => f.Ops.Length).ThenByDescending(f => f.Latest), 1 => files.OrderByDescending(f => f.Added + f.Removed),
            2 => files.OrderByDescending(f => f.Latest), _ => files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
        };
        var rows = Col(1);
        var all = files.ToArray();
        foreach (var file in all.Take(80))
        {
            var ext = Path.GetExtension(file.Name).TrimStart('.');
            var name = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.PathSegmentEllipsis, VerticalAlignment = VerticalAlignment.Center };
            name.Inlines = [MutedRun(Shorten(file.Directory)), new Avalonia.Controls.Documents.Run(file.Name) { FontWeight = FontWeight.SemiBold }];
            name.Bind(TextBlock.ForegroundProperty, K.Ink);
            var right = Row(5);
            if (file.Reads > 0) right.Children.Add(Chip($"{file.Reads}", Palette.Slate, TablerIconKind.Eye));
            if (file.Writes > 0) right.Children.Add(Chip($"{file.Writes}", Palette.Green, TablerIconKind.Pencil));
            if (file.Searches > 0) right.Children.Add(Chip($"{file.Searches}", Palette.Amber, TablerIconKind.Search));
            if (file.Images > 0) right.Children.Add(Chip($"{file.Images}", Palette.Pink, TablerIconKind.Photo));
            if (file.Added > 0) right.Children.Add(Colored($"+{file.Added}", Palette.Green, 11, FontWeight.SemiBold));
            if (file.Removed > 0) right.Children.Add(Colored($"−{file.Removed}", Palette.Red, 11, FontWeight.SemiBold));
            var header = Cols("Auto,*,Auto", 6, ext.Length is > 0 and <= 5 ? Tag(ext) : Icon(TablerIconKind.File, 13), name, right);
            var f = file;
            rows.Children.Add(new Disclosure(header.Tip(file.Path), () =>
            {
                var log = Col(1);
                foreach (var op in f.Ops.Reverse())
                {
                    var use = op.Use switch { FileUse.Read => Tr.Of("读取", "read"), FileUse.Write => Tr.Of("写入", "write"), FileUse.Search => Tr.Of("搜索", "search"), _ => Tr.Of("图像", "image") };
                    var line = Cols("Auto,Auto,*,Auto", 7, op.Ok == false ? Dot(Palette.Red, 7, 4) : Dot(Palette.Green, 7, 4), Tag(op.Tool),
                        Text(use + (op.Added + op.Removed > 0 ? $"  +{op.Added} −{op.Removed}" : string.Empty), 11.5),
                        Text(Tr.Of($"第 {op.Turn + 1} 轮 第 {op.Step + 1} 步   {Fmt.Clock(op.Time)}", $"T{op.Turn + 1} S{op.Step + 1}   {Fmt.Clock(op.Time)}"), 10.5, K.Muted));
                    log.Children.Add(Clickable(line, () => _engine.InspectStep(op.Step), 4, Tr.Of("在时间线中定位这一步", "Locate this step in the timeline")));
                }
                return log;
            }, false, 19).Root);
        }
        if (all.Length > 80) rows.Children.Add(Text(Tr.Of($"仅显示前 80 个，共 {all.Length} 个。", $"Showing 80 of {all.Length}."), 11, K.Muted).Margin(6, 4));
        if (all.Length == 0) rows.Children.Add(Text(Tr.Of("没有匹配的文件。", "No matching files."), 11.5, K.Muted).Margin(6, 8));
        return rows;
    }

    private static Avalonia.Controls.Documents.Run MutedRun(string text)
    {
        var run = new Avalonia.Controls.Documents.Run(text);
        run.Bind(Avalonia.Controls.Documents.TextElement.ForegroundProperty, K.Muted);
        return run;
    }

    private static string Shorten(string directory)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 1 && directory.StartsWith(home, StringComparison.Ordinal) ? "~" + directory[home.Length..] : directory;
    }

    // ---- commands -------------------------------------------------------------------------------------------

    private Control Commands()
    {
        var all = _a.Commands;
        if (all.Length == 0) return Card(Empty(TablerIconKind.Terminal2, Tr.Of("还没有命令执行", "No commands yet"), Tr.Of("终端命令的状态、耗时和程序分布会出现在这里。", "Status, duration and program mix of shell commands appear here.")));
        var settled = all.Where(c => !c.Running).ToArray();
        var failed = settled.Count(c => c.Ok == false);
        var slowest = settled.Where(c => c.Seconds.HasValue).OrderByDescending(c => c.Seconds).FirstOrDefault();
        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 6 };
        tiles.Children.Add(StatTile(Tr.Of("已完成", "Settled"), settled.Length.ToString()).At(0));
        tiles.Children.Add(StatTile(Tr.Of("失败", "Failed"), failed.ToString(), settled.Length > 0 ? Fmt.Percent((double)failed / settled.Length, 0) : null, failed > 0 ? Palette.Red : null).At(1));
        tiles.Children.Add(StatTile(Tr.Of("总耗时", "Total time"), Fmt.Duration(settled.Sum(c => c.Seconds ?? 0)), null, Palette.Blue).At(2));
        tiles.Children.Add(StatTile(Tr.Of("运行中", "Running"), all.Count(c => c.Running).ToString(), null, Palette.Teal).At(3));
        var body = Col(9, Header(TablerIconKind.Terminal2, Tr.Of("命令执行", "Command executions"), Text($"{all.Length}", 11.5, K.Muted), Palette.Slate), tiles);
        if (slowest is { Seconds: > 5 })
            body.Children.Add(Clickable(Cols("Auto,*,Auto", 7, Chip(Tr.Of("最慢", "Slowest"), Palette.Amber), MonoText(slowest.Command), Colored(Fmt.Duration(slowest.Seconds), Palette.Amber, 11.5, FontWeight.SemiBold)),
                () => _engine.InspectStep(slowest.Step), 5));
        var programs = all.SelectMany(c => c.Programs).GroupBy(p => p).Select(g => (Name: g.Key, Count: g.Count())).OrderByDescending(p => p.Count).ToArray();
        if (programs.Length > 0)
        {
            var total = programs.Sum(p => p.Count);
            body.Children.Add(Text(Tr.Of($"程序分布（{programs.Length}）", $"Programs ({programs.Length})"), 11.5, K.Muted, FontWeight.Medium));
            var list = Col(0);
            for (var i = 0; i < Math.Min(8, programs.Length); i++)
            {
                var program = programs[i].Name;
                var row = Rank(Wheel[i % Wheel.Length], program, $"×{programs[i].Count}  {Fmt.Percent((double)programs[i].Count / total, 0)}", (double)programs[i].Count / programs[0].Count);
                list.Children.Add(Clickable(row, () => { _commandQuery = _commandQuery == program ? null : program; _keys[2] = null; Render(); }, 0, Tr.Of("点击按此程序筛选", "Click to filter by this program")));
            }
            body.Children.Add(list);
        }
        (string, Color)[] filters = [(Tr.Of("全部", "All"), Palette.Blue), (Tr.Of("失败", "Failed"), Palette.Red), (Tr.Of("慢", "Slow"), Palette.Amber), (Tr.Of("运行中", "Running"), Palette.Teal)];
        int[] counts = [all.Length, failed, settled.Count(c => c.Seconds > 10), all.Count(c => c.Running)];
        var chips = Wrap(5);
        for (var i = 0; i < filters.Length; i++)
        {
            var index = i;
            chips.Children.Add(Filter($"{filters[i].Item1} {counts[i]}", filters[i].Item2, _commandFilter == i, () => { _commandFilter = index; _keys[2] = null; Render(); }));
        }
        var search = new TextBox { PlaceholderText = Tr.Of("筛选命令…", "Filter commands…"), Text = _commandQuery, FontSize = 12, MinHeight = 28, Padding = new Thickness(8, 3) };
        search.TextChanged += (_, _) => { _commandQuery = search.Text; Render(); };
        var sort = new Segmented([Tr.Of("最新", "Latest"), Tr.Of("最慢", "Slowest")], _commandSort, null, false, 11) { HorizontalAlignment = HorizontalAlignment.Left };
        sort.Changed += i => { _commandSort = i; Render(); };
        var slot = new Border { Child = CommandRows() };
        body.Children.Add(Kit.Rule()); body.Children.Add(chips); body.Children.Add(Cols("*,Auto", 8, search, sort)); body.Children.Add(slot);
        var card = Card(body);
        card.Tag = slot;
        return card;
    }

    private static TextBlock MonoText(string text)
    {
        var block = Text(ConversationAnalyzerText.OneLine(text), 11.5);
        block.FontFamily = MonoFont;
        return block;
    }

    private Control CommandRows()
    {
        IEnumerable<CommandRun> runs = _a.Commands;
        runs = _commandFilter switch { 1 => runs.Where(c => c.Ok == false && !c.Running), 2 => runs.Where(c => c.Seconds > 10), 3 => runs.Where(c => c.Running), _ => runs };
        if (_commandQuery is { Length: > 0 } q) runs = runs.Where(c => c.Command.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Programs.Contains(q));
        runs = _commandSort == 1 ? runs.OrderByDescending(c => c.Seconds ?? -1) : runs.Reverse();
        var rows = Col(1);
        var all = runs.ToArray();
        foreach (var run in all.Take(80))
        {
            var status = run.Running ? Icon(TablerIconKind.Loader2, 13, K.Muted) : run.Ok == false ? Icon(TablerIconKind.X, 13, K.Error) : Icon(TablerIconKind.Check, 13, K.Success);
            var right = Row(7, Colored(Fmt.Duration(run.Seconds), run.Seconds > 10 ? Palette.Amber : Palette.Slate, 11, FontWeight.Medium),
                Text($"T{run.Turn + 1} S{run.Step + 1}   {Fmt.Clock(run.Time)}", 10.5, K.Muted));
            var r = run;
            rows.Children.Add(new Disclosure(Cols("Auto,*,Auto", 6, status, MonoText(run.Command), right), () =>
            {
                var full = new SelectableTextBlock { Text = r.Command, FontFamily = MonoFont, FontSize = 11, TextWrapping = TextWrapping.Wrap };
                full.Bind(TextBlock.ForegroundProperty, K.Ink);
                var locate = Action(Tr.Of("定位到时间线", "Locate in timeline"), "Ghost", TablerIconKind.Target);
                locate.Click += (_, _) => _engine.InspectStep(r.Step);
                locate.HorizontalAlignment = HorizontalAlignment.Left;
                return Col(5, r.Description is { Length: > 0 } d ? Text(d, 11.5, K.Muted, wrap: true) : null, Inset(full, 8, 8),
                    Row(8, r.ExitCode is { } code ? Chip(Tr.Of($"退出码 {code}", $"exit {code}"), code == 0 ? Palette.Green : Palette.Red) : null, locate)).Margin(0, 2, 4, 6);
            }, false, 19).Root);
        }
        if (all.Length > 80) rows.Children.Add(Text(Tr.Of($"仅显示前 80 条，共 {all.Length} 条。", $"Showing 80 of {all.Length}."), 11, K.Muted).Margin(6, 4));
        if (all.Length == 0) rows.Children.Add(Text(Tr.Of("没有匹配的命令。", "No matching commands."), 11.5, K.Muted).Margin(6, 8));
        return rows;
    }

    // ---- tools & web ----------------------------------------------------------------------------------------

    private Control Tools()
    {
        if (_a.Tools.Length == 0) return Card(Empty(TablerIconKind.Tool, Tr.Of("还没有工具调用", "No tool calls yet")));
        var sort = new Segmented([Tr.Of("按次数", "By calls"), Tr.Of("按上下文占用", "By context")], _toolSort, null, false, 11) { HorizontalAlignment = HorizontalAlignment.Left };
        sort.Changed += i => { _toolSort = i; Render(); };
        var tools = (_toolSort == 1 ? _a.Tools.OrderByDescending(t => t.ResultTokens + t.ArgTokens) : _a.Tools.OrderByDescending(t => t.Calls)).ToArray();
        var top = _toolSort == 1 ? Math.Max(1, tools[0].ResultTokens + tools[0].ArgTokens) : Math.Max(1, tools[0].Calls);
        var list = Col(0);
        for (var i = 0; i < tools.Length; i++)
        {
            var t = tools[i];
            var cost = t.ResultTokens + t.ArgTokens;
            var right = _toolSort == 1 ? $"≈{Fmt.Tokens(cost)}  ×{t.Calls}" : $"×{t.Calls}  ≈{Fmt.Tokens(cost)}";
            var tip = Tr.Of($"{t.Name}\n调用 {t.Calls} 次，失败 {t.Failures} 次\n参数 ≈{Fmt.Exact(t.ArgTokens)}，结果 ≈{Fmt.Exact(t.ResultTokens)} 词元\n累计耗时 {Fmt.Duration(t.Seconds)}",
                $"{t.Name}\n{t.Calls} calls, {t.Failures} failed\nargs ≈{Fmt.Exact(t.ArgTokens)}, results ≈{Fmt.Exact(t.ResultTokens)} tokens\n{Fmt.Duration(t.Seconds)} total");
            var row = Rank(t.Failures > 0 ? Palette.Red : Wheel[i % Wheel.Length], t.Name, right, (double)(_toolSort == 1 ? cost : t.Calls) / top, tip);
            list.Children.Add(row);
        }
        var head = Text(Tr.Of($"{_a.Tools.Length} 种，共 {_a.ToolCalls} 次", $"{_a.Tools.Length} tools, {_a.ToolCalls} calls"), 11.5, K.Muted);
        return Card(Col(8, Header(TablerIconKind.Tool, Tr.Of("工具调用", "Tool calls"), head, Palette.Amber), sort,
            Text(Tr.Of("“上下文占用”是每种工具的参数与返回结果留在上下文中的估算词元。", "“Context” is the estimated tokens each tool's arguments and results leave in the window."), 10.5, K.Muted, wrap: true), list));
    }

    private Control Web()
    {
        if (_a.Web.Length == 0) return Card(Empty(TablerIconKind.World, Tr.Of("还没有网络访问", "No web access yet"), Tr.Of("网页搜索与抓取会列在这里。", "Web searches and page fetches are listed here.")));
        var list = Col(1);
        foreach (var w in _a.Web.Reverse().Take(100))
        {
            var row = Cols("Auto,*,Auto", 7, Chip(w.IsSearch ? Tr.Of("搜索", "Search") : Tr.Of("抓取", "Fetch"), w.IsSearch ? Palette.Blue : Palette.Teal, w.IsSearch ? TablerIconKind.Search : TablerIconKind.Link),
                Text(w.Target, 11.5), Row(6, w.Ok == false ? Dot(Palette.Red, 7, 4) : null, Text($"≈{Fmt.Tokens(w.ResultTokens)}   {Fmt.Clock(w.Time)}", 10.5, K.Muted)));
            list.Children.Add(Clickable(row, () => _engine.InspectStep(w.Step), 5, w.Target));
        }
        var head = Text(Tr.Of($"{_a.Web.Count(w => w.IsSearch)} 次搜索，{_a.Web.Count(w => !w.IsSearch)} 个页面", $"{_a.Web.Count(w => w.IsSearch)} searches, {_a.Web.Count(w => !w.IsSearch)} pages"), 11.5, K.Muted);
        return Card(Col(8, Header(TablerIconKind.World, Tr.Of("网络访问", "Web access"), head, Palette.Blue), list));
    }
}

internal static class ConversationAnalyzerText
{
    public static string OneLine(string text)
    {
        var cut = text.AsSpan().IndexOfAny('\r', '\n');
        return cut < 0 ? text : text[..cut] + " …";
    }
}