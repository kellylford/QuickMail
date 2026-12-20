using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The one-time drop of IMAP bodies cached with the wrong charset (#1280): a body that may come from the
/// Latin-1 decode (characters in U+0080 to U+00FF and none above, or an escape character from ISO-2022)
/// is dropped; never POP3, never a calendar invite's, and only once per profile. The preview of a dropped
/// body, and any preview with a sure mark of the bad decode, is cleared; other previews stay.
/// </summary>
public sealed class LegacyCharsetCacheRepairTests : IDisposable
{
    // What the bad decode produced: windows-1256 Arabic read as Latin-1, and windows-1252 curly quotes
    // read as Latin-1 (U+0092, U+0093, U+0094 are C1 control characters).
    private const string ArabicHtml =
        "<html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=Windows-1256\"></head>" +
        "<body><p>ÚÒíÒí ÇáÚãíá¡</p></body></html>";
    private const string GarbledWesternText = "it\u0092s \u0093done\u0094";

    private readonly List<string> _dirs = [];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var dir in _dirs)
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private (LocalStoreService Store, string Dir) NewStore()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"QuickMailCharsetTests-{Guid.NewGuid():N}");
        _dirs.Add(dir);
        var store = new LocalStoreService(new ProfileContext(dir));
        store.Initialize();
        return (store, dir);
    }

    private static Task Body(LocalStoreService store, Guid account, string id, string html,
        string plain = "text", string ics = "") =>
        store.UpsertDetailAsync(new MailMessageDetail
        {
            MessageId = id, AccountId = account, FolderName = "Inbox",
            PlainTextBody = plain, HtmlBody = html, CalendarIcs = ics,
        });

    // What the bad decode produced, from build 8's acceptance test and the probes for #1280: each part
    // decoded as Latin-1, with no declaration to go by.
    [Theory]
    [InlineData("", "<html><body><p>\u00A1\u00DA\u00D2\u00ED\u00D2\u00ED \u00C7\u00E1\u00DA\u00E3\u00ED\u00E1</p></body></html>")] // windows-1256 HTML, no meta
    [InlineData("\u00DA\u00D2\u00ED\u00D2\u00ED \u00C7\u00E1\u00DA\u00E3\u00ED\u00E1\u00A1", "")]                                   // windows-1256 plain text
    [InlineData("\u00F0\u00D2\u00C9\u00D7\u00C5\u00D4", "")]                                                                      // koi8-r plain text
    [InlineData("\u00A4\u00A4\u00A4\u00E5", "")]                                                                                    // big5 plain text
    [InlineData("it\u0092s \u0093done\u0094", "")]                                                                                  // windows-1252 plain text
    [InlineData("", "<html><head><meta charset=\"windows-1256\"></head><body>\u00DA\u00D2\u00ED</body></html>")]               // declared, as before
    [InlineData("\u001B$B$3$s$K$A$O!\"%F%9%H$G$9!#\u001B(B", "")]                                                                // ISO-2022-JP: ASCII plus escapes
    public async Task ABodyFromTheBadDecodeIsDropped(string plain, string html)
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await Body(store, imap, "m", html, plain);

        Assert.Equal(1, await store.ForgetLegacyCharsetBodiesAsync([imap]));
        Assert.Null(await store.LoadDetailAsync(imap, "Inbox", "m"));
    }

    // A correct decode of anything beyond Latin-1's letters has characters above U+00FF, and ASCII is the
    // same in every decode.
    [Theory]
    [InlineData("Plain ASCII, with a link: https://t.example.com/c/AbgbKz9euc-jp?u=big5")]
    [InlineData("عزيزي العميل،")]
    [InlineData("Привет")]
    [InlineData("中文 and こんにちは")]
    [InlineData("It\u2019s \u201Cdone\u201D \u2013 \u20AC50")]
    [InlineData("Caf\u00E9 \u2014 with an em dash")]
    [InlineData("Party \U0001F389")]
    public async Task ABodyFromACorrectDecodeIsKept(string text)
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await Body(store, imap, "m", $"<html><body>{text}</body></html>", text);

        Assert.Equal(0, await store.ForgetLegacyCharsetBodiesAsync([imap]));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "m"));
    }

    [Fact]
    public async Task CorrectMailUsingOnlyLatin1LettersDownloadsOnceMore()
    {
        // The cost of catching every affected body: it can't be told from the bad decode, so it goes too,
        // and the next open downloads it again unchanged.
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await Body(store, imap, "m", "<p>Caf\u00E9 cr\u00E8me br\u00FBl\u00E9e</p>", "Caf\u00E9");

        Assert.Equal(1, await store.ForgetLegacyCharsetBodiesAsync([imap]));
    }

    [Fact]
    public async Task APlainTextBodyWithWindows1252MarksIsDropped()
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await Body(store, imap, "m", html: "", plain: GarbledWesternText);

        Assert.Equal(1, await store.ForgetLegacyCharsetBodiesAsync([imap]));
        Assert.Null(await store.LoadDetailAsync(imap, "Inbox", "m"));
    }

    [Fact]
    public async Task ACalendarInvitesBodyIsKept()
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await store.UpsertSummariesAsync(
        [
            new MailMessageSummary { MessageId = "invite", AccountId = imap, FolderName = "Inbox", Subject = "a", Date = DateTimeOffset.UtcNow, Preview = "ÚÒí \u001B(B" },
        ]);
        await Body(store, imap, "invite", ArabicHtml, ics: "BEGIN:VCALENDAR\r\nEND:VCALENDAR");

        Assert.Equal(0, await store.ForgetLegacyCharsetBodiesAsync([imap]));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "invite"));
        // A kept body's preview stays, even with a sure mark.
        var summary = Assert.Single(await store.LoadFolderSummariesAsync(imap, "Inbox"));
        Assert.Equal("ÚÒí \u001B(B", summary.Preview);
    }

    [Fact]
    public async Task ThePreviewFromTheSameDecodeIsCleared()
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await store.UpsertSummariesAsync(
        [
            new MailMessageSummary { MessageId = "dropped", AccountId = imap, FolderName = "Inbox", Subject = "a", Date = DateTimeOffset.UtcNow, Preview = "ÚÒíÒí" },
            new MailMessageSummary { MessageId = "marked", AccountId = imap, FolderName = "Inbox", Subject = "b", Date = DateTimeOffset.UtcNow, Preview = GarbledWesternText },
            new MailMessageSummary { MessageId = "fine", AccountId = imap, FolderName = "Inbox", Subject = "c", Date = DateTimeOffset.UtcNow, Preview = "Hello there" },
            new MailMessageSummary { MessageId = "french", AccountId = imap, FolderName = "Inbox", Subject = "d", Date = DateTimeOffset.UtcNow, Preview = "Caf\u00E9" },
            // No cached body and no sure mark: most such previews are right, so the list keeps them (#1338).
            new MailMessageSummary { MessageId = "unopened", AccountId = imap, FolderName = "Inbox", Subject = "e", Date = DateTimeOffset.UtcNow, Preview = "Cr\u00E8me br\u00FBl\u00E9e" },
            // The body is dropped, but an ASCII preview reads the same in every decode.
            new MailMessageSummary { MessageId = "ascii", AccountId = imap, FolderName = "Inbox", Subject = "f", Date = DateTimeOffset.UtcNow, Preview = "Order 1234 shipped" },
            new MailMessageSummary { MessageId = "japanese", AccountId = imap, FolderName = "Inbox", Subject = "g", Date = DateTimeOffset.UtcNow, Preview = "\u001B$B$3$s\u001B(B" },
        ]);
        await Body(store, imap, "ascii", ArabicHtml);
        // Its body passed the test, so its preview, from the same decode, is right too.
        await Body(store, imap, "french", "<p>Caf\u00E9 \u2014 menu</p>", "Caf\u00E9 \u2014 menu");
        await Body(store, imap, "dropped", ArabicHtml);
        await Body(store, imap, "fine", "<html><body>Hello there</body></html>");

        await store.ForgetLegacyCharsetBodiesAsync([imap]);

        var previews = new Dictionary<string, string>();
        foreach (var s in await store.LoadFolderSummariesAsync(imap, "Inbox"))
            previews[s.MessageId] = s.Preview;
        Assert.Equal("", previews["dropped"]);
        Assert.Equal("", previews["marked"]);
        Assert.Equal("Hello there", previews["fine"]);
        Assert.Equal("Caf\u00E9", previews["french"]);
        Assert.Equal("Cr\u00E8me br\u00FBl\u00E9e", previews["unopened"]);
        Assert.Equal("Order 1234 shipped", previews["ascii"]);
        Assert.Equal("", previews["japanese"]);
        Assert.Null(await store.LoadDetailAsync(imap, "Inbox", "ascii"));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "fine"));
    }

    [Fact]
    public async Task OtherAccountsAreLeftAlone()
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Body(store, imap, "a", ArabicHtml);
        await Body(store, other, "b", ArabicHtml);

        await store.ForgetLegacyCharsetBodiesAsync([imap]);

        Assert.Null(await store.LoadDetailAsync(imap, "Inbox", "a"));
        Assert.NotNull(await store.LoadDetailAsync(other, "Inbox", "b"));
    }

    [Fact]
    public async Task TheRepairRunsOnImapAccountsOnlyAndOnlyOnce()
    {
        var (store, dir) = NewStore();
        var imap = new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.ImapSmtp };
        var pop3 = new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.Pop3Smtp };
        var graph = new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.MicrosoftGraph };
        await Body(store, imap.Id, "i", ArabicHtml);
        await Body(store, pop3.Id, "p", ArabicHtml);
        await Body(store, graph.Id, "g", ArabicHtml);

        Assert.Equal(1, await LegacyCharsetCacheRepair.RunOnceAsync(dir, [imap, pop3, graph], store));
        Assert.Null(await store.LoadDetailAsync(imap.Id, "Inbox", "i"));
        Assert.NotNull(await store.LoadDetailAsync(pop3.Id, "Inbox", "p"));
        Assert.NotNull(await store.LoadDetailAsync(graph.Id, "Inbox", "g"));
        Assert.True(File.Exists(Path.Combine(dir, LegacyCharsetCacheRepair.MarkerFileName)));

        // A body cached again with the same charset name (now decoded correctly) is not dropped a second time.
        await Body(store, imap.Id, "i", ArabicHtml);
        Assert.Equal(0, await LegacyCharsetCacheRepair.RunOnceAsync(dir, [imap], store));
        Assert.NotNull(await store.LoadDetailAsync(imap.Id, "Inbox", "i"));
    }

    [Fact]
    public async Task AFailureIsRetriedAtTheNextLaunch()
    {
        var (_, dir) = NewStore();
        var imap = new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.ImapSmtp };

        Assert.Equal(0, await LegacyCharsetCacheRepair.RunOnceAsync(dir, [imap], new ThrowingStore()));
        Assert.False(File.Exists(Path.Combine(dir, LegacyCharsetCacheRepair.MarkerFileName)));
    }

    [Fact]
    public async Task TheWindows1252PassDropsOnlyBodiesWithSureMarks()
    {
        // #1341: mail labeled iso-8859-1 cached with C1 characters where its quotes belong.
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await store.UpsertSummariesAsync(
        [
            new MailMessageSummary { MessageId = "quotes", AccountId = imap, FolderName = "Inbox", Subject = "a", Date = DateTimeOffset.UtcNow, Preview = GarbledWesternText },
            new MailMessageSummary { MessageId = "french", AccountId = imap, FolderName = "Inbox", Subject = "b", Date = DateTimeOffset.UtcNow, Preview = "Café" },
        ]);
        await Body(store, imap, "quotes", "", plain: GarbledWesternText);
        await Body(store, imap, "french", "<p>Café</p>", plain: "Café");

        Assert.Equal(1, await store.ForgetLegacyCharsetBodiesAsync([imap], onlySureMarks: true));

        Assert.Null(await store.LoadDetailAsync(imap, "Inbox", "quotes"));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "french"));
        var previews = new Dictionary<string, string>();
        foreach (var s in await store.LoadFolderSummariesAsync(imap, "Inbox"))
            previews[s.MessageId] = s.Preview;
        Assert.Equal("", previews["quotes"]);
        Assert.Equal("Café", previews["french"]);
    }

    [Fact]
    public async Task AProfileThatRanThe1280PassRunsOnlyThe1341Pass()
    {
        var (store, dir) = NewStore();
        var imap = new AccountModel { Id = Guid.NewGuid(), BackendKind = BackendKind.ImapSmtp };
        File.WriteAllText(Path.Combine(dir, LegacyCharsetCacheRepair.MarkerFileName), "done");
        await Body(store, imap.Id, "quotes", "", plain: GarbledWesternText);
        await Body(store, imap.Id, "french", "<p>Café</p>", plain: "Café");

        Assert.Equal(1, await LegacyCharsetCacheRepair.RunOnceAsync(dir, [imap], store));
        Assert.NotNull(await store.LoadDetailAsync(imap.Id, "Inbox", "french"));
        Assert.True(File.Exists(Path.Combine(dir, LegacyCharsetCacheRepair.Windows1252MarkerFileName)));

        await Body(store, imap.Id, "quotes", "", plain: GarbledWesternText);
        Assert.Equal(0, await LegacyCharsetCacheRepair.RunOnceAsync(dir, [imap], store));
    }

    private sealed class ThrowingStore : StubLocalStoreService
    {
        public override Task<int> ForgetLegacyCharsetBodiesAsync(IEnumerable<Guid> accountIds, bool onlySureMarks = false) =>
            throw new InvalidOperationException("database is locked");
    }
}
