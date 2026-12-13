using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Ui.Charts;

/// <summary>Local request starts, grouped Monday through Sunday and 00:00 through 23:59.</summary>
internal sealed class WeekProfile : ChartBase
{
    private static readonly string[] ChineseDays = ["一", "二", "三", "四", "五", "六", "日"];
    private static readonly string[] EnglishDays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    private ImmutableArray<HourUsage> _cells = [];
    private int _cursor = -1, _peak = -1;
    private bool _byCalls;
    private long _max;
    private double Left => Tr.Chinese ? 22 : 32;
    private double StepX => (Bounds.Width - Left - 2) / 24;
    private double StepY => (Bounds.Height - 23) / 7;
    public event Action<int>? Picked;

    public WeekProfile()
    {
        Focusable = true;
        Height = 166;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this, Tr.Of("活跃时段。方向键浏览，回车筛选会话。", "Activity by hour. Explore with arrows and filter chats with Enter."));
        LostFocus += (_, _) => Select(-1);
    }

    public static string SlotName(int index) => Tr.Of($"周{ChineseDays[index / 24]} {index % 24:00}:00", $"{EnglishDays[index / 24]} {index % 24:00}:00");
    private long Value(int index) => _byCalls ? _cells[index].Calls : _cells[index].Tokens;

    public int Set(ImmutableArray<HourUsage> cells, bool byCalls)
    {
        _cells = cells;
        _byCalls = byCalls;
        _peak = -1;
        _max = 0;
        for (var i = 0; i < cells.Length; i++)
        {
            var value = Value(i);
            if (_max >= value) continue;
            _max = value;
            _peak = i;
        }
        Select(-1);
        Play();
        return _peak;
    }

    public override void Render(DrawingContext context)
    {
        if (_cells.Length != 168 || StepX < 2 || StepY < 2) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var dx = StepX;
        var dy = StepY;
        var gap = Math.Min(3, Math.Min(dx, dy) * 0.19);
        var hue = Palette.Accessible ? Palette.Blue : Palette.Indigo;
        var days = Tr.Chinese ? ChineseDays : EnglishDays;
        for (var day = 0; day < 7; day++)
        {
            var label = Label(days[day], 10.5, Dim);
            context.DrawText(label, new(Left - label.Width - 7, (day + 0.5) * dy - label.Height / 2));
        }
        for (var hour = 0; hour < 24; hour += dx < 16 ? 4 : 3)
        {
            var label = Label($"{hour:00}", 10.5, Dim);
            context.DrawText(label, new(Left + dx * (hour + 0.5) - label.Width / 2, dy * 7 + 5));
        }
        for (var i = 0; i < _cells.Length; i++)
        {
            var hour = i % 24;
            var intensity = _max == 0 ? 0 : Math.Sqrt((double)Value(i) / _max);
            var color = intensity > 0 ? Palette.Fade(hue, (0.15 + intensity * 0.85) * Math.Clamp(T * 1.3 - hour / 80d, 0, 1)) : Palette.Fade(Line, 0.44);
            var rect = new Rect(Left + hour * dx + gap / 2, i / 24 * dy + gap / 2, dx - gap, dy - gap);
            var radius = Math.Min(4, (dx - gap) / 3);
            context.DrawRectangle(Palette.Solid(color), i == _cursor ? new Pen(Palette.Solid(Ink), 1.5) : null, rect, radius, radius);
        }
    }

    private int At(Point point)
    {
        if (point.X < Left || point.Y < 0 || StepX < 2 || StepY < 2) return -1;
        var x = (int)((point.X - Left) / StepX);
        var y = (int)(point.Y / StepY);
        return x < 24 && y < 7 && y * 24 + x < _cells.Length ? y * 24 + x : -1;
    }

    private void Select(int index)
    {
        if (index == _cursor) return;
        _cursor = index;
        string? text = null;
        if (index >= 0)
        {
            var cell = _cells[index];
            text = SlotName(index) + "\n" + Tr.Of($"{cell.Calls:N0} 次请求，{cell.Tokens:N0} 词元", $"{cell.Calls:N0} requests, {cell.Tokens:N0} tokens");
        }
        AutomationProperties.SetHelpText(this, text ?? string.Empty);
        Tip(text);
        InvalidateVisual();
    }

    protected override void Hover(Point? at) => Select(at is { } p ? At(p) : -1);

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var index = At(e.GetPosition(this));
        if (e.InitialPressMouseButton != MouseButton.Left || index < 0 || _cells[index].Calls == 0) return;
        Picked?.Invoke(index);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_cells.Length != 168 || e.KeyModifiers != KeyModifiers.None || e.Handled) return;
        var current = _cursor >= 0 ? _cursor : Math.Max(0, _peak);
        switch (e.Key)
        {
            case Key.Home: Select(0); break;
            case Key.End: Select(167); break;
            case Key.Left: Select(Math.Max(0, current - 1)); break;
            case Key.Right: Select(Math.Min(167, current + 1)); break;
            case Key.Up: Select(Math.Max(0, current - 24)); break;
            case Key.Down: Select(Math.Min(167, current + 24)); break;
            case Key.Enter or Key.Space when _cells[current].Calls > 0: Picked?.Invoke(current); break;
            default: return;
        }
        e.Handled = true;
    }
}
