using System;
using System.IO;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The one-time drop of IMAP bodies cached with the wrong charset (#1280): only bodies whose HTML names a
/// windows-125x charset, never POP3, never a calendar invite's, and only once per profile.
/// </summary>
public class LegacyCharsetCacheRepairTests
{
    private const string ArabicHtml =
        "<html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=Windows-1256\"></head>" +
        "<body><p>ÚÒíÒí ÇáÚãíá¡</p></body></html>";

    private static (LocalStoreService Store, string Dir) NewStore()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"QuickMailCharsetTests-{Guid.NewGuid():N}");
        var store = new LocalStoreService(new ProfileContext(dir));
        store.Initialize();
        return (store, dir);
    }

    private static Task Body(LocalStoreService store, Guid account, string id, string html, string? ics = null) =>
        store.UpsertDetailAsync(new MailMessageDetail
        {
            MessageId = id, AccountId = account, FolderName = "Inbox",
            PlainTextBody = "text", HtmlBody = html, CalendarIcs = ics,
        });

    [Fact]
    public async Task OnlyBodiesThatNameAWindowsCharsetAreDropped()
    {
        var (store, _) = NewStore();
        var imap = Guid.NewGuid();
        await Body(store, imap, "arabic", ArabicHtml);
        await Body(store, imap, "utf8", "<html><head><meta charset=\"utf-8\"></head><body>Hello</body></html>");
        await Body(store, imap, "invite", ArabicHtml, ics: "BEGIN:VCALENDAR\r\nEND:VCALENDAR");

        var dropped = await store.ForgetLegacyCharsetBodiesAsync([imap]);

        Assert.Equal(1, dropped);
        Assert.Null(await store.LoadDetailAsync(imap, "Inbox", "arabic"));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "utf8"));
        Assert.NotNull(await store.LoadDetailAsync(imap, "Inbox", "invite"));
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
        public override Task<int> ForgetLegacyCharsetBodiesAsync(System.Collections.Generic.IEnumerable<Guid> accountIds) =>
            throw new InvalidOperationException("database is locked");
    }
}
