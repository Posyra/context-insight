using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Everywhere.Modding.Testing;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;

namespace Posyra.ContextInsight.Proof;

internal static class ActivityPageChecks
{
    public static async Task RunAsync(IModTestContext host, SessionSnapshot source, string folder, Action<bool, string> check)
    {
        var motion = Anim.Enabled;
        Anim.Enabled = false;
        const int count = 143;
        var now = source.Analysis.At;
        var numbers = Enumerable.Range(0, count);
        var longCommand = "echo " + new string('x', 20_000);
        var analysis = source.Analysis with
        {
            Events = [.. numbers.Select(i => new ContextEvent(EventKind.Inject, now.AddSeconds(i), i % 20, 1, $"context-{i}", "A new context item", 10, null))],
            Files = [.. numbers.Select(i => new FileActivity($"/project/src/Utilities/ResourceParser{i}.cs",
                [new(FileUse.Read, "read_file", i % 20, 0, now.AddSeconds(i), true, 0, 0, null),
                 new(FileUse.Write, "apply_patch", i % 20, 0, now.AddSeconds(i), true, 230 + i, 52, null)]))],
            Web = [.. numbers.Select(i => new WebAccess(false, $"example.invalid/page-{i}", i % 20, 1, now.AddSeconds(i), true, 4214))],
            Tools = [.. numbers.Select(i => new ToolStat($"tool-{i}", "local", i + 1, 0, i * 500L, i * 10L, 3, now))],
            Commands = [.. numbers.Select(i => new CommandRun(i == count - 1 ? longCommand : i < 17 ? $"dotnet test project-{i}" : $"echo dotnet arg-{i}",
                null, "terminal", i % 20, 1, now.AddSeconds(i), i == 2 ? 16 : 1.2, i == 2 ? 1 : 0, i != 2, false, [i < 17 ? "dotnet" : "echo"], null))]
        };
        var engine = new SessionEngine(new() { BrowserPreviewChars = 500 }, folder);
        var page = new ActivityPage(engine);
        var scroll = Kit.Scroll(page.Root);
        var window = new Window { Content = scroll, Width = 260, Height = 790 };
        IEnumerable<T> Find<T>(string id) where T : Control => page.Root.GetVisualDescendants().OfType<T>()
            .Where(c => AutomationProperties.GetAutomationId(c) == "ContextInsight." + id);
        int Rows() => Find<StackPanel>("ActivityRows").Single().Children.Count;
        void Click(string id) => Find<Button>(id).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Press(Control control) => control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        try
        {
            page.Update(source with { Analysis = analysis });
            window.Show();
            foreach (var section in new[] { "events", "web", "tools", "files", "commands" })
            {
                page.ShowSection(section);
                window.UpdateLayout();
                var bounded = Rows() == PagedRows.DefaultSize;
                Click("ActivityRowsNext");
                var moved = Find<TextBlock>("ActivityRowsPosition").Single().Text == "2 / 8";
                Click("ActivityRowsLast");
                var tail = Rows() == count % PagedRows.DefaultSize && !Find<Button>("ActivityRowsNext").Single().IsEnabled;
                Click("ActivityRowsFirst");
                check(bounded && moved && tail && Rows() == PagedRows.DefaultSize && !Find<Button>("ActivityRowsBack").Single().IsEnabled,
                    $"all {count} {section} records are reachable while materializing only one page");
                if (section is not ("commands" or "files" or "events")) continue;
                await host.DrainUIAsync();
                window.UpdateLayout();
                using var shot = new RenderTargetBitmap(new PixelSize(260, 790), new Vector(96, 96));
                shot.Render(scroll);
                shot.Save(Path.Combine(folder, $"activity-{section}.png"), PngBitmapEncoderOptions.Default);
            }
            var first = (StackPanel)Find<StackPanel>("ActivityRows").Single().Children[0];
            Press(first.Children[0]);
            window.UpdateLayout();
            var preview = page.Root.GetVisualDescendants().OfType<SelectableTextBlock>().Single();
            check(preview.Text?.Length == 500 && Find<Button>("PreviewNext").Single().IsEnabled,
                "large command text is paged on demand");
            Press(Find<Border>("ProgramFilter").Last());
            check(Rows() == 17, "program selection only matches parsed executables, excluding command arguments");
            Press(Find<Border>("CommandFilter1").Single());
            check(Rows() == 1, "command status and executable filters intersect");
            Click("ClearProgram");
            Press(Find<Border>("CommandFilter0").Single());
            var search = Find<TextBox>("CommandQuery").Single();
            search.Text = "arg-43";
            await host.DrainUIAsync();
            check(ReferenceEquals(search, Find<TextBox>("CommandQuery").Single()) && Rows() == 1,
                "typing a command filter retains the text box and narrows the list");
            page.Update(source with { Analysis = analysis with { ChatId = Guid.NewGuid() } });
            await host.DrainUIAsync();
            check(string.IsNullOrEmpty(Find<TextBox>("CommandQuery").Single().Text) && Rows() == PagedRows.DefaultSize,
                "changing conversations clears program filters and previous search text");
        }
        finally { window.Close(); Anim.Enabled = motion; await engine.StopAsync(); }
    }
}
