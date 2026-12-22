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

    /// <summary>
    /// In the calendar, Shift+Tab from the accounts goes to the calendar's last button, the reverse of Tab
    /// wrapping from it to the accounts. It went to the event list, and the event list's Shift+Tab went
    /// back to the accounts: a trap.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void InTheCalendarShiftTabFromTheAccountsGoesToTheCalendarsLastButton(bool isMessageOpen, bool bodyReady) =>
        Assert.Equal(TabStop.CalendarEnd, ReadingPaneTabOrder.BeforeAccountList(isMessageOpen, bodyReady, isCalendarView: true));

    [Fact]
    public void TheCalendarsLastTabStopIsItsDeleteButton()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("FocusCalendarLastTabStop(); break;", Method(code, "private async void AccountList_PreviewKeyDown("), StringComparison.Ordinal);
        Assert.Contains("CalendarDeleteButton.Focus()", code, StringComparison.Ordinal);

        // Delete must stay the last calendar control in document order, or Tab would wrap from something
        // else and Shift+Tab from the accounts would no longer be its reverse.
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml"));
        var pane = xaml[xaml.IndexOf("x:Name=\"CalendarPane\"", StringComparison.Ordinal)..];
        pane = pane[..pane.IndexOf("x:Name=\"MessageList\"", StringComparison.Ordinal)];
        var afterDelete = pane[pane.IndexOf("x:Name=\"CalendarDeleteButton\"", StringComparison.Ordinal)..];
        Assert.DoesNotContain("<Button", afterDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("<RadioButton", afterDelete, StringComparison.Ordinal);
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
        Assert.Contains("ReadingPaneTabOrder.BeforeAccountList(_vm.IsMessageOpen, _webViewReady, _vm.IsCalendarView)", keys, StringComparison.Ordinal);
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
