using System;
using System.IO;
using QuickMail.Resources;

namespace QuickMail.ViewModels;

/// <summary>
/// An email file the user asked Windows to open in QuickMail (the command line, Open with, a second
/// launch) that could not be opened. The main window shows it in an error box, as other programs do for a
/// file they cannot open: a status-bar line alone is easy to miss, and at a start it is overtaken by the
/// start's own status before anyone reads it.
/// </summary>
/// <param name="FilePath">The file as it was asked for, so a request can pick out its own failures.</param>
/// <param name="Reason">Why, as one short sentence.</param>
public sealed record EmailFileOpenFailure(string FilePath, string Reason)
{
    /// <summary>The file's name, without its folder: all the box names.</summary>
    public string FileName => Path.GetFileName(FilePath);

    /// <summary>What the box says.</summary>
    public string Message => StringsHelper.Format(Strings.EmailFile_CouldNotOpen, FileName, Reason);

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
        FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => Strings.EmailFile_NotFound,
        UnauthorizedAccessException => Strings.EmailFile_AccessDenied,
        IOException io when io.HResult is SharingViolation or LockViolation => Strings.EmailFile_InUse,
        ArgumentException or NotSupportedException => Strings.EmailFile_NameNotValid,
        _ => Strings.EmailFile_CouldNotRead,
    };

    /// <summary>For a failure after the file was read that is none of the above.</summary>
    public static string UnexpectedReason => Strings.EmailFile_CouldNotOpenUnexpected;
}
