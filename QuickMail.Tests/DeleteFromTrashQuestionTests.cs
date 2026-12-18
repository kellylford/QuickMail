// Deleting a message that is already in Trash — issue #1282.
//
// Delete in Trash deletes for good (PermanentlyDeleteBatchAsync), so it asks first, as Outlook does,
// through the same owned, No-default box as Empty Trash and the no-Trash question. It asks before any
// row leaves the list, so No leaves the list, the selection and focus exactly as they were.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public class DeleteFromTrashQuestionTests
{
    private static readonly Guid Work = Guid.Parse("88888888-1111-1111-1111-111111111111");
    private static readonly Guid Home = Guid.Parse("88888888-2222-2222-2222-222222222222");

    private static MailMessageSummary Msg(Guid account, string folder, string id, int daysAgo) => new()
    {
        MessageId  = id,
        AccountId  = account,
        FolderName = folder,
        From       = "someone@example.com",
        Subject    = $"Subject {id}",
        Date       = DateTimeOffset.Now.AddDays(-daysAgo),
    };

    private static readonly string[] AllThree = ["a", "b", "c"];

    private static IEnumerable<string> Ids(Fixture f) => f.Vm.Messages.Select(m => m.MessageId);

    private static List<MailFolderModel> Folders(Guid account) =>
    [
        new() { AccountId = account, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
        new() { AccountId = account, FullName = "Trash", DisplayName = "Trash", Kind = SpecialFolderKind.Trash },
    ];

    private sealed class Fixture
    {
        public required MainViewModel Vm { get; init; }
        public required FolderedMailService Mail { get; init; }
        public List<(string Message, string Title)> Asked { get; } = new();

        /// <summary>What the stand-in View answers; null leaves the question unwired, as in a headless run.</summary>
        public bool? Answer
        {
            set
            {
                if (value is not { } answer) { Vm.DestructiveConfirmationRequested = null; return; }
                Vm.DestructiveConfirmationRequested = (message, title) => { Asked.Add((message, title)); return answer; };
            }
        }

        public MailMessageSummary Row(string id) => Vm.Messages.First(m => m.MessageId == id);

        public static async Task<Fixture> CreateAsync(MailFolderModel? open = null)
        {
            var mail = new FolderedMailService(
                new Dictionary<Guid, List<MailFolderModel>> { [Work] = Folders(Work), [Home] = Folders(Home) },
                new Dictionary<(Guid, string), List<MailMessageSummary>>
                {
                    [(Work, "Trash")] = [Msg(Work, "Trash", "a", 0), Msg(Work, "Trash", "b", 1), Msg(Work, "Trash", "c", 2)],
                    [(Home, "Trash")] = [Msg(Home, "Trash", "h", 3)],
                    [(Work, "INBOX")] = [Msg(Work, "INBOX", "i", 0), Msg(Work, "INBOX", "j", 1)],
                });

            var vm = new MainViewModel(mail,
                new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(),
                new StubOAuthService(), new StubSyncService(), new StubConfigService(),
                new StubCommandRegistry(), new StubViewService(), new StubRuleService(),
                new StubSmtpService());

            // OAuth only so connecting needs no stored password; the backend is the fake above.
            vm.Accounts.Add(new AccountModel
            {
                Id = Work, AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft,
            });
            vm.Accounts.Add(new AccountModel
            {
                Id = Home, AccountName = "Home", Username = "home@example.com", AuthType = AuthType.OAuth2Microsoft,
            });
            await vm.ConnectAllAccountsAsync();
            await vm.SelectFolderCommand.ExecuteAsync(open ?? Folders(Work)[1]);

            return new Fixture { Vm = vm, Mail = mail };
        }
    }

    [Fact]
    public void QuestionWording()
    {
        Assert.Equal("Delete", MainViewModel.TrashDeleteTitle);
        Assert.Equal("Permanently delete this message? It can't be recovered.", MainViewModel.TrashDeleteQuestion(1, 1));
        Assert.Equal("Permanently delete these 3 messages? They can't be recovered.", MainViewModel.TrashDeleteQuestion(3, 3));
    }

    /// <summary>
    /// A selection only partly in Trash says how many go for good and that the rest go to Trash, with
    /// "is" and "It" for one in Trash and "are" and "They" for more.
    /// </summary>
    [Fact]
    public void MixedSelectionWording()
    {
        Assert.Equal(
            "1 of these 6 messages is in Trash and will be deleted permanently. It can't be recovered. The other 5 will be moved to Trash.",
            MainViewModel.TrashDeleteQuestion(1, 6));
        Assert.Equal(
            "2 of these 3 messages are in Trash and will be deleted permanently. They can't be recovered. The other message will be moved to Trash.",
            MainViewModel.TrashDeleteQuestion(2, 3));
        Assert.Equal(
            "1 of these 2 messages is in Trash and will be deleted permanently. It can't be recovered. The other message will be moved to Trash.",
            MainViewModel.TrashDeleteQuestion(1, 2));
    }

    [Fact]
    public async Task OneMessageAsksOnceWithTheWordingAndTitle()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = false;

        await f.Vm.DeleteMessagesAsync([f.Row("b")]);

        var (message, title) = Assert.Single(f.Asked);
        Assert.Equal("Delete", title);
        Assert.Equal("Permanently delete this message? It can't be recovered.", message);
    }

    /// <summary>No deletes nothing and touches nothing: rows, selection and status are as they were.</summary>
    [Fact]
    public async Task NoDeletesNothingAndLeavesTheSelection()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = false;
        var b = f.Row("b");
        f.Vm.SelectedMessage = b;
        var statusBefore = f.Vm.StatusText;
        var focusRequests = 0;
        f.Vm.MessageListFocusRequested += () => focusRequests++;
        var landed = false;

        var went = await f.Vm.DeleteMessagesAsync([b], beforeRemoval: () => landed = true);

        Assert.False(went);
        Assert.False(landed);
        Assert.Empty(f.Mail.PermanentlyDeleted);
        Assert.Empty(f.Mail.Trashed);
        Assert.Equal(AllThree, Ids(f));
        Assert.Same(b, f.Vm.SelectedMessage);
        Assert.Equal(0, focusRequests);
        Assert.Equal(statusBefore, f.Vm.StatusText);
    }

    /// <summary>Yes keeps today's call: deleted for good, never moved to Trash again.</summary>
    [Fact]
    public async Task YesDeletesPermanently()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = true;
        var landed = false;

        var went = await f.Vm.DeleteMessagesAsync([f.Row("b")], beforeRemoval: () => landed = true);

        Assert.True(went);
        Assert.True(landed);
        Assert.Single(f.Asked);
        Assert.Equal((Work, "Trash", "b"), Assert.Single(f.Mail.PermanentlyDeleted));
        Assert.Empty(f.Mail.Trashed);
        Assert.Equal(["a", "c"], Ids(f));
    }

    [Fact]
    public async Task SeveralMessagesAskOnceAndYesDeletesThemAll()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = true;

        await f.Vm.DeleteMessagesAsync([f.Row("a"), f.Row("b"), f.Row("c")]);

        var (message, _) = Assert.Single(f.Asked);
        Assert.Equal("Permanently delete these 3 messages? They can't be recovered.", message);
        Assert.Equal(3, f.Mail.PermanentlyDeleted.Count);
        Assert.Empty(f.Vm.Messages);
    }

    [Fact]
    public async Task SeveralMessagesNoKeepsThemAll()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = false;

        await f.Vm.DeleteMessagesAsync([f.Row("a"), f.Row("c")]);

        Assert.Single(f.Asked);
        Assert.Empty(f.Mail.PermanentlyDeleted);
        Assert.Equal(AllThree, Ids(f));
    }

    /// <summary>All Trash: one question across accounts, and Yes deletes each in its own account.</summary>
    [Fact]
    public async Task AllTrashAsksOnceAcrossAccounts()
    {
        var f = await Fixture.CreateAsync(MainViewModel.AllTrashFolder);
        Assert.Equal(["a", "b", "c", "h"], Ids(f).Order());
        f.Answer = true;

        await f.Vm.DeleteMessagesAsync([f.Row("a"), f.Row("h")]);

        var (message, title) = Assert.Single(f.Asked);
        Assert.Equal("Delete", title);
        Assert.Equal("Permanently delete these 2 messages? They can't be recovered.", message);
        Assert.Equal([(Work, "Trash", "a"), (Home, "Trash", "h")],
            f.Mail.PermanentlyDeleted.OrderBy(d => d.Id).Select(d => (d.AccountId, d.Folder, d.Id)));
        Assert.Empty(f.Mail.Trashed);
    }

    [Fact]
    public async Task AllTrashNoDeletesNothing()
    {
        var f = await Fixture.CreateAsync(MainViewModel.AllTrashFolder);
        f.Answer = false;

        await f.Vm.DeleteMessagesAsync([f.Row("a"), f.Row("h")]);

        Assert.Single(f.Asked);
        Assert.Empty(f.Mail.PermanentlyDeleted);
        Assert.Equal(4, f.Vm.Messages.Count);
    }

    /// <summary>The Message menu, the palette, the reading pane and a message tab run DeleteMessageCommand.</summary>
    [Fact]
    public async Task DeleteMessageCommandAsks()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = false;
        var b = f.Row("b");
        f.Vm.SelectedMessage = b;

        await f.Vm.DeleteMessageCommand.ExecuteAsync(null);

        Assert.Single(f.Asked);
        Assert.Empty(f.Mail.PermanentlyDeleted);
        Assert.Same(b, f.Vm.SelectedMessage);
        Assert.Equal(3, f.Vm.Messages.Count);

        f.Answer = true;
        await f.Vm.DeleteMessageCommand.ExecuteAsync(null);
        Assert.Equal((Work, "Trash", "b"), Assert.Single(f.Mail.PermanentlyDeleted));
    }

    /// <summary>The group context menus (conversation, From and To) delete a whole group.</summary>
    [Fact]
    public async Task GroupCommandsAsk()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = false;
        var group = new SenderGroup { SenderKey = "someone@example.com", Messages = f.Vm.Messages.ToList() };

        await f.Vm.DeleteSenderGroupCommand.ExecuteAsync(group);
        await f.Vm.DeleteToGroupCommand.ExecuteAsync(group);

        Assert.Equal(2, f.Asked.Count);
        Assert.All(f.Asked, a => Assert.Equal("Permanently delete these 3 messages? They can't be recovered.", a.Message));
        Assert.Empty(f.Mail.PermanentlyDeleted);
    }

    /// <summary>With nobody to ask, deleting for good is never assumed.</summary>
    [Fact]
    public async Task NoViewToAskDeletesNothing()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = null;

        var went = await f.Vm.DeleteMessagesAsync([f.Row("b")]);

        Assert.False(went);
        Assert.Empty(f.Mail.PermanentlyDeleted);
        Assert.Equal(3, f.Vm.Messages.Count);
    }

    /// <summary>Outside Trash nothing changes: no question, and the message goes to Trash.</summary>
    [Fact]
    public async Task OutsideTrashDoesNotAsk()
    {
        var f = await Fixture.CreateAsync(Folders(Work)[0]);
        f.Answer = false;

        var went = await f.Vm.DeleteMessagesAsync([f.Row("i")]);

        Assert.True(went);
        Assert.Empty(f.Asked);
        Assert.Equal((Work, "INBOX", "i"), Assert.Single(f.Mail.Trashed));
        Assert.Empty(f.Mail.PermanentlyDeleted);
    }

    /// <summary>
    /// A selection only partly in Trash (search results across folders) says how many of the selection
    /// are in Trash and that the rest go to Trash, and No deletes none of the selection.
    /// </summary>
    [Fact]
    public async Task MixedSelectionCountsTheTrashOnesAndNoKeepsAll()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = false;
        var inbox = Msg(Work, "INBOX", "i", 0);

        var went = await f.Vm.DeleteMessagesAsync([f.Row("a"), f.Row("b"), inbox]);

        Assert.False(went);
        var (message, title) = Assert.Single(f.Asked);
        Assert.Equal("Delete", title);
        Assert.Equal(
            "2 of these 3 messages are in Trash and will be deleted permanently. They can't be recovered. The other message will be moved to Trash.",
            message);
        Assert.Empty(f.Mail.Trashed);
        Assert.Empty(f.Mail.PermanentlyDeleted);
    }

    /// <summary>Yes on a mixed selection: the Trash messages go for good, the others to Trash.</summary>
    [Fact]
    public async Task MixedSelectionYesDeletesTheTrashOnesAndTrashesTheRest()
    {
        var f = await Fixture.CreateAsync();
        f.Answer = true;
        var inbox = Msg(Work, "INBOX", "i", 0);

        var went = await f.Vm.DeleteMessagesAsync([f.Row("a"), inbox]);

        Assert.True(went);
        var (message, _) = Assert.Single(f.Asked);
        Assert.Equal(
            "1 of these 2 messages is in Trash and will be deleted permanently. It can't be recovered. The other message will be moved to Trash.",
            message);
        Assert.Equal((Work, "Trash", "a"), Assert.Single(f.Mail.PermanentlyDeleted));
        Assert.Equal((Work, "INBOX", "i"), Assert.Single(f.Mail.Trashed));
    }

    /// <summary>
    /// The answer covers exactly what it counted. A folder list that arrives while the question is
    /// open, naming another selected folder as Trash, does not turn that folder's messages into a
    /// permanent delete nobody was asked about: they go to Trash as they would have.
    /// </summary>
    [Fact]
    public async Task FolderListsChangingDuringTheQuestionDoNotWidenIt()
    {
        var f = await Fixture.CreateAsync(MainViewModel.AllTrashFolder);
        var cache = (Dictionary<Guid, List<MailFolderModel>>)f.Vm.CachedFolders;
        var homeFolders = cache[Home];
        cache.Remove(Home);   // Home's folders not known yet when Delete is pressed
        f.Vm.DestructiveConfirmationRequested = (message, title) =>
        {
            f.Asked.Add((message, title));
            cache[Home] = homeFolders;   // and known by the time the answer comes
            return true;
        };

        await f.Vm.DeleteMessagesAsync([f.Row("a"), f.Row("h")]);

        var (asked, _) = Assert.Single(f.Asked);
        Assert.Equal(
            "1 of these 2 messages is in Trash and will be deleted permanently. It can't be recovered. The other message will be moved to Trash.",
            asked);
        Assert.Equal((Work, "Trash", "a"), Assert.Single(f.Mail.PermanentlyDeleted));
        Assert.Equal((Home, "Trash", "h"), Assert.Single(f.Mail.Trashed));
    }

    /// <summary>
    /// One question at a time (#1211's rule): a Delete that reaches the app while the box is open, from
    /// another window, is refused rather than stacking a second question.
    /// </summary>
    [Fact]
    public async Task SecondDeleteWhileAskingIsRefused()
    {
        var f = await Fixture.CreateAsync();
        Task<bool>? second = null;
        f.Vm.DestructiveConfirmationRequested = (message, title) =>
        {
            f.Asked.Add((message, title));
            second ??= f.Vm.DeleteMessagesAsync([f.Row("c")]);
            return false;
        };

        await f.Vm.DeleteMessagesAsync([f.Row("b")]);

        Assert.Single(f.Asked);
        Assert.NotNull(second);
        Assert.False(await second!);
        Assert.Empty(f.Mail.PermanentlyDeleted);
        Assert.Equal(3, f.Vm.Messages.Count);
    }
}
