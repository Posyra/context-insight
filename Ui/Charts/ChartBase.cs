using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Posyra.ContextInsight.Ui.Charts;

/// <summary>Shared plumbing for drawn charts: theme colours, one eased transition clock, hover and tooltips.</summary>
internal abstract class ChartBase : Control
{
    private IDisposable? _run;
    private Dictionary<string, Color>? _colors;
    private string? _tip;
    public bool InspectOnPause { get; init; }
    private DispatcherTimer? _inspect;
    private ScrollViewer? _viewport;
    private Point _at;

    /// <summary>Eased progress of the current transition, 1 when settled.</summary>
    protected double T { get; private set; } = 1;

    protected Color C(string key, Color light, Color dark)
    {
        _colors ??= [];
        if (!_colors.TryGetValue(key, out var color)) _colors[key] = color = Res.Color(this, key, ActualThemeVariant == ThemeVariant.Dark ? dark : light);
        return color;
    }

    protected Color Ink => C(K.Ink, Color.FromRgb(16, 16, 20), Color.FromRgb(240, 240, 242));
    protected Color Dim => C(K.Muted, Color.FromRgb(104, 100, 109), Color.FromRgb(160, 160, 168));
    protected Color Line => C(K.Line, Color.FromRgb(217, 213, 204), Color.FromRgb(58, 58, 64));
    protected Color Accent => C(K.Accent, Palette.Blue, Palette.Blue);

    protected FormattedText Label(string text, double size, Color color, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, weight), size, Palette.Solid(color));

    protected void Play(double milliseconds = Anim.Chart)
    {
        _run?.Dispose();
        T = 0;
        _run = Anim.Run(this, milliseconds, t => { T = t; InvalidateVisual(); }, ease: Anim.EaseOutQuint);
    }

    protected void Tip(string? text)
    {
        if (_tip == text) return;
        _tip = text;
        ToolTip.SetTip(this, text);
        ToolTip.SetIsOpen(this, text is not null);
    }

    protected virtual void Hover(Point? at) { }
    protected virtual void Appeared() => Play();

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (!InspectOnPause) { Hover(at); return; }
        if (_viewport is null && this.FindAncestorOfType<ScrollViewer>() is { } scroll)
        {
            _viewport = scroll;
            scroll.ScrollChanged += Scrolled;
        }
        // One dwell timer for the chart under the pointer. Inspect adjacent points
        // immediately once open. Scrolling cancels the inspection, even without motion.
        if (_tip is not null) { Hover(at); return; }
        if (_inspect is null)
        {
            _inspect = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _inspect.Tick += Inspect;
        }
        if (_inspect.IsEnabled && Math.Abs(at.X - _at.X) < 3 && Math.Abs(at.Y - _at.Y) < 3) return;
        _at = at;
        _inspect.Stop();
        _inspect.Start();
    }

    private void Inspect(object? sender, EventArgs e)
    {
        _inspect?.Stop();
        if (IsPointerOver && IsEffectivelyVisible && this.IsAttachedToVisualTree()) Hover(_at);
    }

    private void Scrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta != default) EndInspection();
    }

    private void EndInspection()
    {
        _inspect?.Stop();
        if (_viewport is not null) { _viewport.ScrollChanged -= Scrolled; _viewport = null; }
        Hover(null);
        Tip(null);
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); EndInspection(); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += ThemeChanged;
        ((IResourceHost)this).ResourcesChanged += ResourcesChangedInHost;
        ToolTip.SetServiceEnabled(this, false);
        ToolTip.SetShowDelay(this, 60);
        Appeared();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_viewport is not null || _inspect is not null) EndInspection();
        else Tip(null);
        _colors = null;
        base.OnDetachedFromVisualTree(e);
        ActualThemeVariantChanged -= ThemeChanged;
        ((IResourceHost)this).ResourcesChanged -= ResourcesChangedInHost;
        _run?.Dispose(); _run = null; T = 1; _tip = null;
    }

    private void ThemeChanged(object? sender, EventArgs e) { _colors = null; InvalidateVisual(); }
    private void ResourcesChangedInHost(object? sender, ResourcesChangedEventArgs e)
    {
        if (_colors is null) return;
        _colors = null;
        InvalidateVisual();
    }
}

