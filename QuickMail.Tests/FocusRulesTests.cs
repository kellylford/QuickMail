using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>The focus rules that need no window (#1555): the F6 ring, Escape, and what counts as the user moving on.</summary>
public class FocusRulesTests
{
    // ── F6 ──────────────────────────────────────────────────────────────────

    /// <summary>Every state of the main window that changes the ring, by open mode, with the stops in F6 order.</summary>
    public static TheoryData<string, MainWindowPanes, string> Windows => new()
    {
        { "Reading pane, no message", new(true, false, false, false, true), "Toolbar Accounts Folders List StatusBar" },
        { "Reading pane, no message, search", new(true, true, false, false, true), "Toolbar Accounts Folders Search List StatusBar" },
        { "Reading pane, message", new(true, false, false, true, true), "Toolbar Accounts Folders List Header Body StatusBar" },
        { "Reading pane, message, search", new(true, true, false, true, true), "Toolbar Accounts Folders Search List Header Body StatusBar" },
        { "Reading pane, message in a tab", new(true, false, true, true, true), "Toolbar Accounts Folders List TabStrip Header Body StatusBar" },
        { "Reading pane, everything", new(true, true, true, true, true), "Toolbar Accounts Folders Search List TabStrip Header Body StatusBar" },
        { "Reading pane, browser not started", new(true, false, false, true, false), "Toolbar Accounts Folders List Header StatusBar" },
        { "Tab, the list", new(true, false, true, false, true), "Toolbar Accounts Folders List TabStrip StatusBar" },
        { "Tab, the list, search", new(true, true, true, false, true), "Toolbar Accounts Folders Search List TabStrip StatusBar" },
        { "Tab, message", new(false, false, true, true, true), "Toolbar Accounts Folders TabStrip Header Body StatusBar" },
        { "Tab, message, search hidden with the list", new(false, true, true, true, true), "Toolbar Accounts Folders TabStrip Header Body StatusBar" },
        { "Window", new(true, false, false, false, false), "Toolbar Accounts Folders List StatusBar" },
        { "Window, search", new(true, true, false, false, false), "Toolbar Accounts Folders Search List StatusBar" },
    };

    [Theory]
    [MemberData(nameof(Windows))]
    public void F6GoesAllTheWayAroundBothWays(string state, MainWindowPanes panes, string expected)
    {
        var stops = Parse(expected);
        Assert.True(stops.SequenceEqual(Walk(panes.IsAvailable, forward: true)), state);
        Assert.True(stops.Reverse().SequenceEqual(Walk(panes.IsAvailable, forward: false)), state + ", going back");
    }

    /// <summary>From every pane, on show or not, F6 goes to the nearest stop after it and Shift+F6 to the one before.</summary>
    [Theory]
    [MemberData(nameof(Windows))]
    public void F6GoesOnFromEveryPane(string state, MainWindowPanes panes, string expected)
    {
        var stops = Parse(expected);
        foreach (var from in Enum.GetValues<Pane>().Where(p => p != Pane.Nowhere))
        {
            // The enum lists the panes in F6 order, which this relies on to find the neighbors another way.
            var after = stops.Where(p => p > from).Concat(stops).First();
            var before = stops.Reverse().Where(p => p < from).Concat(stops.Reverse()).First();
            Assert.True(after == FocusRing.Next(from, panes.IsAvailable, forward: true), $"{state}: F6 from {from}");
            Assert.True(before == FocusRing.Next(from, panes.IsAvailable, forward: false), $"{state}: Shift+F6 from {from}");
        }
    }

    [Theory]
    [InlineData(Pane.Toolbar, Pane.Header, Pane.Body)]
    [InlineData(Pane.Header, Pane.Body, Pane.Toolbar)]
    [InlineData(Pane.Body, Pane.Toolbar, Pane.Header)]
    public void AMessageWindowHasThreeStops(Pane from, Pane next, Pane previous)
    {
        static bool IsAvailable(Pane p) => p is Pane.Toolbar or Pane.Header or Pane.Body;
        Assert.Equal(next, FocusRing.Next(from, IsAvailable, forward: true));
        Assert.Equal(previous, FocusRing.Next(from, IsAvailable, forward: false));
    }

    [Theory]
    [InlineData(Pane.Nowhere)]
    [InlineData((Pane)99)]
    public void FromAnUnknownPlaceF6GoesToTheFirstStopAndShiftF6ToTheLast(Pane from)
    {
        Assert.Equal(Pane.Toolbar, FocusRing.Next(from, _ => true, forward: true));
        Assert.Equal(Pane.StatusBar, FocusRing.Next(from, _ => true, forward: false));
    }

    [Fact]
    public void WithOneStopF6StaysAndWithNoneThereIsNowhereToGo()
    {
        Assert.Equal(Pane.Header, FocusRing.Next(Pane.Header, p => p == Pane.Header, forward: true));
        Assert.Equal(Pane.Nowhere, FocusRing.Next(Pane.Header, _ => false, forward: true));
    }

    [Fact]
    public void F6PassesOverAToolbarWithNoButtonThatCanTakeFocus()
    {
        var panes = new MainWindowPanes(true, false, false, false, true, ToolbarReady: false);
        Assert.Equal(Pane.Accounts, FocusRing.Next(Pane.StatusBar, panes.IsAvailable, forward: true));
        Assert.Equal(Pane.StatusBar, FocusRing.Next(Pane.Accounts, panes.IsAvailable, forward: false));
        Assert.Equal(Parse("Accounts Folders List StatusBar"), Walk(panes.IsAvailable, forward: true));
    }

    [Fact]
    public void NowhereIsNeverAvailable() =>
        Assert.False(new MainWindowPanes(true, true, true, true, true).IsAvailable(Pane.Nowhere));

    private static Pane[] Parse(string stops) => stops.Split(' ').Select(Enum.Parse<Pane>).ToArray();

    private static List<Pane> Walk(Func<Pane, bool> isAvailable, bool forward)
    {
        var walked = new List<Pane>();
        for (var at = FocusRing.Next(Pane.Nowhere, isAvailable, forward); !walked.Contains(at); at = FocusRing.Next(at, isAvailable, forward))
            walked.Add(at);
        return walked;
    }

    // ── Escape ──────────────────────────────────────────────────────────────

    /// <summary>The second and third columns are Reading pane or Window mode and Tab mode, each with a message on show.</summary>
    [Theory]
    [InlineData(Pane.Nowhere, EscapeAction.NotOurs, EscapeAction.NotOurs)]
    [InlineData(Pane.Toolbar, EscapeAction.NotOurs, EscapeAction.NotOurs)]
    [InlineData(Pane.Accounts, EscapeAction.NotOurs, EscapeAction.NotOurs)]
    [InlineData(Pane.Folders, EscapeAction.NotOurs, EscapeAction.NotOurs)]
    [InlineData(Pane.Search, EscapeAction.ClearSearch, EscapeAction.ClearSearch)]
    [InlineData(Pane.List, EscapeAction.NotOurs, EscapeAction.NotOurs)]
    [InlineData(Pane.TabStrip, EscapeAction.NotOurs, EscapeAction.NotOurs)]
    [InlineData(Pane.Header, EscapeAction.CloseMessage, EscapeAction.ShowListKeepTab)]
    [InlineData(Pane.Body, EscapeAction.CloseMessage, EscapeAction.ShowListKeepTab)]
    [InlineData(Pane.StatusBar, EscapeAction.NotOurs, EscapeAction.NotOurs)]
    public void EscapeLeavesTheMessageOnlyFromTheMessage(Pane where, EscapeAction inThePane, EscapeAction inATab)
    {
        Assert.Equal(inThePane, EscapeRule.Decide(where, messageOpen: true, fillsTab: false));
        Assert.Equal(inATab, EscapeRule.Decide(where, messageOpen: true, fillsTab: true));
    }

    [Fact]
    public void WithNoMessageOpenEscapeOnlyClearsTheSearch()
    {
        foreach (var where in Enum.GetValues<Pane>())
            Assert.Equal(where == Pane.Search ? EscapeAction.ClearSearch : EscapeAction.NotOurs,
                         EscapeRule.Decide(where, messageOpen: false, fillsTab: false));
    }

    /// <summary>The list is covered while a tab's message loads, and nothing may have focus: Escape is the way back.</summary>
    [Fact]
    public void WhileATabsMessageLoadsEscapeFromNowhereShowsTheList()
    {
        foreach (var where in Enum.GetValues<Pane>())
            Assert.Equal(where switch
                         {
                             Pane.Search => EscapeAction.ClearSearch,
                             Pane.Nowhere => EscapeAction.ShowListKeepTab,
                             _ => EscapeAction.NotOurs,
                         },
                         EscapeRule.Decide(where, messageOpen: false, fillsTab: true));
    }

    // ── The user's own moves ────────────────────────────────────────────────

    [Fact]
    public void ATicketStaysCurrentUntilTheUserMoves()
    {
        var intent = new FocusIntent();
        var ticket = intent.Capture();
        Assert.True(intent.IsCurrent(ticket));

        intent.Bump();
        Assert.False(intent.IsCurrent(ticket));
        Assert.True(intent.IsCurrent(intent.Capture()));
    }

    [Theory]
    [InlineData(Key.LeftCtrl)]
    [InlineData(Key.RightCtrl)]
    [InlineData(Key.LeftShift)]
    [InlineData(Key.LeftAlt)]
    [InlineData(Key.Insert)]
    [InlineData(Key.CapsLock)]
    [InlineData(Key.LWin)]
    [InlineData(Key.VolumeUp)]
    [InlineData(Key.MediaPlayPause)]
    public void ModifierAndMediaKeysAreNotMoves(Key key) => Assert.False(FocusIntent.CountsAsMove(key));

    [Theory]
    [InlineData(Key.D3)]
    [InlineData(Key.F6)]
    [InlineData(Key.Tab)]
    [InlineData(Key.Down)]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void OtherKeysAreMoves(Key key) => Assert.True(FocusIntent.CountsAsMove(key));

    [Theory]
    [InlineData(true, true, Pane.List, true)]
    [InlineData(true, false, Pane.Nowhere, true)]
    [InlineData(false, true, Pane.Nowhere, true)]     // a key that left focus nowhere
    [InlineData(false, true, Pane.List, false)]       // the user went to the list
    [InlineData(false, true, Pane.Body, false)]       // keys in the page are reading, not nowhere
    [InlineData(false, false, Pane.Nowhere, false)]   // nothing has focus because the user is in another window
    public void AMoveIsWantedUntilTheUserIsSomewhereElse(bool unchanged, bool active, Pane where, bool wanted) =>
        Assert.Equal(wanted, FocusIntent.StillWanted(unchanged, active, where));
}
