using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Svg.Skia;
using Avalonia.Threading;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Ui;

/// <summary>Share one vector picture between the drawer, Home, reply affordances and title bar.</summary>
internal static class Brand
{
    private static SvgImage? _logo;
    private static bool _tried;

    public static Control Mark(double size)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!_tried)
        {
            _tried = true;
            using var stream = typeof(ContextInsightMod).Assembly.GetManifestResourceStream(typeof(ContextInsightMod), "Icon.svg");
            if (stream is not null)
            {
                var source = SvgSource.LoadFromStream(stream);
                if (source.Picture is not null) _logo = new SvgImage { Source = source };
                else source.Dispose();
            }
        }
        if (_logo is null) return Kit.Icon(TablerIconKind.ChartDonut, size, K.Accent);
        var image = new Image
        {
            Source = _logo, Width = size, Height = size, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, FlowDirection = FlowDirection.LeftToRight
        };
        AutomationProperties.SetAccessibilityView(image, AccessibilityView.Raw);
        return image.Named("Logo");
    }

    public static void Release()
    {
        _logo?.Source?.Dispose();
        _logo = null;
        _tried = false;
    }
}
