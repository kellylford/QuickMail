using System.IO;
using QuickMail.Helpers;
using Xunit;

using TabStop = QuickMail.Helpers.ReadingPaneTabOrder.TabStop;

namespace QuickMail.Tests;

/// <summary>
/// #1245: with a message open, Tab goes message list, header fields, message body, account list; Shift+Tab
/// from the account list went straight to the message list, so the reading pane could not be reached
/// backwards. WPF's own reverse wrap stops at the account list (#106), so the window decides it, and the
/// decision is a pure function. The source guard covers what needs a live window: that it is asked.
/// </summary>
public class ReadingPaneTabOrderTests
{
    [Fact]
    public void WithAMessageOpenShiftTabFromTheAccountsGoesToTheEndOfTheBody() =>
        Assert.Equal(TabStop.MessageBodyEnd, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen: true, bodyReady: true));

    [Fact]
    public void WithABodyNotReadyYetShiftTabFromTheAccountsGoesToTheLastHeaderField() =>
        Assert.Equal(TabStop.LastHeaderField, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen: true, bodyReady: false));

    /// <summary>#106: with no message open, the message panel comes before the accounts, as it always has.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithNoMessageOpenShiftTabFromTheAccountsGoesToTheMessagePanel(bool bodyReady) =>
        Assert.Equal(TabStop.MessagePanel, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen: false, bodyReady));

    [Fact]
    public void TheAccountListAsksTheTabOrderAndEntersTheBodyAsWpfWould()
    {
        var code = XamlSource.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        var keys = Method(code, "private async void AccountList_PreviewKeyDown(");
        Assert.Contains("ReadingPaneTabOrder.BeforeAccountList(_vm.IsMessageOpen, _webViewReady)", keys, StringComparison.Ordinal);
        Assert.Contains("EnterMessageBodyFromEnd();", keys, StringComparison.Ordinal);
        Assert.Contains("FocusActiveMessagePanel();", keys, StringComparison.Ordinal);

        // TabInto from the end, as WPF's own reverse navigation enters a hosted window. A Focus() first would
        // run the focus script, which moves the page to its first text.
        var enter = Method(code, "private void EnterMessageBodyFromEnd(");
        Assert.Contains("TabInto(new TraversalRequest(FocusNavigationDirection.Last))", enter, StringComparison.Ordinal);
        Assert.DoesNotContain("MessageBody.Focus()", enter, StringComparison.Ordinal);
        Assert.Contains("FocusLastHeaderField();", enter, StringComparison.Ordinal);
    }

    /// <summary>The text of the method whose declaration contains <paramref name="signature"/>, up to its closing brace.</summary>
    private static string Method(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"No method {signature}.");
        var end = code.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.True(end > start, $"No end to {signature}.");
        return code[start..end];
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "QuickMail", "Views"))) return d.FullName;
        throw new InvalidOperationException("Repo source tree not found.");
    }
}
