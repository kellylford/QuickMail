namespace QuickMail.ViewModels;

/// <summary>
/// Which of the Message menu's items would do nothing if chosen now (#1478). True is unavailable. Worked out
/// by <see cref="MainViewModel.RefreshMessageMenu"/> each time the menu opens, and replaced whole.
/// </summary>
public sealed record MessageMenuState
{
    public bool Reply { get; init; }
    public bool ReplyAll { get; init; }
    public bool Forward { get; init; }
    public bool EditAsNew { get; init; }
    public bool OpenInWindow { get; init; }
    public bool OpenInTab { get; init; }
    public bool Delete { get; init; }
    public bool Archive { get; init; }
    public bool MarkRead { get; init; }
    public bool MarkUnread { get; init; }
    public bool EmptyTrash { get; init; }
    public bool SendReceive { get; init; }
    public bool SendOutbox { get; init; }
    public bool Watch { get; init; }
    public bool FileInFolder { get; init; }
    public bool CopyOrCut { get; init; }
    public bool Paste { get; init; }
    public bool GrabAddresses { get; init; }
    public bool CreateRule { get; init; }
}
