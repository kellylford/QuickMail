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
/// The one-time drop of IMAP bodies cached with the wrong charset (#1280): bodies with windows-1252's C1
/// marks or whose HTML names a legacy charset, never POP3, never a calendar invite's, and only once per
/// profile. Their list previews are cleared with them.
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

    [Theory]
    [InlineData("<meta charset=\"windows-1256\">")]
    [InlineData("<meta charset=\"KOI8-R\">")]
    [InlineData("<meta charset=\"iso-2022-jp\">")]
    [InlineData("<meta charset=\"Shift_JIS\">")]
    [InlineData("<meta charset=\"big5\">")]
    [InlineData("<meta charset=\"iso-8859-2\">")]
    [InlineData("<meta charset=\"iso-8859-15\">")]
    [InlineData("<meta charset=\"windows-874\">")]
    [InlineData("<meta charset=\"ks_c_5601-1987\">")]
    [InlineData("<meta http-equiv=\"Content-Type\" content=\"text/html; charset=windows-1252\">")]
    [InlineData("<meta http-equiv='Content-Type' content='text/html; Charset = GBK'>")]
    public async Task ABodyWhoseHtmlNamesALegacyCharsetIsDropped(string meta)
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await Body(store, imap, "m", $"<html><head>{meta}</head><body>x</body></html>");

        Assert.Equal(1, await store.ForgetLegacyCharsetBodiesAsync([imap]));
        Assert.Null(await store.LoadDetailAsync(imap, "Inbox", "m"));
    }

    [Theory]
    [InlineData("<meta charset=\"utf-8\">")]
    [InlineData("<meta charset=\"iso-8859-1\">")]
    [InlineData("<meta charset=\"us-ascii\">")]
    [InlineData("")]
    // The names outside a charset declaration: in a base64 picture, a tracking link, a file name, prose.
    [InlineData("<img src=\"data:image/png;base64,iVBORw0KGgoAAAgbkAAAbig5AAAA\">")]
    [InlineData("<a href=\"https://t.example.com/c/AbgbKz9euc-jp?u=big5\">link</a>")]
    [InlineData("<p>Use cp1252 in the export, or the euc-jp page.</p>")]
    [InlineData("<p>A\u00A0non-breaking space</p>")]
    public async Task ABodyInACharsetDotNetAlwaysHadIsKept(string meta)
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await Body(store, imap, "m", $"<html><head>{meta}</head><body>Café “quoted”</body></html>");

        Assert.Equal(0, await store.ForgetLegacyCharsetBodiesAsync([imap]));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "m"));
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
        await Body(store, imap, "invite", ArabicHtml, ics: "BEGIN:VCALENDAR\r\nEND:VCALENDAR");

        Assert.Equal(0, await store.ForgetLegacyCharsetBodiesAsync([imap]));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "invite"));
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
        ]);
        await Body(store, imap, "dropped", ArabicHtml);
        await Body(store, imap, "fine", "<html><body>Hello there</body></html>");

        await store.ForgetLegacyCharsetBodiesAsync([imap]);

        var previews = new Dictionary<string, string>();
        foreach (var s in await store.LoadFolderSummariesAsync(imap, "Inbox"))
            previews[s.MessageId] = s.Preview;
        Assert.Equal("", previews["dropped"]);
        Assert.Equal("", previews["marked"]);
        Assert.Equal("Hello there", previews["fine"]);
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

    private sealed class ThrowingStore : StubLocalStoreService
    {
        public override Task<int> ForgetLegacyCharsetBodiesAsync(IEnumerable<Guid> accountIds) =>
            throw new InvalidOperationException("database is locked");
    }
}
