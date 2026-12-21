using QuickMail.Models;

namespace QuickMail.ViewModels;

/// <summary>
/// The body a switch between HTML and Markdown left behind, kept so that switching straight back
/// with nothing edited gives back exactly that body instead of converting again (#1360), as the
/// Markdown Here add-on keeps the Markdown it rendered. Left and Right change the Compose mode box
/// as in any closed list, so a stray arrow and an arrow back must cost nothing.
/// <para>
/// It holds the body the user left (<c>Source</c>, in the mode they left) and what the switch made
/// of it in the new mode (<c>Produced</c>). Coming back while the new mode's body is still
/// <c>Produced</c> gives <c>Source</c>. The compose view model forgets it on any edit, a template
/// or picture insert, and any switch to or from Plain Text. It is only ever read when switching
/// mode: drafts, auto-save and send always use the body of the mode the message is in.
/// </para>
/// </summary>
internal sealed class ComposeModeMemory
{
    private ComposeMode _leftMode;
    private string? _source;
    private string? _produced;

    /// <summary>True while a body is kept.</summary>
    public bool HasCopy => _source is not null;

    /// <summary>Keeps <paramref name="source"/>, left in <paramref name="leftMode"/>, which became <paramref name="produced"/>.</summary>
    public void Remember(ComposeMode leftMode, string source, string produced)
    {
        _leftMode = leftMode;
        _source = source;
        _produced = produced;
    }

    public void Forget()
    {
        _source = null;
        _produced = null;
    }

    /// <summary>
    /// The kept body when switching back to <paramref name="returningTo"/> with the body still
    /// <paramref name="current"/> exactly as the switch made it; otherwise null.
    /// </summary>
    public string? Restore(ComposeMode returningTo, string current) =>
        _source is not null && returningTo == _leftMode && string.Equals(current, _produced, System.StringComparison.Ordinal)
            ? _source
            : null;
}
