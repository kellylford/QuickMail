using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using QuickMail.Helpers;
using QuickMail.Models;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Pasting a browser's HTML into the compose editors (#1458). The fragments have the shape Edge
/// puts on the clipboard for a message QuickMail sent; its text copy of <see cref="Sent"/> has
/// three empty lines where the message has one.
/// </summary>
[Collection("WpfTests")]
public class ComposePasteHtmlTests
{
    private const string Zero = "<p style=\"font-size: 13px; white-space: normal; margin: 0px;\">";

    private const string Sent = Zero + "First.</p>" + Zero + "<br></p>" + Zero
        + "Second with<span>\u00A0</span><strong>bold</strong><span>\u00A0</span>and<span>\u00A0</span>"
        + "<a href=\"https://example.com/\">a link</a>.</p>";

    private const string SentText = "First.\r\n\r\n\r\n\r\nSecond with bold and a link.";

    private static string Clip(string fragment, string source = "https://example.com/") =>
        "Version:0.9\r\nStartHTML:0000000150\r\nEndHTML:0000003755\r\nStartFragment:0000000186\r\n"
        + "EndFragment:0000003719\r\nSourceURL:" + source + "\r\n<html>\r\n<body>\r\n<!--StartFragment-->"
        + fragment + "<!--EndFragment-->\r\n</body>\r\n</html>";

    private static DataObject Data(string fragment, string text = "text")
    {
        var data = new DataObject();
        data.SetData(DataFormats.Html, Clip(fragment));
        data.SetData(DataFormats.UnicodeText, text);
        return data;
    }

    private static string? Html(string fragment, string source = "https://example.com/")
    {
        var blocks = RichTextDocumentConverter.BlocksFromClipboardHtml(Clip(fragment, source));
        if (blocks is null) return null;
        var doc = new FlowDocument();
        doc.Blocks.AddRange(blocks);
        return RichTextDocumentConverter.ToHtml(doc).Replace("\n", string.Empty);
    }

    // ── Reading the clipboard ────────────────────────────────────────────────

    [StaFact]
    public void OneEmptyLine_StaysOne_AndFormattingIsKept() =>
        Assert.Equal("<p>First.</p><p><br /></p><p>Second with <strong>bold</strong> and "
            + "<a href=\"https://example.com/\">a link</a>.</p>", Html(Sent));

    [StaFact]
    public void GmailLines_StayAsTheyAre() =>
        Assert.Equal("<p>a</p><p><br /></p><p>b</p><p>c</p>",
            Html("<div>a</div><div><br></div><div>b</div><div>c</div>"));

    [StaFact]
    public void ParagraphsSetApartByAMargin_GetOneEmptyLine() =>
        Assert.Equal("<p>a</p><p><br /></p><p>b</p><p><br /></p><ul><li>c</li></ul><p><br /></p><p>d</p>",
            Html("<p>a</p>\n<p style=\"margin: 0px 0px 1em;\">b</p><ul><li>c</li></ul><p>d</p>"));

    [StaFact]
    public void AMarginAboveAHeading_AddsNoEmptyLine() =>
        Assert.Equal("<p>b</p><h2>H</h2><p>c</p>", Html("<p>b</p><h2>H</h2><p>c</p>"));

    [StaFact]
    public void AMessageWithTightLines_IsShownAndCopiedThatWay()
    {
        const string tight = "p{margin:0}";
        Assert.StartsWith(tight, MessageBodyHtmlBuilder.TightLinesCss("<p style=\"margin: 0;\">Hi</p>\n<p style=\"margin: 0;\"><br /></p>"));
        Assert.StartsWith(tight, MessageBodyHtmlBuilder.TightLinesCss("<p class=MsoNormal>Hi</p><p class=\"MsoNormal\" style='color:red'>x</p>"));
        Assert.Empty(MessageBodyHtmlBuilder.TightLinesCss("<p style=\"margin: 0;\">Hi</p><p>x</p>"));
        Assert.Empty(MessageBodyHtmlBuilder.TightLinesCss("<p style=\"margin: 0 0 1em;\">Hi</p>"));
        Assert.Empty(MessageBodyHtmlBuilder.TightLinesCss("<div>Hi</div><pre>x</pre>"));

        Assert.True(MessageBodyHtmlBuilder.TryBuildSanitizedHtmlDocument("s", "<p style=\"margin: 0;\">Hi</p>", out var page));
        Assert.Contains("<style>" + tight, page);
        Assert.Contains("<p>Hi</p>", page);
    }

