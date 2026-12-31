using System.Reflection;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;

namespace Posyra.ContextInsight.Core;

/// <summary>
/// The public sidebar can open a child by ID, but the host still keeps the graph and its durable
/// reference blocks internal. Read only these identities. An unknown contract yields no child data.
/// Never select a child branch, load a message or treat a title, prompt or model output as a link.
/// </summary>
internal sealed class SubagentBranch
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly PropertyInfo? Children = typeof(ChatData).GetProperty("Subagents", Fields);
    private static readonly PropertyInfo? SpawnNode = typeof(ChatMetadata).GetProperty("SubagentSpawnNodeId", Fields);
    private static readonly Type? Reference = typeof(ChatPluginDisplayBlock).Assembly.GetType("Everywhere.Chat.Plugins.ChatPluginSubagentReferenceBlock");
    private static readonly PropertyInfo? Agent = Reference?.GetProperty("AgentId");
    private static readonly PropertyInfo? Turn = Reference?.GetProperty("TurnId");

    internal sealed class Child(ChatData data)
    {
        public ChatData Data { get; } = data;
        public string Title => Data.Metadata.Topic ?? Tr.Of("子代理", "Subagent");
        public int ParentStep { get; set; } = -1;
        public int ParentTurn { get; set; } = -1;
        public int ParentPosition { get; set; } = -1;
        public int ReportTokens { get; set; }
        public ChatTurn? LastTurn { get; set; }
        public string? Prompt { get; set; }
        public bool? Succeeded { get; set; }

        public IReadOnlyList<ChatMessageNode> Path() => LastTurn?.SelectedNodes is { Count: > 0 } nodes
            ? Data.GetPathTo(nodes[^1]) : [Data.RootNode];
    }

    internal readonly record struct Invocation(Child Child, string Action, bool Report);
    private readonly Dictionary<Guid, Child> _children = [];
    private readonly Dictionary<string, Child> _jobs = new(StringComparer.Ordinal);
    public IEnumerable<Child> Agents => _children.Values;

    public static ChatData? Find(ChatData parent, Guid id) =>
        (Children?.GetValue(parent) as IReadOnlyDictionary<Guid, ChatData>)?.GetValueOrDefault(id);

    public SubagentBranch(ChatData parent, IReadOnlyList<ChatMessageNode> path)
    {
        if (Children?.GetValue(parent) is not IReadOnlyDictionary<Guid, ChatData> { Count: > 0 } children || SpawnNode is null) return;
        var selected = path.Select(n => n.Id).ToHashSet();
        foreach (var (id, child) in children)
        {
            if (!child.IsDisposed && child.Metadata.Id == id && id != parent.Metadata.Id &&
                SpawnNode.GetValue(child.Metadata) is Guid spawn && selected.Contains(spawn)) _children[id] = new(child);
        }
    }

    public Invocation? Track(string? action, string? id, string? prompt, ChatPluginDisplayBlock[] blocks,
        ToolResultRecord? result, int step, int turn, int position, bool? ok)
    {
        if (_children.Count == 0) return null;
        if (action?.Equals("stop", StringComparison.OrdinalIgnoreCase) == true)
        {
            // A stop request has no child turn and does not itself prove that the job stopped.
            return Guid.TryParse(id, out var stopId) && _children.TryGetValue(stopId, out var stopped)
                ? new(stopped, Tr.Of("请求停止", "Stop requested"), false) : null;
        }
        var reference = Array.Find(blocks, b => b.GetType() == Reference);
        if (reference is null || Agent?.GetValue(reference) is not Guid agentId || Turn?.GetValue(reference) is not Guid turnId ||
            !_children.TryGetValue(agentId, out var child) || child.Data.FindTurn(turnId) is not { } childTurn) return null;
        child.ParentStep = step;
        child.ParentTurn = turn;
        child.ParentPosition = position;
        child.LastTurn = childTurn;
        child.Prompt = prompt;
        child.Succeeded = ok;
        var title = action?.Equals("continue", StringComparison.OrdinalIgnoreCase) == true
            ? Tr.Of("继续对话", "Follow-up") : Tr.Of("开始任务", "Started");
        var output = result?.Result switch
        {
            string text => text,
            ToolContentResult { Blocks: [ToolContentBlock.Text header, ..] } => header.Value,
            _ => null
        };
        // Queued and detached calls first publish a receipt. Only the later wake carries the reply.
        if (output is not null && Receipt(output) is { } jobId)
        {
            _jobs[jobId] = child;
            return new(child, title, false);
        }
        return new(child, title, ok == true && !ReferenceCollector.WasSkipped(result));
    }

    public Child? TakeJob(BackgroundJobNotificationChatMessage job) => job.ToolName == "manage_subagent" &&
        _jobs.Remove(job.JobId, out var child) ? child : null;

    private static string? Receipt(string output)
    {
        const string queued = "Tool call queued (job_id: ";
        const string detached = "The tool call 'manage_subagent' moved to background execution (job_id: ";
        var start = output.StartsWith(queued, StringComparison.Ordinal) ? queued.Length :
            output.StartsWith(detached, StringComparison.Ordinal) ? detached.Length : 0;
        if (start == 0) return null;
        var end = output.IndexOf(')', start);
        return end > start ? output[start..end] : null;
    }
}
