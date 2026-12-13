using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Media;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Ui.Charts;

/// <summary>Seven rows, with each local day selectable by pointer or keyboard.</summary>
internal sealed class HeatmapChart : ChartBase
{
    public Func<DateOnly, double, string>? TipOf { get; set; }
    public event Action<DateOnly?>? Picked;
    private IReadOnlyDictionary<DateOnly, double> _values = new Dictionary<DateOnly, double>();
    private DateOnly _end = DateOnly.FromDateTime(DateTime.Today);
    private int _weeks = 18;
    private double _max;
    private DateOnly? _hover, _picked;
    private const double Left = 29, Top = 23;
    private DateOnly FirstMonday => _end.AddDays(-Weekday(_end) - 7 * (_weeks - 1));
    private double PitchX => Math.Max(1, (Bounds.Width - Left - 3) / _weeks);
    private double PitchY => Math.Max(1, (Bounds.Height - Top - 3) / 7);

    public HeatmapChart()
    {
        Height = 166;
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        LostFocus += (_, _) => SetHover(null);
        AutomationProperties.SetName(this, Tr.Of("活跃日历，方向键选择日期，回车筛选", "Activity calendar. Use arrow keys and Enter to select a day."));
    }

    public void Set(IReadOnlyDictionary<DateOnly, double> values, DateOnly end, int weeks, DateOnly? picked = null)
    {
        _end = end;
        _weeks = Math.Clamp(weeks, 4, 52);
        _picked = picked;
        _values = values;
        _max = values.Where(p => p.Key >= FirstMonday && p.Key <= end).Select(p => p.Value).DefaultIfEmpty().Max();
        Play(Anim.Chart + 120);
    }

    private static int Weekday(DateOnly day) => ((int)day.DayOfWeek + 6) % 7;

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width < 70 || Bounds.Height < 70) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var xStep = PitchX;
        var yStep = PitchY;
        var gap = Math.Min(3.8, Math.Min(xStep, yStep) * 0.21);
        var first = FirstMonday;
        var accent = Palette.Accessible ? Palette.Blue : Palette.Teal;
        string[] names = Tr.Chinese ? ["一", "", "三", "", "五", "", "日"] : ["Mon", "", "Wed", "", "Fri", "", "Sun"];
        for (var r = 0; r < 7; r++)
        {
            if (names[r].Length == 0) continue;
            var text = Label(names[r], 10, Dim);
            context.DrawText(text, new Point(Left - text.Width - 7, Top + r * yStep + (yStep - gap - text.Height) / 2));
        }
        var nextLabel = 0d;
        for (var w = 0; w < _weeks; w++)
        {
            var monday = first.AddDays(w * 7);
            var x = Left + w * xStep;
            var alpha = Math.Clamp(T * 1.65 - 0.65 * w / Math.Max(1, _weeks - 1), 0, 1);
            if ((w == 0 || monday.Day <= 7) && x >= nextLabel)
            {
                var label = Label(Tr.Chinese ? $"{monday.Month}月" : monday.ToString("MMM", System.Globalization.CultureInfo.InvariantCulture), 10, Dim);
                if (x + label.Width < Bounds.Width - 2) context.DrawText(label, new Point(x, 2));
                nextLabel = x + label.Width + 9;
            }
            for (var r = 0; r < 7; r++)
            {
                var day = monday.AddDays(r);
                if (day > _end) break;
                var rect = new Rect(x, Top + r * yStep, xStep - gap, yStep - gap);
                var value = _values.GetValueOrDefault(day);
                var fraction = value <= 0 || _max <= 0 ? 0 : Math.Sqrt(value / _max);
                var color = fraction <= 0 ? Palette.Fade(Line, 0.5) : Palette.Fade(accent, 0.14 + 0.86 * fraction);
                var radius = (float)Math.Min(4, Math.Min(rect.Width, rect.Height) * 0.26);
                context.FillRectangle(Palette.Solid(Palette.Fade(color, alpha)), rect, radius);
                if (day == _picked || day == _hover || day == _end)
                {
                    var stroke = day == _picked ? Ink : day == _hover ? Palette.Fade(Ink, 0.7) : Palette.Fade(accent, 0.85);
                    context.DrawRectangle(null, new Pen(Palette.Solid(stroke), day == _picked ? 1.75 : 1), rect.Inflate(Math.Min(1, gap / 3)), radius, radius);
                }
            }
        }
    }

    private DateOnly? DayAt(Point p)
    {
        var w = (int)Math.Floor((p.X - Left) / PitchX);
        var r = (int)Math.Floor((p.Y - Top) / PitchY);
        if (w < 0 || w >= _weeks || r is < 0 or > 6) return null;
        var day = FirstMonday.AddDays(w * 7 + r);
        return day <= _end ? day : null;
    }

    private void SetHover(DateOnly? day)
    {
        if (day == _hover) return;
        _hover = day;
        InvalidateVisual();
        Tip(day is { } d ? TipOf?.Invoke(d, _values.GetValueOrDefault(d)) ?? d.ToString("yyyy-MM-dd") : null);
    }

    private void Pick(DateOnly? day)
    {
        _picked = day == _picked ? null : day;
        InvalidateVisual();
        Picked?.Invoke(_picked);
    }

    protected override void Hover(Point? at) => SetHover(at is { } p ? DayAt(p) : null);

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Left && DayAt(e.GetPosition(this)) is { } day) Pick(day);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var day = _hover ?? _picked ?? _end;
        switch (e.Key)
        {
            case Key.Left: day = day.AddDays(-7); break;
            case Key.Right: day = day.AddDays(7); break;
            case Key.Up: day = day.AddDays(-1); break;
            case Key.Down: day = day.AddDays(1); break;
            case Key.Enter or Key.Space: Pick(day); e.Handled = true; return;
            case Key.Escape: Pick(null); e.Handled = true; return;
            default: return;
        }
        var next = DateOnly.FromDayNumber(Math.Clamp(day.DayNumber, FirstMonday.DayNumber, _end.DayNumber));
        SetHover(next);
        e.Handled = true;
    }
}
