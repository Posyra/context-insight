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
        if (_sessions.IsVisible)
        {
            foreach (var chat in all.Take(_shown)) Add(_sessions, chat);
            return;
        }
        // Page before grouping so switching modes preserves the globally sorted set of chats.
        var totals = grouping == ChatGrouping.None ? null : all.GroupBy(GroupKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (Count: g.Count(), Tokens: g.Sum(c => c.Tokens)), StringComparer.OrdinalIgnoreCase);
        foreach (var group in all.Take(_shown).GroupBy(GroupKey, StringComparer.OrdinalIgnoreCase))
        {
            if (totals is not null)
            {
                var (total, tokens) = totals[group.Key];
                var count = group.Count() < total ? $"{group.Count()}/{total}" : total.ToString("N0");
                var stats = Row(9, Chip(count, Palette.Indigo), Num(Fmt.Tokens(tokens), 12))
                    .Tip(Tr.Of($"已显示 {group.Count()} / {total} 个会话，本组共 {tokens:N0} 词元。", $"Showing {group.Count()} of {total} chats, {tokens:N0} tokens in this group."));
                var glyph = grouping switch { ChatGrouping.Model => TablerIconKind.Cpu, ChatGrouping.WorkspaceDay => TablerIconKind.Folder, _ => TablerIconKind.Calendar };
                _grouped.Children.Add(Header(glyph, group.Key, stats, Palette.Indigo).Named("SessionGroup").Tip(group.Key));
            }
            Panel rows = compact ? Col(6) : new FlowGrid { MinColumnWidth = 302, Gap = 12, MaxColumns = 5 };
            foreach (var chat in group) Add(rows, chat);
            _grouped.Children.Add(rows);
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
