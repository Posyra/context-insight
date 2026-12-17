using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Animation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Ui;

/// <summary>Small building blocks with one visual language. All of them are plain host controls.</summary>
internal static class Kit
{
    public static readonly FontFamily MonoFont = new("ui-monospace, SF Mono, Menlo, Consolas, Cascadia Mono, monospace");
    private static readonly FontFeatureCollection Tabular = [FontFeature.Parse("tnum")];

    public static TextBlock Text(string? text, double size = 12.5, string brush = K.Ink, FontWeight weight = FontWeight.Normal, bool wrap = false)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
        };
        return block.Bind(TextBlock.ForegroundProperty, brush);
    }

    public static TextBlock Num(string? text, double size = 12.5, FontWeight weight = FontWeight.SemiBold, string brush = K.Ink)
    {
        var block = Text(text, size, brush, weight);
        block.FontFeatures = Tabular;
        // Reserve ink overhang for proportional fallback fonts and fractional display scales.
        block.TextTrimming = TextTrimming.None;
        block.ClipToBounds = false;
        block.Padding = new Thickness(0, 0, Math.Max(3, Math.Ceiling(size * 0.19)), 0);
        return block;
    }

    public static TextBlock Colored(string? text, Color color, double size = 12, FontWeight weight = FontWeight.Medium)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center, FontFeatures = Tabular }
            .Tint(TextBlock.ForegroundProperty, color);
        block.Padding = new Thickness(0, 0, 2, 0);
        block.ClipToBounds = false;
        return block;
    }

    public static Viewbox FitNumber(TextBlock text, bool right = false)
    {
        var direction = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        text.HorizontalAlignment = direction;
        return new Viewbox
        {
            Child = text, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = direction, VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static TablerIcon Icon(TablerIconKind kind, double size = 15, string brush = K.Muted)
    {
        var icon = new TablerIcon { Kind = kind, Size = size, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        return icon.Bind(TablerIconBase.ForegroundProperty, brush);
    }

    public static T Tip<T>(this T control, string? tip) where T : Control
    {
        ToolTip.SetTip(control, string.IsNullOrEmpty(tip) ? null : tip);
        return control;
    }

    public static T Describe<T>(this T control, string? text) where T : Control
    {
        AutomationProperties.SetHelpText(control, text);
        return control;
    }

    public static T Named<T>(this T control, string id) where T : Control
    {
        AutomationProperties.SetAutomationId(control, "ContextInsight." + id);
        return control;
    }

    public static T At<T>(this T control, int column, int row = 0, int columnSpan = 1) where T : Control
    {
        Grid.SetColumn(control, column); Grid.SetRow(control, row);
        if (columnSpan > 1) Grid.SetColumnSpan(control, columnSpan);
        return control;
    }

    public static T Margin<T>(this T control, double left, double top = 0, double right = 0, double bottom = 0) where T : Control
    {
        control.Margin = new Thickness(left, top, right, bottom);
        return control;
    }

    public static T Right<T>(this T control) where T : Control { control.HorizontalAlignment = HorizontalAlignment.Right; return control; }

    public static Grid Cols(string definitions, double spacing = 8, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(definitions), ColumnSpacing = spacing };
        for (var i = 0; i < children.Length; i++) grid.Children.Add(children[i].At(i));
        return grid;
    }

    public static StackPanel Col(double spacing, params Control?[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var child in children) if (child is not null) panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Row(double spacing, params Control?[] children)
    {
        var panel = new StackPanel { Spacing = spacing, Orientation = Orientation.Horizontal };
        foreach (var child in children) if (child is not null) panel.Children.Add(child);
        return panel;
    }

    public static WrapPanel Wrap(double spacing, params Control?[] children)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = spacing, LineSpacing = spacing };
        foreach (var child in children) if (child is not null) panel.Children.Add(child);
        return panel;
    }

    public static Border Rule() => new Border { Height = 1, IsHitTestVisible = false }.Bind(Border.BackgroundProperty, K.Line60);

    /// <summary>The standard raised surface: translucent fill, hairline border and a generous radius.</summary>
    public static Border Card(Control content, double padding = 14)
    {
        var card = new Border { Child = content, Padding = new Thickness(padding), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) };
        return card.Bind(Border.BackgroundProperty, K.Card).Bind(Border.BorderBrushProperty, K.Line60);
    }

    public static Border Inset(Control content, double padding = 10, double radius = 10)
    {
        var box = new Border { Child = content, Padding = new Thickness(padding), CornerRadius = new CornerRadius(radius) };
        return box.Bind(Border.BackgroundProperty, K.Inset);
    }

    public static Border Dot(Color color, double size = 8, double radius = 2.5) =>
        new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = Palette.Solid(color), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A tinted pill. The fill is the colour at low opacity, so it reads on both light and dark surfaces.</summary>
    public static Border Chip(string text, Color color, TablerIconKind? icon = null, bool strong = false)
    {
        var label = Colored(text, color, 11, strong ? FontWeight.SemiBold : FontWeight.Medium);
        Control content = label;
        if (icon is { } kind)
        {
            var glyph = new TablerIcon { Kind = kind, Size = 11, Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center }
                .Tint(TablerIconBase.ForegroundProperty, color);
            content = Row(3, glyph, label);
        }
        return new Border { Child = content, Padding = new Thickness(7, 2), CornerRadius = new CornerRadius(999), Background = Palette.Solid(Palette.Fade(color, 0.14)), VerticalAlignment = VerticalAlignment.Center };
    }

    public static Border FilterChip(string text, Color color, bool selected, Action pick)
    {
        var row = Clickable(Chip(text, color, selected ? TablerIconKind.Check : null, selected), pick, 1);
        row.CornerRadius = new CornerRadius(16);
        AutomationProperties.SetName(row, text);
        return row;
    }

    public static Border Tag(string text)
    {
        var tag = new Border { Child = Text(text, 10.5, K.Muted), Padding = new Thickness(5, 1), CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center };
        ((TextBlock)tag.Child!).FontFamily = MonoFont;
        return tag.Bind(Border.BackgroundProperty, K.Inset);
    }

    public static Button Action(string text, string style = "Ghost", TablerIconKind? icon = null)
    {
        var label = new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Content = icon is { } kind ? Row(5, new TablerIcon { Kind = kind, Size = 14, Width = 14, Height = 14 }, label) : label,
            MinHeight = 28, Padding = new Thickness(9, 3), CornerRadius = new CornerRadius(8),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Classes.Add(style); button.Classes.Add("Compact");
        AutomationProperties.SetName(button, text);
        return button;
    }

    public static Button IconButton(TablerIconKind kind, string tip, double size = 15)
    {
        var button = new Button { Content = Icon(kind, size, K.Ink), Width = 28, Height = 28, MinWidth = 28, MinHeight = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(8) };
        button.Classes.Add("Ghost"); button.Classes.Add("Compact");
        AutomationProperties.SetName(button, tip);
        return button.Tip(tip);
    }

    /// <summary>A card heading: tinted icon tile, title and an optional trailing control.</summary>
    public static Grid Header(TablerIconKind icon, string title, Control? trailing = null, Color? tint = null)
    {
        var color = tint ?? Palette.Indigo;
        var tile = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(7), Background = Palette.Solid(Palette.Fade(color, 0.14)),
            Child = new TablerIcon { Kind = icon, Size = 14, Width = 14, Height = 14 }.Tint(TablerIconBase.ForegroundProperty, color)
        };
        var heading = Text(title, 13, K.Ink, FontWeight.SemiBold);
        AutomationProperties.SetHeadingLevel(heading, 3);
        var grid = Cols("Auto,*,Auto", 8, tile, heading);
        if (trailing is not null) { trailing.VerticalAlignment = VerticalAlignment.Center; grid.Children.Add(trailing.At(2)); }
        return grid;
    }

    public static Grid Pair(string label, string value, string? tip = null, Color? valueColor = null)
    {
        var number = valueColor is { } c ? Colored(value, c, 12, FontWeight.SemiBold) : Num(value, 12, FontWeight.Medium);
        number.HorizontalAlignment = HorizontalAlignment.Right;
        number.TextWrapping = TextWrapping.Wrap;
        number.TextAlignment = TextAlignment.Right;
        var grid = Cols("1.05*,*", 6, Text(label, 12, K.Muted, wrap: true), number);
        grid.MinHeight = 20;
        return grid.Tip(tip);
    }

    /// <summary>A headline figure with a caption underneath.</summary>
    public static StackPanel Stat(string caption, string value, string? note = null, Color? color = null, double size = 19)
    {
        var number = color is { } c ? Colored(value, c, size, FontWeight.SemiBold) : Num(value, size);
        var panel = Col(2, FitNumber(number), Text(caption, 11.5, K.Muted, FontWeight.Medium, true));
        if (note is not null) panel.Children.Add(Text(note, 10.5, K.Muted, wrap: true));
        return panel;
    }

    public static Border StatTile(string caption, string value, string? note = null, Color? color = null, string? tip = null) =>
        Inset(Stat(caption, value, note, color, 17), 10).Tip(tip);

    public static StackPanel Empty(TablerIconKind icon, string title, string? hint = null)
    {
        var panel = Col(6, Icon(icon, 26, K.Line), Text(title, 12.5, K.Muted, FontWeight.Medium, true));
        if (hint is not null) panel.Children.Add(Text(hint, 11.5, K.Muted, wrap: true));
        foreach (var child in panel.Children) { child.HorizontalAlignment = HorizontalAlignment.Center; if (child is TextBlock t) t.TextAlignment = TextAlignment.Center; }
        panel.Margin = new Thickness(12, 26);
        return panel;
    }

    /// <summary>A legend line: swatch, name, right-aligned value and share.</summary>
    public static Grid Legend(Color color, string name, string value, string? share = null, string? delta = null, Color? deltaColor = null, bool hollow = false)
    {
        var swatch = hollow ? new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2.5), BorderBrush = Palette.Solid(color), BorderThickness = new Thickness(1.2), VerticalAlignment = VerticalAlignment.Center } : Dot(color);
        var label = Text(name, 11.5, K.Ink, wrap: true);
        var grid = Cols("Auto,*,Auto,Auto,Auto", 4, swatch, label);
        grid.Margin = new Thickness(0, 0, 2, 0);
        if (delta is not null) grid.Children.Add(Colored(delta, deltaColor ?? Palette.Green, 10.5).At(2));
        grid.Children.Add(Num(value, 11.5, FontWeight.Medium).At(3));
        if (share is not null)
        {
            var percent = Num(share, 11, FontWeight.Normal, K.Muted);
            percent.MinWidth = 43; percent.TextAlignment = TextAlignment.Right;
            grid.Children.Add(percent.At(4));
        }
        grid.MinHeight = 21;
        return grid;
    }

    public static ScrollViewer Scroll(Control content)
    {
        var viewer = new ScrollViewer
        {
            Content = content, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        // Switching the viewport-sized opacity mask between one and two faded
        // edges stalls composition at the exact bottom of tall, high-DPI pages.
        // Keep the native scrollbar and touch handling; scope this to our views.
        ShadUI.ScrollViewerAssist.SetIsScrollEdgeFadeEnabled(viewer, false);
        return viewer;
    }

    /// <summary>Makes a row respond to hover and click like a list item.</summary>
    public static Border Clickable(Control content, Action onClick, double padding = 6, string? tip = null, bool animateHover = true)
    {
        var row = new Border { Child = content, Padding = new Thickness(padding, Math.Max(0, padding - 1)), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Focusable = true };
        if (animateHover) row.Smooth(Border.BackgroundProperty);
        // Resolve the current theme on entry without adding a resource binding on every hover.
        row.PointerEntered += (_, _) => row.Background = row.TryFindResource(K.Hover, row.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush : Palette.Solid(Palette.Fade(Palette.Slate, 0.12));
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) { onClick(); e.Handled = true; } };
        row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { onClick(); e.Handled = true; } };
        return row.Tip(tip);
    }
}

