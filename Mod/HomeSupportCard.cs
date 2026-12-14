using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Everywhere.Views.Pages;
using ShadUI;

namespace Posyra.ContextInsight;

/// <summary>Borrow the native card, including its localized content, menu, commands and dismissal binding.</summary>
internal sealed class HomeSupportCard : IDisposable
{
    private readonly StackPanel _source, _destination, _actions;
    private readonly SmoothBorder _card;
    private readonly int _index;
    private IDisposable? _dock, _align, _spacing;
    private bool _disposed;

    public static HomeSupportCard? Find(HomePage home, StackPanel destination)
    {
        // Only borrow the known host card directly above the standard KPI grid. Other
        // extensions may contribute their own cards or replace the Home layout.
        var top = home.FindControl<UniformGrid>("TopCardsUniformGrid");
        if (top?.Parent is not StackPanel source) return null;
        var index = source.Children.IndexOf(top) - 1;
        if (index < 0 || source.Children[index] is not SmoothBorder { Child: DockPanel panel } card ||
            !card.Classes.Contains("HomeCard") || panel.Children is not
            [StackPanel { Children: [Button { CommandParameter: Uri }, Button { Flyout: MenuFlyout }, Button] } actions, DockPanel]) return null;
        return new(source, destination, card, actions, index);
    }

    private HomeSupportCard(StackPanel source, StackPanel destination, SmoothBorder card, StackPanel actions, int index)
    {
        _source = source;
        _destination = destination;
        _actions = actions;
        _card = card;
        _index = index;
        try
        {
            _source.Children.RemoveAt(_index);
            _destination.Children.Insert(1, _card);
            _card.SizeChanged += Resize;
            Reflow();
        }
        catch { Dispose(); throw; }
    }

    private void Resize(object? sender, SizeChangedEventArgs e) => Reflow();

    private void Reflow()
    {
        if (_card.Bounds.Width is > 0 and < 590)
        {
            _dock ??= _actions.SetValue(DockPanel.DockProperty, Dock.Bottom, BindingPriority.Animation);
            _align ??= _actions.SetValue(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Right, BindingPriority.Animation);
            _spacing ??= _actions.SetValue(Layoutable.MarginProperty, new Avalonia.Thickness(0, 10, 0, 0), BindingPriority.Animation);
        }
        else RestoreLayout();
    }

    private void RestoreLayout()
    {
        _dock?.Dispose(); _dock = null;
        _align?.Dispose(); _align = null;
        _spacing?.Dispose(); _spacing = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _card.SizeChanged -= Resize;
        RestoreLayout();
        if (_card.Parent == _destination) _destination.Children.Remove(_card);
        if (_card.Parent is null) _source.Children.Insert(Math.Min(_index, _source.Children.Count), _card);
    }
}
