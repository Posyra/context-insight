using System.Collections.Specialized;
using System.Reactive.Disposables;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Everywhere.Mods.Api;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Posyra.ContextInsight.Views;
using ShadUI;

namespace Posyra.ContextInsight;

/// <summary>Keep the native usage binding, click target and compact command, even as neighboring slots change.</summary>
internal sealed class RingDecoration : IDisposable
{
    private readonly ChatWindow _window;
    private readonly SessionEngine _engine;
    private readonly Button _button;
    private readonly ChatInputArea _input;
    private readonly Panel _trailing;
    private readonly ProgressRing _native;
    private readonly Grid _glyph = new() { Width = 27, Height = 27, IsHitTestVisible = false };
    private readonly DonutChart _inner = new(17) { Thickness = 0.2, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _pill = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _percent = Kit.Num(null, 11, FontWeight.Medium).Named("RingPercent");
    private readonly List<IDisposable> _leases = [];
    private (Mix, bool)? _lastMix;

    public RingDecoration(SessionEngine engine, ChatInputArea input, Panel trailing, Button button, ProgressRing native)
    {
        _input = input; _trailing = trailing;
        _window = engine.Window; _button = button; _engine = engine; _native = native;
        _trailing.Children.CollectionChanged += TrailingChanged;
        _input.SizeChanged += Resized;
        _leases.Add(button.SetValue(Layoutable.WidthProperty, double.NaN, BindingPriority.Animation)!);
        _leases.Add(button.SetValue(TemplatedControl.PaddingProperty, new Thickness(6, 0), BindingPriority.Animation)!);
        _leases.Add(_native.SetValue(ProgressRing.SizeProperty, 27d, BindingPriority.Animation)!);
        _leases.Add(button.SetValue(ToolTip.TipProperty, Tr.Of("上下文窗口：点击查看构成、最近增量与活动", "Context window: composition, recent growth and activity"), BindingPriority.Animation)!);
        AutomationProperties.SetName(_pill, Tr.Of("上下文洞察", "Context Insight"));
        button.Content = null; _glyph.Children.Add(_native); _glyph.Children.Add(_inner);
        _pill.Children.Add(_glyph); _pill.Children.Add(_percent); button.Content = _pill;
        engine.Changed += Update;
        Update();
    }

    private void Resized(object? sender, SizeChangedEventArgs e) => FitComposer();
    private void TrailingChanged(object? sender, NotifyCollectionChangedEventArgs e) => FitComposer();

    private void FitComposer()
    {
        var available = _input.Bounds.Width > 0 ? _input.Bounds.Width : _window.ClientSize.Width;
        // Speech inserts its button immediately before the native send/stop slots. Never replace
        // TrailingContent or reserve an absolute screen position for the ring.
        var extras = _trailing.Children.Where(c => c.IsVisible && !ReferenceEquals(c, _button))
            .Sum(c => Math.Max(32, c.DesiredSize.Width));
        _percent.IsVisible = _engine.Settings.ShowRingPercent && available - extras >= 460;
    }

    public static ChatSurfaceViewLease Summary(SessionEngine engine, Panel? popup)
    {
        var view = new RingView(engine);
        view.Root.Name = "ContextInsightRing";
        IDisposable? width = null;
        void Fit()
        {
            var size = engine.Window.ClientSize;
            width?.Dispose();
            width = popup?.SetValue(Layoutable.WidthProperty, Math.Clamp(Math.Floor(size.Width - 54), 220, 380), BindingPriority.Animation);
            view.SetAvailableHeight(size.Height);
        }
        void Resize(object? sender, SizeChangedEventArgs args) => Fit();
        Fit();
        engine.Window.SizeChanged += Resize;
        return new(view.Root, Disposable.Create(() =>
        {
            engine.Window.SizeChanged -= Resize;
            width?.Dispose();
            view.Dispose();
        }));
    }

    private void Update()
    {
        var s = _engine.Snapshot;
        _percent.Text = Fmt.Percent(s.Occupied);
        FitComposer();
        var key = (s.Reading.Parts, Palette.Accessible);
        if (_lastMix == key) return;
        _lastMix = key;
        _inner.Set([.. Cats.All.Where(c => s.Reading.Parts[c] > 0).Select(c => new DonutChart.Slice(Tr.Name(c), s.Reading.Parts[c], Palette.Of(c)))], string.Empty, string.Empty);
    }

    public void Dispose()
    {
        _engine.Changed -= Update;
        _input.SizeChanged -= Resized;
        _trailing.Children.CollectionChanged -= TrailingChanged;
        if (ReferenceEquals(_button.Content, _pill)) { _button.Content = null; _glyph.Children.Remove(_native); _button.Content = _native; }
        _glyph.Children.Clear();
        foreach (var lease in _leases) lease.Dispose();
    }
}
