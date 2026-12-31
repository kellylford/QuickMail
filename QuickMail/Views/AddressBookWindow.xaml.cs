using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

public partial class AddressBookWindow : Window
{
    private readonly AddressBookViewModel _vm;
    private readonly CommandRegistry _registry = new();

    public AddressBookWindow(AddressBookViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;
        // Set, not bound: a binding on a TabItem's visibility is not applied until the TabControl lays
        // out, so a window that has not been shown yet still had the tab (#1039).
        SentToTab.Visibility = vm.HasSentTo ? Visibility.Visible : Visibility.Collapsed;

        // Opened from the keyboard, the filter menu takes focus once, on the filter in effect,
        // rather than on the menu and then that item (#693).
        if (AccountFilterButton.ContextMenu is { } filterMenu)
            Helpers.ContextMenuInitialFocus.SetInitialItem(filterMenu,
                m => m.ItemContainerGenerator.ContainerFromItem(_vm.SelectedAccountFilter) as MenuItem);

        // Register the address-book-specific commands.  These are per-window so
        // the main window's registry isn't polluted with commands that are only
        // meaningful while the address book is open.  The palette inside the
        // address book picks them up automatically.
        RegisterCommands();

        Loaded += async (_, _) =>
        {
            // Subscribe BEFORE LoadAsync so announcements and confirmations
            // raised during the first refresh are captured. (The address book
            // is non-modal, so a confirmation dialog shown during load would
            // block the load until dismissed — this matches the existing
            // single-shot behavior of the contact-delete flow.)
            vm.AnnouncementRequested += OnAnnouncement;
            vm.ConfirmRequested     += OnConfirm;
            vm.PropertiesRequested  += OnPropertiesRequested;
            vm.ContactListFocusNowRequested += FocusSelectedContactRowNow;
            vm.ContactListFocusRequested    += QueueFocusContactList;
            vm.GroupsListFocusNowRequested  += FocusSelectedGroupRowNow;
            vm.GroupsListFocusRequested     += QueueFocusGroupsList;
            vm.GroupNameFinished            += OnGroupNameFinished;
            vm.GroupMemberFocusNowRequested   += FocusGroupMemberNow;
            vm.GroupMembersListFocusRequested += QueueFocusGroupMembersList;
            if (vm.SentTo is { } sentTo)
            {
                sentTo.AnnouncementRequested += OnAnnouncement;
                sentTo.ConfirmRequested     += OnConfirm;
                sentTo.FocusNowRequested    += FocusSelectedSentToRowNow;
                sentTo.FocusRequested       += QueueFocusSentToList;
            }
            await vm.LoadAsync();
            if (vm.SentTo is { } people) await people.LoadAsync();
            SearchBox.Focus();
        };
        Closed += (_, _) =>
        {
            // Always pair += with -= so the VM can be GC'd if the window is
            // short-lived (e.g. unit tests).
            vm.AnnouncementRequested -= OnAnnouncement;
            vm.ConfirmRequested     -= OnConfirm;
            vm.PropertiesRequested  -= OnPropertiesRequested;
            vm.ContactListFocusNowRequested -= FocusSelectedContactRowNow;
            vm.ContactListFocusRequested    -= QueueFocusContactList;
            vm.GroupsListFocusNowRequested  -= FocusSelectedGroupRowNow;
            vm.GroupsListFocusRequested     -= QueueFocusGroupsList;
            vm.GroupNameFinished            -= OnGroupNameFinished;
            vm.GroupMemberFocusNowRequested   -= FocusGroupMemberNow;
            vm.GroupMembersListFocusRequested -= QueueFocusGroupMembersList;
            if (vm.SentTo is { } sentTo)
            {
                sentTo.AnnouncementRequested -= OnAnnouncement;
                sentTo.ConfirmRequested     -= OnConfirm;
                sentTo.FocusNowRequested    -= FocusSelectedSentToRowNow;
                sentTo.FocusRequested       -= QueueFocusSentToList;
            }
        };

        // Coming back to People I've Sent To shows anyone sent to since it was last filled, and drops
        // anyone saved as a contact on the Contacts tab meanwhile. Only on arriving at that tab (and when
        // the window opens), so the list never refills under a row that holds focus: the address book's
        // full reload leaves it alone.
        MainTabs.SelectionChanged += async (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, MainTabs)) return; // a list's selection bubbling up
            if (MainTabs.SelectedItem == SentToTab && _vm.SentTo is { } s)
                await s.LoadAsync();
        };

        // When edit mode is activated, focus the name field and select it
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsEditingContact) && vm.IsEditingContact)
            {
                ContactNameBox.Focus();
                ContactNameBox.SelectAll();
            }
            // The message line under the details takes room from the contact list when it appears,
            // which can push the row a delete just landed on out of view. Bring it back once
            // layout has run. Scrolling only: keyboard focus is not touched. In a multi-select
            // SelectedItem is the anchor, not the row with focus, so prefer the focused row.
            else if (e.PropertyName == nameof(vm.ContactError) && vm.ContactError.Length > 0
                     && !vm.IsEditingContact)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    var focusedRow = ContactList.IsKeyboardFocusWithin
                        ? (Keyboard.FocusedElement as FrameworkElement)?.DataContext as ContactModel
                        : null;
                    if ((focusedRow ?? ContactList.SelectedItem) is { } row)
                        ContactList.ScrollIntoView(row);
                });
            }
        };
    }

    private void RegisterCommands()
    {
        // The contact and group commands are registered here so they appear in the
        // address book's own command palette (Ctrl+Shift+P) and can be rebound
        // from the Settings dialog.  They follow the same pattern as main-window
        // commands in MainWindow.OnLoaded.

        // ── Contacts tab commands ────────────────────────────────────────────

        _registry.Register(new CommandDefinition(
            id: "contacts.add", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdAddContact,
            defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
            execute: () => _vm.BeginAddContactCommand.Execute(null),
            isAvailable: () => MainTabs.SelectedIndex == 0 && !_vm.IsEditingContact));

        _registry.Register(new CommandDefinition(
            id: "contacts.edit", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdEditContact,
            defaultKey: Key.F2, defaultModifiers: ModifierKeys.None,
            execute: () => _vm.BeginEditContactCommand.Execute(null),
            isAvailable: () => MainTabs.SelectedIndex == 0 && _vm.CanEditContact));

        _registry.Register(new CommandDefinition(
            id: "contacts.save", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdSaveContact,
            defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
            execute: () => _ = _vm.SaveContactCommand.ExecuteAsync(null),
            isAvailable: () => MainTabs.SelectedIndex == 0 && _vm.IsEditingContact));

        _registry.Register(new CommandDefinition(
            id: "contacts.cancelEdit", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdCancelEdit,
            defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None,
            execute: () => _vm.CancelEditCommand.Execute(null),
            isAvailable: () => MainTabs.SelectedIndex == 0 && _vm.IsEditingContact));

        // Find mail from / to the selected contact (issue #370). No default key — the actions
        // live on the contact list's context menu (Shift+F10) and in the palette, and can be
        // given a shortcut from Settings → Keyboard like any other registered command.
        _registry.Register(new CommandDefinition(
            id: "contacts.findMailFrom", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdFindMailFrom,
            defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
            execute: () => _vm.FindMailFromContactCommand.Execute(null),
            isAvailable: () => MainTabs.SelectedIndex == 0 && _vm.CanFindMailForContact));

        _registry.Register(new CommandDefinition(
            id: "contacts.findMailTo", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdFindMailTo,
            defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
            execute: () => _vm.FindMailToContactCommand.Execute(null),
            isAvailable: () => MainTabs.SelectedIndex == 0 && _vm.CanFindMailForContact));

        // ── Groups tab commands ──────────────────────────────────────────────

        // Ctrl+Shift+N: switch to Groups tab and show the name entry area in create mode.
        _registry.Register(new CommandDefinition(
            id: "contacts.createGroup", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdNewGroup,
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            execute: () => ShowGroupNameEntry(null)));

        // Delete deletes a group only when the Groups list itself has focus.
        // When focus is in the group-members list, Delete there removes a member
        // and the GroupMembersList_PreviewKeyDown handler takes care of it.
        _registry.Register(new CommandDefinition(
            id: "contacts.deleteGroup", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdDeleteGroup,
            defaultKey: Key.Delete, defaultModifiers: ModifierKeys.None,
            execute: DeleteGroupFromList,
            isAvailable: () => _vm.HasSelectedGroup && GroupsList.IsKeyboardFocusWithin));

        // F2 / Rename: show the name entry area pre-filled with the current name.
        _registry.Register(new CommandDefinition(
            id: "contacts.renameGroup", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdRenameGroup,
            defaultKey: Key.F2, defaultModifiers: ModifierKeys.None,
            execute: BeginGroupRename,
            isAvailable: () => _vm.HasSelectedGroup && MainTabs.SelectedIndex == 1));

        _registry.Register(new CommandDefinition(
            id: "contacts.focusGroupsPane", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdFocusGroupsPane,
            defaultKey: Key.G, defaultModifiers: ModifierKeys.Control,
            execute: FocusGroupsPane));

        _registry.Register(new CommandDefinition(
            id: "contacts.manageGroups", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdManageGroups,
            defaultKey: Key.M, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            execute: OpenGroupManager));

        // Opens the account filter menu.  No default key — Alt+F (the button's access key)
        // and Tab already reach it; registering it puts it in this window's palette. No
        // isAvailable predicate: the command switches to the Contacts tab itself, so it is
        // always usable. (Availability would not be consulted anyway — the palette does not
        // check it, and a Key.None command is never reached by gesture dispatch.)
        _registry.Register(new CommandDefinition(
            id: "contacts.filterByAccount", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdFilterByAccount,
            defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
            execute: OpenAccountFilterMenu));

        // ── People I've Sent To tab commands (#1039) ─────────────────────────
        // No default keys: Delete in the list forgets, and the buttons have access keys. Registered
        // so the actions are in this window's palette.
        if (_vm.SentTo is not null)
        {
            _registry.Register(new CommandDefinition(
                id: "contacts.showPeopleSentTo", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdShowPeopleSentTo,
                defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
                execute: FocusSentToPane));

            // The palette does not check isAvailable, so each command checks the tab itself: from another
            // tab it only brings People I've Sent To up, rather than acting on a selection the user
            // cannot see.
            _registry.Register(new CommandDefinition(
                id: "contacts.saveSentToContact", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdSavePersonToContacts,
                defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
                execute: () => OnSentToTab(() => _ = _vm.SentTo!.SaveToContactsCommand.ExecuteAsync(null)),
                isAvailable: () => MainTabs.SelectedItem == SentToTab && _vm.SentTo!.HasSelectedPerson));

            _registry.Register(new CommandDefinition(
                id: "contacts.forgetSentTo", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdForgetPerson,
                defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
                execute: () => OnSentToTab(() => _ = _vm.SentTo!.ForgetSelectedCommand.ExecuteAsync(null)),
                isAvailable: () => MainTabs.SelectedItem == SentToTab && _vm.SentTo!.HasSelectedPerson));

            _registry.Register(new CommandDefinition(
                id: "contacts.forgetAllSentTo", category: Strings.Commands_CategoryContacts, title: Strings.AddressBook_CmdForgetEveryone,
                defaultKey: Key.None, defaultModifiers: ModifierKeys.None,
                execute: () => OnSentToTab(() => _ = _vm.SentTo!.ForgetAllCommand.ExecuteAsync(null))));
        }
    }

    // ── Account filter menu ──────────────────────────────────────────────────

    private void AccountFilterButton_Click(object sender, RoutedEventArgs e) => OpenAccountFilterMenu();

    /// <summary>
    /// Drops the filter menu below the button. A ContextMenu takes keyboard focus when it
    /// opens, so Up/Down move between accounts and Enter chooses one; Escape closes the
    /// menu and leaves the window open.
    /// </summary>
    private void OpenAccountFilterMenu()
    {
        if (MainTabs.SelectedIndex != 0) MainTabs.SelectedIndex = 0;
        var menu = AccountFilterButton.ContextMenu;
        if (menu is null || menu.IsOpen) return;
        menu.PlacementTarget = AccountFilterButton;
        menu.Placement       = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen          = true;
    }

    private void AccountFilterMenu_Opened(object sender, RoutedEventArgs e)
    {
        // Land on the filter that is currently in effect rather than on the first item,
        // so the menu opens where the user left it and the check state is read out. From the
        // keyboard, ContextMenuInitialFocus (set up in the constructor) has already focused it and
        // this changes nothing; this covers a mouse click on the button.
        var menu = (ContextMenu)sender;
        var item = menu.ItemContainerGenerator.ContainerFromItem(_vm.SelectedAccountFilter) as MenuItem;
        if (item is null)
        {
            // Defensive: the popup normally measures its content, generating every container,
            // before Opened is raised. If a container is ever missing anyway, force one layout
            // pass; the menu's panel is a plain StackPanel, so that generates them all.
            menu.UpdateLayout();
            item = menu.ItemContainerGenerator.ContainerFromItem(_vm.SelectedAccountFilter) as MenuItem;
        }
        if (item is not null)
            item.Focus();
        else
            menu.Focus();
    }

    // No Closed handler restores focus. WPF already returns focus to the placement target
    // on both the Escape and the Enter path, and ContextMenu.Closed does not fire until the
    // popup's fade animation finishes — roughly 170ms later. A handler there would yank
    // focus back from wherever the user had already moved with a quick Tab or Ctrl+G.

    // Opens the standalone Group Manager dialog using the same IContactService
    // the address book is using (so the shared _loadLock is honored).
    private void OpenGroupManager()
    {
        var groupVm = new GroupManagerViewModel(_vm.ContactService);
        var dialog  = new GroupManagerWindow(groupVm) { Owner = this };
        dialog.ShowDialog();
        // Refresh the address book so any edits made in the dialog are visible.
        // LoadAsync is safe to call multiple times.
        _ = _vm.LoadAsync();
    }

    private void ManageGroupsButton_Click(object sender, RoutedEventArgs e) => OpenGroupManager();

    // ── Event sinks ──────────────────────────────────────────────────────────

    private void OnAnnouncement(string text, AnnouncementCategory category) =>
        AccessibilityHelper.Announce(this, text, category: category);

    /// <summary>
    /// Answers confirmations in place of the MessageBox. For window tests only: a real MessageBox
    /// would wait for a person, and nothing in a test could dismiss it.
    /// </summary>
    internal Func<string, bool>? ConfirmForTests { get; set; }

    private Task<bool> OnConfirm(string title, string body) =>
        Task.FromResult(ConfirmForTests is { } answer
            ? answer(body)
            : MessageBox.Show(this, body, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
              == MessageBoxResult.Yes);

    private void OnPropertiesRequested(PropertiesViewModel vm)
    {
        var win = new PropertiesWindow(vm) { Owner = this };
        win.ShowDialog();
    }

    // ── Keyboard wiring ──────────────────────────────────────────────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Framework-level shortcut. The user-facing Ctrl+G / Delete / F2 are
        // handled in the relevant control's PreviewKeyDown so they only fire
        // when that control has focus. Registered shortcuts are dispatched via
        // the per-window CommandRegistry above.
        if (e.Key == Key.Escape)
        {
            // No guard is needed for the open filter menu: the focused MenuItem lives in the
            // popup's own HwndSource, and that route never reaches this handler, so Escape
            // closes only the menu. Verified with real keystrokes, not assumed.
            // If the name entry panel is open, Escape dismisses it without
            // closing the whole window. A second Escape then closes.
            if (GroupNameEntryPanel.Visibility == Visibility.Visible)
            {
                HideGroupNameEntry();
                e.Handled = true;
                return;
            }
            // If editing a contact, Escape cancels the edit.
            if (_vm.IsEditingContact)
            {
                _vm.CancelEditCommand.Execute(null);
                e.Handled = true;
                return;
            }
            Close();
            e.Handled = true;
            return;
        }

        // Ctrl+Shift+P — open the address book's own command palette. Hardcoded
        // (like the main window) because the palette is the entry point and
        // cannot itself be dispatched from the registry.
        if (e.Key == Key.P && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            OpenCommandPalette();
            e.Handled = true;
            return;
        }

        // Alt+T / Alt+C / Alt+B — insert into the chosen field. On the Contacts
        // tab the button access keys (_To/_Cc/_Bcc) handle this automatically.
        // On the Groups tab those access keys are not present, so we intercept
        // here and route to the group-insert commands instead. This means the
        // shortcuts work regardless of which tab is active.
        if (e.Key == Key.System && Keyboard.Modifiers == ModifierKeys.Alt
            && MainTabs.SelectedIndex == 1)
        {
            if (e.SystemKey == Key.T && _vm.HasSelectedGroup)
            {
                _vm.AddGroupToToCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.SystemKey == Key.C && _vm.HasSelectedGroup)
            {
                _vm.AddGroupToCcCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.SystemKey == Key.B && _vm.HasSelectedGroup)
            {
                _vm.AddGroupToBccCommand.Execute(null);
                e.Handled = true;
                return;
            }
        }

        // Alt+Enter — show Properties for the selected contact or group.
        if (e.Key == Key.System && e.SystemKey == Key.Return
            && Keyboard.Modifiers == ModifierKeys.Alt
            && MainTabs.SelectedItem != SentToTab   // a remembered person has no Properties (#1039)
            && (_vm.HasSelectedContact || _vm.HasSelectedGroup))
        {
            _ = _vm.ShowPropertiesCommand.ExecuteAsync(null);
            e.Handled = true;
            return;
        }

        // Dispatch any registered command whose key/modifiers match.
        var key = e.Key == Key.System ? e.SystemKey
            : e.Key == Key.ImeProcessed ? e.ImeProcessedKey
            : e.Key;
        var cmd = _registry.FindByGesture(key, Keyboard.Modifiers);
        if (cmd != null && (cmd.IsAvailable?.Invoke() ?? true))
        {
            cmd.Execute();
            e.Handled = true;
        }
    }

    private void OpenCommandPalette()
    {
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var palette = new CommandPaletteWindow(_registry) { Owner = this };
        palette.ShowDialog();
        (previousFocus ?? SearchBox).Focus();
    }

    private void ContactList_ContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        // Suppress the context menu when no contact is selected.
        if (_vm.SelectedContact is null)
        {
            e.Handled = true;
            return;
        }

        var menu = ContactList.ContextMenu!;
        menu.Items.Clear();

        // Find mail from / to this contact (issue #370). Present only when the host window
        // can actually show results — the address book opened from Compose cannot.
        if (_vm.CanFindMailForContact)
        {
            var fromItem = new System.Windows.Controls.MenuItem { Header = Strings.AddressBook_FindMailFromMenu };
            fromItem.Click += (_, _) => _vm.FindMailFromContactCommand.Execute(null);
            menu.Items.Add(fromItem);

            var toItem = new System.Windows.Controls.MenuItem { Header = Strings.AddressBook_FindMailToMenu };
            toItem.Click += (_, _) => _vm.FindMailToContactCommand.Execute(null);
            menu.Items.Add(toItem);

            menu.Items.Add(new Separator());
        }

        if (_vm.Groups.Count == 0)
        {
            menu.Items.Add(new System.Windows.Controls.MenuItem
            {
                Header = Strings.AddressBook_NoGroupsMenu,
                IsEnabled = false
            });
        }
        else
        {
            foreach (var group in _vm.Groups)
            {
                var item = new System.Windows.Controls.MenuItem { Header = AddToGroupHeader(group.Name) };
                var g = group;
                item.Click += (_, _) => _vm.AddContactToGroupCommand.Execute(g);
                menu.Items.Add(item);
            }
        }
    }

    /// <summary>
    /// The context menu item for adding to <paramref name="groupName"/>. A header reads an underscore
    /// as an access key, so a group named "work_mail" would show as "workmail" and take Alt+M;
    /// doubling it shows the name as typed.
    /// </summary>
    internal static string AddToGroupHeader(string groupName) =>
        StringsHelper.Format(Strings.AddressBook_AddToGroupMenu, groupName.Replace("_", "__", StringComparison.Ordinal));

    /// <summary>What Ctrl+A in the contact list announces once every contact is selected.</summary>
    internal static string SelectedCountText(int count) =>
        StringsHelper.Count(count, Strings.AddressBook_ContactsSelected_One, Strings.AddressBook_ContactsSelected_Other);

    private async void ContactList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+G switches to the Groups tab. The registered command in
        // _registry.FindByGesture runs at the window level, but ListView
        // handles Ctrl+G as its built-in "go to first row" gesture in a
        // tunneling handler, so it never reaches the registry. Handle it
        // here so it works regardless of which list has focus.
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            FocusGroupsPane();
            return;
        }

        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            ContactList.SelectAll();
            OnAnnouncement(
                SelectedCountText(ContactList.SelectedItems.Count),
                AnnouncementCategory.Result);
            return;
        }

        // F2 — edit the selected contact
        if (e.Key == Key.F2 && _vm.CanEditContact)
        {
            _vm.BeginEditContactCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && ContactList.SelectedItems.Count > 0)
        {
            // Handled before the await: once this handler yields, routing has moved on and a
            // later assignment is ignored.
            e.Handled = true;
            // What the Delete button runs, so the key and the button apply the same rules —
            // synced contacts are read-only (issue #827).
            await _vm.DeleteSelectedContactsAsync();
        }
    }

    private void ContactFieldBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // When readonly (not editing), allow navigation and selection only
        if (_vm.IsContactReadOnly)
        {
            // Allow cursor movement and selection navigation
            if (e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Home ||
                e.Key == Key.End || e.Key == Key.Up || e.Key == Key.Down ||
                e.Key == Key.Tab)
            {
                e.Handled = false;
                return;
            }
            // Allow select-all in readonly mode
            if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = false;
                return;
            }
            // Block all other keys (typing, backspace, delete, paste, etc.)
            e.Handled = true;
            return;
        }

        // When editing, handle Enter and Escape
        if (e.Key == Key.Return)
        {
            _ = _vm.SaveContactCommand.ExecuteAsync(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _vm.CancelEditCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async void NewGroupNameBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Return)
        {
            // Handled before the await: once this handler yields, routing has moved on.
            e.Handled = true;
            var command = _vm.RenamingGroupId is not null ? _vm.RenameGroupCommand : _vm.CreateGroupCommand;
            if (command.IsRunning) return;
            // NewGroupName is kept in sync by the TwoWay binding, so the VM already has the current
            // text. OnGroupNameFinished closes the box; a name already in use leaves it open.
            await command.ExecuteAsync(null);
        }
        else if (e.Key == Key.Escape)
        {
            HideGroupNameEntry();
            e.Handled = true;
        }
    }

    private void GroupsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+G toggles back to the Contacts tab and focuses the search box.
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            MainTabs.SelectedIndex = 0;
            SearchBox.Focus();
            OnAnnouncement(Strings.AddressBook_ContactsTabAnnouncement, AnnouncementCategory.Status);
            return;
        }

        if (e.Key == Key.F2 && _vm.HasSelectedGroup)
        {
            BeginGroupRename();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && _vm.HasSelectedGroup)
        {
            DeleteGroupFromList();
            e.Handled = true;
        }
    }

    private void GroupMembersList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            FocusGroupsPane();
            return;
        }

        if (e.Key == Key.Delete && GroupMembersList.SelectedItem is ContactModel c)
        {
            _vm.RemoveContactFromGroupCommand.Execute(c);
            e.Handled = true;
        }
    }

    // ── Focus after a delete (issue #265) ────────────────────────────────────
    // The ViewModel moves the selection onto the neighbouring row and raises these; see the
    // "Focus after a delete" block in AddressBookViewModel for the ordering and why it matters.

    // Synchronous on purpose: the ViewModel calls this just BEFORE it removes the deleted rows, so
    // keyboard focus is off them by the time they go. The target comes from the ViewModel's own
    // selection rather than the list's SelectedItem, which depends on the binding having already
    // propagated. Returns whether keyboard focus actually reached the row.
    private bool FocusSelectedContactRowNow() => FocusRowNow(ContactList, _vm.SelectedContact);

    private bool FocusSelectedGroupRowNow() => FocusRowNow(GroupsList, _vm.SelectedGroup);

    private static bool FocusRowNow(ListView list, object? target)
    {
        // A list on a tab that is not showing is not where the user is; leave focus alone.
        if (target is null || !list.IsVisible) return false;
        var idx = list.Items.IndexOf(target);
        if (idx < 0) return false;

        list.ScrollIntoView(target);
        // ScrollIntoView only schedules the panel's measure pass; without this the container for
        // a row that was off screen does not exist yet and there is nothing to focus.
        list.UpdateLayout();
        return list.ItemContainerGenerator.ContainerFromIndex(idx) is ListViewItem row && row.Focus();
    }

    // The fallback when focus could not land before the removal — most often because the list is
    // now empty. Queued so it runs after the removal's layout pass.
    private void QueueFocusContactList() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!ContactList.IsVisible) return;
            if (!FocusRowNow(ContactList, _vm.SelectedContact))
                ContactList.Focus();
        });

    private void QueueFocusGroupsList() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!GroupsList.IsVisible) return;
            if (FocusRowNow(GroupsList, _vm.SelectedGroup)) return;
            // As FocusGroupsPane does: with no groups left, New Group is the useful place to be.
            if (_vm.Groups.Count == 0) NewGroupButton.Focus();
            else GroupsList.Focus();
        });

    // The members list's selection belongs to the View (it is not bound), so the ViewModel names
    // the member to land on and this selects it as well as focusing it.
    private bool FocusGroupMemberNow(ContactModel landing)
    {
        if (!GroupMembersList.IsVisible) return false;
        GroupMembersList.SelectedItem = landing;
        return FocusRowNow(GroupMembersList, landing);
    }

    private void QueueFocusGroupMembersList() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!GroupMembersList.IsVisible) return;
            if (!FocusRowNow(GroupMembersList, GroupMembersList.SelectedItem))
                GroupMembersList.Focus();
        });

    private void FocusGroupsPane()
    {
        // If the name entry panel was open, dismiss it before switching.
        if (GroupNameEntryPanel.Visibility == Visibility.Visible)
        {
            CloseGroupNameEntry();
        }
        ShowGroupsTab();
        if (_vm.Groups.Count == 0)
            NewGroupButton.Focus();
        else
            Helpers.ListRowFocus.FocusSelectedRow(GroupsList);
        OnAnnouncement(Strings.AddressBook_GroupsTabAnnouncement, AnnouncementCategory.Status);
    }

    /// <summary>Switches to the Groups tab, ready for something on it to take focus.</summary>
    private void ShowGroupsTab()
    {
        MainTabs.SelectedIndex = 1;
        // The tab's content is shown by the next layout pass, and nothing in it takes focus before then.
        // After an earlier visit its rows exist, hidden, so finding a row is not enough.
        MainTabs.UpdateLayout();
    }

    /// <summary>
    /// Selects the group whose row has focus, which Ctrl+Up and Ctrl+Down can leave different from the
    /// selected one, so F2, Delete and the buttons act on the group the user is on.
    /// </summary>
    private void SelectFocusedGroup()
    {
        if (GroupsList.IsKeyboardFocusWithin && Keyboard.FocusedElement is ListViewItem { DataContext: GroupModel focused })
            _vm.SelectedGroup = focused;
    }

    private void BeginGroupRename()
    {
        SelectFocusedGroup();
        if (_vm.SelectedGroup is { } g) ShowGroupNameEntry(g);
    }

    // The button's Click comes before its command, and Alt+D leaves focus on the group's row.
    private void DeleteGroupButton_Click(object sender, RoutedEventArgs e) => SelectFocusedGroup();

    private void DeleteGroupFromList()
    {
        SelectFocusedGroup();
        _vm.DeleteGroupCommand.Execute(null);
    }

    // ── Group name entry helpers ─────────────────────────────────────────────

    /// <summary>
    /// Shows the name entry panel and focuses the text box. With a group to
    /// <paramref name="rename"/>, its name is filled in and selected; otherwise the box is
    /// cleared (create mode). Goes to the Groups tab itself: the command palette offers both commands
    /// on every tab, and the box takes no focus while its tab is hidden.
    /// </summary>
    private void ShowGroupNameEntry(GroupModel? rename)
    {
        ShowGroupsTab();
        GroupNameEntryPanel.Visibility = Visibility.Visible;
        // Which of the two Enter does is not worked out from the selection: a group stays selected while
        // a new one is named, so Escape goes back to it (#1470).
        _vm.RenamingGroupId = rename?.Id;
        if (rename is not null)
        {
            _vm.NewGroupName = rename.Name;
            NewGroupNameBox.SelectAll();
        }
        else
        {
            _vm.NewGroupName = string.Empty;
        }
        NewGroupNameBox.Focus();
        OnAnnouncement(
            rename is null
                ? Strings.AddressBook_NewGroupHint
                : StringsHelper.Format(Strings.AddressBook_RenameGroupHint, rename.Name),
            AnnouncementCategory.Hint);
    }

    private void CloseGroupNameEntry()
    {
        GroupNameEntryPanel.Visibility = Visibility.Collapsed;
        _vm.NewGroupName = string.Empty;
        _vm.RenamingGroupId = null;
    }

    private void HideGroupNameEntry()
    {
        CloseGroupNameEntry();
        Helpers.ListRowFocus.FocusSelectedRow(GroupsList);
    }

    private void OnGroupNameFinished()
    {
        if (GroupNameEntryPanel.Visibility == Visibility.Visible) HideGroupNameEntry();
    }

    private void NewGroupButton_Click(object sender, RoutedEventArgs e)
    {
        ShowGroupNameEntry(null);
    }

    private void RenameGroupButton_Click(object sender, RoutedEventArgs e) => BeginGroupRename();

    private async void DeleteButton_Click(object sender, RoutedEventArgs e) =>
        await _vm.DeleteSelectedContactsAsync();

    // The list is multi-select and SelectedItems cannot be bound, so hand the selection to the
    // ViewModel: Delete acts on all of it, and the Delete button's availability depends on it.
    private void ContactList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        _vm.SetSelectedContacts(ContactList.SelectedItems.OfType<ContactModel>());

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ── People I've Sent To (#1039) ──────────────────────────────────────────

    private async void SentToList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.SentTo is not { } sentTo) return;
        if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None && sentTo.HasSelectedPerson)
        {
            // Handled before the await: once this handler yields, routing has moved on.
            e.Handled = true;
            await sentTo.ForgetSelectedCommand.ExecuteAsync(null);
        }
    }

    private async void SaveSentToContact_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SentTo is { } s) await s.SaveToContactsCommand.ExecuteAsync(null);
    }

    private async void ForgetSentTo_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SentTo is { } s) await s.ForgetSelectedCommand.ExecuteAsync(null);
    }

    private async void ForgetAllSentTo_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SentTo is { } s) await s.ForgetAllCommand.ExecuteAsync(null);
    }

    private bool FocusSelectedSentToRowNow() => FocusRowNow(SentToList, _vm.SentTo?.SelectedPerson);

    // The fallback when focus could not land on a row before the removal, most often because the list
    // is now empty: then the list itself, whose help text says why it is empty.
    private void QueueFocusSentToList() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!SentToList.IsVisible) return;
            if (!FocusRowNow(SentToList, _vm.SentTo?.SelectedPerson))
                SentToList.Focus();
        });

    /// <summary>Runs <paramref name="action"/> only on People I've Sent To; from another tab, goes there instead.</summary>
    private void OnSentToTab(Action action)
    {
        if (MainTabs.SelectedItem == SentToTab) action();
        else FocusSentToPane();
    }

    private void FocusSentToPane()
    {
        MainTabs.SelectedItem = SentToTab;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!FocusRowNow(SentToList, _vm.SentTo?.SelectedPerson))
                SentToList.Focus();
        });
    }
}
