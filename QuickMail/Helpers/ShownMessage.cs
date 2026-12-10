using System;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Helpers;

/// <summary>
/// The message a reading surface is showing, kept as just what choosing a sending account needs: a
/// link in it is answered from that message's account (#1196). A copy, not the message itself, so a
/// closed message's body is not kept alive for as long as the pane remembers it.
/// </summary>
public static class ShownMessage
{
    /// <summary>The identifying fields of <paramref name="message"/>, without its body or attachments.</summary>
    public static MailMessageSummary Of(MailMessageSummary message) => new()
    {
        MessageId  = message.MessageId,
        AccountId  = message.AccountId,
        FolderName = message.FolderName,
    };
}

/// <summary>
/// Which message's body a reading pane has on show, followed render by render. A render says it is
/// navigating with a message, then that its page has loaded; the message counts from the load, and
/// only if no newer render has navigated since — until then the previous body is still the one a
/// link is activated in. A render overtaken before it navigated still counts once its page loads:
/// its body is on show until the next render navigates. (#1196 review: recording at the start of a
/// render named the next message too early; waiting for the newest render missed a body that loaded
/// while the next one was still being built.)
/// </summary>
public sealed class ShownMessageTracker
{
    private int _navigatedRender = -1;
    private MailMessageSummary? _navigatedMessage;

    /// <summary>The message whose body is on show, or null when none is.</summary>
    public MailMessageSummary? Current { get; private set; }

    /// <summary>Render <paramref name="render"/> is about to navigate the pane to <paramref name="message"/>.</summary>
    public void Navigating(int render, MailMessageSummary message)
    {
        _navigatedRender = render;
        _navigatedMessage = ShownMessage.Of(message);
    }

    /// <summary>Render <paramref name="render"/>'s page has loaded.</summary>
    public void Loaded(int render)
    {
        if (render == _navigatedRender && _navigatedMessage is not null)
            Current = _navigatedMessage;
    }

    /// <summary>
    /// Counts render <paramref name="render"/>'s page as loaded when <paramref name="load"/> finishes,
    /// however long after the render's own wait gave up that is, within <paramref name="limit"/>. A
    /// page still loading is not on show yet: counting it when the wait gave up named the new message
    /// while the old body was still the one a link was activated in. A page that never loads never
    /// counts.
    /// </summary>
    public async Task LoadedWhenAsync(int render, Task load, TimeSpan limit)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (await Task.WhenAny(load, Task.Delay(limit)).ConfigureAwait(true) == load)
            Loaded(render);
    }

    /// <summary>The pane was blanked: no message is on show, and no earlier render's load brings one back.</summary>
    public void Clear()
    {
        _navigatedRender = -1;
        _navigatedMessage = null;
        Current = null;
    }
}
