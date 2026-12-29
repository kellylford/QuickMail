using System;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Tab management on <see cref="MainViewModel"/>, deferred from PR #38 (issue #40).
///
/// Two distinct arrangements are covered, because they behave differently and both ship:
///
/// <list type="bullet">
/// <item><b>Tab mode</b> — a permanent <see cref="MessageListTabViewModel"/> sits at index 0.
/// The strip never hides, tabs never move left of index 0, and closing the last message tab
/// falls back to the list tab rather than to nothing.</item>
/// <item><b>Reading-pane mode</b> — no list tab exists, but message tabs can still be opened
/// (e.g. the explicit "open in tab" command). Closing the last one leaves no active tab and
/// hides the strip.</item>
/// </list>
///
/// Getting these two confused is the likely regression, so every test states which it is in.
/// </summary>
public class MainViewModelTabTests
{
    private static MailMessageSummary Msg(string id, string subject = "subject", Guid? accountId = null) => new()
    {
        MessageId  = id,
        AccountId  = accountId ?? Guid.Empty,
        FolderName = "INBOX",
        Subject    = subject,
    };

    private static MainViewModel MakeVm(MessageOpenMode mode, StubLocalStoreService? store = null)
    {
        var config = new StubConfigService();
        var model = config.Load();
        model.Windowing.MessageOpenMode = mode;
        config.Save(model); // MainViewModel reads Windowing.MessageOpenMode in its constructor.

        return new MainViewModel(
            new StubImapMailService(), new StubAccountService(), new StubCredentialService(),
            store ?? new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(), config,
            new StubCommandRegistry(), new StubViewService(), new StubRuleService(), new StubSmtpService());
    }

    private static MainViewModel TabMode()        => MakeVm(MessageOpenMode.Tab);
    private static MainViewModel ReadingPaneMode() => MakeVm(MessageOpenMode.ReadingPane);

    private static int MessageTabCount(MainViewModel vm) => vm.OpenTabs.OfType<MessageTabViewModel>().Count();

    // ── Construction ─────────────────────────────────────────────────────────────

    [Fact]
    public void TabMode_SeedsThePermanentMessageListTabAtIndexZero()
    {
        var vm = TabMode();

        Assert.Single(vm.OpenTabs);
        Assert.IsType<MessageListTabViewModel>(vm.OpenTabs[0]);
        Assert.Same(vm.OpenTabs[0], vm.ActiveTab);
        Assert.True(vm.ShowTabStrip);
    }

    [Fact]
    public void ReadingPaneMode_HasNoTabsAndNoStrip()
    {
        var vm = ReadingPaneMode();

        Assert.Empty(vm.OpenTabs);
        Assert.Null(vm.ActiveTab);
        Assert.False(vm.ShowTabStrip);
    }

    // ── OpenMessageTab ───────────────────────────────────────────────────────────

    [Fact]
    public void OpenMessageTab_AddsTabAndActivatesIt()
    {
        var vm = ReadingPaneMode();

        vm.OpenMessageTab(Msg("1", "hello"));

        var tab = Assert.IsType<MessageTabViewModel>(Assert.Single(vm.OpenTabs));
        Assert.Same(tab, vm.ActiveTab);
        Assert.Equal("hello", tab.Title);
        Assert.True(vm.ShowTabStrip);
    }

    [Fact]
    public void OpenMessageTab_CarriesSourceFolderAndAccount()
    {
        var vm = ReadingPaneMode();
        var accountId = Guid.NewGuid();

        vm.OpenMessageTab(Msg("1", accountId: accountId));

        var tab = Assert.IsType<MessageTabViewModel>(vm.OpenTabs[0]);
        Assert.Equal("INBOX", tab.SourceFolderName);
        Assert.Equal(accountId, tab.AccountId);
    }

    [Fact]
    public void OpenMessageTab_SameMessageTwice_ActivatesExistingInsteadOfDuplicating()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var first = vm.OpenTabs[0];

        vm.OpenMessageTab(Msg("1")); // already open

