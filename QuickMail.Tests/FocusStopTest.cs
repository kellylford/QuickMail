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
/// <see cref="Allowed"/>, with what it goes to. Selecting an item of a tree that has focus moves focus as well, so that
/// counts. What a request says to go to (<c>at:</c>) is the director's to run, so it needs no entry.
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
    private const string BeforeRowsGo = "before its row is removed, or focus goes with the row (#667); the director has said that it moves";
    private const string TabOrder= "Tab and Shift+Tab, in the order WPF gives";

    private static readonly Dictionary<string, (string[] Moves, string Why)> Allowed = new()
    {
        ["MainWindow.Focus.cs Enter"] = (
        [
            "FirstToolbarStop()?.Focus()",
            "ListRowFocus.FocusSelectedRow(AccountList)",
            "EnterFolderTree(request)",
            "SearchBox.Focus()",
            "EnterMessageListArea(request)",
            "FocusTabStrip()",
            "SubjectField.Focus()",
            "EnterMessageBody(request)",
            "FocusStatusBarRegion(1)",
        ], Director),
        ["MainWindow.Focus.cs EnterFolderTree"] = (["FolderList.Focus()", "FocusFolderRow()"], Director),
        ["MainWindow.Focus.cs FocusFolderRow"] = (
        [
            "SelectTreeViewNode(FolderList, selected)",
            "first.IsSelected = true",
            "first.Focus()",
            "FolderList.Focus()",
        ], Director),
        ["MainWindow.Focus.cs EnterMessageBody"] = (
        [
            "EnterThePageFromItsStartAsync(entry, entry.RenderVersion ?? _messageBodyRenderVersion)",
            "MessageBody.ReturnFocus(MessageBodyFocus.EntryToken(entry.Id, entry.Attempt), () => FinishReturnToThePage(null))",
        ], Director),
        ["MainWindow.Focus.cs EnterThePageFromItsStartAsync"] = (
        [
            "MessageBody.Focus()",
            "Keyboard.Focus(MessageBody)",
            "FocusMessageBodyHost()",
            "FocusMessageBodyHost()",
        ], Director),
        ["MainWindow.Focus.cs EnterMessageListArea"] = (
        [
            "FocusMonthCell()",
            "FocusTreeRow(tree)",
            "ListRowFocus.FocusSelectedRow(_vm.IsCalendarView ? CalendarList : MessageList,",
        ], Director),
        ["MainWindow.Focus.cs FocusMonthCell"] = (["cell.Focus()", "MonthGrid.Focus()"], Director),
        ["MainWindow.Focus.cs FocusTreeRow"] = (["item.IsSelected = true", "item.Focus()", "tree.Focus()"], Director),
        ["MainWindow.xaml.cs FocusMessageBodyHost"] = (
        [
            "MessageBody.Focus()",
            "Keyboard.Focus(MessageBody)",
            "((IKeyboardInputSink)MessageBody).TabInto(",
        ], Director),
        ["MainWindow.xaml.cs FocusStatusBarRegion"] = (
        [
            "StatusTextBox.Focus()",
            "ConnectionStatusTextBox.Focus()",
            "RulesStatusButton.Focus()",
            "OfflineStatusTextBox.Focus()",
            "FocusStatusBarRegion(1)",
            "SenderAddressStatusTextBox.Focus()",
            "FocusStatusBarRegion(1)",
            "StatusProgressBar.Focus()",
            "FocusStatusBarRegion(1)",
        ], Director),
        ["MainWindow.xaml.cs FocusTabStrip"] = (["TabStrip.Focus()", "FocusActiveTabStripItem()"], Director),
        ["MainWindow.xaml.cs FocusActiveTabStripItem"] = (["item.Focus()"], Director),

        ["MainWindow.xaml.cs FocusGroupedRow"] = (
        [
            "TreeViewItemRealizer.FocusMessage(tree, index, group, row, messages.ToList().IndexOf(row))",
            "groupRow.Focus()",
        ], AtOfARequest),
        ["MainWindow.xaml.cs FocusFolderInTree"] = (["FocusTreeItem(FolderList, node)"], AtOfARequest),
        ["MainWindow.xaml.cs OpenRenameFolder"] = (["FocusFolderInTree("], AtOfARequest),
        ["MainWindow.xaml.cs FocusConversationMessage"] = (["TreeViewItemRealizer.FocusMessage("], AtOfARequest),
        ["MainWindow.xaml.cs FocusSenderGroupMessage"] = (["TreeViewItemRealizer.FocusMessage("], AtOfARequest),
        ["MainWindow.xaml.cs FocusToGroupMessage"] = (["TreeViewItemRealizer.FocusMessage("], AtOfARequest),
        ["MainWindow.xaml.cs JumpToGroupBoundary"] = (
        [
            "FocusConversationMessage(group, first ? 0 : group.Messages.Count - 1)",
            "FocusSenderGroupMessage(group, first ? 0 : group.Messages.Count - 1)",
            "FocusToGroupMessage(group, first ? 0 : group.Messages.Count - 1)",
        ], AtOfARequest),
        ["MainWindow.xaml.cs GoToUnread"] = (
        [
            "FocusConversationMessage(g, i)",
            "FocusSenderGroupMessage(g, i)",
            "FocusToGroupMessage(g, i)",
        ], AtOfARequest),
        ["MainWindow.xaml.cs FocusTreeItem"] = (["row.IsSelected = true", "row.Focus()"], AtOfARequest),
        // With focus asked for, only from FolderList_GotKeyboardFocus and a request.
        ["MainWindow.xaml.cs SyncFolderTreeSelection"] = (
        [
            "SelectTreeViewNode(FolderList, shown, focusNode)",
            "SelectTreeViewNode(FolderList, current, focusNode)",
            "SelectTreeViewNode(FolderList, target, focusNode)",
        ], AtOfARequest),
        ["MainWindow.xaml.cs SelectTreeViewNode"] = (
        [
            "TreeViewFocusHelper.SelectTreeViewNode(parent, target, focusNode)",
        ], AtOfARequest),

        ["MainWindow.ListRows.cs GoToTheSelectedRowNow"] = (["MessageList.Focus()", "row.Focus()"], BeforeRowsGo),
        ["MainWindow.ListRows.cs OnMessagesReplaced"] = (["MessageList.Focus()"], InsideAPane),

        ["MainWindow.xaml.cs FocusPanelSynchronously"] = (
        [
            "CalendarList.Focus()",
            "ConversationTree.Focus()",
            "SenderGroupTree.Focus()",
            "ToGroupTree.Focus()",
            "MessageList.Focus()",
        ], ShiftF10),
        ["MainWindow.xaml.cs OnWmContextMenu"] = (["FocusPanelSynchronously()"], ShiftF10),
        ["MainWindow.xaml.cs OpenActivePanelContextMenu"] = (["FocusPanelSynchronously()"], ShiftF10),
        ["MainWindow.xaml.cs OnWindowKeyDown"] = (
        [
            "ConversationTree.Focus()",
            "SenderGroupTree.Focus()",
            "ToGroupTree.Focus()",
            "MessageList.Focus()",
        ], ShiftF10),

        ["MainWindow.xaml.cs AccountList_PreviewKeyDown"] = (
        [
            "EnterMessageBodyFromEnd()",
            "FocusLastTabStopInWindow()",
        ], TabOrder),
        ["MainWindow.xaml.cs EnterMessageBodyFromEnd"] = (
        [
            "((IKeyboardInputSink)MessageBody).TabInto(new TraversalRequest(FocusNavigationDirection.Last))",
        ], TabOrder),
        ["MainWindow.xaml.cs FocusLastTabStopInWindow"] = (
        [
            "MoveFocus(new TraversalRequest(FocusNavigationDirection.Last))",
        ], TabOrder),
        ["MainWindow.xaml.cs ClearSearchButton_PreviewKeyDown"] = (
        [
            "((UIElement)sender).MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous))",
        ], TabOrder),
        ["MainWindow.xaml.cs Toolbar_PreviewKeyDown"] = (["MainToolbar.MoveFocus(new TraversalRequest(dir))"], InsideAPane),

        ["MainWindow.xaml.cs FolderList_GotKeyboardFocus"] = (
        [
            "SyncFolderTreeSelection(true)",
            "(FolderList.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem)?.Focus()",
        ], InsideAPane),
        ["MainWindow.xaml.cs SelectFolderByTypedName"] = (
        [
            "TreeViewFocusHelper.TrySelectNextMatch(FolderList, FolderList.Items.OfType<FolderTreeNode>(), typed)",
        ], InsideAPane),
        ["MainWindow.xaml.cs MoveWithinTree"] = (["FocusTreeItem(tree, item)"], InsideAPane),
        ["MainWindow.xaml.cs TrySelectMessageListMatch"] = (["ListRowFocus.FocusRow(MessageList, targetIndex)"], InsideAPane),
        ["MainWindow.xaml.cs SelectOnlyMessageAt"] = (["ListRowFocus.FocusRow(MessageList, at)"], InsideAPane),
        ["MainWindow.xaml.cs ExtendMessageSelection"] = (["container.Focus()"], InsideAPane),
        ["MainWindow.xaml.cs ExtendSelectionToTop"] = (["container.Focus()", "container.Focus()"], InsideAPane),
        ["MainWindow.xaml.cs ExtendSelectionToBottom"] = (["container.Focus()", "container.Focus()"], InsideAPane),
        ["MainWindow.xaml.cs ReadingPaneAttachmentList_GotKeyboardFocus"] = (["focusItem.Focus()"], InsideAPane),
        ["MainWindow.xaml.cs NavigateStatusBar"] = (
        [
            "FocusStatusBarRegion(1)",
            "FocusStatusBarRegion(visible[0])",
            "FocusStatusBarRegion(visible[nextPos])",
        ], InsideAPane),
        ["MainWindow.xaml.cs SenderAddressStatusItem_VisibilityChanged"] = (
        [
            "FocusManager.SetFocusedElement(this, target)",
            "target.Focus()",
        ], InsideAPane),
        ["MainWindow.xaml.cs MoveTab"] = (
        [
            "(TabStrip.ItemContainerGenerator.ContainerFromItem(tab) as ListBoxItem)?.Focus()",
        ], InsideAPane),
        ["MainWindow.xaml.cs SelectAdjacentTab"] = (
        [
            "FocusActiveTabStripItem()",
            "closeBtn.Focus()",
            "(TabStrip.ItemContainerGenerator.ContainerFromIndex(nextIdx) as ListBoxItem)?.Focus()",
            "currentItem?.Focus()",
            "prevClose.Focus()",
            "prevItem?.Focus()",
        ], InsideAPane),
        ["GroupedMessageTreeController.cs OnGotKeyboardFocus"] = (["first.IsSelected = true", "first.Focus()"], InsideAPane),
        ["GroupedMessageTreeController.cs OnPreviewMouseRightButtonDown"] = (
        [
            "tvi.IsSelected = true",
            "tvi.Focus()",
        ], "a right-click takes focus to the row it is on"),

        ["MainWindow.ListRows.cs SelectInGroups"] = (
        [
            "TreeViewItemRealizer.FocusMessage(tree, index, group, message,",
        ], "selects without taking focus"),
        ["MainWindow.xaml.cs MoveFocusOutOfMessageBody"] = (["MoveFocusOutOfMessageBody()", "DateField.Focus()"], "parks focus outside the page while a dialog is open, and asks for the way back"),
        ["MainWindow.xaml.cs ShowInviteResponseMenu"] = (["first.Focus()", "Keyboard.Focus(first)"], "into the menu that has just opened, which the director holds requests for"),
        ["MainWindow.Focus.cs ComeBack"] = (["Keyboard.Focus(this)"], "the window itself and no pane, from nothing, so that keys are heard while a message loads"),
        ["MainWindow.Focus.cs NoteMenusAndTheToolbar"] = (["FocusManager.SetFocusedElement(this, null)"], "clears what the window remembers, and moves nothing"),
    };

    /// <summary>The same for a message window, whose own list is short.</summary>
    private static readonly Dictionary<string, (string[] Moves, string Why)> AllowedInAMessageWindow = new()
    {
        ["FocusDirectedWindow.cs Enter"] = (["FirstToolbarStop()?.Focus()", "FirstField.Focus()", "EnterMessageBody(request)"], Director),
        ["FocusDirectedWindow.Page.cs EnterMessageBody"] = (
        [
            "EnterThePageFromItsStartAsync(entry, entry.RenderVersion ?? _messageBodyRenderVersion)",
            "Body.ReturnFocus(MessageBodyFocus.EntryToken(entry.Id, entry.Attempt), () => FinishReturnToThePage(null))",
        ], Director),
        ["FocusDirectedWindow.Page.cs EnterThePageFromItsStartAsync"] = (
        [
            "Body.Focus()",
            "Keyboard.Focus(Body)",
            "FocusMessageBodyHost()",
            "FocusMessageBodyHost()",
        ], Director),
        ["FocusDirectedWindow.Page.cs FocusMessageBodyHost"] = (
        [
            "Body.Focus()",
            "Keyboard.Focus(Body)",
            "((IKeyboardInputSink)Body).TabInto(new TraversalRequest(FocusNavigationDirection.First))",
        ], Director),
        ["FocusDirectedWindow.cs MoveFocusOutOfMessageBody"] = (["LastField.Focus()"], "parks focus outside the page while a dialog is open, and asks for the way back"),
        ["FocusDirectedWindow.cs ComeBack"] = (["Keyboard.Focus(this)"], "the window itself and no pane, from nothing, so that keys are heard while a message loads"),
        ["FocusDirectedWindow.cs NoteMenus"] = (["FocusManager.SetFocusedElement(this, null)"], "clears what the window remembers, and moves nothing"),
        ["MessageWindow.xaml.cs AttachmentList_GotKeyboardFocus"] = (["focusItem.Focus()"], InsideAPane),
    };

    [Fact]
    public void OnlyTheDirectorMovesFocusBetweenPanes() => Check(Files(), Allowed);

    [Fact]
    public void OnlyTheDirectorMovesFocusBetweenAMessageWindowsPanes()
    {
        var views = Path.Combine(RepoRoot(), "QuickMail", "Views");
        Check(Directory.GetFiles(views, "FocusDirectedWindow*.cs").Append(Path.Combine(views, "MessageWindow.xaml.cs")), AllowedInAMessageWindow);
    }

    private static void Check(IEnumerable<string> files, Dictionary<string, (string[] Moves, string Why)> allowed)
    {
        var found = files.SelectMany(file => MovesIn(Path.GetFileName(file), File.ReadAllText(file)))
            .GroupBy(move => move.Member)
            .ToDictionary(member => member.Key, member => member.Select(move => move.Move).ToList());

        var wrong = found
            .Where(member => !allowed.TryGetValue(member.Key, out var entry)
                             || !entry.Moves.Order(StringComparer.Ordinal).SequenceEqual(member.Value.Order(StringComparer.Ordinal)))
            .Select(member => $"{member.Key} makes:\n    " + string.Join("\n    ", member.Value) + "\n  and may make:\n    "
                              + string.Join("\n    ", allowed.TryGetValue(member.Key, out var entry) ? entry.Moves : ["none"]))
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
        + @"|\b(TabStripNavigation|RadioGroupNavigation)\.\w+\(|\.IsSelected = (?!false)\w+",
        RegexOptions.Compiled);

    private static readonly Regex Member = new(
        @"^    (?=\w)(?:(?:private|public|internal|protected|static|async|override|partial|sealed)\s+)*[\w<>\[\]?.,() ]*?[\s.](?<name>\w+)(?:<\w+>)?(?:\(|\s*=>|\s*$)",
        RegexOptions.Compiled);

    /// <summary>
    /// The window's own methods that move focus out of whatever has it. A call to one is a move as well, so that a
    /// command can't go round the director through them.
    /// </summary>
    private static readonly Regex Mover = new(
        @"(?<![\w.])(" + string.Join("|", Allowed.Keys.Concat(AllowedInAMessageWindow.Keys).Select(entry => entry.Split(' ')[1])
            .Where(name => name.StartsWith("Focus", StringComparison.Ordinal)
                           || (name.StartsWith("Enter", StringComparison.Ordinal) && name != "Enter")))
        + @"|MoveFocusOutOfMessageBody|SyncFolderTreeSelection|SelectTreeViewNode)\b(?!\(false\)|.*focusNode: false)",
        RegexOptions.Compiled);

    private static readonly Regex Text = new(@"""(?:[^""\\]|\\.)*""", RegexOptions.Compiled);

    private static IEnumerable<(string Member, string Move)> MovesIn(string file, string code)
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
            // What the director runs for a request, and no more: a statement after the request counts.
            for (var at = line.IndexOf("at: ", StringComparison.Ordinal); at >= 0; at = line.IndexOf("at: ", at, StringComparison.Ordinal))
                line = line.Remove(at, EndOfArgument(line, at) - at);
            foreach (var move in Primitive.Matches(line).Concat(Mover.Matches(line))) yield return ($"{file} {member}", MoveAt(line, move));
        }
    }

    /// <summary>The whole call, with what it is made on and what it is given, as far as the line has them.</summary>
    private static string MoveAt(string line, Match move)
    {
        var start = move.Index;
        for (var depth = 0; start > 0; start--)
        {
            var before = line[start - 1];
            if (before is ')' or ']') depth++;
            else if (before is '(' or '[')
            {
                if (--depth < 0) break;
            }
            else if (depth == 0 && !char.IsLetterOrDigit(before) && before is not ('_' or '.' or '?' or '!')) break;
        }
        var end = move.Index + move.Length;
        if (move.Value.EndsWith('(')) end--;
        if (end < line.Length && line[end] == '(') end = Math.Min(EndOfArgument(line, end + 1, all: true) + 1, line.Length);
        return line[start..end].Trim();
    }

    /// <summary>Where the argument at <paramref name="from"/> ends, or all of them do.</summary>
    private static int EndOfArgument(string line, int from, bool all = false)
    {
        var depth = 0;
        for (var i = from; i < line.Length; i++)
        {
            if (line[i] is '(' or '[' or '{') depth++;
            else if (line[i] is ')' or ']' or '}' && --depth < 0) return i;
            else if (line[i] == ',' && depth == 0 && !all) return i;
        }
        return line.Length;
    }

    [Theory]
    [InlineData("    private void OpenSearch()\n    {\n        SearchBox.Focus();\n    }", 1)]
    [InlineData("    private void OpenSearch() => SearchBox.Focus();", 1)]
    [InlineData("    private void OpenSearch() => Dispatcher.InvokeAsync(() => Keyboard.Focus(SearchBox));", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        window.Closed += (_, _) => FocusTabStrip();\n    }", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        ListRowFocus.FocusSelectedRow(MessageList);\n    }", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        // SearchBox.Focus();\n        GoToPane(Pane.Search, \"search\");\n    }", 0)]
    [InlineData("    private void OpenSearch() => GoToPane(Pane.List, \"search\", at: () => CalendarSearchBox.Focus());", 0)]
    [InlineData("    private void OpenSearch()\n    {\n        GoToPane(Pane.List, \"search\", at: () => Go(1, 2)); SearchBox.Focus();\n    }", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        row.IsSelected = true;\n    }", 1)]
    [InlineData("    private void OpenSearch()\n    {\n        row.IsSelected = false;\n    }", 0)]
    public void ANewDirectMoveIsFound(string code, int moves)
    {
        var found = MovesIn("MainWindow.xaml.cs", code).ToList();
        Assert.Equal(moves, found.Count);
        Assert.All(found, move => Assert.Equal("MainWindow.xaml.cs OpenSearch", move.Member));
        Assert.False(Allowed.ContainsKey("MainWindow.xaml.cs OpenSearch"));
    }

    /// <summary>A call that goes somewhere else is another move, though there are as many as before.</summary>
    [Theory]
    [InlineData("SearchBox.Focus();", "SearchBox.Focus()")]
    [InlineData("if (row?.Focus() == true) return;", "row?.Focus()")]
    [InlineData("(Find(1) as Button)?.Focus();", "(Find(1) as Button)?.Focus()")]
    [InlineData("Keyboard.Focus(SearchBox);", "Keyboard.Focus(SearchBox)")]
    [InlineData("ListRowFocus.FocusSelectedRow(Find(1), 2);", "ListRowFocus.FocusSelectedRow(Find(1), 2)")]
    [InlineData("FocusTabStrip();", "FocusTabStrip()")]
    [InlineData("Dispatcher.InvokeAsync(FocusTabStrip);", "FocusTabStrip")]
    public void AMoveIsKnownByWhatItGoesTo(string statement, string move) =>
        Assert.Equal(move, Assert.Single(MovesIn("MainWindow.xaml.cs", "    private void OpenSearch()\n    {\n        " + statement + "\n    }")).Move);

    /// <summary>
    /// The view model reports what has happened to the mail, and the director decides whether focus moves (#1555). It
    /// neither asks where focus is nor asks for it to go anywhere. Go to Calendar is a command that goes to a pane.
    /// </summary>
    [Fact]
    public void TheMainViewModelNeitherAsksWhereFocusIsNorMovesIt()
    {
        var members = Directory.GetFiles(Path.Combine(RepoRoot(), "QuickMail", "ViewModels"), "MainViewModel*.cs")
            .SelectMany(File.ReadLines)
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .Select(line => Regex.Match(line, @"^\s*(?:public|internal)\s+(?:event\s+)?(Action|Func|EventHandler)\b.*?\s(\w+)\s*(?:;|\{|=)"))
            .Where(member => member.Success)
            .Select(member => (IsAsked: member.Groups[1].Value == "Func", Name: member.Groups[2].Value)).ToList();
        // What it asks the window. A new one has to be looked at: none may ask where focus is, by whatever name.
        // NextLoadingProgress is not asked of the window. It is the wait between two loading counts, which a test can replace.
        Assert.Equal(["ConfirmationRequested", "DestructiveConfirmationRequested", "FolderTreePlaceRequested", "IsModalDialogOpen",
                      "MessageTargetResolver", "MessagesLeaving", "NextLoadingProgress", "SaveFilePathRequested", "SaveFolderPathRequested",
                      "SelectAttachmentsForForwardRequested"],
                     members.Where(member => member.IsAsked).Select(member => member.Name).Order(StringComparer.Ordinal));
        var found = members.Select(member => member.Name).Where(name => name.Contains("Focus", StringComparison.Ordinal));
        Assert.Equal(["CalendarPaneFocusRequested"], found);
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
