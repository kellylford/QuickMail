using System;
using System.IO;

namespace QuickMail.ViewModels;

/// <summary>
/// An email file the user asked Windows to open in QuickMail (the command line, Open with, a second
/// launch) that could not be opened. The main window shows it in an error box, as other programs do for a
/// file they cannot open: a status-bar line alone is easy to miss, and at a start it is overtaken by the
/// start's own status before anyone reads it.
/// </summary>
/// <param name="FileName">The file's name, without its folder.</param>
/// <param name="Reason">Why, as one short sentence.</param>
public sealed record EmailFileOpenFailure(string FileName, string Reason)
{
    /// <summary>What the box says.</summary>
    public string Message => $"QuickMail couldn't open {FileName}. {Reason}";

    /// <summary>The box's title.</summary>
    public const string Caption = "QuickMail";

    // ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION, as HRESULTs.
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    /// <summary>
    /// A short, plain reason for a failure to read the file. The exception's own message is not used: it
    /// carries the whole path, and for some failures wording meant for a programmer.
    /// </summary>
    public static string ReasonFor(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException =>"The file could not be found.",
        UnauthorizedAccessException => "Access to the file was denied.",
        IOException io when io.HResult is SharingViolation or LockViolation => "The file is in use by another program.",
        ArgumentException or NotSupportedException => "The file name is not valid.",
        _ => "The file could not be read.",
    };
}
