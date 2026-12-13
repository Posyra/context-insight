using Everywhere.Statistics;

namespace Posyra.ContextInsight.Services;

internal sealed record UsageTotals(long? Input, long? Cached, long? Output, long? Reasoning, long? Total, double? GenerationSeconds);

internal sealed record TurnInsight(Guid NodeId, DateTimeOffset Started, string Model, UsageTotals Tokens,
    int Calls, int ToolCalls, int Failures, int Cancellations, double? ElapsedSeconds, double? ToolSeconds)
{
    public double? SampledTokensPerSecond { get; init; }
    public double? ReportedCacheRatio { get; init; }
    public bool InProgress { get; init; }
}

internal sealed record RequestInsight(Guid? NodeId, string Model, DateTimeOffset Started, UsageTotals Tokens)
{
    public Guid? InvocationId { get; init; }
    public Guid? OriginChatId { get; init; }
    public bool Succeeded { get; init; }
    public StatisticsModelInvocationPurpose? Purpose { get; init; }
}

internal sealed record SessionTool(string Name, int Calls, double? Seconds, int Failures);
internal sealed record SessionDay(DateOnly Day, long? Tokens, int Calls);
internal sealed record VisualSource(int Source, int Events, long Elements, long Screenshots, long Images, DateTimeOffset Latest);

internal sealed record SessionHistory(Guid ChatId, IReadOnlyDictionary<Guid, TurnInsight> Turns, UsageTotals Tokens,
    int Calls, int Failures, int Cancellations, IReadOnlyList<SessionTool> Tools, IReadOnlyList<SessionDay> Days,
    int VisualEvents, long Elements, long Screenshots, long Images, string? Notice)
{
    public IReadOnlyList<RequestInsight> Requests { get; init; } = [];
    public SessionTimeline Timeline { get; init; } = SessionTimeline.Empty;
    public IReadOnlyList<VisualSource> VisualSources { get; init; } = [];
    public UsageSummary? UsageCoverage { get; init; }
    public SessionTiming? Timing { get; init; }
}

internal sealed record WindowInsight(string? Model, string Source, long? Used, long? Capacity, long? Cached,
    long? Input, long? Output, long? Reasoning, DateTimeOffset? MeasuredAt, bool AwaitingMeasurement, int? CompressionPercent);
