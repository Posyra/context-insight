using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using Everywhere.Configuration;
using Everywhere.I18N;

namespace Posyra.ContextInsight.Services;

public enum CurveMetric
{
    [DynamicLocaleKey("耗时")] Duration,
    [DynamicLocaleKey("输出速度")] Throughput,
    [DynamicLocaleKey("缓存命中率")] Cache,
    [DynamicLocaleKey("不显示")] Off
}

public enum DashboardRange
{
    [DynamicLocaleKey("今天")] Today,
    [DynamicLocaleKey("近 7 天")] Week,
    [DynamicLocaleKey("近 30 天")] Month,
    [DynamicLocaleKey("全部")] All
}

/// <summary>The live preferences shared by the host settings page and every surface of the mod.</summary>
[GeneratedSettingsItems(IncludeInheritedMembers = false)]
public sealed partial class InsightSettings : ObservableObject
{
    private const string Entry = "入口与显示";
    private const string Content = "统计内容";
    private const string Defaults = "视图默认值";
    private const string Refresh = "刷新与预警";

    [DynamicLocaleKey("聊天侧栏", "在聊天窗口右侧显示当前会话的上下文洞察。")]
    [SettingsItem(Group = Entry)]
    public bool ShowSidebar { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("侧栏宽度（像素）")]
    [SettingsIntegerItem(Group = Entry, Min = 280, Max = 560)]
    public int SidebarWidth { get; set => SetProperty(ref field, Math.Clamp(value, 280, 560)); } = 360;

    [DynamicLocaleKey("增强上下文圆环", "在输入框旁的圆环与弹层中显示分色构成、最近增量与活动计数。")]
    [SettingsItem(Group = Entry)]
    public bool EnhanceRing { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("回复下方的逐轮统计", "在每轮回复下方显示用量摘要，可展开查看逐步明细。")]
    [SettingsItem(Group = Entry)]
    public bool ShowFooters { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("主窗口洞察页", "在主窗口侧边栏加入跨会话的“上下文洞察”页面。")]
    [SettingsItem(Group = Entry)]
    public bool ShowDashboard { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("过渡动画", "图表生长、页面切换与数字滚动。关闭后所有变化立即完成。")]
    [SettingsItem(Group = Entry)]
    public bool EnableAnimations { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("色觉友好配色", "为九类上下文使用更易区分的配色。")]
    [SettingsItem(Group = Entry)]
    public bool UseAccessiblePalette { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey("缓存统计", "显示缓存命中的词元数及命中率。")]
    [SettingsItem(Group = Content)]
    public bool ShowCache { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("推理用量", "显示模型上报的推理词元。")]
    [SettingsItem(Group = Content)]
    public bool ShowReasoning { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("性能统计", "显示耗时、首字等待与输出速度。")]
    [SettingsItem(Group = Content)]
    public bool ShowPerformance { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("工具统计")]
    [SettingsItem(Group = Content)]
    public bool ShowTools { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("费用估算", "按本地 models.dev 价目估算美元费用，以服务商账单为准。")]
    [SettingsItem(Group = Content)]
    public bool ShowCostEstimates { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("缩写大数值", "使用 12.3k、1.2M 等简写。")]
    [SettingsItem(Group = Content)]
    public bool CompactNumbers { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey("时间线 · 按轮次", "默认按轮次而不是按步骤（模型请求）绘制时间线。")]
    [SettingsItem(Group = Defaults)]
    public bool TimelineByTurn { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey("时间线 · 增量模式", "默认显示每步的有符号变化，而不是累计总量。")]
    [SettingsItem(Group = Defaults)]
    public bool TimelineDelta { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey("时间线 · 右轴曲线")]
    [SettingsItem(Group = Defaults)]
    public CurveMetric TimelineCurveMetric { get; set => SetProperty(ref field, Enum.IsDefined(value) ? value : CurveMetric.Duration); }

    [DynamicLocaleKey("时间线 · 自动总览阈值（步）", "步数超过该值时自动把整段会话压进面板宽度。")]
    [SettingsIntegerItem(Group = Defaults, Min = 20, Max = 2000)]
    public int TimelineOverviewSteps { get; set => SetProperty(ref field, Math.Clamp(value, 20, 2000)); } = 150;

    [DynamicLocaleKey("浏览器 · 与上一轮对比", "差异徽标默认与上一轮（而不是上一步）比较。")]
    [SettingsItem(Group = Defaults)]
    public bool BrowserCompareTurn { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey("工具定义 · 按名称排序", "关闭时按词元大小排序。")]
    [SettingsItem(Group = Defaults)]
    public bool ToolSortByName { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey("洞察页 · 默认时间范围")]
    [SettingsItem(Group = Defaults)]
    public DashboardRange DashboardDefaultRange { get; set => SetProperty(ref field, Enum.IsDefined(value) ? value : DashboardRange.Month); } = DashboardRange.Month;

    [DynamicLocaleKey("刷新间隔（秒）", "读取统计库的间隔。")]
    [SettingsIntegerItem(Group = Refresh, Min = 1, Max = 60)]
    public int RefreshSeconds { get; set => SetProperty(ref field, Math.Clamp(value, 1, 60)); } = 3;

    [DynamicLocaleKey("窗口占用预警阈值（%）", "占用达到此比例时提示。")]
    [SettingsIntegerItem(Group = Refresh, Min = 1, Max = 100)]
    public int WarningPercent { get; set => SetProperty(ref field, Math.Clamp(value, 1, 100)); } = 70;

    /// <summary>Remembered without a settings row: the file list keeps its last sort order.</summary>
    public int FileSort { get; set => SetProperty(ref field, Math.Clamp(value, 0, 3)); }

    [JsonIgnore] public int TimelineCurve => (int)TimelineCurveMetric;
}

/// <summary>Serialization metadata owned by this activation.</summary>
[JsonSerializable(typeof(InsightSettings))]
[JsonSerializable(typeof(CurveMetric))]
[JsonSerializable(typeof(DashboardRange))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
public sealed partial class InsightSettingsJsonSerializerContext : JsonSerializerContext;

[GeneratedSettingsDescriptor(typeof(InsightSettings))]
internal sealed partial class InsightSettingsDescriptors;