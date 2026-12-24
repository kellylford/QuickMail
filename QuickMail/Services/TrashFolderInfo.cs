namespace QuickMail.Services;

/// <summary>
/// An account's Trash folder, as <see cref="IMailService.FindTrashFolderAsync"/> finds it.
/// </summary>
/// <param name="FullName">The folder's full name on the server.</param>
/// <param name="IsNested">
/// True when it sits inside another folder, such as "Clients/Trash", rather than at the account's top
/// level. A server that keeps every folder inside INBOX ("INBOX.Trash") counts as top level.
/// </param>
public sealed record TrashFolderInfo(string FullName, bool IsNested);

/// <summary>
/// What <see cref="IMailService.FindTrashFolderAsync"/> learned about an account's Trash: the folder,
/// that the account has none, or nothing either way (#1263). "None" is said only when the folders were
/// listed and none of them is Trash, since Delete Folder then deletes the folder's mail for good and
/// says so; a list the server refused is <see cref="Unknown"/>, and a backend with no folder to name <see cref="Fixed"/>.
/// </summary>
public sealed class TrashLookup
{
    private TrashLookup(TrashFolderInfo? folder, bool known, bool isFixed = false)
    {
        Folder  = folder;
        Known   = known;
        IsFixed = isFixed;
    }

    /// <summary>
    /// The backend's Trash is fixed (Graph's Deleted Items, POP3's own) and it names no folder. There
    /// is nothing to look up, so this is an answer where <see cref="Unknown"/> is the lack of one.
    /// </summary>
    public static TrashLookup Fixed { get; } = new(null, known: false, isFixed: true);

    /// <summary>Nothing is known: the folders could not be listed.</summary>
    public static TrashLookup Unknown { get; } = new(null, known: false);

    /// <summary>The folders were listed, and none of them is Trash.</summary>
    public static TrashLookup None { get; } = new(null, known: true);

    /// <summary>The account's Trash is <paramref name="folder"/>.</summary>
    public static TrashLookup Found(TrashFolderInfo folder) => new(folder, known: true);

    /// <summary>The Trash folder, when one was found.</summary>
    public TrashFolderInfo? Folder { get; }

    /// <summary>Whether the lookup gave an answer, Trash or none.</summary>
    public bool Known { get; }

    /// <summary>True for <see cref="Fixed"/>.</summary>
    public bool IsFixed { get; }

    /// <summary>True only when the folders were listed and the account has no Trash among them.</summary>
    public bool AccountHasNoTrash => Known && Folder == null;

    public override string ToString() =>
        Folder is { } f ? $"Trash: {f.FullName}" : Known ? "No Trash" : IsFixed ? "Trash fixed" : "Trash unknown";
}
