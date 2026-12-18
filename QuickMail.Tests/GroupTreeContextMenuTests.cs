using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Conversations, From and To trees each declare a ContextMenu in XAML. Their ContextMenuOpening
/// handlers swap in the right menu for the selection, but WPF decides whether an element has a menu to
/// open before an instance handler runs: with none declared, the first Shift+F10 in each view opened
/// the window's system menu instead (found in acceptance testing of #1233). The message list has
/// always declared one, which is why it never showed the fault.
/// </summary>
public class GroupTreeContextMenuTests
{
    [Theory]
    [InlineData("ConversationTree", "ConversationGroupContextMenu")]
    [InlineData("SenderGroupTree", "SenderGroupContextMenu")]
    [InlineData("ToGroupTree", "ToGroupContextMenu")]
    [InlineData("MessageList", "MessageContextMenu")]
    public void EachMessagePanelDeclaresAContextMenu(string panel, string menu)
    {
        var xaml = XamlSource.ReadAllText(XamlPath());
        var start = Regex.Match(xaml, $@"x:Name=""{panel}""");
        Assert.True(start.Success, $"{panel} not found in MainWindow.xaml.");

        // The element's own attributes: from the element's opening '<' to its first '>'.
        var open = xaml.LastIndexOf('<', start.Index);
        var close = xaml.IndexOf('>', start.Index);
        var tag = xaml[open..close];

        Assert.Contains($@"ContextMenu=""{{StaticResource {menu}}}""", tag, StringComparison.Ordinal);
    }

    private static string XamlPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "QuickMail", "Views", "MainWindow.xaml");
            if (File.Exists(path)) return path;
        }
        throw new InvalidOperationException("MainWindow.xaml not found.");
    }
}
