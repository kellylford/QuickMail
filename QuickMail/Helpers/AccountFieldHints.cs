using QuickMail.Resources;

namespace QuickMail.Helpers;

/// <summary>
/// Focus hints for the account form fields that Add Account and Account Manager both show.
///
/// <para>The two dialogs render the same field stack and so want the same guidance, but each keeps
/// its own <c>HintFor</c> — the lookup is by control reference, which is per-window. Only the strings
/// are shared, and they are shared here because a hint that drifts between the two dialogs describes
/// the same control two different ways depending on which window the user opened it from.</para>
///
/// <para>Hints, not <c>AutomationProperties.Name</c>: a name must stay a short label, and delivering
/// guidance as an <c>AnnouncementCategory.Hint</c> is what keeps the user's announcement preference
/// in charge of whether they hear it. See the Accessibility Checklist in CLAUDE.md.</para>
///
/// <para>Properties, not constants: the text comes from Strings.resx, in the user's language (#1313).</para>
/// </summary>
internal static class AccountFieldHints
{
    public static string AccountName => Strings.AccountHints_AccountName;

    public static string Password => Strings.AccountHints_Password;

    public static string LoginUsername => Strings.AccountHints_LoginUsername;

    public static string SyncCalendar => Strings.AccountHints_SyncCalendar;

    /// <summary>The ports are in the checkbox's visible Content, but an explicit
    /// <c>AutomationProperties.Name</c> OVERRIDES that text — so without this the port guidance would
    /// exist for sighted users only.</summary>
    public static string SmtpImplicitSsl => Strings.AccountHints_SmtpImplicitSsl;

    /// <summary>POP3 hands the local store the only copy of a message once the server drops it, and
    /// that is what this checkbox decides — the consequence is the point of the control, so it is
    /// spelled out rather than left to a label that must stay short.</summary>
    public static string Pop3LeaveOnServer => Strings.AccountHints_Pop3LeaveOnServer;

    public static string Signature => Strings.AccountHints_Signature;
}
