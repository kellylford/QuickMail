using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Imaging;

namespace TheIdeaPlace.Editor;

// Pictures in the document. The editor holds each picture's address, description and size
// (EditorImage) and draws what the app gives it for the address; it never reads a file or stores
// a picture's bytes. Choosing a file and asking for a description are the app's to do.
public sealed partial class EditorControl
{
    private Func<string, BitmapSource?>? _pictureSource;

    /// <summary>
    /// The picture to draw for an address (an <see cref="EditorImage.Src"/>), or null when the
    /// app does not have it: a grey frame of the picture's size is drawn then. The editor asks
    /// when a picture is put in the document, when HTML is loaded, and in
    /// <see cref="RedrawPictures"/>, on the UI thread each time, so it must answer quickly: decode
    /// ahead of time and hand back what is ready. What it returns is only what is drawn; the
    /// document keeps the address, and <see cref="GetHtml"/> writes the address.
    /// </summary>
    public Func<string, BitmapSource?>? PictureSource
    {
        get => _pictureSource;
        set => _pictureSource = value;
    }

    private BitmapSource? ResolvePicture(string src) =>
        _pictureSource?.Invoke(src) ?? _resolveImage?.Invoke(src);

    /// <summary>
    /// The pictures in the document, in no particular order. Formatted only: empty in Plain
    /// Text and Markdown, where a picture is text.
    /// </summary>
    public IReadOnlyList<EditorImage> Pictures =>
        FormattedDocument is { } document ? document.Pictures().ToList() : Array.Empty<EditorImage>();

    /// <summary>
    /// The picture just after the caret, else the one just before it; null when there is none or
    /// the formatted editor is not showing. Just after is where the caret is when a screen
    /// reader reads a picture.
    /// </summary>
    public EditorImage? PictureAtCaret => FormattedDocument?.ImageAtCaret()?.Info;

    /// <summary>
    /// Puts a picture in place of the selection, as one undo step; the caret ends after it. In
    /// Markdown the picture's Markdown is written. Returns false, with nothing changed and
    /// nothing said, in Plain Text, which cannot hold a picture: what to offer instead is the
    /// app's choice. Says "Image inserted", or "Decorative image inserted" for a picture with an
    /// empty description, through <see cref="Said"/>. The document keeps a copy of the record;
    /// ask <see cref="PictureAtCaret"/> or <see cref="Pictures"/> for the one to pass to
    /// <see cref="DescribePicture"/> and <see cref="RemovePicture"/>.
    /// </summary>
    public bool InsertPicture(EditorImage picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (_closed) return false;
        if (Format == EditorFormat.Markdown)
        {
            var text = _plain;
            string markdown = EditorMarkdown.Picture(picture);
            int start = text.SelectionStart;
            ApplyMarkdownEdit(new MarkdownEdit(start, text.SelectionLength, markdown, start + markdown.Length, 0, TurnedOn: true));
        }
        else if (FormattedDocument is { } document)
        {
            // A copy: pictures are found by their record, so one record must never be in the
            // document twice (an app passing PictureAtCaret back in would do that).
            document.InsertImage(picture with { });
            Edited?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            return false;
        }
        SayResult(picture.IsDecorative ? "Decorative image inserted" : "Image inserted");
        return true;
    }

    /// <summary>
    /// Changes a picture's description, as one undo step: <paramref name="picture"/> is a record
    /// this editor gave out (<see cref="PictureAtCaret"/>, <see cref="Pictures"/>), and
    /// <paramref name="description"/> is the new text, empty for a decorative picture, null for
    /// one with no description. Returns false, and says "That image is no longer in the
    /// message", when the picture has gone since the record was given out; a window that asks
    /// for the description can stay open while the document is edited. Otherwise says
    /// "Marked as decorative" or "Description changed". The record is replaced by a new one,
    /// which is what <see cref="PictureAtCaret"/> then returns.
    /// </summary>
    public bool DescribePicture(EditorImage picture, string? description)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (Find(picture) is not { } found) return false;
        found.Document.ReplaceImage(found.Position, picture with { Alt = description });
        Edited?.Invoke(this, EventArgs.Empty);
        SayResult(description is { Length: 0 } ? "Marked as decorative" : "Description changed");
        return true;
    }

    /// <summary>
    /// Takes a picture out of the document; Undo puts it back. Returns false, and says "That
    /// image is no longer in the message", when it has already gone. Otherwise says "Image
    /// removed".
    /// </summary>
    public bool RemovePicture(EditorImage picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (Find(picture) is not { } found) return false;
        found.Document.RemoveImage(found.Position);
        Edited?.Invoke(this, EventArgs.Empty);
        SayResult("Image removed");
        return true;
    }

    /// <summary>
    /// Draws again the pictures <see cref="PictureSource"/> now has: for pictures whose bytes
    /// arrive after the document was loaded. <paramref name="which"/> narrows it to some
    /// pictures; null is every picture the source answers for. The selection is kept, the
    /// document is not marked edited, and nothing is said.
    /// </summary>
    public void RedrawPictures(Func<EditorImage, bool>? which = null)
    {
        if (FormattedDocument is not { } document) return;
        // The document asks the source once for each picture let through, and leaves alone one
        // the source has nothing for.
        document.RedrawPictures(info => which == null || which(info));
    }

    private (RichEditDocument Document, int Position)? Find(EditorImage picture)
    {
        if (!_closed && FormattedDocument is { } document && document.PositionOf(picture) is { } position)
            return (document, position);
        SayResult("That image is no longer in the message");
        return null;
    }

    private void SayResult(string text) =>
        Said?.Invoke(new EditorMessage(text, EditorMessageKind.Result, EditorMessageSource.Command));
}
