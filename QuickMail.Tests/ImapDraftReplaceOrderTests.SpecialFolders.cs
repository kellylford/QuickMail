using System;
using System.Linq;
using System.Threading.Tasks;
using MailKit;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1211: the folder Delete, Empty Trash, draft save and the Sent copy use is the one the folder
/// tree shows as that kind. Outlook.com and Hotmail over IMAP tag their Trash, named "Deleted", in
/// LIST without announcing SPECIAL-USE, and Delete used to say the account had no Trash folder.
/// Driven against the same scripted IMAP server as the draft tests, so what is asserted is the
/// folder named on the wire.
/// </summary>
public partial class ImapDraftReplaceOrderTests
{
    private static async Task<(ScriptedImapServer Server, ImapMailService Service, AccountModel Account)> ConnectedAsync(
        bool specialUse, string[] folders)
    {
        var server = new ScriptedImapServer(appendSucceeds: true, specialUse: specialUse, folders: folders);
        var service = new ImapMailService(new StubOAuthService());
        var account = Account(server.Port);
        await service.ConnectAsync(account, "pw", TestContext.Current.CancellationToken);
        return (server, service, account);
    }

    private static bool CopiedTo(ScriptedImapServer server, string uid, string folder) =>
        server.Commands.Any(c => c.StartsWith($"UID COPY {uid} {folder}", StringComparison.Ordinal));

    [Fact]
    public async Task TrashTaggedOnlyInTheFolderListIsUsedByDelete()
    {
        // Outlook.com/Hotmail: LIST tags "Deleted" as \Trash, and MailKit's own lookup knows nothing
        // without the SPECIAL-USE capability.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Drafts) Drafts", "(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "Deleted"), string.Join(" | ", server.Commands));
    }

    [Fact]
    public async Task NoSelectTrashIsPassedOverForTheTrashFolderByName()
    {
        // A \Trash folder that cannot be opened is no place to move mail; the folder tree hides it too.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasChildren \\NoSelect \\Trash) Deleted", "(\\HasNoChildren) Trash"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "Trash"));
        Assert.False(CopiedTo(server, "7", "Deleted"));
    }

    [Fact]
    public async Task TrashTagWinsOverAFolderNamedTrash()
    {
        // The folder tree takes the \Trash tag over a name, so Delete must agree with it.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren) Trash", "(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "Deleted"));
        Assert.False(CopiedTo(server, "7", "Trash"));
    }

    [Fact]
    public async Task SpecialUseServerThatTagsNoTrashStillFindsTrashByName()
    {
        // MailKit answers null, not an exception, when a SPECIAL-USE server tags no \Trash. That null
        // used to end the search, so the account was told it had no Trash folder at all.
        var (server, service, account) = await ConnectedAsync(specialUse: true,
            ["(\\HasNoChildren \\Drafts) Drafts", "(\\HasNoChildren) Trash"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "Trash"));
    }

