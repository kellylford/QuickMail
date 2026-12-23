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

    /// <summary>
    /// QuickMail's message page drops the sender's styles, so nothing there says which paragraphs
    /// were written with no space between them.
    /// </summary>
    [StaFact]
    public void AMessageCopiedFromQuickMail_GetsNoLinesItDidNotHave()
    {
        Assert.Equal("<p>Hi</p><p>there</p><ul><li>One</li></ul><p>Last</p>",
            Html("<p>Hi</p><p>there</p><ul><li>One</li></ul><p>Last</p>", "about:blank"));
        Assert.Equal("a\r\n\r\nb\r\nc\r\nd", RichTextDocumentConverter.TextFromClipboardHtml(
            Clip("<p>a</p><p><br></p><p>b</p><ul><li>c</li></ul><p>d</p>", "about:blank")));
    }

    [StaFact]
    public void AWriterWhoUsesEmptyLines_GetsOnlyThose() =>
        Assert.Equal("<p>a</p><p><br /></p><p>b</p><p>c</p>", Html("<p>a</p><p><br></p><p>b</p><p>c</p>"));

    [StaFact]
    public void HeadingsListsAndQuotes_StayBlocks()
    {
        var html = Html("<h2>Title</h2><ul style=\"margin-bottom: 0px;\"><li>One</li><li>Two</li></ul>"
            + "<blockquote><div>quoted</div></blockquote>");
        Assert.StartsWith("<h2>Title</h2><ul><li>One</li><li>Two</li></ul><blockquote>", html);
    }

    [StaTheory]
    [InlineData("<div style=\"white-space: pre;\"><span>    indented</span></div>")]
    [InlineData("<span style=\"white-space: pre-wrap;\">a\n\nb</span>")]
    [InlineData("<table><tr><td><table><tr><td>x</td></tr></table></td></tr></table>")]
    [InlineData("<img src=\"https://example.com/a.png\">")]
    [InlineData("")]
    public void WhatTheLoaderWouldSpoil_IsLeftToTheOrdinaryPaste(string fragment) => Assert.Null(Html(fragment));

    [StaFact]
    public void Pictures_AreLeftOut_WithNoEmptyLineBehind() =>
        Assert.Equal("<p>a</p><p>b</p>", Html(Zero + "a</p>" + Zero + "<img src=\"https://example.com/a.png\"></p>" + Zero + "b</p>"));

    [StaFact]
    public void AScriptLink_IsNotKept() =>
        Assert.DoesNotContain("javascript", Html("<p>a <a href=\"javascript:alert(1)\">b</a></p>"));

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
    public void PasteIntoAListItem_StaysInTheItem() => InEditor("", (window, editor) =>
    {
        RichTextDocumentConverter.LoadInto(editor, "<ul><li>item</li></ul>");
        var item = ((List)editor.Document.Blocks.FirstBlock).ListItems.FirstListItem;
        editor.CaretPosition = item.Blocks.FirstBlock.ContentEnd;
        Assert.True(Paste(window, Data("<span> more</span>")));
        Assert.Single(editor.Document.Blocks.OfType<List>());
        Assert.Contains("item", new TextRange(item.ContentStart, item.ContentEnd).Text);
        Assert.Contains("more", new TextRange(item.ContentStart, item.ContentEnd).Text);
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
            .Select(p => new TextRange(p.ContentStart, p.ContentEnd).Text).ToList());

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
