namespace Posyra.ContextInsight.Core;

/// <summary>
/// Estimates visual tokens from the host's prepared preview dimensions at default detail.
/// Never opens a file or a remote URI. Unknown routes retain an explicit unmeasured image.
/// </summary>
internal static class ImageEstimate
{
    public static int? Tokens(string? model, int? width, int? height)
    {
        if (string.IsNullOrEmpty(model) || width is not (> 0 and <= 65535) || height is not (> 0 and <= 65535)) return null;
        var id = model[(model.LastIndexOf('/') + 1)..].ToLowerInvariant();
        var w = width.Value;
        var h = height.Value;
        if (id.StartsWith("gemini-", StringComparison.Ordinal)) return Grid(w, h, 768) * 258;
        if (id.StartsWith("claude-", StringComparison.Ordinal))
        {
            var highResolution = id.Contains("-4-7") || id.Contains("-4.7") || id.Contains("-4-8") || id.Contains("-4.8") || id.Contains("-5-") || id.Contains("-5.");
            return highResolution ? Patches(w, h, 28, 2576, 4784) : Patches(w, h, 28, 1568, 1568);
        }
        return id switch
        {
            "gpt-4o" or "gpt-4.1" => Tiles(w, h, 85, 170),
            "gpt-4o-mini" => Tiles(w, h, 2833, 5667),
            "gpt-5.1" => Tiles(w, h, 70, 140),
            "gpt-4.1-mini" => (int)Math.Ceiling(Patches(w, h, 32, 2048, 6144) * 1.62),
            "gpt-5.2" => (int)Math.Ceiling(Patches(w, h, 32, 2048, 6144) * 1.2),
            "gpt-5.4" or "gpt-5.4-mini" or "gpt-5.4-nano" => (int)Math.Ceiling(Patches(w, h, 32, 2048, 2500) * 1.2),
            "gpt-5.5" => (int)Math.Ceiling(Patches(w, h, 32, 6000, 10000) * 1.2),
            "gpt-6-astra" or "gpt-5.6-sol" or "gpt-5.6-terra" or "gpt-5.6-luna" when Grid(w, h, 32) <= 30000 =>
                (int)Math.Ceiling(Grid(w, h, 32) * 1.2),
            _ => null
        };
    }

    private static int Grid(int w, int h, int size) => ((w + size - 1) / size) * ((h + size - 1) / size);

    private static int Tiles(int w, int h, int baseTokens, int perTile)
    {
        var scale = Math.Min(1, Math.Min(2048d / Math.Max(w, h), 768d / Math.Min(w, h)));
        return baseTokens + Grid(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)), 512) * perTile;
    }

    private static int Patches(int w, int h, int size, int edge, int budget)
    {
        // Search the longest edge that fits both constraints, preserving aspect ratio.
        var longer = Math.Max(w, h);
        var ratio = (double)Math.Min(w, h) / longer;
        var low = 1;
        var high = Math.Min(edge, longer);
        int Cost(int length) => Grid(length, Math.Max(1, (int)Math.Round(length * ratio)), size);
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
