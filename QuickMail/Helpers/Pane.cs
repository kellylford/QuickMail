namespace QuickMail.Helpers;

/// <summary>
/// The parts of a window that hold mail or list it, as the F6 key and the focus rules see them (#1555).
/// A window says which one has focus; nothing here knows about controls.
/// </summary>
public enum Pane
{
    /// <summary>
    /// None of the others: nothing has focus, the window itself has it, or a menu does. WPF also reports nothing
    /// focused while the message's page has focus, so a window checks for <see cref="Body"/> before it says this (#672).
    /// </summary>
    Nowhere,
    Toolbar,
    Accounts,
    Folders,
    /// <summary>The message search bar: its box and its Clear search button.</summary>
    Search,
    /// <summary>What fills the message list's place: the list, a grouped tree, or the calendar with all its controls.</summary>
    List,
    TabStrip,
    /// <summary>The open message's Subject to Date fields, and its attachments.</summary>
    Header,
    /// <summary>The open message's page.</summary>
    Body,
    StatusBar,
}
