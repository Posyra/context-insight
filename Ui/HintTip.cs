// Adapted for Context Insight from Posyra/chatlet under Apache-2.0.
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Posyra.ContextInsight.Ui;

/// <summary>
/// Avalonia's application-wide tooltip service remembers the last candidate until the next
/// pointer move, even after a click dismisses the window. Keep native ToolTip rendering and
/// timing, but own the hover lifetime locally so it cannot pin a collectible mod assembly.
/// </summary>
internal sealed class HintTip
{
    private static readonly ConditionalWeakTable<Control, HintTip> Instances = new();
    private static long? _lastDismissed;
    private readonly Control _owner;
    private IDisposable? _wait;

    public static void Set(Control owner, string? text)
    {
        var tip = Instances.GetValue(owner, static control => new HintTip(control));
        if (string.IsNullOrEmpty(text)) tip.Stop();
        if (!Equals(ToolTip.GetTip(owner), text)) ToolTip.SetTip(owner, text);
    }

    // A host control may retain its previous pointer target until another mouse move.
    // Detach all collectible delegates and the weak-table entry even in that case.
    public static void Release(Control owner)
    {
        if (!Instances.TryGetValue(owner, out var tip)) return;
        Instances.Remove(owner);
        tip.Stop();
        owner.PointerEntered -= tip.Enter;
        owner.PointerExited -= tip.Left;
        owner.RemoveHandler(InputElement.PointerPressedEvent, tip.Pressed);
        owner.RemoveHandler(InputElement.KeyDownEvent, tip.KeyDown);
        owner.DetachedFromVisualTree -= tip.Detached;
        owner.PropertyChanged -= tip.Changed;
        ToolTip.SetTip(owner, null);
    }

    private HintTip(Control owner)
    {
        _owner = owner;
        ToolTip.SetServiceEnabled(owner, false);
        owner.PointerEntered += Enter;
        owner.PointerExited += Left;
        owner.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        owner.AddHandler(InputElement.KeyDownEvent, KeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        owner.DetachedFromVisualTree += Detached;
        owner.PropertyChanged += Changed;
    }

    private void Left(object? sender, PointerEventArgs args) => Stop();
    private void Pressed(object? sender, PointerPressedEventArgs args) => Stop();
    private void KeyDown(object? sender, KeyEventArgs args) => Stop();
    private void Detached(object? sender, VisualTreeAttachmentEventArgs args) => Stop();

    private void Changed(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == Control.IsVisibleProperty && !_owner.IsVisible ||
            change.Property == InputElement.IsHitTestVisibleProperty && !_owner.IsHitTestVisible ||
            change.Property == InputElement.IsEffectivelyEnabledProperty && !_owner.IsEffectivelyEnabled && !ToolTip.GetShowOnDisabled(_owner))
            Stop();
    }

    private void Enter(object? sender, PointerEventArgs e)
    {
        Stop();
        // ShadWindow owns the animated tooltip for its whole visual tree. Keep our
        // local delay only in plain windows, so a single hover never opens two tips.
        if (TopLevel.GetTopLevel(_owner) is ShadUI.ShadWindow window && !ToolTip.GetServiceEnabled(window)) return;
        if (e.Pointer.Type == PointerType.Touch || e.GetCurrentPoint(_owner).Properties.IsLeftButtonPressed) return;
        var between = ToolTip.GetBetweenShowDelay(_owner);
        var delay = _lastDismissed is { } last && Environment.TickCount64 - last <= between ? 1 : ToolTip.GetShowDelay(_owner);
        _wait = DispatcherTimer.RunOnce(() =>
        {
            _wait = null;
            if (_owner.IsPointerOver && _owner.IsHitTestVisible && _owner.IsEffectivelyVisible && _owner.IsAttachedToVisualTree() &&
                (_owner.IsEffectivelyEnabled || ToolTip.GetShowOnDisabled(_owner)) && ToolTip.GetTip(_owner) is not null)
                ToolTip.SetIsOpen(_owner, true);
        }, TimeSpan.FromMilliseconds(Math.Max(1, delay)));
    }

    private void Stop()
    {
        _wait?.Dispose();
        _wait = null;
        if (!ToolTip.GetIsOpen(_owner)) return;
        ToolTip.SetIsOpen(_owner, false);
        _lastDismissed = Environment.TickCount64;
    }
}
