using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Posyra.ContextInsight.Ui;

namespace Posyra.ContextInsight.Views;

/// <summary>Small immutable statistics table. Shape each line once per width or font change.</summary>
internal sealed class SessionFacts : Control
{
    public readonly record struct Fact(string Label, string Value, string? Explanation = null);
    private static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<SessionFacts, IBrush?>("Ink");
    private static readonly StyledProperty<IBrush?> DimProperty = AvaloniaProperty.Register<SessionFacts, IBrush?>("Dim");
    private readonly Fact[] _rows;
    private readonly record struct Line(TextLayout Label, TextLayout Value, double Top, double Height);
    private readonly List<Line> _lines = [];
    private double _width = -1, _height;
    public string Summary { get; }

    public SessionFacts(Fact[] rows)
    {
        _rows = rows;
        Summary = string.Join(" · ", rows.Select(row => $"{row.Label} {row.Value}"));
        AutomationProperties.SetName(this, Summary);
        AutomationProperties.SetHelpText(this, string.Join("\n", rows.Select(row => row.Explanation).Where(t => t is not null)));
        this.Bind(InkProperty, K.Ink).Bind(DimProperty, K.Muted);
    }

    private void ClearLayout()
    {
        foreach (var line in _lines) { line.Label.Dispose(); line.Value.Dispose(); }
        _lines.Clear();
        _width = -1;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != InkProperty && change.Property != DimProperty && change.Property != TextElement.FontFamilyProperty) return;
        ClearLayout();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ClearLayout();
        base.OnDetachedFromVisualTree(e);
    }

    private void LayoutRows(double width)
    {
        if (_width == width) return;
        ClearLayout();
        _height = 0;
        var family = TextElement.GetFontFamily(this);
        var labelFace = new Typeface(family);
        var valueFace = new Typeface(family, weight: FontWeight.Medium);
        var labelWidth = Math.Max(1, Math.Floor((width - 9) * .51));
        var valueWidth = Math.Max(1, width - 9 - labelWidth);
        var muted = GetValue(DimProperty) ?? Brushes.Gray;
        var ink = GetValue(InkProperty) ?? Brushes.Black;
        foreach (var row in _rows)
        {
            var left = new TextLayout(row.Label, labelFace, 12, muted, textWrapping: TextWrapping.Wrap, maxWidth: labelWidth);
            var right = new TextLayout(row.Value, valueFace, 12, ink, textAlignment: TextAlignment.Right,
                textWrapping: TextWrapping.Wrap, maxWidth: valueWidth);
            var height = Math.Max(20, Math.Ceiling(Math.Max(left.Height, right.Height)));
            _lines.Add(new(left, right, _height, height));
            _height += height;
        }
        _width = width;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 190;
        LayoutRows(width);
        return new Size(width, _height);
    }

    public override void Render(DrawingContext context)
    {
        LayoutRows(Bounds.Width);
        var x = Math.Max(1, Math.Floor((_width - 9) * .51)) + 6;
        foreach (var line in _lines)
        {
            line.Label.Draw(context, new Point(0, line.Top + (line.Height - line.Label.Height) / 2));
            line.Value.Draw(context, new Point(x, line.Top + (line.Height - line.Value.Height) / 2));
        }
    }
}
