using Avalonia;
using Avalonia.Controls;

namespace Posyra.ContextInsight.Ui;

/// <summary>Switches a pair from weighted columns to a single stack without reparenting either child.</summary>
internal sealed class AdaptivePair : Panel
{
    private readonly double _breakpoint, _leftShare, _gap;
    private readonly Control _left, _right;

    public AdaptivePair(Control left, Control right, double breakpoint, double leftShare = 0.5, double gap = 14)
    {
        _left = left;
        _right = right;
        _breakpoint = breakpoint;
        _leftShare = leftShare;
        _gap = gap;
        Children.AddRange([left, right]);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : _breakpoint;
        var hasBoth = _left.IsVisible && _right.IsVisible;
        var isWide = hasBoth && width >= _breakpoint;
        var leftWidth = isWide ? Math.Round((width - _gap) * _leftShare) : width;
        _left.Measure(new Size(leftWidth, double.PositiveInfinity));
        _right.Measure(new Size(isWide ? width - leftWidth - _gap : width, double.PositiveInfinity));
        var h1 = _left.IsVisible ? _left.DesiredSize.Height : 0;
        var h2 = _right.IsVisible ? _right.DesiredSize.Height : 0;
        return new Size(width, isWide ? Math.Max(h1, h2) : h1 + h2 + (hasBoth ? _gap : 0));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var both = _left.IsVisible && _right.IsVisible;
        var split = both && finalSize.Width >= _breakpoint;
        var x = split ? Math.Round((finalSize.Width - _gap) * _leftShare) : finalSize.Width;
        var y = both && !split ? _left.DesiredSize.Height : finalSize.Height;
        if (_left.IsVisible) _left.Arrange(new Rect(0, 0, x, y));
        if (_right.IsVisible)
        {
            var left = split ? x + _gap : 0;
            var top = both && !split ? y + _gap : 0;
            _right.Arrange(new Rect(left, top, Math.Max(0, finalSize.Width - left), Math.Max(0, finalSize.Height - top)));
        }
        return finalSize;
    }
}
