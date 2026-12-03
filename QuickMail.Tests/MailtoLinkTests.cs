using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// An email link in a message opens QuickMail's own compose window, never the mail program Windows
/// has registered. Handing the link to Windows passed on every field the sender wrote into it — a
/// cc or bcc to themselves, a body, and in some mail programs an attach= naming a file on this
/// computer. Only the address and the subject are taken; the subject is cleaned to a single line.
/// </summary>
public class MailtoLinkTests
{
    // ── Reading the link ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AddressOnly()
        => Assert.Equal(new MailtoRequest("someone@example.com", null),
                        MailtoLink.Parse("mailto:someone@example.com"));

    [Fact]
    public void SubjectIsKept_ForUnsubscribeLinks()
        => Assert.Equal(new MailtoRequest("leave@list.example", "unsubscribe"),
                        MailtoLink.Parse("mailto:leave@list.example?subject=unsubscribe"));

    [Fact]
    public void SubjectIsDecoded()
        => Assert.Equal("Hello there, 100% sure",
                        MailtoLink.Parse("mailto:a@example.com?subject=Hello%20there%2C%20100%25%20sure")?.Subject);

    [Fact]
    public void SubjectNameIgnoresCase()
        => Assert.Equal("Hi", MailtoLink.Parse("MAILTO:a@example.com?SUBJECT=Hi")?.Subject);

    [Fact]
    public void PlusInSubject_IsAPlus()
        // RFC 6068: a mailto is not a form submission, so "+" is not a space.
        => Assert.Equal("C++ question", MailtoLink.Parse("mailto:a@example.com?subject=C++%20question")?.Subject);

    [Fact]
    public void EveryOtherField_IsDropped()
    {
        var request = MailtoLink.Parse(
            "mailto:a@example.com?cc=c@example.com&subject=Hi&bcc=spy@evil.example" +
            "&body=Send%20the%20file&attach=C:%5CUsers%5Cme%5Csecret.txt&to=more@evil.example");

        Assert.Equal(new MailtoRequest("a@example.com", "Hi"), request);
    }

    [Theory]
    [InlineData("mailto:a@example.com?subject=Hi%0D%0ABcc:%20spy@evil.example", "Hi Bcc: spy@evil.example")]
    [InlineData("mailto:a@example.com?subject=Hi%0ABcc:%20spy@evil.example", "Hi Bcc: spy@evil.example")]
    [InlineData("mailto:a@example.com?subject=Tab%09and%E2%80%A8separator", "Tab and separator")]
    [InlineData("mailto:a@example.com?subject=%20%20Lots%20%20%20of%20%20space%20", "Lots of space")]
    public void Subject_IsOneCleanLine(string href, string expected)
    {
        var subject = MailtoLink.Parse(href)?.Subject;
        Assert.Equal(expected, subject);
        Assert.DoesNotContain('\r', subject!);
        Assert.DoesNotContain('\n', subject!);
    }

    [Fact]
    public void LongSubject_IsCut()
    {
        var subject = MailtoLink.Parse("mailto:a@example.com?subject=" + new string('x', 5000))?.Subject;
        Assert.Equal(MailtoLink.MaxSubjectLength, subject?.Length);
    }

    [Fact]
    public void LongSubject_IsNotCutInsideACharacterPair()
    {
        // An emoji is two UTF-16 units; cutting between them leaves half a character.
        var subject = MailtoLink.Parse("mailto:a@example.com?subject=" + new string('x', MailtoLink.MaxSubjectLength - 1)
                                       + "%F0%9F%98%80")?.Subject;
        Assert.NotNull(subject);
        Assert.False(char.IsHighSurrogate(subject![^1]), "subject ends in half a character");
    }

    [Theory]
    [InlineData("mailto:a@example.com?subject=")]
    [InlineData("mailto:a@example.com?subject=%20%20")]
    [InlineData("mailto:a@example.com?subject")]
    [InlineData("mailto:a@example.com?")]
    public void EmptySubject_IsNone(string href)
        => Assert.Equal(new MailtoRequest("a@example.com", null), MailtoLink.Parse(href));

    [Fact]
    public void FirstSubjectWins()
        => Assert.Equal("First", MailtoLink.Parse("mailto:a@example.com?subject=First&subject=Second")?.Subject);

