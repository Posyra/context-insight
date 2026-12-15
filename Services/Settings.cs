using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using Everywhere.Configuration;
using Everywhere.I18N;
using LocaleKey = Posyra.ContextInsight.I18N.LocaleKey;

namespace Posyra.ContextInsight.Services;

public enum CurveMetric
{
    [DynamicLocaleKey(LocaleKey.ContextInsight_CurveMetric_Duration)] Duration,
    [DynamicLocaleKey(LocaleKey.ContextInsight_CurveMetric_Throughput)] Throughput,
    [DynamicLocaleKey(LocaleKey.ContextInsight_CurveMetric_Cache)] Cache,
    [DynamicLocaleKey(LocaleKey.ContextInsight_CurveMetric_Off)] Off
}

public enum DashboardRange
{
    [DynamicLocaleKey(LocaleKey.ContextInsight_DashboardRange_Today)] Today,
    [DynamicLocaleKey(LocaleKey.ContextInsight_DashboardRange_Week)] Week,
    [DynamicLocaleKey(LocaleKey.ContextInsight_DashboardRange_Month)] Month,
    [DynamicLocaleKey(LocaleKey.ContextInsight_DashboardRange_All)] All
}

public enum ChatGrouping
{
    [DynamicLocaleKey(LocaleKey.ContextInsight_Grouping_None)] None,
    [DynamicLocaleKey(LocaleKey.ContextInsight_Grouping_Activity)] ActivityDay,
    [DynamicLocaleKey(LocaleKey.ContextInsight_Grouping_Model)] Model,
    [DynamicLocaleKey(LocaleKey.ContextInsight_Grouping_Workspace)] WorkspaceDay
}

public enum BrowserMode
{
    [DynamicLocaleKey(LocaleKey.ContextInsight_Browser_Groups)] Groups,
    [DynamicLocaleKey(LocaleKey.ContextInsight_Browser_Order)] Order,
    [DynamicLocaleKey(LocaleKey.ContextInsight_Browser_Changes)] Changes,
    [DynamicLocaleKey(LocaleKey.ContextInsight_Browser_Size)] Size
}

public enum SidebarTab
{
    [DynamicLocaleKey(LocaleKey.ContextInsight_SidebarTab_Overview)] Overview,
    [DynamicLocaleKey(LocaleKey.ContextInsight_SidebarTab_Timeline)] Timeline,
    [DynamicLocaleKey(LocaleKey.ContextInsight_SidebarTab_Browser)] Browser,
    [DynamicLocaleKey(LocaleKey.ContextInsight_SidebarTab_Activity)] Activity,
    [DynamicLocaleKey(LocaleKey.ContextInsight_SidebarTab_Fleet)] Fleet,
    [DynamicLocaleKey(LocaleKey.ContextInsight_SidebarTab_Diagnostics)] Diagnostics
}

/// <summary>Live preferences shared by every window. Unknown JSON fields survive host settings edits.</summary>
[GeneratedSettingsItems(IncludeInheritedMembers = false)]
public sealed partial class InsightSettings : ObservableObject
{
    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowDashboard, LocaleKey.ContextInsight_ShowDashboard_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowDashboard { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ReplaceHome, LocaleKey.ContextInsight_ReplaceHome_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ReplaceHome { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_DashboardDefaultRange)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public DashboardRange DashboardDefaultRange { get; set => SetProperty(ref field, Enum.IsDefined(value) ? value : DashboardRange.Month); } = DashboardRange.Month;

    [DynamicLocaleKey(LocaleKey.ContextInsight_DashboardRefreshSeconds, LocaleKey.ContextInsight_DashboardRefreshSeconds_Help)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Home, Min = 0, Max = 300)]
    public int DashboardRefreshSeconds { get; set => SetProperty(ref field, Math.Clamp(value, 0, 300)); } = 30;

