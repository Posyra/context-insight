using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Media;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Ui.Charts;

/// <summary>One metric on one axis. Date points can be explored by pointer or keyboard.</summary>
internal sealed class UsageTrend : ChartBase
{
    public readonly record struct Sample(string Caption, double? Value, string Tip, DateOnly? Day = null);
    public event Action<DateOnly>? Picked;
    private Sample[] _samples = [];
    private double _ceiling;
    private Color _color;
    private int _cursor = -1;
    private Func<double, string> _format = value => Fmt.Tokens((long)value, true);
    private Rect Plot => new(6, 12, Math.Max(1, Bounds.Width - 69), Math.Max(1, Bounds.Height - 38));

    public UsageTrend()
    {
        Height = 169;
        ClipToBounds = true;
        Focusable = true;
        LostFocus += (_, _) => Select(-1);
        AutomationProperties.SetName(this, Tr.Of("用量趋势，方向键浏览，回车查看当天", "Usage trend. Navigate with arrows and select a day with Enter."));
    }

    public void Set(Sample[] values, Color color, Func<double, string> format)
    {
        if (_color == color && _samples.AsSpan().SequenceEqual(values)) return;
        _cursor = -1;
        _samples = values;
        _color = color;
        _format = format;
        var peak = values.Length == 0 ? 0 : values.Max(v => v.Value ?? 0);
        var unit = peak > 0 ? Math.Pow(10, Math.Floor(Math.Log10(peak)) - 1) : 1;
        _ceiling = peak > 0 ? Math.Ceiling(peak / (unit * 4)) * unit * 4 : 1;
        Cursor = new Cursor(values.Any(v => v.Day.HasValue) ? StandardCursorType.Hand : StandardCursorType.Arrow);
        Play();
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width < 110 || Bounds.Height < 60) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var plot = Plot;
        var pen = new Pen(Palette.Solid(Palette.Fade(Line, 0.76)), 1, new DashStyle([3, 4], 0));
        for (var n = 0; n <= 4; n++)
        {
            var y = Math.Round(plot.Bottom - n * plot.Height / 4) + 0.5;
            context.DrawLine(pen, new Point(plot.X, y), new Point(plot.Right, y));
            var tick = Label(_format(_ceiling * n / 4), 10.5, Dim);
            context.DrawText(tick, new Point(Math.Max(plot.Right + 4, Bounds.Width - tick.Width - 5), y - tick.Height / 2));
        }
        if (_samples.Length == 0) return;
        var slot = plot.Width / Math.Max(1, _samples.Length - 1);
        var minLabelX = 0d;
        var points = new Point?[_samples.Length];
        for (var i = 0; i < _samples.Length; i++)
        {
            var x = _samples.Length == 1 ? plot.Center.X : plot.X + i * slot;
            if (_samples[i].Value is { } value)
                points[i] = new Point(x, plot.Bottom - Math.Clamp(value / _ceiling, 0, 1) * plot.Height * T);
            var tick = Label(_samples[i].Caption, 10.5, Dim);
            var left = Math.Max(0, x - tick.Width / 2);
            if (left < minLabelX) continue;
            context.DrawText(tick, new Point(left, plot.Bottom + 9));
            minLabelX = left + tick.Width + 16;
        }
        var color = Res.IsDark(this) ? Palette.Lerp(_color, Colors.White, 0.14) : _color;
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = [new(Palette.Fade(color, 0.24), 0), new(Palette.Fade(color, 0.075), 0.72), new(Palette.Fade(color, 0.01), 1)]
        };
        var stroke = new Pen(Palette.Solid(color), 2.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        for (var start = 0; start < points.Length; start++)
        {
            if (points[start] is not { } first) continue;
            var end = start;
            while (end + 1 < points.Length && points[end + 1].HasValue) end++;
            if (end == start) context.DrawEllipse(stroke.Brush, null, first, 3, 3);
            else
            {
                var area = new StreamGeometry();
                var curve = new StreamGeometry();
                using (var surface = area.Open())
                using (var line = curve.Open())
                {
                    surface.BeginFigure(new(first.X, plot.Bottom), true);
                    surface.LineTo(first);
                    line.BeginFigure(first, false);
                    var last = first;
                    for (var i = start + 1; i <= end; i++)
                    {
                        var point = points[i]!.Value;
                        var dx = (point.X - last.X) * 0.37;
                        var p1 = new Point(last.X + dx, last.Y);
                        var p2 = new Point(point.X - dx, point.Y);
                        surface.CubicBezierTo(p1, p2, point);
                        line.CubicBezierTo(p1, p2, point);
                        last = point;
                    }
                    surface.LineTo(new(last.X, plot.Bottom));
                    surface.EndFigure(true);
                    line.EndFigure(false);
                }
                context.DrawGeometry(fill, null, area);
                context.DrawGeometry(null, stroke, curve);
            }
            start = end;
        }
        var selected = _cursor >= 0 ? _cursor : Array.FindLastIndex(points, p => p.HasValue);
        if (selected < 0 || selected >= points.Length || points[selected] is not { } marker) return;
        if (_cursor >= 0) context.DrawLine(new Pen(Palette.Solid(Palette.Fade(color, 0.58)), 1), new(marker.X, plot.Top), new(marker.X, plot.Bottom));
        context.DrawEllipse(Palette.Solid(Palette.Fade(color, 0.19)), null, marker, 7.5, 7.5);
        context.DrawEllipse(Palette.Solid(color), new Pen(Palette.Solid(C(K.Window, Colors.White, Colors.Black)), 1.8), marker, 4.6, 4.6);
    }

    private int Hit(Point at)
    {
        if (_samples.Length == 0 || at.X < 0 || at.X > Plot.Right + 6) return -1;
        return Math.Clamp((int)Math.Round((at.X - Plot.X) / Plot.Width * (_samples.Length - 1)), 0, _samples.Length - 1);
    }

    private void Select(int index)
    {
        if (index == _cursor) return;
        _cursor = index;
        Tip(index < 0 || _samples[index].Tip.Length == 0 ? null : _samples[index].Tip);
        InvalidateVisual();
    }

    protected override void Hover(Point? at) => Select(at is { } p ? Hit(p) : -1);

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var index = Hit(e.GetPosition(this));
        if (index >= 0 && _samples[index].Day is { } day) Picked?.Invoke(day);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_samples.Length == 0) return;
        var index = _cursor < 0 ? _samples.Length - 1 : _cursor;
        switch (e.Key)
        {
            case Key.Left: Select(Math.Max(0, index - 1)); break;
            case Key.Right: Select(Math.Min(_samples.Length - 1, index + 1)); break;
            case Key.Enter or Key.Space when _samples[index].Day is { } day: Picked?.Invoke(day); break;
            case Key.Escape: Select(-1); break;
            default: return;
        }
        e.Handled = true;
    }
}
