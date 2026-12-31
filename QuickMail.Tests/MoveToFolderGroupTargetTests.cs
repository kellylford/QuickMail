using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #566: Move to Folder did nothing when the selection was a conversation, not a message.
/// <see cref="GroupSelectionActionTests"/> covers the rules themselves, which now live in the VM
/// and can be tested directly. What cannot be tested that way is the wiring on either side of them:
/// the window resolving the tree's selection, and each command asking for it.
///
/// <para>Neither can be exercised without a shown <c>MainWindow</c> and a realized <c>TreeView</c>
/// container (WPF's <c>TreeView.SelectedItem</c> is read-only; only a live container can set it),
/// and the file handlers then block on a modal picker. So this reads the source, as
/// <see cref="FolderMoveCopyCallSiteTests"/> does for the same reason: unhooking the resolver, or
/// putting an availability gate back on the selected message alone, fails here.</para>
///
/// <para>Plain <c>[Fact]</c>/<c>[Theory]</c> — text and regex, no WPF — so it stays out of the
/// <c>WpfTests</c> collection.</para>
/// </summary>
public class MoveToFolderGroupTargetTests
{
    private const string MainWindow = "Views/MainWindow.xaml.cs";
    private const string MainVm     = "ViewModels/MainViewModel.cs";

    /// <summary>
    /// The one wire between the two halves: without it the VM has no way to see a group header and
    /// every rule below it goes back to reading the stale selected message.
    /// </summary>
    [Fact]
    public void TheWindowHandsTheViewModelItsGroupSelection()
    {
        Assert.Contains("_vm.MessageTargetResolver = CurrentMessageTarget;", ReadSource(MainWindow), StringComparison.Ordinal);
        Assert.Matches(@"_vm\.MessageTargetFor\([^;]*SelectedGroupTarget\(\),\s*GetSelectedMessages,", ReadSource(MainWindow));
    }

    /// <summary>
    /// One answer to what a message command acts on (#1469). A command that read the selection for itself
    /// acted on it while another message was being read, so the two readers of the selection have one caller.
    /// </summary>
    [Fact]
    public void OnlyTheResolverReadsWhatIsSelected()
    {
        var source = ReadSource(MainWindow);
        // Outside comments: its declaration, and the resolver, now and as a message covers the list (#1555).
        Assert.Equal(3, Regex.Count(source, @"(?m)^(?!\s*//).*\bSelectedGroupTarget\(\)"));
        // Its declaration. The resolver is handed it uncalled.
        Assert.Equal(1, Regex.Count(source, @"(?m)^(?!\s*//).*\bGetSelectedMessages\(\)"));
    }

    /// <summary>
    /// A group's own menu names its group, but its commands take what the resolver says, as every other way does. Bound to the
    /// tree's selection, they took whatever that had become while the menu was open (#1555).
    /// </summary>
    [Fact]
    public void OnlyExpandAndCollapseInAGroupsMenuGoByTheTreesSelection()
    {
        var bound = Regex.Matches(ReadSource("Views/MainWindow.xaml"),
            @"Command=""\{Binding (\w+)\}""\s+CommandParameter=""\{Binding PlacementTarget\.SelectedItem,");
        Assert.NotEmpty(bound);
        Assert.All(bound, item => Assert.Matches("^(Expand|Collapse)", item.Groups[1].Value));
        Assert.DoesNotContain("SelectedItem", ReadSource("Views/MainWindow.RecentFolders.cs"), StringComparison.Ordinal);
    }

    /// <summary>What each window command acts on is worked out as it starts, before a dialog or a later turn.</summary>
    [Theory]
    [InlineData("ToggleFlagCommandAsync", "await ")]
    [InlineData("PickFlagCommandAsync", "SafeModal")]
    [InlineData("MoveMessageToFolderAsync", "await ")]
    [InlineData("CopyMessageToFolderAsync", "await ")]
    [InlineData("SaveSelectedMessagesAsync", "Dispatcher")]
    [InlineData("SaveSelectedAttachmentsAsync", "Dispatcher")]
    [InlineData("PrintSelectedMessageAsync", "Dispatcher")]
    public void AWindowCommandAsksTheResolverFirst(string method, string then)
    {
        var body = MethodBody(MainWindow, method);
        Assert.InRange(body.IndexOf("CurrentMessageTarget()", StringComparison.Ordinal), 0,
                       body.IndexOf(then, StringComparison.Ordinal) - 1);
        Assert.DoesNotContain("_vm.SelectedMessage", body, StringComparison.Ordinal);
    }

