using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Drafts, Sent, Trash, Junk and Archive are worded in the UI language when shown, as the Inbox is
/// (#1313): a server's English "Sent Items" reads "Verzonden items" in Dutch, and stays "Sent Items"
/// in English. Stored names never change. A Microsoft 365 folder, and a folder the server already
/// names in another language, keep their names. Gmail's All Mail, Important and Starred follow the
/// same rule; Dutch has no words for them yet, so the pseudo-language (qps-ploc) stands in for a
/// language that does. Windowless: models, helpers and the local store.
/// </summary>
public class SpecialFolderNamesTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"qm-nl-special-{Guid.NewGuid():N}");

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

    private static MailFolderModel Imap(string fullName, string name, SpecialFolderKind kind, bool? own = true, int unread = 0) => new()
    {
        AccountId = Guid.Empty, FullName = fullName, DisplayName = name, Kind = kind, IsOwnStandard = own, UnreadCount = unread,
    };

    private static MailFolderModel ImapInbox() => new()
    {
        AccountId = Guid.Empty, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox,
    };

    public static TheoryData<SpecialFolderKind, string, string> ServerNames => new()
    {
        { SpecialFolderKind.Drafts,  "Drafts",           "Concepten" },
        { SpecialFolderKind.Sent,    "Sent",             "Verzonden items" },
        { SpecialFolderKind.Sent,    "Sent Items",       "Verzonden items" },
        { SpecialFolderKind.Sent,    "Sent Mail",        "Verzonden items" },
        { SpecialFolderKind.Sent,    "Sent Messages",    "Verzonden items" },
        { SpecialFolderKind.Trash,   "Trash",            "Prullenbak" },
        { SpecialFolderKind.Trash,   "Deleted Items",    "Prullenbak" },
        { SpecialFolderKind.Trash,   "Deleted Messages", "Prullenbak" },
        { SpecialFolderKind.Trash,   "Bin",              "Prullenbak" },
        { SpecialFolderKind.Junk,    "Junk",             "Ongewenste e-mail" },
        { SpecialFolderKind.Junk,    "Junk E-mail",      "Ongewenste e-mail" },
        { SpecialFolderKind.Junk,    "Junk Email",       "Ongewenste e-mail" },
        { SpecialFolderKind.Junk,    "Spam",             "Ongewenste e-mail" },
        { SpecialFolderKind.Junk,    "junk email",       "Ongewenste e-mail" },   // any letter case
        { SpecialFolderKind.Archive, "Archive",          "Archief" },
        { SpecialFolderKind.Archive, "Archives",         "Archief" },
    };

    [Fact]
    public void TheDutchWordsAreTheTranslatorsOwn()
    {
        // From Settings_AlsoKeepsTheTextOfMessages and Settings_AddsPOP3SMTPToTheConnection.
        Assert.Equal(["Drafts", "Sent", "Trash", "Junk", "Archive"], English(() => new[]
            { Strings.Folder_DraftsName, Strings.Folder_SentName, Strings.Folder_TrashName, Strings.Folder_JunkName, Strings.Folder_ArchiveName }));
        Assert.Equal(["Concepten", "Verzonden items", "Prullenbak", "Ongewenste e-mail", "Archief"], Dutch(() => new[]
            { Strings.Folder_DraftsName, Strings.Folder_SentName, Strings.Folder_TrashName, Strings.Folder_JunkName, Strings.Folder_ArchiveName }));
        foreach (var word in new[] { "Verzonden items", "Archief", "Prullenbak", "Ongewenste e-mail", "Concepten" })
            Assert.Contains(word, Dutch(() => Strings.Settings_AlsoKeepsTheTextOfMessages));
    }

    [Theory]
    [MemberData(nameof(ServerNames))]
    public void AnImapSpecialFolderWithAnEnglishNameReadsInDutchAndKeepsItsStoredName(SpecialFolderKind kind, string name, string dutch)
    {
        var folder = Imap(name, name, kind);
        Assert.Equal(dutch, Dutch(() => folder.ShownName));
        Assert.Equal(name, English(() => folder.ShownName));   // English unchanged: "Sent Items" stays
        Assert.Equal(name, folder.DisplayName);
        Assert.Equal(name, folder.FullName);
    }

    [Fact]
    public void TheCountedNameUsesTheDutchWord()
    {
        var sent = Imap("Sent Items", "Sent Items", SpecialFolderKind.Sent, unread: 2);
        Assert.Equal("Verzonden items, 2 ongelezen berichten", Dutch(() => sent.AutomationName));
        Assert.Equal("Sent Items, 2 unread", English(() => sent.AutomationName));
        Assert.Equal("Verzonden items (2)", Dutch(() => sent.ToString()));
    }

    [Fact]
    public void AGmailSpecialFolderUnderItsServerFolderReadsInDutch()
    {
        var sent = Imap("[Gmail]/Sent Mail", "Sent Mail", SpecialFolderKind.Sent);
        Assert.Equal("Verzonden items", Dutch(() => sent.ShownName));
        Assert.Equal("[Gmail]/Verzonden items", Dutch(() => FolderPaths.Build(sent, new Dictionary<string, MailFolderModel>())));
        Assert.Equal("[Gmail]/Sent Mail", English(() => FolderPaths.Build(sent, new Dictionary<string, MailFolderModel>())));
    }

    [Fact]
    public void TypingInTheFolderPickerMatchesTheNameAFolderIsShownBy()
    {
        var account = new AccountModel { AccountName = "Gmail", Username = "gmail@example.com" };
        var inbox = ImapInbox();
        var sent = Imap("[Gmail]/Sent Mail", "Sent Mail", SpecialFolderKind.Sent);
        var (dutchIndex, englishInDutch) = Dutch(() =>
        {
            QuickMail.Views.FolderPickerWindow.FolderPickerItem[] items =
            [
                new(inbox, account, "INBOX", "Gmail - INBOX"),
                new(sent, account, "[Gmail]/Verzonden items", "Gmail - [Gmail]/Verzonden items"),
            ];
            return (QuickMail.Views.FolderPickerWindow.FindByTypedName(items, 0, "verzonden items"),
                    QuickMail.Views.FolderPickerWindow.FindByTypedName(items, 0, "sent mail"));
        });
        Assert.Equal(1, dutchIndex);
        // The server's English name is never shown in Dutch, so typing it finds nothing.
        Assert.Equal(-1, englishInDutch);

        var englishIndex = English(() =>
        {
            QuickMail.Views.FolderPickerWindow.FolderPickerItem[] items =
            [
                new(inbox, account, "INBOX", "Gmail - INBOX"),
                new(sent, account, "[Gmail]/Sent Mail", "Gmail - [Gmail]/Sent Mail"),
            ];
            return QuickMail.Views.FolderPickerWindow.FindByTypedName(items, 0, "sent mail");
        });
        Assert.Equal(1, englishIndex);
    }

    [Fact]
    public void AFolderTheServerNamesInAnotherLanguageKeepsItsName()
    {
        foreach (var folder in new[]
        {
            Imap("Verzonden", "Verzonden", SpecialFolderKind.Sent),
            Imap("Gesendet", "Gesendet", SpecialFolderKind.Sent),
            Imap("Papierkorb", "Papierkorb", SpecialFolderKind.Trash),
            Imap("Mon archive", "Mon archive", SpecialFolderKind.Archive),
        })
            Assert.Equal(folder.DisplayName, Dutch(() => folder.ShownName));
        Assert.Equal("Verzonden", Dutch(() => FolderPaths.Shown("Verzonden", "Verzonden")));
    }

    [Fact]
    public void AnEnglishNameOfTheWrongKindIsNotWordedAsThatKind()
    {
        // Tagged Sent by the server but called "Archive": its kind's names don't include it.
        var folder = Imap("Archive", "Archive", SpecialFolderKind.Sent);
        Assert.Equal("Archive", Dutch(() => folder.ShownName));
        Assert.Equal("Archive", Dutch(() => FolderPaths.Build(folder, new Dictionary<string, MailFolderModel>())));
    }

    [Fact]
    public void AMicrosoft365SpecialFolderKeepsTheNameItsMailboxGivesIt()
    {
        // As its Inbox does: Graph's FullName is an opaque id and every folder has a ParentId.
        var sent = new MailFolderModel
        {
            AccountId = Guid.NewGuid(), FullName = "AQMkADAwATM0MDAAMS1iNTcwLWI2NTEtMDACLTAwCgAuAAAE", ParentId = "root",
            DisplayName = "Sent Items", Kind = SpecialFolderKind.Sent,
        };
        var archive = new MailFolderModel
        {
            AccountId = sent.AccountId, FullName = "AQMkADAwATM0MDAAMS1iNTcwLWI2NTEtMDACLTAwCgAuAAAF", ParentId = "root",
            DisplayName = "Archive", Kind = SpecialFolderKind.Archive,
        };
        var year = new MailFolderModel { AccountId = sent.AccountId, FullName = "AQMk-2024", ParentId = archive.FullName, DisplayName = "2024" };
        var byId = new Dictionary<string, MailFolderModel> { [archive.FullName] = archive, [year.FullName] = year, [sent.FullName] = sent };

        Assert.Equal("Sent Items", Dutch(() => sent.ShownName));
        Assert.Equal("Archive", Dutch(() => archive.ShownName));
        Assert.Equal("Archive/2024", Dutch(() => FolderPaths.Build(year, byId)));
        Assert.Equal("Archive/2024", Dutch(() => FolderPaths.Describe(year.FullName, [sent, archive, year])));
        // Its stored name with its opaque path, as a saved view or a message keeps it.
        Assert.Equal("Sent Items", Dutch(() => FolderPaths.Shown(sent.FullName, "Sent Items")));
        Assert.Equal("Sent Items", Dutch(() => FolderTreeBuilder.Build([archive, year, sent])).Single(n => n.Folder == sent).Label);
    }

    [Fact]
    public void Pop3sBuiltInFoldersReadInDutch()
    {
        var account = Guid.NewGuid();
        // As Pop3MailService lists them.
        var built = new[]
        {
            new MailFolderModel { AccountId = account, FullName = "Sent",   DisplayName = "Sent",   Kind = SpecialFolderKind.Sent },
            new MailFolderModel { AccountId = account, FullName = "Drafts", DisplayName = "Drafts", Kind = SpecialFolderKind.Drafts },
            new MailFolderModel { AccountId = account, FullName = "Trash",  DisplayName = "Trash",  Kind = SpecialFolderKind.Trash },
        };
        Assert.Equal(["Verzonden items", "Concepten", "Prullenbak"], Dutch(() => built.Select(f => f.ShownName).ToArray()));
        Assert.Equal(["Sent", "Drafts", "Trash"], English(() => built.Select(f => f.ShownName).ToArray()));
        // A folder the user made and called "Archive" is their name, not a special folder.
        var own = new MailFolderModel { AccountId = account, FullName = "folder-1", DisplayName = "Archive", ParentId = "" };
        Assert.Equal("Archive", Dutch(() => own.ShownName));
    }

    [Fact]
    public void AFolderOnlyNamedLikeASpecialFolderKeepsItsName()
    {
        // IMAP's "Clients/Archive" beside the account's Archive: its kind is Archive, but not its own.
        var nested = Imap("Clients/Archive", "Archive", SpecialFolderKind.Archive, own: false);
        Assert.Equal("Archive", Dutch(() => nested.ShownName));
        // An untagged nested folder.
        Assert.Equal("Sent", Dutch(() => Imap("Projects/Sent", "Sent", SpecialFolderKind.None).ShownName));
        // A user folder name is never worded.
        Assert.Equal("Receipts", Dutch(() => Imap("Receipts", "Receipts", SpecialFolderKind.None).ShownName));
    }

    [Fact]
    public void AFolderBesideTheAccountsOwnKeepsItsNameSoNoTwoReadTheSame()
    {
        var none = new Dictionary<string, MailFolderModel>();
        // The tagged Sent, and a "Sent Items" left from a migration that has no kind.
        var sent = Imap("Sent", "Sent", SpecialFolderKind.Sent);
        var leftover = Imap("Sent Items", "Sent Items", SpecialFolderKind.None, own: null);
        // The tagged Trash, and a "Deleted Messages" IMAP gives Trash's kind but not as the account's own.
        var trash = Imap("Trash", "Trash", SpecialFolderKind.Trash);
        var second = Imap("Deleted Messages", "Deleted Messages", SpecialFolderKind.Trash, own: false);
        var secondYear = Imap("Deleted Messages/2023", "2023", SpecialFolderKind.None, own: null);
        var all = new[] { sent, leftover, trash, second, secondYear };
        var byId = all.ToDictionary(f => f.FullName);

        Assert.Equal(["Verzonden items", "Sent Items", "Prullenbak", "Deleted Messages", "2023"],
            Dutch(() => all.Select(f => f.ShownName).ToArray()));
        // Paths in the pickers and a message's location agree with the tree.
        Assert.Equal(["Verzonden items", "Sent Items", "Prullenbak", "Deleted Messages", "Deleted Messages/2023"],
            Dutch(() => all.Select(f => FolderPaths.Build(f, byId)).ToArray()));
        Assert.Equal("Deleted Messages/2023", Dutch(() => FolderPaths.Describe("Deleted Messages/2023", all)));
        // A top-level folder is its own name in a path even without the list.
        Assert.Equal("Deleted Messages", Dutch(() => FolderPaths.Build(second, none)));
        Assert.Equal("Sent Items", Dutch(() => FolderPaths.Build(leftover, none)));
        // The tree shows each name once.
        var labels = Dutch(() => FolderTreeBuilder.Build([.. all])).Select(n => n.Label).ToList();
        Assert.Equal(labels.Count, labels.Distinct().Count());
    }

    [Fact]
    public void TwoOfTheAccountsOwnFoldersOfAKindBothKeepTheirNames()
    {
        // Dovecot's default config tags both "Sent" and "Sent Messages" \Sent, and both "Trash" and
        // "Deleted Messages" \Trash; IMAP marks every tagged folder as the account's own.
        var account = Guid.NewGuid();
        MailFolderModel F(string name, SpecialFolderKind kind) => new()
        {
            AccountId = account, FullName = name, DisplayName = name, Kind = kind, IsOwnStandard = true,
        };
        var folders = new List<MailFolderModel>
        {
            F("Sent", SpecialFolderKind.Sent), F("Sent Messages", SpecialFolderKind.Sent),
            F("Trash", SpecialFolderKind.Trash), F("Deleted Messages", SpecialFolderKind.Trash),
            F("Drafts", SpecialFolderKind.Drafts),
        };
        Dutch(() => { FolderPaths.DecideSpecialNames(folders); return 0; });
        Assert.Equal(["Sent", "Sent Messages", "Trash", "Deleted Messages", "Concepten"],
            Dutch(() => folders.Select(f => f.ShownName).ToArray()));
        var labels = Dutch(() => FolderTreeBuilder.Build(folders)).Select(n => n.Label).ToList();
        Assert.Equal(labels.Count, labels.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void AFolderAlreadyCalledByTheWordKeepsTheSpecialFolderInEnglish()
    {
        // Outlook in Dutch makes "Verzonden items" on an IMAP account; a user may make "Archief".
        var account = Guid.NewGuid();
        var folders = new List<MailFolderModel>
        {
            new() { AccountId = account, FullName = "Sent", DisplayName = "Sent", Kind = SpecialFolderKind.Sent, IsOwnStandard = true },
            new() { AccountId = account, FullName = "Verzonden items", DisplayName = "Verzonden items" },
            new() { AccountId = account, FullName = "Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive, IsOwnStandard = true },
            new() { AccountId = account, FullName = "archief", DisplayName = "archief" },
            new() { AccountId = account, FullName = "Trash", DisplayName = "Trash", Kind = SpecialFolderKind.Trash, IsOwnStandard = true },
        };
        Dutch(() => { FolderPaths.DecideSpecialNames(folders); return 0; });
        Assert.Equal(["Sent", "Verzonden items", "Archive", "archief", "Prullenbak"],
            Dutch(() => folders.Select(f => f.ShownName).ToArray()));
        // Every site that looks the folder up agrees.
        Assert.Equal("Sent", Dutch(() => FolderPaths.Shown("Sent", "Sent", folders)));
        Assert.Equal("Sent", Dutch(() => FolderPaths.Build(folders[0], folders.ToDictionary(f => f.FullName))));
        // Another account's folders don't count.
        var other = new MailFolderModel { AccountId = Guid.NewGuid(), FullName = "Concepten", DisplayName = "Concepten" };
        var drafts = new MailFolderModel { AccountId = account, FullName = "Drafts", DisplayName = "Drafts", Kind = SpecialFolderKind.Drafts };
        Dutch(() => { FolderPaths.DecideSpecialNames([drafts, other]); return 0; });
        Assert.Equal("Concepten", Dutch(() => drafts.ShownName));
    }

    [Fact]
    public void TheMergeDecidesTheNamesAndRebuildsTheTreeWhenOneChanges()
    {
        var account = Guid.NewGuid();
        // Cached before IsOwnStandard was kept (0.8.82 and earlier): own unknown, so worded.
        var cached = new MailFolderModel { AccountId = account, FullName = "Clients/Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive };
        var live = new List<MailFolderModel> { cached };
        Assert.Equal("Archief", Dutch(() => cached.ShownName));

        // The first connect says it isn't the account's own: a rename to the tree.
        var fresh = new List<MailFolderModel>
        {
            new() { AccountId = account, FullName = "Clients/Archive", DisplayName = "Archive", Kind = SpecialFolderKind.Archive, IsOwnStandard = false },
        };
        var (merged, structural) = Dutch(() => MainViewModel.MergeFolderList(live, fresh));
        Assert.True(structural);
        Assert.Same(cached, Assert.Single(merged));
        Assert.Equal("Archive", Dutch(() => cached.ShownName));

        // A folder that comes to share the word: the special folder keeps its name, and the tree rebuilds.
        var sent = new MailFolderModel { AccountId = account, FullName = "Sent", DisplayName = "Sent", Kind = SpecialFolderKind.Sent, IsOwnStandard = true };
        var (first, _) = Dutch(() => MainViewModel.MergeFolderList(null, [sent]));
        Assert.Equal("Verzonden items", Dutch(() => sent.ShownName));
        var (second, rebuilt) = Dutch(() => MainViewModel.MergeFolderList(first,
        [
            new() { AccountId = account, FullName = "Sent", DisplayName = "Sent", Kind = SpecialFolderKind.Sent, IsOwnStandard = true },
            new() { AccountId = account, FullName = "Verzonden items", DisplayName = "Verzonden items" },
        ]));
        Assert.True(rebuilt);
        Assert.Equal("Sent", Dutch(() => second[0].ShownName));
        // Nothing changed: no rebuild.
        var (_, again) = Dutch(() => MainViewModel.MergeFolderList(second,
        [
            new() { AccountId = account, FullName = "Sent", DisplayName = "Sent", Kind = SpecialFolderKind.Sent, IsOwnStandard = true },
            new() { AccountId = account, FullName = "Verzonden items", DisplayName = "Verzonden items" },
        ]));
        Assert.False(again);
    }

    [Fact]
    public void AStoredPathIsFoundAsTheStartupFolderResolverFindsIt()
    {
        // config.ini trims values, and a hand edit can change letter case.
        var folders = new List<MailFolderModel>
        {
            Imap("Sent Items", "Sent Items", SpecialFolderKind.Sent),
            Imap("Work ", "Work ", SpecialFolderKind.None, own: null),
        };
        Assert.Equal("Verzonden items", Dutch(() => FolderPaths.Shown("sent items", "Sent Items", folders)));
        Assert.Equal("Verzonden items", Dutch(() => FolderPaths.Shown("Sent Items ", "Sent Items", folders)));
        Assert.Equal("Work ", Dutch(() => FolderPaths.Shown("Work", "Work", folders)));
    }

    [Fact]
    public void AnImapSpecialFolderUnderTheInboxReadsInDutch()
    {
        // cPanel, Courier and Dovecot with an INBOX namespace keep every folder under "INBOX.".
        var sent = Imap("INBOX.Sent", "Sent", SpecialFolderKind.Sent);
        var archive = Imap("INBOX.Archive", "Archive", SpecialFolderKind.Archive);
        var year = Imap("INBOX.Archive.2024", "2024", SpecialFolderKind.None, own: null);
        var byId = new[] { ImapInbox(), sent, archive, year }.ToDictionary(f => f.FullName);
        Assert.Equal("Verzonden items", Dutch(() => sent.ShownName));
        Assert.Equal("Postvak IN.Verzonden items", Dutch(() => FolderPaths.Build(sent, byId)));
        Assert.Equal("Postvak IN.Verzonden items", Dutch(() => FolderPaths.Build(sent, new Dictionary<string, MailFolderModel>())));
        // Each part reads as the tree shows it; the subfolder keeps its own name.
        Assert.Equal("Postvak IN.Archief.2024", Dutch(() => FolderPaths.Build(year, byId)));
        var inboxNode = Dutch(() => FolderTreeBuilder.Build([ImapInbox(), sent, archive, year]))
            .Single(n => n.Folder?.FullName == "INBOX");
        Assert.Contains(inboxNode.Children, n => n.Label == "Archief" && n.Children.Single().Label == "2024");
        Assert.Equal("Inbox.Sent", English(() => FolderPaths.Build(sent, byId)));
        Assert.Equal("Postvak IN.Verzonden items", Dutch(() => FolderPaths.Describe("INBOX.Sent", [sent, archive, year], "Sent")));
    }

    [Fact]
    public void EveryNameImapRecognisesAFolderByIsWorded()
    {
        // ImapMailService's own list of names, for servers that tag no folders: each is worded, so a
        // folder IMAP finds by name never stays English beside the Dutch Inbox.
        var field = typeof(ImapMailService).GetField("SpecialFolderNames",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(field);
        var names = ((string Name, SpecialFolderKind Kind)[])field.GetValue(null)!;
        Assert.NotEmpty(names);
        foreach (var (name, kind) in names)
            Assert.True(Dutch(() => FolderPaths.WordedSpecialName(kind, name)) is not null, $"{name} ({kind}) is not worded.");
    }

    // ── Gmail's All Mail, Important and Starred ───────────────────────────────────────────────────
    //
    // Worded by the same rule, but Dutch has no words for them yet: the translator hasn't been asked.
    // The pseudo-language (qps-ploc, every string wrapped in ⟦ ⟧, built with the app) stands in for a
    // language that has them.

    private static T Pseudo<T>(Func<T> body) => InUi("qps-ploc", body);

    public static TheoryData<SpecialFolderKind, string, string> GmailNames => new()
    {
        { SpecialFolderKind.AllMail,   "All Mail",  "⟦All Mail⟧" },
        { SpecialFolderKind.Important, "Important", "⟦Important⟧" },
        { SpecialFolderKind.Starred,   "Starred",   "⟦Starred⟧" },
        { SpecialFolderKind.AllMail,   "all mail",  "⟦All Mail⟧" },   // any letter case
    };

    [Fact]
    public void GmailsFoldersHaveNoDutchYet()
    {
        Assert.Equal(["All Mail", "Important", "Starred"], English(() => new[]
            { Strings.Folder_AllMailName, Strings.Folder_ImportantName, Strings.Folder_StarredName }));
        // Never invented: they stay English in Dutch until the translator sends the words.
        Assert.Equal(["All Mail", "Important", "Starred"], Dutch(() => new[]
            { Strings.Folder_AllMailName, Strings.Folder_ImportantName, Strings.Folder_StarredName }));
        // The pseudo-language is built and has them, so the tests below prove the wording.
        Assert.Equal("⟦All Mail⟧", Pseudo(() => Strings.Folder_AllMailName));
    }

    [Theory]
    [MemberData(nameof(GmailNames))]
    public void AGmailFolderIsWordedWhenTheLanguageHasTheWord(SpecialFolderKind kind, string name, string worded)
    {
        var folder = Imap("[Gmail]/" + name, name, kind);
        Assert.Equal(worded, Pseudo(() => folder.ShownName));
        Assert.Equal("[Gmail]/" + worded, Pseudo(() => FolderPaths.Build(folder, new Dictionary<string, MailFolderModel>())));
        // English and Dutch (no word yet) show the server's name.
        Assert.Equal(name, English(() => folder.ShownName));
        Assert.Equal(name, Dutch(() => folder.ShownName));
        Assert.Equal("[Gmail]/" + name, Dutch(() => FolderPaths.Build(folder, new Dictionary<string, MailFolderModel>())));
        // Stored names never change.
        Assert.Equal(name, folder.DisplayName);
        Assert.Equal("[Gmail]/" + name, folder.FullName);
    }

    [Fact]
    public void AGmailAccountInDutchWordsWhatItHasWordsFor()
    {
        // As Gmail lists its folders. The Inbox and Sent Mail read in Dutch; All Mail, Important and
        // Starred keep Gmail's names until the translator sends Dutch for them.
        var account = Guid.NewGuid();
        MailFolderModel F(string path, string name, SpecialFolderKind kind) => new()
        {
            AccountId = account, FullName = path, DisplayName = name, Kind = kind, IsOwnStandard = true,
        };
        var folders = new List<MailFolderModel>
        {
            new() { AccountId = account, FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
            F("[Gmail]/All Mail", "All Mail", SpecialFolderKind.AllMail),
            F("[Gmail]/Important", "Important", SpecialFolderKind.Important),
            F("[Gmail]/Sent Mail", "Sent Mail", SpecialFolderKind.Sent),
            F("[Gmail]/Starred", "Starred", SpecialFolderKind.Starred),
        };
        Dutch(() => { FolderPaths.DecideSpecialNames(folders); return 0; });
        Assert.Equal(["Postvak IN", "All Mail", "Important", "Verzonden items", "Starred"],
            Dutch(() => folders.Select(f => f.ShownName).ToArray()));
        Assert.Equal("Starred", Dutch(() => FolderPaths.Shown("[Gmail]/Starred", "Starred", folders)));

        Pseudo(() => { FolderPaths.DecideSpecialNames(folders); return 0; });
        Assert.Equal(["⟦Inbox⟧", "⟦All Mail⟧", "⟦Important⟧", "⟦Sent⟧", "⟦Starred⟧"],
            Pseudo(() => folders.Select(f => f.ShownName).ToArray()));
        Assert.Equal("⟦Starred⟧", Pseudo(() => FolderPaths.Shown("[Gmail]/Starred", "Starred", folders)));
        Assert.Equal(["Inbox", "All Mail", "Important", "Sent Mail", "Starred"],
            English(() => folders.Select(f => f.ShownName).ToArray()));
    }

    [Fact]
    public void AGmailFolderOnlyNamedLikeOneKeepsItsName()
    {
        // A label the user made, called "Important" but untagged; one that isn't the account's own;
        // and a name of the wrong kind.
        Assert.Equal("Important", Pseudo(() => Imap("Important", "Important", SpecialFolderKind.None, own: null).ShownName));
        Assert.Equal("Starred", Pseudo(() => Imap("Work/Starred", "Starred", SpecialFolderKind.Starred, own: false).ShownName));
        Assert.Equal("Important", Pseudo(() => Imap("[Gmail]/Important", "Important", SpecialFolderKind.Starred).ShownName));
        Assert.Equal("All", Pseudo(() => Imap("All", "All", SpecialFolderKind.AllMail).ShownName));
    }

    [Fact]
    public void GmailsFoldersKeepTheirNamesWhenTwoWouldReadTheSame()
    {
        var account = Guid.NewGuid();
        MailFolderModel F(string name, SpecialFolderKind kind, bool? own = true) => new()
        {
            AccountId = account, FullName = name, DisplayName = name, Kind = kind, IsOwnStandard = own,
        };
        // Two of the account's own of a kind that would both be worded: both keep their names.
        var twoAllMail = new List<MailFolderModel>
        {
            F("All Mail", SpecialFolderKind.AllMail), F("[Gmail]/All Mail", SpecialFolderKind.AllMail), F("Important", SpecialFolderKind.Important),
        };
        twoAllMail[1].DisplayName = "All Mail";
        Pseudo(() => { FolderPaths.DecideSpecialNames(twoAllMail); return 0; });
        Assert.Equal(["All Mail", "All Mail", "⟦Important⟧"], Pseudo(() => twoAllMail.Select(f => f.ShownName).ToArray()));
        // A second of a kind that isn't worded ("Flagged") doesn't stop the account's Starred.
        var starredAndFlagged = new List<MailFolderModel> { F("Starred", SpecialFolderKind.Starred), F("Flagged", SpecialFolderKind.Starred) };
        Pseudo(() => { FolderPaths.DecideSpecialNames(starredAndFlagged); return 0; });
        Assert.Equal(["⟦Starred⟧", "Flagged"], Pseudo(() => starredAndFlagged.Select(f => f.ShownName).ToArray()));

        // A folder already called by the word: the special folder keeps its name.
        var allMail = Imap("[Gmail]/All Mail", "All Mail", SpecialFolderKind.AllMail);
        allMail.AccountId = account;
        var called = new List<MailFolderModel> { allMail, F("⟦all mail⟧", SpecialFolderKind.None, own: null) };
        Assert.Equal("⟦All Mail⟧", Pseudo(() => allMail.ShownName));   // worded until the list decides
        Pseudo(() => { FolderPaths.DecideSpecialNames(called); return 0; });
        Assert.Equal(["All Mail", "⟦all mail⟧"], Pseudo(() => called.Select(f => f.ShownName).ToArray()));
        var labels = Pseudo(() => FolderTreeBuilder.Build(called)).Select(n => n.Label).ToList();
        Assert.Contains("⟦all mail⟧", labels);
        Assert.Equal(labels.Count, labels.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        // Another account's folder doesn't count.
        var starred = Imap("[Gmail]/Starred", "Starred", SpecialFolderKind.Starred);
        starred.AccountId = account;
        var elsewhere = new MailFolderModel { AccountId = Guid.NewGuid(), FullName = "⟦Starred⟧", DisplayName = "⟦Starred⟧" };
        Pseudo(() => { FolderPaths.DecideSpecialNames([starred, elsewhere]); return 0; });
        Assert.Equal("⟦Starred⟧", Pseudo(() => starred.ShownName));
    }

    [Fact]
    public void AServersFlaggedFolderKeepsItsName()
    {
        // Dovecot's virtual \Flagged folder: Gmail's word for Starred is not QuickMail's word for a flag.
        Assert.Equal("Flagged", Pseudo(() => Imap("Flagged", "Flagged", SpecialFolderKind.Starred).ShownName));
    }

    [Theory]
    [InlineData("nl-NL")]
    [InlineData("qps-ploc")]
    public void EverySpecialFolderHasItsOwnWord(string ui)
    {
        // Two kinds sharing a word would read the same in one account, and the clash rule only
        // compares folders of one kind, so each shipped language gives each kind its own word.
        var words = InUi(ui, () => new[]
        {
            Strings.Folder_InboxName, Strings.Folder_DraftsName, Strings.Folder_SentName, Strings.Folder_TrashName,
            Strings.Folder_JunkName, Strings.Folder_ArchiveName, Strings.Folder_AllMailName,
            Strings.Folder_ImportantName, Strings.Folder_StarredName,
        });
        Assert.Equal(words.Length, words.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void AMicrosoft365FolderOfAGmailKindKeepsItsMailboxName()
    {
        var starred = new MailFolderModel
        {
            AccountId = Guid.NewGuid(), FullName = "AQMk-starred", ParentId = "root", DisplayName = "Starred", Kind = SpecialFolderKind.Starred,
        };
        Assert.Equal("Starred", Pseudo(() => starred.ShownName));
    }

    [Fact]
    public void WithoutTheFolderListASpecialFolderKeepsItsStoredName()
    {
        // A name alone can't tell the account's Sent from a leftover "Sent Items" beside it, so
        // until the folder list is known only the Inbox is worded. Once it loads, the row location
        // is stamped again (RestampDisplayedFolderLabels) and reads as the tree does.
        Assert.Equal("Sent Items", Dutch(() => FolderPaths.Shown("Sent Items", "Sent Items")));
        Assert.Equal("Sent Items", Dutch(() => FolderPaths.Shown("Sent Items", "Sent Items", null)));
        Assert.Equal("Archive/2024", Dutch(() => FolderPaths.Describe("Archive/2024", null)));
        Assert.Equal("Archive", Dutch(() => FolderPaths.Describe("Archive", null, "Archive")));
        Assert.Equal("Postvak IN/Sent", Dutch(() => FolderPaths.Describe("INBOX/Sent", null)));
        Assert.Equal("Postvak IN", Dutch(() => FolderPaths.Shown("INBOX", "Inbox", null)));
        // A folder that is gone from the list is not guessed at either.
        var other = Imap("Projects", "Projects", SpecialFolderKind.None);
        Assert.Equal("Trash", Dutch(() => FolderPaths.Shown("Trash", "Trash", [other])));
        Assert.Equal("Archive/2024", Dutch(() => FolderPaths.Describe("Archive/2024", [other])));
    }

    [Fact]
    public void PathsReadAsTheTreeDoesAndKeepSubfolderNames()
    {
        var archive = Imap("Archive", "Archive", SpecialFolderKind.Archive);
        var year = Imap("Archive/2024", "2024", SpecialFolderKind.None, own: null);
        var deep = Imap("Archive/Clients/2024", "2024", SpecialFolderKind.None, own: null);   // "Archive/Clients" not listed
        var sentInArchive = Imap("Archive/Sent", "Sent", SpecialFolderKind.None, own: null);
        var all = new[] { archive, year, deep, sentInArchive };
        var byId = all.ToDictionary(f => f.FullName);

        Assert.Equal("Archief", Dutch(() => FolderPaths.Build(archive, byId)));
        Assert.Equal("Archief/2024", Dutch(() => FolderPaths.Build(year, byId)));
        Assert.Equal("Archief/Clients/2024", Dutch(() => FolderPaths.Build(deep, byId)));
        Assert.Equal("Archief/Sent", Dutch(() => FolderPaths.Build(sentInArchive, byId)));
        Assert.Equal("Archive/2024", English(() => FolderPaths.Build(year, byId)));
        // A part not in the list keeps its name.
        Assert.Equal("Archive/2024", Dutch(() => FolderPaths.Build(year, new Dictionary<string, MailFolderModel>())));

        // A message's location with the folder list.
        Assert.Equal("Archief/2024", Dutch(() => FolderPaths.Describe("Archive/2024", all, "2024")));
        // The tree shows the worded folder with its own subfolder.
        var root = Dutch(() => FolderTreeBuilder.Build([archive, year])).Single(n => n.Folder == archive);
        Assert.Equal("Archief", root.Label);
        Assert.Equal("2024", Assert.Single(root.Children).Label);
    }

    // Folders like a Gmail and a cPanel account's, with a leftover beside the real Sent.
    private static IReadOnlyList<MailFolderModel> GmailFolders() =>
    [
        new MailFolderModel { FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
        Imap("[Gmail]", "[Gmail]", SpecialFolderKind.None, own: null),
        Imap("[Gmail]/Sent Mail", "Sent Mail", SpecialFolderKind.Sent),
        Imap("[Gmail]/Trash", "Trash", SpecialFolderKind.Trash),
        Imap("Sent Items", "Sent Items", SpecialFolderKind.None, own: null),
        Imap("Deleted Messages", "Deleted Messages", SpecialFolderKind.Trash, own: false),
    ];

    private static IReadOnlyList<MailFolderModel> CpanelFolders() =>
    [
        new MailFolderModel { FullName = "INBOX", DisplayName = "Inbox", Kind = SpecialFolderKind.Inbox },
        Imap("INBOX.Sent", "Sent", SpecialFolderKind.Sent),
        Imap("INBOX.Archive", "Archive", SpecialFolderKind.Archive),
    ];

    [Fact]
    public void AFolderKnownByItsPathReadsAsTheTreeShowsItWhenTheListIsKnown()
    {
        var gmail = GmailFolders();
        var cpanel = CpanelFolders();
        Assert.Equal("Verzonden items", Dutch(() => FolderPaths.Shown("[Gmail]/Sent Mail", "Sent Mail", gmail)));
        Assert.Equal("Prullenbak", Dutch(() => FolderPaths.Shown("[Gmail]/Trash", "Trash", gmail)));
        Assert.Equal("Verzonden items", Dutch(() => FolderPaths.Shown("INBOX.Sent", "Sent", cpanel)));
        Assert.Equal("Archief", Dutch(() => FolderPaths.Shown("INBOX.Archive", "Archive", cpanel)));
        Assert.Equal("Postvak IN", Dutch(() => FolderPaths.Shown("INBOX", "Inbox", gmail)));
        // Not the account's own, so not worded, as in the tree.
        Assert.Equal("Sent Items", Dutch(() => FolderPaths.Shown("Sent Items", "Sent Items", gmail)));
        Assert.Equal("Deleted Messages", Dutch(() => FolderPaths.Shown("Deleted Messages", "Deleted Messages", gmail)));
        // English is unchanged.
        Assert.Equal("Sent Mail", English(() => FolderPaths.Shown("[Gmail]/Sent Mail", "Sent Mail", gmail)));
        // And it is the same name the tree gives each one.
        foreach (var f in gmail.Concat(cpanel))
            Assert.Equal(Dutch(() => f.ShownName), Dutch(() => FolderPaths.Shown(f.FullName, f.DisplayName, gmail.Concat(cpanel).ToList())));
    }

    [Fact]
    public void TheStartupFolderReadsAsTheTreeShowsItButStaysEnglishInConfig()
    {
        var account = Guid.NewGuid().ToString();
        var gmail = GmailFolders();
        Assert.Equal("Verzonden items", Dutch(() => StartupFolderMigration.ShownLabel("[Gmail]/Sent Mail", account, "Sent Mail", gmail)));
        Assert.Equal("Verzonden items", Dutch(() => StartupFolderMigration.ShownLabel("INBOX.Sent", account, "", CpanelFolders())));
        Assert.Equal("Sent Items", Dutch(() => StartupFolderMigration.ShownLabel("Sent Items", account, "Sent Items", gmail)));
        Assert.Equal("Deleted Messages", Dutch(() => StartupFolderMigration.ShownLabel("Deleted Messages", account, "Deleted Messages", gmail)));
        Assert.Equal("Sent Mail", English(() => StartupFolderMigration.ShownLabel("[Gmail]/Sent Mail", account, "Sent Mail", gmail)));
        // Without the list: the stored label, but for the Inbox.
        Assert.Equal("Sent Mail", Dutch(() => StartupFolderMigration.ShownLabel("[Gmail]/Sent Mail", account, "Sent Mail")));
        Assert.Equal("Postvak IN", Dutch(() => StartupFolderMigration.ShownLabel("INBOX", account, "Inbox")));
        Assert.Equal("Deleted Items", Dutch(() => StartupFolderMigration.ShownLabel("AQMk-opaque", account, "Deleted Items")));
        Assert.Equal("Projects", Dutch(() => StartupFolderMigration.ShownLabel("Projects", account, "")));
    }

    [Fact]
    public void SettingsShowsTheStartupFolderAsTheTreeDoes()
    {
        var account = Guid.NewGuid();
        var gmail = GmailFolders().Select(f => { f.AccountId = account; return f; }).ToList();
        var config = new StubConfigService();
        var cfg = config.Load();
        cfg.StartupFolder = "[Gmail]/Sent Mail";
        cfg.StartupFolderAccount = account.ToString();
        cfg.StartupFolderLabel = "Sent Mail";
        config.Save(cfg);

        var vm = Dutch(() => new SettingsViewModel(config, new StubCommandRegistry()));
        Assert.Equal("Sent Mail", Dutch(() => vm.StartupFolderDisplay));   // no folder list yet
        vm.FoldersOf = id => Guid.TryParse(id, out var g) && g == account ? gmail : null;
        Assert.Equal("Verzonden items", Dutch(() => vm.StartupFolderDisplay));
        Assert.Equal("Sent Mail", English(() => vm.StartupFolderDisplay));
        Assert.Equal("Sent Mail", vm.StartupFolderLabel);   // what is saved stays English
    }

    [Fact]
    public void TheViewManagerShowsAViewsFoldersAsTheTreeDoes()
    {
        var account = Guid.NewGuid();
        var gmail = GmailFolders().Select(f => { f.AccountId = account; return f; }).ToList();
        var view = new SavedView
        {
            Name = "Sent and leftovers",
            Folders =
            [
                new ViewFolder { AccountId = account, AccountDisplayName = "Gmail", FolderFullName = "[Gmail]/Sent Mail", FolderDisplayName = "Sent Mail" },
                new ViewFolder { AccountId = account, AccountDisplayName = "Gmail", FolderFullName = "Sent Items", FolderDisplayName = "Sent Items" },
                new ViewFolder { AccountId = account, AccountDisplayName = "Gmail", FolderFullName = "INBOX", FolderDisplayName = "Inbox" },
            ],
        };
        ViewManagerViewModel Make(Func<Guid, IReadOnlyList<MailFolderModel>?>? foldersOf) =>
            new(new StubViewService(), new StubConfigService(), new StubCommandRegistry(), [view],
                currentFolder: null, currentAccount: null, currentViewMode: ViewMode.Messages,
                currentFilter: MessageFilter.All, currentSort: MessageSort.DateDescending)
            { FoldersOf = foldersOf, SelectedView = view };

        var summary = Dutch(() => Make(id => id == account ? gmail : null).SelectedFoldersSummary);
        Assert.Contains("Verzonden items", summary);
        Assert.Contains("Sent Items", summary);      // the leftover keeps its name
        Assert.Contains("Postvak IN", summary);
        Assert.DoesNotContain("Sent Mail", summary);
        // Without the list: stored names, but for the Inbox.
        var bare = Dutch(() => Make(null).SelectedFoldersSummary);
        Assert.Contains("Sent Mail", bare);
        Assert.Contains("Postvak IN", bare);
        Assert.Contains("Sent Mail", English(() => Make(id => gmail).SelectedFoldersSummary));
        Assert.Equal("Sent Mail", view.Folders[0].FolderDisplayName);   // stored names unchanged
    }

    [Fact]
    public void AMessagesRowLocationUsesTheDutchWord()
    {
        var account = Guid.NewGuid();
        var cached = new Dictionary<Guid, List<MailFolderModel>> { [account] = [Imap("Sent Items", "Sent Items", SpecialFolderKind.Sent)] };
        var message = new MailMessageSummary { AccountId = account, FolderName = "Sent Items" };
        Dutch(() =>
        {
            MainViewModel.StampFolderDisplayNames([message], qualifyAccount: true,
                new Dictionary<Guid, string> { [account] = "Contoso" },
                MainViewModel.ShownFolderNames(cached));
            return 0;
        });
        Assert.Equal("Contoso -- Verzonden items", message.FolderDisplayName);
    }

    [Fact]
    public void AFolderSearchFindsASpecialFolderByEitherName()
    {
        var sent = Imap("Sent Items", "Sent Items", SpecialFolderKind.Sent);
        Assert.Equal("Sent Items\nVerzonden items", Dutch(() => MainViewModel.FolderSearchNames(sent)));
        Assert.Equal("Sent Items", English(() => MainViewModel.FolderSearchNames(sent)));
    }

    [Fact]
    public async Task TheCacheKeepsTheServersNameWhateverTheUiLanguage()
    {
        Directory.CreateDirectory(_tempDir);
        var store = new LocalStoreService(new ProfileContext(_tempDir));
        store.Initialize();
        var account = Guid.NewGuid();

        var oldUi = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("nl-NL");
        try
        {
            await store.SaveFoldersAsync(account, [Imap("Sent Items", "Sent Items", SpecialFolderKind.Sent)]);
            var loaded = Assert.Single((await store.LoadFoldersAsync())[account]);
            Assert.Equal("Sent Items", loaded.FullName);
            Assert.Equal("Sent Items", loaded.DisplayName);
            Assert.Equal("Verzonden items", loaded.ShownName);
        }
        finally
        {
            CultureInfo.CurrentUICulture = oldUi;
        }
    }
}
