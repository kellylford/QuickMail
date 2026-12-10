using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

/// <summary>
/// <see cref="EditorMarkdown.Picture"/>: the Markdown for one picture, which the editor writes
/// when a picture is inserted in Markdown. It is made by <see cref="EditorMarkdown.Write"/>
/// itself, from a body of that one picture, so the two cannot differ; what is pinned here is
/// the Markdown, character for character.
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
}
