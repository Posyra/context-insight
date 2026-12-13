using Posyra.ContextInsight.Core;

namespace Posyra.ContextInsight.Ui.Charts;

/// <summary>Dense overviews keep a real step per display column, never invent an averaged request.</summary>
internal readonly record struct TimelineColumn(int Start, int End, int Representative, int FirstFlag, int Flags)
{
    public bool Contains(int index) => index >= Start && index < End;

    public static TimelineColumn[] Build(IReadOnlyList<TimelineBar> bars, int stride)
    {
        var result = new TimelineColumn[(bars.Count + stride - 1) / stride];
        for (var start = 0; start < bars.Count; start += stride)
        {
            var end = Math.Min(start + stride, bars.Count);
            var representative = end - 1;
            var firstFlag = -1;
            var flags = 0;
            double peak = -1;
            for (var i = start; i < end; i++)
            {
                var bar = bars[i];
                if (!bar.Flags.IsDefaultOrEmpty)
                {
                    if (firstFlag < 0) firstFlag = i;
                    flags += bar.Flags.Length;
                }
                if (stride <= 1) continue;
                // Retain the largest movement, including both sides of a signed compaction.
                double extent = 0;
                foreach (var category in Cats.All) extent += Math.Abs((double)bar.Value[category]);
                if (extent < peak) continue;
                peak = extent;
                representative = i;
            }
            result[start / stride] = new(start, end, representative, firstFlag, flags);
        }
        return result;
    }
}
