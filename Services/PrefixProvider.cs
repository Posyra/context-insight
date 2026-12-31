using System.Runtime.CompilerServices;
using Everywhere.AI;
using Everywhere.AI.Prompts;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;
using Posyra.ContextInsight.Core;
using Microsoft.Data.Sqlite;

namespace Posyra.ContextInsight.Services;

/// <summary>
/// Supplies the system prompt and tool definitions of a conversation. A live generation gives the exact text;
/// it stays in memory for the process and only its counts are stored on disk.
/// </summary>
internal sealed class PrefixProvider(string dataDirectory, IServiceProvider services, CancellationToken stop)
{
    public BranchUsage Usage { get; } = new();
    private readonly ConditionalWeakTable<ChatData, Observation> _observed = new();
    private sealed class Observation
    {
        public WeakReference<GenerationContext>? Generation { get; set; }
        public PrefixContent? Prefix { get; set; }
        public (int Position, Guid NodeId) Origin { get; set; }
        public bool IsProjected { get; set; }
        public (Guid? AssistantId, PrefixInfo Counts)? Persisted { get; set; }
    }
    private readonly IPromptService? _prompts = services.GetService(typeof(IPromptService)) as IPromptService;
    private readonly IChatPluginManager? _plugins = services.GetService(typeof(IChatPluginManager)) as IChatPluginManager;
    private readonly IChatToolRulesetRegistry? _toolRules = services.GetService(typeof(IChatToolRulesetRegistry)) as IChatToolRulesetRegistry;
    private readonly string _path = Path.Combine(dataDirectory, "prefix-counts.db");
    private readonly Lock _gate = new();

