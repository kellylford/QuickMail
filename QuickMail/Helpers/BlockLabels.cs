using QuickMail.Resources;

namespace QuickMail.Helpers;

/// <summary>
/// Wording for the kind of block at the caret, shared by the HTML and Markdown
/// editors so both say the same thing — in the navigation announcement, Ctrl+T
/// and Show Formatting.
/// </summary>
public static class BlockLabels
{
    /// <summary>
    /// Adds the quote to a block label. A plain paragraph in a quote is simply
    /// "Quote"; anything else keeps its own name first ("Heading 2, quote").
    /// Nesting follows the list pattern: "Quote, level 2". The caller says whether
    /// the block is a plain paragraph rather than this comparing the label's text,
    /// which is in the UI language.
    /// </summary>
    public static string WithQuote(string blockLabel, int quoteDepth, bool plainParagraph)
    {
        if (quoteDepth <= 0) return blockLabel;
        var quote = quoteDepth == 1 ? Strings.ComposeFormat_Quote : StringsHelper.Format(Strings.ComposeFormat_QuoteLevel, quoteDepth);
        if (plainParagraph) return quote;
        return quoteDepth == 1
            ? StringsHelper.Format(Strings.ComposeFormat_InQuote, blockLabel)
            : StringsHelper.Format(Strings.ComposeFormat_InQuoteLevel, blockLabel, quoteDepth);
    }
}
