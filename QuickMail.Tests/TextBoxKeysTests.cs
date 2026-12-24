using System.Windows.Input;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>Which keys the search boxes keep from the window's commands. Real presses are in MouseClickInputTests.</summary>
public class TextBoxKeysTests
{
    private const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

    [Theory]
    [InlineData(Key.Delete, ModifierKeys.None)]
    [InlineData(Key.Delete, ModifierKeys.Shift)]
    [InlineData(Key.Delete, ModifierKeys.Control)]
    [InlineData(Key.Back, ModifierKeys.None)]
    [InlineData(Key.Back, ModifierKeys.Shift)]
    [InlineData(Key.Back, ModifierKeys.Control)]
    [InlineData(Key.Back, ModifierKeys.Alt)]
    [InlineData(Key.Insert, ModifierKeys.Shift)]
    [InlineData(Key.Insert, ModifierKeys.Control)]
    [InlineData(Key.K, ModifierKeys.None)]
    [InlineData(Key.K, ModifierKeys.Shift)]
    [InlineData(Key.D7, ModifierKeys.Shift)]
    [InlineData(Key.NumPad3, ModifierKeys.None)]
    [InlineData(Key.Decimal, ModifierKeys.None)]
    [InlineData(Key.Space, ModifierKeys.None)]
    [InlineData(Key.OemComma, ModifierKeys.Shift)]
    [InlineData(Key.OemPeriod, ModifierKeys.Shift)]
    [InlineData(Key.Oem2, ModifierKeys.None)]
    [InlineData(Key.Oem7, ModifierKeys.None)]
    [InlineData(Key.Left, ModifierKeys.Control)]
    [InlineData(Key.Right, CtrlShift)]
    [InlineData(Key.Home, ModifierKeys.Shift)]
    [InlineData(Key.V, ModifierKeys.Control)]
    [InlineData(Key.Z, ModifierKeys.Control)]
    public void TheBoxKeepsAKeyItEditsWith(Key key, ModifierKeys modifiers) => Assert.True(TextBoxKeys.Uses(key, modifiers));

    [Theory]
    [InlineData(Key.U, ModifierKeys.Control)]
    [InlineData(Key.Q, ModifierKeys.Control)]
    [InlineData(Key.OemQuestion, ModifierKeys.Control)]
    [InlineData(Key.S, CtrlShift)]
    [InlineData(Key.M, CtrlShift)]
    [InlineData(Key.V, CtrlShift)]
    [InlineData(Key.Delete, CtrlShift)]
    [InlineData(Key.Down, ModifierKeys.Alt)]
    [InlineData(Key.K, ModifierKeys.Alt)]
    [InlineData(Key.D1, ModifierKeys.Control | ModifierKeys.Alt)]
    [InlineData(Key.F2, ModifierKeys.None)]
    [InlineData(Key.F5, ModifierKeys.None)]
    [InlineData(Key.F12, ModifierKeys.Shift)]
    [InlineData(Key.Escape, ModifierKeys.None)]
    [InlineData(Key.Enter, ModifierKeys.None)]
    [InlineData(Key.Tab, ModifierKeys.Shift)]
    [InlineData(Key.Down, ModifierKeys.None)]
    public void AnyOtherKeyIsStillACommands(Key key, ModifierKeys modifiers) => Assert.False(TextBoxKeys.Uses(key, modifiers));
}
