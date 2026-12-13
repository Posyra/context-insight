using Avalonia.Controls;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Ui;

/// <summary>Only materialize one page of activity. Keep the same controls when navigating by keyboard.</summary>
internal static class PagedRows
{
    internal const int DefaultSize = 20;

    public static Control Create(int count, Func<int, Control> row, string? empty = null, int pageSize = DefaultSize, string scope = "Activity")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        if (count == 0) return Text(empty ?? Tr.Of("没有匹配的记录。", "No matching records."), 11.5, K.Muted).Margin(6, 8);
        var list = Col(1).Named(scope + "Rows");
        var pages = 1 + (count - 1) / pageSize;
        var page = 0;
        if (pages == 1)
        {
            for (var i = 0; i < count; i++) list.Children.Add(row(i));
            return list;
        }

        var first = IconButton(TablerIconKind.ChevronsLeft, Tr.Of("第一页", "First page"), 14).Named(scope + "RowsFirst");
        var previous = IconButton(TablerIconKind.ChevronLeft, Tr.Of("上一页", "Previous page"), 14).Named(scope + "RowsBack");
        var next = IconButton(TablerIconKind.ChevronRight, Tr.Of("下一页", "Next page"), 14).Named(scope + "RowsNext");
        var last = IconButton(TablerIconKind.ChevronsRight, Tr.Of("最后一页", "Last page"), 14).Named(scope + "RowsLast");
        var label = Text(null, 11.5, K.Muted, FontWeight.Medium).Named(scope + "RowsPosition");
        label.TextAlignment = TextAlignment.Center;
        var pager = Cols("Auto,Auto,*,Auto,Auto", 2, first, previous, label, next, last);
        var back = Action(Tr.Of("上一页", "Previous"), "Ghost", TablerIconKind.ChevronLeft);
        var forward = Action(Tr.Of("下一页", "Next"), "Ghost", TablerIconKind.ChevronRight);
        var bottom = Cols("*,*", 4, back, forward);
        first.Click += (_, _) => Go(0);
        previous.Click += (_, _) => Go(page - 1);
        next.Click += (_, _) => Go(page + 1);
        last.Click += (_, _) => Go(pages - 1);
        back.Click += (_, _) => Go(page - 1, true);
        forward.Click += (_, _) => Go(page + 1, true);
        Go(0);
        return Col(5, pager, list, bottom);

        void Go(int target, bool returnToTop = false)
        {
            if (target < 0 || target >= pages) return;
            page = target;
            var start = page * pageSize;
            var end = start + Math.Min(count - start, pageSize);
            list.Children.Clear();
            for (var i = start; i < end; i++) list.Children.Add(row(i));
            label.Text = $"{page + 1:N0} / {pages:N0}";
            label.Tip(Tr.Of($"第 {start + 1:N0}–{end:N0} 条，共 {count:N0} 条", $"Rows {start + 1:N0}–{end:N0} of {count:N0}"));
            first.IsEnabled = previous.IsEnabled = back.IsEnabled = page > 0;
            last.IsEnabled = next.IsEnabled = forward.IsEnabled = page < pages - 1;
            bottom.IsVisible = end - start > 6;
            if (!returnToTop) return;
            (next.IsEnabled ? next : previous).Focus();
            pager.BringIntoView();
        }
    }
}
