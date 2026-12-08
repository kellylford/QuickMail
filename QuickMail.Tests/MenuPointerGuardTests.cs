// Issue #1121: Alt+H opened Help on its first item, then focus jumped to whichever item had opened
// under the mouse pointer (About QuickMail, the last one, in the report), although the pointer had
// not moved. WPF re-hit-tests a resting pointer whenever layout changes and raises MouseEnter on the
// item it finds; a MenuItem takes that as being pointed at, and focuses itself. MenuPointerGuard
// ignores a pointer that has not moved since a menu was opened from the keyboard.
//
// The first group raises the MouseEnter itself, with the pointer's position and the opening device
// pinned, so it runs anywhere: it asserts highlight, which a MenuItem takes whether or not the test
// process holds the foreground. The input-gated test is the report itself: a real pointer resting
// over the drop-down, a real Alt+H, and WPF's own re-hit-test.

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

[Collection("WpfTests")]
public class MenuPointerGuardTests
{
    private static readonly Point Resting = new(400, 300);

    [StaFact]
    public void FromTheKeyboard_APointerThatHasNotMoved_DoesNotChooseTheItemUnderIt()
    {
        using var fx = new BarFixture(fromKeyboard: true, pointer: Resting);
        fx.OpenHelp();

        fx.PointerEnters(fx.About);

        Assert.False(fx.About.IsHighlighted, "A pointer that never moved chose the item it rested on.");
    }

    [StaFact]
    public void FromTheKeyboard_ATopLevelMenuUnderAPointerThatHasNotMoved_DoesNotOpen()
    {
        using var fx = new BarFixture(fromKeyboard: true, pointer: Resting);
        fx.OpenHelp();

        // In menu mode a top-level header opens its menu when pointed at; a resting pointer over File
        // would have switched menus on its own.
        fx.PointerEnters(fx.File);

        Assert.False(fx.File.IsSubmenuOpen);
        Assert.True(fx.Help.IsSubmenuOpen);
    }

    /// <summary>The control for the tests above: WPF's own reaction, which they would otherwise see.</summary>
    [StaFact]
    public void OnceThePointerMoves_ItChoosesItemsAsAlways()
    {
        using var fx = new BarFixture(fromKeyboard: true, pointer: Resting);
        fx.OpenHelp();

        fx.Pointer = new Point(Resting.X + 3, Resting.Y);
        fx.PointerEnters(fx.About);

        Assert.True(fx.About.IsHighlighted);
    }

    [StaFact]
    public void OnceThePointerMoves_ATopLevelMenuUnderIt_OpensAsAlways()
    {
        using var fx = new BarFixture(fromKeyboard: true, pointer: Resting);
        fx.OpenHelp();

        fx.Pointer = new Point(Resting.X + 3, Resting.Y);
        fx.PointerEnters(fx.File);

        Assert.True(fx.File.IsSubmenuOpen);
    }

    [StaFact]
    public void MovingWithinTheItemThePointerRestedOn_ChoosesIt()
    {
        using var fx = new BarFixture(fromKeyboard: true, pointer: Resting);
        fx.OpenHelp();
        fx.PointerEnters(fx.About);
        Assert.False(fx.About.IsHighlighted);

        // WPF raises no second MouseEnter for an item the pointer is already over, only MouseMove.
        fx.Pointer = new Point(Resting.X, Resting.Y + 2);
        fx.PointerMovesOver(fx.About);

        Assert.True(fx.About.IsHighlighted, "The item the pointer moved within was never chosen.");
    }

    [StaFact]
    public void AMenuOpenedWithTheMouse_IsNotAffected()
    {
        using var fx = new BarFixture(fromKeyboard: false, pointer: Resting);
        fx.OpenHelp();

        fx.PointerEnters(fx.About);

        Assert.True(fx.About.IsHighlighted);
    }

    [StaFact]
    public void AltAndALetterFromAMessageBody_IsTreatedAsTheKeyboard()
    {
        // From inside a message body WPF never sees the key, so the most recent device can still be
        // the mouse; MenuBarAccess says it was the keyboard.
        using var fx = new BarFixture(fromKeyboard: false, pointer: Resting);
        Assert.True(MenuBarAccess.OpenByAccessKey(fx.Menu, 'h'));
        BarFixture.Drain();

        fx.PointerEnters(fx.About);

        Assert.False(fx.About.IsHighlighted);
    }

