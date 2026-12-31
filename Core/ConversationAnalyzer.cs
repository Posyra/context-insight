using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Harness;
using Everywhere.Prompting;

namespace Posyra.ContextInsight.Core;

internal sealed record ToolSchema(string Name, string Description, string Schema);

/// <summary>The request prefix that precedes conversation messages. Text may be absent when only counts were kept.</summary>
internal sealed record PrefixContent(PrefixSource Source, string? SystemPrompt, IReadOnlyList<ToolSchema> Tools,
    int? SystemTokens = null, int? ToolTokens = null, int? ToolCount = null, string? Model = null, string? Note = null,
    int MaxContextRounds = -1, int ContextLimit = 0, int SkillTokens = 0, RequestFormat? Format = null)
{
    public static readonly PrefixContent None = new(PrefixSource.Unavailable, null, []);
    public IReadOnlyDictionary<string, string>? McpServerNames { get; init; }
    public IReadOnlyDictionary<Guid, string>? RenderedStrategies { get; init; }
    public IReadOnlyList<string> Reminders { get; init; } = [];
    public Guid? TemplateId { get; init; }
    public Guid? AssistantId { get; init; }
    public string? WorkingDirectory { get; init; }
    public bool EstimateImages { get; init; } = true;
}

/// <summary>
/// Replays a branch the way the host assembles model input and records what each request carried.
/// Reads only published snapshots, so it may run on any thread while the conversation streams.
/// </summary>
internal sealed class ConversationAnalyzer(TokenCounter counter, Func<ChatData, ContextUsageSnapshot?>? usageOf = null)
{
    private const int MaxDepth = 3;
    private const int RetainedUserTokens = 20_000;

    private sealed class Draft
    {
        public required string Key; public required Cat Cat; public required ItemKind Kind; public required string Title;
        public string? Detail, Tag; public int Tokens; public bool Measured = true; public int From, To = ContextItem.Open;
        public int? OutputOf; public int Turn, Pos; public DateTimeOffset? Time; public Guid? NodeId; public bool? Ok;
        public Func<ItemContent?>? Load;
        public bool IsProtected, IsReplacement;
        public Draft? Replacement;
    }

    private sealed class OpenStep
    {
        public int Index, Turn; public Guid NodeId; public DateTimeOffset Started; public DateTimeOffset? Finished; public Mix Context;
        public int Reasoning, Answer, Calls, Tools; public double ToolSeconds; public List<string> Response = [];
    }

    // Entry points for the proof harness.
    internal static List<(string Name, string Text)> Run_SplitPrompt(string prompt) => Run.SplitPrompt(prompt);
    internal static List<(string Path, int Added, int Removed)> Run_PatchFiles(string patch) => [.. Run.PatchFiles(patch).Select(f => (f.Path, f.Added, f.Removed))];
    internal static ImmutableArray<string> Run_Programs(string command) => ProgramNames.Read(command);

    public SessionAnalysis Analyze(ChatData data, PrefixContent prefix, CancellationToken token = default) =>
        new Run(counter, usageOf, token).Execute(data, prefix, 0);

    private sealed class Run(TokenCounter counter, Func<ChatData, ContextUsageSnapshot?>? usageOf, CancellationToken token)
    {
        private readonly List<Draft> _drafts = [];
        private readonly List<OpenStep> _steps = [];
        private readonly List<(ChatMessageNode Node, int Position, string Text)> _users = [];
        private sealed record ImageItems(PromptImage Source, Draft Image, Draft? Caption);
        private readonly Dictionary<ChatImageOccurrence, ImageItems> _imagesByPosition = [];
        private readonly Dictionary<int, List<Draft>> _roundItems = [];
        private bool _hasSummary;
        private Guid _chatId;
        private sealed class ToolSpan
        {
            public readonly List<Draft> Results = [];
            public readonly List<Draft> Extras = [];
            public int ImageIndex;
        }
        private PrefixContent _prefix = PrefixContent.None;
        private RequestFormat Format => _prefix.Format ?? RequestFormat.Unknown;
        private int _omittedReasoning, _offloadedImages;
        private bool _isLimited;
        private readonly List<TurnInfo> _turns = [];
        private readonly List<ContextEvent> _events = [];
        private readonly Dictionary<string, List<FileOp>> _files = new(StringComparer.Ordinal);
        private readonly ReferenceCollector _references = new();
        private readonly List<CommandRun> _commands = [];
        private readonly List<WebAccess> _web = [];
        private readonly Dictionary<string, ToolStat> _tools = new(StringComparer.Ordinal);
        private readonly List<AgentInfo> _agents = [];
        private SubagentBranch? _linked;
        private Mix _cur = Mix.Zero, _pending = Mix.Zero;
        private OpenStep? _open;
        private int _request, _turn = -1, _unloaded, _unmeasured, _images;
        private double _waiting, _thinking, _answering, _toolArgs, _toolRuns, _other;

