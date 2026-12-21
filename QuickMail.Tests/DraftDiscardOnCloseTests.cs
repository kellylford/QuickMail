using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #1349: No at "Save Draft?" left the copy auto-save had already written in Drafts. No now
/// removes what auto-save wrote, and only that. The rule, tested here against a Drafts folder that
/// behaves like the server's:
/// <list type="bullet">
/// <item>The user's draft is the one the window was opened from, or the last explicit Save Draft.
/// Auto-save never replaces or removes it; it writes and replaces only its own copy.</item>
/// <item>No removes the auto-saved copy, on the server and in an Outbox row only auto-save wrote.</item>
/// <item>An explicit save leaves one draft. So does closing with nothing unsaved (no question).</item>
/// </list>
/// </summary>
public class DraftDiscardOnCloseTests
{
    /// <summary>A Drafts folder: appends add a copy and remove the one replaced, deletes remove.</summary>
    private sealed class DraftsServer : StubImapMailServiceBase
    {
        private int _next;
        public List<string> Drafts { get; } = [];
        public Dictionary<string, string> Subjects { get; } = new(StringComparer.Ordinal);
        public List<string> PermanentlyDeleted { get; } = [];
        public List<string> Trashed { get; } = [];
        public Exception? AppendFailure { get; set; }
        /// <summary>When set, appends wait for it: a save still on the wire.</summary>
        public TaskCompletionSource? AppendGate { get; set; }
        /// <summary>When set, appends report no id, as an IMAP server without UIDPLUS does.</summary>
        public bool ReportNoId { get; set; }
        /// <summary>When set, deletes wait for it: a server slow to remove a copy.</summary>
        public TaskCompletionSource? DeleteGate { get; set; }

        public DraftsServer(params string[] existing) => Drafts.AddRange(existing);

        public override Task<string?> FindDraftsFolderNameAsync(Guid accountId, CancellationToken ct = default)
            => Task.FromResult<string?>("Drafts");

        public override async Task<string> AppendDraftAsync(Guid accountId, ComposeModel draft, string? replaceMessageId, CancellationToken ct = default)
        {
            if (AppendGate is { } gate) await gate.Task;
            if (AppendFailure is { } failure) throw failure;
            var id = $"uid-{++_next}";
            Drafts.Add(id);
            Subjects[id] = draft.Subject ?? string.Empty;
            if (!string.IsNullOrEmpty(replaceMessageId)) Drafts.Remove(replaceMessageId);
            return ReportNoId ? string.Empty : id;
        }

        public override async Task PermanentlyDeleteBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            if (DeleteGate is { } gate) await gate.Task;
            PermanentlyDeleted.AddRange(messageIds);
            Drafts.RemoveAll(messageIds.Contains);
        }

