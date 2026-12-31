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

    public void Observe(ChatContext context) => Read(context, observed: true);

    public ContextUsageSnapshot Read(ChatContext context) => Read(context, observed: false);

    private ContextUsageSnapshot Read(ChatContext context, bool observed)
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
                // On hot activation the last measured branch may already be hidden. Only trust a
                // pre-existing report on a fork when the visible reply confirms the same counts.
                anchor.Position = observed || CanRestore(path, usage) ? path.Count - 1 : -1;
                anchor.Node = path[^1].Id;
            }
            return anchor.Position >= 0 && path.Count > anchor.Position && path[anchor.Position].Id == anchor.Node ? usage :
                ContextUsageSnapshot.NotMeasured with { ContextLimit = usage.ContextLimit, ModelId = usage.ModelId };
        }
    }

    public static bool IsLinear(IReadOnlyList<ChatMessageNode> path) =>
        path.Count > 0 && path[^1].Children.Count == 0 && !path.Any(n => n.Children.Count > 1);

    private static bool CanRestore(IReadOnlyList<ChatMessageNode> path, ContextUsageSnapshot usage)
    {
        if (IsLinear(path)) return true;
        if (usage.TotalTokenCount is not > 0 || path[^1] is not { IsMessageLoaded: true, Message: AssistantChatMessage reply }) return false;
        var details = reply.UsageDetails;
        return details.TotalTokenCount == usage.TotalTokenCount && details.InputTokenCount == usage.InputTokenCount &&
            details.OutputTokenCount == usage.OutputTokenCount && details.CachedInputTokenCount == usage.CachedInputTokenCount &&
            details.ReasoningTokenCount == usage.ReasoningTokenCount;
    }
}