        Assert.Equal(2, MessageTabCount(vm));
        Assert.Same(first, vm.ActiveTab);
    }

    [Fact]
    public void OpenMessageTab_SameIdOnDifferentAccounts_OpensSeparateTabs()
    {
        // The dedupe key is (MessageId, AccountId): IMAP UIDs are only unique within a mailbox,
        // so two accounts can legitimately both have a message with the same id.
        var vm = ReadingPaneMode();

        vm.OpenMessageTab(Msg("1", accountId: Guid.NewGuid()));
        vm.OpenMessageTab(Msg("1", accountId: Guid.NewGuid()));

        Assert.Equal(2, MessageTabCount(vm));
    }

    [Fact]
    public void OpenMessageTab_InTabMode_KeepsListTabFirst()
    {
        var vm = TabMode();

        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));

        Assert.IsType<MessageListTabViewModel>(vm.OpenTabs[0]);
        Assert.Equal(3, vm.OpenTabs.Count);
    }

    // ── CloseTab ─────────────────────────────────────────────────────────────────

    [Fact]
    public void CloseTab_RemovesTheTab()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var first = vm.OpenTabs[0];

        vm.CloseTab(first);

        Assert.Single(vm.OpenTabs);
        Assert.DoesNotContain(first, vm.OpenTabs);
    }

    /// <summary>With focus in the message the window's own announcement is not heard, so the caller says it, and
    /// only the caller.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingATabIsSaidOnceTheCallersWayIfItHasOne(bool callerSays)
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var first = vm.OpenTabs[0];
        var announced = new System.Collections.Generic.List<string>();
        var said = new System.Collections.Generic.List<string>();
        vm.AnnouncementRequested += (_, args) => announced.Add(args.Text);

        vm.CloseTab(first, callerSays ? said.Add : null);

        Assert.Equal($"Closed tab: {first.Title}. 1 tab remaining.", Assert.Single(callerSays ? said : announced));
        Assert.Empty(callerSays ? announced : said);
    }

    [Fact]
    public void CloseTab_ActivatesTheTabThatTookItsPosition()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.OpenMessageTab(Msg("3"));
        var middle = vm.OpenTabs[1];
        var third  = vm.OpenTabs[2];
        vm.ActiveTab = middle;

        vm.CloseTab(middle);

        // Index 1 is now the tab that was third — focus stays put rather than jumping to an end.
        Assert.Same(third, vm.ActiveTab);
    }

    [Fact]
    public void CloseTab_ClosingTheLastPositionActivatesTheNewLastTab()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var first = vm.OpenTabs[0];
        var last  = vm.OpenTabs[1];
        vm.ActiveTab = last;

        vm.CloseTab(last);

        Assert.Same(first, vm.ActiveTab);
    }

    // A list bound to ActiveTab clears its selection, and so ActiveTab, when the selected item is removed. The strip
    // was bound that way, and closing a tab left nothing active in the app. Kept so that nothing relies on it.
    private static void BindAStrip(MainViewModel vm) => vm.OpenTabs.CollectionChanged += (_, _) =>
    {
        if (vm.ActiveTab is { } active && !vm.OpenTabs.Contains(active)) vm.ActiveTab = null;
    };

    [Theory]
    [InlineData(MessageOpenMode.Tab, 0, "2")]
    [InlineData(MessageOpenMode.Tab, 1, "3")]
    [InlineData(MessageOpenMode.Tab, 2, "2")]
    [InlineData(MessageOpenMode.ReadingPane, 0, "2")]
    [InlineData(MessageOpenMode.ReadingPane, 1, "3")]
    [InlineData(MessageOpenMode.ReadingPane, 2, "2")]
    public void ClosingATabWithTheStripBoundActivatesTheNextMessage(MessageOpenMode mode, int closed, string expected)
    {
        var vm = MakeVm(mode);
        foreach (var id in new[] { "1", "2", "3" }) vm.OpenMessageTab(Msg(id));
        BindAStrip(vm);
        vm.ActiveTab = vm.OpenTabs.OfType<MessageTabViewModel>().ElementAt(closed);
        var shown = new System.Collections.Generic.List<TabSessionViewModel?>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.ActiveTab)) shown.Add(vm.ActiveTab); };

        vm.CloseTab(vm.ActiveTab);

        Assert.Equal(expected, Assert.IsType<MessageTabViewModel>(vm.ActiveTab).Summary.MessageId);
        Assert.Same(vm.ActiveTab, Assert.Single(shown));   // one change of tab, so one focus move
        Assert.Equal(2, MessageTabCount(vm));
    }

    [Theory]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void ClosingTheOnlyMessageTabSelectsItsRow(MessageOpenMode mode)
    {
        var vm = MakeVm(mode);
        MailMessageSummary read = Msg("1"), other = Msg("2");
        vm.Messages.Add(other);
        vm.Messages.Add(read);
        vm.OpenMessageTab(read);
        BindAStrip(vm);
        vm.SelectedMessage = other;

        vm.CloseTab(vm.ActiveTab!);

        Assert.Same(read, vm.SelectedMessage);
        Assert.Equal(mode == MessageOpenMode.Tab, vm.ActiveTab is MessageListTabViewModel);
        Assert.Equal(0, MessageTabCount(vm));
    }

    [Theory]
    [InlineData(MessageOpenMode.Tab)]
    [InlineData(MessageOpenMode.ReadingPane)]
    public void MovingATabToAWindowShowsTheListNotTheNextTab(MessageOpenMode mode)
    {
        var vm = MakeVm(mode);
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        BindAStrip(vm);
        var focusLeft = new System.Collections.Generic.List<bool>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.ActiveTab)) focusLeft.Add(vm.IsLeavingTabWithoutFocus); };

        vm.CloseTabMovingToWindow((MessageTabViewModel)vm.ActiveTab!);

        Assert.False(vm.ActiveTab is MessageTabViewModel);
        Assert.Equal(1, MessageTabCount(vm));
        Assert.True(Assert.Single(focusLeft));
        Assert.False(vm.IsLeavingTabWithoutFocus);
    }

    /// <summary>In reading-pane mode a message opened from the list makes the tab it covers inactive, so closing that
    /// tab leaves the message, and choosing it shows its own again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessageOpenedOverATabStaysWhenThatTabCloses(bool anotherTab)
    {
        var vm = MakeVm(MessageOpenMode.ReadingPane);
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary behind = Msg("1", accountId: vm.SelectedAccount.Id), read = Msg("2", accountId: vm.SelectedAccount.Id);
        vm.Messages.Add(behind);
        vm.Messages.Add(read);
        if (anotherTab) vm.OpenMessageTab(Msg("3", accountId: vm.SelectedAccount.Id));
        vm.OpenMessageTab(behind);
        BindAStrip(vm);
        var tab = (MessageTabViewModel)vm.ActiveTab!;
        await vm.ShowTabMessageAsync(tab);
        await vm.SelectMessageCommand.ExecuteAsync(behind);
        Assert.Same(tab, vm.ActiveTab);   // its own message, opened from the list
        var inPlace = new System.Collections.Generic.List<bool>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.ActiveTab)) inPlace.Add(vm.IsLeavingTabOpen); };

        await vm.SelectMessageCommand.ExecuteAsync(read);

        Assert.Null(vm.ActiveTab);
        Assert.Contains(tab, vm.OpenTabs);
        Assert.True(Assert.Single(inPlace));
        Assert.False(vm.IsLeavingTabOpen);
        var detail = vm.MessageDetail;
        Assert.NotNull(detail);

        vm.CloseTab(tab);

        Assert.True(vm.IsMessageOpen);
        Assert.Same(detail, vm.MessageDetail);
        Assert.Same(read, vm.SelectedMessage);
        Assert.Null(vm.ActiveTab);
        Assert.Equal(anotherTab ? 1 : 0, MessageTabCount(vm));
    }

    /// <summary>A message still loading when the list takes its tab's place is dropped. It used to open over the list,
    /// empty, and be marked read, as the closed tab's row had just been selected.</summary>
    [Theory]
    [InlineData(MessageOpenMode.Tab, "close")]
    [InlineData(MessageOpenMode.Tab, "to the list")]
    [InlineData(MessageOpenMode.Tab, "to a window")]
    [InlineData(MessageOpenMode.ReadingPane, "close")]
    [InlineData(MessageOpenMode.ReadingPane, "to a window")]
    public async Task AMessageStillLoadingIsDroppedWhenTheListTakesItsTabsPlace(MessageOpenMode mode, string way)
    {
        var loading = new TaskCompletionSource();
        var store = new StubLocalStoreService { HoldDetails = loading };
        var vm = MakeVm(mode, store);
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        var message = Msg("1", accountId: vm.SelectedAccount.Id);
        vm.Messages.Add(message);
        vm.OpenMessageTab(message);
        var tab = (MessageTabViewModel)vm.ActiveTab!;
        var load = vm.ShowTabMessageAsync(tab);
        Assert.True(vm.IsBusy);
        Assert.Equal("Loading message…", vm.StatusText);

        switch (way)
        {
            case "close": vm.CloseTab(tab); break;
            case "to the list": vm.ActivateMessageListTab(); break;
            default: vm.CloseTabMovingToWindow(tab); break;
        }

        Assert.False(vm.IsBusy);
        Assert.Equal("", vm.StatusText);
        loading.SetResult();
        await load;
        Assert.False(vm.IsMessageOpen);
        Assert.Null(vm.MessageDetail);
        Assert.False(message.IsRead);
        Assert.True(tab.IsOpening);   // so going back to it opens it
        Assert.Equal("", vm.StatusText);
    }

    /// <summary>An arrow key in the list used to drop the message without a word (#1555). A tab's message can be one that
    /// is not in the list.</summary>
    [Theory]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    [InlineData(MessageOpenMode.Tab, true)]
    [InlineData(MessageOpenMode.Tab, false)]
    public async Task SelectingAnotherRowDuringTheLoadDoesNotStopIt(MessageOpenMode mode, bool isInTheList)
    {
        var loading = new TaskCompletionSource();
        var vm = MakeVm(mode, new StubLocalStoreService { HoldDetails = loading });
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary opened = Msg("1", accountId: vm.SelectedAccount.Id), row = Msg("2", accountId: vm.SelectedAccount.Id);
        if (isInTheList) vm.Messages.Add(opened);
        vm.Messages.Add(row);
        var load = StartLoading(vm, opened, mode);

        vm.SelectedMessage = row;
        loading.SetResult();
        await load;

        Assert.True(vm.IsMessageOpen);
        Assert.Same(opened, vm.OpenMessage);
        Assert.Same(row, vm.SelectedMessage);
        Assert.True(opened.IsRead);
        Assert.False(row.IsRead);
        Assert.Equal("Message loaded.", vm.StatusText);
        Assert.False(vm.IsBusy);
    }

    /// <summary>The message has gone from the list, or the list is another folder's. It does not open, which is said when
    /// nothing the user did explains it, and nothing goes on saying that it is loading.</summary>
    [Theory]
    [InlineData(MessageOpenMode.ReadingPane, false)]
    [InlineData(MessageOpenMode.Tab, false)]
    [InlineData(MessageOpenMode.ReadingPane, true)]
    [InlineData(MessageOpenMode.Tab, true)]
    public async Task AMessageThatLeavesTheListDuringItsLoadDoesNotOpen(MessageOpenMode mode, bool opensAnotherFolder)
    {
        var loading = new TaskCompletionSource();
        var vm = MakeVm(mode, new StubLocalStoreService { HoldDetails = loading });
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary opened = Msg("1", accountId: vm.SelectedAccount.Id), row = Msg("2", accountId: vm.SelectedAccount.Id);
        vm.Messages.Add(opened);
        vm.Messages.Add(row);
        var said = new List<string>();
        vm.MessageLoadFailed += said.Add;
        var load = StartLoading(vm, opened, mode);

        vm.SelectedMessage = row;
        vm.Messages.Remove(opened);
        if (opensAnotherFolder) vm.SelectedFolder = new MailFolderModel { AccountId = opened.AccountId, FullName = "Other", DisplayName = "Other" };
        loading.SetResult();
        await load;

        // Someone who has gone to another folder has left it, and hears about that instead.
        Assert.Equal(opensAnotherFolder ? [] : [MainViewModel.MessageLeftTheList], said);

        Assert.False(vm.IsMessageOpen);
        Assert.Null(vm.MessageDetail);
        Assert.False(opened.IsRead);
        Assert.Equal(opensAnotherFolder ? "" : MainViewModel.MessageLeftTheList, vm.StatusText);
        Assert.False(vm.IsBusy);
        Assert.False(vm.IsLoadingMessage);
    }

    [Theory]
    [InlineData(MessageOpenMode.ReadingPane)]
    [InlineData(MessageOpenMode.Tab)]
    public async Task ASecondMessageOpenedDuringTheLoadWins(MessageOpenMode mode)
    {
        var loading = new TaskCompletionSource();
        var vm = MakeVm(mode, new StubLocalStoreService { HoldDetails = loading });
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary first = Msg("1", accountId: vm.SelectedAccount.Id), second = Msg("2", accountId: vm.SelectedAccount.Id);
        vm.Messages.Add(first);
        vm.Messages.Add(second);
        var load = StartLoading(vm, first, mode);

        vm.SelectedMessage = second;
        var next = StartLoading(vm, second, mode);
        loading.SetResult();
        await Task.WhenAll(load, next);

        Assert.Same(second, vm.OpenMessage);
        Assert.False(first.IsRead);
        Assert.True(second.IsRead);
        Assert.False(vm.IsBusy);
    }

    private static Task StartLoading(MainViewModel vm, MailMessageSummary message, MessageOpenMode mode)
    {
        if (mode != MessageOpenMode.Tab) return vm.SelectMessageCommand.ExecuteAsync(message);
        vm.OpenMessageTab(message);
        return vm.ShowTabMessageAsync((MessageTabViewModel)vm.ActiveTab!);
    }

    /// <summary>
    /// In a tab the message covers the list as it arrives. Until it has focus, the last row the user heard is what a
    /// command acts on, unless they are in the message's header fields.
    /// </summary>
    [Theory]
    [InlineData(false, "2")]
    [InlineData(true, "1")]
    public async Task AMessageThatCoversTheUsersRowIsNotActedOnUntilTheyAreInIt(bool reading, string expected)
    {
        var vm = MakeVm(MessageOpenMode.Tab);
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary opened = Msg("1", accountId: vm.SelectedAccount.Id), row = Msg("2", accountId: vm.SelectedAccount.Id);
        vm.Messages.Add(opened);
        vm.Messages.Add(row);
        await StartLoading(vm, opened, MessageOpenMode.Tab);
        vm.SelectedMessage = row;
        Assert.False(vm.IsMessageListAreaVisible);

        var target = vm.MessageTargetFor(reading, null, () => [row], folderTreeFocused: false, isListCovered: true);

        Assert.Equal(expected, Assert.Single(target.Messages).MessageId);
        Assert.Equal(reading, target.IsOpenMessage);
    }

    /// <summary>
    /// The user has gone to a tab whose message is still loading, and focus is in no pane. What a grouped tree has selected
    /// is what they left behind (#1555).
    /// </summary>
    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "2")]
    public async Task WhileATabLoadsAndFocusIsNowhereItsMessageIsWhatACommandActsOn(bool isNowhere, string expected)
    {
        var loading = new TaskCompletionSource();
        var vm = MakeVm(MessageOpenMode.Tab, new StubLocalStoreService { HoldDetails = loading });
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary opened = Msg("1", accountId: vm.SelectedAccount.Id), left = Msg("2", accountId: vm.SelectedAccount.Id);
        vm.Messages.Add(opened);
        vm.Messages.Add(left);
        var load = StartLoading(vm, opened, MessageOpenMode.Tab);

        var target = vm.MessageTargetFor(false, (new object(), [left]), () => [left], folderTreeFocused: false, isNowhere: isNowhere);

        Assert.Equal(expected, Assert.Single(target.Messages).MessageId);
        loading.SetResult();
        await load;
    }

    // ── What a menu or the palette was opened on (#1555) ────────────────────

    [Fact]
    public void WhatAMenuWasOpenedOnIsActedOnAsTheRowsItIsNow()
    {
        var vm = MakeVm(MessageOpenMode.Tab);
        var account = Guid.NewGuid();
        MailMessageSummary first = Msg("1", accountId: account), second = Msg("2", accountId: account), other = Msg("3", accountId: account);
        MailMessageSummary secondAgain = Msg("2", accountId: account);
        vm.Messages.Add(secondAgain);   // the list has been filled again, and the first has gone
        vm.Messages.Add(other);
        vm.SelectedMessage = other;

        var target = vm.StillThere(new MessageTarget([first, second], FolderTreeFocused: false) { One = first });

        Assert.Same(secondAgain, Assert.Single(target.Messages));
        Assert.Same(secondAgain, target.One);
    }

    /// <summary>Not on the row that took its place, nor, from the folder tree, on the whole folder.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenWhatAMenuWasOpenedOnHasGoneACommandActsOnNothing(bool inTheFolderTree)
    {
        var vm = MakeVm(MessageOpenMode.Tab);
        var account = Guid.NewGuid();
        MailMessageSummary gone = Msg("1", accountId: account), other = Msg("2", accountId: account);
        vm.Messages.Add(other);
        vm.SelectedMessage = other;

        var target = vm.StillThere(new MessageTarget([gone], inTheFolderTree));

        Assert.Empty(target.Messages);
        Assert.Empty(target.ForMarkAsRead([other]));
    }

    [Fact]
    public void AMenuOpenedInTheFolderTreeWithNothingSelectedIsStillAboutTheFolder()
    {
        var vm = MakeVm(MessageOpenMode.Tab);
        MailMessageSummary other = Msg("2", accountId: Guid.NewGuid());
        vm.Messages.Add(other);

        Assert.Same(other, Assert.Single(vm.StillThere(new MessageTarget([], FolderTreeFocused: true)).ForMarkAsRead([other])));
    }

    /// <summary>A tab's message can be from another folder than the list's.</summary>
    [Fact]
    public async Task TheOpenMessageIsStillThereWithoutARow()
    {
        var vm = MakeVm(MessageOpenMode.Tab);
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary opened = Msg("1", accountId: vm.SelectedAccount.Id);
        await StartLoading(vm, opened, MessageOpenMode.Tab);

        var target = vm.StillThere(vm.MessageTargetFor(true, null, () => [], folderTreeFocused: false));

        Assert.Same(opened, Assert.Single(target.Messages));
        Assert.True(target.IsOpenMessage);
    }

    /// <summary>Going from a loading tab to another one loads that one: only the list drops a load.</summary>
    [Fact]
    public async Task ClosingALoadingTabShowsTheNextOne()
    {
        var loading = new TaskCompletionSource();
        var vm = MakeVm(MessageOpenMode.Tab, new StubLocalStoreService { HoldDetails = loading });
        vm.SelectedAccount = new AccountModel { Id = Guid.NewGuid() };
        MailMessageSummary first = Msg("1", accountId: vm.SelectedAccount.Id), second = Msg("2", accountId: vm.SelectedAccount.Id);
        vm.OpenMessageTab(second);
        vm.OpenMessageTab(first);
        var closing = vm.ShowTabMessageAsync((MessageTabViewModel)vm.ActiveTab!);

        vm.CloseTab(vm.ActiveTab!);
        var next = vm.ShowTabMessageAsync((MessageTabViewModel)vm.ActiveTab!);
        Assert.True(vm.IsBusy);
        loading.SetResult();
        await Task.WhenAll(closing, next);

        Assert.True(vm.IsMessageOpen);
        Assert.Same(second, vm.SelectedMessage);
        Assert.False(first.IsRead);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void CloseTab_InactiveTab_LeavesActiveTabAlone()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var first  = vm.OpenTabs[0];
        var active = vm.OpenTabs[1];
        vm.ActiveTab = active;

        vm.CloseTab(first);

        Assert.Same(active, vm.ActiveTab);
    }

    [Fact]
    public void CloseTab_LastTabInReadingPaneMode_ClearsActiveTabAndHidesStrip()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));

        vm.CloseTab(vm.OpenTabs[0]);

        Assert.Empty(vm.OpenTabs);
        Assert.Null(vm.ActiveTab);
        Assert.False(vm.ShowTabStrip);
        Assert.False(vm.IsMessageOpen);
        Assert.Null(vm.MessageDetail);
    }

    [Fact]
    public void CloseTab_LastMessageTabInTabMode_FallsBackToTheListTab()
    {
        var vm = TabMode();
        vm.OpenMessageTab(Msg("1"));

        vm.CloseTab(vm.OpenTabs[1]);

        Assert.Same(vm.OpenTabs[0], vm.ActiveTab);
        Assert.IsType<MessageListTabViewModel>(vm.ActiveTab);
        // The strip stays visible in Tab mode even with no message tabs open.
        Assert.True(vm.ShowTabStrip);
        Assert.False(vm.IsMessageOpen);
    }

    [Fact]
    public void CloseTab_MessageListTab_IsRefused()
    {
        var vm = TabMode();
        var listTab = vm.OpenTabs[0];

        vm.CloseTab(listTab);

        Assert.Contains(listTab, vm.OpenTabs);
    }

    [Fact]
    public void CloseTab_TabNotInTheStrip_IsANoOp()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        var stranger = new MessageTabViewModel(Msg("stranger"));

        vm.CloseTab(stranger);

        Assert.Single(vm.OpenTabs);
    }

    // Note: MainViewModel.OpenMessageTab subscribes to each tab's CloseRequested, but
    // TabSessionViewModel.RequestClose() is protected and MessageTabViewModel exposes no command
    // that raises it, so that wiring cannot be driven from a test (or, currently, from the app).
    // The event contract itself is covered by TabSessionModelTests via a test subclass.

    // ── Activation ───────────────────────────────────────────────────────────────

    [Fact]
    public void ActivateNextTab_MovesForwardThroughMessageTabs()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.ActiveTab = vm.OpenTabs[0];

        vm.ActivateNextTab();

        Assert.Same(vm.OpenTabs[1], vm.ActiveTab);
    }

    [Fact]
    public void ActivateNextTab_WrapsFromLastToFirst()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.ActiveTab = vm.OpenTabs[1];

        vm.ActivateNextTab();

        Assert.Same(vm.OpenTabs[0], vm.ActiveTab);
    }

    [Fact]
    public void ActivatePrevTab_WrapsFromFirstToLast()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.ActiveTab = vm.OpenTabs[0];

        vm.ActivatePrevTab();

        Assert.Same(vm.OpenTabs[1], vm.ActiveTab);
    }

    [Fact]
    public void ActivateNextTab_WithNoMessageTabs_IsANoOp()
    {
        var vm = TabMode(); // only the list tab exists
        var before = vm.ActiveTab;

        vm.ActivateNextTab();

        Assert.Same(before, vm.ActiveTab);
    }

    [Fact]
    public void ActivateNextTab_FromTheListTab_LandsOnTheFirstMessageTab()
    {
        // The list tab is not a MessageTabViewModel, so cycling starts at index 0.
        var vm = TabMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.ActiveTab = vm.OpenTabs[0];

        vm.ActivateNextTab();

        Assert.Same(vm.OpenTabs[1], vm.ActiveTab);
    }

    [Fact]
    public void ActivatePrevTab_FromTheListTab_LandsOnTheLastMessageTab()
    {
        var vm = TabMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.ActiveTab = vm.OpenTabs[0];

        vm.ActivatePrevTab();

        Assert.Same(vm.OpenTabs[2], vm.ActiveTab);
    }

    [Fact]
    public void ActivateMessageListTab_InTabMode_SelectsTheListTab()
    {
        var vm = TabMode();
        vm.OpenMessageTab(Msg("1"));

        Assert.True(vm.ActivateMessageListTab());
        Assert.IsType<MessageListTabViewModel>(vm.ActiveTab);
    }

    [Fact]
    public void ActivateMessageListTab_OutsideTabMode_ReportsFailure()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));

        Assert.False(vm.ActivateMessageListTab());
    }

    // ── Reordering ───────────────────────────────────────────────────────────────

    [Fact]
    public void MoveTabLeft_SwapsWithThePreviousTab()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1", "first"));
        vm.OpenMessageTab(Msg("2", "second"));
        var second = vm.OpenTabs[1];
        vm.ActiveTab = second;

        vm.MoveTabLeft();

        Assert.Same(second, vm.OpenTabs[0]);
        Assert.Same(second, vm.ActiveTab); // the moved tab stays active
    }

    [Fact]
    public void MoveTabLeft_AtTheLeftEdge_IsANoOp()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var first = vm.OpenTabs[0];
        vm.ActiveTab = first;

        vm.MoveTabLeft();

        Assert.Same(first, vm.OpenTabs[0]);
    }

    [Fact]
    public void MoveTabLeft_InTabMode_WillNotDisplaceTheListTab()
    {
        // The list tab must stay at index 0, so the leftmost legal position for a message tab is 1.
        var vm = TabMode();
        vm.OpenMessageTab(Msg("1"));
        var messageTab = vm.OpenTabs[1];
        vm.ActiveTab = messageTab;

        vm.MoveTabLeft();

        Assert.IsType<MessageListTabViewModel>(vm.OpenTabs[0]);
        Assert.Same(messageTab, vm.OpenTabs[1]);
    }

    [Fact]
    public void MoveTabRight_SwapsWithTheNextTab()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var first = vm.OpenTabs[0];
        vm.ActiveTab = first;

        vm.MoveTabRight();

        Assert.Same(first, vm.OpenTabs[1]);
    }

    [Fact]
    public void MoveTabRight_AtTheRightEdge_IsANoOp()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var last = vm.OpenTabs[1];
        vm.ActiveTab = last;

        vm.MoveTabRight();

        Assert.Same(last, vm.OpenTabs[1]);
    }

    [Fact]
    public void MoveTab_WithTheListTabActive_IsANoOp()
    {
        var vm = TabMode();
        vm.OpenMessageTab(Msg("1"));
        vm.ActiveTab = vm.OpenTabs[0];

        vm.MoveTabRight();
        vm.MoveTabLeft();

        Assert.IsType<MessageListTabViewModel>(vm.OpenTabs[0]);
    }

    // ── CloseAllOtherTabs ────────────────────────────────────────────────────────

    [Fact]
    public void CloseAllOtherTabs_LeavesOnlyTheActiveTab()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.OpenMessageTab(Msg("3"));
        var keep = vm.OpenTabs[1];
        vm.ActiveTab = keep;

        vm.CloseAllOtherTabs();

        Assert.Same(keep, Assert.Single(vm.OpenTabs));
        Assert.Same(keep, vm.ActiveTab);
    }

    [Fact]
    public void CloseAllOtherTabs_InTabMode_KeepsThePermanentListTab()
    {
        var vm = TabMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        var keep = vm.OpenTabs[2];
        vm.ActiveTab = keep;

        vm.CloseAllOtherTabs();

        Assert.Equal(2, vm.OpenTabs.Count);
        Assert.IsType<MessageListTabViewModel>(vm.OpenTabs[0]);
        Assert.Same(keep, vm.OpenTabs[1]);
    }

    [Fact]
    public void CloseAllOtherTabs_WithASingleTab_IsANoOp()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        var only = vm.OpenTabs[0];

        vm.CloseAllOtherTabs();

        Assert.Same(only, Assert.Single(vm.OpenTabs));
    }

    [Fact]
    public void CloseAllOtherTabs_WithNoActiveTab_IsANoOp()
    {
        var vm = ReadingPaneMode();
        vm.OpenMessageTab(Msg("1"));
        vm.OpenMessageTab(Msg("2"));
        vm.ActiveTab = null;

        vm.CloseAllOtherTabs();

        Assert.Equal(2, vm.OpenTabs.Count);
    }
}
