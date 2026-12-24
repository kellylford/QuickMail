// Delete Folder and Empty Trash say which folder is Trash before asking — issue #1211.
//
// Delete Folder moves a folder's mail to Trash, so Trash itself can't be deleted; that is said
// before the question, in words, as the other folder refusals are, not as a failure after it. Empty
// Trash names the folder it will empty when that folder sits inside another one, which happens on a
// server that marks no Trash folder.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public class TrashFolderQuestionTests
{
    private static readonly Guid Work = Guid.Parse("99999999-2222-2222-2222-222222222222");
    private static readonly Guid Home = Guid.Parse("99999999-3333-3333-3333-333333333333");
    private static readonly string[] FoldersWithMail = ["Projects", "Clients"];

    private sealed class Fixture
    {
        public required MainViewModel Vm { get; init; }
        public required FolderedMailService Mail { get; init; }
        public required StubConfigService Config { get; init; }
        public required StatusAnnouncementRecorder Announced { get; init; }
        public List<(string Message, string Title)> Asked { get; } = new();
        /// <summary>The OK boxes asked for: Delete Folder's refusals.</summary>
        public List<(string Message, string Title)> Shown { get; } = new();

        /// <summary>Whether the text was spoken: announced, or set as status text that is not silent.</summary>
        public bool WasSpoken(string text) =>
            Announced.Announced.Any(a => a.Text == text && a.Category != AnnouncementCategory.Silent);

        public static async Task<Fixture> CreateAsync(params Guid[] accounts)
        {
            var folders = accounts.ToDictionary(a => a, a => new List<MailFolderModel>
            {
                new() { AccountId = a, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
            });
            // Projects and Clients hold a message each, so deleting them with no Trash loses mail.
            var messages = accounts
                .SelectMany(a => FoldersWithMail.Select(name => (a, name)))
                .ToDictionary(k => (k.a, k.name), k => new List<MailMessageSummary>
                {
                    new() { AccountId = k.a, FolderName = k.name, MessageId = "1", Subject = "Kept" },
                });
            var mail = new FolderedMailService(folders, messages);
            var config = new StubConfigService();
            var vm = new MainViewModel(mail,
                new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(),
                new StubOAuthService(), new StubSyncService(), config,
                new StubCommandRegistry(), new StubViewService(), new StubRuleService(),
                new StubSmtpService());
            foreach (var a in accounts)
                vm.Accounts.Add(new AccountModel
                {
                    Id = a, AccountName = a == Work ? "Work" : "Home",
                    Username = "me@example.com", AuthType = AuthType.OAuth2Microsoft,
                });
            await vm.ConnectAllAccountsAsync();

            var f = new Fixture { Vm = vm, Mail = mail, Config = config, Announced = StatusAnnouncementRecorder.Watch(vm) };
            // Both questions come a server round trip after the key, so both use the owned,
            // No-by-default box (#999); the plain one must not be asked at all.
            vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return false; };
            vm.ConfirmationRequested = (message, title) => throw new InvalidOperationException($"asked through the Yes-default box: {title}");
            vm.InformationRequested = (message, title) => f.Shown.Add((message, title));
            return f;
        }
    }

    /// <summary>
    /// Runs a test body on one thread with a synchronization context that runs every continuation
    /// in turn on that thread, as the UI thread does. Released together, two waiters otherwise resume
    /// on two pool threads at once: the second continuation of a TaskCompletionSource is queued to
    /// the pool while the first runs inline, and the two raced on the fake's lists.
    /// </summary>
    private static Task OnOneThread(Func<Task> body)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            using var queue = new BlockingCollection<(SendOrPostCallback Callback, object? State)>();
            SynchronizationContext.SetSynchronizationContext(new OneThreadContext(queue));
            Task task;
            try { task = body(); }
            catch (Exception ex) { task = Task.FromException(ex); }
            task.ContinueWith(_ => queue.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in queue.GetConsumingEnumerable()) callback(state);
            if (task.Exception is { } failed) done.SetException(failed.InnerExceptions);
            else done.SetResult();
        }) { IsBackground = true };
        thread.Start();
        return done.Task;
    }

    private sealed class OneThreadContext(BlockingCollection<(SendOrPostCallback, object?)> queue) : SynchronizationContext
    {
        // Anything posted once the body has finished (a VM timer, say) is dropped with the thread.
        public override void Post(SendOrPostCallback d, object? state)
        {
            try { queue.TryAdd((d, state)); }
            catch (InvalidOperationException) { }   // completed, or disposed (ObjectDisposedException)
        }

        public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();
    }

    private static FolderTreeNode Node(string fullName, string label) => new()
    {
        Folder = new MailFolderModel { AccountId = Work, FullName = fullName, DisplayName = label },
        Label = label,
    };

    [Fact]
    public async Task DeletingTheTrashFolderIsRefusedBeforeAsking()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);

        var deleted = await f.Vm.DeleteFolderAsync(Node("Deleted", "Deleted"));

        const string refusal = "'Deleted' is this account's Trash folder, so it cannot be deleted.";
        Assert.False(deleted);
        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.DeletedFolders);
        // In an OK box titled Delete Folder, and in the status bar, but not also spoken: the box is
        // read as it opens.
        Assert.Equal([(refusal, "Delete Folder")], f.Shown);
        Assert.Equal(refusal, f.Vm.StatusText);
        Assert.False(f.WasSpoken(refusal));
    }

    [Fact]
    public async Task TheTrashRefusalIsShownEveryTime()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        const string refusal = "'Deleted' is this account's Trash folder, so it cannot be deleted.";

        await f.Vm.DeleteFolderAsync(Node("Deleted", "Deleted"));
        await f.Vm.DeleteFolderAsync(Node("Deleted", "Deleted"));

        Assert.Equal([(refusal, "Delete Folder"), (refusal, "Delete Folder")], f.Shown);
        Assert.False(f.WasSpoken(refusal));
    }

    [Fact]
    public async Task ATrashRefusalBoxThatFailsIsNotTakenForAFailedLookup()
    {
        // The refusal is outside the lookup's catch: a fault in showing it must not fall through to
        // the question, which would offer to delete Trash.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        f.Vm.InformationRequested = (_, _) => throw new InvalidOperationException("the box failed");

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Vm.DeleteFolderAsync(Node("Deleted", "Deleted")));

        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.DeletedFolders);
    }

    [Fact]
    public async Task WithNoViewToShowTheBoxTheRefusalIsSpokenAsAResult()
    {
        // Never silent: with nothing to show the box, the status bar says it.
        var f = await Fixture.CreateAsync(Work);
        f.Vm.InformationRequested = null;
        const string refusal = "'Inbox' is this account's Inbox, so it cannot be deleted.";

        await f.Vm.DeleteFolderAsync(Node("INBOX", "Inbox"));

        Assert.Equal((refusal, AnnouncementCategory.Result), f.Announced.Last);
    }

    [Theory]
    [InlineData("INBOX", SpecialFolderKind.None)]
    [InlineData("inbox", SpecialFolderKind.None)]
    [InlineData("AAMkAGI2-inbox-id", SpecialFolderKind.Inbox)]   // a Graph Inbox: an opaque id, known by its kind
    public async Task DeletingTheInboxIsRefusedBeforeAsking(string fullName, SpecialFolderKind kind)
    {
        // #1274: the server refuses to delete INBOX only after every message in it has been moved
        // to Trash, which emptied the Inbox. Refused before the question, and nothing reaches the backend.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        var node = new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = Work, FullName = fullName, DisplayName = "Inbox", Kind = kind },
            Label = "Inbox",
        };

        var deleted = await f.Vm.DeleteFolderAsync(node);

        Assert.False(deleted);
        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.DeletedFolders);
        Assert.Empty(f.Mail.DeletedForGood);
        const string refusal = "'Inbox' is this account's Inbox, so it cannot be deleted.";
        Assert.Equal([(refusal, "Delete Folder")], f.Shown);
        Assert.Equal(refusal, f.Vm.StatusText);
        Assert.False(f.WasSpoken(refusal));
    }

    [Fact]
    public async Task TheInboxRefusalIsShownEveryTime()
    {
        var f = await Fixture.CreateAsync(Work);
        const string refusal = "'Inbox' is this account's Inbox, so it cannot be deleted.";

        await f.Vm.DeleteFolderAsync(Node("INBOX", "Inbox"));
        await f.Vm.DeleteFolderAsync(Node("INBOX", "Inbox"));

        Assert.Equal([(refusal, "Delete Folder"), (refusal, "Delete Folder")], f.Shown);
        Assert.False(f.WasSpoken(refusal));
        Assert.Empty(f.Asked);
    }

    [Fact]
    public async Task TheInboxRefusalIsSaidWhileAnotherDeleteIsAsking()
    {
        // The one-at-a-time guard returns quietly; the refusal comes before it. It is said rather
        // than shown: the other request's question would otherwise open inside the box's loop, on
        // top of it, once its Trash lookup came back.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.HoldTrashLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string refusal = "'Inbox' is this account's Inbox, so it cannot be deleted.";

        var projects = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
        var inbox = await f.Vm.DeleteFolderAsync(Node("INBOX", "Inbox"));
        f.Mail.HoldTrashLookup.SetResult();
        await projects;

        Assert.False(inbox);
        Assert.Empty(f.Shown);
        Assert.Contains(f.Announced.Announced, a => a.Text == refusal && a.Category == AnnouncementCategory.Result);
        Assert.Single(f.Asked);   // Projects' own question, asked once the lookup came back
    }

    [Theory]
    [InlineData("Sent", "Sent", SpecialFolderKind.Sent)]
    [InlineData("Drafts", "Drafts", SpecialFolderKind.Drafts)]
    [InlineData("Junk", "Junk E-mail", SpecialFolderKind.Junk)]
    [InlineData("Archive", "Archive", SpecialFolderKind.Archive)]
    [InlineData("[Gmail]/All Mail", "All Mail", SpecialFolderKind.AllMail)]
    [InlineData("[Gmail]/Important", "Important", SpecialFolderKind.Important)]
    [InlineData("[Gmail]/Starred", "Starred", SpecialFolderKind.Starred)]
    [InlineData("AAMkAGI2-sent-id", "Sent Items", SpecialFolderKind.Sent)]   // an opaque id, as Graph's are: known by its kind
    public async Task DeletingAStandardFolderIsRefusedBeforeTheLookupAndTheQuestion(string fullName, string label, SpecialFolderKind kind)
    {
        // #1281: Delete Folder offered to delete Sent, Drafts, Junk and Archive, which Rename refuses.
        // Refused before the Trash lookup: held here, so a request that waited on it would not finish.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        f.Mail.HoldTrashLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var node = new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = Work, FullName = fullName, DisplayName = label, Kind = kind, IsOwnStandard = true },
            Label = label,
        };

        var request = f.Vm.DeleteFolderAsync(node);

        Assert.True(request.IsCompleted, "the refusal waited on the Trash lookup");
        Assert.False(await request);
        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.DeletedFolders);
        Assert.Empty(f.Mail.DeletedForGood);
        var refusal = $"'{label}' is a standard folder, so it cannot be deleted.";
        Assert.Equal([(refusal, "Delete Folder")], f.Shown);
        Assert.Equal(refusal, f.Vm.StatusText);
        Assert.False(f.WasSpoken(refusal));
        f.Mail.HoldTrashLookup.SetResult();
    }

    [Theory]
    [MemberData(nameof(EveryKindAndOwnership))]
    public async Task RenameAndDeleteFolderRefuseTheSameFolders(SpecialFolderKind kind, bool? isOwn)
    {
        // One rule for both (#1281): Rename refuses a folder exactly when Delete Folder does, and
        // Delete Folder then asks nothing. The account's own folder of a kind is refused (unmarked
        // counts as its own); one that only shares the name is the user's, and both act on it.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        var folder = new MailFolderModel { AccountId = Work, FullName = "Folder", DisplayName = "Folder", Kind = kind, IsOwnStandard = isOwn };
        var standard = kind != SpecialFolderKind.None && isOwn != false;

        Assert.Equal(standard, f.Vm.RenameFolderRefusal(folder) is not null);
        Assert.False(await f.Vm.DeleteFolderAsync(new FolderTreeNode { Folder = folder, Label = "Folder" }));

        Assert.Equal(standard, f.Shown.Count == 1);
        // Not refused: asked, and answered No by the fixture.
        Assert.Equal(standard ? 0 : 1, f.Asked.Count);
        Assert.Empty(f.Mail.DeletedFolders);
    }

    public static TheoryData<SpecialFolderKind, bool?> EveryKindAndOwnership()
    {
        var data = new TheoryData<SpecialFolderKind, bool?>();
        foreach (var kind in Enum.GetValues<SpecialFolderKind>())
            foreach (var isOwn in new bool?[] { null, true, false })
                data.Add(kind, isOwn);
        return data;
    }

    [Fact]
    public async Task ASecondTrashOfTheAccountsOwnIsRefusedAsAStandardFolder()
    {
        // A second folder the server tags as Trash, beside the Trash the account uses: not this
        // account's Trash, but one of its standard folders all the same. Said after the lookup,
        // which tells the two apart.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        var node = new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = Work, FullName = "Bin", DisplayName = "Bin", Kind = SpecialFolderKind.Trash, IsOwnStandard = true },
            Label = "Bin",
        };

        Assert.False(await f.Vm.DeleteFolderAsync(node));

        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.DeletedFolders);
        Assert.Equal([("'Bin' is a standard folder, so it cannot be deleted.", "Delete Folder")], f.Shown);
    }

    [Fact]
    public async Task AStrayFolderNamedAsTrashIsDeletedLikeAnyOther()
    {
        // A second "Deleted Messages" the account doesn't use: the user's folder, deleted after the
        // usual question, its mail going to the account's Trash (#1281).
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        var node = new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = Work, FullName = "Projects", DisplayName = "Deleted Messages", Kind = SpecialFolderKind.Trash, IsOwnStandard = false },
            Label = "Deleted Messages",
        };

        Assert.True(await f.Vm.DeleteFolderAsync(node));

        Assert.Empty(f.Shown);
        Assert.Equal([("Delete the folder 'Deleted Messages' and move all its messages to Trash?", "Delete Folder")], f.Asked);
        Assert.Equal([(Work, "Projects")], f.Mail.DeletedFolders);
        Assert.Empty(f.Mail.DeletedForGood);
    }

    [Fact]
    public async Task WhenTheServerSaysTheFolderIsTheAccountsOwnItIsRefusedInTheBox()
    {
        // The tree's list said the folder was the user's, but it has since become the account's own
        // (its Archive was deleted in webmail, say). The backend refuses before moving anything; the
        // refusal comes in the Delete Folder box, and the next try is refused before the question.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        f.Mail.DeleteFolderRefusal = new StandardFolderRefusedException(ImapMailService.StandardFolderCannotBeDeleted);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        var folder = new MailFolderModel { AccountId = Work, FullName = "Clients/Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive, IsOwnStandard = false };
        var node = new FolderTreeNode { Folder = folder, Label = "Archive" };
        const string refusal = "'Archive' is a standard folder, so it cannot be deleted.";

        Assert.False(await f.Vm.DeleteFolderAsync(node));
        Assert.Equal([(refusal, "Delete Folder")], f.Shown);
        Assert.False(f.Vm.IsBusy);
        Assert.True(folder.IsOwnStandard);

        Assert.False(await f.Vm.DeleteFolderAsync(node));
        Assert.Single(f.Asked);   // only the first try asked
        Assert.Equal(2, f.Shown.Count);
    }

    [Fact]
    public async Task ArchiveUsesTheAccountsOwnArchiveBeforeOneThatOnlyHasTheName()
    {
        // "Clients/Archive" listed first must not win over the account's own Archive (#1281).
        var mail = new FolderedMailService(
            new Dictionary<Guid, List<MailFolderModel>>
            {
                [Work] =
                [
                    new() { AccountId = Work, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
                    new() { AccountId = Work, FullName = "Clients/Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive, IsOwnStandard = false },
                    new() { AccountId = Work, FullName = "Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive, IsOwnStandard = true },
                ],
            },
            []);
        var vm = new MainViewModel(mail,
            new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(),
            new StubOAuthService(), new StubSyncService(), new StubConfigService(),
            new StubCommandRegistry(), new StubViewService(), new StubRuleService(),
            new StubSmtpService());
        vm.Accounts.Add(new AccountModel { Id = Work, AccountName = "Work", Username = "me@example.com", AuthType = AuthType.OAuth2Microsoft });
        await vm.ConnectAllAccountsAsync();

        Assert.Equal("Archive", vm.ResolveArchiveFolder(Work)?.FullName);
    }

    [Theory]
    [InlineData("Clients/Archive", "Archive", SpecialFolderKind.Archive)]
    [InlineData("[Gmail]/Spam-label", "Spam", SpecialFolderKind.Junk)]
    [InlineData("Old/Sent", "Sent", SpecialFolderKind.Sent)]
    public async Task AUserFolderThatOnlySharesAStandardNameIsDeleted(string fullName, string label, SpecialFolderKind kind)
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        var node = new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = Work, FullName = fullName, DisplayName = label, Kind = kind, IsOwnStandard = false },
            Label = label,
        };

        Assert.True(await f.Vm.DeleteFolderAsync(node));

        Assert.Empty(f.Shown);
        Assert.Single(f.Asked);
        Assert.Equal([(Work, fullName)], f.Mail.DeletedFolders);
    }

    [Fact]
    public async Task TheTrashFolderKeepsItsOwnRefusalWhenTheTreeShowsItAsTrash()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        var node = new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = Work, FullName = "Deleted", DisplayName = "Deleted", Kind = SpecialFolderKind.Trash },
            Label = "Deleted",
        };

        Assert.False(await f.Vm.DeleteFolderAsync(node));

        Assert.Empty(f.Asked);
        Assert.Equal([("'Deleted' is this account's Trash folder, so it cannot be deleted.", "Delete Folder")], f.Shown);
    }

    [Fact]
    public async Task NoDeleteFolderQuestionOpensWhileARefusalBoxIsOpen()
    {
        // A Delete Folder pressed while the box is up asks nothing: the box holds the one-at-a-time
        // guard, as a question does.
        var f = await Fixture.CreateAsync(Work);
        Task<bool>? duringBox = null;
        f.Vm.InformationRequested = (message, title) =>
        {
            f.Shown.Add((message, title));
            duringBox = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
            Assert.True(duringBox.IsCompleted, "a Delete Folder during the box waited on the guard rather than bowing out.");
        };

        await f.Vm.DeleteFolderAsync(Node("INBOX", "Inbox"));
        var afterwards = await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        Assert.NotNull(duringBox);
        Assert.False(await duringBox);
        Assert.Single(f.Shown);
        // Only the Delete Folder pressed after the box closed asked; the guard was released.
        Assert.Single(f.Asked);
        Assert.False(afterwards);   // answered No
    }

    [Fact]
    public async Task TheTrashRefusalBoxKeepsTheGuardUntilItCloses()
    {
        // The Trash refusal comes after the lookup, under its own request's guard: another Delete
        // Folder pressed while its box is up asks nothing.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        Task<bool>? duringBox = null;
        f.Vm.InformationRequested = (message, title) =>
        {
            f.Shown.Add((message, title));
            duringBox = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
            Assert.True(duringBox.IsCompleted, "a Delete Folder during the box waited on the guard rather than bowing out.");
        };

        await f.Vm.DeleteFolderAsync(Node("Deleted", "Deleted"));

        Assert.NotNull(duringBox);
        Assert.False(await duringBox);
        Assert.Equal([("'Deleted' is this account's Trash folder, so it cannot be deleted.", "Delete Folder")], f.Shown);
        Assert.Empty(f.Asked);
    }

    [Fact]
    public async Task APop3BuiltInFolderIsShownTheSameWay()
    {
        var f = await Fixture.CreateAsync(Work);
        var pop = Guid.NewGuid();
        f.Vm.Accounts.Add(new AccountModel { Id = pop, AccountName = "Pop", Username = "me@example.com", BackendKind = BackendKind.Pop3Smtp });
        const string refusal = "Trash is one of the four built-in folders of a POP3 account, so it cannot be deleted.";

        var deleted = await f.Vm.DeleteFolderAsync(new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = pop, FullName = "Trash", DisplayName = "Trash", Kind = SpecialFolderKind.Trash },
            Label = "Trash",
        });

        Assert.False(deleted);
        Assert.Empty(f.Asked);
        Assert.Equal([(refusal, "Delete Folder")], f.Shown);
        Assert.False(f.WasSpoken(refusal));
    }

    [Theory]
    [InlineData("account", "'Work' is an account, not a folder. To remove an account, use Manage Accounts.")]
    [InlineData("heading", "'Favorites' is a heading, not a folder, so it cannot be deleted.")]
    [InlineData("path", "'Lists' is part of a folder path on the server, not a folder, so it cannot be deleted.")]
    [InlineData("allinboxes", "'All Inboxes' is a view, not a folder, so it cannot be deleted.")]
    [InlineData("savedview", "'Mine' is a saved view, not a folder. To delete a view, use Manage Views on the View menu.")]
    [InlineData("calendar", "'Calendar' is a calendar, not a mail folder, so it cannot be deleted.")]
    public async Task EveryOtherRefusalIsShownTheSameWay(string kind, string refusal)
    {
        // Every refusal Delete Folder has goes through the same box, not only Inbox and Trash.
        var f = await Fixture.CreateAsync(Work);
        var node = kind switch
        {
            "account" => new FolderTreeNode { IsHeader = true, AccountId = Work, Label = "Work" },
            "heading" => new FolderTreeNode { IsHeader = true, Label = "Favorites" },
            "path" => new FolderTreeNode { Label = "Lists" },
            "allinboxes" => new FolderTreeNode
            {
                Folder = new MailFolderModel { FullName = "\u0000AllInboxes", DisplayName = "All Inboxes" },
                Label = "All Inboxes",
            },
            "savedview" => new FolderTreeNode
            {
                Folder = new MailFolderModel { FullName = MainViewModel.ViewPrefix + Guid.NewGuid(), DisplayName = "Mine" },
                Label = "Mine",
            },
            _ => new FolderTreeNode { IsCalendarNode = true, Label = "Calendar" },
        };

        var deleted = await f.Vm.DeleteFolderAsync(node);

        Assert.False(deleted);
        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.DeletedFolders);
        Assert.Equal([(refusal, "Delete Folder")], f.Shown);
        Assert.Equal(refusal, f.Vm.StatusText);
        Assert.False(f.WasSpoken(refusal));
    }

    [Fact]
    public async Task NothingSelectedIsShownTheSameWay()
    {
        // The View's entry point refuses a null selection through the same method.
        var f = await Fixture.CreateAsync(Work);

        f.Vm.RefuseFolderDelete(f.Vm.DeleteFolderRefusal(null)!);

        Assert.Equal([("Select a folder in the folder tree first.", "Delete Folder")], f.Shown);
        Assert.False(f.WasSpoken("Select a folder in the folder tree first."));
    }

    [Fact]
    public async Task AFolderInsideTheInboxStillAsks()
    {
        // Only the Inbox itself: on a server that keeps every folder under INBOX, those are ordinary folders.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);

        await f.Vm.DeleteFolderAsync(Node("INBOX.Projects", "Projects"));

        Assert.Single(f.Asked);
    }

    [Fact]
    public async Task ASecondDeleteDuringTheLookupAsksNothing()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);
        f.Mail.HoldTrashLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
        var second = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
        var secondWasRefused = second.IsCompleted;   // not awaited first, so a broken guard fails rather than hangs
        f.Mail.HoldTrashLookup.SetResult();
        await Task.WhenAll(first, second);

        Assert.True(secondWasRefused);
        Assert.False(await second);
        Assert.Single(f.Asked);
    }

    [Fact]
    public async Task DeletingAnotherFolderStillAsks()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Deleted", IsNested: false);

        await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        var (message, title) = Assert.Single(f.Asked);
        Assert.Equal("Delete Folder", title);
        Assert.Equal("Delete the folder 'Projects' and move all its messages to Trash?", message);
    }

    [Fact]
    public async Task ATrashLookupThatFailsStillAsks()
    {
        // The backend refuses Trash itself, and stops when it can't tell where Trash is, so a failed
        // lookup here only means the question is asked as before.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashLookupFails.Add(Work);

        await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        Assert.Single(f.Asked);
    }

    [Fact]
    public async Task AnAccountWithNoTrashIsToldItsMessagesWillBeDeletedPermanently()
    {
        // #1263: with no Trash the backend deletes the folder's mail for good, so the question says
        // so, in the same owned, No-by-default box.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.NoTrashAccounts.Add(Work);

        var deleted = await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        Assert.False(deleted);
        Assert.Empty(f.Mail.DeletedFolders);
        var (message, title) = Assert.Single(f.Asked);
        Assert.Equal("Delete Folder", title);
        Assert.Equal(
            "Delete the folder 'Projects'? This account has no Trash folder, so any messages in it will be deleted permanently and can't be recovered.",
            message);
    }

    [Fact]
    public async Task YesToTheNoTrashQuestionDeletesTheFolder()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.NoTrashAccounts.Add(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };

        var deleted = await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        Assert.True(deleted);
        Assert.Single(f.Asked);
        Assert.Equal([(Work, "Projects")], f.Mail.DeletedForGood);
    }

    [Fact]
    public async Task TheTrashQuestionNeverLetsTheBackendDeleteForGood()
    {
        // The lookup before the question couldn't tell (it timed out, say), so the user was asked about
        // Trash; the backend's own lookup then finds none. It must not delete the mail for good on that
        // answer: it refuses, and the user is asked again with the no-Trash wording (#1263).
        var f = await Fixture.CreateAsync(Work);
        f.Mail.BackendFindsNoTrash.Add(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };

        var deleted = await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        Assert.True(deleted);
        Assert.Equal(["Delete the folder 'Projects' and move all its messages to Trash?",
                      "Delete the folder 'Projects'? This account has no Trash folder, so any messages in it will be deleted permanently and can't be recovered."],
            f.Asked.Select(a => a.Message));
        Assert.Equal([(Work, "Projects")], f.Mail.DeletedForGood);
    }

    [Fact]
    public async Task AnEmptyFolderIsDeletedAfterTheOneQuestion()
    {
        // Nothing would be lost, so the backend asks for no agreement and no second question comes.
        var f = await Fixture.CreateAsync(Work);
        f.Mail.BackendFindsNoTrash.Add(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };

        var deleted = await f.Vm.DeleteFolderAsync(Node("Empty", "Empty"));

        Assert.True(deleted);
        Assert.Single(f.Asked);
        Assert.Equal([(Work, "Empty")], f.Mail.DeletedFolders);
        Assert.Empty(f.Mail.DeletedForGood);
    }

    [Fact]
    public Task TheSecondQuestionNeverOpensOverAnotherRequestsQuestion() => OnOneThread(async () =>
    {
        // Projects is answered with the Trash wording (its lookup couldn't tell) and its delete is
        // held; Clients then starts looking up Trash, which is held too. Projects' backend finds no
        // Trash: its second question must not open while Clients holds the guard (#1211, #1263).
        var f = await Fixture.CreateAsync(Work);
        f.Mail.BackendFindsNoTrash.Add(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        f.Mail.HoldFolderDelete = new TaskCompletionSource();

        var projects = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
        f.Mail.HoldTrashLookup = new TaskCompletionSource();
        var clients = f.Vm.DeleteFolderAsync(Node("Clients", "Clients"));
        f.Mail.HoldFolderDelete.SetResult();
        var projectsDeleted = await projects;
        var askedWhileClientsLookedUp = f.Asked.Count;
        f.Mail.HoldTrashLookup.SetResult();
        await clients;

        Assert.False(projectsDeleted);
        Assert.Equal(1, askedWhileClientsLookedUp);
        Assert.DoesNotContain((Work, "Projects"), f.Mail.DeletedFolders);
        Assert.Equal("Delete the folder 'Projects' and move all its messages to Trash?", f.Asked[0].Message);
    });

    [Fact]
    public async Task NoToTheSecondQuestionDeletesNothing()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.BackendFindsNoTrash.Add(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return f.Asked.Count == 1; };

        var deleted = await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        Assert.False(deleted);
        Assert.Equal(2, f.Asked.Count);
        Assert.Empty(f.Mail.DeletedFolders);
        Assert.Equal("Folder 'Projects' was not deleted.", f.Vm.StatusText);
        Assert.False(f.Vm.IsBusy);
    }

    [Theory]
    [InlineData(false)]  // the backend can't say (Graph, POP3, a list the server refused)
    [InlineData(true)]   // the lookup threw
    public async Task ATrashLookupWithNoAnswerKeepsTheTrashQuestion(bool lookupThrows)
    {
        // Not knowing is not "no Trash": the backend stops rather than delete for good when it can't
        // tell, so the question about Trash stays.
        var f = await Fixture.CreateAsync(Work);
        if (lookupThrows) f.Mail.TrashLookupFails.Add(Work);

        await f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));

        var (message, _) = Assert.Single(f.Asked);
        Assert.Equal("Delete the folder 'Projects' and move all its messages to Trash?", message);
    }

    [Fact]
    public void TheQuestionDependsOnlyOnWhetherTheAccountHasNoTrash()
    {
        Assert.Equal("Delete the folder 'A' and move all its messages to Trash?",
            MainViewModel.DeleteFolderQuestion("A", TrashLookup.Found(new TrashFolderInfo("Trash", IsNested: false))));
        Assert.Equal("Delete the folder 'A' and move all its messages to Trash?",
            MainViewModel.DeleteFolderQuestion("A", TrashLookup.Unknown));
        Assert.StartsWith("Delete the folder 'A'? This account has no Trash folder",
            MainViewModel.DeleteFolderQuestion("A", TrashLookup.None), StringComparison.Ordinal);
    }

    /// <summary>An account can have two folders that look like Trash. Only the emptied one's messages have gone.</summary>
    [Theory]
    [InlineData(true, true, "Deleted Items")]
    [InlineData(false, true, "Trash,Deleted Items")]   // not known which was emptied, so neither tab closes
    [InlineData(false, false, "")]                     // not known, but there is only the one
    public async Task EmptyTrashClosesOnlyTheTabsOfTheFolderItEmptied(bool folderKnown, bool twoTrashes, string left)
    {
        var f = await Fixture.CreateAsync(Work);
        string[] names = twoTrashes ? ["Trash", "Deleted Items"] : ["Trash"];
        f.Vm.CachedFolders[Work].AddRange(names.Select(n =>
            new MailFolderModel { AccountId = Work, FullName = n, DisplayName = n, Kind = SpecialFolderKind.Trash }));
        if (folderKnown) f.Mail.TrashFolders[Work] = new TrashFolderInfo("Trash", IsNested: false);
        f.Vm.DestructiveConfirmationRequested = (_, _) => true;
        foreach (var name in names)
            f.Vm.OpenMessageTab(new MailMessageSummary { AccountId = Work, FolderName = name, MessageId = "1", Subject = name });

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal([Work], f.Mail.EmptiedTrash);
        Assert.Equal(left, string.Join(',', f.Vm.OpenTabs.OfType<MessageTabViewModel>().Select(t => t.Summary.FolderName)));
    }

    [Fact]
    public async Task EmptyTrashNamesANestedTrashFolder()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Clients/Trash", IsNested: true);

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, title) = Assert.Single(f.Asked);
        Assert.Equal("Empty Trash", title);
        Assert.Contains("\n\nThe Trash folder is Clients/Trash.\n\n", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]  // a top-level Trash
    [InlineData(true)]   // the lookup failed
    public async Task EmptyTrashQuestionIsUnchangedOtherwise(bool lookupFails)
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Trash", IsNested: false);
        if (lookupFails) f.Mail.TrashLookupFails.Add(Work);

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Equal(
            "This will permanently delete all messages in the Trash of Work. This cannot be undone.\n\nYou can turn off this confirmation in Settings.",
            message);
    }

    [Fact]
    public Task AFolderStillBeingDeletedDoesNotHoldUpTheNextQuestion() => OnOneThread(async () =>
    {
        var f = await Fixture.CreateAsync(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        f.Mail.HoldFolderDelete = new TaskCompletionSource();  // resumes the waiters one by one, on this thread, as the UI thread would

        var first = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
        var second = f.Vm.DeleteFolderAsync(Node("Clients", "Clients"));
        f.Mail.HoldFolderDelete.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(["Delete the folder 'Projects' and move all its messages to Trash?",
                      "Delete the folder 'Clients' and move all its messages to Trash?"],
            f.Asked.Select(a => a.Message));
        Assert.Equal(2, f.Mail.DeletedFolders.Count);
    });

    [Fact]
    public async Task AnEarlierDeleteFinishingDoesNotReleaseALaterQuestion()
    {
        // Projects is answered and still being deleted when Clients starts looking up Trash. Projects
        // finishing must not let a second press on Clients ask over the first.
        var f = await Fixture.CreateAsync(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        f.Mail.HoldFolderDelete = new TaskCompletionSource();

        var projects = f.Vm.DeleteFolderAsync(Node("Projects", "Projects"));
        f.Mail.HoldTrashLookup = new TaskCompletionSource();
        var clients = f.Vm.DeleteFolderAsync(Node("Clients", "Clients"));
        f.Mail.HoldFolderDelete.SetResult();
        await projects;
        // Not awaited here: if the guard had been released, this press would wait on the held lookup.
        var clientsAgain = f.Vm.DeleteFolderAsync(Node("Clients", "Clients"));
        f.Mail.HoldTrashLookup.SetResult();
        await clients;

        Assert.False(await clientsAgain);
        Assert.Equal(2, f.Asked.Count);
    }

    [Fact]
    public async Task ASecondEmptyTrashDuringTheLookupAsksNothing()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.HoldTrashLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = f.Vm.EmptyTrashCommand.ExecuteAsync(null);
        var second = f.Vm.EmptyTrashCommand.ExecuteAsync(null);
        var secondWasRefused = second.IsCompleted;   // not awaited first, so a broken guard fails rather than hangs
        f.Mail.HoldTrashLookup.SetResult();
        await Task.WhenAll(first, second);

        Assert.True(secondWasRefused);
        Assert.Single(f.Asked);
    }

    [Fact]
    public Task AnEmptyStillRunningDoesNotHoldUpTheNextQuestion() => OnOneThread(async () =>
    {
        var f = await Fixture.CreateAsync(Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        f.Mail.HoldEmptyTrash = new TaskCompletionSource();  // resumes the waiters one by one, on this thread, as the UI thread would

        var first = f.Vm.EmptyTrashCommand.ExecuteAsync(null);
        var second = f.Vm.EmptyTrashCommand.ExecuteAsync(null);
        f.Mail.HoldEmptyTrash.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(2, f.Asked.Count);
        Assert.Equal([Work, Work], f.Mail.EmptiedTrash);
    });

    [Fact]
    public async Task SeveralAccountsNameEachNestedTrashByAccount()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Clients/Trash", IsNested: true);
        f.Mail.TrashFolders[Home] = new TrashFolderInfo("Trash", IsNested: false);

        var note = await f.Vm.NestedTrashNoteAsync(f.Vm.Accounts.ToList());

        Assert.Equal("\n\nThe Trash folder for Work is Clients/Trash.", note);
    }

    [Fact]
    public async Task ANestedTrashOnAnAccountWithNoNameIsNamedByItsAddress()
    {
        // Seen in a 0.8.83 test build: "The Trash folder for  is [Gmail]/Trash." with the name blank.
        var f = await Fixture.CreateAsync(Work, Home);
        f.Vm.Accounts.Single(a => a.Id == Work).AccountName = "";
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Clients/Trash", IsNested: true);

        var note = await f.Vm.NestedTrashNoteAsync(f.Vm.Accounts.ToList());

        Assert.Equal("\n\nThe Trash folder for me@example.com is Clients/Trash.", note);
    }

    [Fact]
    public void EmptyTrashFromOneAccountNamesIt()
    {
        Assert.Equal("This will permanently delete 7 messages from the Trash of Gmail. This cannot be undone.",
            MainViewModel.EmptyTrashQuestion([("Gmail", 7)]));
        Assert.Equal("This will permanently delete 1 message from the Trash of Gmail. This cannot be undone.",
            MainViewModel.EmptyTrashQuestion([("Gmail", 1)]));
        Assert.Equal("This will permanently delete all messages in the Trash of Gmail. This cannot be undone.",
            MainViewModel.EmptyTrashQuestion([("Gmail", null)]));
    }

    [Fact]
    public void EmptyTrashFromACombinedFolderNamesEveryAccountAndItsCount()
    {
        // From All Inboxes, Empty Trash empties every account's Trash. The question used to say only
        // "10 messages from your trash".
        Assert.Equal(
            "This will permanently delete the messages in the Trash of all 4 accounts. This cannot be undone.\n\n" +
            "Gmail: 7 messages\nWork: 1 message\nHome: all messages\nSchool: no messages",
            MainViewModel.EmptyTrashQuestion([("Gmail", 7), ("Work", 1), ("Home", null), ("School", 0)]));
    }

    [Fact]
    public async Task EmptyTrashFromAllInboxesAsksAboutEveryAccount()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, title) = Assert.Single(f.Asked);
        Assert.Equal("Empty Trash", title);
        Assert.StartsWith(
            "This will permanently delete the messages in the Trash of both accounts. This cannot be undone.\n\nWork: ",
            message, StringComparison.Ordinal);
        Assert.Contains("\nHome: ", message, StringComparison.Ordinal);
    }

    // #1325: right after a permanent delete in Trash, the question gave the count from the last sync
    // ("Work: 8 messages" with 7 on the server, "Nested: 1 message" with none). It asks the server.

    /// <summary>Gives an account a cached Trash folder with <paramref name="count"/>, as the last sync left it.</summary>
    private static void CacheTrashCount(Fixture f, Guid account, int count) =>
        f.Vm.CachedFolders[account].Add(new MailFolderModel
        {
            AccountId = account, FullName = "Trash", DisplayName = "Trash", Kind = SpecialFolderKind.Trash, MessageCount = count,
        });

    [Fact]
    public async Task EmptyTrashCountsWhatIsOnTheServerNowNotTheCachedCount()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        CacheTrashCount(f, Work, 8);
        CacheTrashCount(f, Home, 1);
        f.Mail.TrashCounts[Work] = 7;   // one deleted for good since the last sync
        f.Mail.TrashCounts[Home] = 0;   // its only message deleted for good
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        // 0 from the server is known: that Trash is empty, not "all messages".
        Assert.Contains("\n\nWork: 7 messages\nHome: no messages", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "The Trash of Work is already empty.")]
    [InlineData(true, "The Trash of both accounts is already empty.")]
    public async Task WhenEveryTrashIsEmptyOnTheServerItIsSaidOnceAndNothingIsAsked(bool twoAccounts, string said)
    {
        // The issue's "Nested: 1 message" with none left: asking to delete "all messages" from an empty
        // Trash says there is mail to lose. A cached count is still not taken as empty.
        var f = twoAccounts ? await Fixture.CreateAsync(Work, Home) : await Fixture.CreateAsync(Work);
        CacheTrashCount(f, Work, 1);
        f.Mail.TrashCounts[Work] = 0;
        if (twoAccounts)
        {
            CacheTrashCount(f, Home, 2);
            f.Mail.TrashCounts[Home] = 0;
            f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;
        }

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Asked);
        // A result, not a box: nothing was lost and there is nothing to decide.
        Assert.Empty(f.Shown);
        Assert.Equal(said, f.Vm.StatusText);
        Assert.Equal([(said, AnnouncementCategory.Result)],
                     f.Announced.Announced.Where(a => a.Text == said && a.Category != AnnouncementCategory.Silent).ToList());
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Theory]
    [InlineData(new[] { "Work" }, "The Trash of Work is already empty.")]
    [InlineData(new[] { "Work", "Home" }, "The Trash of both accounts is already empty.")]
    [InlineData(new[] { "Work", "Home", "School" }, "The Trash of all 3 accounts is already empty.")]
    public void TheAlreadyEmptyResultCountsTheAccountsAsTheQuestionDoes(string[] accounts, string said) =>
        // "every account" was wrong from a saved view of two accounts out of three (#1325 review).
        Assert.Equal(said, MainViewModel.TrashAlreadyEmptyText(accounts));

    [Fact]
    public async Task WhenTheServerSaysTheTrashOnShowIsEmptyItsLeftoverRowsGo()
    {
        // Viewing Trash with rows the server no longer has (deleted for good from another client):
        // it was said that the Trash was empty and the rows stayed on show (#1325 review).
        var f = await Fixture.CreateAsync(Work);
        CacheTrashCount(f, Work, 2);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Trash", IsNested: false);
        f.Mail.TrashCounts[Work] = 0;
        var trash = f.Vm.CachedFolders[Work].Single(x => x.Kind == SpecialFolderKind.Trash);
        await f.Vm.SelectFolderCommand.ExecuteAsync(trash);
        MailMessageSummary[] rows =
        [
            new() { MessageId = "1", AccountId = Work, FolderName = "Trash", Subject = "Gone 1" },
            new() { MessageId = "2", AccountId = Work, FolderName = "Trash", Subject = "Gone 2" },
        ];
        f.Vm.Messages.Clear();
        foreach (var m in rows) f.Vm.Messages.Add(m);
        typeof(MainViewModel)
            .GetField("_rawMessages", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(f.Vm, rows.ToList());

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Asked);
        Assert.Equal("The Trash of Work is already empty.", f.Vm.StatusText);
        Assert.Empty(f.Vm.Messages);
        Assert.Empty(f.Vm.LoadedMessages);
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task RowsInAnotherFolderThatLooksLikeTrashStay()
    {
        // The server counted the tagged "Trash"; "Deleted Items" beside it is Trash by its name only,
        // and the count says nothing about it (#1365 review).
        var f = await Fixture.CreateAsync(Work);
        CacheTrashCount(f, Work, 0);
        var deletedItems = new MailFolderModel
        {
            AccountId = Work, FullName = "Deleted Items", DisplayName = "Deleted Items", Kind = SpecialFolderKind.Trash,
        };
        f.Vm.CachedFolders[Work].Add(deletedItems);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Trash", IsNested: false);
        f.Mail.TrashCounts[Work] = 0;
        await f.Vm.SelectFolderCommand.ExecuteAsync(deletedItems);
        MailMessageSummary[] rows =
        [
            new() { MessageId = "1", AccountId = Work, FolderName = "Deleted Items", Subject = "Still here 1" },
            new() { MessageId = "2", AccountId = Work, FolderName = "Deleted Items", Subject = "Still here 2" },
        ];
        f.Vm.Messages.Clear();
        foreach (var m in rows) f.Vm.Messages.Add(m);
        typeof(MainViewModel)
            .GetField("_rawMessages", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(f.Vm, rows.ToList());

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal("The Trash of Work is already empty.", f.Vm.StatusText);
        Assert.Equal(2, f.Vm.Messages.Count);
        Assert.Equal(2, f.Vm.LoadedMessages.Count);
    }

    [Fact]
    public async Task EmptyTrashCountsTheServerEvenWhileViewingTrash()
    {
        // In a Trash view the rows on screen were counted, which leaves out mail older than the sync
        // range and anything another client put there since. Emptying takes all of it.
        var f = await Fixture.CreateAsync(Work);
        CacheTrashCount(f, Work, 3);
        f.Mail.TrashCounts[Work] = 12;
        f.Vm.SelectedFolder = f.Vm.CachedFolders[Work].Single(x => x.Kind == SpecialFolderKind.Trash);

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.StartsWith("This will permanently delete 12 messages from the Trash of Work.", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheServerCannotBeCountedTheCachedCountStandsIn()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        CacheTrashCount(f, Work, 8);
        CacheTrashCount(f, Home, 3);
        // Work's server can't be counted: not in TrashCounts.
        f.Mail.TrashCounts[Home] = 2;
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Contains("\n\nWork: 8 messages\nHome: 2 messages", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyTrashFromAnAccountsAllMailEmptiesOnlyThatAccount()
    {
        // Seen in acceptance testing of a 0.8.83 build: "All Mail – Nested" emptied every account.
        var f = await Fixture.CreateAsync(Work, Home);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        f.Vm.SelectedFolder = MainViewModel.CreateAccountMailVirtualFolder(f.Vm.Accounts.Single(a => a.Id == Home));

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Contains(" the Trash of Home.", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Work", message, StringComparison.Ordinal);
        Assert.Equal([Home], f.Mail.EmptiedTrash);
    }

    // #1278: with Work's Inbox open and focus on Home's folder in the tree, Empty Trash was about Work.

    private static readonly FolderTreeNode HomeClients = new()
    {
        Label = "Clients", Folder = new MailFolderModel { AccountId = Home, FullName = "Clients", DisplayName = "Clients" },
    };

    /// <summary>The user is in the folder tree, on this item; null is a tree with nothing selected.</summary>
    private static void InTheTreeOn(Fixture f, FolderTreeNode? node) => f.Vm.FolderTreePlaceRequested = () => (true, node);

    private static MailFolderModel OpenInbox(Fixture f, Guid account) =>
        f.Vm.SelectedFolder = f.Vm.CachedFolders[account].Single(x => x.Kind == SpecialFolderKind.Inbox);

    [Fact]
    public async Task FromTheFolderTreeTheSelectedFoldersAccountIsNamedAndEmptied()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        OpenInbox(f, Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };

        InTheTreeOn(f, HomeClients);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Contains(" the Trash of Home.", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Work", message, StringComparison.Ordinal);
        Assert.Equal([Home], f.Mail.EmptiedTrash);
    }

    // With the question turned off, it is still asked when the tree is on another account than the open folder.

    [Theory]
    [InlineData("Work", true)]
    [InlineData("Work", false)]
    [InlineData("all inboxes", false)]   // Work and Home, not Home alone
    [InlineData("contact", false)]       // no account's folder
    [InlineData("nothing", false)]
    public async Task AnotherAccountInTheTreeIsAskedAboutWithTheQuestionTurnedOff(string open, bool yes)
    {
        var f = await Fixture.CreateAsync(Work, Home);
        f.Config.Load().ConfirmEmptyTrash = false;
        f.Vm.SelectedAccount = f.Vm.Accounts.Single(a => a.Id == Home);   // the account list doesn't settle it
        f.Vm.SelectedFolder = open switch
        {
            "Work" => OpenInbox(f, Work),
            "all inboxes" => MainViewModel.AllInboxesFolder,
            "contact" => MainViewModel.CreateContactMailVirtualFolder("bob@example.com", MainViewModel.ContactMailDirection.From),
            _ => null,
        };
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return yes; };

        InTheTreeOn(f, HomeClients);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Contains(" the Trash of Home.", message, StringComparison.Ordinal);
        Assert.EndsWith(open == "nothing" ? "QuickMail always asks when no folder is open."
            : "QuickMail always asks when the folder tree and the folder you have open are for different accounts.",
            message, StringComparison.Ordinal);
        Assert.Equal(yes ? [Home] : [], f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task AnotherAccountInTheTreeIsNotEmptiedWhenNothingCanAsk()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        f.Config.Load().ConfirmEmptyTrash = false;
        OpenInbox(f, Work);
        f.Vm.DestructiveConfirmationRequested = null;

        InTheTreeOn(f, HomeClients);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]    // no account selected either: the first one is only a guess
    [InlineData(false, false)]
    public async Task WithNoFolderOpenItAsksAwayFromTheTreeToo(bool accountSelected, bool yes)
    {
        var f = await Fixture.CreateAsync(Work, Home);
        f.Config.Load().ConfirmEmptyTrash = false;
        f.Vm.SelectedFolder = null;
        f.Vm.SelectedAccount = accountSelected ? f.Vm.Accounts.Single(a => a.Id == Home) : null;
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return yes; };

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Contains(accountSelected ? " the Trash of Home." : " the Trash of Work.", message, StringComparison.Ordinal);
        Assert.EndsWith(MainViewModel.EmptyTrashAsksWithNoFolder, message, StringComparison.Ordinal);
        Assert.Equal(!yes ? [] : accountSelected ? [Home] : [Work], f.Mail.EmptiedTrash);
    }

    [Theory]
    [InlineData("the open folder's account")]
    [InlineData("the only account, no folder open")]
    [InlineData("not in the tree")]
    public async Task WithTheQuestionTurnedOffNothingElseIsAsked(string where)
    {
        var f = where.StartsWith("the only", StringComparison.Ordinal)
            ? await Fixture.CreateAsync(Home) : await Fixture.CreateAsync(Work, Home);
        f.Config.Load().ConfirmEmptyTrash = false;
        if (f.Vm.Accounts.Count == 1) f.Vm.SelectedFolder = null;
        else OpenInbox(f, where == "not in the tree" ? Work : Home);

        f.Vm.FolderTreePlaceRequested = () => (where != "not in the tree", HomeClients);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Asked);
        Assert.Equal([where == "not in the tree" ? Work : Home], f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task OnlyAQuestionSettingsCanTurnOffSaysSo()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        OpenInbox(f, Work);
        InTheTreeOn(f, HomeClients);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);
        OpenInbox(f, Home);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal(2, f.Asked.Count);
        Assert.DoesNotContain("turn off", f.Asked[0].Message, StringComparison.Ordinal);
        Assert.EndsWith(MainViewModel.EmptyTrashAsksForAnotherAccount, f.Asked[0].Message, StringComparison.Ordinal);
        Assert.EndsWith("You can turn off this confirmation in Settings.", f.Asked[1].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InTheTreeWithNothingSelectedNothingIsEmptied(bool ask)
    {
        // Not the open folder's account: that is not where the user is.
        var f = await Fixture.CreateAsync(Work, Home);
        OpenInbox(f, Work);
        f.Vm.DestructiveConfirmationRequested = ask ? (message, title) => { f.Asked.Add((message, title)); return true; } : null;

        InTheTreeOn(f, null);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal([(MainViewModel.EmptyTrashNoScope, "Empty Trash")], f.Shown);
        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task TheTreesSelectionIsIgnoredWhenTheUserIsNotInTheTree()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        OpenInbox(f, Work);
        f.Vm.DestructiveConfirmationRequested = null;
        f.Vm.FolderTreePlaceRequested = () => (false, HomeClients);

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal([Work], f.Mail.EmptiedTrash);
        Assert.Equal("Trash was already empty for Work.", f.Vm.StatusText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyingTheTrashOnShowMovesFocusOnlyWhenTheUserIsNotInTheTree(bool inTree)
    {
        var f = await Fixture.CreateAsync(Work);
        CacheTrashCount(f, Work, 1);
        var trash = f.Vm.CachedFolders[Work].Single(x => x.Kind == SpecialFolderKind.Trash);
        f.Vm.SelectedFolder = trash;
        Show(f, new MailMessageSummary { MessageId = "1", AccountId = Work, FolderName = "Trash", Subject = "Gone" });
        f.Vm.SelectedMessage = f.Vm.Messages[0];
        f.Vm.DestructiveConfirmationRequested = null;
        f.Vm.FolderTreePlaceRequested = () => (inTree, new FolderTreeNode { Label = "Trash", Folder = trash });
        f.Vm.FolderTreeHoldsFocusRequested = () => inTree;
        var focusMoves = 0;
        f.Vm.MessageListFocusNowRequested += () => { focusMoves++; return true; };
        f.Vm.MessageListFocusRequested += () => focusMoves++;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Vm.Messages);
        Assert.Null(f.Vm.SelectedMessage);
        Assert.Equal(inTree ? 0 : 1, focusMoves);
    }

    // The folder the question was about is the one emptied, or none is (#1278 review).

    [Fact]
    public async Task TheFolderFoundForTheQuestionIsTheOneEmptied()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Clients/Trash", IsNested: true);
        f.Vm.DestructiveConfirmationRequested = (_, _) => true;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal(["Clients/Trash"], f.Mail.EmptiedFolders);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // the question's own lookup failed, so it could name no folder
    public async Task ATrashThatIsNotTheOneAskedAboutIsNotEmptied(bool questionLookupFails)
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.TrashFolders[Work] = new TrashFolderInfo("Trash", IsNested: false);
        // The Trash is empty by the later count, which must not read as this having emptied it.
        f.Mail.TrashCounts[Work] = 3;
        if (questionLookupFails) f.Mail.TrashLookupFails.Add(Work);
        f.Vm.DestructiveConfirmationRequested = (_, _) =>
        {
            f.Mail.TrashLookupFails.Clear();
            f.Mail.TrashFolders[Work] = new TrashFolderInfo("Clients/Trash", IsNested: true);
            f.Mail.TrashCounts[Work] = 0;
            return true;
        };

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Mail.EmptiedTrash);
        const string refusal = "Empty trash failed: its Trash folder is not the one you were asked about.";
        Assert.Equal(refusal, f.Vm.StatusText);
        // In a box, as the refusals before the question are, and so not spoken as well.
        Assert.Equal([(refusal, "Empty Trash")], f.Shown);
        Assert.False(f.WasSpoken(refusal));
    }

    [Fact]
    public async Task ATrashTheServerWillNotNameIsNotEmptiedAfterTheQuestion()
    {
        // Neither the question nor the look after it had an answer: whatever a third look found, nobody
        // was told of. Home's Trash is fixed, so it has no folder to name and is emptied.
        var f = await Fixture.CreateAsync(Work, Home);
        f.Mail.TrashNotListed.Add(Work);
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Single(f.Asked);
        Assert.Equal([Home], f.Mail.EmptiedTrash);
        var (said, title) = Assert.Single(f.Shown);
        Assert.Equal("Empty Trash", title);
        Assert.Contains("Could not empty Work: the server did not say which folder is its Trash.", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FromAnywhereElseTheOpenFoldersAccountIsNamedAndEmptied()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        OpenInbox(f, Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Contains(" the Trash of Work.", Assert.Single(f.Asked).Message, StringComparison.Ordinal);
        Assert.Equal([Work], f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task ASectionHeadingInTheTreeEmptiesNothingEvenWithTheQuestionOff()
    {
        // The open folder's account is not where the user is, and with the question off nothing would say so.
        var f = await Fixture.CreateAsync(Work, Home);
        OpenInbox(f, Work);
        f.Vm.DestructiveConfirmationRequested = null;

        InTheTreeOn(f, new FolderTreeNode { IsHeader = true, Label = "Favorites", SectionKey = FolderTreeOrder.Favorites });
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal([(MainViewModel.EmptyTrashNoScope, "Empty Trash")], f.Shown);
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task TheAccountNamedIsTheOneEmptiedWhenTheSelectionChangesDuringTheQuestion()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        OpenInbox(f, Work);
        f.Vm.DestructiveConfirmationRequested = (message, title) =>
        {
            f.Asked.Add((message, title));
            OpenInbox(f, Work);
            f.Vm.SelectedAccount = f.Vm.Accounts.Single(a => a.Id == Work);
            return true;
        };

        InTheTreeOn(f, HomeClients);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Contains(" the Trash of Home.", Assert.Single(f.Asked).Message, StringComparison.Ordinal);
        Assert.Equal([Home], f.Mail.EmptiedTrash);
    }

    /// <summary>Puts rows on show, in the list and behind it, as loading a folder does.</summary>
    private static void Show(Fixture f, params MailMessageSummary[] rows)
    {
        f.Vm.Messages.Clear();
        foreach (var m in rows) f.Vm.Messages.Add(m);
        typeof(MainViewModel)
            .GetField("_rawMessages", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(f.Vm, rows.ToList());
    }

    [Fact]
    public async Task MovingFromTrashToTheInboxDuringTheQuestionKeepsTheInboxsRows()
    {
        // The rows were taken off whatever folder was open after the question, if Trash was open before it.
        var f = await Fixture.CreateAsync(Work);
        CacheTrashCount(f, Work, 3);
        f.Vm.SelectedFolder = f.Vm.CachedFolders[Work].Single(x => x.Kind == SpecialFolderKind.Trash);
        f.Vm.DestructiveConfirmationRequested = (_, _) =>
        {
            OpenInbox(f, Work);
            Show(f, new MailMessageSummary { MessageId = "1", AccountId = Work, FolderName = "INBOX", Subject = "Keep" });
            return true;
        };

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal([Work], f.Mail.EmptiedTrash);
        Assert.Single(f.Vm.Messages);
    }

    [Fact]
    public async Task EmptyingAnotherAccountsTrashFromTheTreeLeavesTheTrashOnShowAlone()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        CacheTrashCount(f, Work, 1);
        CacheTrashCount(f, Home, 4);
        f.Vm.SelectedFolder = f.Vm.CachedFolders[Work].Single(x => x.Kind == SpecialFolderKind.Trash);
        Show(f, new MailMessageSummary { MessageId = "1", AccountId = Work, FolderName = "Trash", Subject = "Keep" });
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };

        InTheTreeOn(f, HomeClients);
        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        // Home's cached count, not the count of Home's rows in Work's Trash, which is none.
        Assert.StartsWith("This will permanently delete 4 messages from the Trash of Home.",
            Assert.Single(f.Asked).Message, StringComparison.Ordinal);
        Assert.Single(f.Vm.Messages);
    }

    [Fact]
    public async Task AnAccountWithNoTrashIsNotListed()
    {
        // Seen in acceptance testing of a 0.8.83 build: "NoTrash: all messages" read as if all that
        // account's mail would go, though it has no Trash to empty.
        var f = await Fixture.CreateAsync(Work, Home);
        f.Mail.NoTrashAccounts.Add(Home);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.StartsWith("This will permanently delete all messages in the Trash of Work.", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Home", message, StringComparison.Ordinal);
        Assert.Equal([Work], f.Mail.EmptiedTrash);
        Assert.Contains("No trash folder found for Home.", f.Vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithNoAccountThatHasATrashABoxSaysSoAndNothingIsEmptied()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.NoTrashAccounts.Add(Work);

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Asked);
        Assert.Equal([("No trash folder found.", "Empty Trash")], f.Shown);
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task ATrashMadeWhileTheQuestionIsOpenIsNotEmptied()
    {
        // The emptying looks the Trash up again; an account the question left out must not be
        // emptied because a Trash appeared in between, as one made in webmail would.
        var f = await Fixture.CreateAsync(Work, Home);
        f.Mail.NoTrashAccounts.Add(Home);
        f.Mail.TrashAppearsBeforeEmptying.Add(Home);
        f.Vm.DestructiveConfirmationRequested = (message, title) => { f.Asked.Add((message, title)); return true; };
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Single(f.Asked);
        Assert.Equal([Work], f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task AnAccountLeftOutAloneIsNotEmptiedEvenIfATrashAppears()
    {
        var f = await Fixture.CreateAsync(Work);
        f.Mail.NoTrashAccounts.Add(Work);
        f.Mail.TrashAppearsBeforeEmptying.Add(Work);

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task AnAccountSharingItsNameIsToldApartEvenWhenOnlyItIsEmptied()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        foreach (var a in f.Vm.Accounts) a.AccountName = "Home";
        f.Vm.Accounts.Single(a => a.Id == Home).Username = "home@example.com";
        f.Vm.SelectedFolder = MainViewModel.CreateAccountMailVirtualFolder(f.Vm.Accounts.Single(a => a.Id == Home));

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Contains("the Trash of Home (home@example.com).", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoAccountsWithOneNameAreToldApartByAddress()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        foreach (var a in f.Vm.Accounts) a.AccountName = "Gmail";
        f.Vm.Accounts.Single(a => a.Id == Home).Username = "home@example.com";
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Contains("Gmail (me@example.com): ", message, StringComparison.Ordinal);
        Assert.Contains("Gmail (home@example.com): ", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyTrashFromSearchResultsSaysWhyAndEmptiesNothing()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        var shown = new List<(string Message, string Title)>();
        f.Vm.InformationRequested = (message, title) => shown.Add((message, title));
        f.Vm.SelectedFolder = new MailFolderModel { FullName = MainViewModel.SearchResultsPrefix + Work + "|invoice" };

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal([(MainViewModel.EmptyTrashNoScope, "Empty Trash")], shown);
        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Theory]
    [InlineData(true)]   // All Inboxes, as Advanced Search's "This folder" starts
    [InlineData(false)]  // one account's Inbox
    public async Task EmptyTrashWithASearchInTheFolderSaysWhyAndEmptiesNothing(bool allInboxes)
    {
        // Acceptance testing of a 0.8.83 build: a search within All Inboxes emptied every account's Trash.
        var f = await Fixture.CreateAsync(Work, Home);
        f.Vm.SelectedFolder = allInboxes
            ? MainViewModel.AllInboxesFolder
            : new MailFolderModel { AccountId = Work, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox };
        await f.Vm.ApplySearchTextAsync("invoice");

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal([(MainViewModel.EmptyTrashWhileSearching, "Empty Trash")], f.Shown);
        Assert.Empty(f.Asked);
        Assert.Empty(f.Mail.EmptiedTrash);
    }

    [Fact]
    public async Task OnceTheSearchIsClearedEmptyTrashAsksAgain()
    {
        var f = await Fixture.CreateAsync(Work, Home);
        f.Vm.SelectedFolder = MainViewModel.AllInboxesFolder;
        await f.Vm.ApplySearchTextAsync("invoice");
        f.Vm.ClearSearchCommand.Execute(null);

        await f.Vm.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Empty(f.Shown);
        Assert.Single(f.Asked);
    }
}
