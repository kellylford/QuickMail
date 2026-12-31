using System.Collections.Generic;
using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>Whether the user's row is one of those that go as messages leave the list (#1555).</summary>
public class LeavingMessagesTests
{
    private static readonly MailMessageSummary First = new() { MessageId = "1" };
    private static readonly MailMessageSummary Second = new() { MessageId = "2" };
    private static readonly LeavingMessages FirstLeaves = new([First], ClosesPage: false);

    private static SenderGroup GroupOf(params MailMessageSummary[] messages) =>
        new() { SenderKey = "someone@example.com", Messages = new List<MailMessageSummary>(messages) };

    [Fact]
    public void TheSelectedRowOrTheOneWithFocusGoesWithItsMessage()
    {
        Assert.True(FirstLeaves.TakeTheUsersRow(First, focused: null, isOnTheListItself: false, isCalendar: false));
        Assert.True(FirstLeaves.TakeTheUsersRow(Second, focused: First, isOnTheListItself: false, isCalendar: false));
        Assert.False(FirstLeaves.TakeTheUsersRow(Second, focused: Second, isOnTheListItself: false, isCalendar: false));
    }

    [Fact]
    public void WithNothingSelectedOnlySomeoneOnTheListItselfLosesTheirPlace()
    {
        Assert.True(FirstLeaves.TakeTheUsersRow(selected: null, focused: null, isOnTheListItself: true, isCalendar: false));
        Assert.False(FirstLeaves.TakeTheUsersRow(selected: null, focused: null, isOnTheListItself: false, isCalendar: false));
        Assert.False(FirstLeaves.TakeTheUsersRow(selected: null, focused: Second, isOnTheListItself: false, isCalendar: false));
        Assert.True(FirstLeaves.TakeTheUsersRow(selected: null, focused: First, isOnTheListItself: false, isCalendar: false));
    }

    [Fact]
    public void AGroupsRowGoesWithTheLastOfItsMessages()
    {
        Assert.True(FirstLeaves.TakeTheUsersRow(selected: null, GroupOf(First), isOnTheListItself: false, isCalendar: false));
        Assert.False(FirstLeaves.TakeTheUsersRow(selected: null, GroupOf(First, Second), isOnTheListItself: false, isCalendar: false));
    }

    [Fact]
    public void NoRowOfTheCalendarsGoes()
    {
        Assert.False(FirstLeaves.TakeTheUsersRow(selected: null, focused: null, isOnTheListItself: true, isCalendar: true));
        Assert.False(FirstLeaves.TakeTheUsersRow(First, focused: First, isOnTheListItself: false, isCalendar: true));
    }
}