    // ── Pages of other shapes: nothing lost, nothing run together ────────────

    [StaTheory]
    [InlineData("<section><h2>T</h2><p>One.</p></section>", "<h2>T</h2><p>One.</p>")]
    [InlineData("<div><main><ul><li>a</li><li>b</li></ul></main></div>", "<ul><li>a</li><li>b</li></ul>")]
    [InlineData("<center><p>One</p><p>Two</p></center>", "<p>One</p><p><br /></p><p>Two</p>")]
    [InlineData("<b style=\"font-weight:normal\"><div>One</div><div>Two</div></b>", "<p>One</p><p>Two</p>")]
    [InlineData("<dl><dt>Term</dt><dd>Def</dd></dl>", "<p>Term</p><p>Def</p>")]
    [InlineData("<li>a</li><li>b</li>", "<p>a</p><p>b</p>")]
    [InlineData("<ul><li>One</li><ul><li>Nested</li></ul><li>Two</li></ul>", "<ul><li>One<ul><li>Nested</li></ul></li><li>Two</li></ul>")]
    [InlineData("<p>a</p><p><a href=\"https://example.com/track\"><img src=\"https://example.com/l.png\"></a></p>", "<p>a</p>")]
    public void OtherShapes_KeepTheirWordsApart(string fragment, string expected) => Assert.Equal(expected, Html(fragment));

    [StaFact]
    public void BlocksInATableCell_BecomeLines_AndCellsStayApart()
    {
        var html = Html("<x-sheets><table><tr><td><p>Line one</p><p>Line two</p></td><td>B</td></tr></table></x-sheets>");
        Assert.Contains("<td>Line one<br />Line two</td>", html);
        Assert.Contains("<td>B</td>", html);
    }

    [StaTheory]
    [InlineData("<table><caption>Cap</caption><tr><td>x</td></tr></table>")]
    [InlineData("<tr><td>a</td><td>b</td></tr>")]
    public void WordsTheLoaderWouldLoseOrJoin_AreLeftToTheOrdinaryPaste(string fragment)
    {
        var html = Html(fragment);
        Assert.True(html is null || !html.Contains("ab", StringComparison.Ordinal));
        Assert.True(html is null || !fragment.Contains("Cap", StringComparison.Ordinal) || html.Contains("Cap", StringComparison.Ordinal));
    }

    [StaFact]
    public void OneSpanThatKeepsItsSpaces_DoesNotSpoilTheRest() =>
        Assert.Equal("<p>a</p><p><br /></p><p>b<br />c</p>",
            Html(Zero + "<span style=\"white-space: pre-wrap;\">a</span></p>" + Zero + "<br></p>" + Zero
                + "<span style=\"white-space: pre-wrap;\">b\nc</span></p>"));

    [StaFact]
    public void VeryDeepOrVeryLongHtml_IsLeftToTheOrdinaryPaste()
    {
        Assert.Null(Html(string.Concat(Enumerable.Repeat("<div>", 3000)) + "x"));
        Assert.Null(Html(string.Concat(Enumerable.Repeat("<div>x</div>", 5000))));
    }

    [StaFact]
    public void HeadingsListsAndQuotes_StayBlocks()
    {
        var html = Html("<h2>Title</h2><ul style=\"margin-bottom: 0px;\"><li>One</li><li>Two</li></ul>"
            + "<blockquote><div>quoted</div></blockquote>");
        Assert.StartsWith("<h2>Title</h2><ul><li>One</li><li>Two</li></ul><blockquote>", html);
    }

    [StaTheory]
    [InlineData("<div style=\"white-space: pre;\"><span>    indented</span></div>")]
    [InlineData("<table><tr><td><table><tr><td>x</td></tr></table></td></tr></table>")]
    [InlineData("<img src=\"https://example.com/a.png\">")]
    [InlineData("")]
    public void WhatTheLoaderWouldSpoil_IsLeftToTheOrdinaryPaste(string fragment) => Assert.Null(Html(fragment));

