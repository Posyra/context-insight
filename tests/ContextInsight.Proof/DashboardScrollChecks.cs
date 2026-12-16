using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Everywhere.Modding.Testing;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Posyra.ContextInsight.Views;

namespace Posyra.ContextInsight.Proof;

/// <summary>Measure scroll work and a separate immediate-mode redraw, never desktop FPS.</summary>
internal static class DashboardScrollChecks
{
    public static async Task RunAsync(IModTestContext host, string directory, string output, Action<bool, string> check)
    {
        var fixture = new DashboardFixture(directory);
        await Task.Run(() => fixture.Create(sessions: 140));
        var options = new InsightSettings { DashboardPageSize = 25, DashboardDefaultRange = DashboardRange.All, DashboardRefreshSeconds = 0 };
        await using var page = new DashboardPage(PackageChecks.ModId, options, host.Services, default, fixture.Store);
        var body = new Border { Child = page }.Bind(Border.BackgroundProperty, "DialogBackgroundColor");
        var window = new Window { Width = 1520, Height = 890, Content = body };
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        if (Environment.GetEnvironmentVariable("CONTEXT_INSIGHT_PROOF_2X") == "1") window.SetRenderScaling(2);
        window.Show();
        try
        {
            var scroll = Find<ScrollViewer>("DashboardScroll")!;
            var grid = Find<FlowGrid>("SessionGrid")!;
            var container = Find<StackPanel>("DashboardBody")!;
            for (var i = 0; i < 300 && grid.Children.Count < 25; i++) await Pump(1);
            await Pump(Anim.Enabled ? 80 : 6);
            check(grid.Children.Count == 25 && grid.Children.Count(c => c.Bounds.Y == 0) == 4, "four columns of 25 synthetic conversations");
            var initial = grid.Children.ToArray();
            var stats = grid.GetVisualDescendants().OfType<SessionFacts>().ToArray();
            check(stats.Length == 25 && stats.All(c => AutomationProperties.GetName(c) == c.Summary && c.Bounds.Height >= 80) &&
                initial.All(c => AutomationProperties.GetHelpText(c)?.Length > 0),
                "session facts retain four readable rows and accessible values on every button");
            var calendar = Find<HeatmapChart>("Calendar")!;
            var cell = calendar.TranslatePoint(new Rect(calendar.Bounds.Size).Center, window)!.Value;
            window.MouseMove(cell);
            check(calendar.IsPointerOver && !ToolTip.GetIsOpen(calendar), "crossing the calendar does not immediately open a popup");
            window.MouseWheel(cell, new Vector(0, -.6));
            await Pump(2);
            await Task.Delay(420);
            check(!ToolTip.GetIsOpen(calendar), "scrolling cancels chart inspection even without pointer exit");
            window.MouseMove(cell.WithX(cell.X + 8));
            await Task.Delay(440);
            await Pump(2);
            check(ToolTip.GetIsOpen(calendar), "resting on an interactive chart still reveals its exact data");
            window.MouseWheel(cell, new Vector(0, .5));
            await Pump(2);
            check(!ToolTip.GetIsOpen(calendar), "scrolling dismisses an already open chart detail");
            window.MouseMove(new Point(7, 7));
            Measure(25);
            Traverse(25);
            var count = 25;
            while (count < 100)
            {
                var more = Find<Button>("MoreChats")!;
                var time = Stopwatch.StartNew();
                more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Console.WriteLine($"BENCH load {count}→{count + 25} took {time.Elapsed.TotalMilliseconds:F2} ms, kept {initial.Count(grid.Children.Contains)}/25");
                count += 25;
                await Pump(Anim.Enabled ? 45 : 3);
                check(grid.Children.Count == count && initial.SequenceEqual(grid.Children.Take(initial.Length)), $"load page through {count} sessions");
            }
            Measure(count);
            Traverse(count);
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            await Pump(4);
            var last = (Button)grid.Children.Last();
            check(last.TranslatePoint(default, scroll) is { } pos && pos.Y >= 0 && pos.Y < scroll.Viewport.Height,
                "the final session row is reachable after a long scroll");
            var tailFacts = last.GetVisualDescendants().OfType<SessionFacts>().Single();
            var location = tailFacts.TranslatePoint(new Point(14, 9), window)!.Value;
            window.MouseMove(location);
            await Pump(3);
            check(last.IsPointerOver && !tailFacts.IsPointerOver && !ToolTip.GetIsOpen(tailFacts) &&
                AutomationProperties.GetHelpText(tailFacts)?.Length > 0, "metrics route directly to the chat button and keep screen-reader help");
            var clicks = 0;
            void Count(object? sender, RoutedEventArgs args) { clicks++; args.Handled = true; }
            last.Click += Count;
            window.MouseDown(location, MouseButton.Left);
            window.MouseUp(location, MouseButton.Left);
            last.Focus(NavigationMethod.Tab);
            last.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            last.Click -= Count;
            check(clicks == 2 && last.IsFocused && last.FocusAdorner is not null,
                "a press on a drawn metric and keyboard Enter each activate the same focused native card once");
            window.MouseMove(new Point(7, 7));
            await Pump(2);
            check(grid.GetVisualDescendants().OfType<Control>().All(c => ToolTip.GetTip(c) is null),
                "conversation cards do not create per-label or per-chart tooltips");
            Application.Current.RequestedThemeVariant = ThemeVariant.Dark;
            await Pump(5);
            using var dark = Render();
            dark.Save(Path.Combine(output, "scroll-bottom-dark.png"), PngBitmapEncoderOptions.Default);
            options.DashboardPageSize = 24;
            options.SessionGrouping = ChatGrouping.Model;
            options.CompactSessionList = true;
            await Pump(7);
            var groups = Find<StackPanel>("GroupedSessions")!;
            Button[] Cards() => groups.GetVisualDescendants().OfType<Button>().Where(c =>
                AutomationProperties.GetAutomationId(c)?.StartsWith("ContextInsight.Chat.", StringComparison.Ordinal) == true).ToArray();
            var groupPage = Cards();
            Find<Button>("MoreChats")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Pump(3);
            var appended = Cards();
            check(groupPage.Length == 24 && appended.Length == 48 && groupPage.All(appended.Contains) &&
                appended.Select(AutomationProperties.GetAutomationId).Distinct().Count() == 48,
                "grouped compact paging extends the same groups without duplicating chats");
            options.DashboardRefreshSeconds = 1;
            await Pump(4);
            var card = Cards()[0];
            // Change only an isolated fixture stamp, then cross a periodic refresh
            // while continuously alternating direction. Ordinary wheel movement
            // must not detach the live controls even when fresh data is ready.
            var priceFile = Path.Combine(fixture.CacheDirectory, "models-dev.json");
            File.SetLastWriteTimeUtc(priceFile, File.GetLastWriteTimeUtc(priceFile).AddSeconds(2));
            var scrolling = Stopwatch.StartNew();
            var step = 0;
            while (scrolling.ElapsedMilliseconds < 1490)
            {
                scroll.Offset = new Vector(0, 510 + step++ % 10 * 25);
                await Pump(1);
            }
            check(card.IsAttachedToVisualTree(), "automatic refresh keeps the live cards during continuous scrolling");
            for (var i = 0; i < 140 && card.IsAttachedToVisualTree(); i++) await Pump(1);
            check(!card.IsAttachedToVisualTree() && Cards().Length == 48,
                "when scrolling rests the pending refresh preserves the loaded page count");

            void Measure(int count)
            {
                var top = grid.TranslatePoint(default, container)!.Value.Y + container.Margin.Top;
                var end = scroll.Extent.Height - scroll.Viewport.Height;
                var start = Math.Max(0, Math.Max(top - 60, end - 1600));
                Console.WriteLine($"BENCH grid {count} cards @{window.RenderScaling}×, {grid.GetVisualDescendants().Count()} child visuals, y {start:N0}…{end:N0}, masks {page.GetVisualDescendants().Count(c => c.OpacityMask is not null)}");
                var original = grid.Children.ToArray();
                void Tick(int step)
                {
                    scroll.Offset = new Vector(0, start + (end - start) * (.5 - .5 * Math.Cos(Math.PI * step / 35)));
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                for (var i = 0; i < 8; i++) Tick(i);
                using var bitmap = Render();
                MeasureFrames("scroll", 72, Tick);
                using (var snapshot = window.CaptureRenderedFrame())
                {
                    if (snapshot is not null)
                    {
                        void Present(int i) { Tick(i); using var frame = window.CaptureRenderedFrame(); }
                        for (var n = 0; n < 10; n++) Present(n);
                        MeasureFrames("compositor", 72, Present);
                    }
                }
                MeasureFrames("redraw", 36, i => { scroll.Offset = new Vector(0, start + (end - start) * i / 35); window.UpdateLayout(); bitmap.Render(body); });
                bitmap.Save(Path.Combine(output, $"scroll-bottom-{count}.png"), PngBitmapEncoderOptions.Default);
                check(!ShadUI.ScrollViewerAssist.GetIsScrollEdgeFadeEnabled(scroll) &&
                    scroll.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>()
                        .Where(p => p.TemplatedParent == scroll).All(p => p.OpacityMask is null),
                    $"{count} sessions can leave the bottom without toggling the host's viewport gradient");
                check(original.SequenceEqual(grid.Children), $"scrolling {count} sessions keeps every native button in place");
            }

            void Traverse(int count)
            {
                // Let Avalonia dispatch wheel input, pointer hit tests, layout and rendering.
                // This path is separate from a bitmap readback or direct changes to Offset.
                var controls = page.GetVisualDescendants().OfType<Control>().Where(c => c is ChartBase || c is Button || ToolTip.GetTip(c) is not null || c is SessionFacts).ToArray();
                var tips = 0;
                void Observe(object? sender, AvaloniaPropertyChangedEventArgs e)
                {
                    if (e.Property == ToolTip.IsOpenProperty && e.NewValue is true) tips++;
                }
                foreach (var control in controls) control.PropertyChanged += Observe;
                var end = scroll.Extent.Height - scroll.Viewport.Height;
                var top = grid.TranslatePoint(default, container)!.Value.Y + container.Margin.Top;
                var start = Math.Max(0, Math.Max(top - 35, end - 1470));
                var point = new Point(219, 450);
                var minimum = double.PositiveInfinity;
                var maximum = 0d;
                void Wheel(int index, bool move)
                {
                    // Move back and forth over the ring and the value rows. Leave the
                    // pointer stationary on alternate runs, as on a Mac trackpad.
                    var p = move ? point.WithX(68 + index * 31 % 278) : point;
                    if (move) window.MouseMove(p);
                    window.MouseWheel(p, new Vector(0, index % 72 < 36 ? -.8 : .8));
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    minimum = Math.Min(minimum, scroll.Offset.Y);
                    maximum = Math.Max(maximum, scroll.Offset.Y);
                }
                try
                {
                    scroll.Offset = new Vector(0, start);
                    window.UpdateLayout();
                    window.MouseMove(point);
                    for (var i = 0; i < 12; i++) Wheel(i, true);
                    foreach (var move in new[] { false, true })
                    {
                        maximum = 0;
                        minimum = double.PositiveInfinity;
                        scroll.Offset = new Vector(0, start);
                        window.UpdateLayout();
                        window.MouseMove(point);
                        tips = 0;
                        MeasureFrames(move ? "moving" : "stationary", 144, i => Wheel(i, move));
                        Console.WriteLine($"BENCH wheel {count} moving={move} popup opens={tips} travel={maximum - minimum:F0}");
                        check(tips == 0, "scrolling across chat values and rings does not open popups");
                        check(maximum - minimum > 240, "wheel input actually crosses multiple rows in both directions");
                    }
                    tips = 0;
                    scroll.Offset = default;
                    window.UpdateLayout();
                    var half = 48;
                    var halfway = 0d;
                    var delta = Math.Ceiling(end / (half - 2)) / 50;
                    MeasureFrames("whole-page", half * 2, i =>
                    {
                        var point = new Point(i % 12 < 6 ? 471 : 1127, 288);
                        window.MouseMove(point);
                        window.MouseWheel(point, new Vector(0, i < half ? -delta : delta));
                        window.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        if (i == half - 1) halfway = scroll.Offset.Y;
                    });
                    Console.WriteLine($"BENCH whole-page {count} popup opens={tips} peak={halfway:F0} final={scroll.Offset.Y:F0}");
                    check(halfway >= end - 2 && scroll.Offset.Y < 2 && tips == 0,
                        "a continuous wheel pass from the charts through the last row and back does not spawn a popup");
                    window.MouseMove(new Point(7, 7));
                }
                finally { foreach (var control in controls) control.PropertyChanged -= Observe; }
            }

            RenderTargetBitmap Render()
            {
                var bitmap = new RenderTargetBitmap(PixelSize.FromSize(body.Bounds.Size, window.RenderScaling), new Vector(96, 96) * window.RenderScaling);
                bitmap.Render(body);
                return bitmap;
            }
        }
        finally
        {
            window.Close();
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        }

        T? Find<T>(string id) where T : Control => page.GetVisualDescendants().OfType<T>()
            .FirstOrDefault(x => AutomationProperties.GetAutomationId(x) == "ContextInsight." + id);
        async Task Pump(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                await host.DrainUIAsync();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                await Task.Delay(16);
            }
            window.UpdateLayout();
        }
    }

    private static void MeasureFrames(string name, int count, Action<int> step)
    {
        var samples = new double[count];
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < count; i++)
        {
            var start = Stopwatch.GetTimestamp();
            step(i);
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        var slowest = Array.IndexOf(samples, samples.Max());
        Array.Sort(samples);
        Console.WriteLine($"BENCH {name} n={count} median {samples[count / 2]:F2} ms p95 {samples[(int)(count * .95)]:F2} ms max {samples[^1]:F2} ms at {slowest}, UI {allocated / count:N0} B/step");
    }
}
