using System.Linq;
using System.Net;
using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

/// <summary>
/// The read's allowance charges a piece as it is written, escapes included
/// (<see cref="EditorDocument.EscapedLength"/>). Without that, an address made of characters
/// HTML writes as several was charged once for each and written as five or six, on every line
/// of a link: the allowance was spent on a fifth of what was then written.
/// </summary>
public class EditorEscapedLengthTests
{
    [Theory]
    [InlineData("plain words 123")]
    [InlineData("a & b")]
    [InlineData("<tag> \"quoted\" 'single'")]
    [InlineData("café   ÿ")]
    [InlineData("😀 astral")]
    [InlineData("&&&&&&&&&&")]
    public void EscapedLength_IsAtLeastWhatHtmlWrites(string text) =>
        Assert.True(EditorDocument.EscapedLength(text) >= WebUtility.HtmlEncode(text).Length,
            $"\"{text}\" is written by HTML as {WebUtility.HtmlEncode(text).Length} characters and counted as {EditorDocument.EscapedLength(text)}.");

    [Fact]
    public void EscapedLength_OfTextWithNothingToEscape_IsItsLength() =>
        Assert.Equal(15, EditorDocument.EscapedLength("plain words 123"));

    [Fact]
    public void ALinkOfAmpersandsAroundManyLines_IsWrittenWithinTheBound()
    {
        // About a megabyte: an address of 100,000 ampersands, around 50,000 one-letter lines.
        // Each line writes the address again, and HTML writes each ampersand as five characters.
        string address = "https://example.com/?" + new string('&', 100_000);
        string html = "<a href=\"" + address.Replace("&", "&amp;") + "\">"
            + string.Concat(Enumerable.Repeat("a<br>", 50_000)) + "</a>";

        var read = EditorHtml.Read(html, out var charge);
        long most = EditorHtml.MostWritten(html.Length);

        Assert.True(charge.Refused > 0, "The address should run out of room: it is asked for 50,000 times.");
        Assert.True(EditorHtml.Write(read).Length <= most, $"HTML is {EditorHtml.Write(read).Length} characters; the bound is {most}.");
        Assert.True(EditorMarkdown.Write(read).Length <= most, $"Markdown is {EditorMarkdown.Write(read).Length} characters; the bound is {most}.");
        Assert.True(EditorPlainText.Write(read).Length <= most, $"Plain text is {EditorPlainText.Write(read).Length} characters; the bound is {most}.");
        // The words are all still there.
        Assert.Equal(50_000, read.Sum(p => p.Runs.Sum(r => r.Text.Count(c => c == 'a'))));
    }

    [Fact]
    public void APictureThereWasNoRoomFor_DoesNotTurnItsLinkIntoAnAddressAsText()
    {
        // A linked picture with no description and no room: nothing is left inside the link.
        // That is not an empty link, which is given its address to show.
        // The allowance has room for the link's address (about 1,540) and not for the picture
        // (about 3,020) after it.
        string address = "https://example.com/" + new string('x', 1500);
        string html = "<p>before <a href=\"" + address + "\"><img src=\"cid:" + new string('p', 3000) + "\"></a> after</p>";

        var read = EditorHtml.Read(html, out var charge, allowance: 2000);

        Assert.Equal(1, charge.Refused);
        Assert.DoesNotContain(read.SelectMany(p => p.Runs), r => r.Text.Contains("example.com", System.StringComparison.Ordinal));
    }

    [Fact]
    public void AnEmptyLink_StillShowsItsAddress()
    {
        var read = EditorHtml.Read("<p><a href=\"https://example.com/\"></a></p>", out var charge);

        Assert.Equal(0, charge.Refused);
        Assert.Contains(read.SelectMany(p => p.Runs), r => r.Text == "https://example.com/");
    }
}
