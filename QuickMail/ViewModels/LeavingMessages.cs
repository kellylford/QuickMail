using System.Collections.Generic;
using QuickMail.Models;

namespace QuickMail.ViewModels;

/// <summary>Messages that are about to leave the list. See <see cref="MainViewModel.MessagesLeaving"/>.</summary>
/// <param name="Messages">Not all of them need have a row there.</param>
/// <param name="ClosesPage">The message on show is one of them, and closes with them.</param>
public sealed record LeavingMessages(IReadOnlyList<MailMessageSummary> Messages, bool ClosesPage);
