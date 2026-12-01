namespace TheIdeaPlace.Editor;

// The editor's content as an app takes it out and puts it in: HTML, Markdown and plain text
// (#1124 step 4). These are the editor's own converters, the ones QuickMail's message window
// uses, behind members any app can call.
public sealed partial class EditorControl
{
    /// <summary>
    /// The content of the form that is showing, as HTML: a fragment, with no html or body
    /// element around it, in the elements a message body is written in (p, h1 to h6, ul, ol,
    /// blockquote, pre, hr, table, strong, em, u, del, code, a, img, br).
    ///
    /// <para><b>Formatted:</b> the document as it stands, each line a paragraph of its own and
    /// an empty line written as <c>&lt;p&gt;&lt;br /&gt;&lt;/p&gt;</c>. A link or picture whose
    /// address the editor does not allow is written without it.</para>
    ///
    /// <para><b>Plain Text:</b> one paragraph for each line, the text escaped, and a line that is
    /// empty or only spaces written as an empty line. Nothing in the text is read as markup or
    /// as Markdown, and a line that starts with "&gt;" is text, not a quote.</para>
    ///
    /// <para><b>Markdown:</b> not supported. The editor writes Markdown but does not read it;
    /// turning Markdown into HTML is the app's to do, with the Markdown reader of its choice,
    /// from <see cref="GetMarkdown"/>.</para>
    ///
    /// <para>Reading the content changes nothing: not the text, the selection or the undo
    /// history. An editor that has been closed gives an empty string.</para>
    /// </summary>
    /// <exception cref="NotSupportedException">The Markdown form is showing.</exception>
    public string GetHtml()
    {
        if (_closed) return string.Empty;
        return Format switch
        {
            EditorFormat.Formatted => EditorHtml.Write(_formatted!.Rich!.Read()),
            EditorFormat.Markdown => throw new NotSupportedException(
                "The editor does not turn Markdown into HTML. Take the Markdown with GetMarkdown and convert it in the app."),
            _ => EditorHtml.Write(PlainParagraphs(_plain.Text)),
        };
    }

    /// <summary>
    /// The content of the form that is showing, as Markdown.
    ///
    /// <para><b>Formatted:</b> the document written as Markdown: headings with "#", lists with
    /// "-" and "1.", quotes with "&gt;", code in fences, tables as pipe tables, links and
    /// pictures in brackets. Underline has no Markdown form and is left out. Text is not
    /// escaped, so a character that means something in Markdown ("*", "_", "#" at the start of
    /// a line) will mean it when the result is read as Markdown.</para>
    ///
    /// <para><b>Markdown:</b> the text exactly as it is in the editor, which is the Markdown the
    /// user wrote.</para>
    ///
    /// <para><b>Plain Text:</b> the text exactly as it is in the editor. It is not escaped, so
    /// read as Markdown its characters may be taken for formatting.</para>
    ///
    /// <para>Lines end with a line feed. Reading the content changes nothing. An editor that has
    /// been closed gives an empty string.</para>
    /// </summary>
    public string GetMarkdown()
    {
        if (_closed) return string.Empty;
        return Format == EditorFormat.Formatted ? EditorMarkdown.Write(_formatted!.Rich!.Read()) : _plain.Text;
    }

    /// <summary>
    /// The content of the form that is showing, as plain text.
    ///
    /// <para><b>Formatted:</b> one line for each line of the document. A quote's lines start
    /// with "&gt; ", a list item with its bullet or number, a table row has a tab between its
    /// cells, a link whose text is not its address is followed by the address in parentheses,
    /// and a picture is its description as "[Image: ...]". A paragraph holding only pictures
    /// with no description gives no line. This is not <see cref="Text"/>, which is the
    /// document's characters with none of that added.</para>
    ///
    /// <para><b>Plain Text and Markdown:</b> the text exactly as it is in the editor.</para>
    ///
    /// <para>Lines end with a line feed. Reading the content changes nothing. An editor that has
    /// been closed gives an empty string.</para>
    /// </summary>
    public string GetPlainText()
    {
        if (_closed) return string.Empty;
        return Format == EditorFormat.Formatted ? EditorPlainText.Write(_formatted!.Rich!.Read()) : _plain.Text;
    }

    /// <summary>
    /// Shows the formatted form, if it is not showing, and replaces its whole content with what
    /// the HTML holds. What was in the editor, in either form, is not carried across.
    ///
    /// <para>The HTML is read as a message body is: the elements listed at <see cref="GetHtml"/>
    /// are kept, any other element gives the text inside it, scripts, styles and comments are
    /// dropped, and a link or picture keeps its address only when it is a web, mail or
    /// telephone address (for a picture, a web address or one attached to the message, "cid:").
    /// No HTML makes this throw, however badly formed. Null is read as no HTML at all, which
    /// leaves one empty line.</para>
    ///
    /// <para>This is a load, not an edit, exactly as setting <see cref="Text"/> is: the undo
    /// history is cleared, so Undo does not bring back what was there before; the caret is put
    /// at the start; <see cref="Edited"/> is not raised; <see cref="TextChanged"/> is raised a
    /// moment later, as it is for any change to the text. It does not move the keyboard: an
    /// editor that had it keeps it, and one that did not is not given it.</para>
    ///
    /// <para>Returns false, with nothing loaded and the form unchanged, when Windows would not
    /// create the formatted editor (see <see cref="Show"/>), or when the editor has been closed.</para>
    /// </summary>
    public bool LoadHtml(string? html)
    {
        if (_closed) return false;
        // Read first: nothing is shown or replaced until there is something to load.
        var paragraphs = EditorHtml.Read(html);
        if (Format != EditorFormat.Formatted && !Show(EditorFormat.Formatted, carryText: false)) return false;
        _formatted!.Rich!.Load(paragraphs);
        return true;
    }
}
