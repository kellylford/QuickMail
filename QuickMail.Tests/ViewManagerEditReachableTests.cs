using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #1102: following the User Guide to add a folder to a view (Manage Views, select the view,
/// Edit, Save, No), Edit could not be found. Edit and Save are bound through commands whose
/// CanExecute was asked once, when the dialog opened with nothing selected, and never again, so both
/// stayed disabled: shown greyed, and left out of the Tab order.
/// </summary>
public sealed class ViewManagerEditCommandTests
{
    private static readonly Guid AccountA = Guid.NewGuid();

    internal static SavedView InboxView() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Work inbox",
        Folders = [new ViewFolder { AccountId = AccountA, FolderFullName = "INBOX", AccountDisplayName = "Work", FolderDisplayName = "Inbox" }],
    };

    internal static ViewManagerViewModel Manage(SavedView view, MailFolderModel? current = null, AccountModel? account = null) =>
        new(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            [view], current, account, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);

    [Fact]
    public void SelectingAView_EnablesEditAndTellsTheButton()
    {
        var view = InboxView();
        var vm = Manage(view);
        Assert.False(vm.StartEditCommand.CanExecute(null));

        var raised = 0;
        vm.StartEditCommand.CanExecuteChanged += (_, _) => raised++;
        vm.SelectedView = view;

        Assert.True(raised > 0, "Edit's button is never told it can run, so it stays disabled.");
        Assert.True(vm.StartEditCommand.CanExecute(null));
    }

    [Fact]
    public void SaveFollowsTheFieldsItDependsOn()
    {
        var view = InboxView();
        var vm = Manage(view);
        var raised = 0;
        vm.SaveCommand.CanExecuteChanged += (_, _) => raised++;

        vm.SelectedView = view;
        Assert.True(raised > 0);
        Assert.True(vm.SaveCommand.CanExecute(null));

        raised = 0;
        vm.EditName = "  ";
        Assert.True(raised > 0);
        Assert.False(vm.SaveCommand.CanExecute(null));

        raised = 0;
        vm.EditName = "Work inbox";
        vm.EditUnlimitedDays = false;
        vm.EditDaysOfMail = "7";
        Assert.True(raised > 0);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void TheGuidesFlow_AddsTheCurrentFolder_AndLeavesEditMode()
    {
        // Go to Lists, Manage Views, select the view, Edit, Save, No.
        var view = InboxView();
        var lists = new MailFolderModel { AccountId = AccountA, FullName = "Lists", DisplayName = "Lists" };
        var work = new AccountModel { Id = AccountA, AccountName = "Work", Username = "work@example.com" };
        var vm = Manage(view, lists, work);
        FolderConflictEventArgs? asked = null;
        vm.FolderConflictDetected += (_, e) => asked = e;

        vm.SelectedView = view;
        vm.StartEditCommand.Execute(null);
        Assert.True(vm.IsEditMode);
        vm.SaveCommand.Execute(null);

        Assert.NotNull(asked);
        Assert.Equal("Lists", asked!.NewFolder);
        vm.ResolveConflict(FolderConflictResolution.Add);

        Assert.Equal(new[] { "INBOX", "Lists" }, view.Folders.Select(f => f.FolderFullName));
        Assert.False(vm.IsEditMode);            // back to the summary, which lists both folders
        Assert.Contains("Lists", vm.SelectedFoldersSummary, StringComparison.Ordinal);
        Assert.Equal(FolderConflictResolution.Add, asked.NoMeans);
        Assert.Null(asked.CombinedFolder);
    }

    // ── Delete asks first (#1102) ───────────────────────────────────────────────

    [Fact]
    public void Delete_AsksTheFolderTreesQuestion_AndNoKeepsTheView()
    {
        var view = InboxView();
        var vm = Manage(view);
        vm.SelectedView = view;
        string? question = null, title = null;
        vm.ConfirmDeleteRequested = (q, t) => { question = q; title = t; return false; };
        var changed = 0;
        vm.ViewsChanged += (_, _) => changed++;

        vm.DeleteCommand.Execute(null);

        Assert.Equal("Delete the view 'Work inbox'? Its folders and messages are not deleted.", question);
        Assert.Equal("Delete View", title);
        Assert.Same(view, vm.SelectedView);
        Assert.Single(vm.SavedViews);
        Assert.Equal(0, changed);
    }

    [Fact]
    public void Delete_Yes_RemovesTheView_AndRaisesViewsChangedOnlyAfterTheAnswer()
    {
        var view = InboxView();
        var vm = Manage(view);
        vm.SelectedView = view;
        var changed = 0;
        var changedWhileAsking = -1;
        vm.ViewsChanged += (_, _) => changed++;
        vm.ConfirmDeleteRequested = (_, _) => { changedWhileAsking = changed; return true; };

        vm.DeleteCommand.Execute(null);

        Assert.Equal(0, changedWhileAsking);    // nothing raised while the box was open
        Assert.Equal(1, changed);
        Assert.Empty(vm.SavedViews);
        Assert.Null(vm.SelectedView);
    }

    [Fact]
    public void TheTreeAndManageViewsAskTheSameQuestion() =>
        Assert.Equal("Delete the view 'X'? Its folders and messages are not deleted.",
                     ViewManagerViewModel.DeleteViewQuestion("X"));

    // ── A view of a combined folder (#1102) ─────────────────────────────────────

    private static (ViewManagerViewModel Vm, SavedView View, FolderConflictEventArgs? Asked) SaveOverCombinedView()
    {
        var view = new SavedView { Id = Guid.NewGuid(), Name = "Unread everywhere", VirtualFolderKey = "AllInboxes" };
        var lists = new MailFolderModel { AccountId = AccountA, FullName = "Lists", DisplayName = "Lists" };
        var work = new AccountModel { Id = AccountA, AccountName = "Work", Username = "work@example.com" };
        var vm = Manage(view, lists, work);
        FolderConflictEventArgs? asked = null;
        vm.FolderConflictDetected += (_, e) => asked = e;
        vm.SelectedView = view;
        vm.StartEditCommand.Execute(null);
        vm.SaveCommand.Execute(null);
        return (vm, view, asked);
    }

    [Fact]
    public void CombinedFolderView_IsNotOfferedAdd_AndTheQuestionSaysWhy()
    {
        var (_, _, asked) = SaveOverCombinedView();

        Assert.NotNull(asked);
        Assert.Equal("All Inboxes", asked!.CombinedFolder);
        Assert.Equal(FolderConflictResolution.SaveAsNew, asked.NoMeans);
        Assert.Contains("This view shows All Inboxes, so the current folder (Lists) can't be added to it.", asked.Question, StringComparison.Ordinal);
        Assert.DoesNotContain("combined folder", asked.Question, StringComparison.Ordinal);
        Assert.Contains("replace All Inboxes with Lists", asked.Question, StringComparison.Ordinal);
        Assert.Contains("save a new view of Lists", asked.Question, StringComparison.Ordinal);
        Assert.DoesNotContain("()", asked.Question, StringComparison.Ordinal);
        Assert.DoesNotContain("alongside", asked.Question, StringComparison.Ordinal);
    }

    [Fact]
    public void CombinedFolderView_AddIsRefused_EvenIfAskedFor()
    {
        var (vm, view, _) = SaveOverCombinedView();

        vm.ResolveConflict(FolderConflictResolution.Add);

        Assert.Empty(view.Folders);             // not quietly turned into a view of Lists
        Assert.Equal("AllInboxes", view.VirtualFolderKey);
    }

    [Fact]
    public void CombinedFolderView_Replace_MakesItAViewOfTheFolder()
    {
        var (vm, view, _) = SaveOverCombinedView();

        vm.ResolveConflict(FolderConflictResolution.Replace);

        Assert.Equal(new[] { "Lists" }, view.Folders.Select(f => f.FolderFullName));
        Assert.Null(view.VirtualFolderKey);
        Assert.False(vm.IsEditMode);
    }

    [Fact]
    public void CombinedFolderView_SaveAsNew_KeepsItAndMakesAViewOfTheFolder()
    {
        var (vm, view, _) = SaveOverCombinedView();

        vm.ResolveConflict(FolderConflictResolution.SaveAsNew);

        Assert.Equal("AllInboxes", view.VirtualFolderKey);
        Assert.Empty(view.Folders);
        Assert.Equal(2, vm.SavedViews.Count);
        Assert.NotSame(view, vm.SelectedView);
        Assert.Equal(new[] { "Lists" }, vm.SelectedView!.Folders.Select(f => f.FolderFullName));
        Assert.True(vm.IsEditMode);             // naming the new view, as Save As New does
    }

    [Fact]
    public void SaveAsNewFromTheQuestion_KeepsTheTypedNameAndDayLimit_NotTheKey()
    {
        var view = new SavedView
        {
            Id = Guid.NewGuid(), Name = "Unread everywhere", VirtualFolderKey = "AllInboxes", Hotkey = "Ctrl+Alt+U",
        };
        var lists = new MailFolderModel { AccountId = AccountA, FullName = "Lists", DisplayName = "Lists" };
        var work = new AccountModel { Id = AccountA, AccountName = "Work", Username = "work@example.com" };
        var vm = Manage(view, lists, work);
        vm.SelectedView = view;
        vm.StartEditCommand.Execute(null);
        vm.EditName = "Lists, last week";
        vm.EditUnlimitedDays = false;
        vm.EditDaysOfMail = "7";
        vm.SaveCommand.Execute(null);

        vm.ResolveConflict(FolderConflictResolution.SaveAsNew);

        var created = vm.SelectedView!;
        Assert.NotSame(view, created);
        Assert.Equal("Lists, last week", created.Name);
        Assert.Equal(7, created.DaysOfMail);
        Assert.Null(created.Hotkey);                     // the key stays with the original view
        Assert.Equal("Unread everywhere", view.Name);    // which keeps what it had
        Assert.Null(view.DaysOfMail);
        Assert.Equal("Ctrl+Alt+U", view.Hotkey);
    }

    [Fact]
    public void SaveAsNewFromTheQuestion_AnUnchangedNameIsNotCopied()
    {
        var (vm, view, _) = SaveOverCombinedView();
        vm.ResolveConflict(FolderConflictResolution.SaveAsNew);
        Assert.NotEqual(view.Name, vm.SelectedView!.Name);   // its own suggestion, not a duplicate
    }

    // ── Delete selects the next view (#1102) ────────────────────────────────────

    [Fact]
    public void Delete_SelectsTheNextView_OrThePreviousAtTheEnd()
    {
        var views = Enumerable.Range(1, 3).Select(i => new SavedView { Id = Guid.NewGuid(), Name = $"V{i}" }).ToList();
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            views, null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);
        var deleted = 0;
        vm.ViewDeleted += (_, _) => deleted++;

        vm.SelectedView = views[1];
        vm.DeleteCommand.Execute(null);
        Assert.Same(views[2], vm.SelectedView);
        Assert.Equal("V3", vm.EditName);                 // its fields are loaded

        vm.DeleteCommand.Execute(null);
        Assert.Same(views[0], vm.SelectedView);

        vm.DeleteCommand.Execute(null);
        Assert.Null(vm.SelectedView);
        Assert.Equal(3, deleted);
    }

    // ── What a combined folder is called (#1102) ────────────────────────────────

    private static ViewManagerViewModel WithAccountsAndViews(params SavedView[] views) =>
        new(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            views, null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending,
            accounts: [new AccountModel { Id = AccountA, AccountName = "Work", Username = "work@example.com" }]);

    [Fact]
    public void VirtualFolderNames_SayWhatTheViewShows()
    {
        var other = new SavedView { Id = Guid.NewGuid(), Name = "Projects" };
        var vm = WithAccountsAndViews(other);
        var search = MainViewModel.CreateSearchResultsFolder("invoice", [AccountA]).FullName[1..];
        var from = MainViewModel.CreateContactMailVirtualFolder("bob@example.com", MainViewModel.ContactMailDirection.From).FullName[1..];
        var to = MainViewModel.CreateContactMailVirtualFolder("bob@example.com", MainViewModel.ContactMailDirection.To).FullName[1..];

        Assert.Equal("search results for 'invoice'", vm.VirtualFolderDisplayName(search));
        Assert.Equal("mail from bob@example.com", vm.VirtualFolderDisplayName(from));
        Assert.Equal("mail to bob@example.com", vm.VirtualFolderDisplayName(to));
        Assert.Equal("All Mail for Work", vm.VirtualFolderDisplayName($"AccountMail:{AccountA}"));
        Assert.Equal("All Mail for one account", vm.VirtualFolderDisplayName($"AccountMail:{Guid.NewGuid()}"));
        Assert.Equal("the view 'Projects'", vm.VirtualFolderDisplayName($"View:{other.Id}"));
        Assert.Equal("the view 'Projects'", vm.VirtualFolderDisplayName($"ViewAll:{other.Id}"));
        Assert.Equal("another saved view", vm.VirtualFolderDisplayName($"View:{Guid.NewGuid()}"));
        Assert.Equal("All Inboxes", vm.VirtualFolderDisplayName("AllInboxes"));
        Assert.DoesNotContain("Virtual folder", vm.VirtualFolderDisplayName("Something:else"), StringComparison.Ordinal);
    }

    [Fact]
    public void SavedSearchView_OffersNoReplace_OnlyANewView()
    {
        var key = MainViewModel.CreateSearchResultsFolder("invoice", [AccountA]).FullName[1..];
        var view = new SavedView { Id = Guid.NewGuid(), Name = "Invoices", VirtualFolderKey = key };
        var lists = new MailFolderModel { AccountId = AccountA, FullName = "Lists", DisplayName = "Lists" };
        var work = new AccountModel { Id = AccountA, AccountName = "Work", Username = "work@example.com" };
        var vm = Manage(view, lists, work);
        FolderConflictEventArgs? asked = null;
        vm.FolderConflictDetected += (_, e) => asked = e;
        vm.SelectedView = view;
        vm.StartEditCommand.Execute(null);
        vm.SaveCommand.Execute(null);

        Assert.NotNull(asked);
        Assert.False(asked!.OffersReplace);
        Assert.Contains("search results for 'invoice'", asked.Question, StringComparison.Ordinal);
        Assert.Contains("OK = save a new view of Lists", asked.Question, StringComparison.Ordinal);
        Assert.DoesNotContain("replace", asked.Question, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Virtual folder", asked.Question, StringComparison.Ordinal);

        vm.ResolveConflict(FolderConflictResolution.Replace);   // refused even if asked for
        Assert.Equal(key, view.VirtualFolderKey);
        Assert.Empty(view.Folders);
        Assert.Single(vm.SavedViews);
    }

    [Fact]
    public void SelectedFoldersSummary_NamesASavedSearch()
    {
        var key = MainViewModel.CreateSearchResultsFolder("invoice", [AccountA]).FullName[1..];
        var view = new SavedView { Id = Guid.NewGuid(), Name = "Invoices", VirtualFolderKey = key };
        var vm = WithAccountsAndViews(view);
        vm.SelectedView = view;
        Assert.Equal("Search results for 'invoice'", vm.SelectedFoldersSummary);
    }
}

