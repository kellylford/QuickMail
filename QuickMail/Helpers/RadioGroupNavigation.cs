using System;
using System.Collections.Generic;
using System.Windows;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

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
/// Only arrow keys select. Tab still parks on whichever button is already checked without
/// changing it, so tabbing through a settings page never silently rewrites a setting. That holds
/// even when the checked button changed through a binding rather than the keyboard; see
/// <see cref="OnContainerChecked"/>.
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

    private static void OnSelectionFollowsFocusChanged(
        DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement container) return;

        container.PreviewKeyDown -= OnContainerPreviewKeyDown;
        container.RemoveHandler(ToggleButton.CheckedEvent, CheckedHandler);
        container.RemoveHandler(FrameworkElement.LoadedEvent, LoadedHandler);
        if (e.NewValue is true)
        {
            container.PreviewKeyDown += OnContainerPreviewKeyDown;
            container.AddHandler(ToggleButton.CheckedEvent, CheckedHandler);
            container.AddHandler(FrameworkElement.LoadedEvent, LoadedHandler);
        }
    }

    private static readonly RoutedEventHandler LoadedHandler = OnContainerLoaded;

    /// <summary>
    /// Records the button that is already checked when the group comes on screen, so focus entering
    /// the group (Tab, Shift+Tab, or the access key of the group box around it) lands on it rather
    /// than on the first button (issue #1531). <see cref="OnContainerChecked"/> alone only sees a
    /// button checked after the handler was attached and while the group was in a tree that kept the
    /// record; the state a window opens with was never recorded, so a saved choice was entered at the
    /// first button, and one Down Arrow there silently changed it.
    ///
    /// Loaded, rather than once when the property is set: when the property is set the group has no
    /// buttons yet (XAML sets a container's attributes before adding its children), and Loaded is
    /// raised again each time the group is reconnected, such as when its tab is selected again.
    /// The routed event is handled only when it is the container's own (Loaded is raised on every
    /// element of a newly loaded tree, but it does not bubble, so OriginalSource is the container).
    /// </summary>
    private static void OnContainerLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is DependencyObject container && ReferenceEquals(e.OriginalSource, sender))
            RememberCheckedAsTabEntry(container);
    }

    /// <summary>
    /// Points the group's Tab entry at its checked button. With nothing checked the entry is left
    /// alone, so focus goes where WPF would send it: the first button, or the one last focused.
    /// </summary>
    internal static void RememberCheckedAsTabEntry(DependencyObject container)
    {
        var checkedButton = FindCheckedButton(container);
        if (checkedButton is not null)
            RememberAsTabEntry(container, checkedButton);
    }

    private static RadioButton? FindCheckedButton(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is RadioButton rb)
            {
                // Same test as the arrow walk: a disabled or collapsed button cannot take focus.
                if (rb.IsChecked == true && rb.IsEnabled && rb.Visibility == Visibility.Visible)
                    return rb;
                continue;
            }
            if (child is DependencyObject node && FindCheckedButton(node) is { } found)
                return found;
        }
        return null;
    }

    private static readonly RoutedEventHandler CheckedHandler = OnContainerChecked;

    /// <summary>
    /// Keeps Tab arriving at the checked button. A group container is
    /// <c>TabNavigation="Once"</c>, and WPF enters such a container at the element that last had
    /// focus inside it, not at the checked button. Those are the same while arrowing (arrows check
    /// what they focus), but not when the checked button changes some other way — through a
    /// binding, as when the Flag Manager selects another flag and its color is checked (issue
    /// #1080). Then Tab would land on the old color while another one was checked.
    /// </summary>
    private static void OnContainerChecked(object sender, RoutedEventArgs e)
    {
        // A disabled button cannot take focus, so it is no place for Tab to arrive.
        if (sender is DependencyObject container && e.OriginalSource is RadioButton { IsEnabled: true } rb)
            RememberAsTabEntry(container, rb);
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

    internal static void RememberAsTabEntry(DependencyObject container, DependencyObject element)
        => SetTabOnceActiveElementMethod?.Invoke(null, [container, element]);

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
    private static void CollectRadioButtons(DependencyObject parent, string groupName, List<RadioButton> found)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is RadioButton rb)
            {
                // Visibility rather than IsVisible: IsVisible is false for anything not yet
                // rendered, which would make the group empty in a window that has not been shown.
                if (rb.GroupName == groupName && rb.IsEnabled && rb.Visibility == Visibility.Visible)
                    found.Add(rb);
                continue;   // a radio button never nests another one
            }
            if (child is DependencyObject node)
                CollectRadioButtons(node, groupName, found);
        }
    }
}
