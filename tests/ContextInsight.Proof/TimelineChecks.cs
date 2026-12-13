using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;

namespace Posyra.ContextInsight.Proof;

internal static class TimelineChecks
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var large = new TimelineBar[12000];
        for (var i = 0; i < large.Length; i++)
        {
            var compact = i % 503 == 0;
            var mix = Mix.Zero.Add(Cat.Answer, i % 79).Add(Cat.ToolResults, compact ? -4250 : 32 + i % 240);
            large[i] = new($"Step {i}", mix, i % 53 == 0 ? null : i % 117, compact ? [EventKind.Compaction] : [], i / 95);
        }
        var columns = TimelineColumn.Build(large, 45);
        check(columns.Sum(c => c.End - c.Start) == large.Length && columns.Sum(c => c.Flags) == large.Count(b => !b.Flags.IsEmpty) &&
            columns.All(c => c.Contains(c.Representative) && (c.Flags == 0 || large[c.Representative].Value.Total < 0)),
            "dense chart columns cover every step and retain compaction peaks and event counts");
        var motion = Anim.Enabled;
        Anim.Enabled = false;
        var timeline = new TimelineChart { FitAll = true };
        var frame = new Border { Child = timeline, Padding = new Thickness(12) }.Bind(Border.BackgroundProperty, K.Window);
        var host = new Window { Width = 680, Height = 286, Content = frame };
        try
        {
            host.Show();
            timeline.Set(large, true);
            host.UpdateLayout();
            var size = new PixelSize(680, 286);
            using var image = new RenderTargetBitmap(size, new Vector(96, 96));
            image.Render(frame);
            image.Save(Path.Combine(directory, "timeline-overview.png"), PngBitmapEncoderOptions.Default);
            check(timeline.DisplayColumnCount <= timeline.Bounds.Width && timeline.DisplayColumnCount > 400,
                $"12,000 steps render in {timeline.DisplayColumnCount} overview columns");
            var selected = new List<int>();
            timeline.Picked += selected.Add;
            foreach (var key in new[] { Key.End, Key.Left, Key.Home, Key.Right })
                timeline.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
            check(selected.SequenceEqual([11999, 11998, 0, 1]), "keyboard selection reaches individual requests inside dense groups");
            timeline.Select(-1);
            var at = new Point(308, 130);
            timeline.Zoom(100, at.X);
            image.Render(frame);
            var before = timeline.IndexAt(at);
            timeline.Zoom(1.75, at.X);
            image.Render(frame);
            check(timeline.Zoomed && before == timeline.IndexAt(at) && before is > 1000 and < 10000, "timeline zoom keeps the request under the pointer stable");
            var clock = Stopwatch.StartNew();
            for (var n = 0; n < 15; n++) { timeline.Select(6000 + n); image.Render(frame); }
            Console.WriteLine($"INFO  Zoomed 12,000-step timeline: {clock.Elapsed.TotalMilliseconds / 15:0.00} ms/render including software bitmap");
            timeline.ResetZoom();
            timeline.Set([large[0]], true, true);
            image.Render(frame);
            check(!timeline.Zoomed && timeline.Selected == -1 && timeline.DisplayColumnCount == 1,
                "changing to a one-step branch drops stale hover, selection and zoom coordinates");
        }
        finally { host.Close(); Anim.Enabled = motion; }
    }
}
