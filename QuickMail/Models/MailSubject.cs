namespace QuickMail.Models;

/// <summary>The subject the mail services give a message that has none.</summary>
public static class MailSubject
{
    /// <summary>
    /// What IMAP, POP3, Graph and the local store put in <c>Subject</c> when a message has no subject.
    /// It is a label, not a subject: anything that asks whether a subject is blank (watching a
    /// conversation, a reply's subject) has to treat it as empty. It is the same stored value as
    /// <see cref="Helpers.SubjectText.NoSubjectStored"/>: data, never shown as it is.
    /// </summary>
    public const string Placeholder = Helpers.SubjectText.NoSubjectStored;
}
