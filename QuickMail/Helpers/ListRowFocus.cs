using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuickMail.Helpers;

/// <summary>
/// Keyboard focus in a list goes to its selected row, never to the list itself, as in a native list
/// box. One way of doing it for every list in the main window: the message list, the calendar's
/// event list and the account list (#1354), which each had a copy of their own before; and, through
/// <see cref="OpenOnRow"/>, for a window that opens on a list (#1470).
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
///
/// <para>
/// A row the list has not made yet is waited for, but only for one pass of the list making its rows,
/// at most <see cref="RowWait"/>, and only while focus is still where it was or in the list. A wait
/// with no end would pull focus back to an old row whenever the list next made rows, long after the
/// user had moved on.
/// </para>
/// </summary>
internal static class ListRowFocus
{
    /// <summary>The longest a call waits for the list to make the row it is after.</summary>
    internal static readonly TimeSpan RowWait = TimeSpan.FromSeconds(2);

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

    /// <summary>
    /// Gives a list focus, for a list whose own handler moves that on to a row at once, as the attachment lists do. True
    /// when focus is in the list. <c>Focus()</c> says no there, as the list has already passed focus on when it returns, and
    /// a caller that believed it went somewhere else instead.
    /// </summary>
    public static bool FocusInto(ListBox list)
    {
        list.Focus();
        return list.IsKeyboardFocusWithin;
    }

