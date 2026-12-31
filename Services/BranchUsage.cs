using System.Runtime.CompilerServices;
using Everywhere.Chat;
using Everywhere.Harness;

namespace Posyra.ContextInsight.Services;

/// <summary>
/// The host's latest provider reading survives SelectChildAsync. Keep it for extensions of the
/// measured path and when returning to that branch, never for a sibling or a shorter path.
/// </summary>
internal sealed class BranchUsage
{
    private sealed class Anchor
    {
        public DateTimeOffset? MeasuredAt;
        public int Position;
        public Guid Node;
    }

    private readonly ConditionalWeakTable<ChatData, Anchor> _anchors = new();

    public ContextUsageSnapshot Read(ChatContext context)
    {
        var anchor = _anchors.GetOrCreateValue(context.Data);
        lock (anchor)
        {
            var usage = context.ContextUsage.Snapshot;
            if (usage.UpdatedAt is null) return usage;
            var path = context.Data.SelectedNodes;
            // UpdateModel preserves UpdatedAt and must not reassign an earlier measurement.
            if (usage.UpdatedAt != anchor.MeasuredAt)
            {
                anchor.MeasuredAt = usage.UpdatedAt;
                anchor.Position = path.Count - 1;
                anchor.Node = path[^1].Id;
            }
            return path.Count > anchor.Position && path[anchor.Position].Id == anchor.Node ? usage :
                ContextUsageSnapshot.NotMeasured with { ContextLimit = usage.ContextLimit, ModelId = usage.ModelId };
        }
    }
}
