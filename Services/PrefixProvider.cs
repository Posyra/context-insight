using System.Collections.Concurrent;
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
    private readonly ConcurrentDictionary<Guid, PrefixContent> _observed = new();
    private readonly ConditionalWeakTable<GenerationContext, object> _seen = new();
    private readonly IPromptService? _prompts = services.GetService(typeof(IPromptService)) as IPromptService;
    private readonly IChatPluginManager? _plugins = services.GetService(typeof(IChatPluginManager)) as IChatPluginManager;
    private readonly string _path = Path.Combine(dataDirectory, "prefix-counts.db");
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<Guid, string> _templates = new();
    private Task? _templateRead;

    /// <summary>Copies the published generation. Call it whenever the host publishes or clears one.</summary>
    public bool Observe(ChatContext context)
    {
        if (context.GenerationContext is not { IsConversationTurn: true, IsDisposed: false } generation) return false;
        if (_seen.TryGetValue(generation, out _)) return false;
        try
        {
            var tools = generation.PluginScope?.Declarations is { } declarations
                ? declarations.Select(d => new ToolSchema(d.Name, d.Description, Raw(d.JsonSchema))).ToArray() : [];
            _observed[context.Data.Metadata.Id] = new(PrefixSource.Observed, generation.SystemPrompt, tools,
                Model: generation.Session.Configuration.ModelId, MaxContextRounds: generation.MaxContextRounds,
                Format: RequestFormat.From(generation.Assistant) with
                {
                    Dialect = generation.Session.Dialect, AcceptsImages = generation.InputModalities.SupportsImage,
                    SupportsResultBlocks = generation.Session.SupportsToolResultBlocks
                }) { RenderedStrategies = RenderStrategies(generation) };
            _seen.Add(generation, this);
            return true;
        }
        catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException or NullReferenceException) { return false; }
    }

    private static Dictionary<Guid, string>? RenderStrategies(GenerationContext generation)
    {
        Dictionary<Guid, string>? rendered = null;
        foreach (var node in generation.GetPath())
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

    public PrefixContent Resolve(RootChatContext root, CustomAssistant? assistant, IToolRulesets? globalRules, int contextLimit)
    {
        var id = root.Data.Metadata.Id;
        var live = root.GenerationContext is { IsConversationTurn: true, IsDisposed: false };
        if (live) Observe(root);
        if (_observed.TryGetValue(id, out var seen))
            return seen with { Source = live ? PrefixSource.Live : PrefixSource.Observed, ContextLimit = contextLimit };
        if (ReadStored(id) is { } stored) return stored with { ContextLimit = contextLimit, MaxContextRounds = assistant?.MaxContextRounds ?? -1, Format = RequestFormat.From(assistant) };
        return Configured(root, assistant, globalRules) with { ContextLimit = contextLimit };
    }

    private PrefixContent Configured(RootChatContext root, CustomAssistant? assistant, IToolRulesets? globalRules)
    {
        if (assistant is null) return PrefixContent.None with { Note = Tr.Of("未选定助手，无法估算系统提示与工具定义。", "No assistant is selected, so the prompt and tools cannot be estimated.") };
        var promptId = assistant.SystemPromptId;
        if (!_templates.ContainsKey(promptId) && _prompts is not null && _templateRead is not { IsCompleted: false })
            _templateRead = ReadTemplateAsync(promptId);
        _templates.TryGetValue(promptId, out var template);
        var tools = new List<ToolSchema>();
        try
        {
            if (_plugins is not null && assistant is { IsToolCallEnabled: true, Configuration.SupportsToolCall: true })
            {
                var path = root.Data.SelectedNodes;
                var user = path.Count > 0 ? path[^1].Turn?.UserNode : null;
                var strategy = user is { IsMessageLoaded: true, Message: UserStrategyChatMessage message } ? message.Strategy : null;
                var rules = new ToolRulesetsPipeline([assistant.ToolEnablementRulesets, strategy?.ToolPatternRulesets, root.ToolPatternRulesets]);
                foreach (var plugin in _plugins.NativePlugins.Cast<ChatPlugin>().Concat(_plugins.McpPlugins))
                {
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
        return new(PrefixSource.Configured, template, tools, Model: assistant.Configuration.ModelId, MaxContextRounds: assistant.MaxContextRounds, Format: RequestFormat.From(assistant),
            Note: Tr.Of("尚未观察到本会话的生成请求，按当前助手的提示模板与已启用工具估算；模板中的占位符（如技能目录）未展开。",
                "No request has been observed for this chat yet. Estimated from the assistant's prompt template and enabled tools; placeholders such as the skill catalog are not expanded."));
    }

    private async Task ReadTemplateAsync(Guid id)
    {
        try
        {
            var prompt = id == Guid.Empty ? _prompts!.DefaultPrompt : await _prompts!.GetPromptAsync(id, stop).ConfigureAwait(false) ?? _prompts.DefaultPrompt;
            _templates[id] = prompt.Template;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _templates[id] = string.Empty; }
    }

    public Task DrainAsync() => _templateRead ?? Task.CompletedTask;

    /// <summary>Persists counts of an observed prefix so a reopened chat keeps an exact reading.</summary>
    public void Remember(Guid chat, PrefixInfo info)
    {
        if (info.Source is not (PrefixSource.Live or PrefixSource.Observed)) return;
        lock (_gate)
        {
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
                command.Parameters.AddWithValue("$chat", chat.ToString("N"));
                command.Parameters.AddWithValue("$model", (object?)info.Model ?? DBNull.Value);
                command.Parameters.AddWithValue("$system", info.SystemTokens);
                command.Parameters.AddWithValue("$skills", info.SkillTokens);
                command.Parameters.AddWithValue("$tools", info.ToolTokens);
                command.Parameters.AddWithValue("$count", info.ToolCount);
                command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.UtcTicks);
                command.ExecuteNonQuery();
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { }
        }
    }

    private PrefixContent? ReadStored(Guid chat)
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path)) return null;
                using var db = Open(SqliteOpenMode.ReadOnly);
                using var command = db.CreateCommand();
                command.CommandText = "SELECT model,system_tokens,skill_tokens,tool_tokens,tool_count FROM prefix_v2 WHERE chat=$chat";
                command.Parameters.AddWithValue("$chat", chat.ToString("N"));
                using var row = command.ExecuteReader();
                if (!row.Read()) return null;
                return new(PrefixSource.Stored, null, [], row.GetInt32(1), row.GetInt32(3), row.GetInt32(4), row.IsDBNull(0) ? null : row.GetString(0),
                    Tr.Of("使用上次生成时保存的计数；提示词与工具正文不落盘，重新对话后可再次浏览。", "Using counts saved at the last generation. Prompt and tool text is never stored; it becomes browsable again after the next request."), SkillTokens: row.GetInt32(2));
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
