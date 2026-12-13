using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using CommunityToolkit.Mvvm.Input;
using Everywhere.ViewModels;
using Everywhere.Views;
using Posyra.ContextInsight.Core;
using Posyra.ContextInsight.Services;
using Posyra.ContextInsight.Ui;
using Tabler.Avalonia;

namespace Posyra.ContextInsight;

/// <summary>
/// Optional exact local commands. The editor still owns Enter, IME, newline and send-mode handling.
/// Lease the two built-in send actions only for a plain, idle command draft, never for other text.
/// </summary>
internal sealed class ContextCommand : IDisposable
{
    private readonly ChatWindowViewModel _model;
    private readonly ChatInputArea _input;
    private readonly Button _send;
    private readonly SessionEngine _engine;
    private readonly RelayCommand<string> _command;
    private readonly List<IDisposable> _leases = [];
    private bool _disposed;

    public ContextCommand(ChatWindow window, ChatInputArea input, Button send, SessionEngine engine)
    {
        _model = window.ViewModel;
        _input = input;
        _send = send;
        _engine = engine;
        _command = new(Execute);
        _model.PropertyChanged += DraftChanged;
        _input.PropertyChanged += InputChanged;
        Update();
    }

    public bool IsMounted(ChatInputArea? input, Button? send) => ReferenceEquals(input, _input) && ReferenceEquals(send, _send);

    internal static string? Target(string? text) => text switch
    {
        "/context" or "/context overview" => "overview",
        "/context timeline" => "timeline",
        "/context browse" => "browser",
        "/context activity" => "activity",
        "/context agents" => "fleet",
        "/context health" => "diagnostics",
        _ => null
    };

    private void DraftChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChatWindowViewModel.HasDraftInput) or nameof(ChatWindowViewModel.CanEdit) or
            nameof(ChatWindowViewModel.ChatInputAreaText) or nameof(ChatWindowViewModel.SelectedStrategy) or
            nameof(ChatWindowViewModel.PrimaryComposerMode)) Update();
    }

    private void InputChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ChatInputArea.TextProperty || e.Property == ChatInputArea.LeadingContentProperty ||
            e.Property == ChatInputArea.ChatAttachmentItemsSourceProperty) Update();
    }

    private string? ActiveTarget() => !_disposed && _model.CanEdit && _engine.Settings.EnableContextCommand &&
        _model.SelectedStrategy is null && _model.ChatAttachments.Count == 0 && _input.ChatAttachmentItemsSource is not { Count: > 0 } &&
        _input.LeadingContent is null &&
        _input.Text == _model.ChatInputAreaText ? Target(_input.Text) : null;

    private void Update()
    {
        if (ActiveTarget() is null) { Release(); return; }
        if (_leases.Count != 0 || _send.Content is not TablerIcon { Kind: TablerIconKind.ArrowUp } ||
            !ReferenceEquals(_input.Command, _model.SendMessageCommand) ||
            !ReferenceEquals(_send.Command, _model.PrimaryComposerActionCommand)) return;
        _leases.Add(_input.SetValue(ChatInputArea.CommandProperty, _command, BindingPriority.Animation)!);
        _leases.Add(_send.SetValue(Button.CommandProperty, _command, BindingPriority.Animation)!);
        _leases.Add(_send.SetValue(ContentControl.ContentProperty, Brand.Mark(21), BindingPriority.Animation)!);
        _leases.Add(_send.SetValue(ToolTip.TipProperty, Tr.Of("打开本地洞察，不发送消息", "Open locally without sending a message"), BindingPriority.Animation)!);
    }

    private void Execute(string? _)
    {
        if (ActiveTarget() is not { } target) { Release(); return; }
        _model.ChatInputAreaText = string.Empty;
        _engine.Navigate(_engine.CanNavigate(target) ? target : "overview");
    }

    private void Release()
    {
        for (var i = _leases.Count - 1; i >= 0; i--) _leases[i].Dispose();
        _leases.Clear();
    }

    public void Dispose()
    {
        _disposed = true;
        _model.PropertyChanged -= DraftChanged;
        _input.PropertyChanged -= InputChanged;
        Release();
    }
}
