using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Posyra.ContextInsight.Ui;

/// <summary>Keep the original hue for charts. Darken or lighten small text on tinted tiles.</summary>
internal static class AccentText
{
    private static readonly Dictionary<(Color Color, bool Dark), IBrush> Brushes = [];

    public static T Tint<T>(this T control, StyledProperty<IBrush?> property, Color accent) where T : Control
    {
        void Apply()
        {
            var key = (accent, Res.IsDark(control));
            if (!Brushes.TryGetValue(key, out var brush))
            {
                var surface = Surface(key.Item2);
                brush = Palette.Solid(Readable(accent, Palette.Lerp(surface, accent, 0.14)));
                Brushes[key] = brush;
            }
            control.SetValue(property, brush);
        }
        Apply();
        control.ActualThemeVariantChanged += (_, _) => Apply();
        return control;
    }

    internal static Color Surface(bool dark) => dark ? Color.FromRgb(40, 40, 44) : Color.FromRgb(235, 232, 227);

    internal static Color Readable(Color accent, Color background)
    {
        if (Contrast(accent, background) >= 4.5) return accent;
        var target = Contrast(Colors.White, background) > Contrast(Colors.Black, background) ? Colors.White : Colors.Black;
        var low = 0d;
        var high = 1d;
        for (var i = 0; i < 9; i++)
        {
            var mid = (low + high) / 2;
            if (Contrast(Palette.Lerp(accent, target, mid), background) >= 4.5) high = mid;
            else low = mid;
        }
        return Palette.Lerp(accent, target, high);
    }

    internal static double Contrast(Color a, Color b)
    {
        var x = Luminance(a);
        var y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);

        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        static double Linear(byte component)
        {
            var v = component / 255d;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
