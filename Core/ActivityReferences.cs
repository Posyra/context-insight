using System.Collections.Immutable;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;
using Everywhere.I18N;
using Everywhere.Terminal;

namespace Posyra.ContextInsight.Core;

/// <summary>One occurrence on the selected branch. Never retain tool arguments, results or host objects here.</summary>
internal readonly record struct ReferenceUse(int Step, DateTimeOffset Time, string? Tool, bool? Ok);

/// <summary>The source is a skill file path or a stable MCP plugin key, independent of the display name.</summary>
internal sealed record ReferenceGroup(string Name, string Source, ImmutableArray<ReferenceUse> Uses);

internal sealed record ActivityReferences(int SkillCount, int SkillLoads, int ServerCount, int McpCalls, int UnassignedCalls)
{
    public static readonly ActivityReferences Empty = new(0, 0, 0, 0, 0);
    public ImmutableArray<ReferenceGroup> Skills { get; init; } = [];
    public ImmutableArray<ReferenceGroup> Servers { get; init; } = [];
    public ImmutableArray<ReferenceUse> Unassigned { get; init; } = [];

    public ActivityReferences CountsOnly() => this with { Skills = [], Servers = [], Unassigned = [] };
}

/// <summary>Collect durable call evidence while replaying the branch, including steps before compaction.</summary>
internal sealed class ReferenceCollector
{
    private sealed class Server
    {
        public string? Title;
        public readonly List<ReferenceUse> Uses = [];
    }

    private readonly Dictionary<string, Server> _servers = new(StringComparer.Ordinal);
    private readonly List<ReferenceUse> _unassigned = [];

    // The host records these two outcomes as ordinary text without setting ErrorMessageKey.
    public static bool WasSkipped(ToolResultRecord? result) => result?.Result is string text &&
        (text is "Skipped because the user sent a steering message." or "Tool execution was denied by approval." ||
         text.StartsWith("Tool execution was denied by approval. Reason: ", StringComparison.Ordinal));

