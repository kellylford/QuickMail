using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text Manage Accounts, Add shared mailbox, the admin consent window and Connection Diagnostics
/// build from Strings.resx (#1313, phase 2). Each sentence used to be composed inline in English; these
/// pin the English word for word, for one and for several where a count is involved, so a resource
/// that drifts or a placeholder in the wrong place fails here. Windowless: view models, models and
/// the resources themselves.
/// </summary>
public class AccountsTextTests
{
    internal static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    internal static T English<T>(Func<T> body) => With("en-US", body);

    private static async Task<T> EnglishAsync<T>(Func<Task<T>> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return await body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static AccountModel Account(string name, bool isDefault = false) => new()
    {
        Id = Guid.NewGuid(), AccountName = name, Username = name.ToLowerInvariant() + "@example.com",
        AuthType = AuthType.Password, ImapHost = "imap.example.com", SmtpHost = "smtp.example.com",
        IsDefault = isDefault,
    };

    private static AccountModel SharedOf(AccountModel parent, string address) => new()
    {
        Id = Guid.NewGuid(), AccountName = address, Username = address, SharedAddress = address,
        IsShared = true, ParentAccountId = parent.Id, BackendKind = BackendKind.MicrosoftGraph,
        AuthType = AuthType.OAuth2Microsoft,
    };

    // ── Manage Accounts: the account list ────────────────────────────────────

    [Fact]
    public void TheAccountListNamesReadAsBefore()
    {
        var work = Account("Work");
        var main = Account("Main", isDefault: true);
        var support = SharedOf(work, "support@example.com");
        var supportDefault = SharedOf(work, "help@example.com");
        supportDefault.IsDefault = true;

        English(() =>
        {
            Assert.Equal("Work", work.ManagerListAccessibleName);
            Assert.Equal("Main - default", main.ManagerListAccessibleName);
            Assert.Equal("support@example.com, shared mailbox", support.ManagerListAccessibleName);
            Assert.Equal("help@example.com, shared mailbox - default", supportDefault.ManagerListAccessibleName);
            Assert.Equal("Main - default", main.AccountLabelWithDefault);
            Assert.Equal("Work", work.AccountLabelWithDefault);
            Assert.Equal(" - default", Strings.AccountManager_DefaultMarker);
            return 0;
        });
    }

    [Fact]
    public void TheListTextIsNotWrittenToAccountsJson()
    {
        // In the UI language, and nothing reads it back: accounts.json must not carry it.
        var json = JsonSerializer.Serialize(Account("Main", isDefault: true));
        Assert.DoesNotContain(nameof(AccountModel.AccountLabelWithDefault), json, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(AccountModel.ManagerListAccessibleName), json, StringComparison.Ordinal);
    }

    // ── Manage Accounts: the view model ──────────────────────────────────────

    [Fact]
    public void TheSaveChangesQuestionNamesTheAccountOrThisAccount()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        Assert.Equal("Do you want to save the changes to this account before closing?", English(() => vm.UnsavedChangesPrompt));
        AccountManagerUnsavedChangesTests.Select(vm);
        Assert.Equal("Do you want to save the changes to Work before closing?", English(() => vm.UnsavedChangesPrompt));
    }

