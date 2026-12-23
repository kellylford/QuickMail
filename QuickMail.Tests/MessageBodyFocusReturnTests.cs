using System.IO;
using QuickMail.Helpers;
using Xunit;

using Target = QuickMail.Helpers.ActivationFocusPolicy.Target;

namespace QuickMail.Tests;

/// <summary>
/// Knowing where focus is in the reading pane, and putting it back there:
/// <list type="bullet">
/// <item>#1244: Shift+F10 on a link reached by Tab from the Date field opened no menu and moved focus to the
/// message list, because the window's body-focus flag was set only by WPF focus on the WebView2's host,
/// which Tab into it never gives.</item>
/// <item>#1237: coming back to the main window while reading (a new message from a link closed, the browser,
/// Alt+Tab, a screen reader's own window) sent focus to the message list instead of the link.</item>
/// </list>
/// The decisions are pure functions, tested over their inputs; the source guards below cover only what
/// needs a live window: that the window still asks them.
/// </summary>
public class MessageBodyFocusReturnTests
{
    private static readonly object Body = new();
    private static readonly object Window = new();
    private static readonly object OtherControl = new();

    // ── The body-focus flag (#1244) ──────────────────────────────────────────

    [Fact]
    public void WpfFocusOnTheBodySetsTheFlagAndAnywhereElseClearsIt()
    {
        Assert.True(MessageBodyFocusFlag.AfterWpfFocus(Body, Body));
        Assert.False(MessageBodyFocusFlag.AfterWpfFocus(OtherControl, Body));
        Assert.False(MessageBodyFocusFlag.AfterWpfFocus(null, Body));
    }

    /// <summary>
    /// The bug: Tab from the Date field puts the browser on the first link with WPF reporting nothing
    /// focused. The browser's own focus report has to set the flag, whatever it was.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBrowserTakingFocusWithNothingFocusedInWpfSetsTheFlag(bool before)
    {
        Assert.True(MessageBodyFocusFlag.AfterBrowserFocus(before, wpfFocused: null, Body));
        Assert.True(MessageBodyFocusFlag.AfterBrowserFocus(before, wpfFocused: Body, Body));
    }

    /// <summary>
    /// The report arrives after the fact. If WPF focus has moved on to a header field by then, the flag must
    /// not be set: Shift+F10 there would be taken for the body's and open no menu.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBrowserTakingFocusWithAnotherControlFocusedLeavesTheFlag(bool before) =>
        Assert.Equal(before, MessageBodyFocusFlag.AfterBrowserFocus(before, wpfFocused: OtherControl, Body));

    /// <summary>
    /// The whole #1244 path through the two decisions: Tab into the body leaves WPF with nothing focused,
    /// the browser reports focus, and the context-menu policy then leaves focus in the body.
    /// </summary>
    [Fact]
    public void ATabbedInLinkIsTheBodysForShiftF10()
    {
        var flag = MessageBodyFocusFlag.AfterWpfFocus(OtherControl, Body);   // focus was on the Date field
        flag = MessageBodyFocusFlag.AfterBrowserFocus(flag, wpfFocused: null, Body);

        Assert.Equal(ContextMenuFocusPolicy.Decision.LeaveFocusInMessageBody,
            ContextMenuFocusPolicy.Decide(attachmentListHasFocus: false, flag, isMessageOpen: true, hasWpfFocus: false));
    }

    [Fact]
    public void MainWindowSetsTheFlagFromTheBrowsersFocusAsWellAsWpfs()
    {
        var code = View("MainWindow.xaml.cs");
        Assert.Contains("MessageBodyFocusFlag.AfterWpfFocus(e.NewFocus, MessageBody)", code, StringComparison.Ordinal);
        Assert.Contains("MessageBody.GotFocus += MessageBody_GotFocus;", code, StringComparison.Ordinal);
        var handler = Method(code, "private void MessageBody_GotFocus(");
        Assert.Contains("if (!ReferenceEquals(e.OriginalSource, MessageBody)) return;", handler, StringComparison.Ordinal);
        Assert.Contains("MessageBodyFocusFlag.AfterBrowserFocus(", handler, StringComparison.Ordinal);
        Assert.Contains("Keyboard.FocusedElement", handler, StringComparison.Ordinal);
    }

    // ── Activation (#1237) ───────────────────────────────────────────────────

    [Fact]
    public void FocusThatWasInTheBodyStaysInTheBody() =>
        Assert.Equal(Target.MessageBody,
            ActivationFocusPolicy.Decide(ActivationFocusPolicy.MessageBodyPane, isMessageOpen: true, sameMessage: true));

    [Theory]
    [InlineData(false, false)]   // the message closed while the window was away
    [InlineData(true, false)]    // another message is open now (the one read was moved or deleted)
    [InlineData(false, true)]
    public void FocusThatWasInTheBodyGoesToTheListWhenThatMessageIsNoLongerOpen(bool open, bool same) =>
        Assert.Equal(Target.MessagePanel,
            ActivationFocusPolicy.Decide(ActivationFocusPolicy.MessageBodyPane, open, same));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void FocusThatWasInTheListGoesBackToTheList(bool open, bool same) =>
        Assert.Equal(Target.MessagePanel,
            ActivationFocusPolicy.Decide(ActivationFocusPolicy.MessagePanelPane, open, same));

