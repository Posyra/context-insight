using System.Collections.Immutable;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Ui.Charts;

internal sealed record TimelineBar(string Label, Mix Value, double? Curve, ImmutableArray<EventKind> Flags, int Group);

/// <summary>
/// Stacked category bars per request or turn. Total mode stacks the whole prompt; delta mode draws growth above the
/// baseline and reclaimed tokens below it. A curve on the right axis, event flags and a turn ruler share the same columns.
/// </summary>
internal sealed class TimelineChart : ChartBase
{
    private const double MinSlot = 9;
    private TimelineBar[] _bars = [];
    private Mix[] _from = [];
    private double _scaleFrom, _scale, _negFrom, _neg, _scroll;
    private bool _stagger = true, _follow = true, _delta;
    private int _hover = -1, _selected = -1;
    private Point? _pressed; private double _pressedScroll; private bool _dragging;

    public bool Compact { get; init; }
    public bool FitAll { get; set; }
    public Func<double, string>? CurveFormat { get; set; }
    public Func<int, string?>? TipOf { get; set; }
    public int Selected => _selected;
    public event Action<int>? Picked;
    public event Action<int>? Hovering;

    public TimelineChart() { ClipToBounds = true; Cursor = new Cursor(StandardCursorType.Hand); }

    public void Set(IReadOnlyList<TimelineBar> bars, bool delta, bool reset = false)
    {
        var restart = reset || _bars.Length == 0 || delta != _delta;
        var shown = restart ? [] : Enumerable.Range(0, _bars.Length).Select(Shown).ToArray();
        var currentScale = Anim.Lerp(_scaleFrom, _scale, T); var currentNeg = Anim.Lerp(_negFrom, _neg, T);
        _bars = [.. bars]; _delta = delta;
        _from = [.. _bars.Select((_, i) => i < shown.Length ? shown[i] : Mix.Zero)];
        double pos = 1, neg = 0;
        foreach (var bar in _bars)
        {
            double p = 0, n = 0;
            foreach (var c in Cats.All) { var v = bar.Value[c]; if (v >= 0) p += v; else n -= v; }
            pos = Math.Max(pos, p); neg = Math.Max(neg, n);
        }
        _scale = pos; _neg = delta ? neg : 0;
        _scaleFrom = restart ? pos : currentScale; _negFrom = restart ? _neg : currentNeg;
        _stagger = restart;
        if (_selected >= _bars.Length) _selected = -1;
        if (_follow) _scroll = double.MaxValue;
        Play(restart ? Anim.Chart + 160 : Anim.Gentle);
    }

    public void Select(int index, bool reveal = true)
    {
        _selected = index >= 0 && index < _bars.Length ? index : -1;
        if (reveal && _selected >= 0)
        {
            var (plot, slot, max) = Layout();
            var x = _selected * slot;
            if (x < _scroll) _scroll = x; else if (x + slot > _scroll + plot.Width) _scroll = x + slot - plot.Width;
            _scroll = Math.Clamp(_scroll, 0, max);
            _follow = _scroll >= max - 1;
        }
        InvalidateVisual();
    }

    protected override void Appeared() { _from = new Mix[_bars.Length]; _stagger = true; Play(Anim.Chart + 160); }

    private Mix Shown(int i)
    {
        var to = _bars[i].Value; var from = i < _from.Length ? _from[i] : Mix.Zero;
        var t = T;
        if (_stagger && _bars.Length > 1) t = Math.Clamp(T * 1.7 - 0.7 * i / (_bars.Length - 1), 0, 1);
        if (t >= 1) return to;
        var values = new long[Cats.Count];
        foreach (var c in Cats.All) values[(int)c] = (long)Math.Round(Anim.Lerp(from[c], to[c], t));
        return Mix.From(values);
    }

    private bool HasCurve => !Compact && _bars.Any(b => b.Curve.HasValue);
    private bool HasFlags => !Compact && _bars.Any(b => !b.Flags.IsDefaultOrEmpty);

    private (Rect Plot, double Slot, double MaxScroll) Layout()
    {
        double left = Compact ? 0 : 40, right = Compact ? 0 : HasCurve ? 42 : 6, top = Compact ? 2 : HasFlags ? 21 : 8, bottom = Compact ? 0 : 17;
        var plot = new Rect(left, top, Math.Max(1, Bounds.Width - left - right), Math.Max(1, Bounds.Height - top - bottom));
        var n = Math.Max(1, _bars.Length);
        var slot = FitAll || Compact ? plot.Width / n : Math.Max(plot.Width / n, MinSlot);
        if (!FitAll && !Compact) slot = Math.Min(slot, 34);
        return (plot, slot, Math.Max(0, slot * n - plot.Width));
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_bars.Length == 0 || Bounds.Width < 20) return;
        var (plot, slot, maxScroll) = Layout();
        _scroll = Math.Clamp(_scroll, 0, maxScroll);
        var scale = Math.Max(1, Anim.Lerp(_scaleFrom, _scale, T));
        var neg = Anim.Lerp(_negFrom, _neg, T);
        var unit = plot.Height / (scale + neg);
        var baseline = plot.Top + scale * unit;
        var gap = slot > 16 ? 3 : slot > 7 ? 2 : slot > 3 ? 1 : 0;
        var width = Math.Max(1, slot - gap);
        var offset = slot * _bars.Length < plot.Width && !Compact ? 0 : -_scroll;
        double X(int i) => plot.X + offset + i * slot + (slot - width) / 2;

