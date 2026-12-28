// Regression tests for issue #1531: focus entering a radio group landed on the first button, not on
// the checked one. In Settings, with Window chosen under "Message Open Mode" and saved, coming back
// to the group by Tab, Shift+Tab or Alt+M put focus on "Reading pane, not checked", and one Down
// Arrow there silently changed the saved choice to Tab.
//
// The cause, measured with real keys (RealKeysEnterTheGroupAtTheSavedChoiceByEveryRoute, on CI
// without the fix): TabControl's Ctrl+Tab moves focus into the new page while Ctrl is still held, so
// WPF follows ControlTabNavigation, which was left at Continue, and focus entered the group at its
// first button. WPF then remembered that button as where Tab enters the group, so Tab, Shift+Tab and
// Alt+M came back to it. The logical-focus tests below passed without the fix too (a window that is
// not active gets no keyboard focus, so nothing enters the group the way a person does); only the
// real-keys tests show the bug. They stay as guards on WPF's own traversal.
//
// The Settings tests show the real dialog and walk WPF's real Tab traversal with TabOrderWalker
// (logical focus, so they do not depend on owning the foreground). The access key is driven at the
// group box's own OnAccessKey, as ViewManagerEditReachableTests explains: AccessKeyManager.ProcessKey
// finds no target for a window shown on a test thread.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation.Peers;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

[Collection("WpfTests")]
public class RadioGroupFocusEntryTests
{
    // ── The real Settings dialog ────────────────────────────────────────────────────────────

    /// <summary>Settings opened with <paramref name="mode"/> already chosen, on the Windowing tab.</summary>
    private static (SettingsDialog window, TabItem tab, GroupBox box, RadioButton[] buttons) OpenWindowing(string mode)
    {
        WpfTestHost.EnsureApplication();
        var vm = new SettingsViewModel(new StubConfigService(), new StubCommandRegistry())
        {
            MessageOpenMode = mode,   // the saved choice, as loaded before the dialog is built
        };
        var window = new SettingsDialog(vm) { ShowInTaskbar = false, ShowActivated = false };
        window.Show();

        var tab = FindAll<TabItem>(window)
            .Single(t => AutomationProperties.GetName(t) == "Windowing settings");
        tab.IsSelected = true;
        window.UpdateLayout();
        TabOrderWalker.Drain();

        var box = FindAll<GroupBox>(window)
            .Single(g => AutomationProperties.GetName(g) == "Message open mode settings");
        var buttons = FindAll<RadioButton>(box).Where(b => b.GroupName == "MessageOpenMode").ToArray();
        Assert.Equal(3, buttons.Length);
        return (window, tab, box, buttons);
    }

    private static RadioButton Button(RadioButton[] buttons, string name) =>
        buttons.Single(b => AutomationProperties.GetName(b) == name);

