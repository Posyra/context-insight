using Everywhere.Database;
using Everywhere.Statistics;
using Everywhere.Storage;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Posyra.ContextInsight.Proof;

/// <summary>Opt-in conservation checks on an operator-selected data set. Never print a chat identifier, name or message.</summary>
internal static class ReplayChecks
{
    public static async Task RunAsync(IServiceProvider services, Action<bool, string> check)
    {
        var directory = Environment.GetEnvironmentVariable("CONTEXT_INSIGHT_PROOF_DATA");
        if (string.IsNullOrWhiteSpace(directory))
        {
            check(false, "--replay requires CONTEXT_INSIGHT_PROOF_DATA pointing to a host data directory");
            return;
        }
        var db = Path.Combine(directory, "db");
        if (!File.Exists(Path.Combine(db, "chat-v2.db")) || !File.Exists(Path.Combine(db, "statistics.db")))
        {
            check(false, "--replay requires both chat-v2.db and statistics.db in the selected db folder");
            return;
        }
        var prefixDirectory = Environment.GetEnvironmentVariable("CONTEXT_INSIGHT_PREFIX_DATA");
        var prefixes = string.IsNullOrWhiteSpace(prefixDirectory) ? null : new PrefixProvider(prefixDirectory, services, default);
        var sessions = new SessionStatisticsStore(db);
        var global = new GlobalStatisticsStore(db, Path.Combine(directory, "cache"));
        var all = global.Read(new(DashboardRange.All, null, DateOnly.FromDateTime(DateTime.Now), 18), default);
        if (all.Notice is not null || all.Chats.IsEmpty)
        {
            check(false, "no retained conversations available for a read-only replay");
            return;
        }
        var factory = new ReadOnlyFactory(db);
        var storage = new ChatTurnStorage(factory);
        var analyzer = new ConversationAnalyzer(new TokenCounter());
        var links = new Dictionary<RequestLink, int>();
        int completed = 0, failed = 0, stored = 0, steps = 0, measured = 0, protectedBlocks = 0, unloaded = 0, mismatches = 0;
        long expected = 0, billed = 0, inputs = 0, before = 0, after = 0, adjustment = 0;
        foreach (var chat in all.Chats)
        {
            try
            {
                await using var reader = factory.CreateDbContext();
                var row = await reader.Chats.FindAsync([chat.Id]);
                if (row is not { IsTemporary: false }) { failed++; continue; }
                using var data = await storage.GetChatContextAsync(ChatMetadataMapper.Materialize(row));
                foreach (var turn in data.SelectedNodes.Skip(1).Select(n => n.Turn?.Id).Distinct())
                {
                    var loaded = await storage.LoadMessagesAsync(chat.Id, turn, default);
                    foreach (var (id, message) in loaded)
                        if (data.FindNode(id)?.TryLoadMessage(message) != true) (message as IDisposable)?.Dispose();
                }
                var history = sessions.Read(chat.Id, default);
                if (history.UsageCoverage is not { } coverage) { failed++; continue; }
                var model = history.Requests.LastOrDefault(r => r.OriginChatId == chat.Id &&
                    r.Purpose is StatisticsModelInvocationPurpose.ChatResponse or StatisticsModelInvocationPurpose.ContinueResponse)?.Model;
                var prefix = prefixes?.ReadStored(chat.Id, model, data.Metadata.CustomAssistantId) ?? PrefixContent.None with { Model = model };
                if (prefix.Source == PrefixSource.Stored) stored++;
                var raw = analyzer.Analyze(data, prefix);
                var branch = UsageReconciliation.Match(raw, history, null, out _);
                var baseline = UsageReconciliation.Match(raw, history, null, out _, calibrateTools: false);
                if (branch.Billed.Total != coverage.Total || baseline.Billed.Total != coverage.Total || chat.Tokens != coverage.Total) mismatches++;
                expected += coverage.Total;
                billed += branch.Billed.Total;
                foreach (var entry in RequestLedger.Read(branch, history)) links[entry.Link] = links.GetValueOrDefault(entry.Link) + 1;
                foreach (var step in branch.Steps)
                {
                    var original = baseline.Steps[step.Index];
                    if (step.Context != original.Context || step.InputMix.Total != original.InputMix.Total ||
                        step.Actual?.Output is { } output && step.Generated?.Total != output ||
                        step.Actual?.Input is { } input && input != step.InputMix.Total ||
                        Cats.All.Any(c => step.InputMix[c] < 0 || step.Generated?[c] < 0)) mismatches++;
                    if (step.Actual?.Input is not > 0) continue;
                    measured++;
                    inputs += step.Actual.Input.Value;
                    before += original.InputMix[Cat.Residual];
                    after += step.InputMix[Cat.Residual];
                    adjustment += step.ToolAdjustment;
                }
                steps += branch.Steps.Length;
                protectedBlocks += branch.Coverage.ProtectedBlocks;
                unloaded += branch.Coverage.Unloaded;
                completed++;
            }
            catch (Exception error) when (error is not (OutOfMemoryException or OperationCanceledException))
            {
                // Exceptions from a failed deserializer can include user text. Report only their count.
                failed++;
            }
        }
        check(completed == all.Chats.Length && failed == 0 && unloaded == 0,
            $"read-only replay of {completed}/{all.Chats.Length} retained conversations, {steps} steps, {protectedBlocks} protected blocks, {stored} stored prefixes, {unloaded} unloaded, {failed} errors");
        check(billed == expected && mismatches == 0,
            $"measured input, output and retained chat totals reconcile ({billed}/{expected} tokens, {mismatches} mismatches)");
        check(before - after == adjustment && after >= 0,
            $"tool calibration conserves input across {measured} measured steps ({inputs} input, {before} to {after} unassigned, {adjustment} attributed)");
        Console.WriteLine($"INFO  {links.Values.Sum()} ledger rows, " + string.Join(", ", links.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}")));
    }

    private sealed class ReadOnlyFactory(string directory) : IDbContextFactory<ChatV2DbContext>
    {
        private readonly DbContextOptions<ChatV2DbContext> _options = new DbContextOptionsBuilder<ChatV2DbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "chat-v2.db"), Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 1
            }.ToString()).Options;

        public ChatV2DbContext CreateDbContext() => new(_options);
    }
}
