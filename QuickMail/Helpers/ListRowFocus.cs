using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace QuickMail.Helpers;

/// <summary>
/// Keyboard focus in a list goes to its selected row, never to the list itself, as in a native list
/// box. One way of doing it for every list in the main window: the message list, the calendar's
/// event list and the account list (#1354), which each had a copy of their own before.
///
/// <para>
/// Focus on the list itself is read as just the list's name, with no row, and the arrow keys can
/// leave the list instead of moving in it. <see cref="FocusSelectedRowOnEntryProperty"/> catches
/// focus that lands on the list (Tab, a click on its empty part, a <c>Focus()</c> call) and moves
/// it to the selected row. The pane keys for the account and message lists (Ctrl+1, Ctrl+3,
/// Ctrl+Alt+1, Ctrl+Alt+3, F6) use <see cref="FocusSelectedRow"/>, which goes to the row first, so
/// the list itself is not reported as focused on the way. Shift+F10's focus repair still focuses the
/// list itself, as it needs an element at once, and this then moves on to the row.
/// </para>
/// </summary>
internal static class ListRowFocus
{
    public static readonly DependencyProperty FocusSelectedRowOnEntryProperty =
        DependencyProperty.RegisterAttached(
            "FocusSelectedRowOnEntry", typeof(bool), typeof(ListRowFocus),
            new PropertyMetadata(false, OnFocusSelectedRowOnEntryChanged));

    public static bool GetFocusSelectedRowOnEntry(DependencyObject d) =>
        (bool)d.GetValue(FocusSelectedRowOnEntryProperty);

    public static void SetFocusSelectedRowOnEntry(DependencyObject d, bool value) =>
        d.SetValue(FocusSelectedRowOnEntryProperty, value);

    private static void OnFocusSelectedRowOnEntryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list) return;
        list.GotKeyboardFocus -= OnListGotKeyboardFocus;
        if ((bool)e.NewValue) list.GotKeyboardFocus += OnListGotKeyboardFocus;
    }

    private static void OnListGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not ListBox list) return;
        if (list.SelectedIndex < 0 && list.Items.Count > 0)
            list.SelectedIndex = 0;

        // Only focus on the list itself; focus arriving on a row needs nothing.
        if (!ReferenceEquals(e.NewFocus, list)) return;

        // Input priority: after the data binding, layout and rendering WPF has queued, so a list just
        // filled has its rows. The row is read when this runs, not now, so a type-ahead key pressed
        // in between lands where it chose; and nothing happens if focus has moved on meanwhile, so
        // Ctrl+1 then Ctrl+2 pressed together ends in the folder tree.
        list.Dispatcher.InvokeAsync(() =>
        {
            if (!IsOnListItself(list) || list.Items.Count == 0) return;
            // By index, as the message list's redirect always did, not SelectedItem: a row replaced in
            // the list can take its container and the selection with it, so focus falls to the list
            // with nothing selected. The row at the same place is the one the user was on.
            var index = list.SelectedIndex >= 0 ? list.SelectedIndex : 0;
            if (index >= list.Items.Count) return;
            FocusRow(list, list.Items[index]!, stillWanted: () => IsOnListItself(list));
        }, DispatcherPriority.Input);
    }

    private static bool IsOnListItself(ListBox list) => ReferenceEquals(Keyboard.FocusedElement, list);

    /// <summary>
    /// Puts focus on the list's selected row now, selecting the first row if none is. An empty list
    /// takes focus itself.
    /// </summary>
    public static void FocusSelectedRow(ListBox list)
    {
        if (list.Items.Count == 0) { list.Focus(); return; }
        if (list.SelectedIndex < 0) list.SelectedIndex = 0;
        if (list.SelectedItem is not { } item) return;
        // If the row has to wait for the list to make it, it is still wanted only while focus is where
        // it was or in the list: a key pressed meanwhile (Ctrl+1 then Ctrl+2) has the last word.
        var from = Keyboard.FocusedElement;
        FocusRow(list, item, stillWanted: () =>
            ReferenceEquals(Keyboard.FocusedElement, from) || list.IsKeyboardFocusWithin);
        // No row yet (the list is being rebuilt): the list itself meanwhile, so the key is not lost.
        if (!list.IsKeyboardFocusWithin) list.Focus();
    }

    /// <summary>Puts focus on the row at <paramref name="index"/>; the list itself if there is none.</summary>
    public static void FocusRow(ListBox list, int index)
    {
        if (index < 0 || index >= list.Items.Count) { list.Focus(); return; }
        FocusRow(list, list.Items[index]!);
    }

    /// <summary>
    /// Puts focus on <paramref name="item"/>'s row. The lists virtualize, so a row out of sight has no
    /// container: it is scrolled into view first, and if it still has none, focus goes to it once the
    /// list has made it. <paramref name="stillWanted"/>, when given, is asked again at that point.
    /// </summary>
    public static void FocusRow(ListBox list, object item, Func<bool>? stillWanted = null)
    {
        if (TryFocusRow(list, item)) return;
        if (!list.Items.Contains(item))
        {
            // The item has left the list. Focus on the list raises the entry redirect only if focus
            // came from outside it, and that finds the selected row or nothing, so no loop.
            if (!list.IsKeyboardFocusWithin) list.Focus();
            return;
        }

        // In the list but with no row, even after scrolling to it: the list is being rebuilt (a reload
        // replaces its items), and the row comes with the next generation of containers.
        var generator = list.ItemContainerGenerator;
        void OnStatusChanged(object? s, EventArgs e)
        {
            if (generator.Status != GeneratorStatus.ContainersGenerated) return;
            generator.StatusChanged -= OnStatusChanged;
            list.Dispatcher.InvokeAsync(() =>
            {
                if (stillWanted is not null && !stillWanted()) return;
                if (!TryFocusRow(list, item) && !list.IsKeyboardFocusWithin) list.Focus();
            }, DispatcherPriority.Input);
        }
        generator.StatusChanged += OnStatusChanged;
    }

    private static bool TryFocusRow(ListBox list, object item)
    {
        if (list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
            return row.Focus();
        if (!list.Items.Contains(item)) return false;
        list.ScrollIntoView(item);
        // ScrollIntoView only schedules the measure pass; this makes the row now.
        list.UpdateLayout();
        return list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem made && made.Focus();
    }
}
