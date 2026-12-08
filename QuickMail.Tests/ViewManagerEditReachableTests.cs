using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
            Assert.Equal(new[] { "SaveEditButton", "CancelEditButton" }, stops.Take(2).ToList());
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

    [StaFact]
    public void Save_PutsFocusOnEdit_AndDelete_PutsItOnTheList()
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
            TabOrderWalker.StartAt(window, Named<Button>(window, "SaveEditButton"), "SaveEditButton");

            vm.SaveCommand.Execute(null);   // no folder question: the dialog's folder is not set
            window.UpdateLayout();
            TabOrderWalker.Drain();
            Assert.False(vm.IsEditMode);
            Assert.Same(Named<Button>(window, "EditViewButton"), FocusManager.GetFocusedElement(window));

            TabOrderWalker.StartAt(window, Named<Button>(window, "DeleteViewButton"), "DeleteViewButton");
            vm.DeleteCommand.Execute(null);
            window.UpdateLayout();
            TabOrderWalker.Drain();
            Assert.Same(Named<ListBox>(window, "ViewsList"), FocusManager.GetFocusedElement(window));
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
