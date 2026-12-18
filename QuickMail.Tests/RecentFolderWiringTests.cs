using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The window-side wiring of the recent-folder submenus, which needs a live MainWindow to exercise,
/// read from the source as <see cref="LastMessageDestinationCallSiteTests"/> does. Plain facts, no WPF.
/// </summary>
public class RecentFolderWiringTests
{
    private const string MainWindow = "Views/MainWindow.xaml.cs";
    private const string RecentPartial = "Views/MainWindow.RecentFolders.cs";

    /// <summary>
    /// SubmenuOpened bubbles: opening the Move to Folder submenu raises it on the Message menu too, and
    /// refilling that submenu as it opens would replace the very items being shown. Every handler that
    /// fills must act only on its own menu's opening.
    /// </summary>
    [Theory]
    [InlineData(MainWindow, "MessageMenu_SubmenuOpened")]
    [InlineData(RecentPartial, "MessageContextMenu_Opened")]
    [InlineData(RecentPartial, "ConversationGroupContextMenu_Opened")]
    [InlineData(RecentPartial, "SenderGroupContextMenu_Opened")]
    [InlineData(RecentPartial, "ToGroupContextMenu_Opened")]
    public void EachFillerActsOnlyOnItsOwnMenuOpening(string file, string handler)
    {
        var body = MethodBody(file, handler);

        Assert.Contains("ReferenceEquals(e.OriginalSource, sender)", body, StringComparison.Ordinal);
        Assert.Contains("Fill", body, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every menu with Move and Copy to Folder items has a handler that fills them; a context menu that
    /// lost its Opened attribute would quietly keep the plain items.
    /// </summary>
    [Theory]
    [InlineData("SenderGroupContextMenu")]
    [InlineData("ToGroupContextMenu")]
    [InlineData("ConversationGroupContextMenu")]
    [InlineData("MessageContextMenu")]
    public void EachContextMenuFillsItsItemsWhenItOpens(string key)
    {
        var xaml = XamlSource.ReadAllText(SourcePath("Views/MainWindow.xaml"));
        Assert.Matches($@"<ContextMenu x:Key=""{key}"" Opened=""{key}_Opened""", xaml);
    }

    /// <summary>
    /// A landing armed for a rebuild that never comes pulls the user back on the next background sync,
    /// so a move reports success only when rows actually left the list (review of #1233).
    /// </summary>
    [Fact]
    public void AMoveLandsFocusOnlyWhenRowsLeft()
    {
        var body = MethodBody(MainWindow, "FileMessagesAsync");

        Assert.Contains("movedOut: moved", body, StringComparison.Ordinal);
        Assert.Contains("return moved.Count > 0;", body, StringComparison.Ordinal);
    }

    private static string MethodBody(string relativePath, string methodName)
    {
        var source = XamlSource.ReadAllText(SourcePath(relativePath));
        var start = Regex.Match(
            source,
            $@"^(?<indent>[ \t]*)(private|internal|public|protected)[^\r\n]*\b{Regex.Escape(methodName)}\s*\(",
            RegexOptions.Multiline);
        Assert.True(start.Success, $"{methodName} not declared in {relativePath} — renamed or removed?");

        var end = Regex.Match(source[start.Index..], $@"^{start.Groups["indent"].Value}}}", RegexOptions.Multiline);
        Assert.True(end.Success, $"could not find the end of {methodName} in {relativePath}.");
        return source.Substring(start.Index, end.Index + end.Length);
    }

    private static string SourcePath(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "QuickMail", relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path)) return path;
        }
        throw new InvalidOperationException($"{relativePath} not found from {AppContext.BaseDirectory}.");
    }
}