    [Fact]
    public void ASharedMailboxWhoseParentIsGoneReadsThroughAnotherAccount()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        var shared = SharedOf(Account("Gone"), "support@example.com");
        vm.Accounts.Add(shared);
        vm.SelectedAccount = shared;
        Assert.Equal("another account", English(() => vm.SharedParentName));
        Assert.Equal("Reads through another account. Mail only — no separate sign-in.",
            English(() => StringsHelper.Format(Strings.AccountManager_SharedSummary, vm.SharedParentName)));
    }

    [Fact]
    public async Task DeleteWithNothingToDeleteSaysWhy()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        Assert.Equal("There are no accounts to delete.", await EnglishAsync(async () =>
        {
            await vm.DeleteAccountCommand.ExecuteAsync(null);
            return vm.StatusText;
        }));

        vm.Accounts.Add(Account("Work"));
        vm.SelectedAccount = null;
        Assert.Equal("Select an account in the list first.", await EnglishAsync(async () =>
        {
            await vm.DeleteAccountCommand.ExecuteAsync(null);
            return vm.StatusText;
        }));
    }

    public static TheoryData<int, string, string> RemovalCases => new()
    {
        { 0, "Remove the account 'Work'? This only removes it from QuickMail — your mail on the server is not affected.",
             "Account deleted." },
        { 1, "Removing 'Work' will also remove its shared mailbox: s1@example.com. This only removes them from QuickMail — your mail on the server is not affected.",
             "Account deleted, along with 1 shared mailbox." },
        { 2, "Removing 'Work' will also remove its shared mailboxes: s1@example.com, s2@example.com. This only removes them from QuickMail — your mail on the server is not affected.",
             "Account deleted, along with 2 shared mailboxes." },
    };

    [Theory]
    [MemberData(nameof(RemovalCases))]
    public async Task RemovingAnAccountAsksAndReportsInTheSameWords(int sharedCount, string question, string done)
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        var work = Account("Work");
        vm.Accounts.Add(work);
        for (var i = 1; i <= sharedCount; i++) vm.Accounts.Add(SharedOf(work, $"s{i}@example.com"));
        vm.SelectedAccount = work;

        string? asked = null;
        vm.ConfirmAccountRemoval = prompt => { asked = prompt; return true; };
        var status = await EnglishAsync(async () =>
        {
            await vm.DeleteAccountCommand.ExecuteAsync(null);
            return vm.StatusText;
        });

        Assert.Equal(question, asked);
        Assert.Equal(done, status);
    }

    [Fact]
    public void SetDefaultNamesTheAccount()
    {
        var vm = AccountManagerUnsavedChangesTests.NewVm();
        var work = Account("Work");
        vm.Accounts.Add(work);
        English(() => { vm.SetDefaultCommand.Execute(work); return 0; });
        Assert.Equal("Work set as default.", vm.StatusText);
    }

    [Fact]
    public void TheManageAccountsSentencesReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("Convert Work to Microsoft 365? This re-downloads the mailbox once. Mail older than your sync window stays on the server and is not kept on this PC. Continue?",
                StringsHelper.Format(Strings.AccountManagerVm_ConvertQuestion, "Work"));
            Assert.Equal("Work is converting to Microsoft 365; a step didn't finish (boom). It will resume on the next restart.",
                StringsHelper.Format(Strings.AccountManagerVm_ConvertUnfinished, "Work", "boom"));
            Assert.Equal("Work now connects through Microsoft 365 and is re-downloading.",
                StringsHelper.Format(Strings.AccountManagerVm_Converted, "Work"));
            Assert.Equal("Conversion didn't start: boom", StringsHelper.Format(Strings.AccountManagerVm_ConvertDidNotStart, "boom"));
            Assert.Equal("Work was added, but contact sync couldn't be enabled: boom",
                StringsHelper.Format(Strings.AccountManagerVm_NamedContactSyncFailed, "Work", "boom"));
            Assert.Equal("Work was added, but calendar sync couldn't be enabled: boom",
                StringsHelper.Format(Strings.AccountManagerVm_NamedCalendarSyncFailed, "Work", "boom"));
            Assert.Equal("Account added, but contact sync couldn't be enabled: boom",
                StringsHelper.Format(Strings.AccountManagerVm_AddedContactSyncFailed, "boom"));
            Assert.Equal("Calendar sync not enabled: boom", StringsHelper.Format(Strings.AccountManagerVm_CalendarSyncNotEnabled, "boom"));
            Assert.Equal("Do you want to save the changes to Work before closing?",
                StringsHelper.Format(Strings.AccountManagerVm_SaveChangesPrompt, "Work"));
            Assert.Equal("Pulls this account's contacts into the address book. Enabling asks for a one-time read-only permission.",
                Strings.AccountManager_SyncContactsHint);
            return 0;
        });
    }

    // ── Add shared mailbox ───────────────────────────────────────────────────

    private static AccountModel GraphParent(string name) => new()
    {
        Id = Guid.NewGuid(), AccountName = name, Username = name.ToLowerInvariant() + "@work.com",
        BackendKind = BackendKind.MicrosoftGraph, AuthType = AuthType.OAuth2Microsoft,
        IsPersonalMicrosoftAccount = false,
    };

    [Fact]
    public void AddSharedMailboxSaysWhatIsWrongInTheSameWords()
    {
        English(() =>
        {
            Assert.Equal("Add a Microsoft 365 work or school account first — a shared mailbox reads through one, and only work or school accounts have them.",
                new AddSharedMailboxViewModel([Account("Home")]).ErrorText);

            var parent = GraphParent("Work");
            var vm = new AddSharedMailboxViewModel([parent]);
            Assert.Equal("Shared mailboxes update every few minutes, not instantly.", vm.GraphPollNote);

            vm.Address = "not an address";
            vm.AddCommand.Execute(null);
            Assert.Equal("Enter a valid email address for the shared mailbox.", vm.ErrorText);

            vm.Address = parent.Username;
            vm.AddCommand.Execute(null);
            Assert.Equal("An account with that address already exists.", vm.ErrorText);
            return 0;
        });
    }

    // ── Admin consent ────────────────────────────────────────────────────────

    [Fact]
    public void TheAdminConsentOutcomesReadAsBefore()
    {
        English(() =>
        {
            Assert.Equal("Admin consent granted for your organization. Everyone can now sign in without consent prompts.", Strings.AdminConsent_Granted);
            Assert.Equal("Admin consent was not granted. Nothing changed for your organization.", Strings.AdminConsent_Declined);
            Assert.Equal("Admin consent could not be completed: AADSTS65004", StringsHelper.Format(Strings.AdminConsent_Failed, "AADSTS65004"));
            Assert.Equal("_Close", Strings.AdminConsent_Close);
            return 0;
        });
    }

    // ── Under the pseudo-language ────────────────────────────────────────────

    [Fact]
    public void TheViewModelsTextComesFromStrings()
    {
        var texts = With(UiLanguage.PseudoLocale, () =>
        {
            var manager = AccountManagerUnsavedChangesTests.NewVm();
            var noParent = new AddSharedMailboxViewModel([Account("Home")]);
            var shared = new AddSharedMailboxViewModel([GraphParent("Work")]) { Address = "nope" };
            shared.AddCommand.Execute(null);
            var main = Account("Main", isDefault: true);
            var support = SharedOf(main, "support@example.com");
            return new[]
            {
                manager.UnsavedChangesPrompt,
                noParent.ErrorText,
                shared.ErrorText,
                shared.GraphPollNote,
                main.AccountLabelWithDefault.Replace("Main", "", StringComparison.Ordinal),
                support.ManagerListAccessibleName.Replace("support@example.com", "", StringComparison.Ordinal),
                ConnectionDiagnosticsViewModel.ReportCopiedText(1),
                ConnectionDiagnosticsViewModel.ReportCopiedText(4),
            };
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    // ── The code-behind ──────────────────────────────────────────────────────

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        // Palette titles, message box titles and announcements come from Strings.resx; a string
        // literal in any of them would be English in every language.
        string[] files =
        [
            "Views/AccountManagerDialog.xaml.cs",
            "Views/AddSharedMailboxWindow.xaml.cs",
            "Views/AdminConsentWindow.xaml.cs",
            "Views/ConnectionDiagnosticsWindow.xaml.cs",
        ];
        var literal = new Regex(@"(?:title:|description:|Announce\(\s*this,|MessageBox(?:\.Show)?\(\s*this,\s*[^,]+,|Add\(""diagnostics\.\w+"",)\s*[$@]*""");
        var registrations = 0;
        var announcements = 0;
        var boxes = 0;
        foreach (var file in files)
        {
            var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", file));
            var found = literal.Matches(source).Select(m => m.Value).ToList();
            Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
            registrations += Regex.Count(source, @"Add\(""diagnostics\.\w+"",\s*Strings\.");
            announcements += Regex.Count(source, @"Announce\(\s*this,\s*(?:Strings\.|StringsHelper\.)");
            boxes += Regex.Count(source, @"MessageBox(?:\.Show)?\(\s*this,\s*[^,]+,\s*(?:Strings\.|\r?\n\s*Strings\.)");
        }
        Assert.True(registrations >= 5, $"Only {registrations} command titles from Strings were found; the scan is not seeing the registrations.");
        Assert.True(announcements >= 4, $"Only {announcements} announcements from Strings were found; the scan is not seeing them.");
        Assert.True(boxes >= 4, $"Only {boxes} message box titles from Strings were found; the scan is not seeing them.");
    }
}

/// <summary>
/// Connection Diagnostics text. In the ConnectionDiagnostics collection because the view model reads
/// the process-wide connection journal, which the tests there reset.
/// </summary>
[Collection("ConnectionDiagnostics")]
public class DiagnosticsTextTests : IDisposable
{
    public DiagnosticsTextTests() => ConnectionJournal.ResetForTests();
    public void Dispose()
    {
        ConnectionJournal.ResetForTests();
        GC.SuppressFinalize(this);
    }

    private static AccountModel Account(string name, bool connected) =>
        new() { Id = Guid.NewGuid(), AccountName = name, ImapHost = "h", IsConnected = connected };

    [Fact]
    public void TheRowsReadAsBefore()
    {
        var vm = AccountsTextTests.English(() =>
            new ConnectionDiagnosticsViewModel(null, () => new[] { Account("Work", false), Account("Home", true) }));
        Assert.Equal("disconnected", vm.Accounts[0].StatusText);
        Assert.Equal("connected", vm.Accounts[1].StatusText);
        Assert.Equal("Not yet tested.", vm.Accounts[0].VerdictText);
        Assert.Equal("Work, disconnected. Not yet tested.", AccountsTextTests.English(() => vm.Accounts[0].ToString()));
        Assert.Equal(["All accounts", "Work", "Home"], vm.FilterOptions.Select(o => o.ToString()));
    }

    [Theory]
    [InlineData(1, "Report copied. 1 events.")]
    [InlineData(0, "Report copied. 0 events.")]
    [InlineData(12, "Report copied. 12 events.")]
    public void TheCopiedCountReadsAsBefore(int count, string expected) =>
        Assert.Equal(expected, AccountsTextTests.English(() => ConnectionDiagnosticsViewModel.ReportCopiedText(count)));

    [Fact]
    public void TheVerdictsAndSpokenResultsReadAsBefore()
    {
        AccountsTextTests.English(() =>
        {
            Assert.Equal("Cannot be tested (no token).", StringsHelper.Format(Strings.DiagnosticsVm_CannotBeTested, "no token"));
            Assert.Equal("Server answered normally at 2:14 PM. The disconnected status is wrong.",
                StringsHelper.Format(Strings.DiagnosticsVm_AnsweredShownDisconnected, "2:14 PM"));
            Assert.Equal("Confirmed unreachable at 2:14 PM: refused", StringsHelper.Format(Strings.DiagnosticsVm_ConfirmedUnreachable, "2:14 PM", "refused"));
            Assert.Equal("Confirmed reachable at 2:14 PM.", StringsHelper.Format(Strings.DiagnosticsVm_ConfirmedReachable, "2:14 PM"));
            Assert.Equal("Shown as connected but the server did not answer at 2:14 PM: refused",
                StringsHelper.Format(Strings.DiagnosticsVm_NoAnswerShownConnected, "2:14 PM", "refused"));
            Assert.Equal("Work cannot be tested. no token", StringsHelper.Format(Strings.DiagnosticsVm_SpokenCannotBeTested, "Work", "no token"));
            Assert.Equal("Work is reachable. The disconnected status is incorrect.", StringsHelper.Format(Strings.DiagnosticsVm_ReachableShownDisconnected, "Work"));
            Assert.Equal("Work is not reachable. refused", StringsHelper.Format(Strings.DiagnosticsVm_NotReachable, "Work", "refused"));
            Assert.Equal("Work is reachable.", StringsHelper.Format(Strings.DiagnosticsVm_Reachable, "Work"));
            Assert.Equal("Work did not answer. refused", StringsHelper.Format(Strings.DiagnosticsVm_DidNotAnswer, "Work", "refused"));
            Assert.Equal("The test of Work timed out after 45 seconds.", StringsHelper.Format(Strings.DiagnosticsVm_TimedOut, "Work"));
            Assert.Equal("The test of Work could not run. boom", StringsHelper.Format(Strings.DiagnosticsVm_CouldNotRun, "Work", "boom"));
            Assert.Equal("Testing Work.", StringsHelper.Format(Strings.DiagnosticsVm_Testing, "Work"));
            Assert.Equal("Report saved to report.txt.", StringsHelper.Format(Strings.Diagnostics_ReportSaved, "report.txt"));
            Assert.Equal("Could not copy the report. Busy.", StringsHelper.Format(Strings.Diagnostics_CopyFailed, "Busy."));
            return 0;
        });
    }

    [Fact]
    public void ARefreshUnderTheComboBoxsWriteBackKeepsTheChosenAccountsEvents()
    {
        // Rebuilding FilterOptions makes the ComboBox drop its selection, and its TwoWay binding
        // writes that null into SelectedFilter mid-Refresh. Mimic it: the chosen account must come
        // back as a new item of the rebuilt list, still filtering the journal.
        ConnectionJournal.Record(ConnectionEventKind.Pool, "Work", "h", "work-event");
        ConnectionJournal.Record(ConnectionEventKind.Pool, "Home", "h", "home-event");
        var vm = new ConnectionDiagnosticsViewModel(null, () => new[] { Account("Work", true), Account("Home", true) });
        vm.FilterOptions.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                vm.SelectedFilter = null;
        };

        vm.SelectedFilter = vm.FilterOptions.Single(o => o.Account == "Home");
        var before = vm.SelectedFilter;
        vm.Refresh();

        Assert.Equal("Home", vm.EventFilter);
        Assert.Contains(vm.FilterOptions, o => ReferenceEquals(o, vm.SelectedFilter));
        Assert.NotSame(before, vm.SelectedFilter);
        Assert.Equal("home-event", Assert.Single(vm.Events).Phase);
    }

    [Fact]
    public void AnAccountNamedLikeTheAllChoiceIsFilteredToItself()
    {
        // The filter matches the account, not the label: an account named "All accounts" is one
        // account, and choosing it does not show every account's events.
        ConnectionJournal.Record(ConnectionEventKind.Pool, "All accounts", "h", "its-event");
        ConnectionJournal.Record(ConnectionEventKind.Pool, "Work", "h", "work-event");
        var vm = AccountsTextTests.English(() =>
            new ConnectionDiagnosticsViewModel(null, () => new[] { Account("All accounts", true), Account("Work", true) }));

        Assert.Equal(2, vm.Events.Count);
        vm.SelectedFilter = vm.FilterOptions[1];
        Assert.Equal("its-event", Assert.Single(vm.Events).Phase);
        vm.SelectedFilter = vm.FilterOptions[0];
        Assert.Equal(2, vm.Events.Count);
    }

    [Fact]
    public void ARefreshKeepsTheChosenAccountAndFallsBackToAllWhenItIsGone()
    {
        var accounts = new List<AccountModel> { Account("Work", true), Account("Home", true) };
        var vm = new ConnectionDiagnosticsViewModel(null, () => accounts) { EventFilter = "Home" };
        vm.Refresh();
        Assert.Equal("Home", vm.EventFilter);

        accounts.RemoveAt(1);
        vm.Refresh();
        Assert.Null(vm.EventFilter);
        Assert.Same(vm.FilterOptions[0], vm.SelectedFilter);
    }
}
