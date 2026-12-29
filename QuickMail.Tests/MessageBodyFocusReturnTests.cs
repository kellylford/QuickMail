using System.IO;
using QuickMail.Helpers;
using Xunit;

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

    // The main window's return is in ComingBackInputTests. This is the message window's.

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

    /// <summary>In the main window only the director's entry goes back into the page, so a return is made once.</summary>
    [Fact]
    public void OnlyTheDirectorsEntryReturnsFocusToTheMainWindowsPage()
    {
        Assert.DoesNotContain("MessageBody.ReturnFocus(", View("MainWindow.xaml.cs"), StringComparison.Ordinal);
        var code = View("MainWindow.Focus.cs");
        Assert.Contains("MessageBody.ReturnFocus(", Method(code, "private FocusEntry EnterMessageBody("), StringComparison.Ordinal);
        Assert.Equal(2, code.Split("MessageBody.ReturnFocus(").Length);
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
        Assert.Contains("return () => { if (_tabList is null) _focus.WindowActivated(); };",
            Method(code, "private Action? MoveFocusOutOfMessageBody("), StringComparison.Ordinal);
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
