using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Whose Trash Empty Trash empties, by the folder that is open (#1289). With an account's own
/// "All Mail" open it used to empty every account's Trash, as from All Inboxes, and from All Inboxes
/// it also emptied shared mailboxes, which All Inboxes doesn't show.
/// </summary>
public class EmptyTrashScopeTests
{
    private static readonly Guid Gmail = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid Work = Guid.Parse("11111111-0000-0000-0000-000000000002");
    private static readonly Guid Shared = Guid.Parse("11111111-0000-0000-0000-000000000003");

    private static readonly List<AccountModel> Accounts =
    [
        new() { Id = Gmail, AccountName = "Gmail", Username = "me@gmail.example" },
        new() { Id = Work, AccountName = "Work", Username = "me@work.example" },
        new() { Id = Shared, AccountName = "Team", Username = "team@work.example", IsShared = true },
    ];

    private static IReadOnlyList<Guid>? Scope(MailFolderModel? folder, Guid? selected = null, IEnumerable<SavedView>? views = null) =>
        MainViewModel.EmptyTrashScope(folder, selected, views ?? [], Accounts);

    [Fact]
    public void AnAccountsOwnAllMailEmptiesOnlyThatAccount() =>
        Assert.Equal([Gmail], Scope(MainViewModel.CreateAccountMailVirtualFolder(Accounts[0]), selected: Work));

    [Fact]
    public void AnAccountsFolderEmptiesThatAccount() =>
        Assert.Equal([Work], Scope(new MailFolderModel { AccountId = Work, FullName = "INBOX" }, selected: Gmail));

    [Fact]
    public void ASharedMailboxsOwnFolderEmptiesItsTrash() =>
        Assert.Equal([Shared], Scope(new MailFolderModel { AccountId = Shared, FullName = "INBOX" }));

    [Theory]
    [MemberData(nameof(CombinedFolders))]
    public void CombinedFoldersEmptyEveryAccountTheyShowButNotSharedMailboxes(string fullName)
    {
        var folder = new[] { MainViewModel.AllInboxesFolder, MainViewModel.AllTrashFolder, MainViewModel.AllMailFolder }
            .Single(f => f.FullName == fullName);
        Assert.Equal([Gmail, Work], Scope(folder, selected: Gmail));
    }

    public static TheoryData<string> CombinedFolders() =>
        [MainViewModel.AllInboxesFolder.FullName, MainViewModel.AllTrashFolder.FullName, MainViewModel.AllMailFolder.FullName];

    [Fact]
    public void ASavedViewOfOneAccountEmptiesThatAccount()
    {
        var view = new SavedView { Folders = [new ViewFolder { AccountId = Work, FolderFullName = "INBOX" }, new ViewFolder { AccountId = Work, FolderFullName = "Projects" }] };
        Assert.Equal([Work], Scope(new MailFolderModel { FullName = MainViewModel.ViewPrefix + view.Id }, views: [view]));
    }

    [Fact]
    public void ASavedViewOverTwoAccountsEmptiesThose()
    {
        var view = new SavedView { Folders = [new ViewFolder { AccountId = Work, FolderFullName = "INBOX" }, new ViewFolder { AccountId = Gmail, FolderFullName = "INBOX" }] };
        Assert.Equal([Work, Gmail], Scope(new MailFolderModel { FullName = MainViewModel.ViewPrefix + view.Id }, views: [view]));
    }

    [Fact]
    public void ASavedViewOverSeveralAccountsLeavesASharedMailboxAlone()
    {
        var view = new SavedView { Folders = [new ViewFolder { AccountId = Work, FolderFullName = "INBOX" }, new ViewFolder { AccountId = Shared, FolderFullName = "INBOX" }] };
        Assert.Equal([Work], Scope(new MailFolderModel { FullName = MainViewModel.ViewPrefix + view.Id }, views: [view]));
    }

    [Fact]
    public void ASavedViewOfOnlyASharedMailboxEmptiesItsTrash()
    {
        var view = new SavedView { Folders = [new ViewFolder { AccountId = Shared, FolderFullName = "INBOX" }] };
        Assert.Equal([Shared], Scope(new MailFolderModel { FullName = MainViewModel.ViewPrefix + view.Id }, views: [view]));
    }

    [Fact]
    public void ACalendarFolderEmptiesNothingEvenWithAnAccount()
    {
        Assert.Null(Scope(new MailFolderModel { AccountId = Work, FullName = MainViewModel.CalendarSourcePrefix + "Work" }));
        Assert.Null(Scope(MainViewModel.CalendarFolder, selected: Work));
    }

    [Fact]
    public void AContactsMailEmptiesNothing() =>
        Assert.Null(Scope(new MailFolderModel { FullName = MainViewModel.ContactMailPrefix + "from|bob%40example.com" }, selected: Work));

    [Fact]
    public void ASavedViewOfARemovedAccountNamesNoAccountThatExists()
    {
        var gone = Guid.NewGuid();
        var view = new SavedView { Folders = [new ViewFolder { AccountId = gone, FolderFullName = "INBOX" }] };
        var scope = Scope(new MailFolderModel { FullName = MainViewModel.ViewPrefix + view.Id }, views: [view]);
        // The command finds no account to empty from this and refuses, as for search results.
        Assert.DoesNotContain(scope!, id => Accounts.Any(a => a.Id == id));
    }

    [Fact]
    public void ASavedViewThatNoLongerExistsEmptiesNothing() =>
        Assert.Null(Scope(new MailFolderModel { FullName = MainViewModel.ViewPrefix + Guid.NewGuid() }));

    [Fact]
    public void SearchResultsEmptyNothing() =>
        Assert.Null(Scope(new MailFolderModel { FullName = MainViewModel.SearchResultsPrefix + Gmail + "|invoice" }, selected: Gmail));

    [Fact]
    public void TheOutboxEmptiesNothing() =>
        Assert.Null(Scope(MainViewModel.OutboxFolder, selected: Gmail));

    // From the folder tree the selected item decides, not the open folder (#1278).

    private static IReadOnlyList<Guid>? NodeScope(FolderTreeNode node, IEnumerable<SavedView>? views = null) =>
        MainViewModel.EmptyTrashScopeForNode(node, views ?? [], Accounts);

    private static FolderTreeNode FolderNode(Guid account, string fullName) =>
        new() { Label = fullName, Folder = new MailFolderModel { AccountId = account, FullName = fullName } };

    [Fact]
    public void AFolderInTheTreeEmptiesItsOwnAccount()
    {
        Assert.Equal([Work], NodeScope(FolderNode(Work, "Clients")));
        Assert.Equal([Shared], NodeScope(FolderNode(Shared, "INBOX")));
    }

    [Fact]
    public void AnAccountInTheTreeEmptiesThatAccount() =>
        Assert.Equal([Work], NodeScope(new FolderTreeNode { IsHeader = true, Label = "Work", AccountId = Work }));

    [Fact]
    public void APathLevelThatIsNoFolderEmptiesTheAccountItIsIn()
    {
        // "Archive", there only because "Archive/2020" is.
        var node = new FolderTreeNode { Label = "Archive" };
        node.Children.Add(FolderNode(Work, "Archive/2020"));
        Assert.Equal([Work], NodeScope(node));
        Assert.Null(NodeScope(new FolderTreeNode { Label = "Archive" }));
    }

    [Fact]
    public void AnAllFolderInTheTreeEmptiesEveryAccountItShows() =>
        Assert.Equal([Gmail, Work], NodeScope(new FolderTreeNode { Label = "All Inboxes", Folder = MainViewModel.AllInboxesFolder }));

    [Fact]
    public void ASavedViewInTheTreeEmptiesItsAccounts()
    {
        var view = new SavedView { Folders = [new ViewFolder { AccountId = Work, FolderFullName = "INBOX" }] };
        var node = new FolderTreeNode { Label = "V", Folder = new MailFolderModel { FullName = MainViewModel.ViewPrefix + view.Id } };
        Assert.Equal([Work], NodeScope(node, [view]));
    }

    [Theory]
    [InlineData(FolderTreeOrder.Favorites)]
    [InlineData(FolderTreeOrder.Views)]
    [InlineData(FolderTreeOrder.AllMail)]
    public void ASectionHeadingEmptiesNothing(string section)
    {
        // Even with one account's folders under it: the heading is not that account.
        var node = new FolderTreeNode { IsHeader = true, Label = section, SectionKey = section };
        node.Children.Add(FolderNode(Work, "INBOX"));
        Assert.Null(NodeScope(node));
    }

    [Fact]
    public void ACalendarInTheTreeEmptiesNothing() =>
        Assert.Null(NodeScope(new FolderTreeNode { Label = "Work", IsCalendarNode = true, AccountId = Work }));

    [Fact]
    public void WithNothingOpenTheSelectedAccountIsEmptied()
    {
        Assert.Equal([Work], Scope(null, selected: Work));
        Assert.Equal([Gmail], Scope(null));
    }
}
