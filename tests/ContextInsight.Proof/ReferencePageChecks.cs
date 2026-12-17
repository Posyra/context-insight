using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Everywhere.Modding.Testing;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;

namespace Posyra.ContextInsight.Proof;

internal static class ReferencePageChecks
{
    public static async Task RunAsync(IModTestContext host, SessionSnapshot snapshot, string folder, Action<bool, string> check)
    {
        var motion = Anim.Enabled;
        var chinese = Tr.Chinese;
        Anim.Enabled = false;
        var settings = new InsightSettings();
        var engine = new SessionEngine(settings, folder);
        var window = new Window { Width = 358, Height = 765 };
        var original = snapshot.Analysis;
        var data = original.References;
        var target = -1;
        engine.InspectStepRequested += i => target = i;
        IEnumerable<T> Find<T>(string id) where T : Control => window.GetVisualDescendants().OfType<T>()
            .Where(c => AutomationProperties.GetAutomationId(c) == "ContextInsight." + id);
        void Click(string id) => Find<Button>(id).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Press(Control item, Key key = Key.Enter) => item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        ActivityPage Show()
        {
            var page = new ActivityPage(engine);
            page.Update(snapshot);
            window.Content = Kit.Scroll(page.Root);
            window.UpdateLayout();
            var selector = page.Root.GetVisualDescendants().OfType<Segmented>().First();
            Press(selector.GetVisualDescendants().OfType<Border>().First(b => b.Focusable), Key.End);
            window.UpdateLayout();
            return page;
        }
        try
        {
            window.Show();
            foreach (var narrow in new[] { false, true })
            {
                Tr.Chinese = !narrow;
                var width = narrow ? 234 : 358;
                window.Width = width;
                window.PlatformImpl!.Resize(new Size(width, 765), WindowResizeReason.User);
                window.RequestedThemeVariant = narrow ? ThemeVariant.Dark : ThemeVariant.Light;
                var page = Show();
                var first = Find<Border>("McpGroup").First();
                check(Find<Border>("SkillGroup").Count() == data.SkillCount && Find<Border>("McpGroup").Count() == 2 &&
                    Find<TextBlock>("ReferenceName").Any(c => c.Text == "GitHub") && !Find<StackPanel>("ReferenceUseRows").Any(),
                    $"keyboard navigation opens both reference groups at {width}px without building hidden detail rows");
                Press(first, Key.Space);
                await host.DrainUIAsync();
                window.UpdateLayout();
                Press(Find<Border>("ReferenceLocate").First());
                check(target == data.Servers[0].Uses[^1].Step && Find<Border>("ReferenceLocate").Count() == 2,
                    "a server expands newest-first and Enter targets the exact model step");
                page.ShowSection("events");
                page.ShowSection("references");
                page.Update(snapshot with { Analysis = original with { References = data with { Servers = [.. data.Servers] } } });
                window.UpdateLayout();
                check(ReferenceEquals(first, Find<Border>("McpGroup").First()) && Find<StackPanel>("ReferenceUseRows").Any() &&
                    Find<TextBlock>("ReferenceName").All(c => c.Bounds.Width > 0 && c.TranslatePoint(new Point(c.Bounds.Width, 0), window)?.X < width - 10),
                    "unchanged streaming updates and repeated activity tab switches preserve expanded rows and label bounds");
                using var shot = new RenderTargetBitmap(new PixelSize(width, 765), new Vector(96, 96));
                shot.Render(window);
                shot.Save(Path.Combine(folder, narrow ? "references-dark-en.png" : "references-light-zh.png"), PngBitmapEncoderOptions.Default);
                Press(Find<Border>("SkillGroup").First());
                Press(Find<Border>("ReferenceLocate").First());
                var path = data.Skills[0].Source;
                check(target == data.Skills[0].Uses[^1].Step && Find<TextBlock>("ReferenceSource").Any(t => t.Text == path) &&
                    window.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text == path && t.IsEffectivelyVisible) == 1,
                    "skill drill-down shows the recorded source path and opens its own timeline step");
            }

            var selector = window.GetVisualDescendants().OfType<Segmented>().First();
            var wasCompact = !selector.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible);
            window.Width = 358;
            window.PlatformImpl!.Resize(new Size(358, 765), WindowResizeReason.User);
            await host.DrainUIAsync();
            window.UpdateLayout();
            var captions = selector.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToArray();
            check(wasCompact && captions.Length == 6 && captions[^1].Text == "References" &&
                captions.All(t => t.TextLayout.TextLines.All(line => !line.HasCollapsed)),
                "six English activity labels fit at 358px and compact icons retain keyboard access at 234px");
            var dark = Show();
            var labels = dark.Root.GetVisualDescendants().OfType<Segmented>().First().GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible).ToArray();
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light, ThemeVariant.Dark })
            {
                window.RequestedThemeVariant = theme;
                await host.DrainUIAsync();
                window.UpdateLayout();
                var surface = AccentText.Surface(theme == ThemeVariant.Dark);
                check(labels.Length == 6 && labels.All(t => t.TextLayout.TextLines.SelectMany(l => l.TextRuns).Any(r =>
                    r.Properties?.ForegroundBrush is ISolidColorBrush ink && AccentText.Contrast(ink.Color, surface) >= 4.5)),
                    $"activity tab glyphs use high-contrast ink on initial display and theme changes ({theme})");
            }
            Tr.Chinese = true;
            var active = Show();
            settings.AllowContentPreview = false;
            active.Update(snapshot);
            var hidden = window.GetVisualDescendants().OfType<Control>().SelectMany(c => new[] { (c as TextBlock)?.Text,
                AutomationProperties.GetName(c), AutomationProperties.GetHelpText(c), ToolTip.GetTip(c) as string });
            check(Find<TextBlock>("McpTotal").Single().Text == "调用 3 次" && !Find<TextBlock>("ReferenceName").Any() &&
                !hidden.OfType<string>().Any(s => s.Contains("GitHub") || s.Contains("code-review") || s.Contains("/Users/demo") || s.Contains("list_pulls")),
                "privacy changes immediately remove names, paths, tooltips and accessible details while keeping totals");
            settings.AllowContentPreview = true;
            settings.ShowTimeline = false;
            settings.ShowTools = false;
            active = Show();
            Press(Find<Border>("SkillGroup").First());
            check(!Find<Border>("McpReferences").Any() && Find<StackPanel>("ReferenceUseRows").Any() && !Find<Border>("ReferenceLocate").Any(),
                "disabling tool statistics or timeline navigation preserves noninteractive skill details");

            settings.ShowTools = settings.ShowTimeline = true;
            active = Show();
            var uses = Enumerable.Range(0, 31).Select(n => new ReferenceUse(n % original.Head, original.At, "test", n % 2 == 0)).ToImmutableArray();
            var duplicate = data with { Servers = [.. data.Servers.Select(s => s with { Name = "Docs" })] };
            active.Update(snapshot with { Analysis = original with { References = duplicate } });
            var ids = Find<TextBlock>("ReferenceName").Where(t => t.Text?.StartsWith("Docs · ", StringComparison.Ordinal) == true).ToArray();
            Press(Find<Border>("McpGroup").First());
            check(ids.Length == 2 && ids[0].Text != ids[1].Text && Find<TextBlock>("ReferenceSource").Single().Text == data.Servers[0].Source,
                "same-name servers have distinct short identifiers and reveal the full key on demand");
            var many = new ActivityReferences(0, 0, 19, 19 * uses.Length + 1, 1)
            {
                Servers = [.. Enumerable.Range(0, 19).Select(i => new ReferenceGroup(new string('A', 90) + i, $"mcp.server{i}", uses))],
                Unassigned = [new(0, original.At, "legacy", true)]
            };
            active.Update(snapshot with { Analysis = original with { References = many } });
            var groups = Find<StackPanel>("McpRows").Single();
            var bounded = groups.Children.Count == 8;
            Click("McpRowsLast");
            Press(Find<Border>("McpGroup").First());
            Click("ReferenceUseRowsLast");
            Press(Find<Border>("ReferenceLocate").Last());
            check(bounded && groups.Children.Count == 3 && Find<Border>("ReferenceLocate").Count() == 7 && target == 0 &&
                Find<TextBlock>("ReferenceName").Last().Text == "未记录服务器", "both pagination levels reach the oldest call, with unassigned calls outside the server count");
            active.Update(snapshot with { Analysis = SessionAnalysis.Empty(Guid.NewGuid()) with { Coverage = new(2, 1, 0, 0, false) } });
            check(Find<TextBlock>("SkillEmpty").Any() && Find<TextBlock>("McpEmpty").Any() && Find<TextBlock>("ReferenceCoverage").Any() &&
                !Find<Border>("ReferenceLocate").Any(), "a new chat clears old rows and distinguishes unloaded history from a complete empty branch");

            var routes = new List<string>();
            engine.NavigateRequested += routes.Add;
            engine.Preview(snapshot);
            using var ring = new RingView(engine);
            window.Content = ring.Root;
            window.UpdateLayout();
            var badges = ring.Root.GetVisualDescendants().OfType<Border>().Where(c =>
                ToolTip.GetTip(c) is string tip && (tip == $"技能 {data.SkillCount}" || tip == $"MCP {data.ServerCount}")).ToArray();
            foreach (var badge in badges) Press(badge);
            var overview = new OverviewPage(engine);
            overview.Update(snapshot);
            window.Content = Kit.Scroll(overview.Root);
            window.UpdateLayout();
            var tile = overview.Root.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Text == "技能加载");
            Press(tile.GetVisualAncestors().OfType<Border>().First(b => b.Focusable));
            check(routes.Count == 3 && routes.All(route => route == "activity:references"),
                "the skill and MCP ring badges and overview skill tile all open the reference section");
        }
        finally { window.Close(); Tr.Chinese = chinese; Anim.Enabled = motion; await engine.StopAsync(); }
    }
}
