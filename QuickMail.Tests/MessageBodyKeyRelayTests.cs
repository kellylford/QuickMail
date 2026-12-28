using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A key pressed inside a message body goes to the WebView2, never to the window's own key handling, so
/// the reading pane and the message window each inject a script that relays a set of gestures back to
/// WPF. The two sets have drifted apart twice: #483, and #676, where the reading pane had no Ctrl+Shift+P
/// and the command palette could not be opened while reading.
/// </summary>
public class MessageBodyKeyRelayTests
{
    // Gestures both message bodies must relay. Each surface may relay more of its own (the reading pane
    // also jumps to the folder tree).
    private static readonly string[] Shared =
        ["escape", "f6", "shift-f6", "shift-tab", "focus-attachments", "ctrl-w", "ctrl-shift-w", "ctrl-shift-p",
         // Save, Print and Save As (#728): focus is in the body while reading, where the window never sees them.
         "ctrl-s", "ctrl-p", "f12",
         // Mark as Unread (#1416): Ctrl+U is View Source to the browser.
         "ctrl-u"];

    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs")]
    public void EveryMessageBody_RelaysTheSharedGestures(string file)
    {
        var posted = Posted(Source(file));

        foreach (var gesture in Shared)
            Assert.True(posted.Contains(gesture), $"{file} does not relay '{gesture}' out of the message body.");
    }

    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs")]
    public void EveryRelayedGesture_IsHandled(string file)
    {
        // A relay with no handler is a key that is swallowed: the script prevents the default and nothing acts.
        var code = Source(file);

        foreach (var gesture in Posted(code))
            Assert.True(code.Contains($"msg == \"{gesture}\"", StringComparison.Ordinal)
                        || code.Contains($"case \"{gesture}\":", StringComparison.Ordinal),
                        $"{file} relays '{gesture}' but nothing handles it.");
    }

    [Fact]
    public void ClosingThePaletteFromTheReadingPane_ReturnsToTheMessage()
    {
        // WPF reports nothing focused inside the message body (#672), so the palette's own "restore what had
        // focus" fell back to the message list, and closing it read as the message having closed itself.
        var code = Source("MainWindow.xaml.cs");
        var start = code.IndexOf("private void OpenCommandPalette(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OpenCommandPalette is gone.");
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];

