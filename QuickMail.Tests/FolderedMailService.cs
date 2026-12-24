using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.Tests;

/// <summary>
/// Shared test <see cref="IMailService"/> whose folders and messages are supplied per account, so a
/// test can stand up a <see cref="ViewModels.MainViewModel"/> with a known folder tree without a real
/// backend. Extracted from AllArchiveVirtualFolderTests (#452) so the shared-mailbox tests (#31) can
/// reuse it. Everything except folder/message lookup is an inert no-op.
/// </summary>
internal sealed class FolderedMailService : IMailService
{
    private readonly Dictionary<Guid, List<MailFolderModel>> _folders;
    private readonly Dictionary<(Guid, string), List<MailMessageSummary>> _messages;

    public FolderedMailService(
        Dictionary<Guid, List<MailFolderModel>> folders,
        Dictionary<(Guid, string), List<MailMessageSummary>> messages)
    {
        _folders  = folders;
        _messages = messages;
    }

    public Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
        Task.FromResult(_folders.TryGetValue(accountId, out var f) ? new List<MailFolderModel>(f) : []);

    public Task<List<MailMessageSummary>> GetMessageSummariesAsync(
        Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) =>
        Task.FromResult(_messages.TryGetValue((accountId, folderName), out var m)
            ? new List<MailMessageSummary>(m) : []);

    public Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(Guid accountId, string folderName, DateTime since, CancellationToken ct = default)
        => GetMessageSummariesAsync(accountId, folderName, int.MaxValue, ct);