    [Theory]
    [InlineData("mailto:a%0Ab@example.com")]
    [InlineData("mailto:a%0D%0Ab@example.com")]
    [InlineData("mailto:")]
    [InlineData("mailto:?subject=No%20address")]
    [InlineData("https://example.com/")]
    [InlineData("quickmail:ics-accept")]
    [InlineData("")]
    [InlineData(null)]
    public void NotAUsableEmailLink_IsNull(string? href)
        => Assert.Null(MailtoLink.Parse(href));

    // ── Activating a link ───────────────────────────────────────────────────────────────────────

    private sealed class Recorder
    {
        public List<MailtoRequest> Composed { get; } = [];
        public List<string> Opened { get; } = [];
        public bool Open(string uri) => MailtoLink.Open(uri, Composed.Add, u => { Opened.Add(u); return true; });
    }

    [Fact]
    public void EmailLink_OpensQuickMailCompose_AndNothingGoesToWindows()
    {
        var r = new Recorder();

        Assert.True(r.Open("mailto:a@example.com?subject=Hi&bcc=spy@evil.example&attach=C:%5Csecret.txt"));

        Assert.Equal([new MailtoRequest("a@example.com", "Hi")], r.Composed);
        Assert.Empty(r.Opened);
    }

    [Fact]
    public void EmailLink_InCapitals_StillOpensQuickMailCompose()
    {
        var r = new Recorder();
        r.Open("MAILTO:a@example.com");
        Assert.Single(r.Composed);
        Assert.Empty(r.Opened);
    }

    [Fact]
    public void WebLink_StillGoesToTheBrowser()
    {
        var r = new Recorder();

        Assert.True(r.Open("https://example.com/page?a=1"));

        Assert.Equal(["https://example.com/page?a=1"], r.Opened);
        Assert.Empty(r.Composed);
    }

    [Theory]
    [InlineData("mailto:a%0Ab@example.com")]
    [InlineData("mailto:")]
    [InlineData("mailto:?bcc=spy@evil.example")]
    public void UnusableEmailLink_GoesNowhere_NotToWindowsEither(string href)
    {
        var r = new Recorder();

        Assert.False(r.Open(href));

        Assert.Empty(r.Composed);
        Assert.Empty(r.Opened);
    }

    /// <summary>
    /// A link with something in front of "mailto:" that the allow-list ignores. Uri trims it, so
    /// ExternalUriPolicy reads an email link and would hand it to Windows whole; deciding by the
    /// raw text alone took it for "not an email link" and did exactly that. Chromium strips these
    /// characters from a link before QuickMail sees it, so this protects any future caller that
    /// passes a link Chromium has not cleaned up.
    /// </summary>
    [Theory]
    [InlineData(" mailto:a@example.com?subject=Hi&bcc=spy@evil.example")]
    [InlineData("  mailto:a@example.com?subject=Hi&bcc=spy@evil.example  ")]
    [InlineData("\tmailto:a@example.com?subject=Hi&bcc=spy@evil.example")]
    [InlineData("\r\nmailto:a@example.com?subject=Hi&bcc=spy@evil.example")]
    [InlineData("mailto:a@example.com?subject=Hi&bcc=spy@evil.example\n")]
    public void EmailLinkWithSurroundingSpace_StillOpensQuickMailCompose(string href)
    {
        // Guard the guard: if the allow-list stops accepting this, the test no longer shows that
        // Windows would otherwise have been handed it.
        Assert.True(ExternalUriPolicy.IsAllowed(href), "the allow-list no longer accepts this input");

        var r = new Recorder();
        Assert.True(r.Open(href));

        Assert.Empty(r.Opened);
        Assert.Equal([new MailtoRequest("a@example.com", "Hi")], r.Composed);
    }

