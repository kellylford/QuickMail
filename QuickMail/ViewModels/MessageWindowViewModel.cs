using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.ViewModels;

/// <summary>
/// View model for a standalone MessageWindow.
/// Owns the message being displayed and a mini message list for prev/next navigation.
/// </summary>
public sealed partial class MessageWindowViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private MailMessageDetail? _messageDetail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    private MailMessageSummary? _selectedMessage;

    [ObservableProperty]
    private bool _isLoading;

    public ObservableCollection<MailMessageSummary> MessageList { get; } = [];
    public MailMessageSummary? OriginalSummary { get; set; }

    /// <summary>
    /// Follows a folder rename (#1083): every message this window holds that is in the renamed
    /// folder, or a folder inside it, gets the folder's new name, so Delete, Move to Archive and the
    /// rest still reach it on the server. The main window has already passed on its own rows through
    /// <see cref="Follow"/>; this is for the ones the list has since let go of.
    /// </summary>
    public void ApplyFolderRename(FolderRename rename)
    {
        var held = new System.Collections.Generic.List<MailMessageSummary>(MessageList);
        if (SelectedMessage is { } selected) held.Add(selected);
        if (OriginalSummary is { } original) held.Add(original);
        if (MessageDetail is { } detail) held.Add(detail);
        Follow(MessageCopyMap.ForRename(rename, held));
    }

    /// <summary>
    /// Holds the new objects of messages that are now to be reached somewhere else (#1385): the copy this
    /// window's message was has left its folder, say. Delete and the rest then act on the one that exists.
    /// </summary>
    public void Follow(MessageCopyMap copies)
    {
        if (copies.IsEmpty) return;
        copies.ReplaceIn(MessageList);
        if (OriginalSummary is { } original) OriginalSummary = copies.Follow(original);
        if (SelectedMessage is not { } selected) return;

        // The message on show is the same one, so it is not loaded again. One still loading is, from where
        // it is now.
        var isShown = MessageDetail is { } open && MessageClipboard.KeyOf(open) == MessageClipboard.KeyOf(selected);
        if (MessageDetail is { } detail) MessageDetail = copies.Follow(detail);
        IsSameMessageElsewhere = isShown;
        SelectedMessage = copies.Follow(selected);
        IsSameMessageElsewhere = false;
    }

    /// <summary>True while <see cref="SelectedMessage"/> changes to another object for the message on show.</summary>
    public bool IsSameMessageElsewhere { get; private set; }

    // Action callbacks wired by the window opener (MainWindow) so mail operations
    // execute against the correct MainViewModel state.
    public Action? ReplyAction       { get; set; }
    public Action? ReplyAllAction    { get; set; }
    public Func<Task>? ForwardAction  { get; set; }
    /// <summary>Edit as New Message (#1151): a new message holding a copy of this window's message.</summary>
    public Func<Task>? EditAsNewAction { get; set; }
    /// <summary>New Message (#1350): a blank message, from the account the main window would choose.</summary>
    public Action? NewMessageAction { get; set; }
    public Action? DeleteAction      { get; set; }
    /// <summary>Move to Archive (#1010): the main window's Ctrl+Shift+M, on this window's message.</summary>
    public Action? ArchiveAction     { get; set; }
    public Action? MarkReadAction    { get; set; }
    public Action? GrabAddressesAction { get; set; }

    /// <summary>
    /// Create Rule from Message and Manage Rules. A message you have just read is where a rule starts,
    /// and a message window had neither; both are routed to the main window, which owns the Rules
    /// Manager and keeps it to one copy.
    /// </summary>
    public Action? CreateRuleAction  { get; set; }
    public Action? ManageRulesAction { get; set; }

    /// <summary>
    /// Opens a new message for a mailto: link in a message (issue #671), given the link and the
    /// message it is in. Wired to <see cref="MainViewModel.ComposeFromLink"/> so the compose window is
    /// created the same way it is everywhere else, and sent from the message's own account.
    /// </summary>
    public Func<MailtoRequest, MailMessageSummary?, bool>? ComposeToAction { get; set; }

    /// <summary>
    /// A mailto: link in this window's message, activated or chosen from the link menu. Passes the
    /// message the window is showing, so the new message goes from that message's account and not
    /// from whichever account the main window has moved on to (#1196 review).
    /// </summary>
    /// <param name="source">
    /// The message whose page the link was in, by the page's render token. Not
    /// <see cref="MessageDetail"/>, which is set to the next message before that one's page has
    /// loaded. Null when the page's message is unknown: nothing opens, as in the reading pane, rather
    /// than sending from another message's account.
    /// </param>
    /// <returns>False when nothing took the request, so the link reports that it could not open.</returns>
    public bool ComposeFromLink(MailtoRequest request, MailMessageSummary? source) =>
        ComposeToAction?.Invoke(request, source) ?? false;
    public Func<AttachmentModel?, Task>? OpenAttachmentAction   { get; set; }
    public Func<AttachmentModel?, Task>? SaveAttachmentAction   { get; set; }
    public Func<Task>? SaveAllAttachmentsAction { get; set; }

    /// <summary>
    /// False for a message that is in no mailbox: an opened .eml file or attached email (#939). Delete,
    /// Mark as Read, Create Rule and Move to Main Window are hidden, and their keys do nothing.
    /// </summary>
    public bool IsInMailbox { get; init; } = true;

    /// <summary>Copy one attachment, or all of them, to the Windows clipboard as files (#929).</summary>
    public Func<AttachmentModel?, Task>? CopyAttachmentAction { get; set; }
    public Func<Task>? CopyAllAttachmentsAction { get; set; }

    /// <summary>Save, Save As and Print of this window's message (#728), routed to MainViewModel.</summary>
    public Func<Task>? SaveAction   { get; set; }
    public Func<Task>? SaveAsAction { get; set; }
    public Func<Task>? PrintAction  { get; set; }

    public string WindowTitle
    {
        get
        {
            var subject = MessageDetail?.Subject ?? SelectedMessage?.Subject;
            if (string.IsNullOrWhiteSpace(subject))
                return "QuickMail";
            var trimmed = subject.Trim();
            return trimmed.Length > 80 ? trimmed[..80] + "…" : trimmed;
        }
    }

    public string PositionText
    {
        get
        {
            if (SelectedMessage == null || MessageList.Count == 0) return string.Empty;
            var idx = MessageList.IndexOf(SelectedMessage);
            if (idx < 0) return string.Empty;
            return $"Message {idx + 1} of {MessageList.Count}";
        }
    }

    public event Action<MessageWindowViewModel>? RequestClose;
    public event Action<MessageWindowViewModel>? RequestMoveToMainWindow;

    [RelayCommand]
    private void Close() => RequestClose?.Invoke(this);

    [RelayCommand]
    private void MoveToMainWindow() => RequestMoveToMainWindow?.Invoke(this);

    [RelayCommand]
    private void Reply() => ReplyAction?.Invoke();

    [RelayCommand]
    private void ReplyAll() => ReplyAllAction?.Invoke();

    [RelayCommand]
    private Task Forward() => ForwardAction?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task EditAsNewMessage() => EditAsNewAction?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private void NewMessage() => NewMessageAction?.Invoke();

    [RelayCommand]
    private void DeleteMessage() => DeleteAction?.Invoke();

    [RelayCommand]
    private void ArchiveMessage() => ArchiveAction?.Invoke();

    [RelayCommand]
    private void MarkRead() => MarkReadAction?.Invoke();

    [RelayCommand]
    private void GrabAddresses() => GrabAddressesAction?.Invoke();

    [RelayCommand]
    private void CreateRuleFromMessage() => CreateRuleAction?.Invoke();

    [RelayCommand]
    private void ManageRules() => ManageRulesAction?.Invoke();

    [RelayCommand]
    private Task OpenAttachment(AttachmentModel? attachment) =>
        OpenAttachmentAction?.Invoke(attachment) ?? Task.CompletedTask;

    [RelayCommand]
    private Task SaveAttachment(AttachmentModel? attachment) =>
        SaveAttachmentAction?.Invoke(attachment) ?? Task.CompletedTask;

    [RelayCommand]
    private Task SaveAllAttachments() =>
        SaveAllAttachmentsAction?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task CopyAttachment(AttachmentModel? attachment) =>
        CopyAttachmentAction?.Invoke(attachment) ?? Task.CompletedTask;

    [RelayCommand]
    private Task CopyAllAttachments() =>
        CopyAllAttachmentsAction?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task SaveMessage() => SaveAction?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task SaveMessageAs() => SaveAsAction?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task PrintMessage() => PrintAction?.Invoke() ?? Task.CompletedTask;

    public bool CanNavigatePrevious =>
        SelectedMessage != null && MessageList.Count > 0
        && MessageList.IndexOf(SelectedMessage) > 0;

    public bool CanNavigateNext =>
        SelectedMessage != null && MessageList.Count > 0
        && MessageList.IndexOf(SelectedMessage) < MessageList.Count - 1;

    [RelayCommand(CanExecute = nameof(CanNavigatePrevious))]
    private void PreviousMessage()
    {
        if (SelectedMessage == null) return;
        var idx = MessageList.IndexOf(SelectedMessage);
        if (idx > 0)
            SelectedMessage = MessageList[idx - 1];
    }

    [RelayCommand(CanExecute = nameof(CanNavigateNext))]
    private void NextMessage()
    {
        if (SelectedMessage == null) return;
        var idx = MessageList.IndexOf(SelectedMessage);
        if (idx < MessageList.Count - 1)
            SelectedMessage = MessageList[idx + 1];
    }

    partial void OnSelectedMessageChanged(MailMessageSummary? value)
    {
        PreviousMessageCommand.NotifyCanExecuteChanged();
        NextMessageCommand.NotifyCanExecuteChanged();
    }
}
