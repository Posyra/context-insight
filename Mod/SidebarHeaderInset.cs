using System.Collections.Specialized;
using System.Reactive.Disposables;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Everywhere.Mods.Api;
using Everywhere.Views;

namespace Posyra.ContextInsight;

/// <summary>Keep the compact sidebar's scroll viewport clear of the floating history button.</summary>
internal static class SidebarHeaderInset
{
    public static IDisposable Attach(IChatApi chat, string tabId)
    {
        if (chat.Window.ActiveWindow is not { } window ||
            window.FindControl<Border>("RightSidebarTitleBarBorder") is not { } title ||
            chat.UI.TryGetZoneHost(ChatSlotIds.RightSidebarTabs) is not { Parent: ScrollViewer viewport } strip ||
            viewport.Content != strip) return Disposable.Empty;

        var sidebar = chat.RightSidebar;
        IDisposable? lease = null;
        double applied = 0;
        void Update()
        {
            double required = 0;
            if (sidebar.IsOpened && window.Morphology == ChatWindowMorphology.Compact && title.Bounds.Width > 0 &&
                (sidebar.ActiveTabId == "everywhere.tab.new" || sidebar.Tabs.Any(tab => tab.Id == tabId)) &&
                chat.UI.TryGetSlotControl(ChatSlotIds.BuiltInLeftSidebarToggle) is { IsEffectivelyVisible: true } history &&
                history.TranslatePoint(new Point(history.Bounds.Width, 0), window) is { } end)
            {
                // Use the final drawer geometry, independent of its animated translation and scroll offset.
                var start = window.ClientSize.Width - title.Bounds.Width;
                required = Math.Max(0, Math.Ceiling(end.X - start));
            }

            if (required == applied) return;
            applied = required;
            lease?.Dispose();
            lease = null;
            if (required == 0) return;
            // Other mods can independently protect the same strip. Do not add their temporary
            // insets to ours. Each activation owns one reversible, absolute minimum margin.
            var margin = viewport.GetBaseValue(Control.MarginProperty).GetValueOrDefault();
            if (margin.Left >= required) return;
            lease = viewport.SetValue(Control.MarginProperty,
                new Thickness(required, margin.Top, margin.Right, margin.Bottom), BindingPriority.Animation);
        }

        void OnSize(object? sender, SizeChangedEventArgs args) => Update();
        void OnOpen(object? sender, bool opened) => Update();
        void OnTab(object? sender, string? id) => Update();
        // Background registration and disposal can change the strip without changing the selection.
        void OnTabs(object? sender, NotifyCollectionChangedEventArgs args) => Update();
        void OnMode(object? sender, ChatWindowMorphology mode) => Update();
        window.SizeChanged += OnSize;
        title.SizeChanged += OnSize;
        sidebar.IsOpenedChanged += OnOpen;
        sidebar.ActiveTabChanged += OnTab;
        strip.Children.CollectionChanged += OnTabs;
        chat.Window.MorphologyChanged += OnMode;
        Update();
        return Disposable.Create(() =>
        {
            window.SizeChanged -= OnSize;
            title.SizeChanged -= OnSize;
            sidebar.IsOpenedChanged -= OnOpen;
            sidebar.ActiveTabChanged -= OnTab;
            strip.Children.CollectionChanged -= OnTabs;
            chat.Window.MorphologyChanged -= OnMode;
            lease?.Dispose();
        });
    }
}
