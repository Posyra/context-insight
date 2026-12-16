using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Styling;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Posyra.ContextInsight.Ui.Charts;
using Microsoft.Extensions.Logging;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

internal sealed partial class DashboardPage
{
    private readonly StackPanel _sessionSection = Col(12);
    private readonly TextBlock _sessionCount = Text(null, 12, K.Muted);
    private readonly TextBox _search = new()
    {
        PlaceholderText = Tr.Of("搜索标题、模型或工具", "Search chats, models or tools"),
        FontSize = 12.5, Padding = new Thickness(11, 5), MinHeight = 32, MinWidth = 0
    };
    private readonly CheckBox _archived = new() { Content = Tr.Of("含归档", "Archived"), FontSize = 12 };
    private readonly CheckBox _pinned = new() { Content = Tr.Of("已置顶", "Pinned"), FontSize = 12 };
    private readonly CheckBox _failed = new() { Content = Tr.Of("有失败", "Failures"), FontSize = 12 };
    private readonly Border _filterLabel = new() { IsVisible = false }, _sortSlot = new();
    private readonly FlowGrid _sessions = new() { MinColumnWidth = 302, Gap = 12, MaxColumns = 5 };
    private readonly Border _sessionTail = new();
    private BucketFilter? _filter;
    private bool? _sortAllowsCost, _archivedDefault;
    private bool _previewAllowed;
    private int _shown, _pageSize, _sortIndex;
    private Action? _appendPage;

    private Control SessionSection()
    {
        _sessionSection.Named("Sessions");
        _sessionSection.AddHandler(Button.ClickEvent, OpenSession);
        _sessionSection.Margin = new Thickness(0, 6, 0, 0);
        _search.Named("Search");
        _search.TextChanged += (_, _) => Refine();
        _archived.Named("Archived");
        _pinned.Named("Pinned");
        _failed.Named("Failures");
        _archived.IsCheckedChanged += (_, _) => Refine();
        _pinned.IsCheckedChanged += (_, _) => Refine();
        _failed.IsCheckedChanged += (_, _) => Refine();
        var flags = Wrap(13, _archived, _pinned, _failed);
        var title = Row(9, Text(Tr.Of("会话", "Chats"), 18, K.Ink, FontWeight.SemiBold), _sessionCount);
        var layout = IconButton(TablerIconKind.LayoutGrid, Tr.Of("会话布局与分组", "Chat layout and grouping"), 16).Named("ChatLayout");
        var primary = new AdaptivePair(title, Cols("*,Auto", 6, _search, layout), 400, 0.32, 8);
        var secondary = new AdaptivePair(flags, _sortSlot, 478, 0.49, 8);
        _sessionSection.Children.AddRange([new AdaptivePair(primary, secondary, 920, 0.42), LayoutOptions(layout), _filterLabel,
            _sessions.Named("SessionGrid"), _grouped.Named("GroupedSessions"), _sessionTail]);
        return _sessionSection;
    }

    private void UpdateSessionOptions()
    {
        if (_previewAllowed && !_settings.AllowContentPreview) _search.Text = null;
        _previewAllowed = _settings.AllowContentPreview;
        _search.PlaceholderText = PathsVisible ? Tr.Of("搜索标题、模型、工具或工作区", "Search chats, models, tools or folders")
            : _previewAllowed ? Tr.Of("搜索标题、模型或工具", "Search chats, models or tools")
            : _settings.ShowTools ? Tr.Of("搜索模型或工具", "Search models or tools") : Tr.Of("搜索模型", "Search models");
        _groupSelector.Select((int)_settings.SessionGrouping, false);
        _layoutSelector.Select(_settings.CompactSessionList ? 1 : 0, false);
        _workspaces.IsVisible = _settings.AllowContentPreview;
        _workspaces.IsChecked = _settings.ShowWorkspaces;
        if (_pageSize != _settings.DashboardPageSize) _shown = _pageSize = _settings.DashboardPageSize;
        if (_archivedDefault != _settings.IncludeArchived)
        {
            _archivedDefault = _settings.IncludeArchived;
            _archived.IsChecked = _settings.IncludeArchived;
        }
        if (_sortAllowsCost == _settings.ShowCostEstimates) return;
        _sortAllowsCost = _settings.ShowCostEstimates;
        var choices = new List<string> { Tr.Of("最近", "Recent"), Tr.Of("用量", "Tokens"), Tr.Of("窗口", "Window") };
        if (_settings.ShowCostEstimates) choices.Add(Tr.Of("费用", "Cost"));
        if (_sortIndex >= choices.Count) _sortIndex = 0;
        var sort = new Segmented(choices, _sortIndex, stretch: true, fontSize: 11.5).Named("ChatSort");
        sort.Changed += i => { _sortIndex = i; Refine(); };
        _sortSlot.Child = sort;
    }

