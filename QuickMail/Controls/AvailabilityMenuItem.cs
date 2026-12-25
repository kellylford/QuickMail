using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace QuickMail.Controls;

/// <summary>
/// A menu item that can be unavailable the way a native Windows menu's can (#1478): the arrow keys still
/// reach it, it is dimmed, UI Automation and MSAA report it as unavailable, and choosing it by Enter, a
/// mouse click or its access key does nothing and leaves the menu open.
///
/// <para>WPF's own <see cref="UIElement.IsEnabled"/> can't do that. A disabled element can't take keyboard
/// focus, so the arrow keys skip it. An enabled one that is only drawn dimmed is reported as available.
/// So this item stays enabled and <see cref="IsUnavailable"/> carries the state: the automation peer
/// reports it, and the shared menu style dims it.</para>
///
/// <para>A bound <see cref="MenuItem.Command"/> that can't run no longer disables the item, for the same
/// reason. Whoever sets <see cref="IsUnavailable"/> has to count that in, as
/// <see cref="ViewModels.MessageMenuState"/> does.</para>
///
/// <para>Only an item that is chosen is covered. One with a submenu opens it without coming through
/// <see cref="OnClick"/>, so an unavailable one would still open.</para>
/// </summary>
public class AvailabilityMenuItem : MenuItem
{
    public static readonly DependencyProperty IsUnavailableProperty = DependencyProperty.Register(
        nameof(IsUnavailable), typeof(bool), typeof(AvailabilityMenuItem),
        new FrameworkPropertyMetadata(false, OnIsUnavailableChanged));

    public AvailabilityMenuItem() =>
        // WPF looks up an implicit style by exact type, so MenuItem's does not reach a subclass. A resource
        // reference, not a lookup: the style is swapped when a contrast theme goes on or off.
        SetResourceReference(StyleProperty, typeof(MenuItem));

    /// <summary>True when choosing the item would do nothing now.</summary>
    public bool IsUnavailable
    {
        get => (bool)GetValue(IsUnavailableProperty);
        set => SetValue(IsUnavailableProperty, value);
    }

    /// <summary>MenuItem's version turns false when its command can't run, which would take it out of the
    /// arrow keys' reach.</summary>
    protected override bool IsEnabledCore => true;

    /// <summary>Enter, the mouse and the access key all come through here. The base raises Click, runs the
    /// command, flips a checkable item's check and closes the menu; none of that happens.</summary>
    protected override void OnClick()
    {
        if (!IsUnavailable) base.OnClick();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    // As WPF does itself when IsEnabled changes.
    private static void OnIsUnavailableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UIElementAutomationPeer.FromElement((UIElement)d)?.InvalidatePeer();

    /// <summary>
    /// MenuItem's peer, except that an unavailable item is not enabled. MSAA's "unavailable" state comes
    /// from the same property, and the base peer's Invoke and Toggle refuse when it is false.
    /// </summary>
    private sealed class Peer(AvailabilityMenuItem owner) : MenuItemAutomationPeer(owner)
    {
        protected override bool IsEnabledCore() => base.IsEnabledCore() && !((AvailabilityMenuItem)Owner).IsUnavailable;
    }
}
