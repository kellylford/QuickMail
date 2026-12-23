using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using QuickMail.Models;

namespace QuickMail.ViewModels;

/// <summary>
/// Which object stands for a message now, where the one that did names a place the message no longer is
/// (#1385). A <see cref="MailMessageSummary"/> never changes its account, folder or id, so when a message
/// is to be reached somewhere else, whoever holds the old object is given a new one through this.
/// </summary>
public sealed class MessageCopyMap
{
    private readonly Dictionary<(Guid, string, string), MailMessageSummary> _now = [];
    // Asked first, so that looking through a large list costs one lookup of a string per row.
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    public MessageCopyMap(IEnumerable<(MailMessageSummary Old, MailMessageSummary Now)> changes)
    {
        Changes = changes.ToList();
        foreach (var (old, now) in Changes)
            if (_now.TryAdd(MessageClipboard.KeyOf(old), now)) _ids.Add(old.MessageId);
    }

    /// <summary>Those of the messages a folder rename (#1083) moves, under the folder's new name.</summary>
    public static MessageCopyMap ForRename(FolderRename rename, IEnumerable<MailMessageSummary> held) =>
        new(held.Where(m => m.AccountId == rename.AccountId)
            .Select(m => (Message: m, Folder: rename.Map(m.FolderName)))
            .Where(m => m.Folder != null)
            .Select(m => (m.Message, m.Message.CopyAt(m.Folder!, m.Message.MessageId))));

    public IReadOnlyList<(MailMessageSummary Old, MailMessageSummary Now)> Changes { get; }

    public bool IsEmpty => _now.Count == 0;

    public bool TryGet(MailMessageSummary held, [NotNullWhen(true)] out MailMessageSummary? now)
    {
        now = null;
        return _ids.Contains(held.MessageId) && _now.TryGetValue(MessageClipboard.KeyOf(held), out now);
    }

    /// <summary>The object to hold instead of this one, which is this one if nothing changed for it.</summary>
    public MailMessageSummary Follow(MailMessageSummary held) => TryGet(held, out var now) ? now : held;

    /// <summary>A loaded message, under the name its message has now. The same object if nothing changed.</summary>
    public MailMessageDetail Follow(MailMessageDetail held) =>
        TryGet(held, out var now) ? (MailMessageDetail)held.CopyAt(now.FolderName, now.MessageId) : held;

    /// <summary>Puts the new objects in the old ones' places, in one pass.</summary>
    public void ReplaceIn(IList<MailMessageSummary> list)
    {
        for (var i = 0; i < list.Count; i++)
            if (TryGet(list[i], out var now)) list[i] = now;
    }
}
