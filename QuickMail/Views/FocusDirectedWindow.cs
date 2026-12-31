using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.Resources;

namespace QuickMail.Views;

/// <summary>
/// A window that shows one message under header fields and a toolbar, with a <see cref="FocusDirector"/> of its own
/// (#1555): which pane has focus, how each is entered, menus and the palette, and leaving the window and coming back. The
/// page itself, and the browser it is in, are in <c>FocusDirectedWindow.Page.cs</c>.
///
/// <para>
/// A message window is one. The main window follows the same rules through code of its own in <c>MainWindow.Focus.cs</c>,
/// with the same names, so that it can move onto this class.
/// </para>
/// </summary>
public abstract partial class FocusDirectedWindow : Window, IFocusSurface, IParksMessageBodyFocus
{
    private protected readonly FocusDirector _focus;

    /// <param name="name">For the log.</param>
    private protected FocusDirectedWindow(string name) => _focus = new FocusDirector(name, this);

    // ── What the window is made of ──────────────────────────────────────────

    /// <summary>The control the message's page is in. Another takes its place when its browser ends.</summary>
    private protected abstract MessageBodyWebView Body { get; set; }
    private protected abstract Menu MenuBar { get; }
    private protected abstract ToolBar Buttons { get; }
    private protected abstract TextBox FirstField { get; }
    private protected abstract TextBox LastField { get; }
    private protected abstract ListBox Attachments { get; }
    private protected abstract ICommandRegistry Commands { get; }

    /// <summary>The message in the header fields and the page. Null while the first one loads, and when one did not load.</summary>
    private protected abstract MailMessageDetail? MessageOnShow { get; }

    /// <summary>The pane <paramref name="part"/> is the whole of, or <see cref="Pane.Nowhere"/>.</summary>
    private protected abstract Pane PaneMadeBy(DependencyObject part);

