using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.VisualTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Everywhere.Harness;
using Everywhere.I18N;
using Everywhere.Modding.Testing;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Proof;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Tools;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;

// Synthetic checks are the default. --replay reads only an explicitly supplied profile and never renders it.
var output = Path.GetFullPath(args.Length > 0 ? args[0] : "proof-out");
Directory.CreateDirectory(output);
var profile = Directory.CreateTempSubdirectory("ci-proof-").FullName;
Environment.SetEnvironmentVariable("EVERYWHERE_DATA_DIR", Path.Combine(profile, "data"));
Environment.SetEnvironmentVariable("EVERYWHERE_USER_DIR", Path.Combine(profile, "user"));
Environment.SetEnvironmentVariable("EVERYWHERE_CACHE_DIR", Path.Combine(profile, "cache"));
var failures = 0;
void Check(bool ok, string name) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name); if (!ok) failures++; }

try
{
    await ModTestHost.RunAsync(async host =>
    {
        Check(host.Mods.IsAvailable("everywhere.api"), "the SDK stages and activates the bundled Everywhere API");
        if (args.Contains("--replay"))
        {
            await Task.Run(() => ReplayChecks.RunAsync(host.Services, Check));
            if (args.Length == 2) return;
        }
        // PROOF_ANIM=1 keeps motion on and waits for it to settle, exercising every animated path.
        var animated = Environment.GetEnvironmentVariable("PROOF_ANIM") == "1";
        var reduced = ShadUI.MotionAssist.IsReducedMotion;
        try
        {
            Anim.Enabled = true;
            ShadUI.MotionAssist.IsReducedMotion = true;
            var still = new Border().Enter();
            Check(!Anim.Enabled && still.Opacity == 1 && still.Transitions is null,
                "the native reduced-motion preference disables mod entry transitions immediately");
            ShadUI.MotionAssist.IsReducedMotion = false;
            still.SetValue(ShadUI.MotionAssist.IsReducedMotionProperty, true);
            Check(!Anim.CanAnimate(still) && Anim.Enabled, "a local motion override stays effective without muting other panels");
            Anim.Enabled = false;
            Check(!Anim.CanAnimate(new Border()), "the mod animation switch remains authoritative when the host permits motion");
        }
        finally
        {
            ShadUI.MotionAssist.IsReducedMotion = reduced;
            Anim.Enabled = animated;
        }
        ProofOptions.SettleMs = animated ? 2400 : 250;
        if (args.Contains("--scroll-bench"))
        {
            await DashboardScrollChecks.RunAsync(host, Path.Combine(profile, "scroll"), output, Check);
            return;
        }
        var counter = new TokenCounter();
        var data = Scenario.Build();
        var prefix = Scenario.Prefix();
        var raw = new ConversationAnalyzer(counter).Analyze(data, prefix);

        // ---- logic ----
        var sections = ConversationAnalyzer.Run_SplitPrompt(prefix.SystemPrompt!);
        Check(sections.Count == 5 && sections[2].Name == "skills", $"system prompt splits into prose + 4 tagged sections ({sections.Count})");
        var patch = ConversationAnalyzer.Run_PatchFiles("*** Begin Patch\n*** Update File: a.cs\n@@\n-x\n+y\n+z\n*** Delete File: b.cs\n*** Add File: c.cs\n+1\n*** End Patch");
        Check(patch.Count == 3 && patch[0] == ("a.cs", 2, 1) && patch[2].Added == 1, "patch grammar yields per-file line counts");
        var programs = ConversationAnalyzer.Run_Programs("cd a && FOO=1 dotnet build 2>&1 | tee log; echo ok > out.txt # done");
        Check(programs.SequenceEqual(["cd", "dotnet", "tee", "echo"]), "shell line yields programs: " + string.Join(",", programs));
        Check(ProgramNames.Read("sudo -u dev env FOO='/a;b' '/usr/local/bin/rg' 'arg; hidden' 2>&1 | tail -2 # skip; extra\necho ok")
            .SequenceEqual(["rg", "tail", "echo"]), "literal programs exclude assignments, arguments, comments and redirection targets");
        Check(ProgramNames.Read("& 'C:\\Program Files\\Example\\sample.exe' -n 1; .\\build.ps1 | Select-Object -First 1")
            .SequenceEqual(["sample.exe", "build.ps1", "Select-Object"]), "quoted Windows and PowerShell paths expose only program names");
        Check(ProgramNames.Read("python3 - <<'PY'\nprivate_string; not_a_command\nPY\n>log /bin/true && echo $(printf 'x;y') | tee out")
            .SequenceEqual(["python3", "true", "echo", "tee"]), "here-doc bodies, expansion text and redirect paths never become program names");
        Check(ProgramNames.Read("FOO=$(cat q) sh -c 'one; two' && $DYNAMIC arg\n# closed\nrg foo\n").SequenceEqual(["sh", "rg"]),
            "nested shell scripts and unresolved dynamic commands do not produce false program labels");
        Check(TokenCounter.Json(new Dictionary<string, object?> { ["a"] = 1, ["b"] = "x\"y", ["c"] = new[] { "p", "q" }, ["d"] = null }) == "{\"a\":1,\"b\":\"x\\\"y\",\"c\":[\"p\",\"q\"],\"d\":null}", "argument JSON writer");
        Check(raw.Steps.Length > 12 && raw.Turns.Length == 5, $"steps and turns reconstructed ({raw.Steps.Length} steps, {raw.Turns.Length} turns)");
        var consistent = true;
        for (var i = 0; i <= raw.Head; i++)
        {
            var sum = raw.ItemsAt(i).Sum(x => (long)x.Tokens);
            if (sum != raw.MixAt(i).Total) { consistent = false; Console.WriteLine($"      request {i}: items {sum} vs mix {raw.MixAt(i).Total}"); break; }
        }
        Check(consistent, "every request's mix equals the sum of the items present in it");
        Check(raw.Steps.All(s => s.Context.Total == raw.Steps.Take(s.Index + 1).Aggregate(0L, (acc, x) => acc + x.Delta.Total)), "deltas accumulate to the total");
        var compaction = raw.Events.FirstOrDefault(e => e.Kind == EventKind.Compaction);
        Check(compaction is { TokenDelta: < 0 }, $"compaction recorded with a negative delta ({compaction?.TokenDelta})");
        Check(raw.Items.Any(i => i.Kind == ItemKind.Summary && i.To == ContextItem.Open) && raw.Items.Any(i => i.To != ContextItem.Open && i.NodeId is not null), "compaction closes covered items and adds a summary");
        Check(raw.Items.Where(i => i.NodeId is null).All(i => i.To == ContextItem.Open), "prefix items survive compaction");
        Check(raw.ToolCalls == raw.Items.Count(i => i.Kind == ItemKind.ToolCall) && raw.ToolCalls > 8, $"tool statistics match call items ({raw.ToolCalls})");
        Check(raw.Files.Length > 0 && raw.Files.Any(f => f.Writes > 0 && f.Added > 0), "file activity with line counts");
        Check(raw.Commands.Length > 0 && raw.Commands.All(c => c.Programs.Length > 0), "command executions with programs");
        Check(raw.Current[Cat.Skills] > 0 && raw.Prefix.ToolCount == prefix.Tools.Count, "skills catalog and tool schemas counted");
        Check(Math.Abs(raw.Timing.Total - (raw.Timing.Waiting + raw.Timing.Thinking + raw.Timing.Answering + raw.Timing.ToolArgs + raw.Timing.ToolRuns + raw.Timing.Other)) < 1e-6 && raw.Timing.Total > 0, "timing partitions add up");
        Check(Fmt.Tokens(12_345, true) == "12.3k" && Fmt.Tokens(1_234_567, true) == "1.23M" && Fmt.Percent(0.0004) == "<0.1%" && Fmt.Duration(75) == "1m15s" && Fmt.Usd(0.0123) == "$0.012", "number formats");

        var boundaryText = new string('a', 499) + "🧭" + new string('b', 498) + "\r\n世界";
        var chunks = Enumerable.Range(0, 3).Select(i => TextPages.Slice(boundaryText, i, 500)).ToArray();
        Check(string.Concat(chunks) == boundaryText && chunks.All(s => !char.IsLowSurrogate(s[0]) && !char.IsHighSurrogate(s[^1]) && !s.EndsWith('\r')),
            "long previews preserve Unicode pairs, line endings and every character across pages");
        Check(new[] { false, true }.All(turn => Enumerable.Range(0, raw.Head + 1).All(i =>
        {
            var diff = RequestComparison.At(raw, i, turn);
            return diff.Added.Sum(item => (long)item.Tokens) - diff.Removed.Sum(item => (long)item.Tokens) == diff.Delta &&
                diff.Present.Sum(item => (long)item.Tokens) == diff.Current.Total;
        })), "added and removed item totals agree at every step, turn and compaction boundary");
        ProjectionChecks.Run(counter, Check);
        await RequestProjectionChecks.RunAsync(counter, Check);
        UsageChecks.Run(raw, Check);
        SubagentChecks.Run(counter, Check);
        await SubagentChecks.CheckStorageAsync(profile, counter, Check);
        CalibrationChecks.Run(raw, Check);
        ActivityIndexChecks.Run(raw, Check);
        ReferenceChecks.Run(counter, Check);
        SessionProjectionChecks.Run(raw, Check);
        PricingChecks.Run(profile, Check);
        DashboardFixture.Check(profile, Check);
        var analysis = Scenario.WithActuals(raw);
        var privateAnalysis = analysis.CountsOnly();
        Check(privateAnalysis.Current == analysis.Current && privateAnalysis.Billed == analysis.Billed &&
            privateAnalysis.Items.All(i => i.Load is null && i.Detail is null && i.Tag is null) &&
            privateAnalysis.Files.All(f => f.Directory.Length == 0) && privateAnalysis.Commands.All(c => c.Description is null && c.Programs.IsEmpty) &&
            privateAnalysis.Title.Length == 0 && privateAnalysis.Steps.All(s => s.InBrief.Length + s.ResponseBrief.Length == 0) &&
            privateAnalysis.Turns.All(t => t.UserBrief.Length == 0) && privateAnalysis.Agents.All(a => a.Report.Length + a.Brief.Length == 0) &&
            privateAnalysis.Events.All(e => e.Detail is null) && analysis.Items.Any(i => i.Load is not null),
            "preview-free presentation removes all loaders, briefs, paths, program names and event details without altering counts");
        var snapshot = Scenario.Snapshot(analysis);
        Check(snapshot.Insights.Length > 0, $"insights produced ({snapshot.Insights.Length})");
        await ReportChecks.RunAsync(snapshot, profile, Check);

        // ---- rendering ----
        ReadabilityChecks.Run(Check);
        TimelineChecks.Run(output, Check);
        await ActivityPageChecks.RunAsync(host, snapshot, output, Check);
        await ReferencePageChecks.RunAsync(host, snapshot, output, Check);
        await RequestLedgerChecks.RunAsync(snapshot, output, Check);
        var settings = new InsightSettings();
        var brand = Kit.Row(16, Brand.Mark(124), Brand.Mark(42), Brand.Mark(32), Brand.Mark(20), Brand.Mark(15));
        Check(brand.Children.All(c => c is Image { Source: not null }), "the packaged vector mark resolves at every UI size");
        await Shot(host, brand, Path.Combine(output, "brand.png"));
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            Application.Current!.RequestedThemeVariant = theme;
            var tag = theme == ThemeVariant.Dark ? "dark" : "light";
            var browserEngine = new SessionEngine(settings, output);
            var browser = new BrowserPage(browserEngine);
            browser.Root.Width = theme == ThemeVariant.Light ? 422 : 254;
            var sampleRows = BrowserPageChecks.Expand(browser, analysis);
            await Shot(host, Frame(browser.Root), Path.Combine(output, $"browser-rows-{tag}.png"),
                inspect: () => BrowserPageChecks.CheckRows(browser.Root, sampleRows, Check));
            await browserEngine.StopAsync();
            var targets = theme == ThemeVariant.Light
                ? new[] { "overview", "timeline", "browser", "activity:files" }
                : new[] { "activity:commands", "activity:tools", "fleet", "diagnostics" };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            var keep = new List<IDisposable>();
            foreach (var target in targets)
            {
                var engine = new SessionEngine(settings, output);
                engine.Preview(snapshot);
                var sidebar = new SidebarView(engine);
                keep.Add(sidebar);
                sidebar.Root.Width = 372; sidebar.Root.Height = 1030;
                row.Children.Add(Frame(sidebar.Root));
                var where = target;
                sidebar.Root.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => sidebar.Navigate(where));
            }
            await Shot(host, row, Path.Combine(output, $"sidebar-{tag}.png"));

            var extras = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            var ringEngine = new SessionEngine(settings, output);
            ringEngine.Preview(snapshot);
            var ring = new RingView(ringEngine); ring.Root.Width = 360;
            var footerEngine = new SessionEngine(settings, output);
            footerEngine.Preview(snapshot);
            var footer = new FooterView(footerEngine, analysis.Steps[^1].NodeId); footer.Root.Width = 660;
            extras.Children.Add(Frame(ring.Root)); extras.Children.Add(Frame(footer.Root));
            footer.Root.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => Expand(footer.Root));
            await Shot(host, extras, Path.Combine(output, $"surfaces-{tag}.png"));
            foreach (var item in keep) item.Dispose();
            ring.Dispose();
            footer.Dispose();
        }

        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        var views = Kit.Row(12);
        var browsers = new List<SidebarView>();
        foreach (var mode in Enum.GetValues<BrowserMode>())
        {
            var example = new SessionEngine(new() { DefaultBrowserMode = mode, DefaultTab = SidebarTab.Browser }, output);
            example.Preview(snapshot);
            var sidebar = new SidebarView(example);
            browsers.Add(sidebar);
            sidebar.Root.Width = mode == BrowserMode.Changes ? 285 : 356;
            sidebar.Root.Height = 835;
            views.Children.Add(Frame(sidebar.Root));
            var show = compaction!.Step;
            sidebar.Root.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => sidebar.Navigate($"browser:{show}"));
        }
        await Shot(host, views, Path.Combine(output, "browser-views.png"), inspect: () =>
        {
            var names = views.GetVisualDescendants().OfType<Control>().Select(AutomationProperties.GetAutomationId).ToArray();
            Check(names.Count(s => s == "ContextInsight.InputAlignment") == 4 && names.Contains("ContextInsight.AddedItems") &&
                names.Contains("ContextInsight.RemovedItems"), "browser shows attribution and both sides of a compaction diff");
        });
        foreach (var browser in browsers) browser.Dispose();
        Tr.Chinese = false;
        var english = Scenario.Snapshot(Scenario.WithActuals(new ConversationAnalyzer(counter).Analyze(data, prefix)));
        var compactEn = Kit.Row(13);
        var previews = new List<SidebarView>();
        foreach (var tab in new[] { SidebarTab.Overview, SidebarTab.Timeline, SidebarTab.Browser, SidebarTab.Diagnostics })
        {
            var sample = new SessionEngine(new InsightSettings { DefaultTab = tab }, output);
            sample.Preview(english with { Window = english.Window with { Model = "long-context-model-name/with-extra-long-version-identifier-for-ui-checks" } });
            var sidebar = new SidebarView(sample);
            sidebar.Root.Width = 280;
            sidebar.Root.Height = 895;
            compactEn.Children.Add(Frame(sidebar.Root));
            previews.Add(sidebar);
        }
        await Shot(host, compactEn, Path.Combine(output, "sidebar-en-narrow.png"));
        foreach (var preview in previews) preview.Dispose();
        Tr.Chinese = true;
        var edgeCases = Kit.Row(12);
        var turns = Kit.Row(12);
        var samples = new List<(RingView Ring, FooterView Footer, double Width)>();
        var measured = snapshot.Window with { Used = 71_215, Capacity = 1_000_000, Input = 69_803, Output = 1412 };
        foreach (var width in new double[] { 220, 254, 360, 792 })
        {
            var sample = new SessionEngine(settings, output);
            sample.Preview(snapshot with { Window = measured, Reading = WindowReading.Resolve(analysis, measured) });
            var flyout = new RingView(sample);
            var details = new FooterView(sample, analysis.Steps[^1].NodeId);
            var w = Math.Min(width, 380);
            flyout.Root.Width = w;
            details.Root.Width = width;
            details.Root.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => Expand(details.Root));
            edgeCases.Children.Add(Frame(flyout.Root));
            turns.Children.Add(Frame(details.Root));
            samples.Add((flyout, details, width));
        }
        await Shot(host, edgeCases, Path.Combine(output, "widths.png"), inspect: () =>
        {
            foreach (var (ring, _, _) in samples)
            {
                var numbers = ring.Root.GetVisualDescendants().OfType<TextBlock>().Where(c => AutomationProperties.GetAutomationId(c)?.StartsWith("ContextInsight.Window") == true).ToArray();
                var labels = numbers.Select(n => n.Text).ToArray();
                Check(labels.Contains("71.2k") && labels.Contains("7.1%") && numbers.All(n => n.Padding.Right >= 3 &&
                    n.TranslatePoint(new Point(n.Bounds.Width, 0), ring.Root) is { } point && point.X < ring.Root.Bounds.Width - 4),
                    $"headline and percent retain complete text with trailing ink clearance at {ring.Root.Width}px");
            }
        });
        await Shot(host, turns, Path.Combine(output, "turn-widths.png"), inspect: () =>
        {
            foreach (var (_, footer, width) in samples)
            {
                var panel = footer.Root.GetVisualDescendants().OfType<Border>().SingleOrDefault(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.TurnDetail");
                Check(panel is { IsEffectivelyVisible: true } && Math.Abs(panel.Bounds.Width - width) <= 1, $"expanded detail fills the {width}px message column");
                var strip = footer.Root.GetVisualDescendants().OfType<MetricStrip>().Single();
                Check(strip.Items.All(item => item.Bounds.Right <= strip.Bounds.Width + 1) &&
                    (width > 254 || strip.Items[^1].Bounds.Top > 0), $"metric groups wrap without overflowing the {width}px footer");
            }
        });
        foreach (var (ring, footer, _) in samples) { ring.Dispose(); footer.Dispose(); }

        if (args.Contains("--dashboard"))
        {
            var realData = Path.Combine(profile, "synthetic");
            var dashboardFixture = new DashboardFixture(realData);
            await Task.Run(() => dashboardFixture.Create());
            if (Environment.GetEnvironmentVariable("CONTEXT_INSIGHT_PROOF_DATA") is { Length: > 0 } local)
            {
                var store = new GlobalStatisticsStore(Path.Combine(local, "db"), Path.Combine(local, "cache"));
                var sample = await Task.Run(() => store.Read(new(DashboardRange.All, null, dashboardFixture.Today, 18), CancellationToken.None));
                Check(sample.Notice is null && sample.Models.Sum(b => b.Tokens) == sample.Tokens && sample.Purposes.Sum(b => b.Calls) == sample.Calls,
                    $"read-only local cross-check: {sample.Calls} requests, {sample.Tokens} tokens, {sample.ToolCalls} tools, {sample.Chats.Length} retained chats");
                var consistentOwners = await Task.Run(() =>
                {
                    var sessionStore = new SessionStatisticsStore(Path.Combine(local, "db"));
                    return sample.Chats.Count(c =>
                    {
                        var session = sessionStore.Read(c.Id, CancellationToken.None);
                        return session.Notice is null && c.Calls == session.Calls && c.Tools == session.Tools.Sum(t => t.Calls) &&
                            session.UsageCoverage == c.Usage;
                    });
                });
                Check(consistentOwners == sample.Chats.Length, $"read-only local session ownership and token totals agree for {consistentOwners}/{sample.Chats.Length} chats");
            }
            await DashboardChecks.RunAsync(host, dashboardFixture, output, Check);
            await HomeExamples.RenderAsync(host, dashboardFixture, output, Check);
            var originalLocale = LocaleManager.CurrentLocale;
            try
            {
                LocaleManager.CurrentLocale = LocaleName.En;
                Tr.Chinese = false;
                var englishFixture = new DashboardFixture(Path.Combine(profile, "english"));
                await Task.Run(() => englishFixture.Create());
                await using var englishPage = new DashboardPage(PackageChecks.ModId, new() { DashboardRefreshSeconds = 0 }, host.Services, default, englishFixture.Store);
                englishPage.Width = 1240;
                englishPage.Height = 887;
                await Shot(host, englishPage, Path.Combine(output, "dashboard-en.png"), extraMs: 320, inspect: () =>
                {
                    var texts = englishPage.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                    Check(texts.Contains("Context Insight") && texts.Contains("Usage trend") && texts.Contains("Active chats") &&
                        !texts.Contains("上下文洞察"), "English dashboard renders localized controls and analysis titles");
                });
            }
            finally { LocaleManager.CurrentLocale = originalLocale; Tr.Chinese = true; }
        }

        if (args.Contains("--examples"))
        {
            var previousLanguage = LocaleManager.CurrentLocale;
            try
            {
                foreach (var chinese in new[] { true, false })
                {
                    LocaleManager.CurrentLocale = chinese ? LocaleName.ZhHans : LocaleName.En;
                    Tr.Chinese = chinese;
                    var demo = Scenario.Snapshot(Scenario.WithActuals(new ConversationAnalyzer(counter)
                        .Analyze(Scenario.Build(useExampleAnswers: true), prefix)));
                    var step = demo.Analysis.Events.First(e => e.Kind == EventKind.Compaction).Step;
                    await ExampleAsync("requests", ThemeVariant.Light, [$"timeline:{step}", $"browser:{step}", "activity:files"]);
                    await ExampleAsync("activity", ThemeVariant.Dark, ["activity:references", "fleet", "diagnostics"]);

                    async Task ExampleAsync(string name, ThemeVariant theme, string[] pages)
                    {
                        Application.Current!.RequestedThemeVariant = theme;
                        var group = Kit.Row(16);
                        var instances = new List<SidebarView>();
                        try
                        {
                            foreach (var target in pages)
                            {
                                var engine = new SessionEngine(new() { DefaultBrowserMode = BrowserMode.Changes }, output);
                                engine.Preview(demo);
                                var pane = new SidebarView(engine);
                                instances.Add(pane);
                                pane.Root.Width = 396;
                                pane.Root.Height = 816;
                                pane.Root.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
                                {
                                    pane.Navigate(target);
                                    if (target != "activity:references") return;
                                    pane.Root.UpdateLayout();
                                    foreach (var kind in new[] { "SkillGroup", "McpGroup" })
                                    {
                                        var row = pane.Root.GetVisualDescendants().OfType<Border>()
                                            .FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == "ContextInsight." + kind);
                                        row?.RaiseEvent(new Avalonia.Input.KeyEventArgs
                                            { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
                                    }
                                });
                                group.Children.Add(Frame(pane.Root));
                            }
                            var language = chinese ? "zh-Hans" : "en";
                            await Shot(host, group, Path.Combine(output, $"{name}-{language}.png"), inspect: () =>
                            {
                                Check(instances.Select(s => s.SelectedTab).SequenceEqual(name == "requests" ? new[] { 1, 2, 3 } : [3, 4, 5]),
                                    $"{language} {name} example uses the requested live drawer tabs");
                                if (name == "activity")
                                    Check(group.GetVisualDescendants().OfType<Border>().Count(c =>
                                        AutomationProperties.GetAutomationId(c) == "ContextInsight.ReferenceLocate") == 3,
                                        $"{language} example shows one skill read and two server calls");
                            });
                        }
                        finally { foreach (var view in instances) view.Dispose(); }
                    }
                }
            }
            finally
            {
                Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
                LocaleManager.CurrentLocale = previousLanguage;
                Tr.Chinese = true;
            }
        }

        var version = typeof(ConversationAnalyzer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
        var zip = Path.GetFullPath(Environment.GetEnvironmentVariable("CONTEXT_INSIGHT_PROOF_PACKAGE") ??
            $"bin/Release/net11.0/{PackageChecks.ModId}-{version}.zip");
        if (args.Contains("--bundle") || args.Contains("--integration")) PackageChecks.Run(zip, version, Check);
        if (args.Contains("--bundle")) await BundleChecks.RunAsync(zip, Check);
        if (args.Contains("--integration"))
        {
            // The packaged mod is loaded by the real mod engine and must mount itself on the host's chat window.
            Anim.Enabled = false;
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
            // The packaged mod uses the host locale in a separate load context. Match
            // both languages explicitly, even on a machine with a different system locale.
            var useEnglish = args.Contains("--english");
            LocaleManager.CurrentLocale = useEnglish ? LocaleName.En : LocaleName.ZhHans;
            Tr.Chinese = !useEnglish;
            ChatThemes.Install(Application.Current!);
            await PrefixChecks.RunAsync(host, Check);
            var originalHome = MountChecks.Home(host).Content;
            var speech = Environment.GetEnvironmentVariable("CONTEXT_INSIGHT_SPEECH_PACKAGE");
            if (!string.IsNullOrEmpty(speech))
            {
                var speechLoad = await host.ModManager.ImportZipAsync(speech);
                if (!host.Mods.IsAvailable("everywhere.speech")) speechLoad = await host.ModManager.SetEnabledAsync("everywhere.speech", true);
                Check(host.Mods.IsAvailable("everywhere.speech"), $"official speech mod activates ({speechLoad.Status})");
                foreach (var diag in speechLoad.Diagnostics) Console.WriteLine($"      {diag.Code}: {diag.Detail}");
            }
            // A retired option may still be owned by an older build on rollback. Preserve it
            // alongside valid preferences and clamp out-of-range values through normal setters.
            var settingsFile = Path.Combine(host.GetModDataDirectory(PackageChecks.ModId), "settings.json");
            await File.WriteAllTextAsync(settingsFile, """
                {"Version":"1.0.0","ShowSidebar":true,"FileSort":2,"RefreshSeconds":9999,
                 "ShowCharts":false,"TimelineCurveMetric":1,"UseAccessiblePalette":false}
                """);
            var imported = await ((Everywhere.Modding.IModManager)host.ModManager).ImportZipAsync(zip);
            Check(host.Mods.IsAvailable(PackageChecks.ModId), $"packaged mod activates in the test host ({imported})");
            await MountChecks.RunAsync(host, originalHome, Check);
            var chat = (Everywhere.Views.ChatWindow)host.Services.GetService(typeof(Everywhere.Views.ChatWindow))!;
            chat.Width = 1220; chat.Height = 860;
            chat.Show();
            for (var i = 0; i < 5; i++) { await host.DrainUIAsync(); await Task.Delay(60); }
            chat.Width = 1220; chat.Height = 860;
            chat.PlatformImpl!.Resize(new Size(1220, 860), WindowResizeReason.User);
            for (var i = 0; i < 10; i++) { await host.DrainUIAsync(); await Task.Delay(60); }
            var manager = (Everywhere.Chat.IChatContextManager)host.Services.GetService(typeof(Everywhere.Chat.IChatContextManager))!;
            await AssistantChecks.RunAsync(host, chat, Check);
            await BranchChecks.RunAsync(host, chat, Check);
            await SubagentChecks.CheckSidebarAsync(host, chat, output, Check);
            var root = manager.CreateChat(isTemporary: true);
            await DrawerChecks.StartersAsync(host, chat, output, Check);
            await root.DispatchAsync(() => Scenario.Build(root.Data, useExampleAnswers: true));
            var usage = new Everywhere.Chat.ChatUsageDetails();
            usage.Update(new Microsoft.Extensions.AI.ChatResponse(new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.Assistant, "ok"))
            { Usage = new Microsoft.Extensions.AI.UsageDetails { InputTokenCount = 17_100, CachedInputTokenCount = 15_900, OutputTokenCount = 620, TotalTokenCount = 17_720 } });
            await root.ReportContextUsageAsync(usage, Scenario.Model, 200_000);
            for (var i = 0; i < 50; i++) { await host.DrainUIAsync(); await Task.Delay(80); }
            bool Has(string name) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(chat).OfType<Control>().Any(c => c.Name == name);
            Check(Has("ContextInsightDrawer"), "drawer is mounted in the chat window");
            Check(Has("ContextInsightOpen"), "title-bar entry is mounted");
            Check(Has("ContextInsightTurn"), "reply footers are mounted");
            var input = chat.FindControl<Everywhere.Views.ChatInputArea>("ChatInputArea")!;
            var trailing = (Panel)input.TrailingContent!;
            var nativeRing = trailing.Children.OfType<Button>().SingleOrDefault(button => button.Flyout is Avalonia.Controls.Flyout);
            var speechButton = trailing.Children.FirstOrDefault(c => c.GetType().Name == "SpeechRecognitionButton");
            Check(nativeRing?.Content is StackPanel && nativeRing.Flyout is Flyout { Content: StackPanel },
                "the native context button owns the enhanced ring and preserves its flyout");
            if (nativeRing?.Flyout is Flyout { Content: StackPanel popup } flyout)
            {
                var originalWidth = popup.Width;
                flyout.ShowAt(nativeRing);
                await host.DrainUIAsync();
                await Task.Delay(180);
                Check(popup.Children.OfType<Border>().Any(c => c.Child is Control { Name: "ContextInsightRing" }) &&
                    popup.Children.OfType<Button>().Any(c => c.Name == "CompactContextButton" && c.IsVisible) && popup.Width > originalWidth,
                    "opening the ring realizes the detailed flyout next to the native compact command");
                flyout.Hide();
                await host.DrainUIAsync();
                await Task.Delay(180);
                Check(popup.Width == originalWidth && !popup.Children.OfType<Border>().Any(c => c.Child is Control { Name: "ContextInsightRing" }),
                    "closing the ring releases the summary and restores the native width");
            }
            if (!string.IsNullOrEmpty(speech))
                Check(speechButton is not null && nativeRing is not null && trailing.Children.IndexOf(speechButton) > trailing.Children.IndexOf(nativeRing),
                    "the official dictation control stays between the enhanced ring and composer actions");
            await BubbleChecks.RunAsync(host, chat, Check);
            await DrawerChecks.RunAsync(host, chat, output, Check);
            var neighbor = new Button { Content = "Other mod", Width = 48 };
            trailing.Children.Insert(0, neighbor);
            await MountChecks.CheckChatSettingsAsync(host, chat, Check);
            Check(ReferenceEquals(input.TrailingContent, trailing) && trailing.Children[0] == neighbor, "ring toggles keep the host panel and other mod controls");
            var size = new PixelSize((int)Math.Max(chat.Bounds.Width, chat.ClientSize.Width), (int)Math.Max(chat.Bounds.Height, chat.ClientSize.Height));
            using (var bitmap = new RenderTargetBitmap(size, new Vector(96, 96)))
            {
                bitmap.Render(chat);
                bitmap.Save(Path.Combine(output, "chat-window.png"), PngBitmapEncoderOptions.Default);
                Console.WriteLine($"SHOT  chat-window.png {size.Width}x{size.Height}");
            }
            await NavigationChecks.RunAsync(host, chat, output, Check);
            var unloaded = await host.ModManager.SetEnabledAsync(PackageChecks.ModId, isEnabled: false);
            for (var i = 0; i < 10; i++) { await host.DrainUIAsync(); await Task.Delay(50); }
            Check(ReferenceEquals(input.TrailingContent, trailing) && trailing.Children[0] == neighbor && nativeRing?.Content is ShadUI.ProgressRing &&
                (speechButton is null || trailing.Children.Contains(speechButton)), "unloading restores the host ring and preserves sibling controls");
            trailing.Children.Remove(neighbor);
            Check(ReferenceEquals(MountChecks.Home(host).Content, originalHome), "unloading restores the same Home control tree");
            Check(!Has("ContextInsightDrawer") && !Has("ContextInsightOpen") && !Has("ContextInsightTurn"), "disabling removes every mounted surface");
            foreach (var diagnostic in unloaded.Diagnostics) Console.WriteLine($"      {diagnostic.Code}: {diagnostic.Detail}");
            Check(unloaded.Status.ToString() == "Applied", $"unload status {unloaded.Status}; restart required: {host.ModManager.IsRestartRequired}");
            Check(!unloaded.Diagnostics.Any(d => d.Code == "CollectionUnconfirmed") && !host.ModManager.IsRestartRequired,
                "host confirms retired mod collection without a restart");
            var enabled = await host.ModManager.SetEnabledAsync(PackageChecks.ModId, true);
            for (var i = 0; i < 6; i++) { await host.DrainUIAsync(); await Task.Delay(50); }
            Check(host.Mods.IsAvailable(PackageChecks.ModId) && MountChecks.Home(host).Content is Control { Name: "ContextInsightDashboard" },
                $"packaged mod re-enables cleanly in the same process ({enabled.Status})");
            if (host.Mods.IsAvailable(PackageChecks.ModId)) await DrawerChecks.HoverBeforeUnloadAsync(host, chat, Check);
            var secondStop = await host.ModManager.SetEnabledAsync(PackageChecks.ModId, false);
            Check(!host.ModManager.IsRestartRequired && secondStop.Diagnostics.Count == 0 && ReferenceEquals(MountChecks.Home(host).Content, originalHome),
                $"a second disable cycle restores Home and frees the plugin ({secondStop.Status})");
            using var saved = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(settingsFile));
            var options = saved.RootElement;
            Check(options.GetProperty("FileSort").GetInt32() == 2 && options.GetProperty("RefreshSeconds").GetInt32() == 60 &&
                options.GetProperty("TimelineCurveMetric").GetInt32() == 1 && !options.GetProperty("ShowCharts").GetBoolean() &&
                options.GetProperty("ReplaceHome").GetBoolean() && !options.GetProperty("EnableContextCommand").GetBoolean(),
                "legacy settings are retained, bounds normalized and new defaults persisted after reactivation");
            chat.Close();
        }
    }, new ModTestHostOptions { IsOnlyDevMods = true });
}
catch (Exception error)
{
    Console.WriteLine("ERROR " + error);
    failures++;
}
finally { try { Directory.Delete(profile, true); } catch (IOException) { } }
Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;

