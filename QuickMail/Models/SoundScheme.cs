using System;
using System.Collections.Generic;

namespace QuickMail.Models;

/// <summary>
/// A set of choices of sound, one per event (#932). The built-in schemes (Glass, Soft bell, Wood)
/// store only what the person changed, so a later change to a shipped default still reaches anyone
/// who never touched that event. A scheme of the person's own stores every event, and an event it
/// doesn't list plays nothing: a new scheme starts silent. A screen reader reads the item from
/// <see cref="ToString"/>.
/// </summary>
public sealed class SoundScheme
{
    public SoundScheme(string id, string name, bool isBuiltIn, string? pack = null,
        IEnumerable<KeyValuePair<string, string>>? events = null, string? author = null, string? license = null,
        string? description = null, SoundGalleryOrigin? galleryOrigin = null,
        IEnumerable<KeyValuePair<string, string>>? galleryBaseline = null)
    {
        Id = id;
        _name = name;
        IsBuiltIn = isBuiltIn;
        Pack = pack;
        Author = string.IsNullOrWhiteSpace(author) ? null : author;
        License = string.IsNullOrWhiteSpace(license) ? null : license;
        Description = string.IsNullOrWhiteSpace(description) ? null : description;
        GalleryOrigin = galleryOrigin;
        Events = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in events ?? []) Events[key] = value;
        // Only with an origin: without one there is no gallery version for it to be the sounds of.
        if (galleryOrigin is not null && galleryBaseline is not null)
        {
            var baseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in galleryBaseline) baseline[key] = value;
            GalleryBaseline = baseline;
        }
    }

    /// <summary>Its section in config.ini is <c>[sounds.&lt;Id&gt;]</c>; a built-in scheme's id is its pack.</summary>
    public string Id { get; }

    private readonly string _name;

    /// <summary>
    /// What Settings calls it. A built-in scheme's name is its pack's, in the UI language, read when
    /// shown: config.ini is loaded before the UI language is applied, so a name stored then would stay
    /// English (#1313). A scheme of the person's own has the name they gave it.
    /// </summary>
    public string Name => IsBuiltIn ? SoundCatalog.PackLabel(Id) : _name;

    /// <summary>
    /// The name written into files: a built-in scheme's in English, as other computers expect it
    /// whatever their language; a scheme of the person's own under the name they gave it.
    /// </summary>
    public string NameInFiles => IsBuiltIn ? SoundCatalog.PackEnglishLabel(Id) : _name;

    public bool IsBuiltIn { get; }

    /// <summary>The folder of built-in WAVs a built-in scheme plays in; null for a scheme of the person's own.</summary>
    public string? Pack { get; }

    /// <summary>Who made it, for a scheme that came from someone else (#937). Kept so that sharing it on keeps the credit.</summary>
    public string? Author { get; }

    /// <summary>The licence it came under, such as CC-BY-4.0, which may require crediting <see cref="Author"/>.</summary>
    public string? License { get; }

    /// <summary>One line about it, from the scheme file it came in; travels with it when it is shared on.</summary>
    public string? Description { get; }

    /// <summary>
    /// Where in the sound scheme gallery it came from, if it did: what lets the gallery say it is
    /// added, and offer an update when the gallery's copy changes. Null for anything else.
    /// </summary>
    public SoundGalleryOrigin? GalleryOrigin { get; }

    /// <summary>
    /// Each event's sound in the gallery version this copy was added or last updated from (#971): what
    /// lets an update tell an event the person changed, which keeps its sound, from one they left alone,
    /// which takes the new version's. Null for a scheme not from the gallery, and for one added before
    /// QuickMail 0.8.72, which didn't record it; an update then only adds the events the copy is missing.
    /// </summary>
    public IReadOnlyDictionary<string, string>? GalleryBaseline { get; }

    /// <summary>
    /// An event's <see cref="SoundEventInfo.ConfigKey"/> to the <see cref="SoundRef"/> stored for it, as
    /// written. Kept as written, so an entry from a newer QuickMail survives; <see cref="SoundCatalog.Resolve(SoundEvent, SoundScheme)"/>
    /// checks a value when it is used.
    /// </summary>
    public Dictionary<string, string> Events { get; }

    /// <summary>A copy that can be changed without touching this one, which the sound worker may be reading.</summary>
    public SoundScheme With(string? name = null, IEnumerable<KeyValuePair<string, string>>? events = null) =>
        new(Id, name ?? Name, IsBuiltIn, Pack, events ?? Events, Author, License, Description, GalleryOrigin, GalleryBaseline);

    public override string ToString() => Name;
}

/// <summary>
/// The gallery scheme a scheme of the person's own was added from (app-kit sounds/SCHEMES.md, "Where
/// an added scheme came from"): its gallery id, and the SHA-256 of the file it came from.
/// </summary>
/// <param name="Id">The scheme's id in the gallery's list.</param>
/// <param name="Sha256">The SHA-256 of the file it was added from, as lowercase hex.</param>
public sealed record SoundGalleryOrigin(string Id, string Sha256);