    [Fact]
    public async Task SpecialUseServerThatTagsTrashNeedsNoFolderList()
    {
        // MailKit already has the tags from its login LIST; Delete should not list every folder again.
        var (server, service, account) = await ConnectedAsync(specialUse: true,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        var before = server.FullListings;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "Deleted"));
        Assert.Equal(before, server.FullListings);
    }

    [Fact]
    public async Task TrashNameIsMatchedAsTheFolderTreeMatchesIt()
    {
        // The tree ignores case and depth; Delete agrees, preferring the folder nearest the top.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren) Lists/Trash", "(\\HasNoChildren) trash"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "trash"), string.Join(" | ", server.Commands));
        Assert.False(CopiedTo(server, "7", "Lists/Trash"));
    }

    [Fact]
    public async Task DeletedMessagesIsFoundByItsFullName()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren) Deleted", "(\\HasNoChildren) Deleted Messages"]);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "\"Deleted Messages\""), string.Join(" | ", server.Commands));
    }

    [Fact]
    public async Task NoTrashAnywhereIsReportedAsNoTrash()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Archive"]);
        using var _s = server; using var _v = service;

        await Assert.ThrowsAsync<TrashFolderNotFoundException>(() =>
            service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken));
        Assert.DoesNotContain(server.Commands, c => c.Contains("COPY", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DraftsTagIsUsedForADraftsFolderWithAnotherName()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Drafts) Concepten", "(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;

        Assert.Equal("Concepten", await service.FindDraftsFolderNameAsync(account.Id, TestContext.Current.CancellationToken));
        await service.AppendDraftAsync(account.Id, Draft(), null, TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("APPEND Concepten", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SentItemsTaggedWithoutSpecialUseGetsNoCopyFromQuickMail()
    {
        // Microsoft 365 over IMAP: the server files its own copy in its tagged "Sent Items", which
        // QuickMail never found before. Finding it now would add a second copy whenever the server
        // files late, so a Sent tag without SPECIAL-USE is not used.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Sent) Sent Items", "(\\HasNoChildren \\Trash) Deleted Items"]);
        using var _s = server; using var _v = service;

        await service.AppendToSentAsync(account.Id, Draft(), TestContext.Current.CancellationToken);

        Assert.DoesNotContain(server.Commands, c => c.StartsWith("APPEND", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SentFolderNamedSentIsFiledAsBefore()
    {
        // Outlook.com names it "Sent" and tags it; the name found it before, and still does.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Sent) Sent", "(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;

        await service.AppendToSentAsync(account.Id, Draft(), TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("APPEND Sent ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SentMessagesIsFiledByName()
    {
        // iCloud and Apple Mail's name for Sent (#149), untagged.
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Sent Messages"]);
        using var _s = server; using var _v = service;

        await service.AppendToSentAsync(account.Id, Draft(), TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("APPEND \"Sent Messages\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FolderListIsRememberedForTheConnection()
    {
        // Without SPECIAL-USE the lookup costs a LIST of every folder; a second Delete on the same
        // connection must not pay it again.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        var afterFirst = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct);

        Assert.True(afterFirst >= 1, "the first Delete never listed the folders: " + string.Join(" | ", server.Commands));
        Assert.Equal(afterFirst, server.FullListings);
        Assert.True(CopiedTo(server, "8", "Deleted"));
    }

    [Fact]
    public async Task ServerWithNoTaggedFoldersIsNotListedOnEveryDelete()
    {
        // Courier-style: no tags at all, Trash found by name, from the remembered list.
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Trash"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        var afterFirst = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct);

        Assert.Equal(afterFirst, server.FullListings);
        Assert.True(CopiedTo(server, "8", "Trash"));
    }

    [Fact]
    public async Task ChangingTheFoldersListsThemAfresh()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        await service.CreateFolderAsync(account.Id, null, "Projects", ct);
        var beforeSecond = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct);

        Assert.True(server.FullListings > beforeSecond, "the remembered Trash outlived a folder change");
    }

    [Fact]
    public async Task RefusedDeleteListsTheFoldersAfreshNextTime()
    {
        // The remembered Trash may have been deleted in webmail. One refusal, then a fresh look,
        // rather than failing the same way for the rest of the connection.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        server.RefuseCopy = true;
        // MailKit turns NO [TRYCREATE] into FolderNotFoundException.
        await Assert.ThrowsAsync<FolderNotFoundException>(() =>
            service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct));
        server.RefuseCopy = false;
        var beforeThird = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["9"], ct);

        Assert.True(server.FullListings > beforeThird, "a refused Trash was still trusted");
        Assert.True(CopiedTo(server, "9", "Deleted"));
    }

    [Fact]
    public async Task EmptyTrashListsTheFoldersAfresh()
    {
        // Empty Trash expunges, so it never trusts a remembered folder.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        var beforeEmpty = server.FullListings;
        await service.EmptyTrashAsync(account.Id, ct);

        Assert.True(server.FullListings > beforeEmpty);
        Assert.Contains(server.Commands, c => c.StartsWith("SELECT Deleted", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Deleted", true)]
    [InlineData("Clients/Trash", false)]   // what the question named; the account's Trash is now Deleted
    public async Task EmptyTrashEmptiesOnlyTheFolderAskedAbout(string askedAbout, bool emptied)
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Clients/Trash"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";
        var ct = TestContext.Current.CancellationToken;

        if (emptied)
            Assert.Equal(2, await service.EmptyTrashFolderAsync(account.Id, askedAbout, ct));
        else
            await Assert.ThrowsAsync<TrashFolderChangedException>(() => service.EmptyTrashFolderAsync(account.Id, askedAbout, ct));

        Assert.Equal(emptied, server.Commands.Any(c => c.Contains("EXPUNGE", StringComparison.Ordinal)));
        Assert.Equal(emptied, server.Commands.Any(c => c.StartsWith("SELECT ", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // allowed by the protocol, and some servers do it
    public async Task APreviewKeepsCellsApartWhereverTheServerPutsTheUid(bool uidFirst)
    {
        // #1430. MailKit makes the preview from this reply; QuickMail makes it again from the same bytes.
        const string html = "<html><body><table><tr><td>Total</td><td>$88.10</td></tr></table></body></html>";
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;
        server.FetchReply = command =>
        {
            if (!command.Contains("BODY.PEEK[TEXT]", StringComparison.Ordinal) && !command.Contains("BODY.PEEK[1]", StringComparison.Ordinal))
                return "* 2 FETCH (UID 10 FLAGS () ENVELOPE (\"Fri, 1 Aug 2025 10:00:00 +0000\" \"Receipt\" NIL NIL NIL NIL NIL NIL NIL \"<a@b>\") "
                    + $"BODYSTRUCTURE (\"TEXT\" \"HTML\" (\"CHARSET\" \"utf-8\") NIL NIL \"7BIT\" {html.Length} 1 NIL NIL NIL NIL))";
            var section = command.Contains("[TEXT]", StringComparison.Ordinal) ? "TEXT" : "1";
            var body = $"BODY[{section}]<0> {{{html.Length}}}\r\n{html}";
            return uidFirst ? $"* 2 FETCH (UID 10 {body})" : $"* 2 FETCH ({body} UID 10)";
        };

        var rows = await service.GetMessageSummariesAsync(account.Id, "INBOX", 10, TestContext.Current.CancellationToken);

        Assert.Equal("Total $88.10", Assert.Single(rows).Preview);
    }

    [Fact]
    public async Task DottedNameOnASlashServerIsNotTrash()
    {
        // "Projects.Trash" on a server that separates with "/" is a folder of that name, not Trash.
        // Taking it for Trash would move mail into it, and Empty Trash would expunge it.
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Projects.Trash"]);
        using var _s = server; using var _v = service;

        await Assert.ThrowsAsync<TrashFolderNotFoundException>(() =>
            service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TrashIsPreferredOverDeletedMessagesWhicheverIsListedFirst(bool deletedMessagesFirst)
    {
        string[] folders = deletedMessagesFirst
            ? ["(\\HasNoChildren) Deleted Messages", "(\\HasNoChildren) Trash"]
            : ["(\\HasNoChildren) Trash", "(\\HasNoChildren) Deleted Messages"];
        var (server, service, account) = await ConnectedAsync(specialUse: false, folders);
        using var _s = server; using var _v = service;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], TestContext.Current.CancellationToken);

        Assert.True(CopiedTo(server, "7", "Trash"), string.Join(" | ", server.Commands));
    }

    [Fact]
    public async Task NestedSentBesideATaggedSentItemsGetsNoCopyEither()
    {
        // Microsoft 365 after a migration: the server's tagged "Sent Items", and an untagged
        // "Archive/Sent" the server's copy never goes to. Filing there would add a copy on every send.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Sent) Sent Items", "(\\HasNoChildren) Archive/Sent"]);
        using var _s = server; using var _v = service;

        await service.AppendToSentAsync(account.Id, Draft(), TestContext.Current.CancellationToken);

        Assert.DoesNotContain(server.Commands, c => c.StartsWith("APPEND", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RenamingAFolderListsThemAfresh()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["7"], ct);
        await service.RenameFolderAsync(account.Id, "Projects", "Clients", null, ct);
        var beforeSecond = server.FullListings;
        await service.MoveToTrashBatchAsync(account.Id, "INBOX", ["8"], ct);

        Assert.True(server.FullListings > beforeSecond, "the remembered Trash outlived a rename");
    }

    [Fact]
    public async Task TrashFolderItselfCannotBeDeleted()
    {
        // Delete Folder moves a folder's mail to Trash; done to Trash itself, the mail would go into
        // the folder being deleted and be lost.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted"]);
        using var _s = server; using var _v = service;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteFolderAsync(account.Id, "Deleted", TestContext.Current.CancellationToken));

        Assert.DoesNotContain(server.Commands, c => c.StartsWith("DELETE", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Commands, c => c.Contains("COPY", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("INBOX")]
    [InlineData("Inbox")]
    public async Task TheInboxIsNeverDeletedAndNoMailIsMoved(string asked)
    {
        // #1274: the server refuses to delete INBOX, but only after its mail had been moved to Trash.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteFolderAsync(account.Id, asked, deleteMailIfNoTrash: true, TestContext.Current.CancellationToken));

        Assert.Equal(ImapMailService.InboxCannotBeDeleted, ex.Message);
        var commands = server.Commands;
        Assert.DoesNotContain(commands, c => c.StartsWith("SELECT", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.Contains("COPY", StringComparison.Ordinal) || c.Contains("MOVE", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.Contains("STORE", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.StartsWith("DELETE", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "(\\HasNoChildren \\Sent) Sent", "Sent")]
    [InlineData(true, "(\\HasNoChildren \\Sent) Sent", "Sent")]
    [InlineData(false, "(\\HasNoChildren \\Sent) Outbound", "Outbound")]       // by its tag, whatever it is called
    [InlineData(false, "(\\HasNoChildren) Sent Messages", "Sent Messages")]    // by its name, on a server that tags nothing
    [InlineData(false, "(\\HasNoChildren \\Drafts) Drafts", "Drafts")]
    [InlineData(false, "(\\HasNoChildren \\Junk) Spam", "Spam")]
    [InlineData(false, "(\\HasNoChildren \\Archive) Archive", "Archive")]
    [InlineData(false, "(\\HasNoChildren \\All) All Mail", "All Mail")]
    [InlineData(false, "(\\HasNoChildren \\Trash) Trash", "Trash")]             // a second tagged Trash beside the chosen one
    [InlineData(true, "(\\HasNoChildren \\Archive) Archive", "Archive")]
    [InlineData(true, "(\\HasNoChildren \\Junk) Spam", "Spam")]
    public async Task AStandardFolderIsNeverDeletedAndNoMailIsMoved(bool specialUse, string listed, string asked)
    {
        // #1281: Delete Folder moved a standard folder's mail to Trash and deleted it. Refused before
        // anything is selected, moved, flagged or deleted, whatever the caller was told.
        var (server, service, account) = await ConnectedAsync(specialUse,
            ["(\\HasNoChildren \\Trash) Deleted", listed, "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";

        // Typed, so the main window tells it from other refusals without reading the words (#1313).
        var ex = await Assert.ThrowsAsync<StandardFolderRefusedException>(() =>
            service.DeleteFolderAsync(account.Id, asked, deleteMailIfNoTrash: true, TestContext.Current.CancellationToken));

        Assert.Equal(ImapMailService.StandardFolderCannotBeDeleted, ex.Message);
        var commands = server.Commands;
        Assert.DoesNotContain(commands, c => c.StartsWith("SELECT", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.Contains("COPY", StringComparison.Ordinal) || c.Contains("MOVE", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.Contains("STORE", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.StartsWith("DELETE", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("(\\HasNoChildren \\Archive) Archive", "(\\HasNoChildren) Projects/Archive")]
    [InlineData("(\\HasNoChildren \\Sent) Sent", "(\\HasNoChildren) Sent Messages")]
    [InlineData("(\\HasNoChildren \\Drafts) Drafts", "(\\HasNoChildren) Projects/Drafts")]
    [InlineData("(\\HasNoChildren) Projects/Spam", "(\\HasNoChildren) Clients/Spam")]   // the one nearest the top is Junk
    [InlineData("(\\HasNoChildren) Projects/Notes", "(\\HasNoChildren) Trash")]          // a Trash by name that isn't the account's
    public async Task AUserFolderThatOnlySharesAStandardNameIsDeleted(string standard, string users)
    {
        // Only the folder the account uses for a kind is refused (#1281); one that merely has the
        // name is the user's own, and Delete Folder deletes it, its mail going to Trash.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasChildren) Projects", "(\\HasChildren) Clients", standard, users]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";
        var name = users[(users.IndexOf(')') + 2)..];

        await service.DeleteFolderAsync(account.Id, name, TestContext.Current.CancellationToken);

        var commands = server.Commands;
        Assert.Contains(commands, c => c.StartsWith("UID COPY 7:8 Deleted", StringComparison.Ordinal)
                                    || c.StartsWith("UID MOVE 7:8 Deleted", StringComparison.Ordinal));
        Assert.Contains(commands, c => c.StartsWith("DELETE", StringComparison.Ordinal) && c.Contains(name, StringComparison.Ordinal));
    }

    [Fact]
    public void TheAccountsOwnStandardFoldersAreTheTaggedOnesThenTheNamedChoice()
    {
        // #1281: one folder per kind by name when nothing is tagged that kind; every tagged folder.
        static ImapMailService.ListedFolder L(string fullName, FolderAttributes attrs = FolderAttributes.None) =>
            new(fullName, fullName[(fullName.LastIndexOf('/') + 1)..], attrs, '/');

        var own = ImapMailService.OwnStandardFolders(
        [
            L("Deleted", FolderAttributes.Trash),
            L("Trash"),                                  // named, but Trash is tagged: the user's
            L("Bin", FolderAttributes.Trash),            // a second tagged Trash: the account's
            L("Sent Items", FolderAttributes.Sent),
            L("Sent Messages"),                          // named, but Sent is tagged: the user's
            L("Clients/Drafts"),                         // deeper than the top-level Drafts
            L("Drafts"),
            L("Projects/Spam"),
            L("Clients/Spam"),                           // same depth: the first listed wins
            L("Clients/Archive"),
            L("Archive"),
            L("[Gmail]/All Mail", FolderAttributes.All),
            L("Projects"),
        ]);

        Assert.Equal(ExpectedOwn.Order(), own.Order());
    }

    private static readonly string[] ExpectedOwn =
        ["Deleted", "Bin", "Sent Items", "Drafts", "Projects/Spam", "Archive", "[Gmail]/All Mail"];

    [Fact]
    public async Task TheFolderListMarksWhichFoldersAreTheAccountsOwn()
    {
        // What the view model refuses by (#1281): a folder with a kind it only has by its name,
        // beside the account's own folder of that kind, is marked not the account's own.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren \\Archive) Archive",
             "(\\HasChildren) Clients", "(\\HasNoChildren) Clients/Archive", "(\\HasNoChildren) Trash",
             "(\\HasNoChildren) Drafts", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;

        var folders = await service.GetFoldersAsync(account.Id, TestContext.Current.CancellationToken);

        bool? Own(string name) => Assert.Single(folders, f => f.FullName == name).IsOwnStandard;
        Assert.True(Own("Deleted"));
        Assert.True(Own("Archive"));
        Assert.True(Own("Drafts"));
        Assert.False(Own("Clients/Archive"));
        Assert.False(Own("Trash"));
        Assert.False(Own("Projects"));
    }

    [Theory]
    [InlineData("Sent", false)]              // tagged
    [InlineData("Drafts", false)]            // the account's Drafts by name
    [InlineData("Clients/Drafts", true)]     // only the name
    public async Task RenameRefusesOnlyTheAccountsOwnStandardFolders(string asked, bool renamed)
    {
        // #1281: the server's own answer, in case the view model's folder list is out of date.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren \\Sent) Sent", "(\\HasNoChildren) Drafts",
             "(\\HasChildren) Clients", "(\\HasNoChildren) Clients/Drafts"]);
        using var _s = server; using var _v = service;
        var ct = TestContext.Current.CancellationToken;

        if (renamed)
        {
            await service.RenameFolderAsync(account.Id, asked, "Old drafts", null, ct);
            Assert.Contains(server.Commands, c => c.StartsWith("RENAME", StringComparison.Ordinal));
        }
        else
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RenameFolderAsync(account.Id, asked, "Other", null, ct));
            Assert.Equal(ImapMailService.StandardFolderCannotBeRenamed, ex.Message);
            Assert.DoesNotContain(server.Commands, c => c.StartsWith("RENAME", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task DeleteFolderStopsWhenItCannotTellWhetherTheFolderIsStandard()
    {
        // A SPECIAL-USE server that tags Trash but not Drafts: whether "Drafts" is the account's
        // Drafts takes the folder list, and a list the server refused is not "no" (#1281).
        var (server, service, account) = await ConnectedAsync(specialUse: true,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Drafts"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";
        server.RefuseFullList = true;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteFolderAsync(account.Id, "Drafts", deleteMailIfNoTrash: true, TestContext.Current.CancellationToken));

        Assert.Contains("Couldn't check", ex.Message, StringComparison.Ordinal);
        var commands = server.Commands;
        Assert.DoesNotContain(commands, c => c.Contains("COPY", StringComparison.Ordinal) || c.Contains("MOVE", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.Contains("STORE", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.StartsWith("DELETE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteFolderStopsWhenTheFoldersCouldNotBeListed()
    {
        // With no Trash, Delete Folder deletes the folder's mail for good. A server that would not
        // list its folders has not said it has no Trash, so nothing may be deleted.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.RefuseFullList = true;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeleteFolderAsync(account.Id, "Projects", TestContext.Current.CancellationToken));

        Assert.Contains("Trash", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Commands, c => c.StartsWith("DELETE", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Commands, c => c.Contains("STORE", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Clients/Trash", '/', "", true)]
    [InlineData("Trash", '/', "", false)]
    [InlineData("INBOX.Trash", '.', "INBOX", false)]         // MailKit's form of an "INBOX." namespace
    [InlineData("INBOX.Trash", '.', "INBOX.", false)]        // as the server announces it
    [InlineData("INBOX.Clients.Trash", '.', "INBOX", true)]
    [InlineData("INBOXes/Trash", '/', "INBOX", true)]        // not "INBOX" + "es/Trash"
    [InlineData("Trash", '\0', "", false)]
    public void NestedMeansInsideAnotherFolderBelowTheNamespace(string fullName, char separator, string prefix, bool expected) =>
        Assert.Equal(expected, ImapMailService.IsNestedFolder(fullName, separator, prefix));

    [Theory]
    [InlineData("(\\HasNoChildren) Clients/Trash", "Clients/Trash", true)]
    [InlineData("(\\HasNoChildren \\Trash) Deleted", "Deleted", false)]
    [InlineData("(\\HasNoChildren \\Trash) [Gmail]/Trash", "[Gmail]/Trash", false)]  // Gmail's own, tagged: not named
    public async Task FindTrashFolderSaysWhereTrashIs(string folder, string expectedName, bool expectedNested)
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false, [folder]);
        using var _s = server; using var _v = service;

        var lookup = await service.FindTrashFolderAsync(account.Id, TestContext.Current.CancellationToken);

        var trash = lookup.Folder;
        Assert.NotNull(trash);
        Assert.Equal(expectedName, trash.FullName);
        Assert.Equal(expectedNested, trash.IsNested);
        Assert.False(lookup.AccountHasNoTrash);
    }

    [Fact]
    public async Task ATrashTheServerTagsIsNeverNamedAsNested()
    {
        // Gmail announces SPECIAL-USE and tags "[Gmail]/Trash": that folder is the account's own Trash,
        // found by its tag, and is not named as nested, even with an untagged "Clients/Trash" beside it.
        var (server, service, account) = await ConnectedAsync(specialUse: true,
            ["(\\HasNoChildren \\Trash) [Gmail]/Trash", "(\\HasNoChildren) Clients/Trash"]);
        using var _s = server; using var _v = service;

        var lookup = await service.FindTrashFolderAsync(account.Id, TestContext.Current.CancellationToken);

        Assert.Equal("[Gmail]/Trash", lookup.Folder?.FullName);
        Assert.False(lookup.Folder!.IsNested);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // a SPECIAL-USE server that tags no Trash still has its folders listed
    public async Task FindTrashFolderSaysWhenTheAccountHasNone(bool specialUse)
    {
        // #1263: a folder list that was read and has no Trash is the one case Delete Folder deletes
        // the folder's mail for good, so it is told apart from a lookup that couldn't tell.
        var (server, service, account) = await ConnectedAsync(specialUse, ["(\\HasNoChildren) Archive"]);
        using var _s = server; using var _v = service;

        var lookup = await service.FindTrashFolderAsync(account.Id, TestContext.Current.CancellationToken);

        Assert.True(lookup.Known);
        Assert.Null(lookup.Folder);
        Assert.True(lookup.AccountHasNoTrash);
    }

    [Fact]
    public async Task FindTrashFolderIsUnknownWhenTheFoldersCouldNotBeListed()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.RefuseFullList = true;

        var lookup = await service.FindTrashFolderAsync(account.Id, TestContext.Current.CancellationToken);

        Assert.False(lookup.Known);
        Assert.False(lookup.AccountHasNoTrash);
        Assert.Null(lookup.Folder);
    }

    [Fact]
    public async Task TheEmptyTrashQuestionLooksUpAndCountsTheTrashOnOneListing()
    {
        // #1325 review: the question looked the Trash up and counted it on two connections at once,
        // each listing every folder. Now one lease lists once and counts the folder it found.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8 9";
        var ct = TestContext.Current.CancellationToken;
        static int Lists(ScriptedImapServer s) => s.Commands.Count(c => c.StartsWith("LIST", StringComparison.Ordinal));

        var start = Lists(server);
        await service.FindTrashFolderAsync(account.Id, ct);
        var lookupAlone = Lists(server) - start;

        start = Lists(server);
        var (lookup, count) = await service.FindTrashFolderAndCountAsync(account.Id, ct);

        Assert.Equal("Deleted", lookup.Folder?.FullName);
        Assert.Equal(3, count);
        Assert.Equal(lookupAlone, Lists(server) - start);
        Assert.Contains(server.Commands, c => c.StartsWith("EXAMINE Deleted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheTrashCannotBeCountedTheLookupStillComesBack()
    {
        // The question still names the folder and leaves out an account with none; it falls back on
        // the cached count for this one.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.RefuseExamine = true;

        var (lookup, count) = await service.FindTrashFolderAndCountAsync(account.Id, TestContext.Current.CancellationToken);

        Assert.Equal("Deleted", lookup.Folder?.FullName);
        Assert.Null(count);
    }

    [Fact]
    public async Task DeleteFolderWithNoTrashDeletesItsMessagesWithIt()
    {
        // What the no-Trash question says (#1263): the folder's mail is flagged deleted, not moved,
        // and the folder goes.
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";

        await service.DeleteFolderAsync(account.Id, "Projects", deleteMailIfNoTrash: true, TestContext.Current.CancellationToken);

        var commands = server.Commands;
        Assert.DoesNotContain(commands, c => c.Contains("COPY", StringComparison.Ordinal) || c.Contains("MOVE", StringComparison.Ordinal));
        Assert.Contains(commands, c => c.StartsWith("UID STORE 7:8 +FLAGS", StringComparison.Ordinal) && c.Contains("\\Deleted", StringComparison.Ordinal));
        Assert.Contains(commands, c => c.StartsWith("DELETE Projects", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteFolderWithNoTrashLeavesItsMailUnlessTheUserAgreed()
    {
        // The question was about Trash, or none was asked: nothing may be deleted for good (#1263).
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";

        await Assert.ThrowsAsync<TrashFolderNotFoundException>(() =>
            service.DeleteFolderAsync(account.Id, "Projects", TestContext.Current.CancellationToken));

        var commands = server.Commands;
        Assert.DoesNotContain(commands, c => c.Contains("STORE", StringComparison.Ordinal));
        Assert.DoesNotContain(commands, c => c.StartsWith("DELETE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEmptyFolderIsDeletedWithNoTrashEvenWithoutAgreement()
    {
        // Nothing would be lost, so there is nothing to ask about.
        var (server, service, account) = await ConnectedAsync(specialUse: false, ["(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;

        await service.DeleteFolderAsync(account.Id, "Projects", TestContext.Current.CancellationToken);

        Assert.Contains(server.Commands, c => c.StartsWith("DELETE Projects", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AgreementToDeleteForGoodStillMovesToTrashWhenThereIsOne()
    {
        // The flag allows deleting for good; it never asks for it. With a Trash the mail goes there.
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";

        await service.DeleteFolderAsync(account.Id, "Projects", deleteMailIfNoTrash: true, TestContext.Current.CancellationToken);

        var commands = server.Commands;
        var copied = commands.FindIndex(c => c.StartsWith("UID COPY 7:8 Deleted", StringComparison.Ordinal)
                                          || c.StartsWith("UID MOVE 7:8 Deleted", StringComparison.Ordinal));
        Assert.True(copied >= 0, string.Join(" | ", commands));
        // A server without MOVE gets COPY, then \Deleted on the originals to finish the move; never
        // \Deleted before the mail is safely in Trash.
        Assert.DoesNotContain(commands.Take(copied), c => c.Contains("STORE", StringComparison.Ordinal));
        Assert.Contains(commands, c => c.StartsWith("DELETE Projects", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteFolderWithTrashMovesItsMessagesThere()
    {
        var (server, service, account) = await ConnectedAsync(specialUse: false,
            ["(\\HasNoChildren \\Trash) Deleted", "(\\HasNoChildren) Projects"]);
        using var _s = server; using var _v = service;
        server.SearchUids = "7 8";

        await service.DeleteFolderAsync(account.Id, "Projects", TestContext.Current.CancellationToken);

        var commands = server.Commands;
        Assert.Contains(commands, c => c.StartsWith("UID COPY 7:8 Deleted", StringComparison.Ordinal)
                                    || c.StartsWith("UID MOVE 7:8 Deleted", StringComparison.Ordinal));
        Assert.Contains(commands, c => c.StartsWith("DELETE Projects", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(FolderAttributes.None, "Sent Messages", SpecialFolderKind.Sent)]
    [InlineData(FolderAttributes.None, "sent", SpecialFolderKind.Sent)]
    [InlineData(FolderAttributes.None, "Projects.Trash", SpecialFolderKind.None)]
    [InlineData(FolderAttributes.None, "Deleted", SpecialFolderKind.None)]
    [InlineData(FolderAttributes.Trash, "Deleted", SpecialFolderKind.Trash)]
    [InlineData(FolderAttributes.Drafts, "Trash", SpecialFolderKind.Drafts)]
    public void FolderTreeKindIsTagFirstThenName(FolderAttributes attrs, string leafName, SpecialFolderKind expected) =>
        Assert.Equal(expected, ImapMailService.GetSpecialFolderKind(attrs, leafName));
}
