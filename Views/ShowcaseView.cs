using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;
using Microsoft.Extensions.Logging;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Core.Tr;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>Theme-aware illustrations and synthetic examples stored in the installed mod, never fetched from a URL.</summary>
internal sealed class ShowcaseView
{
    private sealed record Example(string File, string Title, string Description);
    private readonly Example[] _examples =
    [
        new("home", Of("主页总览", "Home"), Of("选中活跃日历里的一天，查看用量、缓存和费用，再打开相关会话。",
            "Pick a day to compare usage, cache reuse and cost, then open its chats.")),
        new("chat", Of("聊天洞察", "In chat"), Of("展开回复下的统计，点击增量柱定位请求。右侧可对照最近一次上报和下次输入估算。",
            "Expand a reply and select a growth bar. The drawer compares the latest reading with the next input estimate.")),
        new("requests", Of("请求对比", "Requests"), Of("时间线标出了压缩发生的位置。切到“变化”查看移除的工具结果与新增的摘要。",
            "Find a compaction on the timeline. Diff shows removed tool results and the summary that replaced them.")),
        new("activity", Of("引用与编队", "References and agents"), Of("展开技能或 MCP 服务器，查看每次引用对应的步骤。在编队中查看子代理用量，在诊断中核对差额。",
            "Expand a skill or MCP server to locate each use. Check subagent usage in Agents and compare estimates in Health."))
    ];
    private readonly string _suffix = Chinese ? ".zh-Hans.png" : ".png";
    private readonly string _directory;
    private readonly ILogger _logger;
    private readonly Panel _pane;
    private readonly Control _readme;
    private readonly Grid _body;
    private readonly TabControl _tabs;
    private readonly Thickness _original;
    private readonly StackPanel _gallery;
    private readonly Image _hero = new Image { Width = 900, Height = 300 }.Named("Showcase.Hero");
    private readonly Image _preview = new Image { Stretch = Stretch.Uniform }.Named("Showcase.Image");
    private readonly FlowGrid _tiles = new() { MinColumnWidth = 132, Gap = 10, MaxColumns = 4, BalanceRows = true };
    private readonly Button _previous = IconButton(TablerIconKind.ChevronLeft, Of("上一张", "Previous")).Named("Showcase.Previous");
    private readonly Button _next = IconButton(TablerIconKind.ChevronRight, Of("下一张", "Next")).Named("Showcase.Next");
    private readonly Dictionary<Image, string> _wanted = [];
    private readonly TextBlock _heading = Text(null, 16, K.Ink, FontWeight.SemiBold, true);
    private readonly TextBlock _description = Text(null, 12, K.Muted, wrap: true);
    private readonly TextBlock _position = Num(null, 12);
    private readonly ScrollViewer _scroll = new();
    private readonly Button _zoom = IconButton(TablerIconKind.ZoomIn, Of("实际大小", "Actual size")).Named("Showcase.Zoom");
    private readonly Button _close = IconButton(TablerIconKind.X, Of("关闭预览", "Close preview")).Named("Showcase.Close");
    private readonly Border _viewer;
    private IDisposable? _margin;
    private Task _decoding = Task.CompletedTask;
    private int _selected;
    private bool _actualSize;
    private bool _detached;

