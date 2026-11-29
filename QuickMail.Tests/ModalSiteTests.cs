using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Every modal QuickMail shows from a window that may host a WebView2 message body goes through
/// <c>SafeModal</c>, which moves focus out of the body first (#1123). A modal loop over a focused WebView2
/// with a screen reader running froze GrabAddresses and crashed the palette (#676). That was fixed site by
/// site four times before this; the test is what keeps it to one mechanism.
///
/// <para>Any <c>MessageBox.Show(</c> or <c>.ShowDialog(</c> in QuickMail/Views or App.xaml.cs fails unless
/// it is <c>SafeModal.ShowDialog(…)</c>, sits inside a <c>SafeModal.Run(…)</c> in the same statement, is
/// in SafeModal.cs itself, or its file is on <see cref="Allowlist"/> with a reason. Comments and string
/// literals (regular, verbatim, interpolated, raw) are blanked before the search, so a mention in either
/// is neither a hit nor an excuse.</para>
/// </summary>
public class ModalSiteTests
{
    /// <summary>
    /// Files whose modals need not go through SafeModal, each with the reason. A window that hosts a
    /// WebView2 belongs here only with that called out (see <see cref="AllowedWebView2Hosts"/>).
    /// </summary>
    private static readonly Dictionary<string, string> Allowlist = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AccountManagerDialog.xaml.cs"]          = "Modal dialog with no WebView2; its boxes open over itself.",
        ["AddAccountDialog.xaml.cs"]              = "Modal dialog with no WebView2; its boxes open over itself.",
        ["AddressBookWindow.xaml.cs"]             = "Opened modally over the main window; no WebView2, its boxes open over itself.",
        ["AdvancedSearchWindow.xaml.cs"]          = "No WebView2; its dialog opens over itself.",
        ["ComposeWindow.xaml.cs"]                 = "Compose hosts no WebView2 body (its editor is WPF). The editor work (#1099) owns this file.",
        ["ComposeWindow.Images.cs"]               = "Compose hosts no WebView2 body. The editor work (#1099) owns this file.",
        ["ConnectionDiagnosticsWindow.xaml.cs"]   = "No WebView2; its boxes open over itself.",
        ["EventEditorWindow.xaml.cs"]             = "Calendar event editor; no WebView2.",
        ["ExportSettingsWindow.xaml.cs"]          = "No WebView2; its boxes open over itself.",
        ["FlagManagerWindow.xaml.cs"]             = "No WebView2; its boxes open over itself.",
        ["FlagPickerWindow.xaml.cs"]              = "No WebView2; its dialog opens over itself.",
        ["FolderPickerWindow.xaml.cs"]            = "No WebView2; its New Folder dialog opens over the picker.",
        ["ForwardAttachmentDialogWindow.xaml.cs"] = "No WebView2; its box opens over itself.",
        ["GoToDateWindow.xaml.cs"]                = "No WebView2; its box opens over itself.",
        ["GroupManagerWindow.xaml.cs"]            = "No WebView2; its box opens over itself.",
        ["ImportSettingsWindow.xaml.cs"]          = "No WebView2; its boxes open over itself.",
        ["MarkdownPreviewWindow.xaml.cs"]         = "Compose's Markdown preview: hosts a WebView2 but has no message-body focus parking yet. Its palette is a follow-up for the editor work (#1099), which owns compose.",
        ["RenameFolderWindow.xaml.cs"]            = "No WebView2; its box opens over itself.",
        ["ReportBugWindow.xaml.cs"]               = "Modeless window with no WebView2; its box opens over itself.",
        ["RowFieldsWindow.xaml.cs"]               = "No WebView2; its palette opens over itself.",
        ["ServerRuleEditorWindow.xaml.cs"]        = "No WebView2; its boxes open over itself.",
        ["SettingsDialog.xaml.cs"]                = "Modal Settings dialog with no WebView2; its boxes open over itself.",
        ["SettingsImportedWindow.xaml.cs"]        = "No WebView2; its box opens over itself.",
        ["SoundGalleryWindow.xaml.cs"]            = "No WebView2; its dialog opens over itself.",
        ["SoundTutorialWindow.xaml.cs"]           = "No WebView2; its dialog opens over itself.",
        ["SpellCheckDialog.xaml.cs"]              = "Opened from compose, which hosts no WebView2 body.",
        ["ThemeManagerWindow.xaml.cs"]            = "No WebView2; its boxes open over itself.",
        ["UiProbeDriver.cs"]                      = "ui-probe only (#180): opens a dialog to capture it, never in normal use.",
        ["UnifiedRulesWindow.xaml.cs"]            = "No WebView2; its boxes open over itself.",
        ["ViewManagerWindow.xaml.cs"]             = "No WebView2; its boxes open over itself.",
        ["WatchedConversationsWindow.xaml.cs"]    = "No WebView2; its box opens over itself.",
    };

    /// <summary>Allowlisted files that do host a WebView2, each knowingly (see its reason above).</summary>
    private static readonly HashSet<string> AllowedWebView2Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "MarkdownPreviewWindow.xaml.cs",
    };

    /// <summary>The files that must have no unrouted modal at all: the WebView2 hosts and their helpers.</summary>
    [Theory]
    [InlineData("Views/MainWindow.xaml.cs")]
    [InlineData("Views/MainWindow.SettingsTransfer.cs")]
    [InlineData("Views/MessageWindow.xaml.cs")]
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
    public void EveryOtherModalInViews_IsRoutedOrItsFileIsAllowlisted()
    {
        var failures = new List<string>();
        foreach (var path in Directory.GetFiles(SourcePath("Views"), "*.cs").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (name.Equals("SafeModal.cs", StringComparison.OrdinalIgnoreCase)) continue;
            var unrouted = UnroutedModals(File.ReadAllText(path));
            if (unrouted.Count > 0 && !Allowlist.ContainsKey(name))
                failures.Add($"{name}: line(s) {string.Join(", ", unrouted)}");
        }
        Assert.True(failures.Count == 0,
            "Modal shown without SafeModal (route it through SafeModal, or allowlist the file with a reason):\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void TheAllowlist_IsCurrentAndKeepsOutWebView2Hosts()
    {
        foreach (var (name, reason) in Allowlist)
        {
            var path = Path.Combine(SourcePath("Views"), name);
            Assert.True(File.Exists(path), $"Allowlisted {name} no longer exists; take it off the list.");
            Assert.False(string.IsNullOrWhiteSpace(reason), $"{name} is allowlisted without a reason.");
            Assert.True(UnroutedModals(File.ReadAllText(path)).Count > 0,
                $"{name} has no unrouted modal any more; take it off the list.");

            var xaml = path.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase) ? path[..^3] : null;
            var hostsWebView2 = xaml is not null && File.Exists(xaml)
                                && Regex.IsMatch(File.ReadAllText(xaml), @"<\w+:WebView2\b");
            if (hostsWebView2)
                Assert.True(AllowedWebView2Hosts.Contains(name),
                    $"{name} hosts a WebView2, so its modals must go through SafeModal, not the allowlist.");
        }
    }

    // ── The scanner, tested on its own so a blind spot cannot pass silently ─────────────────────────

    [Theory]
    [InlineData("dialog.ShowDialog();", 1)]
    [InlineData("MessageBox.Show(this, \"x\");", 1)]
    [InlineData("new AboutDialog { Owner = this }\n    .ShowDialog();", 1)]
    [InlineData("SafeModal.ShowDialog(dialog);", 0)]
    [InlineData("SafeModal.ShowDialog(dlg, this);", 0)]
    [InlineData("SafeModal.MessageBox(this, \"x\");", 0)]
    [InlineData("if (SafeModal.Run(() => dialog.ShowDialog()) != true) return;", 0)]
    [InlineData("// dialog.ShowDialog();", 0)]
    [InlineData("/* MessageBox.Show(x) */ var a = 1;", 0)]
    [InlineData("var s = \"MessageBox.Show(\";", 0)]
    [InlineData("var s = @\"a \"\"quoted\"\" .ShowDialog(\";", 0)]
    [InlineData("var s = $\"{x} .ShowDialog( {y}\";", 0)]
    [InlineData("var s = \"\"\"\n  raw \" MessageBox.Show( \"\n  \"\"\";", 0)]
    [InlineData("var c = '\"'; dialog.ShowDialog();", 1)]
    [InlineData("SafeModal.Run(() => 1); dialog.ShowDialog();", 1)]
    public void TheScanner_FindsOnlyRealUnroutedCalls(string code, int expected)
    {
        Assert.Equal(expected, UnroutedModals(code).Count);
    }

    /// <summary>Line numbers of modal calls not routed through SafeModal.</summary>
    internal static List<int> UnroutedModals(string source)
    {
        var code = BlankCommentsAndStrings(source);
        var hits = new List<int>();
        foreach (Match m in Regex.Matches(code, @"MessageBox\s*\.\s*Show\s*\(|\.\s*ShowDialog\s*\("))
        {
            var before = code[..m.Index];
            if (Regex.IsMatch(before, @"SafeModal\s*$")) continue;                 // SafeModal.ShowDialog(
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
