using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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

internal static class DashboardChecks
{
    public static async Task RunAsync(IModTestContext host, DashboardFixture fixture, string output, Action<bool, string> check)
    {
        await CheckFirstUseAsync(host, new DashboardFixture(Path.Combine(fixture.DatabaseDirectory, "new-profile")), check);
        var visited = new ActivityIndex();
        var store = new GlobalStatisticsStore(fixture.DatabaseDirectory, fixture.CacheDirectory, visited);
        var today = fixture.Today;
        foreach (var range in Enum.GetValues<DashboardRange>())
        {
            var stats = await Task.Run(() => store.Read(new(range, null, today, 18), CancellationToken.None));
            var tokens = DashboardPage.TrendSamples(stats, 0);
            var calls = DashboardPage.TrendSamples(stats, 1);
            var cost = DashboardPage.TrendSamples(stats, 2);
            check(stats.WeekdayHours.Sum(cell => cell.Calls) == stats.Calls && stats.WeekdayHours.Sum(cell => cell.Tokens) == stats.Tokens,
                $"{range} weekday-hour matrix matches the selected range");
            check(tokens.Length is > 0 and <= 62 && tokens.Length == calls.Length && tokens.Sum(s => s.Value ?? 0) == stats.Tokens &&
                calls.Sum(s => s.Value ?? 0) == stats.Calls && Math.Abs(cost.Sum(s => s.Value ?? 0) - stats.Usd) < 0.00001,
                $"{range} trend conserves input, output, requests and priced costs across {tokens.Length} intervals");
        }
        var options = new InsightSettings { DashboardRefreshSeconds = 0, DashboardPageSize = 12 };
        var sample = await Task.Run(() => store.Read(new(DashboardRange.Month, null, today, 18), CancellationToken.None));
        var selected = sample.Chats.First(c => !c.Archived);
        var measured = await Task.Run(() => new SessionStatisticsStore(fixture.DatabaseDirectory).Read(selected.Id, default));
        var parts = new Dictionary<Guid, Mix>();
        foreach (var r in measured.Requests.Where(r => r.Succeeded && r.InvocationId.HasValue && r.Tokens.Total > 0))
        {
            var input = r.Tokens.Input!.Value;
            var prefix = input / 5;
            parts[r.InvocationId!.Value] = Mix.Zero.Add(Cat.System, prefix).Add(Cat.User, prefix / 3)
                .Add(Cat.Tools, prefix / 2).Add(Cat.Answer, r.Tokens.Output!.Value).Add(Cat.ToolResults, input - prefix - prefix / 3 - prefix / 2);
        }
        visited.Requests.Remember(new(selected.Id, DateTimeOffset.Now, parts));
        var classified = await Task.Run(() => store.Read(sample.Query, default));
        check(classified.Tokens == sample.Tokens && classified.MatchedCalls > 0 && classified.Attributed.Total ==
            measured.Requests.Where(r => sample.Query.Contains(DateOnly.FromDateTime(r.Started.LocalDateTime)) && r.Succeeded).Sum(r => r.Tokens.Total ?? 0),
            "cross-session attribution counts only matching request IDs and totals in the selected local date range");
        var scope = ActivityIndex.Scope.From(options);
        visited.Configure(scope);
        var before = store.Stamp();
        visited.Update(ActivityIndex.Prepare(ActivityIndexChecks.Sample(selected.Id, DateTimeOffset.Now), false, scope));
        check(store.Stamp() != before, "observed activity invalidates the dashboard even without a database write");
        await using var page = new DashboardPage(PackageChecks.ModId, options, host.Services, CancellationToken.None, store);
        var frame = new Border { Child = page }.Bind(Border.BackgroundProperty, "DialogBackgroundColor");
        var window = new Window { Content = frame, Width = 1240, Height = 964 };
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        window.Show();
        try
        {
            await UntilAsync(() => Find<FlowGrid>("SessionGrid")?.Children.Count == 12);
            await SettleAsync(Anim.Enabled ? 1250 : 70);
            var scroll = Find<ScrollViewer>("DashboardScroll")!;
            check(!ShadUI.ScrollViewerAssist.GetIsScrollEdgeFadeEnabled(scroll), "the dashboard keeps native scrolling without a full-viewport fade mask");
            var grid = Find<FlowGrid>("SessionGrid")!;
            var sessions = Find<StackPanel>("Sessions")!;
            var range = Find<Segmented>("Range")!;
            var body = Find<StackPanel>("DashboardBody")!;
            var calendar = Find<HeatmapChart>("Calendar")!;
            CheckGeometry();
            Save("dashboard-light");
            var sort = Find<Segmented>("ChatSort")!;
            sort.Select(1);
            var firstPage = grid.Children.ToArray();
            Click(Find<Button>("MoreChats")!);
            check(firstPage.SequenceEqual(grid.Children.Take(firstPage.Length)), "loading more preserves the original controls and in-progress feedback");
            check(grid.Children.Count == 24, "load more appends the configured page size");
            var archived = Find<CheckBox>("Archived")!;
            archived.IsChecked = true;
            var search = Find<TextBox>("Search")!;
            search.Text = "zz__nonexistent__zz";
            await SettleAsync();
            check(grid.Children.Count == 0, "search removes nonmatching conversations");
            search.Text = "read_file";
            await SettleAsync();
            check(grid.Children.Count > 0, "text search includes tool names");
            search.Text = null;
            await SettleAsync();
            KeyPress(Find<Border>("Rank.Model.0")!, Key.Enter);
            await SettleAsync();
            var clear = Find<Button>("ClearFilter");
            check(clear is { IsEffectivelyVisible: true } && scroll.Offset.Y > 0 && grid.Children.Count > 0,
                "ranking selection moves to matching conversations and exposes a clear action");
            if (clear is not null) Click(clear);
            await SettleAsync();
            scroll.Offset = new Vector(0, sessions.TranslatePoint(default, body)!.Value.Y + body.Margin.Top - 12);
            await SettleAsync(Anim.Enabled ? 1000 : 80);
            Save("dashboard-sessions");
            var grouped = Find<StackPanel>("GroupedSessions")!;
            var grouping = Find<Segmented>("ChatGrouping")!;
            var density = Find<Segmented>("ChatDensity")!;
            var folders = Find<CheckBox>("ShowWorkspaces")!;
            var sortedPage = grid.Children.Select(AutomationProperties.GetAutomationId).ToHashSet();
            string[] GroupedIds() => grouped.GetVisualDescendants().OfType<Button>()
                .Select(AutomationProperties.GetAutomationId).OfType<string>().Where(id => id.StartsWith("ContextInsight.Chat.", StringComparison.Ordinal)).ToArray();
            Click(Find<Button>("ChatLayout")!);
            await SettleAsync(Anim.Enabled ? 400 : 70);
            density.Select(1);
            grouping.Select((int)ChatGrouping.Model);
            folders.IsChecked = true;
            await SettleAsync(150);
            var ids = GroupedIds();
            check(ids.Length == options.DashboardPageSize && sortedPage.SetEquals(ids) && !grid.IsVisible &&
                grouped.IsEffectivelyVisible && Find<Grid>("SessionGroup") is not null && Find<TextBlock>("Workspace") is not null,
                "compact model groups list every visible chat exactly once with optional workspace paths");
            scroll.Offset = new Vector(0, sessions.TranslatePoint(default, body)!.Value.Y + body.Margin.Top - 12);
            await SettleAsync(120);
            Save("dashboard-groups");
            grouping.Select((int)ChatGrouping.WorkspaceDay);
            await SettleAsync(120);
            var path = selected.Workspace!;
            check(path.StartsWith("workspaces/") && path.EndsWith(selected.Id.ToString("N")[^12..], StringComparison.Ordinal) &&
                grouped.GetVisualDescendants().OfType<TextBlock>().Any(c => c.Text?.EndsWith(" UTC", StringComparison.Ordinal) == true),
                "workspace groups use UTC creation dates and the host's twelve-character directory suffix");
            search.Text = path.Replace('/', '\\');
            await SettleAsync();
            check(GroupedIds().SequenceEqual([$"ContextInsight.Chat.{selected.Id:N}"]), "workspace search accepts Windows separators");
            options.AllowContentPreview = false;
            await SettleAsync(130);
            check(string.IsNullOrEmpty(search.Text), "turning previews off clears potentially sensitive search text");
            search.Text = path;
            await SettleAsync();
            check(GroupedIds().Length == 0 && !folders.IsEffectivelyVisible && Find<TextBlock>("Workspace") is null,
                "turning previews off immediately hides workspaces and excludes them from search");
            search.Text = null;
            options.AllowContentPreview = true;
            grouping.Select((int)ChatGrouping.ActivityDay);
            await SettleAsync(150);
            check(GroupedIds().Length == options.DashboardPageSize, "activity-day grouping respects the session page size");
            await ResizeAsync(352);
            check(scroll.Extent.Width <= scroll.Viewport.Width + 1 && grouped.GetVisualDescendants().OfType<Button>()
                .All(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), page) is { X: <= 352.6 }),
                "compact grouped sessions stay within a narrow dashboard");
            await ResizeAsync(1240);
            density.Select(0);
            grouping.Select(0);
            folders.IsChecked = false;
            Click(Find<Button>("ChatLayout")!);
            visited.Update(ActivityIndex.Prepare(ActivityIndexChecks.Sample(selected.Id, DateTimeOffset.Now), false, scope));
            Click(Find<Button>("Reload")!);
            await UntilAsync(() => grid.Children.Count == options.DashboardPageSize && Find<Border>("Observed")!.IsVisible);
            var profiles = Find<Border>("UsageProfiles")!;
            scroll.Offset = new Vector(0, profiles.TranslatePoint(default, body)!.Value.Y + body.Margin.Top - 12);
            await SettleAsync(Anim.Enabled ? 1100 : 80);
            Save("dashboard-profiles");
            var hours = Find<WeekProfile>("WeekProfile")!;
            KeyPress(hours, Key.Enter);
            await SettleAsync();
            var peak = Array.IndexOf(sample.WeekdayHours.ToArray(), sample.WeekdayHours.MaxBy(cell => cell.Tokens));
            var matching = sample.Chats.Count(c => c.ActiveHours.Contains(peak));
            check(grid.Children.Count == Math.Min(options.DashboardPageSize, matching) && matching > 0 && scroll.Offset.Y > 0,
                "weekday-hour keyboard selection drills into chats at the busiest local hour");
            Click(Find<Button>("ClearFilter")!);
            KeyPress(Find<Border>("Category.ToolResults")!, Key.Enter);
            await SettleAsync();
            check(grid.Children.Count == 1 && AutomationProperties.GetAutomationId(grid.Children[0]) == $"ContextInsight.Chat.{selected.Id:N}",
                "category filters select only measured chats containing the requested category");
            Click(Find<Button>("ClearFilter")!);
            var observed = Find<Border>("Observed")!;
            scroll.Offset = new Vector(0, observed.TranslatePoint(default, body)!.Value.Y + body.Margin.Top - 12);
            await SettleAsync();
            Save("dashboard-activity");
            KeyPress(Find<Border>("Rank.Program.0")!, Key.Enter);
            await SettleAsync();
            check(grid.Children.Count == 1 && AutomationProperties.GetAutomationId(grid.Children[0]) == $"ContextInsight.Chat.{selected.Id:N}",
                "clicking an observed program selects exactly the chat that dispatched it");
            Click(Find<Button>("ClearFilter")!);
            KeyPress(Find<Border>("Rank.Skill.0")!, Key.Enter);
            await SettleAsync();
            check(grid.Children.Count == 1, "observed skill loads are linked to retained sessions");
            visited.Configure(default);
            options.AllowContentPreview = false;
            await UntilAsync(() => !observed.IsVisible && grid.Children.Count > 1);
            check(Find<Button>("ClearFilter")?.IsEffectivelyVisible is not true, "hiding content removes an active observed filter");
            check(!grid.GetVisualDescendants().OfType<TextBlock>().Any(t => sample.Chats.Any(c => t.Text == c.Title)) &&
                !grid.Children.Any(item => sample.Chats.Any(c => AutomationProperties.GetName(item)?.Contains(c.Title) == true)),
                "turning off previews immediately conceals visible and accessible session titles");
            search.Text = selected.Title;
            await SettleAsync();
            check(grid.Children.Count == 0, "search cannot reveal a hidden chat title");
            search.Text = null;
            options.AllowContentPreview = true;
            await SettleAsync();
            scroll.Offset = default;
            Find<Segmented>("TrendMetric")!.Select(2);
            Find<Segmented>("CalendarMetric")!.Select(1);
            KeyPress(calendar, Key.Left);
            KeyPress(calendar, Key.Enter);
            await UntilAsync(() => Find<Button>("ClearDay")!.IsVisible);
            var dayStats = await Task.Run(() => store.Read(new(DashboardRange.Month, today.AddDays(-7), today, 18), CancellationToken.None));
            check(Find<Button>("ClearDay")!.IsVisible && grid.Children.Count == Math.Min(dayStats.Chats.Length, options.DashboardPageSize) &&
                grid.Children.All(c => dayStats.Chats.Any(chat => AutomationProperties.GetAutomationId(c) == $"ContextInsight.Chat.{chat.Id:N}")),
                "calendar keyboard selection applies a one-day filter");
            options.ShowHeatmap = false;
            options.ShowCostEstimates = false;
            await SettleAsync();
            check(!calendar.IsEffectivelyVisible && Find<Button>("ClearDay")!.IsEffectivelyVisible && Find<Segmented>("TrendMetric")!.Selected == 0,
                "day filter survives hiding the calendar and an unavailable cost metric falls back to tokens");
            Click(Find<Button>("ClearDay")!);
            options.ShowCostEstimates = true;
            options.ShowHeatmap = true;
            range.Select(3);
            range.Select(0);
            range.Select(1);
            await UntilAsync(() => Find<TextBlock>("Period")?.Text == $"{today.AddDays(-6):yyyy.MM.dd}  —  {today:yyyy.MM.dd}");
            check(!Find<Button>("ClearDay")!.IsVisible && range.Selected == 1 && options.DashboardDefaultRange == DashboardRange.Week,
                "the newest range wins during rapid calendar and range changes");
            options.HeatmapWeeks = 52;
            await SettleAsync(Anim.Enabled ? 1250 : 170);
            foreach (var width in new[] { 352, 605, 792, 912, 1024, 1680 })
            {
                await ResizeAsync(width);
                CheckGeometry();
                if (width == 352) Save("dashboard-narrow");
            }
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            options.HeatmapWeeks = 20;
            range.Select(2);
            await ResizeAsync(1380);
            await SettleAsync(Anim.Enabled ? 1400 : 230);
            Save("dashboard-dark");
            options.ShowSessions = options.ShowHomeActions = options.ShowUsageTrend = options.ShowHeatmap = options.ShowDashboardKpis =
                options.ShowReliability = options.ShowBreakdowns = options.ShowActiveHours = options.ShowContextComposition = options.ShowRankings = false;
            await SettleAsync();
            check(!sessions.IsEffectivelyVisible && !Find<Control>("Overview")!.IsEffectivelyVisible &&
                !Find<Button>("StartChat")!.IsEffectivelyVisible && Find<Button>("Reload")!.IsEffectivelyVisible &&
                Find<TextBlock>("DashboardStatus")!.IsEffectivelyVisible, "hiding all sections leaves a recoverable dashboard");
            options.ShowSessions = true;
            await SettleAsync();
            check(sessions.IsEffectivelyVisible && !Find<TextBlock>("DashboardStatus")!.IsEffectivelyVisible,
                "restoring a section clears the hidden-sections notice");
            Click(Find<Button>("Reload")!);

