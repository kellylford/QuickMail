namespace TheIdeaPlace.Editor;

// The editor's content as an app takes it out and puts it in: HTML, Markdown and plain text
// (#1124 step 4). These are the editor's own converters, the ones QuickMail's message window
// uses, behind members any app can call.
public sealed partial class EditorControl
{
    /// <summary>
    /// In Plain Text, whether a line that begins with "&gt;" is a quoted line, as mail programs
    /// write quoted text. On by default: <see cref="GetHtml"/> then writes such lines as a
    /// blockquote, one inside another for each mark, without the marks. Off, every line is plain
    /// text and its marks are part of it. It changes nothing in the other two forms.
    /// </summary>
    public bool PlainQuoteMarks { get; set; } = true;

    /// <summary>
    /// The app's converter from Markdown to HTML, for <see cref="GetHtml"/> while the Markdown
    /// form is showing. The editor writes Markdown and has no Markdown reader of its own, so
    /// which reader is used, and what it allows, is the app's choice. It is given the editor's
    /// text, lines ended with a line feed, and what it returns is returned as it is: the editor
    /// does not check it. Null (the default) means the app has none. It is called on the UI
    /// thread, inside <see cref="GetHtml"/> and <see cref="TryGetHtml"/>, and anything it throws
    /// comes out of them unchanged.
    /// </summary>
    public Func<string, string>? MarkdownToHtml { get; set; }

    /// <summary>
    /// The content of the form that is showing, as HTML: a fragment, with no html or body
    /// element around it.
    ///
    /// <para><b>Formatted:</b> the document as it stands, in these elements and no others: p,
    /// h1 to h6, ul and ol with li, blockquote, pre with code (the language as a class),
    /// hr, table with tr, th (scope="col") and td (either with a text-align style when the cell
    /// has an alignment), strong, em, u, del, code, a (href), img (src, alt, and width, height
    /// and a style when its size is known), br. Each line is a paragraph of its own and an empty
    /// line is <c>&lt;p&gt;&lt;br /&gt;&lt;/p&gt;</c>. A link or picture whose address the editor
    /// does not allow is written without it. Lines of the HTML end with a line feed, and the
    /// last has none.</para>
    ///
    /// <para><b>Plain Text:</b> one paragraph for each line, the text escaped, and an empty line
    /// as <c>&lt;p&gt;&lt;br /&gt;&lt;/p&gt;</c>; with <see cref="PlainQuoteMarks"/> on, lines that
    /// begin with "&gt;" are a blockquote. Nothing else in the text is read as markup or as
    /// Markdown. Lines of the HTML end with a line feed and the last has none, as in the
    /// formatted form; an editor with no text in it gives an empty string.</para>
    ///
    /// <para><b>Markdown:</b> what <see cref="MarkdownToHtml"/> makes of the text. When the app
    /// has set no converter there is no HTML to give, and this throws; an app that would rather
    /// be told calls <see cref="TryGetHtml"/>.</para>
    ///
    /// <para>Reading the content changes nothing: not the text, the selection or the undo
    /// history. An editor that has been closed gives an empty string.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The Markdown form is showing and <see cref="MarkdownToHtml"/> is null.
    /// </exception>
    public string GetHtml() =>
        TryGetHtml(out var html)
            ? html
            : throw new InvalidOperationException(
                "The Markdown form is showing and the editor does not read Markdown. Set MarkdownToHtml to the app's converter, or take the Markdown with GetMarkdown.");