/// <summary>A segmented selector whose highlight glides to the chosen segment.</summary>
internal sealed class Segmented : Border
{
    private readonly Grid _grid = new();
    private readonly Border _pill = new() { CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, BoxShadow = BoxShadows.Parse("0 1 3 0 #22000000") };
    private readonly List<Border> _items = [];
    private bool _placed;
    public int Selected { get; private set; }
    public event Action<int>? Changed;

    public Segmented(IReadOnlyList<string> labels, int selected = 0, IReadOnlyList<TablerIconKind>? icons = null, bool stretch = false,
        double fontSize = 11.5, bool fitLabels = false)
    {
        ArgumentOutOfRangeException.ThrowIfZero(labels.Count);
        Selected = Math.Clamp(selected, 0, labels.Count - 1);
        ClipToBounds = true;
        Padding = new Thickness(3); CornerRadius = new CornerRadius(10);
        this.Bind(BackgroundProperty, K.Inset);
        _pill.Bind(BackgroundProperty, K.Popup);
        var layer = new Panel();
        layer.Children.Add(_pill); layer.Children.Add(_grid);
        Child = layer;
        var minWidth = labels.Max(s => s.Sum(c => c < 128 ? 0.6 : 1d)) * fontSize + 7;
        var widths = fitLabels && stretch && icons?.Count == labels.Count ? new double[labels.Count] : null;
        var minimum = widths is null ? labels.Count * minWidth : 0;
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            _grid.ColumnDefinitions.Add(new ColumnDefinition(stretch ? GridLength.Star : GridLength.Auto));
            var label = Kit.Text(labels[i], fontSize, K.Ink, FontWeight.Medium);
            if (widths is not null)
            {
                // Measuring the detached TextBlock would cache its fallback ink before the theme is available.
                var text = new FormattedText(labels[i], System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(label.FontFamily, label.FontStyle, label.FontWeight), fontSize, Brushes.Black);
                widths[i] = Math.Max(32, Math.Ceiling(text.Width) + 12);
                minimum += widths[i];
            }
            Control content = label;
            if (icons is not null && i < icons.Count)
            {
                var glyph = Kit.Icon(icons[i], 15, K.Ink);
                glyph.IsVisible = false;
                content = new Panel { Children = { glyph, label }, MinHeight = 16 };
                _grid.SizeChanged += (_, e) =>
                {
                    var compact = stretch && e.NewSize.Width < minimum;
                    if (widths is not null)
                        _grid.ColumnDefinitions[index].Width = compact ? GridLength.Star : new GridLength(widths[index], GridUnitType.Star);
                    glyph.IsVisible = compact;
                    label.IsVisible = !compact;
                    content.Tip(compact ? labels[index] : null);
                };
            }
            else if (stretch) content = new Viewbox { Child = label, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform };
            content.HorizontalAlignment = HorizontalAlignment.Center;
            var item = new Border { Child = content, Padding = new Thickness(stretch ? 4 : 10, 4), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Focusable = true, CornerRadius = new CornerRadius(7) };
            item.Smooth(OpacityProperty);
            AutomationProperties.SetName(item, labels[i]);
            item.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(item).Properties.IsLeftButtonPressed) return;
                Select(index);
                e.Handled = true;
            };
            item.KeyDown += (_, e) =>
            {
                var next = e.Key switch
                {
                    Key.Enter or Key.Space => index,
                    Key.Left or Key.Up => (index + _items.Count - 1) % _items.Count,
                    Key.Right or Key.Down => (index + 1) % _items.Count,
                    Key.Home => 0, Key.End => _items.Count - 1, _ => -1
                };
                if (next < 0 || e.KeyModifiers != KeyModifiers.None) return;
                Select(next);
                _items[next].Focus(NavigationMethod.Directional);
                e.Handled = true;
            };
            _items.Add(item);
            _grid.Children.Add(item.At(i));
        }
        _grid.SizeChanged += (_, _) => Place(false);
        _grid.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => Place(false), DispatcherPriority.Loaded);
        foreach (var item in _items) item.SizeChanged += (_, _) => Place(false);
        Paint();
    }

    public void Select(int index, bool notify = true)
    {
        if (index < 0 || index >= _items.Count || index == Selected) return;
        Selected = index;
        Paint(); Place(true);
        if (notify) Changed?.Invoke(index);
    }

    private void Paint()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            _items[i].Opacity = i == Selected ? 1 : 0.74;
            _items[i].IsTabStop = i == Selected;
            AutomationProperties.SetHelpText(_items[i], i == Selected ? Core.Tr.Of("已选中", "Selected") : string.Empty);
        }
    }

    private void Place(bool animate)
    {
        if (_items.Count == 0) return;
        var bounds = _items[Selected].Bounds;
        if (bounds.Width <= 0) return;
        var transform = TransformOperations.Parse($"translateX({bounds.X.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
        if (_placed && !animate && Math.Abs(_pill.Width - bounds.Width) < 0.5 && Math.Abs(_pill.Height - bounds.Height) < 0.5 && _pill.RenderTransform is TransformOperations current && current.Value == transform.Value) return;
        if (!_placed || !Anim.Enabled) _pill.Transitions = null;
        else if (animate)
            _pill.Transitions =
            [
                new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(Anim.Standard), Easing = Anim.Spring },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Anim.Standard + 40), Easing = Anim.Spring }
            ];
        _pill.Width = bounds.Width; _pill.Height = bounds.Height;
        _pill.RenderTransform = transform;
        _placed = true;
    }
}

