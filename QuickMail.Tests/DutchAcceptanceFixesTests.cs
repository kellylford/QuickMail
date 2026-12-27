using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// What acceptance testing of the Dutch test build found (#1313): the Inbox named in English, a
/// message with no subject titled in English, and Settings tab names that don't contain the visible
/// word. Each is worded when shown, while what is stored stays English or path-based.
/// Windowless: only models, helpers, view models without windows, the local store and the XAML text.
/// </summary>
public class DutchAcceptanceFixesTests : IDisposable
{
    private const string DutchInbox = "Postvak IN";
    private const string DutchNoSubject = "(geen onderwerp)";

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"qm-nl-accfix-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
        GC.SuppressFinalize(this);
    }

    private static T InUi<T>(string ui, Func<T> body)
    {
        var (oldUi, oldFormat) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ui);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (oldUi, oldFormat); }
    }

    private static T Dutch<T>(Func<T> body) => InUi("nl-NL", body);
    private static T English<T>(Func<T> body) => InUi("en-US", body);

    // The Inbox as each backend reports it: IMAP's INBOX and POP3's built-in Inbox are named
    // "Inbox" by QuickMail itself.
    private static MailFolderModel ImapInbox(Guid account) => new()
    {
        AccountId = account, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox, UnreadCount = 3,
    };

    private static MailFolderModel Pop3Inbox(Guid account) => new()
    {
        AccountId = account, FullName = "Inbox", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox,
    };

    // ── The Inbox ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheDutchTranslationOfTheInboxIsTheTranslatorsWord()
    {
        Assert.Equal("Inbox", English(() => Strings.Folder_InboxName));
        Assert.Equal(DutchInbox, Dutch(() => Strings.Folder_InboxName));
    }

    [Fact]
    public void TheImapAndPop3InboxReadPostvakInInDutchWhileTheirStoredNameStaysInbox()
    {
        var account = Guid.NewGuid();
        foreach (var inbox in new[] { ImapInbox(account), Pop3Inbox(account) })
        {
            Assert.Equal(DutchInbox, Dutch(() => inbox.ShownName));
            Assert.Equal("Inbox", English(() => inbox.ShownName));
            Assert.Equal("Inbox", inbox.DisplayName);
        }
        Assert.Equal("Postvak IN, 3 ongelezen berichten", Dutch(() => ImapInbox(account).AutomationName));
    }

    [Fact]
    public void AMicrosoft365InboxKeepsTheNameItsMailboxGivesIt()
    {
        // Graph's FullName is an opaque id, and its Inbox's name comes from the mailbox.
        var graph = new MailFolderModel
        {
            AccountId = Guid.NewGuid(), FullName = "AQMkADAwATM0MDAAMS1iNTcwLWI2NTEtMDACLTAwCgAuAAAD", ParentId = "root",
            DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox,
        };
        Assert.Equal("Inbox", Dutch(() => graph.ShownName));
    }

    [Fact]
    public void AUserFolderThatIsOnlyCalledInboxSomewhereElseKeepsItsName()
    {
        var nested = new MailFolderModel { AccountId = Guid.NewGuid(), FullName = "Clients/Inbox", DisplayName = "Inbox" };
        Assert.Equal("Inbox", Dutch(() => nested.ShownName));
    }

    [Fact]
    public void TheFolderTreeShowsAndSpeaksTheInboxInDutch()
    {
        var account = Guid.NewGuid();
        var folders = new List<MailFolderModel>
        {
            ImapInbox(account),
            new() { AccountId = account, FullName = "INBOX/Receipts", DisplayName = "Receipts" },
        };
        var roots = Dutch(() => FolderTreeBuilder.Build(folders));
        var inbox = roots.Single(n => n.Folder?.FullName == "INBOX");
        Assert.Equal(DutchInbox, inbox.Label);
        Assert.Equal("Postvak IN, 3 ongelezen berichten", Dutch(() => inbox.AutomationName));
        Assert.Equal("Receipts", Assert.Single(inbox.Children).Label);
        Assert.Equal("Inbox", English(() => FolderTreeBuilder.Build(folders)).Single(n => n.Folder?.FullName == "INBOX").Label);
    }

    [Fact]
    public void ThePop3TreeAndPathsNameTheInboxInDutch()
    {
        var account = Guid.NewGuid();
        var inbox = Pop3Inbox(account);
        var lists = new MailFolderModel { AccountId = account, FullName = "folder-1", DisplayName = "Lists", ParentId = "Inbox" };
        var byId = new Dictionary<string, MailFolderModel> { ["Inbox"] = inbox, ["folder-1"] = lists };

        Assert.Equal(DutchInbox, Dutch(() => FolderPaths.Build(inbox, byId)));
        Assert.Equal("Postvak IN/Lists", Dutch(() => FolderPaths.Build(lists, byId)));
        Assert.Equal("Inbox/Lists", English(() => FolderPaths.Build(lists, byId)));
        Assert.Equal(DutchInbox, Dutch(() => FolderTreeBuilder.Build([inbox, lists])).Single().Label);
    }

    [Fact]
    public void AMessagesLocationNamesTheInboxInDutch()
    {
        var account = Guid.NewGuid();
        var folders = new List<MailFolderModel>
        {
            ImapInbox(account),
            new() { AccountId = account, FullName = "INBOX/Receipts", DisplayName = "Receipts" },
        };
        Assert.Equal(DutchInbox, Dutch(() => FolderPaths.Describe("INBOX", folders, "Inbox")));
        Assert.Equal("Postvak IN/Receipts", Dutch(() => FolderPaths.Describe("INBOX/Receipts", folders, "Receipts")));
        // Before the folder list is known: from the path, never from the stored English name.
        Assert.Equal(DutchInbox, Dutch(() => FolderPaths.Describe("INBOX", null, "Inbox")));
        Assert.Equal(DutchInbox, Dutch(() => FolderPaths.Describe("Inbox", null, "Inbox")));
        Assert.Equal("Inbox", English(() => FolderPaths.Describe("INBOX", null, "Inbox")));
    }

    [Fact]
    public void ARowsLocationAndItsSpeechNameTheInboxInDutch()
    {
        var account = Guid.NewGuid();
        var cached = new Dictionary<Guid, List<MailFolderModel>> { [account] = [ImapInbox(account)] };
        var message = new MailMessageSummary { AccountId = account, FolderName = "INBOX" };
        Dutch(() =>
        {
            // The table ApplyFolderDisplayNames builds from the folder cache, then the stamping.
            MainViewModel.StampFolderDisplayNames([message], qualifyAccount: true,
                new Dictionary<Guid, string> { [account] = "Contoso" },
                MainViewModel.ShownFolderNames(cached));
            return 0;
        });
        Assert.Equal("Contoso -- Postvak IN", message.FolderDisplayName);
    }

    [Fact]
    public void AFolderSearchFindsTheInboxByEitherNameInDutch()
    {
        var account = Guid.NewGuid();
        var inbox = ImapInbox(account);
        var names = Dutch(() => new Dictionary<(Guid, string), string> { [(account, "INBOX")] = MainViewModel.FolderSearchNames(inbox) });
        // A row in All Inboxes, stamped with its location in Dutch.
        var row = new MailMessageSummary { AccountId = account, FolderName = "INBOX", FolderDisplayName = "Contoso -- Postvak IN" };
        var text = MainViewModel.FolderSearchText(row, names);
        Assert.Contains("inbox", text, StringComparison.OrdinalIgnoreCase);       // a search saved in English
        Assert.Contains("postvak in", text, StringComparison.OrdinalIgnoreCase);  // what a Dutch user sees
        // A row with no stamp, in the folder itself.
        var plain = new MailMessageSummary { AccountId = account, FolderName = "INBOX" };
        Assert.Equal("Inbox\nPostvak IN", MainViewModel.FolderSearchText(plain, names));
        // Other folders have one name.
        var receipts = new MailFolderModel { AccountId = account, FullName = "INBOX/Receipts", DisplayName = "Receipts" };
        Assert.Equal("Receipts", Dutch(() => MainViewModel.FolderSearchNames(receipts)));
    }

    [Fact]
    public void TheFolderPickerNamesTheInboxInPathsInDutch()
    {
        var account = Guid.NewGuid();
        var none = new Dictionary<string, MailFolderModel>();
        var receipts = new MailFolderModel { AccountId = account, FullName = "INBOX/Receipts", DisplayName = "Receipts" };
        Assert.Equal(DutchInbox, Dutch(() => FolderPaths.Build(ImapInbox(account), none)));
        Assert.Equal("Postvak IN/Receipts", Dutch(() => FolderPaths.Build(receipts, none)));
        // A folder with no kind keeps its name, even one called like a special folder, as does a
        // user's own folder (special folders: SpecialFolderNamesTests).
        Assert.Equal("Archive", Dutch(() => FolderPaths.Build(new MailFolderModel { AccountId = account, FullName = "Archive", DisplayName = "Archive" }, none)));
        Assert.Equal("Projects", Dutch(() => FolderPaths.Build(new MailFolderModel { AccountId = account, FullName = "Projects", DisplayName = "Projects" }, none)));
    }

    [Fact]
    public void ASavedViewsStoredInboxNameIsShownInDutch()
    {
        Assert.Equal(DutchInbox, Dutch(() => FolderPaths.Shown("INBOX", "Inbox")));
        Assert.Equal("Receipts", Dutch(() => FolderPaths.Shown("INBOX/Receipts", "Receipts")));
    }

    [Fact]
    public void TheStartupFolderIsShownInDutchButStoredInEnglish()
    {
        var account = Guid.NewGuid().ToString();
        Assert.Equal(DutchInbox, Dutch(() => StartupFolderMigration.ShownLabel("INBOX", account, "Inbox")));
        Assert.Equal("Inbox", English(() => StartupFolderMigration.ShownLabel("INBOX", account, "Inbox")));
        Assert.Equal("Receipts", Dutch(() => StartupFolderMigration.ShownLabel("INBOX/Receipts", account, "Receipts")));
    }

    [Fact]
    public async Task TheCacheKeepsTheInboxAsInboxWhateverTheUiLanguage()
    {
        Directory.CreateDirectory(_tempDir);
        var store = new LocalStoreService(new ProfileContext(_tempDir));
        store.Initialize();
        var account = Guid.NewGuid();

        // Only this test's own culture: it flows across the awaits, and the process-wide default
        // would leak Dutch into tests running alongside.
        var oldUi = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("nl-NL");
        try
        {
            await store.SaveFoldersAsync(account, [ImapInbox(account)]);
            var loaded = await store.LoadFoldersAsync();
            var inbox = Assert.Single(loaded[account]);
            Assert.Equal("INBOX", inbox.FullName);
            Assert.Equal("Inbox", inbox.DisplayName);
            Assert.Equal(DutchInbox, inbox.ShownName);
        }
        finally
        {
            CultureInfo.CurrentUICulture = oldUi;
        }
    }

    // ── A message with no subject ─────────────────────────────────────────────

    [Fact]
    public void AMessageWindowForAMessageWithNoSubjectIsTitledInDutch()
    {
        var vm = new MessageWindowViewModel
        {
            SelectedMessage = new MailMessageSummary { Subject = SubjectText.NoSubjectStored },
        };
        Assert.Equal(DutchNoSubject, Dutch(() => vm.WindowTitle));

        vm.MessageDetail = new MailMessageDetail { Subject = SubjectText.NoSubjectStored };
        Assert.Equal(DutchNoSubject, Dutch(() => vm.WindowTitle));
        Assert.Equal(DutchNoSubject, Dutch(() => vm.MessageDetail.SubjectDisplay));
        Assert.Equal("(no subject)", English(() => vm.WindowTitle));
        // A real subject is shown as it is.
        vm.MessageDetail = new MailMessageDetail { Subject = "Lunch" };
        Assert.Equal("Lunch", Dutch(() => vm.WindowTitle));
    }

    [Fact]
    public void TheBodyOfAMessageWithNoSubjectIsTitledInDutch()
    {
        var plain = Dutch(() => MessageBodyHtmlBuilder.BuildPlainTextHtmlDocument(SubjectText.NoSubjectStored, "Hello", null));
        Assert.Contains("<title>(geen onderwerp)</title>", plain, StringComparison.Ordinal);

        var html = Dutch(() => MessageBodyHtmlBuilder.TryBuildSanitizedHtmlDocument(SubjectText.NoSubjectStored, "<p>Hello</p>", out var doc)
            ? doc : string.Empty);
        Assert.Contains("<title>(geen onderwerp)</title>", html, StringComparison.Ordinal);

        var lunch = Dutch(() => MessageBodyHtmlBuilder.BuildPlainTextHtmlDocument("Lunch", "Hello", null));
        Assert.Contains("<title>Lunch</title>", lunch, StringComparison.Ordinal);
    }

    [Fact]
    public void FocusOnTheBodyOfAMessageWithNoSubjectIsSpokenInDutch()
    {
        var label = Dutch(() => MessageBodyFocus.Label(SubjectText.NoSubjectStored));
        Assert.Equal("Berichttekst. " + DutchNoSubject, label);

        Assert.EndsWith(". Lunch", Dutch(() => MessageBodyFocus.Label("Lunch")), StringComparison.Ordinal);
        Assert.Equal("Message body. (no subject)", InUi("en", () => MessageBodyFocus.Label(SubjectText.NoSubjectStored)));
    }

    [Fact]
    public void AMessageWithNoSubjectIsSavedUnderAnEnglishFileNameInDutch()
    {
        var message = new MailMessageSummary
        {
            Subject = SubjectText.NoSubjectStored, From = "Sam Patel <sam@example.com>",
            Date = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
        };
        var name = Dutch(() => MessageExport.BuildFileName(message, MessageSaveFormat.Eml));
        Assert.StartsWith("No subject - Sam Patel - ", name, StringComparison.Ordinal);
        Assert.DoesNotContain("onderwerp", name, StringComparison.OrdinalIgnoreCase);
    }

    // ── Settings tab names ────────────────────────────────────────────────────

    private static readonly Regex TabItem = new(@"<TabItem\b[^>]*>", RegexOptions.Singleline);
    private static readonly Regex HeaderKey = new(@"\bHeader=""\{x:Static res:Strings\.(\w+)\}""");
    private static readonly Regex NameKey = new(@"\bAutomationProperties\.Name=""\{x:Static res:Strings\.(\w+)\}""");

    public static TheoryData<string> Languages => new() { "en-US", "nl-NL" };

    /// <summary>
    /// A tab's screen reader name contains its visible text as a whole word, in every language, so
    /// speech input can reach it by what it shows (WCAG label in name).
    /// </summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryTabsNameContainsItsVisibleText(string language)
    {
        var views = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views");
        var culture = CultureInfo.GetCultureInfo(language);
        var checkedTabs = 0;
        var failures = new List<string>();
        foreach (var file in Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories))
        {
            foreach (Match tab in TabItem.Matches(File.ReadAllText(file)))
            {
                var header = HeaderKey.Match(tab.Value);
                var name = NameKey.Match(tab.Value);
                if (!header.Success || !name.Success) continue;
                var visible = Strings.ResourceManager.GetString(header.Groups[1].Value, culture)!.Replace("_", "", StringComparison.Ordinal);
                var spoken = Strings.ResourceManager.GetString(name.Groups[1].Value, culture)!;
                checkedTabs++;
                if (!Regex.IsMatch(spoken, @"(?<!\w)" + Regex.Escape(visible) + @"(?!\w)", RegexOptions.IgnoreCase))
                    failures.Add($"{Path.GetFileName(file)}: {header.Groups[1].Value} \"{visible}\" / {name.Groups[1].Value} \"{spoken}\"");
            }
        }
        Assert.True(checkedTabs >= 10, $"Only {checkedTabs} tabs found; the scan may not be reading the XAML.");
        Assert.True(failures.Count == 0, "Tab names without their visible text: " + string.Join(" | ", failures));
    }

    private static readonly Regex GroupElement = new(@"<(?:GroupBox|Expander|HeaderedContentControl)\b[^>]*>", RegexOptions.Singleline);

    /// <summary>
    /// Groups whose English name doesn't contain the English header. English wording isn't changed
    /// here; each entry waits on a decision about the English text. Keyed by language and header key.
    /// </summary>
    private static readonly HashSet<string> GroupLabelInNameAllowlist = new(StringComparer.Ordinal)
    {
        "en-US:ServerRule_Advanced",                    // "Advanced conditions & actions" / "Advanced conditions and actions"
        "en-US:Settings_Sync",                          // "Sync" / "Synchronization settings"
        "en-US:Settings_MailActions",                   // "Mail Actions" / "Mail action settings"
        "en-US:Settings_Notifications",                 // "Notifications" / "Notification settings"
        "en-US:Settings_ScreenReaderAnnouncements",     // "Screen Reader Announcements" / "Screen reader announcement settings"
        "en-US:Settings_Updates",                       // "Updates" / "Update settings"
        "en-US:Settings_AccountTypes",                  // "Account Types" / "Account type settings"
        "en-US:Settings_DiagnosticsDebug",              // "Diagnostics (debug)" / "Diagnostics settings"
    };

    /// <summary>
    /// A group's screen reader name contains its visible header (without the access-key underscore
    /// or a trailing colon) as a whole word, in every language (WCAG 2.5.3 label in name).
    /// </summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryGroupsNameContainsItsVisibleHeader(string language)
    {
        var views = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views");
        var culture = CultureInfo.GetCultureInfo(language);
        var checkedGroups = 0;
        var failures = new List<string>();
        var seenAllowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories))
        {
            foreach (Match group in GroupElement.Matches(File.ReadAllText(file)))
            {
                var header = HeaderKey.Match(group.Value);
                var name = NameKey.Match(group.Value);
                if (!header.Success || !name.Success) continue;
                checkedGroups++;
                var entry = $"{language}:{header.Groups[1].Value}";
                var allowed = GroupLabelInNameAllowlist.Contains(entry);
                if (allowed) seenAllowed.Add(entry);
                var visible = Strings.ResourceManager.GetString(header.Groups[1].Value, culture)!
                    .Replace("_", "", StringComparison.Ordinal).Trim().TrimEnd(':').TrimEnd();
                var spoken = Strings.ResourceManager.GetString(name.Groups[1].Value, culture)!;
                var contains = Regex.IsMatch(spoken, @"(?<!\w)" + Regex.Escape(visible) + @"(?!\w)", RegexOptions.IgnoreCase);
                if (allowed && contains)
                    failures.Add($"{entry} now passes; remove it from GroupLabelInNameAllowlist");
                else if (!allowed && !contains)
                    failures.Add($"{Path.GetFileName(file)}: {header.Groups[1].Value} \"{visible}\" / {name.Groups[1].Value} \"{spoken}\"");
            }
        }
        foreach (var entry in GroupLabelInNameAllowlist)
            if (entry.StartsWith(language + ":", StringComparison.Ordinal) && !seenAllowed.Contains(entry))
                failures.Add($"{entry} matches no group; remove it from GroupLabelInNameAllowlist");
        Assert.True(checkedGroups >= 20, $"Only {checkedGroups} groups found; the scan may not be reading the XAML.");
        Assert.True(failures.Count == 0, "Group names without their visible header: " + string.Join(" | ", failures));
    }

    /// <summary>
    /// The About window credits the translator by the full name they asked for on #1288, in every
    /// language, and the window shows the line.
    /// </summary>
    [Fact]
    public void AboutCreditsTheTranslatorByFullName()
    {
        Assert.Equal("Translation: Robbert van der Starre", English(() => Strings.About_TranslationCredit));
        Assert.Equal("Vertaling: Robbert van der Starre", Dutch(() => Strings.About_TranslationCredit));
        var xaml = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "AboutDialog.xaml"));
        Assert.Contains("res:Strings.About_TranslationCredit", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDutchMessageOpenModeGroupIsNamedByItsLabel()
    {
        Assert.Equal("Berichten openen in", Dutch(() => Strings.Settings_MessageOpenModeSettingsName));
    }

    [Fact]
    public void TheDutchGeneralAndAdvancedTabsAreNamedByTheirVisibleWord()
    {
        Assert.Equal("Algemeen", Dutch(() => Strings.Settings_GeneralSettingsName));
        Assert.Equal("Geavanceerd", Dutch(() => Strings.Settings_AdvancedSettingsName));
    }

    [Fact]
    public void TheDutchEmailFormatNameHasNoTranslatorNoteInIt()
    {
        Assert.Equal("E-mailbericht", Dutch(() => Strings.MessageSaveFormat_Eml));
    }
}
