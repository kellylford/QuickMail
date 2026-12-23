using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace QuickMail.Controls;

/// <summary>
/// An expander whose header access key always ends with the section open and focus on its header.
///
/// <para>
/// WPF gives a header's access key to the toggle button in the expander's template, and a button's
/// access key clicks it without moving focus. So pressing it from another field changed the section
/// with nothing reported, and when the section was already open (choosing Other, or a settings lookup
/// that found nothing, opens Advanced settings) the first press closed it: it seemed to do nothing, and
/// the second press seemed to be the one that worked (#1386, #1454).
/// </para>
///
/// <para>
/// Here the key opens the section if it is closed and moves focus to the header, so the screen reader
/// reads the header and its state as for any focused control. With focus already on the header, the key
/// opens or closes it, as Space does.
/// </para>
///
/// <para>It is an Expander in every other way. Give it <c>Style="{DynamicResource {x:Type Expander}}"</c>:
/// WPF looks a style up by the exact type, so it does not find the shared one by itself.</para>
/// </summary>
public class AccessKeyExpander : Expander
{
    // The name WPF's own templates and ThemedControls both use; WPF's automation peer relies on it too.
    private const string HeaderPart = "HeaderSite";

    public AccessKeyExpander() =>
        AddHandler(AccessKeyManager.AccessKeyPressedEvent, new AccessKeyPressedEventHandler(OnAccessKeyPressed), handledEventsToo: true);

    private ToggleButton? HeaderButton => GetTemplateChild(HeaderPart) as ToggleButton;

    /// <summary>
    /// The header holds the focus that belongs to this control's access key. Without this, a letter
    /// shared with another control would come back here on every press and never move on.
    /// </summary>
    protected override bool HasEffectiveKeyboardFocus =>
        HeaderButton?.IsKeyboardFocused == true || base.HasEffectiveKeyboardFocus;

    /// <summary>Moves focus to the header, leaving the section as it is.</summary>
    public bool FocusHeader() => HeaderButton?.Focus() == true;

    /// <summary>
    /// WPF asks who a key belongs to by raising this from the label up. The header button has claimed it
    /// by the time it gets here; take it over. Keys of the controls inside the section are left alone.
    /// </summary>
    private void OnAccessKeyPressed(object sender, AccessKeyPressedEventArgs e)
    {
        if (e.Target is { } target && ReferenceEquals(target, HeaderButton))
            e.Target = this;
    }

    protected override void OnAccessKey(AccessKeyEventArgs e)
    {
        if (HeaderButton is not { } header)
        {
            base.OnAccessKey(e);
            return;
        }

        // Another control on screen has the same letter: only move, as every WPF control does then.
        if (!e.IsMultiple)
        {
            // Opened before focus moves, so what is read is the header in the state it ends in.
            var open = !header.IsKeyboardFocused || !IsExpanded;
            SetCurrentValue(IsExpandedProperty, open);
        }
        header.Focus();
    }
}