    [StaFact]
    public void TabIntoAGroupCheckedAtLoadLandsOnTheCheckedButton()
    {
        var (window, tab, _, buttons) = OpenWindowing("window");
        try
        {
            TabOrderWalker.StartAt(window, tab, "Windowing tab");
            var landed = StepUntilInGroup(window, buttons, FocusNavigationDirection.Next);
            Assert.Same(Button(buttons, "Window"), landed);
            Assert.True(landed.IsChecked);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ShiftTabIntoAGroupCheckedAtLoadLandsOnTheCheckedButton()
    {
        var (window, _, _, buttons) = OpenWindowing("window");
        try
        {
            var save = window.FindName("SaveButton") as Button;
            Assert.NotNull(save);
            TabOrderWalker.StartAt(window, save, "Save");
            var landed = StepUntilInGroup(window, buttons, FocusNavigationDirection.Previous);
            Assert.Same(Button(buttons, "Window"), landed);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AccessKeyIntoAGroupCheckedAtLoadLandsOnTheCheckedButton()
    {
        var (window, tab, box, buttons) = OpenWindowing("window");
        try
        {
            TabOrderWalker.StartAt(window, tab, "Windowing tab");
            PressAccessKey(box, "M");
            TabOrderWalker.Drain();
            Assert.Same(Button(buttons, "Window"), FocusManager.GetFocusedElement(window));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TabIntoAGroupWithTheMiddleButtonCheckedLandsOnIt()
    {
        // Not just the last button: the middle one too.
        var (window, tab, _, buttons) = OpenWindowing("tab");
        try
        {
            TabOrderWalker.StartAt(window, tab, "Windowing tab");
            Assert.Same(Button(buttons, "Tab"), StepUntilInGroup(window, buttons, FocusNavigationDirection.Next));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TabIntoAGroupAfterTheChoiceChangedLandsOnTheNewChoice()
    {
        var (window, tab, _, buttons) = OpenWindowing("window");
        try
        {
            // Changed through the binding while the dialog is open, as Restore Defaults would.
            ((SettingsViewModel)window.DataContext).MessageOpenMode = "tab";
            TabOrderWalker.Drain();

            TabOrderWalker.StartAt(window, tab, "Windowing tab");
            Assert.Same(Button(buttons, "Tab"), StepUntilInGroup(window, buttons, FocusNavigationDirection.Next));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void SelectingTheTabAgainStillEntersAtTheCheckedButton()
    {
        // Loaded is raised again each time the tab is selected; the entry must survive it.
        var (window, tab, _, buttons) = OpenWindowing("window");
        try
        {
            var general = FindAll<TabItem>(window).Single(t => AutomationProperties.GetName(t) == "General settings");
            general.IsSelected = true;
            window.UpdateLayout();
            TabOrderWalker.Drain();
            tab.IsSelected = true;
            window.UpdateLayout();
            TabOrderWalker.Drain();

            TabOrderWalker.StartAt(window, tab, "Windowing tab");
            Assert.Same(Button(buttons, "Window"), StepUntilInGroup(window, buttons, FocusNavigationDirection.Next));
        }
        finally { window.Close(); }
    }

    // ── A plain group in a plain window: nothing checked ───────────────────────────────────

    [StaFact]
    public void TabIntoAGroupWithNothingCheckedLandsOnTheFirstButtonAsBefore()
    {
        WpfTestHost.EnsureApplication();
        var before = new TextBox { Name = "Before" };
        var panel = new StackPanel();
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        RadioGroupNavigation.SetSelectionFollowsFocus(panel, true);
        var buttons = Enumerable.Range(0, 3)
            .Select(i => new RadioButton { GroupName = "G", Content = $"Option {i}" }).ToArray();
        foreach (var b in buttons) panel.Children.Add(b);
        var root = new StackPanel();
        root.Children.Add(before);
        root.Children.Add(panel);
        var window = new Window { Width = 300, Height = 300, ShowActivated = false, ShowInTaskbar = false, Content = root };
        try
        {
            window.Show();
            TabOrderWalker.Drain();
            TabOrderWalker.StartAt(window, before, "Before");
            var landed = StepUntilInGroup(window, buttons, FocusNavigationDirection.Next);
            Assert.Same(buttons[0], landed);
            Assert.All(buttons, b => Assert.False(b.IsChecked));   // entering never chooses
        }
        finally { window.Close(); }
    }

    // ── Real keys: the path the acceptance run took ─────────────────────────────────────────

    /// <summary>
    /// The way a person reaches the group: Settings opens, Ctrl+Tab to Windowing, then Shift+Tab to
    /// the tab and Tab back in, Shift+Tab in from Save, and Alt+M. Every route must arrive at the
    /// saved choice, and a Down Arrow from there must choose the next button (Window wraps to
    /// Reading pane), which proves where focus really was.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealKeysEnterTheGroupAtTheSavedChoiceByEveryRoute()
    {
        const ushort VK_TAB = 0x09, VK_DOWN = 0x28, VK_M = 0x4D;
        WpfTestHost.EnsureApplication();
        var previousModifiers = RadioGroupNavigation.ModifiersOf;
        RadioGroupNavigation.ModifiersOf = e => e.KeyboardDevice.Modifiers;   // real keys: the real read
        var vm = new SettingsViewModel(new StubConfigService(), new StubCommandRegistry()) { MessageOpenMode = "window" };
        var window = new SettingsDialog(vm) { ShowInTaskbar = false };
        try
        {
            window.Show();
            InputTestWindow.TakeForeground(window, "settings");
            var tab = FindAll<TabItem>(window).Single(t => AutomationProperties.GetName(t) == "Windowing settings");
            var box = FindAll<GroupBox>(window).Single(g => AutomationProperties.GetName(g) == "Message open mode settings");
            var buttons = FindAll<RadioButton>(box).Where(b => b.GroupName == "MessageOpenMode").ToArray();
            var windowButton = Button(buttons, "Window");
            var save = window.FindName("SaveButton") as Button;
            Assert.NotNull(save);

            string Focused() => Keyboard.FocusedElement is FrameworkElement fe ? TabOrderWalker.Describe(fe) : "nothing";

            for (var i = 0; i < 8 && !tab.IsSelected; i++)
            {
                OsInput.PressKeyWith(VK_TAB, ctrl: true, shift: false);
                InputTestWindow.PumpUntil(() => false, 300);
            }
            Assert.True(tab.IsSelected, "setup: Ctrl+Tab never reached the Windowing tab");
            InputTestWindow.PumpUntil(() => false, 300);
            var afterCtrlTab = Focused();
            // Ctrl+Tab moves focus into the new tab's content. If that lands in the group, it must be
            // on the saved choice: landing on Reading pane is how the bug began.
            Assert.True(buttons.All(b => !b.IsKeyboardFocused) || windowButton.IsKeyboardFocused,
                $"Ctrl+Tab to Windowing put focus on {afterCtrlTab}");

            // Shift+Tab to the tab, then Tab into the group.
            OsInput.PressKey(VK_TAB, shift: true);
            Assert.True(InputTestWindow.PumpUntil(() => tab.IsKeyboardFocused),
                $"Shift+Tab after Ctrl+Tab (which left focus on {afterCtrlTab}) went to {Focused()}, not the tab");
            OsInput.PressKey(VK_TAB);
            Assert.True(InputTestWindow.PumpUntil(() => windowButton.IsKeyboardFocused),
                $"Tab into the group: focus on {Focused()} (Ctrl+Tab had left it on {afterCtrlTab})");

            // Shift+Tab in from Save.
            Keyboard.Focus(save);
            Assert.True(InputTestWindow.PumpUntil(() => save!.IsKeyboardFocused), "setup: Save never got focus");
            for (var i = 0; i < 6 && buttons.All(b => !b.IsKeyboardFocused); i++)
            {
                OsInput.PressKey(VK_TAB, shift: true);
                InputTestWindow.PumpUntil(() => false, 200);
            }
            Assert.True(windowButton.IsKeyboardFocused, $"Shift+Tab into the group: focus on {Focused()}");

            // Alt+M from the tab.
            Keyboard.Focus(tab);
            Assert.True(InputTestWindow.PumpUntil(() => tab.IsKeyboardFocused), "setup: the tab never got focus");
            OsInput.PressAltKey(VK_M);
            Assert.True(InputTestWindow.PumpUntil(() => windowButton.IsKeyboardFocused), $"Alt+M: focus on {Focused()}");

            // A button's own access key from outside the group chooses that button, and focus goes
            // with it: Alt+P is "Reading _pane", Alt+W is "_Window". Focus goes straight there, never
            // by way of the old choice, which a screen reader would speak first.
            Keyboard.Focus(tab);
            Assert.True(InputTestWindow.PumpUntil(() => tab.IsKeyboardFocused), "setup: the tab never got focus");
            var readingPane = Button(buttons, "Reading pane");
            var focusedOnTheWay = new List<string>();
            KeyboardFocusChangedEventHandler record = (_, e) =>
                focusedOnTheWay.Add(e.NewFocus is FrameworkElement fe ? TabOrderWalker.Describe(fe) : "nothing");
            window.AddHandler(Keyboard.GotKeyboardFocusEvent, record, handledEventsToo: true);
            OsInput.PressAltKey(0x50);   // P
            Assert.True(InputTestWindow.PumpUntil(() => readingPane.IsKeyboardFocused && vm.MessageOpenMode == "readingPane"),
                $"Alt+P: mode {vm.MessageOpenMode}, focus on {Focused()}");
            window.RemoveHandler(Keyboard.GotKeyboardFocusEvent, record);
            Assert.Single(focusedOnTheWay);
            OsInput.PressAltKey(0x57);   // W
            Assert.True(InputTestWindow.PumpUntil(() => windowButton.IsKeyboardFocused && vm.MessageOpenMode == "window"),
                $"Alt+W: mode {vm.MessageOpenMode}, focus on {Focused()}");

            // A screen reader's UI Automation SetFocus on "Tab" focuses it without choosing it, as in
            // a native group. Leaving the group from there must not make "Tab" its entry: Alt+M comes
            // back to Window.
            var tabButton = Button(buttons, "Tab");
            UIElementAutomationPeer.CreatePeerForElement(tabButton).SetFocus();
            Assert.True(InputTestWindow.PumpUntil(() => tabButton.IsKeyboardFocused), $"UIA SetFocus: focus on {Focused()}");
            Assert.Equal("window", vm.MessageOpenMode);
            Keyboard.Focus(tab);
            Assert.True(InputTestWindow.PumpUntil(() => tab.IsKeyboardFocused), "setup: the tab never got focus");
            OsInput.PressAltKey(VK_M);
            Assert.True(InputTestWindow.PumpUntil(() => windowButton.IsKeyboardFocused),
                $"Alt+M after a UIA SetFocus on Tab: focus on {Focused()}");

            // Down from the saved choice chooses the next button (wrapping), so focus was really there.
            OsInput.PressKey(VK_DOWN);
            Assert.True(InputTestWindow.PumpUntil(() => vm.MessageOpenMode == "readingPane"),
                $"Down from Window: mode is {vm.MessageOpenMode}, focus on {Focused()}");
        }
        finally
        {
            RadioGroupNavigation.ModifiersOf = previousModifiers;
            window.Close();
        }
    }

    // ── Real keys: an entry WPF would otherwise get wrong ───────────────────────────────────

    /// <summary>
    /// The three ways the remembered entry used to go stale, each followed by real keys into the
    /// group. Tab page "Group" holds the group box "_Mode" with three buttons, then a text box; page
    /// "Other" holds one text box. The group comes first on its page, as in Settings, so Ctrl+Tab to
    /// the page enters it.
    /// <list type="bullet">
    /// <item>The choice changes while the group is disabled, then it is enabled: Tab lands on it.</item>
    /// <item>The choice changes while that button alone is disabled, then it is enabled: Shift+Tab
    /// lands on it.</item>
    /// <item>A UI Automation SetFocus rests focus on an unchecked button: Ctrl+Tab away and back,
    /// then Alt+M, both land on the checked button.</item>
    /// </list>
    /// Each entry must be one focus change, straight to the checked button. A Down Arrow from there
    /// must choose the next button, which proves where focus was.
    /// </summary>
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealKeysEnterAGroupWhoseEntryWentStaleAtTheCheckedButton()
    {
        const ushort VK_TAB = 0x09, VK_DOWN = 0x28, VK_M = 0x4D;
        WpfTestHost.EnsureApplication();
        var previousModifiers = RadioGroupNavigation.ModifiersOf;
        RadioGroupNavigation.ModifiersOf = e => e.KeyboardDevice.Modifiers;   // real keys: the real read

        var after = new TextBox { Name = "After" };
        var other = new TextBox { Name = "Other" };
        var panel = new StackPanel();
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        var buttons = new RadioButton[3];
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i] = new RadioButton { GroupName = "Mode", Content = $"Option {i}", IsChecked = i == 0 };
            AutomationProperties.SetName(buttons[i], $"Option {i}");
            panel.Children.Add(buttons[i]);
        }
        RadioGroupNavigation.SetSelectionFollowsFocus(panel, true);
        var box = new GroupBox { Header = "_Mode", Content = panel };
        var page = new StackPanel();
        page.Children.Add(box);
        page.Children.Add(after);
        var tabs = new TabControl();
        var groupTab = new TabItem { Header = "Group", Content = page };
        var otherTab = new TabItem { Header = "Other", Content = other };
        tabs.Items.Add(groupTab);
        tabs.Items.Add(otherTab);
        var window = new Window { Content = tabs, Width = 400, Height = 300, ShowInTaskbar = false, Title = "Radio entry" };

        var radioFocus = new List<string>();
        KeyboardFocusChangedEventHandler record = (_, e) =>
        {
            if (e.NewFocus is RadioButton rb) radioFocus.Add(AutomationProperties.GetName(rb));
        };
        string Focused() => Keyboard.FocusedElement is FrameworkElement fe ? TabOrderWalker.Describe(fe) : "nothing";
        void Enter(string route, Action press, RadioButton expected)
        {
            radioFocus.Clear();
            press();
            Assert.True(InputTestWindow.PumpUntil(() => expected.IsKeyboardFocused), $"{route}: focus on {Focused()}");
            InputTestWindow.PumpUntil(() => false, 200);
            Assert.Equal([AutomationProperties.GetName(expected)], radioFocus);   // one change, straight there
        }
        void FocusOn(UIElement element)
        {
            Keyboard.Focus(element);
            Assert.True(InputTestWindow.PumpUntil(() => element.IsKeyboardFocused), $"setup: {element} never got focus");
        }

        try
        {
            window.Show();
            InputTestWindow.TakeForeground(window, "radio entry");
            window.AddHandler(Keyboard.GotKeyboardFocusEvent, record, handledEventsToo: true);

            // 1. Chosen while the group was disabled.
            box.IsEnabled = false;
            buttons[2].IsChecked = true;
            box.IsEnabled = true;
            FocusOn(groupTab);
            Enter("Tab after the group was enabled", () => OsInput.PressKey(VK_TAB), buttons[2]);

            // 2. Chosen while that button alone was disabled, with focus already outside the group,
            //    so only the button's own enabling can correct the entry.
            FocusOn(after);
            buttons[1].IsEnabled = false;
            buttons[1].IsChecked = true;
            buttons[1].IsEnabled = true;
            Enter("Shift+Tab after the button was enabled", () => OsInput.PressKey(VK_TAB, shift: true), buttons[1]);

            // 3. Focus rested on an unchecked button by UI Automation, then left the group.
            UIElementAutomationPeer.CreatePeerForElement(buttons[2]).SetFocus();
            Assert.True(InputTestWindow.PumpUntil(() => buttons[2].IsKeyboardFocused), $"UIA SetFocus: focus on {Focused()}");
            Assert.True(buttons[1].IsChecked);
            FocusOn(after);
            OsInput.PressKeyWith(VK_TAB, ctrl: true, shift: false);
            Assert.True(InputTestWindow.PumpUntil(() => otherTab.IsSelected), "Ctrl+Tab never reached the other tab");
            Enter("Ctrl+Tab back to the group's tab", () => OsInput.PressKeyWith(VK_TAB, ctrl: true, shift: false), buttons[1]);
            FocusOn(groupTab);
            Enter("Alt+M", () => OsInput.PressAltKey(VK_M), buttons[1]);

            // Down from the checked button chooses the next one, so focus was really there.
            OsInput.PressKey(VK_DOWN);
            Assert.True(InputTestWindow.PumpUntil(() => buttons[2].IsChecked == true && buttons[2].IsKeyboardFocused),
                $"Down from Option 1: focus on {Focused()}");
        }
        finally
        {
            window.RemoveHandler(Keyboard.GotKeyboardFocusEvent, record);
            RadioGroupNavigation.ModifiersOf = previousModifiers;
            window.Close();
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Tabs in <paramref name="direction"/> until focus is on one of the group's buttons.</summary>
    private static RadioButton StepUntilInGroup(Window window, RadioButton[] group, FocusNavigationDirection direction)
    {
        var visited = new List<string>();
        for (var i = 0; i < 60; i++)
        {
            if (FocusManager.GetFocusedElement(window) is not UIElement current) break;
            if (!current.MoveFocus(new TraversalRequest(direction))) break;
            TabOrderWalker.Drain();
            var now = FocusManager.GetFocusedElement(window);
            if (now is RadioButton rb && group.Contains(rb)) return rb;
            visited.Add(now is FrameworkElement fe ? TabOrderWalker.Describe(fe) : "(nothing)");
        }
        throw new Xunit.Sdk.XunitException("Focus never entered the group. Stops: " + string.Join(", ", visited));
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T t) yield return t;
            foreach (var inner in FindAll<T>(child)) yield return inner;
        }
    }

    /// <summary>What Alt+key does once WPF has matched the key to this element's label.</summary>
    private static void PressAccessKey(UIElement target, string key)
    {
        var onAccessKey = typeof(UIElement).GetMethod("OnAccessKey",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        var args = typeof(AccessKeyManager).Assembly
            .GetType("System.Windows.Input.AccessKeyEventArgs")!
            .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                null, [typeof(string), typeof(bool), typeof(bool)], null)!
            .Invoke([key, false, true]);
        onAccessKey.Invoke(target, [args]);   // virtual: runs GroupBox's own override
    }
}
