using Everywhere.AI;
using Everywhere.Chat;
using Everywhere.Chat.Plugins;
using Everywhere.Modding.Abstractions;
using Everywhere.Harness;
using Everywhere.Modding.Testing;
using Everywhere.StrategyEngine;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using AI = Microsoft.Extensions.AI;

namespace Posyra.ContextInsight.Proof;

internal static class PrefixChecks
{
    public static async Task RunAsync(IModTestContext host, Action<bool, string> check)
    {
        var manager = host.Services.GetRequiredService<IChatContextManager>();
        var root = manager.CreateChat(isTemporary: true);
        var directory = Path.Combine(host.DataDirectory, "prefix-checks");
        var source = new PrefixProvider(directory, host.Services, CancellationToken.None);
        var user = await root.DispatchAsync(() => root.Data.StartTurn(new UserChatMessage("first", [])));
        var tail = await root.DispatchAsync(() => root.Data.Append(new AssistantChatMessage()));
        var configuration = new AdvancedAssistantConfiguration { ModelId = Scenario.Model, ContextLimit = 200_000 };
        var assistant = new CustomAssistant { Configuration = new AdvancedAssistantConfiguration { ModelId = Scenario.Model, SupportsToolCall = true } };
        var rules = host.Services.GetRequiredService<IChatToolRulesetRegistry>();
        var evaluated = 0;
        var original = source.Capture(root, assistant, null, 200_000);
        await using (rules.Register(new RuleOwner(host), current =>
        {
            if (current.OwnerNode != tail || current.ChatContext != root || current.CustomAssistant != assistant ||
                current.UserMessage?.Content != "first") return null;
            evaluated++;
            return new NoTools();
        }))
        {
            var constrained = source.Capture(root, assistant, null, 200_000);
            check(evaluated == 1 && original.Tools.Count > 0 && constrained.Tools.Count == 0,
                $"configured prefix uses the registered tool rules for the selected branch ({original.Tools.Count} → {constrained.Tools.Count})");
        }
        check(source.Capture(root, assistant, null, 200_000).Tools.SequenceEqual(original.Tools),
            "removing a ruleset restores the tool estimate without changing assistant settings");
        var session = new OfflineSession(configuration);
        await using var generation = new GenerationContext(new ServiceCollection().BuildServiceProvider(), session, null,
            new Renderer(), "changed prompt", Modalities.Text, 80, -1, new GenerationApprovalState(default), true, tail, assistant);
        var generationProperty = typeof(ChatContext).GetProperty(nameof(ChatContext.GenerationContext))!;
        await root.DispatchAsync(() =>
        {
            var identity = new ContextPrefixIdentity(session.Dialect, Scenario.Model, configuration.SupportsToolCall, null, user.Id);
            root.PrefixState.Apply([new(AI.ChatRole.System, "original prompt"), new(AI.ChatRole.User, "first")], null, identity, DateTimeOffset.UtcNow);
            root.PrefixState.Apply([new(AI.ChatRole.System, "changed prompt"), new(AI.ChatRole.User, "first")], null, identity, DateTimeOffset.UtcNow);
            generationProperty.SetValue(root, generation);
        });
        try
        {
            var captured = source.Capture(root, null, null, configuration.ContextLimit);
            var projected = await source.ResolveAsync(root, captured, true, CancellationToken.None);
            check(projected.SystemPrompt == "original prompt" && projected.Reminders.Count == 1,
                "read-only host projection preserves the locked system prefix and captures its reminder");
            var analysis = new ConversationAnalyzer(new TokenCounter()).Analyze(root.Data, projected);
            check(analysis.ItemsAt(analysis.Head).Count(i => i.Kind == ItemKind.RuntimeReminder) == 1,
                "transient reminders appear once in the next prompt");
            source.Remember(root.Data, analysis.Prefix);
            check(!File.Exists(Path.Combine(directory, "prefix-counts.db")), "temporary conversations never persist their prefix");
        }
        finally { await root.DispatchAsync(() => generationProperty.SetValue(root, null)); }

        var alternate = new CustomAssistant { MaxContextRounds = 4, Configuration = configuration };
        var same = source.Capture(root, assistant, null, 200_000);
        var other = source.Capture(root, alternate, null, 200_000);
        check(same is { Source: PrefixSource.Observed, SystemPrompt: "original prompt" } && same.AssistantId == assistant.Id &&
            other is { Source: PrefixSource.Configured, MaxContextRounds: 4, SystemPrompt: null } && other.AssistantId == alternate.Id,
            "two assistants sharing one model never borrow each other's live prefix, tools or history policy");
        var sibling = await root.DispatchAsync(() => root.Data.Append(user, new AssistantChatMessage()));
        await using (rules.Register(new RuleOwner(host), current => current.OwnerNode == sibling ? new NoTools() : null))
        {
            var fork = source.Capture(root, assistant, null, 200_000);
            check(fork is { Source: PrefixSource.Configured, SystemPrompt: null, Reminders.Count: 0, Tools.Count: 0 },
                "a sibling uses its own tool rules without the last generation's system text or transient reminders");
        }
        await root.SelectChildAsync(user, tail);
        check(source.Capture(root, assistant, null, 200_000) is { Source: PrefixSource.Observed, Reminders.Count: 1 },
            "returning to the original generation path restores its observed prefix");

        var saved = manager.CreateChat(isTemporary: false);
        var counts = new PrefixInfo(PrefixSource.Live, 930, 44, 456, 12, Scenario.Model, "private diagnostic that must not be stored");
        await Task.Run(() => source.Remember(saved.Data, counts));
        var dbFile = Path.Combine(directory, "prefix-counts.db");
        long Stamp()
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT at FROM prefix_v2";
            return (long)cmd.ExecuteScalar()!;
        }
        var before = Stamp();
        await Task.Run(() => source.Remember(saved.Data, counts with { Source = PrefixSource.Observed }));
        check(before == Stamp(), "unchanged prefix totals are not rewritten while streaming");
        var reopened = await source.ResolveAsync(saved, PrefixContent.None, true, CancellationToken.None);
        check(reopened is { Source: PrefixSource.Stored, SystemTokens: 930, SkillTokens: 44, ToolTokens: 456, ToolCount: 12, SystemPrompt: null },
            "saved prefix round-trip preserves skill counts without retaining prompt text");
        var switched = await source.ResolveAsync(saved, PrefixContent.None with { Model = Scenario.Other }, true, CancellationToken.None);
        check(switched.Source == PrefixSource.Unavailable, "a stored prefix cannot cross a model change when replaying history");
        await Task.Run(() => source.Remember(saved.Data, counts, assistant.Id));
        var cold = new PrefixProvider(directory, host.Services, CancellationToken.None);
        var sameStored = await cold.ResolveAsync(saved, original, true, CancellationToken.None);
        var otherStored = await cold.ResolveAsync(saved, other, true, CancellationToken.None);
        check(sameStored is { Source: PrefixSource.Stored, SystemTokens: 930 } && sameStored.AssistantId == assistant.Id &&
            otherStored is { Source: PrefixSource.Configured, MaxContextRounds: 4 },
            "cold reopen uses the selected assistant's count cache and ignores unscoped legacy values when an assistant is known");
        var bypassed = await source.ResolveAsync(saved, PrefixContent.None, false, CancellationToken.None);
        check(bypassed.Source == PrefixSource.Unavailable, "opting out bypasses saved prefix counts");
        // A detached copy exercises cold lookup without publishing new history to the UI fixture.
        using var forked = new ChatData(new ChatMetadata(saved.Data.Metadata.Id, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null));
        var owner = forked.StartTurn(new UserChatMessage("Fork", []));
        forked.Append(new AssistantChatMessage());
        forked.Append(owner, new AssistantChatMessage());
        check(cold.ReadStored(forked, original.Model, assistant.Id) is null,
            "an unanchored count cache cannot override a reopened branch's configured tools");
    }

    private sealed class NoTools : IToolRulesets
    {
        public bool? GetPluginRule(IChatPluginKey plugin) => false;
        public bool? GetFunctionRule(IChatPluginKey plugin, ChatFunction function) => false;
    }

    private sealed class RuleOwner(IModTestContext host) : IModContext
    {
        public string ModId => "fixture.rules";
        public IServiceProvider Services => host.Services;
        public CancellationToken Stopping => default;
        public ModStopReason? StopReason => null;
        public IModCatalog Mods => host.Mods;
        public string InstallationDirectory => host.DataDirectory;
        public string DataDirectory => host.DataDirectory;
        public void Register(object resource) => throw new NotSupportedException();
    }

    private sealed class OfflineSession(AssistantConfiguration configuration) : ModelSession(configuration,
        new ModelConnection(ModelProviderSchema.OpenAI, "https://example.invalid", null, new HttpClient(), null))
    {
        public override AI.IChatClient ChatClient => throw new InvalidOperationException("No model requests are permitted in this test.");
        public override string Dialect => "openai";
    }

    private sealed class Renderer : IPromptRenderer
    {
        public string RenderSystemPrompt(string prompt) => prompt;
        public string RenderStrategyUserPrompt(string strategyBody, string? userInput, PreprocessorResult? preprocessorResult) => strategyBody;
    }
}
