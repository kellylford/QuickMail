using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using MimeKit;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.ViewModels;

// What the Message menu shows as unavailable (#1478). Each condition is the one its command itself declines
// on, so the two agree. Only the menu asks: the keys, the toolbar and the Command Palette run the commands
// as before, and those still say why they did nothing.
public partial class MainViewModel
{
    /// <summary>Backs the Message menu's items. Everything is available until the menu first opens.</summary>
    [ObservableProperty]
    private MessageMenuState _messageMenu = new();

    /// <summary>
    /// Works out <see cref="MessageMenu"/> as the menu opens, and again if
    /// <see cref="WatchMessageMenu"/> says it may have changed. An item is unavailable only when it is known
    /// here that choosing it would do nothing. When only the server or the store can say, such as whether the
    /// Trash or the Outbox is empty, it stays available, and the command says what it found.
    /// </summary>
    /// <param name="pasteInto">The folder Paste Messages would paste into, which only the View knows.</param>
    public void RefreshMessageMenu(MailFolderModel? pasteInto)
    {
        RefreshWatchTarget();
        var target   = CurrentMessageTarget();
        var none     = target.Messages.Count == 0;
        // A message waiting in the Outbox can't be answered or archived: those commands point to compose.
        var noAnswer = target.One is null || IsOutboxRow(target.One);

        MessageMenu = new MessageMenuState
        {
            Reply         = noAnswer || IsRunning(ReplyCommand),
            ReplyAll      = noAnswer || IsRunning(ReplyAllCommand),
            Forward       = noAnswer || IsRunning(ForwardCommand),
            EditAsNew     = noAnswer || IsRunning(EditAsNewMessageCommand),
            OpenInWindow  = target.One is null,
            OpenInTab     = target.One is null || IsOnShowInItsTab(target),
            Delete        = none || IsRunning(DeleteMessageCommand),
            Archive       = noAnswer || !target.Messages.Any(CanArchive) || IsRunning(ArchiveMessageCommand),
            MarkRead      = !WouldChangeReadState(target.ForMarkAsRead(LoadedMessages), isRead: true),
            MarkUnread    = !WouldChangeReadState(target.Messages, isRead: false),
            EmptyTrash    = _emptyTrashQuestion != null || IsSearchFiltering || AccountsToEmpty().Accounts.Count == 0
                            || IsRunning(EmptyTrashCommand),
            SendReceive   = IsSendReceiveRunning || Accounts.Count == 0,
            SendOutbox    = !ShowOutboxFolder || IsRunning(SendOutboxNowCommand),
            Watch         = !HasWatchTarget,
            FileInFolder  = none || CachedFolders.Count == 0,
            CopyOrCut     = none,
            Paste         = !CanPasteInto(pasteInto),
            GrabAddresses = !IsMessageOpen || MessageDetail is not { } open || GrabbableAddresses(open).Count == 0,
            CreateRule    = !CreateRuleFromMessageCommand.CanExecute(null),
        };
    }

    private Action? _messageMenuChanged;

    /// <summary>Whether <see cref="WatchMessageMenu"/> is in effect: the Message menu is open.</summary>
    internal bool IsMessageMenuWatched => _messageMenuChanged != null;

    /// <summary>
    /// While the Message menu is open, calls <paramref name="changed"/> when something the user is not doing
    /// there may have changed what <see cref="RefreshMessageMenu"/> finds: a command finishing, the message
    /// arriving or closing, or an account's folders arriving. Until <see cref="StopWatchingMessageMenu"/>.
    /// </summary>
    internal void WatchMessageMenu(Action changed)
    {
        StopWatchingMessageMenu();
        _messageMenuChanged = changed;
        PropertyChanged += OnMessageMenuPropertyChanged;
        foreach (var command in MessageMenuCommands()) command.CanExecuteChanged += OnMessageMenuCommandChanged;
    }

    internal void StopWatchingMessageMenu()
    {
        if (_messageMenuChanged == null) return;
        _messageMenuChanged = null;
        PropertyChanged -= OnMessageMenuPropertyChanged;
        foreach (var command in MessageMenuCommands()) command.CanExecuteChanged -= OnMessageMenuCommandChanged;
    }

    // Those RefreshMessageMenu asks.
    private ICommand[] MessageMenuCommands() =>
        [ReplyCommand, ReplyAllCommand, ForwardCommand, EditAsNewMessageCommand, DeleteMessageCommand,
         ArchiveMessageCommand, EmptyTrashCommand, SendOutboxNowCommand, CreateRuleFromMessageCommand];

    private void OnMessageMenuCommandChanged(object? sender, EventArgs e) => _messageMenuChanged?.Invoke();

    private void OnMessageMenuPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IsMessageOpen) or nameof(MessageDetail) or nameof(SelectedMessage)
            or nameof(IsSendReceiveRunning) or nameof(IsPasteInProgress))
            _messageMenuChanged?.Invoke();
    }

    // For the commands that don't start a second time while they are running.
    private static bool IsRunning(ICommand command) => !command.CanExecute(null);

    /// <summary>Open in New Tab from the tab the message is already in, which leaves everything as it is
    /// (see <see cref="OpenMessageTab"/>).</summary>
    private bool IsOnShowInItsTab(MessageTarget target) =>
        target is { IsOpenMessage: true, One: { } message }
        && ActiveTab is MessageTabViewModel tab && IsSameMessage(tab.Summary, message)
        && LoadedDetailFor(message) != null;

    // As ArchiveMessagesAsync skips a message.
    private bool CanArchive(MailMessageSummary message) =>
        ResolveArchiveFolder(message.AccountId) is { } archive
        && !archive.FullName.Equals(message.FolderName, StringComparison.OrdinalIgnoreCase);

    // As PasteMessagesAsync decides, without forgetting the copy. It only asks whether the clipboard holds
    // messages QuickMail copied, which never waits: reading them needs the clipboard opened, and another program
    // can be holding it.
    private bool CanPasteInto(MailFolderModel? folder) =>
        !IsPasteInProgress
        && MessageClipboard.Plan(folder, IsVirtualFolder) is MessagePasteKind.Copy or MessagePasteKind.Move
        && _clipboard?.HasMarker() != false;

    /// <summary>The addresses Grab Addresses from Message offers.</summary>
    internal static List<(string Name, string Address)> GrabbableAddresses(MailMessageDetail detail)
    {
        var list = new InternetAddressList();
        AddressParser.AddAddresses(list, detail.From);
        AddressParser.AddAddresses(list, detail.To);
        AddressParser.AddAddresses(list, detail.Cc);

        return list.OfType<MailboxAddress>()
            .Select(a => (Name: a.Name ?? string.Empty, a.Address))
            .DistinctBy(x => x.Address, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