/// <summary>A ring of proportional slices with a figure in the middle. Slices sweep in and morph between readings.</summary>
internal sealed class DonutChart : ChartBase
{
    public readonly record struct Slice(string Label, double Value, Color Color, string? Tip = null);
    private Slice[] _slices = [];
    private double[] _from = [], _to = [];
    private string _center = string.Empty, _caption = string.Empty;
    private int _hover = -1;
    public double Thickness { get; set; } = 0.15;

    public bool AnimateOnAttach { get; init; } = true;
    private DrawingGroup? _drawing;
    private (Size Size, double Stroke, int Hover, Color Ink, Color Dim, Color Line, FontFamily Family) _style;

    public DonutChart(double size = 96) { Width = Height = size; }

    public void Set(IReadOnlyList<Slice> slices, string center, string caption)
    {
        var to = slices.Select(s => double.IsFinite(s.Value) ? Math.Max(0, s.Value) : 0).ToArray();
        var same = to.Length == _to.Length && to.AsSpan().SequenceEqual(_to) && slices.Select(s => s.Color).SequenceEqual(_slices.Select(s => s.Color));
        _drawing = null;
        _center = center; _caption = caption;
        if (_hover >= slices.Count) { _hover = -1; Tip(null); }
        if (same) { _slices = [.. slices]; InvalidateVisual(); return; }
        var shown = Shown();
        _from = [.. to.Select((_, i) => i < shown.Length && i < _slices.Length && _slices[i].Label == slices[i].Label ? shown[i] : 0)];
        _to = to; _slices = [.. slices];
        Play();
    }

    private double[] Shown() => [.. _to.Select((v, i) => Anim.Lerp(i < _from.Length ? _from[i] : 0, v, T))];

    protected override void Appeared()
    {
        if (!AnimateOnAttach) return;
        _from = new double[_to.Length];
        Play(Anim.Chart + 120);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _drawing = null;
        _hover = -1;
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        if (T < 1) { Paint(context); return; }
        // Reuse glyph runs and arc geometry, never device pixels. Both the 1x
        // and Retina compositors can draw the same settled ring without blurring.
        var style = (Bounds.Size, Thickness, _hover, Ink, Dim, Line, TextElement.GetFontFamily(this));
        if (_drawing is null || _style != style)
        {
            var next = new DrawingGroup();
            using (var target = next.Open()) Paint(target);
            _drawing = next;
            _style = style;
        }
        _drawing.Draw(context);
    }

    private void Paint(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 10) return;
        var stroke = Math.Clamp(size * Thickness, 5, 18);
        var radius = (size - stroke) / 2 - 1.5;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.DrawEllipse(null, new Pen(Palette.Solid(Palette.Fade(Line, 0.55)), stroke), center, radius, radius);

