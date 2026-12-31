using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The View Manager's text, now from Strings.resx (#1313, phase 2): the summaries, the suggested
/// name, the Delete question and the Folder Changed question, word for word in English with their
/// plural choices, read under the pseudo-language, and a scan of the window's code. Windowless: only
/// the view model, its event args and the source file are used.
/// </summary>
public class ViewManagerTextTests
{
    private static readonly Guid AccountA = Guid.NewGuid();

    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    private static ViewManagerViewModel Vm(SavedView[] views, int? dayLimit = null,
        ViewMode mode = ViewMode.Messages, MessageFilter filter = MessageFilter.All, MessageSort sort = MessageSort.DateDescending) =>
        new(new StubViewService(), new StubConfigService(), new StubCommandRegistry(), views,
            new MailFolderModel { AccountId = AccountA, FullName = "INBOX", DisplayName = "Inbox" },
            new AccountModel { Id = AccountA, AccountName = "Work", Username = "work@example.com" },
            mode, filter, sort, dayLimit);

    private static SavedView View(int? days = null) => new()
    {
        Id = Guid.NewGuid(), Name = "Work inbox", ViewMode = "conversations", Filter = "unread", Sort = "dateAsc", DaysOfMail = days,
        Folders = [new ViewFolder { AccountId = AccountA, FolderFullName = "INBOX", AccountDisplayName = "Work", FolderDisplayName = "Inbox" }],
    };

    [Theory]
    [InlineData(1, "Conversations  ·  Unread  ·  Oldest First  ·  Last 1 days")]
    [InlineData(30, "Conversations  ·  Unread  ·  Oldest First  ·  Last 30 days")]
    [InlineData(null, "Conversations  ·  Unread  ·  Oldest First")]
    public void TheSavedSettingsKeepTheirEnglish(int? days, string expected)
    {
        var view = View(days);
        Assert.Equal(expected, English(() =>
        {
            var vm = Vm([view]);
            vm.SelectedView = view;
            return vm.SelectedModeSummary;
        }));
    }

    [Fact]
    public void TheSavedFoldersKeepTheirEnglish()
    {
        var view = View();
        var empty = new SavedView { Id = Guid.NewGuid(), Name = "Nothing", VirtualFolderKey = null };
        Assert.Equal("Work Inbox", English(() => { var vm = Vm([view]); vm.SelectedView = view; return vm.SelectedFoldersSummary; }));
        var allMail = new SavedView { Id = Guid.NewGuid(), Name = "All", VirtualFolderKey = "AllWatched" };
        Assert.Equal("Watched Conversations", English(() => { var vm = Vm([allMail]); vm.SelectedView = allMail; return vm.SelectedFoldersSummary; }));
        Assert.Equal("mail from several folders", English(() => Vm([]).VirtualFolderDisplayName("Something")));
    }

    [Theory]
    [InlineData(1, "Work Inbox, Conversations Flagged A → Z last 1 days")]
    [InlineData(7, "Work Inbox, Conversations Flagged A → Z last 7 days")]
    public void TheCurrentStateKeepsItsEnglish(int days, string expected) =>
        Assert.Equal(expected, English(() =>
            Vm([], days, ViewMode.Conversations, MessageFilter.Flagged, MessageSort.AlphaAscending).CurrentStateSummary));

    [Fact]
    public void TheSuggestedNameKeepsItsEnglish()
    {
        Assert.Equal("Work Inbox, all days", English(() =>
        {
            var vm = Vm([]);
            vm.SaveAsNewCommand.Execute(null);
            return vm.EditName;
        }));
    }

    [Fact]
    public void DeleteAsksInItsEnglish()
    {
        Assert.Equal("Delete the view 'Work inbox'? Its folders and messages are not deleted.",
            English(() => ViewManagerViewModel.DeleteViewQuestion("Work inbox")));
        Assert.Equal("Delete View", English(() => ViewManagerViewModel.DeleteViewTitle));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void TheFolderQuestionIsWordForWordWhatItWas(int existing)
    {
        var folders = Enumerable.Range(1, existing).Select(i => "F" + i).ToList();
        Assert.Equal(
            $"The current folder (Lists) is not in this view's folder list ({string.Join(", ", folders)}).\n\n" +
            "Yes = replace the existing folder(s) with Lists\n" +
            "No  = add Lists alongside the existing folder(s)\n" +
            "Cancel = do nothing",
            English(() => new FolderConflictEventArgs("Lists", folders).Question));

        Assert.Equal(
            "This view shows All Inboxes, so the current folder (Lists) can't be added to it.\n\n" +
            "Yes = replace All Inboxes with Lists\n" +
            "No  = save a new view of Lists\n" +
            "Cancel = do nothing",
            English(() => new FolderConflictEventArgs("Lists", [], "All Inboxes").Question));

        Assert.Equal(
            "This view shows search results for 'x', so the current folder (Lists) can't be added to it, " +
            "and a folder can't take the search's place.\n\n" +
            "OK = save a new view of Lists\n" +
            "Cancel = do nothing",
            English(() => new FolderConflictEventArgs("Lists", [], "search results for 'x'", offersReplace: false).Question));
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var view = View(3);
        var texts = With(UiLanguage.PseudoLocale, () =>
        {
            var vm = Vm([view], 5, ViewMode.Conversations, MessageFilter.Flagged, MessageSort.AlphaAscending);
            vm.SelectedView = view;
            var list = new List<string>
            {
                vm.SelectedModeSummary,
                vm.CurrentStateSummary,
                vm.VirtualFolderDisplayName("AllInboxes"),
                ViewManagerViewModel.DeleteViewQuestion("1"),
                ViewManagerViewModel.DeleteViewTitle,
            };
            list.AddRange(new FolderConflictEventArgs("1", ["2"]).Question.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            return list;
        });
        // The current state starts with the account and folder, which are data; the rest is checked.
        texts[1] = texts[1][texts[1].IndexOf(',', StringComparison.Ordinal)..];
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesOrMessages()
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "ViewManagerWindow.xaml.cs"));
        var literal = new Regex(@"(?:title:|description:|Announce\(this,|Title = |Content = |MessageBox\(this, e\.Question,)\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, "English typed into ViewManagerWindow.xaml.cs: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"Strings\.") >= 4, "The scan is not seeing the converted text.");
    }
}
