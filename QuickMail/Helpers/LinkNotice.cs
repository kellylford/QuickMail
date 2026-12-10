namespace QuickMail.Helpers;

/// <summary>
/// Whether a link outcome is worth sending into the message document. A failure always is. A success
/// reports empty text to retire an earlier failure notice, and that is only worth the two script
/// calls into the WebView2 when a notice is actually standing: every web link followed used to make
/// them for nothing (#1196 review).
/// </summary>
public sealed class LinkNotice
{
    private bool _standing;

    /// <summary>True when <paramref name="text"/> should be sent; tracks whether a notice now stands.</summary>
    public bool ShouldSend(string text)
    {
        if (text.Length > 0)
        {
            _standing = true;
            return true;
        }
        if (!_standing) return false;
        _standing = false;
        return true;
    }
}