        // Where focus was is read before the palette opens, since afterwards it is on the palette's owner.
        var captured = body.IndexOf("var fromMessageBody = IsMessageBodyFocused;", StringComparison.Ordinal);
        var shown = body.IndexOf("palette.ShowModeless();", StringComparison.Ordinal);
        Assert.True(captured >= 0 && shown > captured, "fromMessageBody must be read before the palette is shown.");
        Assert.Contains("if (!(fromMessageBody && _vm.IsMessageOpen))", body, StringComparison.Ordinal);
        var closed = body.IndexOf("palette.Closed +=", StringComparison.Ordinal);
        Assert.True(closed >= 0 && closed < shown, "The return must be wired to the palette closing, before it is shown.");
        var reported = body.IndexOf("var overlay = _focus.OverlayOpened(Pane.Body,", StringComparison.Ordinal);
        Assert.True(reported >= 0 && reported < closed, "The palette must be reported open, to go back to the message, before it is shown.");
        Assert.Contains("_focus.OverlayClosed(overlay);", body[closed..shown], StringComparison.Ordinal);
    }

    [Fact]
    public void FromInsideAMessage_ThePaletteIsModeless()
    {
        // Opened modally from inside a reading-pane message, the palette crashed a screen reader, where opened from
        // the message list it did not (#676, found by ear). That is the modal loop + WebView2 combination CLAUDE.md
        // describes for GrabAddresses, and the fix is the same: no ShowDialog on the path from the message body.
        var code = Source("MainWindow.xaml.cs");
        var start = code.IndexOf("private void OpenCommandPalette(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OpenCommandPalette is gone.");
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        var branch = body.IndexOf("if (!(fromMessageBody && _vm.IsMessageOpen))", StringComparison.Ordinal);
        Assert.True(branch >= 0, "The branch for a palette opened outside the message body is gone.");
        var ret = body.IndexOf("return;", branch, StringComparison.Ordinal);
        Assert.True(ret > branch, "The branch for a palette opened outside the message body must return.");
        var fromBody = body[ret..];
        Assert.Contains("palette.ShowModeless();", fromBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowDialog", fromBody, StringComparison.Ordinal);

        // A modeless palette closes itself rather than setting DialogResult, which throws outside ShowDialog, and
        // closes when the user moves to another window, since nothing else would.
        var palette = Source("CommandPaletteWindow.xaml.cs");
        Assert.Contains("if (_modeless) Close();", palette, StringComparison.Ordinal);
        Assert.Contains("if (_modeless) Dismiss(chosen: false);", palette, StringComparison.Ordinal);
    }

    [Fact]
    public void AfterAPaletteCommand_FocusReturnsToTheMessageOnlyOnceItHasRun()
    {
        // The palette queues the chosen command at Input priority. Putting focus into the WebView2 before it
        // runs would open a dialog with a text box over a focused message body. So with a command chosen, the
        // return is queued behind it, and only taken while this window is active with the message still open.
        var code = Source("MainWindow.xaml.cs");
        var start = code.IndexOf("private void OpenCommandPalette(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OpenCommandPalette is gone.");
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];

        var closed = body.IndexOf("palette.Closed +=", StringComparison.Ordinal);
        Assert.True(closed >= 0, "The return to the message must be wired to the palette closing.");
        var handler = body[closed..];
        Assert.Contains("Dispatcher.InvokeAsync(", handler, StringComparison.Ordinal);
        Assert.Contains("DispatcherPriority.Input", handler, StringComparison.Ordinal);
        Assert.Contains("if (!IsActive) return false;", handler, StringComparison.Ordinal);
        Assert.Contains("if (!goesOnToAPane && !(mayGiveBack && _vm.IsMessageOpen)) _focus.UserMoved();", handler, StringComparison.Ordinal);
        // Every way it closes is reported, or the director would hold the next move.
        Assert.Contains("_focus.OverlayClosed(overlay);", handler, StringComparison.Ordinal);
        Assert.Contains("_focus.Cancel(overlay);", handler, StringComparison.Ordinal);
        // A command that closed the message without placing focus still ends on the list, unless a tab it went to is loading.
        Assert.Contains("if (toTheList && _tabShownVersion == _tabChangedVersion) ReturnFocusToMessageList();", handler, StringComparison.Ordinal);

        // The palette queues the command before it closes, so the return queued on close runs after it.
        var palette = Source("CommandPaletteWindow.xaml.cs");
        var run = palette.IndexOf("private void RunSelected()", StringComparison.Ordinal);
        Assert.True(run >= 0, "RunSelected is gone.");
        var runBody = palette[run..palette.IndexOf("\n    }", run, StringComparison.Ordinal)];
        // Run through FailureReport.RunCommand (#1123), so a failing command is reported rather than kept unseen.
        var queue = runBody.IndexOf("InvokeAsync(() => FailureReport.RunCommand(() => run(cmd.Execute)", StringComparison.Ordinal);
        var dismiss = runBody.IndexOf("Dismiss(chosen: true);", StringComparison.Ordinal);
        Assert.True(queue >= 0 && dismiss > queue, "The command must be queued before the palette closes.");
    }

    [Fact]
    public void ReactivatingAfterThePalette_LeavesTheReturnToTheMessageAlone()
    {
        // Closing the palette reactivates the main window, and OnActivated queues a focus return of its own.
        // Unless it stands aside while the palette puts focus back, the two race, and OnActivated's could undo
        // where a chosen command put focus.
        var code = Source("MainWindow.xaml.cs");
        var start = code.IndexOf("private void OpenCommandPalette(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OpenCommandPalette is gone.");
        var palette = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        var set = palette.IndexOf("_paletteRestoresFocus = true;", StringComparison.Ordinal);
        var shown = palette.IndexOf("palette.ShowModeless();", StringComparison.Ordinal);
        Assert.True(set >= 0 && shown > set, "The flag must be set before the palette opens: the activation comes while it closes.");
        Assert.Contains("Dispatcher.InvokeAsync(() => _paletteRestoresFocus = false, DispatcherPriority.Input);",
                        palette, StringComparison.Ordinal);

        var activated = code.IndexOf("private void OnActivated(", StringComparison.Ordinal);
        Assert.True(activated >= 0, "OnActivated is gone.");
        var body = code[activated..code.IndexOf("\n    }", activated, StringComparison.Ordinal)];
        var skip = body.IndexOf("if (_paletteRestoresFocus) return;", StringComparison.Ordinal);
        var restore = body.IndexOf("ReturnFocusToMessageList()", StringComparison.Ordinal);
        Assert.True(skip >= 0 && restore > skip, "OnActivated must check the flag before sending focus to the list.");
    }

    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs")]
    public void CtrlW_IsRelayedOnlyWithShiftUp_InEitherCase(string file)
    {
        // With Caps Lock on, Ctrl+W arrives as 'W' and Ctrl+Shift+W as 'w', so the case says nothing about
        // Shift. Ctrl+W's branch has to check Shift itself and accept both cases, or one gesture is lost or
        // taken by the other.
        Assert.Contains("e.ctrlKey&&!e.shiftKey&&(e.key==='w'||e.key==='W')){window.chrome.webview.postMessage('ctrl-w')",
                        Source(file), StringComparison.Ordinal);
    }

    [Fact]
    public void CtrlF4IsRelayedOutOfTheMessageWindowBodyAndClosesTheWindow()
    {
        // Ctrl+F4 is Windows' Close Document Window key. Focus is in the body while reading, so it has to be
        // relayed from there like Ctrl+W, closing the window when no command in Settings owns the key.
        var code = Source("MessageWindow.xaml.cs");
        Assert.Contains("e.ctrlKey&&!e.shiftKey&&!e.altKey&&e.key==='F4'){window.chrome.webview.postMessage('ctrl-f4')",
                        code, StringComparison.Ordinal);
        Assert.Contains("case \"ctrl-f4\":      RelayGesture(Key.F4, ModifierKeys.Control, Close); break;", code, StringComparison.Ordinal);

        var start = code.IndexOf("private void RelayGesture(", StringComparison.Ordinal);
        Assert.True(start >= 0, "RelayGesture is gone.");
        var body = code[start..code.IndexOf("DispatcherPriority.Input);", start, StringComparison.Ordinal)];
        Assert.Contains("if (!BodyKeyRelay.CanRun(this)) return;", body, StringComparison.Ordinal);
        Assert.Contains("fallback?.Invoke();", body, StringComparison.Ordinal);
    }

    [Fact]
    public void CtrlF4OutsideTheBodyClosesTheMessageWindow()
    {
        // The window's own key handling takes Ctrl+F4 after the registry, so a key assigned in Settings comes first.
        var code = Source("MessageWindow.xaml.cs");
        var start = code.IndexOf("private void OnPreviewKeyDown(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OnPreviewKeyDown is gone.");
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        var registry = body.IndexOf("_localRegistry.FindByGesture(key, mod)", StringComparison.Ordinal);
        var ctrlF4 = body.IndexOf("IsCloseDocumentGesture(key, mod)", StringComparison.Ordinal);
        Assert.True(registry >= 0 && ctrlF4 > registry, "Ctrl+F4 must be handled after the registry lookup.");
        Assert.Contains("RelayCommandFromBody(Close)", body[ctrlF4..], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(System.Windows.Input.Key.F4, System.Windows.Input.ModifierKeys.Control, true)]
    [InlineData(System.Windows.Input.Key.F4, System.Windows.Input.ModifierKeys.None, false)]
    [InlineData(System.Windows.Input.Key.F4, System.Windows.Input.ModifierKeys.Alt, false)]
    [InlineData(System.Windows.Input.Key.F4, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, false)]
    [InlineData(System.Windows.Input.Key.W, System.Windows.Input.ModifierKeys.Control, false)]
    public void CloseDocumentGestureIsCtrlF4Only(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers, bool expected)
        => Assert.Equal(expected, MessageWindow.IsCloseDocumentGesture(key, modifiers));

    /// <summary>
    /// Shift+Tab inside a message, and in the compose preview, moves to the previous link, and is relayed
    /// out only from the first one (#1245). Every body takes the branch from the one shared script, and none keeps the old unconditional relay. What the branch does in a real
    /// browser is measured with trusted keys in MessageBodyFocusTests.
    /// </summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs")]
    [InlineData("MarkdownPreviewWindow.xaml.cs")]
    public void ShiftTabIsRelayedOnlyWhenItLeavesTheMessage(string file)
    {
        var code = Source(file);
        Assert.Contains("MessageBodyFocus.ShiftTabRelay", code, StringComparison.Ordinal);
        Assert.DoesNotContain("e.shiftKey){window.chrome.webview.postMessage('shift-tab')", code, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every name the file's injected scripts pass to <c>postMessage</c>, including those of the shared
    /// script pieces it puts in them.
    /// </summary>
    private static HashSet<string> Posted(string code)
    {
        var posted = PostedIn(code);
        if (code.Contains("MessageBodyFocus.ShiftTabRelay", StringComparison.Ordinal))
            posted.UnionWith(PostedIn(MessageBodyFocus.ShiftTabRelay));
        return posted;
    }

    private static HashSet<string> PostedIn(string code)
        => Regex.Matches(code, @"postMessage\(([^)]*)\)")
                .SelectMany(call => Regex.Matches(call.Groups[1].Value, @"'([a-z0-9-]+)'").Select(m => m.Groups[1].Value))
                .ToHashSet(StringComparer.Ordinal);

    private static string Source(string file)
        => File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", file));

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        }
        throw new InvalidOperationException($"Repo source tree not found from {AppContext.BaseDirectory}.");
    }
}
