using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The new message window's key decisions, without a window: the order of its F6 stops (#1304)
/// and what the arrow keys do on the Paragraph style box (#1293, #1302).
/// </summary>
public class ComposeKeyDecisionTests
{
    private const ComposeFocusStop Header = ComposeFocusStop.Header;
    private const ComposeFocusStop Toolbar = ComposeFocusStop.Toolbar;
    private const ComposeFocusStop Body = ComposeFocusStop.Body;
    private const ComposeFocusStop Buttons = ComposeFocusStop.Buttons;

    [Theory]
    [InlineData(Header, Toolbar)]
    [InlineData(Toolbar, Body)]
    [InlineData(Body, Buttons)]
    [InlineData(Buttons, Header)]
    public void F6InHtmlGoesThroughEveryStop(ComposeFocusStop from, ComposeFocusStop to)
    {
        Assert.Equal(to, ComposeFocusCycle.Next(from, forward: true, toolbarShown: true));
        Assert.Equal(from, ComposeFocusCycle.Next(to, forward: false, toolbarShown: true));
    }

    [Theory]
    [InlineData(Header, Body)]
    [InlineData(Body, Buttons)]
    [InlineData(Buttons, Header)]
    public void F6WithoutTheToolbarSkipsIt(ComposeFocusStop from, ComposeFocusStop to)
    {
        Assert.Equal(to, ComposeFocusCycle.Next(from, forward: true, toolbarShown: false));
        Assert.Equal(from, ComposeFocusCycle.Next(to, forward: false, toolbarShown: false));
    }

    [Fact]
    public void FromOutsideEveryStopF6GoesToTheFirstAndShiftF6ToTheLast()
    {
        Assert.Equal(Header, ComposeFocusCycle.Next(null, forward: true, toolbarShown: true));
        Assert.Equal(Buttons, ComposeFocusCycle.Next(null, forward: false, toolbarShown: true));
        Assert.Equal(Header, ComposeFocusCycle.Next(null, forward: true, toolbarShown: false));
        Assert.Equal(Buttons, ComposeFocusCycle.Next(null, forward: false, toolbarShown: false));
    }

    private const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

    // Left and Right move along the toolbar with no modifier, Ctrl, Shift or both, from a closed
    // combo box and from a button alike.
    [Theory]
    [InlineData(ModifierKeys.None)]
    [InlineData(ModifierKeys.Control)]
    [InlineData(ModifierKeys.Shift)]
    [InlineData(CtrlShift)]
    public void LeftAndRightMoveWithAnyCtrlOrShift(ModifierKeys modifiers)
    {
        foreach (var onComboBox in new[] { true, false })
        {
            Assert.Equal(ComposeWindow.ToolbarArrowAction.MoveLeft,
                         ComposeWindow.ToolbarArrow(Key.Left, modifiers, onComboBox, dropDownOpen: false));
            Assert.Equal(ComposeWindow.ToolbarArrowAction.MoveRight,
                         ComposeWindow.ToolbarArrow(Key.Right, modifiers, onComboBox, dropDownOpen: false));
        }
    }

    [Fact]
    public void ShiftCtrlRightOnTheClosedBoxMovesRight() =>
        Assert.Equal(ComposeWindow.ToolbarArrowAction.MoveRight,
                     ComposeWindow.ToolbarArrow(Key.Right, CtrlShift, onComboBox: true, dropDownOpen: false));

    // On the closed box only plain Up and Down choose a value; with Ctrl, Shift or both they do
    // nothing. Alt+Down (open the list) is left to the box.
    [Theory]
    [InlineData(Key.Up, ModifierKeys.None, ComposeWindow.ToolbarArrowAction.LeaveToItem)]
    [InlineData(Key.Down, ModifierKeys.None, ComposeWindow.ToolbarArrowAction.LeaveToItem)]
    [InlineData(Key.Up, ModifierKeys.Control, ComposeWindow.ToolbarArrowAction.Ignore)]
    [InlineData(Key.Down, ModifierKeys.Control, ComposeWindow.ToolbarArrowAction.Ignore)]
    [InlineData(Key.Up, ModifierKeys.Shift, ComposeWindow.ToolbarArrowAction.Ignore)]
    [InlineData(Key.Down, CtrlShift, ComposeWindow.ToolbarArrowAction.Ignore)]
    [InlineData(Key.Down, ModifierKeys.Alt, ComposeWindow.ToolbarArrowAction.LeaveToItem)]
    [InlineData(Key.Return, ModifierKeys.None, ComposeWindow.ToolbarArrowAction.LeaveToItem)]
    public void UpAndDownOnTheClosedBox(Key key, ModifierKeys modifiers, ComposeWindow.ToolbarArrowAction expected)
    {
        Assert.Equal(expected, ComposeWindow.ToolbarArrow(key, modifiers, onComboBox: true, dropDownOpen: false));
    }

    // A button's Up and Down are its own, with or without a modifier.
    [Theory]
    [InlineData(Key.Up, ModifierKeys.None)]
    [InlineData(Key.Down, ModifierKeys.Control)]
    public void UpAndDownOnAButtonAreLeftToIt(Key key, ModifierKeys modifiers)
    {
        Assert.Equal(ComposeWindow.ToolbarArrowAction.LeaveToItem,
                     ComposeWindow.ToolbarArrow(key, modifiers, onComboBox: false, dropDownOpen: false));
    }

    // Anything with Alt is left alone: Alt+Left and Alt+Right included.
    [Theory]
    [InlineData(Key.Left)]
    [InlineData(Key.Right)]
    public void AltArrowsAreLeftAlone(Key key)
    {
        Assert.Equal(ComposeWindow.ToolbarArrowAction.LeaveToItem,
                     ComposeWindow.ToolbarArrow(key, ModifierKeys.Alt, onComboBox: true, dropDownOpen: false));
    }

    [Theory]
    [InlineData(Key.Left, ModifierKeys.None)]
    [InlineData(Key.Right, CtrlShift)]
    [InlineData(Key.Up, ModifierKeys.Control)]
    [InlineData(Key.Down, ModifierKeys.None)]
    public void TheOpenListKeepsEveryArrow(Key key, ModifierKeys modifiers)
    {
        Assert.Equal(ComposeWindow.ToolbarArrowAction.LeaveToItem,
                     ComposeWindow.ToolbarArrow(key, modifiers, onComboBox: true, dropDownOpen: true));
    }
}
