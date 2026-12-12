namespace Posyra.ContextInsight.Services;

internal readonly record struct ActivitySpan(DateTimeOffset Start, DateTimeOffset? End, bool Tool);

/// <summary>Partition the union of intervals. Neither parallel calls nor time between requests counts twice.</summary>
internal sealed record SessionTiming(double ModelOnly, double ToolOnly, double Concurrent, int Omitted)
{
    public double Active => ModelOnly + ToolOnly + Concurrent;
    public static SessionTiming Measure(IEnumerable<ActivitySpan> spans, CancellationToken token)
    {
        var changes = new SortedDictionary<long, (int Models, int Tools)>();
        var omitted = 0;
        foreach (var span in spans)
        {
            token.ThrowIfCancellationRequested();
            if (span.End is not { } end || end < span.Start) { omitted++; continue; }
            if (end == span.Start) continue;
            Mark(span.Start.UtcTicks, span.Tool, 1);
            Mark(end.UtcTicks, span.Tool, -1);
        }
        int models = 0, tools = 0;
        long previous = 0, modelOnly = 0, toolOnly = 0, concurrent = 0;
        foreach (var (at, delta) in changes)
        {
            var duration = at - previous;
            if (models > 0 && tools > 0) concurrent += duration;
            else if (models > 0) modelOnly += duration;
            else if (tools > 0) toolOnly += duration;
            models += delta.Models; tools += delta.Tools; previous = at;
        }
        return new(TimeSpan.FromTicks(modelOnly).TotalSeconds, TimeSpan.FromTicks(toolOnly).TotalSeconds,
            TimeSpan.FromTicks(concurrent).TotalSeconds, omitted);

        void Mark(long at, bool tool, int change)
        {
            var entry = changes.GetValueOrDefault(at);
            changes[at] = tool ? (entry.Models, entry.Tools + change) : (entry.Models + change, entry.Tools);
        }
    }
}