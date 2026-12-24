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
/// Real Tab and Shift+Tab, all the way around the Address Book both ways (#1470): Shift+Tab must be the
/// exact reverse of Tab, a list is one stop, and the menu bar is never one. And real keys from a freshly
/// opened Manage Views to the buttons that act on a view.
/// </summary>
[Collection("WpfTests")]
public class TabRingInputTests
{
    private const ushort VK_TAB = 0x09;

    // Shift+Tab from a tab header came back to the same header for good.
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData("Contacts", "ContactList")]
    [InlineData("Groups", "GroupsList")]
    [InlineData("People I've Sent To", "SentToList")]
    public void RealShiftTabGoesAroundTheAddressBook(string tab, string list)
    {
        WithContacts(contacts =>
        {
            var history = new PeopleSentToTests.History();
            history.People.Add(new ContactModel { DisplayName = "Jane Smith", EmailAddress = "jane@example.com", LastUsedTicks = 2 });
            history.People.Add(new ContactModel { DisplayName = "Sam Lee", EmailAddress = "sam@example.com", LastUsedTicks = 1 });
            var window = OpenAddressBook(new AddressBookViewModel(contacts, recipientHistory: history));
            try
            {
                FocusHeader(window, tab);
                Assert.True(PumpUntil(() => Named<ListView>(window, list).HasItems), $"setup: {list} is empty");
                AssertRing(list);
            }
            finally { Close(window); }
        });
    }

    // Opened from a message being written, with a contact selected: To, Cc and Bcc are stops too.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealShiftTabGoesAroundTheAddressBookOpenedFromCompose()
    {
        WithContacts(contacts =>
        {
            var vm = new AddressBookViewModel(contacts);
            vm.SetInsertActions(_ => { }, _ => { }, _ => { });
            var window = OpenAddressBook(vm);
            try
            {
                vm.SelectedContact = vm.FilteredContacts[0];
                FocusHeader(window, "Contacts");
                var stops = AssertRing("ContactList");
                string[] expected = ["Add to To field", "Add to Cc field", "Add to Bcc field", "Edit contact", "DeleteContactButton"];
                Assert.Equal(expected, stops.Where(expected.Contains));
            }
            finally { Close(window); }
        });
    }

    // The User Guide's way to a view's buttons, as #1102 needs it: open, Down to the view, Tab.
    [StaTheory(Skip = InputTests.SkipReason,
               SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    [InlineData(1)]
    [InlineData(3)]
    public void RealDownInManageViewsSelectsTheFirstViewAndTabReachesItsButtons(int count)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var views = Enumerable.Range(1, count).Select(i => new SavedView { Id = Guid.NewGuid(), Name = $"View {i}" }).ToList();
        var vm = new ViewManagerViewModel(new StubViewService(), new StubConfigService(), new StubCommandRegistry(),
            views, null, null, ViewMode.Messages, MessageFilter.All, MessageSort.DateDescending);
        var window = new ViewManagerWindow(vm);
        Show(window);
        try
        {
            var list = Named<ListBox>(window, "ViewsList");
            Assert.True(PumpUntil(() => list.IsKeyboardFocusWithin), $"opened with focus on {Focused()}, expected the list");
            Assert.Null(vm.SelectedView);

            OsInput.PressKey(OsInput.VK_DOWN);
            Assert.True(PumpUntil(() => vm.SelectedView is not null), $"Down selected nothing; focus on {Focused()}");
            Assert.Same(vm.SavedViews[0], vm.SelectedView);

            foreach (var name in new[] { "ApplyViewButton", "EditViewButton" })
            {
                OsInput.PressKey(VK_TAB);
                var button = Named<Button>(window, name);
                Assert.True(PumpUntil(() => button.IsKeyboardFocused), $"Tab: focus on {Focused()}, expected {name}");
            }
        }
        finally { Close(window); }
    }

    private static AddressBookWindow OpenAddressBook(AddressBookViewModel vm)
    {
        var window = new AddressBookWindow(vm);
        Show(window);
        var search = Named<TextBox>(window, "SearchBox");   // focused once the window has loaded its contacts
        Assert.True(PumpUntil(() => search.IsKeyboardFocused), $"setup: focus on {Focused()}, expected the search box");
        return window;
    }

    private static void FocusHeader(Window window, string tab)
    {
        var header = Named<TabControl>(window, "MainTabs").Items.OfType<TabItem>().Single(t => Equals(t.Header, tab));
        header.IsSelected = true;
        window.UpdateLayout();
        Assert.True(PumpUntil(() => { header.Focus(); return header.IsKeyboardFocused; }),
            $"setup: focus on {Focused()}, expected the {tab} header");
        InputTestWindow.PumpUntil(() => false, 300);   // choosing People I've Sent To fills its list again
    }

    /// <summary>
    /// From the element that has focus: Tab until it comes round, then Shift+Tab until it does.
    /// <paramref name="list"/> must be exactly one of the stops. Returns the stops Tab made, by name.
    /// </summary>
    private static List<string> AssertRing(string list)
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
        return forward.Select(TabOrderWalker.Describe).ToList();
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

    // Synchronous throughout: after an await, a test here carries on off the STA thread it needs.
    private static void WithContacts(Action<ContactService> test)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var dir = Path.Combine(Path.GetTempPath(), $"QM-TabRing-{Guid.NewGuid():N}");
        try
        {
            var contacts = new ContactService(new ProfileContext(dir));
            contacts.UpsertContactAsync(new ContactModel { DisplayName = "Alice Adams", EmailAddress = "alice@example.com" }).GetAwaiter().GetResult();
            contacts.UpsertContactAsync(new ContactModel { DisplayName = "Bob Baker", EmailAddress = "bob@example.com" }).GetAwaiter().GetResult();
            contacts.CreateGroupAsync("Friends").GetAwaiter().GetResult();
            contacts.CreateGroupAsync("Work").GetAwaiter().GetResult();
            test(contacts);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }   // left for Windows to clear; not what the test is about
        }
    }
}
