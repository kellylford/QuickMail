using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The sentences the address book, its People I've Sent To tab and the Group Manager build from
/// Strings.resx (#1313, phase 2). Each used to be composed inline in English, from pieces or with an
/// inline plural; these pin the English word for word, for one and for several, so a resource that
/// drifts or a placeholder in the wrong place fails here. Windowless: static members, models, and view
/// models over a contact store in a temporary folder.
/// </summary>
public class AddressBookTextTests
{
    // Runs code in US English, or another UI language, then puts both cultures back. They are per
    // thread (async-local), so parallel tests are unaffected.
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    private static async Task<T> EnglishAsync<T>(Func<Task<T>> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return await body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    // ── Groups ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "Delete group 'Team'? It is empty.")]
    [InlineData(1, "Delete group 'Team'? Its 1 member will not be deleted.")]
    [InlineData(4, "Delete group 'Team'? Its 4 members will not be deleted.")]
    public void DeletingAGroupSaysItsMembersStay(int members, string expected) =>
        Assert.Equal(expected, English(() => Group("Team", members, 0).DeleteQuestion));

    private static GroupModel Group(string name, int resolved, int missing) => new()
    {
        Name = name,
        MemberContactIds = Enumerable.Range(1, resolved + missing).ToList(),
        ResolvedMemberCount = resolved,
    };

    // The missing count is its own plural (Groups_MemberCountMissing_One/_Other), apart from the members'.
    [Theory]
    [InlineData(0, 0, "no members", "Team, no members")]
    [InlineData(1, 0, "1 member", "Team, 1 member")]
    [InlineData(7, 0, "7 members", "Team, 7 members")]
    [InlineData(3, 1, "3 members (1 missing)", "Team, 3 members (1 missing)")]
    [InlineData(1, 2, "1 member (2 missing)", "Team, 1 member (2 missing)")]
    [InlineData(0, 1, "no members (1 missing)", "Team, no members (1 missing)")]
    [InlineData(0, 2, "no members (2 missing)", "Team, no members (2 missing)")]
    public void AGroupRowCountsItsMembers(int resolved, int missing, string summary, string display)
    {
        var group = Group("Team", resolved, missing);
        Assert.Equal(summary, English(() => group.MemberSummary));
        Assert.Equal(display, English(() => group.Display));
        Assert.Equal(display, English(() => group.ToString()));
    }

    // ── People I've Sent To ──────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 1, "Forget the 1 person in this list? Your address book is not changed.")]
    [InlineData(3, 3, "Forget all 3 people in this list? Your address book is not changed.")]
    [InlineData(2, 3, "Forget all 2 people in this list? This also forgets 1 person who is in your address book; they stay in it. Your address book is not changed.")]
    [InlineData(1, 5, "Forget the 1 person in this list? This also forgets 4 people who are in your address book; they stay in it. Your address book is not changed.")]
    [InlineData(0, 1, "Forget everyone QuickMail remembered sending to? This also forgets 1 person who is in your address book; they stay in it. Your address book is not changed.")]
    [InlineData(0, 6, "Forget everyone QuickMail remembered sending to? This also forgets 6 people who are in your address book; they stay in it. Your address book is not changed.")]
    public void ForgetAllAsksAboutWhatTheListShowsAndWhatItDoesNot(int listed, int remembered, string expected) =>
        Assert.Equal(expected, English(() => PeopleSentToViewModel.ForgetAllQuestion(listed, remembered)));

    [Theory]
    [InlineData(false, 0, "Remembering is off, so no one is here. To have QuickMail remember the people you send to, turn on Remember people I send to in Settings, General, Composing.")]
    [InlineData(false, 2, "Remembering is off, so no one new is added. Turn on Remember people I send to in Settings, General, Composing.")]
    [InlineData(true, 0, "No one yet. People you send to who aren't in your address book appear here.")]
    [InlineData(true, 2, "")]
    public void TheNoticeSaysWhyTheListIsEmptyOrNotGrowing(bool remembering, int count, string expected) =>
        Assert.Equal(expected, English(() => PeopleSentToViewModel.NoticeFor(remembering, count)));

    [Theory]
    [InlineData(false, "Ann Lee", 0L, "Ann Lee, ann@uni.edu")]
    [InlineData(false, "", 0L, "ann@uni.edu")]
    [InlineData(true, "Ann Lee", 0L, "Name Ann Lee, email ann@uni.edu")]
    [InlineData(true, "", 0L, "Email ann@uni.edu")]
    public void APersonsRowIsReadWithOrWithoutFieldLabels(bool labels, string name, long ticks, string expected) =>
        Assert.Equal(expected, English(() => new RememberedPerson(name, "ann@uni.edu", ticks, labels).AccessibleName));

    [Theory]
    [InlineData(false, "Ann Lee", "Ann Lee, ann@uni.edu, last sent {0}")]
    [InlineData(true, "Ann Lee", "Name Ann Lee, email ann@uni.edu, last sent {0}")]
    [InlineData(true, "", "Email ann@uni.edu, last sent {0}")]
    public void APersonsRowEndsWithWhenTheyWereLastSentTo(bool labels, string name, string expected)
    {
        var ticks = new DateTime(2026, 3, 4, 12, 0, 0, DateTimeKind.Utc).Ticks;
        var person = new RememberedPerson(name, "ann@uni.edu", ticks, labels);
        var row = English(() => person.AccessibleName);
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, expected, English(() => person.LastSentText)), row);
    }

    // ── The address book's view model ────────────────────────────────────────

    private static (ContactService svc, string dir) MakeContacts()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"QM-AddrText-{Guid.NewGuid():N}");
        return (new ContactService(new ProfileContext(dir)), dir);
    }

    private static void Cleanup(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task ChoosingAFilterSaysHowManyContactsItShows()
    {
        var (contacts, dir) = MakeContacts();
        try
        {
            await contacts.UpsertContactAsync(new ContactModel { DisplayName = "Ann", EmailAddress = "ann@x.test" });
            var spoken = await EnglishAsync(async () =>
            {
                var vm = new AddressBookViewModel(contacts);
                var said = new System.Collections.Generic.List<string>();
                vm.AnnouncementRequested += (text, _) => said.Add(text);
                await vm.LoadAsync();
                vm.SelectAccountFilter(vm.AccountFilterOptions.Single(o => o.Kind == AccountFilterKind.Local));
                await contacts.UpsertContactAsync(new ContactModel { DisplayName = "Bo", EmailAddress = "bo@x.test" });
                await vm.LoadAsync();
                vm.SelectAccountFilter(vm.AccountFilterOptions.Single(o => o.Kind == AccountFilterKind.All));
                return (said, vm.AccountFilterButtonName, Row: vm.FilteredContacts.Single(c => c.DisplayName == "Ann").AccessibleName);
            });
            Assert.Equal(["Local address book, 1 contact", "All accounts, 2 contacts"], spoken.said);
            Assert.Equal("Filter: All accounts", spoken.AccountFilterButtonName);
            Assert.Equal("Ann, ann@x.test, Local address book", spoken.Row);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task AGroupWithMissingMembersSaysHowManyAreMissing()
    {
        var (contacts, dir) = MakeContacts();
        try
        {
            await contacts.UpsertContactAsync(new ContactModel { DisplayName = "Ann", EmailAddress = "ann@x.test" });
            await contacts.UpsertContactAsync(new ContactModel { DisplayName = "Bo", EmailAddress = "bo@x.test" });
            await contacts.UpsertContactAsync(new ContactModel { DisplayName = "Cy", EmailAddress = "cy@x.test" });
            var all = await contacts.LoadAllContactsAsync();
            var one = await contacts.CreateGroupAsync("One");
            var two = await contacts.CreateGroupAsync("Two");
            foreach (var c in all)
                await contacts.AddMemberAsync(two, c.Id);
            await contacts.AddMemberAsync(one, all.Single(c => c.DisplayName == "Ann").Id);
            await contacts.AddMemberAsync(one, all.Single(c => c.DisplayName == "Bo").Id);
            // Deleting a contact leaves its id in the groups (ContactService.DeleteContactAsync).
            await contacts.DeleteContactAsync(all.Single(c => c.DisplayName == "Bo").Id);
            await contacts.DeleteContactAsync(all.Single(c => c.DisplayName == "Cy").Id);

            var said = await EnglishAsync(async () =>
            {
                var vm = new AddressBookViewModel(contacts);
                var heard = new System.Collections.Generic.List<string>();
                vm.AnnouncementRequested += (text, _) => heard.Add(text);
                await vm.LoadAsync();
                vm.SelectedGroup = vm.Groups.Single(g => g.Name == "One");
                vm.SelectedGroup = vm.Groups.Single(g => g.Name == "Two");
                return heard;
            });
            Assert.Equal(
                ["One, 1 member. 1 contact is missing and was skipped.",
                 "Two, 1 member. 2 contacts are missing and were skipped."],
                said);
        }
        finally { Cleanup(dir); }
    }

    private sealed class Sync(ContactSyncResult result) : IContactSyncService
    {
        public bool CanSync(AccountModel account) => true;
        public Task<ContactSyncResult> SyncAccountAsync(AccountModel account, CancellationToken ct = default) => Task.FromResult(result);
        public Task<ContactSyncResult> SyncAllAsync(CancellationToken ct = default) => Task.FromResult(result);
        public Task<ContactSyncResult> SyncAllDueAsync(TimeSpan minInterval, CancellationToken ct = default) => Task.FromResult(result);
        public Task RemoveAccountContactsAsync(Guid accountId, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Theory]
    [InlineData(1, 1, null, "Contacts synced, 1 total.")]
    [InlineData(2, 40, null, "Contacts synced, 40 total.")]
    [InlineData(0, 0, null, "No accounts are set up to sync contacts.")]
    [InlineData(1, 0, "timed out", "Contact sync failed: timed out")]
    public async Task SyncNowSaysWhatItFetched(int accounts, int contacts, string? error, string expected)
    {
        var said = await EnglishAsync(async () =>
        {
            var vm = new AddressBookViewModel(new StubContactService(), new Sync(new ContactSyncResult(accounts, contacts, error)));
            var heard = new System.Collections.Generic.List<string>();
            vm.AnnouncementRequested += (text, _) => heard.Add(text);
            await vm.SyncContactsNowCommand.ExecuteAsync(null);
            return heard;
        });
        Assert.Equal(["Syncing contacts…", expected], said);
    }

    [Theory]
    [InlineData(1, "1 contact selected.")]
    [InlineData(12, "12 contacts selected.")]
    public void SelectingEveryContactSaysHowMany(int count, string expected) =>
        Assert.Equal(expected, English(() => QuickMail.Views.AddressBookWindow.SelectedCountText(count)));

    [Theory]
    [InlineData("Team", "Add to \"Team\"")]
    [InlineData("work_mail", "Add to \"work__mail\"")]   // drawn and read as work_mail, with no access key
    [InlineData("a__b_", "Add to \"a____b__\"")]
    public void TheAddToGroupMenuItemKeepsUnderscoresInTheName(string name, string expected) =>
        Assert.Equal(expected, English(() => QuickMail.Views.AddressBookWindow.AddToGroupHeader(name)));

    // Synced contacts can't be deleted from the address book; the Delete key says so, for one or several.
    private static async Task<(AddressBookViewModel Vm, string Dir)> WithSynced(params string[] syncedNames)
    {
        var (contacts, dir) = MakeContacts();
        var account = Guid.NewGuid();
        await contacts.UpsertContactAsync(new ContactModel { DisplayName = "Ann", EmailAddress = "ann@x.test" });
        await contacts.ReplaceSyncedContactsAsync(account, ContactSource.Google,
            syncedNames.Select((n, i) => new ContactModel { SourceId = $"s{i}", DisplayName = n, EmailAddress = $"{n.ToLowerInvariant()}@x.test" }).ToList());
        var vm = new AddressBookViewModel(contacts);
        await vm.LoadAsync();
        return (vm, dir);
    }

    [Fact]
    public async Task DeletingOneSyncedContactNamesIt()
    {
        var (vm, dir) = await WithSynced("Sam");
        try
        {
            var error = await EnglishAsync(async () =>
            {
                var sam = vm.FilteredContacts.Single(c => c.DisplayName == "Sam");
                vm.SelectedContact = sam;
                vm.SetSelectedContacts([sam]);
                await vm.DeleteSelectedContactsAsync();
                return vm.ContactError;
            });
            Assert.Equal("Sam is synced from an account. Synced contacts are read-only and can't be deleted here.", error);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task DeletingSeveralSyncedContactsCountsThem()
    {
        var (vm, dir) = await WithSynced("Sam", "Tia");
        try
        {
            var error = await EnglishAsync(async () =>
            {
                var synced = vm.FilteredContacts.Where(c => !c.IsLocal).ToList();
                vm.SelectedContact = synced[0];
                vm.SetSelectedContacts(synced);
                await vm.DeleteSelectedContactsAsync();
                return vm.ContactError;
            });
            Assert.Equal("All 2 selected contacts are synced from an account. Synced contacts are read-only and can't be deleted here.", error);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task DeletingLocalAndSyncedContactsAsksThenSaysWhatWasKept()
    {
        var (vm, dir) = await WithSynced("Sam", "Tia");
        try
        {
            var (prompt, title, error) = await EnglishAsync(async () =>
            {
                var (asked, titled) = ("", "");
                vm.ConfirmRequested += (t, q) => { (titled, asked) = (t, q); return Task.FromResult(true); };
                var all = vm.FilteredContacts.ToList();
                vm.SelectedContact = all[0];
                vm.SetSelectedContacts(all);
                await vm.DeleteSelectedContactsAsync();
                return (asked, titled, vm.ContactError);
            });
            Assert.Equal("Confirm Delete", title);
            Assert.Equal("Delete Ann <ann@x.test>? 2 selected contacts are synced from an account and read-only, so they will be kept.", prompt);
            Assert.Equal("2 synced contacts were not deleted. Synced contacts are read-only.", error);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task TheGroupsTabSaysWhatHappenedToAGroup()
    {
        var (contacts, dir) = MakeContacts();
        try
        {
            var said = await EnglishAsync(async () =>
            {
                var vm = new AddressBookViewModel(contacts);
                var heard = new System.Collections.Generic.List<string>();
                vm.AnnouncementRequested += (text, _) => heard.Add(text);
                await vm.LoadAsync();
                vm.NewGroupName = "Team";
                await vm.CreateGroupCommand.ExecuteAsync(null);
                vm.NewGroupName = "Crew";
                await vm.CreateGroupCommand.ExecuteAsync(null);
                vm.SelectedGroup = vm.Groups.Single(g => g.Name == "Team");
                vm.NewGroupName = "Crew";
                await vm.RenameGroupCommand.ExecuteAsync(null);
                vm.NewGroupName = "Squad";
                await vm.RenameGroupCommand.ExecuteAsync(null);
                return heard;
            });
            Assert.Equal(
                ["Group 'Team' created",
                 "Group 'Crew' created",
                 "A group named 'Crew' already exists. Choose a different name.",
                 "Renamed group to 'Squad'"],
                said);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task TheGroupManagerSaysWhatHappenedToAGroupAndItsMembers()
    {
        var (contacts, dir) = MakeContacts();
        try
        {
            await contacts.UpsertContactAsync(new ContactModel { DisplayName = "Ann", EmailAddress = "ann@x.test" });
            var (said, asked) = await EnglishAsync(async () =>
            {
                var vm = new GroupManagerViewModel(contacts);
                var heard = new System.Collections.Generic.List<string>();
                var questions = new System.Collections.Generic.List<string>();
                vm.AnnouncementRequested += (text, _) => heard.Add(text);
                vm.ConfirmRequested += (title, question) => { questions.Add($"{title}: {question}"); return Task.FromResult(true); };
                await vm.LoadAsync();
                vm.NewName = "Team";
                await vm.CreateGroupCommand.ExecuteAsync(null);
                vm.NewName = "Team";
                await vm.CreateGroupCommand.ExecuteAsync(null);
                vm.NewName = "Crew";
                await vm.RenameSelectedCommand.ExecuteAsync(null);
                var ann = vm.ContactCandidates.Single();
                await vm.AddMemberCommand.ExecuteAsync(ann);
                await vm.RemoveMemberCommand.ExecuteAsync(ann);
                await vm.ToggleMemberCommand.ExecuteAsync(ann);
                await vm.DeleteSelectedCommand.ExecuteAsync(null);
                return (heard, questions);
            });
            Assert.Equal(
                ["Group 'Team' created",
                 "A group named 'Team' already exists. Choose a different name.",
                 "Renamed group to 'Crew'",
                 "Added Ann <ann@x.test> to Crew",
                 "Removed Ann <ann@x.test> from Crew",
                 "Added Ann <ann@x.test> to Crew",
                 "Group deleted"],
                said);
            Assert.Equal(["Confirm: Delete group 'Crew'? Its 1 member will not be deleted."], asked);
        }
        finally { Cleanup(dir); }
    }

    // ── People I've Sent To: what each action reports ────────────────────────

    private sealed class History : IRecipientHistory
    {
        public System.Collections.Generic.List<ContactModel> People { get; } = [];
        public bool Fail { get; set; }
        public Task RecordAsync(System.Collections.Generic.IReadOnlyList<(string DisplayName, string EmailAddress)> recipients) => Task.CompletedTask;
        public Task<System.Collections.Generic.List<ContactModel>> SearchAsync(string text, int max, CancellationToken ct = default) => Task.FromResult(new System.Collections.Generic.List<ContactModel>());
        public Task<int> CountAsync() => Task.FromResult(People.Count);
        public Task<System.Collections.Generic.List<ContactModel>> ListAsync() => Task.FromResult(People.ToList());
        public Task<bool> RemoveAsync(string emailAddress) => Fail
            ? throw new IOException("disk full")
            : Task.FromResult(People.RemoveAll(p => p.EmailAddress == emailAddress) > 0);
        public Task ClearAsync()
        {
            if (Fail) throw new IOException("disk full");
            People.Clear();
            return Task.CompletedTask;
        }
    }

    // Saving to contacts fails when the store does.
    private sealed class FailingContacts : IContactService
    {
        private readonly StubContactService _stub = new();
        public Task UpsertContactAsync(ContactModel contact) => throw new IOException("disk full");
        public Task<System.Collections.Generic.List<ContactModel>> SearchContactsAsync(string prefix, CancellationToken ct = default) => _stub.SearchContactsAsync(prefix, ct);
        public Task<System.Collections.Generic.List<ContactModel>> LoadAllContactsAsync() => _stub.LoadAllContactsAsync();
        public Task DeleteContactAsync(int id) => _stub.DeleteContactAsync(id);
        public Task<bool> UpdateContactAsync(int id, string displayName, string emailAddress) => _stub.UpdateContactAsync(id, displayName, emailAddress);
        public Task ReplaceSyncedContactsAsync(Guid accountId, ContactSource source, System.Collections.Generic.IReadOnlyList<ContactModel> serverContacts) => _stub.ReplaceSyncedContactsAsync(accountId, source, serverContacts);
        public Task RemoveSyncedContactsAsync(Guid accountId) => _stub.RemoveSyncedContactsAsync(accountId);
        public Task<System.Collections.Generic.List<GroupModel>> LoadAllGroupsAsync() => _stub.LoadAllGroupsAsync();
        public Task<int> CreateGroupAsync(string name) => _stub.CreateGroupAsync(name);
        public Task RenameGroupAsync(int id, string newName) => _stub.RenameGroupAsync(id, newName);
        public Task DeleteGroupAsync(int id) => _stub.DeleteGroupAsync(id);
        public Task AddMemberAsync(int groupId, int contactId) => _stub.AddMemberAsync(groupId, contactId);
        public Task RemoveMemberAsync(int groupId, int contactId) => _stub.RemoveMemberAsync(groupId, contactId);
        public Task<System.Collections.Generic.List<int>> ListGroupsForContactAsync(int contactId) => _stub.ListGroupsForContactAsync(contactId);
        public Task TouchGroupAsync(int groupId) => _stub.TouchGroupAsync(groupId);
        public Task<System.Collections.Generic.List<GroupModel>> SearchGroupsAsync(string prefix, CancellationToken ct = default) => _stub.SearchGroupsAsync(prefix, ct);
    }

    private static History ThreePeople()
    {
        var history = new History();
        history.People.Add(new ContactModel { DisplayName = "Ann", EmailAddress = "ann@uni.edu" });
        history.People.Add(new ContactModel { DisplayName = "", EmailAddress = "bo@uni.edu" });
        history.People.Add(new ContactModel { DisplayName = "Cy", EmailAddress = "cy@uni.edu" });
        return history;
    }

    // What each action leaves under the buttons (ResultText), and the confirmation it asked first.
    private static async Task<(System.Collections.Generic.List<string> Results, System.Collections.Generic.List<string> Asked)> RunSentTo(
        History history, IContactService contacts, Func<PeopleSentToViewModel, Task> act)
    {
        return await EnglishAsync(async () =>
        {
            var vm = new PeopleSentToViewModel(history, contacts, () => true);
            var asked = new System.Collections.Generic.List<string>();
            vm.ConfirmRequested += (title, question) => { asked.Add($"{title}: {question}"); return Task.FromResult(true); };
            await vm.LoadAsync();
            var results = new System.Collections.Generic.List<string>();
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.ResultText)) results.Add(vm.ResultText); };
            await act(vm);
            return (results, asked);
        });
    }

    [Fact]
    public async Task ForgettingSavingAndForgettingEveryoneReportWhatHappened()
    {
        var history = ThreePeople();
        var (contacts, dir) = MakeContacts();
        try
        {
            var (results, asked) = await RunSentTo(history, contacts, async vm =>
            {
                vm.SelectedPerson = vm.People.Single(p => p.DisplayName == "Ann");
                await vm.ForgetSelectedCommand.ExecuteAsync(null);
                vm.SelectedPerson = vm.People.Single(p => p.EmailAddress == "bo@uni.edu");
                await vm.SaveToContactsCommand.ExecuteAsync(null);
                await vm.ForgetAllCommand.ExecuteAsync(null);
                await vm.ForgetAllCommand.ExecuteAsync(null);
            });
            Assert.Equal(
                ["Forgot Ann.",
                 "Added bo@uni.edu to your contacts.",
                 // Bo is a contact now, so the list shows only Cy while the store still has both.
                 "Forgot 2 people.",
                 "No one is remembered."],
                results);
            Assert.Equal(
                ["Forget Person: Forget Ann? They won't be suggested, and will be remembered again if you send to them.",
                 "Forget Everyone: Forget the 1 person in this list? This also forgets 1 person who is in your address book; they stay in it. Your address book is not changed."],
                asked);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ForgettingOnePersonSaysSo()
    {
        var history = new History();
        history.People.Add(new ContactModel { DisplayName = "Ann", EmailAddress = "ann@uni.edu" });
        var (results, _) = await RunSentTo(history, new StubContactService(), vm => vm.ForgetAllCommand.ExecuteAsync(null));
        Assert.Equal(["Forgot 1 person."], results);
    }

    [Fact]
    public async Task WhenTheStoreFailsEachActionSaysWhatItCouldNotDo()
    {
        var history = ThreePeople();
        var (results, _) = await RunSentTo(history, new FailingContacts(), async vm =>
        {
            history.Fail = true;
            vm.SelectedPerson = vm.People.Single(p => p.DisplayName == "Ann");
            await vm.ForgetSelectedCommand.ExecuteAsync(null);
            await vm.SaveToContactsCommand.ExecuteAsync(null);
            await vm.ForgetAllCommand.ExecuteAsync(null);
        });
        Assert.Equal(
            ["Couldn't forget Ann. disk full",
             "Couldn't add Ann to your contacts. disk full",
             "Couldn't forget the people you've sent to. disk full"],
            results);
    }

    [Fact]
    public async Task APersonForgottenElsewhereIsSaidToBeForgottenAlready()
    {
        var history = ThreePeople();
        var (results, _) = await RunSentTo(history, new StubContactService(), async vm =>
        {
            vm.SelectedPerson = vm.People.Single(p => p.DisplayName == "Cy");
            history.People.RemoveAll(p => p.DisplayName == "Cy");
            await vm.ForgetSelectedCommand.ExecuteAsync(null);
        });
        Assert.Equal(["Cy was already forgotten."], results);
    }

    // ── Under another language ───────────────────────────────────────────────

    [Fact]
    public void TheBuiltSentencesAreReadInTheUiLanguage()
    {
        var group = Group("Team", 1, 1);
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            Group("Team", 0, 0).DeleteQuestion,
            Group("Team", 3, 0).DeleteQuestion,
            group.Display,
            QuickMail.Views.AddressBookWindow.AddToGroupHeader("work_mail"),
            QuickMail.Views.AddressBookWindow.SelectedCountText(3),
            PeopleSentToViewModel.ForgetAllQuestion(2, 5),
            PeopleSentToViewModel.NoticeFor(false, 0),
            new RememberedPerson("Ann", "ann@uni.edu", 0, showFieldLabels: true).AccessibleName,
            new ContactModel().SourceLabel,
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }
}