    [StaFact]
    public void Pictures_AreLeftOut_WithNoEmptyLineBehind() =>
        Assert.Equal("<p>a</p><p>b</p>", Html(Zero + "a</p>" + Zero + "<img src=\"https://example.com/a.png\"></p>" + Zero + "b</p>"));

    [StaFact]
    public void AScriptLink_IsNotKept() =>
        Assert.DoesNotContain("alert", Html("<p>a <a href=\"javascript:alert(1)\">b</a> <a href=\"java&#10;script:alert(1)\">c</a></p>"));

    [StaFact]
    public void Text_HasTheMessagesOwnLines()
    {
        Assert.Equal("First.\r\n\r\nSecond with bold and a link.",
            RichTextDocumentConverter.TextFromClipboardHtml(Clip(Sent)));
        // The browser's text is right when there is no empty <p>.
        Assert.Null(RichTextDocumentConverter.TextFromClipboardHtml(Clip("<p>a</p><p>b</p>")));
    }

    // ── Pasting into the editor ──────────────────────────────────────────────

    private static void InEditor(string body, Action<QuickMail.Views.ComposeWindow, RichTextBox> test)
    {
        var (window, vm) = ComposeWindowSpellCheckTests.NewHeadlessComposeWindowWithVm(checkSpellingAsYouType: false);
        window.Show();
        try
        {
            var editor = window.FindName("RichBodyBox") as RichTextBox;
            Assert.NotNull(editor);
            vm.Body = body;
            vm.SetMode(ComposeMode.Html);
            window.UpdateLayout();
            test(window, editor!);
        }
        finally { window.Close(); }
    }

    private static string EditorHtml(RichTextBox editor) =>
        RichTextDocumentConverter.ToHtml(editor.Document).Replace("\n", string.Empty);

    private static string AllText(RichTextBox editor) =>
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text;

    private static TextPointer At(RichTextBox editor, int offset) =>
        ((Run)((Paragraph)editor.Document.Blocks.FirstBlock).Inlines.FirstInline).ContentStart.GetPositionAtOffset(offset)!;

    private static bool Paste(QuickMail.Views.ComposeWindow window, DataObject data)
    {
        bool pasted = false;
        window.PasteAsOneUndoStep(() => pasted = window.TryPasteHtml(data));
        return pasted;
    }

    [StaFact]
    public void PasteIntoAnEmptyMessage_ThenTyping_GoesAfterThePaste() => InEditor("", (window, editor) =>
    {
        editor.CaretPosition = editor.Document.ContentStart;
        Assert.True(Paste(window, Data(Sent, SentText)));
        editor.CaretPosition.InsertTextInRun(" End");

        Assert.Equal("<p>First.</p><p><br /></p><p>Second with <strong>bold</strong> and "
            + "<a href=\"https://example.com/\">a link</a>. End</p>", EditorHtml(editor));
    });

    [StaFact]
    public void PasteInTheMiddleOfALine_JoinsBothEnds() => InEditor("HeadTail", (window, editor) =>
    {
        editor.CaretPosition = At(editor, 4);
        Assert.True(Paste(window, Data(Zero + "one</p>" + Zero + "two</p>")));
        editor.CaretPosition.InsertTextInRun("|");
        Assert.Equal("<p>Headone</p><p>two|Tail</p>", EditorHtml(editor));
    });

    [StaFact]
    public void PasteOfAWord_StaysInTheLine_AndReplacesTheSelection() => InEditor("HeadXTail", (window, editor) =>
    {
        editor.Selection.Select(At(editor, 4), At(editor, 5));
        Assert.True(Paste(window, Data("<strong>new</strong>")));
        Assert.Equal("<p>Head<strong>new</strong>Tail</p>", EditorHtml(editor));
    });

    [StaFact]
    public void PasteOfAHeadingAndList_KeepsThem_WithALineToTypeOnBelow() => InEditor("", (window, editor) =>
    {
        editor.CaretPosition = editor.Document.ContentStart;
        Assert.True(Paste(window, Data("<h2>Title</h2><ul><li>One</li></ul>")));
        Assert.Equal("<h2>Title</h2><ul><li>One</li></ul><p><br /></p>", EditorHtml(editor));
        var heading = (Paragraph)editor.Document.Blocks.FirstBlock;
        Assert.Equal(RichTextDocumentConverter.HeadingMargin(2), heading.Margin);
        Assert.Same(editor.Document.Blocks.LastBlock, editor.CaretPosition.Paragraph);
    });

