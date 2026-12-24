using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Outbox virtual folder (#637): where mail written offline waits, and the one place the user
/// can see, reopen, remove or push it. These pin its placement in the tree, what its rows say, and
/// that Enter and Delete on it go to the queue rather than to any server.
/// </summary>
public class MainViewModelOutboxTests
{
    private static readonly Guid Work = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Home = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static AccountModel Account(Guid id, string label) => new()
    {
        Id = id, AccountName = label, Username = label.ToLowerInvariant() + "@example.com", AuthType = AuthType.OAuth2Microsoft,
    };

    private static OutboxItem Row(Guid account, OutboxKind kind, string subject, int minutesAgo, OutboxState state = OutboxState.Pending) => new()
    {
        Id = OutboxItem.NewId(), AccountId = account, Kind = kind, State = state, Subject = subject,
        To = "to@example.com", CreatedUtc = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
    };

    private sealed class Fixture
    {
        public StubOutboxService Outbox { get; } = new();
        public CommandRegistry Registry { get; } = new();
        public MainViewModel Vm { get; }

        public Fixture(bool onlineMode = false, bool withOutbox = true, ISoundService? sounds = null)
        {
            var folders = new Dictionary<Guid, List<MailFolderModel>>
            {
                [Work] = [new MailFolderModel { AccountId = Work, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox }],
            };
            Vm = new MainViewModel(
                new FolderedMailService(folders, []), new StubAccountService(), new StubCredentialService(),
                new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(),
                new StubConfigService(), Registry, new StubViewService(),
                new StubRuleService(), new StubSmtpService(),
                onlineMode: onlineMode,
                outboxService: withOutbox ? Outbox : null,
                soundService: sounds);
            Vm.Accounts.Add(Account(Work, "Work"));
            Vm.Accounts.Add(Account(Home, "Home"));
        }

        public async Task ConnectAsync() => await Vm.ConnectAllAccountsAsync();

        public Task SelectOutboxAsync() => Vm.SelectFolderCommand.ExecuteAsync(MainViewModel.OutboxFolder);
    }

    // ── Placement ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheOutboxIsTheLastChildOfTheAllMailGroup()
    {
        var f = new Fixture();
        await f.ConnectAsync();

        var group = f.Vm.FolderTree.First(n => n.IsHeader && n.Label == "All Mail");
        Assert.Equal("Outbox", group.Children.Last().Label);
        Assert.Contains(f.Vm.Folders, x => x.FullName == MainViewModel.OutboxFolder.FullName);
    }

    [Fact]
    public async Task OnlineModeHasNoOutbox()
    {
        var f = new Fixture(onlineMode: true);
        await f.ConnectAsync();

        var group = f.Vm.FolderTree.First(n => n.IsHeader && n.Label == "All Mail");
        Assert.DoesNotContain(group.Children, c => c.Label == "Outbox");
        Assert.DoesNotContain(f.Vm.Folders, x => x.FullName == MainViewModel.OutboxFolder.FullName);
    }

    [Fact]
    public async Task NoOutboxServiceMeansNoOutboxFolder()
    {
        var f = new Fixture(withOutbox: false);
        await f.ConnectAsync();

        var group = f.Vm.FolderTree.First(n => n.IsHeader && n.Label == "All Mail");
        Assert.DoesNotContain(group.Children, c => c.Label == "Outbox");
    }

    [Fact]
    public void TheOutboxIsNeverAStartupFolderOrASavedViewTarget()
    {
        Assert.DoesNotContain(MainViewModel.AllVirtualFolders, v => v.FullName == MainViewModel.OutboxFolder.FullName);
        Assert.Equal('\0', MainViewModel.OutboxFolder.FullName[0]);
        Assert.Equal(SpecialFolderKind.Outbox, MainViewModel.OutboxFolder.Kind);
    }

    [Fact]
    public async Task TheTreeNodeCountsWaitingItems()
    {
        var f = new Fixture();
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "one", 1));
        f.Outbox.Items.Add(Row(Home, OutboxKind.Draft, "two", 2));
        await f.ConnectAsync();

        var node = f.Vm.FolderTree.First(n => n.IsHeader && n.Label == "All Mail").Children.Last();
        Assert.Equal("Outbox, 2 waiting", node.AutomationName);

        f.Outbox.Items.Clear();
        f.Outbox.RaiseChanged();
        Assert.Equal("Outbox", node.AutomationName);
    }

    // ── Listing ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SelectingTheOutboxListsTheQueueNewestFirstWithTheStateLeadingTheSubject()
    {
        var f = new Fixture();
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Older", 10));
        f.Outbox.Items.Add(Row(Home, OutboxKind.Draft, "Newer", 1));
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Bounced", 5, OutboxState.Failed));
        f.Outbox.Items[2].LastError = "550 no such user";
        await f.ConnectAsync();

        await f.SelectOutboxAsync();

        Assert.True(f.Vm.IsSelectedFolderOutbox);
        Assert.Equal(
            ["Waiting to upload draft: Newer", "Failed: 550 no such user: Bounced", "Waiting to send: Older"],
            f.Vm.Messages.Select(m => m.Subject));
        Assert.Equal(["Home", "Work", "Work"], f.Vm.Messages.Select(m => m.From));
        Assert.All(f.Vm.Messages, m => Assert.Equal(MainViewModel.OutboxFolder.FullName, m.FolderName));
        Assert.All(f.Vm.Messages, m => Assert.True(m.IsRead));
        Assert.Equal("3 items in Outbox.", f.Vm.StatusText);
        Assert.False(f.Vm.IsBusy);
    }

    [Fact]
    public async Task AnEmptyOutboxSaysSo()
    {
        var f = new Fixture();
        await f.ConnectAsync();

        await f.SelectOutboxAsync();

        Assert.Empty(f.Vm.Messages);
        Assert.Equal("Outbox is empty.", f.Vm.StatusText);
    }

    // ── Open ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EnterOnARowReopensItInComposeWithItsOutboxId()
    {
        var f = new Fixture();
        var row = Row(Work, OutboxKind.Send, "Lunch", 1);
        f.Outbox.Items.Add(row);
        f.Outbox.Composes[row.Id] = new ComposeModel { AccountId = Work, Subject = "Lunch", Bcc = "secret@example.com", Mode = ComposeMode.Markdown };
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        ComposeModel? opened = null;
        f.Vm.ComposeRequested += m => opened = m;

        f.Vm.SelectedMessage = f.Vm.Messages[0];
        await f.Vm.OpenOutboxItemCommand.ExecuteAsync(f.Vm.SelectedMessage);

        Assert.NotNull(opened);
        Assert.Equal(row.Id, opened.OutboxId);
        Assert.Equal("secret@example.com", opened.Bcc);
        Assert.Equal(ComposeMode.Markdown, opened.Mode);
    }

    /// <summary>The last folder's rows are listed until the Outbox's arrive, and Enter on one is not for the Outbox.</summary>
    [Fact]
    public async Task ARowOfAnotherFolderIsNeverOpenedFromTheOutbox()
    {
        var f = new Fixture();
        var row = Row(Work, OutboxKind.Send, "Lunch", 1);
        f.Outbox.Items.Add(row);
        f.Outbox.Composes[row.Id] = new ComposeModel { AccountId = Work, Subject = "Lunch" };
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        ComposeModel? opened = null;
        f.Vm.ComposeRequested += m => opened = m;
        var received = new MailMessageSummary { MessageId = row.Id, AccountId = Work, FolderName = "INBOX" };

        Assert.False(f.Vm.ReopensInCompose(new MessageTarget([received], FolderTreeFocused: false)));
        await f.Vm.OpenOutboxItemCommand.ExecuteAsync(received);
        Assert.Null(opened);

        Assert.True(f.Vm.ReopensInCompose(new MessageTarget([f.Vm.Messages[0]], FolderTreeFocused: false)));
    }

    [Fact]
    public async Task EnterOnAVanishedRowSaysSoAndRelists()
    {
        var f = new Fixture();
        var row = Row(Work, OutboxKind.Send, "Lunch", 1);
        f.Outbox.Items.Add(row);
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        f.Vm.SelectedMessage = f.Vm.Messages[0];
        f.Outbox.Items.Clear();   // sent by a drain in the meantime; no compose stored

        await f.Vm.OpenOutboxItemCommand.ExecuteAsync(f.Vm.SelectedMessage);

        Assert.Equal("Outbox is empty.", f.Vm.StatusText);
        Assert.Empty(f.Vm.Messages);
    }

    // ── Delete ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task RemovingOutboxRowsPlaysTheDeleteSoundOnce()
    {
        var sounds = new RecordingSoundService();
        var f = new Fixture(sounds: sounds);
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "One", 3));
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Two", 1));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        f.Vm.ConfirmationRequested = (_, _) => true;

        await f.Vm.DeleteMessagesAsync([.. f.Vm.Messages]);

        Assert.Equal([SoundEvent.MessageDeleted], sounds.Played);
    }

    [Fact]
    public async Task DecliningToRemoveAnOutboxRowPlaysNothing()
    {
        var sounds = new RecordingSoundService();
        var f = new Fixture(sounds: sounds);
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "One", 3));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        f.Vm.ConfirmationRequested = (_, _) => false;

        await f.Vm.DeleteMessagesAsync([.. f.Vm.Messages]);

        Assert.Empty(sounds.Played);
    }

    /// <summary>
    /// No to the Outbox question reports that nothing was done and skips the caller's focus landing,
    /// as No to the Delete-from-Trash question does (#1282); Yes runs it and reports the delete.
    /// </summary>
    [Fact]
    public async Task OutboxAnswerDecidesTheReturnAndTheLanding()
    {
        var f = new Fixture();
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "One", 3));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        var landed = 0;

        f.Vm.ConfirmationRequested = (_, _) => false;
        var declined = await f.Vm.DeleteMessagesAsync([.. f.Vm.Messages], beforeRemoval: () => landed++);
        Assert.False(declined);
        Assert.Equal(0, landed);
        Assert.Single(f.Vm.Messages);

        f.Vm.ConfirmationRequested = (_, _) => true;
        var went = await f.Vm.DeleteMessagesAsync([.. f.Vm.Messages], beforeRemoval: () => landed++);
        Assert.True(went);
        Assert.Equal(1, landed);
        Assert.Empty(f.Vm.Messages);
    }

    [Fact]
    public async Task DeleteRemovesFromTheQueueAfterAsking()
    {
        var f = new Fixture();
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Keep", 3));
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Drop", 1));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        var asked = new List<(string Prompt, string Title)>();
        f.Vm.ConfirmationRequested = (prompt, title) => { asked.Add((prompt, title)); return true; };
        var drop = f.Vm.Messages.First(m => m.Subject.EndsWith("Drop", StringComparison.Ordinal));

        await f.Vm.DeleteMessagesAsync([drop]);

        var ask = Assert.Single(asked);
        Assert.Equal("Remove from Outbox", ask.Title);
        Assert.Contains("has not been sent", ask.Prompt, StringComparison.Ordinal);
        Assert.Equal([drop.MessageId], f.Outbox.Removed);
        Assert.Equal("Waiting to send: Keep", Assert.Single(f.Vm.Messages).Subject);
        Assert.Equal("1 Outbox item removed.", f.Vm.StatusText);
    }

    [Fact]
    public async Task DecliningTheQuestionRemovesNothing()
    {
        var f = new Fixture();
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Keep", 1));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        f.Vm.ConfirmationRequested = (_, _) => false;

        await f.Vm.DeleteMessagesAsync([f.Vm.Messages[0]]);

        Assert.Empty(f.Outbox.Removed);
        Assert.Single(f.Vm.Messages);
    }

    // ── Send Outbox Now and drain summaries ──────────────────────────────────────

    [Fact]
    public async Task SendOutboxNowIsRegisteredWithNoDefaultKeyAndForcesADrain()
    {
        var f = new Fixture();
        await f.ConnectAsync();
        var cmd = f.Registry.FindById("mail.sendOutboxNow");
        Assert.NotNull(cmd);
        Assert.Equal("Mail", cmd.Category);
        Assert.Equal(System.Windows.Input.Key.None, cmd.DefaultKey);

        await f.Vm.SendOutboxNowCommand.ExecuteAsync(null);

        Assert.Equal([true], f.Outbox.Flushes);
        Assert.Equal("Outbox is empty.", f.Vm.StatusText);
    }

    [Fact]
    public async Task ConnectingASharedMailboxDrainsTheOutbox_ConnectingOthersDoesNot()
    {
        // #614: a shared mailbox disconnected for want of a sign-in (its parent signed out) comes back
        // without the network ever having gone, so the connectivity-driven drain never runs for it.
        // Connecting it must send what was waiting — with a drain of every account, because a drain
        // that arrives while another runs is skipped. Ordinary accounts add no drains of their own.
        var f = new Fixture();
        var shared = new AccountModel
        {
            Id = Guid.NewGuid(), AccountName = "Support", Username = "support@example.com",
            AuthType = AuthType.OAuth2Microsoft, BackendKind = BackendKind.MicrosoftGraph,
            IsShared = true, ParentAccountId = Work, SharedAddress = "support@example.com",
        };
        f.Vm.Accounts.Add(shared);

        await f.ConnectAsync();

        Assert.True(shared.IsConnected);
        Assert.Equal([false], f.Outbox.Flushes);        // one automatic, all-accounts drain
        Assert.Empty(f.Outbox.AccountFlushes);
    }

    [Fact]
    public void ADrainThatLeftMailWaitingForASignInSaysSo()
    {
        Assert.Equal("Outbox: 1 message sent. 1 waiting for its account to be signed in.",
            MainViewModel.SummariseFlush(new OutboxFlushResult(1, 0, 0, 0, AwaitingSignIn: 1)));
        Assert.Equal("Outbox: 1 message sent. 2 waiting for their accounts to be signed in.",
            MainViewModel.SummariseFlush(new OutboxFlushResult(1, 0, 0, 0, AwaitingSignIn: 2)));
    }

    [Fact]
    public void AWaitingRowSaysWhatItIsWaitingFor()
    {
        var waiting = new OutboxItem { Kind = OutboxKind.Send, State = OutboxState.Pending, LastError = OutboxItem.AwaitingSignInReason };
        var offline = new OutboxItem { Kind = OutboxKind.Send, State = OutboxState.Pending, LastError = "Host unreachable" };

        Assert.Equal("Waiting for its account to be signed in", waiting.StateDisplay);
        Assert.Equal("Waiting to send", offline.StateDisplay);
    }

    [Fact]
    public async Task ADrainIsAnnouncedOnceAsAWhole()
    {
        var f = new Fixture();
        await f.ConnectAsync();

        f.Outbox.RaiseFlushCompleted(new OutboxFlushResult(2, 1, 0, 0));

        Assert.Equal("Outbox: 2 messages sent, 1 draft uploaded.", f.Vm.StatusText);
    }

    [Theory]
    [InlineData(1, 0, 0, "Outbox: 1 message sent.")]
    [InlineData(0, 1, 0, "Outbox: 1 draft uploaded.")]
    [InlineData(2, 3, 0, "Outbox: 2 messages sent, 3 drafts uploaded.")]
    [InlineData(1, 0, 1, "Outbox: 1 message sent. 1 failed. See the Outbox folder.")]
    [InlineData(0, 0, 2, "Outbox: 2 failed. See the Outbox folder.")]
    public void FlushSummaryWording(int sent, int drafts, int failed, string expected)
    {
        Assert.Equal(expected, MainViewModel.SummariseFlush(new OutboxFlushResult(sent, drafts, failed, 0)));
    }

    [Fact]
    public async Task DeleteKeepsTheSelectionEvenThoughTheQueueRelistsInline()
    {
        // The real service raises Changed inline on the UI thread from RemoveAsync; the relist
        // used to clear the list under the removal and strand focus.
        var f = new Fixture();
        f.Outbox.RaiseChangedOnRemove = true;
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Third", 1));
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Second", 2));
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "First", 3));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        f.Vm.ConfirmationRequested = (_, _) => true;
        var second = f.Vm.Messages[1];

        await f.Vm.DeleteMessagesAsync([second]);

        Assert.Equal(2, f.Vm.Messages.Count);
        Assert.NotNull(f.Vm.SelectedMessage);
        Assert.EndsWith("First", f.Vm.SelectedMessage.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADrainRelistsTheOutboxWithoutLosingTheSelection()
    {
        var f = new Fixture();
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "A", 2));
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "B", 1));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        f.Vm.SelectedMessage = f.Vm.Messages[1];   // "A"
        var selectedId = f.Vm.SelectedMessage.MessageId;

        f.Outbox.RaiseChanged();

        Assert.Equal(selectedId, f.Vm.SelectedMessage?.MessageId);
    }

    [Fact]
    public async Task SendOutboxNowWhileUnreachableSaysSoRatherThanBusy()
    {
        var f = new Fixture();
        await f.ConnectAsync();
        f.Outbox.NextFlushResult = new OutboxFlushResult(0, 0, 0, 0, Deferred: 1);

        await f.Vm.SendOutboxNowCommand.ExecuteAsync(null);

        Assert.Equal("Could not reach the server. The Outbox will try again when you're online.", f.Vm.StatusText);
    }

    [Fact]
    public async Task AnAutomaticDrainIsBackgroundProgressAManualOneIsAResult()
    {
        var f = new Fixture();
        await f.ConnectAsync();
        var categories = new List<AnnouncementCategory>();
        f.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.StatusText) && f.Vm.StatusText.StartsWith("Outbox:", StringComparison.Ordinal))
                categories.Add(f.Vm.StatusAnnouncementCategory);
        };

        f.Outbox.RaiseFlushCompleted(new OutboxFlushResult(1, 0, 0, 0));
        Assert.Equal([AnnouncementCategory.Status], categories);

        // The manual command's completion arrives while the command is still awaiting the drain.
        f.Outbox.NextFlushResult = new OutboxFlushResult(1, 0, 0, 0);
        f.Outbox.RaiseFlushCompletedDuringFlush = true;
        await f.Vm.SendOutboxNowCommand.ExecuteAsync(null);
        Assert.Equal([AnnouncementCategory.Status, AnnouncementCategory.Result], categories);
    }

    [Fact]
    public async Task ReplyOnAnOutboxRowSaysToUseEnter()
    {
        var f = new Fixture();
        f.Outbox.Items.Add(Row(Work, OutboxKind.Send, "Lunch", 1));
        await f.ConnectAsync();
        await f.SelectOutboxAsync();
        f.Vm.SelectedMessage = f.Vm.Messages[0];
        var opened = 0;
        f.Vm.ComposeRequested += _ => opened++;

        await f.Vm.ReplyCommand.ExecuteAsync(null);

        Assert.Equal(0, opened);
        Assert.Equal(MainViewModel.OutboxRowHint, f.Vm.StatusText);
    }

    [Fact]
    public void DisposeUnsubscribesFromTheQueue()
    {
        var f = new Fixture();
        f.Vm.Dispose();
        var before = f.Vm.StatusText;

        f.Outbox.RaiseFlushCompleted(new OutboxFlushResult(1, 0, 0, 0));

        Assert.Equal(before, f.Vm.StatusText);
    }

    [Fact]
    public async Task SendOutboxNowExplainsACertificateThatCouldNotBeChecked()
    {
        var f = new Fixture();
        await f.ConnectAsync();
        f.Outbox.NextFlushResult = new OutboxFlushResult(0, 0, 0, 0, Deferred: 1, RevocationNotChecked: true);

        await f.Vm.SendOutboxNowCommand.ExecuteAsync(null);

        Assert.Equal($"The Outbox could not connect. It will try again later. {CertificateRevocation.Explanation}", f.Vm.StatusText);
    }
}