        public override Task MoveToTrashAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default)
        {
            Trashed.Add(messageId);
            Drafts.Remove(messageId);
            return Task.CompletedTask;
        }
    }

    private static readonly AccountModel Account = new() { Id = Guid.NewGuid(), Username = "me@example.com" };

    private static ComposeViewModel NewVm(DraftsServer server, StubOutboxService? outbox = null, ComposeModel? seed = null)
    {
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(), new StubCredentialService(),
            server, new StubTemplateService(), outbox: outbox);
        if (seed != null) vm.Seed(seed);
        vm.SenderAccount = Account;
        return vm;
    }

    private static ComposeModel OpenedDraft(string uid) => new()
    {
        Kind = ComposeKind.EditDraft, Subject = "Budget notes", Body = "as saved",
        DraftMessageId = uid, DraftFolderName = "Drafts", AccountId = Account.Id,
    };

    private static ComposeModel OpenedOutboxDraft(string outboxId) => new()
    {
        Kind = ComposeKind.EditDraft, Subject = "Kept offline", Body = "as saved",
        OutboxId = outboxId, AccountId = Account.Id,
    };

    // ── A new message ──────────────────────────────────────────────────────────

    [Fact]
    public async Task NoAfterAutoSaveRemovesTheAutoSavedCopy()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "Budget notes";
        await vm.AutoSaveAsync();
        Assert.Single(server.Drafts);

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Empty(server.Drafts);
    }

    [Fact]
    public async Task NoAfterSeveralAutoSavesLeavesNothing()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "v1";
        await vm.AutoSaveAsync();
        vm.Subject = "v2";
        await vm.AutoSaveAsync();
        Assert.Single(server.Drafts);   // the second auto-save replaced the first

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Empty(server.Drafts);
    }

    [Fact]
    public async Task NoAfterAnExplicitSaveKeepsThatSaveAndRemovesOnlyLaterAutoSaves()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "saved on purpose";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        var saved = Assert.Single(server.Drafts);

        vm.Subject = "typed after saving";
        await vm.AutoSaveAsync();
        Assert.Equal(2, server.Drafts.Count);   // auto-save wrote beside the saved draft
        Assert.Contains(saved, server.Drafts);

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Equal([saved], server.Drafts);
        Assert.Equal("saved on purpose", server.Subjects[saved]);
    }

    [Fact]
    public async Task NoWithNothingAutoSavedRemovesNothing()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "never saved";

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Empty(server.PermanentlyDeleted);
    }

    [Fact]
    public async Task TheRemovedCopyLeavesTheLocalCache()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        var forgotten = new List<(Guid, string, string)>();
        vm.ForgetCachedDraftAction = (a, f, id) => { forgotten.Add((a, f, id)); return Task.CompletedTask; };
        vm.Subject = "Budget notes";
        await vm.AutoSaveAsync();
        var auto = Assert.Single(server.Drafts);

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Equal([(Account.Id, "Drafts", auto)], forgotten);
    }

    // ── A draft opened from Drafts ─────────────────────────────────────────────

    [Fact]
    public async Task AutoSaveOfAnOpenedDraftDoesNotReplaceIt()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();

        Assert.Contains("orig", server.Drafts);
        Assert.Equal(2, server.Drafts.Count);
    }

    [Fact]
    public async Task NoOnAnOpenedDraftLeavesItAsItWasBeforeTheWindowOpened()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();
        vm.Body = "edited more";
        await vm.AutoSaveAsync();

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Equal(["orig"], server.Drafts);
        Assert.DoesNotContain("orig", server.PermanentlyDeleted);
    }

    [Fact]
    public async Task ExplicitSaveAfterAutoSaveLeavesOneDraft()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();

        vm.Subject = "final";
        await vm.SaveDraftCommand.ExecuteAsync(null);

        var only = Assert.Single(server.Drafts);
        Assert.Equal("final", server.Subjects[only]);
    }

    [Fact]
    public async Task ClosingWithNothingUnsavedAfterAutoSaveKeepsTheAutoSavedCopyAlone()
    {
        // Escape right after an auto-save closes without asking; the message as it stands is kept,
        // and the draft it was written beside does not stay as a second copy.
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();
        var auto = server.Drafts.Single(d => d != "orig");

        vm.KeepAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Equal([auto], server.Drafts);
    }

    [Fact]
    public async Task ClosingWithNothingUnsavedWithNoAutoSaveTouchesNothing()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));

        vm.KeepAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Equal(["orig"], server.Drafts);
        Assert.Empty(server.PermanentlyDeleted);
    }

    [Fact]
    public async Task SendRemovesTheDraftAndTheAutoSavedCopy()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        vm.SenderAccount = new AccountModel { Id = Account.Id, Username = "me@example.com", AuthType = AuthType.OAuth2Google };
        vm.To = "you@example.com";
        await vm.AutoSaveAsync();

        await vm.SendCommand.ExecuteAsync(null);

        Assert.True(vm.IsSent);
        Assert.Empty(server.Drafts);
    }

    // ── An auto-save still on the wire ─────────────────────────────────────────

    [Fact]
    public async Task AnAutoSaveLandingAfterNoIsRemovedWhenItLands()
    {
        var server = new DraftsServer { AppendGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var vm = NewVm(server);
        vm.Subject = "Budget notes";
        var saving = vm.AutoSaveAsync();

        vm.DiscardAutoSavedCopy();   // cancels the save, which is abandoned to its watcher
        await saving;
        server.AppendGate.SetResult();
        await vm.AbandonedDraftSave;
        await vm.PendingCloseWork;

        Assert.Empty(server.Drafts);
    }

    // ── On this computer (#637) ────────────────────────────────────────────────

    [Fact]
    public async Task NoRemovesAnOutboxRowOnlyAutoSaveWrote()
    {
        var server = new DraftsServer { AppendFailure = new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostUnreachable) };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        vm.Subject = "offline";
        await vm.AutoSaveAsync();
        var row = Assert.Single(outbox.Items).Id;

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Contains(row, outbox.Removed);
        Assert.DoesNotContain(row, outbox.Held);
    }

    [Fact]
    public async Task NoKeepsAnOutboxRowTheUserSaved()
    {
        var server = new DraftsServer { AppendFailure = new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostUnreachable) };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        vm.Subject = "saved offline";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
        var row = Assert.Single(outbox.Items).Id;

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.DoesNotContain(row, outbox.Removed);
    }

    [Fact]
    public async Task NoKeepsTheOutboxRowTheWindowWasOpenedFromEvenAfterAServerAutoSave()
    {
        var server = new DraftsServer();
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox, OpenedOutboxDraft("row-1"));
        vm.Body = "edited once online";
        await vm.AutoSaveAsync();
        Assert.Single(server.Drafts);
        Assert.DoesNotContain("row-1", outbox.Removed);   // the auto-saved copy does not replace the user's row

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Empty(server.Drafts);
        Assert.DoesNotContain("row-1", outbox.Removed);
    }

    [Fact]
    public async Task ExplicitSaveToTheServerDropsTheUsersOutboxRow()
    {
        var server = new DraftsServer();
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox, OpenedOutboxDraft("row-1"));
        vm.Body = "edited";
        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Contains("row-1", outbox.Removed);
        Assert.Single(server.Drafts);
    }

    // ── Every server copy reaches the Outbox (#1349) ───────────────────────────

    private static System.Net.Sockets.SocketException Unreachable() =>
        new((int)System.Net.Sockets.SocketError.HostUnreachable);

    [Fact]
    public async Task ADraftKeptOfflineAfterAnAutoSaveCarriesTheOlderServerCopy()
    {
        var server = new DraftsServer("orig");
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox, OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();
        var auto = server.Drafts.Single(d => d != "orig");

        server.AppendFailure = Unreachable();
        vm.Body = "edited offline";
        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
        var row = Assert.Single(outbox.Composes).Value;
        Assert.Equal(auto, row.DraftMessageId);
        Assert.Equal(["orig"], row.SupersededDraftIds);
    }

    [Fact]
    public async Task AMessageSentAfterAnAutoSaveNamesEveryServerCopy()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();
        var auto = server.Drafts.Single(d => d != "orig");

        // What a queued send stores: the Outbox trashes both copies once it goes out.
        var queued = vm.BuildComposeModel(Account.Id, forSending: true);

        Assert.Equal(auto, queued.DraftMessageId);
        Assert.Equal(["orig"], queued.SupersededDraftIds);
    }

    [Fact]
    public async Task AnExplicitSaveRemovesTheCopiesAnOutboxRowCarriedIn()
    {
        var server = new DraftsServer("orig", "auto-1");
        var outbox = new StubOutboxService();
        var seed = OpenedOutboxDraft("row-1");
        seed.DraftMessageId = "auto-1";
        seed.DraftFolderName = "Drafts";
        seed.SupersededDraftIds = ["orig"];
        var vm = NewVm(server, outbox, seed);
        vm.Body = "back online";

        await vm.SaveDraftCommand.ExecuteAsync(null);

        var only = Assert.Single(server.Drafts);
        Assert.NotEqual("orig", only);
        Assert.Contains("row-1", outbox.Removed);
    }

    // ── An auto-save landing after a clean close ───────────────────────────────

    private static ComposeViewModel QuickToAbandon(ComposeViewModel vm)
    {
        vm.DraftSaveTimeout = TimeSpan.FromMilliseconds(100);
        vm.DraftSaveAbandonGrace = TimeSpan.FromMilliseconds(100);
        return vm;
    }

    [Fact]
    public async Task ALateAutoSaveOlderThanTheDraftKeptOfflineIsRemovedAfterACleanClose()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new DraftsServer { AppendGate = gate };
        var outbox = new StubOutboxService();
        var vm = QuickToAbandon(NewVm(server, outbox));
        vm.Subject = "first words";
        await vm.AutoSaveAsync();   // hangs, is abandoned, and is kept on this computer
        var row = Assert.Single(outbox.Items).Id;

        server.AppendGate = null;
        server.AppendFailure = Unreachable();
        vm.Subject = "newer words";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
        Assert.False(vm.IsDirty);

        vm.KeepAutoSavedCopy();   // the window closes with nothing unsaved
        server.AppendFailure = null;
        gate.SetResult();         // the first auto-save lands, holding the older words
        await vm.AbandonedDraftSave;
        await vm.PendingCloseWork;

        Assert.Empty(server.Drafts);
        Assert.DoesNotContain(row, outbox.Removed);
        Assert.Equal("newer words", outbox.Composes[row].Subject);
    }

    [Fact]
    public async Task ALateAutoSaveAsNewAsTheDraftKeptOfflineLeavesTheRowAfterACleanClose()
    {
        // KeepAutoSavedCopy here stands for Yes at "Save Draft?": only auto-save kept this message, so
        // closing it asks (#1349).
        // Review finding 6: the row and the late copy hold the same edit. Once the window has closed
        // the row is released and may already be uploading, so it is the one that stays.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new DraftsServer { AppendGate = gate };
        var outbox = new StubOutboxService();
        var vm = QuickToAbandon(NewVm(server, outbox));
        vm.Subject = "the words";
        await vm.AutoSaveAsync();   // hangs, is abandoned, and is kept on this computer
        var row = Assert.Single(outbox.Items).Id;

        vm.KeepAutoSavedCopy();
        gate.SetResult();
        await vm.AbandonedDraftSave;
        await vm.PendingCloseWork;

        Assert.Empty(server.Drafts);
        Assert.DoesNotContain(row, outbox.Removed);
        Assert.Equal("the words", outbox.Composes[row].Subject);
    }

    [Fact]
    public async Task PendingCloseWorkWaitsForAnAutoSaveStillRunningAtNo()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new DraftsServer { AppendGate = gate };
        var vm = NewVm(server);
        vm.Subject = "Budget notes";
        var saving = vm.AutoSaveAsync();

        vm.DiscardAutoSavedCopy();
        var cleanUp = vm.PendingCloseWork;
        Assert.False(cleanUp.IsCompleted);   // the save it cancelled has not unwound yet

        gate.SetResult();
        await saving;
        await cleanUp;

        Assert.Empty(server.Drafts);
    }

    // ── Cancel at "Save Draft?" ────────────────────────────────────────────────

    [Fact]
    public async Task AutoSaveWorksAgainAfterACloseIsCancelled()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.CancelAutoSave();   // closing cancels auto-save before asking
        vm.ResumeAutoSave();   // Cancel at the question

        vm.Subject = "still writing";
        await vm.AutoSaveAsync();

        Assert.Single(server.Drafts);
    }

    [Fact]
    public async Task NoWhileAFailedAutoSaveIsBeingKeptOfflineRemovesThatRow()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        outbox.DuringEnqueue = vm.DiscardAutoSavedCopy;   // No, while the row is being written
        vm.Subject = "said no to this";

        await vm.AutoSaveAsync();
        await vm.PendingCloseWork;

        var (_, _, _, _, row) = Assert.Single(outbox.Enqueued);
        Assert.Contains(row, outbox.Removed);
        Assert.Empty(outbox.Items);
        Assert.Empty(outbox.Held);
    }

    [Fact]
    public async Task ACleanCloseLeavesTheServerCopiesToANewerRowThatReplacesThem()
    {
        var server = new DraftsServer("orig");
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox, OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();
        var auto = server.Drafts.Single(d => d != "orig");
        server.AppendFailure = Unreachable();
        vm.Body = "edited offline";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        var row = Assert.Single(outbox.Items).Id;

        vm.KeepAutoSavedCopy();
        await vm.PendingCloseWork;

        // The row replaces the auto-saved copy and removes the opened draft when it uploads.
        Assert.Equal(["orig", auto], server.Drafts);
        Assert.DoesNotContain(row, outbox.Removed);
        Assert.Equal(auto, outbox.Composes[row].DraftMessageId);
        Assert.Equal(["orig"], outbox.Composes[row].SupersededDraftIds);
    }

    // ── Review follow-ups to the redesign ──────────────────────────────────────

    [Fact]
    public async Task ALateAutoSaveAfterYesIsRemovedWhenItLands()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new DraftsServer { AppendGate = gate };
        var vm = NewVm(server);
        vm.Subject = "typed before closing";
        var saving = vm.AutoSaveAsync();

        // Yes at "Save Draft?": closing cancels auto-save, the save runs, the window keeps it.
        vm.CancelAutoSave();
        await saving;
        server.AppendGate = null;
        vm.Subject = "typed before Yes";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        var saved = Assert.Single(server.Drafts);
        vm.KeepAutoSavedCopy();

        gate.SetResult();   // the abandoned auto-save lands after all
        await vm.AbandonedDraftSave;
        await vm.PendingCloseWork;

        Assert.Equal([saved], server.Drafts);
        Assert.Equal("typed before Yes", server.Subjects[saved]);
    }

    [Fact]
    public async Task AnExplicitSaveTheServerGaveNoIdForStillLeavesOneDraft()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        vm.Body = "edited";
        await vm.AutoSaveAsync();
        Assert.Equal(2, server.Drafts.Count);

        server.ReportNoId = true;   // a server without UIDPLUS
        vm.Body = "saved on purpose";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.PendingCloseWork;

        // The save replaced the auto-saved copy, and the opened draft it supersedes is gone too.
        var left = Assert.Single(server.Drafts);
        Assert.Equal("Budget notes", server.Subjects[left]);
        Assert.Contains("orig", server.PermanentlyDeleted);
    }

    [Fact]
    public async Task OfflineAutoSaveWritesBesideTheUsersOutboxRowAndNoLeavesThatRowAsItWas()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox, OpenedOutboxDraft("row-1"));
        vm.Body = "typed offline";
        await vm.AutoSaveAsync();

        var (_, _, _, existing, autoRow) = Assert.Single(outbox.Enqueued);
        Assert.Null(existing);   // a row of its own, not the user's row rewritten
        Assert.NotEqual("row-1", autoRow);

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;

        Assert.Contains(autoRow, outbox.Removed);
        Assert.DoesNotContain("row-1", outbox.Removed);
    }

    [Fact]
    public async Task ASecondOfflineAutoSaveRewritesItsOwnRow()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox, OpenedOutboxDraft("row-1"));
        vm.Body = "v1";
        await vm.AutoSaveAsync();
        vm.Body = "v2";
        await vm.AutoSaveAsync();

        Assert.Equal(2, outbox.Enqueued.Count);
        Assert.Equal(outbox.Enqueued[0].Id, outbox.Enqueued[1].ExistingId);
        Assert.Empty(outbox.Removed);
    }

    [Fact]
    public async Task AnExplicitOfflineSaveAfterAnOfflineAutoSaveLeavesOneRow()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox, OpenedOutboxDraft("row-1"));
        vm.Body = "typed offline";
        await vm.AutoSaveAsync();
        var autoRow = outbox.Enqueued[0].Id;

        vm.Body = "saved offline";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.PendingCloseWork;

        // The save rewrote the newest row and made it the user's; the row it was opened from goes.
        Assert.Equal(autoRow, outbox.Enqueued[1].ExistingId);
        Assert.Contains("row-1", outbox.Removed);
        Assert.DoesNotContain(autoRow, outbox.Removed);
    }

    [Fact]
    public async Task AQueuedSendRemovesEveryOtherRowOfTheWindow()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var smtp = new StubSmtpService { SendFailure = Unreachable() };
        var vm = new ComposeViewModel(smtp, new StubAccountService(), new StubCredentialService(),
            server, new StubTemplateService(), outbox: outbox);
        vm.Seed(OpenedOutboxDraft("row-1"));
        // Signed in with OAuth, so sending needs no stored password.
        vm.SenderAccount = new AccountModel { Id = Account.Id, Username = Account.Username, AuthType = AuthType.OAuth2Google };
        vm.To = "sam@example.com";
        vm.Body = "typed offline";
        await vm.AutoSaveAsync();
        var autoRow = outbox.Enqueued[0].Id;

        await vm.SendCommand.ExecuteAsync(null);
        await vm.PendingCloseWork;

        var send = outbox.Enqueued.Last();
        Assert.Equal(OutboxKind.Send, send.Kind);
        Assert.Equal(autoRow, send.ExistingId);
        Assert.Contains("row-1", outbox.Removed);
        Assert.DoesNotContain(autoRow, outbox.Removed);
    }

    [Fact]
    public async Task NoWhileTheRowIsBeingRewrittenLeavesTheRowUntilTheWriteReturns()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        vm.Subject = "v1";
        await vm.AutoSaveAsync();
        var row = Assert.Single(outbox.Items).Id;

        var removedDuringTheWrite = false;
        outbox.DuringEnqueue = () =>
        {
            vm.DiscardAutoSavedCopy();   // No, while the row is being rewritten
            removedDuringTheWrite = outbox.Removed.Contains(row);
        };
        vm.Subject = "v2";
        await vm.AutoSaveAsync();
        await vm.PendingCloseWork;

        Assert.False(removedDuringTheWrite);   // removing it then races the write on the same row
        Assert.Contains(row, outbox.Removed);  // and once the write returns, No removes it
        Assert.Empty(outbox.Items);
    }

    [Fact]
    public void OnlyNoMarksTheWindowAsHavingDiscardedDrafts()
    {
        var kept = NewVm(new DraftsServer());
        kept.KeepAutoSavedCopy();
        var discarded = NewVm(new DraftsServer());
        discarded.DiscardAutoSavedCopy();

        Assert.False(NewVm(new DraftsServer()).DraftsDiscarded);
        Assert.False(kept.DraftsDiscarded);   // exit's wait is then not announced as removing drafts
        Assert.True(discarded.DraftsDiscarded);
    }

    [Fact]
    public async Task NoRemovesTheOutboxRowBeforeWaitingOnTheServer()
    {
        var server = new DraftsServer();
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        vm.Subject = "online";
        await vm.AutoSaveAsync();
        server.AppendFailure = Unreachable();
        vm.Subject = "offline";
        await vm.AutoSaveAsync();
        var row = Assert.Single(outbox.Items).Id;

        server.DeleteGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.DiscardAutoSavedCopy();
        var cleanUp = vm.PendingCloseWork;

        // The row is gone while the server copy is still being removed: exit's wait is limited.
        Assert.Contains(row, outbox.Removed);
        Assert.False(cleanUp.IsCompleted);
        server.DeleteGate.SetResult();
        await cleanUp;
        Assert.Empty(server.Drafts);
    }

    [Fact]
    public async Task AnExplicitOfflineSaveDuringAnOfflineAutoSaveStaysTheUsers()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        vm.Subject = "typed";
        Task? save = null;
        outbox.DuringEnqueue = () =>
        {
            outbox.DuringEnqueue = null;
            save = vm.SaveDraftCommand.ExecuteAsync(null);   // Ctrl+S while auto-save writes the row
        };

        await vm.AutoSaveAsync();
        Assert.NotNull(save);
        await save!;

        // The writes ran one after the other: auto-save's made the row, the user's save rewrote it.
        Assert.Equal(2, outbox.Enqueued.Count);
        Assert.Equal(outbox.Enqueued[0].Id, outbox.Enqueued[1].ExistingId);
        var row = Assert.Single(outbox.Items).Id;

        vm.DiscardAutoSavedCopy();
        await vm.PendingCloseWork;
        Assert.DoesNotContain(row, outbox.Removed);   // No keeps the save the user asked for
    }

    // ── Whether closing asks "Save Draft?" (#1349 follow-up) ───────────────────
    //
    // A message only auto-save ever kept asks on close even when auto-save is current, as Outlook
    // and Thunderbird do: the user never chose to keep it. A draft the user saved, or opened from
    // Drafts, closes without asking when nothing is unsaved; so does an untouched new message.

    [Fact]
    public async Task AnAutoSavedMessageNeverSavedByTheUserAsksOnCloseAndNoRemovesIt()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "Budget notes";
        await vm.AutoSaveAsync();
        Assert.False(vm.IsDirty);   // auto-save is current

        Assert.True(vm.HasOnlyAutoSavedCopies);
        Assert.True(vm.ShouldAskSaveOnClose(typing: false));

        vm.DiscardAutoSavedCopy();   // No
        await vm.PendingCloseWork;
        Assert.Empty(server.Drafts);
    }

    [Fact]
    public async Task AnAutoSavedMessageYesKeepsTheAutoSavedCopy()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "Budget notes";
        await vm.AutoSaveAsync();
        var auto = Assert.Single(server.Drafts);

        vm.KeepAutoSavedCopy();   // Yes with nothing unsaved: the window keeps what auto-save wrote
        await vm.PendingCloseWork;
        Assert.Equal([auto], server.Drafts);
    }

    [Fact]
    public async Task AMessageOnlyAutoSaveKeptOnThisComputerAsksOnClose()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        vm.Subject = "offline";
        await vm.AutoSaveAsync();
        Assert.Single(outbox.Items);
        Assert.False(vm.IsDirty);

        Assert.True(vm.ShouldAskSaveOnClose(typing: false));
    }

    [Fact]
    public async Task WhileTheSessionEndsOnlyUnsavedWorkIsAskedAbout()
    {
        // Signing out of Windows closes every window: an auto-saved message with nothing unsaved
        // closes without asking, so the box does not hold up the sign-out.
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "Budget notes";
        await vm.AutoSaveAsync();

        Assert.False(vm.ShouldAskSaveOnClose(typing: false, sessionEnding: true));
        Assert.True(vm.ShouldAskSaveOnClose(typing: true, sessionEnding: true));
        vm.Subject = "Budget notes, v2";
        Assert.True(vm.ShouldAskSaveOnClose(typing: false, sessionEnding: true));
    }

    [Fact]
    public async Task AMessageTheUserSavedThenAutoSaveSavedClosesWithoutAsking()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.Subject = "v1";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        vm.Subject = "v2";
        await vm.AutoSaveAsync();
        Assert.False(vm.IsDirty);

        Assert.False(vm.HasOnlyAutoSavedCopies);
        Assert.False(vm.ShouldAskSaveOnClose(typing: false));
        // With an edit since, it asks as before.
        vm.Subject = "v3";
        Assert.True(vm.ShouldAskSaveOnClose(typing: false));
    }

    [Fact]
    public async Task AMessageTheUserSavedOnThisComputerThenAutoSavedClosesWithoutAsking()
    {
        var server = new DraftsServer { AppendFailure = Unreachable() };
        var outbox = new StubOutboxService();
        var vm = NewVm(server, outbox);
        vm.Subject = "v1";
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Equal(DraftSaveOutcome.SavedLocally, vm.LastSaveOutcome);
        vm.Subject = "v2";
        await vm.AutoSaveAsync();
        Assert.False(vm.IsDirty);

        Assert.False(vm.ShouldAskSaveOnClose(typing: false));
    }

    [Fact]
    public async Task ADraftOpenedFromDraftsThenAutoSavedClosesWithoutAsking()
    {
        var server = new DraftsServer("orig");
        var vm = NewVm(server, seed: OpenedDraft("orig"));
        Assert.False(vm.ShouldAskSaveOnClose(typing: false));   // opened and closed untouched

        vm.Body = "edited";
        await vm.AutoSaveAsync();
        Assert.False(vm.IsDirty);

        Assert.False(vm.HasOnlyAutoSavedCopies);
        Assert.False(vm.ShouldAskSaveOnClose(typing: false));
    }

    [Fact]
    public void ADraftOpenedFromTheOutboxClosesWithoutAskingWhenUntouched()
    {
        var vm = NewVm(new DraftsServer(), new StubOutboxService(), OpenedOutboxDraft("row-1"));

        Assert.False(vm.ShouldAskSaveOnClose(typing: false));
    }

    [Fact]
    public void AnUntouchedNewMessageClosesWithoutAsking()
    {
        var vm = NewVm(new DraftsServer());

        Assert.False(vm.HasOnlyAutoSavedCopies);
        Assert.False(vm.ShouldAskSaveOnClose(typing: false));
        // An address still being typed is asked about (#1305).
        Assert.True(vm.ShouldAskSaveOnClose(typing: true));
    }

    [Theory]
    [InlineData("To")]
    [InlineData("Cc")]
    [InlineData("Bcc")]
    public void ANewMessageWithOnlyRecipientsAsksOnClose(string field)
    {
        // Recipients are content: a new message with nothing but an address in To, Cc or Bcc asks
        // "Save Draft?" on close, as Outlook does (0.8.84 build 3 acceptance).
        var vm = NewVm(new DraftsServer());
        switch (field)
        {
            case "To": vm.To = "dana@example.com"; break;
            case "Cc": vm.Cc = "dana@example.com"; break;
            default: vm.Bcc = "dana@example.com"; break;
        }

        Assert.True(vm.ShouldAskSaveOnClose(typing: false));
    }

    [Fact]
    public async Task AnAutoSavedMessageThatWasSentClosesWithoutAsking()
    {
        var server = new DraftsServer();
        var vm = NewVm(server);
        vm.SenderAccount = new AccountModel { Id = Account.Id, Username = "me@example.com", AuthType = AuthType.OAuth2Google };
        vm.To = "dana@example.com";
        vm.Subject = "Budget notes";
        await vm.AutoSaveAsync();
        Assert.True(vm.ShouldAskSaveOnClose(typing: false));

        await vm.SendCommand.ExecuteAsync(null);
        Assert.True(vm.IsSent);

        Assert.False(vm.HasOnlyAutoSavedCopies);
        Assert.False(vm.ShouldAskSaveOnClose(typing: true));
    }
}
