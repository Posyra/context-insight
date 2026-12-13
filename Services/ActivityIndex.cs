using System.Collections.Immutable;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

/// <summary>
/// A bounded, memory-only index of names from the latest loaded branch of each visited chat.
/// Never retains the analysis, an argument, an item loader, a transcript, a path or a command.
/// </summary>
internal sealed class ActivityIndex
{
    internal const int ChatLimit = 256;
    private const int DailyRowLimit = 1024;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Sample> _samples = [];
    private readonly Dictionary<Guid, ImmutableArray<Guid>> _children = [];
    private long _version;
    private Scope _scope;

    internal readonly record struct Scope(bool Skills, bool Programs)
    {
        public static Scope From(InsightSettings settings) => settings is { ShowDashboard: true, ShowRankings: true, AllowContentPreview: true }
            ? new(settings.ShowSkillRanking, settings.ShowProgramRanking) : default;
    }

    internal readonly record struct Entry(bool IsSkill, string Name, DateOnly Day, int Count, long LastAt);
    internal sealed record Sample(Guid ChatId, DateTimeOffset At, Scope Scope, ImmutableArray<Entry> Entries, bool Partial);
    public RequestIndex Requests { get; } = new();
    public long Version => Interlocked.Read(ref _version) + Requests.Version;

    // Older host builds left some nested executions without TurnEventId. Use only explicit child
    // identities from loaded display blocks. This part is numeric and independent of name previews.
    public void RememberChildren(Guid parent, ImmutableArray<Guid> children)
    {
        lock (_gate)
        {
            if (_children.TryGetValue(parent, out var known) && children.AsSpan().SequenceEqual(known.AsSpan())) return;
            if (children.IsEmpty)
            {
                if (!_children.Remove(parent)) return;
            }
            else
            {
                if (!_children.ContainsKey(parent) && _children.Count >= ChatLimit) _children.Remove(_children.Keys.First());
                _children[parent] = children;
            }
            Interlocked.Increment(ref _version);
        }
    }

    public Dictionary<Guid, Guid> ParentMap()
    {
        var parents = new Dictionary<Guid, Guid>();
        lock (_gate)
            foreach (var (parent, children) in _children)
                foreach (var id in children)
                    if (!parents.TryAdd(id, parent) && parents[id] != parent) parents[id] = Guid.Empty;
        return parents;
    }

    public void Clear()
    {
        Requests.Clear();
        lock (_gate)
        {
            _samples.Clear();
            _children.Clear();
            _scope = default;
            Interlocked.Increment(ref _version);
        }
    }

    public void Configure(Scope scope)
    {
        lock (_gate)
        {
            if (_scope == scope) return;
            _scope = scope;
            if (scope == default) _samples.Clear();
            else
            {
                foreach (var (id, sample) in _samples)
                    _samples[id] = sample with { Entries = [.. sample.Entries.Where(e => e.IsSkill ? scope.Skills : scope.Programs)] };
            }
            Interlocked.Increment(ref _version);
        }
    }

    public static Sample? Prepare(SessionAnalysis analysis, bool temporary, Scope scope)
    {
        if (temporary || scope == default || analysis.ChatId == Guid.Empty || analysis.Revision < 0) return null;
        var groups = new Dictionary<(bool, string, DateOnly), Entry>();
        if (scope.Skills)
            foreach (var item in analysis.Events)
                if (item.Kind == EventKind.SkillLoad) Add(true, item.Title, item.Time);
        if (scope.Programs)
            foreach (var command in analysis.Commands)
                foreach (var name in command.Programs) Add(false, name, command.Time);
        return new(analysis.ChatId, analysis.At, scope, [.. groups.Values.OrderByDescending(e => e.LastAt).Take(DailyRowLimit)],
            analysis.Coverage.Unloaded > 0 || groups.Count > DailyRowLimit);

        void Add(bool skill, string name, DateTimeOffset when)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.AsSpan().ContainsAny('/', '\\') || name.Any(char.IsControl)) return;
            var day = DateOnly.FromDateTime(when.LocalDateTime);
            var key = (skill, name, day);
            var previous = groups.GetValueOrDefault(key);
            groups[key] = new(skill, name, day, previous.Count + 1, Math.Max(previous.LastAt, when.UtcTicks));
        }
    }

    public void Update(Sample? sample)
    {
        if (sample is null) return;
        lock (_gate)
        {
            if (sample.Scope != _scope) return;
            if (_samples.TryGetValue(sample.ChatId, out var previous))
            {
                if (previous.At > sample.At) return;
                _samples[sample.ChatId] = sample;
                if (previous.Partial == sample.Partial && previous.Entries.AsSpan().SequenceEqual(sample.Entries.AsSpan())) return;
            }
            else
            {
                if (_samples.Count == ChatLimit) _samples.Remove(_samples.MinBy(p => p.Value.At).Key);
                _samples.Add(sample.ChatId, sample);
            }
            Interlocked.Increment(ref _version);
        }
    }

    public ActivityRanks Rank(GlobalStats stats, CancellationToken token)
    {
        Sample[] samples;
        lock (_gate) samples = [.. _samples.Values];
        if (samples.Length == 0) return ActivityRanks.Empty;
        var chats = stats.Chats.ToDictionary(c => c.Id);
        var skills = new Dictionary<string, GlobalBucket>(StringComparer.Ordinal);
        var programs = new Dictionary<string, GlobalBucket>(StringComparer.Ordinal);
        int covered = 0, partial = 0;
        foreach (var sample in samples)
        {
            token.ThrowIfCancellationRequested();
            if (!chats.TryGetValue(sample.ChatId, out var chat)) continue;
            covered++;
            if (sample.Partial) partial++;
            foreach (var row in sample.Entries)
            {
                if (!stats.Query.Contains(row.Day)) continue;
                var ranking = row.IsSkill ? skills : programs;
                if (!ranking.TryGetValue(row.Name, out var item)) ranking[row.Name] = item = new(row.Name);
                item.Calls += row.Count;
                item.LastAt = Math.Max(item.LastAt, row.LastAt);
                (row.IsSkill ? chat.Skills : chat.Programs).Add(row.Name);
            }
        }
        return new(covered, partial, Sort(skills), Sort(programs));

        static ImmutableArray<GlobalBucket> Sort(Dictionary<string, GlobalBucket> items) =>
            [.. items.Values.OrderByDescending(b => b.Calls).ThenByDescending(b => b.LastAt).ThenBy(b => b.Name, StringComparer.Ordinal)];
    }
}

internal sealed record ActivityRanks(int Chats, int Partial, ImmutableArray<GlobalBucket> Skills, ImmutableArray<GlobalBucket> Programs)
{
    public static readonly ActivityRanks Empty = new(0, 0, [], []);
}