    /// <summary>
    /// Counts what the user does and follows where focus is. Called once the window's parts exist, and before it adds its
    /// own key handler, so that a key is counted before the command it runs asks for focus.
    /// </summary>
    private protected void WatchFocus()
    {
        // Input reaches InputManager before any element sees it.
        InputManager.Current.PreProcessInput += OnInputForFocus;
        InputManager.Current.LeaveMenuMode += OnLeftMenuMode;
        // Keys pressed in the page don't come through InputManager: the browser control raises them on itself.
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnKeyInTheMessageBody), handledEventsToo: true);
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler(OnClickForFocus), handledEventsToo: true);
        AddHandler(GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(TrackWhereFocusIs), handledEventsToo: true);
        // A click in the page from another pane: GotFocus comes while WPF still names the control being left, and WPF then
        // reports focus lost, to nothing. A turn later Windows can say whether the browser has it (#1469).
        AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            _lostFocus = e.NewFocus is null ? e.OldFocus : null;
            if (e.NewFocus is null) Dispatcher.InvokeAsync(NoteFocusLeftForTheMessageBody, DispatcherPriority.Send);
            else NoteFocusLeftForAContextMenu(e.OldFocus, e.NewFocus);
        }), handledEventsToo: true);
        FollowFocusIn(Body);
        Deactivated += OnDeactivated;
        Activated += OnActivated;
        // Its events can be used only on its own thread, and tests make windows on others.
        if (Application.Current is { } app && app.CheckAccess()) app.Deactivated += OnLeftProgram;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closedForGood = true;
        // These outlive the window, and would keep it alive.
        InputManager.Current.PreProcessInput -= OnInputForFocus;
        InputManager.Current.LeaveMenuMode -= OnLeftMenuMode;
        if (Application.Current is { } app && app.CheckAccess()) app.Deactivated -= OnLeftProgram;
        base.OnClosed(e);
    }

    private bool _closedForGood;

    // ── Where focus is ──────────────────────────────────────────────────────

    /// <summary>True while the page has focus. Tracked, as WPF names nothing then, as it does with focus nowhere (#672).</summary>
    private bool _messageBodyHasFocus;

    /// <summary>What had focus when it went to nothing. Null while something has it.</summary>
    private object? _lostFocus;

    private static bool IsFocusInAMenu =>
        Keyboard.FocusedElement is DependencyObject focused && MainWindow.IsInMenu(focused);

    /// <summary>
    /// A menu or a context menu, which borrow focus and leave the window's own alone: each is a focus scope. A message
    /// window's toolbar isn't one.
    /// </summary>
    private bool IsInABar(object? focused) =>
        focused is DependencyObject element && FocusManager.GetFocusScope(element) is { } scope && !ReferenceEquals(scope, this);

    Pane IFocusSurface.Where => FocusedPane;

    private protected Pane FocusedPane
    {
        get
        {
            if (IsFocusInAMenu) return Pane.Nowhere;
            // Before anything can be called nowhere: WPF reports nothing focused while the page has focus (#672).
            if (IsFocusInThePage) return Pane.Body;
            return IsVisible && Keyboard.FocusedElement is UIElement { IsVisible: false }
                ? Pane.Nowhere : PaneOf(Keyboard.FocusedElement);
        }
    }

    private bool IsFocusNowhere =>
        FocusedPane == Pane.Nowhere && Keyboard.FocusedElement is null or Window or UIElement { IsVisible: false };

    /// <summary>There is a message, and it can be shown. One that can't leaves an empty page, which is no place to be.</summary>
    private bool HasAPage => MessageOnShow is not null && !IsMessageNotShown;

    private protected bool IsMessageBodyFocused =>
        Body.IsKeyboardFocusWithin || (_messageBodyHasFocus && HasAPage);

    /// <summary>
    /// Whether focus is in the message's page. Windows can have given it back to the page while WPF still names the window
    /// itself.
    /// </summary>
    private protected bool IsFocusInThePage =>
        IsMessageBodyFocused
        || (HasAPage && Keyboard.FocusedElement is null or Window && HostedWindowFocus.IsWithin(Body));

    /// <summary>
    /// Where a key the page relayed was pressed: in the message, even when nothing here says it has focus. When a key
    /// before it has already taken focus to a pane, it goes on from there, as two F6 presses in a row do.
    /// </summary>
    private protected Pane PaneOfARelayedKey =>
        FocusedPane is Pane.Nowhere && MessageOnShow is not null ? Pane.Body : FocusedPane;

    /// <summary>The pane an element is in, whether or not it still has focus. Nowhere for one in a menu.</summary>
    private protected Pane PaneOf(object? element)
    {
        if (element is not DependencyObject inside || MainWindow.IsInMenu(inside)) return Pane.Nowhere;
        for (DependencyObject? current = inside; current is not null; current = ParentOf(current))
            if (PaneMadeBy(current) is var pane and not Pane.Nowhere) return pane;
        return Pane.Nowhere;

        static DependencyObject? ParentOf(DependencyObject element) =>
            LogicalTreeHelper.GetParent(element) ?? (element is Visual ? VisualTreeHelper.GetParent(element) : null);
    }

    bool IFocusSurface.IsAvailable(Pane pane) => IsPaneAvailable(pane);

    // The header fields can always take focus. Empty, they are where the user is when a message did not load.
    private bool IsPaneAvailable(Pane pane) => pane switch
    {
        Pane.Toolbar => FirstToolbarStop() is not null,
        Pane.Header  => true,
        Pane.Body    => HasAPage && _webViewReady,
        _            => false,
    };

    /// <summary>The first button that can take focus: Previous can't on the first message.</summary>
    private ButtonBase? FirstToolbarStop() =>
        Buttons.Items.OfType<ButtonBase>().FirstOrDefault(b => b is { IsVisible: true, IsEnabled: true, Focusable: true });

    // ── Going into a pane ───────────────────────────────────────────────────

    FocusEntry IFocusSurface.Enter(Pane pane, FocusRequest request)
    {
        if (pane == request.Target && request.At?.Invoke() == true) return FocusEntry.Landed;
        return pane switch
        {
            Pane.Toolbar => LandedIf(FirstToolbarStop()?.Focus() == true),
            Pane.Header  => LandedIf(FirstField.Focus()),
            Pane.Body    => EnterMessageBody(request),
            _            => FocusEntry.Refused,
        };

        static FocusEntry LandedIf(bool hasFocus) => hasFocus ? FocusEntry.Landed : FocusEntry.Refused;
    }

    /// <summary>
    /// Reports how an entry that took more than one turn ended. One that lost focus to something else, or to another
    /// window, has not failed: the user is somewhere, and a stand-in would take them away from it.
    /// </summary>
    /// <param name="reached">False when what was to be entered never came, though its pane has focus.</param>
    private void FinishEntry(FocusRequest entry, Pane pane, bool reached = true)
    {
        if (!_focus.IsStillEntering(entry)) return;
        var now = FocusedPane;
        if (now == pane && reached) _focus.EntryLanded(entry);
        else if (IsActive && (now == pane || (now == Pane.Nowhere && Keyboard.FocusedElement is null or Window)))
            _focus.EntryFailed(entry);
        else _focus.UserMoved();
    }

    /// <summary>For tests: true while focus is being brought into the open message.</summary>
    internal bool IsOpeningMessageBody => _focus.IsEntering;

    /// <summary>
    /// Asks to go to a pane. With focus still in a menu this is a key pressed there, not a command chosen from it, as a
    /// menu gives focus back before its command runs. The user has left the menu, and it closes as focus leaves it.
    /// </summary>
    /// <param name="at">For one place in the pane. See <see cref="FocusRequest.At"/>.</param>
    private protected void GoToPane(Pane pane, string reason, Func<bool>? at = null)
    {
        if (IsFocusInAMenu)
        {
            if (!IsPaneAvailable(pane) && !(pane == Pane.Body && _focus.IsMessageOnItsWay)) return;   // the menu stays open
            _menu = null;
            _paneBeforeBar = null;
            _focus.UserMoved();
        }
        _focus.Request(pane, FocusRequestKind.Move, reason, at: at);
    }

    /// <summary>
    /// F6 and Shift+F6. From a menu they go on from where the user was before it. They pass over a message that is on its
    /// way: waiting for it would leave focus where it was.
    /// </summary>
    /// <param name="pressedIn">Where the key was pressed, for one the page relays. Null for where focus is.</param>
    private protected void GoToNextPane(bool forward, Pane? pressedIn = null)
    {
        var from = pressedIn ?? (IsFocusInAMenu ? _paneBeforeBar ?? Pane.Nowhere : FocusedPane);
        GoToPane(FocusRing.Next(from, IsAStop, forward), forward ? "F6" : "Shift+F6");

        bool IsAStop(Pane pane) => IsPaneAvailable(pane) && !(pane == Pane.Body && _focus.IsMessageOnItsWay);
    }

    private bool HasAttachmentsToGoTo => Attachments.Visibility == Visibility.Visible && Attachments.Items.Count > 0;

    /// <summary>
    /// Alt+A (#350). The list selects its first attachment as focus arrives. With none, that is said and focus stays.
    /// </summary>
    private protected void FocusAttachmentList()
    {
        if (HasAttachmentsToGoTo) GoToPane(Pane.Header, "go to the attachments", at: () => ListRowFocus.FocusInto(Attachments));
        else SayWhereFocusIs(Strings.MainWindow_NoAttachments);
    }

    /// <summary>Shift+Tab out of the page: to the attachments, or to the last field when there are none.</summary>
    private protected void FocusLastHeaderField() => GoToPane(Pane.Header, "Shift+Tab to the last field",
        at: () => HasAttachmentsToGoTo ? ListRowFocus.FocusInto(Attachments) : LastField.Focus());

    // ── Following focus ─────────────────────────────────────────────────────

    private void TrackWhereFocusIs(object sender, KeyboardFocusChangedEventArgs e)
    {
        _lostFocus = null;
        // Before the flag below moves on: it says whether the page is where focus is coming from.
        var giveFocusBack = NoteMenus(e.OldFocus, e.NewFocus);
        _messageBodyHasFocus = MessageBodyFocusFlag.AfterWpfFocus(e.NewFocus, Body);
        _focus.FocusChanged(FocusedPane);
        // Last: giving the message focus comes back through here.
        giveFocusBack?.Invoke();
    }

    private void FollowFocusIn(MessageBodyWebView body)
    {
        body.GotFocus += MessageBody_GotFocus;
        body.GotKeyboardFocus += MessageBody_GotKeyboardFocus;
        body.EnteringFromStart = TabIntoTheMessage;
    }

    private void StopFollowingFocusIn(MessageBodyWebView body)
    {
        body.GotFocus -= MessageBody_GotFocus;
        body.GotKeyboardFocus -= MessageBody_GotKeyboardFocus;
        body.EnteringFromStart = null;
    }

    /// <summary>The control raises GotFocus on itself whenever its browser takes focus, however it got there (#1244).</summary>
    private void MessageBody_GotFocus(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Body)) return;
        var wpfFocused = Keyboard.FocusedElement;
        _messageBodyHasFocus = MessageBodyFocusFlag.AfterBrowserFocus(_messageBodyHasFocus, wpfFocused, Body);
        if (wpfFocused is null) NoteThePageTookFocus();
        OnBrowserTookFocus();
    }

    /// <summary>The browser has focus, by any route.</summary>
    private protected virtual void OnBrowserTookFocus() { }

    private void NoteFocusLeftForTheMessageBody()
    {
        if (Keyboard.FocusedElement is not null || MessageOnShow is null || !HostedWindowFocus.IsWithin(Body)) return;
        _messageBodyHasFocus = true;
        NoteThePageTookFocus();
    }

    /// <summary>
    /// The page has focus and WPF named nothing on the way: a click in it, or Tab while a message is on its way. The user went there, so a menu they came
    /// from has nothing to give back.
    /// </summary>
    private void NoteThePageTookFocus()
    {
        _lostFocus = null;
        _paneBeforeBar = null;
        if (_menu is { } menu)
        {
            _menu = null;
            _focus.UserMoved();
            _focus.OverlayClosed(menu);
        }
        _focus.FocusChanged(FocusedPane);
    }

    // ── Menus and the palette ───────────────────────────────────────────────

    /// <summary>Where the user was before the menu they are in. Null when they are in none.</summary>
    private Pane? _paneBeforeBar;

    /// <summary>The open menu, as reported to the director.</summary>
    private FocusRequest? _menu;

    /// <summary>
    /// Reports menus as focus goes in and out of them. A menu is told by its focus and not by its opening, so one that
    /// never opened needs no report, and any way in or out is covered.
    /// </summary>
    /// <returns>What to do once the rest of the window knows where focus is. It may move focus.</returns>
    private Action? NoteMenus(object? oldFocus, object? newFocus)
    {
        if (IsInABar(newFocus))
        {
            // From the old focus: by now nothing else says where the user was.
            var left = IsMessageBodyFocused ? Pane.Body : PaneOf(oldFocus);
            if (left is Pane.Nowhere) _paneBeforeBar ??= left;
            else _paneBeforeBar = left;
            // A menu gives focus back to the window's logical focus, which a click in the page does not move, so it can
            // still name a header field. With none, focus comes to the window, and goes on to the message from there.
            if (_paneBeforeBar == Pane.Body) FocusManager.SetFocusedElement(this, null);
            if (MainWindow.IsInMenu((DependencyObject)newFocus!))
                ReportMenuOpen(fromAnotherItem: oldFocus is null || (oldFocus is DependencyObject old && MainWindow.IsInMenu(old)));
            return null;
        }
        if (_menu is null && _paneBeforeBar is null) return null;
        // In another window by now: this comes again when they are back in this one.
        if (ReferenceEquals(newFocus, this) && !IsActive) return null;
        return LeaveMenu();
    }

    /// <summary>
    /// A context menu has a window of its own, and focus arriving in it is not reported here. Focus leaving for it is.
    /// </summary>
    private void NoteFocusLeftForAContextMenu(object oldFocus, object newFocus)
    {
        if (_menu is not null || newFocus is not DependencyObject item || FocusManager.GetFocusScope(item) is not System.Windows.Controls.ContextMenu) return;
        NoteMenus(oldFocus, newFocus);
        _focus.FocusChanged(FocusedPane);
    }

    private void ReportMenuOpen(bool fromAnotherItem)
    {
        if (_menu is not null && fromAnotherItem) return;
        // One that closed without giving focus to anything here is reported closed behind the new one.
        var before = _menu;
        _menu = _focus.OverlayOpened(_paneBeforeBar ?? Pane.Nowhere, "a menu");
        if (before is not null) _focus.OverlayClosed(before);
    }

    // At once, not queued: the command chosen runs after this, and has to find focus in the message.
    private Action? LeaveMenu()
    {
        _paneBeforeBar = null;
        return _menu is null ? null : ReportMenuClosed;
    }

    private void ReportMenuClosed()
    {
        if (_menu is not { } menu) return;
        _menu = null;
        _focus.OverlayClosed(menu);
        // A click can close a menu and go nowhere itself, or what had focus can have gone. Behind the click and the command.
        Dispatcher.InvokeAsync(() => RepairIfNowhere(menu.Target, "a menu has closed"), DispatcherPriority.Background);
    }

    /// <summary>For a menu that closed with no change of focus to tell by.</summary>
    private void CheckMenuHasClosed()
    {
        if (_menu is null || !IsActive || InputManager.Current.IsInMenuMode || IsInABar(Keyboard.FocusedElement)) return;
        LeaveMenu()?.Invoke();
    }

    private void OnLeftMenuMode(object? sender, EventArgs e)
    {
        NoteThatOneClosed();
        Dispatcher.InvokeAsync(CheckMenuHasClosed, DispatcherPriority.Input);
    }

    private bool _isPaletteOpen;

    /// <summary>
    /// Shows the palette over this window. Focus goes back to what had it, or to that one's pane, once the palette has
    /// closed and behind a chosen command, which can have put focus somewhere of its own.
    /// </summary>
    /// <param name="fromMessageBody">
    /// Opened from the page. The palette is then modeless: opened modally from there it crashed a screen reader (#676), and
    /// the way back waits for the palette's own <c>Closed</c>.
    /// </param>
    private protected void ShowPalette(CommandPaletteWindow palette, bool fromMessageBody)
    {
        var previous = Keyboard.FocusedElement as UIElement;
        var pane = PaneOf(previous);
        var overlay = fromMessageBody
            ? _focus.OverlayOpened(Pane.Body, "the palette")
            : _focus.OverlayOpened(pane == Pane.Nowhere ? Pane.Body : pane, "the palette",
                at: () => previous is { IsVisible: true } and not Window && previous.Focus());
        _isPaletteOpen = true;
        if (!fromMessageBody)
        {
            try { SafeModal.ShowDialog(palette); }
            finally { HasClosed(); }
            return;
        }

        // Queued at Input priority, behind a chosen command, which the palette queues before it closes.
        palette.Closed += (_, _) => Dispatcher.InvokeAsync(HasClosed, DispatcherPriority.Input);
        try { palette.ShowModeless(); }
        catch
        {
            _isPaletteOpen = false;
            _focus.Cancel(overlay);
            throw;
        }

        void HasClosed()
        {
            _isPaletteOpen = false;
            _focus.OverlayClosed(overlay);
            NoteThatOneClosed();
        }
    }

    private TaskCompletionSource? _oneClosed;

    private void NoteThatOneClosed()
    {
        var waiting = _oneClosed;
        _oneClosed = null;
        waiting?.TrySetResult();
    }

    /// <summary>
    /// Waits until no menu or palette is open, and the command chosen from it, or of a key already pressed, has started.
    /// The window keeps the message it had until then, so the command acts on that one and not on one that came meanwhile.
    /// </summary>
    private protected async Task MenusHaveClosedAsync()
    {
        while (true)
        {
            // Behind the command, which can be queued with no menu open any more: a menu queues its own at Render, and the
            // palette, and a key pressed in the page, at Input.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (!InputManager.Current.IsInMenuMode && !_isPaletteOpen) return;
            _oneClosed ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await _oneClosed.Task;
        }
    }

    // ── Alt from inside the message ─────────────────────────────────────────

    /// <summary>
    /// Alt pressed while the page has focus reaches Windows, not WPF, and came back as the system menu. Answer it with the
    /// menu bar instead. Alt+Space still opens the system menu.
    /// </summary>
    private IntPtr OnWmKeyMenu(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!MenuBarAccess.IsKeyboardMenuKey(msg, wParam, lParam, out var letter)) return IntPtr.Zero;
        var answer = MenuBarAccess.Answer(letter, inTheMenus: MenuBar.IsKeyboardFocusWithin, inThePage: IsFocusInThePage,
                                          isFocusNowhere: Keyboard.FocusedElement is null);
        handled = answer != MenuBarAccess.MenuKeyAnswer.LeaveToWindows;
        if (answer != MenuBarAccess.MenuKeyAnswer.OpenMenuBar) return IntPtr.Zero;

        Dispatcher.InvokeAsync(() =>
        {
            if (letter == '\0') MenuBarAccess.EnterMenuMode(MenuBar);
            else MenuBarAccess.OpenByAccessKey(MenuBar, letter);
        }, DispatcherPriority.Input);
        return IntPtr.Zero;
    }

    /// <summary>Alt+letter pressed in the message body: that gesture's command, else that menu.</summary>
    private protected void OnAltKeyFromBody(char letter)
    {
        if (TryReadKey(letter, out var key) && Commands.FindByGesture(key, ModifierKeys.Alt) is { } command) command.Execute();
        else MenuBarAccess.OpenByAccessKey(MenuBar, letter);
    }

    private static bool TryReadKey(char character, out Key key) =>
        Enum.TryParse(char.IsDigit(character) ? "D" + character : character.ToString().ToUpperInvariant(), out key);

    // ── Leaving the window, and coming back ─────────────────────────────────

    /// <summary>The pane the user was in when they last left the window. Null until they first do.</summary>
    private Pane? _left;

    private enum ActivatedBy { NoClick, ClickInThePage, ClickElsewhere }

    /// <summary>What last activated the window. A click on its title bar is none in its content.</summary>
    private ActivatedBy _activatedBy;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is not HwndSource source) return;
        source.AddHook(NoteHowItWasActivated);
        source.AddHook(OnWmKeyMenu);
    }

    // Windows sends this before Activated is raised.
    private IntPtr NoteHowItWasActivated(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == ActivatingClick.ActivateMessage)
            _activatedBy = !ActivatingClick.IsInContent(hwnd, wParam) ? ActivatedBy.NoClick
                : ActivatingClick.IsInAHostedWindow(hwnd) ? ActivatedBy.ClickInThePage : ActivatedBy.ClickElsewhere;
        return IntPtr.Zero;
    }

    /// <summary>
    /// Another window is active. One of QuickMail's own is not a way out: a message still loading takes focus when the user
    /// is back. Only <see cref="OnLeftProgram"/> ends that.
    /// </summary>
    private void OnDeactivated(object? sender, EventArgs e)
    {
        var pane = FocusedPane;
        // Focus still on its way back is where the user was. Minimizing and a dialog opening take focus away before this,
        // and what had it then says where it was.
        if (pane == Pane.Nowhere) pane = PaneOf(_lostFocus);
        _left = _focus.ReturningTo
                ?? (pane == Pane.Nowhere ? _paneBeforeBar ?? PaneOf(FocusManager.GetFocusedElement(this)) : pane);
        // With focus nowhere while a message loads, the user is waiting for the message, and gets it when they are back.
        if (_left == Pane.Nowhere && (_focus.IsMessageOnItsWay || _focus.IsGoingTo(Pane.Body))) _left = Pane.Body;
        LogService.Debug($"[FOCUS] Message window deactivated, left {_left}");
        _focus.WindowDeactivated();
    }

    /// <summary>The user went to another program. The application raises it for any of its windows.</summary>
    internal void OnLeftProgram(object? sender, EventArgs e) => _focus.LeftProgram();

    /// <summary>
    /// The window is active again, from another program, another window of QuickMail's, or a dialog. WPF puts focus back
    /// on most controls by itself. A page has to report its focus again to be read (#1408).
    /// </summary>
    private void OnActivated(object? sender, EventArgs e)
    {
        SayWhatWaitedForTheUser();
        var by = _activatedBy;
        LogService.Debug($"[FOCUS] Message window activated, left {_left}, by: {by}");
        if (by != ActivatedBy.NoClick) _focus.UserMoved();
        else if (_left is { } left and not Pane.Nowhere)
            _focus.Request(left, FocusRequestKind.Return, "the window is active again", FocusWait.Activation);
        // On a later turn, when WPF has put focus back and a click has been counted.
        Dispatcher.InvokeAsync(() => ComeBack(by), DispatcherPriority.Input);
    }

    private void ComeBack(ActivatedBy by)
    {
        // Active for a moment only, while one window handed over to another (#333).
        if (!IsActive) return;
        CheckMenuHasClosed();
        // A click that landed on nothing. Windows can have given focus back to the page, which has yet to report it.
        if (by == ActivatedBy.ClickElsewhere && FocusedPane is Pane.Nowhere or Pane.Body && _left is { } left and not Pane.Nowhere)
            _focus.Request(left, FocusRequestKind.Return, "a click that landed on nothing", FocusWait.Activation);
        _focus.WindowActivated();
        if (_left is { } place) RepairIfNowhere(place, "nothing has focus in the window that is active again");
        // A message still to come has the last word, so nothing is entered until then. WPF drops a key pressed with nothing
        // focused, so the window itself has focus meanwhile.
        if (Keyboard.FocusedElement is null && IsFocusNowhere) Keyboard.Focus(this);
    }

    private void RepairIfNowhere(Pane pane, string reason)
    {
        if (IsActive && IsFocusNowhere) _focus.Request(pane, FocusRequestKind.Repair, reason);
    }

    /// <summary>
    /// Before a modal dialog: if focus is in the page, parks it on the last header field and returns how to put it back.
    /// See <see cref="SafeModal"/> for why.
    /// </summary>
    Action? IParksMessageBodyFocus.MoveFocusOutOfMessageBody()
    {
        if (!IsFocusInThePage) return null;
        LastField.Focus();
        // Asked for now, so that the user is still known to be in the message if they leave before the dialog closes.
        _focus.Request(Pane.Body, FocusRequestKind.Return, "a dialog has closed", FocusWait.Activation);
        return _focus.WindowActivated;
    }

    // ── The user's own moves ────────────────────────────────────────────────

    private void OnInputForFocus(object sender, PreProcessInputEventArgs e)
    {
        var input = e.StagingItem.Input;
        if (input.RoutedEvent == Keyboard.PreviewKeyDownEvent && input is KeyEventArgs key
            && IsAMove(key) && IsFromThisWindow(key.InputSource)) _focus.UserPressedKey();
    }

    // Clicks on menu items come here too, through the logical tree. They choose a command, and what the menu gives
    // focus back to still stands.
    private void OnClickForFocus(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject clicked && !MainWindow.IsInMenu(clicked)) _focus.UserMoved();
    }

    private void OnKeyInTheMessageBody(object sender, KeyEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, Body) && IsAMove(e)) _focus.UserPressedKey();
    }

    private bool IsAMove(KeyEventArgs e) =>
        IsAMove(e.Key == Key.System ? e.SystemKey : e.Key, e.KeyboardDevice.Modifiers);

    /// <summary>The same for Alt and a character pressed in the page, which it passes on.</summary>
    private protected bool IsAMoveWithAlt(char character) =>
        !TryReadKey(character, out var key) || IsAMove(key, ModifierKeys.Alt);

    private bool IsAMove(Key key, ModifierKeys modifiers) =>
        CountsAsMove(key, modifiers, Commands, MenuBar);

    /// <summary>
    /// <see cref="FocusIntent.CountsAsMove"/>, but not for Alt and a letter that opens a menu, as Alt and then the letter
    /// does. Closing the menu goes back to where the user was.
    /// </summary>
    internal static bool CountsAsMove(Key key, ModifierKeys modifiers, ICommandRegistry commands, Menu menuBar)
    {
        if (!FocusIntent.CountsAsMove(key)) return false;
        if (modifiers != ModifierKeys.Alt || key is < Key.A or > Key.Z) return true;
        // A command on that key runs instead of the menu.
        return commands.FindByGesture(key, modifiers) is not null
               || MenuBarAccess.FindByAccessKey(menuBar, (char)('A' + (key - Key.A))) is null;
    }

    // An open menu's own window is not this one.
    private bool IsFromThisWindow(PresentationSource? source) =>
        source?.RootVisual is DependencyObject root && ReferenceEquals(GetWindow(root), this);
}