    [StaFact]
    public void AfterTheMenuCloses_TheGuardEnds()
    {
        using var fx = new BarFixture(fromKeyboard: true, pointer: Resting);
        fx.OpenHelp();
        fx.Help.IsSubmenuOpen = false;
        BarFixture.Drain();

        // Reopened with the mouse, the pointer still where it was: nothing from the earlier
        // keyboard open may linger.
        MenuPointerGuard.OpenedFromKeyboard = () => false;
        fx.OpenHelp();
        fx.PointerEnters(fx.About);

        Assert.True(fx.About.IsHighlighted);
    }

    [StaFact]
    public void AContextMenuOpenedFromTheKeyboard_IsGuardedToo()
    {
        // Shift+F10 opening on Reply and moving to Forward under a resting pointer was #864.
        using var fx = new BarFixture(fromKeyboard: true, pointer: Resting);
        var forward = new MenuItem { Header = "_Forward" };
        var menu = new ContextMenu { PlacementTarget = fx.Menu };
        menu.Items.Add(new MenuItem { Header = "_Reply" });
        menu.Items.Add(forward);
        menu.IsOpen = true;
        try
        {
            Assert.True(BarFixture.PumpUntil(() => menu.IsOpen
                && menu.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated));
            BarFixture.Drain();

            fx.PointerEnters(forward);

            Assert.False(forward.IsHighlighted);
        }
        finally { menu.IsOpen = false; BarFixture.Drain(); }
    }

    /// <summary>
    /// The report, with real input: the pointer rests over the middle of where Help drops down, a real
    /// Alt+H opens it, and WPF re-hit-tests the pointer as it does whenever layout changes. Focus goes
    /// to the first item and stays there.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealAltH_WithThePointerRestingOverTheMenu_StaysOnTheFirstItem()
    {
        using var fx = new BarFixture(fromKeyboard: null, pointer: null, onScreen: true);
        try
        {
            // Below the Help header, a few items down: over the drop-down once it opens.
            var header = fx.Help.PointToScreen(new Point(0, fx.Help.ActualHeight));
            OsInput.MoveTo(new Point(header.X + 40, header.Y + 90));
            Keyboard.Focus(fx.Box);
            BarFixture.Drain();
            Assert.Same(fx.Box, Keyboard.FocusedElement);   // setup: the window really has focus

            var gained = ContextMenuInitialFocusTests.RecordFocus(() =>
            {
                OsInput.PressAltKey((ushort)'H');
                Assert.True(BarFixture.PumpUntil(() => fx.Help.IsSubmenuOpen && Keyboard.FocusedElement is MenuItem),
                    "Alt+H did not open Help with an item focused.");
                // What the input manager does after any layout change, asked for directly so the
                // test does not depend on when the popup's layout happens to settle.
                Mouse.Synchronize();
                BarFixture.Drain();
                BarFixture.PumpFor(TimeSpan.FromMilliseconds(500));
                Mouse.Synchronize();
                BarFixture.Drain();
            });

            // Setup: the pointer really is over an item other than the first, or this proves nothing.
            Assert.Contains(fx.HelpItems.Skip(1), m => m.IsMouseOver);
            // WPF may focus the Help header on the way in; what must not happen is any item but the
            // first taking focus, before or after it.
            var items = gained.OfType<MenuItem>().Where(m => fx.HelpItems.Contains(m)).ToList();
            Assert.True(items.Count == 1 && ReferenceEquals(items[0], fx.HelpItems[0]),
                "Focus moved through: " + string.Join(" -> ", gained.Select(g => (g as MenuItem)?.Header ?? g?.GetType().Name)));
            Assert.Same(fx.HelpItems[0], Keyboard.FocusedElement);
        }
        finally { OsInput.ParkPointer(); }
    }

