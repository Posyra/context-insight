using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

internal sealed partial class DashboardPage
{
    private Border EmptyRange()
    {
        var query = _stats.Query;
        var otherDays = query.Day.HasValue || _stats.Calendar.Values.Any(day => day.Calls > 0);
        var heading = otherDays ? Tr.Of("这段时间没有模型请求", "No requests in this period")
            : Tr.Of("从一轮对话开始", "Start with a conversation");
        var guide = otherDays ? Tr.Of("选择更长的时间范围，查看其他日期的活动。", "Choose a longer period to see activity on other days.")
            : Tr.Of("第一次使用模型后，就能在这里查看用量趋势和请求记录。", "Once a model request is recorded, you’ll see usage trends and requests here.");
        var body = Col(6, Text(heading, 19, K.Ink, FontWeight.SemiBold, wrap: true), Text(guide, 12, K.Muted, wrap: true));
        if (query.Length.HasValue && (otherDays || _stats.Chats.Length > 0))
        {
            var all = Action(Tr.Of("查看全部记录", "View all activity"), "Secondary", TablerIconKind.Calendar).Named("AllActivity");
            all.HorizontalAlignment = HorizontalAlignment.Left;
            all.Click += (_, _) =>
            {
                if (_range.Selected != (int)DashboardRange.All) _range.Select((int)DashboardRange.All);
                else SelectDay(null);
            };
            body.Children.Add(all);
        }
        var intro = Cols("Auto,*", 16, Brand.Mark(54), body);
        var steps = new FlowGrid { MinColumnWidth = 205, MaxColumns = 3, Gap = 12, BalanceRows = true };
        void Tip(TablerIconKind icon, Color color, string title, string description)
        {
            var descriptionText = Text(description, 12, K.Muted, wrap: true);
            steps.Children.Add(Card(Col(7, Header(icon, title, tint: color), descriptionText), 14));
        }
        if (!otherDays)
        {
            if (_settings.EnhanceRing) Tip(TablerIconKind.ChartDonut, Palette.Teal, Tr.Of("查看窗口余量", "Check the window"),
                Tr.Of("点击输入框旁的圆环，查看还有多少空间。", "Select the ring by the composer to check remaining capacity."));
            if (_settings.ShowFooters) Tip(TablerIconKind.ChartBar, Palette.Blue, Tr.Of("追踪每轮变化", "Follow a turn"),
                Tr.Of("展开回复下方的统计，查看这一轮的输入与输出。", "Expand the summary below a reply to see input and output for the turn."));
            if (_settings.ShowSidebar && _settings.ShowBrowser) Tip(TablerIconKind.ListDetails, Palette.Violet, Tr.Of("比较上下文", "Compare prompts"),
                Tr.Of("点击标题栏的彩环头像，在右侧「浏览」页查看增减。", "Select the title bar portrait and open Browse on the right to compare added and removed items."));
        }
        var layout = Col(17, intro, steps.Children.Count > 0 ? steps : null);
        return new Border
        {
            Child = layout, Padding = new Thickness(20), CornerRadius = new CornerRadius(17),
            Background = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
                GradientStops = [new(Palette.Fade(Palette.Teal, 0.10), 0), new(Palette.Fade(Palette.Blue, 0.07), 0.52),
                    new(Palette.Fade(Palette.Violet, 0.09), 1)]
            }
        }.Enter();
    }
}
