using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>
/// Keeps a menu opened from the keyboard on the item the keyboard chose. A mouse pointer that is
/// resting where the menu opens, and has not moved, does not take the selection away (issue #1121).
///
/// <para>
/// Alt+H opened Help on its first item and then, about 170 ms later, moved focus to whichever item
/// had opened under the pointer: About QuickMail, Grant Admin Consent or Keyboard Tutorial,
/// depending on where the window was. Recorded in the test VM, the pointer had not moved at all.
/// The second move came from WPF itself: whenever layout changes, the input manager re-hit-tests
/// the pointer where it rests (<c>InputManager.HitTestInvalidatedAsyncCallback</c> calling
/// <c>MouseDevice.Synchronize</c>), finds a menu item under it, and raises <c>MouseEnter</c> on it.
/// A <see cref="MenuItem"/> treats that as the user pointing at it and focuses it. WPF does try to
/// ignore the pointer while a menu opens, but only until the dispatcher's next Background pass,
/// and on a menu's first opening its layout settles after that. Whether it happened depended on
/// where the window sat relative to the pointer, which is why one copy showed it and another did
/// not. The same thing moved focus from Reply to Forward in a keyboard-opened context menu (#864).
/// </para>
///
/// <para>
/// Windows' own menus ignore the pointer until it moves, and so does this. When a menu is opened
/// from the keyboard, the pointer's screen position is noted. While that menu stays open,
/// <c>MouseEnter</c> and <c>MouseMove</c> on a menu item are marked handled — so the item's own
/// handler never runs — for as long as the pointer is still exactly there. The first event with
/// the pointer anywhere else ends it, and from then on the mouse works as it always has. If the
/// pointer then moves within the item it was resting on, which WPF would not report as an enter,
/// that item is given the <c>MouseEnter</c> it missed.
/// </para>
///
/// <para>
/// Menus opened with the mouse are not affected. Nothing is announced: the platform reports the
/// focused item.
/// </para>
/// </summary>
public static class MenuPointerGuard
{
    private static bool _installed;

    /// <summary>Where the pointer was when the open menu was opened from the keyboard; null when no guard is in effect.</summary>
    [ThreadStatic] private static Point? _anchor;

    /// <summary>The top of the open menu the anchor belongs to: a <see cref="Menu"/> or a <see cref="ContextMenu"/>.</summary>
    [ThreadStatic] private static WeakReference<ItemsControl>? _anchorRoot;

    /// <summary>The item whose <c>MouseEnter</c> was last held back, so it can have it once the pointer moves.</summary>
    [ThreadStatic] private static WeakReference<MenuItem>? _heldBack;

    /// <summary>
    /// Whether the menu now opening was opened from the keyboard. Tests pin it, since only real
    /// keystrokes set the input manager's most recent device; nothing in the app assigns it.
    /// </summary>
    internal static Func<bool> OpenedFromKeyboard { get; set; } =
        () => InputManager.Current.MostRecentInputDevice is KeyboardDevice;

    /// <summary>The pointer's position on the screen, in physical pixels. Tests pin it; nothing in the app assigns it.</summary>
    internal static Func<Point> PointerPosition { get; set; } = ReadPointer;

