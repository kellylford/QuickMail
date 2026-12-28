using System;
using System.Collections.Generic;
using System.Windows;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickMail.Helpers;

/// <summary>
/// Attached behaviour that makes a radio-button group follow the platform convention: arrowing
/// between the buttons moves focus <em>and</em> checks the button focus lands on. WPF's
/// <c>DirectionalNavigation</c> only moves focus — the user has to press Space to actually choose
/// the option, which is not how radio groups behave anywhere else on Windows (issue #441).
///
/// <para>
/// Apply it to the container that holds one group:
/// <code>
/// &lt;StackPanel KeyboardNavigation.TabNavigation="Once"
///             KeyboardNavigation.DirectionalNavigation="Cycle"
///             helpers:RadioGroupNavigation.SelectionFollowsFocus="True"&gt;
/// </code>
/// </para>
///
/// <para>
/// Only arrow keys select. Focus entering the group by Tab, Shift+Tab, Ctrl+Tab to its tab page or
/// the access key of its group box lands on the button that is already checked without changing
/// it, so tabbing through a settings page never silently rewrites a setting; see
/// <see cref="SyncEntry"/>. A button's own access key focuses and chooses that button.
/// </para>
///
/// <para>
/// Do <b>not</b> apply this to a group whose buttons act through a <c>Command</c>.
/// <c>ButtonBase</c> invokes the command from <c>OnClick()</c>, which Space, Enter and the mouse
/// raise but a programmatic <c>IsChecked = true</c> does not — so arrowing there would show the
/// option as chosen while the command that applies it never ran. Quietly doing nothing is worse
/// than not selecting. Bind <c>IsChecked</c> to the view model instead, so checking the button is
/// what applies the choice: the Flag Manager's color buttons did exactly this to get arrow
/// selection (issue #1080).
/// </para>
/// </summary>
public static class RadioGroupNavigation
{
    public static readonly DependencyProperty SelectionFollowsFocusProperty =
        DependencyProperty.RegisterAttached(
            "SelectionFollowsFocus", typeof(bool), typeof(RadioGroupNavigation),
            new PropertyMetadata(false, OnSelectionFollowsFocusChanged));

    public static void SetSelectionFollowsFocus(DependencyObject element, bool value)
        => element.SetValue(SelectionFollowsFocusProperty, value);

    public static bool GetSelectionFollowsFocus(DependencyObject element)
        => (bool)element.GetValue(SelectionFollowsFocusProperty);

    // Marks a container whose ControlTabNavigation this behaviour set, so turning the behaviour off
    // takes back only what it set.
    private static readonly DependencyProperty SetsControlTabNavigationProperty =
        DependencyProperty.RegisterAttached(
            "SetsControlTabNavigation", typeof(bool), typeof(RadioGroupNavigation), new PropertyMetadata(false));

    private static void OnSelectionFollowsFocusChanged(
        DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement container) return;

