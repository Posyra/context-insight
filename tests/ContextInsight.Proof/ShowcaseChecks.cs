using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Everywhere.Configuration;
using Everywhere.I18N;
using Everywhere.Messages;
using Everywhere.Modding.Testing;
using Everywhere.ViewModels;
using Everywhere.Views.Modding;
using LiveMarkdown.Avalonia;
using Microsoft.Extensions.DependencyInjection;

namespace Posyra.ContextInsight.Proof;

internal static class ShowcaseChecks
{
    public static async Task RunAsync(IModTestContext host, MainViewModel main, Window parent, string output,
        Func<int, Task> drain, Action<bool, string> check)
    {
        T? Find<T>(string suffix) where T : Control => parent.GetVisualDescendants().OfType<T>()
            .FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.Showcase" + suffix);
        async Task WaitAsync(Func<bool> condition)
        {
            for (var i = 0; i < 90 && !condition(); i++) await drain(1);
            await drain(3);
        }
        void Save(string name)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)parent.ClientSize.Width, (int)parent.ClientSize.Height), new Vector(96, 96));
            bitmap.Render(parent);
            bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        void Tap(string suffix) => Click(Find<Button>(suffix)!);
        void Click(Button target)
        {
            var point = target.TranslatePoint(new Rect(target.Bounds.Size).Center, parent)!.Value;
            parent.MouseMove(point);
            parent.MouseDown(point, MouseButton.Left);
            parent.MouseUp(point, MouseButton.Left);
        }
        bool Ready() => Find<Image>(".Hero")?.Source is Bitmap &&
            Enumerable.Range(0, 4).All(i => Find<Image>($".Thumbnail.{i}")?.Source is Bitmap);
        // Match App.InitializeMarkdown for packaged SVG icons in the isolated application.
        AsyncImageLoader.DefaultDecoders = [SvgImageDecoder.Shared, DefaultBitmapDecoder.Shared];
        host.Services.GetRequiredService<PersistentState>().HasShownModdingIntroduction = true;
        // The card test leaves Home at the bottom. Exercise the dashboard's own route back to the mod.
        async Task OpenFromHomeAsync()
        {
            var scroll = parent.GetVisualDescendants().OfType<ScrollViewer>().Single(c =>
                AutomationProperties.GetAutomationId(c) == "ContextInsight.DashboardScroll");
            scroll.Offset = default;
            await drain(8);
            Click(scroll.GetVisualDescendants().OfType<Button>().Single(c =>
                AutomationProperties.GetAutomationId(c) == "ContextInsight.Preferences"));
        }
        await OpenFromHomeAsync();
        await WaitAsync(Ready);
        check(parent.GetVisualDescendants().OfType<ModDetailPage>().Any(c => c.ViewModel.ActiveDetailMod?.Id == PackageChecks.ModId),
            "the Home preferences button opens the installed Context Insight package by its manifest ID");
        await drain(8);
        Save("mod-showcase");
        var content = Find<StackPanel>("");
        var detail = parent.GetVisualDescendants().OfType<ModDetailPage>().FirstOrDefault();
        var markdown = detail?.GetVisualDescendants().OfType<ModReadmeMarkdownRenderer>().FirstOrDefault();
        check(Ready() && content?.IsEffectivelyVisible == true && detail?.ViewModel.ActiveDetailMod?.Id == PackageChecks.ModId && markdown is { IsVisible: true },
            "the mod overview displays one local hero and four thumbnails alongside the original Markdown");
        if (!Ready() || content is null || detail is null || markdown is null)
        {
            Console.WriteLine($"      Detail={detail?.ViewModel.ActiveDetailMod?.Id}, gallery={content is not null}, readme={markdown is not null}, host={main.SelectedItem?.Route?.GetType().Name}");
            return;
        }
        check(detail.GetVisualDescendants().OfType<Image>().FirstOrDefault(i => i.Name == "DetailModIconImage")?.Source is not null, "the mod manifest provides a decodable logo to the real host icon loader");
        check(markdown.TranslatePoint(default, content)?.Y >= content.Bounds.Height && !markdown.AllowLocalLinks,
            "the README stays below the gallery with host link restrictions intact");
        var images = content.GetVisualDescendants().OfType<Image>().ToArray();
        var previous = Find<Image>(".Hero")!.Source;
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        await WaitAsync(() => Find<Image>(".Hero")?.Source is { } current && !ReferenceEquals(previous, current));
        check(!ReferenceEquals(previous, Find<Image>(".Hero")?.Source), "dark mode refreshes the header artwork in place");
        Save("mod-showcase-dark");
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        await drain(8);
        Tap(".Open.0");
        await WaitAsync(() => Find<Image>(".Image")?.Source is Bitmap);
        check(Find<Border>(".Viewer")?.IsEffectivelyVisible == true && Find<Image>(".Image")?.Source is Bitmap { PixelSize.Width: >= 1200 },
            "clicking a screenshot opens its full-resolution preview");
        if (Find<Border>(".Viewer") is null) return;
        Save("mod-preview");
        Tap(".Next");
        await WaitAsync(() => Find<Image>(".Image")?.Source is Bitmap { PixelSize.Width: 1220 });
        check(Find<Image>(".Image")?.Source is Bitmap { PixelSize.Width: 1220 }, "next displays the full chat example");
        parent.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        await WaitAsync(() => Find<Image>(".Image")?.Source is Bitmap { PixelSize.Width: 1266 });
        check(Find<Image>(".Image")?.Source is Bitmap { PixelSize.Width: 1266 }, "keyboard navigation reaches the request example");
        Tap(".Zoom");
        await drain(4);
        var scroll = Find<Image>(".Image")?.FindAncestorOfType<ScrollViewer>();
        check(scroll is not null && scroll.Extent.Width > scroll.Viewport.Width, "actual-size preview supports scrolling");
        parent.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await drain(4);
        check(Find<Border>(".Viewer") is null && Find<Button>(".Open.2")?.IsFocused == true, "Escape closes the preview and returns focus to its thumbnail");
        var lang = LocaleManager.CurrentLocale;
        LocaleManager.CurrentLocale = lang == LocaleName.En ? LocaleName.ZhHans : LocaleName.En;
        await WaitAsync(() => Ready() && !ReferenceEquals(Find<StackPanel>(""), content));
        check(Ready() && AutomationProperties.GetName(Find<Button>(".Open.0")!) == (lang == LocaleName.En ? "主页总览" : "Home") &&
            parent.GetVisualDescendants().OfType<StackPanel>().Count(c => AutomationProperties.GetAutomationId(c) == "ContextInsight.Showcase") == 1,
            "language switching updates the example captions without duplicating the gallery");
        LocaleManager.CurrentLocale = lang;
        await WaitAsync(() => Ready() && AutomationProperties.GetName(Find<Button>(".Open.0")!) == (lang == LocaleName.En ? "Home" : "主页总览"));
        var originalSize = parent.ClientSize;
        foreach (var width in new[] { 840, 638, 460 })
        {
            parent.Width = width;
            parent.PlatformImpl!.Resize(new Size(width, 810), WindowResizeReason.User);
            await drain(8);
            var gallery = Find<StackPanel>("")!;
            var text = parent.GetVisualDescendants().OfType<ModReadmeMarkdownRenderer>().FirstOrDefault();
            var overflow = gallery.GetVisualDescendants().OfType<Button>().Any(c => c.TranslatePoint(default, gallery)?.X < -1 ||
                c.TranslatePoint(new Point(c.Bounds.Width, 0), gallery)?.X > gallery.Bounds.Width + 1);
            check(gallery.Bounds.Width > 0 && !overflow && text?.TranslatePoint(default, gallery)?.Y >= gallery.Bounds.Height,
                $"preview tiles and reading column fit at {width}px ({gallery.Bounds.Width:0}px available)");
            if (width == 638) Save("mod-showcase-narrow");
        }
        parent.Width = originalSize.Width;
        parent.PlatformImpl!.Resize(originalSize, WindowResizeReason.User);
        await drain(12);
        var tabs = Find<StackPanel>("")!.FindAncestorOfType<TabControl>() ?? throw new InvalidOperationException("Missing overview tabs");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 1);
        await drain(12);
        check(Find<StackPanel>("")?.IsEffectivelyVisible != true, "gallery stays off the native settings tab");
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 0);
        await WaitAsync(Ready);
        if (host.Mods.IsAvailable("everywhere.speech"))
        {
            main.NavigateTo(MainViewNavigateMessage.ToMod("everywhere.speech"));
            await drain(18);
            check(Find<StackPanel>("") is null && parent.GetVisualDescendants().OfType<ModDetailPage>().Any(c => c.ViewModel.ActiveDetailMod?.Id == "everywhere.speech"),
                "other mod descriptions remain untouched");
        }
        main.NavigateTo(MountChecks.Home(host));
        await drain(15);
        check(Find<StackPanel>("") is null && images.Length == 5 && images.All(i => i.Source is null),
            "leaving mod details drops gallery bitmaps and restores Home");

        main.NavigateTo(MainViewNavigateMessage.ToMod(PackageChecks.ModId));
        await WaitAsync(Ready);
        Tap(".Open.3");
        await WaitAsync(() => Find<Image>(".Image")?.Source is Bitmap);
        check(Find<Border>(".Viewer")?.IsEffectivelyVisible == true, "the dark references example is open before a hot disable");
        var disabled = await host.ModManager.SetEnabledAsync(PackageChecks.ModId, false);
        await drain(8);
        check(!host.ModManager.IsRestartRequired && disabled.Diagnostics.Count == 0 && Find<Border>(".Viewer") is null && Find<StackPanel>("") is null &&
            parent.GetVisualDescendants().OfType<ModReadmeMarkdownRenderer>().Any(c => c.Text?.Length > 100),
            $"disabling with a preview open restores the plain guide and retires the mod ({disabled.Status})");
        var enabled = await host.ModManager.SetEnabledAsync(PackageChecks.ModId, true);
        await WaitAsync(Ready);
        check(Ready() && host.Mods.IsAvailable(PackageChecks.ModId), $"enabling from the already open details page mounts fresh examples ({enabled.Status})");
        main.NavigateTo(MountChecks.Home(host));
        await drain(15);
    }
}
