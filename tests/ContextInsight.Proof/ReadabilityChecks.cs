using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Proof;

internal static class ReadabilityChecks
{
    public static void Run(Action<bool, string> check)
    {
        var accessible = Palette.Accessible;
        foreach (var safe in new[] { false, true })
        {
            Palette.Accessible = safe;
            check(Cats.All.Select(Palette.Of).Append(Palette.Slate).Append(Palette.Amber).All(color =>
                new[] { true, false }.All(dark =>
                {
                    var chip = Palette.Lerp(AccentText.Surface(dark), color, 0.14);
                    return AccentText.Contrast(AccentText.Readable(color, chip), chip) >= 4.5;
                })), $"tinted metric text meets 4.5:1 contrast on both sampled surfaces (accessible palette {safe})");
        }
        Palette.Accessible = accessible;
        var tabs = new Segmented(["Overview", "Commands", "Diagnostics"], icons: [TablerIconKind.ChartBar, TablerIconKind.Terminal2, TablerIconKind.Ruler2], stretch: true);
        var host = new Window { Width = 190, Height = 68, Content = tabs };
        host.Show();
        try
        {
            host.UpdateLayout();
            var items = tabs.GetVisualDescendants().OfType<Border>().Where(i => i.Focusable).ToArray();
            check(items.Length == 3 && items.Count(i => i.IsTabStop) == 1 && tabs.GetVisualDescendants().OfType<TablerIcon>().Count(i => i.IsEffectivelyVisible) == 3,
                "a narrow segmented selector switches to labeled icons with one tab stop");
            var changes = new List<int>();
            tabs.Changed += changes.Add;
            foreach (var key in new[] { Key.Left, Key.Right, Key.End, Key.Home, Key.Right })
                items[tabs.Selected].RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
            check(changes.SequenceEqual([2, 0, 2, 0, 1]) && items[1].IsTabStop && !items[2].IsTabStop,
                "segmented selectors support wrapped arrows, Home and End without stealing modifier shortcuts");
        }
        finally { host.Close(); }
    }
}
