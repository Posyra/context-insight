using System.Runtime.CompilerServices;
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
    private static volatile bool _enabled = true;
    public static bool Enabled
    {
        get => _enabled && !ShadUI.MotionAssist.IsReducedMotion;
        set => _enabled = value;
    }
    public static bool CanAnimate(Visual target) => Enabled && !ShadUI.MotionAssist.GetIsReducedMotion(target);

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
        if (!CanAnimate(control)) return control;
        control.Opacity = 0;
        control.RenderTransform = TransformOperations.Parse($"translateY({rise.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
        void Play()
        {
            // The control can inherit a reduced-motion preference only after it has a parent.
            if (!CanAnimate(control))
            {
                control.Opacity = 1;
                control.RenderTransform = null;
                return;
            }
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
        if (!CanAnimate(control)) return control;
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
            if (!CanAnimate(anchor) || ms <= 0 || TopLevel.GetTopLevel(anchor) is not { } top) { Finish(); return; }
            top.RequestAnimationFrame(Frame);
        }

        private void Frame(TimeSpan now)
        {
            if (_stopped) return;
            if (!CanAnimate(anchor)) { Finish(); return; }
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

    private static readonly ConditionalWeakTable<Control, IDisposable> Reveals = new();

    /// <summary>Disclosures animate only opacity and translation. Rapid reversals cancel prior completions.</summary>
    public static void Reveal(Control region, bool open, Action? done = null)
    {
        if (Reveals.TryGetValue(region, out var previous)) { previous.Dispose(); Reveals.Remove(region); }
        if (!CanAnimate(region) || !Live(region))
        {
            region.IsVisible = open; region.Opacity = 1; region.RenderTransform = null;
            done?.Invoke();
            return;
        }
        var initial = region.IsVisible ? region.Opacity : 0;
        var transform = new TranslateTransform();
        region.RenderTransform = transform;
        region.IsVisible = true;
        region.Opacity = initial;
        var motion = Run(region, open ? Standard : Quick, t =>
        {
            region.Opacity = Lerp(initial, open ? 1 : 0, t);
            transform.Y = (1 - region.Opacity) * -5;
        }, () =>
        {
            region.IsVisible = open; region.Opacity = 1; region.RenderTransform = null;
            Reveals.Remove(region);
            done?.Invoke();
        });
        Reveals.Add(region, motion);
    }

    /// <summary>Counts a number towards its new value.</summary>
    public static IDisposable Count(TextBlock block, double from, double to, Func<double, string> format)
    {
        if (!CanAnimate(block) || Math.Abs(to - from) < double.Epsilon || !Anim.Live(block)) { block.Text = format(to); return EmptyDisposable.Instance; }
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
        if (!Anim.CanAnimate(this) || !Anim.Live(this))
        {
            Children.Clear(); next.Transitions = null; next.IsHitTestVisible = true; next.Opacity = 1; next.RenderTransform = null; Children.Add(next);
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
