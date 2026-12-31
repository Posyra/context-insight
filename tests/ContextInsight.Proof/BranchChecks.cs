using System.Reflection;
using Everywhere.Chat;
using Everywhere.Modding.Abstractions;
using Everywhere.Modding.Testing;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using AI = Microsoft.Extensions.AI;

namespace Posyra.ContextInsight.Proof;

/// <summary>Force navigation between the UI snapshot, the matcher and the final report write.</summary>
internal static class BranchChecks
{
    public static async Task RunAsync(IModTestContext host, ChatWindow window, Action<bool, string> check)
    {
        var root = window.ViewModel.ChatContextManager.CreateChat(isTemporary: true);
        var data = root.Data;
        var (question, original, sibling) = await root.DispatchAsync(() =>
        {
            var question = data.StartTurn(new UserChatMessage("Compare", []));
            var answer = new AssistantChatMessage();
            answer.AddSpan(new AssistantChatMessageTextSpan("First selection"));
            var alternate = new AssistantChatMessage();
            alternate.AddSpan(new AssistantChatMessageTextSpan("Sibling selection"));
            return (question, data.Append(answer), data.Append(question, alternate, shouldSelectChild: false));
        });
        var usage = new ChatUsageDetails();
        usage.Update(new AI.ChatResponse(new AI.ChatMessage(AI.ChatRole.Assistant, "fixture"))
            { Usage = new AI.UsageDetails { InputTokenCount = 9000, OutputTokenCount = 123, TotalTokenCount = 9123 } });
        var owner = new Owner(host);
        var prefix = new PrefixProvider(owner.DataDirectory, host.Services, default);
        var engine = new SessionEngine(window, new(), owner, new(), prefix, new());
        engine.Start();
        try
        {
            var draft = root.Input.ActiveDraft;
            draft.Text = "Unsent";
            await root.ReportContextUsageAsync(usage, "test", 100_000);
            await Ready(original);
            var previous = engine.Snapshot;
            check(previous.Reading is { Used: 9123, IsReported: true } && window.ViewModel.CanEdit && engine.CanShare(previous),
                "the original branch is eligible to attach, pin and export its measured reading");
            await root.SelectChildAsync(question, sibling);
            await host.DrainUIAsync();
            var pending = engine.Snapshot;
            check(pending.Loading && pending.Analysis.Items.IsEmpty && pending.Replies.Count == 0 && !pending.Reading.IsReported,
                "a sibling selection clears previous items, replies and provider usage before matching finishes");

            // Simulate an input event delivered before the queued branch notification reaches the UI.
            engine.Preview(previous);
            var denied = !engine.CanShare(previous);
            engine.AttachUsage();
            var export = engine.ExportAsync();
            engine.Preview(pending);
            check(denied && await export is null && draft.Attachments.Count == 0 && draft.Text == "Unsent" &&
                !Directory.Exists(Path.Combine(owner.DataDirectory, "exports")),
                "an old non-loading snapshot cannot reach the sibling's draft, pin or export directory");
            await Ready(sibling);
            var current = engine.Snapshot;
            check(current.Analysis.Steps.Single().NodeId == sibling.Id && !current.Reading.IsReported &&
                current.Reading.Used > 0 && current.Reading.Used != 9123 && root.ContextUsage.Snapshot.TotalTokenCount == 9123,
                "the sibling uses its local estimate even though the native host retained the previous provider reading");
            check(new BranchUsage().Read(root) is { HasUsage: false, ContextLimit: 100_000 },
                "hot activation on an unmeasured sibling preserves model capacity without claiming the other branch's usage");

            // Finish the first branch's worker after the second branch has already published.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo Field(string name) => typeof(SessionEngine).GetField(name, flags)!;
            var oldMatch = SessionProjection.Build(previous.Analysis, previous.History, null, engine.Settings.AllowContentPreview, default);
            Field("_matching").SetValue(engine, Task.FromResult(oldMatch));
            Field("_matchingGeneration").SetValue(engine, Field("_generation").GetValue(engine));
            var changed = (bool)typeof(SessionEngine).GetMethod("ReconcilePending", flags)!.Invoke(engine, null)!;
            check(!changed && ((SessionProjection)Field("_projection").GetValue(engine)!).Analysis.TailId == sibling.Id,
                "a late reconciliation from the same conversation cannot replace the active sibling's projection");
            await root.SelectChildAsync(question, original);
            await Ready(original);
            check(engine.Snapshot.Reading is { Used: 9123, IsReported: true } && engine.CanShare(engine.Snapshot),
                "returning to the measured branch restores its reading and enables sharing");
            await root.DispatchAsync(() =>
            {
                var saved = ((AssistantChatMessage)original.Message).UsageDetails;
                saved.InputTokenCount = 9000;
                saved.OutputTokenCount = 123;
                saved.TotalTokenCount = 9123;
            });
            check(new BranchUsage().Read(root).TotalTokenCount == 9123,
                "a matching assistant reply can confirm a fork's measurement after hot activation");
            await root.DispatchAsync(() => data.StartTurn(new UserChatMessage("Continue", [])));
            check(prefix.Usage.Read(root).TotalTokenCount == 9123, "appending a turn keeps the last reading on its measured path");
            draft.Text = "";
            var linear = window.ViewModel.ChatContextManager.CreateChat(isTemporary: true);
            await linear.DispatchAsync(() => linear.Data.StartTurn(new UserChatMessage("Linear history", [])));
            await linear.ReportContextUsageAsync(usage, "test", 100_000);
            check(new BranchUsage().Read(linear).TotalTokenCount == 9123,
                "hot activation preserves the host's last measurement on a linear history");
        }
        finally
        {
            engine.Detach();
            await engine.StopAsync();
        }

        async Task Ready(ChatMessageNode node)
        {
            for (var i = 0; i < 100; i++)
            {
                await host.DrainUIAsync();
                if (engine.Snapshot.Analysis.TailId == node.Id && engine.CanShare(engine.Snapshot)) return;
                await Task.Delay(50);
            }
            throw new TimeoutException($"Branch did not finish loading (revision {engine.Snapshot.Analysis.Revision}/{data.BranchRevision}, loading {engine.Snapshot.Loading})");
        }
    }

    // This fixture shares the native window without registering a second production attachment type.
    private sealed class Owner(IModTestContext host) : IModContext, IServiceProvider
    {
        public string ModId => "fixture.branches";
        public IServiceProvider Services => this;
        public object? GetService(Type serviceType) => null;
        public CancellationToken Stopping => default;
        public ModStopReason? StopReason => null;
        public IModCatalog Mods => host.Mods;
        public string InstallationDirectory => host.DataDirectory;
        public string DataDirectory => Path.Combine(host.DataDirectory, "branch-checks");
        public void Register(object resource) => throw new NotSupportedException();
    }
}
