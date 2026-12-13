using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Ui;

/// <summary>Keep layout cost bounded even when an expanded tool result contains megabytes.</summary>
internal static class TextPages
{
    internal static string Slice(string text, int page, int length)
    {
        var start = Boundary((long)page * length);
        var end = Boundary(((long)page + 1) * length);
        return text[start..end];

        int Boundary(long index)
        {
            if (index <= 0) return 0;
            if (index >= text.Length) return text.Length;
            var n = (int)index;
            if (char.IsLowSurrogate(text[n]) && char.IsHighSurrogate(text[n - 1]) || text[n] == '\n' && text[n - 1] == '\r') n--;
            return n;
        }
    }

    public static Control Preview(string text, int length, Func<bool> enabled)
    {
        var page = 0;
        var count = (text.Length - 1) / length + 1;
        var viewer = new SelectableTextBlock
        {
            Text = Slice(text, 0, length), FontSize = 11, FontFamily = MonoFont, TextWrapping = TextWrapping.Wrap
        }.Bind(TextBlock.ForegroundProperty, K.Ink);
        var copy = IconButton(TablerIconKind.Copy, Tr.Of("复制全文", "Copy all"), 13);
        var size = Text(Tr.Of($"{text.Length:N0} 字符", $"{text.Length:N0} chars"), 10.5, K.Muted);
        copy.Click += async (_, _) =>
        {
            if (!enabled() || TopLevel.GetTopLevel(copy)?.Clipboard is not { } clipboard) return;
            try { await clipboard.SetTextAsync(text); size.Text = Tr.Of("已复制全文", "Copied full text"); }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException or IOException)
            { size.Text = Tr.Of("无法复制，请手动选择", "Copy unavailable. Select text instead."); }
        };
        var scroller = new ScrollViewer
        {
            Content = viewer, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var box = Col(4, Cols("*,Auto", 6, size, copy), scroller);
        if (count <= 1) return Inset(box, 8, 8);
        var prev = IconButton(TablerIconKind.ChevronLeft, Tr.Of("上一页", "Previous page")).Named("PreviewBack");
        var next = IconButton(TablerIconKind.ChevronRight, Tr.Of("下一页", "Next page")).Named("PreviewNext");
        var position = Text($"1 / {count:N0}", 11, K.Muted);
        position.TextAlignment = TextAlignment.Center;
        prev.IsEnabled = false;
        prev.Click += (_, _) => Go(page - 1);
        next.Click += (_, _) => Go(page + 1);
        box.Children.Add(Cols("Auto,*,Auto", 5, prev, position, next));
        return Inset(box, 8, 8);

        void Go(int target)
        {
            if (target < 0 || target >= count || !enabled()) return;
            page = target;
            prev.IsEnabled = page > 0;
            next.IsEnabled = page + 1 < count;
            position.Text = $"{page + 1:N0} / {count:N0}";
            viewer.Text = Slice(text, page, length);
            scroller.Offset = default;
        }
    }
}
