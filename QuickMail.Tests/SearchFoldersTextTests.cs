using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text Advanced Search, the folder picker, New Folder, Rename Folder and the command palette
/// build from Strings.resx (#1313, phase 2). Each sentence used to be composed inline in English;
/// these pin the English word for word, for one and for several where a count is involved, so a
/// resource that drifts or a placeholder in the wrong place fails here. Windowless: view models,
/// static members and the resources themselves.
/// </summary>
public class SearchFoldersTextTests
{
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    // ── Advanced Search ──────────────────────────────────────────────────────

    private static MainViewModel.AdvancedSearchOutcome Outcome(bool failed = false, int asked = -1, int failedAccounts = 0) =>
        new(0, failed, Server: asked < 0 ? null
            : new MainViewModel.ServerSearchOutcome(0, Enumerable.Repeat("Work", failedAccounts).ToList(), asked));

    public static TheoryData<bool, bool, bool, int, int, string> NothingFoundCases => new()
    {
        { true, false, true, -1, 0, "Could not search." },
        { false, true, false, -1, 0, "No messages found." },
        { false, false, false, -1, 0, "No messages found on this computer. Check Also search the mail server to look there too." },
        { false, false, true, -1, 0, "No messages found." },
        { false, false, true, 0, 0, "No messages found. No account's mail server could be searched." },
        { false, false, true, 2, 2, "No messages found on this computer, and could not search the server." },
        { false, false, true, 2, 1, "No messages found." },
    };

    [Theory]
    [MemberData(nameof(NothingFoundCases))]
    public void NothingFoundSaysWhyInTheSameWords(bool failed, bool inFolder, bool server, int asked, int failedAccounts, string expected)
    {
        var request = new AdvancedSearchRequest("hello", inFolder, [Guid.NewGuid()], server);
        Assert.Equal(expected, English(() => AdvancedSearchWindow.NothingFoundText(request, Outcome(failed, asked, failedAccounts))));
    }

    [Fact]
    public void TheDropDownChoicesReadAsBefore()
    {
        var vm = English(() => new AdvancedSearchViewModel([], "Inbox"));
        Assert.Equal(["Read or unread", "Unread", "Read"], vm.ReadOptions.Select(c => c.Label));
        Assert.Equal(["Flagged or not", "Flagged", "Not flagged"], vm.FlagOptions.Select(c => c.Label));
        // Matched by value, so a translated label still selects the right choice when a search reopens.
        Assert.Equal([null, false, true], vm.ReadOptions.Select(c => c.Value));
    }

    // The drop-downs find their selection among their items by reference, so the selected state must
    // be one of the very items they list, not an equal copy: after opening, reopening and Clear.
    [Fact]
    public void TheSelectedChoicesAreItemsOfTheirOwnLists()
    {
        static void AssertListed(AdvancedSearchViewModel vm, bool? read, bool? flagged)
        {
            Assert.Contains(vm.ReadOptions, o => ReferenceEquals(o, vm.ReadState));
            Assert.Contains(vm.FlagOptions, o => ReferenceEquals(o, vm.FlagState));
            Assert.Equal(read, vm.ReadState.Value);
            Assert.Equal(flagged, vm.FlagState.Value);
        }

        AssertListed(new AdvancedSearchViewModel([], "Inbox"), null, null);

        // Reopened from an earlier search, which runs Load.
        var previous = new AdvancedSearchRequest("budget is:unread is:unflagged", InCurrentFolder: true, []);
        var reopened = new AdvancedSearchViewModel([], "Inbox", previous);
        AssertListed(reopened, false, false);

        reopened.ClearCommand.Execute(null);
        AssertListed(reopened, null, null);
    }

    [Fact]
    public void TheProblemsAreTheSameSentences()
    {
        var empty = English(() => { var vm = new AdvancedSearchViewModel([], "Inbox"); vm.SearchCommand.Execute(null); return vm.Problem; });
        Assert.Equal("Enter something to search for.", empty);

        var reversed = English(() =>
        {
            var vm = new AdvancedSearchViewModel([], "Inbox") { Words = "x", ReceivedFrom = new DateTime(2026, 5, 2), ReceivedTo = new DateTime(2026, 5, 1) };
            vm.SearchCommand.Execute(null);
            return vm.Problem;
        });
        Assert.Equal("The Received to date is before the Received from date.", reversed);

        var noAccount = English(() =>
        {
            var vm = new AdvancedSearchViewModel([(Guid.NewGuid(), "Work")], "Inbox") { Words = "x", SearchInAccounts = true };
            vm.Accounts[0].IsChosen = false;
            vm.SearchCommand.Execute(null);
            return vm.Problem;
        });
        Assert.Equal("Choose at least one account to search.", noAccount);
    }

    [Fact]
    public void ThisFolderNamesTheFolderWithItsUnderscoresDoubled()
    {
        Assert.Equal("This folder (to__do)", English(() => new AdvancedSearchViewModel([], "to_do").CurrentFolderChoiceLabel));
        Assert.Equal("This folder", English(() => new AdvancedSearchViewModel([], null).CurrentFolderChoiceLabel));
    }

    // ── Rename Folder ────────────────────────────────────────────────────────

    [Fact]
    public void TheRenamePromptNamesTheFolderWithItsUnderscoresDoubled() =>
        Assert.Equal("New name for to__do:", English(() => new RenameFolderViewModel("to_do", _ => Task.FromResult(new FolderRenameResult(true, "", ""))).Prompt));

