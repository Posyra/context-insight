using System.Collections.Immutable;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;
using static Posyra.ContextInsight.Ui.Kit;

namespace Posyra.ContextInsight.Views;

/// <summary>One chat's skill reads and MCP calls. Only expanded groups materialize occurrence rows.</summary>
internal sealed class ReferenceSection(SessionEngine engine)
{
    private readonly HashSet<(bool Skill, string Source)> _expanded = [];
    private ImmutableArray<StepInfo> _steps = [];
    private ActivityReferences _last = ActivityReferences.Empty;
    private (bool Preview, bool Tools, bool Locate, int Unloaded) _options;
    private Control? _view;

    public Control Render(SessionAnalysis analysis)
    {
        var settings = engine.Settings;
        var options = (settings.AllowContentPreview, settings.ShowTools, engine.CanNavigate("timeline"), analysis.Coverage.Unloaded);
        var data = settings.AllowContentPreview ? analysis.References : analysis.References.CountsOnly();
        _steps = analysis.Steps;
        if (_view is not null && _options == options && SameReferences(data)) return _view;
        _last = data;
        _options = options;
        if (!_options.Preview) _expanded.Clear();
        else _expanded.RemoveWhere(key => key.Skill ? !data.Skills.Any(g => g.Source == key.Source) :
            !_options.Tools || (key.Source.Length == 0 ? data.Unassigned.IsEmpty : !data.Servers.Any(g => g.Source == key.Source)));

        var body = Col(10).Named("References");
        if (_options.Unloaded > 0)
            body.Children.Add(Text(Tr.Of($"当前分支有 {_options.Unloaded} 条消息尚未加载，引用记录可能不完整。",
                $"Some messages on this branch are not loaded ({_options.Unloaded}). References may be incomplete."),
                11, K.Muted, wrap: true).Named("ReferenceCoverage"));
        body.Children.Add(GroupCard(true, data.Skills, data.SkillCount, data.SkillLoads));
        if (_options.Tools) body.Children.Add(GroupCard(false, data.Servers, data.ServerCount, data.McpCalls));
        if (!_options.Preview)
            body.Children.Add(Text(Tr.Of("已关闭内容预览，仅显示数量。", "Content previews are off. Only counts are shown."), 11, K.Muted, wrap: true));
        return _view = body;
    }

    // Streaming replies can replay the same branch repeatedly. Keep the current page, focus and disclosures intact.
    private bool SameReferences(ActivityReferences data)
    {
        if (data == _last) return true;
        return data.SkillCount == _last.SkillCount && data.ServerCount == _last.ServerCount && data.UnassignedCalls == _last.UnassignedCalls &&
            data.SkillLoads == _last.SkillLoads && data.McpCalls == _last.McpCalls &&
            SameGroups(data.Skills, _last.Skills) && SameGroups(data.Servers, _last.Servers) &&
            data.Unassigned.AsSpan().SequenceEqual(_last.Unassigned.AsSpan());

        static bool SameGroups(ImmutableArray<ReferenceGroup> current, ImmutableArray<ReferenceGroup> previous)
        {
            if (current.Length != previous.Length) return false;
            for (var i = 0; i < current.Length; i++)
                if (current[i].Source != previous[i].Source || current[i].Name != previous[i].Name ||
                    !current[i].Uses.AsSpan().SequenceEqual(previous[i].Uses.AsSpan())) return false;
            return true;
        }
    }