        if (!Compact)
        {
            var grid = new Pen(Palette.Solid(Palette.Fade(Line, 0.7)), 1, new DashStyle([3, 3], 0));
            for (var k = 0; k <= 4; k++)
            {
                var value = scale * k / 4;
                var y = Math.Round(baseline - value * unit) + 0.5;
                if (k > 0) context.DrawLine(grid, new Point(plot.X, y), new Point(plot.Right, y));
                var text = Label((_delta && k > 0 ? "+" : string.Empty) + Fmt.Tokens((long)value, true), 9.5, Dim);
                context.DrawText(text, new Point(plot.X - text.Width - 5, y - text.Height / 2));
            }
            context.DrawLine(new Pen(Palette.Solid(Line), 1), new Point(plot.X, Math.Round(baseline) + 0.5), new Point(plot.Right, Math.Round(baseline) + 0.5));
        }

        using (context.PushClip(new Rect(plot.X, 0, plot.Width, Bounds.Height)))
        {
            for (var i = 0; i < _bars.Length; i++)
            {
                var x = X(i);
                if (x + width < plot.X || x > plot.Right) continue;
                if (i == _selected || i == _hover)
                    context.FillRectangle(Palette.Solid(Palette.Fade(Accent, i == _selected ? 0.16 : 0.08)), new Rect(x - gap / 2d, plot.Top, slot, plot.Height), 4);
                var mix = Shown(i);
                double up = baseline, down = baseline;
                foreach (var c in Cats.All)
                {
                    var v = mix[c];
                    if (v == 0) continue;
                    var h = Math.Abs(v) * unit;
                    var brush = Palette.Brush(c);
                    if (v > 0) { up -= h; context.FillRectangle(brush, new Rect(x, up, width, h + 0.4)); }
                    else { context.FillRectangle(brush, new Rect(x, down, width, h), 0); down += h; }
                }
                if (i == _selected && !Compact)
                    context.DrawRectangle(null, new Pen(Palette.Solid(Accent), 1.5), new Rect(x - 1, up - 1, width + 2, Math.Max(2, down - up + 2)), 2, 2);
            }

            if (HasCurve) DrawCurve(context, plot, X, width);
            if (HasFlags) DrawFlags(context, plot, X, width, baseline);
            if (!Compact) DrawRuler(context, plot, X, width, slot);
        }

