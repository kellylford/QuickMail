using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// PROTOTYPE (#1175, #1353): the one owner of every late focus move in a window that hosts a message
/// body. Not yet the design QuickMail ships; built for trying with JAWS and NVDA.
///
/// <para>
/// Three jobs, each of which used to be done in several places that did not agree:
/// </para>
/// <list type="bullet">
/// <item><b>The user's intent.</b> A <see cref="FocusIntent"/> counts the user's own moves: a key or mouse
/// press in this window, a key relayed out of the message body, the window being activated or
/// deactivated. A focus move that is queued, or waits for something slow, takes a ticket when it is
/// asked for (<see cref="Capture"/>) and runs only if the count has not moved on (<see cref="Post"/>,
/// <see cref="IsCurrent"/>). So opening a message and pressing Ctrl+0 and Ctrl+3 before the page has
/// loaded leaves the user in the list.</item>
/// <item><b>Back into the body when the window is active again.</b> When the window is deactivated with
/// the body focused (a reply or Edit as New opened from it, a trip to another program), activation
/// puts focus back by moving it out of the body and in again (<see cref="ReenterBody"/>), the same
/// steps SafeModal takes around a dialog (#1123), which screen readers were measured to follow. WPF's
/// own restore gives the browser's window focus back without the page reporting a focus change, and
/// screen readers stayed silent or read "blank" (#1175).</item>
/// <item><b>Waiting for the page's accessibility tree.</b> Before focus first goes into a newly
/// opened message, <see cref="WaitForAccessibleDocumentAsync"/> waits, up to a deadline, until the
/// page's UI Automation document holds the message's first text (#1353), so a screen reader that
/// starts reading at the focus change finds something to read.</item>
/// </list>
///
/// <para>Used on the UI thread only, except the accessibility probe, which runs on a pool thread.</para>
/// </summary>
internal sealed class BodyFocusCoordinator
{
    /// <summary>How long focus waits, once the page is ready, for its accessibility tree.</summary>
    public static readonly TimeSpan AccessibleDocumentDeadline = TimeSpan.FromMilliseconds(2500);

    /// <summary>The pause between looks at the accessibility tree.</summary>
    public static readonly TimeSpan AccessibleDocumentPoll = TimeSpan.FromMilliseconds(100);

    private readonly Window _window;
    private readonly MessageBodyWebView _body;
    private readonly string _name;
    private readonly FocusIntent _intent = new();
    private readonly Func<bool> _bodyHasFocus;
    private readonly Func<string?> _messageKey;
    private readonly Func<Action?> _park;
    private readonly Action _enterBody;
    private readonly Func<bool> _standAside;
    private readonly bool _ownsActivation;
    private bool _activatedOnce;
    private bool _bodyHadFocus;
    private string? _messageAtDeactivation;
    private bool _attached;

