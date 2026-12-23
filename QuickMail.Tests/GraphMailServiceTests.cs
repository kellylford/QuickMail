using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

public class GraphMailServiceTests
{
    /// <summary>Routes each request to a canned JSON response by URL, recording the requested URLs.</summary>
    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<string, (HttpStatusCode Status, string Json)> _respond;
        public List<string> Requests { get; } = new();
        // Per-request Prefer header (null if absent) — lets tests assert immutable-id requests (#366).
        public List<(string Url, string? Prefer)> HeaderCalls { get; } = new();

        public StubHttpHandler(Func<string, (HttpStatusCode, string)> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requests.Add(url);
            HeaderCalls.Add((url, request.Headers.TryGetValues("Prefer", out var p) ? string.Join(",", p) : null));
            var (status, json) = _respond(url);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    private const string MeJson = """{"id":"u1","userPrincipalName":"user@contoso.com"}""";

    private static (GraphMailService Svc, StubHttpHandler Handler) Make(Func<string, (HttpStatusCode, string)> respond)
    {
        var handler = new StubHttpHandler(respond);
        var svc = new GraphMailService(new StubOAuthService(), null, new HttpClient(handler));
        return (svc, handler);
    }

    private static AccountModel GraphAccount() => new()
    {
        Id = Guid.NewGuid(),
        Username = "old@contoso.com",
        BackendKind = BackendKind.MicrosoftGraph,
    };

    [Fact]
    public async Task ConnectAsync_UpdatesUsernameFromMe()
    {
        var (svc, _) = Make(url => (HttpStatusCode.OK, MeJson));
        var account = GraphAccount();

        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        Assert.Equal("user@contoso.com", account.Username);
    }

    private static AccountModel SharedGraphAccount() => new()
    {
        Id = Guid.NewGuid(),
        Username = "support@contoso.com",
        SharedAddress = "support@contoso.com",
        IsShared = true,
        ParentAccountId = Guid.NewGuid(),
        BackendKind = BackendKind.MicrosoftGraph,   // stamped from the parent at add time
    };

    [Fact]
    public async Task SharedMailbox_RoutesReadsToUsersEndpoint_NeverMe() // #31 PR 2
    {
        // Every folder/message read for a shared account must hit /users/{SharedAddress}, never /me —
        // and ConnectAsync must NOT overwrite the shared address with a /me identity (the token belongs
        // to the parent, so /me would be the parent UPN).
        var (svc, handler) = Make(url =>
            url.Contains("/messages")       ? (HttpStatusCode.OK, """{"value":[]}""")
            : url.Contains("/mailFolders/") ? (HttpStatusCode.OK, """{"id":"wk"}""")   // Inbox probe + well-known
            : (HttpStatusCode.OK, """{"value":[]}"""));                                 // folder list (empty)

        var shared = SharedGraphAccount();
        await svc.ConnectAsync(shared, ct: TestContext.Current.CancellationToken);
        await svc.GetFoldersAsync(shared.Id, TestContext.Current.CancellationToken);
        await svc.GetMessageSummariesAsync(shared.Id, "inbox-id", 50, TestContext.Current.CancellationToken);

        Assert.NotEmpty(handler.Requests);
        Assert.All(handler.Requests, url => Assert.DoesNotContain("/v1.0/me", url));   // no /me/ and no /me?
        Assert.Contains(handler.Requests, url => url.Contains("/users/support@contoso.com/mailFolders"));
        Assert.Equal("support@contoso.com", shared.Username);   // not clobbered by a /me identity read
    }

    [Fact]
    public async Task GetFoldersAsync_MapsFolders_FollowsNextLink_AndFlagsSpecial()
    {
        const string page1 = """
            {"value":[
              {"id":"f1","displayName":"Inbox","totalItemCount":10,"unreadItemCount":3},
              {"id":"f2","displayName":"Sent Items","totalItemCount":5,"unreadItemCount":0}
            ],"@odata.nextLink":"https://graph.microsoft.com/v1.0/me/mailFolders?$skiptoken=P2"}
            """;
        const string page2 = """{"value":[{"id":"f3","displayName":"Archive","totalItemCount":2,"unreadItemCount":1}]}""";

        // ConnectAsync resolves the well-known folder IDs; feed it the real ones (inbox->f1,
        // sentitems->f2) so special-folder classification runs through the ID map, not the
        // display-name fallback. The other three well-known lookups fall through to the list
        // JSON (parsed as a single folder with a null id) and are skipped — harmless. Localized-
        // name / ID-regression coverage lives in GetFoldersAsync_DetectsSpecialFoldersById_*.
        var (svc, _) = Make(url =>
            url.Contains("/mailFolders/inbox")       ? (HttpStatusCode.OK, """{"id":"f1"}""")
            : url.Contains("/mailFolders/sentitems") ? (HttpStatusCode.OK, """{"id":"f2"}""")
            : url.Contains("/me?")                   ? (HttpStatusCode.OK, MeJson)
            : url.Contains("skiptoken=P2")           ? (HttpStatusCode.OK, page2)
            : (HttpStatusCode.OK, page1));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var folders = await svc.GetFoldersAsync(account.Id, TestContext.Current.CancellationToken);

        Assert.Equal(3, folders.Count); // nextLink page followed
        var inbox = folders.Single(f => f.FullName == "f1");
        Assert.Equal(SpecialFolderKind.Inbox, inbox.Kind);
        Assert.False(inbox.ExcludeFromAllMail);
        Assert.Equal(3, inbox.UnreadCount);

        var sent = folders.Single(f => f.FullName == "f2");
        Assert.Equal(SpecialFolderKind.Sent, sent.Kind);
        Assert.True(sent.ExcludeFromAllMail);

        // "Archive" maps to SpecialFolderKind.Archive via the display-name fallback (issue #318).
        // It is NOT excluded from the All Mail aggregate — archived mail should remain visible there.
        var archive = folders.Single(f => f.FullName == "f3");
        Assert.Equal(SpecialFolderKind.Archive, archive.Kind);
        Assert.False(archive.ExcludeFromAllMail);
    }

    [Fact]
    public async Task GetFoldersMarksTheAccountsOwnStandardFolders()
    {
        // #1281: the well-known Sent is the account's own; a "Sent Items" inside another folder is the
        // user's. With no well-known Archive, the "Archive" nearest the top is the account's own and
        // one inside another folder is the user's. A folder with no kind is not marked.
        const string listJson = """
            {"value":[
              {"id":"F-INBOX","displayName":"Inbox","parentFolderId":"ROOT"},
              {"id":"F-SENT","displayName":"Sent Items","parentFolderId":"ROOT"},
              {"id":"F-OTHER","displayName":"Clients","parentFolderId":"ROOT"},
              {"id":"F-ARCH2","displayName":"Archive","parentFolderId":"F-OTHER"},
              {"id":"F-SENT2","displayName":"Sent Items","parentFolderId":"F-OTHER"},
              {"id":"F-ARCH","displayName":"Archive","parentFolderId":"ROOT"}
            ]}
            """;
        var (svc, _) = Make(url =>
              url.Contains("/mailFolders/inbox")     ? (HttpStatusCode.OK, """{"id":"F-INBOX"}""")
            : url.Contains("/mailFolders/sentitems") ? (HttpStatusCode.OK, """{"id":"F-SENT"}""")
            : url.Contains("/mailFolders/archive")   ? (HttpStatusCode.NotFound, """{"error":{"code":"ErrorFolderNotFound"}}""")
            : url.Contains("/me/mailFolders?")       ? (HttpStatusCode.OK, listJson)
            : (HttpStatusCode.OK, MeJson));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var folders = await svc.GetFoldersAsync(account.Id, TestContext.Current.CancellationToken);

        bool? Own(string id) => folders.Single(f => f.FullName == id).IsOwnStandard;
        Assert.True(Own("F-SENT"));
        Assert.False(Own("F-SENT2"));
        Assert.True(Own("F-ARCH"));
        Assert.False(Own("F-ARCH2"));
        Assert.Null(Own("F-OTHER"));
    }

    [Fact]
    public void WithNoWellKnownFoldersTheFolderNearestTheTopIsTheAccountsOwn()
    {
        // A shared mailbox, whose well-known folders are not resolved: one folder per kind by name.
        var own = GraphMailService.OwnStandardFolderIds(
        [
            ("deep", "mid", SpecialFolderKind.Sent),
            ("mid", "top", SpecialFolderKind.None),
            ("top", "ROOT", SpecialFolderKind.None),
            ("shallow", "top", SpecialFolderKind.Sent),
            ("first", "ROOT", SpecialFolderKind.Junk),
            ("second", "ROOT", SpecialFolderKind.Junk),
        ], new Dictionary<string, SpecialFolderKind>());

        Assert.Equal(NearestTheTop, own.Order());
    }

    private static readonly string[] NearestTheTop = ["first", "shallow"];

    [Fact]
    public async Task GetFoldersAsync_DetectsSpecialFoldersById_EvenWithLocalizedNames()
    {
        // German display names; detection must come from the well-known folder IDs resolved at connect.
        const string listJson = """
            {"value":[
              {"id":"F-INBOX","displayName":"Posteingang","totalItemCount":5,"unreadItemCount":2},
              {"id":"F-SENT","displayName":"Gesendete Elemente","totalItemCount":3,"unreadItemCount":0},
              {"id":"F-OTHER","displayName":"Projekte","totalItemCount":1,"unreadItemCount":1}
            ]}
            """;
        var (svc, _) = Make(url =>
              url.Contains("/mailFolders/inbox")        ? (HttpStatusCode.OK, """{"id":"F-INBOX"}""")
            : url.Contains("/mailFolders/sentitems")    ? (HttpStatusCode.OK, """{"id":"F-SENT"}""")
            : url.Contains("/mailFolders/drafts")       ? (HttpStatusCode.OK, """{"id":"F-DRAFTS"}""")
            : url.Contains("/mailFolders/deleteditems") ? (HttpStatusCode.OK, """{"id":"F-TRASH"}""")
            : url.Contains("/mailFolders/junkemail")    ? (HttpStatusCode.OK, """{"id":"F-JUNK"}""")
            : url.Contains("/me/mailFolders?")          ? (HttpStatusCode.OK, listJson)
            : (HttpStatusCode.OK, MeJson));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var folders = await svc.GetFoldersAsync(account.Id, TestContext.Current.CancellationToken);

        var inbox = folders.Single(f => f.FullName == "F-INBOX");
        Assert.Equal(SpecialFolderKind.Inbox, inbox.Kind);  // by ID, despite "Posteingang"
        Assert.False(inbox.ExcludeFromAllMail);

        var sent = folders.Single(f => f.FullName == "F-SENT");
        Assert.Equal(SpecialFolderKind.Sent, sent.Kind);    // by ID, despite "Gesendete Elemente"
        Assert.True(sent.ExcludeFromAllMail);

        Assert.Equal(SpecialFolderKind.None, folders.Single(f => f.FullName == "F-OTHER").Kind);
    }

    [Fact]
    public async Task GetFoldersAsync_DescendsIntoChildFolders_AndSetsParentId()
    {
        // /me/mailFolders returns only top-level folders; nested folders must be fetched by
        // walking each folder's /childFolders endpoint for as long as childFolderCount > 0.
        const string top = """
            {"value":[
              {"id":"f1","displayName":"Inbox","parentFolderId":"root","childFolderCount":1,"totalItemCount":10,"unreadItemCount":0},
              {"id":"f2","displayName":"Archive","parentFolderId":"root","childFolderCount":0,"totalItemCount":0,"unreadItemCount":0}
            ]}
            """;
        const string f1Children = """
            {"value":[{"id":"c1","displayName":"Projects","parentFolderId":"f1","childFolderCount":1,"totalItemCount":4,"unreadItemCount":1}]}
            """;
        const string c1Children = """
            {"value":[{"id":"g1","displayName":"2026","parentFolderId":"c1","childFolderCount":0,"totalItemCount":2,"unreadItemCount":0}]}
            """;

        var (svc, handler) = Make(url =>
              url.Contains("/me?")                         ? (HttpStatusCode.OK, MeJson)
            : url.Contains("/mailFolders/f1/childFolders") ? (HttpStatusCode.OK, f1Children)
            : url.Contains("/mailFolders/c1/childFolders") ? (HttpStatusCode.OK, c1Children)
            : url.Contains("/me/mailFolders?")             ? (HttpStatusCode.OK, top)
            : (HttpStatusCode.OK, """{"value":[]}"""));    // well-known lookups resolve to nothing

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var folders = await svc.GetFoldersAsync(account.Id, TestContext.Current.CancellationToken);

        // Top-level f1, f2 plus nested c1 (under f1) and g1 (under c1).
        Assert.Equal(4, folders.Count);
        Assert.Equal("f1", folders.Single(f => f.FullName == "c1").ParentId);
        Assert.Equal("c1", folders.Single(f => f.FullName == "g1").ParentId);
        // f2 had no children, so no descent request was made for it.
        Assert.DoesNotContain(handler.Requests, r => r.Contains("/mailFolders/f2/childFolders"));
    }

    // ── Immutable-id requests (#366) ───────────────────────────────────────────────────────────
    [Fact]
    public async Task GetMessageSummariesAsync_RequestsImmutableIds()
    {
        var (svc, h) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, """{"value":[]}"""));
        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        await svc.GetMessageSummariesAsync(account.Id, "inbox", 50, TestContext.Current.CancellationToken);

