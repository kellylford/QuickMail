namespace TheIdeaPlace.Editor;

/// <summary>
/// A picture in a document being edited: where it comes from, its description and the size it
/// is to be kept at. The record travels with the picture, so it comes back out as HTML or
/// Markdown without guessing.
/// </summary>
/// <param name="Src">The <c>src</c>, exactly as the app gave it. The editor does not interpret it;
/// it hands it to the app's picture resolver to get something to draw.</param>
/// <param name="Alt">The alt text. Empty means decorative (sent as <c>alt=""</c>); null means the
/// picture arrived with no alt attribute at all and nobody has described it yet.</param>
/// <param name="Width">Width in pixels to send, when known.</param>
/// <param name="Height">Height in pixels to send, when known.</param>
public sealed record EditorImage(string Src, string? Alt, int? Width = null, int? Height = null)
{
    public bool IsDecorative => Alt is { Length: 0 };

    /// <summary>
    /// What a screen reader says for the picture in the editor: its description, or which of the
    /// two states without one it is in.
    /// </summary>
    public string AccessibleName => Alt switch
    {
        null => "Image with no description",
        { Length: 0 } => "Decorative image",
        _ => Alt,
    };
}
