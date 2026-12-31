using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;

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

    /// <summary>
    /// The message whose page the user is on, which is the one its commands act on. After Previous or Next that is not
    /// <see cref="SelectedMessage"/> until the new one has loaded, and then it is none until the new one's page is on show
    /// or has failed (<see cref="MessageIsOnShow"/>): the page before is still there, and still takes keys. Null too while
    /// the first one loads, and when one did not load.
    /// </summary>
    public MailMessageSummary? ShownMessage { get; private set; }

    /// <summary>
    /// Why a command has nothing to act on, or null when it has a message.
    /// </summary>
    public string? WhyNoMessage =>
        ShownMessage is not null ? null
        : IsLoading || MessageDetail is not null ? MessageTarget.StillLoading : Strings.MainWindow_NoMessageOpen;

    /// <summary>
    /// The page of <see cref="MessageDetail"/> is the one on show, or there will be none and the header fields are where the
    /// message is. Commands act on it from now on.
    /// </summary>
    public void MessageIsOnShow() => SetShownMessage(_rowOfDetail);

    /// <summary>
    /// The row <see cref="MessageDetail"/> was loaded for, where there is one, as the main window's commands act on rows.
    /// Taken as it is loaded, because the user can choose another before it is on show.
    /// </summary>
    private MailMessageSummary? _rowOfDetail;

    private void SetShownMessage(MailMessageSummary? message)
    {
        ShownMessage = message;
        OnPropertyChanged(nameof(PositionText));
    }

    /// <summary>Says a command's result in the window. Set by the window.</summary>
    public Action<string>? SayAction { get; set; }

    private bool HasMessageOrSaysWhy()
    {
        if (WhyNoMessage is not { } why) return true;
        SayAction?.Invoke(why);
        return false;
    }

    partial void OnMessageDetailChanged(MailMessageDetail? value)
    {
        _rowOfDetail = value is null ? null : SelectedMessage ?? value;
        SetShownMessage(null);
    }

    public ObservableCollection<MailMessageSummary> MessageList { get; } = [];
    public MailMessageSummary? OriginalSummary { get; init; }

    /// <summary>
    /// Follows a folder rename (#1083): every message this window holds that is in the renamed
    /// folder, or a folder inside it, gets the folder's new name, so Delete, Move to Archive and the
    /// rest still reach it on the server. The messages are usually the main window's own objects,
    /// already updated, but the window may hold ones the list has since let go of.
    /// </summary>
    public void ApplyFolderRename(FolderRename rename)
    {
        var held = new System.Collections.Generic.List<MailMessageSummary>(MessageList);
        if (SelectedMessage is { } selected) held.Add(selected);
        if (ShownMessage is { } shown) held.Add(shown);
        if (_rowOfDetail is { } coming) held.Add(coming);
        if (OriginalSummary is { } original) held.Add(original);
        if (MessageDetail is { } body) held.Add(body);   // matched to its message by folder
        foreach (var m in held)
            if (m.AccountId == rename.AccountId && rename.Map(m.FolderName) is { } mapped)
                m.FolderName = mapped;
    }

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
    /// <summary>Marks the message read because this window has just opened it. Says nothing.</summary>
    public Action<MailMessageSummary>? MarkReadOnOpenAction { get; set; }
    /// <summary>Mark as Unread (#1416), on this window's message. The window stays open.</summary>
    public Action? MarkUnreadAction  { get; set; }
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
    /// Mark as Read, Mark as Unread, Create Rule and Move to Main Window are hidden, and their keys do nothing.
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
            // The backends' stored "(no subject)" is worded in the UI language, as the list shows it.
            var trimmed = SubjectText.Shown(subject).Trim();
            return trimmed.Length > 80 ? trimmed[..80] + "…" : trimmed;
        }
    }

    public string PositionText
    {
        get
        {
            // The one on show, as the title is. With none, the one on its way.
            if ((ShownMessage ?? SelectedMessage) is not { } message || MessageList.Count == 0) return string.Empty;
            var idx = MessageList.IndexOf(message);
            if (idx < 0) return string.Empty;
            return StringsHelper.Format(Strings.MessageWindowVm_Position, idx + 1, MessageList.Count);
        }
    }

    public event Action<MessageWindowViewModel>? RequestClose;
    public event Action<MessageWindowViewModel>? RequestMoveToMainWindow;

    [RelayCommand]
    private void Close() => RequestClose?.Invoke(this);

    [RelayCommand]
    private void MoveToMainWindow()
    {
        if (HasMessageOrSaysWhy()) RequestMoveToMainWindow?.Invoke(this);
    }

    [RelayCommand]
    private void Reply()
    {
        if (HasMessageOrSaysWhy()) ReplyAction?.Invoke();
    }

    [RelayCommand]
    private void ReplyAll()
    {
        if (HasMessageOrSaysWhy()) ReplyAllAction?.Invoke();
    }

    [RelayCommand]
    private Task Forward() => HasMessageOrSaysWhy() && ForwardAction is { } run ? run() : Task.CompletedTask;

    [RelayCommand]
    private Task EditAsNewMessage() => HasMessageOrSaysWhy() && EditAsNewAction is { } run ? run() : Task.CompletedTask;

    [RelayCommand]
    private void NewMessage() => NewMessageAction?.Invoke();

    [RelayCommand]
    private void DeleteMessage()
    {
        if (HasMessageOrSaysWhy()) DeleteAction?.Invoke();
    }

    [RelayCommand]
    private void ArchiveMessage()
    {
        if (HasMessageOrSaysWhy()) ArchiveAction?.Invoke();
    }

    [RelayCommand]
    private void MarkRead()
    {
        if (HasMessageOrSaysWhy()) MarkReadAction?.Invoke();
    }

    [RelayCommand]
    private void MarkUnread()
    {
        if (HasMessageOrSaysWhy()) MarkUnreadAction?.Invoke();
    }

    [RelayCommand]
    private void GrabAddresses()
    {
        if (HasMessageOrSaysWhy()) GrabAddressesAction?.Invoke();
    }

    [RelayCommand]
    private void CreateRuleFromMessage()
    {
        if (HasMessageOrSaysWhy()) CreateRuleAction?.Invoke();
    }

    [RelayCommand]
    private void ManageRules() => ManageRulesAction?.Invoke();

    [RelayCommand]
    private Task OpenAttachment(AttachmentModel? attachment) =>
        HasMessageOrSaysWhy() && OpenAttachmentAction is { } run ? run(attachment) : Task.CompletedTask;

    [RelayCommand]
    private Task SaveAttachment(AttachmentModel? attachment) =>
        HasMessageOrSaysWhy() && SaveAttachmentAction is { } run ? run(attachment) : Task.CompletedTask;

    [RelayCommand]
    private Task SaveAllAttachments() =>
        HasMessageOrSaysWhy() && SaveAllAttachmentsAction is { } run ? run() : Task.CompletedTask;

    [RelayCommand]
    private Task CopyAttachment(AttachmentModel? attachment) =>
        HasMessageOrSaysWhy() && CopyAttachmentAction is { } run ? run(attachment) : Task.CompletedTask;

    [RelayCommand]
    private Task CopyAllAttachments() =>
        HasMessageOrSaysWhy() && CopyAllAttachmentsAction is { } run ? run() : Task.CompletedTask;

    [RelayCommand]
    private Task SaveMessage() => HasMessageOrSaysWhy() && SaveAction is { } run ? run() : Task.CompletedTask;

    [RelayCommand]
    private Task SaveMessageAs() => HasMessageOrSaysWhy() && SaveAsAction is { } run ? run() : Task.CompletedTask;

    [RelayCommand]
    private Task PrintMessage() => HasMessageOrSaysWhy() && PrintAction is { } run ? run() : Task.CompletedTask;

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