    /// <summary>Both file actions go through the resolver, which puts a selected group header first.</summary>
    [Theory]
    [InlineData("MoveMessageToFolderAsync")]
    [InlineData("CopyMessageToFolderAsync")]
    public void FilingAMessage_ResolvesASelectedGroupHeaderFirst(string method)
    {
        var body = MethodBody(MainWindow, method);

        Assert.Contains("CurrentMessageTarget()", body, StringComparison.Ordinal);
        // The silent return is what made #566 read as "nothing happened"; an unsynced folder list
        // must not reproduce it. The check lives in FileMessagesAsync, which every entry point
        // files through, before it opens the picker.
        Assert.Contains("FileMessagesAsync(", body, StringComparison.Ordinal);
        Assert.Contains("FoldersAreReady()", MethodBody(MainWindow, "FileMessagesAsync"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The whole point of the fix: every command that acts on the mail selection must be offered
    /// when a group header is selected. Gating on the selected message alone is what made the
    /// hotkey do nothing.
    /// </summary>
    [Theory]
    [InlineData(MainWindow, "mail.moveToFolder")]
    [InlineData(MainWindow, "mail.copyToFolder")]
    [InlineData(MainWindow, "mail.openInWindow")]
    [InlineData(MainWindow, "mail.openInNewTab")]
    [InlineData(MainWindow, "mail.pickFlag")]
    [InlineData(MainWindow, "mail.delete")]
    [InlineData(MainWindow, "mail.archive")]
    [InlineData(MainVm,     "mail.reply")]
    [InlineData(MainVm,     "mail.replyAll")]
    [InlineData(MainVm,     "mail.forward")]
    [InlineData(MainVm,     "mail.delete")]
    [InlineData(MainVm,     "mail.archive")]
    [InlineData(MainVm,     "mail.createRuleFromMessage")]
    public void SelectionCommandsAreAvailableOnAGroupHeader(string source, string commandId)
    {
        var registration = RegistrationOf(source, commandId);

        Assert.Contains("CanActOnSelection", registration, StringComparison.Ordinal);
        Assert.DoesNotContain("HasSelectedMessage", registration, StringComparison.Ordinal);
    }

    /// <summary>
    /// Target resolution has to cover every grouped view — a fix that only reached Conversations
    /// would leave From and To exactly as #566 found them.
    /// </summary>
    [Fact]
    public void GroupTargetingCoversAllThreeGroupedViews()
    {
        foreach (var method in new[] { "SelectedGroupTarget", "IsGroupRowSelected" })
        {
            var body = MethodBody(MainWindow, method);
            foreach (var view in new[] { "Conversation", "SenderGroup", "ToGroup" })
                Assert.Contains(view, body, StringComparison.Ordinal);
        }
    }

    /// <summary>The text of one <c>Register</c> call, found by the command id it declares.</summary>
    private static string RegistrationOf(string relativePath, string commandId)
    {
        var source = ReadSource(relativePath);
        var idAt   = source.IndexOf($"id: \"{commandId}\"", StringComparison.Ordinal);
        Assert.True(idAt >= 0, $"{commandId} is not registered in {relativePath} — renamed or removed?");

        var end = source.IndexOf("));", idAt, StringComparison.Ordinal);
        Assert.True(end > idAt, $"could not find the end of the {commandId} registration.");

        return source.Substring(idAt, end - idAt);
    }

    /// <summary>
    /// Text of one method, from its declaration to the first closing brace at the same indentation
    /// (or, for an expression body, to the first semicolon). Crude, but these files' braces are
    /// consistently indented, and a miss fails loudly rather than silently matching the wrong text.
    /// <para>The declaration is matched on its access modifier, not on the name alone: these
    /// methods are also named inside the command registrations above them, and matching a call site
    /// would silently read the wrong block of source.</para>
    /// </summary>
    private static string MethodBody(string relativePath, string methodName)
    {
        var source = ReadSource(relativePath);
        var start  = Regex.Match(
            source,
            $@"^(?<indent>[ \t]*)(private|public|internal|protected)[^\r\n]*\b{Regex.Escape(methodName)}\s*\(",
            RegexOptions.Multiline);
        Assert.True(start.Success, $"{methodName} not found in {relativePath} — renamed or removed?");

        var rest = source[start.Index..];
        var end  = rest.IndexOf("=>", StringComparison.Ordinal) is var arrow
                   && arrow >= 0 && arrow < FirstBraceOrEnd(rest)
            ? Regex.Match(rest, @";")                                   // expression body
            : Regex.Match(rest, $@"^{start.Groups["indent"].Value}}}", RegexOptions.Multiline);
        Assert.True(end.Success, $"could not find the end of {methodName} in {relativePath}.");

        return rest[..(end.Index + end.Length)];
    }

    private static int FirstBraceOrEnd(string text)
    {
        var i = text.IndexOf('{');
        return i < 0 ? text.Length : i;
    }

    private static string ReadSource(string relativePath)
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", relativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path), $"{path} not found.");
        return XamlSource.ReadAllText(path);
    }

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
