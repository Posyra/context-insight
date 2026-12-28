using System.Text.Json;
using System.Text.Json.Serialization;

namespace Posyra.ContextInsight.Services;

/// <summary>Reference prices in USD per million tokens, resolved per request and input tier.</summary>
internal sealed class SessionPricing
{
    private readonly Dictionary<string, List<ReferenceRate?>> _prices = new(StringComparer.OrdinalIgnoreCase);
    private SessionPricing() { }

    public static SessionPricing Read(string cacheDirectory)
    {
        var table = new SessionPricing();
        try
        {
            using var stream = File.OpenRead(Path.Combine(cacheDirectory, "models-dev.json"));
            var catalog = JsonSerializer.Deserialize(stream, PricingJson.Default.PriceCatalog);
            if (catalog?.Providers is null) return table;
            foreach (var (provider, definition) in catalog.Providers)
            foreach (var (id, model) in definition?.Models ?? [])
            {
                var keys = Names(provider, id).Concat(Names(provider, model?.Id)).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var key in keys)
                {
                    if (!table._prices.TryGetValue(key, out var candidates)) table._prices[key] = candidates = [];
                    // A provider without a quote is still a possible match for an unqualified ID.
                    candidates.Add(model?.Cost);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return table;
    }

    private static IEnumerable<string> Names(string provider, string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) yield break;
        yield return id;
        yield return provider + "/" + id;
        var slash = id.LastIndexOf('/');
        if (slash >= 0 && slash + 1 < id.Length) yield return id[(slash + 1)..];
    }

    public double? Estimate(RequestInsight request)
    {
        if (!_prices.TryGetValue(request.Model, out var candidates) || request.Tokens.Input is not { } input ||
            request.Tokens.Output is not { } output || input < 0 || output < 0 ||
            request.Tokens.Total > (decimal)input + output) return null;
        var cached = request.Tokens.Cached;
        if (cached < 0 || cached > input) return null;
        double? result = null;
        foreach (var c in candidates)
        {
            if (c is null) return null;
            var rate = (c.Input, c.Output, c.CacheRead);
            if (c.Tiers is { } tiers)
            {
                var match = tiers.OfType<ReferenceTier>().Where(t => t.Tier is { Type: "context", Size: > 0 } b && input > b.Size)
                    .GroupBy(t => t.Tier!.Size).MaxBy(group => group.Key);
                if (match is not null)
                {
                    var first = match.First();
                    rate = (first.Input, first.Output, first.CacheRead);
                    if (match.Any(t => (t.Input, t.Output, t.CacheRead) != rate)) return null;
                }
            }
            else if (input > 200_000 && c.ContextOver200K is { } over) rate = (over.Input, over.Output, over.CacheRead);
            if (rate.Input is not >= 0 || rate.Output is not >= 0 || rate.CacheRead is < 0) return null;
            if (input > 0 && cached is null && rate.CacheRead != rate.Input) return null;
            if (cached > 0 && rate.CacheRead is null) return null;
            var hits = cached.GetValueOrDefault();
            var amount = ((input - hits) * rate.Input.Value + hits * (rate.CacheRead ?? rate.Input.Value) + output * rate.Output.Value) / 1_000_000d;
            if (!double.IsFinite(amount) || (result.HasValue && result.Value != amount)) return null;
            result = amount;
        }
        return result;
    }
}

// The on-disk cache is shared across host versions. Read only price fields rather than
// loading a whole provider catalog or binding the mod to a version-specific AI model type.
internal sealed record PriceCatalog(Dictionary<string, PriceProvider?>? Providers);
internal sealed record PriceProvider(Dictionary<string, PriceModel?>? Models);
internal sealed record PriceModel(string? Id, ReferenceRate? Cost);
internal sealed record TierBoundary(string? Type, int Size);
internal sealed record ReferenceTier(TierBoundary? Tier, double? Input, double? Output, double? CacheRead);
internal sealed record ReferenceRate(double? Input, double? Output, double? CacheRead, ReferenceTier?[]? Tiers,
    [property: JsonPropertyName("context_over_200k")] ReferenceRate? ContextOver200K);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(PriceCatalog))]
internal sealed partial class PricingJson : JsonSerializerContext;