    /// <summary>Copies the published generation. Call it whenever the host publishes or clears one.</summary>
    public bool Observe(ChatContext context)
    {
        if (context.GenerationContext is not { IsConversationTurn: true, IsDisposed: false } generation) return false;
        var observed = _observed.GetOrCreateValue(context.Data);
        lock (observed)
            if (observed.Generation?.TryGetTarget(out var current) == true && ReferenceEquals(current, generation)) return false;
        try
        {
            var path = generation.GetPath();
            var tools = generation.PluginScope?.Declarations is { } declarations
                ? declarations.Select(d => new ToolSchema(d.Name, d.Description, Raw(d.JsonSchema))).ToArray() : [];
            var captured = new PrefixContent(PrefixSource.Observed, generation.SystemPrompt, tools,
                Model: generation.Session.Configuration.ModelId, MaxContextRounds: generation.MaxContextRounds,
                Format: RequestFormat.From(generation.Assistant) with
                {
                    Dialect = generation.Session.Dialect, AcceptsImages = generation.InputModalities.SupportsImage,
                    SupportsResultBlocks = generation.Session.SupportsToolResultBlocks
                })
            {
                RenderedStrategies = RenderStrategies(generation, path),
                AssistantId = (generation.Assistant as CustomAssistant)?.Id ?? context.Data.Metadata.CustomAssistantId
            };
            lock (observed)
            {
                observed.Generation = new(generation);
                observed.Origin = (path.Count - 1, path[^1].Id);
                observed.Prefix = captured;
                observed.IsProjected = false;
            }
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }

    private static Dictionary<Guid, string>? RenderStrategies(GenerationContext generation, IReadOnlyList<ChatMessageNode> path)
    {
        Dictionary<Guid, string>? rendered = null;
        foreach (var node in path)
        {
            if (!node.IsMessageLoaded || node.Message is not UserStrategyChatMessage { Strategy.Body.Length: > 0 } user) continue;
            var body = generation.PromptRenderer.RenderStrategyUserPrompt(user.Strategy.Body, user.Content, user.PreprocessorResult);
            // The host appends the raw request after its separator. It has its own user item.
            if (user.Content.Length > 0 && body.EndsWith(user.Content, StringComparison.Ordinal)) body = body[..^user.Content.Length];
            (rendered ??= [])[node.Id] = body;
        }
        return rendered;
    }

    private static string Raw(System.Text.Json.JsonElement schema)
    {
        try { return schema.ValueKind == System.Text.Json.JsonValueKind.Undefined ? "{}" : schema.GetRawText(); }
        catch (ObjectDisposedException) { return "{}"; }
    }

    /// <summary>Copy display names on the UI thread for older calls without a saved server title.</summary>
    public IReadOnlyDictionary<string, string>? CaptureMcpNames()
    {
        if (_plugins is null) return null;
        Dictionary<string, string>? names = null;
        foreach (var plugin in _plugins.McpPlugins)
            if (plugin.TransportConfiguration?.Name is { } name && !string.IsNullOrWhiteSpace(name))
                (names ??= new(StringComparer.Ordinal))[plugin.Key] = name;
        return names;
    }

    /// <summary>Capture host-owned collections on the caller's thread. No file I/O occurs here.</summary>
    public PrefixContent Capture(ChatContext context, CustomAssistant? assistant, IToolRulesets? globalRules, int contextLimit)
    {
        var isLive = context.GenerationContext is { IsConversationTurn: true, IsDisposed: false };
        if (isLive) Observe(context);
        if (_observed.TryGetValue(context.Data, out var observed))
        {
            lock (observed)
            {
                var path = context.Data.SelectedNodes;
                var (position, origin) = observed.Origin;
                if (observed.Prefix is { } seen && position < path.Count && path[position].Id == origin &&
                    (isLive || assistant is not null && seen.AssistantId == assistant.Id &&
                    string.Equals(assistant.Configuration.ModelId, seen.Model, StringComparison.OrdinalIgnoreCase)))
                    return seen with { Source = isLive ? PrefixSource.Live : PrefixSource.Observed, ContextLimit = contextLimit, WorkingDirectory = context.WorkingDirectory };
            }
        }
        return Configured(context.Root, assistant, globalRules) with { ContextLimit = contextLimit, WorkingDirectory = context.WorkingDirectory };
    }

    /// <summary>Runs on an analysis worker. Covers cold reopen, template lookup and the optional live prefix projection.</summary>
    public async ValueTask<PrefixContent> ResolveAsync(ChatContext context, PrefixContent captured, bool allowCounts, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (captured.Source == PrefixSource.Live && _observed.TryGetValue(context.Data, out var observed))
            return await ProjectAsync(context, observed, captured, token).ConfigureAwait(false);
        if (captured.Source == PrefixSource.Observed) return captured;
        if (allowCounts && !context.Data.Metadata.IsTemporary && ReadStored(context.Data, captured.Model, captured.AssistantId) is { } stored)
            return stored with { ContextLimit = captured.ContextLimit, MaxContextRounds = captured.MaxContextRounds, Format = captured.Format, WorkingDirectory = captured.WorkingDirectory };
        if (_prompts is null || captured.TemplateId is not { } id) return captured;
        try
        {
            var prompt = id == Guid.Empty ? _prompts.DefaultPrompt : await _prompts.GetPromptAsync(id, token).ConfigureAwait(false) ?? _prompts.DefaultPrompt;
            return captured with { SystemPrompt = prompt.Template };
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) { return captured; }
    }

    private static async ValueTask<PrefixContent> ProjectAsync(ChatContext context, Observation observation, PrefixContent captured, CancellationToken token)
    {
        var generation = context.GenerationContext;
        if (generation is null || generation.IsDisposed || captured.SystemPrompt is null) return captured;
        lock (observation)
        {
            if (observation.IsProjected || observation.Generation?.TryGetTarget(out var current) != true || !ReferenceEquals(current, generation)) return captured;
        }
        try
        {
            var path = context.Data.SelectedNodes;
            if (path.Count == 0 || path.Any(n => !n.IsMessageLoaded) || path[^1] != generation.AppendTailNode) return captured;
            var selected = ChatHistoryBuilder.SelectContextMessages(path, captured.MaxContextRounds, captured.ContextLimit);
            var summary = selected.OfType<ContextCompressionChatMessage>().LastOrDefault()?.Owner?.Id;
            var first = selected.FirstOrDefault(m => m.Owner is not null && m is not ContextCompressionChatMessage)?.Owner?.Id;
            var identity = new ContextPrefixIdentity(generation.Session.Dialect, captured.Model, generation.Session.Configuration.SupportsToolCall, summary, first);
            // Text-only capture avoids image reads, downloads and decoding. The host checks that the
            // prefix still matches before returning its locked tools and anchored reminders.
            var input = await ChatHistoryBuilder.CaptureModelInputAsync(generation.PromptRenderer, captured.SystemPrompt, selected,
                Modalities.Text, null, context, identity.Dialect, generation.Session.SupportsToolResultBlocks,
                // This is an offline estimate. Never re-run a third-party handler to inspect a saved prompt.
                modAttachmentRegistry: null, cancellationToken: token).ConfigureAwait(false);
            var projected = context.PrefixState.ProjectReadOnly(input.History, identity, DateTimeOffset.UtcNow);
            if (projected is null || projected.History.Count == 0) return captured;
            var messages = input.History.ToHashSet(ReferenceEqualityComparer.Instance);
            var reminders = projected.History.Skip(1).Where(m => !messages.Contains(m)).Select(m => m.Text).Where(t => t.Length > 0).ToArray();
            var tools = projected.Tools?.OfType<Microsoft.Extensions.AI.AIFunctionDeclaration>()
                .Select(d => new ToolSchema(d.Name, d.Description, Raw(d.JsonSchema))).ToArray() ?? [];
            var effective = captured with { SystemPrompt = projected.History[0].Text, Tools = tools, Reminders = reminders };
            lock (observation)
            {
                if (observation.Generation?.TryGetTarget(out var current) == true && ReferenceEquals(current, generation))
                {
                    observation.Prefix = effective;
                    observation.IsProjected = true;
                }
            }
            return effective;
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            // Generations can finish while the read-only projection is queued. The captured prefix remains usable.
            return captured;
        }
    }

    private PrefixContent Configured(RootChatContext root, CustomAssistant? assistant, IToolRulesets? globalRules)
    {
        if (assistant is null) return PrefixContent.None with { Note = Tr.Of("未选定助手，无法估算系统提示与工具定义。", "No assistant is selected, so the prompt and tools cannot be estimated.") };
        var promptId = assistant.SystemPromptId;
        var tools = new List<ToolSchema>();
        try
        {
            if (_plugins is not null && assistant is { IsToolCallEnabled: true, Configuration.SupportsToolCall: true })
            {
                var path = root.Data.SelectedNodes;
                var owner = path.LastOrDefault();
                var user = owner?.Turn?.UserNode;
                // The registry needs a real owner and may read its user message. Never fabricate a
                // turn or fetch an unloaded body just to estimate a new chat's tool definitions.
                var rules = _toolRules is not null && owner is { IsMessageLoaded: true } && user is { IsMessageLoaded: true }
                    ? _toolRules.BuildRulesets(new(assistant.Configuration, root, owner, assistant))
                    : new ToolRulesetsPipeline([assistant.ToolEnablementRulesets,
                        user is { IsMessageLoaded: true, Message: UserStrategyChatMessage message } ? message.Strategy.ToolPatternRulesets : null,
                        root.ToolPatternRulesets]);
                foreach (var plugin in _plugins.NativePlugins.Cast<ChatPlugin>().Concat(_plugins.McpPlugins))
                {
                    if (tools.Count >= 2048) break;
                    var mcp = plugin as McpChatPlugin;
                    if (!(rules.GetPluginRule(plugin) ?? (mcp is null || (globalRules?.GetPluginRule(plugin) ?? false)))) continue;
                    var prefix = mcp is not null ? McpChatPluginSnapshot.NamespacePrefix : plugin is ModChatPlugin ? ModChatPluginSnapshot.NamespacePrefix : string.Empty;
                    foreach (var function in plugin.Functions)
                    {
                        if (!(rules.GetFunctionRule(plugin, function) ?? (mcp is null || (globalRules?.GetFunctionRule(plugin, function) ?? true)))) continue;
                        var d = function.Function;
                        tools.Add(new(prefix + d.Name, d.Description, Raw(d.JsonSchema)));
                        if (tools.Count >= 2048) break;
                    }
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { tools.Clear(); }
        return new PrefixContent(PrefixSource.Configured, null, tools, Model: assistant.Configuration.ModelId, MaxContextRounds: assistant.MaxContextRounds, Format: RequestFormat.From(assistant),
            Note: Tr.Of("尚未观察到本会话的生成请求，按当前助手的提示模板与已启用工具估算；模板中的占位符（如技能目录）未展开。",
                "No request has been observed for this chat yet. Estimated from the assistant's prompt template and enabled tools; placeholders such as the skill catalog are not expanded.")) { TemplateId = promptId, AssistantId = assistant.Id };
    }

    /// <summary>Persists counts of an observed prefix so a reopened chat keeps an exact reading.</summary>
    public void Remember(ChatData data, PrefixInfo info, Guid? assistantId = null)
    {
        if (data.Metadata.IsTemporary || stop.IsCancellationRequested || info.Source is not (PrefixSource.Live or PrefixSource.Observed)) return;
        var chat = data.Metadata.Id;
        var observed = _observed.GetOrCreateValue(data);
        var counts = info with { Source = PrefixSource.Stored, Note = null };
        lock (_gate)
        {
            if (observed.Persisted == (assistantId, counts) || !BranchUsage.IsLinear(data.SelectedNodes)) return;
            try
            {
                Directory.CreateDirectory(dataDirectory);
                using var db = Open(SqliteOpenMode.ReadWriteCreate);
                using var command = db.CreateCommand();
                command.CommandText = """
                    CREATE TABLE IF NOT EXISTS prefix_v2 (chat TEXT PRIMARY KEY, model TEXT, system_tokens INTEGER NOT NULL, skill_tokens INTEGER NOT NULL,
                        tool_tokens INTEGER NOT NULL, tool_count INTEGER NOT NULL, at INTEGER NOT NULL) WITHOUT ROWID;
                    INSERT OR REPLACE INTO prefix_v2 VALUES ($chat,$model,$system,$skills,$tools,$count,$at);
                    """;
                command.Parameters.AddWithValue("$chat", CacheKey(chat, assistantId));
                command.Parameters.AddWithValue("$model", (object?)info.Model ?? DBNull.Value);
                command.Parameters.AddWithValue("$system", info.SystemTokens);
                command.Parameters.AddWithValue("$skills", info.SkillTokens);
                command.Parameters.AddWithValue("$tools", info.ToolTokens);
                command.Parameters.AddWithValue("$count", info.ToolCount);
                command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.UtcTicks);
                command.ExecuteNonQuery();
                observed.Persisted = (assistantId, counts);
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { }
        }
    }

    // Keep the v2 schema readable on rollback. A model is not an assistant identity: two assistants
    // can have completely different templates, tools and round limits despite sharing a model ID.
    private static string CacheKey(Guid chat, Guid? assistant) => assistant is { } id ? $"{chat:N}:{id:N}" : chat.ToString("N");

    internal PrefixContent? ReadStored(ChatData data, string? model, Guid? assistantId = null)
    {
        // The on-disk cache deliberately has no message IDs. On a fork, recompute from the active
        // tool rules rather than assigning unanchored counts from an unknown sibling branch.
        if (!BranchUsage.IsLinear(data.SelectedNodes)) return null;
        var chat = data.Metadata.Id;
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path)) return null;
                using var db = Open(SqliteOpenMode.ReadOnly);
                using var command = db.CreateCommand();
                command.CommandText = "SELECT model,system_tokens,skill_tokens,tool_tokens,tool_count FROM prefix_v2 WHERE chat=$chat";
                command.Parameters.AddWithValue("$chat", CacheKey(chat, assistantId));
                using var row = command.ExecuteReader();
                if (!row.Read()) return null;
                var storedModel = row.IsDBNull(0) ? null : row.GetString(0);
                if (!string.IsNullOrEmpty(model) && !string.Equals(storedModel, model, StringComparison.OrdinalIgnoreCase)) return null;
                return new(PrefixSource.Stored, null, [], row.GetInt32(1), row.GetInt32(3), row.GetInt32(4), storedModel,
                    Tr.Of("使用上次生成时保存的计数；提示词与工具正文不落盘，重新对话后可再次浏览。", "Using counts saved at the last generation. Prompt and tool text is never stored; it becomes browsable again after the next request."), SkillTokens: row.GetInt32(2)) { AssistantId = assistantId };
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidCastException) { return null; }
        }
    }

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, Mode = mode, Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 1 }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }
}
