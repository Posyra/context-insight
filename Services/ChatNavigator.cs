using System.Runtime.Loader;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Everywhere.Chat;
using Everywhere.Database;
using Everywhere.Messages;
using Everywhere.Storage;
using Everywhere.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Posyra.ContextInsight.Services;

internal enum ChatOpenResult { Opened, Missing, Superseded, Failed }

/// <summary>Opens existing chats without changing the history filter or applying new-chat preferences.</summary>
internal sealed class ChatNavigator(IServiceProvider services, CancellationToken stop) : IDisposable
{
    private CancellationTokenSource? _pending;
    private bool _isDisposed;

    public async Task<ChatOpenResult> OpenAsync(Guid id)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_isDisposed || stop.IsCancellationRequested) return ChatOpenResult.Superseded;
        _pending?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _pending = request;
        var token = request.Token;
        try
        {
            using var hostContext = AssemblyLoadContext.EnterContextualReflection(null);
            var window = services.GetRequiredService<ChatWindow>();
            var manager = window.ViewModel.ChatContextManager;
            var before = manager.CaptureNavigationSnapshot();
            var metadata = manager.CurrentMetadata?.Id == id ? manager.CurrentMetadata :
                manager.AllHistory.SelectMany(section => section.Items).FirstOrDefault(item => item.Id == id);
            if (metadata is null)
            {
                // AllHistory is a filtered, incrementally loaded viewport. Fetch only the requested
                // metadata row and let the host register its canonical, persisted identity.
                var factory = services.GetRequiredService<IDbContextFactory<ChatV2DbContext>>();
                metadata = await Task.Run(async () =>
                {
                    await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
                    var row = await db.Chats.FindAsync([id], token).ConfigureAwait(false);
                    return row is { IsTemporary: false } ? ChatMetadataMapper.Materialize(row) : null;
                }, token);
                if (metadata is null) return ChatOpenResult.Missing;
            }
            if (metadata.IsTemporary) return ChatOpenResult.Missing;
            var root = await manager.LoadChatContextAsync(metadata, token);
            token.ThrowIfCancellationRequested();
            if (root is null || root.Data.IsDisposed) return ChatOpenResult.Failed;
            if (manager.CaptureNavigationSnapshot().Version != before.Version) return ChatOpenResult.Superseded;
            manager.CurrentMetadata = root.Data.Metadata;
            // Selecting metadata starts asynchronous branch preparation. Do not reveal the previous
            // conversation, or take focus back after an intervening navigation.
            var selected = manager.CaptureNavigationSnapshot();
            var deadline = Environment.TickCount64 + 10_000;
            while (manager.CurrentMetadata?.Id != id)
            {
                var current = manager.CaptureNavigationSnapshot();
                if (current.Version != selected.Version) return ChatOpenResult.Superseded;
                if (!current.WasSwitching || Environment.TickCount64 >= deadline) return ChatOpenResult.Failed;
                await Task.Delay(25, token);
            }
            token.ThrowIfCancellationRequested();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            // ActivateChatWindow also applies AlwaysStartNewChat. Use the host's reveal-only path.
            ((IRecipient<CloakChatWindowMessage>)window).Receive(new CloakChatWindowMessage(false));
            if (!window.IsVisible) window.Show();
            window.Activate();
            return ChatOpenResult.Opened;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return ChatOpenResult.Superseded;
        }
        finally
        {
            if (ReferenceEquals(_pending, request)) _pending = null;
        }
    }

    public void Dispose()
    {
        _isDisposed = true;
        _pending?.Cancel();
        _pending = null;
    }
}
