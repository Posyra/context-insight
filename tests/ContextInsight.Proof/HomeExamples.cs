using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Everywhere.I18N;
using Everywhere.Modding.Testing;
using Everywhere.Views.Pages;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Views;
using ShadUI;

namespace Posyra.ContextInsight.Proof;

/// <summary>Exercise the actual Home template and its local styles with a generated dashboard data set.</summary>
internal static class HomeExamples
{
    public static async Task RenderAsync(IModTestContext host, DashboardFixture fixture, string output, Action<bool, string> check)
    {
        var locale = LocaleManager.CurrentLocale;
        var previous = Application.Current!.RequestedThemeVariant;
        var originalLanguage = Tr.Chinese;
        try
        {
            foreach (var chinese in new[] { true, false })
            {
                Tr.Chinese = chinese;
                LocaleManager.CurrentLocale = chinese ? LocaleName.ZhHans : LocaleName.En;
                var language = chinese ? "zh-Hans" : "en";
                var home = new HomePage(host.Services);
                var original = home.Content;
                await using var dashboard = new DashboardPage(PackageChecks.ModId, new() { DashboardRefreshSeconds = 0 },
                    host.Services, default, fixture.Store);
                using (var support = dashboard.RetainSupportCard(home))
                using (var lease = home.SetValue(ContentControl.ContentProperty, dashboard, BindingPriority.Animation))
                {
                    var frame = new Border { Child = home }.Bind(Border.BackgroundProperty, "DialogBackgroundColor");
                    var parent = new Window { Content = frame, Width = 1240, Height = chinese ? 885 : 856 };
                    try
                    {
                        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
                        parent.Show();
                        await Render(false, false);
                        await Render(true, false);
                        await Render(true, true);
                    }
                    finally
                    {
                        parent.Close();
                        frame.Child = null;
                    }

                    async Task Render(bool dark, bool narrow)
                    {
                        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
                        if (narrow)
                        {
                            parent.Width = 460;
                            parent.Height = chinese ? 989 : 962;
                            parent.PlatformImpl!.Resize(new Size(460, parent.Height), WindowResizeReason.User);
                        }
                        for (var n = 0; n < 16; n++) { await host.DrainUIAsync(); await Task.Delay(!dark ? Anim.Enabled ? 78 : 35 : 18); }
                        parent.UpdateLayout();
                        var card = dashboard.GetVisualDescendants().OfType<SmoothBorder>().Single(b => b.Classes.Contains("HomeCard"));
                        var controls = card.GetVisualDescendants().OfType<Button>().ToArray();
                        var buttonsFit = controls.All(b => b.IsEffectivelyVisible && b.Bounds.Height > 0 &&
                            b.TranslatePoint(new Point(), card) is { X: >= 0, Y: >= 0 } &&
                            b.TranslatePoint(new Point(b.Bounds.Width, b.Bounds.Height), card) is { } end &&
                            end.X <= card.Bounds.Width + 1 && end.Y <= card.Bounds.Height + 1);
                        var tag = (narrow ? "compact" : dark ? "dark" : "light") + "-" + language;
                        check(support is not null && card.IsEffectivelyVisible && buttonsFit &&
                            controls.Any(b => b.Command == home.ViewModel.DismissSupportCardCommand) &&
                            controls.Any(b => b.Flyout is MenuFlyout { Items.Count: 2 }) &&
                            card.Child is DockPanel dock && DockPanel.GetDock(dock.Children[0]) == (narrow ? Dock.Bottom : Dock.Right),
                            $"{tag} Home shows the native support actions inside the card and reflows them at narrow widths");
                        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(frame.Bounds.Size, 1), new Vector(96, 96));
                        bitmap.Render(frame);
                        var path = Path.Combine(output, "home-" + tag + ".png");
                        bitmap.Save(path, PngBitmapEncoderOptions.Default);
                        Console.WriteLine($"SHOT  {Path.GetFileName(path)} {frame.Bounds.Size}");
                    }
                }
                check(ReferenceEquals(original, home.Content), $"{language} Home preview restores the original control and bindings");
            }
        }
        finally
        {
            Tr.Chinese = originalLanguage;
            LocaleManager.CurrentLocale = locale;
            Application.Current!.RequestedThemeVariant = previous;
        }
    }
}
