namespace Posyra.ContextInsight.Core;

/// <summary>
/// Default-detail estimates from model families with documented image sizing rules. Dimensions come
/// from the prepared preview. Never fetch a URI or open an attachment to obtain missing dimensions.
/// </summary>
internal static class ImageEstimate
{
    public static int? Tokens(string? model, int? width, int? height)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        var id = model[(model.LastIndexOf('/') + 1)..].ToLowerInvariant();
        if (id.StartsWith("gemini-3", StringComparison.Ordinal) || id.StartsWith("gemini-4", StringComparison.Ordinal))
            return 1120; // Default media-resolution budget for an image, independent of tile dimensions.
        if (width is not (> 0 and <= 65535) || height is not (> 0 and <= 65535)) return null;
        var w = width.Value;
        var h = height.Value;
        if (id.StartsWith("gemini-2", StringComparison.Ordinal)) return Grid(w, h, 768) * 258;
        if (id.StartsWith("claude-", StringComparison.Ordinal))
        {
            var version = id[7..].Split(['-', '.']).SkipWhile(s => !int.TryParse(s, out _)).Take(2).ToArray();
            if (version.Length == 0 || !int.TryParse(version[0], out var major) || major is < 3 or > 9) return null;
            var high = major > 4 || major == 4 && version.Length > 1 && int.TryParse(version[1], out var minor) && minor is >= 7 and < 100;
            return high ? Claude(w, h, 2576, 4784) : Claude(w, h, 1568, 1568);
        }
        if (id.StartsWith("qwen2.5-vl", StringComparison.Ordinal)) return Qwen(w, h, 28, 4, 2560);
        if (id.StartsWith("qwen4-max", StringComparison.Ordinal)) return Qwen(w, h, 32, 64, 16384);
        if (id.StartsWith("qwen4-", StringComparison.Ordinal) || id.StartsWith("qwen3-vl", StringComparison.Ordinal) ||
            id.StartsWith("qwen3.5-", StringComparison.Ordinal) || id.StartsWith("qwen3.6-", StringComparison.Ordinal) ||
            id.StartsWith("qwen3.7-", StringComparison.Ordinal) || id.StartsWith("qwen3.8-", StringComparison.Ordinal))
            return Qwen(w, h, 32, 4, 2560);

        if (id.Length > 11 && id[^11] == '-' && DateOnly.TryParseExact(id.AsSpan(id.Length - 10), "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)) id = id[..^11];
        return id switch
        {
            "gpt-4o" or "gpt-4.1" => Tiles(w, h, 85, 170),
            "gpt-4o-mini" => Tiles(w, h, 2833, 5667),
            "gpt-5" or "gpt-5.1" => Tiles(w, h, 70, 140),
            "o1" or "o1-pro" or "o3" => Tiles(w, h, 75, 150),
            "gpt-4.1-mini" => Patches(w, h, 2048, 6144, 162),
            "gpt-5.2" => Patches(w, h, 2048, 6144, 120),
            "gpt-5.4" or "gpt-5.4-mini" or "gpt-5.4-nano" => Patches(w, h, 2048, 2500, 120),
            "gpt-5.5" => Patches(w, h, 6000, 10000, 120),
            "gpt-6-astra" or "gpt-5.6-sol" or "gpt-5.6-terra" or "gpt-5.6-luna" when Grid(w, h, 32) <= 30000 =>
                (Grid(w, h, 32) * 120 + 99) / 100,
            _ => null
        };
    }

    private static int Grid(int w, int h, int size) => ((w + size - 1) / size) * ((h + size - 1) / size);

    private static int Tiles(int w, int h, int baseTokens, int perTile)
    {
        var scale = Math.Min(1, Math.Min(2048d / Math.Max(w, h), 768d / Math.Min(w, h)));
        return baseTokens + Grid(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)), 512) * perTile;
    }

    private static int Patches(int width, int height, int edge, int budget, int percent)
    {
        var scale = Math.Min(1, (double)edge / Math.Max(width, height));
        var w = Math.Max(1, (int)Math.Round(width * scale));
        var h = Math.Max(1, (int)Math.Round(height * scale));
        var count = Grid(w, h, 32);
        if (count > budget)
        {
            // Snap to the tighter whole-patch axis after the area reduction.
            var shrink = Math.Sqrt((double)budget / w / h);
            var fit = 32 * Math.Min(Math.Floor(w * shrink) / w, Math.Floor(h * shrink) / h);
            count = Grid(Math.Max(1, (int)(w * fit)), Math.Max(1, (int)(h * fit)), 32);
        }
        return (count * percent + 99) / 100;
    }

    private static int? Qwen(int width, int height, int unit, int min, int max)
    {
        if (Math.Max(width, height) > 200 * Math.Min(width, height)) return null;
        var x = (double)width / unit;
        var y = (double)height / unit;
        var count = Math.Round(x) * Math.Round(y);
        if (count > max || count < min)
        {
            var shrink = count > max;
            var ratio = Math.Sqrt((shrink ? max : min) / (x * y));
            double Size(double v) => Math.Max(1, shrink ? Math.Floor(v * ratio) : Math.Ceiling(v * ratio));
            count = Size(x) * Size(y);
        }
        return (int)count + 2; // Vision start and end markers.
    }

    private static int Claude(int w, int h, int edge, int budget)
    {
        var longer = Math.Max(w, h);
        var ratio = (double)Math.Min(w, h) / longer;
        var low = 1;
        var high = Math.Min(edge, longer);
        int Cost(int length) => Grid(length, Math.Max(1, (int)Math.Round(length * ratio)), 28);
        if (Cost(high) <= budget) return Cost(high);
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (Cost(mid) <= budget) low = mid;
            else high = mid - 1;
        }
        return Cost(low);
    }
}