    [Fact]
    public async Task AnUnforeseenRenameFailureSaysWhichFolderAndWhy()
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            var vm = new RenameFolderViewModel("Projects", _ => throw new InvalidOperationException("The server said no."));
            string? said = null;
            vm.AnnouncementRequested += (text, _) => said = text;
            await vm.RenameCommand.ExecuteAsync(null);
            Assert.Equal("Could not rename Projects. The server said no.", said);
        }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    // ── Command palette ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, "1 command")]
    [InlineData(0, "0 commands")]
    [InlineData(12, "12 commands")]
    public void TheCountSaysCommandOrCommands(int count, string expected) =>
        Assert.Equal(expected, English(() => CommandPaletteWindow.CountText(count)));

    [Fact]
    public void TheActiveCommandIsNamedWithItsPositionForOneAndForSeveral()
    {
        var registry = new StubCommandRegistry();
        registry.Register(new CommandDefinition("a.one", Strings.Commands_CategoryMail, "Archive", () => { }));
        Assert.Equal("Archive, 1 of 1", English(() => new CommandPaletteViewModel(registry).ActiveCommandSummary));

        registry.Register(new CommandDefinition("a.two", Strings.Commands_CategoryMail, "Archive All", () => { }));
        var vm = English(() => new CommandPaletteViewModel(registry));
        vm.SelectedCommand = vm.FilteredCommands[1];
        Assert.Equal($"{vm.FilteredCommands[1].Title}, 2 of 2", English(() => vm.ActiveCommandSummary));

        vm.SearchText = "zzzz-nothing";
        Assert.Equal("No matching commands", English(() => vm.ActiveCommandSummary));
    }

    // ── Folder picker and New Folder ─────────────────────────────────────────

    [Fact]
    public void TheFolderPickerSentencesReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("Work - Archive/2026", StringsHelper.Format(Strings.FolderPicker_ItemName, "Work", "Archive/2026"));
            Assert.Equal("Could not create the folder 'Lists'.", StringsHelper.Format(Strings.FolderPicker_CouldNotCreate, "Lists"));
            Assert.Equal("Could not create the folder 'Lists'. It already exists.",
                StringsHelper.Format(Strings.FolderPicker_CouldNotCreateBecause, "Lists", "It already exists."));
            Assert.Equal("'Work' is an account, not a folder. To rename an account, use Manage Accounts.",
                StringsHelper.Format(Strings.MainVmParts_RenameRefusedAccount, "Work"));
            Assert.Equal("Parent folder: Inbox", StringsHelper.Format(Strings.NewFolder_ParentFolder, "Inbox"));
            Assert.Equal("Go to Folder", Strings.FolderPicker_Title);
            return 0;
        });
    }

    [Theory]
    [InlineData("N", Key.N)]
    [InlineData("o", Key.O)]
    [InlineData("C", Key.C)]
    [InlineData("Z", Key.Z)]
    [InlineData("é", Key.None)]   // no key of its own: matches nothing rather than the wrong key
    [InlineData("", Key.None)]
    [InlineData("OK", Key.None)]
    public void APickerButtonsLetterIsItsKey(string letter, Key expected) =>
        Assert.Equal(expected, FolderPickerWindow.LetterKey(letter));

    [Fact]
    public void ThePickerButtonsKeepTheirEnglishLetters()
    {
        English(() =>
        {
            Assert.Equal(Key.N, FolderPickerWindow.LetterKey(Strings.FolderPicker_NewFolderLetter));
            Assert.Equal(Key.O, FolderPickerWindow.LetterKey(Strings.FolderPicker_OpenLetter));
            Assert.Equal(Key.C, FolderPickerWindow.LetterKey(Strings.FolderPicker_CancelLetter));
            return 0;
        });
    }

    // ── Under the pseudo-language ────────────────────────────────────────────

    [Fact]
    public void TheViewModelsTextComesFromStrings()
    {
        var texts = With(UiLanguage.PseudoLocale, () =>
        {
            var search = new AdvancedSearchViewModel([], "Inbox");
            search.SearchCommand.Execute(null);
            var rename = new RenameFolderViewModel("Projects", _ => Task.FromResult(new FolderRenameResult(true, "", "")));
            return new[]
            {
                search.CurrentFolderChoiceLabel,
                new AdvancedSearchViewModel([], null).CurrentFolderChoiceLabel,
                search.Problem,
                rename.Prompt,
                CommandPaletteWindow.CountText(3),
                new CommandPaletteViewModel(new StubCommandRegistry()).ActiveCommandSummary,
            };
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    // ── The code-behind ──────────────────────────────────────────────────────

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        // Palette titles, descriptions and announcements come from Strings.resx; a string literal in
        // any of them would be English in every language.
        string[] files =
        [
            "Views/AdvancedSearchWindow.xaml.cs",
            "Views/CommandPaletteWindow.xaml.cs",
            "Views/FolderPickerWindow.xaml.cs",
            "Views/NewFolderDialog.xaml.cs",
            "Views/RenameFolderWindow.xaml.cs",
        ];
        var literal = new Regex(@"(?:title:|description:|Announce\(\s*this,|Say\()\s*[$@]*""");
        var registrations = 0;
        var announcements = 0;
        foreach (var file in files)
        {
            var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", file));
            var found = literal.Matches(source).Select(m => m.Value).ToList();
            Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
            registrations += Regex.Count(source, @"title:\s*Strings\.");
            announcements += Regex.Count(source, @"(?:Announce\(\s*this,|Say\()\s*(?:Strings\.|StringsHelper\.)");
        }
        Assert.True(registrations >= 6, $"Only {registrations} command titles from Strings were found; the scan is not seeing the registrations.");
        Assert.True(announcements >= 8, $"Only {announcements} announcements from Strings were found; the scan is not seeing them.");
    }
}