    /// <summary>The toolbar, accounts, folders, status bar, search, tab strip, or never deactivated: WPF restores those.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void EveryOtherPaneIsLeftToWpf(int pane) =>
        Assert.Equal(Target.LeaveAlone, ActivationFocusPolicy.Decide(pane, isMessageOpen: true, sameMessage: true));

    /// <summary>WPF has already put focus back in the page: moving it again would only add a focus change.</summary>
    [Fact]
    public void TheBodyIsNotFocusedAgainWhenWpfHasPutFocusBack()
    {
        Assert.False(ActivationFocusPolicy.BodyNeedsFocus(null, win32FocusInBody: true, Window, Body));
        Assert.False(ActivationFocusPolicy.BodyNeedsFocus(Body, win32FocusInBody: false, Window, Body));
    }

    [Fact]
    public void TheBodyIsFocusedWhenFocusIsNowhereOrOnTheWindow()
    {
        Assert.True(ActivationFocusPolicy.BodyNeedsFocus(null, win32FocusInBody: false, Window, Body));
        Assert.True(ActivationFocusPolicy.BodyNeedsFocus(Window, win32FocusInBody: false, Window, Body));
    }

    /// <summary>A click on a list row that activated the window put focus there on purpose.</summary>
    [Fact]
    public void FocusOnAnotherControlIsLeftThere() =>
        Assert.False(ActivationFocusPolicy.BodyNeedsFocus(OtherControl, win32FocusInBody: false, Window, Body));

    [Fact]
    public void OnActivatedAsksThePolicyAndKeepsItsGuards()
    {
        var body = Method(View("MainWindow.xaml.cs"), "private void OnActivated(");
        var palette = body.IndexOf("if (_paletteRestoresFocus) return;", StringComparison.Ordinal);
        var menu = body.IndexOf("if (_menuEnteredFromBody)", StringComparison.Ordinal);
        var decide = body.IndexOf("ActivationFocusPolicy.Decide(_paneIndexBeforeDeactivation", StringComparison.Ordinal);
        Assert.True(palette >= 0 && menu > palette && decide > menu, "The palette and menu returns must still come first.");
        // #333: neither queued move pulls focus into this window once another one is active.
        Assert.Contains("() => { if (IsActive) ReturnFocusToMessageList(); }", body, StringComparison.Ordinal);
        Assert.Contains("if (!IsActive || !_vm.IsMessageOpen)", body, StringComparison.Ordinal);
        Assert.Contains("HostedWindowFocus.IsWithin(MessageBody)", body, StringComparison.Ordinal);
        Assert.Contains("ReturnFocusToMessageBody();", body, StringComparison.Ordinal);
    }

    /// <summary>
    /// Back into the page without moving the page's own focus: no TabInto (it moves to the first link) and
    /// no focus script (it moves a page focused on its body to the first text).
    /// </summary>
    [Fact]
    public void ReturningFocusToTheBodyKeepsThePagesFocusedElement()
    {
        var code = View("MainWindow.xaml.cs");
        var restore = Method(code, "private void ReturnFocusToMessageBody(");
        Assert.Contains("MessageBody.Focus();", restore, StringComparison.Ordinal);
        Assert.DoesNotContain("TabInto", restore, StringComparison.Ordinal);
        Assert.DoesNotContain("FocusMessageBodyHost", restore, StringComparison.Ordinal);
        Assert.Contains("_returningFocusToBody = true;", restore, StringComparison.Ordinal);
        Assert.Contains("finally", restore, StringComparison.Ordinal);

        var handler = Method(code, "private async void MessageBody_GotKeyboardFocus(");
        var guard = handler.IndexOf("if (_returningFocusToBody) return;", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < handler.IndexOf("FocusScriptFor(", StringComparison.Ordinal),
            "The focus script must stand aside while focus goes back to where the user was.");
    }

    [Fact]
    public void DeactivationRecordsWhichMessageWasOpen()
    {
        var body = Method(View("MainWindow.xaml.cs"), "private void OnDeactivated(");
        Assert.Contains("_paneIndexBeforeDeactivation = GetFocusedPaneIndex();", body, StringComparison.Ordinal);
        Assert.Contains("_messageBeforeDeactivation =", body, StringComparison.Ordinal);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>The text of the method whose declaration contains <paramref name="signature"/>, up to its closing brace.</summary>
    private static string Method(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"No method {signature}.");
        var end = code.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.True(end > start, $"No end to {signature}.");
        return code[start..end];
    }

    private static string View(string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", file));

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "QuickMail", "Views"))) return d.FullName;
        throw new InvalidOperationException("Repo source tree not found.");
    }

    [Theory]
    [InlineData(false, true, true, true)]     // a menu or the toolbar entered from the body
    [InlineData(true, false, true, true)]     // moving about inside it
    [InlineData(false, false, true, false)]   // entered from the folder tree
    [InlineData(true, false, false, false)]   // left again
    [InlineData(false, true, false, false)]   // from the body to another pane
    public void ABarEnteredFromTheBodyIsRememberedUntilItIsLeft(bool before, bool bodyHadFocus, bool nowInBar, bool expected) =>
        Assert.Equal(expected, MessageBodyFocusFlag.BarUsedFromBody(before, bodyHadFocus, nowInBar));
}