    [Theory]
    [InlineData(" mailto:a@example.com", true)]
    [InlineData("MailTo:a@example.com", true)]
    [InlineData("mailto:a%40b.com", true)]       // does not parse, but is still an email link
    [InlineData(" https://example.com/", false)]
    [InlineData("https://example.com/?next=mailto:a@example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsMailto_ReadsTheSchemeNotTheFirstCharacters(string? href, bool expected)
        => Assert.Equal(expected, MailtoLink.IsMailto(href));

    // ── The link context menu ───────────────────────────────────────────────────────────────────

    private static (List<MailtoRequest> Composed, List<string> Opened, List<string> Reported) RunMenu(
        string label, string href)
    {
        var composed = new List<MailtoRequest>();
        var opened = new List<string>();
        var reported = new List<string>();
        var entry = LinkContextMenuSupport.ItemsFor(new LinkContextMenuSupport.Link(href, "Write to us"))
                                          .Single(i => i.Label == label);
        entry.Run(new LinkContextMenuSupport.MenuContext(
            new NullClipboard(), reported.Add, composed.Add, u => { opened.Add(u); return true; }));
        return (composed, opened, reported);
    }

    private sealed class NullClipboard : QuickMail.Services.IClipboardService
    {
        public bool SetText(string text) => true;
        public string GetText() => string.Empty;
    }

    [Fact]
    public void MenuOpen_OnAnEmailLink_OpensQuickMailCompose_WithTheSubject()
    {
        var (composed, opened, reported) = RunMenu("Open", "mailto:a@example.com?subject=Hi&bcc=spy@evil.example");

        Assert.Equal([new MailtoRequest("a@example.com", "Hi")], composed);
        Assert.Empty(opened);
        Assert.Equal([string.Empty], reported);
    }

    [Fact]
    public void MenuOpen_OnAWebLink_StillGoesToTheBrowser()
    {
        var (composed, opened, _) = RunMenu("Open", "https://example.com/");
        Assert.Equal(["https://example.com/"], opened);
        Assert.Empty(composed);
    }

    [Fact]
    public void MenuNewMessageToThisAddress_StillTakesOnlyTheAddress()
    {
        var (composed, opened, _) = RunMenu("New Message to This Address", "mailto:a@example.com?subject=Hi");
        Assert.Equal([new MailtoRequest("a@example.com", null)], composed);
        Assert.Empty(opened);
    }

    // ── The compose window it asks for ──────────────────────────────────────────────────────────

    private static MainViewModel MakeVm() => new(
        new StubImapMailService(), new StubAccountService(), new StubCredentialService(),
        new StubLocalStoreService(), new StubOAuthService(), new StubSyncService(),
        new StubConfigService(), new StubCommandRegistry(), new StubViewService(),
        new StubRuleService(), new StubSmtpService());

    [Fact]
    public void ComposeToAddress_FillsInTheSubject()
    {
        var vm = MakeVm();
        ComposeModel? opened = null;
        vm.ComposeRequested += m => opened = m;

        vm.ComposeToAddress("a@example.com", "unsubscribe");

        Assert.NotNull(opened);
        Assert.Equal(ComposeKind.NewMessage, opened!.Kind);
        Assert.Equal("a@example.com", opened.To);
        Assert.Equal("unsubscribe", opened.Subject);
        Assert.True(string.IsNullOrEmpty(opened.Body));
    }

    [Fact]
    public void ComposeToAddress_WithNoSubject_LeavesItEmpty()
    {
        var vm = MakeVm();
        ComposeModel? opened = null;
        vm.ComposeRequested += m => opened = m;

        vm.ComposeToAddress("a@example.com");

        Assert.Equal(string.Empty, opened?.Subject);
    }

    // ── Both message views route links through MailtoLink.Open ──────────────────────────────────

    /// <summary>
    /// The reading pane and the message window open links from three events each (a navigation, a
    /// new-window request, and the link menu's Open). A direct call to TryOpenExternal there would
    /// hand an email link, every field and all, to whatever mail program Windows has registered.
    /// </summary>
    [Theory]
    [InlineData("QuickMail/Views/MainWindow.xaml.cs")]
    [InlineData("QuickMail/Views/MessageWindow.xaml.cs")]
    [InlineData("QuickMail/Views/LinkContextMenuSupport.cs")]
    public void MessageViews_NeverHandALinkStraightToWindows(string file)
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), file));

        var direct = Regex.Matches(source, @"TryOpenExternal\b")
            .Where(m => !LineOf(source, m.Index).Contains("MailtoLink.Open(", StringComparison.Ordinal)
                     && !LineOf(source, m.Index).TrimStart().StartsWith("//", StringComparison.Ordinal)
                     && !LineOf(source, m.Index).TrimStart().StartsWith("///", StringComparison.Ordinal))
            .Select(m => LineOf(source, m.Index).Trim())
            .ToList();

        Assert.Empty(direct);
        Assert.Contains("MailtoLink.Open(", source, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new InvalidOperationException("Repo source tree not found from " + AppContext.BaseDirectory + ".");
    }

    private static string LineOf(string source, int index)
    {
        var start = source.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        var end = source.IndexOf('\n', index);
        return source[start..(end < 0 ? source.Length : end)];
    }
}
