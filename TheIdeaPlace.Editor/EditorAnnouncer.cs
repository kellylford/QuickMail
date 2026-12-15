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
/// <para><b>What is said, and when.</b> A result of a command ("Bold on") is said once the app
/// is idle, and interrupts: a menu closing puts focus back in the editor, and what a screen
/// reader says for that would otherwise come after the result and replace it. A result of a
/// key (Enter leaving a list) and where the caret now is ("Heading 2") are said at once and do
/// not interrupt, so they follow the line the screen reader reads for the caret's move. Each
/// kind can be turned off. Which kinds of paragraph the editor reports at all is the editor's
/// own setting, not this class's.</para>
///
/// <para>Call <see cref="Dispose"/> when the editor's window has closed.</para>
/// </summary>
public sealed class EditorAnnouncer : IDisposable
{
    /// <summary>The id UI Automation notifications from this class carry, for a client that sorts notifications by where they came from.</summary>
    public const string ActivityId = "TheIdeaPlace.Editor";

    private readonly EditorControl _editor;
    private bool _disposed;

    public EditorAnnouncer(EditorControl editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        _editor.Said += OnSaid;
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
    /// "what is the formatting here".
    /// </summary>
    public void Say(string text, bool interrupt = false)
    {
        if (_disposed || !IsEnabled || string.IsNullOrEmpty(text)) return;
        Raise(text, interrupt);
    }

    private void OnSaid(EditorMessage message)
    {
        if (_disposed || !IsEnabled || string.IsNullOrEmpty(message.Text)) return;
        switch (message.Kind)
        {
            case EditorMessageKind.Location:
                if (SaysLocation) Raise(message.Text, interrupt: false);
                break;

            case EditorMessageKind.Hint:
                if (SaysHints) Raise(message.Text, interrupt: false);
                break;

            default:
                if (!SaysResults) break;
                if (message.Source == EditorMessageSource.Command || message.Key == Key.Return)
                {
                    // After whatever the command's own way in is doing has finished (a menu closing).
                    string text = message.Text;
                    _editor.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Raise(text, interrupt: true));
                }
                else
                {
                    Raise(message.Text, interrupt: false);
                }
                break;
        }
    }

    private void Raise(string text, bool interrupt)
    {
        if (_disposed) return;
        // The notification is raised on the window the editor is in. The editor is a panel with
        // an island inside it and has no automation peer of its own in WPF's tree.
        if (Window.GetWindow(_editor) is not { } window) return;
        var peer = UIElementAutomationPeer.FromElement(window) ?? UIElementAutomationPeer.CreatePeerForElement(window);
        if (peer == null) return;
        try
        {
            peer.RaiseNotificationEvent(
                AutomationNotificationKind.Other,
                interrupt ? AutomationNotificationProcessing.ImportantMostRecent : AutomationNotificationProcessing.MostRecent,
                text,
                ActivityId);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            EditorLog.Write("An announcement could not be raised", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _editor.Said -= OnSaid;
    }
}