            void CheckGeometry()
            {
                var items = page.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible &&
                    (c is Button or TextBox or Segmented or UsageTrend or HeatmapChart or FlowGrid or AdaptivePair || c is TextBlock { Text: { Length: > 0 } })).ToArray();
                var overflow = items.Where(c => c.TranslatePoint(default, page) is { X: < -0.6 } ||
                    c.TranslatePoint(new(c.Bounds.Width, 0), page) is { } p && p.X > page.Bounds.Width + 0.6).ToList();
                var last = grid.Children.Last();
                check(overflow.Count == 0 && Math.Abs(body.Bounds.Width + body.Margin.Left + body.Margin.Right - scroll.Viewport.Width) < 2 &&
                    last.Bounds.Width > 200 && grid.Children.All(c => c.Bounds.Right <= grid.Bounds.Width + 1) && scroll.Extent.Width <= scroll.Viewport.Width + 1,
                    $"dashboard fits {page.Bounds.Width:0}px, {items.Length} controls, {overflow.Count} outside edges");
                foreach (var control in overflow.Take(4)) Console.WriteLine($"      {control.GetType().Name} {control.Bounds} {(control as TextBlock)?.Text}");
            }
        }
        finally
        {
            window.Close();
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        }

        T? Find<T>(string id) where T : Control => page.GetVisualDescendants().OfType<T>().FirstOrDefault(x => AutomationProperties.GetAutomationId(x) == "ContextInsight." + id);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void KeyPress(Control control, Key key) => control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        async Task ResizeAsync(int width)
        {
            window.Width = width;
            window.PlatformImpl!.Resize(new Size(width, 964), WindowResizeReason.User);
            await SettleAsync(100);
        }
        async Task UntilAsync(Func<bool> ok)
        {
            for (var n = 0; n < 160 && !ok(); n++) await SettleAsync(25);
            if (!ok()) throw new TimeoutException($"Dashboard failed to settle. {Find<TextBlock>("DashboardStatus")?.Text}");
        }
        async Task SettleAsync(int ms = 50)
        {
            var count = Math.Max(1, ms / 25);
            for (var n = 0; n < count; n++) { await host.DrainUIAsync(); await Task.Delay(ms / count); }
            window.UpdateLayout();
        }
        void Save(string name)
        {
            var size = new PixelSize((int)frame.Bounds.Width, (int)frame.Bounds.Height);
            using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
            bitmap.Render(frame);
            bitmap.Save(Path.Combine(output, $"{name}.png"), PngBitmapEncoderOptions.Default);
            Console.WriteLine($"SHOT  {name}.png {size}");
        }
    }

    private static async Task CheckFirstUseAsync(IModTestContext host, DashboardFixture fixture, Action<bool, string> check)
    {
        var settings = new InsightSettings { ShowSessions = false, DashboardRefreshSeconds = 1 };
        await using var page = new DashboardPage(PackageChecks.ModId, settings, host.Services, default, fixture.Store);
        var window = new Window { Content = page, Width = 352, Height = 860 };
        bool Visible(string name) => page.GetVisualDescendants().OfType<Control>().Any(c =>
            c.IsEffectivelyVisible && AutomationProperties.GetAutomationId(c) == "ContextInsight." + name);
        async Task SettleUntilAsync(Func<bool> ready)
        {
            for (var i = 0; i < 100 && !ready(); i++) { await host.DrainUIAsync(); await Task.Delay(40); }
            window.UpdateLayout();
        }
        try
        {
            window.Show();
            await SettleUntilAsync(() => Visible("EmptyRange") && page.GetVisualDescendants().OfType<Border>().Any(b =>
                b.Child is not null && AutomationProperties.GetAutomationId(b) == "ContextInsight.EmptyRange"));
            check(Visible("EmptyRange") && !Visible("UsageTrend") && !Visible("Sessions"),
                "a fresh profile shows a short guide instead of zero-valued charts");
            await Task.Run(() => fixture.Create(small: true));
            await SettleUntilAsync(() => Visible("UsageTrend"));
            check(!Visible("EmptyRange") && Visible("UsageTrend") && !Visible("Sessions"),
                "the first recorded requests restore the dashboard automatically even with chats hidden");
        }
        finally { window.Close(); }
    }
}