        var values = T >= 1 ? _to : Shown();
        var total = values.Sum();
        if (total > 0)
        {
            var sweepAll = Math.Tau * (_from.Sum() <= 0 ? T : 1);
            var active = values.Count(v => v > 0);
            var gap = active > 1 ? Math.Min(0.05, 2.2 / radius) : 0;
            var cursor = -Math.PI / 2;
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] <= 0) continue;
                var angle = sweepAll * values[i] / total;
                var pen = new Pen(Palette.Solid(_hover < 0 || _hover == i ? _slices[i].Color : Palette.Fade(_slices[i].Color, 0.45)), stroke + (_hover == i ? 2.5 : 0));
                if (active == 1 && angle > Math.Tau - 0.001) context.DrawEllipse(null, pen, center, radius, radius);
                else if (angle > 0)
                {
                    var margin = Math.Min(gap, angle * 0.2) / 2;
                    var a0 = cursor + margin; var a1 = cursor + angle - margin;
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(At(a0), false);
                        g.ArcTo(At(a1), new Size(radius, radius), 0, a1 - a0 > Math.PI, SweepDirection.Clockwise);
                        g.EndFigure(false);
                    }
                    context.DrawGeometry(null, pen, geometry);
                }
                cursor += angle;
            }
        }

        var big = Label(_center, Math.Clamp(size * 0.165, 10.5, 22), Ink, FontWeight.SemiBold);
        var inner = (radius - stroke / 2) * 2 - 6;
        if (big.Width > inner && inner > 10) big = Label(_center, Math.Max(9, Math.Clamp(size * 0.165, 10.5, 22) * inner / big.Width), Ink, FontWeight.SemiBold);
        var small = Label(_caption, Math.Clamp(size * 0.09, 8.5, 11), Dim);
        var block = big.Height + (_caption.Length > 0 ? small.Height - 1 : 0);
        context.DrawText(big, new Point(center.X - big.Width / 2, center.Y - block / 2));
        if (_caption.Length > 0) context.DrawText(small, new Point(center.X - small.Width / 2, center.Y - block / 2 + big.Height - 1));

        Point At(double a) => new(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a));
    }

    protected override void Hover(Point? at)
    {
        var hit = -1;
        if (at is { } p && _to.Sum() is > 0 and var total)
        {
            var size = Math.Min(Bounds.Width, Bounds.Height);
            var stroke = Math.Clamp(size * Thickness, 5, 18);
            var radius = (size - stroke) / 2 - 1.5;
            double dx = p.X - Bounds.Width / 2, dy = p.Y - Bounds.Height / 2;
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance >= radius - stroke && distance <= radius + stroke)
            {
                var angle = (Math.Atan2(dy, dx) + Math.PI / 2 + Math.Tau) % Math.Tau;
                double cursor = 0;
                for (var i = 0; i < _to.Length; i++)
                {
                    cursor += Math.Tau * _to[i] / total;
                    if (angle <= cursor && _to[i] > 0) { hit = i; break; }
                }
            }
        }
        if (hit != _hover) { _hover = hit; InvalidateVisual(); }
        Tip(hit >= 0 ? _slices[hit].Tip ?? $"{_slices[hit].Label}\n{Fmt.Percent(_to[hit] / _to.Sum())}" : null);
    }
}

/// <summary>A horizontal stacked bar. With a capacity it shows free room, a hatched reserve and a threshold tick.</summary>
internal sealed class StackBar : ChartBase
{
    public readonly record struct Part(string Label, double Value, Color Color, string? Tip = null);
    private Part[] _parts = [];
    private double[] _from = [], _to = [];
    private double _capacityFrom, _capacity, _reserve = -1, _marker = -1;
    private int _hover = -1;
    public double BarHeight { get; }

    public StackBar(double height = 10) { BarHeight = height; Height = height + 4; }

    public void Set(IReadOnlyList<Part> parts, double capacity = 0, double reserveFrom = -1, double marker = -1)
    {
        var to = parts.Select(p => double.IsFinite(p.Value) ? Math.Max(0, p.Value) : 0).ToArray();
        var cap = capacity > 0 ? Math.Max(capacity, to.Sum()) : to.Sum();
        _reserve = reserveFrom; _marker = marker;
        if (_hover >= parts.Count) { _hover = -1; Tip(null); }
        if (to.Length == _to.Length && to.AsSpan().SequenceEqual(_to) && Math.Abs(cap - _capacity) < 0.5) { _parts = [.. parts]; InvalidateVisual(); return; }
        var shown = Shown();
        var old = _parts;
        _from = [.. to.Select((_, i) => { var j = Array.FindIndex(old, p => p.Label == parts[i].Label); return j >= 0 && j < shown.Length ? shown[j] : 0; })];
        _capacityFrom = _capacity > 0 ? Anim.Lerp(_capacityFrom, _capacity, T) : cap;
        _to = to; _capacity = cap; _parts = [.. parts];
        Play();
    }

