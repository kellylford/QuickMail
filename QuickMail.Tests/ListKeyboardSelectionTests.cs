using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #1258: Ctrl+Home and Ctrl+End in the message views select the row they move to.
/// <see cref="MouseClickInputTests"/> drives the real keys at a real MainWindow; these cover the
/// helper's decisions without a window.
/// </summary>
public class ListKeyboardSelectionTests
{
    [Theory]
    [InlineData(Key.Home, ModifierKeys.Control, true)]
    [InlineData(Key.End, ModifierKeys.Control, true)]
    [InlineData(Key.Home, ModifierKeys.None, false)]
    [InlineData(Key.End, ModifierKeys.None, false)]
    // Ctrl+Shift+Home/End extend the selection; they have their own handling.
    [InlineData(Key.Home, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(Key.End, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(Key.Home, ModifierKeys.Control | ModifierKeys.Alt, false)]
    [InlineData(Key.Up, ModifierKeys.Control, false)]
    [InlineData(Key.Down, ModifierKeys.Control, false)]
    public void IsCtrlHomeOrEndOnlyForCtrlAlone(Key key, ModifierKeys modifiers, bool expected) =>
        Assert.Equal(expected, ListKeyboardSelection.IsCtrlHomeOrEnd(key, modifiers));

    /// <summary>
    /// The anchor is set through WPF's protected ListBox.AnchorItem by reflection. If a WPF update
    /// renamed it, Shift+End after Ctrl+Home would quietly extend from the old selection again.
    /// </summary>
    [Fact]
    public void WpfAnchorPropertyIsStillThere() =>
        Assert.True(ListKeyboardSelection.CanSetAnchor,
                    "ListBox.AnchorItem was not found; the Ctrl+Home/End anchor update no longer works.");

    [StaFact]
    public void SelectOnlyReplacesASeveralItemSelection()
    {
        var list = new ListBox { SelectionMode = SelectionMode.Extended, ItemsSource = new[] { "a", "b", "c", "d" } };
        list.SelectedItems.Add("b");
        list.SelectedItems.Add("c");

        ListKeyboardSelection.SelectOnly(list, "d");

        Assert.Equal(["d"], list.SelectedItems.Cast<string>());
        Assert.Equal("d", list.SelectedItem);
    }

    [StaFact]
    public void SelectOnlyWhenTheTargetIsAlreadyTheSelectedItemDropsTheOthers()
    {
        // Setting SelectedItem to its own value changes nothing, so the others must go another way.
        var list = new ListBox { SelectionMode = SelectionMode.Extended, ItemsSource = new[] { "a", "b", "c" } };
        list.SelectedItems.Add("a");
        list.SelectedItems.Add("c");
        Assert.Equal("a", list.SelectedItem);

        ListKeyboardSelection.SelectOnly(list, "a");

        Assert.Equal(["a"], list.SelectedItems.Cast<string>());
    }

    [StaFact]
    public void SelectOnlyAfterSelectAllClearsTheRestInOneChange()
    {
        // After Ctrl+A the first message is still the SelectedItem. Removing the others one at a
        // time raised a selection event per message; in a large folder that is thousands.
        var items = Enumerable.Range(0, 500).Select(i => "m" + i).ToArray();
        var list = new ListBox { SelectionMode = SelectionMode.Extended, ItemsSource = items };
        list.SelectAll();
        Assert.Equal("m0", list.SelectedItem);
        var changes = 0;
        list.SelectionChanged += (_, _) => changes++;

        ListKeyboardSelection.SelectOnly(list, "m0");

        Assert.Equal(["m0"], list.SelectedItems.Cast<string>());
        Assert.True(changes <= 2, $"clearing the selection raised {changes} selection changes.");
    }

    [StaFact]
    public void SetAnchorWithNoRealizedRowDoesNotThrow()
    {
        // WPF throws when the anchor item has no container; an unshown list has none.
        var list = new ListBox { SelectionMode = SelectionMode.Extended, ItemsSource = new[] { "a", "b" } };
        ListKeyboardSelection.SetAnchor(list, "b");
    }
}