        public SessionAnalysis Execute(ChatData data, PrefixContent prefix, int depth, IReadOnlyList<ChatMessageNode>? branch = null)
        {
            _chatId = data.Metadata.Id;
            var revision = data.BranchRevision;
            var path = branch ?? data.SelectedNodes;
            if (depth == 0) _linked = new SubagentBranch(data, path);
            _prefix = prefix;
            AddPrefix(prefix);
            var lastMissingAssistant = -1;
            for (var i = 1; i < path.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var node = path[i];
                if (node.IsTurnStart)
                {
                    _turn++;
                    ApplyRoundLimit(prefix.MaxContextRounds);
                    _turns.Add(new(_turn, node.Id, node.CreatedAt, _request, 0, string.Empty, false));
                }
                if (!node.IsMessageLoaded) { Missing(); continue; }
                ChatMessage message;
                try { message = node.Message; } catch (InvalidOperationException) { Missing(); continue; }
                void Missing()
                {
                    if (node.MessageKind != ChatMessageKind.Root) _unloaded++;
                    if (node.MessageKind == ChatMessageKind.Assistant) lastMissingAssistant = i;
                }
                switch (message)
                {
                    case UserChatMessage user: ReadUser(node, user, i); break;
                    case UserActionChatMessage action when action.Content is { Length: > 0 } text:
                        Add(new() { Key = $"{node.Id:N}", Cat = Cat.User, Kind = ItemKind.UserText, Title = Tr.Of("用户动作", "User action"),
                            Detail = Brief(text), Tokens = counter.CountText(action, text), Time = node.CreatedAt, NodeId = node.Id, Pos = i,
                            Load = () => new(text) });
                        SetTurnBrief(text);
                        break;
                    case AssistantChatMessage assistant: ReadAssistant(node, assistant, i, depth); break;
                    case ContextCompressionChatMessage compression: ReadCompression(node, compression, i, path, prefix.ContextLimit); break;
                    case VisualContextResetChatMessage reset:
                        Add(new() { Key = $"{node.Id:N}", Cat = Cat.Reminders, Kind = ItemKind.Notice, Title = Tr.Of("视觉上下文重置", "Visual context reset"),
                            Tokens = counter.CountText(reset, reset.Content), Time = node.CreatedAt, NodeId = node.Id, Pos = i, Load = () => new(reset.Content) });
                        break;
                    case BackgroundJobNotificationChatMessage job:
                    {
                        var (text, images) = ToolProjection.Notification(job, Format, prefix.WorkingDirectory);
                        var tokens = counter.CountText(job, text);
                        var child = _linked?.TakeJob(job);
                        var report = child is not null && job.IsSuccess;
                        if (report) child!.ReportTokens += tokens;
                        Add(new() { Key = $"{node.Id:N}", Cat = report ? Cat.AgentResults : Cat.Reminders, Kind = report ? ItemKind.AgentReport : ItemKind.Notice,
                            Title = report ? Tr.Of("子代理后台回报", "Background agent report") : Tr.Of("后台任务通知", "Background job"),
                            Detail = job.Label, Tag = job.ToolName, Tokens = tokens, Time = node.CreatedAt, NodeId = node.Id, Pos = i, Ok = job.IsSuccess,
                            Load = () => new(text) });
                        var index = 0;
                        foreach (var image in images)
                        {
                            var occurrence = new ChatImageOccurrence(node.Id, 0, index++);
                            if (image is not null) AddImage(occurrence, $"{node.Id:N}.i{occurrence.ImageIndex}", image, node.CreatedAt, i, null);
                        }
                        Event(EventKind.BackgroundJob, node.CreatedAt, job.Label, job.ToolName, tokens, node.Id);
                        break;
                    }
                    case ChatImageOffloadMessage offload:
                        Offload(node, offload);
                        break;
                    case FunctionCallChatMessage legacy:
                        var content = legacy.Content ?? string.Empty;
                        Add(new() { Key = $"{node.Id:N}", Cat = Cat.ToolResults, Kind = ItemKind.ToolResult, Title = Tr.Of("旧版工具记录", "Legacy tool record"),
                            Measured = content.Length > 0, Tokens = TokenCounter.Count(content), Time = node.CreatedAt, NodeId = node.Id, Pos = i,
                            Load = content.Length > 0 ? () => new(content) : null });
                        break;
                }
            }
            CloseStep(null);
            // Only the latest linked turn on this branch selects the child's path. Analyze it once,
            // even after many continuations, without changing the child's own UI selection.
            if (_linked is not null)
            {
                foreach (var child in _linked.Agents)
                {
                    token.ThrowIfCancellationRequested();
                    var selected = child.Path();
                    var info = Subagent(child.Data, selected, child.Title, child.Prompt ?? string.Empty,
                        child.ParentStep, child.ParentTurn, child.Succeeded, depth + 1);
                    // A history jump can load only the earlier parent turns. A later unloaded
                    // assistant may have continued this agent, even if its own history is cached.
                    var unknownTail = lastMissingAssistant > child.ParentPosition;
                    if (unknownTail)
                        info = info with { Partial = true, Brief = "", Report = "", Model = null, LastWindow = null, ContextLimit = null,
                            Running = false, Failed = false, Canceled = false };
                    _agents.Add(info with
                    {
                        ReportTokens = child.ReportTokens, ParentChatId = _chatId, Partial = info.Partial || child.LastTurn is null,
                        LatestAssistantId = unknownTail ? null : child.LastTurn?.SelectedNodes.LastOrDefault(n => n.MessageKind == ChatMessageKind.Assistant)?.Id,
                        BranchNodes = selected.Where(n => n.MessageKind == ChatMessageKind.Assistant).Select(n => n.Id).ToImmutableHashSet()
                    });
                }
            }
            // Runtime reminders are non-persistent. Do not retroactively assign them to older requests.
            for (var i = 0; i < prefix.Reminders.Count; i++)
            {
                var text = prefix.Reminders[i];
                Add(new Draft { Key = $"reminder.{i}", Cat = Cat.Reminders, Kind = ItemKind.RuntimeReminder,
                    Title = Tr.Of("运行时系统提醒", "Runtime reminder"), Detail = Brief(text), Pos = -1,
                    Tokens = counter.CountText(text, text), Load = () => new(text) });
            }
            return Build(data, prefix, _isLimited, revision, path.Count - 1) with { TailId = path[^1].Id };
        }

        // ---- prefix ---------------------------------------------------------------------------------------

        private void AddPrefix(PrefixContent prefix)
        {
            if (prefix.SystemPrompt is { Length: > 0 } system)
            {
                var n = 0;
                foreach (var (name, text) in SplitPrompt(system))
                {
                    var isSkills = name.Equals("skills", StringComparison.OrdinalIgnoreCase) || name.Equals("available_skills", StringComparison.OrdinalIgnoreCase);
                    var body = text;
                    Add(new() { Key = $"sys.{n++}", Cat = isSkills ? Cat.Skills : Cat.System, Kind = isSkills ? ItemKind.SkillCatalog : ItemKind.PromptSection,
                        Title = isSkills ? Tr.Of("可用技能目录", "Skill catalog") : name.Length > 0 ? name : Tr.Of("正文", "Body"), Detail = name.Length > 0 ? null : Brief(text),
                        Tokens = TokenCounter.Count(text), Pos = -1, Load = () => new(body) });
                }
            }
            else if (prefix.SystemTokens is > 0 and { } tokens)
                Add(new() { Key = "sys", Cat = Cat.System, Kind = ItemKind.PromptSection, Title = Tr.Of("系统提示词", "System prompt"),
                    Detail = Tr.Of("仅保存了计数", "Only the count was kept"), Tokens = tokens, Pos = -1 });

            if (prefix.SystemPrompt is null && prefix.SkillTokens > 0)
                Add(new() { Key = "sys.skills", Cat = Cat.Skills, Kind = ItemKind.SkillCatalog, Title = Tr.Of("可用技能目录", "Skill catalog"),
                    Detail = Tr.Of("仅保存了计数", "Only the count was kept"), Tokens = prefix.SkillTokens, Pos = -1 });

            if (prefix.Tools.Count > 0)
            {
                foreach (var tool in prefix.Tools)
                {
                    var t = tool;
                    Add(new() { Key = "tool." + tool.Name, Cat = Cat.Tools, Kind = ItemKind.ToolSchema, Title = tool.Name, Detail = Brief(tool.Description, 96),
                        Tag = ToolSource(tool.Name), Tokens = counter.Count(tool, 0, () => TokenCounter.Json(new Dictionary<string, object?>
                        { ["name"] = t.Name, ["description"] = t.Description })) + counter.CountText(tool.Schema, tool.Schema) + 3,
                        Pos = -1, Load = () => new(t.Schema, [new(Tr.Of("描述", "Description"), t.Description)]) });
                }
            }
            else if (prefix.ToolTokens is > 0 and { } tokens)
                Add(new() { Key = "tools", Cat = Cat.Tools, Kind = ItemKind.ToolSchema, Title = Tr.Of($"工具定义 ×{prefix.ToolCount ?? 0}", $"Tool schemas ×{prefix.ToolCount ?? 0}"),
                    Detail = Tr.Of("仅保存了计数", "Only the count was kept"), Tokens = tokens, Pos = -1 });
        }

        internal static string ToolSource(string name)
        {
            if (name.StartsWith(McpChatPluginSnapshot.NamespacePrefix, StringComparison.Ordinal)) return "mcp";
            return name.StartsWith("mod__", StringComparison.Ordinal) ? "mod" : "builtin";
        }

        /// <summary>Splits a prompt into top-level <c>&lt;Tag&gt;…&lt;/Tag&gt;</c> sections and the prose between them.</summary>
        internal static List<(string Name, string Text)> SplitPrompt(string prompt)
        {
            var parts = new List<(string, string)>();
            var pos = 0;
            var scan = 0;
            while (scan < prompt.Length)
            {
                var open = FindOpenTag(prompt, scan, out var name, out var afterOpen);
                if (open < 0) break;
                var close = prompt.IndexOf("</" + name + ">", afterOpen, StringComparison.Ordinal);
                if (close < 0) { scan = afterOpen; continue; }
                var end = close + name.Length + 3;
                AddProse(prompt[pos..open]);
                parts.Add((name, prompt[open..end]));
                pos = scan = end;
            }
            if (parts.Count == 0) { parts.Add((string.Empty, prompt)); return parts; }
            AddProse(prompt[Math.Min(pos, prompt.Length)..]);
            return parts;

            void AddProse(string text) { if (!string.IsNullOrWhiteSpace(text)) parts.Add((string.Empty, text.Trim())); }
        }

