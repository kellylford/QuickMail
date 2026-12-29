using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Nothing in the main window moves focus from one pane to another but the focus director (#1555). Read from source:
/// every direct focus call, and every call to one of the window's own methods that makes one, must be in
/// <see cref="Allowed"/>, with how many there are. What a request says to go to (<c>at:</c>) is the director's to run,
/// so it needs no entry.
/// <para>
/// When this fails on a new call, ask the director instead: <c>GoToPane</c> for where a command goes,
/// <c>ReturnToTheList</c> or <c>ReturnWhenClosed</c> for the way back. A new entry is for a move that stays inside the
/// pane that has focus.
/// </para>
/// </summary>
public class FocusStopTest
{
    private const string Director = "how the director enters a pane";
    private const string InsideAPane = "stays inside the pane that has focus";
    private const string AtOfARequest = "run by a request, as where in its pane to go";
    private const string ShiftF10 = "the Shift+F10 repair: Windows needs focus on a control before the key's own message returns";
    private const string BeforeRowsGo = "before its row is removed, or focus goes with the row (#667); the director is told";
    private const string TabOrder= "Tab and Shift+Tab, in the order WPF gives";

    private static readonly Dictionary<string, (int Calls, string Why)> Allowed = new()
    {
        ["MainWindow.Focus.cs Enter"] = (9, Director),
        ["MainWindow.Focus.cs EnterFolderTree"] = (2, Director),
        ["MainWindow.Focus.cs FocusFolderRow"] = (3, Director),
        ["MainWindow.Focus.cs EnterMessageBody"] = (2, Director),
        ["MainWindow.Focus.cs EnterThePageFromItsStartAsync"] = (4, Director),
        ["MainWindow.Focus.cs EnterMessageListArea"] = (3, Director),
        ["MainWindow.Focus.cs FocusMonthCell"] = (2, Director),
        ["MainWindow.Focus.cs FocusTreeRow"] = (2, Director),
        ["MainWindow.xaml.cs FocusMessageBodyHost"] = (3, Director),
        ["MainWindow.xaml.cs FocusStatusBarRegion"] = (9, Director),
        ["MainWindow.xaml.cs FocusTabStrip"] = (2, Director),
        ["MainWindow.xaml.cs FocusActiveTabStripItem"] = (1, Director),

        ["MainWindow.xaml.cs FocusGroupedRow"] = (2, AtOfARequest),
        ["MainWindow.xaml.cs FocusFolderInTree"] = (1, AtOfARequest),
        ["MainWindow.xaml.cs OpenRenameFolder"] = (1, AtOfARequest),
        ["MainWindow.xaml.cs FocusConversationMessage"] = (1, AtOfARequest),
        ["MainWindow.xaml.cs FocusSenderGroupMessage"] = (1, AtOfARequest),
        ["MainWindow.xaml.cs FocusToGroupMessage"] = (1, AtOfARequest),
        ["MainWindow.xaml.cs JumpToGroupBoundary"] = (3, AtOfARequest),
        ["MainWindow.xaml.cs GoToUnread"] = (3, AtOfARequest),
        ["MainWindow.xaml.cs FocusTreeItem"] = (1, AtOfARequest),
        // With focus asked for, only from FolderList_GotKeyboardFocus and a request.
        ["MainWindow.xaml.cs SyncFolderTreeSelection"] = (3, AtOfARequest),
        ["MainWindow.xaml.cs SelectTreeViewNode"] = (1, AtOfARequest),

        ["MainWindow.xaml.cs FocusSelectedMessageRowNow"] = (2, BeforeRowsGo),
        ["MainWindow.xaml.cs MainWindow"] = (1, BeforeRowsGo),
        ["MainWindow.ListRows.cs KeepSelectedOnceLaidOut"] = (1, InsideAPane),
        ["MainWindow.ListRows.cs OnMessagesReplaced"] = (1, InsideAPane),

        ["MainWindow.xaml.cs FocusPanelSynchronously"] = (5, ShiftF10),
        ["MainWindow.xaml.cs OnWmContextMenu"] = (1, ShiftF10),
        ["MainWindow.xaml.cs OpenActivePanelContextMenu"] = (1, ShiftF10),
        ["MainWindow.xaml.cs OnWindowKeyDown"] = (4, ShiftF10),

        ["MainWindow.xaml.cs AccountList_PreviewKeyDown"] = (2, TabOrder),
        ["MainWindow.xaml.cs EnterMessageBodyFromEnd"] = (1, TabOrder),
        ["MainWindow.xaml.cs FocusLastTabStopInWindow"] = (1, TabOrder),
        ["MainWindow.xaml.cs ClearSearchButton_PreviewKeyDown"] = (1, TabOrder),
        ["MainWindow.xaml.cs Toolbar_PreviewKeyDown"] = (1, InsideAPane),

        ["MainWindow.xaml.cs FolderList_GotKeyboardFocus"] = (2, InsideAPane),
        ["MainWindow.xaml.cs SelectFolderByTypedName"] = (1, InsideAPane),
        ["MainWindow.xaml.cs MoveWithinTree"] = (1, InsideAPane),
        ["MainWindow.xaml.cs TrySelectMessageListMatch"] = (1, InsideAPane),
        ["MainWindow.xaml.cs SelectOnlyMessageAt"] = (1, InsideAPane),
        ["MainWindow.xaml.cs ExtendMessageSelection"] = (1, InsideAPane),
        ["MainWindow.xaml.cs ExtendSelectionToTop"] = (2, InsideAPane),
        ["MainWindow.xaml.cs ExtendSelectionToBottom"] = (2, InsideAPane),
        ["MainWindow.xaml.cs ReadingPaneAttachmentList_GotKeyboardFocus"] = (1, InsideAPane),
        ["MainWindow.xaml.cs NavigateStatusBar"] = (3, InsideAPane),
        ["MainWindow.xaml.cs SenderAddressStatusItem_VisibilityChanged"] = (2, InsideAPane),
        ["MainWindow.xaml.cs MoveTab"] = (1, InsideAPane),
        ["MainWindow.xaml.cs SelectAdjacentTab"] = (6, InsideAPane),
        ["GroupedMessageTreeController.cs OnGotKeyboardFocus"] = (1, InsideAPane),
        ["GroupedMessageTreeController.cs OnPreviewMouseRightButtonDown"] = (1, "a right-click takes focus to the row it is on"),

        ["MainWindow.ListRows.cs SelectInGroups"] = (1, "selects without taking focus"),
        ["MainWindow.xaml.cs MoveFocusOutOfMessageBody"] = (2, "parks focus outside the page while a dialog is open, and asks for the way back"),
        ["MainWindow.xaml.cs ShowInviteResponseMenu"] = (2, "into the menu that has just opened, which the director holds requests for"),
        ["MainWindow.xaml.cs OpenRulesManager"] = (1, "in a message window, which isn't the director's yet"),
        ["MainWindow.Focus.cs ComeBack"] = (1, "the window itself and no pane, from nothing, so that keys are heard while a message loads"),
        ["MainWindow.Focus.cs NoteMenusAndTheToolbar"] = (1, "clears what the window remembers, and moves nothing"),
    };

    /// <summary>The same for a message window, whose own list is short.</summary>
    private static readonly Dictionary<string, (int Calls, string Why)> AllowedInAMessageWindow = new()
    {
        ["FocusDirectedWindow.cs Enter"] = (3, Director),
        ["FocusDirectedWindow.Page.cs EnterMessageBody"] = (2, Director),
        ["FocusDirectedWindow.Page.cs EnterThePageFromItsStartAsync"] = (4, Director),
        ["FocusDirectedWindow.Page.cs FocusMessageBodyHost"] = (3, Director),
        ["FocusDirectedWindow.cs MoveFocusOutOfMessageBody"] = (1, "parks focus outside the page while a dialog is open, and asks for the way back"),
        ["FocusDirectedWindow.cs ComeBack"] = (1, "the window itself and no pane, from nothing, so that keys are heard while a message loads"),
        ["FocusDirectedWindow.cs NoteMenus"] = (1, "clears what the window remembers, and moves nothing"),
        ["MessageWindow.xaml.cs AttachmentList_GotKeyboardFocus"] = (1, InsideAPane),
    };

    [Fact]
    public void OnlyTheDirectorMovesFocusBetweenAMessageWindowsPanes()
    {
        var views = Path.Combine(RepoRoot(), "QuickMail", "Views");
        Check(Directory.GetFiles(views, "FocusDirectedWindow*.cs").Append(Path.Combine(views, "MessageWindow.xaml.cs")), AllowedInAMessageWindow);
    }

    [Fact]
    public void OnlyTheDirectorMovesFocusBetweenPanes() => Check(Files(), Allowed);

    private static void Check(IEnumerable<string> files, Dictionary<string, (int Calls, string Why)> allowed)
    {
        var found = files.SelectMany(file => MovesIn(Path.GetFileName(file), File.ReadAllText(file)))
            .GroupBy(move => move.Member)
            .ToDictionary(member => member.Key, member => member.Select(move => move.Line).ToList());

        var wrong = found
            .Where(member => !allowed.TryGetValue(member.Key, out var entry) || entry.Calls != member.Value.Count)
            .Select(member => $"{member.Key} makes {member.Value.Count}, {(allowed.TryGetValue(member.Key, out var entry) ? entry.Calls : 0)} allowed:\n    "
                              + string.Join("\n    ", member.Value))
            .Concat(allowed.Keys.Where(member => !found.ContainsKey(member)).Select(member => member + " makes none now: take it off the list."));
        Assert.True(!wrong.Any(), "Direct focus moves outside the focus director:\n" + string.Join("\n", wrong));
    }

    private static IEnumerable<string> Files()
    {
        var views = Path.Combine(RepoRoot(), "QuickMail", "Views");
        return Directory.GetFiles(views, "MainWindow*.cs").Append(Path.Combine(views, "GroupedMessageTreeController.cs"));
    }

    // WPF's own calls, and the helpers outside the window that make them.
    private static readonly Regex Primitive = new(
        @"\.Focus(?=\s*[(),;])|\bMoveFocus\(|\bTabInto\(|\bSetFocusedElement\(|\bSetFocus\(|\.ReturnFocus\(|\.FocusHeader\(|\.FocusInput\("
        + @"|\bListRowFocus\.\w+\(|\bTreeViewItemRealizer\.\w+\((?!.*takeFocus: false)|\bTreeViewFocusHelper\.(SelectTreeViewNode|TrySelectNextMatch)\("
        + @"|\b(TabStripNavigation|RadioGroupNavigation)\.\w+\(",
        RegexOptions.Compiled);

    private static readonly Regex Member = new(
        @"^    (?=\w)(?:(?:private|public|internal|protected|static|async|override|partial|sealed)\s+)*[\w<>\[\]?.,() ]*?[\s.](?<name>\w+)(?:<\w+>)?(?:\(|\s*=>|\s*$)",
        RegexOptions.Compiled);

    /// <summary>
    /// The window's own methods that move focus out of whatever has it. A call to one is a move as well, so that a
    /// command can't go round the director through them.
    /// </summary>
    private static readonly Regex Mover = new(
        @"(?<![\w.])(" + string.Join("|", Allowed.Keys.Select(entry => entry.Split(' ')[1])
            .Where(name => name.StartsWith("Focus", StringComparison.Ordinal)
                           || (name.StartsWith("Enter", StringComparison.Ordinal) && name != "Enter")))
        + @"|MoveFocusOutOfMessageBody|SyncFolderTreeSelection|SelectTreeViewNode)\b(?!\(false\)|.*focusNode: false)",
        RegexOptions.Compiled);

    private static readonly Regex Text = new(@"""(?:[^""\\]|\\.)*""", RegexOptions.Compiled);

    private static IEnumerable<(string Member, string Line)> MovesIn(string file, string code)
    {
        var member = "";
        foreach (var whole in code.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = whole;
            if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
            if (Member.Match(line) is { Success: true } declared
                && (!line.TrimEnd().EndsWith(';') || line.Contains("=>", StringComparison.Ordinal)))
            {
                member = declared.Groups["name"].Value;
                line = line[(declared.Groups["name"].Index + member.Length)..];
            }
            line = Text.Replace(line, "\"\"");
            // What the director runs for a request.
            if (line.IndexOf("at: ", StringComparison.Ordinal) is var at and >= 0) line = line[..at];
            for (var i = Primitive.Count(line) + Mover.Count(line); i > 0; i--) yield return ($"{file} {member}", whole.Trim());
        }
    }

    [Theory]
    [InlineData("    private void OpenSearch()\n    {\n        SearchBox.Focus();\n    }", 1)]
    [InlineData("    private void OpenSearch() => SearchBox.Focus();", 1)]
    [InlineData("    private void OpenSearch() => Dispatcher.InvokeAsync(() => Keyboard.Focus(SearchBox));", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        window.Closed += (_, _) => FocusTabStrip();\n    }", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        ListRowFocus.FocusSelectedRow(MessageList);\n    }", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        // SearchBox.Focus();\n        GoToPane(Pane.Search, \"search\");\n    }", 0)]
    [InlineData("    private void OpenSearch() => GoToPane(Pane.List, \"search\", at: () => CalendarSearchBox.Focus());", 0)]
    public void ANewDirectMoveIsFound(string code, int moves)
    {
        var found = MovesIn("MainWindow.xaml.cs", code).ToList();
        Assert.Equal(moves, found.Count);
        Assert.All(found, move => Assert.Equal("MainWindow.xaml.cs OpenSearch", move.Member));
        Assert.False(Allowed.ContainsKey("MainWindow.xaml.cs OpenSearch"));
    }

    /// <summary>A move inside a pane that is queued runs after a key can have taken the user out of the pane.</summary>
    [Theory]
    [InlineData("private void FolderList_GotKeyboardFocus(")]
    [InlineData("private static void MoveWithinTree(")]
    [InlineData("private bool TrySelectMessageListMatch(")]
    [InlineData("private void SelectOnlyMessageAt(")]
    public void AQueuedMoveInsideAPaneChecksThatThePaneStillHasFocus(string member)
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml.cs")).ReplaceLineEndings("\n");
        var start = code.IndexOf(member, StringComparison.Ordinal);
        Assert.True(start >= 0, member + " is gone.");
        var queued = code.IndexOf("Dispatcher.InvokeAsync(", start, StringComparison.Ordinal);
        var body = code[queued..code.IndexOf("DispatcherPriority.", queued, StringComparison.Ordinal)];
        var check = body.IndexOf(".IsKeyboardFocusWithin", StringComparison.Ordinal);
        var move = Regex.Match(body, @"\.Focus\(\)|FocusRow\(|FocusTreeItem\(").Index;
        Assert.True(check >= 0 && check < move, member + " moves focus later without checking that the user is still there.");
    }

    private static readonly string[] HelperFolders = ["Helpers", "Controls", "Services", "ViewModels"];

    [Fact]
    public void NoNewHelperMovesFocus()
    {
        // The window's calls to these are counted above, or they move only inside their own control. A new helper has to
        // be added to what is counted.
        var direct = new Regex(@"\.Focus\(\)|Keyboard\.Focus\(|\.MoveFocus\(|\.TabInto\(|SetFocusedElement\(");
        var app = Path.Combine(RepoRoot(), "QuickMail");
        var found = HelperFolders
            .Select(folder => Path.Combine(app, folder)).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
            .Where(file => File.ReadLines(file).Any(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && direct.IsMatch(line)))
            .Select(Path.GetFileName).Order(StringComparer.Ordinal);
        Assert.Equal(["AccessKeyExpander.cs", "ContextMenuInitialFocus.cs", "ListRowFocus.cs", "RadioGroupNavigation.cs",
                      "TabStripNavigation.cs", "TokenizedAddressBox.xaml.cs", "TreeViewItemRealizer.cs"], found);
    }

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "QuickMail", "Views")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Repository root not found.");
    }
}
