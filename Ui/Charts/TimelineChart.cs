using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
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
    private TimelineColumn[] _columns = [];
    private readonly List<(double Center, int Index, int Count)> _markers = [];
    private int _stride;
    private double? _manualSlot;
    private double _curveMax;
    private bool _hasFlags;
    private bool HasCurve => !Compact && _curveMax > 0;
    private bool HasFlags => !Compact && _hasFlags;
    internal int DisplayColumnCount => _columns.Length;
    public bool Zoomed => _manualSlot.HasValue;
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

    public TimelineChart()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this, Tr.Of("上下文时间线", "Context timeline"));
    }

    public void Set(IReadOnlyList<TimelineBar> bars, bool delta, bool reset = false)
    {
        var restart = reset || _bars.Length == 0 || delta != _delta;
        var shown = restart ? [] : Enumerable.Range(0, _bars.Length).Select(Shown).ToArray();
        var currentScale = Anim.Lerp(_scaleFrom, _scale, T); var currentNeg = Anim.Lerp(_negFrom, _neg, T);
        _bars = bars as TimelineBar[] ?? [.. bars];
        _delta = delta;
        _stride = 0;
        _markers.Clear();
        _curveMax = 0;
        _hasFlags = false;
        _hover = -1;
        Tip(null);
        _from = [.. _bars.Select((_, i) => i < shown.Length ? shown[i] : Mix.Zero)];
        double pos = 1, neg = 0;
        foreach (var bar in _bars)
        {
            if (bar.Curve is > 0 and var value && double.IsFinite(value)) _curveMax = Math.Max(_curveMax, value);
            _hasFlags |= !bar.Flags.IsDefaultOrEmpty;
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
        AutomationProperties.SetHelpText(this, _selected >= 0 ? _bars[_selected].Label : string.Empty);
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

    private double Progress(int i) => _stagger && _bars.Length > 1 ? Math.Clamp(T * 1.7 - 0.7 * i / (_bars.Length - 1), 0, 1) : T;

    private Mix Shown(int i)
    {
        var to = _bars[i].Value; var from = i < _from.Length ? _from[i] : Mix.Zero;
        var t = Progress(i);
        if (t >= 1) return to;
        var values = new long[Cats.Count];
        foreach (var c in Cats.All) values[(int)c] = (long)Math.Round(Anim.Lerp(from[c], to[c], t));
        return Mix.From(values);
    }


    private (Rect Plot, double Slot, double MaxScroll) Layout()
    {
        double left = Compact ? 0 : 40, right = Compact ? 0 : HasCurve ? 42 : 6, top = Compact ? 2 : HasFlags ? 21 : 8, bottom = Compact ? 0 : 17;
        var plot = new Rect(left, top, Math.Max(1, Bounds.Width - left - right), Math.Max(1, Bounds.Height - top - bottom));
        var n = Math.Max(1, _bars.Length);
        var slot = FitAll || Compact ? plot.Width / n : Math.Max(plot.Width / n, MinSlot);
        if (!Compact && _manualSlot is { } zoomed) slot = Math.Max(plot.Width / n, zoomed);
        return (plot, slot, Math.Max(0, slot * n - plot.Width));
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_bars.Length == 0 || Bounds.Width < 20) return;
        var (plot, slot, maxScroll) = Layout();
        _scroll = _follow ? maxScroll : Math.Clamp(_scroll, 0, maxScroll);
        var stride = Math.Max(1, (int)Math.Ceiling(1 / slot));
        if (_stride != stride)
        {
            _stride = stride;
            _columns = TimelineColumn.Build(_bars, stride);
        }
        var step = slot * stride;
        var first = Math.Max(0, (int)(_scroll / step) - 1);
        var end = Math.Min(_columns.Length, (int)Math.Ceiling((_scroll + plot.Width) / step) + 1);
        var scale = Math.Max(1, Anim.Lerp(_scaleFrom, _scale, T));
        var neg = Anim.Lerp(_negFrom, _neg, T);
        var unit = plot.Height / (scale + neg);
        var baseline = plot.Top + scale * unit;
        var gap = step > 16 ? 3 : step > 7 ? 2 : step > 3 ? 1 : 0;
        var width = Math.Max(1, step - gap);
        double X(int i) => plot.X - _scroll + i * step + gap / 2d;

        if (!Compact)
        {
            var grid = new Pen(Palette.Solid(Palette.Fade(Line, 0.7)), 1, new DashStyle([3, 3], 0));
            var above = Math.Min(4, (int)(scale * unit / 22));
            var below = Math.Min(4, (int)(neg * unit / 22));
            for (var k = -below; k <= above; k++)
            {
                var value = k == 0 ? 0 : k > 0 ? scale * k / above : neg * k / below;
                var y = Math.Round(baseline - value * unit) + 0.5;
                if (k != 0) context.DrawLine(grid, new Point(plot.X, y), new Point(plot.Right, y));
                var sign = k < 0 ? "−" : _delta && k > 0 ? "+" : string.Empty;
                var text = Label(sign + Fmt.Tokens((long)Math.Abs(value), true), 9.5, Dim);
                context.DrawText(text, new Point(Math.Max(0, plot.X - text.Width - 5), y - text.Height / 2));
            }
            context.DrawLine(new Pen(Palette.Solid(Line), 1), new Point(plot.X, Math.Round(baseline) + 0.5), new Point(plot.Right, Math.Round(baseline) + 0.5));
        }

        using (context.PushClip(new Rect(plot.X, 0, plot.Width, Bounds.Height)))
        {
            for (var column = first; column < end; column++)
            {
                var range = _columns[column];
                var i = range.Contains(_selected) ? _selected : range.Representative;
                var x = X(column);
                if (x + width < plot.X || x > plot.Right) continue;
                if (i == _selected || i == _hover)
                    context.FillRectangle(Palette.Solid(Palette.Fade(Accent, i == _selected ? 0.16 : 0.08)), new Rect(x - gap / 2d, plot.Top, step, plot.Height), 4);
                var progress = Progress(i);
                var mix = _bars[i].Value;
                double up = baseline, down = baseline;
                foreach (var c in Cats.All)
                {
                    var v = progress >= 1 ? mix[c] : Anim.Lerp(_from[i][c], mix[c], progress);
                    if (v == 0) continue;
                    var h = Math.Abs(v) * unit;
                    var brush = Palette.Brush(c);
                    if (v > 0) { up -= h; context.FillRectangle(brush, new Rect(x, up, width, h + 0.4)); }
                    else { context.FillRectangle(brush, new Rect(x, down, width, h), 0); down += h; }
                }
                if (i == _selected && !Compact)
                    context.DrawRectangle(null, new Pen(Palette.Solid(Accent), 1.5), new Rect(x - 1, up - 1, width + 2, Math.Max(2, down - up + 2)), 2, 2);
            }

            if (HasCurve) DrawCurve(context, plot, X, width, first, end);
            if (HasFlags) DrawFlags(context, plot, X, width, baseline, first, end);
            if (!Compact) DrawRuler(context, plot, X, width, first, end);
        }

        if (HasCurve) DrawCurveAxis(context, plot);
        if (maxScroll > 0 && !Compact)
        {
            var track = plot.Width; var thumb = Math.Max(18, track * plot.Width / (plot.Width + maxScroll));
            var tx = plot.X + (track - thumb) * (_scroll / maxScroll);
            context.FillRectangle(Palette.Solid(Palette.Fade(Dim, 0.45)), new Rect(tx, Bounds.Height - 2.5, thumb, 2.5), 1.25f);
        }
    }

    private void DrawCurve(DrawingContext context, Rect plot, Func<int, double> x, double width, int first, int end)
    {
        var geometry = new StreamGeometry();
        var markers = end - first <= 60 ? new List<Point>(end - first) : null;
        using (var path = geometry.Open())
        {
            Point? previous = null;
            for (var i = first; i < end; i++)
            {
                var row = _columns[i];
                var value = _bars[row.Contains(_selected) ? _selected : row.Representative].Curve;
                if (value is null || !double.IsFinite(value.Value))
                {
                    if (previous.HasValue) path.EndFigure(false);
                    previous = null;
                    continue;
                }
                var point = new Point(x(i) + width / 2, plot.Bottom - Math.Clamp(value.Value / _curveMax, 0, 1) * (plot.Height - 4) - 1);
                markers?.Add(point);
                if (previous is { } last)
                {
                    var mid = (last.X + point.X) / 2;
                    path.CubicBezierTo(new(mid, last.Y), new(mid, point.Y), point);
                }
                else path.BeginFigure(point, false);
                previous = point;
            }
            if (previous.HasValue) path.EndFigure(false);
        }
        var reveal = plot.X + plot.Width * (_stagger ? T : 1);
        using (context.PushClip(new Rect(0, 0, reveal, Bounds.Height)))
        {
            context.DrawGeometry(null, new Pen(Palette.Solid(Palette.Fade(C(K.Window, Colors.White, Color.FromRgb(28, 28, 32)), 0.9)), 3.5), geometry);
            context.DrawGeometry(null, new Pen(Palette.Solid(Dim), 1.6), geometry);
            if (markers is not null) foreach (var p in markers) context.DrawEllipse(Palette.Solid(Dim), null, p, 1.8, 1.8);
        }
    }

    private void DrawCurveAxis(DrawingContext context, Rect plot)
    {
        var max = _curveMax;
        if (max <= 0) return;
        for (var k = 1; k <= 4; k++)
        {
            var text = Label(CurveFormat?.Invoke(max * k / 4) ?? (max * k / 4).ToString("0.#"), 9.5, Dim);
            context.DrawText(text, new Point(plot.Right + 5, plot.Bottom - (plot.Height - 4) * k / 4 - 1 - text.Height / 2));
        }
    }

    private void DrawFlags(DrawingContext context, Rect plot, Func<int, double> x, double width, double baseline, int first, int end)
    {
        _markers.Clear();
        if (plot.Width < 20) return;
        for (var i = first; i < end; i++)
        {
            var column = _columns[i];
            if (column.FirstFlag < 0) continue;
            var center = x(i) + width / 2;
            if (center < plot.X || center > plot.Right) continue;
            center = Math.Clamp(center, plot.X + 9, plot.Right - 9);
            if (_markers.Count > 0 && center - _markers[^1].Center < 20)
            {
                var last = _markers[^1];
                _markers[^1] = (last.Center, last.Index, last.Count + column.Flags);
            }
            else _markers.Add((center, column.FirstFlag, column.Flags));
        }
        foreach (var (cx, index, total) in _markers)
        {
            var color = Palette.Of(_bars[index].Flags[0]);
            context.DrawLine(new Pen(Palette.Solid(Palette.Fade(color, 0.68)), 1, new DashStyle([2, 2.5], 0)), new Point(cx, 15), new Point(cx, baseline));
            var box = new Rect(cx - 8, 2, 16, 13);
            context.DrawRectangle(Palette.Solid(Palette.Fade(color, 0.15)), new Pen(Palette.Solid(color), 1), box, 4, 4);
            if (total > 1)
            {
                var count = Label(total > 9 ? "9+" : total.ToString(), 8.5, Ink, FontWeight.Bold);
                context.DrawText(count, new Point(cx - count.Width / 2, 8.5 - count.Height / 2));
            }
            else context.DrawEllipse(Palette.Solid(color), null, new Point(cx, 8.5), 2.2, 2.2);
        }
    }

    private void DrawRuler(DrawingContext context, Rect plot, Func<int, double> x, double width, int first, int end)
    {
        var start = first;
        for (var i = first + 1; i <= end; i++)
        {
            var group = _bars[_columns[start].Representative].Group;
            if (i < end && _bars[_columns[i].Representative].Group == group) continue;
            var left = Math.Max(x(start), plot.X);
            var right = Math.Min(x(i - 1) + width, plot.Right);
            var rect = new Rect(left, plot.Bottom + 5, Math.Max(0, right - left), 9);
            if (rect.Width > 0)
            {
                context.FillRectangle(Palette.Solid(Palette.Fade(Line, group % 2 == 0 ? 0.75 : 0.4)), rect, 3);
                if (rect.Width >= 10)
                {
                    var text = Label((group + 1).ToString(), 8, Dim, FontWeight.Medium);
                    if (rect.Width >= text.Width + 4) context.DrawText(text, new Point(rect.Center.X - text.Width / 2, rect.Center.Y - text.Height / 2));
                }
            }
            start = i;
        }
    }

    internal int IndexAt(Point point)
    {
        var (plot, slot, max) = Layout();
        if (_bars.Length == 0 || point.X < plot.X || point.X > plot.Right || point.Y < 0 || point.Y > Bounds.Height) return -1;
        if (HasFlags && point.Y < plot.Top)
            foreach (var mark in _markers)
                if (Math.Abs(point.X - mark.Center) <= 9) return mark.Index;
        var index = Math.Clamp((int)Math.Floor((point.X - plot.X + Math.Clamp(_scroll, 0, max)) / slot), 0, _bars.Length - 1);
        if (_stride <= 1 || index / _stride >= _columns.Length) return index;
        var column = _columns[index / _stride];
        return column.Contains(_selected) ? _selected : column.Representative;
    }

    public void Zoom(double factor, double? pointerX = null)
    {
        if (Compact || _bars.Length == 0 || !double.IsFinite(factor) || factor <= 0) return;
        var (plot, slot, max) = Layout();
        var anchor = Math.Clamp((pointerX ?? plot.Center.X) - plot.X, 0, plot.Width);
        var step = (Math.Clamp(_scroll, 0, max) + anchor) / slot;
        var full = plot.Width / _bars.Length;
        var next = Math.Clamp(slot * factor, full, Math.Max(full, 56));
        _manualSlot = next;
        var limit = Math.Max(0, next * _bars.Length - plot.Width);
        _scroll = Math.Clamp(step * next - anchor, 0, limit);
        _follow = _scroll >= limit - 0.5;
        _stride = 0;
        _markers.Clear();
        InvalidateVisual();
    }

    public void ResetZoom()
    {
        _manualSlot = null;
        _scroll = 0;
        _follow = true;
        _stride = 0;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _bars.Length == 0 || e.KeyModifiers != KeyModifiers.None) return;
        var index = e.Key switch
        {
            Key.Home => 0, Key.End => _bars.Length - 1, Key.Left => Math.Max(0, _selected - 1),
            Key.Right => Math.Min(_bars.Length - 1, _selected + 1), _ => -1
        };
        if (index < 0) return;
        Select(index);
        Picked?.Invoke(index);
        e.Handled = true;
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
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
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
        var wasDragging = _dragging || _pressed is null;
        e.Pointer.Capture(null);
        _pressed = null; _dragging = false;
        if (wasDragging || e.InitialPressMouseButton != MouseButton.Left) return;
        var hit = IndexAt(e.GetPosition(this));
        if (hit < 0) return;
        Select(hit, false);
        Picked?.Invoke(hit);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _pressed = null;
        _dragging = false;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!Compact && (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0 && e.Delta.Y != 0)
        {
            Zoom(Math.Pow(1.22, Math.Clamp(e.Delta.Y, -4, 4)), e.GetPosition(this).X);
            e.Handled = true;
            return;
        }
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