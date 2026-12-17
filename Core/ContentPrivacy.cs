namespace Posyra.ContextInsight.Core;

/// <summary>
/// Project one content-free presentation before building views, tooltips and accessibility text.
/// The original branch remains untouched and is never persisted by this projection.
/// </summary>
internal static class ContentPrivacy
{
    public static SessionAnalysis CountsOnly(this SessionAnalysis source) => source with
    {
        Title = string.Empty,
        References = source.References.CountsOnly(),
        Items = [.. source.Items.Select(item => item with
        {
            Title = item.Kind is ItemKind.ToolResult or ItemKind.ToolCall or ItemKind.ToolSchema ? item.Title : Tr.Name(item.Cat),
            Detail = null, Load = null, Tag = null
        })],
        Steps = [.. source.Steps.Select(step => step with { InBrief = string.Empty, ResponseBrief = string.Empty })],
        Turns = [.. source.Turns.Select(turn => turn with { UserBrief = string.Empty })],
        Events = [.. source.Events.Select(item => item with { Title = Tr.Name(item.Kind), Detail = null, Tool = null })],
        Files = [.. source.Files.Select((file, i) => file with { Path = Tr.Of($"文件 {i + 1}", $"File {i + 1}") })],
        Commands = [.. source.Commands.Select((run, i) => run with
            { Command = Tr.Of($"命令 {i + 1}", $"Command {i + 1}"), Description = null, Programs = [] })],
        Web = [.. source.Web.Select((item, i) => item with { Target = Tr.Of($"记录 {i + 1}", $"Record {i + 1}") })],
        Agents = [.. source.Agents.Select((agent, i) => agent with
            { Title = Tr.Of($"子代理 {i + 1}", $"Subagent {i + 1}"), Brief = string.Empty, Report = string.Empty })]
    };
}
