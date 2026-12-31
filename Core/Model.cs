using System.Collections.Immutable;

namespace Posyra.ContextInsight.Core;

/// <summary>Fine-grained context categories. Reasoning, Answer and ToolCalls together form the assistant group.</summary>
internal enum Cat
{
    System, Tools, User, Injected, Skills, Reasoning, Answer, ToolCalls, ToolResults, Media,
    Attachments, Summary, Reminders, AgentResults, Residual, Auxiliary
}

internal enum ItemKind
{
    PromptSection, SkillCatalog, ToolSchema, UserText, Attachment, Image, Summary, Notice, SkillLoad,
    Thinking, Answer, ToolCall, ToolResult, RetainedUser, ImageReference, ImageCaption, RuntimeReminder, AgentReport, Strategy, AttachmentFrame, ModAttachment
}

internal static class Cats
{
    public const int Count = (int)Cat.Auxiliary + 1;
    public static readonly Cat[] All = Enum.GetValues<Cat>();
    public static bool IsAssistant(Cat c) => c is Cat.Reasoning or Cat.Answer or Cat.ToolCalls;
}

/// <summary>An immutable per-category token vector.</summary>
internal readonly struct Mix : IEquatable<Mix>
{
    private readonly ImmutableArray<long> _v;
    public static readonly Mix Zero = new(ImmutableArray.CreateRange(new long[Cats.Count]));
    private Mix(ImmutableArray<long> v) => _v = v;
    private ImmutableArray<long> V => _v.IsDefault ? Zero._v : _v;
    public long this[Cat c] => V[(int)c];
    public long Total { get { long s = 0; foreach (var x in V) s += x; return s; } }
    public long Assistant => this[Cat.Reasoning] + this[Cat.Answer] + this[Cat.ToolCalls];
    public Mix Add(Cat c, long n) => n == 0 ? this : new(V.SetItem((int)c, V[(int)c] + n));
    public Mix Plus(Mix o) { var b = V.ToBuilder(); for (var i = 0; i < Cats.Count; i++) b[i] += o.V[i]; return new(b.ToImmutable()); }
    public Mix Minus(Mix o) { var b = V.ToBuilder(); for (var i = 0; i < Cats.Count; i++) b[i] -= o.V[i]; return new(b.ToImmutable()); }
    public double Share(Cat c) { var t = Total; return t > 0 ? (double)this[c] / t : 0; }
    public static Mix From(long[] values) => new(ImmutableArray.CreateRange(values));
    public static bool operator ==(Mix a, Mix b) => a.Equals(b);
    public static bool operator !=(Mix a, Mix b) => !a.Equals(b);
    public bool Equals(Mix other) => V.AsSpan().SequenceEqual(other.V.AsSpan());
    public override bool Equals(object? obj) => obj is Mix m && Equals(m);
    public override int GetHashCode() { var h = new HashCode(); foreach (var x in V) h.Add(x); return h.ToHashCode(); }
}

/// <summary>Lazily materialized content of one item. Built only when the user expands a row.</summary>
internal sealed record ItemContent(string Text, IReadOnlyList<KeyValuePair<string, string>>? Fields = null, string? Note = null);

/// <summary>
/// One piece of model input. It is present in the prompt of request indexes <c>[From, To)</c>;
/// <c>OutputOf</c> names the request that generated it, when it is model output.
/// </summary>
internal sealed record ContextItem(string Key, Cat Cat, ItemKind Kind, string Title, string? Detail, int Tokens, bool Measured,
    int From, int To, int? OutputOf, int Turn, DateTimeOffset? Time, Guid? NodeId, bool? Ok, Func<ItemContent?>? Load)
{
    public const int Open = int.MaxValue;
    public bool PresentAt(int request) => From <= request && request < To;
    /// <summary>Source label for tool schemas (plugin key), file extension for attachments, and similar chips.</summary>
    public string? Tag { get; init; }
    public bool IsProtected { get; init; }
}

