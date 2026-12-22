using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public class UnifiedRulesViewModelTests
{
    // Records calls and mutates Stored so a reload reflects a write.
    private sealed class FakeServerRules : IServerRuleService
    {
        public List<ServerRuleModel> Stored { get; init; } = [];
        public List<string> Calls { get; } = [];

        // Set any of these to make the matching call throw, so the failure paths can be exercised.
        public Exception? ThrowOnList { get; set; }
        public Exception? ThrowOnCreate { get; set; }
        public Exception? ThrowOnSetEnabled { get; set; }
        public Exception? ThrowOnDelete { get; set; }

        // Set to hold every list call open, as a slow server does, until the test completes it.
        public TaskCompletionSource<IReadOnlyList<ServerRuleModel>>? PendingList { get; set; }

        public Task<IReadOnlyList<ServerRuleModel>> ListAsync(Guid a, CancellationToken ct = default)
        {
            if (ThrowOnList != null) throw ThrowOnList;
            if (PendingList != null) return PendingList.Task;
            return Task.FromResult<IReadOnlyList<ServerRuleModel>>(Stored.ToList());
        }
        public Task<ServerRuleModel> CreateAsync(Guid a, ServerRuleModel r, CancellationToken ct = default)
        { Calls.Add("create"); if (ThrowOnCreate != null) throw ThrowOnCreate; r.Id = "srv-" + Stored.Count; Stored.Add(r); return Task.FromResult(r); }
        public Task UpdateAsync(Guid a, ServerRuleModel r, CancellationToken ct = default)
        { Calls.Add("update"); var i = Stored.FindIndex(x => x.Id == r.Id); if (i >= 0) Stored[i] = r; return Task.CompletedTask; }
        public Task SetEnabledAsync(Guid a, string id, bool e, CancellationToken ct = default)
        { Calls.Add("setEnabled"); if (ThrowOnSetEnabled != null) throw ThrowOnSetEnabled; var x = Stored.FirstOrDefault(s => s.Id == id); if (x != null) x.IsEnabled = e; return Task.CompletedTask; }
        public Task ReorderAsync(Guid a, IReadOnlyList<ServerRuleModel> rules, CancellationToken ct = default)
        { Calls.Add("reorder"); Stored.Clear(); Stored.AddRange(rules); return Task.CompletedTask; }
        public Task DeleteAsync(Guid a, string id, CancellationToken ct = default)
        { Calls.Add("delete"); if (ThrowOnDelete != null) throw ThrowOnDelete; Stored.RemoveAll(s => s.Id == id); return Task.CompletedTask; }
    }

    private static async Task<ServerRuleEditorViewModel> OpenNewEditorAsync(UnifiedRulesViewModel vm)
    {
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.NewRuleCommand.Execute(null);
        return editor!;
    }

    private static AccountModel Graph(Guid id) => new() { Id = id, BackendKind = BackendKind.MicrosoftGraph, Username = "g@x.com", AccountName = "Work" };
    private static AccountModel PersonalGraph(Guid id) => new() { Id = id, BackendKind = BackendKind.MicrosoftGraph, IsPersonalMicrosoftAccount = true, Username = "me@outlook.com", AccountName = "Personal" };
    private static AccountModel Imap(Guid id) => new() { Id = id, BackendKind = BackendKind.ImapSmtp, Username = "i@x.com", AccountName = "Home" };
    private static ServerRuleModel Server(string name) => new() { Id = name, DisplayName = name, SubjectContains = "x", StopProcessingRules = true };
    private static MailRule Client(string name, Guid accountId) => new() { Name = name, AccountId = accountId, SubjectContains = "y", Action = RuleAction.MarkAsRead };

    // ── What the editor is told about the account (#682) ────────────────────
    //
    // The editor turns off the options only a server-side rule can carry, and it decides that from what
    // the owner tells it here. Asking the wrong account is not a cosmetic slip: it opens a work account's
    // server rule with its Forward and Importance fields greyed and unchangeable.

    [Fact]
    public async Task NewRule_TellsTheEditorWhatTheAccountCanDo()
    {
        var a = Guid.NewGuid();
        var vmGraph = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [Graph(a)], preferredAccountId: a);
        Assert.True((await OpenNewEditorAsync(vmGraph)).AccountSupportsServerRules);

        var b = Guid.NewGuid();
        var vmImap = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [Imap(b)], preferredAccountId: b);
        var editor = await OpenNewEditorAsync(vmImap);
        Assert.False(editor.AccountSupportsServerRules);
        Assert.False(editor.CanUseServerOnlyOptions);
    }

    [Fact]
    public async Task EditRule_AsksAboutTheRulesOwnAccount_NotWhicheverThePickerShows()
    {
        // The editor is modeless and the Account list stays usable behind it, so a row can still be
        // edited while a switch to another account is still loading — the rows on screen are still the
        // old account's. Reading the picker there gates the rule on the wrong account entirely.
        var home = Guid.NewGuid();   // IMAP: client-side rules only
        var work = Guid.NewGuid();   // Microsoft 365: can carry server rules
        var server = new FakeServerRules();
        var client = new StubRuleService { LoadedRules = [Client("C1", home)] };
        var vm = new UnifiedRulesViewModel(client, server, [Imap(home), Graph(work)], preferredAccountId: home);

        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();

        // Switch to the work account and hold its load open, as a slow server would. The row selected is
        // still the IMAP account's client rule.
        server.PendingList = new TaskCompletionSource<IReadOnlyList<ServerRuleModel>>();
        vm.SelectedAccount = vm.AccountOptions.Single(o => o.Id == work);
        vm.EditRuleCommand.Execute(null);

        Assert.NotNull(editor);
        // The rule belongs to the IMAP account, so the options a server rule needs stay off — whatever
        // the picker has moved on to.
        Assert.False(editor!.AccountSupportsServerRules);
        Assert.False(editor.CanUseServerOnlyOptions);

        server.PendingList.SetResult([]);   // let the held load finish
    }

    [Fact]
    public async Task Refresh_GraphAccount_MergesServerThenClientRules()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1"), Server("S2")] };
        var client = new StubRuleService { LoadedRules = [Client("C1", a), Client("Other", Guid.NewGuid())] };
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.True(vm.AccountSupportsServerRules);
        Assert.Equal(3, vm.Rules.Count);                              // 2 server + 1 client (this account)
        Assert.Equal(RuleRunsWhere.Server, vm.Rules[0].RunsWhere);    // server first
        Assert.Equal(RuleRunsWhere.Server, vm.Rules[1].RunsWhere);
        Assert.Equal(RuleRunsWhere.Client, vm.Rules[2].RunsWhere);    // then client
        Assert.Equal("C1", vm.Rules[2].Name);                        // the other account's rule is excluded
    }

    [Fact]
    public async Task Refresh_ImapAccount_LoadsOnlyClientRules()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")] };
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, server, [Imap(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(vm.AccountSupportsServerRules);   // IMAP → no server rules
        Assert.Single(vm.Rules);
        Assert.Equal(RuleRunsWhere.Client, vm.Rules[0].RunsWhere);
    }

    [Fact]
    public async Task Refresh_PersonalGraphAccount_LoadsOnlyClientRules() // #541
    {
        // Personal Microsoft (Graph) accounts don't get MailboxSettings.ReadWrite, so server rules
        // aren't possible — the rules window must not offer them (it would 403 into a meaningless
        // "ask your administrator" for a mailbox with no admin). They use client rules only.
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")] };
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, server, [PersonalGraph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(vm.AccountSupportsServerRules);   // personal Graph → no server rules, despite Graph backend
        Assert.Single(vm.Rules);                       // the server rule is NOT loaded
        Assert.Equal(RuleRunsWhere.Client, vm.Rules[0].RunsWhere);
    }

    [Fact]
    public async Task Refresh_UndetectedPersonalGraphAccount_CaughtByDomainGuess_LoadsOnlyClientRules() // #541
    {
        // The tenant flag hasn't been detected yet (null), but the address is a consumer domain, so the
        // domain-guess fallback (same as scope selection) resolves it as personal → still no server rules.
        var a = Guid.NewGuid();
        var acct = new AccountModel { Id = a, BackendKind = BackendKind.MicrosoftGraph, Username = "me@outlook.com", AccountName = "Undetected" };
        var server = new FakeServerRules { Stored = [Server("S1")] };
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, server, [acct], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(vm.AccountSupportsServerRules);
        Assert.Single(vm.Rules);
    }

    [Fact]
    public async Task NewRule_NoServerService_SavesClient_NoNotice_NoNullRef() // #550
    {
        // The VM can be built with no server-rule service (serverRules: null) — a defensive path the
        // _serverRules != null guards exist for. Exercise a full new-rule save through it: it must persist
        // a client rule, treat the account as client-only (no server rules, no save announcement — the
        // status line covers it), and never touch the absent server service.
        var a = Guid.NewGuid();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Graph(a)], preferredAccountId: a);
        var announcements = new List<string>();
        vm.AnnouncementRequested += (t, _) => announcements.Add(t);

        Assert.False(vm.AccountSupportsServerRules);   // no service → client-only even for a Graph account
        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "File it"; editor.UseSubjectContains = true; editor.SubjectContains = "later"; editor.MarkAsUnread = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Single(client.LoadedRules);
        Assert.Equal(RuleRunsWhere.Client, vm.Rules[0].RunsWhere);
        Assert.DoesNotContain(announcements, t => t.Contains("Saving as a client-side rule"));
    }

    [Fact]
    public async Task Refresh_NoServerService_LoadsOnlyClientRules_EvenForGraphAccount()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Graph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(vm.AccountSupportsServerRules);
        Assert.Single(vm.Rules);
        Assert.Equal(RuleRunsWhere.Client, vm.Rules[0].RunsWhere);
    }

    // ── Shared server-rules predicate (#550) ────────────────────────────────
    // SupportsServerRules is the one named per-account capability test; AccountSupportsServerRules is it
    // plus a live server-rule service. Pinning that they agree keeps the two from drifting apart again.

    [Fact]
    public void SupportsServerRules_WorkGraph_True()
        => Assert.True(UnifiedRulesViewModel.SupportsServerRules(Graph(Guid.NewGuid())));

    [Fact]
    public void SupportsServerRules_PersonalGraph_False() // #541/#550: personal Graph has no MailboxSettings.ReadWrite
        => Assert.False(UnifiedRulesViewModel.SupportsServerRules(PersonalGraph(Guid.NewGuid())));

    [Fact]
    public void SupportsServerRules_UndetectedPersonalGraph_CaughtByDomainGuess_False()
        => Assert.False(UnifiedRulesViewModel.SupportsServerRules(
            new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.MicrosoftGraph, Username = "me@outlook.com", AccountName = "Undetected" }));

    [Fact]
    public void SupportsServerRules_Imap_False()
        => Assert.False(UnifiedRulesViewModel.SupportsServerRules(Imap(Guid.NewGuid())));

    [Theory]
    [InlineData("work")]      // work/school Graph
    [InlineData("personal")]  // personal Graph
    [InlineData("imap")]      // IMAP
    public async Task SupportsServerRules_AgreesWith_AccountSupportsServerRules(string kind)
    {
        // The whole point of #550: the standalone capability predicate and the VM's own gate must
        // return the same answer for the same account, or which server-rule features the window offers
        // disagrees with whether it should.
        var a = Guid.NewGuid();
        var acct = kind switch { "work" => Graph(a), "personal" => PersonalGraph(a), _ => Imap(a) };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [acct], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(vm.AccountSupportsServerRules, UnifiedRulesViewModel.SupportsServerRules(acct));
    }

    // ── New-rule classification & routing (spec §20.3) ──────────────────────

    [Fact]
    public async Task NewRule_ServerRepresentable_OnGraph_RoutesToServer()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Move digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest"; editor.Delete = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("create", server.Calls);
        Assert.Empty(client.LoadedRules);
        Assert.Single(vm.Rules);
        Assert.Equal(RuleRunsWhere.Server, vm.Rules[0].RunsWhere);
    }

    [Fact]
    public async Task NewRule_MarkAsUnread_OnGraph_RoutesToClient_AndAnnounces() // #550
    {
        // On a server-capable (work/school Graph) account, a rule that uses a client-only action falls
        // back to a client rule — a surprise the status line (which says the account supports server
        // rules) doesn't cover, so the user is told, via a non-blocking Result announcement (no modal).
        var a = Guid.NewGuid();
        var server = new FakeServerRules();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);
        var announcements = new List<(string Text, AnnouncementCategory Category)>();
        vm.AnnouncementRequested += (t, c) => announcements.Add((t, c));

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Keep unread"; editor.UseSubjectContains = true; editor.SubjectContains = "later"; editor.MarkAsUnread = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.DoesNotContain("create", server.Calls);      // not a server rule
        Assert.Single(client.LoadedRules);                  // persisted as a client rule
        Assert.Equal(a, client.LoadedRules[0].AccountId);
        var notice = announcements.LastOrDefault(x => x.Text.Contains("client-side rule"));
        Assert.Equal(AnnouncementCategory.Result, notice.Category);
        Assert.Equal("Saving as a client-side rule.", notice.Text);
        Assert.Single(vm.Rules);
        Assert.Equal(RuleRunsWhere.Client, vm.Rules[0].RunsWhere);
    }

    [Fact]
    public async Task NewRule_OnClientOnlyAccount_RoutesToClient_WithoutSavedNotice() // #550
    {
        // On an IMAP (client-only) account every rule is a client-side rule and the status line already
        // says so, so a per-save "saved as a client-side rule" notice would be chatter — it must not fire.
        var a = Guid.NewGuid();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        var announcements = new List<string>();
        vm.AnnouncementRequested += (t, _) => announcements.Add(t);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "File it"; editor.UseSubjectContains = true; editor.SubjectContains = "later"; editor.MarkAsUnread = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Single(client.LoadedRules);                  // persisted as a client rule
        Assert.Equal(RuleRunsWhere.Client, vm.Rules[0].RunsWhere);
        Assert.DoesNotContain(announcements, t => t.Contains("Saving as a client-side rule"));
    }

    [Fact]
    public async Task EditorMessages_AreTheEditorWindowsToAnnounce_NotPassedOnByTheRulesManager() // #701
    {
        // The editor window announces what its view model raises. The Rules Manager passed the same messages on,
        // so its window, behind the editor, said each one a second time. Anchored on the editor having raised them,
        // so the empty list can't just mean nothing was said at all. Covers both ways the editor opens.
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        var fromEditors = new List<string>();
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => { editor = e; e.AnnouncementRequested += (t, _) => fromEditors.Add(t); };
        await vm.RefreshCommand.ExecuteAsync(null);
        var fromManager = new List<string>();
        vm.AnnouncementRequested += (t, _) => fromManager.Add(t);

        vm.NewRuleCommand.Execute(null);                 // a new rule with no name: refused
        await editor!.SaveCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();
        vm.EditRuleCommand.Execute(null);                // an existing rule emptied of its name: refused
        editor!.Name = "";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, fromEditors.Count);
        Assert.Empty(fromManager);
    }

    [Fact]
    public async Task NewRule_DeleteWithNoCondition_IsNotSaved_OnAnImapAccount() // #550
    {
        // The accounts #550 moved onto this editor had this guard in the window they came from. Pinned
        // end to end on their path: typing a name, ticking Delete and saving must reach no rule store,
        // because a rule that tests nothing deletes every message it is shown.
        var a = Guid.NewGuid();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Clean up"; editor.Delete = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Empty(client.LoadedRules);
        Assert.Empty(vm.Rules);
        Assert.Equal(ServerRuleEditorViewModel.NoConditionError, editor.ActionsError);
    }

    [Fact]
    public async Task NewRule_DeleteWithNoCondition_IsNotSaved_AsAServerRuleEither()
    {
        // Exchange applies a condition-less rule to every message too, so the guard covers the rule
        // that would have gone to the server.
        var a = Guid.NewGuid();
        var server = new FakeServerRules();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Clean up"; editor.Delete = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Empty(server.Stored);
        Assert.Empty(client.LoadedRules);
        Assert.Equal(ServerRuleEditorViewModel.NoConditionError, editor.ActionsError);
    }

    [Fact]
    public async Task NewRule_ConflictingMix_BlocksSave()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);

        var editor = await OpenNewEditorAsync(vm);
        var closed = false;
        editor.CloseRequested += () => closed = true;
        editor.Name = "Impossible";
        editor.MarkAsUnread = true;   // client-only action
        editor.SelectedImportance = ServerRuleEditorViewModel.ImportanceOptions.First(o => o.Value == "high"); // server-only condition
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.False(closed);                       // editor stays open on conflict
        Assert.False(string.IsNullOrEmpty(editor.SaveError));
        Assert.DoesNotContain("create", server.Calls);
        Assert.Empty(client.LoadedRules);
    }

    [Fact]
    public async Task EditClientRule_UpdatesInPlace_PreservingId()
    {
        var a = Guid.NewGuid();
        var original = Client("C1", a);
        var client = new StubRuleService { LoadedRules = [original] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);

        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        vm.SelectedRule = vm.Rules.Single();
        vm.EditRuleCommand.Execute(null);
        editor!.Name = "C1 renamed";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Single(client.LoadedRules);
        Assert.Equal("C1 renamed", client.LoadedRules[0].Name);
        Assert.Equal(original.Id, client.LoadedRules[0].Id);   // same rule, not a new one
    }

    // ── A new rule belongs to the account its editor opened on (#683) ───────────
    // The editor is modeless, so the Account list stays usable while it is open. Classifying by whatever
    // the list shows at save time saved a rule to one account as the other account's kind.

    [Fact]
    public async Task NewRule_OpenedOnAClientOnlyAccount_StaysClientSide_AfterSwitchingToAServerOne() // #683
    {
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var server = new FakeServerRules();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, server, [Imap(home), Graph(work)], preferredAccountId: home);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest"; editor.Delete = true;
        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == work);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.DoesNotContain("create", server.Calls);                     // never created on Graph for Home
        Assert.Equal(home, Assert.Single(client.LoadedRules).AccountId);   // a client rule, on Home
        Assert.Equal(home, vm.SelectedAccount!.Id);                        // the list went back to Home …
        Assert.Equal("Digests", vm.SelectedRule?.Name);                    // … and selected the new rule
        // The list moved without the user choosing it, and nothing else says where the rule went.
        Assert.StartsWith("Rule saved to Home. ", vm.StatusText, StringComparison.Ordinal);

        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Rule saved", vm.StatusText, StringComparison.Ordinal);   // said once, not on every reload
    }

    [Fact]
    public async Task SavingOnTheListedAccount_AddsNothingToTheStatusLine() // #683
    {
        // Only a save that moved the Account list says where the rule went; otherwise the user is already there.
        var home = Guid.NewGuid();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(home), Graph(Guid.NewGuid())], preferredAccountId: home);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest"; editor.MarkAsRead = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Digests", vm.SelectedRule?.Name);
        Assert.DoesNotContain("Rule saved", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NewRule_OpenedOnAServerAccount_StaysServerSide_AfterSwitchingToAClientOnlyOne() // #683
    {
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var server = new FakeServerRules();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, server, [Imap(home), Graph(work)], preferredAccountId: work);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest"; editor.Delete = true;
        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == home);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Contains("create", server.Calls);   // a server rule on Work, as it would have been
        Assert.Empty(client.LoadedRules);
        Assert.Equal(work, vm.SelectedAccount!.Id);          // the list went back to Work …
        Assert.Equal("Digests", vm.SelectedRule?.Name);      // … and selected the new rule
    }

    [Fact]
    public async Task NewServerRule_AfterAnAccountSwitch_GoesAfterItsOwnAccountsRules() // #683
    {
        // The position came from the rows on screen, which after a switch are the other account's: a rule for
        // a mailbox with two server rules was created first in its order, ahead of rules that stop processing.
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var s1 = Server("S1"); s1.Sequence = 1;
        var s2 = Server("S2"); s2.Sequence = 2;
        var server = new FakeServerRules { Stored = [s1, s2] };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Imap(home), Graph(work)], preferredAccountId: work);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest"; editor.Delete = true;
        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == home);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(3, server.Stored.Single(r => r.DisplayName == "Digests").Sequence);
    }

    [Fact]
    public async Task ARuleEditedWhileTheNextAccountLoads_StaysOnTheAccountItWasListedUnder() // #683
    {
        // Choosing another account leaves the last one's rules listed until the new ones arrive, which for a
        // Microsoft 365 account waits on the server. An edit made in that moment was saved to the new account.
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("H1", home)] };
        var server = new FakeServerRules();
        var vm = new UnifiedRulesViewModel(client, server, [Imap(home), Graph(work)], preferredAccountId: home);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        vm.SelectedRule = vm.Rules.Single();
        server.PendingList = new TaskCompletionSource<IReadOnlyList<ServerRuleModel>>();
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;

        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == work);   // Work's rules are still loading
        Assert.Equal("H1", vm.SelectedRule?.Name);                           // Home's rule is still listed
        vm.EditRuleCommand.Execute(null);
        editor!.Name = "H1 renamed";
        // Let Work's load finish before awaiting the save, and only for so long: a save that waited on that
        // load would otherwise hang the run instead of failing.
        var save = editor.SaveCommand.ExecuteAsync(null);
        server.PendingList.SetResult([]);
        await save.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(home, editor.AccountId);                               // the folder picker's account
        var saved = Assert.Single(client.LoadedRules);
        Assert.Equal("H1 renamed", saved.Name);
        Assert.Equal(home, saved.AccountId);                                // still Home's rule
    }

    [Fact]
    public void TheEditorsFolderPicker_UsesTheAccountTheEditorOpenedOn() // #683
    {
        // Folder targets chosen after an account switch came from the other mailbox.
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "QuickMail", "Views")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var code = File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "QuickMail", "Views", "UnifiedRulesWindow.xaml.cs"));

        Assert.Contains("var accountId = editorVm.AccountId ?? _vm.SelectedAccount?.Id;", code, StringComparison.Ordinal);
        Assert.Contains("_cachedFolders, () => accountId, _folderCreation", code, StringComparison.Ordinal);
    }

    // ── Editing keeps a server rule a server rule (#684) ─────────────────────────

    private static async Task<(UnifiedRulesViewModel Vm, FakeServerRules Server, ServerRuleEditorViewModel Editor)>
        EditTheServerRuleAsync()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")] };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        vm.SelectedRule = vm.Rules.Single();
        vm.EditRuleCommand.Execute(null);
        return (vm, server, editor!);
    }

    [Fact]
    public async Task EditServerRule_TickingMarkAsUnread_IsRefused_NotSilentlyDropped() // #684
    {
        // The server has no "mark as unread", so sending the rule dropped the tick and closed the editor as
        // if it had saved. Refuse, and say what to remove.
        var (_, server, editor) = await EditTheServerRuleAsync();
        var closed = false;
        editor.CloseRequested += () => closed = true;

        editor.MarkAsRead = false;
        editor.MarkAsUnread = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.False(closed);
        Assert.Equal("Mark as unread only works in a client-side rule, and this rule runs on the server. Remove it to save.",
                     editor.SaveError);
        Assert.DoesNotContain("update", server.Calls);
    }

    [Fact]
    public async Task EditServerRule_WithoutClientOnlyActions_StillSaves() // #684
    {
        var (_, server, editor) = await EditTheServerRuleAsync();
        var closed = false;
        editor.CloseRequested += () => closed = true;

        editor.Name = "S1 renamed";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.Contains("update", server.Calls);
        Assert.Equal("S1 renamed", Assert.Single(server.Stored).DisplayName);
    }

    [Fact]
    public void MarkAsUnread_IsTurnedOff_OnlyWhileEditingAServerRule() // #684
    {
        // A server-side rule can't mark mail unread, so the box can't be ticked there. A new rule keeps it
        // (ticking it makes the rule client-side), and so does a client-side rule.
        Assert.False(ServerRuleEditorViewModel.ForEdit(Server("S1")).CanMarkAsUnread);
        Assert.True(ServerRuleEditorViewModel.ForNew().CanMarkAsUnread);
        Assert.True(ServerRuleEditorViewModel.ForEditClient(Client("C1", Guid.NewGuid())).CanMarkAsUnread);

        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "QuickMail", "Views")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var xaml = XamlSource.ReadAllText(System.IO.Path.Combine(dir!.FullName, "QuickMail", "Views", "ServerRuleEditorWindow.xaml"));
        Assert.Matches(@"Content=""Mark as unread \(client-side only\)""[^>]*IsEnabled=""\{Binding CanMarkAsUnread\}""", xaml);
    }

    // ── Failure paths (review: writes must not announce success on failure; a load failure must
    //    survive to the status line; create must re-select the new rule) ──────────────────────

    [Fact]
    public async Task NewRule_ServerCreate_SelectsTheNewRule()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Move digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest"; editor.Delete = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(vm.SelectedRule);                                 // not stranded after create
        Assert.Equal(RuleRunsWhere.Server, vm.SelectedRule!.RunsWhere);
        Assert.Equal("Move digests", vm.SelectedRule.Name);
    }

    [Fact]
    public async Task ToggleEnabled_ServerFails_AnnouncesTheError_NotSuccess()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")], ThrowOnSetEnabled = new Exception("boom") };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();
        string? announced = null;
        vm.AnnouncementRequested += (t, _) => announced = t;

        await vm.ToggleEnabledCommand.ExecuteAsync(null);

        Assert.Equal("boom", announced);            // the failure, not "Rule disabled."
    }

    [Fact]
    public async Task DeleteRule_ServerFails_AnnouncesTheError_AndKeepsTheRule()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")], ThrowOnDelete = new Exception("nope") };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);
        vm.ConfirmDeleteRequested += (_, _) => true;
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();
        string? announced = null;
        vm.AnnouncementRequested += (t, _) => announced = t;

        await vm.DeleteRuleCommand.ExecuteAsync(null);

        Assert.Equal("nope", announced);            // not "Rule deleted."
        Assert.Single(vm.Rules);                    // rule stays — the reload is skipped on failure
    }

    // ── Client-side writes that can't be made (#700) ─────────────────────────
    // Each one was a load-change-save with nothing caught: an unreadable file read as empty and was saved over,
    // and a failed write escaped the command.

    private const string UnreadableSaveError =
        @"Couldn't save client-side rules: rules.json in C:\Profile is damaged and can't be read. The file has been left as it is.";

    [Fact]
    public async Task NewClientRule_WhenTheWriteIsDenied_IsRefusedWithTheReason()
    {
        // Windows reports a write over a file another program holds open as access denied, not IOException;
        // the refusal must cover it too, or the exception escapes the command and the editor shows nothing.
        var a = Guid.NewGuid();
        var client = new StubRuleService { ThrowOnSave = new UnauthorizedAccessException("Access to the path is denied.") };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        var editor = await OpenNewEditorAsync(vm);
        var closed = false;
        editor.CloseRequested += () => closed = true;

        editor.Name = "File it"; editor.UseSubjectContains = true; editor.SubjectContains = "later"; editor.MarkAsRead = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.False(closed);
        Assert.Equal("Couldn't save client-side rules: Access to the path is denied.", editor.SaveError);
    }

    [Fact]
    public async Task NewClientRule_WhenTheRulesFileCantBeRead_IsRefused_AndSavesNothing()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { ThrowOnLoad = RulesFileUnreadableException.For(@"C:\Profile\rules.json", new JsonException()) };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        var editor = await OpenNewEditorAsync(vm);
        var closed = false;
        editor.CloseRequested += () => closed = true;

        editor.Name = "File it"; editor.UseSubjectContains = true; editor.SubjectContains = "later"; editor.MarkAsRead = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(0, client.SaveCount);
        Assert.False(closed);                                 // the form and what was typed stay put
        Assert.Equal(UnreadableSaveError, editor.SaveError);
        Assert.Equal(UnreadableSaveError, vm.StatusText);     // for anyone who doesn't hear results
    }

    [Fact]
    public async Task EditedClientRule_WhenTheSaveFails_KeepsTheEditorOpenWithTheError()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();
        vm.EditRuleCommand.Execute(null);
        var closed = false;
        editor!.CloseRequested += () => closed = true;
        client.ThrowOnSave = new IOException("disk full");

        editor.Name = "Renamed";
        await editor.SaveCommand.ExecuteAsync(null);

        // What the file holds afterwards is RuleService's to guarantee (it re-reads after a failed write), and is
        // pinned in RuleServiceTests; this stub hands back one list, so it would only show the in-place change.
        Assert.False(closed);
        Assert.Equal("Couldn't save client-side rules: disk full.", editor.SaveError);
    }

    [Fact]
    public async Task ToggleEnabled_ClientSaveFails_ReportsTheError_NotSuccess()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();
        string? announced = null;
        vm.AnnouncementRequested += (t, _) => announced = t;
        client.ThrowOnSave = new IOException("disk full");

        var before = vm.Rules.Single().IsEnabled;

        await vm.ToggleEnabledCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't save client-side rules: disk full.", announced);   // not "Rule disabled."
        Assert.Equal(announced, vm.StatusText);
        // The row shares the rule object the failed change flipped. Left flipped, the row reads the state that was
        // never saved, and a second press "retries" in the opposite direction.
        Assert.Equal(before, vm.Rules.Single().IsEnabled);
    }

    [Fact]
    public async Task DeleteRule_ClientSaveFails_ReportsTheError_AndKeepsTheRule()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        vm.ConfirmDeleteRequested += (_, _) => true;
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();
        string? announced = null;
        vm.AnnouncementRequested += (t, _) => announced = t;
        client.ThrowOnSave = new IOException("disk full");

        await vm.DeleteRuleCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't save client-side rules: disk full.", announced);   // not "Rule deleted."
        Assert.Equal(announced, vm.StatusText);
        Assert.Single(vm.Rules);
    }

    [Fact]
    public async Task Refresh_ServerListFails_StatusReportsFailure_NotNoRules()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { ThrowOnList = new Exception("Graph unreachable") };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Contains("Couldn't load server-side rules", vm.StatusText);   // the evidence survives …
        Assert.Contains("Graph unreachable", vm.StatusText);
        Assert.DoesNotContain("No rules yet", vm.StatusText);              // … not overwritten by BuildStatus
    }

    // ── The account's rule mode lives in the status line, and is not spoken ────
    // An empty rule list can't imply whether the account runs rules on the server or only on the
    // client, so the status line says it outright. It used to be a spoken Hint on every
    // account-context load, which meant arrowing through the account picker spoke a sentence per
    // account it passed through (#550). The status line is an F6 stop, read on demand.

    [Fact]
    public void NoRulesStatus_DistinguishesServerCapableFromClientOnly()
    {
        var both = UnifiedRulesViewModel.NoRulesStatus(supportsServerRules: true);
        Assert.Contains("server-side", both);
        Assert.Contains("client-side", both);

        var clientOnly = UnifiedRulesViewModel.NoRulesStatus(supportsServerRules: false);
        Assert.Contains("client-side", clientOnly);
        Assert.DoesNotContain("server-side", clientOnly);   // must not imply a capability it hasn't got
    }

    [Fact]
    public async Task Refresh_WorkSchoolGraph_WithNoRules_StatusStatesBothModes()
    {
        var a = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [Graph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Empty(vm.Rules);
        Assert.Equal(UnifiedRulesViewModel.NoRulesStatus(true), vm.StatusText);
    }

    [Fact]
    public async Task Refresh_PersonalGraph_WithNoRules_StatusStatesClientOnly()
    {
        var a = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [PersonalGraph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(UnifiedRulesViewModel.NoRulesStatus(false), vm.StatusText);   // personal → client-only
    }

    [Fact]
    public async Task SwitchingAccount_MovesTheStatusLineToTheNewAccountsMode()
    {
        var work = Guid.NewGuid();
        var personal = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(),
            [Graph(work), PersonalGraph(personal)], preferredAccountId: work);
        await vm.RefreshCommand.ExecuteAsync(null);          // initial: work (server-capable)
        Assert.Equal(UnifiedRulesViewModel.NoRulesStatus(true), vm.StatusText);

        // Selecting a new account must itself re-run the load — no manual refresh. The client-only load
        // path is synchronous, so it has completed by the time the setter returns; this pins the
        // auto-refresh-on-switch wiring that the status line depends on.
        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == personal);

        Assert.Equal(UnifiedRulesViewModel.NoRulesStatus(false), vm.StatusText);
    }

    [Fact]
    public async Task MovingThroughTheAccountPicker_SaysEachAccountsRuleCount_NotItsMode()   // #550, #734
    {
        // Arrowing down the account list changes the selection once per account, and each change
        // reloads. Each account now says how many rules it has (#734), as a Status announcement. It must
        // not say the mode: passing a client-only account on the way to a server-capable one produced
        // "supports only client-side" then "supports both" — two correct announcements that read as one
        // wrong one (#550). The mode stays on the status line.
        var work = Guid.NewGuid();
        var personal = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", personal), Client("C2", personal)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(),
            [Graph(work), PersonalGraph(personal)], preferredAccountId: work);
        await vm.RefreshCommand.ExecuteAsync(null);
        var announces = new List<(string Text, AnnouncementCategory Category)>();
        vm.AnnouncementRequested += (t, c) => announces.Add((t, c));

        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == personal);
        // Anchor on the FIRST switch, where the expected status differs from the one the initial refresh
        // left behind. OnSelectedAccountChanged is fire-and-forget, so asserting the work account's own
        // status after switching away and back proves nothing — deleting the auto-refresh wiring outright
        // would leave that same value in place and pass. This value can only be here if the switch ran.
        Assert.StartsWith("2 rules. ", vm.StatusText, StringComparison.Ordinal);

        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == work);
        Assert.Equal(UnifiedRulesViewModel.NoRulesStatus(true), vm.StatusText);

        Assert.Equal(
            [("2 rules.", AnnouncementCategory.Status), ("No rules yet.", AnnouncementCategory.Status)],
            announces);
    }

    [Fact]
    public async Task ASaveReturningToItsAccount_DoesNotAlsoSayTheCount()   // #734
    {
        // The list moving back to a saved rule's account is the save's doing, not the user arrowing; the
        // count is for the user moving the list, and the status line already says where the rule went.
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(),
            [Imap(home), Graph(work)], preferredAccountId: home);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest"; editor.Delete = true;
        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == work);
        var announces = new List<(string Text, AnnouncementCategory Category)>();
        vm.AnnouncementRequested += (t, c) => announces.Add((t, c));
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(home, vm.SelectedAccount!.Id);
        Assert.DoesNotContain(announces, a => a.Text == "1 rule.");
    }

    [Fact]
    public async Task LoadFailureWithNoRules_StillStatesTheMode()
    {
        // Nothing loaded means nothing to count, so without the mode clause a failed load on a
        // client-only account and one on a server-capable account read identically — and no other
        // surface in the window tells them apart.
        var a = Guid.NewGuid();
        var server = new FakeServerRules { ThrowOnList = new Exception("Graph unreachable") };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        // The WHOLE line, not two Contains: the defect this replaced was a missing full stop between
        // the failure and the clause, which every substring assertion passed straight over.
        // The client half loaded and is empty, and says so (#679): otherwise nothing tells that apart from
        // a client half that was never read.
        Assert.Equal("Couldn't load server-side rules: Graph unreachable. No client-side rules. " + UnifiedRulesViewModel.ModeClause(true),
                     vm.StatusText);
    }

    [Fact]
    public void FailureText_IsPunctuatedBeforeTheClauseIsAppended()
    {
        // Exception messages rarely end in a full stop, so appending a sentence to one produced
        // "…Graph unreachable It supports…" — one run-on with no break to read. Terminated() adds the
        // stop; a message that already has one must not gain a second.
        Assert.Equal("Ends already. " + UnifiedRulesViewModel.ModeClause(false),
                     UnifiedRulesViewModel.BuildStatus([], ["Ends already."], supportsServerRules: false));
        Assert.Equal("No full stop. " + UnifiedRulesViewModel.ModeClause(false),
                     UnifiedRulesViewModel.BuildStatus([], ["No full stop"], supportsServerRules: false));
        // Two failures: each is a sentence of its own, not one run-on with the next.
        Assert.Equal("First. Second. " + UnifiedRulesViewModel.ModeClause(true),
                     UnifiedRulesViewModel.BuildStatus([], ["First", "Second."], supportsServerRules: true));
    }

    [Fact]
    public async Task AFailedServerLoad_CountsOnlyTheClientRulesThatLoaded() // #679
    {
        // "0 on server" straight after "Couldn't load server-side rules" reads as "this account has none" — the
        // misreading the failure text is there to prevent.
        var a = Guid.NewGuid();
        var server = new FakeServerRules { ThrowOnList = new Exception("Graph unreachable") };
        var client = new StubRuleService { LoadedRules = [Client("C1", a), Client("C2", a)] };
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Couldn't load server-side rules: Graph unreachable. 2 client-side rules. " + UnifiedRulesViewModel.ModeClause(true),
                     vm.StatusText);
    }

    [Fact]
    public void AFailedClientLoad_CountsOnlyTheServerRulesThatLoaded() // #679
    {
        var rows = new List<UnifiedRuleRow> { UnifiedRuleRow.ForServer(Server("S1"), false) };

        Assert.Equal("Couldn't load client-side rules: disk full. 1 server-side rule. " + UnifiedRulesViewModel.ModeClause(true),
                     UnifiedRulesViewModel.BuildStatus(rows, ["Couldn't load client-side rules: disk full"],
                         supportsServerRules: true, clientLoadFailed: true));
    }

    [Fact]
    public void FailedLoads_CountAHalfOnlyWhenItAloneFailed_OnAnAccountWithBoth() // #679
    {
        // Both halves failed: nothing loaded, so nothing is counted. Counting a "loaded" half here would put
        // "No client-side rules." straight after "Couldn't load client-side rules".
        Assert.Equal("Couldn't load server-side rules: E1. Couldn't load client-side rules: E2. " + UnifiedRulesViewModel.ModeClause(true),
                     UnifiedRulesViewModel.BuildStatus([], ["Couldn't load server-side rules: E1", "Couldn't load client-side rules: E2"],
                         supportsServerRules: true, serverLoadFailed: true, clientLoadFailed: true));
        // A client-only account has no server half, so a failed client load has no other half to count, and
        // must not report "No server-side rules." for rules it never tried to load.
        Assert.Equal("Couldn't load client-side rules: E. " + UnifiedRulesViewModel.ModeClause(false),
                     UnifiedRulesViewModel.BuildStatus([], ["Couldn't load client-side rules: E"],
                         supportsServerRules: false, clientLoadFailed: true));
    }

    [Fact]
    public async Task AFailedClientLoad_IsFlaggedByTheRefresh() // #679
    {
        // Through a real load, so dropping the flag in RefreshCoreAsync is caught, not only BuildStatus.
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")] };
        var client = new StubRuleService { ThrowOnLoad = new Exception("disk full") };
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Couldn't load client-side rules: disk full. 1 server-side rule. " + UnifiedRulesViewModel.ModeClause(true),
                     vm.StatusText);
    }

    [Fact]
    public async Task EveryStatusLine_SaysWhatKindsTheAccountCanHold()
    {
        // The guide promises this unconditionally, and the mode used to be spoken on every load. All four
        // cells of (account kind x has rules), because an earlier pass covered three and the missing one —
        // server-capable WITH rules — was the only one where the capability was merely implied, by the
        // presence of "0 on server". Asserting the whole clause, not a substring of it, so a reworded
        // clause cannot half-satisfy this.
        var work = Guid.NewGuid();
        var personal = Guid.NewGuid();

        // Server-capable and client-only, no rules.
        var empty = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(),
            [Graph(work), PersonalGraph(personal)], preferredAccountId: work);
        await empty.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Contains(UnifiedRulesViewModel.ModeClause(true), empty.StatusText);
        empty.SelectedAccount = empty.AccountOptions.First(o => o.Id == personal);
        Assert.Contains(UnifiedRulesViewModel.ModeClause(false), empty.StatusText);

        // Client-only, WITH rules.
        var clientRules = new UnifiedRulesViewModel(
            new StubRuleService { LoadedRules = [Client("C1", personal)] }, new FakeServerRules(),
            [PersonalGraph(personal)], preferredAccountId: personal);
        await clientRules.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Contains(UnifiedRulesViewModel.ModeClause(false), clientRules.StatusText);

        // Server-capable, WITH rules — and specifically with NO server rule among them, the shape where
        // the count alone reads as though server rules were not available here.
        var serverCapable = new UnifiedRulesViewModel(
            new StubRuleService { LoadedRules = [Client("C1", work)] }, new FakeServerRules(),
            [Graph(work)], preferredAccountId: work);
        await serverCapable.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Contains("0 on server", serverCapable.StatusText);
        Assert.Contains(UnifiedRulesViewModel.ModeClause(true), serverCapable.StatusText);
    }

    [Fact]
    public async Task WriteReload_StaysSilentAboutTheMode()
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")] };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedRule = vm.Rules.Single();
        var announces = new List<string>();
        vm.AnnouncementRequested += (t, _) => announces.Add(t);

        await vm.ToggleEnabledCommand.ExecuteAsync(null);   // a write → reload, but the account is unchanged

        // Assert the exact set: probing for a word like "supports" would let any reworded mode
        // announcement straight through, and the point is that the reload announces the WRITE and
        // nothing else.
        Assert.Equal(["Rule disabled."], announces);
    }

    // ── Prefill-from-message (Ctrl+Shift+T) and Run-on-Existing in the unified window ──────────

    [Fact]
    public async Task NewRuleFromTemplate_PrefillsFromMessage_AndScopesToItsAccount()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [Graph(a), Graph(b)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);

        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        vm.NewRuleFromTemplate(new MailRule
        {
            Name = "Rule for x@y.com", FromContains = "x@y.com", SubjectContains = "Invoice", AccountId = b,
        });

        Assert.Equal(b, vm.SelectedAccount?.Id);            // switched to the message's account
        Assert.NotNull(editor);
        Assert.True(editor!.IsNew);                         // a NEW rule, not an edit
        Assert.Equal("Rule for x@y.com", editor.Name);      // prefilled from the message
        Assert.Equal("x@y.com", editor.FromAddresses);
        Assert.Equal("Invoice", editor.SubjectContains);
    }

    [Fact]
    public async Task RunOnExisting_InvokesOwner_ScopedToSelectedAccount_AndAnnouncesTheCount()
    {
        var a = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [Graph(a)]);
        Guid? scope = Guid.Empty;
        vm.RunOnExistingRequested += id =>
        {
            scope = id;
            return Task.FromResult(new ExistingMailRunReport(10, [new ExistingMailRuleResult("Receipts", 3, 0)], []));
        };
        (string Text, AnnouncementCategory Cat)? announced = null;
        vm.AnnouncementRequested += (t, c) => announced = (t, c);

        await vm.RunOnExistingCommand.ExecuteAsync(null);

        Assert.Equal(a, scope);   // #493: runs only the account in the picker, not all accounts
        const string expected = "Ran the Receipts rule on 10 stored Inbox messages for the Work account. It moved 3 messages.";
        Assert.Equal(expected, announced?.Text);
        Assert.Equal(AnnouncementCategory.Result, announced?.Cat);
        Assert.Equal(expected, vm.StatusText);   // visible too, for announcements-off users
    }

    // ── Run on Existing and Test messages (#949) ─────────

    /// <summary>Runs <paramref name="body"/> with en-US as the current culture, so grouped numbers read "1,886".</summary>
    private static void InEnglish(Action body)
    {
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        try { body(); }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }

    private static ExistingMailRunReport Report(int inspected, params ExistingMailRuleResult[] rules) => new(inspected, rules, []);

    [Fact]
    public void DescribeRunOnExisting_SeveralRules_ListsEachThatActed_WithTheTotal() => InEnglish(() =>
        Assert.Equal(
            "Ran 4 rules on 2,900 stored Inbox messages for the XS4All account. They moved 1,936 messages and deleted 6: "
            + "techtalk moved 1,886; Newsletters moved 50; Spam deleted 6.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the XS4All account", Report(2900,
                new("techtalk", 1886, 0), new("Newsletters", 50, 0), new("Idle", 0, 0), new("Spam", 0, 6)))));

    [Fact]
    public void DescribeRunOnExisting_SeveralRules_OnlyOneActed_NamesIt() => InEnglish(() =>
        Assert.Equal(
            "Ran 2 rules on 2,900 stored Inbox messages for the XS4All account. One of them, techtalk, moved 1,886 messages.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the XS4All account", Report(2900, new("techtalk", 1886, 0), new("Idle", 0, 0)))));

    [Fact]
    public void DescribeRunOnExisting_SeveralRules_NoneActed() => InEnglish(() =>
        Assert.Equal(
            "Ran 3 rules on 1,200 stored Inbox messages for the Work account. None of them moved or deleted any messages.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(1200, new("A", 0, 0), new("B", 0, 0), new("C", 0, 0)))));

    [Fact]
    public void DescribeRunOnExisting_OneRule_NoMatches() => InEnglish(() =>
        Assert.Equal(
            "Ran the Receipts rule on 1 stored Inbox message for the Work account. It didn't move or delete any of them.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(1, new ExistingMailRuleResult("Receipts", 0, 0)))));

    [Fact]
    public void DescribeRunOnExisting_OneRule_MovedAndDeleted_AndANameEndingInRule() => InEnglish(() =>
        Assert.Equal(
            "Ran the Spam rule on 5,000 stored Inbox messages for the Work account. It moved 1 message and deleted 1,200.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(5000, new ExistingMailRuleResult("Spam rule", 1, 1200)))));

    [Fact]
    public void DescribeRunOnExisting_ManyRulesActed_SumsUpTheRest()
    {
        var rules = Enumerable.Range(1, UnifiedRulesViewModel.MaxRulesNamedInRunReport + 2)
            .Select(i => new ExistingMailRuleResult($"R{i}", i, 0)).ToArray();
        InEnglish(() =>
            Assert.Equal(
                "Ran 7 rules on 100 stored Inbox messages for the Work account. They moved 28 messages: "
                + "“R1” moved 1; “R2” moved 2; “R3” moved 3; “R4” moved 4; "
                + "“R5” moved 5; 2 other rules moved 13.",
                UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(100, rules))));
    }

    /// <summary>
    /// A rule name that could be read as part of the report is quoted; a plain one is not (#949 review). The report
    /// follows each name with a verb and a count and joins them with semicolons, so "Top 10 moved 5; Lists; work
    /// moved 3" no longer says which words are names.
    /// </summary>
    [Fact]
    public void DescribeRunOnExisting_QuotesOnlyNamesThatCouldBlurIntoTheReport() => InEnglish(() =>
    {
        Assert.Equal(
            "Ran 4 rules on 900 stored Inbox messages for the Work account. They moved 11 messages: "
            + "“Top 10” moved 5; “Lists; work” moved 3; “Mail I moved” moved 2; Newsletters moved 1.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(900,
                new("Top 10", 5, 0), new("Lists; work", 3, 0), new("Mail I moved", 2, 0), new("Newsletters", 1, 0))));

        // The single-rule and one-of-several wordings use the same rule.
        Assert.Equal(
            "Ran the “Bills: 2026” rule on 40 stored Inbox messages for the Work account. It moved 4 messages.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(40, new ExistingMailRuleResult("Bills: 2026", 4, 0))));
        Assert.Equal(
            "Ran 2 rules on 40 stored Inbox messages for the Work account. One of them, “Deleted items”, moved 4 messages.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(40, new("Deleted items", 4, 0), new("Idle", 0, 0))));
    });

    [Theory]
    [InlineData("techtalk", "techtalk")]
    [InlineData("Bills and receipts", "Bills and receipts")]   // "and" is too common in names to quote for
    [InlineData("Movedrafts", "Movedrafts")]                    // only the report's verbs as whole words
    [InlineData("Mr. Smith", "“Mr. Smith”")]
    [InlineData("a, b", "“a, b”")]
    [InlineData("FAILED builds", "“FAILED builds”")]
    [InlineData("Kelly's 2nd", "“Kelly's 2nd”")]
    public void QuoteIfAmbiguous(string name, string expected) =>
        Assert.Equal(expected, UnifiedRulesViewModel.QuoteIfAmbiguous(name));

    [Fact]
    public void DescribeRunOnExisting_ARuleThatFailed_IsNotReportedAsMatchingNothing() => InEnglish(() =>
    {
        Assert.Equal(
            "Ran the Digests rule on 40 stored Inbox messages for the Work account. It moved 5 messages and failed on 2. The log says why.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(40, new ExistingMailRuleResult("Digests", 5, 0, Failed: 2))));
        Assert.Equal(
            "Ran 2 rules on 40 stored Inbox messages for the Work account. They moved 5 messages: Digests moved 5; Spam failed on 3. The log says why.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(40, new("Digests", 5, 0), new("Spam", 0, 0, Failed: 3))));
        Assert.Equal(
            "Ran 2 rules on 40 stored Inbox messages for the Work account. One of them, Spam, failed on 3 messages. The log says why.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(40, new("Idle", 0, 0), new("Spam", 0, 0, Failed: 3))));
        Assert.Equal(
            "Ran 2 rules on 40 stored Inbox messages for the Work account. None of them moved or deleted any messages: A failed on 1; B failed on 2. The log says why.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(40, new("A", 0, 0, Failed: 1), new("B", 0, 0, Failed: 2))));
    });

    [Fact]
    public void DescribeRunOnExisting_InboxNotReadYet_DoesNotSayThereAreNoRules() => InEnglish(() =>
        Assert.Equal(
            "The rules didn't run: QuickMail hasn't read the Inbox for the Work account yet. Try again once the account has connected.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", ExistingMailRunReport.NoInbox)));

    [Fact]
    public void DescribeRunOnExisting_NoStoredInboxMail_SaysSo() => InEnglish(() =>
    {
        Assert.Equal(
            "There are no stored Inbox messages for the Work account, so there was nothing to run the rules on.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(0, new("A", 0, 0), new("B", 0, 0))));
        Assert.Equal(
            "There are no stored Inbox messages for the Work account, so there was nothing to run the rule on.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(0, new ExistingMailRuleResult("A", 0, 0))));
    });

    [Fact]
    public void DescribeRunOnExisting_NoRules_SaysSo() => InEnglish(() =>
        Assert.Equal(
            "There are no enabled rules to run for the Work account.",
            UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", ExistingMailRunReport.Empty)));

    [Fact]
    public void DescribeTest_GroupsNumbers_AndSaysWhatItMeasured() => InEnglish(() =>
        Assert.Equal(
            "This rule would match 1,108 of the 2,526 messages in the message list for the XS4All account.",
            UnifiedRulesViewModel.DescribeTest("the XS4All account", 1108, 2526)));

    [Fact]
    public void DescribeTest_NoMatches() => InEnglish(() =>
        Assert.Equal(
            "This rule would match 0 of the 40 messages in the message list for the Work account.",
            UnifiedRulesViewModel.DescribeTest("the Work account", 0, 40)));

    [Fact]
    public async Task RunOnExisting_DisabledWhenAccountHasNoEnabledClientRules()
    {
        var a = Guid.NewGuid();
        // Graph account whose only rule is server-side → nothing for the client-only run to do.
        var server = new FakeServerRules();
        server.Stored.Add(Server("S1"));
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.False(vm.CanRunOnExisting);
        Assert.False(vm.RunOnExistingCommand.CanExecute(null));
    }

    [Fact]
    public async Task RunOnExisting_EnabledWhenAccountHasAnEnabledClientRule()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };  // enabled by default
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.True(vm.CanRunOnExisting);
        Assert.True(vm.RunOnExistingCommand.CanExecute(null));
    }

    [Fact]
    public void AccountPicker_SeedsToPreferredAccount_AndHidesWhenSingle()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), null, [Graph(a), Imap(b)], preferredAccountId: b);
        Assert.Equal(b, vm.SelectedAccount?.Id);
        Assert.True(vm.ShowAccountSelector);

        var single = new UnifiedRulesViewModel(new StubRuleService(), null, [Graph(a)]);
        Assert.False(single.ShowAccountSelector);
    }

    // ── Test Rule (#488 review) ─────────

    private static MailMessageSummary Msg(string id, string from = "a@b.com") => new() { MessageId = id, Subject = "hello", From = from };

    [Fact]
    public async Task TestRule_ClientRule_ReportsRealMatchCount_AsResultAnnouncement()
    {
        // Real RuleService so condition matching is exercised end-to-end — the count must reflect an
        // actual subset (1 of 2), not the "matches everything" stub.
        var a = Guid.NewGuid();
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            var rules = new RuleService(new StubImapMailService(), new StubLocalStoreService(), dir);
            rules.SaveRules([new MailRule { Name = "From Alice", AccountId = a, FromContains = "alice", Action = RuleAction.MarkAsRead }]);

            // A third message, from another account, matches the rule's condition but is not counted (#687).
            var messages = new[] { Msg("1", "alice@example.com"), Msg("2", "bob@example.com"), Msg("3", "alice@example.com") };
            messages[0].AccountId = a;
            messages[1].AccountId = a;
            messages[2].AccountId = Guid.NewGuid();
            var vm = new UnifiedRulesViewModel(rules, new FakeServerRules(), [Graph(a)],
                preferredAccountId: a, selectedMessagesForTest: messages);
            await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
            vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);

            (string Text, AnnouncementCategory Cat)? announced = null;
            vm.AnnouncementRequested += (t, c) => announced = (t, c);

            vm.TestRuleCommand.Execute(null);

            Assert.Equal("This rule would match 1 of the 2 messages in the message list for the Work account.", vm.StatusText);
            Assert.NotNull(announced);
            Assert.Equal(AnnouncementCategory.Result, announced!.Value.Cat);
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task TestRule_ServerRule_CommandDisabled()
    {
        // Test has no meaning for a server rule (it runs in Exchange), so the command is disabled for a
        // server row — same gating as Edit/Delete/Move, and correct for a user running announcements off.
        var a = Guid.NewGuid();
        var server = new FakeServerRules();
        server.Stored.Add(Server("S1"));
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)],
            preferredAccountId: a, selectedMessagesForTest: new[] { Msg("1") });
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Server);

        Assert.False(vm.CanTestSelected);
        Assert.False(vm.TestRuleCommand.CanExecute(null));
    }

    [Fact]
    public async Task TestRule_EmptyList_SaysThereIsNothingToTest()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)],
            preferredAccountId: a);   // opened with no main-window selection
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);

        vm.TestRuleCommand.Execute(null);

        Assert.Equal("The message list is empty, so there is nothing to test the rule against.", vm.StatusText);
    }

    [Fact]
    public async Task TestRule_ListHoldsNoneOfTheRulesAccount_SaysSo() // #687
    {
        // Opened from a shared mailbox (#678) or from another account's folder, the list can hold only other
        // accounts' mail. "0 of 3" would count messages the rule can never act on.
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var others = new[] { Msg("1"), Msg("2"), Msg("3") };
        foreach (var m in others) m.AccountId = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)],
            preferredAccountId: a, selectedMessagesForTest: others);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);

        vm.TestRuleCommand.Execute(null);

        Assert.Equal("The message list has no messages for the Work account, so there is nothing to test the rule against.", vm.StatusText);
    }

    [Fact]
    public async Task TestRule_OneMessageFromTheRulesAccount_SaysTheOnlyMessage() // #687
    {
        // "1 of the 1 messages" reads badly.
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };   // the stub matches everything
        var one = Msg("1");
        one.AccountId = a;
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)],
            preferredAccountId: a, selectedMessagesForTest: [one]);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);

        vm.TestRuleCommand.Execute(null);

        Assert.Equal("This rule would match the only message in the message list for the Work account.", vm.StatusText);
    }

    [Fact]
    public async Task TestRule_OneMessageThatDoesNotMatch_SaysSo() // #687
    {
        // Real RuleService: the stub matches everything, so it could never reach the "not" branch.
        var a = Guid.NewGuid();
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            var rules = new RuleService(new StubImapMailService(), new StubLocalStoreService(), dir);
            rules.SaveRules([new MailRule { Name = "From Alice", AccountId = a, FromContains = "alice", Action = RuleAction.MarkAsRead }]);
            var bob = Msg("1", "bob@example.com");
            bob.AccountId = a;
            var vm = new UnifiedRulesViewModel(rules, new FakeServerRules(), [Graph(a)],
                preferredAccountId: a, selectedMessagesForTest: [bob]);
            await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
            vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);

            vm.TestRuleCommand.Execute(null);

            Assert.Equal("This rule would not match the only message in the message list for the Work account.", vm.StatusText);
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
    }

    [Theory]
    [InlineData("Work", "the Work account")]
    [InlineData("Work Account", "the Work Account")]   // not "the Work Account account"
    [InlineData("me@example.com", "the me@example.com account")]
    [InlineData("  ", "this account")]
    [InlineData(null, "this account")]
    public void TestRule_NamesTheAccountOnce(string? label, string expected) // #687
        => Assert.Equal(expected, UnifiedRulesViewModel.AccountPhrase(label));

    // ── Field labels (#493 Gap 1: honor RuleListShowFieldLabels in the unified list) ──────────

    [Fact]
    public async Task ClientRuleSummary_ResolvesGraphFolderIdToName() // #550: raw Graph folder id → "Deleted Items"
    {
        var a = Guid.NewGuid();
        const string folderId = "AQMkAD-opaque-graph-folder-id";
        var rule = new MailRule
        {
            Name = "Security", AccountId = a,
            UseFromCondition = true, FromContains = "account-security-noreply@accountprotection.microsoft.com",
            Action = RuleAction.MoveToFolder, TargetFolder = folderId,
        };
        var client = new StubRuleService { LoadedRules = [rule] };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { FullName = folderId, DisplayName = "Deleted Items", Kind = SpecialFolderKind.Trash }],
        };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var row = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        Assert.Contains("move to Deleted Items", row.RowText);
        Assert.DoesNotContain(folderId, row.RowText);      // the opaque id never reaches the user
    }

    [Fact]
    public async Task ClientRuleSummary_ResolvesAPop3LocalFolderIdToName() // #794: found in the test VM
    {
        var a = Guid.NewGuid();
        const string folderId = "folder-dcd5c1a23b4c4e058dc0b8855cc65bc8";
        var rule = new MailRule
        {
            Name = "QuickMail list", AccountId = a,
            UseSubjectCondition = true, SubjectContains = "quickmail-list",
            Action = RuleAction.MoveToFolder, TargetFolder = folderId,
        };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { AccountId = a, FullName = folderId, DisplayName = "Lists", ParentId = "Inbox" }],
        };
        var pop = new AccountModel { Id = a, AccountName = "Pop", Username = "me@pop.example", BackendKind = BackendKind.Pop3Smtp };
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = [rule] }, new FakeServerRules(), [pop], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var row = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        Assert.Contains("move to Lists", row.RowText);
        Assert.DoesNotContain(folderId, row.RowText);
    }

    [Fact]
    public async Task ClientRuleSummary_NamesAPop3FolderByItsPath_SoTwoListsFoldersReadApart() // #794
    {
        var a = Guid.NewGuid();
        var rules = new List<MailRule>
        {
            new() { Name = "One", AccountId = a, UseSubjectCondition = true, SubjectContains = "one",
                    Action = RuleAction.MoveToFolder, TargetFolder = "folder-inbox-lists" },
            new() { Name = "Two", AccountId = a, UseSubjectCondition = true, SubjectContains = "two",
                    Action = RuleAction.MoveToFolder, TargetFolder = "folder-archive-lists" },
        };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] =
            [
                new MailFolderModel { AccountId = a, FullName = "Inbox", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
                new MailFolderModel { AccountId = a, FullName = "folder-archive", DisplayName = "Archive", ParentId = "" },
                new MailFolderModel { AccountId = a, FullName = "folder-inbox-lists", DisplayName = "Lists", ParentId = "Inbox" },
                new MailFolderModel { AccountId = a, FullName = "folder-archive-lists", DisplayName = "Lists", ParentId = "folder-archive" },
            ],
        };
        var pop = new AccountModel { Id = a, AccountName = "Pop", Username = "me@pop.example", BackendKind = BackendKind.Pop3Smtp };
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = rules }, new FakeServerRules(), [pop], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Contains(vm.Rules, r => r.RowText.Contains("move to Inbox/Lists", StringComparison.Ordinal));
        Assert.Contains(vm.Rules, r => r.RowText.Contains("move to Archive/Lists", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClientRuleSummary_APop3BuiltInTarget_ReadsAsItselfEvenUncached() // #794
    {
        // With the account's folders not read yet, a POP3 rule filing to Trash names Trash — a built-in
        // name is readable — while one filing to a folder of the user's own says "another folder".
        var a = Guid.NewGuid();
        var rules = new List<MailRule>
        {
            new() { Name = "Bin", AccountId = a, UseSubjectCondition = true, SubjectContains = "x",
                    Action = RuleAction.MoveToFolder, TargetFolder = "Trash" },
            new() { Name = "File", AccountId = a, UseSubjectCondition = true, SubjectContains = "y",
                    Action = RuleAction.MoveToFolder, TargetFolder = "folder-unread-yet" },
        };
        var pop = new AccountModel { Id = a, AccountName = "Pop", Username = "me@pop.example", BackendKind = BackendKind.Pop3Smtp };
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = rules }, new FakeServerRules(), [pop],
            new Dictionary<Guid, List<MailFolderModel>>(), preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Contains(vm.Rules, r => r.RowText.Contains("move to Trash", StringComparison.Ordinal));
        Assert.Contains(vm.Rules, r => r.RowText.Contains("move to another folder", StringComparison.Ordinal));
        Assert.DoesNotContain(vm.Rules, r => r.RowText.Contains("folder-unread-yet", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClientRuleSummary_FallsBackToRawTarget_WhenFolderUnknown() // IMAP path reads fine as-is
    {
        var a = Guid.NewGuid();
        var rule = new MailRule
        {
            Name = "File", AccountId = a, UseSubjectCondition = true, SubjectContains = "x",
            Action = RuleAction.MoveToFolder, TargetFolder = "Archive",
        };
        var client = new StubRuleService { LoadedRules = [rule] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var row = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        Assert.Contains("move to Archive", row.RowText);
    }

    [Fact]
    public async Task ClientRuleSummary_ImapAccount_KeepsFullPath_NotLeafName() // #550 review: no leaf collapse for IMAP
    {
        // Even with the folder in the cache, an IMAP target keeps its readable path. Resolving it to the
        // leaf DisplayName would make "Work/Archive" and "Personal/Archive" both read "Archive".
        var a = Guid.NewGuid();
        var rule = new MailRule
        {
            Name = "File", AccountId = a, UseSubjectCondition = true, SubjectContains = "x",
            Action = RuleAction.MoveToFolder, TargetFolder = "Work/Archive",
        };
        var client = new StubRuleService { LoadedRules = [rule] };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { FullName = "Work/Archive", DisplayName = "Archive" }],
        };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var row = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        Assert.Contains("move to Work/Archive", row.RowText);   // full path kept, not collapsed to "Archive"
    }

    [Fact]
    public async Task AnImapRulesSpecialFolderReadsAsTheTreeDoesInDutchOnly() // #1313
    {
        // A special folder is worded in the rules list as in the folder tree, with its whole path;
        // in English, and for any other folder, the raw path stays exactly as it was.
        var a = Guid.NewGuid();
        MailRule Rule(string target) => new()
        {
            Name = "File", AccountId = a, UseSubjectCondition = true, SubjectContains = "x",
            Action = RuleAction.MoveToFolder, TargetFolder = target,
        };
        var client = new StubRuleService { LoadedRules = [Rule("Sent Items"), Rule("INBOX.Archive"), Rule("INBOX.Receipts")] };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] =
            [
                new MailFolderModel { AccountId = a, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
                new MailFolderModel { AccountId = a, FullName = "Sent Items", DisplayName = "Sent Items", Kind = SpecialFolderKind.Sent, IsOwnStandard = true },
                new MailFolderModel { AccountId = a, FullName = "INBOX.Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive, IsOwnStandard = true },
                new MailFolderModel { AccountId = a, FullName = "INBOX.Receipts", DisplayName = "Receipts" },
            ],
        };

        async Task<List<string>> RowsIn(string culture)
        {
            var old = System.Globalization.CultureInfo.CurrentUICulture;
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
            try
            {
                var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], folders, preferredAccountId: a);
                await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);
                return vm.Rules.Where(r => r.RunsWhere == RuleRunsWhere.Client).Select(r => r.RowText).ToList();
            }
            finally { System.Globalization.CultureInfo.CurrentUICulture = old; }
        }

        var dutch = await RowsIn("nl-NL");
        Assert.Contains(dutch, t => t.Contains("Verzonden items", StringComparison.Ordinal));
        Assert.Contains(dutch, t => t.Contains("Postvak IN.Archief", StringComparison.Ordinal));
        Assert.Contains(dutch, t => t.Contains("INBOX.Receipts", StringComparison.Ordinal));   // nothing to word
        Assert.DoesNotContain(dutch, t => t.Contains("Sent Items", StringComparison.Ordinal));

        var english = await RowsIn("en-US");
        Assert.Contains(english, t => t.Contains("move to Sent Items", StringComparison.Ordinal));
        Assert.Contains(english, t => t.Contains("move to INBOX.Archive", StringComparison.Ordinal));
        Assert.Contains(english, t => t.Contains("move to INBOX.Receipts", StringComparison.Ordinal));
        Assert.Equal("Sent Items", client.LoadedRules[0].TargetFolder);   // what the rule keeps
    }

    [Fact]
    public async Task ClientRuleSummary_GraphTargetNotCached_ReadsAnotherFolder_NotTheOpaqueId() // #550 review L3
    {
        // A Graph client rule whose target folder isn't in the cache — not yet synced, or the id drifted
        // (#366) — must not print the raw "AQMkAD…" id; it reads "another folder", as a server rule does.
        var a = Guid.NewGuid();
        const string folderId = "AQMkAD-not-in-cache";
        var rule = new MailRule
        {
            Name = "File", AccountId = a, UseSubjectCondition = true, SubjectContains = "x",
            Action = RuleAction.MoveToFolder, TargetFolder = folderId,
        };
        var client = new StubRuleService { LoadedRules = [rule] };
        var folders = new Dictionary<Guid, List<MailFolderModel>> { [a] = [] };   // Graph account, id not cached
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var row = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        Assert.Contains("move to another folder", row.RowText);
        Assert.DoesNotContain(folderId, row.RowText);            // the opaque id never reaches the user
    }

    [Fact]
    public async Task EditingAGraphClientRule_ShowsItsFolderNames_NotTheirIds() // #682
    {
        // Once a client rule on a Microsoft 365 account could move and copy as well as mark unread, its editor opened
        // with the folder buttons naming "AQMkAD…" ids rather than the folders.
        var a = Guid.NewGuid();
        var rule = new MailRule
        {
            Name = "Keep and file", AccountId = a, SubjectContains = "x",
            Action = RuleAction.MoveToFolder,
            Actions = [RuleAction.MarkAsRead, RuleAction.CopyToFolder, RuleAction.MoveToFolder],
            TargetFolder = "AQMkAD-move", CopyTargetFolder = "AQMkAD-copy",
        };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] =
            [
                new MailFolderModel { FullName = "AQMkAD-move", DisplayName = "Filed" },
                new MailFolderModel { FullName = "AQMkAD-copy", DisplayName = "Kept" },
            ],
        };
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = [rule] }, new FakeServerRules(), [Graph(a)], folders, preferredAccountId: a);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        vm.EditRuleCommand.Execute(null);

        Assert.NotNull(editor);
        Assert.Equal("Filed", editor.MoveToFolderName);
        Assert.Equal("Kept", editor.CopyToFolderName);
        Assert.Equal("AQMkAD-move", editor.MoveToFolderId);   // the id is still what gets saved
        Assert.Equal("AQMkAD-copy", editor.CopyToFolderId);
    }

    [Fact]
    public async Task EditingAGraphClientRule_WhoseFolderIsntCached_SaysAnotherFolder_NotTheId() // #682
    {
        // The same folder the rules list calls "another folder" (#366: not synced yet, or the id drifted). The button
        // must not be the one place the raw id is spoken.
        var a = Guid.NewGuid();
        var rule = new MailRule
        {
            Name = "File", AccountId = a, UseSubjectCondition = true, SubjectContains = "x",
            Action = RuleAction.MoveToFolder, TargetFolder = "AQMkAD-not-cached",
        };
        var folders = new Dictionary<Guid, List<MailFolderModel>> { [a] = [] };
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = [rule] }, new FakeServerRules(), [Graph(a)], folders, preferredAccountId: a);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        vm.EditRuleCommand.Execute(null);

        Assert.NotNull(editor);
        Assert.Equal("another folder", editor.MoveToFolderName);
        Assert.Equal("AQMkAD-not-cached", editor.MoveToFolderId);   // and the rule still files where it always did
        Assert.Null(editor.CopyToFolderName);                       // no copy folder, so that button reads "Choose folder…"
    }

    [Fact]
    public async Task ANewClientRuleThatCopiesToTheInbox_IsRefused() // #682
    {
        // Client rules run on the Inbox, so the copy would land where the rule is looking, be read as new mail on the
        // next check, and be copied again — filling the mailbox. Server-side rules are unaffected, which is why the
        // check lives on the save path rather than in the shared editor.
        var a = Guid.NewGuid();
        var client = new StubRuleService();
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { AccountId = a, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox }],
        };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], folders, preferredAccountId: a);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Keep a copy";
        editor.UseSubjectContains = true;
        editor.SubjectContains = "digest";
        editor.CopyToFolder = true;
        editor.CopyToFolderId = "INBOX";
        editor.CopyToFolderName = "Inbox";
        await editor.SaveCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Empty(client.LoadedRules);                             // nothing saved
        Assert.Contains("can't copy to the Inbox", editor.SaveError);  // and the editor stays open saying why
    }

    [Fact]
    public async Task EditingAnImapClientRule_KeepsItsFolderPath() // #682
    {
        // An IMAP rule's folder is already readable, and looking it up would collapse "Work/Archive" to "Archive" —
        // the same reason the client row builder leaves IMAP folders alone.
        var a = Guid.NewGuid();
        var rule = new MailRule
        {
            Name = "File", AccountId = a, UseSubjectCondition = true, SubjectContains = "x",
            Action = RuleAction.MoveToFolder, TargetFolder = "Work/Archive",
        };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { FullName = "Work/Archive", DisplayName = "Archive" }],
        };
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = [rule] }, new FakeServerRules(), [Imap(a)], folders, preferredAccountId: a);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        vm.SelectedRule = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        vm.EditRuleCommand.Execute(null);

        Assert.NotNull(editor);
        Assert.Equal("Work/Archive", editor.MoveToFolderName);
    }

    [Fact]
    public async Task ServerRuleDetail_ResolvesCopyFolderIdToName_WhenNameMissing() // #550 review: copy-to path
    {
        var a = Guid.NewGuid();
        const string folderId = "AQMkAD-copy-target";
        var serverRule = new ServerRuleModel { Id = "s1", DisplayName = "Archive copies", SenderContains = "x@y.com", CopyToFolderId = folderId };
        var server = new FakeServerRules { Stored = [serverRule] };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { FullName = folderId, DisplayName = "Backups" }],
        };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var detail = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Server).DetailText;
        Assert.Contains("copy to Backups", detail);
        Assert.DoesNotContain("another folder", detail);
        Assert.DoesNotContain(folderId, detail);
    }

    [Fact]
    public async Task ServerRuleDetail_DoesNotOverwrite_AnExistingFolderName() // #550 review: only fill an empty name
    {
        // The rule already carries a resolved name (e.g. set by the editor); the cache holds a DIFFERENT
        // name for the same id. The existing name must win — the resolve pass only fills an empty one.
        var a = Guid.NewGuid();
        const string folderId = "AQMkAD-target";
        var serverRule = new ServerRuleModel
        {
            Id = "s1", DisplayName = "R", SenderContains = "x@y.com",
            MoveToFolderId = folderId, MoveToFolderName = "Editor Name",
        };
        var server = new FakeServerRules { Stored = [serverRule] };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { FullName = folderId, DisplayName = "Cache Name" }],
        };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var detail = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Server).DetailText;
        Assert.Contains("move to Editor Name", detail);
        Assert.DoesNotContain("Cache Name", detail);
    }

    [Fact]
    public async Task ServerRuleDetail_ResolvesMoveFolderIdToName_WhenNameMissing() // #550
    {
        // Graph returns a folder id but no name on a server rule's move action, so the prose fell back to
        // "another folder". Resolve it from the folder cache, same as client rules.
        var a = Guid.NewGuid();
        const string folderId = "AQMkAD-server-target";
        var serverRule = new ServerRuleModel { Id = "s1", DisplayName = "Rocket", SenderContains = "rocket@x.com", MoveToFolderId = folderId };
        var server = new FakeServerRules { Stored = [serverRule] };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { FullName = folderId, DisplayName = "Statements" }],
        };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var detail = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Server).DetailText;
        Assert.Contains("move to Statements", detail);
        Assert.DoesNotContain("another folder", detail);
        Assert.DoesNotContain(folderId, detail);
    }

    [Fact]
    public async Task ClientRuleDetail_MirrorsServerStructure_NoRunsLine_WithFolderName() // #550
    {
        var a = Guid.NewGuid();
        const string folderId = "AQMkAD-opaque";
        var rule = new MailRule
        {
            Name = "Security", AccountId = a,
            UseFromCondition = true, FromContains = "security@x.com",
            UseSubjectCondition = true, SubjectContains = "alert",
            Action = RuleAction.MoveToFolder, TargetFolder = folderId,
        };
        var client = new StubRuleService { LoadedRules = [rule] };
        var folders = new Dictionary<Guid, List<MailFolderModel>>
        {
            [a] = [new MailFolderModel { FullName = folderId, DisplayName = "Deleted Items", Kind = SpecialFolderKind.Trash }],
        };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)], folders, preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var detail = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client).DetailText;

        Assert.StartsWith("Security (enabled)", detail);
        Assert.Contains("Applies when:", detail);           // same section headers as a server rule
        Assert.Contains("Does:", detail);
        Assert.Contains("from 'security@x.com';", detail);   // items are ";"-separated, one per line
        Assert.DoesNotContain("alert';", detail);                     // …with no trailing ";" on the last item
        Assert.Contains("move to Deleted Items", detail);    // resolved, not the raw id
        Assert.DoesNotContain(folderId, detail);
        Assert.DoesNotContain("client-side", detail);        // no "runs client-side" line — spoken elsewhere already
        Assert.DoesNotContain("only while QuickMail is open", detail);
    }

    [Fact]
    public async Task RowText_NoFieldLabels_ByDefault()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("Newsletters", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var row = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        Assert.StartsWith("Newsletters, on client, enabled", row.RowText);
        Assert.DoesNotContain("Rule Newsletters", row.RowText);
    }

    [Fact]
    public async Task RowText_LabelsFields_WhenShowFieldLabelsOn()
    {
        var a = Guid.NewGuid();
        var cfg = new StubConfigService();
        cfg.Save(new ConfigModel { RuleListShowFieldLabels = true });
        var client = new StubRuleService { LoadedRules = [Client("Newsletters", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Graph(a)],
            preferredAccountId: a, configService: cfg);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        var row = vm.Rules.First(r => r.RunsWhere == RuleRunsWhere.Client);
        Assert.StartsWith("Rule Newsletters, runs on client, status enabled", row.RowText);
    }

    [Fact]
    public async Task StatusText_ClientOnlyAccount_DropsServerBreakdown() // #550 wording
    {
        // A client-only account can't have server rules, so "0 on server" is noise — but dropping the
        // split must not drop the capability with it. The absence of "N on server" is not something a
        // reader can be asked to notice, so the mode clause says it outright, in the same words the
        // server-capable branch uses.
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("C1", a), Client("C2", a)] };
        var vm = new UnifiedRulesViewModel(client, new FakeServerRules(), [Imap(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Equal("2 rules. " + UnifiedRulesViewModel.ModeClause(false), vm.StatusText);
        Assert.DoesNotContain("on server", vm.StatusText);
    }

    [Fact]
    public async Task StatusText_ServerCapableAccount_ShowsServerClientBreakdown() // #550 wording
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules { Stored = [Server("S1")] };
        var client = new StubRuleService { LoadedRules = [Client("C1", a)] };
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(TestContext.Current.CancellationToken);

        // The split, then the capability in the same words the client-only branch uses — the two
        // account kinds are described in one register, neither left to be inferred from the
        // other's shape.
        Assert.Equal("2 rules: 1 on server, 1 on client. " + UnifiedRulesViewModel.ModeClause(true),
                     vm.StatusText);
    }

    [Fact]
    public void TestRule_NothingSelected_CommandDisabled()
    {
        var a = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), new FakeServerRules(), [Graph(a)],
            preferredAccountId: a, selectedMessagesForTest: new[] { Msg("1") });
        Assert.False(vm.TestRuleCommand.CanExecute(null));   // no rule selected yet
    }

    // ── Ported from the retired client-only window's tests ────────────────────
    // RulesManagerWindow and RulesManagerViewModel were deleted once every account used this window.
    // Most of their 38 tests already had an equivalent here, or in RuleEditorValidationTests for the
    // save checks; the rest are ported below. Which account a new rule starts on — the retired window
    // always used the account marked default — is pinned by the AccountPicker tests below.

    // ── Which account the picker opens on ─────────────────────────────────────
    // The picker decides the account a new rule belongs to. It lands on the account the user was in;
    // from a view that spans accounts (no current account) it lands on the Account Manager default,
    // as the retired client-only window did, and only then on the first account.

    [Fact]
    public void AccountPicker_WithNoCurrentAccount_OpensOnTheDefaultAccount()
    {
        var first = Guid.NewGuid();
        var marked = Guid.NewGuid();
        var dflt = Imap(marked); dflt.IsDefault = true;
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Imap(first), dflt], preferredAccountId: null);

        Assert.Equal(marked, vm.SelectedAccount!.Id);   // not the first in the list
    }

    [Fact]
    public void AccountPicker_PrefersTheAccountYouWereIn_OverTheDefault()
    {
        var current = Guid.NewGuid();
        var marked = Guid.NewGuid();
        var dflt = Imap(marked); dflt.IsDefault = true;
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Imap(current), dflt], preferredAccountId: current);

        Assert.Equal(current, vm.SelectedAccount!.Id);
    }

    [Fact]
    public void AccountPicker_WithNoCurrentAccountAndNoDefault_OpensOnTheFirst()
    {
        var first = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Imap(first), Imap(Guid.NewGuid())], preferredAccountId: null);

        Assert.Equal(first, vm.SelectedAccount!.Id);
    }

    [Fact]
    public async Task NewRule_FromAViewThatSpansAccounts_BelongsToTheDefaultAccount()
    {
        // End to end: the rule is saved to the account the picker opened on.
        var first = Guid.NewGuid();
        var marked = Guid.NewGuid();
        var dflt = Imap(marked); dflt.IsDefault = true;
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Imap(first), dflt], preferredAccountId: null);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "File it"; editor.UseSubjectContains = true; editor.SubjectContains = "x"; editor.MarkAsRead = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(marked, Assert.Single(client.LoadedRules).AccountId);
    }

    [Fact]
    public async Task DeleteRule_Declined_KeepsTheClientRule()
    {
        // Delete is destructive, so declining the confirmation has to stop it outright.
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("Kept", a)] };
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Imap(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        var announces = new List<string>();
        vm.AnnouncementRequested += (t, _) => announces.Add(t);
        vm.ConfirmDeleteRequested += (_, _) => false;

        await vm.DeleteRuleCommand.ExecuteAsync(null);

        Assert.Single(client.LoadedRules);
        Assert.Single(vm.Rules);
        Assert.Empty(announces);
    }

    [Fact]
    public async Task DeleteRule_Confirmed_RemovesTheClientRule_AndSaysSo()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("Gone", a)] };
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Imap(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        var announces = new List<(string, AnnouncementCategory)>();
        vm.AnnouncementRequested += (t, c) => announces.Add((t, c));
        vm.ConfirmDeleteRequested += (_, _) => true;

        await vm.DeleteRuleCommand.ExecuteAsync(null);

        Assert.Empty(client.LoadedRules);
        Assert.Empty(vm.Rules);
        // The category too: it decides which of the user's announcement settings governs this.
        Assert.Equal(new[] { ("Rule deleted.", AnnouncementCategory.Result) }, announces);
    }

    [Fact]
    public async Task RuleCommands_AreUnavailable_UntilARuleIsSelected()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("Only", a)] };
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Imap(a)], preferredAccountId: a,
            selectedMessagesForTest: new[] { Msg("1") });
        await vm.RefreshCommand.ExecuteAsync(null);

        vm.SelectedRule = null;
        Assert.False(vm.EditRuleCommand.CanExecute(null));
        Assert.False(vm.DeleteRuleCommand.CanExecute(null));
        Assert.False(vm.ToggleEnabledCommand.CanExecute(null));
        Assert.False(vm.TestRuleCommand.CanExecute(null));

        vm.SelectedRule = vm.Rules.Single();
        Assert.True(vm.EditRuleCommand.CanExecute(null));
        Assert.True(vm.DeleteRuleCommand.CanExecute(null));
        Assert.True(vm.ToggleEnabledCommand.CanExecute(null));
        Assert.True(vm.TestRuleCommand.CanExecute(null));
    }

    [Fact]
    public async Task Opening_SelectsTheFirstRule()
    {
        // So the detail pane has something to show and the buttons are live on arrival.
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("First", a), Client("Second", a)] };
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Imap(a)], preferredAccountId: a);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Same(vm.Rules[0], vm.SelectedRule);
        Assert.Equal("First", vm.SelectedRule!.Name);
    }

    [Fact]
    public async Task NewClientRule_IsSelectedAfterSaving_AmongOthers()
    {
        // A client save re-selects by the new rule's id. With a single rule, "select the first row"
        // would pass by accident, so there is one already; the server path is pinned separately by
        // NewRule_ServerCreate_SelectsTheNewRule.
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("Existing", a)] };
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Imap(a)], preferredAccountId: a);

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Newest"; editor.UseSubjectContains = true; editor.SubjectContains = "x"; editor.MarkAsRead = true;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.Rules.Count);
        Assert.NotNull(vm.SelectedRule);
        Assert.Equal("Newest", vm.SelectedRule.Name);
    }

    [Fact]
    public async Task DeletingTheLastClientRule_TurnsRunOnExistingOff()
    {
        var a = Guid.NewGuid();
        var client = new StubRuleService { LoadedRules = [Client("Only", a)] };
        var vm = new UnifiedRulesViewModel(client, serverRules: null, [Imap(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.CanRunOnExisting);
        vm.ConfirmDeleteRequested += (_, _) => true;
        var buttonToldToRecheck = 0;
        vm.RunOnExistingCommand.CanExecuteChanged += (_, _) => buttonToldToRecheck++;

        await vm.DeleteRuleCommand.ExecuteAsync(null);

        Assert.False(vm.CanRunOnExisting);
        Assert.False(vm.RunOnExistingCommand.CanExecute(null));
        // Both of those recompute when asked, so on their own they cannot see a missing notification.
        // A WPF button re-queries CanExecute only when CanExecuteChanged fires; without it, the button
        // would stay enabled after the last rule was deleted.
        Assert.True(buttonToldToRecheck > 0, "Run on Existing Mail was never told to re-check after the delete.");
    }

    [Fact]
    public async Task RunOnExisting_NothingMoved_StillSaysItRan()
    {
        // With nothing to move, the run must still report that it happened — on the status line as well
        // as aloud. Otherwise, for someone with announcements off, the button appears to do nothing.
        var a = Guid.NewGuid();
        // A reachable state: an enabled client rule, loaded, so the button would be live. The toolkit's
        // ExecuteAsync does not check CanExecute, so without this the test would run a command the
        // window could never offer, and break the day a defensive guard is added.
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = [Client("C1", a)] },
            new FakeServerRules(), [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.CanRunOnExisting);
        vm.RunOnExistingRequested += _ => Task.FromResult(new ExistingMailRunReport(12, [new ExistingMailRuleResult("C1", 0, 0)], []));
        var announced = new List<(string, AnnouncementCategory)>();
        vm.AnnouncementRequested += (t, c) => announced.Add((t, c));

        await vm.RunOnExistingCommand.ExecuteAsync(null);

        // "C1" has a digit in it, so it is quoted (QuoteIfAmbiguous).
        const string expected = "Ran the “C1” rule on 12 stored Inbox messages for the Work account. It didn't move or delete any of them.";
        Assert.Equal(expected, vm.StatusText);
        Assert.Equal((expected, AnnouncementCategory.Result), announced[^1]);
    }

    [Fact]
    public async Task RunOnExisting_Failure_IsReportedOnTheStatusLine()
    {
        var a = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService { LoadedRules = [Client("C1", a)] },
            new FakeServerRules(), [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.CanRunOnExisting);           // reachable, as above
        vm.RunOnExistingRequested += _ => throw new InvalidOperationException("store is locked");
        var announced = new List<(string, AnnouncementCategory)>();
        vm.AnnouncementRequested += (t, c) => announced.Add((t, c));

        await vm.RunOnExistingCommand.ExecuteAsync(null);

        const string expected = "Couldn't run rules on existing mail: store is locked";
        Assert.Equal(expected, vm.StatusText);
        Assert.Equal((expected, AnnouncementCategory.Result), announced[^1]);
    }

    // ── Shared mailboxes are left out (#678) ─────────────────────────────────
    // QuickMail cannot reach a shared mailbox's server-side rules, and a client-side rule there would
    // act from one person's machine on mail everyone reads. Its rules belong in Outlook.

    private static AccountModel Shared(Guid id, Guid parent) => new()
    {
        Id = id, BackendKind = BackendKind.MicrosoftGraph, IsShared = true, ParentAccountId = parent,
        SharedAddress = "team@x.com", Username = "team@x.com", AccountName = "Team",
    };

    [Fact]
    public void ASharedMailbox_IsNotInTheAccountList()
    {
        var work = Guid.NewGuid();
        var team = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Graph(work), Shared(team, work)], preferredAccountId: work);

        Assert.DoesNotContain(vm.AccountOptions, o => o.Id == team);
        Assert.False(vm.ShowAccountSelector);   // one account left, so there is no choice to offer
    }

    [Fact]
    public async Task OpenedFromASharedMailbox_ShowsTheDefault_AndSaysWhy()
    {
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var team = Guid.NewGuid();
        var dflt = Imap(home); dflt.IsDefault = true;
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Graph(work), dflt, Shared(team, work)], preferredAccountId: team);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(home, vm.SelectedAccount!.Id);
        Assert.Equal("Rules for the shared mailbox Team are managed in Outlook. Showing Home instead. "
                     + UnifiedRulesViewModel.NoRulesStatus(false), vm.StatusText);
    }

    [Fact]
    public async Task ChoosingAnAccount_DropsTheSharedMailboxNotice()
    {
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var team = Guid.NewGuid();
        var dflt = Imap(home); dflt.IsDefault = true;
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Graph(work), dflt, Shared(team, work)], preferredAccountId: team);
        await vm.RefreshCommand.ExecuteAsync(null);

        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == work);

        Assert.Equal(UnifiedRulesViewModel.NoRulesStatus(false), vm.StatusText);
    }

    [Fact]
    public async Task ATemplateForASharedMailbox_OpensNoEditor()
    {
        // Create Rule from Message is unavailable there, but the window must not act on such a template
        // either: opening the editor would file the rule under whichever account the picker shows.
        var work = Guid.NewGuid();
        var team = Guid.NewGuid();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, serverRules: null,
            [Graph(work), Shared(team, work)], preferredAccountId: work);
        await vm.RefreshCommand.ExecuteAsync(null);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;

        vm.NewRuleFromTemplate(new MailRule { Name = "Rule for x", FromContains = "x@y.com", AccountId = team });

        Assert.Null(editor);
        Assert.Equal(work, vm.SelectedAccount!.Id);
        Assert.Empty(client.LoadedRules);
        Assert.Equal("Rules for the shared mailbox Team are managed in Outlook.", vm.StatusText);
    }

    [Fact]
    public async Task ATemplateForAnAccountTheWindowDoesNotList_SaysSo()
    {
        // The window's account list is taken when it opens, so an account added while it is open is not in
        // it. Coming forward with no editor and no word would look like the command did nothing.
        var work = Guid.NewGuid();
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null, [Graph(work)], preferredAccountId: work);
        await vm.RefreshCommand.ExecuteAsync(null);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;

        var announced = new List<(string Text, AnnouncementCategory Category)>();
        vm.AnnouncementRequested += (t, c) => announced.Add((t, c));

        vm.NewRuleFromTemplate(new MailRule { Name = "Rule for x", FromContains = "x@y.com", AccountId = Guid.NewGuid() });

        const string expected = "The Rules Manager does not list that message's account. Close it and open it again to make a rule there.";
        Assert.Null(editor);
        Assert.Equal(expected, vm.StatusText);
        Assert.Equal((expected, AnnouncementCategory.Result), Assert.Single(announced));
    }

    [Fact]
    public void OpenedFromASharedMailbox_TheTitleNamesTheAccountShown()
    {
        // With one account there is no Account list, and focus lands on that account's first rule; the
        // title is what says whose rules these are as the window opens.
        var work = Guid.NewGuid();
        var team = Guid.NewGuid();
        var fromShared = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Graph(work), Shared(team, work)], preferredAccountId: team);
        var fromWork = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Graph(work), Shared(team, work)], preferredAccountId: work);

        Assert.Equal($"Rules Manager — {fromShared.SelectedAccount!.DisplayName}", fromShared.WindowTitle);
        Assert.Equal("Rules Manager", fromWork.WindowTitle);
    }

    [Fact]
    public void OpenedFromASharedMailbox_TheTitleFollowsTheAccountChosen()
    {
        var home = Guid.NewGuid();
        var work = Guid.NewGuid();
        var team = Guid.NewGuid();
        var dflt = Imap(home); dflt.IsDefault = true;
        var vm = new UnifiedRulesViewModel(new StubRuleService(), serverRules: null,
            [Graph(work), dflt, Shared(team, work)], preferredAccountId: team);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SelectedAccount = vm.AccountOptions.First(o => o.Id == work);

        Assert.Contains(nameof(UnifiedRulesViewModel.WindowTitle), changed);
        Assert.Equal($"Rules Manager — {vm.SelectedAccount!.DisplayName}", vm.WindowTitle);
    }

    // ── Mark as read is client-side only (#810) ─────────────────────────────

    [Fact]
    public async Task NewRule_MarkAsRead_OnGraph_RoutesToClient_AndAnnounces() // #810
    {
        // Outlook Classic can't show a server rule that marks read, and deactivates such rules, so the rule
        // that reported it (subject contains → mark as read → move) is now saved client-side.
        var a = Guid.NewGuid();
        var server = new FakeServerRules();
        var client = new StubRuleService();
        var vm = new UnifiedRulesViewModel(client, server, [Graph(a)], preferredAccountId: a);
        var announcements = new List<(string Text, AnnouncementCategory Category)>();
        vm.AnnouncementRequested += (t, c) => announcements.Add((t, c));

        var editor = await OpenNewEditorAsync(vm);
        editor.Name = "Digests"; editor.UseSubjectContains = true; editor.SubjectContains = "digest";
        editor.MarkAsRead = true;
        editor.MoveToFolder = true; editor.MoveToFolderId = "folder-id";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.DoesNotContain("create", server.Calls);
        var saved = Assert.Single(client.LoadedRules);
        Assert.Equal([RuleAction.MarkAsRead, RuleAction.MoveToFolder], saved.AllActions());
        Assert.Contains(announcements, x => x.Text == "Saving as a client-side rule." && x.Category == AnnouncementCategory.Result);
    }

    [Fact]
    public async Task EditServerRule_ThatMarksRead_IsRefusedUntilMarkAsReadIsCleared_ThenSavesWithoutIt() // #810
    {
        var a = Guid.NewGuid();
        var server = new FakeServerRules
        {
            Stored = [new ServerRuleModel { Id = "S1", DisplayName = "S1", SubjectContains = "x", MarkAsRead = true, StopProcessingRules = true }],
        };
        var vm = new UnifiedRulesViewModel(new StubRuleService(), server, [Graph(a)], preferredAccountId: a);
        await vm.RefreshCommand.ExecuteAsync(null);
        ServerRuleEditorViewModel? editor = null;
        vm.EditorRequested += e => editor = e;
        vm.SelectedRule = vm.Rules.Single();
        vm.EditRuleCommand.Execute(null);
        var closed = false;
        editor!.CloseRequested += () => closed = true;

        // As it stands, the rule is refused — never saved with the mark quietly dropped.
        editor.Name = "Renamed";
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.False(closed);
        Assert.Equal("Mark as read only works in a client-side rule, and this rule runs on the server. Remove it to save.",
                     editor.SaveError);
        Assert.DoesNotContain("update", server.Calls);

        // Cleared by the user, it saves, keeping everything else.
        editor.MarkAsRead = false;
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.True(closed);
        Assert.Contains("update", server.Calls);
        var updated = server.Stored.Single();
        Assert.False(updated.MarkAsRead);
        Assert.True(updated.StopProcessingRules);
        Assert.Equal("Renamed", updated.DisplayName);
    }
}
