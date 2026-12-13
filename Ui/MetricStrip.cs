using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Ui;

/// <summary>Wrap metrics as units. Hairlines exist only between neighbors on the same line.</summary>
internal sealed class MetricStrip : Decorator
{
    private readonly WrapPanel _items = new() { LineSpacing = 5, Orientation = Orientation.Horizontal };
    public Controls Items => _items.Children;

    public MetricStrip(double gap = 16)
    {
        _items.ItemSpacing = gap;
        Child = _items;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        InvalidateVisual();
        return result;
    }

    public void Add(string label, string value, TablerIconKind? glyph = null, string? tip = null)
    {
        var item = Row(4, glyph is { } kind ? Icon(kind, 13, K.Muted) : null,
            label.Length > 0 ? Text(label, 11.5, K.Muted) : null, Num(value, 11.5, FontWeight.Medium));
        item.Tip(tip);
        Items.Add(item);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Items.Count < 2) return;
        var pen = new Pen(Palette.Solid(Palette.Fade(Res.Color(this, K.Muted, Palette.Slate), 0.32)), 1);
        Rect? previous = null;
        foreach (var item in Items)
        {
            if (!item.IsVisible) continue;
            var bounds = item.Bounds;
            if (previous is { } prior && bounds.X > prior.Right && prior.Bottom > bounds.Top)
            {
                var x = Math.Round((bounds.Left + prior.Right) / 2) + 0.5;
                var y = bounds.Center.Y;
                context.DrawLine(pen, new(x, y - 5), new(x, y + 5));
            }
            previous = bounds;
        }
    }
}