    private void Refine()
    {
        _shown = _pageSize;
        if (_hasResult && !_isDisposed && _settings.ShowSessions) RenderSessions(false);
    }

    private void ResetFilter()
    {
        _shown = _pageSize;
        _filter = null;
        _filterLabel.IsVisible = false;
        _filterLabel.Child = null;
    }

    private void FilterBy(BucketFilter filter)
    {
        _filter = filter;
        var clear = IconButton(TablerIconKind.X, Tr.Of("清除筛选", "Clear filter"), 14).Named("ClearFilter");
        clear.Click += (_, _) => { ResetFilter(); Refine(); };
        _filterLabel.Child = Cols("Auto,*,Auto", 7, Kit.Icon(TablerIconKind.Search, 15, K.Accent),
            Text(Tr.Of($"与「{filter.Label}」相关的会话", $"Chats matching {filter.Label}"), 12, K.Ink, FontWeight.Medium).Describe(filter.Label), clear);
        _filterLabel.IsVisible = true;
        Refine();
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isAttached || _isDisposed || !_sessionSection.IsVisible) return;
            if (_sessionSection.TranslatePoint(default, _body) is { } at)
                _scroll.Offset = new Vector(0, Math.Max(0, at.Y + _body.Margin.Top - 12));
        }, DispatcherPriority.Loaded);
    }

    private void RenderSessions(bool initial)
    {
        IEnumerable<GlobalChat> chats = _stats.Chats;
        if (_archived.IsChecked != true) chats = chats.Where(c => !c.Archived);
        if (_pinned.IsChecked == true) chats = chats.Where(c => c.Pinned);
        if (_failed.IsChecked == true) chats = chats.Where(c => c.Failures > 0);
        if (_filter is { } rule)
            chats = chats.Where(c => rule.Group switch
            {
                Group.Model => c.Models.Contains(rule.Key), Group.Purpose => c.Purposes.Contains(rule.Key),
                Group.Hour => int.TryParse(rule.Key, out var hour) && c.ActiveHours.Contains(hour),
                Group.Category => Enum.TryParse<Cat>(rule.Key, out var cat) && c.Attributed[cat] > 0,
                Group.Skill => _activityScope.Skills && c.Skills.Contains(rule.Key),
                Group.Program => _activityScope.Programs && c.Programs.Contains(rule.Key), _ => c.ToolNames.Contains(rule.Key)
            });
        if (_search.Text?.Trim() is { Length: > 0 } q)
        {
            bool Matches(string text) => text.Contains(q, StringComparison.OrdinalIgnoreCase);
            var folder = q.Replace('\\', '/');
            chats = chats.Where(c => _settings.AllowContentPreview && Matches(c.Title) || c.Models.Any(Matches) || _settings.ShowTools && c.ToolNames.Any(Matches) ||
                _activityScope.Skills && c.Skills.Any(Matches) || _activityScope.Programs && c.Programs.Any(Matches) ||
                PathsVisible && c.Workspace?.Contains(folder, StringComparison.OrdinalIgnoreCase) == true);
        }
        chats = _sortIndex switch
        {
            1 => chats.OrderByDescending(c => c.Tokens), 2 => chats.OrderByDescending(c => c.LastWindow),
            3 => chats.OrderByDescending(c => c.Priced > 0).ThenByDescending(c => c.Usd), _ => chats
        };
        var all = chats.ToArray();
        _sessionCount.Text = $"{all.Length} / {_stats.Chats.Length}";
        _sessionCount.Describe(Tr.Of("符合条件的会话 / 此时段内仍保留的会话", "Matching chats / retained chats active in the period"));
        ClearCards();
        if (all.Length == 0)
        {
            _sessionTail.Child = Empty(TablerIconKind.MessageCircle, Tr.Of("未找到会话", "No matching chats"),
                Tr.Of("更换日期范围、清除筛选或勾选含归档。", "Change the date range, clear filters or include archived chats."));
            _sessionTail.IsVisible = true;
            return;
        }
        RenderCards(all, initial);
    }

    // These tiles already paint their own background. Applying a full action-button
    // theme to every tile also starts transitions each time a row crosses the cursor.
    // Keep native Button input/automation, one stable presenter and an outline only.
    private static readonly ControlTheme CardTheme = new(typeof(Button));
    private static readonly FuncControlTemplate<Button> CardTemplate = new((owner, _) =>
    {
        var body = new ContentPresenter
        {
            [!ContentPresenter.ContentProperty] = owner[!ContentControl.ContentProperty],
            Padding = owner.Padding, BorderThickness = owner.BorderThickness, CornerRadius = owner.CornerRadius,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center
        }.Bind(ContentPresenter.BackgroundProperty, K.Card).Bind(ContentPresenter.BorderBrushProperty, K.Line60);
        var hover = new Border
        {
            IsHitTestVisible = false, CornerRadius = owner.CornerRadius, BorderThickness = new Thickness(1),
            [!IsVisibleProperty] = owner[!IsPointerOverProperty]
        }.Bind(Border.BorderBrushProperty, K.Accent50);
        return new Panel { Children = { body, hover } };
    });

    private Button SessionCard(GlobalChat chat)
    {
        var label = _settings.AllowContentPreview ? chat.Title : Tr.Of($"会话 {chat.Id.ToString("N")[..6]}", $"Chat {chat.Id.ToString("N")[..6]}");
        var title = Text(label, 14, K.Ink, FontWeight.SemiBold);
        var when = chat.LastAt > 0 ? Fmt.Ago(new DateTimeOffset(chat.LastAt, TimeSpan.Zero)) : Fmt.None;
        var model = PrimaryModel(chat);
        var metadata = Wrap(4, chat.Pinned ? Chip(Tr.Of("置顶", "Pinned"), Palette.Amber) : null,
            chat.Archived ? Chip(Tr.Of("归档", "Archived"), Palette.Slate) : null,
            chat.SubagentCalls > 0 ? Chip(Tr.Of("子代理", "Agents"), Palette.Indigo) : null,
            chat.Failures > 0 ? Chip($"{chat.Failures}", Palette.Red, TablerIconKind.AlertTriangle) : null);
        var models = model is null ? Text(Fmt.None, 11.5, K.Muted) : Text(model + (chat.Models.Count > 1 ? $"  +{chat.Models.Count - 1}" : string.Empty), 11.5, K.Muted);
        models.FontFamily = MonoFont;
        if (chat.Models.Count > 1) AutomationProperties.SetHelpText(models, string.Join(", ", chat.Models.Order(StringComparer.Ordinal)));
        var caption = Cols("*,Auto", 8, title, Text(when, 11, K.Muted));
        var details = Cols("*,Auto", 6, models, metadata);
        var compact = _settings.CompactSessionList;
        StackPanel body;
        var summary = $"{models.Text} · {Fmt.Tokens(chat.Tokens)}";
        if (compact) body = CompactChat(chat, caption, details);
        else
        {
            var ring = new DonutChart(72) { AnimateOnAttach = false, Thickness = 0.15, VerticalAlignment = VerticalAlignment.Center };
            ring.Set(Shared.TokenSlices(chat.Usage, _settings), Fmt.Tokens(chat.Tokens, true), Tr.Of("总用量", "tokens"));
            var items = new List<SessionFacts.Fact>(4)
            {
                new(Tr.Of("最近窗口", "Last window"), Fmt.Tokens(chat.LastWindow > 0 ? chat.LastWindow : null),
                    Tr.Of("此时段内最后一次成功的对话请求，上报的输入加输出。", "Reported input plus output of the last successful chat request in this period.")),
                new(Tr.Of("轮次 / 请求", "Turns / calls"), $"{Fmt.Tokens(chat.Turns)} / {Fmt.Tokens(chat.Calls)}")
            };
            if (_settings.ShowCache) items.Add(new(Tr.Of("缓存命中", "Cache hit"), Fmt.Percent(chat.Usage.CacheHit), Shared.CacheCoverage(chat.Usage)));
            if (_settings.ShowCostEstimates) items.Add(new(Tr.Of("预估费用", "Est. cost"), Fmt.Usd(chat.Priced > 0 ? chat.Usd : null), PriceCoverage(chat.Priced, chat.Calls)));
            var facts = new SessionFacts([.. items]);
            summary += $" · {facts.Summary}";
            body = Col(8, caption, details, Cols("Auto,*", 14, ring, facts));
        }
        if (PathsVisible && chat.Workspace is { } path)
        {
            var directory = Text(path, 11, K.Muted).Named("Workspace");
            directory.FontFamily = MonoFont;
            directory.TextTrimming = TextTrimming.PathSegmentEllipsis;
            body.Children.Add(Cols("Auto,*", 5, Kit.Icon(TablerIconKind.Folder, 13), directory));
        }
        var note = Text(null, 11.5, K.Muted, wrap: true);
        note.IsVisible = false;
        body.Children.Add(note);
        // There is a single action per card. Let the button own every pointer hit,
        // including the ring and metric rows, without opening overlapping native popups.
        body.IsHitTestVisible = false;
        var card = new Button
        {
            Template = CardTemplate, Theme = CardTheme, Content = body, Padding = compact ? new Thickness(13, 9) : new Thickness(15), CornerRadius = new CornerRadius(14),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand)
        };
        card.FocusAdorner = new FuncTemplate<Control>(() => new Border
        {
            IsHitTestVisible = false, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.5)
        }.Bind(Border.BorderBrushProperty, K.Accent));
        card.Named($"Chat.{chat.Id:N}");
        AutomationProperties.SetName(card, Tr.Of($"打开会话 {label}", $"Open chat {label}"));
        AutomationProperties.SetHelpText(card, summary);
        card.Tag = (chat.Id, note);
        return card;
    }

    private async void OpenSession(object? sender, RoutedEventArgs args)
    {
        if (_isDisposed) return;
        if (args.Source is Button next && next == _sessionTail.Child && _appendPage is { } append)
        {
            args.Handled = true;
            var focus = next.IsKeyboardFocusWithin;
            var first = _cards.Count;
            _shown += _pageSize;
            append();
            if (focus && _cards.Count > first) _cards[first].Focus(NavigationMethod.Tab);
            return;
        }
        if (args.Source is not Button { IsEnabled: true, Tag: ValueTuple<Guid, TextBlock> selection } card) return;
        args.Handled = true;
        var (id, note) = selection;
        card.IsEnabled = false;
        note.Text = Tr.Of("正在打开会话…", "Opening chat…");
        note.IsVisible = true;
        try
        {
            note.Text = await _navigator.OpenAsync(id) switch
            {
                ChatOpenResult.Missing => Tr.Of("本机已没有这条会话，仅保留用量统计。", "Only usage records remain on this device."),
                ChatOpenResult.Failed => Tr.Of("加载会话失败，请重试。", "Could not load this chat. Try again."),
                _ => null
            };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _logger?.LogWarning("Chat navigation failed ({ErrorType}).", error.GetType().Name);
            note.Text = Tr.Of("无法打开会话，请刷新后重试。", "Could not open the chat. Refresh and try again.");
        }
        finally { card.IsEnabled = true; note.IsVisible = !string.IsNullOrEmpty(note.Text); }
    }

    private void ClearCards()
    {
        // Avalonia can keep the last pointer target alive after the window
        // closes. Leave it only framework objects, without our chart, callbacks or parent panel.
        foreach (var card in _cards)
        {
            if (card.Content is StackPanel body) body.Children.Clear();
            card.Content = null;
            card.Tag = null;
            card.FocusAdorner = null;
            card.ClearValue(Button.TemplateProperty);
            card.ClearValue(ThemeProperty);
        }
        _appendPage = null;
        _sessionTail.Child = null;
        _sessionTail.IsVisible = false;
        _cards.Clear();
        _sessions.Children.Clear();
        _grouped.Children.Clear();
    }
}