    private Control GroupCard(bool skill, ImmutableArray<ReferenceGroup> groups, int count, int total)
    {
        var color = skill ? Palette.Violet : Palette.Teal;
        var title = skill ? Tr.Of("技能", "Skills") : Tr.Of("MCP 服务器", "MCP servers");
        var uses = skill ? Tr.Of($"读取 {total:N0} 次", total == 1 ? "1 read" : $"{total:N0} reads")
            : Tr.Of($"调用 {total:N0} 次", total == 1 ? "1 call" : $"{total:N0} calls");
        var scope = skill ? "Skill" : "Mcp";
        var body = Col(7, Header(skill ? TablerIconKind.Book2 : TablerIconKind.Mcp, $"{title} · {count:N0}",
            Text(uses, 11.5, K.Muted).Named(scope + "Total"), color));
        if (total == 0)
        {
            var empty = skill ? Tr.Of("当前分支还没有成功读取 SKILL.md 的记录。", "No SKILL.md reads recorded on this branch.")
                : Tr.Of("当前分支还没有 MCP 工具调用。", "No MCP tools called on this branch.");
            body.Children.Add(Text(empty, 11.5, K.Muted, wrap: true).Named(scope + "Empty"));
        }
        if (!groups.IsEmpty)
        {
            var duplicates = skill ? null : groups.GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Skip(1).Any()).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            body.Children.Add(PagedRows.Create(groups.Length, i => GroupRow(groups[i], skill,
                duplicates?.Contains(groups[i].Name) == true), pageSize: 8, scope: scope));
        }
        if (!skill && !_last.Unassigned.IsEmpty)
            body.Children.Add(GroupRow(new(Tr.Of("未记录服务器", "Server not recorded"), string.Empty, _last.Unassigned), false));
        return Card(body, 12).Named(scope + "References");
    }

    private Control GroupRow(ReferenceGroup group, bool skill, bool duplicate = false)
    {
        var key = (skill, group.Source);
        var title = duplicate ? $"{group.Name} · {group.Source[Math.Max(0, group.Source.Length - 8)..]}" : group.Name;
        var name = Text(title, 12.5, K.Ink, FontWeight.SemiBold, true).Named("ReferenceName");
        var count = Chip($"×{group.Uses.Length:N0}", skill ? Palette.Violet : Palette.Teal);
        var summary = skill ? ShortPath(group.Source) : string.Join(" · ", group.Uses.Reverse().Select(u => u.Tool).Distinct().Take(3));
        var detail = Text(summary, 11, K.Muted);
        if (skill) detail.TextTrimming = TextTrimming.PathSegmentEllipsis;
        var header = Cols("*,Auto", 6, Col(2, name, detail), count);
        var disclosure = new Disclosure(header, () => Details(group, skill || duplicate), _expanded.Contains(key), 12);
        disclosure.Header.Named(skill ? "SkillGroup" : "McpGroup");
        AutomationProperties.SetName(disclosure.Header, $"{title} · {summary} · ×{group.Uses.Length:N0}");
        detail.IsVisible = !skill || !disclosure.IsOpen;
        disclosure.Toggled += open =>
        {
            // The expanded skill body already contains the full, wrapped path.
            if (skill) detail.IsVisible = !open;
            if (open) _expanded.Add(key); else _expanded.Remove(key);
        };
        return disclosure.Root;
    }

    private static string ShortPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/');
        return home.Length > 1 && path.StartsWith(home + "/", StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }

    private Control Details(ReferenceGroup group, bool showSource)
    {
        var rows = PagedRows.Create(group.Uses.Length, i => Occurrence(group.Uses[^(i + 1)]), pageSize: 8, scope: "ReferenceUse");
        var source = showSource ? Text(group.Source, 11, K.Muted, wrap: true).Named("ReferenceSource") : null;
        return Inset(Col(5, source, rows), 8).Margin(0, 0, 0, 5);
    }

    private Control Occurrence(ReferenceUse use)
    {
        var step = _steps[use.Step];
        var position = Tr.Of($"第 {step.Turn + 1} 轮 · 第 {step.IndexInTurn + 1} 步", $"Turn {step.Turn + 1} · Step {step.IndexInTurn + 1}");
        var time = Text(Fmt.Clock(use.Time), 10.5, K.Muted);
        var line = Cols("*,Auto,Auto", 5, Text(position, 11, K.Muted, wrap: true), time);
        if (_options.Locate) line.Children.Add(Icon(TablerIconKind.Target, 13).At(2));
        var content = Col(3);
        var status = use.Ok switch { true => Tr.Of("已完成", "Completed"), false => Tr.Of("失败", "Failed"), null => Tr.Of("进行中", "Pending") };
        if (use.Tool is { } tool)
        {
            var icon = use.Ok switch
            {
                true => Icon(TablerIconKind.Check, 13, K.Success), false => Icon(TablerIconKind.X, 13, K.Error),
                null => Icon(TablerIconKind.Loader2, 13)
            };
            content.Children.Add(Cols("Auto,*", 5, icon.Tip(status), Text(tool, 11.5, wrap: true)));
        }
        content.Children.Add(line);
        if (!_options.Locate) return content.Margin(4, 3, 4, 3);
        var row = Clickable(content, () => engine.InspectStep(use.Step), 4).Named("ReferenceLocate");
        AutomationProperties.SetName(row, $"{use.Tool} {status} · {position} · {time.Text}");
        row.Describe(Tr.Of("定位到时间线", "Locate in timeline"));
        return row;
    }
}