    [StaFact]
    public void PasteInsideALink_GoesAfterIt() => InEditor("", (window, editor) =>
    {
        RichTextDocumentConverter.LoadInto(editor, "<p><a href=\"https://example.com/\">link</a> after</p>");
        var link = ((Paragraph)editor.Document.Blocks.FirstBlock).Inlines.OfType<Hyperlink>().Single();
        editor.CaretPosition = ((Run)link.Inlines.FirstInline).ContentStart.GetPositionAtOffset(2)!;
        Assert.True(Paste(window, Data(Zero + "one</p>" + Zero + "two</p>")));
        Assert.Equal("<p><a href=\"https://example.com/\">link</a>one</p><p>two after</p>", EditorHtml(editor));
    });

    [StaFact]
    public void PasteOfAWordInsideALink_StaysInTheLink() => InEditor("", (window, editor) =>
    {
        RichTextDocumentConverter.LoadInto(editor, "<p><a href=\"https://example.com/\">link</a> after</p>");
        var link = ((Paragraph)editor.Document.Blocks.FirstBlock).Inlines.OfType<Hyperlink>().Single();
        editor.CaretPosition = ((Run)link.Inlines.FirstInline).ContentStart.GetPositionAtOffset(2)!;
        Assert.True(Paste(window, Data("<span>XX</span>")));
        Assert.Equal("<p><a href=\"https://example.com/\">liXXnk</a> after</p>", EditorHtml(editor));
    });

    [StaFact]
    public void PasteIntoAListItem_StaysInTheItem_AndKeepsItsSpace() => InEditor("", (window, editor) =>
    {
        RichTextDocumentConverter.LoadInto(editor, "<ul><li>item</li></ul>");
        var item = ((List)editor.Document.Blocks.FirstBlock).ListItems.FirstListItem;
        editor.CaretPosition = item.Blocks.FirstBlock.ContentEnd;
        Assert.True(Paste(window, Data("<span> more</span>")));
        Assert.Equal("<ul><li>item more</li></ul>", EditorHtml(editor));
    });

    /// <summary>
    /// At the start of a paragraph that begins with a link or line break, WPF splits the other way
    /// round. That once moved a paragraph's text into itself without end.
    /// </summary>
    [StaTheory]
    [InlineData("<p><a href=\"https://example.com/\">link</a> after</p>")]
    [InlineData("<p><br />after</p>")]
    [InlineData("<ul><li><a href=\"https://example.com/\">link</a> after</li></ul>")]
    [InlineData("<blockquote><p><a href=\"https://example.com/\">link</a> after</p></blockquote>")]
    public void PasteBeforeALinkThatStartsTheLine_KeepsTheOrder(string body)
    {
        foreach (var fragment in new[] { "<span>one</span>", Zero + "one</p>" + Zero + "two</p>" })
            InEditor("", (window, editor) =>
            {
                RichTextDocumentConverter.LoadInto(editor, body);
                var paragraph = RichTextBlockEditing.EnumerateBlocks(editor.Document.Blocks).OfType<Paragraph>().First();
                editor.CaretPosition = paragraph.ContentStart;
                Assert.True(Paste(window, Data(fragment)));
                Assert.Matches(fragment.Contains("two", StringComparison.Ordinal)
                    ? "(?s)^[^a-z]*one.*two.*after\\s*$" : "(?s)^[^a-z]*one.*after\\s*$", AllText(editor));
            });
    }

    [StaFact]
    public void PasteOverEverything_UsesTheHtmlToo() => InEditor("old text", (window, editor) =>
    {
        editor.SelectAll();
        Assert.True(Paste(window, Data(Sent, SentText)));
        Assert.StartsWith("<p>First.</p><p><br /></p><p>Second", EditorHtml(editor));
        Assert.DoesNotContain("old", EditorHtml(editor));
        Assert.True(editor.Undo());
        Assert.Contains("old text", AllText(editor));
    });

