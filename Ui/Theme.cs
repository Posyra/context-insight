using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Ui;

/// <summary>Host resource keys. Every surface binds them dynamically so appearance changes apply in place.</summary>
internal static class K
{
    public const string Ink = "ForegroundColor", Muted = "MutedColor", Line = "BorderColor", Line60 = "BorderColor60", Line30 = "BorderColor30",
        Card = "CardBackgroundColor", CardLight = "LightCardBackgroundColor", Inset = "SecondaryCardBackgroundColor", Popup = "PopupBackgroundColor",
        Window = "WindowBackgroundColor", Accent = "PrimaryColor", Accent10 = "PrimaryColor10", Accent25 = "PrimaryColor25", Accent50 = "PrimaryColor50",
        Hover = "GhostHoverColor", Selection = "SelectionColor", Success = "SuccessColor", Success10 = "SuccessColor10", Warning = "WarningColor",
        Warning10 = "WarningColor10", Error = "ErrorColor", Error10 = "ErrorColor10", Info = "InfoColor", Info10 = "InfoColor10";
}

internal static class Palette
{
    public static volatile bool Accessible;
    private static readonly uint[] Normal = [0xFF6366F1, 0xFFF59E0B, 0xFF22B65C, 0xFFA855F7, 0xFFF97316, 0xFF8B5CF6, 0xFF3B82F6, 0xFFEC4899, 0xFF14B8A6, 0xFF0EA5E9, 0xFFC07B43, 0xFF6674BC, 0xFFB17A9B, 0xFF0B9687, 0xFF8994AB, 0xFF947961];
    // Paul Tol's muted scheme keeps adjacent categories distinguishable for common colour-vision deficiencies.
    private static readonly uint[] Safe = [0xFF332288, 0xFFDDCC77, 0xFF117733, 0xFFAA4499, 0xFFCC6677, 0xFF882255, 0xFF88CCEE, 0xFFEE7733, 0xFF44AA99, 0xFF999933, 0xFFEE6677, 0xFF0077BB, 0xFFCCBB44, 0xFF228833, 0xFF999999, 0xFF661100];
    private static readonly IImmutableSolidColorBrush[] NormalBrushes = [.. Normal.Select(c => new ImmutableSolidColorBrush(c))];
    private static readonly IImmutableSolidColorBrush[] SafeBrushes = [.. Safe.Select(c => new ImmutableSolidColorBrush(c))];

    public static Color Of(Cat c) => Color.FromUInt32((Accessible ? Safe : Normal)[(int)c]);
    public static IBrush Brush(Cat c) => (Accessible ? SafeBrushes : NormalBrushes)[(int)c];

    public static readonly Color Blue = Color.FromUInt32(0xFF3B82F6), Teal = Color.FromUInt32(0xFF14B8A6), Violet = Color.FromUInt32(0xFF8B5CF6),
        Pink = Color.FromUInt32(0xFFEC4899), Amber = Color.FromUInt32(0xFFF59E0B), Slate = Color.FromUInt32(0xFF94A3B8), Green = Color.FromUInt32(0xFF22B65C),
        Red = Color.FromUInt32(0xFFEF4444), Orange = Color.FromUInt32(0xFFF97316), Indigo = Color.FromUInt32(0xFF6366F1);