        container.PreviewKeyDown -= OnContainerPreviewKeyDown;
        container.RemoveHandler(ToggleButton.CheckedEvent, CheckedHandler);
        container.IsEnabledChanged -= OnContainerIsEnabledChanged;
        container.RemoveHandler(Keyboard.LostKeyboardFocusEvent, LostFocusHandler);
        container.Loaded -= OnContainerLoaded;
        WatchButtons(container, watch: false);
        if (e.NewValue is true)
        {
            container.PreviewKeyDown += OnContainerPreviewKeyDown;
            container.AddHandler(ToggleButton.CheckedEvent, CheckedHandler);
            container.IsEnabledChanged += OnContainerIsEnabledChanged;
            container.AddHandler(Keyboard.LostKeyboardFocusEvent, LostFocusHandler, handledEventsToo: true);
            container.Loaded += OnContainerLoaded;
            WatchButtons(container, watch: true);

            // One stop for Ctrl+Tab traversal too, as TabNavigation="Once" makes it one for Tab.
            // WPF reads ControlTabNavigation instead of TabNavigation for any traversal made while
            // Ctrl is held, and TabControl's Ctrl+Tab moves focus into the new page with
            // MoveFocus(First) while Ctrl is still down; with ControlTabNavigation left at Continue
            // that walked into the group at its first button (issue #1531). A group that sets its own
            // value keeps it.
            if (container.ReadLocalValue(KeyboardNavigation.ControlTabNavigationProperty) == DependencyProperty.UnsetValue)
            {
                KeyboardNavigation.SetControlTabNavigation(container, KeyboardNavigationMode.Once);
                container.SetValue(SetsControlTabNavigationProperty, true);
            }
            SyncEntry(container);
        }
        else if ((bool)container.GetValue(SetsControlTabNavigationProperty))
        {
            container.ClearValue(KeyboardNavigation.ControlTabNavigationProperty);
            container.ClearValue(SetsControlTabNavigationProperty);
        }
    }

    /// <summary>
    /// Keeps where Tab, Shift+Tab, Ctrl+Tab and the group box's access key enter the group on its
    /// checked button, as in a native radio group (issue #1531). Every hook below calls this one
    /// method.
    ///
    /// <para>
    /// A <c>TabNavigation="Once"</c> container is entered at the element WPF remembers for it, which
    /// is whichever button last had focus inside it, and WPF remembers one entry for Tab and another
    /// for traversal made while Ctrl is held. That is the checked button while arrowing (arrows check
    /// what they focus), but not after the choice changes some other way: through a binding, as when
    /// the Flag Manager selects another flag and its color is checked (#1080); while the group or a
    /// button is disabled (Row Fields, the Flag Manager, Advanced Search's "Current folder"); or when
    /// focus rests on an unchecked button without choosing it, as a screen reader's UI Automation
    /// SetFocus or a mouse press dragged off a button does. Measured with real keys in Settings
    /// before this: Ctrl+Tab to the Windowing tab put focus on "Reading pane, not checked" while
    /// Window was the saved choice, Tab came back there afterwards, and one Down Arrow silently
    /// changed the choice.
    /// </para>
    ///
    /// <para>
    /// With nothing checked, the entry stays where WPF put it. A disabled or collapsed checked button
    /// is no place to enter, so it is skipped, except where <paramref name="buttonsMayLagEnabled"/>
    /// says the group itself was just enabled: WPF raises that before it passes IsEnabled on to the
    /// buttons, so they still read as disabled.
    /// </para>
    /// </summary>
    private static void SyncEntry(DependencyObject container, bool buttonsMayLagEnabled = false)
    {
        var buttons = new List<RadioButton>();
        CollectRadioButtons(container, groupName: null, buttons, enabledOnly: !buttonsMayLagEnabled);
        var checkedButton = buttons.Find(rb => rb.IsChecked == true);
        if (checkedButton is not null) RememberAsTabEntry(container, checkedButton);
    }

    private static void OnContainerLoaded(object sender, RoutedEventArgs e)
    {
        // The buttons exist by now (the behaviour is set before XAML adds them), and a choice made
        // before the group was in the tree raised Checked before anything listened.
        if (sender is not DependencyObject container) return;
        WatchButtons(container, watch: false);
        WatchButtons(container, watch: true);
        SyncEntry(container);
    }

    private static void WatchButtons(DependencyObject container, bool watch)
    {
        var buttons = new List<RadioButton>();
        CollectRadioButtons(container, groupName: null, buttons, enabledOnly: false);
        foreach (var rb in buttons)
        {
            rb.IsEnabledChanged -= OnButtonIsEnabledChanged;
            if (watch) rb.IsEnabledChanged += OnButtonIsEnabledChanged;
        }
    }

    private static void OnContainerIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is DependencyObject container)
            SyncEntry(container, buttonsMayLagEnabled: true);
    }

    private static void OnButtonIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // A single button enabled on its own binding, such as Advanced Search's "Current folder".
        if (e.NewValue is not true || sender is not DependencyObject button) return;
        for (var node = ParentOf(button); node is not null; node = ParentOf(node))
        {
            if (GetSelectionFollowsFocus(node)) { SyncEntry(node); return; }
        }
    }

    private static readonly KeyboardFocusChangedEventHandler LostFocusHandler = OnContainerLostKeyboardFocus;

    private static void OnContainerLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Only focus leaving the group; WPF's own update of the entry, which runs after this, writes
        // to the group the new focus is in, never to this one.
        if (sender is not DependencyObject container || e.OldFocus is not RadioButton) return;
        if (e.NewFocus is DependencyObject now && IsInside(container, now)) return;   // still in the group
        SyncEntry(container);
    }

    // Up the logical tree, like the rest of this class (it exists before the group is rendered),
    // and the visual tree where an element has no logical parent, such as a template part.
    private static bool IsInside(DependencyObject container, DependencyObject element)
    {
        for (DependencyObject? node = element; node is not null; node = ParentOf(node))
        {
            if (ReferenceEquals(node, container)) return true;
        }
        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject node) =>
        LogicalTreeHelper.GetParent(node) ?? (node is Visual visual ? VisualTreeHelper.GetParent(visual) : null);

    private static readonly RoutedEventHandler CheckedHandler = OnContainerChecked;

    private static void OnContainerChecked(object sender, RoutedEventArgs e)
    {
        if (sender is DependencyObject container) SyncEntry(container);
    }

    // WPF records where a TabNavigation="Once" container is entered with an internal
    // KeyboardNavigation.SetTabOnceActiveElement, and has no public way to set it. Calling it is
    // what WPF itself does when focus moves inside the container. If a WPF update ever removes
    // it, Tab simply falls back to WPF's own choice, and
    // FlagManagerColorRadioTests.TabEntryAccessors_StillExistInWpf fails so we know.
    internal static readonly MethodInfo? SetTabOnceActiveElementMethod =
        typeof(KeyboardNavigation).GetMethod(
            "SetTabOnceActiveElement", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(DependencyObject), typeof(DependencyObject)]);

    internal static readonly MethodInfo? GetTabOnceActiveElementMethod =
        typeof(KeyboardNavigation).GetMethod(
            "GetTabOnceActiveElement", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(DependencyObject)]);

    // The same for traversal made while Ctrl is held (Ctrl+Tab to a group's tab page), which WPF
    // records separately; see OnSelectionFollowsFocusChanged.
    internal static readonly MethodInfo? SetControlTabOnceActiveElementMethod =
        typeof(KeyboardNavigation).GetMethod(
            "SetControlTabOnceActiveElement", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(DependencyObject), typeof(DependencyObject)]);

    internal static readonly MethodInfo? GetControlTabOnceActiveElementMethod =
        typeof(KeyboardNavigation).GetMethod(
            "GetControlTabOnceActiveElement", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(DependencyObject)]);

    internal static void RememberAsTabEntry(DependencyObject container, DependencyObject element)
    {
        SetTabOnceActiveElementMethod?.Invoke(null, [container, element]);
        SetControlTabOnceActiveElementMethod?.Invoke(null, [container, element]);
    }

    /// <summary>
    /// Reads the modifier state for a key event. Shipped behaviour asks the event's own keyboard
    /// device — which is <c>Keyboard.PrimaryDevice</c>, so it reports whatever is <em>physically
    /// held right now</em>, not what produced this event.
    ///
    /// That is correct in the app and unusable in a test. A synthesized <c>KeyEventArgs</c> cannot
    /// carry modifier state of its own, so a test that raises one is at the mercy of the machine:
    /// hold Shift or Ctrl anywhere while the suite runs and this returns early, the key does
    /// nothing, and the test fails looking like a navigation regression rather than like someone
    /// touching the keyboard. That is what made these suites fail about one full run in three,
    /// always by exactly one swallowed press. Tests pin it — and pin it to a modifier too, which
    /// finally covers the early return below. Nothing in the app assigns it.
    /// </summary>
    internal static Func<KeyEventArgs, ModifierKeys> ModifiersOf { get; set; } =
        e => e.KeyboardDevice.Modifiers;

    private static void OnContainerPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Any modifier means the key is not ours. Read through ModifiersOf so a test can pin it;
        // see the note there. (The comment this replaced claimed the event carried its own device
        // state, distinct from the global Keyboard.Modifiers. It does not: e.KeyboardDevice IS
        // Keyboard.PrimaryDevice, so this always read whatever was physically held at that instant.)
        if (e.Handled || ModifiersOf(e) != ModifierKeys.None) return;

        var forward = e.Key is Key.Down or Key.Right;
        if (!forward && e.Key is not (Key.Up or Key.Left)) return;

        // Only act on a real radio button inside this container; leave arrow keys alone when
        // focus is in a text box, combo box or list that happens to sit in the same panel.
        // For a keyboard event OriginalSource is the focused element; Keyboard.FocusedElement
        // is the fallback for synthesized events that carry a different source.
        var current = e.OriginalSource as RadioButton ?? Keyboard.FocusedElement as RadioButton;
        if (current is null) return;
        if (sender is not DependencyObject container) return;

        var group = new List<RadioButton>();
        CollectRadioButtons(container, current.GroupName, group);

        var index = group.IndexOf(current);
        if (index < 0 || group.Count < 2) return;

        var next = group[(index + (forward ? 1 : -1) + group.Count) % group.Count];

        // Check first, then focus, so the focus event that follows describes a button that is
        // already selected rather than one about to be. Nothing announces here: selecting and
        // focusing is the whole job, and what the user hears is theirs to configure.
        next.IsChecked = true;
        next.Focus();

        e.Handled = true;
    }

    // Walks the logical tree, not the visual tree: logical children exist as soon as the XAML is
    // parsed, while visual children of a templated control only appear once it has been rendered.
    private static void CollectRadioButtons(
        DependencyObject parent, string? groupName, List<RadioButton> found, bool enabledOnly = true)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is RadioButton rb)
            {
                // Visibility rather than IsVisible: IsVisible is false for anything not yet
                // rendered, which would make the group empty in a window that has not been shown.
                if ((groupName is null || rb.GroupName == groupName) && (rb.IsEnabled || !enabledOnly) && rb.Visibility == Visibility.Visible)
                    found.Add(rb);
                continue;   // a radio button never nests another one
            }
            if (child is DependencyObject node)
                CollectRadioButtons(node, groupName, found, enabledOnly);
        }
    }
}
