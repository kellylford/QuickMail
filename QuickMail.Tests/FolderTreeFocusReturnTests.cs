// Which focus changes into the folder tree are focus coming back, and leave the item alone (#1273).
//
// FolderList_GotKeyboardFocus sends focus that arrives from another pane to the open folder. Focus
// handed back by a closing menu, a question or another window is the user returning to the item they
// were on, and stays there. MouseClickInputTests drives the whole path with real keys; these pin the
// decision itself.

using System.Windows;
using System.Windows.Controls;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

// Builds Window objects (never shown), so it stays with the other window tests.
[Collection("WpfTests")]
public class FolderTreeFocusReturnTests
{
    [StaFact]
    public void NothingFocusedBeforeIsFocusComingBack()
    {
        // A message box or another program had focus: WPF saw nothing focused in this window.
        var owner = new Window();
        try { Assert.True(MainWindow.IsFocusReturning(null, owner)); }
        finally { owner.Close(); }
    }

    [StaFact]
    public void AContextMenuItemIsFocusComingBack()
    {
        var owner = new Window();
        try
        {
            var item = new MenuItem { Header = "Delete Folder" };
            var menu = new ContextMenu();
            menu.Items.Add(item);
            Assert.True(MainWindow.IsInMenu(item));
            Assert.True(MainWindow.IsFocusReturning(item, owner));
            Assert.True(MainWindow.IsFocusReturning(menu, owner));
        }
        finally { owner.Close(); }
    }

    [StaFact]
    public void ASubmenuItemIsFocusComingBack()
    {
        var owner = new Window();
        try
        {
            var inner = new MenuItem { Header = "Move Up" };
            var reorder = new MenuItem { Header = "Reorder" };
            reorder.Items.Add(inner);
            var menu = new ContextMenu();
            menu.Items.Add(reorder);
            Assert.True(MainWindow.IsFocusReturning(inner, owner));
        }
        finally { owner.Close(); }
    }

    [StaFact]
    public void TheMenuBarIsFocusComingBack()
    {
        var owner = new Window();
        try
        {
            var item = new MenuItem { Header = "Folder" };
            var bar = new Menu();
            bar.Items.Add(item);
            owner.Content = bar;
            Assert.True(MainWindow.IsFocusReturning(item, owner));
        }
        finally { owner.Close(); }
    }

    [StaFact]
    public void AnElementOfAnotherWindowIsFocusComingBack()
    {
        // A dialog or the command palette.
        var owner = new Window();
        var dialog = new Window();
        try
        {
            var button = new Button { Content = "No" };
            dialog.Content = button;
            Assert.True(MainWindow.IsFocusReturning(button, owner));
        }
        finally { dialog.Close(); owner.Close(); }
    }

    [StaFact]
    public void AnotherPaneOfTheSameWindowIsNot()
    {
        // F6, Ctrl+2 or Shift+Tab from the message list: the tree goes to the open folder, as before.
        var owner = new Window();
        try
        {
            var list = new ListView();
            var panel = new StackPanel();
            panel.Children.Add(list);
            owner.Content = panel;
            Assert.False(MainWindow.IsInMenu(list));
            Assert.False(MainWindow.IsFocusReturning(list, owner));
        }
        finally { owner.Close(); }
    }
}