    public static IBrush Solid(Color c) => new ImmutableSolidColorBrush(c);
    public static Color Fade(Color c, double alpha) => new((byte)Math.Clamp(c.A * alpha, 0, 255), c.R, c.G, c.B);
    public static Color Lerp(Color a, Color b, double t) => new((byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static Color Of(EventKind k) => k switch
    {
        EventKind.Compaction or EventKind.CompactionFailed or EventKind.Error => Red, EventKind.Prune => Violet, EventKind.Inject => Green,
        EventKind.SkillLoad => Orange, EventKind.ModelSwitch => Slate, EventKind.Subagent => Indigo, EventKind.Steer => Blue,
        EventKind.BackgroundJob => Teal, _ => Amber
    };
}

internal static class Res
{
    public static T Bind<T>(this T target, AvaloniaProperty property, string key) where T : AvaloniaObject
    {
        target.Bind(property, new DynamicResourceExtension(key));
        return target;
    }

    /// <summary>Resolves a theme colour for custom drawing.</summary>
    public static Color Color(Control control, string key, Color fallback)
    {
        if (control.TryFindResource(key, control.ActualThemeVariant, out var value) ||
            Application.Current?.TryGetResource(key, control.ActualThemeVariant, out value) == true)
            return value switch { Color c => c, ISolidColorBrush b => b.Color, _ => fallback };
        return fallback;
    }

    public static bool IsDark(Control control) => control.ActualThemeVariant == ThemeVariant.Dark;
}

internal static class Fmt
{
    public const string None = "—";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static volatile bool Compact = true;

    public static string EnglishCount(int count, string singular) => count == 1 ? $"1 {singular}" : $"{count} {singular}s";

    public static string Tokens(long? value, bool? compact = null)
    {
        if (value is null or < 0) return None;
        var n = value.Value;
        if (!(compact ?? Compact) || n < 1000) return n.ToString("N0", Inv);
        return n switch
        {
            >= 1_000_000_000 => (n / 1e9).ToString("0.##", Inv) + "B",
            >= 10_000_000 => (n / 1e6).ToString("0.#", Inv) + "M",
            >= 1_000_000 => (n / 1e6).ToString("0.##", Inv) + "M",
            >= 100_000 => (n / 1e3).ToString("0", Inv) + "k",
            _ => (n / 1e3).ToString("0.#", Inv) + "k"
        };
    }

    public static string Exact(long? value) => value is null or < 0 ? None : value.Value.ToString("N0", Inv);
    public static string Approx(long value, bool? compact = null) => "≈" + Tokens(value, compact);
    public static string Signed(long value, bool? compact = null) => value == 0 ? "0" : (value > 0 ? "+" : "−") + Tokens(Math.Abs(value), compact);

    public static string Percent(double? fraction, int digits = 1)
    {
        if (fraction is null || !double.IsFinite(fraction.Value) || fraction < 0) return None;
        var p = fraction.Value * 100;
        if (p is > 0 and < 0.1) return "<0.1%";
        if (digits == 0 && p is > 0 and < 1) return "<1%";
        return p.ToString(digits == 0 || p >= 99.95 ? "0" : "0.#", Inv) + "%";
    }

    public static string Duration(double? seconds)
    {
        if (seconds is null or < 0 || !double.IsFinite(seconds.Value)) return None;
        var s = seconds.Value;
        if (s < 1) return (s * 1000).ToString("0", Inv) + "ms";
        if (s < 60) return s.ToString("0.#", Inv) + "s";
        var whole = (long)Math.Floor(s);
        if (whole < 3600) return $"{whole / 60}m{whole % 60:00}s";
        return $"{whole / 3600}h{whole % 3600 / 60:00}m";
    }

    public static string Rate(double? value) => value is null or < 0 || !double.IsFinite(value.Value) ? None : value.Value.ToString(value < 10 ? "0.#" : "0", Inv) + " tok/s";

    public static string Usd(double? value)
    {
        if (value is null or < 0 || !double.IsFinite(value.Value)) return None;
        var v = value.Value;
        return "$" + (v >= 100 ? v.ToString("N0", Inv) : v >= 1 ? v.ToString("0.00", Inv) : v >= 0.01 ? v.ToString("0.000", Inv) : v > 0 ? v.ToString("0.0000", Inv) : "0");
    }

    public static string Clock(DateTimeOffset? at, bool seconds = true) => at?.ToLocalTime().ToString(seconds ? "HH:mm:ss" : "HH:mm", Inv) ?? None;
    public static string Stamp(DateTimeOffset? at) => at?.ToLocalTime().ToString("MM-dd HH:mm", Inv) ?? None;

    public static string Ago(DateTimeOffset at)
    {
        var span = DateTimeOffset.UtcNow - at;
        if (span.TotalSeconds < 60) return Tr.Of("刚刚", "just now");
        if (span.TotalMinutes < 60) return Tr.Of($"{(int)span.TotalMinutes} 分钟前", $"{(int)span.TotalMinutes}m ago");
        if (span.TotalHours < 24) return Tr.Of($"{(int)span.TotalHours} 小时前", $"{(int)span.TotalHours}h ago");
        if (span.TotalDays < 30) return Tr.Of($"{(int)span.TotalDays} 天前", $"{(int)span.TotalDays}d ago");
        return at.ToLocalTime().ToString("yyyy-MM-dd", Inv);
    }
}