/// <summary>Provider-reported usage of the model request matched to a step.</summary>
internal sealed record StepActual(Guid InvocationId, string Model, long? Input, long? Cached, long? Output, long? Reasoning,
    double? Seconds, double? GenerationSeconds, int Retries)
{
    public DateTimeOffset? Finished { get; init; }
    public bool IsSuccess { get; init; } = true;
    public long? ReportedTotal { get; init; }
    public double? TimeToFirstToken => Seconds is { } s && GenerationSeconds is { } g && s >= g ? s - g : null;
    public double? Throughput => Output is > 0 && GenerationSeconds is > 0.05 ? Output.Value / GenerationSeconds.Value : null;
    public double? CacheRatio => Input is > 0 && Cached is >= 0 && Cached <= Input ? (double)Cached.Value / Input.Value : null;
}

internal enum EventKind { Compaction, CompactionFailed, Prune, Inject, SkillLoad, ModelSwitch, Subagent, Steer, BackgroundJob, Error, Canceled }

internal sealed record ContextEvent(EventKind Kind, DateTimeOffset Time, int Step, int Turn, string Title, string? Detail,
    long? TokenDelta, Guid? NodeId, string? Tool = null);

internal sealed record StepInfo(int Index, int Turn, int IndexInTurn, Guid NodeId, DateTimeOffset Started, DateTimeOffset? Finished,
    Mix Context, Mix Delta, int OutReasoning, int OutAnswer, int OutToolCalls, int ToolCount, double ToolSeconds,
    string InBrief, string ResponseBrief, ImmutableArray<EventKind> Flags)
{
    public Mix? Attributed { get; init; }
    public Mix? AttributedDelta { get; init; }
    public Mix? Generated { get; init; }
    public long ReplayUpperBound { get; init; }
    public Mix InputMix => Attributed ?? Context;
    public Mix InputDelta => AttributedDelta ?? Delta;
    public long ToolAdjustment => Math.Max(0, InputMix[Cat.ToolCalls] - Context[Cat.ToolCalls]) +
        Math.Max(0, InputMix[Cat.ToolResults] - Context[Cat.ToolResults]);
    public StepActual? Actual { get; init; }
    public double? UsdCost { get; init; }
    public int OutputEstimate => OutReasoning + OutAnswer + OutToolCalls;
    /// <summary>Model-active seconds: the matched request when available, otherwise the span clock.</summary>
    public double? Seconds => Actual?.Seconds ?? (Finished is { } f && f >= Started ? Math.Max(0, (f - Started).TotalSeconds - ToolSeconds) : null);
}

internal sealed record TurnInfo(int Index, Guid TurnId, DateTimeOffset Started, int FirstStep, int StepCount, string UserBrief, bool Steered);

[Flags] internal enum FileUse { None = 0, Read = 1, Write = 2, Search = 4, Image = 8 }

internal sealed record FileOp(FileUse Use, string Tool, int Step, int Turn, DateTimeOffset Time, bool? Ok, int Added, int Removed, string? ItemKey);

internal sealed record FileActivity(string Path, ImmutableArray<FileOp> Ops)
{
    public int Reads => Ops.Count(o => o.Use == FileUse.Read);
    public int Writes => Ops.Count(o => o.Use == FileUse.Write);
    public int Searches => Ops.Count(o => o.Use == FileUse.Search);
    public int Images => Ops.Count(o => o.Use == FileUse.Image);
    public int Added => Ops.Sum(o => o.Added);
    public int Removed => Ops.Sum(o => o.Removed);
    public FileUse Uses => Ops.Aggregate(FileUse.None, (a, o) => a | o.Use);
    public DateTimeOffset Latest => Ops.Max(o => o.Time);
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('/', '\\').Replace('\\', '/')) is { Length: > 0 } n ? n : Path;
    public string Directory => Path.Length > Name.Length ? Path[..^Name.Length] : string.Empty;
}

internal sealed record CommandRun(string Command, string? Description, string Tool, int Step, int Turn, DateTimeOffset Time,
    double? Seconds, int? ExitCode, bool? Ok, bool Running, ImmutableArray<string> Programs, string? ItemKey);

internal sealed record WebAccess(bool IsSearch, string Target, int Step, int Turn, DateTimeOffset Time, bool? Ok, int ResultTokens);

internal sealed record ToolStat(string Name, string? Plugin, int Calls, int Failures, long ResultTokens, long ArgTokens, double Seconds, DateTimeOffset Latest);

