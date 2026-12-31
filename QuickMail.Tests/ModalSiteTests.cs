using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Every modal QuickMail shows goes through <c>SafeModal</c>, which moves focus out of a WebView2 message
/// body first (#1123). A modal loop over a focused WebView2 with a screen reader running froze GrabAddresses
/// and crashed the palette (#676). That was fixed site by site four times before this; the test is what
/// keeps it to one mechanism.
///
/// <para>Every .cs file under QuickMail/ (Views, Helpers, Controls, App.xaml.cs and any subfolder) is
/// scanned. A <c>MessageBox.Show</c> or <c>ShowDialog</c>, called or passed as a method group, fails
/// unless it is <c>SafeModal.ShowDialog</c>, sits inside a <c>SafeModal.Run(…)</c> in the same statement,
/// is in SafeModal.cs itself, or its file is on <see cref="Allowlist"/> with that exact number of sites
/// and a reason, so a new site in an allowlisted file still fails. Comments and string literals
/// (regular, verbatim, interpolated, raw) are blanked first, so a mention in either is neither a hit nor
/// an excuse.</para>
/// </summary>
public class ModalSiteTests
{
    /// <summary>
    /// Files whose modals need not go through SafeModal: the path under QuickMail/, how many sites, and
    /// why. No file that hosts a WebView2 may be here.
    /// </summary>
    private static readonly Dictionary<string, (int Sites, string Reason)> Allowlist = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Views/AccountManagerDialog.xaml.cs"]          = (3, "Modal dialog with no WebView2; its boxes open over itself."),
        ["Views/AddAccountDialog.xaml.cs"]              = (2, "Modal dialog with no WebView2; its boxes open over itself."),
        ["Views/AddressBookWindow.xaml.cs"]             = (4, "Opened modally over the main window; no WebView2, its boxes open over itself."),
        ["Views/AdvancedSearchWindow.xaml.cs"]          = (1, "No WebView2; its dialog opens over itself."),
        ["Views/ComposeWindow.xaml.cs"]                 = (10, "Compose hosts no WebView2 body (its editor is WPF). The editor work (#1099) owns this file."),
        ["Views/ComposeWindow.Images.cs"]               = (2, "Compose hosts no WebView2 body. The editor work (#1099) owns this file."),
        ["Views/ConnectionDiagnosticsWindow.xaml.cs"]   = (2, "No WebView2; its boxes open over itself."),
        ["Views/EventEditorWindow.xaml.cs"]             = (1, "Calendar event editor; no WebView2."),
        ["Views/ExportSettingsWindow.xaml.cs"]          = (3, "No WebView2; its boxes open over itself."),
        ["Views/FlagManagerWindow.xaml.cs"]             = (2, "No WebView2; its boxes open over itself."),
        ["Views/FlagPickerWindow.xaml.cs"]              = (1, "No WebView2; its dialog opens over itself."),
        ["Views/FolderPickerWindow.xaml.cs"]            = (1, "No WebView2; its New Folder dialog opens over the picker."),
        ["Views/ForwardAttachmentDialogWindow.xaml.cs"] = (1, "No WebView2; its box opens over itself."),
        ["Views/GoToDateWindow.xaml.cs"]                = (1, "No WebView2; its box opens over itself."),
        ["Views/GroupManagerWindow.xaml.cs"]            = (1, "No WebView2; its box opens over itself."),
        ["Views/ImportSettingsWindow.xaml.cs"]          = (3, "No WebView2; its boxes open over itself."),
        ["Views/RenameFolderWindow.xaml.cs"]            = (1, "No WebView2; its box opens over itself."),
        ["Views/ReportBugWindow.xaml.cs"]               = (1, "Modeless window with no WebView2; its box opens over itself."),
        ["Views/RowFieldsWindow.xaml.cs"]               = (1, "No WebView2; its palette opens over itself."),
        ["Views/ServerRuleEditorWindow.xaml.cs"]        = (2, "No WebView2; its boxes open over itself."),
        ["Views/SettingsDialog.xaml.cs"]                = (7, "Modal Settings dialog with no WebView2; its boxes open over itself."),
        ["Views/SettingsImportedWindow.xaml.cs"]        = (1, "No WebView2; its box opens over itself."),
        ["Views/SoundGalleryWindow.xaml.cs"]            = (1, "No WebView2; its dialog opens over itself."),
        ["Views/SoundTutorialWindow.xaml.cs"]           = (1, "No WebView2; its dialog opens over itself."),
        ["Views/SpellCheckDialog.xaml.cs"]              = (1, "Opened from compose, which hosts no WebView2 body."),
        ["Views/ThemeManagerWindow.xaml.cs"]            = (5, "No WebView2; its boxes open over itself."),
        ["Views/UiProbeDriver.cs"]                      = (1, "ui-probe only (#180): opens a dialog to capture it, never in normal use."),
        ["Views/UnifiedRulesWindow.xaml.cs"]            = (2, "No WebView2; its boxes open over itself."),
        ["Views/ViewManagerWindow.xaml.cs"]             = (1, "No WebView2; its key capture dialog opens over itself."),
        ["Views/WatchedConversationsWindow.xaml.cs"]    = (1, "No WebView2; its box opens over itself."),
    };

    /// <summary>The files that must have no unrouted modal at all: the WebView2 hosts and their helpers.</summary>
    [Theory]
    [InlineData("Views/MainWindow.xaml.cs")]
    [InlineData("Views/MainWindow.SettingsTransfer.cs")]
    [InlineData("Views/MessageWindow.xaml.cs")]
    [InlineData("Views/FocusDirectedWindow.cs")]
    [InlineData("Views/FocusDirectedWindow.Page.cs")]
    [InlineData("Views/MarkdownPreviewWindow.xaml.cs")]
    [InlineData("Views/MessageSaveUi.cs")]
    [InlineData("Views/FailureReport.cs")]
    [InlineData("App.xaml.cs")]
    public void TheMessageBodyWindowsAndApp_RouteEveryModalThroughSafeModal(string relativePath)
    {
        var unrouted = UnroutedModals(File.ReadAllText(SourcePath(relativePath)));
        Assert.True(unrouted.Count == 0,
            $"{relativePath} shows a modal without SafeModal at line(s) {string.Join(", ", unrouted)}.");
    }

    [Fact]
    public void EveryModalInTheApp_IsRoutedOrAllowlistedWithItsCount()
    {
        var failures = new List<string>();
        var root = SourcePath("");
        foreach (var path in SourceFiles())
        {
            var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            if (relative.Equals("Views/SafeModal.cs", StringComparison.OrdinalIgnoreCase)) continue;
            var unrouted = UnroutedModals(File.ReadAllText(path));
            if (unrouted.Count == 0) continue;
            if (!Allowlist.TryGetValue(relative, out var entry))
                failures.Add($"{relative}: line(s) {string.Join(", ", unrouted)} (not allowlisted)");
            else if (unrouted.Count != entry.Sites)
                failures.Add($"{relative}: {unrouted.Count} sites at line(s) {string.Join(", ", unrouted)}, allowlisted for {entry.Sites}");
        }
        Assert.True(failures.Count == 0,
            "Modal shown without SafeModal (route it through SafeModal, or allowlist the file with its count and a reason):\n" +
            string.Join("\n", failures));
    }

    /// <summary>A WebView2 element in XAML: the stock control or QuickMail's MessageBodyWebView.</summary>
    private const string WebView2Host = @"<\w+:(?:WebView2|MessageBodyWebView)\b";

    /// <summary>The host check still sees every window that shows a message body.</summary>
    [Theory]
    [InlineData("Views/MainWindow.xaml")]
    [InlineData("Views/MessageWindow.xaml")]
    [InlineData("Views/MarkdownPreviewWindow.xaml")]
    public void TheWebView2HostCheckFindsTheMessageWindows(string relative) =>
        Assert.Matches(WebView2Host, XamlSource.ReadAllText(SourcePath(relative)));

    [Fact]
    public void TheAllowlist_IsCurrentAndKeepsOutWebView2Hosts()
    {
        foreach (var (relative, entry) in Allowlist)
        {
            var path = SourcePath(relative);
            Assert.True(File.Exists(path), $"Allowlisted {relative} no longer exists; take it off the list.");
            Assert.False(string.IsNullOrWhiteSpace(entry.Reason), $"{relative} is allowlisted without a reason.");
            Assert.True(entry.Sites > 0, $"{relative} is allowlisted for no sites.");

            var xaml = path.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase) ? path[..^3] : null;
            var hostsWebView2 = xaml is not null && File.Exists(xaml)
                                && Regex.IsMatch(XamlSource.ReadAllText(xaml), WebView2Host);
            Assert.False(hostsWebView2,
                $"{relative} hosts a WebView2, so its modals must go through SafeModal, not the allowlist.");
        }
    }

    private static IEnumerable<string> SourceFiles()
    {
        var sep = Path.DirectorySeparatorChar;
        return Directory.GetFiles(SourcePath(""), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase)
                        && !p.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);
    }

    // ── The scanner, tested on its own so a blind spot cannot pass silently ─────────────────────────

    [Theory]
    [InlineData("dialog.ShowDialog();", 1)]
    [InlineData("MessageBox.Show(this, \"x\");", 1)]
    [InlineData("new AboutDialog { Owner = this }\n    .ShowDialog();", 1)]
    [InlineData("Dispatcher.InvokeAsync(win.ShowDialog);", 1)]
    [InlineData("Func<bool?> show = dialog.ShowDialog;", 1)]
    [InlineData("SafeModal.ShowDialog(dialog);", 0)]
    [InlineData("SafeModal.ShowDialog(dlg, this);", 0)]
    [InlineData("SafeModal.MessageBox(this, \"x\");", 0)]
    [InlineData("if (SafeModal.Run(() => dialog.ShowDialog()) != true) return;", 0)]
    [InlineData("SafeModal.Run(dialog.ShowDialog);", 0)]
    [InlineData("// dialog.ShowDialog();", 0)]
    [InlineData("/* MessageBox.Show(x) */ var a = 1;", 0)]
    [InlineData("var s = \"MessageBox.Show(\";", 0)]
    [InlineData("var s = @\"a \"\"quoted\"\" .ShowDialog(\";", 0)]
    [InlineData("var s = $\"{x} .ShowDialog( {y}\";", 0)]
    [InlineData("var s = \"\"\"\n  raw \" MessageBox.Show( \"\n  \"\"\";", 0)]
    [InlineData("var c = '\"'; dialog.ShowDialog();", 1)]
    [InlineData("SafeModal.Run(() => 1); dialog.ShowDialog();", 1)]
    [InlineData("palette.ShowDialogue();", 0)]
    public void TheScanner_FindsOnlyRealUnroutedCalls(string code, int expected)
    {
        Assert.Equal(expected, UnroutedModals(code).Count);
    }

    /// <summary>Line numbers of modal calls, or method groups, not routed through SafeModal.</summary>
    internal static List<int> UnroutedModals(string source)
    {
        var code = BlankCommentsAndStrings(source);
        var hits = new List<int>();
        foreach (Match m in Regex.Matches(code, @"MessageBox\s*\.\s*Show\b|\.\s*ShowDialog\b"))
        {
            var before = code[..m.Index];
            if (Regex.IsMatch(before, @"SafeModal\s*$")) continue;                 // SafeModal.ShowDialog
            var statementStart = before.LastIndexOfAny([';', '{', '}']) + 1;
            if (Regex.IsMatch(code[statementStart..m.Index], @"SafeModal\s*\.\s*Run\s*\(")) continue;
            hits.Add(before.Count(c => c == '\n') + 1);
        }
        return hits;
    }


    /// <summary>
    /// The source with every comment and string or character literal replaced by spaces (newlines kept,
    /// so line numbers hold). Handles //, /* */, "…", @"…", $"…", $@"…", raw """…""" and '…'.
    /// </summary>
    internal static string BlankCommentsAndStrings(string s)
    {
        var sb = new StringBuilder(s.Length);
        var i = 0;
        void Blank(int end)
        {
            for (; i < end && i < s.Length; i++) sb.Append(s[i] == '\n' ? '\n' : ' ');
        }

        while (i < s.Length)
        {
            var c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                var end = s.IndexOf('\n', i);
                Blank(end < 0 ? s.Length : end);
                continue;
            }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                Blank(end < 0 ? s.Length : end + 2);
                continue;
            }
            if (c == '\'')
            {
                var j = i + 1;
                while (j < s.Length && s[j] != '\'' && s[j] != '\n') j += s[j] == '\\' ? 2 : 1;
                Blank(j + 1);
                continue;
            }
            // String literals, with any $ and @ prefixes.
            var p = i;
            var verbatim = false;
            while (p < s.Length && (s[p] == '$' || s[p] == '@'))
            {
                if (s[p] == '@') verbatim = true;
                p++;
            }
            if (p < s.Length && s[p] == '"' && (p == i || IsPrefixStart(s, i)))
            {
                var quotes = 0;
                while (p + quotes < s.Length && s[p + quotes] == '"') quotes++;
                if (quotes >= 3)
                {
                    // Raw string: ends at the same run of quotes.
                    var close = s.IndexOf(new string('"', quotes), p + quotes, StringComparison.Ordinal);
                    Blank(close < 0 ? s.Length : close + quotes);
                    continue;
                }
                var j = p + 1;
                while (j < s.Length)
                {
                    if (verbatim)
                    {
                        if (s[j] == '"')
                        {
                            if (j + 1 < s.Length && s[j + 1] == '"') { j += 2; continue; }
                            break;
                        }
                        j++;
                    }
                    else
                    {
                        if (s[j] == '\\') { j += 2; continue; }
                        if (s[j] == '"' || s[j] == '\n') break;
                        j++;
                    }
                }
                Blank(j + 1);
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    /// <summary>A $ or @ prefix starts a literal only where an identifier could not be continuing.</summary>
    private static bool IsPrefixStart(string s, int i) => i == 0 || !(char.IsLetterOrDigit(s[i - 1]) || s[i - 1] == '_');

    private static string SourcePath(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return Path.Combine(dir.FullName, "QuickMail", relativePath.Replace('/', Path.DirectorySeparatorChar));
        }
        throw new InvalidOperationException($"Repo source tree not found from {AppContext.BaseDirectory}.");
    }
}
