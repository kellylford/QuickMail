using System;
using QuickMail.Resources;

namespace QuickMail.Services;

/// <summary>
/// The account's Trash is not the folder the user was asked about, so nothing was emptied: it was
/// renamed or deleted meanwhile, or the question could not name it (#1278). The message is read out
/// as the reason in the Empty Trash result, so it is in the UI language.
/// </summary>
public sealed class TrashFolderChangedException : Exception
{
    public TrashFolderChangedException() : base(Strings.MainVm_EmptyTrashReasonTrashChanged) { }
    public TrashFolderChangedException(string message) : base(message) { }
    public TrashFolderChangedException(string message, Exception innerException) : base(message, innerException) { }
}
