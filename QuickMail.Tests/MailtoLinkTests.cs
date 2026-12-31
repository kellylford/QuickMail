using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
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

    /// <summary>
    /// Everything but the recipients and the subject. A to= field is a recipient, shown in To like
    /// the address part, so it is kept (see ToField_AddsRecipients); cc and bcc are not.
    /// </summary>
    [Fact]
    public void EveryOtherField_IsDropped()
    {
        var request = MailtoLink.Parse(
            "mailto:a@example.com?cc=c@example.com&subject=Hi&bcc=spy@evil.example" +
            "&body=Send%20the%20file&attach=C:%5CUsers%5Cme%5Csecret.txt&in-reply-to=%3Cx@evil.example%3E");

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

    /// <summary>
    /// Several addresses, as RFC 6068 writes them (commas) and as some senders do (semicolons). Each
    /// is kept, and they reach the To field joined the way QuickMail writes a list.
    /// </summary>
    [Theory]
    [InlineData("mailto:a@example.com,b@example.com?subject=Hi", "a@example.com, b@example.com")]
    [InlineData("mailto:a@example.com,%20b@example.com", "a@example.com, b@example.com")]
    [InlineData("mailto:a@example.com;b@example.com", "a@example.com, b@example.com")]
    [InlineData("mailto:a@example.com,,b@example.com,", "a@example.com, b@example.com")]
    [InlineData("mailto:a%40example.com", "a@example.com")]
    public void SeveralAddresses_AreAllKept(string href, string expected)
        => Assert.Equal(expected, MailtoLink.Parse(href)?.Address);

    /// <summary>
    /// <see cref="Uri"/> refuses a mailto link with more than one address, so a link checked only
    /// through it was refused outright. Guard the guard: if Uri starts accepting these, this test no
    /// longer shows that MailtoLink reads them itself.
    /// </summary>
    [Fact]
    public void SeveralAddresses_AreReadEvenThoughUriRefusesThem()
    {
        const string href = "mailto:a@example.com,b@example.com";
        Assert.False(Uri.TryCreate(href, UriKind.Absolute, out _), "Uri now accepts this; the test no longer proves anything");
        Assert.Equal("a@example.com, b@example.com", MailtoLink.Parse(href)?.Address);
    }

    /// <summary>
    /// The address gets the same check as the subject, but refused rather than cleaned: changing an
    /// address could make it someone else's. Only plain addresses are taken, no display names.
    /// </summary>
    [Theory]
    [InlineData("mailto:a%09b@example.com")]             // tab
    [InlineData("mailto:a%E2%80%A8b@example.com")]       // line separator
    [InlineData("mailto:a%E2%80%A9b@example.com")]       // paragraph separator
    [InlineData("mailto:a%00b@example.com")]             // NUL
    [InlineData("mailto:a%20b@example.com")]             // a space inside an address
    [InlineData("mailto:not-an-address")]
    [InlineData("mailto:a@example.com,not-an-address")]
    [InlineData("mailto:Jane%0A%20%3Cjane@example.com%3E")]      // a line break in the name
    [InlineData("mailto:Jane%20%3Cjane%20doe@example.com%3E")]   // a space in the address itself
    [InlineData("mailto:Jane%20%3Cnot-an-address%3E")]
    [InlineData("mailto:Jane%20%3C%3E")]
    public void AddressThatIsNotJustAddresses_IsRefused(string href)
        => Assert.Null(MailtoLink.Parse(href));

    /// <summary>
    /// Invisible formatting characters (Unicode category Cf) make an address show as something other
    /// than where the mail goes: a right-to-left override reverses what follows, a zero-width space
    /// hides inside it. An address holding any of them is refused, like one holding a control
    /// character.
    /// </summary>
    [Theory]
    [InlineData("mailto:%E2%80%AEmoc.knab@evil.example")]   // U+202E right-to-left override
    [InlineData("mailto:a%E2%80%8Bb@example.com")]          // U+200B zero-width space
    [InlineData("mailto:a@exam%E2%81%A6ple.com")]           // U+2066 left-to-right isolate
    [InlineData("mailto:%EF%BB%BFa@example.com")]           // U+FEFF zero-width no-break space
    [InlineData("mailto:a%E2%80%8Db@example.com")]          // U+200D zero-width joiner
    [InlineData("mailto:Jane%20%3Ca%E2%80%AEb@example.com%3E")]
    [InlineData("mailto:?to=a%C2%ADb@example.com")]         // U+00AD soft hyphen, in a to= field
    [InlineData("mailto:a%F3%A0%80%81b@example.com")]       // U+E0001 language tag, outside the BMP
    public void AddressWithInvisibleFormatting_IsRefused(string href)
        => Assert.Null(MailtoLink.Parse(href));

    /// <summary>
    /// In the subject the same characters are removed: a right-to-left override would make the
    /// subject read differently from what is sent. The two joiners stay, because Persian and other
    /// scripts need the non-joiner to spell words and emoji sequences are built with the joiner.
    /// </summary>
    [Theory]
    [InlineData("subject=%E2%80%AEtnemyap%20lecnac", "tnemyap lecnac")]
    [InlineData("subject=pay%E2%80%8Bment", "payment")]
    [InlineData("subject=%E2%81%A6Hi%E2%81%A9", "Hi")]
    [InlineData("subject=soft%C2%ADhyphen", "softhyphen")]
    [InlineData("subject=Hi%F3%A0%81%A9%F3%A0%81%A7%F3%A0%81%AE%F3%A0%81%AF%F3%A0%81%B2%F3%A0%81%A5", "Hi")] // tag characters hiding "ignore"
    [InlineData("subject=%D9%85%DB%8C%E2%80%8C%D8%AE%D9%88%D8%A7%D9%87%D9%85", "می‌خواهم")]
    [InlineData("subject=%F0%9F%91%A8%E2%80%8D%F0%9F%91%A9", "\U0001F468‍\U0001F469")]
    public void SubjectInvisibleFormatting_IsRemoved_ButJoinersStay(string query, string expected)
        => Assert.Equal(expected, MailtoLink.Parse("mailto:a@example.com?" + query)?.Subject);

    /// <summary>
    /// A comma or semicolon inside a quoted display name is part of the name, not a separator:
    /// splitting there broke "Doe, Jane" &lt;jane@…&gt; in two and refused a valid link.
    /// </summary>
    [Theory]
    [InlineData("mailto:%22Doe%2C%20Jane%22%20%3Cjane@example.com%3E", "jane@example.com")]
    [InlineData("mailto:%22Doe%2C%20Jane%22%20%3Cjane@example.com%3E,b@example.com", "jane@example.com, b@example.com")]
    [InlineData("mailto:%22Team%3B%20Sales%22%20%3Csales@example.com%3E", "sales@example.com")]
    public void SeparatorInsideAQuotedName_IsPartOfTheName(string href, string expected)
        => Assert.Equal(expected, MailtoLink.Parse(href)?.Address);

    [Theory]
    [InlineData("mailto:%22Doe%2C%20jane@example.com")]     // a quote never closed
    [InlineData("mailto:%22Doe%22%2C%20%22%3Cjane@example.com%3E")]
    public void UnbalancedQuotes_AreRefused(string href)
        => Assert.Null(MailtoLink.Parse(href));

    /// <summary>
    /// The same recipient twice, from the address part and a to= field (some list software writes
    /// both), or with the domain in another case: kept once, as first written.
    /// </summary>
    [Theory]
    [InlineData("mailto:list@example.com?to=list@example.com", "list@example.com")]
    [InlineData("mailto:list@example.com,list@EXAMPLE.com", "list@example.com")]
    [InlineData("mailto:a@example.com,b@example.com,a@example.com", "a@example.com, b@example.com")]
    [InlineData("mailto:Jane%20%3Cjane@example.com%3E?to=jane@example.com", "jane@example.com")]
    public void DuplicateRecipients_AreKeptOnce(string href, string expected)
        => Assert.Equal(expected, MailtoLink.Parse(href)?.Address);

    /// <summary>
    /// The part before the @ may be case-sensitive (RFC 5321 leaves it to the receiving server), so
    /// two addresses differing only there are two recipients; dropping one changed who got the mail.
    /// </summary>
    [Fact]
    public void AddressesDifferingOnlyInTheLocalPartsCase_AreBothKept()
        => Assert.Equal("Bob@example.com, bob@example.com", MailtoLink.Parse("mailto:Bob@example.com,bob@example.com")?.Address);

    /// <summary>
    /// The subject is cut to 255 characters, so decoding megabytes of it first was work thrown away,
    /// done on every activation and every time the link menu was built. Only as much of the raw
    /// field as could make 255 characters is decoded.
    /// </summary>
    [Fact]
    public void HugeSubject_IsCutBeforeItIsDecoded()
    {
        var subject = MailtoLink.Parse("mailto:a@example.com?subject=" + new string('x', 2_000_000))?.Subject;
        Assert.Equal(new string('x', MailtoLink.MaxSubjectLength), subject);
        Assert.True(MailtoLink.MaxRawSubjectLength >= MailtoLink.MaxSubjectLength * 12,
            "the raw cap must hold 255 characters at their longest encoding (4 bytes, %XX each)");
    }

    [Fact]
    public void SubjectTextBeyondTheRawCap_IsNotRead()
    {
        // Spaces collapse to nothing at the start, so all that is left within the cap is nothing.
        var href = "mailto:a@example.com?subject=" + string.Concat(Enumerable.Repeat("%20", MailtoLink.MaxRawSubjectLength)) + "Hi";
        Assert.Null(MailtoLink.Parse(href)?.Subject);
    }

    [Fact]
    public void RawCapNeverLeavesHalfAnEscape()
    {
        // The cut falls inside "%41": what is decoded must not end in a stray "%4".
        var href = "mailto:a@example.com?subject=" + new string('a', MailtoLink.MaxRawSubjectLength - 1) + "%41";
        Assert.DoesNotContain('%', MailtoLink.Parse(href)?.Subject ?? string.Empty);
    }

    /// <summary>
    /// A character of three or four UTF-8 bytes is written as three or four escapes, and the cut
    /// could fall between them: the bytes left over were shown as text ("a%E2%80"). The cut backs
    /// off to a whole character, wherever in one it falls; a run of characters the subject drops
    /// (zero-width spaces, tag characters) is what lets the leftover reach the subject at all.
    /// </summary>
    [Theory]
    [InlineData("%E2%80%8B", 1)] [InlineData("%E2%80%8B", 2)] [InlineData("%E2%80%8B", 3)]
    [InlineData("%E2%80%8B", 4)] [InlineData("%E2%80%8B", 5)] [InlineData("%E2%80%8B", 6)]
    [InlineData("%E2%80%8B", 7)] [InlineData("%E2%80%8B", 8)] [InlineData("%E2%80%8B", 9)]
    [InlineData("%F3%A0%80%81", 1)] [InlineData("%F3%A0%80%81", 4)] [InlineData("%F3%A0%80%81", 7)]
    [InlineData("%F3%A0%80%81", 10)] [InlineData("%F3%A0%80%81", 11)] [InlineData("%F3%A0%80%81", 12)]
    public void RawCapNeverSplitsACharacter(string droppedCharacter, int lead)
    {
        var padding = string.Concat(Enumerable.Repeat(droppedCharacter, MailtoLink.MaxRawSubjectLength / droppedCharacter.Length + 2));
        var href = "mailto:a@example.com?subject=" + new string('a', lead) + padding;
        Assert.Equal(new string('a', lead), MailtoLink.Parse(href)?.Subject);
    }

    /// <summary>
    /// Spaces before the subject collapse to nothing, so with a raw cap of a few thousand characters
    /// a run of them pushed the real subject past it and the subject came back empty. The cap is
    /// far beyond anything a real link holds.
    /// </summary>
    [Fact]
    public void SpacesBeforeTheSubject_DoNotPushItPastTheCap()
    {
        var href = "mailto:list@example.com?subject=" + string.Concat(Enumerable.Repeat("%20", 1100)) + "unsubscribe";
        Assert.Equal("unsubscribe", MailtoLink.Parse(href)?.Subject);
    }

    [Fact]
    public void RawSubjectCap_IsAFirmBound()
        => Assert.Equal(64 * 1024, MailtoLink.MaxRawSubjectLength);

    // ── Reporting an outcome ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Report_SaysTheSameThingForEveryPathThatOpensALink()
    {
        var reported = new List<string>();
        MailtoLink.Report(true, reported.Add);
        MailtoLink.Report(false, reported.Add);
        Assert.Equal([string.Empty, MailtoLink.CouldNotOpenText], reported);
    }

    // ── The link menu is offered on every email link Enter opens ────────────────────────────────

    /// <summary>
    /// The menu was offered only for a link <see cref="Uri"/> could parse, so links MailtoLink opens
    /// on Enter (several addresses, an encoded @) had no menu at all: no Open, Copy Address or New
    /// Message to This Address.
    /// </summary>
    [Theory]
    [InlineData("mailto:a@example.com,b@example.com", "a@example.com, b@example.com")]
    [InlineData("mailto:a%40b.com", "a@b.com")]
    [InlineData("mailto:%22Doe%2C%20Jane%22%20%3Cjane@example.com%3E", "jane@example.com")]
    public void LinkMenu_IsOfferedOnEmailLinksUriCannotParse(string href, string recipient)
    {
        Assert.False(ExternalUriPolicy.IsAllowed(href), "the allow-list now accepts this; the test no longer proves anything");

        var link = LinkContextMenuSupport.LinkFor(true, href, true, "Write to us");
        Assert.NotNull(link);
        var labels = LinkContextMenuSupport.ItemsFor(link!).Select(i => i.Label).ToList();
        Assert.Contains("Open", labels);
        Assert.Contains("Copy Address", labels);
        Assert.Contains("New Message to This Address", labels);

        var (composed, _, _) = RunMenu("New Message to This Address", href);
        Assert.Equal([new MailtoRequest(recipient, null)], composed);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("search-ms:query=x")]
    public void LinkMenu_IsStillNotOfferedOnLinksNeitherPathOpens(string href)
        => Assert.Null(LinkContextMenuSupport.LinkFor(true, href, true, "x"));

    /// <summary>
    /// A display name is dropped and its address kept. The name is never used, so nothing the sender
    /// wrote in it reaches the new message; refusing it made a working link say it could not open.
    /// </summary>
    [Theory]
    [InlineData("mailto:Jane%20Doe%20%3Cjane@example.com%3E", "jane@example.com")]
    [InlineData("mailto:%22Jane%22%20%3Cjane@example.com%3E", "jane@example.com")]
    [InlineData("mailto:Jane%20%3Cjane@example.com%3E,b@example.com", "jane@example.com, b@example.com")]
    public void DisplayName_IsDropped_AndItsAddressKept(string href, string expected)
        => Assert.Equal(expected, MailtoLink.Parse(href)?.Address);

    /// <summary>RFC 6068 lets a link name its recipient in a to= field, before or instead of the path.</summary>
    [Theory]
    [InlineData("mailto:?to=unsub@list.example&subject=remove", "unsub@list.example", "remove")]
    [InlineData("mailto:a@example.com?to=b@example.com", "a@example.com, b@example.com", null)]
    [InlineData("mailto:?to=a@example.com&to=b@example.com", "a@example.com, b@example.com", null)]
    [InlineData("mailto:?TO=a%40example.com%2Cb@example.com", "a@example.com, b@example.com", null)]
    public void ToField_AddsRecipients(string href, string expectedAddress, string? expectedSubject)
        => Assert.Equal(new MailtoRequest(expectedAddress, expectedSubject), MailtoLink.Parse(href));

    /// <summary>A to= field goes through the same check as the address: it cannot carry anything else.</summary>
    [Theory]
    [InlineData("mailto:?to=not-an-address")]
    [InlineData("mailto:?to=a@example.com%0ABcc:%20spy@evil.example")]
    [InlineData("mailto:a@example.com?to=not-an-address")]
    [InlineData("mailto:?to=")]
    [InlineData("mailto:?bcc=spy@evil.example")]
    public void ToField_IsCheckedLikeTheAddress(string href)
        => Assert.Null(MailtoLink.Parse(href));

    [Fact]
    public void ToField_CountsTowardTheLengthCap()
    {
        var half = string.Join(",", Enumerable.Range(0, 60).Select(i => $"user{i:D4}@example.com"));
        Assert.True(half.Length < MailtoLink.MaxAddressLength && half.Length * 2 > MailtoLink.MaxAddressLength);
        Assert.Null(MailtoLink.Parse("mailto:" + half + "?to=" + half));
    }

    /// <summary>A #fragment is not part of the link's address or subject, as a browser reads it.</summary>
    [Theory]
    [InlineData("mailto:help@example.com#contact", "help@example.com", null)]
    [InlineData("mailto:a@example.com?subject=Hi#frag", "a@example.com", "Hi")]
    [InlineData("mailto:a@example.com?subject=Issue%20%2342", "a@example.com", "Issue #42")]
    public void Fragment_IsDropped(string href, string expectedAddress, string? expectedSubject)
        => Assert.Equal(new MailtoRequest(expectedAddress, expectedSubject), MailtoLink.Parse(href));

    /// <summary>
    /// Cutting at the limit kept a space that fell on the last position and dropped what followed,
    /// so the subject ended in a space. It never ends in one.
    /// </summary>
    [Theory]
    [InlineData(MailtoLink.MaxSubjectLength - 1)]
    [InlineData(MailtoLink.MaxSubjectLength - 2)]
    [InlineData(MailtoLink.MaxSubjectLength)]
    public void LongSubject_NeverEndsInASpace(int wordLength)
    {
        var subject = MailtoLink.Parse("mailto:a@example.com?subject=" + new string('x', wordLength) + "%20yyyy%20zzzz")?.Subject;
        Assert.NotNull(subject);
        Assert.True(subject!.Length <= MailtoLink.MaxSubjectLength);
        Assert.False(char.IsWhiteSpace(subject[^1]), "subject ends in a space");
    }

    [Fact]
    public void AddressList_LongerThanTheCap_IsRefused()
    {
        string Link(int count) => "mailto:" + string.Join(",",
            Enumerable.Range(0, count).Select(i => $"user{i:D4}@example.com"));
        var fits = Enumerable.Range(1, 1000).Last(n => Link(n).Length - "mailto:".Length <= MailtoLink.MaxAddressLength);

        Assert.NotNull(MailtoLink.Parse(Link(fits)));
        Assert.Null(MailtoLink.Parse(Link(fits + 1)));
    }

    // ── Activating a link ───────────────────────────────────────────────────────────────────────

    private sealed class Recorder
    {
        public List<MailtoRequest> Composed { get; } = [];
        public List<string> Opened { get; } = [];
        public List<string> Reported { get; } = [];
        public bool WindowsOpensIt { get; init; } = true;
        public bool ComposeOpensIt { get; init; } = true;
        private bool Compose(MailtoRequest r) { Composed.Add(r); return ComposeOpensIt; }
        public bool Open(string uri) => MailtoLink.Open(uri, Compose, u => { Opened.Add(u); return WindowsOpensIt; });
        public void Activate(string uri) =>
            MailtoLink.Activate(uri, Compose, u => { Opened.Add(u); return WindowsOpensIt; }, Reported.Add);
    }

    /// <summary>
    /// A usable email link that no compose window takes (a message window whose link was never wired
    /// to the main window) opens nothing, so it must say so rather than report success.
    /// </summary>
    [Fact]
    public void Activate_EmailLinkNothingComposes_SaysItCouldNotOpen()
    {
        var r = new Recorder { ComposeOpensIt = false };
        r.Activate("mailto:a@example.com?subject=Hi");
        Assert.Equal([MailtoLink.CouldNotOpenText], r.Reported);
    }

    [Fact]
    public void MessageWindow_NotWiredToAComposeWindow_SaysNothingOpened()
    {
        var winVm = new MessageWindowViewModel { SelectedMessage = MessageIn(First.Id) };
        Assert.False(winVm.ComposeFromLink(new MailtoRequest("a@example.com", null), MessageIn(First.Id)));
    }

    [Fact]
    public void ComposeFromLink_ReportsWhetherItAskedForACompose()
    {
        var (vm, _) = TwoAccounts();
        Assert.True(vm.ComposeFromLink(new MailtoRequest("a@example.com", null), MessageIn(First.Id)));
        Assert.False(vm.ComposeFromLink(new MailtoRequest(" ", null), MessageIn(First.Id)));
    }

    // ── Activating a link is never silent ───────────────────────────────────────────────────────

    /// <summary>
    /// Pressing Enter on a link that cannot be opened said nothing at all, while Open in the link
    /// menu said "Could not open the link." Both now say it, in the same words.
    /// </summary>
    [Theory]
    [InlineData("mailto:")]
    [InlineData("mailto:a%0Ab@example.com")]
    [InlineData("mailto:not-an-address")]
    public void Activate_UnusableEmailLink_SaysItCouldNotOpen(string href)
    {
        var r = new Recorder();
        r.Activate(href);

        Assert.Equal([MailtoLink.CouldNotOpenText], r.Reported);
        Assert.Empty(r.Composed);
        Assert.Empty(r.Opened);
    }

    [Fact]
    public void Activate_WebLinkWindowsCannotOpen_SaysItCouldNotOpen()
    {
        var r = new Recorder { WindowsOpensIt = false };
        r.Activate("https://example.com/");
        Assert.Equal([MailtoLink.CouldNotOpenText], r.Reported);
    }

    [Fact]
    public void Activate_ALinkThatOpens_ReportsEmpty_SoAnEarlierNoticeIsCleared()
    {
        var r = new Recorder();
        r.Activate("mailto:a@example.com?subject=Hi");
        r.Activate("https://example.com/");
        Assert.Equal([string.Empty, string.Empty], r.Reported);
    }

    [Fact]
    public void CouldNotOpenText_IsTheLinkMenusWording()
        => Assert.Equal("Could not open the link.", MailtoLink.CouldNotOpenText);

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
            new NullClipboard(), reported.Add, r => { composed.Add(r); return true; }, u => { opened.Add(u); return true; }));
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
    public void MenuOpen_OnAnUnusableEmailLink_SaysItCouldNotOpen()
    {
        var (composed, opened, reported) = RunMenu("Open", "mailto:a@example.com,not-an-address");
        Assert.Equal([MailtoLink.CouldNotOpenText], reported);
        Assert.Empty(composed);
        Assert.Empty(opened);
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

    private static readonly AccountModel First  = new() { Id = Guid.NewGuid(), Username = "me@first.example" };
    private static readonly AccountModel Second = new() { Id = Guid.NewGuid(), Username = "me@second.example" };

    /// <summary>A view model with two accounts, the first one selected in the main window.</summary>
    private static (MainViewModel Vm, List<ComposeModel> Opened) TwoAccounts(bool secondIsDefault = false)
    {
        var vm = MakeVm();
        var first  = new AccountModel { Id = First.Id,  Username = First.Username };
        var second = new AccountModel { Id = Second.Id, Username = Second.Username, IsDefault = secondIsDefault };
        vm.Accounts.Add(first);
        vm.Accounts.Add(second);
        vm.SelectedAccount = first;
        var opened = new List<ComposeModel>();
        vm.ComposeRequested += opened.Add;
        return (vm, opened);
    }

    private static MailMessageSummary MessageIn(Guid accountId, string id = "7") => new()
    {
        MessageId = id, AccountId = accountId, FolderName = "INBOX",
        Subject = "Weekly news", From = "news@list.example", To = "me@example.com",
    };

    [Fact]
    public void ComposeFromLink_FillsInTheAddressAndSubject_AndNothingElse()
    {
        var (vm, opened) = TwoAccounts();

        vm.ComposeFromLink(new MailtoRequest("list@example.com", "unsubscribe"), MessageIn(First.Id));

        var m = Assert.Single(opened);
        Assert.Equal(ComposeKind.NewMessage, m.Kind);
        Assert.Equal("list@example.com", m.To);
        Assert.Equal("unsubscribe", m.Subject);
        Assert.True(string.IsNullOrEmpty(m.Body));
        Assert.True(string.IsNullOrEmpty(m.Cc));
        Assert.True(string.IsNullOrEmpty(m.Bcc));
    }

    [Fact]
    public void ComposeFromLink_WithNoSubject_LeavesItEmpty()
    {
        var (vm, opened) = TwoAccounts();
        vm.ComposeFromLink(new MailtoRequest("a@example.com", null), MessageIn(First.Id));
        Assert.Equal(string.Empty, Assert.Single(opened).Subject);
    }

    /// <summary>
    /// An unsubscribe link must be answered from the account the message came to: the list knows
    /// that address and no other. The main window's selected account is another account's here.
    /// </summary>
    [Fact]
    public void ComposeFromLink_SendsFromTheMessagesOwnAccount_NotTheSelectedOne()
    {
        var (vm, opened) = TwoAccounts();
        vm.ComposeFromLink(new MailtoRequest("list@example.com", "unsubscribe"), MessageIn(Second.Id));
        Assert.Equal(Second.Id, Assert.Single(opened).AccountId);
    }

    /// <summary>An opened .eml file is in no account: as for a reply, the default account sends.</summary>
    [Fact]
    public void ComposeFromLink_FromAnOpenedEmailFile_SendsFromTheDefaultAccount()
    {
        var (vm, opened) = TwoAccounts(secondIsDefault: true);
        vm.ComposeFromLink(new MailtoRequest("list@example.com", null), MessageIn(OpenedMessageService.AccountId));
        Assert.Equal(Second.Id, Assert.Single(opened).AccountId);
    }

    /// <summary>
    /// A link whose page QuickMail cannot name the message of opens nothing, and the link reports
    /// that it could not open. It is never sent from some other account instead: the reading pane
    /// used to fall back to the selected account, and a message window to its own message.
    /// </summary>
    [Fact]
    public void ComposeFromLink_WithNoMessage_OpensNothing()
    {
        var (vm, opened) = TwoAccounts();
        Assert.False(vm.ComposeFromLink(new MailtoRequest("a@example.com", null), null));
        Assert.Empty(opened);
    }

    // ── A message window's links ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The message window hands a link to the main window with the message whose page it was in,
    /// as MainWindow wires it. The subject goes through, and that message picks the account, not
    /// whichever message the window has moved on to.
    /// </summary>
    [Fact]
    public void MessageWindow_PassesTheSubject_AndTheAccountOfTheLinksMessage()
    {
        var (vm, opened) = TwoAccounts();
        var winVm = new MessageWindowViewModel
        {
            ComposeToAction = vm.ComposeFromLink,
            SelectedMessage = MessageIn(First.Id, "next"),
            MessageDetail = new MailMessageDetail { MessageId = "next", AccountId = First.Id, FolderName = "INBOX" },
        };

        Assert.True(winVm.ComposeFromLink(new MailtoRequest("list@example.com", "unsubscribe"), MessageIn(Second.Id)));

        var m = Assert.Single(opened);
        Assert.Equal("unsubscribe", m.Subject);
        Assert.Equal(Second.Id, m.AccountId);
    }

    [Fact]
    public void MessageWindow_WithNoMessage_OpensNothing_EvenWithItsOwnMessageSet()
    {
        var (vm, opened) = TwoAccounts();
        var winVm = new MessageWindowViewModel
        {
            ComposeToAction = vm.ComposeFromLink,
            SelectedMessage = MessageIn(Second.Id),
            MessageDetail = new MailMessageDetail { MessageId = "7", AccountId = Second.Id, FolderName = "INBOX" },
        };

        Assert.False(winVm.ComposeFromLink(new MailtoRequest("list@example.com", null), null));
        Assert.Empty(opened);
    }

    // ── Which page a link was in ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Each window records, as it navigates, which message each page shows. A link's page carries
    /// its render token, so the link is answered from the account of the message it was actually
    /// in, however the loads were timed (#1196 review).
    /// </summary>
    [Fact]
    public void RenderedMessages_NamesTheMessageEachPageShows()
    {
        var rendered = new RenderedMessages();
        rendered.Add("1", MessageIn(First.Id, "A"));
        rendered.Add("2", MessageIn(Second.Id, "B"));

        Assert.Equal("A", rendered.Find("1")?.MessageId);
        Assert.Equal(Second.Id, rendered.Find("2")?.AccountId);
    }

    /// <summary>What a link in a page does to its message, such as Accept, is not done to another that is on show by then.</summary>
    [Fact]
    public void APageIsOnlyItsOwnMessages()
    {
        var rendered = new RenderedMessages();
        rendered.Add("1", MessageIn(First.Id, "A"));
        rendered.Add("2", MessageIn(First.Id, "B"));

        Assert.True(rendered.IsPageOf("1", MessageIn(First.Id, "A")));
        Assert.False(rendered.IsPageOf("1", MessageIn(First.Id, "B")));
        Assert.False(rendered.IsPageOf("1", MessageIn(Second.Id, "A")));
        Assert.False(rendered.IsPageOf("1", null));
        Assert.False(rendered.IsPageOf(null, MessageIn(First.Id, "A")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("999")]
    public void RenderedMessages_AnUnknownPage_IsNoMessage(string? token)
    {
        var rendered = new RenderedMessages();
        rendered.Add("1", MessageIn(First.Id));
        Assert.Null(rendered.Find(token));
    }

    [Fact]
    public void RenderedMessages_IsBounded_ForgettingTheOldestPages()
    {
        var rendered = new RenderedMessages();
        for (var i = 1; i <= RenderedMessages.Capacity + 1; i++)
            rendered.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture), MessageIn(First.Id, "m" + i));

        Assert.Null(rendered.Find("1"));
        Assert.Equal("m2", rendered.Find("2")?.MessageId);
        Assert.Equal("m" + (RenderedMessages.Capacity + 1),
                     rendered.Find((RenderedMessages.Capacity + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))?.MessageId);
    }

    [Fact]
    public void RenderedMessages_KeepsOnlyWhatChoosingAnAccountNeeds()
    {
        var rendered = new RenderedMessages();
        rendered.Add("1", new MailMessageDetail
        {
            MessageId = "A", AccountId = Second.Id, FolderName = "INBOX", HtmlBody = new string('x', 100_000),
        });

        var kept = rendered.Find("1");
        Assert.IsNotType<MailMessageDetail>(kept);
        Assert.Equal(("A", Second.Id, "INBOX"), (kept!.MessageId, kept.AccountId, kept.FolderName));
    }

    [Fact]
    public void RenderedMessages_AnOpenedEmailFilesPage_StillSendsFromTheDefaultAccount()
    {
        var (vm, opened) = TwoAccounts(secondIsDefault: true);
        var rendered = new RenderedMessages();
        rendered.Add("1", new MailMessageDetail { MessageId = "1", AccountId = OpenedMessageService.AccountId });

        vm.ComposeFromLink(new MailtoRequest("a@example.com", null), rendered.Find("1"));

        Assert.Equal(Second.Id, Assert.Single(opened).AccountId);
    }

    /// <summary>
    /// The scripts that read a page's render token reach the root element and its attribute through
    /// the built-ins on the prototypes. Through <c>document.documentElement</c>, markup could hand them
    /// the sender's token instead: an element named "documentElement" takes that property of
    /// <c>document</c> over (named access), and the sanitizer keeps both <c>name</c> and
    /// <c>data-*</c>. The page runs no script, so the prototypes themselves are QuickMail's. The real
    /// WebView2 test in WebView2UserInitiatedTests plants exactly that element.
    /// </summary>
    [Theory]
    [InlineData(LinkActivationGate.ReportActivationsScript)]
    [InlineData(LinkContextMenuSupport.RenderTokenScript)]
    public void TokenScripts_DoNotReadThroughNamesMarkupCanTakeOver(string script)
    {
        Assert.DoesNotContain("document.documentElement", script, StringComparison.Ordinal);
        Assert.Contains("Document.prototype", script, StringComparison.Ordinal);
        Assert.Contains("Element.prototype.getAttribute", script, StringComparison.Ordinal);
    }

    /// <summary>The page reports its own render token with every link the user activates.</summary>
    [Fact]
    public void ActivationReport_CarriesThePagesRenderToken()
        => Assert.Contains(MessageBodyHtmlBuilder.RenderTokenAttribute, LinkActivationGate.ReportActivationsScript, StringComparison.Ordinal);

    [Theory]
    [InlineData("activate:12|https://example.com/a", "https://example.com/a", "12")]
    [InlineData("activate:12|https://example.com/a?x=1|2", "https://example.com/a?x=1|2", "12")]   // a bar in the link stays in it
    [InlineData("activate:|mailto:a@example.com", "mailto:a@example.com", null)]                   // a page with no token
    [InlineData("activate:https://example.com/a|b", "https://example.com/a|b", null)]               // no token at all
    public void ActivationReport_IsReadAsLinkAndToken(string message, string href, string? token)
    {
        Assert.True(LinkActivationGate.TryReadActivation(message, out var readHref, out var readToken));
        Assert.Equal((href, token), (readHref, readToken));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dismissed")]
    [InlineData("alt:F")]
    public void ActivationReport_OtherMessages_AreNotOne(string? message)
        => Assert.False(LinkActivationGate.TryReadActivation(message, out _, out _));

    /// <summary>The gate hands the activated page's token to what opens the link, whichever signal came first.</summary>
    [Fact]
    public void Gate_ActivationFirst_PassesItsToken()
    {
        var gate = new LinkActivationGate();
        string? got = "unset";
        gate.NoteActivated("mailto:a@example.com", "5");
        gate.Request("mailto:a@example.com", token => got = token);
        Assert.Equal("5", got);
    }

    [Fact]
    public void Gate_NavigationFirst_PassesTheTokenThatArrivesAfter()
    {
        var gate = new LinkActivationGate();
        string? got = "unset";
        gate.Request("mailto:a@example.com", token => got = token);
        Assert.Equal("unset", got);
        gate.NoteActivated("mailto:a@example.com", "7");
        Assert.Equal("7", got);
    }

    /// <summary>
    /// WebView2 raises the link menu itself, not the page, so the menu asks the page for its token
    /// when it opens. ExecuteScriptAsync answers in JSON; only a token as the page writes one counts.
    /// </summary>
    [Fact]
    public void LinkMenu_AsksThePageForItsRenderToken()
        => Assert.Contains(MessageBodyHtmlBuilder.RenderTokenAttribute, LinkContextMenuSupport.RenderTokenScript, StringComparison.Ordinal);

    [Theory]
    [InlineData("\"12\"", "12")]
    [InlineData("null", null)]
    [InlineData("\"\"", null)]
    [InlineData("\"12; x\"", null)]
    [InlineData("not json", null)]
    [InlineData(null, null)]
    public void LinkMenu_ReadsTheTokenThePageReturns(string? json, string? expected)
        => Assert.Equal(expected, LinkContextMenuSupport.ReadRenderToken(json));

    /// <summary>
    /// Every navigation of a message body goes through MessageBodyNavigation.Navigate with the map
    /// of rendered pages, so every page a link can be in is one the window can name the message of.
    /// The only other navigation is each window's blank page, which has no links.
    /// </summary>
    [Theory]
    [InlineData("QuickMail/Views/MainWindow.Focus.cs", 1)]
    [InlineData("QuickMail/Views/MainWindow.xaml.cs", 0)]
    [InlineData("QuickMail/Views/FocusDirectedWindow.Page.cs", 1)]
    [InlineData("QuickMail/Views/MessageWindow.xaml.cs", 0)]
    public void EveryBodyNavigation_RecordsWhichMessageItsPageShows(string file, int navigations)
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), file));

        // Each whole call, up to its closing ");", however it is split across lines.
        var calls = Regex.Matches(source, @"MessageBodyNavigation\.Navigate\((?<args>[^;]*)\);")
            .Select(m => m.Groups["args"].Value).ToList();
        Assert.Equal(navigations, calls.Count);
        Assert.All(calls, args => Assert.Contains("_rendered,", args, StringComparison.Ordinal));

        var bare = Regex.Matches(source, @"NavigateToString\(").Select(m => LineOf(source, m.Index).Trim())
            .Where(line => !line.StartsWith("//", StringComparison.Ordinal)).ToList();
        if (file.EndsWith("MainWindow.xaml.cs", StringComparison.Ordinal) || file.EndsWith("FocusDirectedWindow.Page.cs", StringComparison.Ordinal))
            Assert.Contains("\"<html><body></body></html>\"", Assert.Single(bare), StringComparison.Ordinal);
        else
            Assert.Empty(bare);
    }

    /// <summary>
    /// Every way the gate opens a link hands on the page's token. A form that took no token let a
    /// caller drop it without noticing, and send from the wrong account (#1196 review).
    /// </summary>
    [Fact]
    public void Gate_EveryWayToOpenALink_TakesThePagesToken()
    {
        var requests = typeof(LinkActivationGate).GetMethods().Where(m => m.Name == nameof(LinkActivationGate.Request)).ToList();
        Assert.NotEmpty(requests);
        Assert.All(requests, m => Assert.Equal(typeof(Action<string?>), m.GetParameters()[1].ParameterType));
    }

    /// <summary>
    /// A link the user activated is either one of QuickMail's own actions (an invitation's Accept or
    /// Decline) or a link to open. Enter and Ctrl+click both decide it here: Ctrl+click on Accept went
    /// to the link path, which cannot open it, and said "Could not open the link."
    /// </summary>
    [Theory]
    [InlineData("quickmail:ics-accept?t=1", true)]
    [InlineData("QUICKMAIL:ics-decline", true)]
    [InlineData("mailto:a@example.com", false)]
    [InlineData("https://example.com/", false)]
    [InlineData("tel:+15555550100", false)]
    public void ActivatedLink_QuickMailActionsGoToTheApp_EverythingElseIsOpened(string uri, bool isAction)
    {
        var actions = new List<string>();
        var links = new List<(string Uri, string? Token)>();

        ActivatedLink.Open(uri, "3", actions.Add, (u, t) => links.Add((u, t)));

        Assert.Equal(isAction ? [uri] : [], actions);
        Assert.Equal(isAction ? [] : [(uri, (string?)"3")], links);
    }

    /// <summary>
    /// The link menu asks the page for its token only on an email link: nothing else uses it, and
    /// each question is a round trip into the page.
    /// </summary>
    [Theory]
    [InlineData("mailto:a@example.com", true)]
    [InlineData("mailto:a@example.com,b@example.com", true)]
    [InlineData("https://example.com/", false)]
    [InlineData("http://example.com/", false)]
    public void LinkMenu_AsksForThePagesTokenOnlyOnEmailLinks(string href, bool asks)
        => Assert.Equal(asks, LinkContextMenuSupport.NeedsPageToken(new LinkContextMenuSupport.Link(href, "x")));

    /// <summary>
    /// New Message to This Address takes the link's address part and nothing more: a to= field could
    /// otherwise add recipients its name does not show (#1196 review). Open still takes them.
    /// </summary>
    [Theory]
    [InlineData("mailto:me@example.com?to=a@evil.example,b@evil.example", "me@example.com")]
    [InlineData("mailto:a@example.com,b@example.com?to=c@evil.example", "a@example.com, b@example.com")]
    [InlineData("mailto:?to=a@example.com", null)]
    public void NewMessageToThisAddress_TakesOnlyTheAddressPart(string href, string? expected)
        => Assert.Equal(expected, LinkContextMenuSupport.MailtoRecipient(href));

    [Fact]
    public void NewMessageToThisAddress_IsNotOffered_WhenTheLinkHasNoAddressPart()
    {
        var labels = LinkContextMenuSupport.ItemsFor(new LinkContextMenuSupport.Link("mailto:?to=a@example.com", "x"))
            .Select(i => i.Label).ToList();
        Assert.Contains("Open", labels);
        Assert.DoesNotContain("New Message to This Address", labels);
    }

    [Fact]
    public void MenuOpen_StillTakesTheToFieldsRecipients()
    {
        var (composed, _, _) = RunMenu("Open", "mailto:me@example.com?to=a@example.com");
        Assert.Equal("me@example.com, a@example.com", Assert.Single(composed).Address);
    }

    /// <summary>A page that never answers does not hold the menu up for long.</summary>
    [Fact]
    public void LinkMenu_WaitsOnlyBrieflyForThePage()
        => Assert.InRange(LinkContextMenuSupport.PageTokenWait, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(3));

    // ── The page's token, read once ────────────────────────────────────────────────────────────

    /// <summary>
    /// The render token a page carries is read from the page itself: Navigate takes it from there,
    /// so the map can never record a token the page does not carry (it used to be passed in as well,
    /// and nothing checked the two matched).
    /// </summary>
    [Fact]
    public void RenderTokenOf_ReadsTheTokenQuickMailWroteOnThePage()
    {
        var html = MessageBodyHtmlBuilder.WithRenderToken("<!DOCTYPE html><html lang=\"en\"><body><p>Hi</p></body></html>", "12");
        Assert.Equal("12", MessageBodyHtmlBuilder.RenderTokenOf(html));
    }

    [Theory]
    [InlineData("<!DOCTYPE html><html><body><p>no token</p></body></html>")]
    [InlineData("<p>no html tag at all</p>")]
    [InlineData("")]
    // Only QuickMail's own <html> tag counts: the same text in the message body is not a token.
    [InlineData("<!DOCTYPE html><html><body><p data-qm-render=\"9\">sender's text</p></body></html>")]
    public void RenderTokenOf_APageWithoutOne_HasNone(string html)
        => Assert.Null(MessageBodyHtmlBuilder.RenderTokenOf(html));

    [Theory]
    [InlineData("12", true)]
    [InlineData("0", true)]
    [InlineData("", false)]
    [InlineData("1a", false)]
    [InlineData(" 1", false)]
    [InlineData("١", false)]   // an Arabic-Indic digit: only ASCII digits are QuickMail's
    public void IsRenderToken_OnlyDigitsAsQuickMailWritesThem(string text, bool expected)
        => Assert.Equal(expected, MessageBodyHtmlBuilder.IsRenderToken(text));

    // ── The link menu while it waits for its page ───────────────────────────────────────────────

    /// <summary>
    /// While an email link's menu waits for the page to say which render it is, no menu exists yet,
    /// so an Escape reaches the page, which relays it to the window as "close". That Escape cancels
    /// the waiting menu instead: nothing closes, and no menu appears after it (#1196 review).
    /// </summary>
    [Fact]
    public void LinkMenu_EscapeWhileWaiting_CancelsTheMenu()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var menu = state.Pending();
        Assert.True(state.TryCancelPending());
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Cancelled, state.EndPending(menu));
    }

    [Fact]
    public void LinkMenu_NothingHappensWhileWaiting_TheMenuGoesAhead()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var menu = state.Pending();
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Show, state.EndPending(menu));
        Assert.False(state.TryCancelPending());   // nothing waiting any more
    }

    /// <summary>
    /// A page that replaces the one the menu opened on while it waits (a re-render, another message,
    /// the pane closing) may be the page that answered, and the link is no longer on screen.
    /// </summary>
    [Fact]
    public void LinkMenu_APageCommittedWhileWaiting_IsAPageChange()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var menu = state.Pending();
        state.PageCommitted();
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.PageChanged, state.EndPending(menu));
    }

    [Fact]
    public void LinkMenu_APageCommittedBeforeTheMenu_DoesNotCount()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        state.PageCommitted();
        var menu = state.Pending();
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Show, state.EndPending(menu));
    }

    /// <summary>
    /// Only a menu that is shown. A page change drops the menu as Escape does: shown anyway, it stood
    /// over a page the link was no longer in, and its Escape claim, set after the host had released
    /// claims for the new page, could swallow a later, unrelated Escape (#1196 review).
    /// </summary>
    [Theory]
    [InlineData(LinkContextMenuSupport.PendingOutcome.Show, true)]
    [InlineData(LinkContextMenuSupport.PendingOutcome.Cancelled, false)]
    [InlineData(LinkContextMenuSupport.PendingOutcome.PageChanged, false)]
    public void LinkMenu_IsShownOnlyWhenNothingChangedWhileItWaited(LinkContextMenuSupport.PendingOutcome outcome, bool shown)
        => Assert.Equal(shown, LinkContextMenuSupport.ShowsMenu(outcome));

    /// <summary>
    /// Two menus can wait at once (Shift+F10 pressed again before the first page answered). Each
    /// keeps its own state: the second used to overwrite the first's, and was then silently dropped.
    /// </summary>
    [Fact]
    public void LinkMenu_TwoMenusWaiting_EachEndsOnItsOwn()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var first = state.Pending();
        var second = state.Pending();
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Show, state.EndPending(first));
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Show, state.EndPending(second));
    }

    [Fact]
    public void LinkMenu_TwoMenusWaiting_EscapeCancelsBoth()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var first = state.Pending();
        var second = state.Pending();
        Assert.True(state.TryCancelPending());
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Cancelled, state.EndPending(first));
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Cancelled, state.EndPending(second));
    }

    [Fact]
    public void LinkMenu_TwoMenusWaiting_APageChangeAfterTheFirstEnded_OnlyAffectsTheSecond()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var first = state.Pending();
        var second = state.Pending();
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Show, state.EndPending(first));
        state.PageCommitted();
        Assert.Equal(LinkContextMenuSupport.PendingOutcome.PageChanged, state.EndPending(second));
    }

    /// <summary>An Escape after every waiting menu has ended is not taken: it closes as it should.</summary>
    [Fact]
    public void LinkMenu_EscapeAfterTheWaitEnded_IsNotTaken()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        state.EndPending(state.Pending());
        Assert.False(state.TryCancelPending());
    }

    // ── The steps of the wait itself ────────────────────────────────────────────────────────────

    [Fact]
    public async Task LinkMenu_Wait_NothingHappens_ShowsWithTheAnswer()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var (outcome, token) = await LinkContextMenuSupport.WaitForPageAsync(state, () => { }, () => Task.FromResult<string?>("5"));
        Assert.Equal((LinkContextMenuSupport.PendingOutcome.Show, "5"), (outcome, token));
        Assert.False(state.TryCancelPending());   // nothing left waiting
    }

    [Fact]
    public async Task LinkMenu_Wait_AnEscapeWhileThePageAnswers_CancelsIt()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = LinkContextMenuSupport.WaitForPageAsync(state, () => { }, () => answer.Task);

        Assert.True(state.TryCancelPending());
        answer.SetResult("5");

        Assert.Equal(LinkContextMenuSupport.PendingOutcome.Cancelled, (await waiting).Outcome);
    }

    /// <summary>
    /// The menu is held (WebView2's deferral) before it is registered as waiting. If holding it fails
    /// (the window closing), nothing is left registered: a menu left waiting forever took every later
    /// Escape relayed from the page as "cancel the menu", so the message would not close (#1196 review).
    /// </summary>
    [Fact]
    public async Task LinkMenu_Wait_HoldingTheMenuFails_LeavesNothingWaiting()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LinkContextMenuSupport.WaitForPageAsync(state, () => throw new InvalidOperationException("closing"),
                () => Task.FromResult<string?>("5")));
        Assert.False(state.TryCancelPending());
    }

    [Fact]
    public async Task LinkMenu_Wait_TheQuestionFails_LeavesNothingWaiting()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LinkContextMenuSupport.WaitForPageAsync(state, () => { },
                () => Task.FromException<string?>(new InvalidOperationException("gone"))));
        Assert.False(state.TryCancelPending());
    }

    /// <summary>
    /// Only a menu still waiting is cancelled by the page's Escape. A claim left by a menu that was
    /// shown and then dismissed with the mouse is not: that would swallow a later Escape in the page.
    /// </summary>
    [Fact]
    public void LinkMenu_AShownMenusClaim_IsNotAPendingMenu()
    {
        var state = new LinkContextMenuSupport.LinkMenuState();
        state.MenuShown();
        Assert.False(state.TryCancelPending());
        Assert.True(state.TryConsumeEscape());
    }

    // ── A notice is cleared only when one is standing ───────────────────────────────────────────

    [Fact]
    public void LinkNotice_ASuccessWithNothingStanding_SendsNothing()
    {
        var n = new LinkNotice();
        Assert.False(n.ShouldSend(string.Empty));
        Assert.False(n.ShouldSend(string.Empty));
    }

    [Fact]
    public void LinkNotice_AFailureIsSent_AndTheNextSuccessClearsIt_Once()
    {
        var n = new LinkNotice();
        Assert.True(n.ShouldSend(MailtoLink.CouldNotOpenText));
        Assert.True(n.ShouldSend(MailtoLink.CouldNotOpenText));   // a second failure is still said
        Assert.True(n.ShouldSend(string.Empty));                  // clears it
        Assert.False(n.ShouldSend(string.Empty));                 // nothing left to clear
    }

    [Fact]
    public void Activate_WithoutAnOpener_HandsOtherLinksToTheAllowList()
    {
        // A scheme the allow-list refuses, so nothing is started: the report shows which path ran.
        var reported = new List<string>();
        MailtoLink.Activate("file:///C:/Windows/win.ini", _ => true, reported.Add);
        Assert.Equal([MailtoLink.CouldNotOpenText], reported);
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
