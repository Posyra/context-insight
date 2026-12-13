using System.Collections.Immutable;
using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Services;

/// <summary>Numerical attribution only. An entry applies to one concrete ledger ID in one owning chat.</summary>
internal sealed class RequestIndex
{
    private const int Limit = 16384;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Batch> _chats = [];
    private int _count;
    private long _version;
    public long Version => Interlocked.Read(ref _version);

    public sealed record Batch(Guid Chat, DateTimeOffset At, IReadOnlyDictionary<Guid, Mix> Requests);

    public static Batch Prepare(SessionAnalysis analysis, CancellationToken token)
    {
        var items = new Dictionary<Guid, Mix>();
        for (var i = analysis.Head - 1; i >= 0 && items.Count < Limit; i--)
        {
            token.ThrowIfCancellationRequested();
            var step = analysis.Steps[i];
            if (step.Actual is not { IsSuccess: true, Input: > 0, Output: > 0 } actual || step.Generated is not { } output) continue;
            items.TryAdd(actual.InvocationId, step.InputMix.Plus(output));
        }
        return new(analysis.ChatId, analysis.At, items);
    }

    public void Remember(Batch batch)
    {
        lock (_gate)
        {
            if (_chats.TryGetValue(batch.Chat, out var previous))
            {
                if (previous.At > batch.At) return;
                if (previous.Requests.Count == batch.Requests.Count && previous.Requests.SequenceEqual(batch.Requests)) return;
                _count -= previous.Requests.Count;
                _chats.Remove(batch.Chat);
            }
            else if (batch.Requests.Count == 0) return;
            if (batch.Requests.Count > 0)
            {
                while (_chats.Count > 0 && (_count + batch.Requests.Count > Limit || _chats.Count >= ActivityIndex.ChatLimit))
                {
                    var oldest = _chats.MinBy(p => p.Value.At);
                    _chats.Remove(oldest.Key);
                    _count -= oldest.Value.Requests.Count;
                }
                _chats.Add(batch.Chat, batch);
                _count += batch.Requests.Count;
            }
            Interlocked.Increment(ref _version);
        }
    }

    public ImmutableDictionary<Guid, Batch> Snapshot()
    {
        lock (_gate) return _chats.ToImmutableDictionary();
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_chats.Count == 0) return;
            _chats.Clear();
            _count = 0;
            Interlocked.Increment(ref _version);
        }
    }
}
