using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickMail.ViewModels;

/// <summary>Where a copy of a message being written is kept.</summary>
internal enum DraftPlace
{
    /// <summary>A draft in the account's Drafts folder.</summary>
    Server,
    /// <summary>
    /// A row of the compose window's in the local Outbox (#637). Usually one; offline auto-save writes a
    /// second beside a row the user saved, as it does on the server, so No leaves the user's row as it was.
    /// </summary>
    Outbox,
}

/// <summary>Where a compose window is in its life, which decides which copies of its message stay (#1349).</summary>
internal enum DraftStage
{
    /// <summary>The window is open, or its close has not been decided.</summary>
    Editing,
    /// <summary>The window closed keeping the message: a draft of the user's with nothing unsaved, or Yes at "Save Draft?".</summary>
    Kept,
    /// <summary>No at "Save Draft?": what auto-save wrote goes; the user's own drafts stay.</summary>
    Discarded,
    /// <summary>The message was sent, or queued to send.</summary>
    Sent,
}

/// <summary>
/// One copy of the message a compose window is writing.
/// </summary>
/// <param name="Place">The Drafts folder, or the window's Outbox row.</param>
/// <param name="Id">The server's id for the draft, or the Outbox row's id.</param>
/// <param name="Revision">
/// The edit the copy holds (the window's edit counter when the save began). A draft the window was
/// opened from holds <see cref="Opened"/>, older than any edit made in the window.
/// </param>
/// <param name="Sequence">
/// The order in which the write that made the copy began, counted per window; 0 for a copy the window
/// was opened from. Breaks a tie in <paramref name="Revision"/>: of two copies holding the same edit,
/// the write that began later is the newer.
/// </param>
/// <param name="IsUsers">
/// The user's own: the draft or row the window was opened from, or what an explicit Save Draft wrote.
/// False for what auto-save wrote. A row stays the user's once an explicit save has gone into it.
/// </param>
/// <param name="AccountId">The account whose Drafts folder holds a server copy.</param>
/// <param name="Folder">The Drafts folder of a server copy, when known.</param>
/// <param name="Carries">
/// For an Outbox row: the server copies it settles when it is uploaded or sent (the one it replaces and
/// the older ones it removes), as written into the row. Empty for a server copy.
/// </param>
internal sealed record DraftCopy(
    DraftPlace Place,
    string Id,
    int Revision,
    int Sequence,
    bool IsUsers,
    Guid AccountId = default,
    string? Folder = null,
    IReadOnlyCollection<string>? Carries = null)
{
    /// <summary>The revision of a copy the window was opened from.</summary>
    public const int Opened = -1;

    /// <summary>True when this Outbox row settles the server copy <paramref name="serverId"/> itself.</summary>
    public bool CarriesCopy(string serverId) =>
        Place == DraftPlace.Outbox && Carries?.Contains(serverId, StringComparer.Ordinal) == true;
}

/// <summary>What <see cref="DraftCopies.Settle"/> decided: the copies that stay, and those to remove.</summary>
internal sealed record DraftSettlement(IReadOnlyList<DraftCopy> Keep, IReadOnlyList<DraftCopy> Remove);

/// <summary>
/// The one rule for which copies of a message being written stay (#1349). The compose window keeps a
/// list of every copy of its message, on the server and in the Outbox, each tagged with the edit it
/// holds, and runs this after every change to that list: a save landing (on time or late), a close
/// decided, a send. It is a pure function so every case can be tested from a table.
/// <list type="bullet">
/// <item><b>Newest</b> means the highest revision, then the write that began last. So an Outbox row
/// written because a save hung beats that save's copy when it lands late, holding the same edit:
/// once the window has closed the row may already be on its way up, and removing it then would leave
/// two copies.</item>
/// <item><b>Editing</b>: the newest copy stays, and so does the newest of the user's own, so No can
/// still leave their draft as it was. Every other copy goes.</item>
/// <item><b>Kept</b>: only the newest copy stays.</item>
/// <item><b>Discarded</b>: every copy auto-save wrote goes; every one of the user's stays.</item>
/// <item><b>Sent</b>: every server copy goes (to Trash), and every Outbox row but the newest, which is the
/// queued send.</item>
/// <item>Except when discarding, a server copy that a staying Outbox row carries is left for that row
/// to settle when it uploads, rather than removed now. A row written while the server was out of reach
/// replaces those copies when it goes up; removing them first would leave the message only on this
/// computer. A server copy the row does not carry would be left beside it, so it goes. Discarding
/// removes what auto-save wrote even so: the row replacing a copy that is gone does no harm.</item>
/// </list>
/// </summary>
internal static class DraftCopies
{
    /// <summary>Orders copies oldest first, by the tie-breaks described on the class.</summary>
    public static readonly IComparer<DraftCopy> Age = Comparer<DraftCopy>.Create((a, b) =>
    {
        var byRevision = a.Revision.CompareTo(b.Revision);
        if (byRevision != 0) return byRevision;
        var bySequence = a.Sequence.CompareTo(b.Sequence);
        if (bySequence != 0) return bySequence;
        // Only copies the window was opened from can get this far; any fixed order will do.
        var byPlace = (a.Place == DraftPlace.Outbox).CompareTo(b.Place == DraftPlace.Outbox);
        if (byPlace != 0) return byPlace;
        return a.IsUsers.CompareTo(b.IsUsers);
    });

    /// <summary>The newest copy in <paramref name="copies"/>, or null when there is none.</summary>
    public static DraftCopy? Newest(IEnumerable<DraftCopy> copies) => copies.Max(Age);

    /// <summary>Decides which copies stay at <paramref name="stage"/>. See the class for the rule.</summary>
    public static DraftSettlement Settle(IReadOnlyList<DraftCopy> copies, DraftStage stage)
    {
        var anchors = new List<DraftCopy>();
        switch (stage)
        {
            case DraftStage.Editing:
                AddIfAny(anchors, Newest(copies));
                AddIfAny(anchors, Newest(copies.Where(c => c.IsUsers)));
                break;
            case DraftStage.Kept:
                AddIfAny(anchors, Newest(copies));
                break;
            case DraftStage.Discarded:
                anchors.AddRange(copies.Where(c => c.IsUsers));
                break;
            case DraftStage.Sent:
                AddIfAny(anchors, Newest(copies.Where(c => c.Place == DraftPlace.Outbox)));
                break;
        }

        var keep = new List<DraftCopy>();
        var remove = new List<DraftCopy>();
        foreach (var copy in copies)
        {
            var stays = anchors.Contains(copy)
                || (stage != DraftStage.Discarded && copy.Place == DraftPlace.Server
                    && anchors.Any(a => a.CarriesCopy(copy.Id)));
            (stays ? keep : remove).Add(copy);
        }
        return new DraftSettlement(keep, remove);
    }

    private static void AddIfAny(List<DraftCopy> list, DraftCopy? copy)
    {
        if (copy is not null && !list.Contains(copy)) list.Add(copy);
    }
}