    private double[] Shown() => [.. _to.Select((v, i) => Anim.Lerp(i < _from.Length ? _from[i] : 0, v, T))];
    protected override void Appeared() { _from = new double[_to.Length]; _capacityFrom = _capacity; Play(); }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width; var h = BarHeight; var y = (Bounds.Height - h) / 2;
        if (w < 4) return;
        var rect = new Rect(0, y, w, h);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var capacity = Anim.Lerp(_capacityFrom, _capacity, T);
        using (context.PushClip(new RoundedRect(rect, h / 2)))
        {
            context.FillRectangle(Palette.Solid(Palette.Fade(Line, 0.5)), rect);
            if (capacity > 0)
            {
                var values = Shown();
                double x = 0;
                for (var i = 0; i < values.Length; i++)
                {
                    var width = w * values[i] / capacity;
                    if (width <= 0) continue;
                    var color = _hover < 0 || _hover == i ? _parts[i].Color : Palette.Fade(_parts[i].Color, 0.5);
                    context.FillRectangle(Palette.Solid(color), new Rect(x, y, Math.Max(0.6, width - (width > 3 ? 1 : 0)), h));
                    x += width;
                }
                if (_reserve is >= 0 and < 1)
                {
                    var start = Math.Max(x, w * _reserve);
                    var zone = new Rect(start, y, Math.Max(0, w - start), h);
                    var warn = C(K.Warning, Palette.Amber, Palette.Amber);
                    context.FillRectangle(Palette.Solid(Palette.Fade(warn, 0.12)), zone);
                    var pen = new Pen(Palette.Solid(Palette.Fade(warn, 0.55)), 1);
                    using (context.PushClip(zone))
                        for (var s = start - h; s < w + h; s += 5) context.DrawLine(pen, new Point(s, y + h), new Point(s + h, y));
                }
            }
        }
        if (_marker is > 0 and < 1)
        {
            var mx = Math.Round(w * _marker);
            context.DrawLine(new Pen(Palette.Solid(Ink), 1.5), new Point(mx, y - 2), new Point(mx, y + h + 2));
        }
    }

    protected override void Hover(Point? at)
    {
        var hit = -1;
        if (at is { } p && _capacity > 0)
        {
            double x = 0;
            for (var i = 0; i < _to.Length; i++)
            {
                var width = Bounds.Width * _to[i] / _capacity;
                if (p.X >= x && p.X < x + width) { hit = i; break; }
                x += width;
            }
        }
        if (hit != _hover) { _hover = hit; InvalidateVisual(); }
        Tip(hit >= 0 ? _parts[hit].Tip ?? $"{_parts[hit].Label}\n{Fmt.Tokens((long)_to[hit], false)}  ({Fmt.Percent(_to[hit] / _capacity)})" : null);
    }
}

/// <summary>A strip of coloured intervals along one time axis, revealed from left to right.</summary>
internal sealed class SpanStrip : ChartBase
{
    public readonly record struct Span(double Start, double End, Color Color);
    private Span[] _spans = [];
    private double _total;

    public SpanStrip(double height = 8) { Height = height; }

    public void Set(IReadOnlyList<Span> spans, double total)
    {
        var changed = spans.Count != _spans.Length || Math.Abs(total - _total) > 0.001;
        _spans = [.. spans]; _total = total;
        if (changed && _spans.Length > 0 && T >= 1 && Bounds.Width <= 0) Play(); else InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width; var h = Bounds.Height;
        if (w < 4) return;
        var rect = new Rect(0, 0, w, h);
        using (context.PushClip(new RoundedRect(rect, h / 2)))
        {
            context.FillRectangle(Palette.Solid(Palette.Fade(Line, 0.5)), rect);
            if (_total <= 0) return;
            using (context.PushClip(new Rect(0, 0, w * T, h)))
                foreach (var span in _spans)
                {
                    var x = w * span.Start / _total;
                    context.FillRectangle(Palette.Solid(span.Color), new Rect(x, 0, Math.Max(0.8, w * (span.End - span.Start) / _total), h));
                }
        }
    }
}