// A picture in a message being written is the editor's picture record (#1124). QuickMail's code
// has always called it ComposeImage, and still does: the name is kept as an alias so the editor's
// neutral name does not have to appear at every call site in the mail code.
global using ComposeImage = TheIdeaPlace.Editor.EditorImage;

namespace QuickMail.Helpers;

/// <summary>What QuickMail knows about a picture that the editor does not: it is mail.</summary>
public static class ComposeImageExtensions
{
    /// <summary>The Content-ID when the picture travels with the message; otherwise null.</summary>
    public static string? ContentId(this ComposeImage image) =>
        image.Src.StartsWith("cid:", System.StringComparison.OrdinalIgnoreCase) ? image.Src[4..] : null;
}
