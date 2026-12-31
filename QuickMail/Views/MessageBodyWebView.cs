using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// The WebView2 that shows a message in the reading pane and the message window. It differs from the
/// stock control in how focus goes back to it (<see cref="ReturnFocus"/>), and how keyboard navigation enters it: from
/// its start, which is Tab from the last header field or the attachments (#1571), and from its end, which is Shift+Tab
/// from the account list (#1245) or from a message window's toolbar.
///
/// <para>
/// The stock control enters from the end with the controller's <c>MoveFocus(Previous)</c>, and screen
/// readers heard that as two arrivals: JAWS said "Link web", the page title, then "web Link"; NVDA said
/// "document", the line, then "web link" (build 4 acceptance of 0.8.81). The browser first takes focus at
/// the element it last had focused, then clears it, which focuses the page itself, and then moves to the
/// last link: three focus changes where the user made one, and how many a reader spoke varied with timing.
/// </para>
///
/// <para>
/// Here the page's last Tab stop is focused first, while the browser does not yet have system focus, so
/// no screen reader hears it (<see cref="MessageBodyFocus.FocusLastTabStopScript"/>). The host then takes
/// a programmatic focus, which the control hands on to the browser as a programmatic focus, and the
/// browser goes back to the element it has focused: one focus change, onto the last link. A page with no
/// Tab stop, or one not yet parsed, is entered the stock way.
/// </para>
///
/// <para>
/// A window that shows messages sees to entering from the start itself (<see cref="EnteringFromStart"/>). The stock control puts the browser
/// back on the element it had focused. After a message opens that is the body, and a screen reader is told nothing it
/// can read from.
/// </para>
/// </summary>
public class MessageBodyWebView : WebView2
{
    /// <summary>
    /// True while the host is taking the programmatic focus that completes an entry from the end. The
    /// window's GotKeyboardFocus handler stands aside then: focus is already where it should be in the page.
    /// </summary>
    public bool IsEnteringFromEnd { get; private set; }

    /// <summary>
    /// True while <see cref="ReturnFocus"/> gives the host focus. The window's GotKeyboardFocus handler stands
    /// aside: its script would move a reader further down back to the first text.
    /// </summary>
    public bool IsReturningFocus { get; private set; }

    /// <summary>
    /// Puts the user back in the page they were reading (#1408): the window is active again, or a menu, a dialog
    /// or the palette has closed. The page keeps the element it had focused, so Tab goes on from there.
    ///
    /// <para>Focus alone is not enough. When the page's focus is on its body, as it is after a message opens, the
    /// browser taking focus again tells a screen reader nothing it can go into the page from, and it stays silent.
    /// <see cref="MessageBodyFocus.ReturnScript"/> has the page report it.</para>
    /// </summary>
    /// <param name="entry">Posted back by the page when it is done; see <see cref="MessageBodyFocus.ReturnScriptFor"/>.</param>
    /// <param name="couldNotAsk">Called on a later turn when the page can't be asked, so nothing will be posted.</param>
    public async void ReturnFocus(string? entry = null, Action? couldNotAsk = null)
    {
        var asked = false;
        try
        {
            // Windows or WPF has usually put focus back in the page already.
            if (!HostedWindowFocus.IsWithin(this))
            {
                IsReturningFocus = true;
                try
                {
                    Focus();
                    Keyboard.Focus(this);
                }
                finally { IsReturningFocus = false; }
            }
            if (CoreWebView2 is { } core)
            {
                await core.ExecuteScriptAsync(MessageBodyFocus.ReturnScriptFor(entry));
                asked = true;
            }
        }
        catch (Exception ex)
        {
            LogService.Log("MessageBodyWebView.ReturnFocus", ex);
        }
        if (entry is not null && !asked && couldNotAsk is not null)
            _ = Dispatcher.InvokeAsync(couldNotAsk, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>
    /// Asked when keyboard navigation enters from the start. True when the window has seen to it, and false to have it
    /// done the stock way, as for the window's own steps into the page.
    /// </summary>
    public Func<bool>? EnteringFromStart { get; set; }

    /// <inheritdoc />
    protected override bool TabIntoCore(TraversalRequest request)
    {
        if (request.FocusNavigationDirection is FocusNavigationDirection.First or FocusNavigationDirection.Next
            && EnteringFromStart?.Invoke() == true) return true;
        if (request.FocusNavigationDirection is FocusNavigationDirection.Last or FocusNavigationDirection.Previous
            && CoreWebView2 is not null)
        {
            // The page is asked asynchronously, so the entry finishes on a later turn; reporting it handled
            // now is what the stock control reports for the same request whenever the browser is running.
            _ = EnterFromEndAsync(request, Keyboard.FocusedElement);
            return true;
        }
        return base.TabIntoCore(request);
    }

    /// <summary>How long the entry waits for the page to focus its last Tab stop.</summary>
    internal static readonly TimeSpan ScriptTimeout = TimeSpan.FromSeconds(1);

    private async Task EnterFromEndAsync(TraversalRequest request, IInputElement? from)
    {
        var onLastStop = false;
        try
        {
            var core = CoreWebView2;
            if (core is not null)
            {
                var script = core.ExecuteScriptAsync(MessageBodyFocus.FocusLastTabStopScript);
                // A page that never answers (a renderer that hung) is entered the stock way.
                if (await Task.WhenAny(script, Task.Delay(ScriptTimeout)) == script)
                    onLastStop = await script == "true";
                else
                    LogService.Log($"MessageBodyWebView: the page did not answer within {ScriptTimeout.TotalMilliseconds:0} ms; entering the stock way.");
            }
        }
        catch (Exception ex)
        {
            LogService.Log("MessageBodyWebView.EnterFromEndAsync", ex);
        }

        // The user moved on while the page answered, or the window went: leave focus where they put it.
        if (!IsLoaded || !IsVisible || !ReferenceEquals(Keyboard.FocusedElement, from)) return;

        if (!onLastStop)
        {
            try { base.TabIntoCore(request); }
            catch (Exception ex) { LogService.Log("MessageBodyWebView.EnterFromEndAsync fallback", ex); }
            return;
        }

        IsEnteringFromEnd = true;
        try
        {
            Focus();
            Keyboard.Focus(this);
        }
        catch (Exception ex)
        {
            LogService.Log("MessageBodyWebView.EnterFromEndAsync focus", ex);
        }
        finally
        {
            IsEnteringFromEnd = false;
        }
    }
}
