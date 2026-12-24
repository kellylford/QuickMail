using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// While reading, a command acts on the message being read, whatever is selected in the list (#1469). In every
/// test "read" is open and "chosen", which is not the row next to it, is selected. Commands the window runs itself, and the menu, toolbar and
/// palette, are in MouseClickInputTests.
/// </summary>
public class MessageBeingReadTests
{
    private static readonly Guid Work = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Theory]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    [InlineData("archive", false)]
    [InlineData("archive", true)]
    [InlineData("move", false)]
    [InlineData("move", true)]
    public async Task ItIsTheOneThatGoesAndTheSelectionStays(string command, bool inATab)
    {
        var f = await Fixture.ReadingAsync(inATab);
        MailMessageSummary chosen = f.Row("chosen");

        await f.RunAsync(command);

        Assert.Equal([$"{command} read"], f.Server.Actions);
        Assert.False(f.Vm.IsMessageOpen);
        Assert.Null(f.Vm.MessageDetail);
        Assert.Equal(["first", "next", "chosen", "last"], f.Ids);
        Assert.Same(chosen, f.Vm.SelectedMessage);
        Assert.Equal(["chosen"], f.Focused);   // once: a second focus move reads the row again
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("move")]
    public async Task WhenItIsTheSelectedOneFocusGoesToTheNextMessage(string command)
    {
        var f = await Fixture.ReadingAsync(inATab: false);
        f.Vm.SelectedMessage = f.Row("read");

        await f.RunAsync(command);

        Assert.Equal([$"{command} read"], f.Server.Actions);
        Assert.Equal("next", f.Vm.SelectedMessage?.MessageId);
        Assert.Equal(["next"], f.Focused);
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("move")]
    public async Task ItIsStillTheOneWithNothingSelected(string command)
    {
        // A refresh or a filter can clear the selection while a message is open.
        var f = await Fixture.ReadingAsync(inATab: false);
        f.Vm.SelectedMessage = null;
        Assert.True(f.Vm.CanActOnSelection());

        await f.RunAsync(command);

        Assert.Equal([$"{command} read"], f.Server.Actions);
        Assert.False(f.Vm.IsMessageOpen);
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("move")]
    public async Task AfterTheListIsReloadedItsNewRowGoes(string command)
    {
        var f = await Fixture.ReadingAsync(inATab: false);
        var opened = f.Vm.OpenMessage;
        var rows = f.Vm.Messages.Select(Copy).ToList();
        f.Vm.Messages.Clear();
        foreach (var row in rows) f.Vm.Messages.Add(row);
        f.Vm.SelectedMessage = f.Row("chosen");
        Assert.NotSame(opened, f.Row("read"));

        await f.RunAsync(command);

        Assert.Equal([$"{command} read"], f.Server.Actions);
        Assert.Equal(["first", "next", "chosen", "last"], f.Ids);
        Assert.Equal("chosen", f.Vm.SelectedMessage?.MessageId);
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("move")]
    public async Task InATabAConversationSelectedInTheListIsLeftAlone(string command)
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        f.Group = [f.Row("read"), f.Row("chosen"), f.Row("last")];

        await f.RunAsync(command);

        Assert.Equal([$"{command} read"], f.Server.Actions);
        Assert.Equal(["first", "next", "chosen", "last"], f.Ids);
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("move")]
    public async Task InTheListTheWholeSelectionGoes(string command)
    {
        var f = await Fixture.ReadingAsync(inATab: false);
        f.Reading = false;
        f.Several = [f.Row("chosen"), f.Row("last")];

        await f.RunAsync(command);

        Assert.Equal([$"{command} chosen,last"], f.Server.Actions);
        Assert.Equal(["first", "read", "next"], f.Ids);
    }

    [Fact]
    public async Task InTheListASelectedConversationGoesWhole()
    {
        var f = await Fixture.ReadingAsync(inATab: false);
        f.Reading = false;
        f.Group = [f.Row("chosen"), f.Row("last")];

        await f.RunAsync("delete");

        Assert.Equal(["delete chosen,last"], f.Server.Actions);
    }

    [Theory]
    [InlineData("reply", false)]
    [InlineData("reply", true)]
    [InlineData("replyAll", false)]
    [InlineData("replyAll", true)]
    [InlineData("forward", false)]
    [InlineData("forward", true)]
    [InlineData("editAsNew", false)]
    [InlineData("editAsNew", true)]
    public async Task ItIsTheOneAnswered(string command, bool inATab)
    {
        var f = await Fixture.ReadingAsync(inATab);
        f.Group = [f.Row("chosen"), f.Row("last")];
        var composed = new List<ComposeModel>();
        f.Vm.ComposeRequested += composed.Add;

        await f.RunAsync(command);

        Assert.Contains("Subject read", Assert.Single(composed).Subject, StringComparison.Ordinal);
        Assert.Equal("chosen", f.Vm.SelectedMessage?.MessageId);   // and the list stays where it was
        Assert.True(f.Vm.IsMessageOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItIsTheOneARuleIsMadeFromAndPropertiesAreShownOf(bool inATab)
    {
        var f = await Fixture.ReadingAsync(inATab);
        var rules = new List<MailRule>();
        f.Vm.CreateRuleFromMessageRequested += (_, rule) => rules.Add(rule);
        var asked = new List<MailMessageSummary?>();
        f.Vm.MessageTargetResolver = () => { var target = f.Target(); asked.Add(target.One); return target; };
        PropertiesViewModel? shown = null;
        f.Vm.PropertiesRequested += p => shown = p;

        f.Vm.CreateRuleFromMessageOrSayWhy();
        await f.Vm.ShowPropertiesAsync(4);

        Assert.Contains("read@example.com", System.Text.Json.JsonSerializer.Serialize(Assert.Single(rules)), StringComparison.Ordinal);
        Assert.NotNull(shown);
        Assert.Contains(shown.Rows, row => row.ToString().Contains("Subject read", StringComparison.Ordinal));
        Assert.All(asked, m => Assert.Same(f.Row("read"), m));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItsConversationIsTheOneWatched(bool inATab)
    {
        var f = await Fixture.ReadingAsync(inATab);

        f.Vm.RefreshWatchTarget();

        Assert.Equal("Subject read", f.Vm.WatchTargetSubject);
        f.Reading = false;
        if (!inATab)
        {
            f.Vm.RefreshWatchTarget();
            Assert.Equal("Subject chosen", f.Vm.WatchTargetSubject);
        }
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("reply")]
    [InlineData("forward")]
    [InlineData("editAsNew")]
    public async Task ItNeverFallsBackToTheSelection(string command)
    {
        // The open message's detail has gone but the pane has not closed yet.
        var f = await Fixture.ReadingAsync(inATab: false);
        f.Vm.MessageDetail = null;
        var composed = 0;
        f.Vm.ComposeRequested += _ => composed++;
        Assert.False(f.Vm.CanActOnSelection());

        await f.RunAsync(command);

        Assert.Empty(f.Server.Actions);
        Assert.Equal(0, composed);
    }

    [Fact]
    public async Task AMoveThatEndsAfterTheUserLeftTheMessageMovesNoFocus()
    {
        var f = await Fixture.ReadingAsync(inATab: false);
        var landed = f.Server.Hold = new TaskCompletionSource();
        var move = f.RunAsync("move");
        f.Reading = false;   // Escape does not close it here: F6, say, to the folder tree

        landed.SetResult();
        await move;

        Assert.False(f.Vm.IsMessageOpen);
        Assert.Empty(f.Focused);
        Assert.Equal("chosen", f.Vm.SelectedMessage?.MessageId);
    }

    [Fact]
    public async Task InATabAMoveThatEndsWithTheUserInAnotherPaneMovesNoFocus()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        var landed = f.Server.Hold = new TaskCompletionSource();
        var move = f.RunAsync("move");
        f.InSidePane = true;   // Ctrl+2 to the folder tree

        landed.SetResult();
        await move;

        Assert.False(f.Vm.IsMessageOpen);
        Assert.Empty(f.Focused);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InATabSoItIsWhenTheMessageMovedIsTheSelectedOne(bool inAnotherPane)
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        f.Vm.SelectedMessage = f.Row("read");   // as it is after opening it from the list
        var landed = f.Server.Hold = new TaskCompletionSource();
        var move = f.RunAsync("move");
        f.InSidePane = inAnotherPane;

        landed.SetResult();
        await move;

        Assert.False(f.Vm.IsMessageOpen);
        Assert.Equal(["first", "next", "chosen", "last"], f.Ids);
        Assert.Equal("next", f.Vm.SelectedMessage?.MessageId);   // never the one that has gone
        Assert.Equal(inAnotherPane ? [] : ["next"], f.Focused);
    }

    // -- A message's tab closes when the message leaves its folder -------------

    [Theory]
    [InlineData("delete", true)]
    [InlineData("archive", true)]
    [InlineData("move", true)]
    [InlineData("delete", false)]
    [InlineData("archive", false)]
    [InlineData("move", false)]
    public async Task ItsTabClosesAndNoOther(string command, bool tabMode)
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        if (!tabMode) f.Vm.ApplySettings(new ConfigModel());   // tabs stay open; the list tab goes
        await f.ShowTabAsync("next");
        await f.ShowTabAsync("last");
        await f.ShowTabAsync("read");
        f.Reading = true;
        f.Focused.Clear();
        var said = new List<string>();
        f.Vm.AnnouncementRequested += (_, a) => said.Add(a.Text);

        await f.RunAsync(command);

        Assert.Equal([$"{command} read"], f.Server.Actions);
        Assert.Equal(["next", "last"], f.TabIds);
        Assert.Equal(tabMode, f.Vm.ActiveTab is MessageListTabViewModel);
        Assert.IsNotType<MessageTabViewModel>(f.Vm.ActiveTab);   // the list is showing, not the next tab's message
        Assert.False(f.Vm.IsMessageOpen);
        Assert.Equal(["next"], f.Focused);
        Assert.DoesNotContain(said, s => s.StartsWith("Closed tab", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("move")]
    public async Task ATabNotShowingClosesWhenItsMessageGoesFromTheList(string command)
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        await f.ShowTabAsync("next");
        f.ShowTheList();
        TabSessionViewModel? list = f.Vm.ActiveTab;
        f.Vm.SelectedMessage = f.Row("read");

        await f.RunAsync(command);

        Assert.Equal([$"{command} read"], f.Server.Actions);
        Assert.Equal(["next"], f.TabIds);
        Assert.Same(list, f.Vm.ActiveTab);
    }

    /// <summary>A message window deletes its own message, not the one in the tab on show.</summary>
    [Fact]
    public async Task DeletingAnotherMessageThatClosesThePageLeavesItsTabOpenButNotActive()
    {
        var f = await Fixture.ReadingAsync(inATab: true);

        await f.Vm.DeleteMessagesAsync([f.Row("last")]);

        Assert.Equal(["read"], f.TabIds);
        Assert.False(f.Vm.IsMessageOpen);
        Assert.IsType<MessageListTabViewModel>(f.Vm.ActiveTab);
    }

    [Theory]
    [InlineData("delete", true, "Delete may not have completed — refreshing. QuickMail could not check the server's certificate.")]
    [InlineData("archive", true, "Archive may not have completed — refreshing. QuickMail could not check the server's certificate.")]
    [InlineData("delete", false, "Delete may not have completed — refreshing.")]
    [InlineData("archive", false, "Archive may not have completed — refreshing.")]
    public async Task AFailedDeleteOrArchiveGivesTheCertificateAsTheReasonOnlyWhenItIs(string command, bool certificate, string expected)   // #1503
    {
        var f = await Fixture.ReadingAsync(inATab: false);
        f.Server.Failure = certificate
            ? new RevocationNotCheckedException(new MailKit.Security.SslHandshakeException())
            : new System.IO.IOException("dropped");
        var said = new List<string>();
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.StatusText)) said.Add(f.Vm.StatusText); };

        await f.RunAsync(command);

        Assert.Contains(expected, said);
    }

    [Fact]
    public async Task AFailedDeleteLeavesNoTabBehind()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        f.Server.FailDeletes = true;

        await f.RunAsync("delete");

        Assert.Empty(f.TabIds);
        Assert.IsType<MessageListTabViewModel>(f.Vm.ActiveTab);
    }

    /// <summary>A move ends after the user has gone to another tab: that one stays on show.</summary>
    [Fact]
    public async Task AMoveThatEndsInAnotherTabLeavesThatTabAlone()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        var landed = f.Server.Hold = new TaskCompletionSource();
        var move = f.RunAsync("move");
        await f.ShowTabAsync("next");
        TabSessionViewModel? next = f.Vm.ActiveTab;

        landed.SetResult();
        await move;

        Assert.Equal(["next"], f.TabIds);
        Assert.Same(next, f.Vm.ActiveTab);
        Assert.True(f.Vm.IsMessageOpen);
        Assert.Empty(f.Focused);
    }

    /// <summary>The server took it while it was being read, with another row selected: the page stays until it is left.</summary>
    [Fact]
    public async Task ABackgroundRemovalLeavesThePageAndItsTabClosesOnceItIsLeft()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        await f.ShowTabAsync("next");
        await f.ShowTabAsync("read");
        f.Vm.SelectedMessage = f.Row("chosen");
        TabSessionViewModel? tab = f.Vm.ActiveTab;

        f.Sync.RaiseRemoved(f.Row("read"), f.Row("next"));

        Assert.Equal(["read"], f.TabIds);   // the tab nobody is reading goes at once
        Assert.Same(tab, f.Vm.ActiveTab);
        Assert.True(f.Vm.IsMessageOpen);
        Assert.Empty(f.Focused);

        f.ShowTheList();
        f.Vm.CloseTabsNoLongerRead();   // as the window does after a change of tab

        Assert.Empty(f.TabIds);
        Assert.IsType<MessageListTabViewModel>(f.Vm.ActiveTab);
    }

    /// <summary>With its row selected, a background removal closes the message, as it did, and now its tab.</summary>
    [Fact]
    public async Task ABackgroundRemovalOfTheSelectedMessageClosesItsTab()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        f.Vm.SelectedMessage = f.Row("read");
        f.Reading = true;

        f.Sync.RaiseRemoved(f.Row("read"));

        Assert.Empty(f.TabIds);
        Assert.False(f.Vm.IsMessageOpen);
        Assert.IsType<MessageListTabViewModel>(f.Vm.ActiveTab);
        Assert.Equal(["next"], f.Focused);
    }

    /// <summary>A grouped view takes focus when its groups change. Here they don't, so it has to be asked for.</summary>
    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    [InlineData("move")]
    public async Task InAGroupedViewWithNoRowToRemoveFocusIsStillSentToTheList(string command)
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        f.Vm.ViewMode = ViewMode.Conversations;
        var asked = 0;
        f.Vm.MessagePanelFocusRequested += afterMove => { asked++; Assert.Equal(command == "move", afterMove); };
        MailMessageSummary row = f.Row("read");
        f.Vm.Messages.Remove(row);
        Assert.True(f.Vm.IsMessageOpen);

        // The message itself: with no row, the command has nothing to look up.
        if (command == "delete") await f.Vm.DeleteMessagesAsync([row]);
        else if (command == "archive") await f.Vm.ArchiveMessagesAsync([row]);
        else await f.Vm.MoveSelectedMessagesToFolderAsync([row], Server.Folder("Projects"));

        Assert.Empty(f.TabIds);
        Assert.Equal(1, asked);
    }

    /// <summary>With no row left to land on, focus goes to the list itself, once, not into the page that closed.</summary>
    [Theory]
    [InlineData("delete", true)]
    [InlineData("delete", false)]
    [InlineData("archive", true)]
    [InlineData("archive", false)]
    [InlineData("move", true)]
    [InlineData("move", false)]
    public async Task TheOnlyMessageLeavingWhileItIsReadSendsFocusToTheEmptyList(string command, bool inATab)
    {
        var f = await Fixture.ReadingAsync(inATab);
        foreach (var other in f.Vm.Messages.Where(m => m.MessageId != "read").ToList()) f.Vm.Messages.Remove(other);
        f.Vm.SelectedMessage = f.Row("read");
        var asked = 0;
        f.Vm.MessagePanelFocusRequested += _ => asked++;

        await f.RunAsync(command);

        Assert.Empty(f.Vm.Messages);
        Assert.Equal(1, asked + f.Focused.Count);
    }

    /// <summary>A grouped view's rebuild gives focus to its empty tree. Asked for as well, it would go to the row that is leaving first.</summary>
    [Theory]
    [InlineData("delete")]
    [InlineData("archive")]
    public async Task TheOnlyMessageLeavingAGroupedViewAsksForNoFocus(string command)
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        foreach (var other in f.Vm.Messages.Where(m => m.MessageId != "read").ToList()) f.Vm.Messages.Remove(other);
        f.Vm.ViewMode = ViewMode.Conversations;
        f.Vm.SelectedMessage = f.Row("read");
        var asked = 0;
        f.Vm.MessagePanelFocusRequested += _ => asked++;

        await f.RunAsync(command);

        Assert.Empty(f.Vm.Messages);
        Assert.Equal(0, asked);
    }

    /// <summary>The same for a tab's message moved from another folder, with the folder that is open empty.</summary>
    [Fact]
    public async Task AMoveFromATabOverAnEmptyListSendsFocusToTheList()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        MailMessageSummary row = f.Row("read");
        f.Vm.SelectedMessage = null;
        f.Vm.Messages.Clear();
        var asked = new List<bool>();
        f.Vm.MessagePanelFocusRequested += asked.Add;

        await f.Vm.MoveSelectedMessagesToFolderAsync([row], Server.Folder("Projects"));

        Assert.Empty(f.TabIds);
        Assert.Equal([true], asked);
        Assert.Empty(f.Focused);
    }

    /// <summary>Opened again from the list, the message is there after all, and its tab stays when it is left.</summary>
    [Fact]
    public async Task ATabOpenedAgainFromTheListIsNoLongerWaitingToClose()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        MailMessageSummary row = f.Row("read");
        f.Sync.RaiseRemoved(row);
        Assert.Equal(["read"], f.TabIds);

        f.Vm.OpenMessageTab(row);
        f.ShowTheList();
        f.Vm.CloseTabsNoLongerRead();

        Assert.Equal(["read"], f.TabIds);
    }

    /// <summary>
    /// The folder is open before its rows are listed, so the last folder's are still there to press Enter on: in
    /// online mode until the server answers, otherwise until the store is read.
    /// </summary>
    [Fact]
    public async Task AReceivedMessageOpenedWhileDraftsLoadsIsNotADraft()
    {
        var f = await Fixture.ReadingAsync(inATab: false, onlineMode: true);
        var composed = new List<ComposeModel>();
        f.Vm.ComposeRequested += composed.Add;
        MailMessageSummary received = f.Row("next");
        var loaded = f.Server.HoldDrafts = new TaskCompletionSource();

        await f.Vm.SelectFolderCommand.ExecuteAsync(Server.Folder("Drafts", SpecialFolderKind.Drafts));
        Assert.True(f.Vm.IsSelectedFolderDrafts);
        Assert.Contains(received, f.Vm.Messages);

        Assert.False(f.Vm.ReopensInCompose(new MessageTarget([received], FolderTreeFocused: false)));
        await f.Vm.OpenDraftCommand.ExecuteAsync(received);
        Assert.Empty(composed);

        loaded.SetResult();
        for (var i = 0; i < 200 && f.Vm.Messages.All(m => m.MessageId != "draft"); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        MailMessageSummary draft = f.Row("draft");
        Assert.True(f.Vm.ReopensInCompose(new MessageTarget([draft], FolderTreeFocused: false)));
        await f.Vm.ReopenInComposeAsync(draft);
        Assert.Equal("draft", Assert.Single(composed).DraftMessageId);
    }

    [Fact]
    public async Task OpeningItInAWindowWithTheDraftsFolderOpenDoesNotMakeItADraft()
    {
        var f = await Fixture.ReadingAsync(inATab: true);
        await f.Vm.SelectFolderCommand.ExecuteAsync(Server.Folder("Drafts", SpecialFolderKind.Drafts));
        Assert.True(f.Vm.IsSelectedFolderDrafts);
        if (!f.Vm.IsMessageOpen)
        {
            await f.Vm.ShowTabMessageAsync(Assert.IsType<MessageTabViewModel>(f.Vm.ActiveTab));
            f.Vm.IsMessageOpen = true;
        }

        MessageTarget target = f.Vm.CurrentMessageTarget();
        Assert.True(target.IsOpenMessage);
        Assert.Equal("read", target.One?.MessageId);
        Assert.False(f.Vm.ReopensInCompose(target));

        // A row of that folder is a draft, and so is a message being read that is in it.
        MailMessageSummary draft = Msg("draft", 0);
        draft.FolderName = "Drafts";
        Assert.True(f.Vm.ReopensInCompose(new MessageTarget([draft], FolderTreeFocused: false)));
        Assert.True(f.Vm.ReopensInCompose(new MessageTarget([draft], FolderTreeFocused: false, IsOpenMessage: true)));
    }

    [Fact]
    public async Task ADraftOpenedInComposeIsTheOneGivenNotTheOneSelected()
    {
        var f = await Fixture.ReadingAsync(inATab: false);
        ComposeModel? composed = null;
        f.Vm.ComposeRequested += m => composed = m;

        MailMessageSummary draft = Msg("draft", 0);
        draft.FolderName = "Drafts";

        await f.Vm.ReopenInComposeAsync(draft);

        Assert.Equal("draft", composed?.DraftMessageId);
        Assert.Equal("chosen", f.Vm.SelectedMessage?.MessageId);
    }

    private static MailMessageSummary Copy(MailMessageSummary m) => new()
    {
        MessageId = m.MessageId, AccountId = m.AccountId, FolderName = m.FolderName,
        From = m.From, Subject = m.Subject, Date = m.Date, IsRead = m.IsRead,
    };

    private static MailMessageSummary Msg(string id, int hoursAgo) => new()
    {
        MessageId = id, AccountId = Work, FolderName = "INBOX", From = $"{id}@example.com", Subject = $"Subject {id}",
        IsRead = true, Date = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero).AddHours(-hoursAgo),
    };

    private sealed class Fixture
    {
        public required MainViewModel Vm { get; init; }
        public required Server Server { get; init; }
        /// <summary>Focus is in the message; what the window works out from the focused element.</summary>
        public bool Reading { get; set; } = true;
        /// <summary>Focus is in the folder tree, say.</summary>
        public bool InSidePane { get; set; }
        public required StubSyncService Sync { get; init; }
        public IEnumerable<string> TabIds => Vm.OpenTabs.OfType<MessageTabViewModel>().Select(t => t.Summary.MessageId);

        /// <summary>Opens a message's tab, or goes back to it, and loads it as the window does.</summary>
        public async Task ShowTabAsync(string id)
        {
            Vm.OpenMessageTab(Row(id));
            await Vm.ShowTabMessageAsync(Assert.IsType<MessageTabViewModel>(Vm.ActiveTab));
            Vm.IsMessageOpen = true;
        }

        /// <summary>Goes to the message list's tab, as the window does.</summary>
        public void ShowTheList()
        {
            Assert.True(Vm.ActivateMessageListTab());
            Vm.IsMessageOpen = false;
            Vm.MessageDetail = null;
        }

        public IReadOnlyList<MailMessageSummary>? Group { get; set; }
        public IReadOnlyList<MailMessageSummary>? Several { get; set; }
        /// <summary>The row selected each time focus was asked for.</summary>
        public List<string?> Focused { get; } = [];

        public MailMessageSummary Row(string id) => Vm.Messages.Single(m => m.MessageId == id);
        public IEnumerable<string> Ids => Vm.Messages.Select(m => m.MessageId);

        /// <summary>As the window's own resolver, with focus and the tree's selection given.</summary>
        public MessageTarget Target() => Vm.MessageTargetFor(
            Reading,
            Group is null ? null : (new ConversationGroup { NormalizedSubject = "Thread", Messages = Group }, Group),
            () => Several ?? (Vm.SelectedMessage is { } m ? [m] : []), folderTreeFocused: false);

        public static async Task<Fixture> ReadingAsync(bool inATab, bool onlineMode = false)
        {
            var server = new Server();
            var sync = new StubSyncService();
            var vm = new MainViewModel(
                server, new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(), new StubOAuthService(),
                sync, new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
                new StubRuleService(), new StubSmtpService(), onlineMode: onlineMode);
            // Not a password account: the stub has none, and without a connection no folder is known.
            vm.Accounts.Add(new AccountModel
            {
                Id = Work, AccountName = "Work", Username = "work@example.com", AuthType = AuthType.OAuth2Microsoft,
            });
            await vm.ConnectAllAccountsAsync();
            await vm.SelectFolderCommand.ExecuteAsync(Server.Folder("INBOX", SpecialFolderKind.Inbox));
            for (var i = 0; i < 200 && (vm.IsBusy || vm.Messages.Count == 0); i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            var f = new Fixture { Vm = vm, Server = server, Sync = sync };
            Assert.Equal(["first", "read", "next", "chosen", "last"], f.Ids);

            if (inATab)
            {
                vm.ApplySettings(new ConfigModel { Windowing = new WindowingPreferences { MessageOpenMode = MessageOpenMode.Tab } });
                vm.OpenMessageTab(f.Row("read"));
                await vm.ShowTabMessageAsync(Assert.IsType<MessageTabViewModel>(vm.ActiveTab));
                vm.IsMessageOpen = true;
                Assert.False(vm.IsMessageListAreaVisible);
                f.Reading = false;   // focus nowhere, say: the message covers the list
            }
            else await vm.SelectMessageCommand.ExecuteAsync(f.Row("read"));
            Assert.Same(f.Row("read"), vm.OpenMessage);

            vm.SelectedMessage = f.Row("chosen");
            vm.MessageTargetResolver = f.Target;
            vm.ReadingPaneHasFocusQuery += () => f.Reading;
            vm.SidePaneHasFocusQuery += () => f.InSidePane;
            vm.MessageListFocusNowRequested += () => { f.Focused.Add(vm.SelectedMessage?.MessageId); return true; };
            vm.MessageListFocusRequested += () => f.Focused.Add("later: " + vm.SelectedMessage?.MessageId);
            return f;
        }

        public Task RunAsync(string command) => command switch
        {
            "delete"    => Vm.DeleteMessageCommand.ExecuteAsync(null),
            "archive"   => Vm.ArchiveMessageCommand.ExecuteAsync(null),
            // As the window's Move to Folder, once a folder has been picked.
            "move"      => Vm.MoveSelectedMessagesToFolderAsync(Vm.CurrentMessageTarget().Messages, Server.Folder("Projects")),
            "reply"     => Vm.ReplyCommand.ExecuteAsync(null),
            "replyAll"  => Vm.ReplyAllCommand.ExecuteAsync(null),
            "forward"   => Vm.ForwardCommand.ExecuteAsync(null),
            "editAsNew" => Vm.EditAsNewMessageCommand.ExecuteAsync(null),
            _           => throw new ArgumentOutOfRangeException(nameof(command), command, "no such command"),
        };
    }

    private sealed class Server : StubImapMailServiceBase
    {
        private readonly List<MailMessageSummary> _mail = [Msg("first", 0), Msg("read", 1), Msg("next", 2), Msg("chosen", 3), Msg("last", 4)];

        /// <summary>What was asked for, and of which messages.</summary>
        public List<string> Actions { get; } = [];
        public TaskCompletionSource? Hold { get; set; }
        public bool FailDeletes { get; set; }
        public Exception? Failure { get; set; }
        /// <summary>Set, listing the Drafts folder waits for it, and then finds one draft.</summary>
        public TaskCompletionSource? HoldDrafts { get; set; }

        public static MailFolderModel Folder(string name, SpecialFolderKind kind = SpecialFolderKind.None) =>
            new() { AccountId = Work, FullName = name, DisplayName = name, Kind = kind };

        public override Task MoveToTrashBatchAsync(Guid accountId, string folderName, IList<string> messageIds, CancellationToken ct = default)
        {
            Actions.Add("delete " + string.Join(',', messageIds));
            if (Failure is not null) return Task.FromException(Failure);
            return FailDeletes ? Task.FromException(new InvalidOperationException("no")) : Task.CompletedTask;
        }

        public override Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds, string destinationFolder, CancellationToken ct = default)
        {
            Actions.Add((destinationFolder == "Archive" ? "archive " : "move ") + string.Join(',', messageIds));
            if (Failure is not null) return Task.FromException(Failure);
            return Hold?.Task ?? Task.CompletedTask;
        }

        public override Task<MailMessageDetail> GetMessageDetailAsync(Guid accountId, string folderName, string messageId, CancellationToken ct = default) =>
            Task.FromResult(new MailMessageDetail
            {
                AccountId = accountId, FolderName = folderName, MessageId = messageId,
                From = $"{messageId}@example.com", Subject = $"Subject {messageId}",
            });

        public override Task<List<MailFolderModel>> GetFoldersAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult<List<MailFolderModel>>([Folder("INBOX", SpecialFolderKind.Inbox), Folder("Archive", SpecialFolderKind.Archive),
                                                    Folder("Trash", SpecialFolderKind.Trash), Folder("Drafts", SpecialFolderKind.Drafts),
                                                    Folder("Projects")]);

        public override Task<List<MailMessageSummary>> GetMessageSummariesAsync(Guid accountId, string folderName, int maxMessages, CancellationToken ct = default) =>
            ListAsync(folderName);

        public override Task<List<MailMessageSummary>> GetMessagesSinceDateAsync(Guid accountId, string folderName, DateTime since, CancellationToken ct = default) =>
            ListAsync(folderName);

        private async Task<List<MailMessageSummary>> ListAsync(string folderName)
        {
            if (folderName != "Drafts" || HoldDrafts is null) return _mail.Select(Copy).ToList();
            await HoldDrafts.Task;
            MailMessageSummary draft = Msg("draft", 0);
            draft.FolderName = folderName;
            return [draft];
        }
    }
}