    private static void OnListGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not ListBox list) return;
        // Focus arriving anywhere in a list with nothing selected selects the first row, on the list
        // itself or on a row, so there is always a selection for the arrow keys to move.
        if (list.SelectedIndex < 0 && list.Items.Count > 0)
            list.SelectedIndex = 0;

        // Only focus on the list itself is moved on; focus arriving on a row stays there.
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

    // ── Rows replaced while the window is not in front (#1470) ───────────────
    // While a window has the keyboard, focus on a row that goes falls to the list, and the redirect above
    // moves it to the selected row. While another window is in front it does not: coming back, WPF finds
    // the row it would return to gone, and puts focus on the window itself. Nothing is read then, and
    // the arrow keys do nothing.

    /// <summary>
    /// Whether focus that lands on the window itself goes back to this list's selected row, when the list
    /// was the last place in the window with focus. For lists in dialogs; <see cref="OpenOnRow"/> turns
    /// it on. The main window's lists do not use it: that window places focus itself.
    /// </summary>
    public static readonly DependencyProperty ReturnFocusFromWindowProperty =
        DependencyProperty.RegisterAttached(
            "ReturnFocusFromWindow", typeof(bool), typeof(ListRowFocus),
            new PropertyMetadata(false, OnReturnFocusFromWindowChanged));

    public static bool GetReturnFocusFromWindow(DependencyObject d) =>
        (bool)d.GetValue(ReturnFocusFromWindowProperty);

    public static void SetReturnFocusFromWindow(DependencyObject d, bool value) =>
        d.SetValue(ReturnFocusFromWindowProperty, value);

    private static readonly DependencyProperty WindowFocusReturnProperty =
        DependencyProperty.RegisterAttached("WindowFocusReturn", typeof(WindowFocusReturn), typeof(ListRowFocus));

    private static void OnReturnFocusFromWindowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list) return;
        (list.GetValue(WindowFocusReturnProperty) as WindowFocusReturn)?.Detach();
        list.SetValue(WindowFocusReturnProperty, (bool)e.NewValue ? new WindowFocusReturn(list) : null);
    }

    private sealed class WindowFocusReturn
    {
        private readonly ListBox _list;
        private readonly KeyboardFocusChangedEventHandler _onWindowFocus;
        private Window? _window;
        private bool _listHadFocus;

        public WindowFocusReturn(ListBox list)
        {
            _list = list;
            _onWindowFocus = OnWindowGotKeyboardFocus;
            list.GotKeyboardFocus += OnListGotKeyboardFocus;
        }

        public void Detach()
        {
            _list.GotKeyboardFocus -= OnListGotKeyboardFocus;
            _window?.RemoveHandler(Keyboard.GotKeyboardFocusEvent, _onWindowFocus);
            _window = null;
        }

        private void OnListGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            _listHadFocus = true;
            if (_window is not null) return;
            _window = Window.GetWindow(_list);
            // Handled events too: a control that handles its own focus event still has focus.
            _window?.AddHandler(Keyboard.GotKeyboardFocusEvent, _onWindowFocus, handledEventsToo: true);
        }

        private void OnWindowGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (ReferenceEquals(e.NewFocus, _window))
            {
                // Input priority, as the redirect: if the user or the window's own code has put focus
                // somewhere by then, that has the last word.
                if (_listHadFocus)
                    _list.Dispatcher.InvokeAsync(() =>
                    {
                        if (_listHadFocus && _list.IsVisible && ReferenceEquals(Keyboard.FocusedElement, _window))
                            FocusSelectedRow(_list);
                    }, DispatcherPriority.Input);
                return;
            }
            // A menu open over the window is not a move: focus comes back from it.
            if (e.NewFocus is Visual focused && _window?.IsAncestorOf(focused) == false) return;
            if (!_list.IsKeyboardFocusWithin) _listHadFocus = false;
        }
    }

    private static bool IsOnListItself(ListBox list) => ReferenceEquals(Keyboard.FocusedElement, list);

    /// <summary>
    /// While focus is still where it is now, or has gone into the list: a key pressed meanwhile
    /// (Ctrl+1 then Ctrl+2), a box opened or a click elsewhere has the last word.
    /// </summary>
    private static Func<bool> WhileFocusStays(ListBox list)
    {
        var from = Keyboard.FocusedElement;
        return () => ReferenceEquals(Keyboard.FocusedElement, from) || list.IsKeyboardFocusWithin;
    }

    /// <summary>
    /// Puts focus on the list's selected row now, selecting the first row if none is. An empty list
    /// takes focus itself.
    /// </summary>
    public static void FocusSelectedRow(ListBox list) => FocusSelectedRow(list, WhileFocusStays(list), waitEnded: null);

    /// <summary>
    /// <see cref="FocusSelectedRow(ListBox)"/> for a caller that decides whether the row is still wanted, and has to know
    /// when focus has settled.
    /// </summary>
    /// <param name="waitEnded">Called once, on a later turn, when the wait for a row has ended, with focus on it or not.</param>
    /// <returns>True when the row is waited for, with focus on the list itself meanwhile.</returns>
    internal static bool FocusSelectedRow(ListBox list, Func<bool> stillWanted, Action? waitEnded)
    {
        if (list.Items.Count == 0) { list.Focus(); return false; }
        if (list.SelectedIndex < 0) list.SelectedIndex = 0;
        if (list.SelectedItem is not { } item) return false;
        var waits = FocusRow(list, item, stillWanted, waitEnded);
        // No row yet (the list is being rebuilt): the list itself meanwhile, so the key is not lost.
        if (!list.IsKeyboardFocusWithin) list.Focus();
        return waits;
    }

    /// <summary>
    /// The rule for a window that opens on a list (#1470): focus starts on the selected row, or on the
    /// first row, selected, when nothing is. A row with focus but no selection is not enough: in a list
    /// of one, Up and Down then do nothing, and the window's commands have nothing to act on. An empty
    /// list takes focus itself. From then on <see cref="FocusSelectedRowOnEntryProperty"/> is on, so
    /// focus that comes back to the list, or falls to it when a row goes, lands on a row too; and so is
    /// <see cref="ReturnFocusFromWindowProperty"/>, for rows replaced while another window is in front.
    ///
    /// <para>
    /// Call it once the list has its rows: on Loaded, or after the load that fills it. Focus that has
    /// already gone somewhere else in the window (the user pressed Tab while it loaded) stays there.
    /// </para>
    /// </summary>
    public static void OpenOnRow(ListBox list)
    {
        SetFocusSelectedRowOnEntry(list, true);
        SetReturnFocusFromWindow(list, true);
        if (HasLeftTheStart(list)) return;
        if (list.Items.Count == 0) { list.Focus(); return; }
        if (list.SelectedIndex < 0) list.SelectedIndex = 0;

        var index = list.SelectedIndex >= 0 ? list.SelectedIndex : 0;
        list.ScrollIntoView(list.Items[index]);
        list.UpdateLayout();
        // Focus()'s result is not checked. Before the window is active it sets only the window's own
        // focused element, which gets the keyboard on activation, and returns false; falling back to
        // the list then would put focus on the list after all.
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem row) row.Focus();
        else list.Focus();
    }

    /// <summary>
    /// Whether focus is anywhere in the window but on the window itself or on the list itself. Asks the
    /// window's own focused element as well as the keyboard's, for a window that is not active yet.
    /// </summary>
    private static bool HasLeftTheStart(ListBox list)
    {
        if (Window.GetWindow(list) is not { } window) return false;
        bool AtStart(IInputElement? focused) =>
            focused is null || ReferenceEquals(focused, window) || ReferenceEquals(focused, list);
        return !AtStart(FocusManager.GetFocusedElement(window))
               || (window.IsKeyboardFocusWithin && !AtStart(Keyboard.FocusedElement));
    }

    /// <summary>Puts focus on the row at <paramref name="index"/>; the list itself if there is none.</summary>
    public static void FocusRow(ListBox list, int index)
    {
        if (index < 0 || index >= list.Items.Count) { list.Focus(); return; }
        FocusRow(list, list.Items[index]!, WhileFocusStays(list));
    }

    /// <summary>Puts focus on <paramref name="item"/>'s row, while focus stays where it is now.</summary>
    public static void FocusRow(ListBox list, object item) => FocusRow(list, item, WhileFocusStays(list));

    /// <summary>
    /// Puts focus on <paramref name="item"/>'s row. The lists virtualize, so a row out of sight has no
    /// container: it is scrolled into view first, and if it still has none, focus goes to it when the
    /// list next makes its rows, if that pass makes it, <paramref name="stillWanted"/> still says so
    /// then, and it all comes within <see cref="RowWait"/>. If the item has left the list by then, focus
    /// goes to the list, as it does when the item is gone at the call. A row that exists but will not
    /// take focus (the window is behind a modal box, say) is not waited for.
    /// </summary>
    /// <param name="waitEnded">Called once when a wait for the row has ended, whatever came of it.</param>
    /// <returns>True when the row is waited for.</returns>
    internal static bool FocusRow(ListBox list, object item, Func<bool> stillWanted, Action? waitEnded = null)
    {
        if (list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
        {
            row.Focus();
            return false;
        }
        if (!list.Items.Contains(item))
        {
            // The item has left the list. Focus on the list raises the entry redirect only if focus
            // came from outside it, and that finds the selected row or nothing, so no loop.
            if (!list.IsKeyboardFocusWithin) list.Focus();
            return false;
        }

        list.ScrollIntoView(item);
        // ScrollIntoView only schedules the measure pass; this makes the row now.
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem made)
        {
            made.Focus();
            return false;
        }

        // In the list but with no row, even after scrolling to it: the list is being rebuilt (a reload
        // replaces its items), or is not on screen. Wait for its next pass only.
        WaitForOnePass(list, item, stillWanted, waitEnded);
        return true;
    }

    private static void WaitForOnePass(ListBox list, object item, Func<bool> stillWanted, Action? waitEnded)
    {
        var generator = list.ItemContainerGenerator;
        // The timer drops the subscription, but a busy UI thread can run its tick late, or run a pass
        // and its queued focus after the deadline. The clock is what decides.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool InTime() => clock.Elapsed < RowWait;
        var timer = new DispatcherTimer(DispatcherPriority.Background, list.Dispatcher) { Interval = RowWait };

        void Stop()
        {
            generator.StatusChanged -= OnStatusChanged;
            timer.Stop();
            timer.Tick -= OnTick;
        }

        void OnTick(object? s, EventArgs e)
        {
            Stop();
            waitEnded?.Invoke();
        }

        // Always queued to its end: a pass runs in the middle of the list's layout.
        void OnStatusChanged(object? s, EventArgs e)
        {
            var goesOn = InTime() && stillWanted();
            if (goesOn && generator.Status != GeneratorStatus.ContainersGenerated) return;
            Stop();
            list.Dispatcher.InvokeAsync(() =>
            {
                if (goesOn && InTime() && stillWanted()) TakeTheRow();
                waitEnded?.Invoke();
            }, DispatcherPriority.Input);
        }

        void TakeTheRow()
        {
            if (generator.ContainerFromItem(item) is ListBoxItem late) late.Focus();
            // The item left the list while it was rebuilt (a reload replaced it): the list itself, as the
            // synchronous path does, so focus is not left where the user was not. Still listed, but with no
            // row made by this pass: the wait ends, and focus stays.
            else if (!list.Items.Contains(item) && !list.IsKeyboardFocusWithin) list.Focus();
        }

        generator.StatusChanged += OnStatusChanged;
        timer.Tick += OnTick;
        timer.Start();
    }
}