    /// <summary>
    /// Registers the behaviour for every menu in the process. Called once from application startup,
    /// as a class handler so no menu can be left out. Idempotent, so tests can call it too.
    /// </summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent,
            new RoutedEventHandler(OnSubmenuOpened));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
            new RoutedEventHandler(OnContextMenuOpened));
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuClosedEvent,
            new RoutedEventHandler(OnMenuClosed));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent,
            new RoutedEventHandler(OnMenuClosed));

        // Class handlers on MenuItem run before UIElement's own, which is what calls
        // MenuItem.OnMouseEnter and OnMouseMove; marked handled here, those never run.
        EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.MouseEnterEvent,
            new MouseEventHandler(OnMouseEnter));
        EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.MouseMoveEvent,
            new MouseEventHandler(OnMouseMove));
    }

    /// <summary>Set by <see cref="TreatNextOpenAsKeyboard"/>; used up by the next menu that opens.</summary>
    [ThreadStatic] private static bool _nextOpenFromKeyboard;

    /// <summary>
    /// The next menu to open counts as opened from the keyboard, whatever the input manager says.
    /// For callers that open a menu from a key WPF itself never saw (Alt or Shift+F10 pressed inside
    /// a message body), where the most recent input device may still be the mouse. Call it just
    /// before opening; if nothing opens, it lapses once the dispatcher is idle.
    /// </summary>
    internal static void TreatNextOpenAsKeyboard()
    {
        _nextOpenFromKeyboard = true;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(() => _nextOpenFromKeyboard = false));
    }

    private static bool TakeOpenedFromKeyboard()
    {
        var fromKeyboard = _nextOpenFromKeyboard || OpenedFromKeyboard();
        _nextOpenFromKeyboard = false;
        return fromKeyboard;
    }

    /// <summary>Notes where the pointer is now, for the menu that <paramref name="opened"/> belongs to.</summary>
    private static void Anchor(FrameworkElement opened)
    {
        var root = RootOf(opened);
        if (root is null) return;
        var here = PointerPosition();
        // Re-anchoring the same open menu with the pointer unmoved (Right into a submenu, Left/Right
        // to the next menu) keeps the item still owed its MouseEnter.
        if (!(IsAnchoredTo(opened) && _anchor == here)) _heldBack = null;
        _anchor = here;
        _anchorRoot = new WeakReference<ItemsControl>(root);
    }

    private static void OnSubmenuOpened(object sender, RoutedEventArgs e)
    {
        // The event bubbles through every enclosing MenuItem; act once, for the one that opened.
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not MenuItem opened) return;
        if (TakeOpenedFromKeyboard()) Anchor(opened);
        else if (IsAnchoredTo(opened)) Release();   // opened with the mouse: the mouse is in charge
    }

    private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not ContextMenu menu) return;
        if (TakeOpenedFromKeyboard()) Anchor(menu);
        else if (IsAnchoredTo(menu)) Release();
    }

    /// <summary>
    /// The anchored menu closing ends the guard, so a later open of the same menu with the mouse,
    /// the pointer still where it was, does not find it in effect.
    /// </summary>
    private static void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not FrameworkElement closed) return;
        if (TryGetAnchorRoot(out var root) && ReferenceEquals(root, RootOf(closed)) && !IsOpen(root))
            Release();
    }

    private static bool IsAnchoredTo(FrameworkElement element) =>
        TryGetAnchorRoot(out var root) && ReferenceEquals(root, RootOf(element));

    /// <summary>
    /// The anchored menu, if it is still alive and belongs to this thread. A menu on another UI
    /// thread (each window thread has its own dispatcher) cannot be asked whether it is open from
    /// here, and its anchor is not this thread's business: it is dropped.
    /// </summary>
    private static bool TryGetAnchorRoot(out ItemsControl root)
    {
        if (_anchorRoot is not null && _anchorRoot.TryGetTarget(out var r) && r.CheckAccess())
        {
            root = r;
            return true;
        }
        if (_anchorRoot is not null) Release();
        root = null!;
        return false;
    }

    private static void Release()
    {
        _anchor = null;
        _anchorRoot = null;
        _heldBack = null;
    }

    private static void OnMouseEnter(object sender, MouseEventArgs e)
    {
        if (e.Handled || sender is not MenuItem item) return;
        if (!PointerHasNotMoved())
        {
            // A real enter, here or anywhere: nothing is owed any more.
            _heldBack = null;
            return;
        }
        _heldBack = new WeakReference<MenuItem>(item);
        e.Handled = true;
    }

    private static void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.Handled || sender is not MenuItem item) return;
        var held = _heldBack is not null && _heldBack.TryGetTarget(out var h) && ReferenceEquals(h, item);
        if (PointerHasNotMoved())
        {
            e.Handled = true;
            return;
        }
        // The pointer has moved. If it moved inside the item whose MouseEnter was held back, WPF will
        // not raise another enter for an item the pointer is already over, so give it the one it
        // missed. Moving anywhere else, the pointer gets real enters from here on.
        if (_heldBack is null) return;
        _heldBack = null;
        if (held)
            item.RaiseEvent(new MouseEventArgs(e.MouseDevice, e.Timestamp) { RoutedEvent = Mouse.MouseEnterEvent });
    }

    /// <summary>
    /// True while a keyboard-opened menu is open and the pointer is still where it was when the menu
    /// opened. Ends the guard the moment either stops being true.
    /// </summary>
    private static bool PointerHasNotMoved()
    {
        if (_anchor is not { } anchor) return false;
        if (!TryGetAnchorRoot(out var root) || !IsOpen(root) || PointerPosition() != anchor)
        {
            _anchor = null;
            _anchorRoot = null;   // _heldBack stays: OnMouseMove still owes that item its MouseEnter
            return false;
        }
        return true;
    }

    /// <summary>The menu bar or context menu an item ultimately belongs to.</summary>
    private static ItemsControl? RootOf(FrameworkElement element)
    {
        ItemsControl? current = element as ItemsControl;
        for (var steps = 0; current is MenuItem && steps < 100; steps++)
        {
            var parent = ItemsControl.ItemsControlFromItemContainer(current);
            if (parent is null) break;
            current = parent;
        }
        return current is MenuBase ? current : null;
    }

    private static bool IsOpen(ItemsControl root)
    {
        if (root is ContextMenu context) return context.IsOpen;
        for (var i = 0; i < root.Items.Count; i++)
            if (root.ItemContainerGenerator.ContainerFromIndex(i) is MenuItem { IsSubmenuOpen: true })
                return true;
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    private static Point ReadPointer() =>
        GetCursorPos(out var p) ? new Point(p.X, p.Y) : new Point(double.NaN, double.NaN);
}
