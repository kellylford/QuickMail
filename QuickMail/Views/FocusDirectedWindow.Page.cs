using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Resources;

namespace QuickMail.Views;

// The message's page: the browser it is in, showing a message, going into the page, and what is said there.
public abstract partial class FocusDirectedWindow
{
    // ── The browser ─────────────────────────────────────────────────────────

    private static string NoBrowser => Strings.MainWindow_MessageNoBrowser;

    /// <summary>The one start of the browser that everything needing it waits for. Null until it is first needed.</summary>
    private Task<bool>? _browserStart;

    private readonly Stopwatch _sinceBrowserStart = new();

    /// <summary>The browser has started and every handler its pages need is attached.</summary>
    private protected bool _webViewReady => _browserStart is { IsCompletedSuccessfully: true, Result: true };

    /// <summary>The browser's process is running, which it is for a while before <see cref="_webViewReady"/>.</summary>
    private protected bool IsBrowserRunning
    {
        get
        {
            // Both reading the control and finding the process throw once the browser has exited. The control can go on
            // answering for a moment after that.
            try
            {
                if (Body.CoreWebView2 is not { } core) return false;
                using var process = Process.GetProcessById((int)core.BrowserProcessId);
                return !process.HasExited;
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>How long the browser has to start before that counts as a failure. Settable for tests.</summary>
    internal TimeSpan BrowserStartLimit { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>For tests: runs as the browser starts. One that throws is a start that fails.</summary>
    internal Func<Task>? BrowserStarting { get; set; }

    /// <summary>Lets the link context menu claim the Escape that dismisses it (#671).</summary>
    private protected LinkContextMenuSupport.LinkMenuState? _linkMenu;

    private protected EmbeddedPictureHost? _pictureHost;

    private protected abstract Task<CoreWebView2Environment> BrowserEnvironmentAsync();

    /// <summary>Attaches what the message's pages need. Only once for each browser.</summary>
    private protected abstract Task PrepareBrowserAsync(CoreWebView2 core, CoreWebView2Environment environment);

    /// <summary>The browser or its page has ended. Another takes its place on a later turn.</summary>
    private protected virtual void OnBrowserEnded() { }

    /// <summary>
    /// Starts the browser, or joins the start under way. False when it could not start, which the next call tries again.
    /// Never throws.
    /// </summary>
    private protected Task<bool> StartBrowserAsync()
    {
        if (_browserStart is { } start)
        {
            if (!start.IsCompleted || _webViewReady) return start;
            try
            {
                // One that started and then failed is not tried again: its handlers would be attached twice.
                if (Body.CoreWebView2 is not null) return start;
            }
            catch (Exception ex)
            {
                // Reading it throws once the browser has exited, here before anything was watching for that.
                LogService.Log("A message window's browser ended as it started", ex);
                PutANewMessageBodyInPlaceOf(Body);
            }
        }
        _sinceBrowserStart.Restart();
        return _browserStart = StartAsync(Body);

        async Task<bool> StartAsync(MessageBodyWebView body)
        {
            try
            {
                if (BrowserStarting is { } starting) await starting();
                var environment = await BrowserEnvironmentAsync();
                await body.EnsureCoreWebView2Async(environment);
                // First, so that a browser that ends during the rest of this is replaced too.
                body.CoreWebView2.ProcessFailed += (_, args) => OnProcessFailed(body, args);
                await PrepareBrowserAsync(body.CoreWebView2, environment);
                return ReferenceEquals(body, Body);   // it can have ended meanwhile, and another taken its place
            }
            catch (Exception ex)
            {
                LogService.Log("Message window WebView2 init failed", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// Waits for the browser, starting it if need be. False when it could not start or has not by
    /// <see cref="BrowserStartLimit"/>. One that is only late can still be used by a later message. Never throws.
    /// </summary>
    private async Task<bool> HasBrowserStartedAsync()
    {
        var start = StartBrowserAsync();
        var left = BrowserStartLimit - _sinceBrowserStart.Elapsed;
        if (!start.IsCompleted && (left <= TimeSpan.Zero || await Task.WhenAny(start, Task.Delay(left)) != start))
        {
            LogService.Log($"A message window's browser has not started within {BrowserStartLimit.TotalSeconds:0} seconds.");
            return false;
        }
        return await start;
    }

    private void OnProcessFailed(MessageBodyWebView body, CoreWebView2ProcessFailedEventArgs args)
    {
        LogService.Log($"[ERROR] MessageWindow WebView2 ProcessFailed kind={args.ProcessFailedKind} exit={args.ExitCode} reason={args.Reason}");
        if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            OnBrowserEnded();
            // Not from inside the control's own event. Ahead of any key, which would use the control again.
            Dispatcher.InvokeAsync(() => ReplaceMessageBody(body), DispatcherPriority.Send);
        }
        // A page that has only stopped answering can start again by itself, so it is left as it is.
        else Dispatcher.InvokeAsync(() => FinishReturnToThePage(null), DispatcherPriority.Input);
    }

    /// <summary>
    /// The browser behind <paramref name="ended"/> has exited, or the process of its page. A new control takes its place,
    /// and the next message starts a browser in it. A message on show has lost its page.
    /// </summary>
    private void ReplaceMessageBody(MessageBodyWebView ended)
    {
        var wasRunning = _webViewReady;
        if (!PutANewMessageBodyInPlaceOf(ended)) return;
        if (MessageOnShow is not { } detail || IsMessageNotShown) return;
        if (wasRunning) ReportLost(detail, _messageBodyRenderVersion);
        else ReportNotShown(detail, _messageBodyRenderVersion, NoBrowser);
        EndRender();   // a page being built ends quietly
    }

    /// <returns>False when that is not the control in use, or the window has closed.</returns>
    private bool PutANewMessageBodyInPlaceOf(MessageBodyWebView ended)
    {
        if (_closedForGood || !ReferenceEquals(ended, Body) || ended.Parent is not Panel panel) return false;

        _browserStart = null;
        _returning = null;
        _messageBodyHasFocus = false;
        _linkMenu?.Released();
        _linkMenu = null;
        _pictureHost?.End();
        _pictureHost = null;

        var place = panel.Children.IndexOf(ended);
        panel.Children.RemoveAt(place);
        StopFollowingFocusIn(ended);
        // As in the XAML.
        var fresh = new MessageBodyWebView { Name = ended.Name };
        AutomationProperties.SetName(fresh, AutomationProperties.GetName(ended));
        KeyboardNavigation.SetIsTabStop(fresh, true);
        FollowFocusIn(fresh);
        UnregisterName(ended.Name);
        RegisterName(fresh.Name, fresh);
        Body = fresh;
        panel.Children.Insert(place, fresh);
        try { ended.Dispose(); }
        catch (Exception ex) { LogService.Log("Disposing of a message window's ended browser", ex); }
        return true;
    }

    // ── Showing a message ───────────────────────────────────────────────────

    private protected int _messageBodyRenderVersion;

    /// <summary>The first render of the message in the latest page. Every page since then is that message's.</summary>
    private int _firstRenderOfMessage;

    /// <summary>Ends when the render that is on its way is over, for one waiting for a browser that will never answer.</summary>
    private TaskCompletionSource _renderIsOver = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Whatever is being rendered stops quietly.</summary>
    /// <returns>The version of the next render.</returns>
    private protected int EndRender()
    {
        var next = Interlocked.Increment(ref _messageBodyRenderVersion);
        _renderIsOver.TrySetResult();
        _renderIsOver = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return next;
    }

    /// <summary>For tests: runs once a page's browser is ready, before the page is built.</summary>
    internal Func<Task>? MessagePageStarting { get; set; }

    /// <summary>
    /// Commands may act on <see cref="MessageOnShow"/> from now on. Not before: the page of the message before it can still
    /// be there, taking keys.
    /// </summary>
    /// <param name="hasPage">False when it can't be shown, and only the header fields have it.</param>
    private protected abstract void OnMessageIsOnShow(bool hasPage);

    /// <summary>The message the window has is the one the user is on, and not still to take the place of another.</summary>
    private bool _hasArrived;

    private void NoteItHasArrived(bool hasPage)
    {
        _hasArrived = true;
        OnMessageIsOnShow(hasPage);
    }

    /// <summary>
    /// Whether a page with this render token is of the message the window has. One of the message before can still be on
    /// show, and what was activated in it can come after it has gone.
    /// </summary>
    private protected bool IsPageOfThisMessage(string? token) =>
        int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var render)
        && render >= _firstRenderOfMessage && render <= _messageBodyRenderVersion;

    /// <summary>The message the user chose Load Pictures for (#508); it lasts while that message is open.</summary>
    private protected readonly WebPicturePermission _webPictures = new();

    /// <summary>
    /// Which message each page of this window shows, by its render token; filled as each page is navigated to. A link
    /// reports its page's token, so it is answered from the account of the message it was actually in, not the one the
    /// window is moving to (#1196 review).
    /// </summary>
    private protected readonly RenderedMessages _rendered = new();

    /// <summary>The message whose page could not be shown, which has been said.</summary>
    private MailMessageDetail? _notShown;

    private protected bool IsMessageNotShown => _notShown is not null && ReferenceEquals(_notShown, MessageOnShow);

    /// <summary>Said when the browser has stopped: that it has, and how to show the message again.</summary>
    private protected abstract string MessageViewStopped { get; }

    /// <summary>The message as a whole document, which carries render <paramref name="renderVersion"/>'s token.</summary>
    private protected abstract Task<string> BuildPageAsync(MailMessageDetail detail, int renderVersion);

    /// <summary>The page has loaded.</summary>
    private protected virtual void OnPageLoaded(MailMessageDetail detail, int renderVersion) { }

    /// <summary>The token a document of render <paramref name="version"/> carries (#959).</summary>
    private protected static string RenderToken(int version) => version.ToString(CultureInfo.InvariantCulture);

    /// <summary>Shows a message the user has asked for, and goes to it unless they have gone somewhere else by then.</summary>
    private protected async Task ShowMessageAsync(MailMessageDetail detail, string reason)
    {
        var open = _focus.Request(Pane.Body, FocusRequestKind.Move, reason, FocusWait.Render);
        var shown = false;
        try { shown = await RenderMessageAsync(detail, sameMessage: false); }
        finally
        {
            if (!shown) _focus.Cancel(open);
        }
    }

    /// <summary>
    /// Shows a message, and reports its page to the director, which decides whether focus goes into it.
    /// </summary>
    /// <param name="sameMessage">The message on show is rendered again, for a change of theme or its pictures.</param>
    /// <returns>False when it could not be shown, which has been said. True also when a later page took over.</returns>
    private protected async Task<bool> RenderMessageAsync(MailMessageDetail detail, bool sameMessage)
    {
        // The page is replaced, so any link menu it had is gone with it.
        _linkMenu?.Released();
        // It could not be shown, and that has been said. A change of theme is no reason to try again.
        if (sameMessage && ReferenceEquals(_notShown, detail)) return false;

        _notShown = null;
        var renderVersion = EndRender();
        var isOver = _renderIsOver.Task;
        if (!sameMessage)
        {
            _firstRenderOfMessage = renderVersion;
            _hasArrived = false;
            _toSayWhenBack = null;
        }
        // Also when it is rendered again before it has come.
        var isArriving = !_hasArrived;
        _focus.RenderStarted(renderVersion, sameMessage);
        try
        {
            var hasBrowser = await HasBrowserStartedAsync();
            if (IsOver()) return true;
            if (!hasBrowser)
            {
                ReportNotShown(detail, renderVersion, NoBrowser);
                return false;
            }
            if (MessagePageStarting is { } starting)
            {
                await starting();
                if (IsOver()) return true;
            }

            var opened = Stopwatch.StartNew();
            // A newly shown message starts with its pictures from the web blocked again.
            if (!sameMessage) _webPictures.OnShowing(detail);
            var html = await BuildPageAsync(detail, renderVersion);
            if (IsOver()) return true;

            // This render's own completion, or the grace period; then going in retries until the page on show carries this
            // render's token (#959).
            LogService.Debug($"[FOCUS] Message window: UID {detail.MessageId}, render {renderVersion}, document built in {opened.ElapsedMilliseconds} ms.");
            using var navigation = MessageBodyNavigation.Navigate(Body.CoreWebView2, html, "MessageWindow.RenderMessage", _rendered, detail);
            var completed = await navigation.WaitAsync(MessageOpenFocusPolicy.LoadGrace);
            if (!completed)
            {
                LogService.Log($"MessageWindow.RenderMessage: WebView navigation timed out for UID {detail.MessageId}");
                // One that is only slow to finish can be read. Until it has replaced the page before, that is still the one
                // the user is on.
                await Task.WhenAny(navigation.OnShow, isOver);
            }
            // A key pressed in the page before, or a command chosen from a menu opened over it, comes first and finds no
            // message to act on.
            if (!IsOver() && isArriving) await MenusHaveClosedAsync();
            if (IsOver()) return true;
            if (completed) OnPageLoaded(detail, renderVersion);
        }
        catch (Exception ex)
        {
            LogService.Log("MessageWindow.RenderMessage", ex);
            // One whose browser has gone is reported as that, once the browser says so.
            if (!IsOver() && IsBrowserRunning) ReportNotShown(detail, renderVersion, StringsHelper.Format(Strings.MainVm_FailedToLoadMessage, ex.Message));
            return false;
        }
        NoteItHasArrived(hasPage: true);
        _focus.RenderReady(renderVersion);
        if (isArriving) SayMessageLoadedIfNotGoingToIt();
        return true;

        // A newer page, or the message closing, has been reported in this one's place.
        bool IsOver() => renderVersion != _messageBodyRenderVersion || MessageOnShow is null;
    }

    /// <summary>
    /// The window has no message any more, as the one asked for did not load. The page of the one before goes too. Called
    /// once <see cref="MessageOnShow"/> is null.
    /// </summary>
    private protected void ClosePage()
    {
        EndRender();
        _linkMenu?.Released();
        _pictureHost?.End();
        _focus.PageClosed();
        ClearPage();
    }

    private void ClearPage()
    {
        if (!_webViewReady) return;
        // Throws when the browser has exited and that has not been reported here yet.
        try { Body.CoreWebView2.NavigateToString("<html><body></body></html>"); }
        catch (Exception ex) { LogService.Log("Clearing a message window", ex); }
    }

    /// <summary>
    /// A message has arrived and focus is not going into it, because the user has gone somewhere since asking for it.
    /// Nothing else would tell them. Otherwise the message is read, and this says nothing.
    /// </summary>
    private void SayMessageLoadedIfNotGoingToIt()
    {
        if (FocusedPane != Pane.Body && !_focus.IsGoingTo(Pane.Body))
            AccessibilityHelper.Announce(this, MainViewModel.MessageLoadedStatus, category: AnnouncementCategory.Status);
    }

    /// <summary>
    /// The message could not be shown. A page before it goes, focus that was there or on its way goes to the header fields,
    /// and the user is told.
    /// </summary>
    private void ReportNotShown(MailMessageDetail detail, int renderVersion, string why)
    {
        _notShown = detail;
        ClearPage();
        NoteItHasArrived(hasPage: false);
        _focus.PageLost(renderVersion);
        SayOnceTheUserIsHere(why);
    }

    /// <summary>
    /// The browser or the page was running and has stopped, with this message on show. Focus that was in it goes to the
    /// header fields, and the user is told.
    /// </summary>
    private void ReportLost(MailMessageDetail detail, int renderVersion)
    {
        _notShown = detail;
        NoteItHasArrived(hasPage: false);
        _focus.PageLost(renderVersion);
        SayOnceTheUserIsHere(MessageViewStopped);
    }

    /// <summary>Why there is no message to read, to be said when the user is in this window again.</summary>
    private string? _toSayWhenBack;

    /// <summary>
    /// Says why there is no message to read, on a later turn, once focus has settled where that leaves it. Every message
    /// window shares one browser, so each loses its page at once: only the one the user is in says so, and the others when
    /// the user comes to them.
    /// </summary>
    private protected void SayOnceTheUserIsHere(string why) => Dispatcher.InvokeAsync(() =>
    {
        if (IsActive) SayWhereFocusIs(why);
        else _toSayWhenBack = why;
    }, DispatcherPriority.ContextIdle);

    private void SayWhatWaitedForTheUser()
    {
        if (_toSayWhenBack is not { } why) return;
        _toSayWhenBack = null;
        if (MessageOnShow is null || IsMessageNotShown) SayOnceTheUserIsHere(why);
    }

    // ── Going into the page ─────────────────────────────────────────────────

    /// <summary>
    /// A page focus has not been in is entered from its start, whoever asked, and so is one gone to with F6. A Return goes
    /// back to where the user was in the page, and has landed when the page says its script is done
    /// (<see cref="FinishReturnToThePage"/>).
    /// </summary>
    private FocusEntry EnterMessageBody(FocusRequest entry)
    {
        if (entry.Kind == FocusRequestKind.Move || entry.RenderVersion is not null)
        {
            _ = EnterThePageFromItsStartAsync(entry, entry.RenderVersion ?? _messageBodyRenderVersion);
            return FocusEntry.Arriving;
        }
        _returning = entry;
        Body.ReturnFocus(MessageBodyFocus.EntryToken(entry.Id, entry.Attempt), () => FinishReturnToThePage(null));
        return FocusEntry.Arriving;
    }

    /// <summary>
    /// Tab, from the control before the message. It goes back to where the user was in the page, which reports its
    /// focus, so a screen reader can read from there (#1571). False during an entry, whose own steps come this way too, and
    /// while a message is on its way: the page is given the keyboard at once, and the message is gone into when it comes.
    /// </summary>
    private bool TabIntoTheMessage()
    {
        if (_focus.IsEntering || _focus.IsMessageOnItsWay || !IsPaneAvailable(Pane.Body)) return false;
        _focus.Request(Pane.Body, FocusRequestKind.Return, "Tab into the message");
        return true;
    }

    /// <summary>
    /// Gives the page the keyboard at once, so that a second F6 goes on from the message, and puts focus on its first text
    /// when it is ready (see <see cref="MessageOpenFocusPolicy"/>). Nothing is announced: the page has focus, and a screen
    /// reader reads it.
    /// </summary>
    private async Task EnterThePageFromItsStartAsync(FocusRequest entry, int renderVersion)
    {
        // A second attempt sends it in: the first found it was not there.
        var sendFocusIn = !(entry.FocusCameBackToThePage && IsMessageBodyFocused);
        var reached = false;
        try
        {
            if (sendFocusIn)
            {
                Body.Focus();
                Keyboard.Focus(Body);
            }
            await Dispatcher.Yield(DispatcherPriority.Input);
            if (GoesOn()) await FirstEntry.WaitForTheBrowserAsync(Body);
            // Stops quietly if the user moves focus elsewhere while the page arrives.
            var result = await MessageBodyFocus.FocusUntilReadyAsync(Dispatcher, GoesOn,
                () =>
                {
                    if (sendFocusIn && GoesOn()) FocusMessageBodyHost();   // queued, so a key can come first
                    sendFocusIn = true;
                },
                ExecuteInMessageBodyAsync, RenderToken(renderVersion), "Message window");
            reached = result != FocusScriptResult.Stale;   // the page on show was never this one
            await Dispatcher.InvokeAsync(() =>
            {
                // Not into another message's page. From the first text to the whole message, which Ctrl+A needs.
                if (GoesOn() && MessageOpenFocusPolicy.ShouldFinish(result, MessageBodyHoldsFocus)) FocusMessageBodyHost();
            }, DispatcherPriority.Input);
        }
        catch (Exception ex)
        {
            LogService.Log("MessageWindow.EnterThePageFromItsStart", ex);
        }
        finally { FinishEntry(entry, Pane.Body, reached); }

        bool GoesOn() => IsActive && _focus.IsStillEntering(entry) && renderVersion == _messageBodyRenderVersion
                         && MessageOnShow is not null && MessageBodyHoldsFocus;
    }

    /// <summary>
    /// True while keyboard focus is on the message body or its host. A null focused element counts: it is what WPF reports
    /// while the browser's own window holds focus.
    /// </summary>
    private bool MessageBodyHoldsFocus => IsMessageBodyFocused || Keyboard.FocusedElement is null;

    private void FocusMessageBodyHost()
    {
        Body.Focus();
        Keyboard.Focus(Body);
        try { ((IKeyboardInputSink)Body).TabInto(new TraversalRequest(FocusNavigationDirection.First)); }
        catch (Exception ex) { LogService.Log("MessageWindow.FocusMessageBodyHost", ex); }
    }

    private async Task<string?> ExecuteInMessageBodyAsync(string script) =>
        await Body.CoreWebView2.ExecuteScriptAsync(script);

    /// <summary>The Return into the page whose script has not finished yet.</summary>
    private FocusRequest? _returning;

    /// <summary>
    /// The page has finished <paramref name="token"/>'s Return. Null when it never will: the script could not run, or
    /// its page has gone.
    /// </summary>
    private protected void FinishReturnToThePage(string? token)
    {
        if (_returning is not { } entry) return;
        if (token is not null && token != MessageBodyFocus.EntryToken(entry.Id, entry.Attempt)) return;
        _returning = null;
        FinishEntry(entry, Pane.Body);
    }

    // The user moved here by themselves, as with Shift+Tab. Everything else that puts focus here stands aside.
    private async void MessageBody_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // The director's entry raised this, and decides when the page is ready; focusing it here would land in a page
        // still loading (#959).
        if (_focus.IsEntering) return;
        // Focus going back to where the user was in the page (#1408).
        if (Body.IsReturningFocus) return;
        // Shift+Tab from the toolbar: the page is already on its last link (see MessageBodyWebView).
        if (Body.IsEnteringFromEnd) return;
        if (!_webViewReady) return;
        try
        {
            // A page still loading is focused, only an earlier one is not.
            await ExecuteInMessageBodyAsync(MessageBodyFocus.FocusScriptFor(RenderToken(_messageBodyRenderVersion), waitForLoad: false));
        }
        catch (Exception ex)
        {
            LogService.Log("MessageWindow.MessageBody_GotKeyboardFocus", ex);
        }
    }

    // ── What is said ────────────────────────────────────────────────────────

    /// <summary>
    /// Says a command's outcome once, in the message when focus is there (see <see cref="MessageBodyAnnouncer"/>). While
    /// focus is on its way back to the message, as after a menu or the palette the command was chosen from, it waits for
    /// that.
    /// </summary>
    internal void SayWhereFocusIs(string text)
    {
        if (_focus.ReturningTo == Pane.Body) Dispatcher.InvokeAsync(Say, DispatcherPriority.Background);
        else Say();

        void Say()
        {
            var core = IsFocusInThePage && _webViewReady ? Body.CoreWebView2 : null;
            MessageBodyAnnouncer.SayAsync(
                    text,
                    AccessibilityHelper.WouldAnnounce(AnnouncementCategory.Result),
                    core is null ? null : core.ExecuteScriptAsync,
                    said => AccessibilityHelper.Announce(this, said, category: AnnouncementCategory.Result))
                .LogFaults("say command outcome");
        }
    }

    /// <summary>
    /// Renders the message again and then says a command's outcome. Said before, it would be in the page about to go, and
    /// be lost with it.
    /// </summary>
    private protected async Task RenderAgainAndSayAsync(MailMessageDetail detail, string text)
    {
        await RenderMessageAsync(detail, sameMessage: true);
        if (!_closedForGood) SayWhereFocusIs(text);
    }
}
