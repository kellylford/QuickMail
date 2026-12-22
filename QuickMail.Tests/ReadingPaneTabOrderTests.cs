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
        Assert.Equal(TabStop.MessageBodyEnd, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen: true, bodyReady: true, stopsAfterBody: false));

    [Fact]
    public void WithABodyNotReadyYetShiftTabFromTheAccountsGoesToTheLastHeaderField() =>
        Assert.Equal(TabStop.LastHeaderField, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen: true, bodyReady: false, stopsAfterBody: false));

    /// <summary>
    /// With no message open, Shift+Tab from the accounts goes to WPF's own last Tab stop in the window, the
    /// one Tab wraps from: the message list, the calendar's Delete button, an open search bar or the tab
    /// strip, whatever is showing. It used to be a case per situation (#106, #1245), and the calendar's
    /// case was a trap: it went to the event list, whose Shift+Tab came back to the accounts.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void WithNoMessageOpenShiftTabFromTheAccountsGoesToTheLastTabStopInTheWindow(bool bodyReady, bool stopsAfterBody) =>
        Assert.Equal(TabStop.LastInWindow, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen: false, bodyReady, stopsAfterBody));

    /// <summary>
    /// With a message open behind the calendar (an invitation opened from the event list), or behind a
    /// search bar or results bar, those stops come after the body, so Tab wraps to the accounts from them
    /// and Shift+Tab goes back to them, not into the body.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithStopsAfterTheBodyShiftTabFromTheAccountsGoesToTheLastTabStopInTheWindow(bool bodyReady) =>
        Assert.Equal(TabStop.LastInWindow, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen: true, bodyReady, stopsAfterBody: true));

    /// <summary>The stops after the body are the list area's bars and the calendar, while the list area shows.</summary>
    [Fact]
    public void TheStopsAfterTheBodyAreTheListAreasBarsAndTheCalendar()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        var after = Method(code, "private bool HasTabStopsAfterBody(");
        foreach (var flag in new[] { "IsMessageListAreaVisible", "IsContactMailView", "IsSearchResultsView", "IsSearchActive", "IsCalendarView" })
            Assert.Contains("_vm." + flag, after, StringComparison.Ordinal);
    }

    /// <summary>
    /// Shift+Tab from the mail search box is WPF's (Clear search, then the message list). The account
    /// list's Shift+Tab lands on the box while a search is open, so sending it to the folder tree from
    /// there would leave the message list out of the reverse ring.
    /// </summary>
    [Fact]
    public void ShiftTabFromTheMailSearchBoxIsLeftToWpf()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        Assert.DoesNotContain("TryShiftTabToFolderTree", Method(code, "private void SearchBox_PreviewKeyDown("), StringComparison.Ordinal);

        // And from Clear search, WPF's previous stop, except that a conversation or sender tree, which WPF
        // cannot enter backwards, is entered on its selected row rather than skipped for the accounts.
        var clear = Method(code, "private void ClearSearchButton_PreviewKeyDown(");
        Assert.Contains("FocusNavigationDirection.Previous", clear, StringComparison.Ordinal);
        Assert.Contains("FocusActiveMessagePanel();", clear, StringComparison.Ordinal);
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml"));
        Assert.Contains("PreviewKeyDown=\"ClearSearchButton_PreviewKeyDown\"", xaml, StringComparison.Ordinal);
    }

    /// <summary>The last stop comes from WPF, and a list or tree there is entered on its selected row.</summary>
    [Fact]
    public void TheLastTabStopComesFromWpf()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        var keys = Method(code, "private async void AccountList_PreviewKeyDown(");
        Assert.Contains("FocusLastTabStopInWindow(); break;", keys, StringComparison.Ordinal);

        var last = Method(code, "private void FocusLastTabStopInWindow(");
        Assert.Contains("MoveFocus(new TraversalRequest(FocusNavigationDirection.Last))", last, StringComparison.Ordinal);
        Assert.Contains("FocusActiveMessagePanel();", last, StringComparison.Ordinal);
        Assert.Contains("IsFocusInMessagePanel()", last, StringComparison.Ordinal);
    }

    /// <summary>
    /// Shift+Tab from the event list and the Month grid goes to the folder tree, as from the message list.
    /// WPF's reverse traversal cannot enter a TreeView, so left to itself it went to the accounts.
    /// </summary>
    [Fact]
    public void ShiftTabFromTheCalendarGoesToTheFolderTree()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("TryShiftTabToFolderTree(e)", Method(code, "private void CalendarList_PreviewKeyDown("), StringComparison.Ordinal);
        Assert.Contains("TryShiftTabToFolderTree(e)", code[code.IndexOf("private void MonthGrid_PreviewKeyDown(", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Contains("SyncFolderTreeSelection(true)", Method(code, "private bool TryShiftTabToFolderTree("), StringComparison.Ordinal);

        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml"));
        Assert.Contains("PreviewKeyDown=\"MonthGrid_PreviewKeyDown\"", xaml, StringComparison.Ordinal);

        // The message list and its trees share the one helper.
        foreach (var handler in new[] { "MessageList_PreviewKeyDown(", "ConversationTree_PreviewKeyDown(",
                                        "SenderGroupTree_PreviewKeyDown(", "ToGroupTree_PreviewKeyDown(" })
            Assert.Contains("TryShiftTabToFolderTree(e)", Method(code, "private async void " + handler), StringComparison.Ordinal);
    }

    /// <summary>
    /// With an appointment search open, Tab from the search box goes on to New, the next stop. It went to
    /// the event list, so Tab looped list, details, views, buttons, search box, list and never reached New,
    /// Edit, Delete or the accounts, while Shift+Tab went through them.
    /// </summary>
    [Fact]
    public void TabFromTheCalendarSearchBoxGoesOn()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        var box = Method(code, "private void CalendarSearchBox_PreviewKeyDown(");
        Assert.DoesNotContain("Key.Tab", box, StringComparison.Ordinal);
        Assert.Contains("e.Key == Key.Down", box, StringComparison.Ordinal);
    }

    /// <summary>
    /// An empty event list has no row, and WPF never makes a list a Tab stop itself, so Tab skipped it
    /// in both directions. It is a stop while it is empty. The Month grid stands where the list does in
    /// the order (TabIndex 3, after the folder tree), not after the toolbar.
    /// </summary>
    [Fact]
    public void TheEmptyEventListIsATabStopAndTheMonthGridTakesTheListsPlace()
    {
        var xaml = System.Xml.Linq.XDocument.Load(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml"));
        System.Xml.Linq.XElement Named(string name) => xaml.Descendants().Single(e =>
            e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == name));

        var list = Named("CalendarList");
        var trigger = list.Descendants().Single(e => e.Name.LocalName == "Trigger"
            && (string?)e.Attribute("Property") == "HasItems" && (string?)e.Attribute("Value") == "False");
        Assert.Contains(trigger.Elements(), s => (string?)s.Attribute("Property") == "IsTabStop" && (string?)s.Attribute("Value") == "True");

        Assert.Equal("3", (string?)list.Attribute("TabIndex"));
        Assert.Equal("3", (string?)Named("MonthGrid").Attribute("TabIndex"));
        Assert.Equal("2", (string?)Named("FolderList").Attribute("TabIndex"));
    }

    [Fact]
    public void TheAccountListAsksTheTabOrderAndEntersTheBodyAsWpfWould()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        var keys = Method(code, "private async void AccountList_PreviewKeyDown(");
        Assert.Contains("ReadingPaneTabOrder.BeforeAccountList(_vm.IsMessageOpen, _webViewReady, HasTabStopsAfterBody())", keys, StringComparison.Ordinal);
        Assert.Contains("EnterMessageBodyFromEnd();", keys, StringComparison.Ordinal);
        Assert.Contains("FocusLastTabStopInWindow();", keys, StringComparison.Ordinal);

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
