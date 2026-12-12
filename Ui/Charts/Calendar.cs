using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Ui.Charts;

/// <summary>A week-by-weekday activity grid. Deeper colour means more activity; columns fade in from the oldest week.</summary>
internal sealed class HeatmapChart : ChartBase
{
    private Dictionary<DateOnly, double> _values = [];
    private DateOnly _end = DateOnly.FromDateTime(DateTime.Today);
    private int _weeks = 13;
    private double _max;
    private DateOnly? _hover, _picked;
    public Func<DateOnly, double, string>? TipOf { get; set; }
    public event Action<DateOnly?>? Picked;

    public HeatmapChart() { MinHeight = 118; Cursor = new Cursor(StandardCursorType.Hand); }

    public void Set(IReadOnlyDictionary<DateOnly, double> values, DateOnly end, int weeks)
    {
        _values = new(values); _end = end; _weeks = Math.Clamp(weeks, 4, 53);
        _max = _values.Count > 0 ? _values.Values.Max() : 0;
        Play(Anim.Chart + 200);
    }

    public void ClearPick() { _picked = null; InvalidateVisual(); }

    private static int Weekday(DateOnly day) => ((int)day.DayOfWeek + 6) % 7;
    private DateOnly FirstMonday => _end.AddDays(-Weekday(_end) - 7 * (_weeks - 1));

    private (double Cell, double Gap, double Left, double Top) Layout()
    {
        const double left = 30, top = 16;
        var gap = 3d;
        var cell = Math.Clamp(Math.Min((Bounds.Width - left) / _weeks - gap, (Bounds.Height - top) / 7 - gap), 6, 18);
        var used = _weeks * (cell + gap);
        return (cell, gap, left + Math.Max(0, (Bounds.Width - left - used) / 2), top);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Bounds.Width < 60) return;
        var (cell, gap, left, top) = Layout();
        var first = FirstMonday;
        string[] names = Tr.Chinese ? ["一", "", "三", "", "五", "", "日"] : ["Mon", "", "Wed", "", "Fri", "", "Sun"];
        for (var r = 0; r < 7; r++)
            if (names[r].Length > 0)
            {
                var text = Label(names[r], 9, Dim);
                context.DrawText(text, new Point(left - text.Width - 6, top + r * (cell + gap) + (cell - text.Height) / 2));
            }
        var month = -1;
        for (var w = 0; w < _weeks; w++)
        {
            var monday = first.AddDays(w * 7);
            var alpha = Math.Clamp(T * 1.8 - 0.8 * w / Math.Max(1, _weeks - 1), 0, 1);
            if (monday.Month != month && monday.Day <= 7)
            {
                month = monday.Month;
                var text = Label(Tr.Chinese ? $"{month}月" : monday.ToString("MMM"), 9, Dim);
                context.DrawText(text, new Point(left + w * (cell + gap), 1));
            }
            for (var r = 0; r < 7; r++)
            {
                var day = monday.AddDays(r);
                if (day > _end) break;
                var rect = new Rect(left + w * (cell + gap), top + r * (cell + gap), cell, cell);
                var value = _values.GetValueOrDefault(day);
                var level = value <= 0 || _max <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(Math.Sqrt(value / _max) * 4), 1, 4);
                var color = level == 0 ? Palette.Fade(Line, 0.55) : Palette.Fade(Accent, 0.22 + 0.195 * level);
                context.FillRectangle(Palette.Solid(Palette.Fade(color, alpha)), rect, 3.5f);
                if (day == _picked) context.DrawRectangle(null, new Pen(Palette.Solid(Ink), 1.5), rect.Inflate(1), 4, 4);
                else if (day == _hover) context.DrawRectangle(null, new Pen(Palette.Solid(Palette.Fade(Ink, 0.5)), 1), rect.Inflate(0.5), 4, 4);
            }
        }
    }

    private DateOnly? DayAt(Point p)
    {
        var (cell, gap, left, top) = Layout();
        var w = (int)Math.Floor((p.X - left) / (cell + gap)); var r = (int)Math.Floor((p.Y - top) / (cell + gap));
        if (w < 0 || w >= _weeks || r is < 0 or > 6) return null;
        var day = FirstMonday.AddDays(w * 7 + r);
        return day <= _end ? day : null;
    }

    protected override void Hover(Point? at)
    {
        var day = at is { } p ? DayAt(p) : null;
        if (day != _hover) { _hover = day; InvalidateVisual(); }
        Tip(day is { } d ? TipOf?.Invoke(d, _values.GetValueOrDefault(d)) ?? d.ToString("yyyy-MM-dd") : null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (DayAt(e.GetPosition(this)) is not { } day) return;
        _picked = _picked == day ? null : day;
        InvalidateVisual();
        Picked?.Invoke(_picked);
    }
}

