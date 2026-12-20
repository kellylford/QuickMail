using System;
using System.Globalization;
using System.IO;
using System.Linq;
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
        Assert.Equal(expected, English(() => AddressBookViewModel.GroupDeleteQuestion("Team", members)));

    [Theory]
    [InlineData(0, 0, "no members", "Team, no members")]
    [InlineData(1, 0, "1 member", "Team, 1 member")]
    [InlineData(7, 0, "7 members", "Team, 7 members")]
    [InlineData(3, 1, "3 members (1 missing)", "Team, 3 members (1 missing)")]
    [InlineData(1, 2, "1 member (2 missing)", "Team, 1 member (2 missing)")]
    [InlineData(0, 2, "no members (2 missing)", "Team, no members (2 missing)")]
    public void AGroupRowCountsItsMembers(int resolved, int missing, string summary, string display)
    {
        var group = new GroupModel
        {
            Name = "Team",
            MemberContactIds = Enumerable.Range(1, resolved + missing).ToList(),
            ResolvedMemberCount = resolved,
        };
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
                ["One, 1 member. 1 contact is missing and were skipped.",
                 "Two, 1 member. 2 contacts are missing and were skipped."],
                said);
        }
        finally { Cleanup(dir); }
    }

    // ── Under another language ───────────────────────────────────────────────

    [Fact]
    public void TheBuiltSentencesAreReadInTheUiLanguage()
    {
        var group = new GroupModel { Name = "Team", MemberContactIds = [1, 2], ResolvedMemberCount = 1 };
        var texts = With(UiLanguage.PseudoLocale, () => new[]
        {
            AddressBookViewModel.GroupDeleteQuestion("Team", 0),
            AddressBookViewModel.GroupDeleteQuestion("Team", 3),
            group.Display,
            PeopleSentToViewModel.ForgetAllQuestion(2, 5),
            PeopleSentToViewModel.NoticeFor(false, 0),
            new RememberedPerson("Ann", "ann@uni.edu", 0, showFieldLabels: true).AccessibleName,
            new ContactModel().SourceLabel,
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }
}
