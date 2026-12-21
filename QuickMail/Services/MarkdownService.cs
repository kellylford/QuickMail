using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using QuickMail.Helpers;

namespace QuickMail.Services;

/// <summary>
/// Markdig-based implementation of <see cref="IMarkdownService"/>.
/// Stateless and thread-safe; the pipeline is built once.
/// </summary>
public sealed class MarkdownService : IMarkdownService
{
    // Explicit, bounded extension set: pipe tables, strikethrough, underline (++text++, written
    // as <ins>), and auto-links. This is deliberately narrower than UseAdvancedExtensions so every
    // construct the pipeline can emit round-trips losslessly through the rich editor and
    // produces accessible markup (e.g. task lists are excluded because they render
    // as unlabeled <input> checkboxes, which fail WCAG 4.1.2 and are stripped by
    // most mail clients). Soft line breaks render as <br /> (email convention —
    // people expect their line breaks to survive). Raw HTML in Markdown is disabled
    // so pasted markup cannot smuggle script or active content into the rendered body.
    // ComposeMarkdownExtension then reads the forms the HTML editor's Markdown uses for what
    // standard Markdown can't write — empty lines, a line break that ends a block or sits in a
    // heading or table cell, a table without a header row, a picture's size (#1360).
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough | EmphasisExtraOptions.Inserted)
        .UseAutoLinks()
        .UseSoftlineBreakAsHardlineBreak()
        .DisableHtml()
        .Build();

    public string ToHtml(string markdown)
    {
        if (string.IsNullOrEmpty(markdown)) return string.Empty;
        var document = Markdig.Markdown.Parse(markdown, Pipeline);
        try
        {
            ComposeMarkdownExtension.Process(document, markdown);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            // A message must still render and send: fall back to standard Markdown, which loses
            // only the extra forms (#1360).
            LogService.Log("Markdown: the compose forms could not be applied; rendering standard Markdown", ex);
            document = Markdig.Markdown.Parse(markdown, Pipeline);
        }
        using var writer = new System.IO.StringWriter(CultureInfo.InvariantCulture);
        var renderer = new Markdig.Renderers.HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        ComposeMarkdownExtension.SetupRenderer(renderer);
        renderer.Render(document);
        writer.Flush();
        return writer.ToString();
    }

    public string ToPlainText(string markdown) =>
        HtmlStripper.ToPlainText(ToHtml(markdown));

    public string HtmlToPlainText(string html) =>
        HtmlStripper.ToPlainText(html);

    /// <summary>
    /// Plain text as HTML paragraphs. Lines that begin with "&gt;" — the way plain
    /// text has always marked quoted mail, and how a reply quotes the original —
    /// become a real <c>&lt;blockquote&gt;</c>, nested by the number of markers.
    /// Otherwise a reply switched to HTML sends literal "&gt;" characters.
    /// </summary>
    public string PlainTextToHtml(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return string.Empty;

        var lines = plainText.Replace("\r\n", "\n").Split('\n');
        var parsed = lines.Select(line =>
        {
            var prefix = MarkdownEditing.QuotePrefixLength(line, out int depth);
            return (Depth: depth, Text: line[prefix..]);
        }).ToList();
        if (parsed.All(l => l.Depth == 0))
            return ParagraphsHtml(plainText.Replace("\r\n", "\n"));

        var sb = new StringBuilder(plainText.Length + 64);
        int open = 0;
        int i = 0;
        while (i < parsed.Count)
        {
            // A run of lines at one quote depth is rendered as paragraphs at that depth.
            int depth = parsed[i].Depth;
            var run = new List<string>();
            while (i < parsed.Count && parsed[i].Depth == depth)
                run.Add(parsed[i++].Text);

            // Every line is kept, empty ones included: one line is one line (#1130).
            if (run.Count == 0) continue;

            for (; open < depth; open++) sb.Append("<blockquote>\n");
            for (; open > depth; open--) sb.Append("</blockquote>\n");
            sb.Append(ParagraphsHtml(string.Join("\n", run)));
        }
        for (; open > 0; open--) sb.Append("</blockquote>\n");
        return sb.ToString();
    }

    /// <summary>
    /// Lines of plain text as HTML: one paragraph per line, and each empty line an empty paragraph
    /// written <c>&lt;p&gt;&lt;br /&gt;&lt;/p&gt;</c> (#1130). That is what Enter makes in the HTML
    /// editor, so one line stays one line, and <see cref="Helpers.RichTextDocumentConverter.ToPlainText"/>
    /// gives the same text back. This used to split on a blank line, so the blank line became the
    /// boundary between two paragraphs and was lost, and lines without one between them were joined
    /// by <c>&lt;br /&gt;</c> into one paragraph.
    /// </summary>
    private static string ParagraphsHtml(string text)
    {
        var sb = new StringBuilder(text.Length + 32);
        foreach (var line in text.Split('\n'))
        {
            if (line.Length == 0) { sb.Append("<p><br /></p>\n"); continue; }
            sb.Append("<p>").Append(WebUtility.HtmlEncode(line)).Append("</p>\n");
        }
        return sb.ToString();
    }

    public string WrapDocument(string htmlFragment, string? title = null)
    {
        // A complete, valid HTML5 document: doctype, lang (WCAG 3.1.1), charset,
        // and a title (WCAG 2.4.2) taken from the message subject when available.
        // Never the pseudo-language's "qps" (#1313): mail leaves the app.
        var lang = UiLanguage.ContentCulture.TwoLetterISOLanguageName;
        if (string.IsNullOrWhiteSpace(lang)) lang = "en";
        var docTitle = string.IsNullOrWhiteSpace(title) ? "Email message" : title;

        return "<!DOCTYPE html>\n"
            + $"<html lang=\"{WebUtility.HtmlEncode(lang)}\">\n"
            + "<head>\n"
            + "<meta charset=\"utf-8\" />\n"
            + $"<title>{WebUtility.HtmlEncode(docTitle)}</title>\n"
            + "</head>\n"
            + "<body style=\"font-family: Segoe UI, Arial, sans-serif; font-size: 13px;\">\n"
            + htmlFragment
            + "\n</body>\n</html>";
    }
}