    public ShowcaseView(Panel pane, Control readme, Grid body, TabControl tabs, string directory, ILogger logger)
    {
        _directory = directory;
        _logger = logger;
        _pane = pane;
        _readme = readme;
        _original = readme.Margin;
        _body = body;
        _tabs = tabs;
        var banner = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = new Viewbox { Child = _hero } };
        AutomationProperties.SetAccessibilityView(_hero, AccessibilityView.Raw);
        for (var i = 0; i < _examples.Length; i++)
        {
            var example = _examples[i];
            var image = new Image { Width = 400, Height = 280, Stretch = Stretch.UniformToFill }.Named($"Showcase.Thumbnail.{i}");
            var frame = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new Viewbox { Child = image } };
            var title = Text(example.Title, 12, K.Ink, FontWeight.Medium, true);
            var tile = new Button
            {
                Padding = new Thickness(4), CornerRadius = new CornerRadius(12), Cursor = new Cursor(StandardCursorType.Hand),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top,
                Content = Col(6, frame, Cols("*,Auto", 4, title, Icon(TablerIconKind.ArrowsMaximize, 13)).Margin(4, 0, 4, 4))
            }.Named($"Showcase.Open.{i}");
            tile.Classes.Add("Ghost");
            tile.Bind(Button.BorderBrushProperty, K.Line60);
            tile.BorderThickness = new Thickness(1);
            AutomationProperties.SetName(tile, example.Title);
            AutomationProperties.SetHelpText(tile, example.Description);
            _tiles.Children.Add(tile);
            Request(image, example.File + _suffix, 480);
        }
        var intro = Cols("*,Auto", 8, Text(Of("界面预览", "Screenshots"), 15, K.Ink, FontWeight.SemiBold),
            Text(Of("示例数据", "Sample data"), 11, K.Muted));
        _gallery = Col(10, banner, intro.Margin(0, 4), _tiles).Named("Showcase");
        _gallery.VerticalAlignment = VerticalAlignment.Top;
        _gallery.AddHandler(Button.ClickEvent, Clicked);
        _gallery.SizeChanged += Resize;
        _gallery.ActualThemeVariantChanged += ThemeChanged;
        _viewer = BuildViewer();
        pane.Children.Add(_gallery);
        ThemeChanged(null, EventArgs.Empty);
    }

    private void ThemeChanged(object? sender, EventArgs args) => Request(_hero, Res.IsDark(_gallery) ? "intro-dark.png" : "intro.png", 1500);

    private void Resize(object? sender, SizeChangedEventArgs args)
    {
        if (!args.HeightChanged || _detached) return;
        // Keep the original README control, data binding, lifetime and security restrictions intact.
        var offset = new Thickness(_original.Left, _original.Top + args.NewSize.Height + 12, _original.Right, _original.Bottom);
        var previous = _margin;
        _margin = _readme.SetValue(Control.MarginProperty, offset, BindingPriority.Animation);
        previous?.Dispose();
    }

    private Border BuildViewer()
    {
        _scroll.Content = _preview;
        var image = new Border { Child = _scroll, ClipToBounds = true, CornerRadius = new CornerRadius(12) }.Bind(Border.BackgroundProperty, K.Inset);
        var controls = Cols("Auto,*,Auto", 8, Row(4, _previous, _position, _next), _heading, Row(4, _zoom, _close));
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12 };
        grid.Children.Add(controls);
        grid.Children.Add(image.At(0, 1));
        grid.Children.Add(_description.At(0, 2));
        var surface = new Border { Child = grid, Padding = new Thickness(14), ClipToBounds = true, CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1), ZIndex = 10 }.Bind(Border.BackgroundProperty, K.Popup).Bind(Border.BorderBrushProperty, K.Line);
        surface.Named("Showcase.Viewer");
        Grid.SetColumnSpan(surface, _body.ColumnDefinitions.Count);
        Grid.SetRowSpan(surface, _body.RowDefinitions.Count);
        KeyboardNavigation.SetTabNavigation(surface, KeyboardNavigationMode.Cycle);
        surface.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        surface.AddHandler(Button.ClickEvent, Clicked);
        return surface;
    }

    private void Clicked(object? sender, RoutedEventArgs args)
    {
        if (args.Source is not Button button) return;
        if (button == _close) Close();
        else if (button == _zoom) Zoom(!_actualSize);
        else if (button == _previous) Select(_selected - 1);
        else if (button == _next) Select(_selected + 1);
        else if (_tiles.Children.IndexOf(button) is var index && index >= 0) Open(index);
        else return;
        args.Handled = true;
    }

    private void OnKey(object? sender, KeyEventArgs args)
    {
        if (args.KeyModifiers != KeyModifiers.None) return;
        switch (args.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Left when !_actualSize: Select(_selected - 1); break;
            case Key.Right when !_actualSize: Select(_selected + 1); break;
            default: return;
        }
        args.Handled = true;
    }

    private void Open(int index)
    {
        if (_detached || _viewer.Parent is not null) return;
        _body.Children.Add(_viewer);
        _tabs.SelectionChanged += TabChanged;
        Select(index);
        _close.Focus();
    }

    private void TabChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (args.Source == _tabs) Close(false);
    }

    private void Select(int index)
    {
        _selected = (index + _examples.Length) % _examples.Length;
        var example = _examples[_selected];
        _position.Text = $"{_selected + 1} / {_examples.Length}";
        _heading.Text = example.Title;
        _description.Text = example.Description;
        AutomationProperties.SetName(_preview, example.Description);
        Zoom(false);
        Request(_preview, example.File + _suffix, 0);
    }

    private void Zoom(bool actualSize)
    {
        _actualSize = actualSize;
        var label = actualSize ? Of("适合窗口", "Fit to window") : Of("实际大小", "Actual size");
        AutomationProperties.SetName(_zoom, label);
        _zoom.Tip(label);
        _zoom.Content = Icon(actualSize ? TablerIconKind.ZoomOut : TablerIconKind.ZoomIn, 15, K.Ink);
        _preview.Stretch = actualSize ? Stretch.None : Stretch.Uniform;
        _scroll.HorizontalScrollBarVisibility = _scroll.VerticalScrollBarVisibility = actualSize ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _scroll.Offset = default;
    }

    private void Close(bool focus = true)
    {
        _tabs.SelectionChanged -= TabChanged;
        _body.Children.Remove(_viewer);
        _wanted.Remove(_preview);
        Clear(_preview);
        if (focus && !_detached) _tiles.Children[_selected].Focus();
    }

    private static void Clear(Image image)
    {
        var previous = image.Source;
        image.Source = null;
        (previous as Bitmap)?.Dispose();
    }

    // Decode in order. Rapid changes only publish the newest choice and never leave a file handle open.
    private void Request(Image image, string filename, int width)
    {
        if (_detached || _wanted.GetValueOrDefault(image) == filename) return;
        _wanted[image] = filename;
        if (image != _hero) Clear(image);
        _decoding = DecodeAsync(_decoding, image, filename, width);
    }

    private async Task DecodeAsync(Task previous, Image image, string filename, int width)
    {
        await previous;
        if (_detached || _wanted.GetValueOrDefault(image) != filename) return;
        try
        {
            var decoded = await Task.Run(() =>
            {
                using var file = File.OpenRead(Path.Combine(_directory, filename));
                return width > 0 ? Bitmap.DecodeToWidth(file, width) : new Bitmap(file);
            });
            if (_detached || _wanted.GetValueOrDefault(image) != filename) { decoded.Dispose(); return; }
            Clear(image);
            image.Source = decoded;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Could not display the bundled example {ImageName}.", filename);
            if (!_detached && _wanted.GetValueOrDefault(image) == filename)
            {
                if (image == _preview) _description.Text = Of("无法载入此示例。", "This screenshot is unavailable.");
                else if (image.Parent is Viewbox { Parent: Border frame }) frame.IsVisible = false;
            }
        }
    }

    public Task Detach()
    {
        _detached = true;
        // The host can retain the last keyboard or pointer target beyond this page's lifetime.
        // Break every route from a remembered button back into the collectible mod assembly.
        HintTip.Release(_previous);
        HintTip.Release(_next);
        HintTip.Release(_zoom);
        HintTip.Release(_close);
        _viewer.RemoveHandler(InputElement.KeyDownEvent, OnKey);
        _viewer.RemoveHandler(Button.ClickEvent, Clicked);
        _gallery.RemoveHandler(Button.ClickEvent, Clicked);
        _gallery.SizeChanged -= Resize;
        _gallery.ActualThemeVariantChanged -= ThemeChanged;
        Close(false);
        _pane.Children.Remove(_gallery);
        _tiles.Children.Clear();
        _gallery.Children.Clear();
        _margin?.Dispose();
        foreach (var image in _wanted.Keys) Clear(image);
        _wanted.Clear();
        return _decoding;
    }
}