    [StaFact]
    public void PasteOfAListIntoATableCell_IsSent() => InEditor("", (window, editor) =>
    {
        RichTextDocumentConverter.LoadInto(editor, "<table><tr><td>A</td></tr></table>");
        var cell = ((Table)editor.Document.Blocks.FirstBlock).RowGroups[0].Rows[0].Cells[0];
        editor.CaretPosition = cell.Blocks.FirstBlock.ContentEnd;
        Assert.True(Paste(window, Data("<ul><li>One</li><li>Two</li></ul>")));
        Assert.Contains("One", EditorHtml(editor));
        Assert.Contains("Two", EditorHtml(editor));
    });

    [StaFact]
    public void TypingAfterAPastedRule_IsSent() => InEditor("", (window, editor) =>
    {
        editor.CaretPosition = editor.Document.ContentStart;
        Assert.True(Paste(window, Data("<div>a</div><hr>")));
        editor.CaretPosition.InsertTextInRun("typed");
        Assert.Equal("<p>a</p><hr /><p>typed</p>", EditorHtml(editor));
    });

    [StaFact]
    public void PasteOfTwoLinesInAHeading_KeepsBothPartsHeadings() => InEditor("", (window, editor) =>
    {
        RichTextDocumentConverter.LoadInto(editor, "<h2>HeadTail</h2>");
        editor.CaretPosition = At(editor, 4);
        Assert.True(Paste(window, Data(Zero + "one</p>" + Zero + "two</p>")));
        Assert.Equal("<h2>Headone</h2><h2>twoTail</h2>", EditorHtml(editor));
    });

    [StaFact]
    public void PasteOfTwoLinesIntoAListItem_AddsNoItem_AndUndoes() => InEditor("", (window, editor) =>
    {
        RichTextDocumentConverter.LoadInto(editor, "<ul><li>HeadTail</li><li>next</li></ul>");
        var before = EditorHtml(editor);
        var list = (List)editor.Document.Blocks.FirstBlock;
        var paragraph = (Paragraph)list.ListItems.FirstListItem.Blocks.FirstBlock;
        editor.CaretPosition = ((Run)paragraph.Inlines.FirstInline).ContentStart.GetPositionAtOffset(4)!;
        Assert.True(Paste(window, Data(Zero + "one</p>" + Zero + "two</p>")));

        Assert.Equal(2, list.ListItems.Count);
        Assert.Equal(["Headone", "twoTail"], list.ListItems.FirstListItem.Blocks.OfType<Paragraph>()
            .Select(p => new TextRange(p.ContentStart, p.ContentEnd).Text.TrimStart('\u2022', '\t')).ToList());

        Assert.True(editor.Undo());
        Assert.Equal(before, EditorHtml(editor));
    });

    [StaFact]
    public void Paste_IsOneUndoStep_AndRedoPutsItBack() => InEditor("HeadTail", (window, editor) =>
    {
        editor.CaretPosition = At(editor, 4);
        Assert.True(Paste(window, Data("<h2>Title</h2>" + Sent)));
        var pasted = EditorHtml(editor);

        Assert.True(editor.Undo());
        Assert.Equal("<p>HeadTail</p>", EditorHtml(editor));
        Assert.True(editor.Redo());
        Assert.Equal(pasted, EditorHtml(editor));
    });

    [StaFact]
    public void RichTextFromWord_IsLeftToTheEditorsOwnPaste() => InEditor("a", (window, editor) =>
    {
        var data = Data(Sent, SentText);
        data.SetData(DataFormats.Rtf, @"{\rtf1 x}");
        Assert.False(Paste(window, data));
        Assert.Equal("<p>a</p>", EditorHtml(editor));
    });

    [StaTheory]
    [InlineData(ComposeMode.PlainText)]
    [InlineData(ComposeMode.Markdown)]
    public void TextModes_AreGivenTheCorrectedText(ComposeMode mode)
    {
        var (window, vm) = ComposeWindowSpellCheckTests.NewHeadlessComposeWindowWithVm(checkSpellingAsYouType: false);
        window.Show();
        try
        {
            vm.SetMode(mode);
            var box = window.FindName("BodyBox") as TextBox;
            Assert.NotNull(box);
            var args = new DataObjectPastingEventArgs(Data(Sent, SentText), false, DataFormats.UnicodeText);
            box!.RaiseEvent(args);
            Assert.Equal("First.\r\n\r\nSecond with bold and a link.", args.DataObject.GetData(DataFormats.UnicodeText));
        }
        finally { window.Close(); }
    }
}
