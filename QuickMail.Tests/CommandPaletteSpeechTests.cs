// Filter-as-you-type in the command palette, and how the active command reaches a screen
// reader. A search box was shipped here once before and removed (git 1816f96) because it moved
// keyboard focus onto the list on every keystroke and forwarded typed characters back to the
// box. These tests exist to keep that from coming back: the focus assertions below are the
// whole point of the file.
//
// What they cannot prove: AutomationPeer.ListenerExists is false with no UIA client attached,
// so nothing here shows that a screen reader actually SPEAKS. They pin the wiring — which
// control is focused, which peer controls which, what text would be announced. The ear test is
// the user's.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

// Shows a real Window on the STA thread, and AccessibilityHelper.AnnouncementObserver plus
// CommandPaletteWindow.Reporting are static — so this must never run beside another WPF test.
[Collection("WpfTests")]
public class CommandPaletteSpeechTests
{
    // ── Focus: the regression that removed this feature the first time ────────

    [StaFact]
    public void OnOpen_TheFilterBoxHasFocus()
    {
        var (window, box, list) = Open();
        try
        {
            Assert.True(box.IsKeyboardFocused, "The filter box must have focus when the palette opens.");
            Assert.False(list.IsKeyboardFocusWithin);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Typing_LeavesFocusInTheFilterBox()
    {
        var (window, box, list) = Open();
        try
        {
            Filter(box, "fold");

            Assert.True(box.IsKeyboardFocused);
            Assert.False(list.IsKeyboardFocusWithin,
                "Focus must never reach the list: that is what broke the 2026-05 search box.");
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Arrowing_MovesTheSelectionButNotFocus()
    {
        var (window, box, list) = Open();
        try
        {
            Press(window, Key.Down);
            Drain();

            Assert.Equal(1, list.SelectedIndex);
            Assert.True(box.IsKeyboardFocused, "Down must move the selection, not focus.");
            Assert.False(list.IsKeyboardFocusWithin);

            Press(window, Key.Up);
            Drain();

            Assert.Equal(0, list.SelectedIndex);
            Assert.True(box.IsKeyboardFocused);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TheListAndItsRows_CannotTakeFocusAtAll()
    {
        // Belt and braces for the above: a mouse click on a row would otherwise pull focus out
        // of the filter box, breaking typing for anyone who reaches for the mouse.
        var (window, _, list) = Open();
        try
        {
            Assert.False(list.Focusable);
            Assert.False(list.IsTabStop);

            var row = list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
            Assert.NotNull(row);
            Assert.False(row!.Focusable, "A row must not be focusable.");
            Assert.False(row.IsTabStop);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ClickingARow_SelectsItWithoutTakingFocus()
    {
        // Rows are not focusable, and WPF selects a row on click only if it can focus it first.
        // So the palette selects by mouse itself; without that, a double-click would run whatever
        // the keyboard had selected rather than the row pointed at.
        var (window, box, list) = Open();
        try
        {
            var row = list.ItemContainerGenerator.ContainerFromIndex(2) as ListBoxItem;
            Assert.NotNull(row);

            ClickDown(window, row!);
            Drain();

            Assert.Equal(2, list.SelectedIndex);
            Assert.True(box.IsKeyboardFocused, "A click must not move focus off the filter box.");
        }
        finally { window.Close(); }
    }

    // ── Filtering through the real window ────────────────────────────────────

    [StaFact]
    public void Typing_NarrowsTheListAndSelectsTheTopMatch()
    {
        var (window, box, list) = Open();
        try
        {
            Filter(box, "arch");

            Assert.Single(list.Items);
            Assert.Equal(0, list.SelectedIndex);
            Assert.Equal("Move to Archive", ((CommandDefinition)list.SelectedItem).Title);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TheListIsFilteredOnceTypingPausesNotOnEveryKey()
    {
        // Filtering on every key rebuilt the list and moved its selection per key, and with a screen
        // reader running the UI Automation events that follow put the UI thread into COM waits that
        // lose keys typed during them: "prulenbak" for "prullenbak" with NVDA, measured in the VM.
        // A delayed binding filters once the typing pauses; the box itself still takes every key.
        var (window, box, _) = Open();
        try
        {
            var binding = BindingOperations.GetBinding(box, TextBox.TextProperty);
            Assert.NotNull(binding);
            Assert.Equal("SearchText", binding!.Path.Path);
            Assert.Equal(UpdateSourceTrigger.PropertyChanged, binding.UpdateSourceTrigger);
            Assert.InRange(binding.Delay, 100, 250);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ClickingARowRightAfterTypingSelectsTheRowClicked()
    {
        // A click applies a filter that is still waiting on the pause before it selects, and selects
        // the command it was on rather than whatever comes to occupy that place afterwards.
        // Without the filter applied first, the click selects Go to Folder and the filter then
        // replaces it with its top match, Reply, once the delay passes.
        var (window, box, list) = Open();
        try
        {
            var folder = list.Items.Cast<CommandDefinition>().Single(c => c.Title == "Go to Folder");
            var row = list.ItemContainerGenerator.ContainerFromItem(folder) as ListBoxItem;
            Assert.NotNull(row);

            box.Text = "r";                 // leaves Reply on top, then Move to Archive and Go to Folder
            ClickDown(window, row!);
            Drain();

            Assert.Equal(3, list.Items.Count);
            Assert.Same(folder, list.SelectedItem);

            PumpPast(TimeSpan.FromMilliseconds(400));
            Assert.Same(folder, list.SelectedItem);
            Assert.True(box.IsKeyboardFocused);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ClickingARowTheTypingFiltersOutSelectsNothingNew()
    {
        // Go to Date has no "r": once what was typed is applied, the row clicked is gone, and the
        // top match stays selected rather than the command that now sits where the click landed.
        var (window, box, list) = Open();
        try
        {
            var date = list.Items.Cast<CommandDefinition>().Single(c => c.Title == "Go to Date");
            var row = list.ItemContainerGenerator.ContainerFromItem(date) as ListBoxItem;
            Assert.NotNull(row);

            box.Text = "r";
            ClickDown(window, row!);
            Drain();

            Assert.DoesNotContain(date, list.Items.Cast<CommandDefinition>());
            Assert.Equal("Reply", ((CommandDefinition)list.SelectedItem).Title);

            PumpPast(TimeSpan.FromMilliseconds(400));
            Assert.Equal("Reply", ((CommandDefinition)list.SelectedItem).Title);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Escape_ClearsTheFilterBeforeItClosesTheWindow()
    {
        var (window, box, list) = Open();
        try
        {
            Filter(box, "arch");

            Press(window, Key.Escape);
            Drain();

            Assert.Equal(string.Empty, box.Text);
            Assert.True(window.IsVisible, "The first Escape clears the filter; it does not close.");
            Assert.Equal(4, list.Items.Count);
        }
        finally { window.Close(); }
    }

    // ── The names a screen reader reads off the rows ──────────────────────────

    [StaFact]
    public void FilteredRows_SpeakTheirCommandTitles()
    {
        var (window, box, list) = Open();
        try
        {
            Filter(box, "go to");

            var names = ItemPeerNames(list);

            Assert.NotEmpty(names);
            Assert.Contains(names, n => n.StartsWith("Go to", StringComparison.Ordinal));
            // The #644 failure mode: a row announced as its CLR type name.
            foreach (var name in names)
                Assert.DoesNotContain("QuickMail.", name, StringComparison.Ordinal);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TheRowContainer_CarriesTheAccessibleName()
    {
        // Asserting only the spoken text passes when the composed name happens to equal
        // ToString(), and then silently stops catching the regression. The name has to be on
        // the container itself.
        var (window, _, list) = Open();
        try
        {
            var row = list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
            Assert.NotNull(row);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(row!)),
                "The row's name must come from the ItemContainerStyle, not from inside the DataTemplate.");
        }
        finally { window.Close(); }
    }

    // ── The UIA mechanism: the filter box declares it drives the list ─────────

    [StaFact]
    public void TheFilterBox_DeclaresThatItControlsTheCommandList()
    {
        // This is what lets a screen reader report the active row while focus stays in the
        // edit box. Without it the palette is silent as you type, whatever else is right.
        var (window, box, list) = Open();
        try
        {
            var boxPeer = UIElementAutomationPeer.CreatePeerForElement(box);
            Assert.NotNull(boxPeer);

            var controlled = boxPeer.GetControlledPeers();
            Assert.NotNull(controlled);

            var listPeer = UIElementAutomationPeer.FromElement(list)
                           ?? UIElementAutomationPeer.CreatePeerForElement(list);
            Assert.Contains(controlled!, p => ReferenceEquals(p, listPeer));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void EveryFilteredRow_HasAnItemPeer_EvenWhileVirtualizing()
    {
        // The explicit-raise reporting mode targets the selected row's peer by index. If item
        // peers did not exist for every item, that mode would be a silent no-op.
        var (window, box, list) = Open();
        try
        {
            Filter(box, "e");

            var peers = UIElementAutomationPeer.CreatePeerForElement(list).GetChildren();
            Assert.NotNull(peers);
            Assert.Equal(list.Items.Count, peers!.Count);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AfterFilteringEachRowReportsItsPlaceInTheFilteredList()
    {
        // A screen reader reads "1 of 5" from the row's PositionInSet and SizeOfSet. After a filter
        // that leaves 5 of 27 commands, both must count the 5 rows that are there, as a native list
        // holding only those rows would; the 22 filtered out are not in the list at all.
        var titles = new List<(string Id, string Category, string Title)>
        {
            ("mail.editAsNew",   "Mail", "Edit as New Message"),
            ("mail.editRules",   "Mail", "Edit Rules"),
            ("mail.editSig",     "Mail", "Edit Signature"),
            ("mail.editTmpl",    "Mail", "Edit Template"),
            ("mail.editContact", "Mail", "Edit Contact"),
        };
        for (var i = 1; i <= 22; i++)
            titles.Add(($"view.moveUp{i:00}", "View", $"Move Up {i:00}"));   // no "edit" subsequence

        var (window, box, list) = Open(titles);
        try
        {
            Assert.Equal(27, list.Items.Count);
            AssertSetPositions(list, 27);

            Filter(box, "edit");
            Assert.Equal(5, list.Items.Count);
            AssertSetPositions(list, 5);

            // Arrowing to a row reports the same place for the selected row's peer, the one the
            // selection event is raised on.
            Press(window, Key.Down);
            Drain();
            var listPeer = UIElementAutomationPeer.FromElement(list) ?? UIElementAutomationPeer.CreatePeerForElement(list);
            var selectedPeer = (listPeer.GetChildren() ?? [])
                .OfType<ItemAutomationPeer>()
                .Single(p => ReferenceEquals(p.Item, list.SelectedItem));
            Assert.Equal((2, 5), (selectedPeer.GetPositionInSet(), selectedPeer.GetSizeOfSet()));

            // Widening the filter again counts every command once more.
            Filter(box, "");
            AssertSetPositions(list, 27);
        }
        finally { window.Close(); }
    }

    /// <summary>
    /// Every row's item peer (what UI Automation exposes for the row) reports its 1-based place and
    /// <paramref name="count"/> as the size of the set. The list is virtualized, so it has a peer only
    /// for each realized row (11 of 27 at this size, measured on CI), as a native virtualized list
    /// does; the size of the set still counts every row. The ListBoxItem container's own wrapper peer
    /// reports -1 for both (measured on CI); it is not the peer UI Automation exposes, so it is not
    /// checked.
    /// </summary>
    private static void AssertSetPositions(ListBox list, int count)
    {
        list.UpdateLayout();
        Drain();

        Assert.Equal(count, list.Items.Count);
        var listPeer = UIElementAutomationPeer.FromElement(list) ?? UIElementAutomationPeer.CreatePeerForElement(list);
        var children = listPeer.GetChildren() ?? [];
        var seen = string.Join("; ", children.Select(p => $"{p.GetName()} {p.GetPositionInSet()}/{p.GetSizeOfSet()}"));
        TestContext.Current.TestOutputHelper?.WriteLine($"items {list.Items.Count}, peers {children.Count}: {seen}");

        Assert.NotEmpty(children);
        Assert.True(children.Count <= count, $"More row peers than rows: {seen}");
        foreach (var child in children)
        {
            var item = Assert.IsAssignableFrom<ItemAutomationPeer>(child).Item;
            var index = list.Items.IndexOf(item);
            Assert.True(index >= 0, $"A row peer for an item no longer in the list: {child.GetName()}");
            Assert.True(child.GetPositionInSet() == index + 1 && child.GetSizeOfSet() == count,
                $"{child.GetName()} should be {index + 1} of {count}: {seen}");
        }
    }

    // ── The announcement fallback ────────────────────────────────────────────

    [StaFact]
    public void InAnnounceMode_ArrowingSaysTheCommandAndItsPlace()
    {
        var heard = new List<(string Text, AnnouncementCategory Category)>();
        var previous = CommandPaletteWindow.Reporting;
        CommandPaletteWindow.Reporting = CommandPaletteWindow.ReportMode.Announce;
        AccessibilityHelper.AnnouncementObserver = (text, category) => heard.Add((text, category));

        var (window, _, list) = Open();
        try
        {
            heard.Clear();

            Press(window, Key.Down);
            Drain();

            var expected = $"{((CommandDefinition)list.SelectedItem).Title}, 2 of 4";
            Assert.Contains(heard, h => h.Text == expected && h.Category == AnnouncementCategory.Result);
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            CommandPaletteWindow.Reporting = previous;
            window.Close();
        }
    }

    [StaFact]
    public void InAnnounceMode_AnUnchangedTopMatchSaysNothingFurther()
    {
        // Typing that narrows the list without changing what Enter would run has nothing new to
        // report. Speaking on every keystroke is half of why this feature was removed in 2026-05.
        var heard = new List<(string Text, AnnouncementCategory Category)>();
        var previous = CommandPaletteWindow.Reporting;
        CommandPaletteWindow.Reporting = CommandPaletteWindow.ReportMode.Announce;
        AccessibilityHelper.AnnouncementObserver = (text, category) => heard.Add((text, category));

        var (window, _, list) = Open();
        try
        {
            Press(window, Key.Down);   // report something, so there is a last-reported command
            Drain();
            heard.Clear();

            var top = list.SelectedItem;
            Press(window, Key.Up);     // back to the top
            Drain();
            var afterFirst = heard.Count;
            heard.Clear();

            Press(window, Key.Up);     // already at the top: nothing changes
            Drain();

            Assert.True(afterFirst > 0, "Moving to a different command must be reported.");
            Assert.Empty(heard);
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            CommandPaletteWindow.Reporting = previous;
            window.Close();
        }
    }

    [StaFact]
    public void AnEmptyResultSet_IsAnnouncedInEveryMode()
    {
        // Nothing is selected, so neither UIA path has a row to report. Without this the
        // palette is indistinguishable from one that has stopped responding.
        var heard = new List<(string Text, AnnouncementCategory Category)>();
        AccessibilityHelper.AnnouncementObserver = (text, category) => heard.Add((text, category));

        var previous = CommandPaletteWindow.Reporting;
        CommandPaletteWindow.Reporting = CommandPaletteWindow.ReportMode.Automation;

        var (window, box, _) = Open();
        try
        {
            heard.Clear();

            box.Text = "zzzzz";
            PumpPast(TimeSpan.FromMilliseconds(400));   // the typing debounce

            Assert.Contains(heard, h => h.Text == "No matching commands"
                                     && h.Category == AnnouncementCategory.Result);
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            CommandPaletteWindow.Reporting = previous;
            window.Close();
        }
    }

    [StaFact]
    public void EnterWithNoMatches_SaysSoAgainRatherThanGoingSilent()
    {
        // The empty list is announced once as it empties. Enter is a key the user has just
        // pressed and it does nothing, so it has to be answered — otherwise the palette is
        // indistinguishable from one that has stopped responding.
        var heard = new List<(string Text, AnnouncementCategory Category)>();
        AccessibilityHelper.AnnouncementObserver = (text, category) => heard.Add((text, category));

        var (window, box, _) = Open();
        try
        {
            box.Text = "zzzzz";
            PumpPast(TimeSpan.FromMilliseconds(400));
            Assert.Contains(heard, h => h.Text == "No matching commands");
            heard.Clear();

            Press(window, Key.Enter);
            Drain();

            Assert.Contains(heard, h => h.Text == "No matching commands"
                                     && h.Category == AnnouncementCategory.Result);
            Assert.True(window.IsVisible, "Enter with no match must not close the palette.");
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            window.Close();
        }
    }

    [StaFact]
    public void InAutomationMode_NothingIsAnnouncedByHand()
    {
        // The default mode leaves the reporting to the platform. If an announcement leaks out
        // here it is speech on top of what the screen reader already says for the row.
        var heard = new List<(string Text, AnnouncementCategory Category)>();
        AccessibilityHelper.AnnouncementObserver = (text, category) => heard.Add((text, category));

        var previous = CommandPaletteWindow.Reporting;
        CommandPaletteWindow.Reporting = CommandPaletteWindow.ReportMode.Automation;

        var (window, box, _) = Open();
        try
        {
            heard.Clear();

            box.Text = "go to";
            PumpPast(TimeSpan.FromMilliseconds(400));
            Press(window, Key.Down);
            Drain();

            Assert.Empty(heard);
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            CommandPaletteWindow.Reporting = previous;
            window.Close();
        }
    }

    [Fact]
    public void TheDefaultMode_LeavesTheCommandNameToThePlatform()
    {
        // Settled by listening: the platform already speaks the row's name and its position, so
        // announcing on top of it said everything twice. Pinned so moving it is a decision.
        Assert.Equal(CommandPaletteWindow.ReportMode.Automation, CommandPaletteWindow.Reporting);
    }

    [StaFact]
    public void NarrowingThatKeepsTheSameTopMatch_ReportsTheCountAlone()
    {
        // The platform reports a row only when the selection changes, so a keystroke that narrows
        // the list without changing what Enter would run is otherwise silent. The count fills that
        // in — and must not carry the name, which the platform gives already.
        var heard = new List<(string Text, AnnouncementCategory Category)>();
        AccessibilityHelper.AnnouncementObserver = (text, category) => heard.Add((text, category));

        var (window, box, list) = Open();
        try
        {
            box.Text = "go to";                            // Go to Date and Go to Folder
            PumpPast(TimeSpan.FromMilliseconds(400));
            var top = list.SelectedItem;
            Assert.Equal(2, list.Items.Count);
            Assert.Equal("Go to Date", ((CommandDefinition)top).Title);   // the shorter title wins the tie
            heard.Clear();

            box.Text = "go to da";                         // drops Folder, keeps the same top match
            PumpPast(TimeSpan.FromMilliseconds(400));

            Assert.Same(top, list.SelectedItem);
            Assert.Contains(heard, h => h.Text == "1 command"
                                     && h.Category == AnnouncementCategory.Result);
            Assert.DoesNotContain(heard, h => h.Text.Contains("Go to", StringComparison.Ordinal));
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            window.Close();
        }
    }

    [StaFact]
    public void AChangedTopMatch_IsLeftEntirelyToThePlatform()
    {
        // When the selection does change, the platform speaks the name AND the position, so
        // nothing may be added — a count here would be the second half said twice.
        var heard = new List<(string Text, AnnouncementCategory Category)>();
        AccessibilityHelper.AnnouncementObserver = (text, category) => heard.Add((text, category));

        var (window, box, list) = Open();
        try
        {
            box.Text = "go to";
            PumpPast(TimeSpan.FromMilliseconds(400));
            heard.Clear();

            box.Text = "arch";                             // a different command on top
            PumpPast(TimeSpan.FromMilliseconds(400));

            Assert.Equal("Move to Archive", ((CommandDefinition)list.SelectedItem).Title);
            Assert.Empty(heard);
        }
        finally
        {
            AccessibilityHelper.AnnouncementObserver = null;
            window.Close();
        }
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static (CommandPaletteWindow window, TextBox box, ListBox list) Open() =>
        Open(
        [
            ("mail.archive",  "Mail", "Move to Archive"),
            ("view.goFolder", "View", "Go to Folder"),
            ("view.goDate",   "View", "Go to Date"),
            ("mail.reply",    "Mail", "Reply"),
        ]);

    private static (CommandPaletteWindow window, TextBox box, ListBox list) Open(
        IEnumerable<(string Id, string Category, string Title)> commands)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");

        var registry = new CommandRegistry();
        foreach (var (id, category, title) in commands)
        {
            registry.Register(new CommandDefinition(id, category, title, execute: () => { }));
        }

        var window = new CommandPaletteWindow(registry)
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
        };
        window.Show();
        window.UpdateLayout();
        Drain();

        var box = window.FindName("FilterBox") as TextBox;
        Assert.NotNull(box);
        var list = window.FindName("CommandList") as ListBox;
        Assert.NotNull(list);

        // ShowActivated = false means no real keyboard focus arrives from the window manager;
        // take it explicitly so the focus assertions read the state the user would have.
        box!.Focus();
        Keyboard.Focus(box);
        Drain();

        return (window, box, list!);
    }

    private static void Press(Window window, Key key)
    {
        var source = PresentationSource.FromVisual(window);
        if (source is null) return;

        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        window.RaiseEvent(args);
    }

    /// <summary>Raises a left-button-down at the given row, as the palette's own handler sees it.</summary>
    private static void ClickDown(Window window, ListBoxItem row)
    {
        var source = PresentationSource.FromVisual(window);
        if (source is null) return;

        // Raised on the row itself so OriginalSource is the row, as a real hit-test would make it
        // the TextBlock inside the row's template — either way the handler walks up to the container.
        var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = Mouse.PreviewMouseDownEvent,
        };
        row.RaiseEvent(args);
    }

    private static List<string> ItemPeerNames(ListBox list)
    {
        list.UpdateLayout();
        Drain();

        return (UIElementAutomationPeer.CreatePeerForElement(list).GetChildren() ?? [])
            .Select(p => p.GetName())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
    }

    /// <summary>
    /// Puts <paramref name="text"/> in the filter box and waits out the binding's delay, after which
    /// the list has been filtered for it, as it is for someone who has stopped typing.
    /// </summary>
    private static void Filter(TextBox box, string text)
    {
        box.Text = text;
        PumpPast(TimeSpan.FromMilliseconds(250));
    }

    // Pumps the dispatcher until a DispatcherTimer set for less than this has had time to tick.
    private static void PumpPast(TimeSpan delay)
    {
        var deadline = DateTime.UtcNow + delay;
        while (DateTime.UtcNow < deadline)
        {
            Drain();
            System.Threading.Thread.Sleep(20);
        }
        Drain();
    }

    private static void Drain()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
