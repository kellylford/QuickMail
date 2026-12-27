// Regression tests for issue #441: arrowing through a settings radio group moved focus but did
// not select the focused option — the user had to press Space, which is not how radio groups
// behave anywhere else on Windows.
//
// RadioGroupNavigation.SelectionFollowsFocus makes arrows select. The tests feed real
// KeyEventArgs through the attached PreviewKeyDown handler rather than synthesizing keystrokes,
// so they are deterministic and do not need QUICKMAIL_RUN_INPUT_TESTS.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

[Collection("WpfTests")]
public class RadioGroupNavigationTests
{
    /// <summary>What the handler sees as the held modifiers. The shipped guard asks the keyboard
    /// device, which reports what is PHYSICALLY held at that instant — so someone holding Shift
    /// anywhere on the machine made the handler ignore a synthesized press, and the test failed as a
    /// bogus selection-follows-focus regression. Pinned here; AModifiedArrow_IsLeftAlone covers the
    /// guard itself, which had no test before.</summary>
    private static ModifierKeys ModifiersWhenPressed = ModifierKeys.None;

    static RadioGroupNavigationTests() =>
        RadioGroupNavigation.ModifiersOf = _ => ModifiersWhenPressed;

    private static (StackPanel panel, RadioButton[] buttons) BuildGroup(bool followFocus = true)
    {
        var panel = new StackPanel();
        var buttons = new RadioButton[3];
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i] = new RadioButton { GroupName = "Mode", Content = $"Option {i}" };
            panel.Children.Add(buttons[i]);
            // A description under each option, like the settings dialog has — the walk must
            // skip non-radio siblings.
            panel.Children.Add(new TextBlock { Text = $"Explains option {i}" });
        }
        buttons[0].IsChecked = true;
        RadioGroupNavigation.SetSelectionFollowsFocus(panel, followFocus);
        return (panel, buttons);
    }

    private static void PressKey(StackPanel panel, RadioButton source, Key key)
    {
        var args = new KeyEventArgs(
            Keyboard.PrimaryDevice,
            new HwndSourceStub(),
            timestamp: 0,
            key)
        {
            RoutedEvent = UIElement.PreviewKeyDownEvent,
            Source      = source,
        };
        panel.RaiseEvent(args);
    }

    // KeyEventArgs needs a PresentationSource; the tests never show a window, so a stub suffices.
    private sealed class HwndSourceStub : PresentationSource
    {
        public override Visual? RootVisual { get; set; }
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    [StaFact]
    public void DownArrow_ChecksNextOption()
    {
        var (panel, buttons) = BuildGroup();

        PressKey(panel, buttons[0], Key.Down);

        Assert.True(buttons[1].IsChecked);
        Assert.False(buttons[0].IsChecked);
    }

    [StaFact]
    public void RightArrow_ChecksNextOption()
    {
        var (panel, buttons) = BuildGroup();

        PressKey(panel, buttons[0], Key.Right);

        Assert.True(buttons[1].IsChecked);
    }

    [StaFact]
    public void UpArrow_FromFirstOption_WrapsToLast()
    {
        // The groups use DirectionalNavigation="Cycle"; selection must wrap the same way.
        var (panel, buttons) = BuildGroup();

        PressKey(panel, buttons[0], Key.Up);

        Assert.True(buttons[2].IsChecked);
    }

    [StaFact]
    public void DownArrow_FromLastOption_WrapsToFirst()
    {
        var (panel, buttons) = BuildGroup();
        buttons[2].IsChecked = true;

        PressKey(panel, buttons[2], Key.Down);

        Assert.True(buttons[0].IsChecked);
    }

    [StaFact]
    public void DisabledOption_IsSkipped()
    {
        var (panel, buttons) = BuildGroup();
        buttons[1].IsEnabled = false;

        PressKey(panel, buttons[0], Key.Down);

        Assert.True(buttons[2].IsChecked);
        Assert.False(buttons[1].IsChecked);
    }

    [StaFact]
    public void OtherGroupInSamePanel_IsNotTouched()
    {
        var (panel, buttons) = BuildGroup();
        var other = new RadioButton { GroupName = "SomethingElse", Content = "Unrelated" };
        panel.Children.Add(other);

        PressKey(panel, buttons[0], Key.Down);

        Assert.True(buttons[1].IsChecked);
        Assert.False(other.IsChecked);
    }

    [StaFact]
    public void NonArrowKey_IsIgnored()
    {
        // Tab leaves the group; it must never change the selection on the way out.
        var (panel, buttons) = BuildGroup();

        PressKey(panel, buttons[0], Key.Tab);

        Assert.True(buttons[0].IsChecked);
        Assert.False(buttons[1].IsChecked);
    }

    [StaFact]
    public void WithoutTheBehaviour_ArrowsDoNotSelect()
    {
        // Guards the opt-in: groups that must not select on focus (e.g. the FlagManager colour
        // swatches, whose buttons run a command on check) are unaffected.
        var (panel, buttons) = BuildGroup(followFocus: false);

        PressKey(panel, buttons[0], Key.Down);

        Assert.True(buttons[0].IsChecked);
        Assert.False(buttons[1].IsChecked);
    }

    [StaFact]
    public void TheOptionIsCheckedBeforeItIsFocused()
    {
        // Order matters: the focus that follows must land on a button that is already selected,
        // so the state the platform reports for it is the new one. Nothing else announces.
        var (panel, buttons) = BuildGroup();
        bool? checkedBeforeFocus = null;
        buttons[1].Checked      += (_, _) => checkedBeforeFocus ??= true;
        buttons[1].GotFocus     += (_, _) => checkedBeforeFocus ??= false;

        PressKey(panel, buttons[0], Key.Down);

        Assert.True(checkedBeforeFocus, "the button was focused before it was checked");
    }

    [StaFact]
    public void AModifiedArrow_IsLeftAlone()
    {
        // A modifier means the key is not ours. Previously untestable: the guard read the physical
        // keyboard, which a synthesized event cannot set — the reason it now reads through ModifiersOf.
        var (panel, buttons) = BuildGroup();
        try
        {
            ModifiersWhenPressed = ModifierKeys.Control;
            PressKey(panel, buttons[0], Key.Down);

            Assert.True(buttons[0].IsChecked);    // selection did not follow
            Assert.False(buttons[1].IsChecked);
        }
        finally { ModifiersWhenPressed = ModifierKeys.None; }
    }

    // ── Issue #1531: focus entering the group goes to the checked button ───────────────────
    // RadioGroupFocusEntryTests drives real keys into Settings; these pin the decision itself,
    // without a window, by raising the focus change the keyboard would.

    /// <summary>A group with <paramref name="checkedIndex"/> checked, and a text box outside it.</summary>
    private static (StackPanel panel, RadioButton[] buttons, TextBox outside) BuildEntryGroup(int? checkedIndex)
    {
        var root = new StackPanel();
        var outside = new TextBox();
        var panel = new StackPanel();
        var buttons = new RadioButton[3];
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i] = new RadioButton { GroupName = "Mode", Content = $"Option {i}", IsChecked = i == checkedIndex };
            panel.Children.Add(buttons[i]);
        }
        root.Children.Add(outside);
        root.Children.Add(panel);
        RadioGroupNavigation.SetSelectionFollowsFocus(panel, true);
        return (panel, buttons, outside);
    }

    /// <summary>Raises the preview of focus moving from <paramref name="from"/> to <paramref name="to"/>;
    /// true if the group took the move over.</summary>
    private static bool EnterFocus(IInputElement? from, RadioButton to, bool byTab = true)
    {
        var previous = RadioGroupNavigation.TabNavigationInProgress;
        RadioGroupNavigation.TabNavigationInProgress = () => byTab;
        try
        {
            var args = new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, from, to)
            {
                RoutedEvent = Keyboard.PreviewGotKeyboardFocusEvent,
            };
            to.RaiseEvent(args);
            return args.Handled;
        }
        finally { RadioGroupNavigation.TabNavigationInProgress = previous; }
    }

    [StaFact]
    public void KeyboardFocusEnteringAtAnUncheckedButtonIsSentToTheCheckedOne()
    {
        var (_, buttons, outside) = BuildEntryGroup(checkedIndex: 2);

        Assert.True(EnterFocus(outside, buttons[0]));
        Assert.True(EnterFocus(null, buttons[1]));       // from nowhere
        Assert.True(buttons[2].IsChecked);               // entering never changes the choice
        Assert.False(buttons[0].IsChecked);
    }

    [StaFact]
    public void FocusEnteringAtTheCheckedButtonIsLeftAlone()
    {
        var (_, buttons, outside) = BuildEntryGroup(checkedIndex: 2);

        Assert.False(EnterFocus(outside, buttons[2]));
    }

    [StaFact]
    public void MovingBetweenButtonsInsideTheGroupIsLeftAlone()
    {
        // Arrowing is not entering; the arrow handler already checks the button it focuses.
        var (_, buttons, _) = BuildEntryGroup(checkedIndex: 2);

        Assert.False(EnterFocus(buttons[2], buttons[0]));
    }

    [StaFact]
    public void FocusNotMovedByTabIsLeftAlone()
    {
        // A click, a button's own access key and a screen reader's UI Automation SetFocus each
        // focus the button they name, as in a native radio group.
        var (_, buttons, outside) = BuildEntryGroup(checkedIndex: 2);

        Assert.False(EnterFocus(outside, buttons[0], byTab: false));
    }

    [StaFact]
    public void WithNothingCheckedFocusGoesWhereWpfSendsIt()
    {
        var (_, buttons, outside) = BuildEntryGroup(checkedIndex: null);

        Assert.False(EnterFocus(outside, buttons[0]));
    }

    [StaFact]
    public void ACheckedButDisabledButtonIsNoPlaceToSendFocus()
    {
        var (_, buttons, outside) = BuildEntryGroup(checkedIndex: 1);
        buttons[1].IsEnabled = false;

        Assert.False(EnterFocus(outside, buttons[0]));
    }

    [StaFact]
    public void AGroupEnabledAfterItsChoiceChangedIsStillEnteredAtTheCheckedButton()
    {
        // Row Fields and the Flag Manager disable the group, change the check, then enable it.
        // The check made while disabled is not remembered, so enabling the group remembers it, for
        // Tab, Ctrl+Tab and the group box's access key; the rule at entry backs Tab up.
        var (panel, buttons, outside) = BuildEntryGroup(checkedIndex: 0);
        panel.IsEnabled = false;
        buttons[2].IsChecked = true;
        panel.IsEnabled = true;

        Assert.Same(buttons[2], RadioGroupNavigation.GetTabOnceActiveElementMethod!.Invoke(null, [panel]));
        Assert.Same(buttons[2], RadioGroupNavigation.GetControlTabOnceActiveElementMethod!.Invoke(null, [panel]));
        Assert.True(EnterFocus(outside, buttons[0]));
    }

    [StaFact]
    public void FocusLeavingFromAnUncheckedButtonLeavesTheEntryOnTheCheckedOne()
    {
        // A screen reader's UI Automation SetFocus, or a mouse press dragged off, can rest focus on
        // an unchecked button, and WPF then remembers that button as where the group is entered.
        var (panel, buttons, outside) = BuildEntryGroup(checkedIndex: 2);
        RadioGroupNavigation.RememberAsTabEntry(panel, buttons[0]);   // as WPF does when focus lands there

        var args = new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, buttons[0], outside)
        {
            RoutedEvent = Keyboard.LostKeyboardFocusEvent,
        };
        buttons[0].RaiseEvent(args);

        Assert.Same(buttons[2], RadioGroupNavigation.GetTabOnceActiveElementMethod!.Invoke(null, [panel]));
        Assert.Same(buttons[2], RadioGroupNavigation.GetControlTabOnceActiveElementMethod!.Invoke(null, [panel]));
    }

    [StaFact]
    public void FocusMovingBetweenButtonsLeavesTheEntryAlone()
    {
        var (panel, buttons, _) = BuildEntryGroup(checkedIndex: 2);
        RadioGroupNavigation.RememberAsTabEntry(panel, buttons[0]);

        var args = new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, buttons[0], buttons[1])
        {
            RoutedEvent = Keyboard.LostKeyboardFocusEvent,
        };
        buttons[0].RaiseEvent(args);

        Assert.Same(buttons[0], RadioGroupNavigation.GetTabOnceActiveElementMethod!.Invoke(null, [panel]));
    }

    [StaFact]
    public void WithoutTheBehaviourFocusEntryIsLeftAlone()
    {
        var (panel, buttons, outside) = BuildEntryGroup(checkedIndex: 2);
        RadioGroupNavigation.SetSelectionFollowsFocus(panel, false);

        Assert.False(EnterFocus(outside, buttons[0]));
    }

    [StaFact]
    public void TheGroupIsOneStopForCtrlTabTraversalAndRemembersTheCheckedButtonForIt()
    {
        // TabControl's Ctrl+Tab moves focus into the page while Ctrl is held, and WPF then reads
        // ControlTabNavigation and the Ctrl+Tab entry rather than the Tab ones.
        var (panel, buttons, _) = BuildEntryGroup(checkedIndex: 0);
        Assert.Equal(KeyboardNavigationMode.Once, KeyboardNavigation.GetControlTabNavigation(panel));

        buttons[2].IsChecked = true;

        Assert.Same(buttons[2], RadioGroupNavigation.GetControlTabOnceActiveElementMethod!.Invoke(null, [panel]));
        Assert.Same(buttons[2], RadioGroupNavigation.GetTabOnceActiveElementMethod!.Invoke(null, [panel]));
    }

    [StaFact]
    public void AGroupThatSetsItsOwnCtrlTabNavigationKeepsIt()
    {
        var panel = new StackPanel();
        KeyboardNavigation.SetControlTabNavigation(panel, KeyboardNavigationMode.Contained);
        RadioGroupNavigation.SetSelectionFollowsFocus(panel, true);

        Assert.Equal(KeyboardNavigationMode.Contained, KeyboardNavigation.GetControlTabNavigation(panel));
    }
}
