// A window that opens on a list starts on a row that is focused and selected (#1470). Before, several
// put focus on the list itself or on a row with no selection, so the list took two Tab presses and,
// with one row in it, no key selected anything for the window's commands to act on.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

[Collection("WpfTests")]
public class ListWindowOpeningFocusTests
{
    // ── The shared rule ─────────────────────────────────────────────────────────

    private static (Window Window, ListBox List, TextBox Other) ListWindow(bool activated, params string[] rows)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var list = new ListBox { Height = 120 };
        foreach (var row in rows) list.Items.Add(row);
        var other = new TextBox();
        var panel = new StackPanel();
        panel.Children.Add(list);
        panel.Children.Add(other);
        var window = new Window
        {
            Content = panel, Width = 300, Height = 300,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = activated,
        };
        return (window, list, other);
    }

    [StaFact]
    public void OpensOnTheFirstRowSelectedWhenNothingIs()
    {
        var (window, list, _) = ListWindow(true, "alpha", "bravo");
        window.Loaded += (_, _) => ListRowFocus.OpenOnRow(list);
        try
        {
            Show(window);
            AssertOnRow(list, "alpha");
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void OpensOnTheSelectedRowWhenThereIsOneEvenOutOfSight()
    {
        var (window, list, _) = ListWindow(true, [.. Enumerable.Range(0, 200).Select(i => "row " + i)]);
        list.SelectedIndex = 150;
        window.Loaded += (_, _) => ListRowFocus.OpenOnRow(list);
        try
        {
            Show(window);
            AssertOnRow(list, list.Items[150]);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AnEmptyListTakesFocusItself()
    {
        var (window, list, _) = ListWindow(true);
        window.Loaded += (_, _) => ListRowFocus.OpenOnRow(list);
        try
        {
            Show(window);
            Assert.Same(list, Keyboard.FocusedElement);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AListFilledAfterItOpenedEmptyEndsOnTheFirstRow()
    {
        var (window, list, _) = ListWindow(true);
        window.Loaded += (_, _) => ListRowFocus.OpenOnRow(list);
        try
        {
            Show(window);
            list.Items.Add("alpha");
            ListRowFocus.OpenOnRow(list);
            Drain();
            AssertOnRow(list, "alpha");
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AListFilledLaterDoesNotTakeFocusBack()
    {
        var (window, list, other) = ListWindow(true);
        try
        {
            Show(window);
            Assert.True(other.Focus(), "setup: the text box would not take focus.");
            list.Items.Add("alpha");
            ListRowFocus.OpenOnRow(list);
            Drain();
            Assert.Same(other, Keyboard.FocusedElement);
            Assert.Equal(-1, list.SelectedIndex);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AWindowNotYetActiveKeepsTheRowForWhenItIs()
    {
        // Focus() returns false here. Taking that as a failure put focus on the list.
        var (window, list, _) = ListWindow(false, "alpha", "bravo");
        window.Loaded += (_, _) => ListRowFocus.OpenOnRow(list);
        try
        {
            window.Show();
            Drain();
            var row = Assert.IsType<ListBoxItem>(FocusManager.GetFocusedElement(window));
            Assert.Equal("alpha", row.Content);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void FocusComingBackToTheListLandsOnItsRow()
    {
        var (window, list, other) = ListWindow(true, "alpha", "bravo");
        window.Loaded += (_, _) => ListRowFocus.OpenOnRow(list);
        try
        {
            Show(window);
            other.Focus();
            list.Focus();
            Drain();
            AssertOnRow(list, "alpha");
        }
        finally { window.Close(); }
    }

    // ── The windows ─────────────────────────────────────────────────────────────

    private static ViewManagerViewModel ViewsOf(params SavedView[] views) =>
        new(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            views, null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);

    [StaFact]
    public void ManageViewsOpensOnTheFirstViewAndChangesNothing()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var view = new SavedView { Id = Guid.NewGuid(), Name = "Only view" };
        var vm = ViewsOf(view);
        var changed = 0;
        vm.ViewsChanged += (_, _) => changed++;
        var window = new ViewManagerWindow(vm);
        try
        {
            Show(window);
            AssertOnRow(Named<ListBox>(window, "ViewsList"), view);
            Assert.Same(view, vm.SelectedView);
            Assert.True(vm.ApplySelectedViewCommand.CanExecute(null));
            Assert.False(vm.IsEditMode);
            Assert.Equal(0, changed);
            Assert.Null(vm.ViewRequestedToApply);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ManageViewsWithNoViewsOpensOnTheEmptyList()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var window = new ViewManagerWindow(ViewsOf());
        try
        {
            Show(window);
            Assert.Same(Named<ListBox>(window, "ViewsList"), Keyboard.FocusedElement);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ConnectionDiagnosticsOpensOnTheFirstAccount()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        AccountModel[] accounts =
        [
            new() { Id = Guid.NewGuid(), AccountName = "Work", ImapHost = "mail.example.com" },
            new() { Id = Guid.NewGuid(), AccountName = "Home", ImapHost = "mail.example.net" },
        ];
        var window = new ConnectionDiagnosticsWindow(probe: null, () => accounts);
        try
        {
            Show(window);
            var list = Named<ListBox>(window, "AccountList");
            AssertOnRow(list, list.Items[0]!);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TheFolderListOpensOnTheFolderInUse()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var account = new AccountModel { Id = Guid.NewGuid(), AccountName = "Work" };
        List<MailFolderModel> folders =
        [
            new() { AccountId = account.Id, FullName = "INBOX", DisplayName = "Inbox" },
            new() { AccountId = account.Id, FullName = "Lists", DisplayName = "Lists" },
        ];
        var window = new FolderPickerWindow(
            [account], new Dictionary<Guid, List<MailFolderModel>> { [account.Id] = folders }, initialFolder: folders[1]);
        try
        {
            Show(window);
            var list = Named<ListBox>(window, "FolderListBox");
            AssertOnRow(list, list.Items.Cast<FolderPickerWindow.FolderPickerItem>().Single(i => ReferenceEquals(i.Folder, folders[1])));
        }
        finally { window.Close(); }
    }

    // While its rows were not Tab stops, Down from a row went to a close button, and with no name of
    // its own a row was read as the name of its class.
    [StaFact]
    public void TheTabListOpensOnTheActiveTabAndArrowsMoveBetweenRows()
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var config = new StubConfigService();
        var vm = new MainViewModel(
            new StubImapMailService(), new StubAccountService(), new StubCredentialService(),
            new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(), config,
            new StubCommandRegistry(), new StubViewService(), new StubRuleService(), new StubSmtpService());
        foreach (var subject in new[] { "First", "Second", "Third" })
            vm.OpenMessageTab(new MailMessageSummary { MessageId = subject, FolderName = "INBOX", Subject = subject });
        vm.ActiveTab = vm.OpenTabs[1];

        var window = new TabListWindow(vm);
        try
        {
            Show(window);
            var list = Named<ListBox>(window, "TabList");
            AssertOnRow(list, vm.OpenTabs[1]);

            var row = (ListBoxItem)Keyboard.FocusedElement;
            Assert.Equal(vm.OpenTabs[1].Title, System.Windows.Automation.AutomationProperties.GetName(row));
            Assert.Same(list.ItemContainerGenerator.ContainerFromIndex(2), row.PredictFocus(FocusNavigationDirection.Down));
            Assert.Same(list.ItemContainerGenerator.ContainerFromIndex(0), row.PredictFocus(FocusNavigationDirection.Up));
        }
        finally { window.Close(); }
    }

    // ── Group Manager ───────────────────────────────────────────────────────────

    private sealed class Groups : IDisposable
    {
        private readonly SynchronizationContext? _previousContext;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"QM-GroupWindow-{Guid.NewGuid():N}");

        public GroupManagerViewModel Vm { get; }
        public GroupManagerWindow Window { get; }
        public ListBox List => Named<ListBox>(Window, "GroupsList");
        public TextBox NameBox => Named<TextBox>(Window, "NewGroupNameBox");

        public Groups(params string[] names)
        {
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
            var service = new ContactService(new ProfileContext(_dir));
            foreach (var name in names) service.CreateGroupAsync(name).GetAwaiter().GetResult();
            _previousContext = ResumeOnDispatcher();   // after the blocking calls, which it would deadlock
            Vm = new GroupManagerViewModel(service);
            Window = new GroupManagerWindow(Vm) { AskYesNo = (_, _) => true };
            Show(Window);
            Assert.True(PumpUntil(() => Vm.Groups.Count == names.Length
                                        && (names.Length == 0 || List.IsKeyboardFocusWithin)),
                        "setup: the groups did not load, or the list did not get focus; it is on " + Keyboard.FocusedElement);
            Drain();
        }

        public string[] Names => [.. Vm.Groups.Select(g => g.Name).Order(StringComparer.Ordinal)];

        public void Dispose()
        {
            Window.Close();
            SynchronizationContext.SetSynchronizationContext(_previousContext);
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }
    }

    [StaFact]
    public void GroupManagerOpensOnTheFirstGroup()
    {
        using var g = new Groups("Friends");
        AssertOnRow(g.List, g.Vm.Groups[0]);
        Assert.Same(g.Vm.Groups[0], g.Vm.SelectedGroup);
        Assert.False(g.Vm.IsRenaming);
    }

    [StaFact]
    public void EnterInTheNameBoxCreatesAGroupWithOneSelected()
    {
        using var g = new Groups("Friends");
        g.NameBox.Focus();
        g.NameBox.Text = "Family";
        Press(g.NameBox, Key.Enter);
        Assert.True(PumpUntil(() => g.Vm.Groups.Count == 2), "no group was created.");
        Drain();
        Assert.Equal(["Family", "Friends"], g.Names);
        Assert.True(g.NameBox.IsKeyboardFocused, "focus left the name box; it is on " + Keyboard.FocusedElement);
    }

    [StaFact]
    public void F2RenamesTheGroupAndGoesBackToItsRow()
    {
        using var g = new Groups("Friends", "Work");
        var target = g.Vm.Groups[1].Name;
        ListRowFocus.FocusRow(g.List, 1);   // focus without selection, as Ctrl+Down leaves it
        Assert.NotEqual(1, g.List.SelectedIndex);

        Press(Keyboard.FocusedElement, Key.F2);
        Drain();
        Assert.True(g.NameBox.IsKeyboardFocused);
        Assert.Equal(target, g.NameBox.Text);

        g.NameBox.Text = "Renamed";
        Press(g.NameBox, Key.Enter);
        Assert.True(PumpUntil(() => g.Vm.Groups.Any(x => x.Name == "Renamed")), "nothing was renamed.");
        Drain();
        Assert.Equal(2, g.Vm.Groups.Count);
        Assert.DoesNotContain(target, g.Names);
        AssertOnRow(g.List, g.Vm.Groups.Single(x => x.Name == "Renamed"));

        // The edit is over, so the next Enter creates again.
        g.NameBox.Focus();
        g.NameBox.Text = "Third";
        Press(g.NameBox, Key.Enter);
        Assert.True(PumpUntil(() => g.Vm.Groups.Count == 3), "Enter after a rename did not create a group.");
    }

    [StaFact]
    public void EscapeLeavesARenameBeforeItClosesTheWindow()
    {
        using var g = new Groups("Friends");
        Press(Keyboard.FocusedElement, Key.F2);
        g.NameBox.Text = "Half";
        Press(g.NameBox, Key.Escape);
        Drain();
        Assert.True(g.Window.IsVisible);
        Assert.Equal("", g.NameBox.Text);
        Assert.Equal(["Friends"], g.Names);
        AssertOnRow(g.List, g.Vm.Groups[0]);

        Press(Keyboard.FocusedElement, Key.Escape);
        Drain();
        Assert.False(g.Window.IsVisible);
    }

    [StaFact]
    public void ANameInUseLeavesTheRenameOpen()
    {
        using var g = new Groups("Friends", "Work");
        var other = g.Vm.Groups[1].Name;
        Press(Keyboard.FocusedElement, Key.F2);
        g.NameBox.Text = other;
        Press(g.NameBox, Key.Enter);
        PumpFor(TimeSpan.FromMilliseconds(300));
        Assert.True(g.Vm.IsRenaming);
        Assert.Equal(other, g.NameBox.Text);
        Assert.True(g.NameBox.IsKeyboardFocused);
    }

    [StaFact]
    public void TheRenameButtonStartsAnEditOrUsesTheTypedName()
    {
        using var g = new Groups("Friends");
        var rename = Named<Button>(g.Window, "RenameButton");
        rename.Command.Execute(null);
        Drain();
        Assert.True(g.Vm.IsRenaming);
        Assert.True(g.NameBox.IsKeyboardFocused);
        Assert.Equal("Friends", g.NameBox.Text);
        g.Vm.CancelRename();

        g.NameBox.Text = "Pals";
        Assert.True(rename.Focus());
        rename.Command.Execute(null);
        Assert.True(PumpUntil(() => g.Names is ["Pals"]), "the typed name was not used.");
        Drain();
        Assert.Same(rename, Keyboard.FocusedElement);
    }

    [StaFact]
    public void LeavingTheNameBoxDropsAnUnfinishedRename()
    {
        using var g = new Groups("Friends");
        Press(Keyboard.FocusedElement, Key.F2);
        Assert.True(Named<Button>(g.Window, "RenameButton").Focus());
        Assert.True(g.Vm.IsRenaming);   // it uses the text
        Assert.True(Named<TextBox>(g.Window, "CandidateSearchBox").Focus());
        Assert.False(g.Vm.IsRenaming);
        Assert.Equal("", g.NameBox.Text);
    }

    [StaFact]
    public void ChoosingAnotherGroupDropsTheEdit()
    {
        using var g = new Groups("Friends", "Work");
        Press(Keyboard.FocusedElement, Key.F2);
        g.List.SelectedIndex = 1;
        Assert.False(g.Vm.IsRenaming);
        Assert.Equal("", g.NameBox.Text);
    }

    [StaFact]
    public void DeletingGroupsFromTheListKeepsFocusInIt()
    {
        using var g = new Groups("One", "Two", "Three");

        var next = g.Vm.Groups[1];
        Press(Keyboard.FocusedElement, Key.Delete);
        Assert.True(PumpUntil(() => g.Vm.Groups.Count == 2));
        Drain();
        AssertOnRow(g.List, next);

        g.List.SelectedIndex = 1;               // the last row: the one before takes its place
        ListRowFocus.FocusSelectedRow(g.List);
        var previous = g.Vm.Groups[0];
        Press(Keyboard.FocusedElement, Key.Delete);
        Assert.True(PumpUntil(() => g.Vm.Groups.Count == 1));
        Drain();
        AssertOnRow(g.List, previous);

        Press(Keyboard.FocusedElement, Key.Delete);
        Assert.True(PumpUntil(() => g.Vm.Groups.Count == 0));
        Drain();
        Assert.Same(g.List, Keyboard.FocusedElement);
    }

    [StaFact]
    public void TheDeleteButtonKeepsFocusUntilTheLastGroupGoes()
    {
        using var g = new Groups("One", "Two");
        var delete = Named<Button>(g.Window, "DeleteButton");
        Assert.True(delete.Focus());

        delete.Command.Execute(null);
        Assert.True(PumpUntil(() => g.Vm.Groups.Count == 1));
        Drain();
        Assert.Same(delete, Keyboard.FocusedElement);

        delete.Command.Execute(null);
        Assert.True(PumpUntil(() => g.Vm.Groups.Count == 0));
        Drain();
        Assert.Same(g.List, Keyboard.FocusedElement);
    }

    // ── Address Book, Groups tab ────────────────────────────────────────────────

    private static void WithAddressBook(string[] names, Action<AddressBookWindow, AddressBookViewModel> body)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var dir = Path.Combine(Path.GetTempPath(), $"QM-GroupsTab-{Guid.NewGuid():N}");
        var service = new ContactService(new ProfileContext(dir));
        foreach (var name in names) service.CreateGroupAsync(name).GetAwaiter().GetResult();
        var previousContext = ResumeOnDispatcher();   // after the blocking calls, which it would deadlock
        var vm = new AddressBookViewModel(service);
        var window = new AddressBookWindow(vm);
        try
        {
            Show(window);
            Assert.True(PumpUntil(() => Named<TextBox>(window, "SearchBox").IsKeyboardFocused), "setup: not loaded.");
            GoToGroups(window);
            Drain();
            body(window, vm);
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [StaFact]
    public void ClosingTheGroupNameBoxGoesToTheGroupsRow() =>
        WithAddressBook(["One", "Two"], (window, vm) =>
        {
            var list = Named<ListView>(window, "GroupsList");
            var box = Named<TextBox>(window, "NewGroupNameBox");
            list.SelectedIndex = 1;
            ListRowFocus.FocusSelectedRow(list);
            var second = vm.Groups[1];

            // New, then Escape: back to the group the user was on.
            Named<Button>(window, "NewGroupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            Assert.True(box.IsKeyboardFocused);
            Press(box, Key.Escape);
            Drain();
            AssertOnRow(list, second);

            // New, with a group still selected, creates and does not rename.
            Named<Button>(window, "NewGroupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            box.Text = "Three";
            Press(box, Key.Enter);
            Assert.True(PumpUntil(() => vm.Groups.Count == 3 && !box.IsVisible), "no group was created.");
            Drain();
            AssertOnRow(list, vm.Groups.Single(g => g.Name == "Three"));

            // Rename.
            Press(Keyboard.FocusedElement, Key.F2);
            Drain();
            Assert.Equal("Three", box.Text);
            box.Text = "Four";
            Press(box, Key.Enter);
            Assert.True(PumpUntil(() => vm.Groups.Any(g => g.Name == "Four") && !box.IsVisible), "not renamed.");
            Drain();
            Assert.Equal(3, vm.Groups.Count);
            AssertOnRow(list, vm.Groups.Single(g => g.Name == "Four"));
        });

    [StaFact]
    public void ANameInUseKeepsTheGroupNameBoxAndItsText() =>
        WithAddressBook(["One"], (window, vm) =>
        {
            var box = Named<TextBox>(window, "NewGroupNameBox");
            Named<Button>(window, "NewGroupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            box.Text = "one";
            Press(box, Key.Enter);
            PumpFor(TimeSpan.FromMilliseconds(300));
            Assert.Single(vm.Groups);
            Assert.True(box.IsKeyboardFocused, "focus left the name box; it is on " + Keyboard.FocusedElement);
            Assert.Equal("one", box.Text);
        });

    [StaFact]
    public void ASecondVisitToTheGroupsTabLandsOnTheRowToo() =>
        WithAddressBook(["One", "Two"], (window, vm) =>
        {
            var tabs = Named<TabControl>(window, "MainTabs");
            var list = Named<ListView>(window, "GroupsList");
            for (var visit = 2; visit <= 3; visit++)
            {
                tabs.SelectedIndex = 0;
                Drain();
                Assert.True(((TabItem)tabs.Items[0]!).Focus(), "setup: the tab header would not take focus.");
                GoToGroups(window);
                Drain();
                AssertOnRow(list, vm.Groups[0]);
            }
        });

    // ── Helpers ─────────────────────────────────────────────────────────────────

    /// <summary>What Ctrl+G runs: raised events cannot hold Ctrl down.</summary>
    private static void GoToGroups(AddressBookWindow window)
    {
        var pane = typeof(AddressBookWindow).GetMethod("FocusGroupsPane",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(pane);
        pane.Invoke(window, null);
    }

    /// <summary>Has awaits resume on the dispatcher, as in the app; returns the context to put back.</summary>
    private static SynchronizationContext? ResumeOnDispatcher()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(
            new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        return previous;
    }


    private static T Named<T>(FrameworkElement window, string name) where T : class
    {
        var element = window.FindName(name) as T;
        Assert.NotNull(element);
        return element;
    }

    private static void AssertOnRow(ListBox list, object item)
    {
        var row = Keyboard.FocusedElement as ListBoxItem;
        Assert.True(row is not null, "focus is not on a row but on " + Keyboard.FocusedElement);
        Assert.Same(item, list.ItemContainerGenerator.ItemFromContainer(row));
        Assert.Same(item, list.SelectedItem);
        Assert.True(row.IsSelected, "the row with focus is not selected.");
    }

    private static void Show(Window window)
    {
        window.Show();
        window.Activate();
        Assert.True(PumpUntil(() => window.IsActive), "setup: the window never became active.");
        Drain();
    }

    /// <summary>A key as the window gets it: the preview route, then the bubbling one if unhandled.</summary>
    private static void Press(IInputElement? target, Key key)
    {
        var element = Assert.IsAssignableFrom<UIElement>(target);
        var source = PresentationSource.FromVisual(element);
        Assert.NotNull(source);
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        element.RaiseEvent(preview);
        if (preview.Handled) return;
        element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    private static void PumpFor(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        while (DateTime.UtcNow < until) { Drain(); Thread.Sleep(10); }
    }

    private static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return false;
            Drain();
            Thread.Sleep(10);
        }
        return true;
    }

    private static void Drain()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
