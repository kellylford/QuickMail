using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Threading;

namespace TheIdeaPlace.Editor;

/// <summary>
/// Speaks what an editor reports, for an app that has no announcements of its own. The editor
/// announces nothing by itself: it raises <see cref="EditorControl.Said"/>, and what is done
/// with a message is the app's to decide. An app with its own announcements, user settings
/// and wording handles <see cref="EditorControl.Said"/> itself and does not use this class. An
/// app that only wants it to work makes one of these, and the editor's messages are passed
/// to assistive technology as UI Automation notifications.
///
/// <para><b>Why notifications.</b> The control underneath does not tell UI Automation that a
/// paragraph is a heading, a quote or a code block (it reports "not supported" for the style
/// of every paragraph), so a screen reader cannot say so as the caret arrives on one. A
/// notification is the nearest thing an app can do: it is spoken, and shown in braille as a
/// screen reader shows any notification. It is not structure. A screen reader's own command
/// for reading formatting still reports no heading, and its own settings for headings do not
/// apply to it; the app's settings do.</para>
///
/// <para><b>What is said, and when.</b> Anything that comes from a command (a result, "Bold
/// on", or a hint, "Bold is for the formatted editor.") is said once the app is idle, and
/// interrupts: a menu closing puts focus back in the editor, and what a screen reader says
/// for that would otherwise come after the message and replace it. The result of Enter
/// (leaving a list or a quote) is said the same way. The result of any other key (the level
/// of a list item after Tab, the edge of a table cell) and where the caret now is ("Heading
/// 2") are said at once and do not interrupt, so they follow the line the screen reader reads
/// for the caret's move. Each kind can be turned off, and each kind has its own activity id,
/// so a newer message replaces only an older one of its own kind. Which kinds of paragraph
/// the editor reports at all is the editor's own setting
/// (<see cref="EditorControl.ReportedStructure"/>), not this class's.</para>
///
/// <para><b>How long it lasts.</b> It stops by itself when the editor is closed
/// (<see cref="EditorControl.Close"/>), and nothing is said once the editor's window has
/// closed. <see cref="Dispose"/> stops it sooner, for an app that lets its user turn it off.
/// One editor wants one of these: two would say everything twice.</para>
/// </summary>
public sealed class EditorAnnouncer : IDisposable
{
    /// <summary>
    /// The start of the activity id every notification from this class carries, and the whole
    /// id of what <see cref="Say"/> says. A client that sorts notifications by where they came
    /// from looks for ids that start with it.
    /// </summary>
    public const string ActivityId = "TheIdeaPlace.Editor";

    /// <summary>The activity id of a result: what a command or a key did.</summary>
    public const string ResultActivityId = ActivityId + ".Result";

    /// <summary>The activity id of a hint: why something did not happen, or how to do it.</summary>
    public const string HintActivityId = ActivityId + ".Hint";

    /// <summary>The activity id of a report of where the caret is.</summary>
    public const string LocationActivityId = ActivityId + ".Location";

    private readonly EditorControl _editor;
    private bool _disposed;

    public EditorAnnouncer(EditorControl editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        // An editor that is already closed raises nothing, and has let go of everything.
        if (editor.IsClosed)
        {
            _disposed = true;
            return;
        }
        _editor.Said += OnSaid;
        _editor.Closed += Dispose;
    }

    /// <summary>False stops everything this class says, without letting go of the editor. True by default.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Whether the results of commands and keys are said: "Bold on", "Link inserted", "Quote off". True by default.</summary>
    public bool SaysResults { get; set; } = true;

    /// <summary>Whether hints are said: why a command did nothing, or how to do it. True by default.</summary>
    public bool SaysHints { get; set; } = true;

    /// <summary>Whether the kind of paragraph the caret has moved into is said: "Heading 2", "Bullet list item". True by default.</summary>
    public bool SaysLocation { get; set; } = true;

    /// <summary>
    /// Says a text the app has for the user about the editor, the way this class says the
    /// editor's own messages: for the answer to a command the app has put on a key, such as
    /// "what is the formatting here". It may be called from any thread.
    /// </summary>
    public void Say(string text, bool interrupt = false)
    {
        if (_disposed || !IsEnabled || string.IsNullOrEmpty(text)) return;
        if (_editor.Dispatcher.CheckAccess()) Raise(text, interrupt, ActivityId);
        else _editor.Dispatcher.BeginInvoke(() => Raise(text, interrupt, ActivityId));
    }

    private void OnSaid(EditorMessage message)
    {
        if (_disposed || !IsEnabled || string.IsNullOrEmpty(message.Text)) return;
        switch (message.Kind)
        {
            case EditorMessageKind.Location:
                if (SaysLocation) Raise(message.Text, interrupt: false, LocationActivityId);
                break;

            case EditorMessageKind.Hint:
                if (!SaysHints) break;
                // A hint for a command chosen from a menu meets the menu closing, as a result does.
                if (message.Source == EditorMessageSource.Command) RaiseWhenIdle(message.Text, HintActivityId);
                else Raise(message.Text, interrupt: false, HintActivityId);
                break;

            default:
                if (!SaysResults) break;
                if (message.Source == EditorMessageSource.Command || message.Key == Key.Return) RaiseWhenIdle(message.Text, ResultActivityId);
                else Raise(message.Text, interrupt: false, ResultActivityId);
                break;
        }
    }

    /// <summary>After whatever the command's own way in is doing has finished (a menu closing), and over what was said for that.</summary>
    private void RaiseWhenIdle(string text, string activityId) =>
        _editor.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Raise(text, interrupt: true, activityId));

    private void Raise(string text, bool interrupt, string activityId)
    {
        // Asked again here: a message that waited for the app to be idle can arrive after the
        // app turned this off or let go of it.
        if (_disposed || !IsEnabled) return;
        // The notification is raised on the window the editor is in. The editor is a panel with
        // an island inside it and has no automation peer of its own in WPF's tree.
        if (Window.GetWindow(_editor) is not { } window) return;
        // A window that has closed is still found from the editor; it has nothing to raise on.
        if (PresentationSource.FromVisual(window) == null) return;
        try
        {
            var peer = UIElementAutomationPeer.FromElement(window) ?? UIElementAutomationPeer.CreatePeerForElement(window);
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.Other,
                interrupt ? AutomationNotificationProcessing.ImportantMostRecent : AutomationNotificationProcessing.MostRecent,
                text,
                activityId);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ElementNotAvailableException)
        {
            EditorLog.Write("An announcement could not be raised", ex);
        }
    }

    /// <summary>Stops listening to the editor. Nothing is said afterwards, a message that was waiting included.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _editor.Said -= OnSaid;
        _editor.Closed -= Dispose;
    }
}
