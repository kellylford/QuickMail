using System.Linq;
using System.Windows;
using System.Windows.Documents;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Tests for RichTextDocumentConverter: the FlowDocument ↔ HTML/Markdown bridge
/// behind the HTML compose mode. FlowDocument requires an STA thread.
/// </summary>
[Collection("WpfTests")]
public class RichTextDocumentConverterTests
{
    [StaFact]
    public void FromHtml_BoldParagraph_RoundTripsToHtml()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p>plain <strong>bold</strong> tail</p>");
        var html = RichTextDocumentConverter.ToHtml(doc);
        Assert.Equal("<p>plain <strong>bold</strong> tail</p>", html);
    }

    [StaFact]
    public void FromHtml_ItalicUnderlineStrike_RoundTrip()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p><em>i</em> <u>u</u> <del>d</del></p>");
        var html = RichTextDocumentConverter.ToHtml(doc);
        Assert.Contains("<em>i</em>", html);
        Assert.Contains("<u>u</u>", html);
        Assert.Contains("<del>d</del>", html);
    }

    [StaFact]
    public void FromHtml_Heading_RoundTripsViaTag()
    {
        var doc = RichTextDocumentConverter.FromHtml("<h2>Section title</h2><p>body</p>");
        var heading = doc.Blocks.OfType<Paragraph>().First();
        Assert.Equal("H2", heading.Tag);
        Assert.Equal(FontWeights.Bold, heading.FontWeight);

        var html = RichTextDocumentConverter.ToHtml(doc);
        Assert.Contains("<h2>Section title</h2>", html);
        // Heading bold comes from the paragraph — runs must not re-emit <strong>.
        Assert.DoesNotContain("<strong>", html);
    }

    [StaFact]
    public void FromHtml_Lists_RoundTrip()
    {
        var doc = RichTextDocumentConverter.FromHtml("<ul><li>one</li><li>two</li></ul><ol><li>first</li></ol>");
        var html = RichTextDocumentConverter.ToHtml(doc);
        Assert.Contains("<ul>", html);
        Assert.Contains("<li>one</li>", html);
        Assert.Contains("<ol>", html);
        Assert.Contains("<li>first</li>", html);
    }

    /// <summary>
    /// A link inside a link, which some mail programs write, made WPF throw "Element of type
    /// Hyperlink cannot be placed within the scope of a Hyperlink" while quoting the message in an
    /// HTML reply, so Reply failed. Like a browser, an &lt;a&gt; that opens inside another closes it
    /// first, so the inner link is kept as its own link, and no Hyperlink holds another.
    /// </summary>
    [StaTheory]
    [InlineData("<p><a href=\"https://outer.example\">before <a href=\"https://inner.example\">inner</a> after</a></p>")]
    [InlineData("<p><a href=\"https://outer.example\"><span><b><a href=\"https://inner.example\">inner</a></b></span></a></p>")]
    [InlineData("<blockquote><p><a href=\"https://outer.example\"><a href=\"https://third.example\"><a href=\"https://inner.example\">inner</a></a></a></p></blockquote>")]
    public void NestedLinksInHtmlDoNotThrowAndKeepTheInnerLink(string html)
    {
        var doc = RichTextDocumentConverter.FromHtml(html);

        var links = Descendants(doc).OfType<Hyperlink>().ToList();
        Assert.All(links, l => Assert.DoesNotContain(Descendants(l), e => e is Hyperlink));
        var inner = Assert.Single(links, l => l.NavigateUri == new System.Uri("https://inner.example"));
        Assert.Equal("inner", new TextRange(inner.ContentStart, inner.ContentEnd).Text);

        var sent = RichTextDocumentConverter.ToHtml(doc);
        Assert.Contains("<a href=\"https://inner.example\">inner</a>", sent);
    }

    /// <summary>An unclosed link no longer swallows the links after it.</summary>
    [StaFact]
    public void AnUnclosedLinkEndsWhenTheNextLinkStarts()
    {
        var doc = RichTextDocumentConverter.FromHtml(
            "<p><a href=\"https://one.example\">one <a href=\"https://two.example\">two</a> and <a href=\"https://three.example\">three</a></p>");
        var targets = Descendants(doc).OfType<Hyperlink>().Select(l => l.NavigateUri?.Host).ToList();
        Assert.Equal(new[] { "one.example", "two.example", "three.example" }, targets);
    }

    /// <summary>
    /// A name-only anchor (Outlook's &lt;a name="_MailOriginal"&gt; around a quoted header) is not a
    /// link: the real link inside it stays a link and is sent as one.
    /// </summary>
    [StaFact]
    public void ANameOnlyAnchorIsNotALinkAndKeepsTheLinkInside()
    {
        var doc = RichTextDocumentConverter.FromHtml(
            "<p><a name=\"_MailOriginal\">From: <a href=\"mailto:a@b.example\">a@b.example</a></a></p>");
        var link = Assert.Single(Descendants(doc).OfType<Hyperlink>());
        Assert.Equal(new System.Uri("mailto:a@b.example"), link.NavigateUri);
        Assert.Contains("<a href=\"mailto:a@b.example\">a@b.example</a>", RichTextDocumentConverter.ToHtml(doc));
    }

    /// <summary>Insert Link with the caret inside a link puts the new link after it, not inside it.</summary>
    [StaFact]
    public void OutsideAnyLinkFromInsideALinkIsJustAfterIt()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p>a <a href=\"https://outer.example\"><b>bold link</b></a> b</p>");
        var outer = Descendants(doc).OfType<Hyperlink>().Single();
        var inside = outer.ContentStart.GetPositionAtOffset(2)!;

        var at = RichTextDocumentConverter.OutsideAnyLink(inside);
        Assert.Equal(0, at.CompareTo(outer.ElementEnd));

        var added = new Hyperlink(new Run("new"), at);
        Assert.Equal(2, Descendants(doc).OfType<Hyperlink>().Count());
        Assert.DoesNotContain(Descendants(outer), e => ReferenceEquals(e, added));
    }

    [StaFact]
    public void OutsideAnyLinkOutsideALinkIsUnchanged()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p>plain text</p>");
        var p = doc.Blocks.OfType<Paragraph>().First();
        var pos = p.ContentStart.GetPositionAtOffset(3)!;
        Assert.Equal(0, RichTextDocumentConverter.OutsideAnyLink(pos).CompareTo(pos));
    }

    private static System.Collections.Generic.IEnumerable<object> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            yield return child;
            if (child is DependencyObject d)
                foreach (var grand in Descendants(d))
                    yield return grand;
        }
    }

    [StaFact]
    public void FromHtml_Hyperlink_RoundTrip()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p><a href=\"https://example.com/\">site</a></p>");
        var html = RichTextDocumentConverter.ToHtml(doc);
        Assert.Contains("<a href=\"https://example.com/\">site</a>", html);
    }

    [StaFact]
    public void FromHtml_JavascriptHref_NotNavigable()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p><a href=\"javascript:alert(1)\">x</a></p>");
        var link = doc.Blocks.OfType<Paragraph>().First().Inlines.OfType<Hyperlink>().First();
        Assert.Null(link.NavigateUri);
    }

    [StaFact]
    public void FromHtml_EscapedEntities_DecodeAndReencode()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p>a &amp; b &lt;tag&gt;</p>");
        var text = RichTextDocumentConverter.ToPlainText(doc);
        Assert.Equal("a & b <tag>", text);
        var html = RichTextDocumentConverter.ToHtml(doc);
        Assert.Contains("&amp;", html);
        Assert.Contains("&lt;tag&gt;", html);
    }

    [StaFact]
    public void ToMarkdown_BoldItalicHeadingListLink()
    {
        var doc = RichTextDocumentConverter.FromHtml(
            "<h1>Title</h1><p><strong>bold</strong> and <em>italic</em></p>" +
            "<ul><li>item</li></ul><p><a href=\"https://example.com/\">link</a></p>");
        var md = RichTextDocumentConverter.ToMarkdown(doc);

        Assert.Contains("# Title", md);
        Assert.Contains("**bold**", md);
        Assert.Contains("*italic*", md);
        Assert.Contains("- item", md);
        Assert.Contains("[link](https://example.com/)", md);
    }

    [StaFact]
    public void ToMarkdown_NumberedList()
    {
        var doc = RichTextDocumentConverter.FromHtml("<ol><li>first</li><li>second</li></ol>");
        var md = RichTextDocumentConverter.ToMarkdown(doc);
        Assert.Contains("1. first", md);
        Assert.Contains("2. second", md);
    }

    [StaFact]
    public void ToPlainText_StripsAllFormatting()
    {
        var doc = RichTextDocumentConverter.FromHtml("<h1>Title</h1><p><strong>bold</strong> text</p>");
        var text = RichTextDocumentConverter.ToPlainText(doc);
        Assert.Contains("Title", text);
        Assert.Contains("bold text", text);
        Assert.DoesNotContain("<", text);
    }

    [StaFact]
    public void FromHtml_Empty_ProducesEditableDocument()
    {
        var doc = RichTextDocumentConverter.FromHtml("");
        Assert.NotEmpty(doc.Blocks);
        Assert.Equal(string.Empty, RichTextDocumentConverter.ToPlainText(doc));
    }

    [StaFact]
    public void Snapshot_ProducesAllThreeRepresentations()
    {
        var doc = RichTextDocumentConverter.FromHtml("<p><strong>hi</strong> there</p>");
        var snapshot = RichTextDocumentConverter.Snapshot(doc);
        Assert.Contains("<strong>hi</strong>", snapshot.Html);
        Assert.Contains("**hi**", snapshot.Markdown);
        Assert.Equal("hi there", snapshot.PlainText);
        Assert.False(snapshot.IsEmpty);
    }

    [StaFact]
    public void MarkdigOutput_LoadsCleanly()
    {
        // The exact pipeline used in Markdown→HTML mode switches.
        var svc = new QuickMail.Services.MarkdownService();
        var html = svc.ToHtml("# Head\n\n**bold** *it*\n\n- a\n- b\n\n[x](https://e.com)");
        var doc = RichTextDocumentConverter.FromHtml(html);

        var roundTripped = RichTextDocumentConverter.ToHtml(doc);
        Assert.Contains("<h1>Head</h1>", roundTripped);
        Assert.Contains("<strong>bold</strong>", roundTripped);
        Assert.Contains("<li>a</li>", roundTripped);
        Assert.Contains("https://e.com", roundTripped);
    }
}
