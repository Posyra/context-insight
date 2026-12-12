namespace Posyra.ContextInsight.Services;

internal readonly record struct ReportedPair(decimal? First, decimal? Second, int Reports)
{
    public ReportedPair Add(long first, long second) => new((First ?? 0) + first, (Second ?? 0) + second, Reports + 1);

    public double? FirstShare => First is { } a && Second is { } b && a + b > 0 ? (double)(a / (a + b)) : null;
}

// Both components of a chart must come from the same set of requests. A missing cache
// count, for example, cannot supply a denominator for a cache count reported elsewhere.
internal sealed record SessionUsageCoverage(int Requests, ReportedPair Flow, ReportedPair Cache,
    ReportedPair Reasoning, decimal? ReportedTotal, int TotalReports)
{
    public static readonly SessionUsageCoverage Empty = new(0, default, default, default, null, 0);

    public static SessionUsageCoverage Measure(IReadOnlyCollection<RequestInsight> requests, CancellationToken token)
    {
        ReportedPair flow = default, cache = default, reasoning = default;
        decimal total = 0;
        int totalReports = 0;
        foreach (var request in requests)
        {
            token.ThrowIfCancellationRequested();
            var u = request.Tokens;
            if (u.Input is >= 0 and { } input && u.Output is >= 0 and { } output)
                flow = flow.Add(input, output);
            if (u.Input is >= 0 and { } cacheInput && u.Cached is >= 0 and { } cached && cached <= cacheInput)
                cache = cache.Add(cached, cacheInput - cached);
            if (u.Output is >= 0 and { } allOutput && u.Reasoning is >= 0 and { } thinking && thinking <= allOutput)
                reasoning = reasoning.Add(thinking, allOutput - thinking);
            if (u.Total is >= 0 and { } reported)
            {
                total += reported;
                totalReports++;
            }
        }
        return new(requests.Count, flow, cache, reasoning, totalReports == 0 ? null : total, totalReports);
    }
}