internal sealed record AgentInfo(Guid ChatId, string Title, int ParentStep, int ParentTurn, DateTimeOffset Started, DateTimeOffset? Finished,
    bool Running, bool Failed, Mix Context, int Steps, int Tools, long Input, long Cached, long Output, long Reasoning, string? Model,
    string Brief, string Report, int Depth)
{
    public double? UsdCost { get; init; }
    public long? ContextLimit { get; init; }
    public long? LastWindow { get; init; }
    public long? RecordedTokens { get; init; }
    public double? CacheRatio { get; init; }
    public int Requests { get; init; }
    public int Priced { get; init; }
    public int ReportTokens { get; init; }
    public Guid? ParentChatId { get; init; }
    // Null distinguishes legacy, embedded one-off conversations from branch-linked agents.
    public ImmutableHashSet<Guid>? BranchNodes { get; init; }
    // A later unloaded parent may have continued this child. Its previous window is not current.
    public Guid? LatestAssistantId { get; init; }
    public int Turns { get; init; }
    public bool Partial { get; init; }
    public bool Canceled { get; init; }
    public double? ActiveSeconds { get; init; }
    public double Seconds => ActiveSeconds ?? Math.Max(0, ((Finished ?? DateTimeOffset.UtcNow) - Started).TotalSeconds);
}

/// <summary>Seconds of observed activity, partitioned without double counting.</summary>
internal sealed record TimingMix(double Waiting, double Thinking, double Answering, double ToolArgs, double ToolRuns, double Other)
{
    public static readonly TimingMix Empty = new(0, 0, 0, 0, 0, 0);
    public double Total => Waiting + Thinking + Answering + ToolArgs + ToolRuns + Other;
}

internal enum PrefixSource { Unavailable, Live, Observed, Stored, Configured }

/// <summary>Where the system prompt and tool definitions of the analysis came from.</summary>
internal sealed record PrefixInfo(PrefixSource Source, int SystemTokens, int SkillTokens, int ToolTokens, int ToolCount, string? Model,
    string? Note)
{
    public static readonly PrefixInfo None = new(PrefixSource.Unavailable, 0, 0, 0, 0, null, null);
}

internal sealed record AnalysisCoverage(int Nodes, int Unloaded, int Unmeasured, int Images, bool RoundLimited)
{
    public int ProtectedBlocks { get; init; }
    public int ModAttachments { get; init; }
    public int OmittedReasoning { get; init; }
    public int OffloadedImages { get; init; }
}

/// <summary>The complete immutable reading of one conversation branch.</summary>
internal sealed record SessionAnalysis(Guid ChatId, string Title, DateTimeOffset At, long Revision,
    ImmutableArray<ContextItem> Items, ImmutableArray<StepInfo> Steps, ImmutableArray<TurnInfo> Turns,
    ImmutableArray<ContextEvent> Events, ImmutableArray<FileActivity> Files, ImmutableArray<CommandRun> Commands,
    ImmutableArray<WebAccess> Web, ImmutableArray<ToolStat> Tools, ImmutableArray<AgentInfo> Agents,
    Mix Current, TimingMix Timing, PrefixInfo Prefix, AnalysisCoverage Coverage, ActivityReferences References)
{
    public int SkillLoads => References.SkillLoads;
    public Guid TailId { get; init; }
    public Mix Billed { get; init; }
    public ImmutableArray<Guid> ChildIds => [.. Agents.Select(a => a.ChatId).Where(id => id != ChatId && id != Guid.Empty).Distinct().Order()];
    public static SessionAnalysis Empty(Guid id) => new(id, string.Empty, DateTimeOffset.UtcNow, -1, [], [], [], [], [], [], [], [], [],
        Mix.Zero, TimingMix.Empty, PrefixInfo.None, new(0, 0, 0, 0, false), ActivityReferences.Empty);
    /// <summary>The virtual request index that represents the next prompt.</summary>
    public int Head => Steps.Length;
    public IEnumerable<ContextItem> ItemsAt(int request) => Items.Where(i => i.PresentAt(request));
    public Mix MixAt(int request) => request >= Head ? Current : request < 0 ? Mix.Zero : Steps[request].Context;
    public int FailedTools => Tools.Sum(t => t.Failures);
    public int ToolCalls => Tools.Sum(t => t.Calls);
}