static Border Frame(Control content)
{
    var frame = new Border { Child = content, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), ClipToBounds = true };
    frame.Bind(Border.BackgroundProperty, "WindowBackgroundColor");
    frame.Bind(Border.BorderBrushProperty, "BorderColor");
    return frame;
}

static void Expand(Control root)
{
    // Open the first clickable row of the footer so its detail card is part of the picture.
    if (root is Border { Child: StackPanel { Children: [Border pill, ..] } })
        pill.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
}

static async Task Shot(IModTestContext host, Control content, string path, int extraMs = 0, Action? inspect = null)
{
    var settleMs = ProofOptions.SettleMs + extraMs;
    var surface = new Border { Child = content, Padding = new Thickness(20) };
    surface.Bind(Border.BackgroundProperty, "DialogBackgroundColor");
    var window = new Window { Content = surface, SizeToContent = SizeToContent.WidthAndHeight };
    window.Show();
    for (var i = 0; i < 24; i++) { await host.DrainUIAsync(); await Task.Delay(settleMs / 24); }
    window.UpdateLayout();
    inspect?.Invoke();
    var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(surface.Bounds.Width)), Math.Max(1, (int)Math.Ceiling(surface.Bounds.Height)));
    using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
    bitmap.Render(surface);
    bitmap.Save(path, PngBitmapEncoderOptions.Default);
    Console.WriteLine($"SHOT  {Path.GetFileName(path)} {size.Width}x{size.Height}");
    window.Close();
}

internal static class ProofOptions
{
    public static int SettleMs = 250;
}
