using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>
/// The Outbox virtual folder (#637): every draft waiting to upload and message waiting to send,
/// across all accounts, read from the local queue. Enter reopens a row in the compose window;
/// Delete removes it from the queue; Send Outbox Now drains it on demand.
/// </summary>
public partial class MainViewModel
{
    private readonly IOutboxService? _outbox;

    /// <summary>
    /// Mail written while the server could not be reached (#637): drafts waiting to upload and
    /// messages waiting to send, across all accounts, read from the local store only. Deliberately
    /// absent from <see cref="AllVirtualFolders"/>: it is never a startup folder and never the
    /// subject of a saved view. Not shown in --online mode, which has no store to queue into.
    /// </summary>
    // "\0" rather than " ": a fixed one-character escape, so it cannot swallow a following hex
    // digit the way "\x00" can (see the sentinel comment in MainViewModel.cs). Same NUL either way.
    // It stays one static object, translated name and all: code compares it by reference and
    // keeps its UnreadCount on it. The name is read once, when MainViewModel first loads, which
    // is after UiLanguage.Apply in App.OnStartup, so it comes out in the user's language. A test
    // that switches UI culture must not be the first to touch MainViewModel.
    public static readonly MailFolderModel OutboxFolder = new()
    {
        FullName    = "\0Outbox",
        DisplayName = Strings.MainVmParts_OutboxFolderName,
        Kind        = SpecialFolderKind.Outbox,
    };

    /// <summary>What every message command other than Enter and Delete says on an Outbox row.</summary>
    internal static string OutboxRowHint => Strings.MainVmParts_OutboxRowHint;

    /// <summary>True when the Outbox exists at all: a queue is wired and there is a store behind it.</summary>
    private bool ShowOutboxFolder => !OnlineMode && _outbox is { IsAvailable: true };

    /// <summary>True when the Outbox folder is selected; the window routes Enter to <see cref="OpenOutboxItemCommand"/>.</summary>
    public bool IsSelectedFolderOutbox =>
        SelectedFolder != null &&
        string.Equals(SelectedFolder.FullName, OutboxFolder.FullName, StringComparison.Ordinal);

    private static bool IsOutboxRow(MailMessageSummary? summary)
        => summary != null && string.Equals(summary.FolderName, OutboxFolder.FullName, StringComparison.Ordinal);

    // True while a Send Outbox Now is in flight, so its outcome is announced as the result of the
    // user's action; automatic drains are background progress.
    private bool _manualOutboxDrain;

    // True while Delete is removing rows itself, so the queue's Changed event does not relist the
    // Outbox out from under the removal (the real service raises it inline on the UI thread).
    private bool _suppressOutboxRelist;

    /// <summary>
    /// The queue as message rows. The state leads the subject ("Waiting to send: Lunch Friday") so
    /// it is shown and spoken under every row layout — the preview column can be turned off, the
    /// subject cannot. From is the account the message leaves from, which for outgoing mail is the
    /// "who" that matters.
    /// </summary>
    private async Task<List<MailMessageSummary>> BuildOutboxSummariesAsync()
    {
        if (_outbox == null) return [];
        var items = await _outbox.ListAsync();
        var labels = Accounts.ToDictionary(a => a.Id, a => a.AccountLabel);
        return items.Select(i => new MailMessageSummary
        {
            MessageId         = i.Id,
            AccountId         = i.AccountId,
            FolderName        = OutboxFolder.FullName,
            FolderDisplayName = OutboxFolder.DisplayName,
            From              = labels.GetValueOrDefault(i.AccountId, Strings.MainVmParts_UnknownAccount),
            To                = i.To,
            Subject           = StringsHelper.Format(Strings.MainVmParts_OutboxRowSubject, i.StateDisplay, i.Subject),
            Date              = i.CreatedUtc,
            IsRead            = true,
            HasAttachments    = i.HasAttachments,
            Preview           = i.StateDisplay,
        }).ToList();
    }

