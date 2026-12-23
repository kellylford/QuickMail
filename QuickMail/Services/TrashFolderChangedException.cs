using System;

namespace QuickMail.Services;

/// <summary>
/// The account's Trash is not the folder the user was asked about, so nothing was emptied: it was
/// renamed or deleted meanwhile, or the question could not name it (#1278).
/// </summary>
public sealed class TrashFolderChangedException : Exception
{
    public TrashFolderChangedException() : base("its Trash folder is not the one you were asked about") { }
    public TrashFolderChangedException(string message) : base(message) { }
    public TrashFolderChangedException(string message, Exception innerException) : base(message, innerException) { }
}
