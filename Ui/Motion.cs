using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Posyra.ContextInsight.Ui;

/// <summary>Shared timing and easing for every animated surface. Turning motion off makes all of them settle at once.</summary>
internal static class Anim
{
    public static volatile bool Enabled = true;
    public const double Quick = 140, Standard = 240, Gentle = 420, Chart = 620;
    public static readonly Easing Out = new CubicEaseOut();
    public static readonly Easing InOut = new CubicEaseInOut();
    public static readonly Easing Spring = new QuinticEaseOut();

    public static double EaseOut(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);
    public static double EaseOutQuint(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 5);
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
    public static bool Live(Visual visual) => TopLevel.GetTopLevel(visual) is not null;

    /// <summary>Fades and lifts a control into place the first time it is shown. Later items start slightly later.</summary>
    public static T Enter<T>(this T control, int index = 0, double rise = 10) where T : Control
    {
        if (!Enabled) return control;
        control.Opacity = 0;
        control.RenderTransform = TransformOperations.Parse($"translateY({rise.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
        void Play()
        {
            var delay = Ms(Math.Min(index, 14) * 38);
            control.Transitions =
            [
                new DoubleTransition { Property = Visual.OpacityProperty, Duration = Ms(Gentle - 120), Delay = delay, Easing = Out },
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Ms(Gentle), Delay = delay, Easing = Spring }
            ];
            Dispatcher.UIThread.Post(() =>
            {
                control.Opacity = 1;
                control.RenderTransform = TransformOperations.Parse("translateY(0px)");
            }, DispatcherPriority.Loaded);
        }
        if (Anim.Live(control)) Play();
        else
        {
            void Attached(object? sender, VisualTreeAttachmentEventArgs e) { control.AttachedToVisualTree -= Attached; Play(); }
            control.AttachedToVisualTree += Attached;
        }
        return control;
    }

    /// <summary>Eases background changes, used for hover and selection.</summary>
    public static T Smooth<T>(this T control, params AvaloniaProperty[] brushes) where T : Control
    {
        if (!Enabled) return control;
        var transitions = control.Transitions ?? [];
        foreach (var property in brushes)
            transitions.Add(property.PropertyType == typeof(double)
                ? new DoubleTransition { Property = property, Duration = Ms(Quick), Easing = Out }
                : new BrushTransition { Property = property, Duration = Ms(Quick), Easing = Out });
        control.Transitions = transitions;
        return control;
    }

    /// <summary>Runs a frame callback with eased progress from 0 to 1. Returns a handle that stops it.</summary>
    public static IDisposable Run(Visual anchor, double milliseconds, Action<double> step, Action? done = null, Func<double, double>? ease = null)
    {
        var state = new Runner(anchor, milliseconds, step, done, ease ?? EaseOut);
        state.Start();
        return state;
    }

    private sealed class Runner(Visual anchor, double ms, Action<double> step, Action? done, Func<double, double> ease) : IDisposable
    {
        private TimeSpan? _origin;
        private bool _stopped;

        public void Start()
        {
            if (!Enabled || ms <= 0 || TopLevel.GetTopLevel(anchor) is not { } top) { Finish(); return; }
            top.RequestAnimationFrame(Frame);
        }

        private void Frame(TimeSpan now)
        {
            if (_stopped) return;
            _origin ??= now;
            var t = Math.Clamp((now - _origin.Value).TotalMilliseconds / ms, 0, 1);
            step(ease(t));
            if (t >= 1) { _stopped = true; done?.Invoke(); return; }
            if (TopLevel.GetTopLevel(anchor) is { } top) top.RequestAnimationFrame(Frame); else Finish();
        }

        private void Finish()
        {
            if (_stopped) return;
            _stopped = true; step(1); done?.Invoke();
        }

        public void Dispose() => _stopped = true;
    }

    /// <summary>Opens or closes a region by animating its height, then returns it to automatic sizing.</summary>
    public static void Reveal(Control region, bool open, Action? done = null)
    {
        if (!Enabled || !Anim.Live(region))
        {
            region.IsVisible = open; region.Height = double.NaN; region.Opacity = 1; done?.Invoke();
            return;
        }
        region.ClipToBounds = true;
        if (open)
        {
            region.IsVisible = true; region.Height = double.NaN;
            region.Measure(new Size(region.Bounds.Width > 0 ? region.Bounds.Width : ((region.Parent as Control)?.Bounds.Width ?? 320), double.PositiveInfinity));
            var target = region.DesiredSize.Height;
            region.Height = 0; region.Opacity = 0;
            Run(region, Standard + Math.Min(160, target / 4), t => { region.Height = target * t; region.Opacity = t; },
                () => { region.Height = double.NaN; region.Opacity = 1; done?.Invoke(); }, EaseOutQuint);
        }
        else
        {
            var from = region.Bounds.Height;
            Run(region, Standard, t => { region.Height = from * (1 - t); region.Opacity = 1 - t; },
                () => { region.IsVisible = false; region.Height = double.NaN; region.Opacity = 1; done?.Invoke(); });
        }
    }

    /// <summary>Counts a number towards its new value.</summary>
    public static IDisposable Count(TextBlock block, double from, double to, Func<double, string> format)
    {
        if (!Enabled || Math.Abs(to - from) < double.Epsilon || !Anim.Live(block)) { block.Text = format(to); return EmptyDisposable.Instance; }
        return Run(block, Gentle + 120, t => block.Text = format(Lerp(from, to, t)), () => block.Text = format(to), EaseOutQuint);
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Instance = new();
        public void Dispose() { }
    }
}

/// <summary>Shows one page at a time and cross-fades with a short directional slide when the page changes.</summary>
internal sealed class PageHost : Panel
{
    private Control? _current;
    public Control? Current => _current;

    public void Show(Control next, int direction = 1)
    {
        if (ReferenceEquals(next, _current)) return;
        var old = _current;
        _current = next;
        if (!Anim.Enabled || !Anim.Live(this))
        {
            Children.Clear(); next.Opacity = 1; next.RenderTransform = null; Children.Add(next);
            return;
        }
        if (old is not null)
        {
            old.IsHitTestVisible = false;
            old.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Anim.Quick - 30), Easing = Anim.Out }];
            old.Opacity = 0;
            DispatcherTimer.RunOnce(() => { if (!ReferenceEquals(old, _current)) Children.Remove(old); }, TimeSpan.FromMilliseconds(Anim.Quick));
        }
        next.Transitions = null;
        next.IsHitTestVisible = true;
        next.Opacity = 0;
        next.RenderTransform = TransformOperations.Parse($"translateX({direction * 14}px)");
        if (!Children.Contains(next)) Children.Add(next);
        next.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Anim.Standard), Delay = TimeSpan.FromMilliseconds(40), Easing = Anim.Out },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Anim.Standard + 80), Easing = Anim.Spring }
        ];
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(next, _current)) return;
            next.Opacity = 1;
            next.RenderTransform = TransformOperations.Parse("translateX(0px)");
        }, DispatcherPriority.Loaded);
    }
}