using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

internal sealed partial class DashboardPage
{
    private readonly StackPanel _grouped = Col(15);
    private readonly List<Button> _cards = [];
    private readonly Segmented _groupSelector = new([Tr.Of("平铺", "None"), Tr.Of("活跃日", "Active day"),
        Tr.Of("模型", "Model"), Tr.Of("工作区", "Workspace")], stretch: true);
    private readonly Segmented _layoutSelector = new([Tr.Of("卡片", "Cards"), Tr.Of("紧凑", "Compact")],
        icons: [TablerIconKind.LayoutGrid, TablerIconKind.List], stretch: true);
    private readonly CheckBox _workspaces = new() { Content = Tr.Of("工作区目录", "Folders"), FontSize = 12 };
    private bool PathsVisible => _settings.AllowContentPreview && _settings.ShowWorkspaces;

    private Control LayoutOptions(Button toggle)
    {
        _groupSelector.Named("ChatGrouping");
        _layoutSelector.Named("ChatDensity");
        _workspaces.Named("ShowWorkspaces");
        _groupSelector.Changed += index => _settings.SessionGrouping = (ChatGrouping)index;
        _layoutSelector.Changed += index => _settings.CompactSessionList = index == 1;
        _workspaces.IsCheckedChanged += (_, _) => _settings.ShowWorkspaces = _workspaces.IsChecked == true;
        var group = Col(6, Text(Tr.Of("分组依据", "Group by"), 11, K.Muted), _groupSelector);
        var display = Col(6, Text(Tr.Of("会话显示", "Chat layout"), 11, K.Muted), new AdaptivePair(_layoutSelector, _workspaces, 282, 0.6, 12));
        var panel = Inset(new AdaptivePair(group, display, 610, 0.51, 14), 12);
        panel.IsVisible = false;
        toggle.Click += (_, _) =>
        {
            var open = !panel.IsVisible;
            toggle.Classes.Set("Secondary", open);
            toggle.Classes.Set("Ghost", !open);
            Anim.Reveal(panel, open);
        };
        return panel;
    }

    private static string? PrimaryModel(GlobalChat chat) => chat.Model ?? chat.Models.Order(StringComparer.Ordinal).FirstOrDefault();

    private string GroupKey(GlobalChat chat) => _settings.SessionGrouping switch
    {
        ChatGrouping.ActivityDay => DateOnly.FromDateTime(chat.LastAt > 0 ? new DateTimeOffset(chat.LastAt, TimeSpan.Zero).LocalDateTime : chat.Updated.LocalDateTime)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ChatGrouping.Model => PrimaryModel(chat) ?? Tr.Of("未记录模型", "No model recorded"),
        ChatGrouping.WorkspaceDay => chat.WorkspaceDay is { } day ? $"{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} UTC"
            : Tr.Of("无工作区日期", "No workspace date"),
        _ => string.Empty
    };

    private void RenderCards(GlobalChat[] all, bool initial)
    {
        var compact = _settings.CompactSessionList;
        var grouping = _settings.SessionGrouping;
        _sessions.IsVisible = !compact && grouping == ChatGrouping.None;
        _grouped.IsVisible = !_sessions.IsVisible;
        // Page through one sorted result. A filter or privacy change discards this
        // continuation, but ordinary pagination never detaches existing cards.
        var totals = grouping == ChatGrouping.None ? null : all.GroupBy(GroupKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (Count: g.Count(), Tokens: g.Sum(c => c.Tokens)), StringComparer.OrdinalIgnoreCase);
        var panels = new Dictionary<string, (Panel Rows, Border? Summary)>(StringComparer.OrdinalIgnoreCase);
        Append();

        void Append()
        {
            var stop = Math.Min(_shown, all.Length);
            if (_sessions.IsVisible)
            {
                for (var i = _cards.Count; i < stop; i++) Add(_sessions, all[i]);
            }
            else
            {
                var batch = all.Skip(_cards.Count).Take(stop - _cards.Count);
                foreach (var group in batch.GroupBy(GroupKey, StringComparer.OrdinalIgnoreCase))
                {
                    if (!panels.TryGetValue(group.Key, out var panel))
                    {
                        Panel rows = compact ? Col(6) : new FlowGrid { MinColumnWidth = 302, Gap = 12, MaxColumns = 5 };
                        var summary = totals is null ? null : new Border();
                        if (summary is not null)
                        {
                            var glyph = grouping switch { ChatGrouping.Model => TablerIconKind.Cpu, ChatGrouping.WorkspaceDay => TablerIconKind.Folder, _ => TablerIconKind.Calendar };
                            _grouped.Children.Add(Header(glyph, group.Key, summary, Palette.Indigo).Named("SessionGroup").Tip(group.Key));
                        }
                        _grouped.Children.Add(rows);
                        panels.Add(group.Key, panel = (rows, summary));
                    }
                    foreach (var chat in group) Add(panel.Rows, chat);
                    if (panel.Summary is null || totals is null) continue;
                    var (total, tokens) = totals[group.Key];
                    var shown = panel.Rows.Children.Count;
                    var count = shown < total ? $"{shown}/{total}" : total.ToString("N0");
                    panel.Summary.Child = Row(9, Chip(count, Palette.Indigo), Num(Fmt.Tokens(tokens), 12))
                        .Tip(Tr.Of($"已显示 {shown} / {total} 个会话，本组共 {tokens:N0} 词元。", $"Showing {shown} of {total} chats, {tokens:N0} tokens in this group."));
                }
            }
            _sessionTail.Child = null;
            _sessionTail.IsVisible = stop < all.Length;
            _appendPage = null;
            if (stop >= all.Length) return;
            var more = Action(Tr.Of($"加载更多（剩余 {all.Length - stop} 个会话）", $"Show more ({all.Length - stop} remaining)"), "Secondary",
                TablerIconKind.ChevronDown).Named("MoreChats");
            more.HorizontalAlignment = HorizontalAlignment.Center;
            _sessionTail.Child = more;
            _appendPage = Append;
        }

        void Add(Panel panel, GlobalChat chat)
        {
            var card = SessionCard(chat);
            var index = _cards.Count;
            _cards.Add(card);
            panel.Children.Add(initial && index < 5 ? card.Enter(4 + index) : card);
        }
    }

    private StackPanel CompactChat(GlobalChat chat, Control caption, Control model)
    {
        var stats = new MetricStrip(14);
        stats.Add(Tr.Of("用量", "Tokens"), Fmt.Tokens(chat.Tokens));
        stats.Add(Tr.Of("请求", "Calls"), Fmt.Tokens(chat.Calls));
        if (chat.LastWindow > 0) stats.Add(Tr.Of("窗口", "Window"), Fmt.Tokens(chat.LastWindow));
        if (_settings.ShowCache && chat.Usage.CacheHit is { } ratio) stats.Add(Tr.Of("缓存", "Cache"), Fmt.Percent(ratio));
        if (_settings.ShowCostEstimates && chat.Priced > 0) stats.Add(Tr.Of("费用", "Cost"), Fmt.Usd(chat.Usd), tip: PriceCoverage(chat.Priced, chat.Calls));
        var mix = new StackBar(5) { IsHitTestVisible = false, IsVisible = chat.Tokens > 0 };
        if (mix.IsVisible) mix.Set([.. Shared.TokenSlices(chat.Usage, _settings).Select(slice => new StackBar.Part(slice.Label, slice.Value, slice.Color))]);
        return Col(5, new AdaptivePair(Col(4, caption, model), Col(4, stats, mix), 610, 0.42, 14));
    }
}