    public Task ConnectAsync(AccountModel account, string? password = null, CancellationToken ct = default) => Task.CompletedTask;
    public bool IsConnected(Guid accountId) => true;
    public Task DisconnectAsync(Guid accountId, CancellationToken ct = default) => Task.CompletedTask;
    public Task<List<MailMessageSummary>> GetMessagesSinceAsync(Guid accountId, string folderName, string sinceMessageId, int initialCount, CancellationToken ct = default) => Task.FromResult(new List<MailMessageSummary>());
    public Task<MailMessageDetail> GetMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) => Task.FromResult(new MailMessageDetail());
    public Task<MailMessageDetail> PrefetchMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) => Task.FromResult(new MailMessageDetail());
    public Task MarkReadAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) => Task.CompletedTask;
    public Task MarkReadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) => Task.CompletedTask;
    public Task MarkUnreadBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default) => Task.CompletedTask;
    public Task SetMessageFlaggedAsync(Guid accountId, string folderName, string messageId, bool flagged, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>Messages put in Trash, as (account, folder, id).</summary>
    public List<(Guid AccountId, string Folder, string Id)> Trashed { get; } = new();

    public Task MoveToTrashAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
    {
        Trashed.Add((accountId, folderName, messageId));
        return Task.CompletedTask;
    }

    /// <summary>Accounts that cannot take messages from another account, as Microsoft 365 cannot yet.</summary>
    public HashSet<Guid> CannotAppend { get; } = new();

    /// <summary>Message-Ids of originals to refuse when appended, to make a transfer stop partway.</summary>
    public HashSet<string> FailAppendOf { get; } = new();

    /// <summary>Every message added from another account, with the state it was given.</summary>
    public List<(Guid AccountId, string Folder, string Subject, bool IsRead, bool IsFlagged, DateTimeOffset Received)> Appended { get; } = new();

    public bool CanAppendMessages(Guid accountId) => !CannotAppend.Contains(accountId);

    /// <summary>When set, every append waits for it: lets a test act while a transfer is under way.</summary>
    public TaskCompletionSource? AppendGate { get; set; }

    public async Task AppendMessageAsync(Guid accountId, string folderName, Stream original, bool isRead, bool isFlagged,
                                         DateTimeOffset received, CancellationToken ct = default)
    {
        if (AppendGate is { } gate) await gate.Task;
        var message = await MimeKit.MimeMessage.LoadAsync(original, ct);
        if (message.MessageId is { } id && FailAppendOf.Contains(id))
            throw new InvalidOperationException("the other server said no");
        Appended.Add((accountId, folderName, message.Subject, isRead, isFlagged, received));
    }
    /// <summary>When set, putting messages in Trash fails, as a dropped connection to the source would.</summary>
    public bool FailTrash { get; set; }

    /// <summary>Accounts with no Trash folder: putting their messages in Trash throws, as IMAP does (#999).</summary>
    public HashSet<Guid> NoTrash { get; } = new();

    public Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        if (FailTrash) return Task.FromException(new InvalidOperationException("connection lost"));
        if (NoTrash.Contains(accountId)) return Task.FromException(new TrashFolderNotFoundException());
        foreach (var id in messageIds) Trashed.Add((accountId, folderName, id));
        return Task.CompletedTask;
    }
    /// <summary>Messages deleted outright, as (account, folder, id).</summary>
    public List<(Guid AccountId, string Folder, string Id)> PermanentlyDeleted { get; } = new();

    public Task PermanentlyDeleteBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
    {
        foreach (var id in messageIds) PermanentlyDeleted.Add((accountId, folderName, id));
        return Task.CompletedTask;
    }
    public Task NoOpAsync(Guid accountId, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>
    /// Each account's Trash count as the server reports it. An account not here can't be counted (the
    /// call throws, as a dropped connection would), so the Empty Trash question falls back on the
    /// cached count for it, as it did before it asked the server (#1325).
    /// </summary>
    public Dictionary<Guid, int> TrashCounts { get; } = new();

    public Task<int> CountTrashMessagesAsync(Guid accountId, CancellationToken ct = default) =>
        TrashCounts.TryGetValue(accountId, out var n)
            ? Task.FromResult(n)
            : Task.FromException<int>(new InvalidOperationException("connection lost"));
    /// <summary>Accounts whose Trash was emptied, in order.</summary>
    public List<Guid> EmptiedTrash { get; } = new();

    /// <summary>
    /// Accounts whose Trash lookup finds none but whose Trash exists by the time it is emptied, as when
    /// one is made in webmail while the question is open.
    /// </summary>
    public HashSet<Guid> TrashAppearsBeforeEmptying { get; } = new();

    /// <summary>The Trash folders emptied by name, in order.</summary>
    public List<string> EmptiedFolders { get; } = new();

    // As ImapMailService does: only the folder asked about, and only while it is still the Trash.
    public Task<int> EmptyTrashFolderAsync(Guid accountId, string folderName, CancellationToken ct = default)
    {
        if (TrashFolders.TryGetValue(accountId, out var now) && now.FullName != folderName)
            throw new TrashFolderChangedException();
        EmptiedFolders.Add(folderName);
        return EmptyTrashAsync(accountId, ct);
    }

    /// <summary>When set, emptying Trash waits for it, as a slow server would.</summary>
    public TaskCompletionSource? HoldEmptyTrash { get; set; }

    public async Task<int> EmptyTrashAsync(Guid accountId, CancellationToken ct = default)
    {
        if (HoldEmptyTrash is { } hold) await hold.Task;
        // As ImapMailService does, which looks the Trash up again when it empties it.
        if ((NoTrashAccounts.Contains(accountId) || BackendFindsNoTrash.Contains(accountId))
            && !TrashAppearsBeforeEmptying.Contains(accountId))
            throw new TrashFolderNotFoundException();
        EmptiedTrash.Add(accountId);
        return 0;
    }
    public Task<IList<string>> GetFolderMessageIdsAsync(Guid accountId, string folderName, CancellationToken ct = default) => Task.FromResult<IList<string>>(Array.Empty<string>());
    public Task<IReadOnlyList<(string Id, DateTimeOffset ReceivedUtc, bool IsRead)>> GetFolderMessageIdDatesAsync(Guid accountId, string folderName, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<(string, DateTimeOffset, bool)>>([]);
    public Task<IReadOnlyDictionary<string, string>> FetchPreviewsAsync(Guid accountId, string folderName, IList<string> messageIds, int maxLines, CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    public Task<int> PollAsync(Guid accountId, string folderName, CancellationToken ct = default) => Task.FromResult(0);
    public Task<(int Total, int Unread)> GetInboxStatusAsync(Guid accountId, CancellationToken ct = default) => Task.FromResult((0, 0));
    public Task<string?> FindDraftsFolderNameAsync(Guid accountId, CancellationToken ct = default) => Task.FromResult<string?>(null);
    public Task<string> AppendDraftAsync(Guid accountId, ComposeModel draft, string? replaceMessageId, CancellationToken ct = default) => Task.FromResult("0");
    public Task AppendToSentAsync(Guid accountId, ComposeModel sent, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>When set, attachment downloads fail as an unreachable server would.</summary>
    public bool FailDownloads { get; set; }

    /// <summary>Part specifiers downloaded, in order.</summary>
    public List<string> Downloads { get; } = new();

    public Task<byte[]> DownloadAttachmentAsync(Guid accountId, string folderName, string messageId, string partSpecifier, CancellationToken ct = default)
    {
        if (FailDownloads) return Task.FromException<byte[]>(new InvalidOperationException("server said no"));
        Downloads.Add(partSpecifier);
        return Task.FromResult(System.Text.Encoding.UTF8.GetBytes($"content of {partSpecifier}"));
    }
    /// <summary>Every move and copy asked for, in order, for tests that check what reached the server.</summary>
    public List<(string Op, Guid AccountId, string From, IReadOnlyList<string> Ids, string To)> Transfers { get; } = new();

    /// <summary>When set, moves and copies throw, as a server that refuses them would.</summary>
    public bool FailTransfers { get; set; }

    public Task CopyMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
        => Transfer("copy", accountId, folderName, messageIds, destinationFolder);
    /// <summary>Message ids whose original the "server" cannot provide, as POP3 can't once a message has left it.</summary>
    public HashSet<string> OriginalsUnavailable { get; } = new();

    /// <summary>How many originals have been downloaded.</summary>
    public int OriginalsFetched { get; private set; }

    /// <summary>Per message id, a gate its original download waits for.</summary>
    public Dictionary<string, TaskCompletionSource> OriginalGates { get; } = new();

    public async Task CopyOriginalMessageToAsync(Guid accountId, string folderName, string messageId, Stream destination, CancellationToken ct = default)
    {
        if (OriginalGates.TryGetValue(messageId, out var gate)) await gate.Task;
        if (OriginalsUnavailable.Contains(messageId))
            throw new MessageOriginalUnavailableException("This account cannot provide the original message.");
        OriginalsFetched++;
        var bytes = System.Text.Encoding.ASCII.GetBytes($"From: someone@example.com\r\nSubject: Subject {messageId}\r\nMessage-Id: <{messageId}@example.com>\r\n\r\nBody of {messageId}\r\n");
        await destination.WriteAsync(bytes, ct);
    }

    public Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
        => Transfer("move", accountId, folderName, messageIds, destinationFolder);

    private Task Transfer(string op, Guid accountId, string from, IList<string> ids, string to)
    {
        if (FailTransfers) return Task.FromException(new InvalidOperationException("server said no"));
        Transfers.Add((op, accountId, from, ids.ToList(), to));
        return Task.CompletedTask;
    }
    public Task CreateFolderAsync(Guid accountId, string? parentFolderName, string name, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>Folders deleted, as (account, folder).</summary>
    public List<(Guid AccountId, string Folder)> DeletedFolders { get; } = new();

    /// <summary>When set, deleting a folder waits for it, as a slow server would.</summary>
    public TaskCompletionSource? HoldFolderDelete { get; set; }

    /// <summary>Thrown by DeleteFolderAsync, before anything changes, as a backend's refusal is.</summary>
    public Exception? DeleteFolderRefusal { get; set; }

    /// <summary>Folders deleted with the caller's agreement to delete their mail for good (#1263).</summary>
    public List<(Guid AccountId, string Folder)> DeletedForGood { get; } = new();

    /// <summary>
    /// Accounts whose backend finds no Trash when it deletes a folder, whatever the lookup before the
    /// question said, as when that lookup timed out (#1263). Every <see cref="NoTrashAccounts"/> one too.
    /// </summary>
    public HashSet<Guid> BackendFindsNoTrash { get; } = new();

    public Task DeleteFolderAsync(Guid accountId, string folderName, CancellationToken ct = default)
        => DeleteFolderAsync(accountId, folderName, deleteMailIfNoTrash: false, ct);

    /// <summary>
    /// As ImapMailService does: with no Trash, a folder's mail is deleted only with the caller's
    /// agreement; without it nothing changes and <see cref="TrashFolderNotFoundException"/> is thrown.
    /// An empty folder has nothing to lose, so it is deleted either way.
    /// </summary>
    public async Task DeleteFolderAsync(Guid accountId, string folderName, bool deleteMailIfNoTrash, CancellationToken ct = default)
    {
        if (HoldFolderDelete is { } hold) await hold.Task;
        if (DeleteFolderRefusal is { } refusal) throw refusal;
        var noTrash = NoTrashAccounts.Contains(accountId) || BackendFindsNoTrash.Contains(accountId);
        var holdsMail = _messages.TryGetValue((accountId, folderName), out var mail) && mail.Count > 0;
        if (noTrash && holdsMail && !deleteMailIfNoTrash) throw new TrashFolderNotFoundException();
        DeletedFolders.Add((accountId, folderName));
        if (noTrash && holdsMail) DeletedForGood.Add((accountId, folderName));
    }

    /// <summary>
    /// Each account's Trash, as <see cref="FindTrashFolderAsync"/> reports it (#1211). An account in
    /// neither this nor <see cref="NoTrashAccounts"/> gets <see cref="TrashLookup.Fixed"/>, as a
    /// backend with no folder to name does.
    /// </summary>
    public Dictionary<Guid, TrashFolderInfo> TrashFolders { get; } = new();

    /// <summary>Accounts whose folders were listed and hold no Trash (#1263).</summary>
    public HashSet<Guid> NoTrashAccounts { get; } = new();

    /// <summary>Accounts whose Trash lookup throws, as a dropped connection does.</summary>
    public HashSet<Guid> TrashLookupFails { get; } = new();

    /// <summary>Accounts whose server refuses the folder list, so the lookup has no answer.</summary>
    public HashSet<Guid> TrashNotListed { get; } = new();

    /// <summary>When set, every Trash lookup waits for it, as a slow server keeps the user waiting.</summary>
    public TaskCompletionSource? HoldTrashLookup { get; set; }

    public async Task<TrashLookup> FindTrashFolderAsync(Guid accountId, CancellationToken ct = default)
    {
        if (HoldTrashLookup is { } hold) await hold.Task;
        if (TrashLookupFails.Contains(accountId)) throw new InvalidOperationException("connection lost");
        if (TrashNotListed.Contains(accountId)) return TrashLookup.Unknown;
        if (TrashFolders.TryGetValue(accountId, out var t)) return TrashLookup.Found(t);
        return NoTrashAccounts.Contains(accountId) ? TrashLookup.None : TrashLookup.Fixed;
    }
    /// <summary>Folder renames asked for, as (account, folder, new name) (#1083).</summary>
    public List<(Guid AccountId, string Folder, string NewName)> Renames { get; } = new();

    /// <summary>Set to make <see cref="RenameFolderAsync"/> fail as a server refusal would.</summary>
    public Exception? RenameFailure { get; set; }

    /// <summary>
    /// Renames in place, as a server would (#1083). A folder with a <see cref="MailFolderModel.ParentId"/>
    /// is named by id, as on Microsoft 365, and keeps it; any other is an IMAP path with a '/'
    /// separator, and it and every folder inside it get new paths. The listing gets new objects,
    /// as a fresh LIST would, so what the caller already holds is left for it to update.
    /// </summary>
    /// <summary>
    /// Set to rename and then fail anyway, as a server does that renames and then times out on what
    /// comes after (#1083 review): the caller must find the rename happened rather than report it failed.
    /// </summary>
    public Exception? FailAfterRenaming { get; set; }

    public Task<string> RenameFolderAsync(Guid accountId, string folderName, string newName, string? newParentFolderName, CancellationToken ct = default)
    {
        if (RenameFailure is { } failure) return Task.FromException<string>(failure);
        if (FailAfterRenaming is { } late)
        {
            FailAfterRenaming = null;
            return RenameFolderAsync(accountId, folderName, newName, newParentFolderName, ct)
                .ContinueWith<string>(_ => throw late, TaskScheduler.Default);
        }
        Renames.Add((accountId, folderName, newName));
        if (!_folders.TryGetValue(accountId, out var list)) return Task.FromResult(folderName);
        var index = list.FindIndex(f => string.Equals(f.FullName, folderName, StringComparison.Ordinal));
        if (index < 0) return Task.FromResult(folderName);

        static MailFolderModel Copy(MailFolderModel f, string fullName, string displayName) => new()
        {
            AccountId = f.AccountId, FullName = fullName, DisplayName = displayName, ParentId = f.ParentId,
            Kind = f.Kind, UnreadCount = f.UnreadCount, MessageCount = f.MessageCount,
            ExcludeFromAllMail = f.ExcludeFromAllMail, IsHeader = f.IsHeader, HierarchySeparator = f.HierarchySeparator,
        };

        var folder = list[index];
        if (folder.ParentId != null)
        {
            list[index] = Copy(folder, folder.FullName, newName);
            return Task.FromResult(folderName);
        }

        var cut = folderName.LastIndexOf('/');
        var newFullName = (cut < 0 ? string.Empty : folderName[..(cut + 1)]) + newName;
        for (int i = 0; i < list.Count; i++)
        {
            var f = list[i];
            if (string.Equals(f.FullName, folderName, StringComparison.Ordinal))
                list[i] = Copy(f, newFullName, newName);
            else if (f.FullName.StartsWith(folderName + "/", StringComparison.Ordinal))
                list[i] = Copy(f, newFullName + f.FullName[folderName.Length..], f.DisplayName);
        }
        return Task.FromResult(newFullName);
    }
    /// <summary>Folder moves and copies asked for, as (operation, account, folder, new parent).</summary>
    public List<(string Op, Guid AccountId, string Folder, string? Parent)> FolderOps { get; } = new();

    public Task MoveFolderAsync(Guid accountId, string folderName, string? newParentFolderName, CancellationToken ct = default)
    {
        FolderOps.Add(("move", accountId, folderName, newParentFolderName));
        return Task.CompletedTask;
    }

    public Task CopyFolderAsync(Guid accountId, string folderName, string? destinationParentName, CancellationToken ct = default)
    {
        FolderOps.Add(("copy", accountId, folderName, destinationParentName));
        return Task.CompletedTask;
    }
    public void StartWatchers(IReadOnlyList<AccountModel> accounts, CancellationToken ct = default) { }
    public void StopWatchers() { }
    public void Dispose() { }
}

