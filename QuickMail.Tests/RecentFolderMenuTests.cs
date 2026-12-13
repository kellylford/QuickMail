using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Move to Folder and Copy to Folder items become submenus of recent folders (RecentFolderMenu):
/// what is in them, what a screen reader is given for each, and that choosing one files there and
/// nothing else. No window is shown, so this stays out of the WpfTests collection.
/// </summary>
public class RecentFolderMenuTests
{
    private static readonly Guid WorkId = Guid.NewGuid();

    private static RecentFolderChoice Choice(string fullName, string label) =>
        new(new MailFolderModel { AccountId = WorkId, FullName = fullName, DisplayName = fullName }, label);

    private static (ContextMenu Menu, MenuItem Move, MenuItem Copy) MakeMenu()
    {
        var registry = new CommandRegistry();
        registry.Register(new CommandDefinition("mail.moveToFolder", "Mail", "Move to Folder…", () => { },
            Key.V, ModifierKeys.Control | ModifierKeys.Shift));
        registry.Register(new CommandDefinition("mail.copyToFolder", "Mail", "Copy to Folder…", () => { }));

        var menu = new ContextMenu();
        CommandShortcut.SetRegistry(menu, registry);
        var move = new MenuItem { Header = "_Move to Folder…" };
        var copy = new MenuItem { Header = "_Copy to Folder…" };
        RecentFolderMenu.SetKind(move, RecentFolderMenuKind.Move);
        RecentFolderMenu.SetKind(copy, RecentFolderMenuKind.Copy);
        menu.Items.Add(move);
        menu.Items.Add(copy);
        CommandShortcut.SetId(move, "mail.moveToFolder");
        CommandShortcut.SetId(copy, "mail.copyToFolder");
        return (menu, move, copy);
    }

    private static void Click(MenuItem item) =>
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));

    [StaFact]
    public void WithRecentFoldersTheItemsBecomeSubmenus()
    {
        var (menu, move, copy) = MakeMenu();
        var recents = new[] { Choice("INBOX", "Inbox in Work"), Choice("INBOX", "Inbox in Home") };

        RecentFolderMenu.Fill(menu, recents, _ => Task.CompletedTask, _ => Task.CompletedTask);

        foreach (var item in new[] { move, copy })
        {
            // The recent folders, a separator, then Other Folder…, which opens the picker.
            Assert.Equal(4, item.Items.Count);
            Assert.IsType<Separator>(item.Items[2]);
            var other = Assert.IsType<MenuItem>(item.Items[3]);
            Assert.Equal(RecentFolderMenu.OtherFolderHeader, other.Header);
            Assert.Equal("Other Folder", new MenuItemAutomationPeer(other).GetName());
        }

        // Each name is the label alone, account included, so the two Inboxes differ.
        var names = move.Items.OfType<MenuItem>().Take(2).Select(i => new MenuItemAutomationPeer(i).GetName()).ToList();
        Assert.Equal<string>(["Inbox in Work", "Inbox in Home"], names);

        // A submenu header promises no dialog and does not claim the shortcut; Other Folder… does.
        Assert.Equal("_Move to Folder", move.Header);
        Assert.Equal(string.Empty, new MenuItemAutomationPeer(move).GetAcceleratorKey());
        Assert.Equal("Ctrl+Shift+V", new MenuItemAutomationPeer((MenuItem)move.Items[3]).GetAcceleratorKey());
        Assert.Equal(ExpandCollapseState.Collapsed,
            ((System.Windows.Automation.Provider.IExpandCollapseProvider)new MenuItemAutomationPeer(move)
                .GetPattern(PatternInterface.ExpandCollapse)).ExpandCollapseState);
    }

    [StaFact]
    public void WithNoneTheItemsStayAsDeclared()
    {
        var (menu, move, _) = MakeMenu();

        RecentFolderMenu.Fill(menu, [], _ => Task.CompletedTask, _ => Task.CompletedTask);

        Assert.Empty(move.Items);
        Assert.Equal("_Move to Folder…", move.Header);
        Assert.Equal("Ctrl+Shift+V", new MenuItemAutomationPeer(move).GetAcceleratorKey());
    }

    [StaFact]
    public void GoingBackToNoneRestoresTheDeclaredItem()
    {
        // A menu reopened after the setting is turned off, or on a selection with nothing to offer.
        var (menu, move, _) = MakeMenu();
        RecentFolderMenu.Fill(menu, [Choice("Archive", "Archive in Work")], _ => Task.CompletedTask, _ => Task.CompletedTask);

        RecentFolderMenu.Fill(menu, [], _ => Task.CompletedTask, _ => Task.CompletedTask);

        Assert.Empty(move.Items);
        Assert.Equal("_Move to Folder…", move.Header);
        Assert.Equal("Ctrl+Shift+V", move.InputGestureText);
        Assert.Equal("Ctrl+Shift+V", new MenuItemAutomationPeer(move).GetAcceleratorKey());
    }

    [StaFact]
    public void RefillingReplacesTheFoldersRatherThanAddingToThem()
    {
        var (menu, move, _) = MakeMenu();
        RecentFolderMenu.Fill(menu, [Choice("Archive", "Archive in Work")], _ => Task.CompletedTask, _ => Task.CompletedTask);
        RecentFolderMenu.Fill(menu, [Choice("Travel", "Travel in Work")], _ => Task.CompletedTask, _ => Task.CompletedTask);

        Assert.Equal(3, move.Items.Count);
        Assert.Equal("Travel in Work", new MenuItemAutomationPeer((MenuItem)move.Items[0]).GetName());
    }

    [StaFact]
    public void ChoosingAFolderFilesThereWithTheRightActionAndDoesNotReachTheParent()
    {
        var (menu, move, copy) = MakeMenu();
        var moved = new List<string?>();
        var copied = new List<string?>();
        var parentClicks = 0;
        move.Click += (_, _) => parentClicks++;   // the picker, in the real menu
        copy.Click += (_, _) => parentClicks++;

        RecentFolderMenu.Fill(menu, [Choice("Archive", "Archive in Work")],
            f => { moved.Add(f?.FullName); return Task.CompletedTask; },
            f => { copied.Add(f?.FullName); return Task.CompletedTask; });

        Click((MenuItem)move.Items[0]);
        Click((MenuItem)copy.Items[0]);
        Click((MenuItem)move.Items[2]);   // Other Folder…: the picker, through the same action

        Assert.Equal<string?>(["Archive", null], moved);
        Assert.Equal<string?>(["Archive"], copied);
        Assert.Equal(0, parentClicks);
    }

    [StaFact]
    public void AnUnderscoreInAFolderNameIsShownNotTakenAsTheAccessKey()
    {
        var (menu, move, _) = MakeMenu();
        RecentFolderMenu.Fill(menu, [Choice("to_do", "to_do in Work")], _ => Task.CompletedTask, _ => Task.CompletedTask);

        var item = (MenuItem)move.Items[0];
        Assert.Equal("_to__do in Work", item.Header);
        Assert.Equal("to_do in Work", new MenuItemAutomationPeer(item).GetName());
    }
}
