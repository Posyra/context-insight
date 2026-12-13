using Microsoft.Data.Sqlite;

namespace Posyra.ContextInsight.Services;

/// <summary>Usage and coverage over the same requests. Subsets only use a denominator reported on that row.</summary>
internal readonly record struct UsageSummary(int Calls, int Reports, long Input, long Cached, long Output, long Reasoning,
    long Unsplit, int CacheReports, long CacheInput, int ReasoningReports, long ReasoningOutput)
{
    public long Total => checked(Input + Output + Unsplit);
    public double? CacheHit => CacheInput > 0 ? (double)Cached / CacheInput : null;
    public double? ReasoningShare => ReasoningOutput > 0 ? (double)Reasoning / ReasoningOutput : null;

    public UsageSummary Add(UsageTotals row)
    {
        var input = row.Input.GetValueOrDefault();
        var output = row.Output.GetValueOrDefault();
        var hasCache = row.Cached is >= 0 && row.Cached <= input && input > 0;
        var hasReasoning = row.Reasoning is >= 0 && row.Reasoning <= output && output > 0;
        checked
        {
            return new(Calls + 1, Reports + (row.Total > 0 ? 1 : 0), Input + input,
                Cached + (hasCache ? row.Cached!.Value : 0), Output + output,
                Reasoning + (hasReasoning ? row.Reasoning!.Value : 0), Unsplit + Math.Max(0, row.Total.GetValueOrDefault() - input - output),
                CacheReports + (hasCache ? 1 : 0), CacheInput + (hasCache ? input : 0),
                ReasoningReports + (hasReasoning ? 1 : 0), ReasoningOutput + (hasReasoning ? output : 0));
        }
    }

    public static UsageSummary Measure(IEnumerable<RequestInsight> requests, CancellationToken token)
    {
        UsageSummary summary = default;
        foreach (var request in requests)
        {
            token.ThrowIfCancellationRequested();
            summary = summary.Add(request.Tokens);
        }
        return summary;
    }
}

/// <summary>The two read-only queries select the same six usage fields in this order.</summary>
internal static class LedgerUsage
{
    public static UsageTotals Read(SqliteDataReader row, int start)
    {
        // The database omits the runtime's presence flags. A persisted zero cannot establish a
        // zero cache hit rate, a zero reasoning share, or a free request.
        long? Count(int offset) => !row.IsDBNull(start + offset) && row.GetInt64(start + offset) is > 0 and var n ? n : null;
        var input = Count(0);
        var cache = Count(1);
        var output = Count(2);
        var reasoning = Count(3);
        var total = Math.Max(Count(4).GetValueOrDefault(), checked(input.GetValueOrDefault() + output.GetValueOrDefault()));
        var seconds = row.IsDBNull(start + 5) ? 0 : row.GetDouble(start + 5);
        return new(input, cache <= input ? cache : null, output, reasoning <= output ? reasoning : null,
            total > 0 ? total : null, seconds > 0 && double.IsFinite(seconds) ? seconds : null);
    }
}
