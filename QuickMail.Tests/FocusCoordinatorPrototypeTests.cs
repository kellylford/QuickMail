using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// PROTOTYPE (#1175, #1353): the pure parts of the focus coordinator. The intent counter, the check that
/// the page's accessibility tree holds the message, and the open loop's wait for it before the first
/// focus. Window behavior is measured in the VM with JAWS and NVDA, not here.
/// </summary>
public class FocusCoordinatorPrototypeTests
{
    // ── The intent counter ──────────────────────────────────────────────────

    [Fact]
    public void ATicketStaysCurrentUntilTheUserMoves()
    {
        var intent = new FocusIntent();
        var ticket = intent.Capture();
        Assert.True(intent.IsCurrent(ticket));

        intent.Bump();
        Assert.False(intent.IsCurrent(ticket));
        Assert.True(intent.IsCurrent(intent.Capture()));
    }

    /// <summary>Ctrl stops speech, Insert and Caps Lock are screen reader keys: none of them is a move.</summary>
    [Theory]
    [InlineData(Key.LeftCtrl)]
    [InlineData(Key.RightCtrl)]
    [InlineData(Key.LeftShift)]
    [InlineData(Key.LeftAlt)]
    [InlineData(Key.Insert)]
    [InlineData(Key.CapsLock)]
    [InlineData(Key.LWin)]
    public void ModifierKeysAloneAreNotMoves(Key key) => Assert.False(FocusIntent.CountsAsMove(key));

    [Theory]
    [InlineData(Key.D3)]
    [InlineData(Key.F6)]
    [InlineData(Key.Tab)]
    [InlineData(Key.Down)]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void OtherKeysAreMoves(Key key) => Assert.True(FocusIntent.CountsAsMove(key));

    // ── The accessibility tree check (#1353) ────────────────────────────────

    [Fact]
    public void TheDocumentHoldsTheMessageWhenItsTextStartsTheSameWay() =>
        Assert.True(AccessibleDocumentProbe.Holds("Confirmed, thanks Pat.\nOur contract renews on February 1.",
                                                  "Confirmed, thanks Pat. Our contract"));

    /// <summary>Line breaks in the tree and spaces in the page's text are the same thing.</summary>
    [Fact]
    public void WhitespaceDifferencesDoNotMatter() =>
        Assert.True(AccessibleDocumentProbe.Holds("Q4 budget\r\nHi,\r\nHere is the plan", "Q4 budget Hi, Here is the"));

    /// <summary>The page's text has a tab between table cells; the tree's text may have nothing.</summary>
    [Fact]
    public void TableCellsMatchWithOrWithoutSpaceBetweenThem() =>
        Assert.True(AccessibleDocumentProbe.Holds("Hello, please confirm.Term12 months", "Hello, please confirm. Term\t12 months"));

    /// <summary>Two messages that open with the same greeting are told apart by what follows it.</summary>
    [Fact]
    public void ThePreviousMessageWithTheSameGreetingDoesNotHoldIt() =>
        Assert.False(AccessibleDocumentProbe.Holds("Hi all, the lunch order is due Wednesday.",
                                                   "Hi all, the contract renews on February 1."));

    /// <summary>Only the start of a long snippet has to match, so later layout differences do not matter.</summary>
    [Fact]
    public void OnlyTheStartOfALongSnippetHasToMatch() =>
        Assert.True(AccessibleDocumentProbe.Holds("Our contract renews on February 1. Please confirm the terms",
                                                  "Our contract renews on February 1. Please confirm everything else"));

    /// <summary>The snippet leaves out QuickMail's own pictures notice, which starts many pages.</summary>
    [Fact]
    public void TheSnippetScriptLeavesOutThePicturesNotice() =>
        Assert.Contains("qm-pictures-note", AccessibleDocumentProbe.SnippetScript, StringComparison.Ordinal);

    // ── Whether a late move into the body is still wanted ───────────────────

    private static readonly object TheWindow = new();
    private static readonly object TheList = new();

    [Fact]
    public void AMoveIsWantedWhileTheUserHasNotMoved() =>
        Assert.True(FocusIntent.StillWanted(intentUnchanged: true, windowActive: true, focused: TheList, TheWindow, bodyHasFocus: false));

    /// <summary>Down pressed while the message loads, to hear whether anything is there, leaves focus nowhere.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AKeyThatLeftFocusNowhereDoesNotCancelTheMove(bool onTheWindow) =>
        Assert.True(FocusIntent.StillWanted(false, true, onTheWindow ? TheWindow : null, TheWindow, bodyHasFocus: false));

    [Fact]
    public void AKeyThatTookFocusSomewhereCancelsTheMove() =>
        Assert.False(FocusIntent.StillWanted(false, true, TheList, TheWindow, bodyHasFocus: false));

    /// <summary>WPF reports nothing focused while the body has it; keys there are reading, not nowhere.</summary>
    [Fact]
    public void KeysInsideTheBodyCancelTheMove() =>
        Assert.False(FocusIntent.StillWanted(false, true, null, TheWindow, bodyHasFocus: true));