        private static int FindOpenTag(string s, int start, out string name, out int after)
        {
            for (var i = s.IndexOf('<', start); i >= 0 && i + 2 < s.Length; i = s.IndexOf('<', i + 1))
            {
                // Only a tag that begins its line is a section heading.
                if (i > 0 && s[i - 1] != '\n') continue;
                var j = i + 1;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] is '_' or '-')) j++;
                if (j == i + 1 || j >= s.Length || s[j] is not ('>' or ' ' or '\t')) continue;
                var end = s.IndexOf('>', j);
                if (end < 0 || s.AsSpan(j, end - j).Contains('\n') || s[end - 1] == '/') continue;
                name = s[(i + 1)..j]; after = end + 1;
                return i;
            }
            name = string.Empty; after = s.Length;
            return -1;
        }

        // ---- plumbing -------------------------------------------------------------------------------------

        private void Add(Draft d, List<Draft>? destination = null, Draft? replaces = null)
        {
            d.Turn = replaces?.Turn ?? Math.Max(0, _turn);
            if (replaces is not null)
            {
                replaces.Replacement = d;
                d.IsReplacement = true;
            }
            if (_open is null) { d.From = _request; _cur = _cur.Add(d.Cat, d.Tokens); }
            else { d.From = _request + 1; _pending = _pending.Add(d.Cat, d.Tokens); }
            if (!d.Measured) _unmeasured++;
            (destination ?? _drafts).Add(d);
            if (_prefix.MaxContextRounds >= 0 && d.Pos >= 0 && d.Kind is not (ItemKind.Summary or ItemKind.RetainedUser))
            {
                if (!_roundItems.TryGetValue(d.Turn, out var items)) _roundItems[d.Turn] = items = [];
                items.Add(d);
            }
        }

        private OpenStep EnsureStep(ChatMessageNode node, DateTimeOffset at)
        {
            if (_open is not null) return _open;
            _open = new() { Index = _request, Turn = Math.Max(0, _turn), NodeId = node.Id, Started = at, Context = _cur };
            return _open;
        }

        private void CloseStep(DateTimeOffset? finished)
        {
            if (_open is not { } step) return;
            step.Finished = finished;
            _steps.Add(step);
            _cur = _cur.Plus(_pending);
            _pending = Mix.Zero;
            _open = null;
            _request++;
        }

        private void Event(EventKind kind, DateTimeOffset at, string title, string? detail, long? delta, Guid? node) =>
            _events.Add(new(kind, at, _open?.Index ?? _request, Math.Max(0, _turn), title, detail, delta, node));

        private void SetTurnBrief(string text)
        {
            if (_turns.Count > 0 && _turns[^1].UserBrief.Length == 0) _turns[^1] = _turns[^1] with { UserBrief = Brief(text, 200) };
        }

        internal static string Brief(string? text, int max = 120)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(Math.Min(text.Length, max));
            var space = false;
            foreach (var ch in text)
            {
                if (char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(ch);
                if (sb.Length >= max) { sb.Append('…'); break; }
            }
            return sb.ToString();
        }

        // ---- user -----------------------------------------------------------------------------------------

        private void ReadUser(ChatMessageNode node, UserChatMessage user, int pos)
        {
            var steer = !node.IsTurnStart;
            if (steer && _turns.Count > 0)
            {
                _turns[^1] = _turns[^1] with { Steered = true };
                Event(EventKind.Steer, node.CreatedAt, Tr.Of("轮内追加输入", "Mid-turn input"), Brief(user.Content, 80), null, node.Id);
            }
            var attachments = user.Attachments;
            long injected = 0;
            for (var a = 0; a < attachments.Count; a++)
            {
                var d = AttachmentDraft(attachments[a], $"{node.Id:N}.a{a}", node, pos);
                Add(d);
                injected += d.Tokens;
            }
            if (attachments.Count > 0)
                Event(EventKind.Inject, node.CreatedAt, Tr.Of($"附件 ×{attachments.Count}", $"Attachments ×{attachments.Count}"), null, injected, node.Id);
            var content = user.Content;
            _users.Add((node, pos, content));
            if (user is UserStrategyChatMessage { Strategy.Body: { Length: > 0 } body })
            {
                var rendered = _prefix.RenderedStrategies?.GetValueOrDefault(node.Id);
                var injection = rendered ?? (content.Length == 0 ? body : body + Environment.NewLine + "<UserRequestStart>" + Environment.NewLine);
                Add(new() { Key = $"{node.Id:N}.strategy", Cat = Cat.Injected, Kind = ItemKind.Strategy, Title = Tr.Of("策略注入", "Strategy instructions"),
                    Detail = rendered is null ? Tr.Of("模板占位符尚未展开", "Template placeholders have not been resolved") : Brief(injection),
                    Tokens = TokenCounter.Count(injection), Measured = rendered is not null, Time = node.CreatedAt, NodeId = node.Id, Pos = pos,
                    Load = () => new(injection) });
            }
            if (content.Length > 0)
            {
                Add(new() { Key = $"{node.Id:N}", Cat = Cat.User, Kind = ItemKind.UserText, Title = steer ? Tr.Of("追加输入", "Steered input") : Tr.Of("用户消息", "User message"),
                    Detail = Brief(content), Tokens = counter.CountText(user, content), Time = node.CreatedAt, NodeId = node.Id, Pos = pos, Load = () => new(content) });
                if (!steer) SetTurnBrief(content);
            }
        }

        private static Draft AttachmentDraft(ChatAttachment attachment, string key, ChatMessageNode node, int pos)
        {
            var title = attachment switch
            {
                TextSelectionAttachment => Tr.Of("选中文本", "Text selection"),
                VisualElementAttachment => Tr.Of("界面元素", "Visual element"),
                TextAttachment => Tr.Of("文本附件", "Text attachment"),
                ModAttachment mod => Tr.Of("模组附件 · ", "Mod attachment · ") + Brief(mod.TypeId, 80),
                FileAttachment file => Path.GetFileName(file.FilePath.Replace('\\', '/')),
                _ => Tr.Of("附件", "Attachment")
            };
            var text = string.Empty;
            try { text = PromptProjection.Attachment(attachment); }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { }
            var isReference = attachment is FileAttachment { IsImage: true };
            var isMod = attachment is ModAttachment;
            return new Draft
            {
                Key = key, Cat = Cat.Attachments, Kind = isReference ? ItemKind.ImageReference : isMod ? ItemKind.ModAttachment : ItemKind.Attachment,
                Title = title, Detail = isMod ? (text.Length == 0 ? Tr.Of("没有备用文本，未计入估算", "No fallback text, excluded from estimate")
                    : Tr.Of("按备用文本估算", "Estimated from fallback text")) : isReference ? Tr.Of("文件引用，未附带像素", "File reference only") : Brief(text, 96),
                Tag = (attachment as FileAttachment)?.MimeType, Tokens = TokenCounter.Count(text), Measured = !isMod && text.Length > 0,
                Time = node.CreatedAt, NodeId = node.Id, Pos = pos, Load = text.Length > 0 ? () => new(text) : null
            };
        }

        // ---- assistant ------------------------------------------------------------------------------------

        private void ReadAssistant(ChatMessageNode node, AssistantChatMessage message, int pos, int depth)
        {
            var spans = message.Items;
            var cursor = message.CreatedAt;
            double accounted = 0;
            for (var s = 0; s < spans.Count; s++)
            {
                var span = spans[s];
                var key = $"{node.Id:N}.{s}";
                double Length() => span.FinishedAt is { } f && f > span.CreatedAt ? (f - span.CreatedAt).TotalSeconds : 0;
                switch (span)
                {
                    case AssistantChatMessageReasoningSpan reasoning:
                    {
                        var step = Begin(span.CreatedAt);
                        var projection = ReasoningProjection.Read(reasoning, Format, _prefix.Model);
                        var buffer = reasoning.ReasoningMarkdownBuilder;
                        var tokens = projection.IsReadable ? counter.Count(buffer) : 0;
                        step.Reasoning += tokens;
                        if (projection.IsReplayable)
                        {
                            Add(new Draft
                            {
                                Key = key, Cat = Cat.Reasoning, Kind = ItemKind.Thinking,
                                Title = projection.IsProtected ? Tr.Of("受保护的推理", "Protected reasoning") : Tr.Of("思考", "Thinking"),
                                Detail = projection.IsReadable ? Brief(buffer.GetPrefix(160)) : Tr.Of("仅有保护数据，无法直接分词", "No tokenizable text"),
                                Tokens = tokens, Measured = !projection.IsProtected, IsProtected = projection.IsProtected,
                                OutputOf = step.Index, Time = span.CreatedAt, NodeId = node.Id, Pos = pos,
                                Load = projection.IsReadable ? () => new(buffer.CaptureSnapshot().Text) : null
                            });
                        }
                        else if (projection.IsReadable || projection.IsProtected) _omittedReasoning++;
                        _thinking += Length(); accounted += Length();
                        break;
                    }
                    case AssistantChatMessageTextSpan text:
                    {
                        var buffer = text.ContentMarkdownBuilder;
                        if (buffer.Length == 0) break;
                        var step = Begin(span.CreatedAt);
                        var tokens = counter.Count(buffer);
                        step.Answer += tokens;
                        var brief = Brief(buffer.GetPrefix(200));
                        step.Response.Add(brief);
                        Add(new() { Key = key, Cat = Cat.Answer, Kind = ItemKind.Answer, Title = Tr.Of("回复", "Answer"), Detail = brief, Tokens = tokens,
                            OutputOf = step.Index, Time = span.CreatedAt, NodeId = node.Id, Pos = pos, Load = () => new(buffer.CaptureSnapshot().Text) });
                        _answering += Length(); accounted += Length();
                        break;
                    }
                    case AssistantChatMessageImageSpan { ImageOutput: { } image }:
                    {
                        var step = Begin(span.CreatedAt);
                        AddImage(new(node.Id, s, 0), key, new(Tr.Of("生成的图像", "Generated image"), image, null), span.CreatedAt, pos, step.Index);
                        break;
                    }
                    case AssistantChatMessageVisualContextResetSpan reset:
                        Add(new() { Key = key, Cat = Cat.Reminders, Kind = ItemKind.Notice, Title = Tr.Of("视觉上下文重置", "Visual context reset"),
                            Tokens = counter.CountText(reset.Message, reset.Message.Content), Time = span.CreatedAt, NodeId = node.Id, Pos = pos,
                            Load = () => new(reset.Message.Content) });
                        break;
                    case AssistantChatMessageFunctionCallSpan { Items.Count: > 0 } calls:
                    {
                        var step = Begin(span.CreatedAt);
                        var groups = calls.Items;
                        DateTimeOffset? first = null, last = null;
                        var busy = false;
                        var batch = new ToolSpan();
                        for (var g = 0; g < groups.Count; g++)
                        {
                            var group = groups[g];
                            if (group.Calls.IsDefaultOrEmpty) continue;
                            ReadCalls(node, group, $"{key}.{g}", pos, step, depth, s, batch);
                            first = first is null || group.CreatedAt < first ? group.CreatedAt : first;
                            if (group.IsBusy) busy = true;
                            else last = last is null || group.FinishedAt > last ? group.FinishedAt : last;
                        }
                        // The wire order is one assistant message with every call, one tool message
                        // with every result, then a single optional user message with extra attachments.
                        _drafts.AddRange(batch.Results);
                        if (batch.Extras.Count > 0)
                        {
                            Frame("start", "<ExtraToolCallResultAttachments>");
                            _drafts.AddRange(batch.Extras);
                            Frame("end", "</ExtraToolCallResultAttachments>");
                        }
                        void Frame(string part, string text) => Add(new Draft
                        {
                            Key = $"{key}.frame.{part}", Cat = Cat.Attachments, Kind = ItemKind.AttachmentFrame,
                            Title = Tr.Of("工具附件标记", "Tool attachment wrapper"), Tokens = TokenCounter.Count(text),
                            Time = last ?? span.CreatedAt, NodeId = node.Id, Pos = pos, Load = () => new(text)
                        });
                        if (first is { } start)
                        {
                            var args = Math.Clamp((start - span.CreatedAt).TotalSeconds, 0, 3600);
                            _toolArgs += args; accounted += args;
                            if (!busy && last is { } end && end > start)
                            {
                                var run = (end - start).TotalSeconds;
                                step.ToolSeconds += run; _toolRuns += run; accounted += run;
                            }
                        }
                        var finished = busy ? null : last ?? span.FinishedAt;
                        CloseStep(finished);
                        if (finished is { } done) cursor = done;
                        break;
                    }
                }
            }
            // Stopping a response belongs to its last open span, never to the next turn. An
            // interruption after a completed tool batch may have no generated span at all.
            var interruptedStep = _open?.Index;
            var completed = !message.IsBusy && message.FinishedAt > message.CreatedAt;
            CloseStep(completed ? message.FinishedAt : null);
            if (completed) _other += Math.Max(0, (message.FinishedAt - message.CreatedAt).TotalSeconds - accounted);
            if (message.IsCanceled || message.ErrorMessageKey is not null || message.Error is not null)
            {
                var kind = message.IsCanceled ? EventKind.Canceled : EventKind.Error;
                var title = message.IsCanceled ? Tr.Of("回复已停止", "Reply stopped") : Tr.Of("回复出错", "Reply failed");
                _events.Add(new(kind, completed ? message.FinishedAt : node.CreatedAt, interruptedStep ?? _request, Math.Max(0, _turn),
                    title, message.Error?.GetType().Name, null, node.Id));
            }

            OpenStep Begin(DateTimeOffset at)
            {
                if (_open is null)
                {
                    var wait = Math.Clamp((at - cursor).TotalSeconds, 0, 1800);
                    _waiting += wait; accounted += wait;
                }
                return EnsureStep(node, at < cursor ? at : cursor);
            }
        }

        private void ReadCalls(ChatMessageNode node, FunctionCallChatMessage group, string key, int pos, OpenStep step, int depth, int spanIndex, ToolSpan batch)
        {
            var calls = group.Calls;
            var results = group.Results;
            var blocks = Flatten(group.DisplayBlocks).ToArray();
            var subagents = blocks.OfType<ChatPluginSubagentDisplayBlock>().ToArray();
            var subagentIndex = 0;
            var share = group.IsBusy ? 0 : group.ElapsedSeconds / Math.Max(1, calls.Length);
            for (var c = 0; c < calls.Length; c++)
            {
                var call = calls[c];
                var name = string.IsNullOrWhiteSpace(call.FunctionName) ? call.PluginName ?? Tr.Of("工具调用", "Tool call") : call.FunctionName;
                var args = call.Arguments;
                var argTokens = counter.Count(call, 0, () => name + TokenCounter.Json(args)) + 6;
                var result = call.Id is { Length: > 0 } id ? results.FirstOrDefault(r => r.CallId == id) : null;
                // Very old records have no IDs. A unique name pair is still unambiguous.
                if (result is null && calls.Length == 1 && results.Length == 1 &&
                    (string.IsNullOrEmpty(call.Id) || string.IsNullOrEmpty(results[0].CallId)) &&
                    (results[0].FunctionName is null || results[0].FunctionName == name)) result = results[0];
                var failed = group.ErrorMessageKey is not null && calls.Length == 1 ||
                    result?.Result is ToolContentResult { IsError: true } or ChatFunctionResult { Value: ToolContentResult { IsError: true } };
                bool? ok = result is null ? group.IsBusy ? null : false : !failed;
                var brief = ToolBrief(name, args);
                step.Calls += argTokens; step.Tools++;
                step.Response.Add(brief.Length > 0 ? $"{name}  {brief}" : name);
                var callKey = $"{key}.c{c}";
                Add(new() { Key = callKey, Cat = Cat.ToolCalls, Kind = ItemKind.ToolCall, Title = name, Detail = brief, Tag = call.PluginName, Tokens = argTokens,
                    OutputOf = step.Index, Time = group.CreatedAt, NodeId = node.Id, Pos = pos, Ok = ok, Load = () => new(TokenCounter.Json(args), Fields(args)) });

                var resultTokens = 0;
                var resultKey = $"{key}.r{c}";
                var plugin = string.IsNullOrWhiteSpace(call.PluginName) ? result?.PluginName : call.PluginName;
                var mcp = ReferenceCollector.IsMcp(plugin, name);
                var skillPath = !mcp && name == "read_file" && ok == true && result?.Result is not null &&
                    plugin?.StartsWith("mod.", StringComparison.Ordinal) != true && !ReferenceCollector.WasSkipped(result)
                    ? ReferenceCollector.SkillPath(Arg(args, "path"), blocks, calls.Length == 1) : null;
                var skill = skillPath is not null;
                var invocation = plugin == "builtin.essential" && name == "manage_subagent" && calls.Length == 1
                    ? _linked?.Track(Arg(args, "action"), Arg(args, "agentId"), Arg(args, "prompt"), blocks, result, step.Index, step.Turn, pos, ok)
                    : null;
                var isReport = invocation?.Report == true || !mcp && name == "run_subagent" && ok == true;
                if (result is not null)
                {
                    var record = result;
                    var format = Format;
                    var directory = _prefix.WorkingDirectory;
                    var stamp = HashCode.Combine(format.AcceptsImages, format.SupportsResultBlocks, directory);
                    // Synced result files can acquire a local path without replacing their record.
                    foreach (var file in record.Files) stamp = HashCode.Combine(stamp, file.Attachment.FilePath);
                    string Project() => ToolProjection.Text(record, format, directory);
                    resultTokens = counter.Count(record, stamp, Project) + 4;
                    Add(new() { Key = resultKey, Cat = skill ? Cat.Skills : isReport ? Cat.AgentResults : Cat.ToolResults,
                        Kind = skill ? ItemKind.SkillLoad : isReport ? ItemKind.AgentReport : ItemKind.ToolResult, Title = name, Detail = brief,
                        Tag = call.PluginName, Tokens = resultTokens, Time = group.IsBusy ? group.CreatedAt : group.FinishedAt, NodeId = node.Id, Pos = pos, Ok = ok,
                        Load = () => new(Project(), Fields(args)) }, batch.Results);
                    if (record.Result is ChatAttachment extra and not FileAttachment)
                    {
                        Add(AttachmentDraft(extra, resultKey + ".extra", node, pos), batch.Extras);
                    }
                    foreach (var image in ToolProjection.Images(record, format))
                    {
                        var occurrence = new ChatImageOccurrence(node.Id, spanIndex, batch.ImageIndex++);
                        if (image is null) continue;
                        AddImage(occurrence, $"{resultKey}.i{occurrence.ImageIndex}", image, group.FinishedAt, pos, null,
                            image.Inline ? batch.Results : batch.Extras);
                    }
                }
                else if (!group.IsBusy)
                {
                    // The host synthesizes an error result for a call that never returned.
                    resultTokens = TokenCounter.Count(PromptProjection.MissingResult(call.Id)) + 4;
                    Add(new() { Key = resultKey, Cat = Cat.ToolResults, Kind = ItemKind.ToolResult, Title = name, Detail = Tr.Of("没有返回结果", "No result returned"),
                        Tokens = resultTokens, Time = group.FinishedAt, NodeId = node.Id, Pos = pos, Ok = false }, batch.Results);
                }

                var toolId = $"{call.PluginName}\0{name}";
                var stat = _tools.GetValueOrDefault(toolId) ?? new ToolStat(name, call.PluginName, 0, 0, 0, 0, 0, group.CreatedAt);
                _tools[toolId] = stat with { Calls = stat.Calls + 1, Failures = stat.Failures + (ok == false ? 1 : 0), ResultTokens = stat.ResultTokens + resultTokens,
                    ArgTokens = stat.ArgTokens + argTokens, Seconds = stat.Seconds + share, Latest = group.CreatedAt > stat.Latest ? group.CreatedAt : stat.Latest };

                if (mcp)
                {
                    if (!ReferenceCollector.WasSkipped(result)) _references.RecordMcp(plugin, name, group, step.Index, ok);
                    continue;
                }
                if (invocation is { } linked)
                {
                    if (linked.Report) linked.Child.ReportTokens += resultTokens;
                    Event(EventKind.Subagent, group.CreatedAt, linked.Child.Title, linked.Action, resultTokens, node.Id);
                }
                ChatData? child = null;
                if (name == "run_subagent" && subagentIndex < subagents.Length) child = subagents[subagentIndex++].ChatData;
                Activity(name, args, group, blocks, step, ok, resultTokens, resultKey, skillPath, child, depth);
            }
        }

        private static IEnumerable<ChatPluginDisplayBlock> Flatten(IEnumerable<ChatPluginDisplayBlock> blocks)
        {
            foreach (var block in blocks)
            {
                yield return block;
                if (block is ChatPluginContainerDisplayBlock container)
                    foreach (var child in Flatten(container.Children)) yield return child;
            }
        }

        internal static string? Arg(IReadOnlyDictionary<string, object?>? args, string name) =>
            args is not null && args.TryGetValue(name, out var value) ? value switch
            {
                string s => s,
                JsonElement { ValueKind: JsonValueKind.String } e => e.GetString(),
                JsonElement { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null } => null,
                JsonElement e => e.GetRawText(),
                null => null,
                _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)
            } : null;

        internal static IReadOnlyList<string> ArgList(IReadOnlyDictionary<string, object?>? args, string name)
        {
            if (args is null || !args.TryGetValue(name, out var value) || value is null) return [];
            if (value is string single) return [single];
            if (value is JsonElement { ValueKind: JsonValueKind.Array } array)
                return array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray();
            if (value is JsonElement { ValueKind: JsonValueKind.String } text) return [text.GetString()!];
            if (value is System.Collections.IEnumerable list) return list.Cast<object?>().Select(o => o?.ToString()).OfType<string>().ToArray();
            return [];
        }

        private static List<KeyValuePair<string, string>>? Fields(IReadOnlyDictionary<string, object?>? args)
        {
            if (args is null || args.Count == 0) return null;
            var list = new List<KeyValuePair<string, string>>(args.Count);
            foreach (var key in args.Keys) list.Add(new(key, Arg(args, key) ?? "null"));
            return list;
        }

        internal static string ToolBrief(string name, IReadOnlyDictionary<string, object?>? args)
        {
            string? text = name switch
            {
                "execute_in_terminal" => Arg(args, "description") ?? Arg(args, "command"),
                "read_file" or "get_file_info" or "search_files" => Arg(args, "path"),
                "search_file_content" => $"{Arg(args, "pattern")} @ {Arg(args, "path")}",
                "apply_patch" => string.Join(", ", PatchFiles(Arg(args, "patch")).Select(f => Path.GetFileName(f.Path)).Take(3)),
                "web_search" => Arg(args, "query"),
                "web_extract" => ArgList(args, "urls").FirstOrDefault(),
                "view_image" => ArgList(args, "paths").FirstOrDefault(),
                "run_subagent" => Arg(args, "title"),
                "manage_subagent" => Arg(args, "title") ?? Arg(args, "action"),
                _ => Arg(args, "description") ?? Arg(args, "title") ?? Arg(args, "query") ?? Arg(args, "path") ?? Arg(args, "action")
            };
            if (string.IsNullOrWhiteSpace(text) && args is not null)
                text = args.Keys.Select(k => Arg(args, k)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            return Brief(text, 110);
        }

        private Draft? AddCaption(PromptImage source, string key, Guid nodeId, DateTimeOffset at, int position, bool offloaded,
            List<Draft>? destination = null, Draft? replaces = null)
        {
            var accepted = Format.AcceptsImages != false;
            var caption = source.Caption(accepted, offloaded);
            if (string.IsNullOrEmpty(caption)) return null;
            var kind = offloaded || !accepted || source.Missing ? ItemKind.ImageReference : ItemKind.ImageCaption;
            var detail = offloaded ? Tr.Of("已卸载，保留省略说明", "Offloaded, with omission notice") :
                source.Missing ? Tr.Of("本机没有图像文件", "Image unavailable locally") :
                !accepted ? Tr.Of("模型不接收图像", "Text-only model") : Tr.Of("图像说明", "Image caption");
            var item = new Draft { Key = key, Cat = Cat.Attachments, Kind = kind, Title = source.Name, Detail = detail,
                Tokens = TokenCounter.Count(caption), Time = at, NodeId = nodeId, Pos = position, Load = () => new(caption) };
            Add(item, destination, replaces);
            return item;
        }

        private void AddImage(ChatImageOccurrence occurrence, string key, PromptImage source, DateTimeOffset at, int position, int? outputOf,
            List<Draft>? destination = null)
        {
            var caption = AddCaption(source, key + ".caption", occurrence.NodeId, at, position, false, destination);
            if (Format.AcceptsImages == false || source.Missing) return;
            var price = _prefix.EstimateImages ? ImageEstimate.Tokens(_prefix.Model, source.Preview?.Width, source.Preview?.Height) : null;
            var item = new Draft
            {
                Key = key, Cat = Cat.Media, Kind = ItemKind.Image, Title = source.Name, Detail = source.Detail,
                Tokens = price ?? 0, Measured = price.HasValue, OutputOf = outputOf, Time = at,
                NodeId = occurrence.NodeId, Pos = position
            };
            Add(item, destination);
            _imagesByPosition[occurrence] = new(source, item, caption);
            _images++;
        }

        private void Offload(ChatMessageNode node, ChatImageOffloadMessage offload)
        {
            var before = _cur.Total;
            foreach (var occurrence in offload.Images)
            {
                if (!_imagesByPosition.Remove(occurrence, out var items) || items.Image.To != ContextItem.Open) continue;
                CloseItem(items.Image);
                if (items.Caption is { To: ContextItem.Open } caption) CloseItem(caption);
                _offloadedImages++;
                AddCaption(items.Source, items.Image.Key + ".omitted", occurrence.NodeId, node.CreatedAt, items.Image.Pos, true, replaces: items.Image);
            }
            Event(EventKind.Prune, node.CreatedAt, Tr.Of($"卸载 {offload.Images.Count} 张图像以适配请求", $"Offloaded {offload.Images.Count} images to fit the request"),
                null, before != _cur.Total ? _cur.Total - before : null, node.Id);
        }

        // ---- activity -------------------------------------------------------------------------------------

        private void Activity(string name, IReadOnlyDictionary<string, object?>? args, FunctionCallChatMessage group, ChatPluginDisplayBlock[] blocks,
            OpenStep step, bool? ok, int resultTokens, string resultKey, string? skillPath, ChatData? child, int depth)
        {
            var at = group.CreatedAt;
            void File(string? path, FileUse use, int added = 0, int removed = 0)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                if (!_files.TryGetValue(path, out var ops)) _files[path] = ops = [];
                ops.Add(new(use, name, step.Index, step.Turn, at, ok, added, removed, resultKey));
            }
            switch (name)
            {
                case "read_file":
                    File(Arg(args, "path"), FileUse.Read);
                    if (skillPath is not null) Event(EventKind.SkillLoad, at, SkillName(skillPath), skillPath, resultTokens, null);
                    break;
                case "get_file_info": File(Arg(args, "path"), FileUse.Read); break;
                case "view_image": foreach (var p in ArgList(args, "paths")) File(p, FileUse.Image); break;
                case "search_files": File(Arg(args, "path"), FileUse.Search); break;
                case "search_file_content":
                    File(Arg(args, "path"), FileUse.Search);
                    foreach (var refs in blocks.OfType<ChatPluginFileReferencesDisplayBlock>())
                    foreach (var r in refs.References)
                        if (!r.IsDirectory && r.FullPath != Arg(args, "path")) File(r.FullPath, FileUse.Search);
                    break;
                case "apply_patch":
                {
                    var files = PatchFiles(Arg(args, "patch"));
                    if (files.Count == 0)
                        foreach (var diff in blocks.OfType<ChatPluginFileDifferenceDisplayBlock>()) File(diff.FilePath, FileUse.Write, diff.AddedLineCount, diff.RemovedLineCount);
                    foreach (var f in files) File(f.Path, FileUse.Write, f.Added, f.Removed);
                    break;
                }
                case "execute_in_terminal":
                {
                    var command = Arg(args, "command") ?? string.Empty;
                    var terminal = blocks.OfType<ChatPluginTerminalDisplayBlock>().FirstOrDefault(b => b.Command == command)
                        ?? blocks.OfType<ChatPluginTerminalDisplayBlock>().FirstOrDefault();
                    double? seconds = terminal?.FinishedAt is { } f ? Math.Max(0, (f - terminal.CreatedAt).TotalSeconds) : group.IsBusy ? null : group.ElapsedSeconds;
                    var exit = terminal?.ExitCode;
                    if (ok == true && !group.IsBusy && group.Calls.Length == 1 &&
                        ReferenceCollector.TerminalSkill(command, terminal) is { } read)
                    {
                        // The terminal envelope stays in ToolResults. Do not assign the entire transcript to the skill.
                        File(read.Path, FileUse.Read);
                        _events.Add(new(EventKind.SkillLoad, at, step.Index, step.Turn, SkillName(read.Path), read.Path, null, null, read.Reader));
                    }
                    _commands.Add(new(command, Arg(args, "description"), name, step.Index, step.Turn, at, seconds, exit,
                        exit is { } code ? code == 0 && ok != false : ok, group.IsBusy && terminal?.FinishedAt is null, ProgramNames.Read(command), resultKey));
                    break;
                }
                case "execute_applescript":
                    _commands.Add(new(Arg(args, "script") ?? string.Empty, Arg(args, "description"), name, step.Index, step.Turn, at,
                        group.IsBusy ? null : group.ElapsedSeconds, null, ok, group.IsBusy, ["osascript"], resultKey));
                    break;
                case "officecli":
                    _commands.Add(new("officecli " + Arg(args, "commandLine"), null, name, step.Index, step.Turn, at,
                        group.IsBusy ? null : group.ElapsedSeconds, null, ok, group.IsBusy, ["officecli"], resultKey));
                    break;
                case "web_search": _web.Add(new(true, Arg(args, "query") ?? string.Empty, step.Index, step.Turn, at, ok, resultTokens)); break;
                case "web_extract":
                {
                    var urls = ArgList(args, "urls");
                    foreach (var url in urls) _web.Add(new(false, url, step.Index, step.Turn, at, ok, resultTokens / Math.Max(1, urls.Count)));
                    break;
                }
                case "run_subagent" when child is not null && depth < MaxDepth:
                {
                    var info = Subagent(child, child.SelectedNodes, Arg(args, "title") ?? string.Empty,
                        Arg(args, "prompt") ?? string.Empty, step.Index, step.Turn, ok, depth + 1);
                    _agents.Add(info with { ReportTokens = resultTokens, ParentChatId = _chatId });
                    Event(EventKind.Subagent, at, info.Title, Tr.Of($"{info.Steps} 步，{info.Tools} 次工具", $"{info.Steps} steps, {info.Tools} tools"), resultTokens, null);
                    break;
                }
            }
        }

        private static string SkillName(string path)
        {
            var dir = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
            return dir.Length > 0 && dir is not ("." or "..") ? dir : Path.GetFileName(path);
        }

        private AgentInfo Subagent(ChatData child, IReadOnlyList<ChatMessageNode> path, string title, string prompt,
            int parentStep, int parentTurn, bool? ok, int depth)
        {
            // The live measurement follows the execution path; a historical sibling must not inherit it.
            var usage = path.Count > 1 && child.SelectedNodes[^1] == path[^1] ? usageOf?.Invoke(child) : null;
            var inner = new Run(counter, usageOf, token).Execute(child, PrefixContent.None with
            {
                Model = usage?.ModelId, ContextLimit = usage?.ContextLimit ?? 0,
                EstimateImages = _prefix.EstimateImages, WorkingDirectory = _prefix.WorkingDirectory
            }, depth, path);
            _agents.AddRange(inner.Agents.Select(descendant => descendant with { ParentStep = parentStep, ParentTurn = parentTurn }));
            long input = 0, cached = 0, cacheInput = 0, output = 0, reasoning = 0;
            DateTimeOffset started = child.Metadata.DateCreated; DateTimeOffset? finished = null;
            var running = false; var failed = ok == false; var canceled = false;
            var activeSeconds = 0d;
            AssistantChatMessage? latest = null;
            foreach (var node in path)
            {
                if (node.IsTurnStart) latest = null;
                if (node.MessageKind != ChatMessageKind.Assistant) continue;
                latest = node.IsMessageLoaded ? node.Message as AssistantChatMessage : null;
                if (latest is not { } a) continue;
                activeSeconds += Math.Max(0, ((a.IsBusy ? DateTimeOffset.UtcNow : a.FinishedAt) - a.CreatedAt).TotalSeconds);
                var u = a.UsageDetails;
                input += u.InputTokenCount; output += u.OutputTokenCount; reasoning += Math.Min(u.OutputTokenCount, u.ReasoningTokenCount);
                if (u.CachedInputHitRate.HasValue) { cached += Math.Min(u.InputTokenCount, u.CachedInputTokenCount); cacheInput += u.InputTokenCount; }
            }
            if (latest is not null)
            {
                running = latest.IsBusy;
                canceled = latest.IsCanceled;
                if (latest.FinishedAt > started) finished = latest.FinishedAt;
                failed |= latest.ErrorMessageKey is not null || latest.Error is not null;
            }
            return new(child.Metadata.Id, title.Length > 0 ? title : child.Metadata.Topic ?? Tr.Of("子代理", "Subagent"), parentStep, parentTurn, started,
                running ? null : finished, running, failed && !running, inner.Current, inner.Steps.Length, inner.ToolCalls, input, cached, output, reasoning,
                usage?.ModelId, Brief(prompt, 240), Brief(latest?.ToString(), 600), depth)
            {
                Turns = inner.Turns.Length, Partial = inner.Coverage.Unloaded > 0, Canceled = canceled,
                ActiveSeconds = inner.Turns.Length > 1 ? activeSeconds : null,
                ContextLimit = usage?.ContextLimit, LastWindow = usage?.TotalTokenCount is > 0 ? usage.TotalTokenCount : null,
                CacheRatio = cacheInput > 0 ? (double)cached / cacheInput : null
            };
        }

        internal sealed record PatchFile(string Path, int Added, int Removed);

        /// <summary>Reads file operations and line counts from the host patch grammar.</summary>
        internal static List<PatchFile> PatchFiles(string? patch)
        {
            var files = new List<PatchFile>();
            if (string.IsNullOrEmpty(patch)) return files;
            string? path = null; int added = 0, removed = 0;
            foreach (var raw in patch.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.StartsWith("*** ", StringComparison.Ordinal))
                {
                    var head = line.AsSpan(4);
                    string? next = null;
                    foreach (var op in (ReadOnlySpan<string>)["Add File: ", "Update File: ", "Delete File: "])
                        if (head.StartsWith(op, StringComparison.Ordinal)) next = head[op.Length..].Trim().ToString();
                    if (next is not null) { Flush(); path = next; }
                    else if (head.StartsWith("Move to: ", StringComparison.Ordinal) && path is not null) path = head[9..].Trim().ToString();
                    else if (head.StartsWith("End Patch", StringComparison.Ordinal)) Flush();
                    continue;
                }
                if (path is null || line.StartsWith("@@", StringComparison.Ordinal)) continue;
                if (line.StartsWith('+')) added++; else if (line.StartsWith('-')) removed++;
            }
            Flush();
            return files;

            void Flush()
            {
                if (path is not null) files.Add(new(path, added, removed));
                path = null; added = removed = 0;
            }
        }

        // ---- compaction -----------------------------------------------------------------------------------

        private void ReadCompression(ChatMessageNode node, ContextCompressionChatMessage compression, int pos, IReadOnlyList<ChatMessageNode> path, int contextLimit)
        {
            if (!compression.HasSummary)
            {
                if (compression.ErrorMessageKey is not null)
                    Event(EventKind.CompactionFailed, compression.FinishedAt ?? node.CreatedAt, Tr.Of("上下文压缩失败", "Compaction failed"), Trigger(compression.Trigger), null, node.Id);
                return;
            }
            var anchor = -1;
            if (compression.CoveredThroughNodeId != Guid.Empty)
            {
                for (var i = 0; i < path.Count; i++) if (path[i].Id == compression.CoveredThroughNodeId) { anchor = i; break; }
                if (anchor < 0 || anchor >= pos) return; // The host ignores a summary whose anchor is not on this branch.
            }
            _hasSummary = true;
            var budget = contextLimit > 0 ? Math.Min(RetainedUserTokens, contextLimit / 10) : 0;
            var beforeTokens = _cur.Total;
            foreach (var draft in _drafts)
            {
                if (draft.Pos < 0 || draft.To != ContextItem.Open) continue;
                if (draft.Pos <= anchor || draft.Kind is ItemKind.Summary or ItemKind.RetainedUser) CloseItem(draft);
            }
            // Retention is rebuilt from original user messages at every checkpoint. Attachments and
            // action messages are excluded, even when the previous checkpoint retained their turn.
            var kept = new Stack<Draft>();
            for (var i = _users.Count - 1; i >= 0 && budget > 0; i--)
            {
                var (user, position, source) = _users[i];
                if (position > anchor || source.Length == 0) continue;
                var count = TokenHelper.EstimateTokenCount(source);
                var body = count <= budget ? source : TokenHelper.Omit(source, budget, "[... older content omitted from retained user message ...]");
                budget = Math.Max(0, budget - count);
                if (string.IsNullOrWhiteSpace(body)) continue;
                kept.Push(new Draft { Key = $"{node.Id:N}.kept.{user.Id:N}", Cat = Cat.User, Kind = ItemKind.RetainedUser,
                    Title = Tr.Of("压缩后保留的输入", "Retained input"), Detail = Brief(body), Tokens = TokenCounter.Count(body),
                    Time = user.CreatedAt, NodeId = user.Id, Pos = position, Load = () => new(body) });
            }
            foreach (var item in kept) Add(item);
            var text = compression.ToString();
            var tokens = counter.CountText(compression, text);
            Add(new() { Key = $"{node.Id:N}", Cat = Cat.Summary, Kind = ItemKind.Summary, Title = Tr.Of("对话摘要", "Conversation summary"), Detail = Brief(compression.Summary, 110),
                Tokens = tokens, Time = compression.FinishedAt ?? node.CreatedAt, NodeId = node.Id, Pos = pos, Load = () => new(text) });
            var before = compression.ReportedTotalTokensBefore is > 0 and { } b ? Tr.Of($"压缩前 {b:N0} 词元", $"{b:N0} tokens before") : null;
            Event(EventKind.Compaction, compression.FinishedAt ?? node.CreatedAt, Trigger(compression.Trigger), before, _cur.Total - beforeTokens, node.Id);
        }

        private static string Trigger(ContextCompressionTrigger trigger) => trigger switch
        {
            ContextCompressionTrigger.Manual => Tr.Of("手动压缩", "Manual compaction"),
            ContextCompressionTrigger.Automatic => Tr.Of("自动压缩", "Automatic compaction"),
            _ => Tr.Of("超长恢复压缩", "Recovery compaction")
        };

        private void CloseItem(Draft draft)
        {
            draft.To = _request;
            _cur = _cur.Add(draft.Cat, -draft.Tokens);
        }

        private void ApplyRoundLimit(int rounds)
        {
            if (rounds < 0 || !_roundItems.Remove(_turn - rounds - 1, out var expired)) return;
            foreach (var draft in expired)
            {
                if (draft.To != ContextItem.Open) continue;
                CloseItem(draft);
                _isLimited = true;
            }
        }

        // ---- result ---------------------------------------------------------------------------------------

        // A summary precedes its retained suffix, even if the checkpoint was written later.
        // Replacement captions occupy the original pixel slot, not the end of a later turn.
        private IEnumerable<Draft> PromptOrder()
        {
            if (!_hasSummary && _offloadedImages == 0) return _drafts;
            return Ordered();

            IEnumerable<Draft> Ordered()
            {
                if (_hasSummary)
                {
                    foreach (var d in _drafts)
                        if (d.Pos < 0 && d.Kind != ItemKind.RuntimeReminder) yield return d;
                    foreach (var d in _drafts)
                        if (d.Kind is ItemKind.RetainedUser or ItemKind.Summary) yield return d;
                }
                foreach (var d in _drafts)
                {
                    if (d.IsReplacement || _hasSummary && (d.Pos < 0 && d.Kind != ItemKind.RuntimeReminder ||
                        d.Kind is ItemKind.RetainedUser or ItemKind.Summary)) continue;
                    yield return d;
                    if (d.Replacement is not null) yield return d.Replacement;
                }
            }
        }

        private SessionAnalysis Build(ChatData data, PrefixContent prefix, bool limited, long revision, int nodeCount)
        {
            var items = PromptOrder().Select(d => new ContextItem(d.Key, d.Cat, d.Kind, d.Title, d.Detail, d.Tokens, d.Measured, d.From, d.To, d.OutputOf, d.Turn,
                d.Time, d.NodeId, d.Ok, d.Load) { Tag = d.Tag, IsProtected = d.IsProtected }).ToImmutableArray();
            var inputs = items.Where(i => i.OutputOf is null && i.NodeId is not null).ToLookup(i => i.From);
            var flags = _events.Where(e => e.Kind is not (EventKind.Canceled or EventKind.Error) ||
                e.Step < _steps.Count && _steps[e.Step].NodeId == e.NodeId).ToLookup(e => e.Step, e => e.Kind);
            var steps = ImmutableArray.CreateBuilder<StepInfo>(_steps.Count);
            var previous = Mix.Zero;
            for (var i = 0; i < _steps.Count; i++)
            {
                var s = _steps[i];
                var entering = inputs[s.Index].Select(x => x.Title).Distinct().ToArray();
                var inBrief = entering.Length == 0 ? string.Empty : string.Join(Tr.Of("、", ", "), entering.Take(3)) + (entering.Length > 3 ? $" +{entering.Length - 3}" : string.Empty);
                var response = s.Response.Count == 0 ? string.Empty : s.Response[0] + (s.Response.Count > 1 ? $" +{s.Response.Count - 1}" : string.Empty);
                var inTurn = i - (_turns.Count > s.Turn ? _turns[s.Turn].FirstStep : 0);
                steps.Add(new(s.Index, s.Turn, inTurn, s.NodeId, s.Started, s.Finished, s.Context, s.Context.Minus(previous), s.Reasoning, s.Answer, s.Calls,
                    s.Tools, s.ToolSeconds, inBrief, response, [.. flags[s.Index].Distinct()]));
                previous = s.Context;
            }
            var turns = _turns.Select((t, i) => t with { StepCount = (i + 1 < _turns.Count ? _turns[i + 1].FirstStep : _steps.Count) - t.FirstStep }).ToImmutableArray();
            var files = _files.Select(p => new FileActivity(p.Key, [.. p.Value])).OrderByDescending(f => f.Latest).ToImmutableArray();
            var sys = items.Where(i => i.Cat == Cat.System && i.NodeId is null).Sum(i => i.Tokens);
            var skills = items.Where(i => i.Kind == ItemKind.SkillCatalog).Sum(i => i.Tokens);
            var toolItems = items.Where(i => i.Cat == Cat.Tools).ToArray();
            var info = new PrefixInfo(prefix.Source, sys, skills, toolItems.Sum(i => i.Tokens), prefix.Tools.Count > 0 ? prefix.Tools.Count : prefix.ToolCount ?? 0,
                prefix.Model, prefix.Note);
            return new(data.Metadata.Id, data.Metadata.Topic ?? string.Empty, DateTimeOffset.UtcNow, revision, items, steps.ToImmutable(), turns,
                [.. _events.OrderBy(e => e.Time)], files, [.. _commands], [.. _web], [.. _tools.Values.OrderByDescending(t => t.Calls)], [.. _agents],
                _cur, new(_waiting, _thinking, _answering, _toolArgs, _toolRuns, _other), info,
                new(nodeCount, _unloaded, _unmeasured, _images, limited)
                {
                    ProtectedBlocks = items.Count(i => i.IsProtected && i.To == ContextItem.Open),
                    ModAttachments = items.Count(i => i.Kind == ItemKind.ModAttachment && i.To == ContextItem.Open),
                    OmittedReasoning = _omittedReasoning, OffloadedImages = _offloadedImages
                }, _references.Build(_events, prefix.McpServerNames));
        }
    }
}