        var read = Assert.Single(h.HeaderCalls, c => c.Url.Contains("/mailFolders/inbox/messages"));
        Assert.Equal("IdType=\"ImmutableId\"", read.Prefer);
    }

    [Fact]
    public async Task GetMessageDetailAsync_RequestsImmutableIds()
    {
        var (svc, h) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, """{"id":"m1"}"""));
        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        await svc.GetMessageDetailAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);

        var read = Assert.Single(h.HeaderCalls, c => c.Url.Contains("/me/messages/m1"));
        Assert.Equal("IdType=\"ImmutableId\"", read.Prefer);
        // Scoping check: the /me identity probe is not a message read and carries no Prefer.
        Assert.All(h.HeaderCalls.Where(c => c.Url.Contains("/me?")), c => Assert.Null(c.Prefer));
    }

    [Fact]
    public async Task MessageWrites_SendImmutableIdHeader()
    {
        // Cached ids are now immutable; the writes that consume them must declare the same id type,
        // or Graph rejects them (ErrorInvalidIdMalformed). Distinct ids so PATCH/DELETE URLs differ.
        var (svc, h) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, "{}"));
        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        await svc.MarkReadAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);
        await svc.MoveMessagesAsync(account.Id, "inbox", new[] { "m2" }, "archive", TestContext.Current.CancellationToken);
        await svc.PermanentlyDeleteBatchAsync(account.Id, "deleteditems", new[] { "m3" }, TestContext.Current.CancellationToken);

        Assert.Equal("IdType=\"ImmutableId\"", Assert.Single(h.HeaderCalls, c => c.Url.EndsWith("/me/messages/m1")).Prefer);       // mark-read PATCH
        Assert.Equal("IdType=\"ImmutableId\"", Assert.Single(h.HeaderCalls, c => c.Url.Contains("/me/messages/m2/move")).Prefer);   // move POST
        Assert.Equal("IdType=\"ImmutableId\"", Assert.Single(h.HeaderCalls, c => c.Url.EndsWith("/me/messages/m3")).Prefer);        // delete DELETE
    }

    [Fact]
    public async Task FolderIdEnumeration_AndEmptyTrash_SendImmutableIdHeader()
    {
        // GetFolderMessageIdsAsync drives reconciliation (#366) and EmptyTrashAsync enumerates then
        // deletes — both must request/act on immutable ids so they match the immutable ids the cache
        // holds. Enumerations return two ids; the trash folder id is resolved at connect.
        // Any request carrying "/messages" (both folder enumerations and the per-message deletes)
        // returns the id list; connect-time well-known lookups fall through to "{}".
        var (svc, h) = Make(url =>
              url.Contains("/me?")        ? (HttpStatusCode.OK, MeJson)
            : url.Contains("/messages")   ? (HttpStatusCode.OK, """{"value":[{"id":"x1"},{"id":"x2"}]}""")
            : (HttpStatusCode.OK, "{}"));
        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        var ids = await svc.GetFolderMessageIdsAsync(account.Id, "inbox", TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "x1", "x2" }, ids);
        await svc.EmptyTrashAsync(account.Id, TestContext.Current.CancellationToken);

        // Folder enumeration (reconcile) requests immutable ids…
        Assert.Equal("IdType=\"ImmutableId\"",
            Assert.Single(h.HeaderCalls, c => c.Url.Contains("/mailFolders/inbox/messages")).Prefer);
        // …the trash enumeration does too…
        Assert.Equal("IdType=\"ImmutableId\"",
            Assert.Single(h.HeaderCalls, c => c.Url.Contains("/mailFolders/deleteditems/messages")).Prefer);
        // …and the per-message trash deletes carry it (else Graph 404s on the immutable id).
        Assert.All(h.HeaderCalls.Where(c => c.Url.Contains("/me/messages/x")),
            c => Assert.Equal("IdType=\"ImmutableId\"", c.Prefer));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmGone_AsksByIdOnlyAfterAPagedListing(bool paged)
    {
        const string inbox = "/me/mailFolders/inbox/messages";
        var (svc, h) = Make(url =>
              url.Contains("/me?")             ? (HttpStatusCode.OK, MeJson)
            : url.Contains("skiptoken")        ? (HttpStatusCode.OK, """{"value":[{"id":"x2"}]}""")
            : url.Contains(inbox)              ? (HttpStatusCode.OK, paged
                ? """{"value":[{"id":"x1"}],"@odata.nextLink":"https://graph.microsoft.com/v1.0/me/mailFolders/inbox/messages?$skiptoken=P2"}"""
                : """{"value":[{"id":"x1"}]}""")
            : url.Contains("/messages/slipped") ? (HttpStatusCode.OK, """{"id":"slipped","parentFolderId":"F1"}""")
            : url.Contains("/messages/moved")   ? (HttpStatusCode.OK, """{"id":"moved","parentFolderId":"F2"}""")
            : url.Contains("/messages/deleted") ? (HttpStatusCode.NotFound, """{"error":{"code":"ErrorItemNotFound"}}""")
            : (HttpStatusCode.OK, """{"id":"F1"}"""));
        var account = GraphAccount();
        var ct = TestContext.Current.CancellationToken;
        await svc.ConnectAsync(account, ct: ct);
        await svc.GetFolderMessageIdsAsync(account.Id, "inbox", ct);

        var gone = await svc.ConfirmGoneAsync(account.Id, "inbox", ["slipped", "moved", "deleted"], ct);

        string[] expected = paged ? ["moved", "deleted"] : ["slipped", "moved", "deleted"];
        Assert.Equal(expected, gone);
        Assert.Equal(paged, h.Requests.Any(u => u.Contains("/messages/slipped")));
    }

    [Fact]
    public async Task GetMessageSummariesAsync_MapsFields()
    {
        const string msgs = """
            {"value":[{
              "id":"m1","subject":"Hello",
              "from":{"emailAddress":{"name":"Alice","address":"alice@x.com"}},
              "toRecipients":[{"emailAddress":{"address":"me@x.com"}}],
              "ccRecipients":[{"emailAddress":{"name":"Team","address":"team@x.com"}}],
              "receivedDateTime":"2024-01-02T03:04:05Z","isRead":false,
              "bodyPreview":"hi there","hasAttachments":true
            }]}
            """;
        var (svc, h) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, msgs));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var list = await svc.GetMessageSummariesAsync(account.Id, "inbox", 50, TestContext.Current.CancellationToken);

        var m = Assert.Single(list);
        Assert.Equal("m1", m.MessageId);
        // The name alone in the list, as IMAP and POP3 rows have it (#801); the address beside it (#803).
        Assert.Equal("Alice", m.From);
        Assert.Equal("alice@x.com", m.FromEmail);
        Assert.Equal("me@x.com", m.To);
        // The Cc line, which a rule's "Sent to" condition reads; it has to be asked for in the $select.
        Assert.Contains("team@x.com", m.Cc, StringComparison.Ordinal);
        Assert.Contains(h.HeaderCalls, c => c.Url.Contains("/messages") && c.Url.Contains("ccRecipients"));
        Assert.Equal("Hello", m.Subject);
        Assert.False(m.IsRead);
        Assert.Equal("hi there", m.Preview);
        Assert.True(m.HasAttachments);
    }

    [Fact]
    public async Task SearchServerAsync_AsksForAndMapsTheCcLine()
    {
        // A server search's results are summaries too, and a rule's "Sent to" reads their Cc line (#1065).
        const string msgs = """
            {"value":[{
              "id":"s1","subject":"Found","parentFolderId":"inbox",
              "ccRecipients":[{"emailAddress":{"address":"me@x.com"}}],
              "receivedDateTime":"2024-01-02T03:04:05Z","isRead":true
            }]}
            """;
        var (svc, h) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, msgs));
        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        var list = await svc.SearchServerAsync(account.Id, MessageSearchQuery.Parse("budget"), [], 10,
            TestContext.Current.CancellationToken);

        Assert.Equal("me@x.com", Assert.Single(list).Cc);
        Assert.Contains(h.HeaderCalls, c => c.Url.Contains("search=") && c.Url.Contains("ccRecipients"));
    }

    [Theory]
    // No name, or a blank one: the address stands in, so the list never shows or speaks a blank sender.
    [InlineData("""{"address":"news@company.com"}""",                  "news@company.com")]
    [InlineData("""{"name":"","address":"news@company.com"}""",        "news@company.com")]
    [InlineData("""{"name":"   ","address":"news@company.com"}""",     "news@company.com")]
    [InlineData("""{"name":" Some Company ","address":"news@company.com"}""", "Some Company")]
    public async Task GetMessageSummariesAsync_ShowsTheNameOrElseTheAddress(string emailAddress, string expectedFrom)
    {
        // #801: what a Graph row shows follows AddressListFormat.Display.
        var msgs = $$"""
            {"value":[{
              "id":"m1","subject":"Hello","from":{"emailAddress":{{emailAddress}}},
              "receivedDateTime":"2024-01-02T03:04:05Z","isRead":true
            }]}
            """;
        var (svc, _) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, msgs));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var m = Assert.Single(await svc.GetMessageSummariesAsync(account.Id, "inbox", 50, TestContext.Current.CancellationToken));

        Assert.Equal(expectedFrom, m.From);
        Assert.Equal("news@company.com", m.FromEmail);
    }

    [Fact]
    public async Task GetMessageSummariesAsync_RequestsAndMapsInternetMessageId()
    {
        // #366: the summary $select MUST include internetMessageId — it is the RFC 5322 Message-ID
        // that aggregate views use to collapse duplicate copies. Omitting it left every Graph summary
        // with an empty Message-ID, so dedup fell back to a fragile per-folder key and All Mail showed
        // the same message twice.
        const string msgs = """
            {"value":[{
              "id":"m1","internetMessageId":"<abc123@guidedogs.com>","subject":"Hello",
              "from":{"emailAddress":{"name":"Amy","address":"amy@x.com"}},
              "receivedDateTime":"2024-01-02T03:04:05Z","isRead":false
            }]}
            """;
        var (svc, handler) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, msgs));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var list = await svc.GetMessageSummariesAsync(account.Id, "inbox", 50, TestContext.Current.CancellationToken);

        Assert.Contains(handler.Requests, u => Uri.UnescapeDataString(u).Contains("internetMessageId"));
        Assert.Equal("<abc123@guidedogs.com>", Assert.Single(list).InternetMessageId);
    }

    [Fact]
    public async Task GetMessageSummariesAsync_NullIsRead_MapsToUnread_WithoutThrowing()
    {
        // Graph returns isRead:null for some messages (certain drafts/system messages). It must not
        // fail to deserialize into a non-nullable bool and blow up the whole folder fetch — treat a
        // null read-state as unread.
        const string msgs = """
            {"value":[{
              "id":"m1","subject":"Hello","receivedDateTime":"2024-01-02T03:04:05Z",
              "isRead":null,"bodyPreview":"hi"
            }]}
            """;
        var (svc, _) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, msgs));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var list = await svc.GetMessageSummariesAsync(account.Id, "inbox", 50, TestContext.Current.CancellationToken);

        var m = Assert.Single(list);
        Assert.Equal("m1", m.MessageId);
        Assert.False(m.IsRead);   // null → unread
    }

    [Fact]
    public async Task GetMessageDetailAsync_MapsBodyAndExcludesInlineAttachments()
    {
        const string detail = """
            {"id":"m1","subject":"Hello",
             "body":{"contentType":"html","content":"<p>Hi</p>"},
             "from":{"emailAddress":{"address":"alice@x.com"}},
             "toRecipients":[{"emailAddress":{"address":"me@x.com"}}],
             "ccRecipients":[],"internetMessageId":"<abc@x>",
             "receivedDateTime":"2024-01-02T03:04:05Z","isRead":true,"hasAttachments":true,
             "attachments":[
               {"id":"a1","name":"doc.pdf","contentType":"application/pdf","size":1234,"isInline":false},
               {"id":"a2","name":"inline.png","contentType":"image/png","size":50,"isInline":true}
             ]}
            """;
        var (svc, _) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, detail));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var d = await svc.GetMessageDetailAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);

        Assert.Equal("m1", d.MessageId);
        Assert.Equal("<p>Hi</p>", d.HtmlBody);
        Assert.Equal(string.Empty, d.PlainTextBody);
        Assert.Equal("<abc@x>", d.InternetMessageId);
        var att = Assert.Single(d.Attachments); // inline excluded
        Assert.Equal("doc.pdf", att.FileName);
        Assert.Equal("a1", att.PartSpecifier);  // Graph attachment id
        Assert.Equal(1234, att.FileSize);
    }

    [Fact]
    public async Task GetMessageDetailAsync_KeepsTheFullSender()
    {
        // #801 shortens only the list row. The opened message — its header, Properties, and the To of a reply —
        // still needs "Name <address>".
        const string detail = """
            {"id":"m1","subject":"Hello","body":{"contentType":"text","content":"Hi"},
             "from":{"emailAddress":{"name":"Alice","address":"alice@x.com"}},
             "toRecipients":[{"emailAddress":{"address":"me@x.com"}}],
             "receivedDateTime":"2024-01-02T03:04:05Z","isRead":true}
            """;
        var (svc, _) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, detail));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var d = await svc.GetMessageDetailAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);

        Assert.Equal("Alice <alice@x.com>", d.From);
    }

    // A raw RFC 822 meeting request whose text/calendar part carries the invite. CRLF line endings
    // so MimeKit and the ICS parser see well-formed content regardless of the test file's encoding.
    private static string MeetingRequestMime() => string.Join("\r\n", new[]
    {
        "From: Org <org@contoso.com>",
        "To: me@contoso.com",
        "Subject: Lunch",
        "MIME-Version: 1.0",
        "Content-Type: multipart/alternative; boundary=\"b\"",
        "",
        "--b",
        "Content-Type: text/plain; charset=utf-8",
        "",
        "You're invited to lunch.",
        "--b",
        "Content-Type: text/calendar; method=REQUEST; charset=utf-8",
        "",
        "BEGIN:VCALENDAR",
        "VERSION:2.0",
        "METHOD:REQUEST",
        "BEGIN:VEVENT",
        "UID:lunch-1",
        "SUMMARY:Lunch",
        "DTSTART:20260722T170000Z",
        "DTEND:20260722T180000Z",
        "ORGANIZER;CN=Org:mailto:org@contoso.com",
        "END:VEVENT",
        "END:VCALENDAR",
        "--b--",
        "",
    });

    [Fact]
    public async Task GetMessageDetailAsync_MeetingRequest_ExtractsCalendarInviteFromRawMime()
    {
        // A meeting-request message is a derived type; Graph annotates it with @odata.type. The
        // message JSON has no text/calendar part, so the service must fetch the raw MIME ($value)
        // and extract the ICS — lighting up the reading-pane Accept/Decline card. Issue #332.
        const string detail = """
            {"id":"m1","@odata.type":"#microsoft.graph.eventMessageRequest","subject":"Lunch",
             "body":{"contentType":"html","content":"<p>invite</p>"},
             "from":{"emailAddress":{"address":"org@contoso.com"}},
             "toRecipients":[{"emailAddress":{"address":"me@contoso.com"}}],
             "ccRecipients":[],"receivedDateTime":"2026-07-22T00:00:00Z","isRead":false,"hasAttachments":false}
            """;
        var (svc, handler) = Make(url =>
              url.Contains("/me?")   ? (HttpStatusCode.OK, MeJson)
            : url.Contains("$value") ? (HttpStatusCode.OK, MeetingRequestMime())
            : (HttpStatusCode.OK, detail));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var d = await svc.GetMessageDetailAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);

        Assert.Contains(handler.Requests, u => u.Contains("/messages/m1/$value"));
        Assert.NotNull(d.CalendarInvite);
        Assert.Equal("lunch-1", d.CalendarInvite!.Uid);
        Assert.Equal("Lunch", d.CalendarInvite.Summary);
        Assert.Equal("REQUEST", d.CalendarInvite.Method);
        Assert.Contains("BEGIN:VCALENDAR", d.CalendarIcs); // raw ICS persisted so the invite survives caching
    }

    [Fact]
    public async Task GetMessageDetailAsync_OrdinaryMessage_DoesNotFetchRawMime()
    {
        // No @odata.type annotation → ordinary mail → no $value round-trip and no invite card.
        const string detail = """
            {"id":"m1","subject":"Hello",
             "body":{"contentType":"html","content":"<p>Hi</p>"},
             "from":{"emailAddress":{"address":"alice@x.com"}},
             "toRecipients":[{"emailAddress":{"address":"me@x.com"}}],
             "ccRecipients":[],"receivedDateTime":"2024-01-02T03:04:05Z","isRead":true,"hasAttachments":false}
            """;
        var (svc, handler) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, detail));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var d = await svc.GetMessageDetailAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);

        Assert.DoesNotContain(handler.Requests, u => u.Contains("$value"));
        Assert.Null(d.CalendarInvite);
        Assert.Equal(string.Empty, d.CalendarIcs);
    }

    [Fact]
    public async Task GetMessageDetailAsync_MeetingMessageWithoutCalendarPart_OpensWithoutInvite()
    {
        // A meeting-typed message whose raw MIME carries no text/calendar part (e.g. a malformed or
        // partial invite, or an .ics delivered only as an application/ics attachment). The $value
        // fetch still happens, but extraction finds nothing and must fall through cleanly: the
        // message opens with no invite card rather than throwing. Guards the calendar == null branch.
        const string detail = """
            {"id":"m1","@odata.type":"#microsoft.graph.eventMessageRequest","subject":"Lunch",
             "body":{"contentType":"html","content":"<p>invite</p>"},
             "from":{"emailAddress":{"address":"org@contoso.com"}},
             "toRecipients":[{"emailAddress":{"address":"me@contoso.com"}}],
             "ccRecipients":[],"receivedDateTime":"2026-07-22T00:00:00Z","isRead":false,"hasAttachments":false}
            """;
        var noCalendarMime = string.Join("\r\n", new[]
        {
            "From: Org <org@contoso.com>",
            "To: me@contoso.com",
            "Subject: Lunch",
            "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=utf-8",
            "",
            "You're invited to lunch, but the calendar part is missing.",
            "",
        });
        var (svc, handler) = Make(url =>
              url.Contains("/me?")   ? (HttpStatusCode.OK, MeJson)
            : url.Contains("$value") ? (HttpStatusCode.OK, noCalendarMime)
            : (HttpStatusCode.OK, detail));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        var d = await svc.GetMessageDetailAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);

        Assert.Contains(handler.Requests, u => u.Contains("/messages/m1/$value")); // meeting type still triggers the fetch
        Assert.Null(d.CalendarInvite);                                             // …but no invite is surfaced
        Assert.Equal(string.Empty, d.CalendarIcs);
    }

    [Fact]
    public async Task GetMessagesSinceDateAsync_AddsReceivedDateTimeFilter()
    {
        var (svc, handler) = Make(url => url.Contains("/me?") ? (HttpStatusCode.OK, MeJson) : (HttpStatusCode.OK, """{"value":[]}"""));

        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);
        await svc.GetMessagesSinceDateAsync(account.Id, "inbox", DateTime.UtcNow.AddDays(-7), TestContext.Current.CancellationToken);

        Assert.Contains(handler.Requests, u => Uri.UnescapeDataString(u).Contains("filter=receivedDateTime ge"));
    }

    [Fact]
    public void AppendToSentAsync_IsNoOp_ForGraph()
    {
        // Graph /sendMail auto-saves to Sent, so the post-send append is a no-op (not a throw).
        var (svc, _) = Make(url => (HttpStatusCode.OK, "{}"));
        Assert.True(svc.AppendToSentAsync(Guid.NewGuid(), new ComposeModel(), TestContext.Current.CancellationToken).IsCompletedSuccessfully);
    }

    [Fact]
    public void GraphMailService_HasNoLocalStoreDependency_SoOnlineModeWorks()
    {
        // --online mode leaves the SQLite schema uncreated; any ILocalStoreService call would throw.
        // GraphMailService must read straight from Graph, so it must not take a local store at all.
        var ctorParamTypes = typeof(GraphMailService).GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType);
        Assert.DoesNotContain(typeof(ILocalStoreService), ctorParamTypes);
    }

    [Fact]
    public async Task PerAccountCall_BeforeConnect_Throws()
    {
        var (svc, _) = Make(url => (HttpStatusCode.OK, "{}"));
        // No ConnectAsync first → the account isn't registered, so token resolution can't proceed.
        // The typed exception (an InvalidOperationException) is what lets callers tell "not
        // connected" from every other invalid-operation without matching the message text (#637).
        await Assert.ThrowsAsync<AccountNotConnectedException>(
            () => svc.GetFoldersAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    // ── Full headers in Message Properties (#1155) ───────────────────────────

    [Fact]
    public async Task GetRawHeaders_ReadsTheHeaderBlockFromValue_WithImmutableIds()
    {
        var (svc, handler) = Make(url =>
            url.EndsWith("/me/messages/m1/$value")
                ? (HttpStatusCode.OK, "From: a@contoso.com\r\nSubject: Hi\r\n\r\nThe body\r\n")
                : (HttpStatusCode.OK, MeJson));
        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        var headers = await svc.GetRawHeadersAsync(account.Id, "inbox", "m1", TestContext.Current.CancellationToken);

        Assert.Equal("From: a@contoso.com\r\nSubject: Hi", headers.Raw);
        Assert.False(headers.Truncated);
        Assert.Contains(handler.HeaderCalls, c => c.Url.EndsWith("/me/messages/m1/$value") && c.Prefer != null);
    }

    [Fact]
    public async Task GetRawHeaders_NotFound_IsUnavailable()
    {
        var (svc, _) = Make(url =>
            url.EndsWith("/me/messages/gone/$value")
                ? (HttpStatusCode.NotFound, """{"error":{"code":"ErrorItemNotFound","message":"not found"}}""")
                : (HttpStatusCode.OK, MeJson));
        var account = GraphAccount();
        await svc.ConnectAsync(account, ct: TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<MessageOriginalUnavailableException>(() =>
            svc.GetRawHeadersAsync(account.Id, "inbox", "gone", TestContext.Current.CancellationToken));
    }
}
