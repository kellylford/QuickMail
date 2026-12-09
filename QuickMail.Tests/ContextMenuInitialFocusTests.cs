// Issue #693: a context menu opened from the keyboard took focus twice, first on the menu itself
// and then on its first item, so a screen reader was cut off and a braille display flickered.
// ContextMenuInitialFocus delegates the menu's own focus request to the item, so focus changes once.
//
// The first group runs everywhere. It asserts through the menu's focus scope, which records the
// item the menu opened on whether or not the test process holds the foreground (see the long
// comment in AddressBookFilterMenuTests). The input-gated group asserts real keyboard focus, which
// needs an active, foreground window: that is the claim the issue is about, that the menu itself
// never takes keyboard focus on the way to the item.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

[Collection("WpfTests")]
public class ContextMenuInitialFocusTests
{
    [StaFact]
    public void FromTheKeyboard_TheMenuOpensOnItsFirstItem()
    {
        using var fx = new MenuFixture(fromKeyboard: true);
        fx.Open();

        Assert.Same(fx.Reply, FocusManager.GetFocusedElement(fx.Menu));
    }

    [StaFact]
    public void FromTheMouse_NoItemIsChosen()
    {
        using var fx = new MenuFixture(fromKeyboard: false);
        fx.Open();

        // WPF's own behaviour, kept for the mouse: the menu is open with nothing highlighted.
        Assert.IsNotType<MenuItem>(FocusManager.GetFocusedElement(fx.Menu));
    }

    [StaFact]
    public void ADisabledFirstItem_AndSeparators_AreSkipped()
    {
        using var fx = new MenuFixture(fromKeyboard: true, firstItemEnabled: false);
        fx.Open();

        // The item Down would have reached: past the disabled one and the separator.
        Assert.Same(fx.Forward, FocusManager.GetFocusedElement(fx.Menu));
    }

    [StaFact]
    public void AMenuCanChooseTheItemItOpensOn()
    {
        using var fx = new MenuFixture(fromKeyboard: true);
        ContextMenuInitialFocus.SetInitialItem(fx.Menu, _ => fx.Forward);
        fx.Open();

        Assert.Same(fx.Forward, FocusManager.GetFocusedElement(fx.Menu));
    }

    [StaFact]
    public void AChoiceMenu_OpensOnItsCheckedItem()
    {
        // The toolbar's Sync range and View mode menus use CheckedItem this way.
        using var fx = new MenuFixture(fromKeyboard: true);
        fx.Forward.IsCheckable = true;
        fx.Forward.IsChecked = true;
        ContextMenuInitialFocus.SetInitialItem(fx.Menu, ContextMenuInitialFocus.CheckedItem);
        fx.Open();

        Assert.Same(fx.Forward, FocusManager.GetFocusedElement(fx.Menu));
    }

    [StaFact]
    public void AChoiceMenuWithNothingChecked_OpensOnItsFirstItem()
    {
        using var fx = new MenuFixture(fromKeyboard: true);
        ContextMenuInitialFocus.SetInitialItem(fx.Menu, ContextMenuInitialFocus.CheckedItem);
        fx.Open();

        Assert.Same(fx.Reply, FocusManager.GetFocusedElement(fx.Menu));
    }

    [StaFact]
    public void AChosenItemThatCannotTakeFocus_FallsBackToTheFirst()
    {
        using var fx = new MenuFixture(fromKeyboard: true);
        fx.Forward.IsEnabled = false;
        ContextMenuInitialFocus.SetInitialItem(fx.Menu, _ => fx.Forward);
        fx.Open();

        Assert.Same(fx.Reply, FocusManager.GetFocusedElement(fx.Menu));
    }

    [StaFact]
    public void AMenuWithNoItemThatCanTakeFocus_KeepsFocusItself()
    {
        using var fx = new MenuFixture(fromKeyboard: true);
        foreach (var item in fx.Menu.Items.OfType<MenuItem>())
            item.IsEnabled = false;
        fx.Open();

        Assert.IsNotType<MenuItem>(FocusManager.GetFocusedElement(fx.Menu));
    }

    /// <summary>
    /// The issue itself: with real keyboard focus, opening the menu moves focus once, from the
    /// list straight to the first item. The menu never holds keyboard focus on the way. Needs a
    /// foreground window, so it is an input test; in a background process keyboard focus cannot
    /// enter the popup at all and the test would prove nothing.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void FromTheKeyboard_FocusMovesOnce_StraightToTheFirstItem()
    {
        using var fx = new MenuFixture(fromKeyboard: true);
        // The hard case: the pointer resting where Forward will appear (#864, #1121).
        fx.RestPointerOverTheDropDown();
        Keyboard.Focus(fx.Row);
        MenuFixture.DoEvents();
        Assert.Same(fx.Row, Keyboard.FocusedElement);   // setup: the window really has focus

        var gained = RecordFocus(() => { fx.Open(); ReHitTestThePointer(); });
        fx.AssertThePointerIsOverALaterItem();

        // The focus history first: when this fails, the order focus moved in is the diagnosis.
        Assert.True(gained.Count == 1 && ReferenceEquals(gained[0], fx.Reply),
            "Focus moved through: " + DescribeFocus(gained));
        Assert.Same(fx.Reply, Keyboard.FocusedElement);
    }