        if (HasCurve) DrawCurveAxis(context, plot);
        if (maxScroll > 0 && !Compact)
        {
            var track = plot.Width; var thumb = Math.Max(18, track * plot.Width / (plot.Width + maxScroll));
            var tx = plot.X + (track - thumb) * (_scroll / maxScroll);
            context.FillRectangle(Palette.Solid(Palette.Fade(Dim, 0.45)), new Rect(tx, Bounds.Height - 2.5, thumb, 2.5), 1.25f);
        }
    }

    private void DrawCurve(DrawingContext context, Rect plot, Func<int, double> x, double width)
    {
        var max = _bars.Max(b => b.Curve ?? 0);
        if (max <= 0) return;
        var points = new List<Point>();
        for (var i = 0; i < _bars.Length; i++)
            if (_bars[i].Curve is { } value) points.Add(new Point(x(i) + width / 2, plot.Bottom - Math.Min(1, value / max) * (plot.Height - 4) - 1));
        if (points.Count == 0) return;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(points[0], false);
            for (var i = 1; i < points.Count; i++)
            {
                var mid = (points[i - 1].X + points[i].X) / 2;
                g.CubicBezierTo(new Point(mid, points[i - 1].Y), new Point(mid, points[i].Y), points[i]);
            }
            g.EndFigure(false);
        }
        var reveal = plot.X + plot.Width * (_stagger ? T : 1);
        using (context.PushClip(new Rect(0, 0, reveal, Bounds.Height)))
        {
            context.DrawGeometry(null, new Pen(Palette.Solid(Palette.Fade(C(K.Window, Colors.White, Color.FromRgb(28, 28, 32)), 0.9)), 3.5), geometry);
            context.DrawGeometry(null, new Pen(Palette.Solid(Dim), 1.6), geometry);
            if (points.Count <= 60) foreach (var p in points) context.DrawEllipse(Palette.Solid(Dim), null, p, 1.8, 1.8);
        }
    }

    private void DrawCurveAxis(DrawingContext context, Rect plot)
    {
        var max = _bars.Max(b => b.Curve ?? 0);
        if (max <= 0) return;
        for (var k = 1; k <= 4; k++)
        {
            var text = Label(CurveFormat?.Invoke(max * k / 4) ?? (max * k / 4).ToString("0.#"), 9.5, Dim);
            context.DrawText(text, new Point(plot.Right + 5, plot.Bottom - (plot.Height - 4) * k / 4 - 1 - text.Height / 2));
        }
    }

    private void DrawFlags(DrawingContext context, Rect plot, Func<int, double> x, double width, double baseline)
    {
        for (var i = 0; i < _bars.Length; i++)
        {
            var flags = _bars[i].Flags;
            if (flags.IsDefaultOrEmpty) continue;
            var cx = Math.Round(x(i) + width / 2) + 0.5;
            if (cx < plot.X - 8 || cx > plot.Right + 8) continue;
            var color = Palette.Of(flags[0]);
            context.DrawLine(new Pen(Palette.Solid(Palette.Fade(color, 0.85)), 1, new DashStyle([2, 2.5], 0)), new Point(cx, 15), new Point(cx, baseline));
            var box = new Rect(cx - 6.5, 2, 13, 13);
            context.DrawRectangle(Palette.Solid(Palette.Fade(color, 0.18)), new Pen(Palette.Solid(color), 1.2), box, 4, 4);
            if (flags.Length > 1)
            {
                var count = Label(flags.Length.ToString(), 8.5, color, FontWeight.Bold);
                context.DrawText(count, new Point(cx - count.Width / 2, 8.5 - count.Height / 2));
            }
            else context.DrawEllipse(Palette.Solid(color), null, new Point(cx, 8.5), 2.2, 2.2);
        }
    }

    private void DrawRuler(DrawingContext context, Rect plot, Func<int, double> x, double width, double slot)
    {
        var start = 0;
        for (var i = 1; i <= _bars.Length; i++)
        {
            if (i < _bars.Length && _bars[i].Group == _bars[start].Group) continue;
            var left = x(start); var right = x(i - 1) + width;
            var rect = new Rect(left, plot.Bottom + 5, Math.Max(2, right - left), 9);
            if (rect.Right >= plot.X && rect.X <= plot.Right)
            {
                context.FillRectangle(Palette.Solid(Palette.Fade(Line, _bars[start].Group % 2 == 0 ? 0.75 : 0.4)), rect, 3);
                var text = Label((_bars[start].Group + 1).ToString(), 8, Dim, FontWeight.Medium);
                if (rect.Width >= text.Width + 4) context.DrawText(text, new Point(rect.Center.X - text.Width / 2, rect.Center.Y - text.Height / 2));
            }
            start = i;
        }
    }

    private int IndexAt(Point p)
    {
        var (plot, slot, _) = Layout();
        if (_bars.Length == 0 || p.X < plot.X || p.X > plot.Right) return -1;
        var offset = slot * _bars.Length < plot.Width && !Compact ? 0 : -_scroll;
        var index = (int)Math.Floor((p.X - plot.X - offset) / slot);
        return index >= 0 && index < _bars.Length ? index : -1;
    }

    protected override void Hover(Point? at)
    {
        var hit = at is { } p && !_dragging ? IndexAt(p) : -1;
        if (hit != _hover) { _hover = hit; InvalidateVisual(); Hovering?.Invoke(hit); }
        Tip(hit >= 0 ? TipOf?.Invoke(hit) ?? _bars[hit].Label : null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _pressed = e.GetPosition(this); _pressedScroll = _scroll; _dragging = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pressed is { } origin)
        {
            var dx = e.GetPosition(this).X - origin.X;
            if (!_dragging && Math.Abs(dx) > 4) _dragging = true;
            if (_dragging)
            {
                var (_, _, max) = Layout();
                _scroll = Math.Clamp(_pressedScroll - dx, 0, max);
                _follow = _scroll >= max - 1;
                InvalidateVisual();
            }
        }
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        var wasDragging = _dragging;
        _pressed = null; _dragging = false;
        if (wasDragging || e.InitialPressMouseButton != MouseButton.Left) return;
        var hit = IndexAt(e.GetPosition(this));
        if (hit < 0) return;
        _selected = hit;
        InvalidateVisual();
        Picked?.Invoke(hit);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var (_, slot, max) = Layout();
        if (max <= 0) return;
        var delta = Math.Abs(e.Delta.X) > 0.01 ? e.Delta.X : e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e.Delta.Y : 0;
        if (delta == 0) return;
        _scroll = Math.Clamp(_scroll - delta * Math.Max(slot * 3, 40), 0, max);
        _follow = _scroll >= max - 1;
        InvalidateVisual();
        e.Handled = true;
    }
}