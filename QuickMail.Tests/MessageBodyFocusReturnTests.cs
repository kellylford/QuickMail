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

    /// <summary>WPF reports nothing focused while the page has focus, whoever put it there, and the window when nothing
    /// did. The page is told in each case: it is silent otherwise (#1408).</summary>
    [Fact]
    public void TheBodyTakesFocusWhenNoOtherControlHasIt()
    {
        Assert.True(ActivationFocusPolicy.BodyTakesFocus(null, Window, Body));
        Assert.True(ActivationFocusPolicy.BodyTakesFocus(Window, Window, Body));
        Assert.True(ActivationFocusPolicy.BodyTakesFocus(Body, Window, Body));
    }

    /// <summary>A click on a list row that activated the window put focus there on purpose.</summary>
    [Fact]
    public void FocusOnAnotherControlIsLeftThere() =>
        Assert.False(ActivationFocusPolicy.BodyTakesFocus(OtherControl, Window, Body));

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
    /// Every way back into the page keeps the page's own focus: no TabInto (it moves to the first link), and the
    /// GotKeyboardFocus script stands aside (#1237, #1408).
    /// </summary>
    [Fact]
    public void ReturningFocusToTheBodyKeepsThePagesFocusedElement()
    {
        var restore = Method(View("MessageBodyWebView.cs"), "public async void ReturnFocus(");
        Assert.Contains("IsReturningFocus = true;", restore, StringComparison.Ordinal);
        Assert.Contains("finally { IsReturningFocus = false; }", restore, StringComparison.Ordinal);
        Assert.Contains("MessageBodyFocus.ReturnScript", restore, StringComparison.Ordinal);
        Assert.DoesNotContain("TabInto", restore, StringComparison.Ordinal);

        foreach (var window in new[] { "MainWindow.xaml.cs", "MessageWindow.xaml.cs" })
        {
            var code = View(window);
            Assert.Contains("MessageBody.ReturnFocus(", Method(code, "private void ReturnFocusToMessageBody("), StringComparison.Ordinal);
            var handler = Method(code, "void MessageBody_GotKeyboardFocus(");
            var guard = handler.IndexOf("if (MessageBody.IsReturningFocus) return;", StringComparison.Ordinal);
            var script = handler.IndexOf(window == "MainWindow.xaml.cs" ? "FocusScriptFor(" : "TryFocusDocumentAsync()", StringComparison.Ordinal);
            Assert.True(guard >= 0 && guard < script,
                $"{window}: the focus script must stand aside while focus goes back to where the user was.");
        }
    }

    /// <summary>A message a change of tab is still to open is not gone back to as well. Reported both ways, JAWS had
    /// nothing to read on from. What counts is in <see cref="TabMessageOpeningTests"/>.</summary>
    [Fact]
    public void AMessageATabIsStillToOpenIsNotReturnedTo()
    {
        var code = View("MainWindow.xaml.cs");
        Assert.Contains("ReturnFocus(IsMessageStillToOpen ||", Method(code, "private void ReturnFocusToMessageBody("), StringComparison.Ordinal);
        // One that loaded behind the list is opened when the list closes, also with nothing changed there.
        var list = Method(code, "private void OpenTabList(");
        Assert.Contains("_shownBeforeTheTabList = _tabShownVersion;", list, StringComparison.Ordinal);
        Assert.Contains("else if (!sameTab || (_tabShownVersion != _shownBeforeTheTabList && MayMoveFocus()))", list, StringComparison.Ordinal);
        // A failed load ends the wait too, or every later return to a message would be silent.
        Assert.Contains("finally { if (version == _tabChangedVersion) _tabShownVersion = version; }",
            Method(code, "private async Task OnActiveTabChangedAsync("), StringComparison.Ordinal);
    }

    /// <summary>Closing the tab the arrow keys went to puts focus in the message first, where NVDA ignores the
    /// window's announcement (#329).</summary>
    [Fact]
    public void ATabThatFocusLeavesBeforeItClosesIsReportedWhereFocusIs()
    {
        var close = Method(View("MainWindow.xaml.cs"), "private void CloseTabAndKeepFocus(");
        Assert.Contains("_vm.CloseTab(tab, wasActive || IsMessageStillToOpen ? null : SayWhereFocusIs);", close, StringComparison.Ordinal);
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
}
