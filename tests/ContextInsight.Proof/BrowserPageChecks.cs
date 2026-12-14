using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;
using Tabler.Avalonia;

namespace Posyra.ContextInsight.Proof;

internal static class BrowserPageChecks
{
    private static readonly Cat[] Categories = [Cat.System, Cat.Tools, Cat.User, Cat.Skills, Cat.Reasoning, Cat.Answer, Cat.Attachments];

    public static SessionAnalysis Expand(BrowserPage page, SessionAnalysis source)
    {
        // Keep every expanded group visible in the narrow screenshot.
        var items = source.ItemsAt(source.Turns[1].FirstStep)
            .Where(i => i.Load is not null && Categories.Contains(i.Cat) && i.Kind != ItemKind.SkillLoad)
            .DistinctBy(i => (i.Cat, i.Cat == Cat.System ? i.Title : null))
            .Select(i => i with { From = 0, To = ContextItem.Open }).ToArray();
        var analysis = SessionAnalysis.Empty(source.ChatId) with
        {
            Items = [.. items], Current = items.Aggregate(Mix.Zero, (mix, item) => mix.Add(item.Cat, item.Tokens)),
            Prefix = source.Prefix
        };
        page.Update(SessionSnapshot.Empty with { Analysis = analysis });
        foreach (var category in Categories)
        {
            var label = page.Root.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == Tr.Name(category));
            Header(label).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        }
        return analysis;
    }

    public static void CheckRows(Control page, SessionAnalysis analysis, Action<bool, string> check)
    {
        var labels = page.GetVisualDescendants().OfType<TextBlock>().ToArray();
        foreach (var item in analysis.Items)
        {
            var caption = labels.Single(t => t.Text == (item.Cat is Cat.System or Cat.Tools ? item.Title : item.Detail ?? item.Title));
            var row = Header(caption);
            var fields = row.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var count = fields.Single(t => t.Text == Fmt.Approx(item.Tokens));
            Rect Bounds(Control control) => new(control.TranslatePoint(default, row)!.Value, control.Bounds.Size);
            if (item.Cat == Cat.Tools)
            {
                var detail = fields.Single(t => t.Text == item.Detail);
                check(Bounds(detail).Top >= Bounds(caption).Bottom && Math.Abs(Bounds(caption).Center.Y - Bounds(count).Center.Y) <= 1,
                    $"tool descriptions stay below the name and count at {page.Bounds.Width}px");
                continue;
            }
            var arrow = row.GetVisualDescendants().OfType<TablerIcon>().Single();
            var trailing = item.Time is null ? count : fields.Single(t => t.Text == Fmt.Clock(item.Time));
            var y = Bounds(arrow).Center.Y;
            check(caption.Bounds.Width > 0 && Bounds(caption).Right < Bounds(trailing).Left && Bounds(count).Right <= row.Bounds.Width &&
                fields.All(t => Math.Abs(Bounds(t).Center.Y - y) <= 1),
                $"{item.Kind} caption, time and count align with the browser arrow without overlap at {page.Bounds.Width}px");
        }
    }

    private static Border Header(Control child) => child.GetVisualAncestors().OfType<Border>().First(b => b.Focusable);
}
