using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Proof;

internal static class PricingChecks
{
    public static void Run(string profile, Action<bool, string> check)
    {
        var directory = Directory.CreateDirectory(Path.Combine(profile, "price-catalog")).FullName;
        var path = Path.Combine(directory, "models-dev.json");
        File.WriteAllText(path, """
            {"Version":1,"Providers":{"a":{"models":{
                "tiered":{"id":"alias","cost":{"input":1,"output":1,"cache_read":0.5,"tiers":[
                    {"tier":{"type":"context","size":100},"input":4,"output":6,"cache_read":2},
                    {"tier":{"type":"context","size":300},"input":7,"output":9,"cache_read":3}]}},
                "legacy":{"cost":{"input":1,"output":2,"context_over_200k":{"input":3,"output":4}}},
                "empty":{"cost":{"input":1,"output":2,"tiers":[],"context_over_200k":{"input":3,"output":4}}},
                "unknown":null,"shared":{"cost":{"input":1,"output":2}}}},
                "b":{"models":{"shared":{"cost":{"input":3,"output":4}}}}}}
            """);
        var prices = SessionPricing.Read(directory);
        double? Quote(string name, int input, int? hits = 0) => prices.Estimate(new(null, name, default, new(input, hits, 10, 0, input + 10, null)));
        check(Quote("a/alias", 100, 2) == 109d / 1e6 && Quote("tiered", 101, 2) == 460d / 1e6 &&
            Quote("tiered", 301, 2) == 2189d / 1e6, "the local catalog preserves model aliases, strict tier boundaries and cache reads");
        check(Quote("legacy", 200_001) == 600043d / 1e6 && Quote("empty", 200_001) == 200021d / 1e6,
            "only missing context tiers allow the legacy 200k fallback");
        check(Quote("unknown", 20) is null && Quote("shared", 10) is null && Quote("tiered", 80, null) is null &&
            Quote("b/shared", 10) == 70d / 1e6, "ambiguous or incomplete catalog prices stay unknown");
        File.WriteAllText(path, "{\"Providers\":");
        check(SessionPricing.Read(directory).Estimate(new(null, "legacy", default, new(10, 0, 2, null, 12, null))) is null,
            "an interrupted catalog refresh cannot invent a reference price");
    }
}