    /// <summary>A window whose menu bar reads File and Help, Help holding six items ending in About.</summary>
    private sealed class BarFixture : IDisposable
    {
        private static readonly string[] HelpHeaders =
            ["_Updates", "User _Guide", "_Keyboard Tutorial", "_Sound Tutorial", "_Report a Bug", "_About"];

        private readonly Func<bool> _savedKeyboard;
        private readonly Func<Point> _savedPointer;
        private readonly Window _window;

        public Menu Menu { get; }
        public MenuItem File { get; }
        public MenuItem Help { get; }
        public MenuItem[] HelpItems { get; }
        public MenuItem About => HelpItems[^1];
        public TextBox Box { get; }

        public Point Pointer { get; set; }

        /// <param name="fromKeyboard">Pins whether a menu counts as opened from the keyboard; null leaves the shipped check.</param>
        /// <param name="pointer">Pins the pointer's position; null leaves the real one.</param>
        public BarFixture(bool? fromKeyboard, Point? pointer, bool onScreen = false)
        {
            WpfTestHost.EnsureApplication();
            _savedKeyboard = MenuPointerGuard.OpenedFromKeyboard;
            _savedPointer = MenuPointerGuard.PointerPosition;
            if (fromKeyboard is { } k) MenuPointerGuard.OpenedFromKeyboard = () => k;
            if (pointer is { } p)
            {
                Pointer = p;
                MenuPointerGuard.PointerPosition = () => Pointer;
            }

            File = new MenuItem { Header = "_File" };
            File.Items.Add(new MenuItem { Header = "_New" });
            Help = new MenuItem { Header = "_Help" };
            HelpItems = HelpHeaders.Select(h => new MenuItem { Header = h }).ToArray();
            foreach (var item in HelpItems) Help.Items.Add(item);
            Menu = new Menu { IsMainMenu = true };
            Menu.Items.Add(File);
            Menu.Items.Add(Help);

            Box = new TextBox();
            var panel = new DockPanel();
            DockPanel.SetDock(Menu, Dock.Top);
            panel.Children.Add(Menu);
            panel.Children.Add(Box);
            _window = new Window
            {
                Content = panel, Width = 400, Height = 300, ShowInTaskbar = false,
                WindowStyle = onScreen ? WindowStyle.SingleBorderWindow : WindowStyle.None,
            };
            if (onScreen) _window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            else { _window.Left = -10000; _window.Top = -10000; }
            _window.Show();
            _window.Activate();
            _ = PumpUntil(() => !onScreen || _window.IsActive);
            Drain();
        }

        /// <summary>Opens Help, then lets WPF's own short "ignore the pointer while opening" window pass.</summary>
        public void OpenHelp()
        {
            Help.IsSubmenuOpen = true;
            Assert.True(PumpUntil(() => Help.IsSubmenuOpen
                && Help.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated));
            Drain();
        }

        /// <summary>The MouseEnter WPF raises on an element the pointer is found over, moved or not.</summary>
        public void PointerEnters(MenuItem item)
        {
            item.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });
            Drain();
        }

        public void PointerMovesOver(MenuItem item)
        {
            item.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseMoveEvent });
            Drain();
        }

        public void Dispose()
        {
            try
            {
                foreach (var m in new[] { File, Help }) m.IsSubmenuOpen = false;
                typeof(System.Windows.Controls.Primitives.MenuBase)
                    .GetProperty("IsMenuMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(Menu, false);
                Drain();
                _window.Close();
            }
            finally
            {
                MenuPointerGuard.OpenedFromKeyboard = _savedKeyboard;
                MenuPointerGuard.PointerPosition = _savedPointer;
            }
        }

        public static bool PumpUntil(Func<bool> condition)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Drain();
            while (!condition())
            {
                if (clock.Elapsed >= TimeSpan.FromSeconds(5)) return false;
                System.Threading.Thread.Sleep(10);
                Drain();
            }
            return true;
        }

        public static void PumpFor(TimeSpan span)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed < span) { System.Threading.Thread.Sleep(10); Drain(); }
        }

        /// <summary>Runs everything queued, down to SystemIdle: past WPF's Background-priority reset of its own pointer guard.</summary>
        public static void Drain()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }
}
