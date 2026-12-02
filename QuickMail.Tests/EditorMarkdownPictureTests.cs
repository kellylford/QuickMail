using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

/// <summary>
/// <see cref="EditorMarkdown.Picture"/>: the Markdown for one picture, which the editor writes
/// when a picture is inserted in Markdown. It must be what <see cref="EditorMarkdown.Write"/>
/// writes for the same picture inside a document, so the two cannot drift apart.
/// </summary>
public class EditorMarkdownPictureTests
{
    [Theory]
    [InlineData("cid:abc", "A chart", "![A chart](cid:abc)")]
    [InlineData("cid:abc", "", "![](cid:abc)")]
    [InlineData("cid:abc", null, "![](cid:abc \"no description\")")]
    [InlineData("cid:abc", "a ] bracket", @"![a \] bracket](cid:abc)")]
    [InlineData("https://example.com/a.png", "Web", "![Web](https://example.com/a.png)")]
    // The address goes through the allow list, as in a document: a space is written as %20.
    [InlineData("https://example.com/a (1).png", "Space", "![Space](<https://example.com/a%20(1).png>)")]
    public void Picture_IsWrittenAsMarkdown(string src, string? alt, string expected) =>
        Assert.Equal(expected, EditorMarkdown.Picture(new EditorImage(src, alt)));

    [Theory]
    [InlineData("cid:abc", "A chart")]
    [InlineData("cid:abc", "")]
    [InlineData("cid:abc", null)]
    [InlineData("cid:abc", "a ] bracket")]
    [InlineData("https://example.com/a (1).png", "Parentheses and a space")]
    public void Picture_IsWhatTheDocumentWriterWrites(string src, string? alt)
    {
        var image = new EditorImage(src, alt, 10, 20);
        var paragraph = new RichParagraph();
        paragraph.Runs.Add(new RichRun(RichBody.ObjectChar, Image: image));

        Assert.Equal(EditorMarkdown.Write(new[] { paragraph }).TrimEnd('\n', '\r'), EditorMarkdown.Picture(image));
    }
}
