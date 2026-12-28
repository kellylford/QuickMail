using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Models;
using Xunit;
using AppUnderMouse = QuickMail.Tests.MouseClickInputTests.AppUnderMouse;

namespace QuickMail.Tests;

/// <summary>
/// Everything QuickMail says of its own during the ordinary moves, with real keys (#1555). This is the baseline the
/// focus prototype is held to: it may say less than this, and more only where its design lists it. A later change that
/// removes an announcement removes it here.
///
/// <para>
/// The messages here load with no subject, so the label is "Message body" alone and a tab is "Untitled". Several things said for one
/// key are listed alphabetically, because status text waits for a pause and the rest doesn't.
/// </para>
/// </summary>
[Collection("WpfTests")]
public class OrdinaryMovesSpeechTests
{
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void InTheReadingPane() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.ReadingPane);
        app.FocusMessageRow(app.Messages[1]);
        using var moves = new Moves(app);

        moves.Open("Enter on a message", () => OsInput.PressKey(OsInput.VK_RETURN));
        moves.Do("F6 to the status bar", () => app.PressF6To("the status bar", () => app.IsStatusBarFocused));
        moves.Do("F6 to the toolbar", () => app.PressF6To("the toolbar", () => app.IsToolbarFocused));
        moves.Do("F6 to the accounts", () => app.PressF6To("the accounts", () => app.FocusedAccount is not null));
        moves.Do("F6 to the folders", () => app.PressF6To("the folder tree", () => app.IsIn("the folder tree")));
        moves.Do("F6 to the list", () => app.PressF6To("the list", () => app.FocusedMessage is not null));
        moves.Do("F6 to the header fields", () => app.PressF6To("the header fields", () => app.FocusedField == "SubjectField"));
        moves.Do("F6 to the message", () => app.PressF6To("the message", () => app.BodyHasFocus && !app.IsOpeningMessageBody));
        moves.Do("Alt+M and Escape", () => OpenAMenuAndLeaveIt(app));
        moves.Do("Another window and back", app.SwitchToAnotherWindowAndBack);
        moves.Do("Escape", () => PressAndWait(app, OsInput.VK_ESCAPE, () => app.FocusedMessage is not null));
        moves.Do("Ctrl+1", () => PressCtrlAndWait(app, '1', () => app.FocusedAccount is not null));
        moves.Do("Ctrl+2", () => PressCtrlAndWait(app, '2', () => app.IsIn("the folder tree")));
        moves.Do("Ctrl+3", () => PressCtrlAndWait(app, '3', () => app.FocusedMessage is not null));
        moves.Do("Ctrl+9", () => PressCtrlAndWait(app, '9', () => app.IsStatusBarFocused));

        moves.Check(
            """
            Enter on a message: Hint: Press Escape to return to message list. | Result: Message body | Status: Message loaded.
            F6 to the status bar: nothing
            F6 to the toolbar: nothing
            F6 to the accounts: nothing
            F6 to the folders: nothing
            F6 to the list: nothing
            F6 to the header fields: nothing
            F6 to the message: Hint: Press Escape to return to message list. | Result: Message body
            Alt+M and Escape: nothing
            Another window and back: nothing
            Escape: nothing
            Ctrl+1: nothing
            Ctrl+2: nothing
            Ctrl+3: nothing
            Ctrl+9: nothing
            """);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void InTabs() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Tab);
        app.FocusMessageRow(app.Messages[1]);
        using var moves = new Moves(app);

        moves.Open("Enter on a message", () => OsInput.PressKey(OsInput.VK_RETURN));
        moves.Do("Escape", () => PressAndWait(app, OsInput.VK_ESCAPE, () => app.FocusedMessage is not null));
        app.FocusMessageRow(app.Messages[2]);
        moves.Open("Enter on a second message", () => OsInput.PressKey(OsInput.VK_RETURN));
        moves.Open("Ctrl+Tab", () => OsInput.PressCtrlKey(OsInput.VK_TAB));
        moves.Open("Ctrl+W", () => OsInput.PressCtrlKey(OsInput.VK_W));

        moves.Check(
            """
            Enter on a message: Hint: Press Escape to return to message list. | Result: Message body | Result: Opened tab: Untitled. 1 tab open. | Status: Message loaded.
            Escape: nothing
            Enter on a second message: Hint: Press Escape to return to message list. | Result: Message body | Result: Opened tab: Untitled. 2 tabs open. | Status: Message loaded.
            Ctrl+Tab: Hint: Press Escape to return to message list. | Result: Message body | Result: Tab 1 of 2: Untitled. | Status: Message loaded.
            Ctrl+W: Hint: Press Escape to return to message list. | Result: Closed tab: Untitled. 1 tab remaining. | Result: Message body | Status: Message loaded.
            """);
    });

    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void InAWindow() => MouseClickInputTests.Run(app =>
    {
        app.ReadInTabs([], MessageOpenMode.Window);
        app.FocusMessageRow(app.Messages[1]);
        using var moves = new Moves(app);

        moves.Do("Enter on a message", () =>
        {
            OsInput.PressKey(OsInput.VK_RETURN);
            // A browser of its own has to start.
            app.WaitUntil(() => app.IsAMessageWindowsBodyOpen, () => "the message window did not open its message", seconds: 30);
        });
        moves.Do("F6 to the toolbar", () => OsInput.PressKey(OsInput.VK_F6));
        moves.Do("F6 to the header fields", () => OsInput.PressKey(OsInput.VK_F6));
        moves.Do("F6 to the message", () => PressAndWait(app, OsInput.VK_F6, () => app.IsAMessageWindowsBodyOpen));
        moves.Do("Escape", () => PressAndWait(app, OsInput.VK_ESCAPE, () => app.IsMainWindowActive && app.FocusedMessage is not null));

        moves.Check(
            """
            Enter on a message: Result: Message body
            F6 to the toolbar: nothing
            F6 to the header fields: nothing
            F6 to the message: nothing
            Escape: nothing
            """);
    });

    private static void OpenAMenuAndLeaveIt(AppUnderMouse app)
    {
        OsInput.PressAltKey(OsInput.VK_M);
        app.WaitUntil(() => app.IsAMenuOpen, () => "Alt+M opened no menu; focus is on " + app.FocusedDescription);
        app.Settle();
        for (var i = 0; i < 3 && !app.BodyHasFocus; i++)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            app.Settle();
        }
        Assert.True(app.BodyHasFocus, "leaving the menu did not go back to the message; focus is on " + app.FocusedDescription);
    }

    private static void PressAndWait(AppUnderMouse app, ushort key, Func<bool> arrived)
    {
        OsInput.PressKey(key);
        app.WaitUntil(arrived, () => $"key {key:X} did not go where it should; focus is on " + app.FocusedDescription);
    }

    private static void PressCtrlAndWait(AppUnderMouse app, char key, Func<bool> arrived)
    {
        OsInput.PressCtrlKey(key);
        app.WaitUntil(arrived, () => $"Ctrl+{key} did not go where it should; focus is on " + app.FocusedDescription);
    }

    /// <summary>Makes each move and notes what is said for it, then compares them all at once.</summary>
    private sealed class Moves : IDisposable
    {
        private readonly AppUnderMouse _app;
        private readonly SpeechRecorder _recorder;
        private readonly List<string> _said = [];

        public Moves(AppUnderMouse app)
        {
            _app = app;
            _recorder = app.RecordSpeech();
            app.Settle();
            _recorder.TakeOnceQuiet();   // what setting up said
        }

        public void Do(string move, Action act)
        {
            act();
            _app.Settle();
            var said = _recorder.TakeOnceQuiet().Select(s => s.ToString()).Order(StringComparer.Ordinal).ToList();
            _said.Add($"{move}: {(said.Count == 0 ? "nothing" : string.Join(" | ", said))}");
        }

        /// <summary>A move that shows a message, finished when its page has focus.</summary>
        public void Open(string move, Action act) => Do(move, () =>
        {
            var rendered = _app.BodiesRendered;
            act();
            _app.WaitForABody(rendered);
            Assert.True(_app.BodyHasFocus, $"{move}: focus is not in the message; it is on {_app.FocusedDescription}");
        });

        /// <summary>The failure shows everything that was said, so one run is enough to see each difference.</summary>
        public void Check(string expected)
        {
            var actual = string.Join("\n", _said);
            Assert.True(expected.ReplaceLineEndings("\n") == actual, "QuickMail said:\n" + actual);
        }

        public void Dispose() => _recorder.Dispose();
    }
}