    /// <summary>
    /// <see cref="GetHtml"/> without the exception: false, and an empty string, in the one case
    /// where there is no HTML to give (the Markdown form is showing and the app has set no
    /// <see cref="MarkdownToHtml"/>). True in every other case, a closed editor included. It
    /// throws only what the app's own converter throws.
    /// </summary>
    public bool TryGetHtml(out string html)
    {
        html = string.Empty;
        if (_closed) return true;
        switch (Format)
        {
            case EditorFormat.Formatted:
                html = EditorHtml.Write(_formatted!.Rich!.Read());
                return true;
            case EditorFormat.Markdown:
                if (MarkdownToHtml is not { } convert) return false;
                html = convert(EditorPlainText.WithLineFeeds(_plain.Text)) ?? string.Empty;
                return true;
            default:
                // No line feed after the last paragraph, as in the formatted form.
                html = EditorPlainText.ToHtml(_plain.Text, PlainQuoteMarks).TrimEnd('\n');
                return true;
        }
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
    /// <para><b>Markdown:</b> the text in the editor, which is the Markdown the user wrote.</para>
    ///
    /// <para><b>Plain Text:</b> the text in the editor. It is not escaped, so read as Markdown
    /// its characters may be taken for formatting.</para>
    ///
    /// <para>In every form each line ends with a line feed alone, and the last line has none
    /// unless the text itself ends with an empty line. Reading the content changes nothing. An
    /// editor that has been closed gives an empty string.</para>
    /// </summary>
    public string GetMarkdown()
    {
        if (_closed) return string.Empty;
        return Format == EditorFormat.Formatted
            ? EditorMarkdown.Write(_formatted!.Rich!.Read())
            : EditorPlainText.WithLineFeeds(_plain.Text);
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
    /// <para><b>Plain Text and Markdown:</b> the text in the editor.</para>
    ///
    /// <para>In every form each line ends with a line feed alone, and the last line has none
    /// unless the text itself ends with an empty line. Reading the content changes nothing. An
    /// editor that has been closed gives an empty string.</para>
    /// </summary>
    public string GetPlainText()
    {
        if (_closed) return string.Empty;
        return Format == EditorFormat.Formatted
            ? EditorPlainText.Write(_formatted!.Rich!.Read())
            : EditorPlainText.WithLineFeeds(_plain.Text);
    }

    /// <summary>
    /// Shows the formatted form, if it is not showing, and replaces its whole content with what
    /// the HTML holds. What was in the editor, in either form, is not carried across.
    ///
    /// <para><b>What is read.</b> The elements listed at <see cref="GetHtml"/> are kept, and
    /// any other element gives the text inside it. Comments are dropped, and so are scripts and
    /// styles with what is in them; a script or style element that is never closed drops
    /// everything after it. A link or picture keeps its address only when it is one the editor
    /// allows: a web, mail or telephone address for a link (or one with no scheme), a web
    /// address or one attached to the message ("cid:") for a picture. No HTML makes this throw,
    /// however badly formed. Null is read as no HTML at all, which leaves one empty line.</para>
    ///
    /// <para><b>What it does to the editor.</b> When another form was showing, the form changes
    /// as <see cref="Show"/> changes it, and <see cref="FormatChanged"/> is raised; the keyboard
    /// stays in the editor if it was there and is not given to it if it was not. The load is not
    /// an edit: the undo history is cleared, so Undo does not bring back what was there before;
    /// the caret is put at the start; <see cref="Edited"/> is not raised, and the caret being in
    /// a different kind of paragraph is not reported through <see cref="Said"/>.
    /// <see cref="TextChanged"/> is raised a moment later, as for any change to the text.</para>
    ///
    /// <para><b>What the result means.</b> False: nothing was loaded and the form is unchanged,
    /// because the editor has been closed or Windows would not create the formatted editor and
    /// said so at once. True: the content is in the formatted editor. Windows can still report
    /// afterwards that the formatted editor's window could not be made (always so when the
    /// app's window is not showing yet). <see cref="Unavailable"/> is then raised, the plain
    /// form is shown, and it holds the plain text of what the formatted editor held (what was
    /// loaded here, with any edits since), so the words are not lost though their formatting is. An app that must keep the formatting keeps the HTML
    /// until <see cref="FormattedReady"/> is raised (or <see cref="IsFormattedReady"/> is
    /// true), and handles <see cref="Unavailable"/>.</para>
    /// </summary>
    public bool LoadHtml(string? html)
    {
        if (_closed) return false;
        // Read first: nothing is shown or replaced until there is something to load.
        var paragraphs = EditorHtml.Read(html, out var charge);
        LastLoadWasSimplified = false;
        if (Format != EditorFormat.Formatted && !Show(EditorFormat.Formatted, carryText: false)) return false;
        LoadFormatted(paragraphs);
        LastLoadWasSimplified = charge.Refused > 0;
        return true;
    }

    /// <summary>
    /// True when the last <see cref="LoadHtml"/> left something out of what the HTML asked
    /// for. HTML can be written to make an editor hold and write far more than the HTML's own
    /// size (one long address repeated on every line, tables nested many deep), so a load has
    /// an allowance, sized from the HTML's length and far above what mail from a mail program
    /// uses. Past it the words are all kept, and what goes is formatting, link addresses and
    /// pictures (a picture becomes its description). The editor says nothing about it itself:
    /// an app that wants its user to know asks here after loading.
    /// </summary>
    public bool LastLoadWasSimplified { get; private set; }
}
