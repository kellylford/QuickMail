using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Typing a folder's whole name in the folder pickers with real keys (#1429). What the text lands on
/// is covered without a window by <see cref="TypeAheadLogicTests"/>; these are for the keys that a list
/// or the picker could take first: Space, which a list box uses to select, the hyphen, and "/", which
/// goes to the search box when no name is being typed.
/// </summary>
[Collection("WpfTests")]
public class FolderPickerTypeAheadTests
{
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly Guid Club = Guid.NewGuid();

    private static readonly AccountModel[] Accounts =
    [
        new() { Id = Home, AccountName = "Home", Username = "home@example.com" },
        new() { Id = Club, AccountName = "Club", Username = "club@example.com" },
    ];

    private static List<MailFolderModel> Folders(Guid account, params string[] names) =>
        [.. System.Linq.Enumerable.Select(names, n => new MailFolderModel
        {
            FullName = n, DisplayName = n[(n.LastIndexOf('/') + 1)..], AccountId = account,
            Kind = n == "INBOX" ? SpecialFolderKind.Inbox : SpecialFolderKind.None,
        })];

    private static FolderPickerWindow Picker(bool tree)
    {
        WpfTestHost.EnsureApplication();
        var window = new FolderPickerWindow(
            Accounts,
            new Dictionary<Guid, List<MailFolderModel>>
            {
                [Home] = Folders(Home, "INBOX", "Bills", "Clients", "Clients/2024", "Labels", "Old Mail 2023"),
                [Club] = Folders(Club, "INBOX", "Lists", "LLC", "Old - Notes", "Old Mail"),
            },
            useTreeView: tree) { Topmost = true };
        window.Show();
        window.UpdateLayout();
        InputTestWindow.TakeForeground(window, "folder picker");
        return window;
    }

    private static void Type(string text)
    {
        foreach (var c in text)
            OsInput.PressKey(c switch
            {
                ' ' => 0x20,
                '-' => 0xBD,
                '/' => 0xBF,
                '\b' => OsInput.VK_BACK,
                _ => char.ToUpperInvariant(c),
            });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Club - INBOX", "Club - INBOX")]
    [InlineData("Club - Old Mail", "Club - Old Mail")]
    [InlineData("old mail", "Club - Old Mail")]
    [InlineData("Home - Clients/2024", "Home - Clients/2024")]
    [InlineData("2024", "Home - Clients/2024")]                 // its own last name
    [InlineData("llc", "Club - LLC")]                           // the first letter twice
    [InlineData("old m\b- notes", "Club - Old - Notes")]        // Backspace takes back the m
    public void RealKeysOfAWholeNameLandOnTheFolderInTheList(string typed, string expected)
    {
        var window = Picker(tree: false);
        try
        {
            var list = window.FindName("FolderListBox") as ListBox;
            Assert.NotNull(list);
            Assert.True(InputTestWindow.PumpUntil(() => list!.IsKeyboardFocusWithin), "setup: the list never got focus");

            Type(typed);

            string Focused() => Keyboard.FocusedElement is ListBoxItem { DataContext: FolderPickerWindow.FolderPickerItem item }
                ? item.DisplayName : Keyboard.FocusedElement?.GetType().Name ?? "nothing";
            Assert.True(InputTestWindow.PumpUntil(() => Focused() == expected), $"focus is on {Focused()}, expected {expected}");
            Assert.Equal(expected, (list!.SelectedItem as FolderPickerWindow.FolderPickerItem)?.DisplayName);
        }
        finally { window.Close(); }
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("old mail")]
    [InlineData("old - notes")]
    [InlineData("llc")]
    public void RealKeysOfAWholeNameLandOnTheFolderInTheTree(string typed)
    {
        var window = Picker(tree: true);
        try
        {
            var tree = window.FindName("FolderTreeView") as TreeView;
            Assert.NotNull(tree);
            Assert.True(InputTestWindow.PumpUntil(() => Keyboard.FocusedElement is TreeViewItem), "setup: the tree never got focus");

            Type(typed);

            string Focused() => Keyboard.FocusedElement is TreeViewItem { DataContext: FolderTreeNode node }
                ? node.Label : Keyboard.FocusedElement?.GetType().Name ?? "nothing";
            Assert.True(InputTestWindow.PumpUntil(() => string.Equals(Focused(), typed, StringComparison.OrdinalIgnoreCase)),
                $"focus is on {Focused()}, expected {typed}");
        }
        finally { window.Close(); }
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("/")]
    [InlineData("bills/")]   // no folder is inside Bills
    public void SlashGoesToTheSearchBoxUnlessItCarriesOnAPath(string typed)
    {
        var window = Picker(tree: false);
        try
        {
            var list = window.FindName("FolderListBox") as ListBox;
            var search = window.FindName("SearchBox") as TextBox;
            Assert.NotNull(list);
            Assert.NotNull(search);
            Assert.True(InputTestWindow.PumpUntil(() => list!.IsKeyboardFocusWithin), "setup: the list never got focus");

            Type(typed);

            Assert.True(InputTestWindow.PumpUntil(() => search!.IsKeyboardFocused), "/ did not go to the search box");
        }
        finally { window.Close(); }
    }
}
