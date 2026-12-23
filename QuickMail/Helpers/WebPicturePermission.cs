using QuickMail.Models;
using QuickMail.ViewModels;

namespace QuickMail.Helpers;

/// <summary>
/// The one message Load Pictures was chosen for (#508). It holds the message rather than a key made from it,
/// because a folder rename changes the folder of the messages in hand (#1416).
/// </summary>
internal sealed class WebPicturePermission
{
    private MailMessageDetail? _message;

    public void Allow(MailMessageDetail message) => _message = message;

    public bool IsAllowedFor(MailMessageDetail message) =>
        _message is not null && MainViewModel.IsDetailOf(message, _message);

    /// <summary>A newly opened message starts blocked again. The same one loaded again keeps its pictures, and
    /// is held in place of the earlier copy, which a rename would no longer reach.</summary>
    public void OnShowing(MailMessageDetail message) => _message = IsAllowedFor(message) ? message : null;
}
