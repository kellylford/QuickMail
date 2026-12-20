using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Helpers;

/// <summary>Which filing action a Move/Copy to Folder menu item is, for <see cref="RecentFolderMenu"/>.</summary>
public enum RecentFolderMenuKind { None, Move, Copy }

/// <summary>
/// Turns a menu's Move to Folder and Copy to Folder items into submenus of recently used folders, as
/// Outlook and Thunderbird offer them: the recent folders first, then a separator, then
/// <c>Other Folder…</c>, which opens the folder picker as the item always did.
///
/// <para>With no recent folder to offer (none used yet, the setting off, nothing selected) the item
/// stays exactly what the XAML declares: a plain item that opens the picker and shows its shortcut.
/// As a submenu it no longer shows the shortcut — a submenu header is not what the key does — and the
/// shortcut moves to <c>Other Folder…</c>, which is.</para>
///
/// <para>A choice's Click is marked handled, so it never bubbles up to the parent item's own Click
/// handler, which would open the picker as well.</para>
/// </summary>
public static class RecentFolderMenu
{
    /// <summary>Marks a menu item as the Move or Copy to Folder item <see cref="Fill(ItemsControl, IReadOnlyList{RecentFolderChoice}, Func{MailFolderModel?, Task}, Func{MailFolderModel?, Task})"/> fills.</summary>
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(RecentFolderMenuKind), typeof(RecentFolderMenu), new PropertyMetadata(RecentFolderMenuKind.None));

    public static RecentFolderMenuKind GetKind(DependencyObject d) => (RecentFolderMenuKind)d.GetValue(KindProperty);
    public static void SetKind(DependencyObject d, RecentFolderMenuKind value) => d.SetValue(KindProperty, value);

    // What the XAML declared, captured the first time an item is filled so it can be put back.
    private sealed record Declared(object Header, string? ShortcutId);

    private static readonly DependencyProperty DeclaredProperty = DependencyProperty.RegisterAttached(
        "Declared", typeof(Declared), typeof(RecentFolderMenu), new PropertyMetadata(null));

    /// <summary>The header of the item that opens the picker inside the submenu.</summary>
    public static string OtherFolderHeader => Strings.RecentFolderMenu_OtherFolder;

    /// <summary>Fills every Move and Copy to Folder item directly inside <paramref name="menu"/>.</summary>
    /// <param name="move">Moves to the folder given, or opens the picker when it is null.</param>
    /// <param name="copy">Copies to the folder given, or opens the picker when it is null.</param>
    public static void Fill(ItemsControl menu, IReadOnlyList<RecentFolderChoice> recents,
                            Func<MailFolderModel?, Task> move, Func<MailFolderModel?, Task> copy)
    {
        foreach (var child in menu.Items)
        {
            if (child is not MenuItem item) continue;
            switch (GetKind(item))
            {
                case RecentFolderMenuKind.Move: Fill(item, recents, move); break;
                case RecentFolderMenuKind.Copy: Fill(item, recents, copy); break;
            }
        }
    }

    /// <summary>Fills one item: a submenu of <paramref name="recents"/>, or the plain item when there are none.</summary>
    public static void Fill(MenuItem item, IReadOnlyList<RecentFolderChoice> recents, Func<MailFolderModel?, Task> file)
    {
        if (item.GetValue(DeclaredProperty) is not Declared declared)
        {
            declared = new Declared(item.Header, CommandShortcut.GetId(item));
            item.SetValue(DeclaredProperty, declared);
        }

        item.Items.Clear();

        if (recents.Count == 0)
        {
            item.Header = declared.Header;
            if (CommandShortcut.GetId(item) != declared.ShortcutId)
                CommandShortcut.SetId(item, declared.ShortcutId);
            return;
        }

        // "Move to Folder…" becomes "Move to Folder": the ellipsis promises a dialog, and the submenu
        // header no longer opens one.
        item.Header = declared.Header is string text ? text.TrimEnd('…') : declared.Header;
        CommandShortcut.SetId(item, null);
        item.ClearValue(MenuItem.InputGestureTextProperty);
        item.ClearValue(AutomationProperties.AcceleratorKeyProperty);

        foreach (var recent in recents)
        {
            var folder = recent.Folder;
            var choice = new MenuItem
            {
                // The first letter is the access key; a name's own underscores are doubled so they show
                // as underscores rather than taking it. Repeated letters cycle, as in any menu.
                Header = "_" + recent.Label.Replace("_", "__", StringComparison.Ordinal),
            };
            // Doubled here too: MenuItemAutomationPeer strips access-key underscores from the name
            // whatever its source, so "to_do" given plainly would be read as "todo".
            AutomationProperties.SetName(choice, recent.Label.Replace("_", "__", StringComparison.Ordinal));
            choice.Click += async (_, e) =>
            {
                e.Handled = true;
                await file(folder);
            };
            item.Items.Add(choice);
        }

        item.Items.Add(new Separator());

        var other = new MenuItem { Header = OtherFolderHeader };
        AutomationProperties.SetName(other, Strings.RecentFolderMenu_OtherFolderName);
        other.Click += async (_, e) =>
        {
            e.Handled = true;
            await file(null);
        };
        item.Items.Add(other);
        // After it is in the menu, where the shortcut registry is found.
        CommandShortcut.SetId(other, declared.ShortcutId);
    }
}
