using Avalonia;
using Avalonia.Controls;

namespace Posyra.ContextInsight.Ui;

/// <summary>Equal-width columns sized by the viewport, with optional balancing for small metric sets.</summary>
internal sealed class FlowGrid : Panel
{
    public double MinColumnWidth { get; init; } = 300;
    public double Gap { get; init; } = 12;
    public int MaxColumns { get; init; } = 4;
    public bool BalanceRows { get; init; }

    private int Columns(double width, int count)
    {
        var columns = Math.Clamp((int)Math.Floor((width + Gap) / (MinColumnWidth + Gap)), 1, MaxColumns);
        return BalanceRows && count > 0 ? Math.Min(columns, count) : columns;
    }

    private int RowLength(int remaining, int columns)
    {
        if (!BalanceRows) return Math.Min(columns, remaining);
        var rows = (remaining + columns - 1) / columns;
        return (remaining + rows - 1) / rows;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinColumnWidth * 2 + Gap;
        return new Size(width, Layout(width, false));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }

    private double Layout(double width, bool arrange)
    {
        var count = Children.Count(child => child.IsVisible);
        var columns = Columns(width, count);
        var offset = 0;
        var top = 0d;
        while (count > 0)
        {
            var take = RowLength(count, columns);
            var slots = BalanceRows ? take : columns;
            var cell = Math.Max(0, (width - Gap * (slots - 1)) / slots);
            var rowHeight = 0d;
            var start = offset;
            for (var placed = 0; placed < take;)
            {
                var child = Children[offset++];
                if (!child.IsVisible) continue;
                if (!arrange) child.Measure(new Size(cell, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                placed++;
            }
            if (arrange)
            {
                var column = 0;
                for (var i = start; i < offset; i++)
                {
                    var child = Children[i];
                    if (!child.IsVisible) continue;
                    var x = column++ * (cell + Gap);
                    child.Arrange(new Rect(x, top, column == slots ? Math.Max(0, width - x) : cell, rowHeight));
                }
            }
            count -= take;
            top += rowHeight + (count > 0 ? Gap : 0);
        }
        return top;
    }
}