[Collection("WpfTests")]
public sealed class ViewManagerTabOrderTests
{
    private static ViewManagerWindow OffScreen(ViewManagerWindow window)
    {
        window.WindowStyle = WindowStyle.None;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -10000;
        window.Top = -10000;
        return window;
    }

    private static T Named<T>(Window window, string name) where T : class
    {
        var element = window.FindName(name) as T;
        Assert.NotNull(element);
        return element!;
    }

    private static void CloseAndReleaseFocus(Window window)
    {
        window.Close();
        Keyboard.ClearFocus();
        TabOrderWalker.Drain();
    }

    private static FrameworkElement SelectedItem(ListBox list) =>
        (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem);

    [StaFact]
    public void Edit_IsEnabledAndInTheTabOrder_AfterApplyView()
    {
        var view = ViewManagerEditCommandTests.InboxView();
        var vm = ViewManagerEditCommandTests.Manage(view);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.Show();
        try
        {
            TabOrderWalker.Drain();
            vm.SelectedView = view;   // what arrowing onto the view in the list does
            window.UpdateLayout();
            TabOrderWalker.Drain();

            var edit = Named<Button>(window, "EditViewButton");
            Assert.True(edit.IsEnabled, "Edit is disabled with a view selected.");
            Assert.Equal("_Edit", edit.Content);

            var list = Named<ListBox>(window, "ViewsList");
            TabOrderWalker.StartAt(window, SelectedItem(list), "the selected view");
            var stops = TabOrderWalker.Walk(window);
            var order = string.Join(" -> ", stops);

            // Straight from the list to the view's buttons: no unnamed stop (the panel's
            // ScrollViewer) before Apply View.
            Assert.Equal(new[] { "ApplyViewButton", "EditViewButton", "DeleteViewButton", "SaveAsNewButton", "CloseButton", "ViewsList" },
                stops.Take(6).ToList());
            Assert.DoesNotContain("ScrollViewer", order, StringComparison.Ordinal);

            // From the list again: the forward walk ends where it wrapped, on Apply View.
            TabOrderWalker.StartAt(window, SelectedItem(list), "the selected view");
            var back = TabOrderWalker.WalkBackward(window);
            Assert.Equal(new[] { "CloseButton", "SaveAsNewButton", "DeleteViewButton", "EditViewButton", "ApplyViewButton", "ViewsList" },
                back.Take(6).ToList());
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void Edit_OpensFieldsWhoseSaveIsEnabledAndReachable()
    {
        var view = ViewManagerEditCommandTests.InboxView();
        var vm = ViewManagerEditCommandTests.Manage(view);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.Show();
        try
        {
            TabOrderWalker.Drain();
            vm.SelectedView = view;
            vm.StartEditCommand.Execute(null);
            window.UpdateLayout();
            TabOrderWalker.Drain();

            var save = Named<Button>(window, "SaveEditButton");
            Assert.True(save.IsVisible);
            Assert.True(save.IsEnabled, "Save is disabled in edit mode.");

            TabOrderWalker.StartAt(window, Named<TextBox>(window, "NameBox"), "NameBox");
            var stops = TabOrderWalker.Walk(window);
            Assert.Equal(new[] { "SetHotkeyButton", "ClearHotkeyButton", "UnlimitedDaysCheckBox", "SaveEditButton", "CancelEditButton" },
                stops.Take(5).ToList());
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void CreateMode_HasOneSave_SaveView()
    {
        // The edit panel's own Save was never usable in Save View (it was stuck disabled); now that
        // the command works it is kept out, so Save View is the one way to keep the new view.
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            [], null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending, isCreateMode: true);
        var window = OffScreen(new ViewManagerWindow(vm, createMode: true));
        window.Show();
        try
        {
            window.UpdateLayout();
            TabOrderWalker.Drain();
            Assert.True(vm.ShowEditPanel);
            Assert.False(Named<Button>(window, "SaveEditButton").IsVisible);
            Assert.True(Named<Button>(window, "SaveViewAndCloseButton").IsVisible);
            AssertNoSharedAccessKeys(window, "Save View");
        }
        finally { CloseAndReleaseFocus(window); }
    }

    /// <summary>
    /// #1428: the name box, where Save View opens, was the last field, so Tab from it met Save View and
    /// Cancel before the shortcut and the day limit drawn above it.
    /// </summary>
    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveViewTabsFromTheNameThroughTheSettingsToTheButtons(bool allMessages)
    {
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            [], null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending, isCreateMode: true);
        var window = OffScreen(new ViewManagerWindow(vm, createMode: true));
        window.Show();
        try
        {
            TabOrderWalker.Drain();
            vm.EditName = "My view";               // Save View needs a name and a valid day limit
            vm.EditUnlimitedDays = allMessages;
            vm.EditDaysOfMail = "7";
            window.UpdateLayout();
            TabOrderWalker.Drain();

            string[] expected = allMessages
                ? ["SetHotkeyButton", "ClearHotkeyButton", "UnlimitedDaysCheckBox", "SaveViewAndCloseButton", "CloseButton", "NameBox"]
                : ["SetHotkeyButton", "ClearHotkeyButton", "UnlimitedDaysCheckBox", "DayLimitBox", "SaveViewAndCloseButton", "CloseButton", "NameBox"];

            var name = Named<TextBox>(window, "NameBox");
            TabOrderWalker.StartAt(window, name, "NameBox");
            Assert.Equal(expected, TabOrderWalker.Walk(window));

            TabOrderWalker.StartAt(window, name, "NameBox");
            Assert.Equal(expected.SkipLast(1).Reverse().Append("NameBox"), TabOrderWalker.WalkBackward(window));

            // The order is the one drawn, top to bottom.
            double Top(string field) => Named<FrameworkElement>(window, field).TranslatePoint(new Point(0, 0), window).Y;
            Assert.True(Top("NameBox") < Top("SetHotkeyButton"));
            Assert.True(Top("SetHotkeyButton") < Top("UnlimitedDaysCheckBox"));
            Assert.True(Top("UnlimitedDaysCheckBox") < Top("SaveViewAndCloseButton"));
        }
        finally { CloseAndReleaseFocus(window); }
    }

    // ── Focus after a state change: one table (#1102) ───────────────────────────
    //
    // These check real keyboard focus (Keyboard.FocusedElement), which WPF grants only in the
    // active window. Each makes its window active and skips, saying why, if the machine refuses.

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        TabOrderWalker.Drain();
    }

    private static (ViewManagerViewModel Vm, ViewManagerWindow Window, List<SavedView> Views) ShowWith(int viewCount)
    {
        var views = Enumerable.Range(1, viewCount)
            .Select(i => new SavedView { Id = Guid.NewGuid(), Name = $"View {i}" }).ToList();
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            views, null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.ShowActivated = true;
        window.Show();
        window.Activate();
        Settle(window);
        return (vm, window, vm.SavedViews.ToList());
    }

    private static void SkipUnlessActive(Window window) =>
        Assert.SkipUnless(window.IsActive,
            "Windows would not make the test window active, so keyboard focus cannot be checked here.");

    private static void FocusOn(Window window, UIElement element)
    {
        element.Focus();
        Settle(window);
        Assert.Same(element, Keyboard.FocusedElement);
    }

    private static UIElement ListItem(ListBox list, object item)
    {
        list.UpdateLayout();
        return (UIElement)list.ItemContainerGenerator.ContainerFromItem(item);
    }

    /// <summary>
    /// What Alt+key does once WPF has matched the key: the one visible, enabled control whose label
    /// carries it gets <c>OnAccessKey</c>, which for a button runs it without moving focus. That last
    /// part is the point of these tests: focus is still where it was when the button runs.
    /// <para>
    /// The matching step is not driven here. AccessKeyManager.ProcessKey, called with the Window and
    /// then with its PresentationSource, took no target on CI (an off-screen window shown on a test
    /// thread), so these tests first failed with no button pressed at all. Instead the target is found
    /// the way the manager would find it, and the test fails if the key is missing or shared. The
    /// whole path, real Alt+E and Alt+N included, was walked by real keys in the test VM.
    /// </para>
    /// </summary>
    private static void PressAccessKey(Window window, string key)
    {
        var targets = new List<UIElement>();
        void Visit(DependencyObject node)
        {
            if (node is AccessText { IsVisible: true } text &&
                string.Equals(text.AccessKey.ToString(), key, StringComparison.OrdinalIgnoreCase))
            {
                // The control the label belongs to: the nearest enabled ButtonBase above it.
                for (DependencyObject? up = text; up != null; up = System.Windows.Media.VisualTreeHelper.GetParent(up))
                    if (up is ButtonBase { IsEnabled: true } owner) { targets.Add(owner); break; }
            }
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                Visit(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        }
        window.UpdateLayout();
        Visit(window);
        var target = Assert.Single(targets);

        var onAccessKey = typeof(UIElement).GetMethod("OnAccessKey",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var args = typeof(AccessKeyManager).Assembly
            .GetType("System.Windows.Input.AccessKeyEventArgs")!
            .GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, [typeof(string), typeof(bool), typeof(bool)], null)!
            .Invoke([key, false, true]);
        onAccessKey.Invoke(target, [args]);   // virtual: runs the button's own override
    }

    /// <summary>A stand-in for the real box: it takes focus while it is up and gives it back on close.</summary>
    private static Func<string, string, bool> Box(Window window, bool answer) => (_, _) =>
    {
        var before = Keyboard.FocusedElement;
        ((UIElement)window.FindName("CloseButton")).Focus();
        if (before is UIElement b) b.Focus();
        return answer;
    };

    [StaFact]
    public void FocusTable_ByState()
    {
        var (vm, window, views) = ShowWith(2);
        try
        {
            var reason = ViewManagerWindow.FocusReason.StateChanged;
            vm.SelectedView = null;                                                             // it opens on the first
            Assert.Same(Named<ListBox>(window, "ViewsList"), window.FocusTarget(reason));       // views, none selected

            vm.SelectedView = views[0];
            Assert.Same(Named<Button>(window, "EditViewButton"), window.FocusTarget(reason));  // read-only
            vm.StartEditCommand.Execute(null);
            Assert.Same(Named<TextBox>(window, "NameBox"), window.FocusTarget(reason));        // editing
            Assert.Same(Named<TextBox>(window, "NameBox"), window.FocusTarget(ViewManagerWindow.FocusReason.EditEntered));

            vm.SelectedView = null;
            vm.SavedViews.Clear();
            Assert.Same(Named<Button>(window, "CreateNewViewButton"), window.FocusTarget(reason)); // no views left
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void Edit_Save_Cancel_LandWhereTheTableSays()
    {
        var (vm, window, views) = ShowWith(1);
        try
        {
            SkipUnlessActive(window);
            vm.SelectedView = views[0];
            Settle(window);
            var edit = Named<Button>(window, "EditViewButton");

            FocusOn(window, edit);
            edit.Command.Execute(null);                       // Edit collapses with focus on it
            Settle(window);
            Assert.Same(Named<TextBox>(window, "NameBox"), Keyboard.FocusedElement);

            FocusOn(window, Named<Button>(window, "SaveEditButton"));
            vm.SaveCommand.Execute(null);                     // no folder question: no folder is set
            Settle(window);
            Assert.False(vm.IsEditMode);
            Assert.Same(edit, Keyboard.FocusedElement);

            vm.StartEditCommand.Execute(null);
            Settle(window);
            FocusOn(window, Named<Button>(window, "CancelEditButton"));
            vm.CancelEditCommand.Execute(null);
            Settle(window);
            Assert.Same(edit, Keyboard.FocusedElement);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void AltE_FromTheList_PutsFocusInTheNameBox()
    {
        // An access key runs Edit without focusing it, so focus was left in the list, where typing
        // went to the type-ahead, changed the view and dropped the edit.
        var (vm, window, views) = ShowWith(2);
        try
        {
            SkipUnlessActive(window);
            var list = Named<ListBox>(window, "ViewsList");
            vm.SelectedView = views[0];
            Settle(window);
            FocusOn(window, ListItem(list, views[0]));

            PressAccessKey(window, "E");                       // what Alt+E does
            Settle(window);

            Assert.True(vm.IsEditMode);
            Assert.Same(Named<TextBox>(window, "NameBox"), Keyboard.FocusedElement);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void AltN_FromTheList_PutsFocusInTheNewViewsNameBox()
    {
        var (vm, window, views) = ShowWith(1);
        try
        {
            SkipUnlessActive(window);
            var list = Named<ListBox>(window, "ViewsList");
            vm.SelectedView = views[0];
            Settle(window);
            FocusOn(window, ListItem(list, views[0]));

            PressAccessKey(window, "N");                       // Save As New
            Settle(window);

            Assert.Equal(2, vm.SavedViews.Count);
            Assert.True(vm.IsEditMode);
            Assert.Same(Named<TextBox>(window, "NameBox"), Keyboard.FocusedElement);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void SaveANewViewFromTheQuestion_PutsFocusInTheNameBox()
    {
        var view = new SavedView { Id = Guid.NewGuid(), Name = "Everything", VirtualFolderKey = "AllInboxes" };
        var accountId = Guid.NewGuid();
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            [view], new MailFolderModel { AccountId = accountId, FullName = "Lists", DisplayName = "Lists" },
            new AccountModel { Id = accountId, AccountName = "Work", Username = "work@example.com" },
            ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.ShowActivated = true;
        window.Show();
        window.Activate();
        try
        {
            Settle(window);
            SkipUnlessActive(window);
            vm.SelectedView = view;
            vm.StartEditCommand.Execute(null);
            Settle(window);
            FocusOn(window, Named<Button>(window, "SaveEditButton"));

            vm.ResolveConflict(FolderConflictResolution.SaveAsNew);   // what No does to the question
            Settle(window);

            Assert.NotSame(view, vm.SelectedView);
            Assert.True(vm.IsEditMode);
            Assert.Same(Named<TextBox>(window, "NameBox"), Keyboard.FocusedElement);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void ArrowingToAnotherView_LeavesFocusInTheList()
    {
        var (vm, window, views) = ShowWith(2);
        try
        {
            SkipUnlessActive(window);
            var list = Named<ListBox>(window, "ViewsList");
            vm.SelectedView = views[0];
            Settle(window);
            var first = ListItem(list, views[0]);
            FocusOn(window, first);

            vm.SelectedView = views[1];
            Settle(window);
            Assert.Same(first, Keyboard.FocusedElement);      // still on screen, so not moved
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void DeleteNo_LeavesFocusWhereItWas_OnDeleteOrInTheList()
    {
        var (vm, window, views) = ShowWith(2);
        try
        {
            SkipUnlessActive(window);
            var delete = Named<Button>(window, "DeleteViewButton");
            var list = Named<ListBox>(window, "ViewsList");
            vm.SelectedView = views[0];
            Settle(window);
            var asked = 0;
            var box = Box(window, answer: false);
            window.AskYesNo = (q, t) => { asked++; return box(q, t); };

            FocusOn(window, delete);
            delete.Command.Execute(null);
            Settle(window);
            Assert.Equal(2, vm.SavedViews.Count);
            Assert.Same(delete, Keyboard.FocusedElement);

            // Alt+D from the list, then No: focus stays in the list.
            var item = ListItem(list, views[0]);
            FocusOn(window, item);
            PressAccessKey(window, "D");
            Settle(window);
            Assert.Equal(2, asked);                  // the key really reached Delete, which asked
            Assert.Equal(2, vm.SavedViews.Count);
            Assert.Same(item, Keyboard.FocusedElement);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void DeleteYes_SelectsTheNextView_ThenThePrevious_ThenCreateNew()
    {
        var (vm, window, views) = ShowWith(3);
        try
        {
            SkipUnlessActive(window);
            var list = Named<ListBox>(window, "ViewsList");
            var delete = Named<Button>(window, "DeleteViewButton");
            window.AskYesNo = Box(window, answer: true);

            // The middle view: the next one takes its place, and focus is on it in the list.
            vm.SelectedView = views[1];
            Settle(window);
            FocusOn(window, delete);
            delete.Command.Execute(null);
            Settle(window);
            Assert.Same(views[2], vm.SelectedView);
            Assert.Same(ListItem(list, views[2]), Keyboard.FocusedElement);

            // The last view: the one before it.
            FocusOn(window, delete);
            delete.Command.Execute(null);
            Settle(window);
            Assert.Same(views[0], vm.SelectedView);
            Assert.Same(ListItem(list, views[0]), Keyboard.FocusedElement);

            // None left: Create New View from Current State.
            FocusOn(window, delete);
            delete.Command.Execute(null);
            Settle(window);
            Assert.Null(vm.SelectedView);
            Assert.Same(Named<Button>(window, "CreateNewViewButton"), Keyboard.FocusedElement);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    // ── Names are the visible labels, read from the automation peers ─────────────

    private static string PeerName(UIElement element) =>
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(element).GetName();

    private static void AssertEveryControlIsNamedByItsLabel(Window window)
    {
        // Every button and check box in the window, by its peer: what a screen reader is told is
        // what the control shows, with the access key's underscore taken out.
        void Visit(DependencyObject node)
        {
            if (node is ButtonBase control && control.Content is string content)
                Assert.Equal(content.Replace("_", ""), PeerName(control));
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
                Visit(child);
        }
        Visit(window);
    }

    [StaFact]
    public void ManageViews_EveryControlsNameIsItsVisibleLabel()
    {
        // #1102: the buttons were named "Edit selected view", "Apply selected view" and the like,
        // which is not what they show.
        var view = ViewManagerEditCommandTests.InboxView();
        var vm = ViewManagerEditCommandTests.Manage(view);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.Show();
        try
        {
            Settle(window);
            var expected = new Dictionary<string, string>
            {
                ["ApplyViewButton"] = "Apply View",
                ["EditViewButton"] = "Edit",
                ["DeleteViewButton"] = "Delete",
                ["SaveAsNewButton"] = "Save As New",
                ["CreateNewViewButton"] = "Create New View from Current State",
                ["SetHotkeyButton"] = "Set…",
                ["ClearHotkeyButton"] = "Clear",
                ["UnlimitedDaysCheckBox"] = "Show all messages (no day limit)",
                ["SaveEditButton"] = "Save",
                ["CancelEditButton"] = "Cancel",
                ["SaveViewAndCloseButton"] = "Save View",
                ["CloseButton"] = "Close",
            };
            foreach (var (name, label) in expected)
                Assert.Equal(label, PeerName(Named<UIElement>(window, name)));
            AssertEveryControlIsNamedByItsLabel(window);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void SaveView_EveryControlsNameIsItsVisibleLabel()
    {
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            [], null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending, isCreateMode: true);
        var window = OffScreen(new ViewManagerWindow(vm, createMode: true));
        window.Show();
        try
        {
            Settle(window);
            Assert.Equal("Save View", PeerName(Named<UIElement>(window, "SaveViewAndCloseButton")));
            // The bottom button shows Cancel here, and is named so: it used to say "Close View Manager".
            Assert.Equal("Cancel", PeerName(Named<UIElement>(window, "CloseButton")));
            Assert.Equal("Set…", PeerName(Named<UIElement>(window, "SetHotkeyButton")));
            Assert.Equal("Clear", PeerName(Named<UIElement>(window, "ClearHotkeyButton")));
            AssertEveryControlIsNamedByItsLabel(window);

            // The list is hidden here, so it is no Tab stop either (found by Tab in the VM).
            TabOrderWalker.StartAt(window, Named<Button>(window, "SetHotkeyButton"), "SetHotkeyButton");
            var stops = TabOrderWalker.Walk(window);
            Assert.DoesNotContain("ViewsList", stops);
            Assert.Equal(new[] { "ClearHotkeyButton", "UnlimitedDaysCheckBox", "SaveViewAndCloseButton", "CloseButton", "NameBox", "SetHotkeyButton" },
                stops.Take(6).ToList());
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void SaveViewOpensInTheViewNameBox()
    {
        // 0.8.84 build 3 acceptance: Save View opened on Set…, in the Keyboard Shortcut group. The
        // name is what every new view needs, so the dialog opens there, as Manage Views' Edit does.
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            [], null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending, isCreateMode: true);
        var window = OffScreen(new ViewManagerWindow(vm, createMode: true));
        window.Show();
        try
        {
            Settle(window);
            // Logical focus: Focus() grants it whether or not Windows made the test window active.
            Assert.Same(Named<TextBox>(window, "NameBox"), FocusManager.GetFocusedElement(window));
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void ManageViewsWithNoViewsKeepsTheListInTheTabOrder()
    {
        // 0.8.84 build 3 acceptance: with no saved views, focus opened on the list, and after one
        // Tab, Tab and Shift+Tab only alternated between Create New View and Close. A native list
        // box with nothing in it is still a Tab stop, so this one is too, both ways.
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            [], null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.Show();
        try
        {
            Settle(window);
            var list = Named<ListBox>(window, "ViewsList");
            Assert.Empty(list.Items);

            TabOrderWalker.StartAt(window, list, "ViewsList");
            var forward = TabOrderWalker.Walk(window, maxStops: 8);
            // The walk ends when it wraps, so ending on the list means Tab came back to it after
            // leaving it once, which is where the trap was.
            string[] forwardOrder = ["CreateNewViewButton", "CloseButton", "ViewsList"];
            Assert.Equal(forwardOrder, forward);

            TabOrderWalker.StartAt(window, Named<Button>(window, "CreateNewViewButton"), "CreateNewViewButton");
            var back = TabOrderWalker.WalkBackward(window, maxStops: 8);
            string[] backOrder = ["ViewsList", "CloseButton", "CreateNewViewButton"];
            Assert.Equal(backOrder, back);
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void ManageViewsTabsToAViewNotTheListAndToTheListOnceItEmpties()
    {
        // The empty list is made a Tab stop; with views in it the stop must stay a view, never the
        // container, and the list must become the stop again when the last view goes.
        var views = new List<SavedView> { new() { Id = Guid.NewGuid(), Name = "View 1" } };
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            views, null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.Show();
        try
        {
            Settle(window);
            var list = Named<ListBox>(window, "ViewsList");
            var create = Named<Button>(window, "CreateNewViewButton");
            Assert.False(create.IsVisible);   // the first view is selected
            vm.SelectedView = null;
            Settle(window);
            Assert.True(create.IsVisible);

            TabOrderWalker.StartAt(window, create, "CreateNewViewButton");
            Assert.True(create.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
            TabOrderWalker.Drain();
            Assert.IsType<ListBoxItem>(FocusManager.GetFocusedElement(window));

            vm.SelectedView = null;
            vm.SavedViews.Clear();
            Settle(window);
            Assert.False(list.HasItems);

            TabOrderWalker.StartAt(window, create, "CreateNewViewButton");
            Assert.True(create.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
            TabOrderWalker.Drain();
            Assert.Same(list, FocusManager.GetFocusedElement(window));
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void KeyboardShortcut_IsAGroupNamedByItsHeader_HoldingSetAndClear()
    {
        var view = ViewManagerEditCommandTests.InboxView();
        var vm = ViewManagerEditCommandTests.Manage(view);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.Show();
        try
        {
            vm.SelectedView = view;
            vm.StartEditCommand.Execute(null);
            Settle(window);

            var group = Named<GroupBox>(window, "ShortcutGroup");
            Assert.True(group.IsVisible);
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(group);
            Assert.Equal(System.Windows.Automation.Peers.AutomationControlType.Group, peer.GetAutomationControlType());
            Assert.Equal("Keyboard Shortcut", peer.GetName());
            Assert.True(group.IsAncestorOf(Named<Button>(window, "SetHotkeyButton")));
            Assert.True(group.IsAncestorOf(Named<Button>(window, "ClearHotkeyButton")));
            Assert.False(group.Focusable);                     // a group, not a Tab stop of its own
        }
        finally { CloseAndReleaseFocus(window); }
    }

    [StaFact]
    public void ManageMode_NoTwoVisibleControlsShareAnAccessKey()
    {
        var view = ViewManagerEditCommandTests.InboxView();
        var vm = ViewManagerEditCommandTests.Manage(view);
        var window = OffScreen(new ViewManagerWindow(vm));
        window.Show();
        try
        {
            TabOrderWalker.Drain();
            vm.SelectedView = view;
            AssertNoSharedAccessKeys(window, "Manage Views, view selected");
            vm.StartEditCommand.Execute(null);
            AssertNoSharedAccessKeys(window, "Manage Views, editing");
        }
        finally { CloseAndReleaseFocus(window); }
    }

    // WPF's own rule, as in AccountDialogButtonsAndAccessKeyTests: AccessKeyManager skips a target
    // that is hidden or disabled, so only visible, enabled access keys can clash. Alt+S was Set and
    // Save once Save stopped being stuck disabled (#1102), and pressed neither.
    private static void AssertNoSharedAccessKeys(Window window, string state)
    {
        window.UpdateLayout();
        TabOrderWalker.Drain();
        var keys = new Dictionary<char, List<string>>();
        void Visit(DependencyObject node)
        {
            if (node is AccessText { IsVisible: true, IsEnabled: true } text && text.AccessKey != '\0')
            {
                var key = char.ToUpperInvariant(text.AccessKey);
                if (!keys.TryGetValue(key, out var owners)) keys[key] = owners = [];
                owners.Add(text.Text);
            }
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                Visit(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        }
        Visit(window);
        Assert.True(keys.Count >= 3, $"{state}: found only {keys.Count} access keys; the scan is not seeing the dialog.");
        var clashes = keys.Where(k => k.Value.Count > 1).Select(k => $"Alt+{k.Key}: {string.Join(" | ", k.Value)}").ToList();
        Assert.True(clashes.Count == 0, $"{state}: shared access keys: {string.Join("; ", clashes)}");
    }
}
