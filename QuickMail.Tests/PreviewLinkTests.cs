using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Links activated in the Markdown preview (issue #1225): an email link never reaches the mail
/// program Windows has registered, so the cc, bcc, body and attach fields a quoted message can carry
/// go nowhere. It opens QuickMail's own new message with what the reading pane takes from the same
/// link: its recipients and its subject.
/// </summary>
public class PreviewLinkTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("about:blank")]
    [InlineData("data:text/html;charset=utf-8,<p>preview</p>")]
    public void ThePreviewsOwnDocumentLoadsAreLetThrough(string? uri) =>
        Assert.Equal(PreviewLinkKind.Own, PreviewLinkRouter.Route(uri).Kind);

    [Theory]
    [InlineData("https://example.com/page")]
    [InlineData("http://example.com")]
    public void WebLinksOpenInTheBrowser(string uri) =>
        Assert.Equal(new PreviewLink(PreviewLinkKind.External), PreviewLinkRouter.Route(uri));

    [Theory]
    [InlineData("mailto:x@example.com", "x@example.com", null)]
    [InlineData("mailto:x@example.com?bcc=someone@example.com&body=text", "x@example.com", null)]
    [InlineData("mailto:x@example.com?cc=a@example.com&attach=C:%5CUsers%5Cme%5Csecret.txt", "x@example.com", null)]
    [InlineData("MAILTO:x@example.com?subject=Hi", "x@example.com", "Hi")]
    [InlineData("mailto:list-request@example.com?subject=unsubscribe&bcc=spy@example.com",
                "list-request@example.com", "unsubscribe")]
    // The subject is cleaned to one line, as the reading pane cleans it.
    [InlineData("mailto:x@example.com?subject=Line%0D%0ABcc:%20y@example.com", "x@example.com", "Line Bcc: y@example.com")]
    // Links System.Uri cannot parse, which the allow-list would refuse: the preview reads them with
    // #1196's address parser, as the reading pane does, so a link that opens there opens here too.
    [InlineData("mailto:a@example.com,b@example.com", "a@example.com, b@example.com", null)]
    [InlineData("mailto:a%40example.com", "a@example.com", null)]
    [InlineData("mailto:Jane%20%3Cj@example.com%3E", "j@example.com", null)]
    // Activating a link in the preview is Enter, not New Message to This Address: the same
    // recipients and subject as Enter in the reading pane, to= fields included.
    [InlineData("mailto:x@example.com?to=y@example.com", "x@example.com, y@example.com", null)]
    [InlineData("mailto:?to=a@example.com&subject=Hello", "a@example.com", "Hello")]
    public void EmailLinksOpenANewMessageWithTheirRecipientsAndSubject(string uri, string address, string? subject) =>
        Assert.Equal(new PreviewLink(PreviewLinkKind.Email, new MailtoRequest(address, subject)), PreviewLinkRouter.Route(uri));

    /// <summary>
    /// The preview reads an email link exactly as the reading pane does, so the same link gives the
    /// same new message in both places (the preview kept only the address in its first version).
    /// </summary>
    [Theory]
    [InlineData("mailto:list-request@example.com?subject=unsubscribe")]
    [InlineData("mailto:a@example.com;b@example.com?to=c@example.com&subject=%20Two%20%20spaces%20")]
    [InlineData("mailto:x@example.com?subject=" + "%E2%80%AEevil")]
    public void ThePreviewReadsAnEmailLinkAsTheReadingPaneDoes(string uri) =>
        Assert.Equal(MailtoLink.Parse(uri), PreviewLinkRouter.Route(uri).Request);

    [Theory]
    [InlineData("mailto:")]
    [InlineData("mailto:?bcc=someone@example.com&body=text")]
    [InlineData("mailto:x@example.com%0D%0ABcc:someone@example.com")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-msdt:/id PCWDiagnostic")]
    [InlineData("mailto:not-an-address")]
    public void EverythingElseIsRefused(string uri) =>
        Assert.Equal(PreviewLinkKind.Refused, PreviewLinkRouter.Route(uri).Kind);

    /// <summary>
    /// The allow-list parses through <see cref="System.Uri"/>, which ignores leading spaces. A link that
    /// is an email link to the parser must never be routed to the shell because its first characters
    /// are not "mailto:".
    /// </summary>
    [Theory]
    [InlineData(" mailto:x@example.com?bcc=someone@example.com")]
    [InlineData("\tmailto:x@example.com?body=text")]
    [InlineData("mailto:x@example.com?bcc=someone@example.com")]
    [InlineData("mailto:a@example.com,b@example.com?bcc=someone@example.com")]
    [InlineData("mailto:not-an-address?bcc=someone@example.com")]
    public void AnEmailLinkNeverReachesTheShell(string uri) =>
        Assert.NotEqual(PreviewLinkKind.External, PreviewLinkRouter.Route(uri).Kind);

    // ── Carrying a routed link out ───────────────────────────────────────────

    [Theory]
    [InlineData("mailto:x@example.com?bcc=someone@example.com&body=text&subject=Hi", true, false)]
    // A space before "mailto:" is ignored, as Uri ignores it: the link is read as the email link it is
    // to the allow-list, and composes to its address and subject, its bcc dropped (#1196's MailtoLink).
    // It still never reaches the shell (AnEmailLinkNeverReachesTheShell).
    [InlineData(" mailto:x@example.com?bcc=someone@example.com&subject=Hi", true, false)]
    [InlineData("https://example.com", false, true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false, false)]
    [InlineData("mailto:?body=text", false, false)]
    public void EachKindGoesOnlyWhereItBelongs(string uri, bool composes, bool opensExternally)
    {
        var composed = new List<MailtoRequest>();
        var external = new List<string?>();

        var opened = PreviewLinkRouter.Open(PreviewLinkRouter.Route(uri), uri,
            r => { composed.Add(r); return true; },
            u => { external.Add(u); return true; });

        Assert.Equal(composes || opensExternally, opened);
        Assert.Equal(composes ? [new MailtoRequest("x@example.com", "Hi")] : [], composed);
        Assert.Equal(opensExternally ? [uri] : [], external);
    }

    [Fact]
    public void AnEmailLinkWithNothingToComposeIsReportedAsNotOpened()
    {
        var link = PreviewLinkRouter.Route("mailto:x@example.com");
        Assert.False(PreviewLinkRouter.Open(link, "mailto:x@example.com", compose: null, _ => true));
        Assert.False(PreviewLinkRouter.Open(link, "mailto:x@example.com", _ => false, _ => true));
    }

    // ── The compose window's side ────────────────────────────────────────────

    private sealed class TwoAccounts : IAccountService
    {
        public static readonly AccountModel First  = new() { AccountName = "First",  IsDefault = true };
        public static readonly AccountModel Second = new() { AccountName = "Second" };
        public List<AccountModel> LoadAccounts() => [First, Second];
        public void SaveAccounts(List<AccountModel> accounts) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    private static ComposeViewModel ComposeFrom(AccountModel account)
    {
        var vm = new ComposeViewModel(new StubSmtpService(), new TwoAccounts(),
            new StubCredentialService(), new StubImapMailService(), new StubTemplateService());
        vm.Seed(new ComposeModel { AccountId = account.Id, Subject = "Draft", Body = "Body" });
        return vm;
    }

    [Fact]
    public void ANewMessageGoesFromTheAccountThisMessageIsSentFrom()
    {
        var vm = ComposeFrom(TwoAccounts.Second);
        ComposeModel? opened = null;
        vm.OpenComposeAction = m => opened = m;

        Assert.True(vm.ComposeFromLink(new MailtoRequest("x@example.com", "unsubscribe")));

        Assert.NotNull(opened);
        Assert.Equal(ComposeKind.NewMessage, opened.Kind);
        Assert.Equal(TwoAccounts.Second.Id, opened.AccountId);
        Assert.Equal("x@example.com", opened.To);
        Assert.Equal("unsubscribe", opened.Subject);
        Assert.Equal(string.Empty, opened.Cc);
        Assert.Equal(string.Empty, opened.Bcc);
        Assert.Equal(string.Empty, opened.Body);
    }

    [Fact]
    public void ALinkWithNoSubjectOpensWithAnEmptySubject()
    {
        var vm = ComposeFrom(TwoAccounts.First);
        ComposeModel? opened = null;
        vm.OpenComposeAction = m => opened = m;

        Assert.True(vm.ComposeFromLink(new MailtoRequest("x@example.com", null)));

        Assert.Equal(string.Empty, opened?.Subject);
    }

    /// <summary>The whole path, from the link the preview was handed to the new message it asks for.</summary>
    [Fact]
    public void APreviewLinkReachesTheNewMessageWithItsSubjectAndNoBcc()
    {
        var vm = ComposeFrom(TwoAccounts.Second);
        ComposeModel? opened = null;
        vm.OpenComposeAction = m => opened = m;
        const string uri = "mailto:list-request@example.com?subject=unsubscribe&bcc=spy@example.com";

        Assert.True(PreviewLinkRouter.Open(PreviewLinkRouter.Route(uri), uri, vm.ComposeFromLink, _ => false));

        Assert.NotNull(opened);
        Assert.Equal("list-request@example.com", opened.To);
        Assert.Equal("unsubscribe", opened.Subject);
        Assert.Equal(string.Empty, opened.Bcc);
        Assert.Equal(TwoAccounts.Second.Id, opened.AccountId);
    }

    [Fact]
    public void TheNewMessageFollowsAChangedFromAccount()
    {
        var vm = ComposeFrom(TwoAccounts.First);
        vm.SenderAccount = vm.SenderAccounts.Single(a => a.Id == TwoAccounts.Second.Id);
        ComposeModel? opened = null;
        vm.OpenComposeAction = m => opened = m;

        vm.ComposeFromLink(new MailtoRequest("x@example.com", null));

        Assert.Equal(TwoAccounts.Second.Id, opened?.AccountId);
    }

    [Fact]
    public void NothingOpenedIsReportedAsSuch()
    {
        var vm = ComposeFrom(TwoAccounts.First);
        Assert.False(vm.ComposeFromLink(new MailtoRequest("x@example.com", "Hi")));   // nothing set to open a window

        var calls = 0;
        vm.OpenComposeAction = _ => calls++;
        Assert.False(vm.ComposeFromLink(new MailtoRequest("   ", "Hi")));
        Assert.Equal(0, calls);
    }
}