    private async Task FetchOutboxAsync()
    {
        var loadVersion = Interlocked.Increment(ref _folderLoadVersion);
        var expectedFolder = SelectedFolder;
        ClearMessagesUnlessReloading();
        StatusText = Strings.MainVmParts_LoadingOutbox;
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        try
        {
            var rows = await BuildOutboxSummariesAsync();
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            SetMessages(rows);
            StatusText = OutboxCountText(Messages.Count);
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = Strings.MainVmParts_OutboxLoadCancelled;
        }
        catch (Exception ex)
        {
            LogService.Log("FetchOutbox failed", ex);
            StatusText = Strings.MainVmParts_OutboxLoadFailed;
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    private static string OutboxCountText(int n)
        => n == 0 ? Strings.MainVmParts_OutboxEmpty : StringsHelper.Count(n, Strings.MainVmParts_OutboxItemCount_One, Strings.MainVmParts_OutboxItemCount_Other);

    /// <summary>
    /// Refreshes the Outbox listing in place after the queue changed, keeping the user's selection
    /// (by row id, else by position) instead of clearing the list out from under their focus — a
    /// drain flips each row through "Sending…" and the listing follows.
    /// </summary>
    private async Task RelistOutboxPreservingSelectionAsync()
    {
        if (!IsSelectedFolderOutbox) return;
        var selectedId = SelectedMessage?.MessageId;
        var selectedIndex = SelectedMessage != null ? Messages.IndexOf(SelectedMessage) : -1;

        List<MailMessageSummary> rows;
        try { rows = await BuildOutboxSummariesAsync(); }
        catch (Exception ex) { LogService.Log("Outbox relist", ex); return; }
        if (!IsSelectedFolderOutbox) return;

        SetMessages(rows);
        StatusText = OutboxCountText(Messages.Count);
        if (Messages.Count == 0) { SelectedMessage = null; return; }

        var byId = selectedId == null ? null : Messages.FirstOrDefault(m => m.MessageId == selectedId);
        SelectedMessage = byId ?? Messages[Math.Clamp(selectedIndex, 0, Messages.Count - 1)];
    }

    /// <summary>
    /// Puts the queue length on the Outbox tree node. A local read, so it runs before any connect
    /// and again on every change. The node words it "waiting", never "unread".
    /// </summary>
    private async Task RefreshOutboxCountAsync()
    {
        if (!ShowOutboxFolder) return;
        int count;
        try { count = await _outbox!.CountAsync(); }
        catch (Exception ex) { LogService.Log("Outbox: count", ex); return; }

        OutboxFolder.UnreadCount = count;
        var node = FolderTree == null ? null
            : FlattenAllNodes(FolderTree).FirstOrDefault(n => ReferenceEquals(n.Folder, OutboxFolder));
        node?.NotifyUnreadChanged();
    }

    /// <summary>Enter on an Outbox row: reopen it in the compose window, with everything it was saved with.</summary>
    [RelayCommand]
    private async Task OpenOutboxItemAsync(MailMessageSummary? item)
    {
        var id = item?.MessageId;
        if (id == null || _outbox == null) return;
        if (!IsOutboxRow(item))
        {
            // Another folder's row, still listed while the Outbox loads.
            SetStatus(Strings.MainVm_MessageNotInOutbox, AnnouncementCategory.Result);
            return;
        }

        ComposeModel? compose;
        try { compose = await _outbox.LoadComposeAsync(id); }
        catch (Exception ex)
        {
            LogService.Log("Outbox: open item", ex);
            SetStatus(Strings.MainVmParts_OutboxItemOpenFailed, AnnouncementCategory.Result);
            return;
        }

        if (compose == null)
        {
            // Sent or removed since the list was drawn.
            SetStatus(Strings.MainVmParts_OutboxItemGone, AnnouncementCategory.Result);
            await RelistOutboxPreservingSelectionAsync();
            return;
        }
        // Held from here until the compose window closes, so no drain sends it from under the edit.
        _outbox.Hold(id);
        ComposeRequested?.Invoke(compose);
    }

    /// <summary>
    /// Delete on Outbox rows. Unlike an ordinary delete this asks first: there is no Trash to get
    /// the message back from, and it has never been anywhere but this computer. False when nothing
    /// was removed because the user answered No; <paramref name="beforeRemoval"/> runs only after Yes,
    /// before the first await, as <see cref="DeleteMessagesAsync"/> promises its callers (#1282).
    /// </summary>
    private async Task<bool> RemoveOutboxItemsAsync(IReadOnlyList<MailMessageSummary> rows, Action? beforeRemoval = null)
    {
        if (_outbox == null || rows.Count == 0) return false;

        var n = rows.Count;
        var prompt = StringsHelper.Count(n, Strings.MainVmParts_OutboxRemoveQuestion_One, Strings.MainVmParts_OutboxRemoveQuestion_Other);
        if (ConfirmationRequested != null && !ConfirmationRequested(prompt, Strings.MainVmParts_OutboxRemoveTitle))
            return false;
        beforeRemoval?.Invoke();

        var minIdx = rows.Min(m => Messages.IndexOf(m));
        _suppressOutboxRelist = true;
        try
        {
            foreach (var row in rows)
            {
                Messages.Remove(row);
                try { await _outbox.RemoveAsync(row.MessageId); }
                catch (Exception ex) { LogService.Log($"Outbox: remove {row.MessageId}", ex); }
            }
        }
        finally
        {
            _suppressOutboxRelist = false;
        }
        var removedIds = new HashSet<string>(rows.Select(r => r.MessageId), StringComparer.Ordinal);
        _rawMessages.RemoveAll(m => IsOutboxRow(m) && removedIds.Contains(m.MessageId));
        RebuildActiveGroupView();

        if (ViewMode == ViewMode.Messages && Messages.Count > 0)
        {
            SelectedMessage = Messages[Math.Max(0, Math.Min(minIdx, Messages.Count - 1))];
            MessageListFocusRequested?.Invoke();
        }
        else
        {
            SelectedMessage = null;
        }

        await RefreshOutboxCountAsync();
        _sounds?.Play(SoundEvent.MessageDeleted);
        SetStatus(StringsHelper.Count(n, Strings.MainVmParts_OutboxItemsRemoved_One, Strings.MainVmParts_OutboxItemsRemoved_Other), AnnouncementCategory.MessageAction);
        return true;
    }

    /// <summary>Send Outbox Now: a drain that ignores backoff, retries failed rows, and does not wait for a connectivity signal.</summary>
    [RelayCommand]
    private Task SendOutboxNowAsync() => DrainOutboxNowAsync(sayWhenEmpty: true);

    private async Task DrainOutboxNowAsync(bool sayWhenEmpty)
    {
        if (!ShowOutboxFolder) return;
        SetStatus(Strings.MainVmParts_SendingOutbox, AnnouncementCategory.Status);
        if (await ForceDrainAsync(sayWhenEmpty) is { } text)
            SetStatus(text, AnnouncementCategory.Result);
    }

    /// <summary>
    /// The forced drain behind Send Outbox Now and Send and Receive. Returns what to say when the drain
    /// reached no outcome (waiting for sign-in, unreachable, busy, empty), or null when the FlushCompleted
    /// handler has the outcome to say.
    /// </summary>
    /// <param name="sayWhenEmpty">False for Send and Receive (#874), which does not report an empty
    /// Outbox: there is nearly always nothing waiting, and it would be said on every press.</param>
    private async Task<string?> ForceDrainAsync(bool sayWhenEmpty)
    {
        OutboxFlushResult result;
        _manualOutboxDrain = true;
        try { result = await _outbox!.FlushAsync(force: true); }
        catch (Exception ex)
        {
            LogService.Log("Outbox: Send Outbox Now", ex);
            return StringsHelper.Format(Strings.MainVmParts_OutboxError, ex.Message);
        }
        finally { _manualOutboxDrain = false; }

        if (result.Any) return null;
        return result.AwaitingSignIn > 0 ? Strings.MainVmParts_OutboxAwaitingSignIn
            : result.Deferred > 0 ? Strings.MainVmParts_OutboxDeferred
            : result.Skipped > 0 ? Strings.MainVmParts_OutboxBusy
            : sayWhenEmpty ? Strings.MainVmParts_OutboxEmpty
            : null;
    }

    // Set while Send and Receive drains the Outbox (#874). The drain's outcome is then kept here rather
    // than said: Send and Receive says it in its one closing sentence, with what arrived. Said on its
    // own, the next status line replaced it before it was spoken.
    private bool _sendReceiveDrain;
    private string? _sendReceiveDrainSummary;

    /// <summary>The fallback sync tick's drain: never lets a queue problem stop the sweep.</summary>
    private async Task DrainOutboxQuietlyAsync(CancellationToken ct)
    {
        if (!ShowOutboxFolder) return;
        try { await _outbox!.FlushAsync(ct: ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Log("Outbox: fallback-tick drain", ex); }
    }

    private void OnOutboxChanged() => _ui.Post(() =>
    {
        if (_suppressOutboxRelist) return;
        RefreshOutboxCountAsync().LogFaults("Outbox count");
        RelistOutboxPreservingSelectionAsync().LogFaults("Outbox relist");
    });

    private void OnOutboxFlushCompleted(OutboxFlushResult result)
    {
        // Read on the raising thread: the manual command's own await is what clears it, and that
        // continuation cannot run before this handler returns.
        var category = _manualOutboxDrain ? AnnouncementCategory.Result : AnnouncementCategory.Status;
        // One of each per drain, as the sentence is, however many messages went. A failure is said last,
        // so it's what is left in the ear. Only Send Outbox Now answers something the person just did.
        if (result.Sent > 0) _sounds?.Play(SoundEvent.MessageSent, background: !_manualOutboxDrain);
        if (result.FailedSends > 0) _sounds?.Play(SoundEvent.SendFailed, background: !_manualOutboxDrain);
        if (_sendReceiveDrain)
        {
            _sendReceiveDrainSummary = SummariseFlush(result);
            _ui.Post(() => RefreshOutboxCountAsync().LogFaults("Outbox count"));
            return;
        }
        _ui.Post(() =>
        {
            SetStatus(SummariseFlush(result), category);
            RefreshOutboxCountAsync().LogFaults("Outbox count");
        });
    }

    /// <summary>One sentence per drain, never one per item: "Outbox: 2 messages sent, 1 draft uploaded."</summary>
    internal static string SummariseFlush(OutboxFlushResult r)
    {
        var sent = r.Sent > 0
            ? StringsHelper.Count(r.Sent, Strings.MainVmParts_OutboxMessagesSent_One, Strings.MainVmParts_OutboxMessagesSent_Other)
            : null;
        var uploaded = r.DraftsUploaded > 0
            ? StringsHelper.Count(r.DraftsUploaded, Strings.MainVmParts_OutboxDraftsUploaded_One, Strings.MainVmParts_OutboxDraftsUploaded_Other)
            : null;
        var text = sent is not null && uploaded is not null
                ? StringsHelper.Format(Strings.MainVmParts_OutboxFlushedTwo, sent, uploaded)
            : (sent ?? uploaded) is { } one
                ? StringsHelper.Format(Strings.MainVmParts_OutboxFlushedOne, one)
            : Strings.MainVmParts_OutboxFlushedNothing;
        if (r.Failed > 0)
            text += " " + StringsHelper.Format(Strings.MainVmParts_OutboxFlushFailed, r.Failed);
        if (r.AwaitingSignIn > 0)
            text += " " + StringsHelper.Count(r.AwaitingSignIn, Strings.MainVmParts_OutboxFlushAwaitingSignIn_One, Strings.MainVmParts_OutboxFlushAwaitingSignIn_Other);
        return text;
    }
}
