namespace Posyra.ContextInsight.Core;

/// <summary>Compares membership at two actual request boundaries, including the virtual next prompt.</summary>
internal sealed record RequestComparison(int Index, int Baseline, Mix Current, Mix Previous,
    ContextItem[] Present, ContextItem[] Added, ContextItem[] Removed)
{
    public long Delta => Current.Total - Previous.Total;

    public static RequestComparison At(SessionAnalysis analysis, int request, bool byTurn)
    {
        var index = Math.Clamp(request, 0, analysis.Head);
        var baseline = index - 1;
        if (byTurn && index > 0 && !analysis.Turns.IsEmpty)
        {
            var turn = index == analysis.Head ? analysis.Turns[^1] : analysis.Turns[analysis.Steps[index].Turn];
            baseline = turn.FirstStep - 1;
        }
        var present = new List<ContextItem>();
        var added = new List<ContextItem>();
        var removed = new List<ContextItem>();
        foreach (var item in analysis.Items)
        {
            var before = baseline >= 0 && item.PresentAt(baseline);
            if (item.PresentAt(index))
            {
                present.Add(item);
                if (!before) added.Add(item);
            }
            else if (before) removed.Add(item);
        }
        return new(index, baseline, analysis.MixAt(index), analysis.MixAt(baseline), [.. present], [.. added], [.. removed]);
    }
}
