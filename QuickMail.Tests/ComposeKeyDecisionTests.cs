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

    [Theory]
    [InlineData(Key.Left, ModifierKeys.None, ComposeWindow.ParagraphStyleArrowAction.MoveLeft)]
    [InlineData(Key.Right, ModifierKeys.None, ComposeWindow.ParagraphStyleArrowAction.MoveRight)]
    [InlineData(Key.Left, ModifierKeys.Control, ComposeWindow.ParagraphStyleArrowAction.MoveLeft)]
    [InlineData(Key.Right, ModifierKeys.Control, ComposeWindow.ParagraphStyleArrowAction.MoveRight)]
    [InlineData(Key.Up, ModifierKeys.Control, ComposeWindow.ParagraphStyleArrowAction.Ignore)]
    [InlineData(Key.Down, ModifierKeys.Control, ComposeWindow.ParagraphStyleArrowAction.Ignore)]
    [InlineData(Key.Up, ModifierKeys.None, ComposeWindow.ParagraphStyleArrowAction.LeaveToBox)]
    [InlineData(Key.Down, ModifierKeys.None, ComposeWindow.ParagraphStyleArrowAction.LeaveToBox)]
    [InlineData(Key.Down, ModifierKeys.Alt, ComposeWindow.ParagraphStyleArrowAction.LeaveToBox)]
    [InlineData(Key.Right, ModifierKeys.Shift, ComposeWindow.ParagraphStyleArrowAction.LeaveToBox)]
    [InlineData(Key.Return, ModifierKeys.None, ComposeWindow.ParagraphStyleArrowAction.LeaveToBox)]
    public void ArrowsOnTheClosedParagraphStyleBox(Key key, ModifierKeys modifiers,
                                                   ComposeWindow.ParagraphStyleArrowAction expected)
    {
        Assert.Equal(expected, ComposeWindow.ParagraphStyleArrow(key, modifiers, dropDownOpen: false));
    }

    [Theory]
    [InlineData(Key.Left, ModifierKeys.None)]
    [InlineData(Key.Right, ModifierKeys.Control)]
    [InlineData(Key.Up, ModifierKeys.Control)]
    [InlineData(Key.Down, ModifierKeys.None)]
    public void TheOpenListKeepsEveryArrow(Key key, ModifierKeys modifiers)
    {
        Assert.Equal(ComposeWindow.ParagraphStyleArrowAction.LeaveToBox,
                     ComposeWindow.ParagraphStyleArrow(key, modifiers, dropDownOpen: true));
    }
}
