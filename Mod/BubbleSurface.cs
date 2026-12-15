using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Posyra.ContextInsight.Views;
using ShadUI;

namespace Posyra.ContextInsight;

/// <summary>A separate visual tree on the same read-only engine. Never move controls out of ChatWindow.</summary>
internal sealed class BubbleSurface : IDisposable
{
    private readonly SessionEngine _engine;
    private readonly Action<BubbleSurface> _release;
    private readonly SidebarView? _details;
    private readonly ProgressRing? _usage;
    private readonly DonutChart? _parts;
    private readonly TextBlock? _text;
    private (Mix Parts, bool Accessible)? _last;
    private TopLevel? _owner;
    private bool _disposed, _active;
    public Border Root { get; } = new();
    public ChatWindow Window => _engine.Window;

    public BubbleSurface(SessionEngine engine, string target, Action<BubbleSurface> release)
    {
        _engine = engine;
        _release = release;
        if (target == "meter")
        {
            _usage = new ProgressRing { Size = 24, StrokeThickness = 2, TrackBrush = new SolidColorBrush(Palette.Slate, 0.18),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _parts = new DonutChart(14) { Thickness = .24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _text = Kit.Num(null, 11, FontWeight.Medium);
            _text.Name = "ContextInsightBubblePercent";
            _text.VerticalAlignment = VerticalAlignment.Center;
            Root.IsHitTestVisible = false;
            Root.Name = "ContextInsightBubbleMeter";
            Root.Child = Kit.Row(4, new Grid { Width = 24, Height = 24, Children = { _usage, _parts } }, _text);
            Update();
        }
        else
        {
            Root.Name = "ContextInsightBubbleDetails";
            _details = new SidebarView(engine, embedded: true);
            Root.Child = _details.Root;
            _details.Navigate(target);
        }
        Root.AttachedToVisualTree += Attached;
        Root.DetachedFromVisualTree += Detached;
    }

    private void Attached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _owner = TopLevel.GetTopLevel(Root);
        if (_owner is null) return;
        _owner.PropertyChanged += Visibility;
        Active(_owner.IsVisible);
    }
    private void Visibility(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty) Active(_owner?.IsVisible == true);
    }
    private void Detached(object? sender, VisualTreeAttachmentEventArgs e) => Disconnect();
    private void Disconnect()
    {
        if (_owner is not null) _owner.PropertyChanged -= Visibility;
        _owner = null;
        Active(false);
    }
    private void Active(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (_details is null)
        {
            if (active) _engine.Changed += Update;
            else _engine.Changed -= Update;
        }
        _engine.EmbeddedSurface(active, _details?.Root ?? Root, _details is null ? null : _details.Navigate,
            _details is null ? null : _details.ShowStep);
        if (active) Update();
    }

    private void Update()
    {
        if (_disposed || _parts is null || _usage is null || _text is null) return;
        var s = _engine.Snapshot;
        _text.Text = Fmt.Percent(s.Occupied);
        _text.IsVisible = _engine.Settings.ShowRingPercent;
        _usage.Value = Math.Clamp(s.Occupied ?? 0, 0, 1);
        _usage.IndicatorBrush = Palette.Solid(s.Occupied * 100 >= _engine.Settings.WarningPercent ? Palette.Orange : Palette.Teal);
        AutomationProperties.SetName(Root, Tr.Of($"上下文洞察 {_text.Text}", $"Context Insight {_text.Text}"));
        var key = (s.Reading.Parts, Palette.Accessible);
        if (_last == key) return;
        _last = key;
        _parts.Set([.. Cats.All.Where(c => s.Reading.Parts[c] > 0).Select(c => new DonutChart.Slice(Tr.Name(c), s.Reading.Parts[c], Palette.Of(c)))], string.Empty, string.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Root.AttachedToVisualTree -= Attached;
        Root.DetachedFromVisualTree -= Detached;
        Disconnect();
        _details?.Dispose();
        Root.Child = null;
        _release(this);
    }
}