    /// <summary>
    /// Delegating the menu's focus request must not lose what the menu remembers to go back to:
    /// closing it returns focus to the row it was opened from, as before.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ClosingTheMenu_ReturnsFocusToWhereItWasOpened()
    {
        using var fx = new MenuFixture(fromKeyboard: true);
        // The pointer resting over the drop-down, as in the test above (#864, #1121).
        fx.RestPointerOverTheDropDown();
        Keyboard.Focus(fx.Row);
        MenuFixture.DoEvents();
        Assert.Same(fx.Row, Keyboard.FocusedElement);

        fx.Open();
        ReHitTestThePointer();
        Assert.Same(fx.Reply, Keyboard.FocusedElement);

        fx.Menu.IsOpen = false;
        Assert.True(MenuFixture.PumpUntil(() => ReferenceEquals(Keyboard.FocusedElement, fx.Row)),
            $"Focus did not return to the row; it is on {Keyboard.FocusedElement?.GetType().Name ?? "nothing"}.");
    }

    /// <summary>
    /// Real Shift+F10, sent through Windows, with nothing pinned: this is the shipped check on the
    /// most recent input device, and WPF's own route from the key to the row's context menu. Focus
    /// moves once, from the row straight to Reply.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealShiftF10_OnARow_FocusMovesOnce_StraightToReply()
    {
        using var fx = new MenuFixture(fromKeyboard: null);
        // Shift+F10 opens the menu at the row. The pointer rests where Forward will appear: an item
        // under a resting pointer used to take focus (#864, #1121), and this is the case that proves
        // it no longer does.
        // A keyboard-opened context menu is placed by WPF itself, not by Placement, so open it once
        // to learn where Forward appears, then rest the pointer there.
        Keyboard.Focus(fx.Row);
        MenuFixture.DoEvents();
        OsInput.PressKey(OsInput.VK_F10, shift: true);
        Assert.True(MenuFixture.PumpUntil(() => fx.Menu.IsOpen && fx.Forward.IsVisible),
            "Setup: Shift+F10 did not open the menu.");
        var forward = fx.Forward.PointToScreen(new Point(fx.Forward.ActualWidth / 2, fx.Forward.ActualHeight / 2));
        fx.Menu.IsOpen = false;
        Assert.True(MenuFixture.PumpUntil(() => !fx.Menu.IsOpen));
        OsInput.MoveTo(forward);
        MenuFixture.DoEvents();
        Keyboard.Focus(fx.Row);
        MenuFixture.DoEvents();
        Assert.Same(fx.Row, Keyboard.FocusedElement);   // setup: the window really has focus

        var gained = RecordFocus(() =>
        {
            OsInput.PressKey(OsInput.VK_F10, shift: true);
            Assert.True(MenuFixture.PumpUntil(() => fx.Menu.IsOpen && Keyboard.FocusedElement is MenuItem),
                $"Shift+F10 did not open the menu with an item focused; focus is on {Keyboard.FocusedElement?.GetType().Name ?? "nothing"}.");
            ReHitTestThePointer();
        });
        fx.AssertThePointerIsOverALaterItem();

        // The focus history first: when this fails, the order focus moved in is the diagnosis.
        Assert.True(gained.Count == 1 && ReferenceEquals(gained[0], fx.Reply),
            "Focus moved through: " + DescribeFocus(gained));
        Assert.Same(fx.Reply, Keyboard.FocusedElement);
    }

    /// <summary>
    /// A real right-click, with nothing pinned: the menu opens as WPF has always opened it for the
    /// mouse, with no item focused or highlighted.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealRightClick_OpensWithNoItemFocused()
    {
        using var fx = new MenuFixture(fromKeyboard: null);
        Keyboard.Focus(fx.Row);
        MenuFixture.DoEvents();
        Assert.Same(fx.Row, Keyboard.FocusedElement);

        var centre = fx.Row.PointToScreen(new Point(fx.Row.ActualWidth / 2, fx.Row.ActualHeight / 2));
        OsInput.RightClickAt(centre);
        Assert.True(MenuFixture.PumpUntil(() => fx.Menu.IsOpen), "A right-click did not open the menu.");
        MenuFixture.DoEvents();

        Assert.IsNotType<MenuItem>(Keyboard.FocusedElement);
        Assert.DoesNotContain(fx.Menu.Items.OfType<MenuItem>(), m => m.IsHighlighted || m.IsKeyboardFocused);
    }

    private static string DescribeFocus(IEnumerable<object?> gained) =>
        string.Join(" -> ", gained.Select(g => g switch
        {
            MenuItem m   => $"MenuItem {m.Header}",
            null         => "(nothing)",
            _            => g.GetType().Name,
        }));

