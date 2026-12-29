using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.Views;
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
    [InlineData(Pane.Nowhere, EscapeAction.NotOurs, EscapeAction.ShowListKeepTab)]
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

    /// <summary>The list shows until a tab's message has loaded, and focus is still on its row, or nowhere: Escape drops the load.</summary>
    [Fact]
    public void WhileATabsMessageLoadsEscapeFromTheListOrNowhereGoesBackToTheList()
    {
        foreach (var where in Enum.GetValues<Pane>())
            Assert.Equal(where switch
                         {
                             Pane.Search => EscapeAction.ClearSearch,
                             Pane.Nowhere or Pane.List => EscapeAction.ShowListKeepTab,
                             _ => EscapeAction.NotOurs,
                         },
                         EscapeRule.Decide(where, messageOpen: false, fillsTab: true, loading: true));
    }

    /// <summary>The same in the reading pane, where there is no tab to go back from.</summary>
    [Fact]
    public void WhileAMessageLoadsEscapeFromTheListOrNowhereDropsIt()
    {
        foreach (var where in Enum.GetValues<Pane>())
            Assert.Equal(where switch
                         {
                             Pane.Search => EscapeAction.ClearSearch,
                             Pane.Nowhere or Pane.List => EscapeAction.DropLoad,
                             _ => EscapeAction.NotOurs,
                         },
                         EscapeRule.Decide(where, messageOpen: false, fillsTab: false, loading: true));
    }

    // ── The user's own moves ────────────────────────────────────────────────

    [Theory]
    [InlineData(Key.LeftCtrl)]
    [InlineData(Key.RightCtrl)]
    [InlineData(Key.LeftShift)]
    [InlineData(Key.LeftAlt)]
    [InlineData(Key.F10)]   // opens the menu bar, as Alt alone does
    [InlineData(Key.Insert)]
    [InlineData(Key.CapsLock)]
    [InlineData(Key.LWin)]
    [InlineData(Key.VolumeUp)]
    [InlineData(Key.MediaPlayPause)]
    public void ModifierMenuAndMediaKeysAreNotMoves(Key key) => Assert.False(FocusIntent.CountsAsMove(key));

    [Theory]
    [InlineData(Key.D3)]
    [InlineData(Key.F6)]
    [InlineData(Key.Tab)]
    [InlineData(Key.Down)]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void OtherKeysAreMoves(Key key) => Assert.True(FocusIntent.CountsAsMove(key));

    /// <summary>Alt and a letter that opens a menu in a message window goes nowhere by itself.</summary>
    [StaTheory]
    [InlineData(Key.M, ModifierKeys.Alt, false)]
    [InlineData(Key.Q, ModifierKeys.Alt, true)]   // opens nothing
    [InlineData(Key.V, ModifierKeys.Alt, true)]   // a command has the View menu's key
    [InlineData(Key.M, ModifierKeys.None, true)]
    [InlineData(Key.M, ModifierKeys.Alt | ModifierKeys.Control, true)]
    [InlineData(Key.M, ModifierKeys.Control, true)]
    [InlineData(Key.Left, ModifierKeys.Alt, true)]
    [InlineData(Key.LeftAlt, ModifierKeys.Alt, false)]
    public void InAMessageWindowAltAndALetterThatOpensAMenuIsNotAMove(Key key, ModifierKeys modifiers, bool moves)
    {
        var menu = new Menu { Items = { new MenuItem { Header = "_Message" }, new MenuItem { Header = "_View" } } };
        var commands = new CommandRegistry();
        commands.Register(new CommandDefinition("test.command", "View", "Test", () => { }, Key.V, ModifierKeys.Alt));
        Assert.Equal(moves, FocusDirectedWindow.CountsAsMove(key, modifiers, commands, menu));
    }

    // ── Escape in a message window ──────────────────────────────────────────

    [Theory]
    [InlineData(Pane.Body, true)]
    [InlineData(Pane.Header, true)]
    [InlineData(Pane.Nowhere, true)]
    [InlineData(Pane.Toolbar, false)]
    public void EscapeClosesAMessageWindowFromTheMessageAndItsFields(Pane where, bool closes) =>
        Assert.Equal(closes, EscapeRule.ClosesAMessageWindow(where));
}
