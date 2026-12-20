using System;

namespace QuickMail.Services;

/// <summary>
/// A backend refused to delete a folder because the server says it is one of the account's own
/// standard folders (#1281). Typed, so the caller can tell it from other refusals without comparing
/// the message, which is in the UI language (#1313). Still an <see cref="InvalidOperationException"/>,
/// so code that catches those goes on catching it.
/// </summary>
public sealed class StandardFolderRefusedException : InvalidOperationException
{
    public StandardFolderRefusedException() { }
    public StandardFolderRefusedException(string message) : base(message) { }
    public StandardFolderRefusedException(string message, Exception innerException) : base(message, innerException) { }
}
