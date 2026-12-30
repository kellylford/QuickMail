using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Where the user was, and what they were on, when they asked for a command (#1278, #1555). The window's own reports are
/// tested with real input in MouseClickInputTests and MessagesLeavingInputTests; this is when the record is made, kept and
/// dropped.
/// </summary>
public class CommandOriginTests
{
    private readonly CommandOrigin _origin = new();

    /// <summary>What a command would act on now. The test changes it, as a message arriving does.</summary>
    private MailMessageSummary _isOn = new() { MessageId = "the row" };

    private void Enter(Pane from, bool isMenu = true) => _origin.EnteredBar(from, isMenu, _ => new MessageTarget([_isOn], from == Pane.Folders));

    private string? ActsOn => _origin.Current?.Target?.One?.MessageId;

    [Fact]
    public void NothingIsRecordedUntilACommandIsAskedFor()
    {
        Assert.Null(_origin.Current);
        Assert.Null(_origin.PaneBefore);
    }

    /// <summary>Focus is given back first, and the command runs after that.</summary>
    [Fact]
    public void WhatACommandActsOnOutlivesFocusBeingGivenBackUntilItHasRun()
    {
        Enter(Pane.Body);
        Assert.Equal(Pane.Body, _origin.PaneBefore);
        var visit = _origin.LeftBar();
        _origin.GaveBack();

        Assert.NotNull(visit);
        Assert.Null(_origin.PaneBefore);
        Assert.Equal(Pane.Body, _origin.Current?.Pane);

        _origin.Forget(visit.Value);
        Assert.Null(_origin.Current);
    }

    /// <summary>A key that was waiting as the menu closed comes before the record is dropped, and is not about the menu.</summary>
    [Fact]
    public void AKeyOutsideTheMenusNeverActsOnWhatAClosedMenuWasAbout()
    {
        Enter(Pane.List);
        _origin.LeftBar();
        _origin.GaveBack();

        _origin.KeyPressedOutside();

        Assert.Null(_origin.Current);
    }

    /// <summary>A message arriving, or the row going, does not change what the menu that is open is about.</summary>
    [Fact]
    public void WhatTheUserWasOnIsRecordedAsTheyGoIn()
    {
        Enter(Pane.List);
        _isOn = new MailMessageSummary { MessageId = "a message that arrived" };
        Enter(Pane.Nowhere);   // from one item to the next
        Enter(Pane.Toolbar);   // from a toolbar button into its menu

        Assert.Equal("the row", ActsOn);
        Assert.Equal(Pane.List, _origin.PaneBefore);
    }

    /// <summary>It stays open while Delete there acts on one row after another, so its buttons act on what is there then.</summary>
    [Fact]
    public void TheToolbarRecordsOnlyWhereTheUserCameFrom()
    {
        Enter(Pane.List, isMenu: false);

        Assert.Equal(Pane.List, _origin.Current?.Pane);
        Assert.Null(_origin.Current?.Target);
    }

    [Fact]
    public void AMenuOpenedFromTheToolbarIsAboutWhatTheUserIsOnAsItOpens()
    {
        Enter(Pane.List, isMenu: false);
        _isOn = new MailMessageSummary { MessageId = "the row after it" };
        Enter(Pane.Toolbar);
        _isOn = new MailMessageSummary { MessageId = "a message that arrived" };
        Enter(Pane.Nowhere);

        Assert.Equal("the row after it", ActsOn);
        Assert.Equal(Pane.List, _origin.PaneBefore);
    }

    /// <summary>The window can stop being active before focus is given back, and that happens when it is active again.</summary>
    [Fact]
    public void WhereFocusGoesBackToOutlivesTheCommand()
    {
        Enter(Pane.Header);
        _origin.Forget(_origin.LeftBar()!.Value);

        Assert.Null(_origin.Current);
        Assert.Equal(Pane.Header, _origin.PaneBefore);
    }

    [Fact]
    public void AVisitThatStartsFromNowhereIsNotTheLastOnes()
    {
        Enter(Pane.Folders);
        _origin.LeftBar();
        _origin.GaveBack();
        // What the earlier command acts on has not been cleared yet, and is not this visit's.
        _isOn = new MailMessageSummary { MessageId = "another" };
        Enter(Pane.Nowhere);

        Assert.Equal(Pane.Nowhere, _origin.Current?.Pane);
        Assert.Equal("another", ActsOn);
    }

    [Fact]
    public void EnteringFromSomewhereElseReplacesTheRecord()
    {
        // Focus went from the toolbar to the page with no report of it, then back to the toolbar.
        Enter(Pane.Folders);
        Enter(Pane.Body);

        Assert.Equal(Pane.Body, _origin.Current?.Pane);
    }

    [Fact]
    public void AnEarlierVisitsClearingLeavesANewerRecordAlone()
    {
        Enter(Pane.List);
        var first = _origin.LeftBar();
        Enter(Pane.Folders);

        _origin.Forget(first!.Value);

        Assert.Equal(Pane.Folders, _origin.Current?.Pane);
    }

    [Fact]
    public void ClosingTheMessageForgetsTheUserWasInIt()
    {
        _origin.WasIn(Pane.Body);
        Assert.True(_origin.WasLastInTheMessage);
        _origin.MessageClosed();

        Assert.Equal(Pane.Nowhere, _origin.LastIn);
    }

    [Fact]
    public void ClosingTheMessageLeavesSomeoneInTheListThere()
    {
        _origin.WasIn(Pane.Header);
        _origin.WasIn(Pane.List);
        _origin.MessageClosed();

        Assert.Equal(Pane.List, _origin.LastIn);
        Assert.False(_origin.WasLastInTheMessage);
        Assert.Null(_origin.Current);   // no command has been asked for
    }

    [Fact]
    public void OnlyLeavingABarNeedsClearing() => Assert.Null(_origin.LeftBar());

    [Fact]
    public void AKeysOwnPlaceWinsWhileItsCommandRunsEvenWhenItThrows()
    {
        Enter(Pane.Folders);
        _origin.LeftBar();
        Pane? during = null;

        Assert.Throws<System.InvalidOperationException>(() => _origin.Run(new UsersPlace(Pane.Body), () =>
        {
            during = _origin.Current?.Pane;
            throw new System.InvalidOperationException();
        }));

        Assert.Equal(Pane.Body, during);
        Assert.Equal(Pane.Folders, _origin.Current?.Pane);
    }
}