    /// <summary>After Alt+Tab away nothing is focused, but the user is in another program.</summary>
    [Fact]
    public void AnInactiveWindowAfterAMoveDoesNotTakeFocus() =>
        Assert.False(FocusIntent.StillWanted(false, false, null, TheWindow, bodyHasFocus: false));

    [Theory]
    [InlineData(Key.VolumeUp)]
    [InlineData(Key.MediaPlayPause)]
    public void MediaKeysAreNotMoves(Key key) => Assert.False(FocusIntent.CountsAsMove(key));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Hello, the previous message")]
    public void AnEmptyOrOtherDocumentDoesNotHoldIt(string? document) =>
        Assert.False(AccessibleDocumentProbe.Holds(document, "Confirmed, thanks Pat."));

    /// <summary>A message of pictures only has no text to wait for.</summary>
    [Fact]
    public void AnEmptySnippetIsHeldByAnyDocument() => Assert.True(AccessibleDocumentProbe.Holds("", ""));

    [Theory]
    [InlineData("\"Confirmed, thanks\"", "Confirmed, thanks")]
    [InlineData("null", "")]
    [InlineData(null, "")]
    [InlineData("not json", "")]
    public void TheSnippetIsReadFromTheScriptsJson(string? json, string expected) =>
        Assert.Equal(expected, AccessibleDocumentProbe.ParseSnippet(json));

    // ── The open loop waits once, before the first focus ─────────────────────

    [Fact]
    public async Task TheWaitRunsOnceBeforeTheHostIsFocused()
    {
        var log = new List<string>();
        var result = await MessageOpenFocusPolicy.RunAsync(
            isCurrent: () => true,
            focusHost: () => { log.Add("host"); return Task.CompletedTask; },
            readiness: _ => Task.FromResult<string?>("\"ready\""),
            focus: _ => Task.FromResult<string?>(log.Count < 4 ? "false" : "true"),
            elapsed: () => System.TimeSpan.Zero,
            delay: _ => Task.CompletedTask,
            where: "test",
            beforeFirstFocus: () => { log.Add("wait"); return Task.CompletedTask; });

        Assert.Equal(FocusScriptResult.Focused, result);
        Assert.Equal("wait", log[0]);
        Assert.Single(log, s => s == "wait");
        Assert.Contains("host", log);
    }

    /// <summary>The user moved while the tree was awaited: nothing moves focus into the page.</summary>
    [Fact]
    public async Task AMoveDuringTheWaitStopsTheLoopBeforeFocus()
    {
        var current = true;
        var hostFocused = false;
        await MessageOpenFocusPolicy.RunAsync(
            isCurrent: () => current,
            focusHost: () => { hostFocused = true; return Task.CompletedTask; },
            readiness: _ => Task.FromResult<string?>("\"ready\""),
            focus: _ => Task.FromResult<string?>("true"),
            elapsed: () => System.TimeSpan.Zero,
            delay: _ => Task.CompletedTask,
            where: "test",
            beforeFirstFocus: () => { current = false; return Task.CompletedTask; });

        Assert.False(hostFocused);
    }

    // ── The windows use it ──────────────────────────────────────────────────

    /// <summary>The early host focus #1353 blamed is gone: the loop is the only thing that moves focus in.</summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs", "private async Task FocusMessageBodyAsync(")]
    [InlineData("MessageWindow.xaml.cs", "private async Task FocusMessageBodyAsync(")]
    public void OpeningAMessageWaitsForTheTreeAndChecksTheIntent(string file, string signature)
    {
        var body = Method(View(file), signature);
        Assert.Contains("_focus.WaitForAccessibleDocumentAsync(", body, StringComparison.Ordinal);
        Assert.Contains("_focus.IsCurrent(_openTicket)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Keyboard.Focus(MessageBody)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMessageWindowsCoordinatorHandlesActivation()
    {
        var code = View("MessageWindow.xaml.cs");
        Assert.Contains("new BodyFocusCoordinator(this, MessageBody, \"MessageWindow\"", code, StringComparison.Ordinal);
        Assert.Contains("ownsActivation: true", code, StringComparison.Ordinal);
        Assert.Contains("standAside: () => _menuEnteredFromBody || _paletteRestoresFocus", code, StringComparison.Ordinal);
        Assert.Contains("enterBody: FocusMessageBodyHost", code, StringComparison.Ordinal);
    }

    /// <summary>The first message in a window gets one re-entry, only while focus is still in the body (#1353).</summary>
    [Fact]
    public void TheFirstMessageInAWindowIsReenteredOnce()
    {
        var code = View("MessageWindow.xaml.cs");
        var settle = Method(code, "private async Task SettleFirstOpenAsync()");
        Assert.Contains("_focus.IsCurrent(ticket)", settle, StringComparison.Ordinal);
        Assert.Contains("MessageBody.IsKeyboardFocusWithin", settle, StringComparison.Ordinal);
        Assert.Contains("_focus.ReenterBody(\"first open\")", settle, StringComparison.Ordinal);
        Assert.Contains("_firstOpenSettled = true;", code, StringComparison.Ordinal);
    }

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
        for (var d = new DirectoryInfo(System.AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "QuickMail", "Views"))) return d.FullName;
        throw new System.InvalidOperationException("Repo source tree not found.");
    }
}