    /// <summary>
    /// What WPF's input manager does after any layout change: hit-tests the resting pointer again.
    /// Asked for directly, so a test does not depend on when a popup's layout happens to settle.
    /// </summary>
    internal static void ReHitTestThePointer()
    {
        MenuFixture.DoEvents();
        Mouse.Synchronize();
        MenuFixture.DoEvents();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMilliseconds(300)) { System.Threading.Thread.Sleep(10); MenuFixture.DoEvents(); }
        Mouse.Synchronize();
        MenuFixture.DoEvents();
    }

    /// <summary>Every element that gains keyboard focus while <paramref name="act"/> runs, in order.</summary>
    internal static List<object?> RecordFocus(Action act)
    {
        var gained = new List<object?>();
        void Record(object? s, ProcessInputEventArgs e)
        {
            if (e.StagingItem.Input is KeyboardFocusChangedEventArgs k
                && k.RoutedEvent == Keyboard.GotKeyboardFocusEvent)
                gained.Add(k.NewFocus);
        }
        InputManager.Current.PostProcessInput += Record;
        try { act(); }
        finally { InputManager.Current.PostProcessInput -= Record; }
        return gained;
    }

    /// <summary>
    /// A window with one list row whose context menu reads Reply (optionally disabled), a separator,
    /// then Forward and Delete: the shape of the message menu's opening items.
    /// </summary>
    private sealed class MenuFixture : IDisposable
    {
        private readonly Func<bool> _savedPredicate;
        private readonly Func<bool> _savedGuardPredicate;
        private readonly Window _window;

        public ContextMenu Menu { get; }
        public MenuItem Reply { get; }
        public MenuItem Forward { get; }
        public ListBoxItem Row { get; }

        /// <param name="fromKeyboard">Pins whether the menu counts as opened from the keyboard.
        /// Null leaves the shipped check alone, for the tests that send real input.</param>
        public MenuFixture(bool? fromKeyboard, bool firstItemEnabled = true)
        {
            WpfTestHost.EnsureApplication();
            _savedPredicate = ContextMenuInitialFocus.OpenedFromKeyboard;
            _savedGuardPredicate = MenuPointerGuard.OpenedFromKeyboard;
            if (fromKeyboard is { } pinned)
            {
                ContextMenuInitialFocus.OpenedFromKeyboard = () => pinned;
                MenuPointerGuard.OpenedFromKeyboard = () => pinned;
            }

            Reply   = new MenuItem { Header = "_Reply", IsEnabled = firstItemEnabled };
            Forward = new MenuItem { Header = "_Forward" };
            Menu = new ContextMenu();
            Menu.Items.Add(Reply);
            Menu.Items.Add(new Separator());
            Menu.Items.Add(Forward);
            Menu.Items.Add(new MenuItem { Header = "_Delete" });

            Row = new ListBoxItem { Content = "A message" };
            var list = new ListBox { ContextMenu = Menu };
            list.Items.Add(Row);

            _window = new Window
            {
                Content = list, Width = 300, Height = 200, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            _window.Show();
            _window.Activate();
            _window.UpdateLayout();
            _ = PumpUntil(() => _window.IsActive);
        }

        public void Open()
        {
            Menu.PlacementTarget = Row;
            Menu.IsOpen = true;
            Assert.True(PumpUntil(() => Menu.IsOpen
                    && Menu.ItemContainerGenerator.Status
                       == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated),
                "The menu did not open with its items generated within 5 seconds.");
        }

        public void Dispose()
        {
            try
            {
                Menu.IsOpen = false;
                DoEvents();
                _window.Close();
            }
            finally
            {
                ContextMenuInitialFocus.OpenedFromKeyboard = _savedPredicate;
                MenuPointerGuard.OpenedFromKeyboard = _savedGuardPredicate;
            }
        }

        /// <summary>
        /// Opens the menu below the row rather than at the pointer, and rests the real pointer where
        /// Forward will appear: an item other than the one the menu opens on (#864, #1121).
        /// </summary>
        public void RestPointerOverTheDropDown()
        {
            Menu.PlacementTarget = Row;
            Menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            // Reply, then the separator, then Forward: about 40 px down is Forward.
            var below = Row.PointToScreen(new Point(30, Row.ActualHeight + 42));
            OsInput.MoveTo(below);
            DoEvents();
        }

        /// <summary>
        /// Setup check for the tests that rest the pointer over the menu: it really is over an item
        /// other than Reply, or the test proves nothing.
        /// </summary>
        public void AssertThePointerIsOverALaterItem() =>
            Assert.Contains(Menu.Items.OfType<MenuItem>().Where(m => !ReferenceEquals(m, Reply)), m => m.IsMouseOver);

        public static bool PumpUntil(Func<bool> condition)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            DoEvents();
            while (!condition())
            {
                if (clock.Elapsed >= TimeSpan.FromSeconds(5)) return false;
                System.Threading.Thread.Sleep(10);
                DoEvents();
            }
            return true;
        }

        public static void DoEvents()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
    }
}
