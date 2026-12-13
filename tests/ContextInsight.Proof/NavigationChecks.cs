using Everywhere.Chat;
using Everywhere.Modding.Testing;
using Everywhere.Views;
using Posyra.ContextInsight.Services;

namespace Posyra.ContextInsight.Proof;

internal static class NavigationChecks
{
    public static async Task RunAsync(IModTestContext host, ChatWindow window, Action<bool, string> check)
    {
        var manager = window.ViewModel.ChatContextManager;
        var saved = manager.CreateChat(isTemporary: false);
        await saved.DispatchAsync(() =>
        {
            saved.Data.StartTurn(new UserChatMessage("Test conversation", []));
            var assistant = new AssistantChatMessage();
            assistant.AddSpan(new AssistantChatMessageTextSpan("Test reply"));
            assistant.FinishedAt = DateTimeOffset.UtcNow;
            saved.Data.Append(assistant);
        });
        await manager.FlushPendingChatAsync(saved, CancellationToken.None);
        var id = saved.Data.Metadata.Id;
        var other = manager.CreateChat(isTemporary: true);
        var options = window.ViewModel.Settings.ChatWindow;
        var alwaysNew = options.AlwaysStartNewChat;
        var query = manager.HistorySearchQuery;
        using var navigator = new ChatNavigator(host.Services, CancellationToken.None);
        try
        {
            options.AlwaysStartNewChat = true;
            manager.HistorySearchQuery = "unrelated search string";
            window.Hide();
            await host.DrainUIAsync();
            check(saved.Data.Metadata.IsPersisted && !manager.AllHistory.SelectMany(s => s.Items).Any(m => m.Id == id),
                "saved chat is outside the materialized history");
            var missing = await navigator.OpenAsync(Guid.NewGuid());
            check(missing == ChatOpenResult.Missing && !window.IsVisible && manager.Current == other,
                "missing chat preserves current selection and visibility");
            var result = await navigator.OpenAsync(id);
            check(result == ChatOpenResult.Opened && window.IsVisible && manager.CurrentMetadata?.Id == id,
                $"hidden window opens the requested conversation with always-new enabled ({result})");
            check(manager.HistorySearchQuery == "unrelated search string", "opening a chat preserves the history search");
            manager.CreateChat(isTemporary: true);
            await manager.ArchiveAsync(saved.Data.Metadata);
            var archived = await navigator.OpenAsync(id);
            check(archived == ChatOpenResult.Opened && manager.CurrentMetadata is { IsArchived: true } selected && selected.Id == id,
                $"archived chat opens without restoring it ({archived})");
        }
        finally
        {
            options.AlwaysStartNewChat = alwaysNew;
            manager.HistorySearchQuery = query;
        }
    }
}