/// <summary>Paired bars per label on two independent axes, such as tokens and cost per day.</summary>
internal sealed class BarsChart : ChartBase
{
    public readonly record struct Column(string Label, double A, double? B, string? Tip = null);
    private Column[] _columns = [];
    private int _hover = -1;
    public Color ColorA { get; set; } = Palette.Blue;
    public Color ColorB { get; set; } = Palette.Green;
    public Func<double, string> FormatA { get; set; } = v => Fmt.Tokens((long)v, true);
    public Func<double, string> FormatB { get; set; } = v => Fmt.Usd(v);

    public BarsChart() { MinHeight = 120; }

    public void Set(IReadOnlyList<Column> columns)
    {
        _columns = [.. columns];
        Play(Anim.Chart + 120);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_columns.Length == 0 || Bounds.Width < 60) return;
        var hasB = _columns.Any(c => c.B is > 0);
        var plot = new Rect(38, 14, Math.Max(1, Bounds.Width - 38 - (hasB ? 44 : 6)), Math.Max(1, Bounds.Height - 14 - 18));
        var maxA = Math.Max(1e-9, _columns.Max(c => c.A)); var maxB = Math.Max(1e-9, _columns.Max(c => c.B ?? 0));
        var grid = new Pen(Palette.Solid(Palette.Fade(Line, 0.7)), 1, new DashStyle([3, 3], 0));
        for (var k = 0; k <= 4; k++)
        {
            var y = Math.Round(plot.Bottom - plot.Height * k / 4) + 0.5;
            context.DrawLine(k == 0 ? new Pen(Palette.Solid(Line), 1) : grid, new Point(plot.X, y), new Point(plot.Right, y));
            var a = Label(FormatA(maxA * k / 4), 9.5, Dim);
            context.DrawText(a, new Point(plot.X - a.Width - 5, y - a.Height / 2));
            if (!hasB) continue;
            var b = Label(FormatB(maxB * k / 4), 9.5, Dim);
            context.DrawText(b, new Point(plot.Right + 5, y - b.Height / 2));
        }
        var slot = plot.Width / _columns.Length;
        var width = Math.Clamp(slot * (hasB ? 0.28 : 0.5), 3, 22);
        for (var i = 0; i < _columns.Length; i++)
        {
            var column = _columns[i];
            var t = Math.Clamp(T * 1.6 - 0.6 * i / Math.Max(1, _columns.Length - 1), 0, 1);
            var cx = plot.X + slot * (i + 0.5);
            if (i == _hover) context.FillRectangle(Palette.Solid(Palette.Fade(Accent, 0.08)), new Rect(plot.X + slot * i + 1, plot.Top, slot - 2, plot.Height), 4);
            var ha = plot.Height * column.A / maxA * t;
            var ax = hasB ? cx - width - 1 : cx - width / 2;
            if (ha > 0.5) context.FillRectangle(Palette.Solid(ColorA), new Rect(ax, plot.Bottom - ha, width, ha), 2.5f);
            if (hasB && column.B is > 0 and var bValue)
            {
                var hb = plot.Height * bValue / maxB * t;
                context.FillRectangle(Palette.Solid(ColorB), new Rect(cx + 1, plot.Bottom - hb, width, hb), 2.5f);
            }
            if (column.A > 0 && slot > 30)
            {
                var value = Label(FormatA(column.A), 8.5, Dim);
                context.DrawText(value, new Point(ax + width / 2 - value.Width / 2, Math.Max(0, plot.Bottom - ha - value.Height - 1)));
            }
            var label = Label(column.Label, 9.5, Dim);
            if (slot >= label.Width + 2 || i % (int)Math.Ceiling((label.Width + 4) / slot) == 0)
                context.DrawText(label, new Point(cx - label.Width / 2, plot.Bottom + 4));
        }
    }

    protected override void Hover(Point? at)
    {
        var hit = -1;
        if (at is { } p && _columns.Length > 0)
        {
            var hasB = _columns.Any(c => c.B is > 0);
            var left = 38d; var width = Math.Max(1, Bounds.Width - 38 - (hasB ? 44 : 6));
            var index = (int)Math.Floor((p.X - left) / (width / _columns.Length));
            if (index >= 0 && index < _columns.Length) hit = index;
        }
        if (hit != _hover) { _hover = hit; InvalidateVisual(); }
        Tip(hit >= 0 ? _columns[hit].Tip ?? $"{_columns[hit].Label} · {FormatA(_columns[hit].A)}" : null);
    }
}