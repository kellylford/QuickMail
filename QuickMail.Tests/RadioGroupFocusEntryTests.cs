// Regression tests for issue #1531: focus entering a radio group landed on the first button, not on
// the checked one. In Settings, with Window chosen under "Message Open Mode" and saved, coming back
// to the group by Tab, Shift+Tab or Alt+M put focus on "Reading pane, not checked", and one Down
// Arrow there silently changed the saved choice to Tab.
//
// RadioGroupNavigation recorded the button to enter at only when a button was checked after its
// handler was attached; the checked state a window opens with was never recorded.
//
// The Settings tests show the real dialog and walk WPF's real Tab traversal with TabOrderWalker
// (logical focus, so they do not depend on owning the foreground). The access key is driven at the
// group box's own OnAccessKey, as ViewManagerEditReachableTests explains: AccessKeyManager.ProcessKey
// finds no target for a window shown on a test thread. Real keys, under NVDA and JAWS, were run in
// the test VM.

using System;
using System.Collections.Generic;
using System.Linq;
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
    public void CheckedAtLoad_TabIn_LandsOnTheCheckedButton()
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
    public void CheckedAtLoad_ShiftTabIn_LandsOnTheCheckedButton()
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
    public void CheckedAtLoad_AccessKeyIn_LandsOnTheCheckedButton()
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
    public void CheckedAtLoad_SecondButton_TabIn_LandsOnIt()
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
    public void CheckedChangedLater_TabIn_LandsOnTheNewChoice()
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
    public void TabAwayAndBackToTheTab_StillLandsOnTheCheckedButton()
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
    public void NothingChecked_TabIn_LandsOnTheFirstButton_AsBefore()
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