    /// <param name="window">The window whose focus this coordinates.</param>
    /// <param name="body">Its message body.</param>
    /// <param name="name">For the log.</param>
    /// <param name="bodyHasFocus">True while the message body holds keyboard focus (WPF reports nothing focused then, #672).</param>
    /// <param name="messageKey">The message on show in the body, or null when none is.</param>
    /// <param name="park">Moves focus out of the body and returns how to put it back (the window's SafeModal parking).</param>
    /// <param name="enterBody">Puts focus into the body the way Tab does (the window's FocusMessageBodyHost); used when focus is not in the body to park.</param>
    /// <param name="standAside">True while something else is putting focus back itself (the palette, a menu entered from the body).</param>
    /// <param name="ownsActivation">Whether this handles Activated and Deactivated itself; the main window calls <see cref="NoteActivated"/> and <see cref="NoteDeactivated"/> from its own handlers.</param>
    public BodyFocusCoordinator(Window window, MessageBodyWebView body, string name, Func<bool> bodyHasFocus,
        Func<string?> messageKey, Func<Action?> park, Action enterBody, Func<bool> standAside, bool ownsActivation)
    {
        _window = window;
        _body = body;
        _name = name;
        _bodyHasFocus = bodyHasFocus;
        _messageKey = messageKey;
        _park = park;
        _enterBody = enterBody;
        _standAside = standAside;
        _ownsActivation = ownsActivation;

        // Input reaches InputManager before any element sees it, so a key bumps the count before the
        // command it runs asks for a ticket, whatever order the window's own handlers were added in.
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        // Keys pressed inside the WebView2 reach WPF from the browser's AcceleratorKeyPressed, raised
        // on the control; count them here as well, handled ones too. If one also passes through
        // InputManager it is counted twice, which does no harm.
        _window.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnWindowPreviewKeyDown), true);
        if (_ownsActivation)
        {
            _window.Activated += OnActivated;
            _window.Deactivated += OnDeactivated;
        }
        _window.Closed += OnClosed;
        _attached = true;
    }

    /// <summary>The user's moves so far, for the log.</summary>
    public int Intent => _intent.Value;

    /// <summary>A ticket for a focus move asked for now.</summary>
    public FocusTicket Capture() => _intent.Capture();

    /// <summary>
    /// True while the user has not moved since <paramref name="ticket"/> was taken, or has pressed keys
    /// but focus is still nowhere (<see cref="FocusIntent.StillWanted"/>).
    /// </summary>
    public bool IsCurrent(FocusTicket ticket) =>
        FocusIntent.StillWanted(_intent.IsCurrent(ticket), _window.IsActive, Keyboard.FocusedElement, _window,
            BodyHasFocus());

    /// <summary>
    /// True while focus is in the message body or nowhere (the window, or nothing). The open loop's
    /// last step checks it, so a Tab out of the body during the loop's retries, which the page does
    /// not report as a key, is not pulled back.
    /// </summary>
    public bool BodyOrNowhere()
    {
        if (BodyHasFocus()) return true;
        var focused = Keyboard.FocusedElement;
        return focused is null || ReferenceEquals(focused, _window) || ReferenceEquals(focused, _body);
    }

    private bool BodyHasFocus() => _bodyHasFocus() || HostedWindowFocus.IsWithin(_body);

    /// <summary>Records a user move that did not come through this window's input (a key relayed by the page, say).</summary>
    public void Bump(string why)
    {
        _intent.Bump();
        LogService.Debug($"[FOCUS] {_name}: intent {_intent.Value} ({why})");
    }

    /// <summary>
    /// Queues <paramref name="move"/> at <paramref name="priority"/>. It runs only if the user has not
    /// moved since now and this window is still the active one.
    /// </summary>
    public void Post(string why, Action move, DispatcherPriority priority = DispatcherPriority.Input)
    {
        var ticket = Capture();
        _window.Dispatcher.InvokeAsync(() =>
        {
            if (!_intent.IsCurrent(ticket))
            {
                LogService.Debug($"[FOCUS] {_name}: skipped '{why}': the user moved (intent {ticket.Value} -> {_intent.Value})");
                return;
            }
            if (!_window.IsActive)
            {
                LogService.Debug($"[FOCUS] {_name}: skipped '{why}': the window is not active");
                return;
            }
            try { move(); }
            catch (Exception ex) { LogService.Log($"{_name}: {why}", ex); }
        }, priority);
    }

    /// <summary>
    /// Moves focus out of the message body and back in, the way SafeModal does around a dialog. A focus
    /// change the page reports, so a screen reader follows it; WPF's restore of the browser's window
    /// does not report one. When focus is not in the body (WPF left it on the window, or on nothing),
    /// there is nothing to park, and focus goes straight into the body the way Tab does.
    /// </summary>
    public bool ReenterBody(string why)
    {
        Action? restore;
        try { restore = _park(); }
        catch (Exception ex) { LogService.Log($"{_name}: could not move focus out of the message body ({why})", ex); return false; }
        if (restore is null)
        {
            LogService.Debug($"[FOCUS] {_name}: re-enter '{why}': the body does not hold focus; entering it");
            restore = _enterBody;
        }
        try { restore(); }
        catch (Exception ex) { LogService.Log($"{_name}: could not return focus to the message body ({why})", ex); return false; }
        LogService.Debug($"[FOCUS] {_name}: re-entered the body ({why})");
        return true;
    }

    /// <summary>For a window that handles its own Activated: the bookkeeping, and whether this was a user activation.</summary>
    public bool NoteActivated()
    {
        if (!_activatedOnce)
        {
            // The window's first activation is its opening, not the user going somewhere.
            _activatedOnce = true;
            return false;
        }
        Bump("activated");
        return true;
    }

    /// <summary>For a window that handles its own Deactivated: what is needed to come back.</summary>
    public void NoteDeactivated()
    {
        // Before the first activation the window is still opening (the main window taking activation
        // back, the browser starting); that is not the user going anywhere, and counting it would
        // cancel the first message's focus (#1353).
        if (!_activatedOnce) return;
        _bodyHadFocus = _bodyHasFocus() || HostedWindowFocus.IsWithin(_body);
        _messageAtDeactivation = _messageKey();
        Bump($"deactivated, body focused {_bodyHadFocus}");
    }

    private void OnDeactivated(object? sender, EventArgs e) => NoteDeactivated();

    private void OnActivated(object? sender, EventArgs e)
    {
        if (!NoteActivated()) return;
        if (!_bodyHadFocus) return;
        if (_standAside())
        {
            LogService.Debug($"[FOCUS] {_name}: activation left to the palette or menu");
            return;
        }
        var message = _messageAtDeactivation;
        // Queued, so WPF's own restore has run when this looks.
        Post("activation: back into the message", () =>
        {
            if (message is null || _messageKey() != message)
            {
                LogService.Debug($"[FOCUS] {_name}: activation: another message is on show");
                return;
            }
            var focused = Keyboard.FocusedElement;
            if (!ActivationFocusPolicy.ShouldReenterBody(focused, _window, _body))
            {
                LogService.Debug($"[FOCUS] {_name}: activation: focus is on {focused?.GetType().Name}, left there");
                return;
            }
            ReenterBody("activation");
        });
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        var input = e.StagingItem.Input;
        if (input.RoutedEvent == Keyboard.PreviewKeyDownEvent && input is KeyEventArgs key)
        {
            var k = key.Key == Key.System ? key.SystemKey : key.Key;
            if (FocusIntent.CountsAsMove(k) && IsThisWindow(key.InputSource)) Bump($"key {k}");
        }
        else if (input.RoutedEvent == Mouse.PreviewMouseDownEvent && input is MouseButtonEventArgs mouse
                 && IsThisWindow(mouse.MouseDevice.ActiveSource))
        {
            Bump("mouse");
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, _body)) return;
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (FocusIntent.CountsAsMove(k)) Bump($"key {k} in the body");
    }

    private bool IsThisWindow(PresentationSource? source) =>
        source?.RootVisual is DependencyObject root && ReferenceEquals(Window.GetWindow(root), _window);

    private void OnClosed(object? sender, EventArgs e) => Detach();

    /// <summary>Unhooks from InputManager, which lives as long as the thread and would keep the window alive.</summary>
    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        InputManager.Current.PreProcessInput -= OnPreProcessInput;
        _window.RemoveHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnWindowPreviewKeyDown));
        if (_ownsActivation)
        {
            _window.Activated -= OnActivated;
            _window.Deactivated -= OnDeactivated;
        }
        _window.Closed -= OnClosed;
    }

    /// <summary>
    /// Waits until the page's UI Automation document holds the start of its text, or the deadline
    /// passes, or <paramref name="stillWanted"/> turns false (#1353). Does nothing when no UI Automation
    /// client is listening, since then no screen reader will read the page and asking would only make
    /// the browser build a tree nobody uses. Logs how long it took, which is the measurement this
    /// prototype exists to make.
    /// </summary>
    /// <param name="firstText">Runs a script in the page that returns the start of its text, as JSON.</param>
    public async Task WaitForAccessibleDocumentAsync(Func<Task<string?>> firstText, Func<bool> stillWanted, string where)
    {
        if (!System.Windows.Automation.Provider.AutomationInteropProvider.ClientsAreListening) return;
        var host = _body.Handle;
        if (host == IntPtr.Zero) return;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        string snippet;
        try { snippet = AccessibleDocumentProbe.ParseSnippet(await firstText()); }
        catch (Exception ex) { LogService.Debug($"[FOCUS] {where}: could not read the page's text: {ex.Message}"); return; }

        var looks = 0;
        while (clock.Elapsed < AccessibleDocumentDeadline && stillWanted())
        {
            looks++;
            var probe = Task.Run(() => AccessibleDocumentProbe.Look(host, snippet));
            var left = AccessibleDocumentDeadline - clock.Elapsed;
            var finished = await Task.WhenAny(probe, Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero));
            if (finished != probe)
                break;
            var state = await probe;
            if (state == AccessibleDocumentState.Ready)
            {
                LogService.Log($"[FOCUS] {where}: accessible document ready after {clock.ElapsedMilliseconds} ms ({looks} looks)");
                return;
            }
            if (looks == 1 || looks % 5 == 0)
                LogService.Debug($"[FOCUS] {where}: accessible document {state} at {clock.ElapsedMilliseconds} ms");
            await Task.Delay(AccessibleDocumentPoll);
        }
        LogService.Log($"[FOCUS] {where}: accessible document not ready after {clock.ElapsedMilliseconds} ms ({looks} looks); focusing anyway");
    }
}
