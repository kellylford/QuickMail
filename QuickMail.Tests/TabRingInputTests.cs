using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Real Tab and Shift+Tab, all the way around a window both ways (#1470). Shift+Tab must be the exact
/// reverse of Tab, no list may take two presses, and the menu bar is never a stop.
/// </summary>
[Collection("WpfTests")]
public class TabRingInputTests
{
    private const ushort VK_TAB = 0x09;

    // Shift+Tab from a tab header came back to the same header for good.
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Contacts")]
    [InlineData("Groups")]
    public void RealShiftTabGoesAroundTheAddressBook(string tab)
    {
        WithContacts(contacts =>
        {
            var window = new AddressBookWindow(new AddressBookViewModel(contacts));
            Show(window);
            try
            {
                var search = Named<TextBox>(window, "SearchBox");
                Assert.True(PumpUntil(() => search.IsKeyboardFocused), $"setup: focus on {Focused()}, expected the search box");

                var header = Named<TabControl>(window, "MainTabs").Items.OfType<TabItem>().Single(t => Equals(t.Header, tab));
                header.IsSelected = true;
                window.UpdateLayout();
                Assert.True(PumpUntil(() => { header.Focus(); return header.IsKeyboardFocused; }),
                    $"setup: focus on {Focused()}, expected the {tab} header");

                AssertRing(tab == "Contacts" ? "ContactList" : "GroupsList");
            }
            finally { Close(window); }
        });
    }

    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(-1)]   // nothing selected: the first view
    [InlineData(1)]    // the selected one
    public void RealTabLeavesTheManageViewsListAtOnce(int selected)
    {
        var views = Enumerable.Range(1, 3).Select(i => new SavedView { Id = Guid.NewGuid(), Name = $"View {i}" }).ToList();
        var vm = ManageViews(views);
        if (selected >= 0) vm.SelectedView = vm.SavedViews[selected];
        var window = new ViewManagerWindow(vm);
        Show(window);
        try
        {
            AssertOpensOnRow(Named<ListBox>(window, "ViewsList"), selected);
            AssertRing("ViewsList");
        }
        finally { Close(window); }
    }

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealTabLeavesTheGroupManagerListAtOnce()
    {
        WithContacts(contacts =>
        {
            var window = new GroupManagerWindow(new GroupManagerViewModel(contacts));
            Show(window);
            try
            {
                AssertOpensOnRow(Named<ListBox>(window, "GroupsList"), selected: -1);
                AssertRing("GroupsList");
            }
            finally { Close(window); }
        });
    }

    // With no rows the list itself is the stop.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealTabGoesAroundFromAnEmptyList()
    {
        var views = new ViewManagerWindow(ManageViews([]));
        Show(views);
        try { AssertOpensOnTheList(views, "ViewsList"); }
        finally { Close(views); }

        WithContactService(contacts =>
        {
            var groups = new GroupManagerWindow(new GroupManagerViewModel(contacts));
            Show(groups);
            try { AssertOpensOnTheList(groups, "GroupsList"); }
            finally { Close(groups); }
        });
    }

    private static void AssertOpensOnTheList(Window window, string name)
    {
        var list = Named<ListBox>(window, name);
        Assert.True(PumpUntil(() => list.IsKeyboardFocused), $"{name} opened with focus on {Focused()}, expected the empty list");
        AssertRing(name);
    }

    private static void AssertOpensOnRow(ListBox list, int selected)
    {
        var expected = Math.Max(0, selected);
        Assert.True(PumpUntil(() => Keyboard.FocusedElement is ListBoxItem row
                                    && list.ItemContainerGenerator.IndexFromContainer(row) == expected),
            $"opened with focus on {Focused()}, expected row {expected}");
        Assert.Equal(selected, list.SelectedIndex);   // focus alone selects nothing
    }

    /// <summary>
    /// From the element that has focus: Tab until it comes round, then Shift+Tab until it does.
    /// <paramref name="list"/> must be exactly one of the stops.
    /// </summary>
    private static void AssertRing(string list)
    {
        var forward = Walk(shift: false);
        var back = Walk(shift: true);

        var names = string.Join(" -> ", forward.Select(TabOrderWalker.Describe));
        Assert.True(forward.Count >= 3, $"Tab went round only {names}");
        Assert.True(forward.Count(stop => TabOrderWalker.Describe(stop) == list) == 1, $"{list} is not one Tab stop: {names}");
        Assert.DoesNotContain(forward, stop => stop is MenuItem or Menu);

        // Both walks end where they started, so the reverse of one is the other but for that last stop.
        var expected = forward.Take(forward.Count - 1).Reverse().Append(forward[^1]);
        Assert.Equal(expected.Select(TabOrderWalker.Describe), back.Select(TabOrderWalker.Describe));
        Assert.Equal(expected, back);
    }

    private static List<FrameworkElement> Walk(bool shift)
    {
        var key = shift ? "Shift+Tab" : "Tab";
        var start = Keyboard.FocusedElement;
        var stops = new List<FrameworkElement>();
        for (var i = 0; i < 40; i++)
        {
            var from = Keyboard.FocusedElement;
            OsInput.PressKey(VK_TAB, shift);
            Assert.True(PumpUntil(() => Keyboard.FocusedElement is FrameworkElement now && !ReferenceEquals(now, from)),
                $"{key} stayed on {Focused()} after {string.Join(" -> ", stops.Select(TabOrderWalker.Describe))}");
            stops.Add((FrameworkElement)Keyboard.FocusedElement);
            if (ReferenceEquals(Keyboard.FocusedElement, start)) return stops;
        }
        Assert.Fail($"{key} never came back to the start: {string.Join(" -> ", stops.Select(TabOrderWalker.Describe))}");
        return stops;
    }

    private static string Focused() =>
        Keyboard.FocusedElement is FrameworkElement now ? $"{now.GetType().Name} {TabOrderWalker.Describe(now)}" : "nothing";

    private static bool PumpUntil(Func<bool> condition) => InputTestWindow.PumpUntil(condition);

    private static void Show(Window window)
    {
        window.ShowInTaskbar = false;
        window.Show();
        InputTestWindow.TakeForeground(window, window.Title);
    }

    private static void Close(Window window)
    {
        window.Close();
        Keyboard.ClearFocus();
        TabOrderWalker.Drain();
    }

    private static T Named<T>(Window window, string name) where T : class
    {
        var element = window.FindName(name) as T;
        Assert.NotNull(element);
        return element!;
    }

    private static ViewManagerViewModel ManageViews(List<SavedView> views) =>
        new(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            views, null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);

    // Synchronous throughout: after an await, a test here carries on off the STA thread it needs.
    private static void WithContacts(Action<ContactService> test) => WithContactService(contacts =>
    {
        contacts.UpsertContactAsync(new ContactModel { DisplayName = "Alice Adams", EmailAddress = "alice@example.com" }).GetAwaiter().GetResult();
        contacts.UpsertContactAsync(new ContactModel { DisplayName = "Bob Baker", EmailAddress = "bob@example.com" }).GetAwaiter().GetResult();
        contacts.CreateGroupAsync("Friends").GetAwaiter().GetResult();
        contacts.CreateGroupAsync("Work").GetAwaiter().GetResult();
        test(contacts);
    });

    private static void WithContactService(Action<ContactService> test)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var dir = Path.Combine(Path.GetTempPath(), $"QM-TabRing-{Guid.NewGuid():N}");
        try { test(new ContactService(new ProfileContext(dir))); }
        finally
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }   // left for Windows to clear; not what the test is about
        }
    }
}