    public static string? SkillPath(string? argument, ChatPluginDisplayBlock[] blocks, bool singleCall)
    {
        // A single read publishes its resolved path. This unifies relative, file URI and absolute reads.
        if (singleCall && blocks.OfType<ChatPluginFileReferencesDisplayBlock>().FirstOrDefault() is { References: [var file] })
        {
            if (file.IsDirectory) return null;
            argument = file.FullPath;
        }
        if (string.IsNullOrWhiteSpace(argument)) return null;
        if (argument.StartsWith("file://", StringComparison.OrdinalIgnoreCase) &&
            Uri.TryCreate(argument, UriKind.Absolute, out var uri) && uri.IsFile) argument = uri.LocalPath;
        var path = argument.Replace('\\', '/');
        return Path.GetFileName(path).Equals("SKILL.md", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    /// <summary>Recognize one successful literal file read. Do not interpret scripts, shell expansions or output.</summary>
    public static (string Path, string Reader)? TerminalSkill(string command, ChatPluginTerminalDisplayBlock? terminal)
    {
        if (terminal is not { ExitCode: 0, FinishedAt: not null, FailureReasonKey: null } || terminal.Command != command ||
            !command.Contains("SKILL.md", StringComparison.OrdinalIgnoreCase)) return null;
        var input = command.AsSpan().Trim();
        var space = input.IndexOfAny(' ', '\t');
        if (space <= 0) return null;
        var executable = input[..space];
        var path = input[space..].TrimStart();
        string reader;
        if (terminal.ShellType is ShellType.Bash or ShellType.Zsh && executable is "cat" or "/bin/cat" or "/usr/bin/cat")
        {
            reader = "cat";
            if (path.StartsWith("-- ", StringComparison.Ordinal)) path = path[3..].TrimStart();
            if (path.Contains('\\')) return null;
        }
        else if (terminal.ShellType == ShellType.PowerShell && executable.Equals("Get-Content", StringComparison.OrdinalIgnoreCase))
        {
            reader = "Get-Content";
            if (path.StartsWith("-Raw ", StringComparison.OrdinalIgnoreCase)) path = path[5..].TrimStart();
            if (path.StartsWith("-LiteralPath ", StringComparison.OrdinalIgnoreCase)) path = path[13..].TrimStart();
            else if (path.StartsWith("-Path ", StringComparison.OrdinalIgnoreCase)) path = path[6..].TrimStart();
            if (path.EndsWith(" -Raw", StringComparison.OrdinalIgnoreCase)) path = path[..^5].TrimEnd();
        }
        else return null;

        if (path.Length >= 2 && path[0] is '\'' or '"' && path[^1] == path[0]) path = path[1..^1];
        else if (path.ContainsAny(' ', '\t')) return null;
        if (path.ContainsAny("\r\n\t$`|;&<>*?[]{}()'\"#,")) return null;
        var absolute = path.StartsWith("/", StringComparison.Ordinal) ||
            (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\');
        if (!absolute || !path.EndsWith("SKILL.md", StringComparison.OrdinalIgnoreCase)) return null;
        var normalized = path.ToString().Replace('\\', '/');
        return normalized.EndsWith("/SKILL.md", StringComparison.OrdinalIgnoreCase) ? (normalized, reader) : null;
    }

    public static bool IsMcp(string? plugin, string name) =>
        plugin?.StartsWith("mcp.", StringComparison.Ordinal) == true ||
        (name.StartsWith(McpChatPluginSnapshot.NamespacePrefix, StringComparison.Ordinal) &&
         plugin?.StartsWith("mod.", StringComparison.Ordinal) != true && plugin?.StartsWith("builtin.", StringComparison.Ordinal) != true);

    public void RecordMcp(string? plugin, string name, FunctionCallChatMessage group, int step, bool? ok)
    {
        // The host prefixes tool names with mcp__. Double underscores can also occur inside the tool name.
        const string prefix = McpChatPluginSnapshot.NamespacePrefix;
        var tool = name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
        var use = new ReferenceUse(step, group.CreatedAt, tool, ok);
        if (string.IsNullOrWhiteSpace(plugin) || plugin == "mcp.")
        {
            // Unknown/disabled model calls also have a wire name but no binding. They never reached a server.
            if (ok == true) _unassigned.Add(use);
            return;
        }
        if (!_servers.TryGetValue(plugin, out var server)) _servers[plugin] = server = new();
        server.Uses.Add(use);
        // ChatService persists an aggregate of two literal labels only for named MCP servers.
        // Do not parse arbitrary result text, or infer a server by matching today's tool catalog.
        if (group.Calls.Length == 1 && group.HeaderKey is AggregateDynamicLocaleKey header)
        {
            var title = header.ToString();
            var split = title.IndexOf(" / ", StringComparison.Ordinal);
            if (split > 0 && split == title.LastIndexOf(" / ", StringComparison.Ordinal)) server.Title = title[..split];
        }
    }

    public ActivityReferences Build(IEnumerable<ContextEvent> events, IReadOnlyDictionary<string, string>? serverNames)
    {
        var skills = events.Where(e => e.Kind == EventKind.SkillLoad && e.Detail is not null)
            .GroupBy(e => e.Detail!, StringComparer.Ordinal)
            .Select(g => new ReferenceGroup(g.First().Title, g.Key, [.. g.Select(e => new ReferenceUse(e.Step, e.Time, e.Tool, true))]))
            .OrderByDescending(g => g.Uses[^1].Step).ToImmutableArray();
        if (skills.IsEmpty && _servers.Count == 0 && _unassigned.Count == 0) return ActivityReferences.Empty;
        var servers = _servers.Select(pair => new ReferenceGroup(
                pair.Value.Title ?? serverNames?.GetValueOrDefault(pair.Key) ?? ServerLabel(pair.Key), pair.Key, [.. pair.Value.Uses]))
            .OrderByDescending(g => g.Uses[^1].Step).ToImmutableArray();
        return new(skills.Length, skills.Sum(g => g.Uses.Length), servers.Length,
            servers.Sum(g => g.Uses.Length) + _unassigned.Count, _unassigned.Count)
        {
            Skills = skills, Servers = servers, Unassigned = [.. _unassigned]
        };
    }

    private static string ServerLabel(string key)
    {
        var id = key.StartsWith("mcp.", StringComparison.Ordinal) ? key[4..] : key;
        return Guid.TryParse(id, out var guid) ? $"MCP · {guid.ToString("N")[^8..]}" : id;
    }
}
