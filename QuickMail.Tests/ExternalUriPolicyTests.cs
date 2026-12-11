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
    [InlineData("mailto:x@example.com?cc=a@example.com&subject=Hi", "mailto:x@example.com")]
    [InlineData("mailto:x@example.com#frag", "mailto:x@example.com")]
    [InlineData("MAILTO:x@example.com?body=hello", "mailto:x@example.com")]
    [InlineData("  mailto:x@example.com?bcc=spy@example.com  ", "mailto:x@example.com")]
    [InlineData("mailto:first.last%2Btag@example.com?body=x", "mailto:first.last%2Btag@example.com")]
    public void EmailLinksReachTheShellAsTheAddressOnly(string uri, string expected) =>
        Assert.Equal(expected, ExternalUriPolicy.ShellTargetFor(uri));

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
    /// Whatever an email link carries, what reaches the shell is <c>mailto:</c> and an address: no
    /// field separator survives.
    /// </summary>
    [Theory]
    [InlineData("mailto:x@example.com?bcc=spy@example.com&body=hello&attach=c:\\secret.txt")]
    [InlineData(" mailto:x@example.com?cc=a@example.com")]
    [InlineData("\tmailto:x@example.com?body=hello")]
    [InlineData("mailto:x@example.com?subject=a%3Fb&body=c")]
    public void NoEmailLinkKeepsAFieldOnTheWayToTheShell(string uri)
    {
        var target = ExternalUriPolicy.ShellTargetFor(uri);
        if (target is null) return;
        Assert.StartsWith("mailto:", target);
        Assert.DoesNotContain('?', target);
        Assert.DoesNotContain('&', target);
        Assert.DoesNotContain('#', target);
    }

    [Fact]
    public void TryOpenExternal_ReturnsFalseForBlockedUri_WithoutThrowing()
    {
        Assert.False(ExternalUriPolicy.TryOpenExternal("file:///C:/evil.exe"));
        Assert.False(ExternalUriPolicy.TryOpenExternal(null));
    }
}
