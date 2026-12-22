using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using QuickMail.Resources;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Access keys in every translation (#1313). The English resx comments say which strings share a
/// menu, a window or a Settings tab; for each Strings.&lt;culture&gt;.resx this reads the strings as that
/// culture shows them (its own, or the English it falls back to) and checks that no two siblings
/// share a letter unless they already do in English. A clash the English already has isn't this
/// translation's: some are two controls never shown together, and any other is for the English
/// tests to catch. Windowless: it reads the resources, not the XAML.
/// </summary>
public class LocalizedAccessKeyTests
{
    private static string ResourcesDir() =>
        Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Resources");

    /// <summary>Every culture with a Strings.&lt;culture&gt;.resx beside the English one.</summary>
    public static TheoryData<string> Cultures()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(ResourcesDir(), "Strings.*.resx").Order(StringComparer.Ordinal))
            data.Add(Path.GetFileNameWithoutExtension(file)["Strings.".Length..]);
        return data;
    }

    /// <summary>
    /// Clashes a translation is known to have, awaiting the translator's choice of letter. Each is
    /// "culture|group|key|key" with the keys in resx order. The test fails on a clash missing from
    /// this list, and on a listed clash that is gone, so the list stays true.
    /// </summary>
    private static readonly HashSet<string> KnownClashes = new(StringComparer.Ordinal)
    {
        // None. The Dutch Save As and Print clashed with Reply All and Forward in the message
        // context menu until the translator moved them to S and U (#1288, 2026-12-21).
    };

    private sealed record Entry(string Key, string English, string Comment);

    private static List<Entry> EnglishEntries()
    {
        var resx = XDocument.Load(Path.Combine(ResourcesDir(), "Strings.resx"));
        return resx.Root!.Elements("data")
            .Select(d => new Entry((string)d.Attribute("name")!, (string?)d.Element("value") ?? "", (string?)d.Element("comment") ?? ""))
            .ToList();
    }

    private static readonly Regex UsedIn = new(@"Used in: (.*?)\.(?:\s|$)", RegexOptions.CultureInvariant);
    private static readonly Regex Among = new(@"unique among these: (.*?)\.(?:\s|$)", RegexOptions.CultureInvariant);
    private static readonly Regex SettingsTab = new(@"^Settings(?: window)?, ([A-Z][\w ]*?) tab\b", RegexOptions.CultureInvariant);

    /// <summary>
    /// The sibling groups the English comments name: each menu in the main window ("Used in:
    /// Main menu &gt; File, MenuItem"), each list given as "unique among these: …", each Settings tab
    /// together with the Save and Cancel buttons (they work on every tab; the tab headers have no
    /// access keys), and
    /// the Add Account window.
    /// </summary>
    internal static Dictionary<string, List<string>> Groups()
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string group, string key)
        {
            if (!groups.TryGetValue(group, out var keys)) groups[group] = keys = [];
            if (!keys.Contains(key)) keys.Add(key);
        }

        var settingsEverywhere = new List<string>();
        var settingsTabs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var e in EnglishEntries().Where(e => e.English.Contains('_') && !IsSettingsTabHeader(e)))
        {
            var usedIn = UsedIn.Match(e.Comment);
            if (usedIn.Success)
                foreach (var place in usedIn.Groups[1].Value.Split("; "))
                {
                    var comma = place.LastIndexOf(", ", StringComparison.Ordinal);
                    if (comma > 0 && place[(comma + 2)..] == "MenuItem")
                        Add("Main window: " + place[..comma], e.Key);
                }

            // A control on screen with two sets at different times names both.
            foreach (Match among in Among.Matches(e.Comment))
                Add("Among: " + among.Groups[1].Value, e.Key);

            if (e.Comment.StartsWith("Settings window, buttons at the bottom", StringComparison.Ordinal))
                settingsEverywhere.Add(e.Key);
            else if (SettingsTab.Match(e.Comment) is { Success: true } tab)
            {
                if (!settingsTabs.TryGetValue(tab.Groups[1].Value, out var keys)) settingsTabs[tab.Groups[1].Value] = keys = [];
                keys.Add(e.Key);
            }

            if (e.Key.StartsWith("AddAccount_", StringComparison.Ordinal)) Add("Add Account window", e.Key);
        }

        foreach (var key in settingsEverywhere) Add("Settings: buttons", key);
        foreach (var (tab, keys) in settingsTabs)
        {
            if (tab != "General")
            {
                foreach (var key in settingsEverywhere.Concat(keys)) Add($"Settings: {tab} tab", key);
                continue;
            }
            // The General tab has more labeled controls than letters, so letters repeat across it,
            // in English as in Dutch; a repeated letter moves focus to each match in turn. Letters
            // are unique within each group, and none matches Save or Cancel (decided 2026-12-21,
            // #1288). The group headings have no access key (#1437): a heading sharing a letter
            // with a control trapped the turn at the heading. A control outside every group is
            // checked against Save and Cancel only.
            var entries = EnglishEntries().ToDictionary(e => e.Key, StringComparer.Ordinal);
            foreach (var key in keys)
            {
                var group = GeneralTabGroup.Match(entries[key].Comment) is { Success: true } m ? m.Groups[1].Value : null;
                var name = group is null ? $"Settings: General tab, {key}" : $"Settings: General tab, {group} group";
                foreach (var shared in settingsEverywhere) Add(name, shared);
                Add(name, key);
            }
        }
        return groups;
    }

    private static readonly Regex GeneralTabGroup = new(@"^Settings(?: window)?, General tab, ([A-Z][\w ]*?) group:", RegexOptions.CultureInvariant);

    /// <summary>
    /// A Settings tab header. Tabs take no access key (Ctrl+Tab moves between them), so a
    /// translation adds no underscore and tab headers take part in no clash check.
    /// </summary>
    private static bool IsSettingsTabHeader(Entry e) =>
        e.Comment.StartsWith("Settings window: tab name", StringComparison.Ordinal);

    // The access key: the character after the first single underscore, or null.
    private static char? AccessKey(string text)
    {
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] != '_') continue;
            if (text[i + 1] == '_') { i++; continue; }
            return char.ToUpperInvariant(text[i + 1]);
        }
        return null;
    }

    [Fact]
    public void TheCommentsNameTheGroupsThisTestRelies()
    {
        var groups = Groups();
        // The main menu bar and its menus, the view mode lists and every Settings tab.
        Assert.True(groups.TryGetValue("Main window: Main menu", out var bar) && bar.Count >= 6, "The main menu bar was not found in the resx comments.");
        Assert.Contains("Main window: Main menu > File", groups.Keys);
        Assert.Contains("Main window: Main menu > Message", groups.Keys);
        Assert.Contains(groups.Keys, g => g.StartsWith("Among: ", StringComparison.Ordinal));
        Assert.Equal(8, groups["Among: Agenda, Day, Week, Month, Go To Date, New, Edit, Delete"].Count);   // the calendar toolbar
        foreach (var tab in new[] { "Advanced", "Startup", "Windowing", "Sounds", "Appearance" })
            Assert.Contains($"Settings: {tab} tab", groups.Keys);
        // The General tab is checked per group, each with Save and Cancel. Its headings have no
        // access key (#1437), so they are found by their comments and must be in no group.
        Assert.Contains("Settings_CheckSpellingAsIType", groups["Settings: General tab, Composing group"]);
        Assert.Contains("Settings_EnableCustomAnnouncements", groups["Settings: General tab, Screen Reader Announcements group"]);
        Assert.Contains("Settings_SaveFormat", groups["Settings: General tab, Saving Messages group"]);
        var headings = EnglishEntries().Where(e => e.Comment.StartsWith("Settings window, General tab: group heading.", StringComparison.Ordinal)).ToList();
        Assert.True(headings.Count >= 9, $"Only {headings.Count} General tab group headings were found in the resx comments.");
        Assert.All(headings, h => Assert.Null(AccessKey(h.English)));
        Assert.DoesNotContain(groups.Values.SelectMany(keys => keys), k => headings.Any(h => h.Key == k));
        Assert.True(groups.Keys.Count(g => g.EndsWith(" group", StringComparison.Ordinal) && g.StartsWith("Settings: General tab, ", StringComparison.Ordinal)) >= 9,
            "The General tab's groups were not found in the resx comments.");
        Assert.DoesNotContain("Settings: General tab", groups.Keys);
        // A control outside every group is checked against Save and Cancel only, so a comment that
        // fails to name its group would weaken the check unnoticed. Only the Language box is outside.
        Assert.Equal(["Settings: General tab, Settings_LanguageLabel"],
            groups.Keys.Where(g => g.StartsWith("Settings: General tab, ", StringComparison.Ordinal) && !g.EndsWith(" group", StringComparison.Ordinal)));
        Assert.Contains("Add Account window", groups.Keys);
        Assert.Equal(3, groups["Among: All day, Invite, Save"].Count);   // the appointment editor
        Assert.Equal(10, groups["Among: Not in dictionary, Change to, Suggestions, Change, Change All, Ignore, Ignore All, Add to Dictionary, Read in Context, Close"].Count);   // Spelling
        Assert.Equal(2, groups["Among: What to export, Export"].Count);
        Assert.Equal(3, groups["Among: What will be imported, Accounts, Import and Restart"].Count);
        Assert.Equal(4, groups["Among: Accounts to sign in, Password, Sign In, Copy Report"].Count);
        Assert.Equal(11, groups["Among: Apply, Duplicate, Rename, Delete, Export, Import, Open themes folder, Name, OK, Cancel, Close"].Count);   // Theme Manager
        Assert.Equal(5, groups["Among: Apply View, Edit, Delete, Save As New, Close"].Count);   // View Manager, a view selected
        Assert.Equal(7, groups["Among: Set, Clear, Show all messages, Save, Cancel, Save View, Close"].Count);   // View Manager, editing
    }

    /// <summary>
    /// Strings with an access key that take part in no clash group, each with the reason. Anything
    /// else whose comment talks about its access key must name its siblings in a form
    /// <see cref="Groups"/> reads, or a translation could give two of them the same letter unseen.
    /// </summary>
    private static readonly Dictionary<string, string> Ungrouped = new(StringComparer.Ordinal)
    {
        // Attachment and context menu items whose comments say "unique among its neighbors"
        // without listing them: written before the groups were read from comments.
        ["MainWindow_Save2"] = "attachment context menu; neighbors not listed",
        ["MainWindow_SaveAll"] = "attachment context menu; neighbors not listed",
        ["MainWindow_Open"] = "attachment context menu; neighbors not listed",
        ["MainWindow_Copy"] = "attachment context menu; neighbors not listed",
        ["MainWindow_CopyAll"] = "attachment context menu; neighbors not listed",
        ["MainWindow_DeleteView"] = "folder tree context menu on a saved view; neighbors not listed",
        ["MainWindow_ClearFlagMenu"] = "Flag submenu; its flag names are user data",
        ["MainWindow_ManageFlagsMenu"] = "Flag submenu; its flag names are user data",
        ["RecentFolderMenu_OtherFolder"] = "Move and Copy to Folder submenus; the other items are recent folder names, user data",
        // Alone in their window or menu: nothing to clash with.
        ["MessageWindow_Rules"] = "the only item on the message window's Tools menu",
        ["GoToDate_Go"] = "the Go to date window's only access key",
        ["About_Close"] = "the About window's only access key",
        ["RenameFolder_Rename"] = "the Rename Folder window's only access key",
        ["FlagPicker_ClearFlag"] = "the Select Flag window's only access key",
    };

    [Fact]
    public void EveryAccessKeyTheCommentsDescribeIsInAGroup()
    {
        var grouped = Groups().Values.SelectMany(keys => keys).ToHashSet(StringComparer.Ordinal);
        var entries = EnglishEntries();
        var loose = entries
            .Where(e => AccessKey(e.English) != null && !IsSettingsTabHeader(e)
                        && e.Comment.Contains("access key", StringComparison.OrdinalIgnoreCase)
                        && !grouped.Contains(e.Key) && !Ungrouped.ContainsKey(e.Key))
            .Select(e => e.Key)
            .ToList();
        Assert.True(loose.Count == 0,
            "These access keys are in no clash group; end the comment with \"The underscore marks the access key, which must be unique among these: …\": "
            + string.Join(", ", loose));

        var stale = Ungrouped.Keys.Where(k => grouped.Contains(k) || entries.All(e => e.Key != k)).ToList();
        Assert.True(stale.Count == 0, "No longer ungrouped, take off the Ungrouped list: " + string.Join(", ", stale));
    }

    [Fact]
    public void EnglishHasAResxForEachTranslationToCompareWith() =>
        Assert.NotEmpty(Cultures());

    private readonly ITestOutputHelper _output;

    public LocalizedAccessKeyTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Fails on a clash between two translated strings (the translator's letters), unless listed
    /// in <see cref="KnownClashes"/>. A clash between a translated string and one that still
    /// falls back to English changes as soon as that string is translated, so while a
    /// translation is partial it is written to the test output rather than failing.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cultures))]
    public void ATranslationKeepsEveryAccessKeyAndAddsNoClash(string culture)
    {
        var ci = CultureInfo.GetCultureInfo(culture);
        var entries = EnglishEntries();
        var english = entries.ToDictionary(e => e.Key, e => e.English, StringComparer.Ordinal);
        var tabHeaders = entries.Where(IsSettingsTabHeader).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var translated = XDocument.Load(Path.Combine(ResourcesDir(), $"Strings.{culture}.resx")).Root!
            .Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        string Shown(string key) => Strings.ResourceManager.GetString(key, ci) ?? english[key];
        var mixed = new List<string>();

        var failures = new List<string>();
        foreach (var key in tabHeaders.Where(k => translated.Contains(k) && AccessKey(Shown(k)) != null))
            failures.Add($"{key}: '{Shown(key)}' is a Settings tab header; tab headers have no access key.");
        foreach (var (key, value) in english.Where(kv => AccessKey(kv.Value) != null && !tabHeaders.Contains(kv.Key)))
            if (AccessKey(Shown(key)) == null)
                failures.Add($"{key}: '{Shown(key)}' has no access key; the English '{value}' has one.");
        // And none where the English has none: a Settings group heading with a key traps a repeated
        // letter at the heading (#1437), and anywhere else it is a key no English test checks.
        foreach (var (key, value) in english.Where(kv => translated.Contains(kv.Key) && AccessKey(kv.Value) == null && !tabHeaders.Contains(kv.Key)))
            if (AccessKey(Shown(key)) != null)
                failures.Add($"{key}: '{Shown(key)}' has an access key; the English '{value}' has none.");

        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (group, keys) in Groups())
            for (var i = 0; i < keys.Count; i++)
                for (var j = i + 1; j < keys.Count; j++)
                {
                    var (a, b) = (keys[i], keys[j]);
                    var letter = AccessKey(Shown(a));
                    if (letter == null || letter != AccessKey(Shown(b))) continue;
                    if (AccessKey(english[a]) == AccessKey(english[b])) continue;   // the English already has this clash: not this translation's
                    var message = $"{group}: '{Shown(a)}' ({a}) and '{Shown(b)}' ({b}) both use {letter}.";
                    if (!translated.Contains(a) || !translated.Contains(b))
                    {
                        mixed.Add(message);
                        continue;
                    }
                    var id = $"{culture}|{group}|{a}|{b}";
                    found.Add(id);
                    if (!KnownClashes.Contains(id))
                        failures.Add($"{message} [{id}]");
                }

        _output.WriteLine($"Strings.{culture}.resx: {mixed.Count} clashes with strings not yet translated:");
        foreach (var m in mixed) _output.WriteLine("  " + m);

        foreach (var gone in KnownClashes.Where(c => c.StartsWith(culture + "|", StringComparison.Ordinal) && !found.Contains(c)))
            failures.Add($"Listed as a known clash but no longer one, take it off KnownClashes: {gone}");

        Assert.True(failures.Count == 0, $"Access keys in Strings.{culture}.resx:\n" + string.Join("\n", failures));
    }
}