    [DynamicLocaleKey(LocaleKey.ContextInsight_DashboardPageSize)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Home, Min = 6, Max = 100)]
    public int DashboardPageSize { get; set => SetProperty(ref field, Math.Clamp(value, 6, 100)); } = 24;

    [DynamicLocaleKey(LocaleKey.ContextInsight_IncludeArchived)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool IncludeArchived { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowHomeActions)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowHomeActions { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowDashboardKpis)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowDashboardKpis { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowUsageTrend)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowUsageTrend { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowHeatmap)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowHeatmap { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_HeatmapWeeks)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Home, Min = 4, Max = 52)]
    public int HeatmapWeeks { get; set => SetProperty(ref field, Math.Clamp(value, 4, 52)); } = 18;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowBreakdowns)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowBreakdowns { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowActiveHours)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowActiveHours { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowContextComposition, LocaleKey.ContextInsight_ShowContextComposition_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowContextComposition { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowRankings)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowRankings { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowSkillRanking, LocaleKey.ContextInsight_ActivityRanking_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowSkillRanking { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowProgramRanking, LocaleKey.ContextInsight_ActivityRanking_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowProgramRanking { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_RankingLimit)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Home, Min = 3, Max = 20)]
    public int RankingLimit { get; set => SetProperty(ref field, Math.Clamp(value, 3, 20)); } = 6;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowReliability)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowReliability { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowSessions)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowSessions { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_SessionGrouping, LocaleKey.ContextInsight_SessionGrouping_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public ChatGrouping SessionGrouping { get; set => SetProperty(ref field, Enum.IsDefined(value) ? value : ChatGrouping.None); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_CompactSessionList)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool CompactSessionList { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowWorkspaces, LocaleKey.ContextInsight_ShowWorkspaces_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Home)]
    public bool ShowWorkspaces { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowSidebar)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ShowSidebar { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowInChatlet, LocaleKey.ContextInsight_ShowInChatlet_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ShowInChatlet { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_EnableInsightShortcut)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool EnableInsightShortcut { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_EnableContextCommand, LocaleKey.ContextInsight_EnableContextCommand_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool EnableContextCommand { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_AutoOpenSidebar)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool AutoOpenSidebar { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_LockSidebarWidth, LocaleKey.ContextInsight_LockSidebarWidth_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool LockSidebarWidth { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_SidebarWidth)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Chat, Min = 280, Max = 560)]
    public int SidebarWidth { get; set => SetProperty(ref field, Math.Clamp(value, 280, 560)); } = 360;

    [DynamicLocaleKey(LocaleKey.ContextInsight_DefaultTab)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public SidebarTab DefaultTab { get; set => SetProperty(ref field, Enum.IsDefined(value) ? value : SidebarTab.Overview); } = SidebarTab.Overview;

    [DynamicLocaleKey(LocaleKey.ContextInsight_EnhanceRing)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool EnhanceRing { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowRingPercent, LocaleKey.ContextInsight_ShowRingPercent_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ShowRingPercent { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowRingTrend)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ShowRingTrend { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowRingActivity)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ShowRingActivity { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowFooters)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ShowFooters { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ExpandFooters)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ExpandFooters { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowFooterChart)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Chat)]
    public bool ShowFooterChart { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_RecentSteps)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Chat, Min = 3, Max = 80)]
    public int RecentSteps { get; set => SetProperty(ref field, Math.Clamp(value, 3, 80)); } = 20;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowHints)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowHints { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowSessionMetrics)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowSessionMetrics { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowTokenStats)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowTokenStats { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowRecent)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowRecent { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowTimeline)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowTimeline { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowBrowser)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowBrowser { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowActivity)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowActivity { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowFleet)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowFleet { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowDiagnostics)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowDiagnostics { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowRequestList)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowRequestList { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowCompactAction)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowCompactAction { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowPolicyEditor)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Drawer)]
    public bool ShowPolicyEditor { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_UseHistoryMeasurement, LocaleKey.ContextInsight_UseHistoryMeasurement_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool UseHistoryMeasurement { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_CalibrateToolUsage, LocaleKey.ContextInsight_CalibrateToolUsage_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool CalibrateToolUsage { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_EstimateImages, LocaleKey.ContextInsight_EstimateImages_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool EstimateImages { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowCache)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool ShowCache { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowReasoning)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool ShowReasoning { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowPerformance)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool ShowPerformance { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowTools)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool ShowTools { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_CompactNumbers)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool CompactNumbers { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_EnableAnimations)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool EnableAnimations { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowCostEstimates, LocaleKey.ContextInsight_ShowCostEstimates_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool ShowCostEstimates { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_UseAccessiblePalette)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Metrics)]
    public bool UseAccessiblePalette { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_TimelineByTurn)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Views)]
    public bool TimelineByTurn { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_TimelineDelta)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Views)]
    public bool TimelineDelta { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_TimelineCurveMetric)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Views)]
    public CurveMetric TimelineCurveMetric { get; set => SetProperty(ref field, Enum.IsDefined(value) ? value : CurveMetric.Duration); } = CurveMetric.Duration;

    [DynamicLocaleKey(LocaleKey.ContextInsight_TimelineOverviewSteps)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Views, Min = 20, Max = 2000)]
    public int TimelineOverviewSteps { get; set => SetProperty(ref field, Math.Clamp(value, 20, 2000)); } = 150;

    [DynamicLocaleKey(LocaleKey.ContextInsight_DefaultBrowserMode)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Views)]
    public BrowserMode DefaultBrowserMode { get; set => SetProperty(ref field, Enum.IsDefined(value) ? value : BrowserMode.Groups); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_BrowserCompareTurn)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Views)]
    public bool BrowserCompareTurn { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_ToolSortByName)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Views)]
    public bool ToolSortByName { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_ShowEmptyCategories)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Views)]
    public bool ShowEmptyCategories { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_BrowserPreviewChars)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Views, Min = 500, Max = 30000)]
    public int BrowserPreviewChars { get; set => SetProperty(ref field, Math.Clamp(value, 500, 30000)); } = 6000;

    [DynamicLocaleKey(LocaleKey.ContextInsight_RefreshSeconds)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Privacy, Min = 1, Max = 60)]
    public int RefreshSeconds { get; set => SetProperty(ref field, Math.Clamp(value, 1, 60)); } = 3;

    [DynamicLocaleKey(LocaleKey.ContextInsight_WarningPercent)]
    [SettingsIntegerItem(Group = LocaleKey.ContextInsight_Group_Privacy, Min = 1, Max = 100)]
    public int WarningPercent { get; set => SetProperty(ref field, Math.Clamp(value, 1, 100)); } = 70;

    [DynamicLocaleKey(LocaleKey.ContextInsight_AllowReportExport, LocaleKey.ContextInsight_AllowReportExport_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Privacy)]
    public bool AllowReportExport { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_IncludeReportLabels, LocaleKey.ContextInsight_IncludeReportLabels_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Privacy)]
    public bool IncludeReportLabels { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_AllowAssistantFileNames, LocaleKey.ContextInsight_AllowAssistantFileNames_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Privacy)]
    public bool AllowAssistantFileNames { get; set => SetProperty(ref field, value); }

    [DynamicLocaleKey(LocaleKey.ContextInsight_AllowContentPreview, LocaleKey.ContextInsight_AllowContentPreview_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Privacy)]
    public bool AllowContentPreview { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_SavePrefixCounts, LocaleKey.ContextInsight_SavePrefixCounts_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Privacy)]
    public bool SavePrefixCounts { get; set => SetProperty(ref field, value); } = true;

    [DynamicLocaleKey(LocaleKey.ContextInsight_EnableAssistantTool, LocaleKey.ContextInsight_EnableAssistantTool_Help)]
    [SettingsItem(Group = LocaleKey.ContextInsight_Group_Privacy)]
    public bool EnableAssistantTool { get; set => SetProperty(ref field, value); } = true;

    [SettingsItemIgnore]
    public int FileSort { get; set => SetProperty(ref field, Math.Clamp(value, 0, 3)); }

    internal bool IsTabVisible(int index) => index switch
    {
        0 => true, 1 => ShowTimeline, 2 => ShowBrowser, 3 => ShowActivity, 4 => ShowFleet, 5 => ShowDiagnostics, _ => false
    };
}

[JsonSerializable(typeof(InsightSettings))]
[JsonSerializable(typeof(CurveMetric))]
[JsonSerializable(typeof(DashboardRange))]
[JsonSerializable(typeof(SidebarTab))]
[JsonSerializable(typeof(BrowserMode))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
public sealed partial class InsightSettingsJsonSerializerContext : JsonSerializerContext;

[GeneratedSettingsDescriptor(typeof(InsightSettings))]
internal sealed partial class InsightSettingsDescriptors;
