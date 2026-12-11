using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

public class ExternalUriPolicyTests
{
    [Theory]
    [InlineData("http://example.com")]
    [InlineData("https://example.com/path?query=1#frag")]
    [InlineData("HTTPS://EXAMPLE.COM")]
    [InlineData("mailto:kelly@example.com")]
    [InlineData("mailto:kelly@example.com?subject=Hi%20there")]
    public void IsAllowed_PermitsHttpHttpsAndMailto(string uri)
    {
        Assert.True(ExternalUriPolicy.IsAllowed(uri));
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("file://attacker-server/share/payload.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("search-ms:query=foo")]
    [InlineData("ms-msdt:/id PCWDiagnostic")]
    [InlineData("ms-settings:network")]
    [InlineData("data:text/html,<b>x</b>")]
    [InlineData("ftp://example.com/file")]
    [InlineData("skype:someone?call")]
    [InlineData("ldap://example.com")]
    [InlineData("quickmail:ics-accept")]
    [InlineData("about:blank")]
    public void IsAllowed_BlocksEverythingElse(string uri)
    {
        Assert.False(ExternalUriPolicy.IsAllowed(uri));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a uri at all")]
    [InlineData("example.com/no-scheme")]
    [InlineData("//protocol-relative.example.com")]
    public void IsAllowed_BlocksMissingOrRelativeUris(string? uri)
    {
        Assert.False(ExternalUriPolicy.IsAllowed(uri));
    }

    [Theory]
    // Scheme confusion attempts: the allowed scheme name embedded somewhere it doesn't count.
    [InlineData("file://http/https")]
    [InlineData("vbscript:http://example.com")]
    [InlineData(" javascript:alert(1)")]
    public void IsAllowed_IsNotFooledByEmbeddedSchemeNames(string uri)
    {
        Assert.False(ExternalUriPolicy.IsAllowed(uri));
    }

    // ── What reaches the shell (issue #1231) ─────────────────────────────────

    [Theory]
    [InlineData("https://example.com/path?query=1#frag")]
    [InlineData("http://example.com")]
    public void WebLinksReachTheShellAsTheyAre(string uri) =>
        Assert.Equal(uri, ExternalUriPolicy.ShellTargetFor(uri));

    [Theory]
    [InlineData("mailto:x@example.com", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com?bcc=spy@example.com&body=hello", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com?attach=C:%5CUsers%5Cme%5Csecret.txt", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com#frag", "mailto:x@example.com")]
    [InlineData("MAILTO:x@example.com?body=hello", "mailto:x@example.com")]
    [InlineData("  mailto:x@example.com?bcc=spy@example.com  ", "mailto:x@example.com")]
    [InlineData("mailto:first.last%2Btag@example.com?body=x", "mailto:first.last%2Btag@example.com")]
    public void EmailLinksReachTheShellAsTheAddressOnly(string uri, string expected) =>
        Assert.Equal(expected, ExternalUriPolicy.ShellTargetFor(uri));

    /// <summary>List unsubscribe links depend on the subject, so it is the one field kept, re-encoded.</summary>
    [Theory]
    [InlineData("mailto:list-request@example.com?subject=unsubscribe", "mailto:list-request@example.com?subject=unsubscribe")]
    [InlineData("mailto:x@example.com?cc=a@example.com&subject=Hi&body=b", "mailto:x@example.com?subject=Hi")]
    [InlineData("mailto:x@example.com?SUBJECT=Hi%20there", "mailto:x@example.com?subject=Hi%20there")]
    [InlineData("mailto:x@example.com?subject=a%3Fb%26bcc%3Dspy", "mailto:x@example.com?subject=a%3Fb%26bcc%3Dspy")]
    [InlineData("mailto:x@example.com?subject=C%2B%2B+notes", "mailto:x@example.com?subject=C%2B%2B%2Bnotes")]
    [InlineData("mailto:x@example.com?subject=first&subject=second", "mailto:x@example.com?subject=first")]
    [InlineData("mailto:x@example.com?subject=Hi%0D%0ABcc:spy@example.com", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com?subject=a%E2%80%AEb", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com?subject=", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com?subject=%20%20", "mailto:x@example.com")]
    public void TheSubjectIsKeptWhenItIsSafe(string uri, string expected) =>
        Assert.Equal(expected, ExternalUriPolicy.ShellTargetFor(uri));

    [Fact]
    public void AnOverlongSubjectIsLeftOut()
    {
        var subject = new string('a', ExternalUriPolicy.MaxMailtoSubjectLength + 1);
        Assert.Equal("mailto:x@example.com", ExternalUriPolicy.ShellTargetFor("mailto:x@example.com?subject=" + subject));
    }

    [Theory]
    [InlineData("mailto:")]
    [InlineData("mailto:?bcc=spy@example.com&body=hello")]
    [InlineData("mailto:x@example.com%0D%0ABcc:spy@example.com")]
    [InlineData("mailto:x@example.com%3Fbcc=spy@example.com")]
    [InlineData("mailto:x@example.com%26bcc=spy@example.com")]
    [InlineData("mailto:x%20y@example.com")]
    [InlineData("mailto:x%E2%80%AE@example.com")]   // right-to-left override
    [InlineData("mailto:x%E2%80%8B@example.com")]   // zero-width space
    [InlineData("mailto:x%00@example.com")]
    [InlineData("mailto:%ZZ@example.com")]
    [InlineData("mailto:\"john\"@example.com")]          // quoted local part: rare, refused on purpose
    [InlineData("\u00A0mailto:x@example.com")]           // Uri itself refuses a leading NBSP
    [InlineData("\u0001mailto:x@example.com")]           // and a leading control character
    [InlineData("file:///C:/evil.exe")]
    [InlineData(null)]
    public void WhatCannotBePassedOnSafelyIsRefused(string? uri) =>
        Assert.Null(ExternalUriPolicy.ShellTargetFor(uri));

    [Fact]
    public void AnOverlongAddressIsRefused()
    {
        var address = new string('a', ExternalUriPolicy.MaxMailtoAddressLength) + "@example.com";
        Assert.Null(ExternalUriPolicy.ShellTargetFor("mailto:" + address));
    }

    /// <summary>
    /// Whatever an email link carries, what reaches the shell is <c>mailto:</c>, the address and at most
    /// a subject: no other field survives.
    /// </summary>
    [Theory]
    [InlineData("mailto:x@example.com?bcc=spy@example.com&body=hello&attach=c:\\secret.txt", "mailto:x@example.com")]
    [InlineData(" mailto:x@example.com?cc=a@example.com", "mailto:x@example.com")]
    [InlineData("\tmailto:x@example.com?body=hello", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com?subject=a%3Fb&body=c&bcc=spy@example.com", "mailto:x@example.com?subject=a%3Fb")]
    public void NoEmailLinkKeepsAnotherFieldOnTheWayToTheShell(string uri, string expected)
    {
        var target = ExternalUriPolicy.ShellTargetFor(uri);
        Assert.NotNull(target);
        Assert.Equal(expected, target);
        Assert.DoesNotContain('&', target);
        Assert.DoesNotContain('#', target);
        Assert.True(target.Split('?').Length <= 2);
    }

    [Fact]
    public void TryOpenExternal_ReturnsFalseForBlockedUri_WithoutThrowing()
    {
        Assert.False(ExternalUriPolicy.TryOpenExternal("file:///C:/evil.exe"));
        Assert.False(ExternalUriPolicy.TryOpenExternal(null));
    }
}