/// <summary>A header that opens a lazily built body with a height animation.</summary>
internal sealed class Disclosure
{
    private readonly Border _body = new() { IsVisible = false };
    private readonly TablerIcon _chevron = Kit.Icon(TablerIconKind.ChevronRight, 13);
    private readonly Func<Control> _build;
    private bool _built;
    public StackPanel Root { get; }
    public Border Header { get; }
    public bool IsOpen { get; private set; }
    public event Action<bool>? Toggled;

    public Disclosure(Control header, Func<Control> build, bool open = false, double indent = 0)
    {
        _build = build;
        _chevron.RenderTransformOrigin = RelativePoint.Center;
        _chevron.RenderTransform = TransformOperations.Parse("rotate(0deg)");
        if (Anim.Enabled) _chevron.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Anim.Standard), Easing = Anim.Spring }];
        Header = Kit.Clickable(Kit.Cols("Auto,*", 6, _chevron, header), Toggle, 6);
        _body.Margin = new Thickness(indent, 0, 0, 0);
        Root = Kit.Col(0, Header, _body);
        if (open) Set(true, false);
    }

    public void Toggle() => Set(!IsOpen, true);

    public void Set(bool open, bool animate)
    {
        if (open == IsOpen) return;
        IsOpen = open;
        if (open && !_built) { _body.Child = _build(); _built = true; }
        _chevron.RenderTransform = TransformOperations.Parse(open ? "rotate(90deg)" : "rotate(0deg)");
        if (animate) Anim.Reveal(_body, open); else _body.IsVisible = open;
        Toggled?.Invoke(open);
    }

    /// <summary>Drops the built body so the next opening reflects new data.</summary>
    public void Invalidate()
    {
        if (!_built) return;
        if (IsOpen) _body.Child = _build(); else { _body.Child = null; _built = false; }
    }
}
