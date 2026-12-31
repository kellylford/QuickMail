using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Resources;

namespace QuickMail.Views;

// The main window as its FocusDirector sees it (#1555): which pane has focus, which can take it, and how each is
// entered. The keys that go to a pane ask the director, and only it calls Enter.
public partial class MainWindow : IFocusSurface
{
    private readonly FocusDirector _focus;

    // ── Where focus is ──────────────────────────────────────────────────────

    /// <summary>
    /// Whether a menu has focus, the menu bar or a context menu. The only place this window tells that apart from
    /// nothing having focus. The command palette is a window of its own, so this one is not active while it is open.
    /// </summary>
    private static bool IsFocusInAMenu =>
        Keyboard.FocusedElement is DependencyObject focused && IsInMenu(focused);

    Pane IFocusSurface.Where => FocusedPane;

    private Pane FocusedPane
    {
        get
        {
            if (IsFocusInAMenu) return Pane.Nowhere;
            // Before anything can be called nowhere: WPF reports nothing focused while the page has focus (#672).
            if (IsFocusInThePage) return Pane.Body;
            // A message in a tab covers the list, and WPF takes focus from the hidden row a moment later.
            // With the window itself hidden, in the notification area, everything in it is.
            return IsVisible && Keyboard.FocusedElement is UIElement { IsVisible: false }
                ? Pane.Nowhere : PaneOf(Keyboard.FocusedElement);
        }
    }

    /// <summary>
    /// Focus is on nothing the user can use: not in a pane, a menu, or a control outside the panes, as the tutorial's are.
    /// </summary>
    private bool IsFocusNowhere =>
        FocusedPane == Pane.Nowhere && Keyboard.FocusedElement is null or Window or UIElement { IsVisible: false };

    /// <summary>
    /// Whether focus is in the message's page. Windows can have given it back to the page while WPF still names the window
    /// itself.
    /// </summary>
    private bool IsFocusInThePage =>
        IsMessageBodyFocused
        || (_vm.IsMessageOpen && Keyboard.FocusedElement is null or Window && HostedWindowFocus.IsWithin(MessageBody));

    /// <summary>
    /// Where a key the page relayed was pressed: in the message, even when nothing here says it has focus. When a key
    /// before it has already taken focus to a pane, it goes on from there, as two F6 presses in a row do.
    /// </summary>
    private Pane PaneOfARelayedKey => FocusedPane is Pane.Nowhere && _vm.IsMessageOpen ? Pane.Body : FocusedPane;

    /// <summary>
    /// The pane an element is in, whether or not it still has focus. Nowhere for one in a menu, whatever the menu was
    /// opened from.
    /// </summary>
    private Pane PaneOf(object? element)
    {
        if (element is not DependencyObject inside || IsInMenu(inside)) return Pane.Nowhere;
        // From the inside out, so the search bar is found before the list area it is in.
        for (DependencyObject? current = inside; current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, MessageBody)) return Pane.Body;
            if (ReferenceEquals(current, MainToolbar)) return Pane.Toolbar;
            if (ReferenceEquals(current, AccountList)) return Pane.Accounts;
            if (ReferenceEquals(current, FolderList)) return Pane.Folders;
            if (ReferenceEquals(current, SearchBar)) return Pane.Search;
            if (ReferenceEquals(current, MessageListArea)) return Pane.List;
            if (ReferenceEquals(current, TabStrip)) return Pane.TabStrip;
            if (ReferenceEquals(current, MessageHeader)) return Pane.Header;
            if (ReferenceEquals(current, MainStatusBar)) return Pane.StatusBar;
        }
        return Pane.Nowhere;
    }

    bool IFocusSurface.IsAvailable(Pane pane) => IsPaneAvailable(pane);

    private bool IsPaneAvailable(Pane pane) => new MainWindowPanes(
        ToolbarReady: FirstToolbarStop() is not null,
        ListShown: _vm.IsMessageListAreaVisible,
        SearchActive: _vm.IsSearchActive,
        TabStripShown: _vm.ShowTabStrip,
        MessageOpen: _vm.IsMessageOpen,
        BodyReady: _webViewReady && !IsOpenMessageNotShown).IsAvailable(pane);

    /// <summary>As well as the panes there are, a message that is on its way: going to it waits for that.</summary>
    private bool CanGoTo(Pane pane) => IsPaneAvailable(pane) || (pane == Pane.Body && _focus.IsMessageOnItsWay);

    private ButtonBase? FirstToolbarStop() =>
        MainToolbar.Items.OfType<ButtonBase>().FirstOrDefault(b => b is { IsVisible: true, IsEnabled: true, Focusable: true });

    // ── Going into a pane ───────────────────────────────────────────────────

    FocusEntry IFocusSurface.Enter(Pane pane, FocusRequest request)
    {
        if (pane == request.Target && request.At?.Invoke() == true) return FocusEntry.Landed;
        switch (pane)
        {
            case Pane.Toolbar:
                FirstToolbarStop()?.Focus();
                return LandedIf(MainToolbar.IsKeyboardFocusWithin);
            case Pane.Accounts:
                ListRowFocus.FocusSelectedRow(AccountList);
                return LandedIf(AccountList.IsKeyboardFocusWithin);
            case Pane.Folders:
                return EnterFolderTree(request);
            case Pane.Search:
                return LandedIf(SearchBox.Focus());
            case Pane.List:
                return EnterMessageListArea(request);
            case Pane.TabStrip:
                FocusTabStrip();
                return LandedIf(TabStrip.IsKeyboardFocusWithin);
            case Pane.Header:
                return LandedIf(SubjectField.Focus());
            case Pane.Body:
                return EnterMessageBody(request);
            case Pane.StatusBar:
                FocusStatusBarRegion(1);
                return LandedIf(MainStatusBar.IsKeyboardFocusWithin);
            default:
                return FocusEntry.Refused;
        }
    }

    private static FocusEntry LandedIf(bool hasFocus) => hasFocus ? FocusEntry.Landed : FocusEntry.Refused;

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

    private FocusEntry EnterFolderTree(FocusRequest entry)
    {
        FolderList.Focus();
        if (!FolderList.IsKeyboardFocusWithin) return FocusEntry.Refused;
        Dispatcher.InvokeAsync(() =>
        {
            // Another pane's key, pressed right after this one, has the last word. Focus() in a window that has been left
            // would bring it back to the front.
            if (!_focus.IsStillEntering(entry)) return;
            if (IsActive) FocusFolderRow();
            FinishEntry(entry, Pane.Folders);
        }, DispatcherPriority.Input);
        return FocusEntry.Arriving;
    }

    private void FocusFolderRow()
    {
        if (FolderList.SelectedItem is FolderTreeNode selected && SelectTreeViewNode(FolderList, selected)) return;
        if (FolderList.ItemContainerGenerator.ContainerFromIndex(0) is System.Windows.Controls.TreeViewItem first)
        {
            first.IsSelected = true;
            first.Focus();
            return;
        }
        FolderList.Focus();
    }

    /// <summary>
    /// A page focus has not been in is entered from its start, whoever asked, and so is one gone to with F6, or with Ctrl+4 from elsewhere. A
    /// Return goes back to where the user was in the page, and has landed when the page says its script is done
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
        MessageBody.ReturnFocus(MessageBodyFocus.EntryToken(entry.Id, entry.Attempt), () => FinishReturnToThePage(null));
        return FocusEntry.Arriving;
    }

    /// <summary>
    /// Tab, from the header fields or the attachments. It goes back to where the user was in the page, which reports its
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
                MessageBody.Focus();
                Keyboard.Focus(MessageBody);
            }
            await Dispatcher.Yield(DispatcherPriority.Input);
            if (GoesOn()) await FirstEntry.WaitForTheBrowserAsync(MessageBody);
            // Stops quietly if the user moves focus elsewhere while the page arrives.
            var result = await MessageBodyFocus.FocusUntilReadyAsync(Dispatcher, GoesOn,
                () =>
                {
                    if (sendFocusIn && GoesOn()) FocusMessageBodyHost();   // queued, so a key can come first
                    sendFocusIn = true;
                },
                ExecuteInMessageBodyAsync, RenderToken(renderVersion), "Reading pane");
            reached = result != FocusScriptResult.Stale;   // the page on show was never this one
            await Dispatcher.InvokeAsync(() =>
            {
                // Not into another message's page. From the first text to the whole message, which Ctrl+A needs.
                if (GoesOn() && MessageOpenFocusPolicy.ShouldFinish(result, MessageBodyHoldsFocus)) FocusMessageBodyHost();
            }, DispatcherPriority.Input);
        }
        catch (Exception ex)
        {
            LogService.Log("EnterThePageFromItsStart", ex);
        }
        finally { FinishEntry(entry, Pane.Body, reached); }

        bool GoesOn() => IsActive && _focus.IsStillEntering(entry) && renderVersion == _messageBodyRenderVersion
                         && _vm.IsMessageOpen && MessageBodyHoldsFocus;
    }

    /// <summary>For tests: true while focus is being brought into the open message.</summary>
    internal bool IsOpeningMessageBody => _focus.IsEntering;

    /// <summary>For tests: told what became of each request.</summary>
    internal Action<FocusRequest, FocusOutcome>? FocusRequestFinished
    {
        get => _focus.Finished;
        set => _focus.Finished = value;
    }

    // ── Opening a message ───────────────────────────────────────────────────

    /// <summary>
    /// Opens a message in the reading pane. Focus is asked for now, not once the message has loaded, so whatever the user
    /// does meanwhile has the last word.
    /// </summary>
    private async Task OpenInReadingPaneAsync(MailMessageSummary summary)
    {
        // The load closes the message on show as it starts, which ends every request for it. So it goes first.
        var load = _vm.SelectMessageCommand.ExecuteAsync(summary);
        var loadVersion = _vm.MessageLoadVersion;
        var open = _focus.Request(Pane.Body, FocusRequestKind.Move, "open a message", FocusWait.Render);
        var shown = false;
        try
        {
            await load;
            // A message opened while this one loaded shows itself, and it can be the same one.
            if (loadVersion == _vm.MessageLoadVersion && ReferenceEquals(_vm.OpenMessage, summary)
                && _vm.IsMessageOpen && _vm.MessageDetail is { } detail)
                shown = await RenderMessageAsync(detail, sameMessage: false, afterReady: SayMessageLoadedIfNotGoingToIt);
        }
        finally
        {
            if (!shown) _focus.Cancel(open);
        }
    }

    /// <summary>Shows a message that is open but has no page, and goes to it.</summary>
    private async Task ShowOpenMessageAsync(MailMessageDetail detail)
    {
        var open = _focus.Request(Pane.Body, FocusRequestKind.Move, "go to a message with no page", FocusWait.Render);
        var shown = false;
        try { shown = await RenderMessageAsync(detail, sameMessage: false, afterReady: SayMessageLoadedIfNotGoingToIt); }
        finally
        {
            if (!shown) _focus.Cancel(open);
        }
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

    /// <summary>The message whose page could not be shown, which has been said. Going to it tries again.</summary>
    private MailMessageDetail? _notShown;

    private bool IsOpenMessageNotShown => _notShown is not null && ReferenceEquals(_notShown, _vm.MessageDetail);

    /// <summary>For tests: runs once a page's browser is ready, before the page is built.</summary>
    internal Func<Task>? MessagePageStarting { get; set; }

    /// <summary>
    /// Shows a message in the reading pane, and reports its page to the director, which decides whether focus goes into it.
    /// </summary>
    /// <param name="sameMessage">The message on show is rendered again, for a change of theme or its pictures.</param>
    /// <param name="afterReady">Called when the page has loaded and the director has begun going into it, if it will.</param>
    /// <returns>False when nothing was rendered, as there is no browser. True also when a later page took over.</returns>
    private async Task<bool> RenderMessageAsync(MailMessageDetail detail, bool sameMessage, Action? afterReady = null)
    {
        ReleaseLinkMenuClaim();
        // It could not be shown, and that has been said. A change of theme is no reason to try again.
        if (sameMessage && ReferenceEquals(_notShown, detail)) return false;

        _notShown = null;
        var renderVersion = Interlocked.Increment(ref _messageBodyRenderVersion);
        _focus.RenderStarted(renderVersion, sameMessage);
        try
        {
            var hasBrowser = await HasReadingPaneStartedAsync();
            if (IsOver()) return true;
            if (!hasBrowser)
            {
                ReportNotShown(detail, renderVersion);
                return false;
            }
            if (MessagePageStarting is { } starting)
            {
                await starting();
                if (IsOver()) return true;
            }

            var opened = System.Diagnostics.Stopwatch.StartNew();
            // A newly opened message starts with its pictures from the web blocked again.
            if (!sameMessage) _webPictures.OnShowing(detail);
            // The builder prepends the calendar invite event card when this message is an invitation.
            var html = await BuildMessageDocumentAsync(detail, BuildReadingPaneThemeCss(), _vm.ReadAsPlainText, renderVersion);
            if (IsOver()) return true;

            // Wait for this render's own navigation to finish before focusing, so the screen reader gets
            // a document that has finished loading — but never past the grace period: the pictures no
            // longer hold the load (they are lazy, and their wait is bounded), and focus then retries
            // until the page on show carries this render's token (#959).
            LogService.Debug($"[FOCUS] Reading pane: UID {detail.MessageId}, render {renderVersion}, document built in {opened.ElapsedMilliseconds} ms.");
            using var navigation = MessageBodyNavigation.Navigate(MessageBody.CoreWebView2, html, "RenderMessage", _rendered, detail);
            var completed = await navigation.WaitAsync(MessageOpenFocusPolicy.LoadGrace);
            if (!completed)
                LogService.Log($"RenderMessage: WebView navigation timed out for UID {detail.MessageId}");
            if (IsOver()) return true;
            if (completed) QueueScreenshot(detail, renderVersion);
        }
        catch
        {
            if (!IsOver()) _notShown = detail;
            _focus.RenderFailed(renderVersion);
            throw;
        }
        _focus.RenderReady(renderVersion);
        afterReady?.Invoke();
        return true;

        // A newer page, or the message closing, has been reported in this one's place.
        bool IsOver() => renderVersion != _messageBodyRenderVersion || !_vm.IsMessageOpen;
    }

    /// <summary>
    /// There is no browser to show the message in. Focus that was going to it goes elsewhere, and the user is told. One that
    /// was working, here or in the window the message was moved from, has stopped (#1573).
    /// </summary>
    private void ReportNotShown(MailMessageDetail detail, int renderVersion)
    {
        _notShown = detail;
        _focus.RenderFailed(renderVersion);
        SayNotShown(_wasBrowserWorking ? MessageViewStopped : Strings.MainWindow_MessageNoBrowser);
        _wasBrowserWorking = false;
    }

    /// <summary>
    /// The browser or the page was running and has stopped, with this message on show. Focus that was in it goes to the
    /// message's header, and the user is told.
    /// </summary>
    private void ReportLost(MailMessageDetail detail, int renderVersion)
    {
        _notShown = detail;
        _focus.PageLost(renderVersion);
        SayNotShown(MessageViewStopped);
        _wasBrowserWorking = false;
    }

    /// <summary>
    /// The browser started and has not failed since. Once its end has been said, one that can't be started again is
    /// reported as that, and not as having stopped once more.
    /// </summary>
    private bool _wasBrowserWorking;

    private string MessageViewStopped
    {
        get
        {
            // The key can be changed in Settings, or have been taken away.
            var key = _registry.GetGestureText("view.focusMessage");
            return key.Length > 0
                ? StringsHelper.Format(Strings.MainWindow_MessageViewStoppedPressKey, key)
                : Strings.MainWindow_MessageViewStopped;
        }
    }

    /// <summary>The user is in another program. What is said now could be missed.</summary>
    private bool _isInAnotherProgram;

    /// <summary>Why the open message isn't shown, to be said when the user is back.</summary>
    private string? _toSayWhenBack;

    // On a later turn, once focus has settled, and only then is it known whether the user is here to hear it.
    private void SayNotShown(string why) => Dispatcher.InvokeAsync(() =>
    {
        if (_isInAnotherProgram) _toSayWhenBack = why;
        else SayWhereFocusIs(why, AnnouncementCategory.Result);
    }, DispatcherPriority.ContextIdle);

    /// <summary>The user is back, in this window or in another of QuickMail's.</summary>
    private void OnCameBackToProgram(object? sender, EventArgs e)
    {
        _isInAnotherProgram = false;
        if (_toSayWhenBack is not { } why) return;
        _toSayWhenBack = null;
        if (IsOpenMessageNotShown) SayNotShown(why);
    }

    /// <summary>The Return into the page whose script has not finished yet.</summary>
    private FocusRequest? _returning;

    /// <summary>
    /// The page has finished <paramref name="token"/>'s Return. Null when it never will: the script could not run, or
    /// its page has gone.
    /// </summary>
    private void FinishReturnToThePage(string? token)
    {
        if (_returning is not { } entry) return;
        if (token is not null && token != MessageBodyFocus.EntryToken(entry.Id, entry.Attempt)) return;
        _returning = null;
        FinishEntry(entry, Pane.Body);
    }

    // ── The message list ────────────────────────────────────────────────────

    /// <summary>
    /// Whatever fills the message list's place: the calendar, a grouped tree or the list. The one place that puts focus on
    /// its selected row, or on its first when none is selected.
    /// </summary>
    private FocusEntry EnterMessageListArea(FocusRequest entry)
    {
        var waitsForItsRow = false;
        if (_vm.IsCalendarView && _vm.CalendarVm?.IsMonthView == true) FocusMonthCell();
        else if (ActiveGroupedTree is { } tree) FocusTreeRow(tree);
        // While the list is being rebuilt it has no row to go to. It has focus itself until then, so the next key goes on
        // from it.
        else waitsForItsRow = ListRowFocus.FocusSelectedRow(_vm.IsCalendarView ? CalendarList : MessageList,
            () => IsActive && _focus.IsStillEntering(entry), () => FinishEntry(entry, Pane.List));
        if (!MessageListArea.IsKeyboardFocusWithin) return FocusEntry.Refused;
        return waitsForItsRow ? FocusEntry.Arriving : FocusEntry.Landed;
    }

    private void FocusMonthCell()
    {
        MonthGrid.UpdateLayout();
        if (MonthGrid.SelectedItem is { } day
            && MonthGrid.ItemContainerGenerator.ContainerFromItem(day) is System.Windows.Controls.ListBoxItem cell) cell.Focus();
        else MonthGrid.Focus();
    }

    private static void FocusTreeRow(System.Windows.Controls.TreeView tree)
    {
        tree.UpdateLayout();   // it may only just have come into view, with no row for its selection yet
        if ((tree.SelectedItem ?? tree.Items.Cast<object>().FirstOrDefault()) is { } row && FindTreeViewItem(tree, row) is { } item)
        {
            item.IsSelected = true;
            item.Focus();
        }
        if (!tree.IsKeyboardFocusWithin) tree.Focus();
    }

    /// <summary>The grouped tree in the message list's place, or null for the calendar and the list itself.</summary>
    private System.Windows.Controls.TreeView? ActiveGroupedTree =>
        _vm.IsCalendarView ? null
        : _vm.IsConversationsView ? ConversationTree
        : _vm.IsFromView ? SenderGroupTree
        : _vm.IsToView ? ToGroupTree
        : null;

    /// <summary>
    /// Goes to the selected row of the list, because of something a command or QuickMail did. A command the user gives to
    /// go there is <see cref="GoToPane"/>. In a tab the message covers the list, and is gone to instead.
    /// </summary>
    /// <param name="at">For a row other than the selected one. See <see cref="FocusRequest.At"/>.</param>
    private void ReturnToTheList(string reason, Func<bool>? at = null)
    {
        // Entered again even with focus in it already: focus can be on a row that has gone, or beside the rows.
        AskOnceLaidOut(Pane.List, FocusRequestKind.Return, reason, at ?? (static () => false));
    }

    /// <summary>Goes to an item of the folder tree that a command the user gave has moved, changed or left them on.</summary>
    private void ReturnToTheFolder(FolderTreeNode node, string reason) =>
        AskOnceLaidOut(Pane.Folders, FocusRequestKind.Return, reason, at: () => FocusTreeItem(FolderList, node));

    /// <summary>On a later turn, when what has just changed has been laid out.</summary>
    private void AskOnceLaidOut(Pane pane, FocusRequestKind kind, string reason, Func<bool>? at)
    {
        var request = _focus.Request(pane, kind, reason, FocusWait.List, at: at);
        Dispatcher.InvokeAsync(() => _focus.ListReady(request), DispatcherPriority.Input);
    }

    /// <summary>
    /// The list's rows have changed. Someone in the list goes to its selected row, and so does focus that is nowhere, as it
    /// is when its row went. Someone anywhere else stays there, and what has been asked for since comes first (#719).
    /// </summary>
    private void KeepTheListsRow(string reason) => Dispatcher.InvokeAsync(() =>
    {
        if (IsActive) _focus.Request(Pane.List, FocusRequestKind.Repair, reason, at: IsBesideTheListsRows);
    }, DispatcherPriority.Input);

    /// <summary>In the list's pane but not in its rows, as in the calendar's details or on its buttons.</summary>
    private bool IsBesideTheListsRows() => FocusedPane == Pane.List && !IsFocusInMessagePanel();

    // ── The keys that go to a pane ──────────────────────────────────────────

    /// <summary>
    /// Asks to go to a pane. With focus still in a menu this is a key pressed there, not a command chosen from it, as a
    /// menu gives focus back before its command runs. The user has left the menu, so it holds nothing back, and it closes
    /// as focus leaves it.
    /// </summary>
    /// <param name="at">For one place in the pane. See <see cref="FocusRequest.At"/>.</param>
    private void GoToPane(Pane pane, string reason, Func<bool>? at = null)
    {
        if (IsFocusInAMenu)
        {
            if (!CanGoTo(pane)) return;   // the menu stays open
            _menu = null;
            _origin.GaveBack();
            _focus.UserMoved();
        }
        _focus.Request(pane, FocusRequestKind.Move, reason, at: at);
    }

    /// <summary>
    /// F6 and Shift+F6. From a menu they go on from where the user was before it. They pass over a message that is on its
    /// way: waiting for it would leave focus where it was, and the next press would come to the message again.
    /// </summary>
    /// <param name="pressedIn">Where the key was pressed, for one the page relays. Null for where focus is.</param>
    private void GoToNextPane(bool forward, Pane? pressedIn = null)
    {
        var from = pressedIn ?? (IsFocusInAMenu ? _origin.PaneBefore ?? Pane.Nowhere : FocusedPane);
        GoToPane(FocusRing.Next(from, IsAStop, forward), forward ? "F6" : "Shift+F6");

        bool IsAStop(Pane pane) => IsPaneAvailable(pane) && !(pane == Pane.Body && _focus.IsMessageOnItsWay);
    }

    private void FocusAccountList() => GoToPane(Pane.Accounts, "go to the accounts");

    private void FocusFolderTree()
    {
        if (FolderList.Items.Count == 0)
        {
            Report(Strings.MainWindow_FoldersStillLoading);
            return;
        }
        GoToPane(Pane.Folders, "go to the folders");
    }

    private void FocusStatusBar() => GoToPane(Pane.StatusBar, "go to the status bar");

    /// <summary>
    /// Ctrl+4. From inside the message it stays at the user's place there, and the page reports its focus again, for a
    /// screen reader that has lost it (#1571). While a message is on its way it goes there when it has come. When its page
    /// could not be shown, this tries again.
    /// </summary>
    private void FocusMessage()
    {
        if (_vm.IsMessageOpen && !CanGoTo(Pane.Body) && _vm.MessageDetail is { } detail)
        {
            LeaveMenuToWaitForTheMessage();
            ShowOpenMessageAsync(detail).LogFaults("show the open message");
        }
        else if (CanGoTo(Pane.Body))
        {
            if (_focus.IsMessageOnItsWay) LeaveMenuToWaitForTheMessage();
            else if (FocusedPane == Pane.Body)
            {
                _focus.Request(Pane.Body, FocusRequestKind.Return, "go to the message, from the message");
                return;
            }
            GoToPane(Pane.Body, "go to the message");
        }
        else AccessibilityHelper.Announce(this, Strings.MainWindow_NoMessageOpen, interrupt: true, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// An open menu closes as focus leaves it, and the message can't take focus yet. Until it can, focus goes back to where
    /// the user was before the menu, or to the nearest thing to it when that was the message before this one.
    /// </summary>
    private void LeaveMenuToWaitForTheMessage()
    {
        if (!IsFocusInAMenu) return;
        Pane[] places = [_origin.PaneBefore ?? Pane.List, Pane.List, Pane.Header, Pane.Toolbar];
        var place = places.FirstOrDefault(p => p != Pane.Body && IsPaneAvailable(p));
        _menu = null;
        _origin.GaveBack();
        _focus.UserMoved();
        _focus.Request(place, FocusRequestKind.Return, "left a menu to wait for the message");
    }

    /// <summary>
    /// Goes to the message list. A message that fills a tab covers it, so the list is shown first, and the message's
    /// tab stays in the strip (#1517).
    /// </summary>
    private void GoToMessageList(string reason)
    {
        // The change of tab asks for the list once it is laid out, and this goes there now.
        if (_vm.ActiveTab is MessageTabViewModel) _vm.ActivateMessageListTab();
        GoToPane(Pane.List, reason);
    }

    // ── Tabs ────────────────────────────────────────────────────────────────

    // Counts the changes of tab, so that one still loading can tell that another has taken over.
    private int _tabChangedVersion;

    /// <summary>
    /// Shows what the active tab holds. Focus is asked for now, whatever has to load first, so whatever the user does
    /// meanwhile has the last word. While the tab list is open that waits, as this window is not active.
    /// </summary>
    private async Task OnActiveTabChangedAsync()
    {
        var version = Interlocked.Increment(ref _tabChangedVersion);
        var asksForFocus = !_vm.IsLeavingTabWithoutFocus;   // read before any await
        _tabAskedFor = null;

        // The tab just left may be one kept only while it was being read. Queued: the strip is still changing.
        _ = Dispatcher.InvokeAsync(_vm.CloseTabsNoLongerRead, DispatcherPriority.Input);
        if (_vm.IsLeavingTabOpen) return;

        if (_vm.ActiveTab is MessageTabViewModel tab)
        {
            _vm.ClosedTabsRow = null;
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (TabStrip.SelectedItem != null) TabStrip.ScrollIntoView(TabStrip.SelectedItem);
            }, DispatcherPriority.Loaded);
            await ShowTabMessageAsync(tab, version, asksForFocus);
            return;
        }

        // The message list's tab, or none: the last message's tab has closed in reading-pane mode.
        _vm.IsMessageOpen = false;
        if (_vm.ActiveTab is not null)
        {
            _vm.MessageDetail = null;
            // Back to a list that is showing the calendar: the message tab's email is not in it (#1014).
            if (_vm.IsCalendarView) _vm.SelectedMessage = null;
        }
        _focus.PageClosed();   // no change to tell by, when its message was still loading
        if (!asksForFocus) return;
        // After a tab closes in a grouped view, its message's row, or its group's if that is collapsed.
        var row = _vm.ClosedTabsRow;
        _vm.ClosedTabsRow = null;
        AskOnceLaidOut(Pane.List, FocusRequestKind.Move, "the list has taken a tab's place", at: row is null ? null : () => FocusGroupedRow(row));
    }

    private async Task ShowTabMessageAsync(MessageTabViewModel tab, int version, bool asksForFocus)
    {
        // Handles SelectedMessage and the cache, and marks the message read if this is opening it. It closes the message
        // on show as it starts, which ends every request for that one, so focus is asked for after it.
        _covered = null;
        var from = FocusedPane;
        var load = _vm.ShowTabMessageAsync(tab);
        // The tab list has focus itself, and a page that has closed had it.
        var asked = asksForFocus ? new TabAskedFor(tab.Summary, from is Pane.Nowhere or Pane.Body ? _origin.LastIn : from) : null;
        _tabAskedFor = asked;
        var open = asksForFocus
            ? _focus.Request(Pane.Body, FocusRequestKind.Move, "show a tab's message", FocusWait.Render)
            : null;
        var shown = false;
        try
        {
            await load;
            // MessageDetail and not IsMessageOpen, which goes by how messages open. A tab needs the reading pane whatever
            // that is, as after Move to Main Window.
            if (version != _tabChangedVersion || _vm.MessageDetail is not { } detail) return;
            // They have gone on in the list, and it is covered now, whatever menu or window they are in.
            if (_tabAskedFor is null && (open is null || !_focus.IsStillWanted(open)) && _origin.LastIn == Pane.List)
                _covered = TargetInTheCoveredList();
            _vm.IsMessageOpen = true;
            // Another message may have been opened while this one loaded.
            if (MainViewModel.IsDetailOf(detail, tab.Summary))
            {
                tab.Detail   = detail;
                tab.IsLoaded = true;
            }
            shown = await RenderMessageAsync(detail, sameMessage: false, afterReady: () =>
            {
                if (version != _tabChangedVersion || open is null) return;
                // The message covers the list, so it can have taken the place the user went to meanwhile.
                _focus.Request(Pane.Body, FocusRequestKind.Repair, "the message covers what had focus");
                SayMessageLoadedIfNotGoingToIt();
            });
        }
        finally
        {
            asked?.LoadIsOver(failed: !shown);
            if (!shown && open is not null) _focus.Cancel(open);
        }
    }

    private bool HasLeftTheTabAskedFor(object? oldFocus, object? newFocus, Pane landed) =>
        _tabAskedFor is { } tab
        && tab.EndsWith(PaneOf(oldFocus), landed,
            isRowToRow: IsInARow(newFocus) && IsInARow(oldFocus),
            isListToRow: IsInARow(newFocus) && ListOrTreeInFocus(landed) is { } list && ReferenceEquals(oldFocus, list),
            isSentThere: _focus.IsSendingFocusTo(landed));

    private void LeaveTheTabAskedFor(object? oldFocus, object? newFocus)
    {
        var cameBack = _tabAskedFor is { HasFailed: true } && !IsInARow(oldFocus);
        _tabAskedFor = null;
        if (cameBack) SelectTheListsRow(newFocus);
    }

    /// <summary>
    /// The flat list selected the tab's message as it began to load, and a command takes what is selected. So the row the
    /// user is on is selected again.
    /// </summary>
    private void SelectTheListsRow(object? on)
    {
        if (ReferenceEquals(ListOnShow, MessageList) && on is DependencyObject element
            && System.Windows.Controls.ItemsControl.ContainerFromElement(MessageList, element) is System.Windows.Controls.ListViewItem { IsSelected: false } row)
            MessageList.SelectedItem = row.Content;
    }

    /// <summary>
    /// A context menu is about to open. On a row or a group it is about that one, by key as by mouse, so the user is on it
    /// now, and no longer on the message of a tab they have changed to (#1555).
    /// </summary>
    private void NoteARowsMenu(object? openedOn)
    {
        // On a tree itself it is about the group or message selected in it.
        if (_tabAskedFor is null || PaneOf(openedOn) != Pane.List
            || !(IsInARow(openedOn) || ReferenceEquals(openedOn, ActiveGroupedTree))) return;
        _tabAskedFor = null;
        SelectTheListsRow(openedOn);
    }

    private object? ListOrTreeInFocus(Pane pane) => pane switch
    {
        Pane.List     => (object?)ActiveGroupedTree ?? ListOnShow,
        Pane.Folders  => FolderList,
        Pane.Accounts => AccountList,
        _             => null,
    };

    // A row the list has dropped is in no pane by then.
    private bool IsInARow(object? element)
    {
        if (PaneOf(element) is not (Pane.List or Pane.Folders or Pane.Accounts)) return false;
        for (var current = element as DependencyObject; current is not null; current = ParentOf(current))
            if (current is System.Windows.Controls.ListBoxItem or System.Windows.Controls.TreeViewItem) return true;
        return false;
    }

    /// <summary>
    /// A message a tab opened is still to be gone into, which reads it. What is said meanwhile would be lost with the page
    /// it replaces.
    /// </summary>
    private bool IsMessageStillToOpen => _focus.IsMessageOnItsWay || (_focus.HasPendingMove && _focus.IsGoingTo(Pane.Body));

    private void OpenTabList()
    {
        var tabs = new TabListWindow(_vm) { Owner = this };
        // Near the centre and top of the main window.
        tabs.Left = Left + (ActualWidth  - tabs.Width) / 2;
        tabs.Top  = Top  + (ActualHeight - 400) / 3;

        var before = _vm.ActiveTab;
        // The tab on show, chosen again, is shown again. Any other has been, when it became the active one. As the list
        // closes, so that this is asked for before the way back to the message it was opened from.
        tabs.Closing += (_, _) =>
        {
            if (tabs.DialogResult == true && before is not null && ReferenceEquals(before, _vm.ActiveTab)) _ = OnActiveTabChangedAsync();
        };
        SafeModal.ShowDialog(tabs);
    }

    private void CloseTabAndKeepFocus(TabSessionViewModel tab)
    {
        var wasActive = ReferenceEquals(tab, _vm.ActiveTab);
        var takesFocusWithIt = ReferenceEquals(FocusedStripTab(), tab);
        // Before a tab behind the message goes. Focus can then be in the message, where some screen readers ignore what
        // the window says (#329), so it is said where focus is. A page about to be replaced would take the words with it,
        // so the window says them then.
        if (takesFocusWithIt && !wasActive) ReturnToWhatIsOnShow();
        _vm.CloseTab(tab, wasActive || IsMessageStillToOpen ? null : SayWhereFocusIs);
        SelectActiveTabInStrip();
        // Closing the active tab moves focus with the change of tab. This is for when its message can't be shown.
        if (takesFocusWithIt && wasActive) ReturnToWhatIsOnShow();
        else if (!wasActive) RepairOnceSettled("a tab has closed");

        void ReturnToWhatIsOnShow() => _focus.Request(Pane.Body, FocusRequestKind.Return, "the tab with focus has closed");
    }

    /// <summary>
    /// What had focus may have closed. If so, it goes to the message on show, or to the list when there is none. Behind
    /// what the change itself asks for.
    /// </summary>
    private void RepairOnceSettled(string reason) =>
        Dispatcher.InvokeAsync(() => RepairIfNowhere(Pane.Body, reason), DispatcherPriority.Background);

    /// <summary>
    /// A tab that closes because its message has gone leaves focus on the bare strip, where the arrow keys do nothing,
    /// unless it has gone to the list by then. It goes to the active tab, or to the list if there is none.
    /// </summary>
    private void OnTabRemoved()
    {
        if (!_vm.IsLeavingTabWithoutFocus || !TabStrip.IsKeyboardFocusWithin) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (!TabStrip.IsKeyboardFocused && !IsFocusNowhere) return;
            if (_vm.ActiveTab is null) ReturnToTheList("the last tab has closed");
            else _focus.Request(Pane.TabStrip, FocusRequestKind.Return, "the tab with focus has gone", at: FocusActiveTabStripItem);
        }, DispatcherPriority.Background);
    }

    // ── Menus and the palette ───────────────────────────────────────────────

    /// <summary>The open menu, as reported to the director.</summary>
    private FocusRequest? _menu;

    /// <summary>For tests: a menu has been reported open and not closed.</summary>
    internal bool IsAMenuReportedOpen => _menu is not null;

    /// <summary>
    /// Reports menus as focus goes in and out of them, and gives focus back after the toolbar. A menu is told by its
    /// focus and not by its opening, so one that never opened needs no report, and any way in or out is covered.
    /// </summary>
    /// <returns>What to do once the rest of the window knows where focus is. It may move focus.</returns>
    private Action? NoteMenusAndTheToolbar(object? oldFocus, object? newFocus)
    {
        if (IsInMenuOrToolbar(newFocus))
        {
            // From the old focus: by now nothing else says where the user was.
            var left = IsMessageBodyFocused ? Pane.Body : PaneOf(oldFocus);
            // The list's own context menu is about its rows, wherever focus was before it.
            if (IsInListContextMenu(newFocus) && (left != Pane.Nowhere || _origin.PaneBefore is null)) left = Pane.List;
            var isMenu = IsInMenu((DependencyObject)newFocus!);
            _origin.EnteredBar(left, isMenu, TargetFrom);
            // A menu and the toolbar give focus back to the window's logical focus, which a click in the page does not
            // move, so it can still name a folder in the tree (#1473). With none, focus comes to the window itself,
            // and goes on to the message from there.
            if (_origin.PaneBefore == Pane.Body) FocusManager.SetFocusedElement(this, null);

            if (!isMenu) return _menu is null ? null : () => ReportMenuClosed(newFocus);
            ReportMenuOpen(fromAnotherItem: oldFocus is null || (oldFocus is DependencyObject old && IsInMenu(old)));
            return null;
        }
        if (_menu is null && _origin.PaneBefore is null) return null;
        if (ReferenceEquals(newFocus, this))
        {
            // In another window by now: this comes again when they are back in this one.
            if (!IsActive) return null;
            // The button opens its menu right after this. A menu's keys go to the window Windows has focus in, so focus
            // given to the page now would send the menu's Escape there, which closes the message.
            if (_menu is null && OpensAMenu(oldFocus))
            {
                Dispatcher.InvokeAsync(CheckMenuHasClosed, DispatcherPriority.Input);
                return null;
            }
        }
        return LeaveMenuOrToolbar(newFocus);
    }

    /// <summary>
    /// A context menu, a toolbar button's included, has a window of its own, and focus arriving in it is not reported
    /// here. Focus leaving for it is. Focus coming back is reported as for any other menu.
    /// </summary>
    private void NoteFocusLeftForAContextMenu(object oldFocus, object newFocus)
    {
        if (_menu is not null || newFocus is not DependencyObject item
            || FocusManager.GetFocusScope(item) is not System.Windows.Controls.ContextMenu) return;
        NoteMenusAndTheToolbar(oldFocus, newFocus);
        _focus.FocusChanged(FocusedPane);
    }

    private bool OpensAMenu(object? focused) =>
        ReferenceEquals(focused, SyncRangeButton) || ReferenceEquals(focused, ViewModeButton);

    private void ReportMenuOpen(bool fromAnotherItem)
    {
        if (_menu is not null && fromAnotherItem) return;
        // One that closed without giving focus to anything here is reported closed behind the new one.
        var before = _menu;
        _menu = _focus.OverlayOpened(_origin.PaneBefore ?? Pane.Nowhere, "a menu");
        if (before is not null) _focus.OverlayClosed(before);
    }

    // At once, not queued: the command chosen runs after this, and has to find focus in the message, as it does when WPF
    // gives focus back to a control. Dialogs, the palette and Delete all go by that.
    private Action? LeaveMenuOrToolbar(object? newFocus)
    {
        LeaveBar();   // when no change of focus told of it
        var before = _origin.PaneBefore;
        _origin.GaveBack();
        if (_menu is not null) return () => ReportMenuClosed(newFocus);
        // Focus on any control was put there by a command or the user, and stays.
        if (!ReferenceEquals(newFocus, this) || before is not { } pane || pane == Pane.Nowhere) return null;
        return () => _focus.Request(pane, FocusRequestKind.Return, "left the toolbar");
    }

    private void ReportMenuClosed(object? newFocus)
    {
        if (_menu is not { } menu) return;
        _menu = null;
        // Back on the toolbar button that opened it. The toolbar gives focus back to the place before it, later.
        if (PaneOf(newFocus) == Pane.Toolbar) _focus.Cancel(menu);
        else _focus.OverlayClosed(menu);
        // A click can close a menu and go nowhere itself, or what had focus can have gone. Behind the click and the command.
        Dispatcher.InvokeAsync(() => RepairIfNowhere(menu.Target, "a menu has closed"), DispatcherPriority.Background);
    }

    /// <summary>
    /// For a menu that closed with no change of focus to tell by, and a toolbar button whose menu did not open.
    /// </summary>
    private void CheckMenuHasClosed()
    {
        var focused = Keyboard.FocusedElement;
        if (!IsActive || InputManager.Current.IsInMenuMode || IsInMenuOrToolbar(focused)
            || SyncRangeButton.ContextMenu is { IsOpen: true } || ViewModeButton.ContextMenu is { IsOpen: true }) return;
        if (_menu is not null || ReferenceEquals(focused, this)) LeaveMenuOrToolbar(focused)?.Invoke();
    }

    private void OnLeftMenuMode(object? sender, EventArgs e) =>
        Dispatcher.InvokeAsync(CheckMenuHasClosed, DispatcherPriority.Input);

    /// <summary>
    /// The page has focus and WPF named nothing on the way: a click in it, or Tab while a message is on its way. The user went there, so a menu or the
    /// toolbar they came from has nothing to give back.
    /// </summary>
    private void NoteThePageTookFocus()
    {
        _origin.GaveBack();
        _covered = null;
        _tabAskedFor = null;
        _lostFocus = null;
        if (_menu is { } menu)
        {
            _menu = null;
            _focus.UserMoved();
            _focus.OverlayClosed(menu);
        }
        _focus.FocusChanged(FocusedPane);
    }

    // ── Leaving the window, and coming back ─────────────────────────────────

    /// <param name="Pane">The pane the user was in.</param>
    /// <param name="Focused">What WPF gives focus back to by itself. It can be in another pane, as after a click in the page.</param>
    /// <param name="Selected">The selected row of the list on show.</param>
    private sealed record PlaceLeft(Pane Pane, IInputElement? Focused, object? Selected);

    /// <summary>Where the user was when they last left the window. Null until they first do.</summary>
    private PlaceLeft? _left;

    /// <summary>What had focus when it went to nothing. Null while something has it.</summary>
    private object? _lostFocus;

    private enum ActivatedBy { NoClick, ClickInThePage, ClickElsewhere }

    /// <summary>What last activated the window. A click on its title bar is none in its content.</summary>
    private ActivatedBy _activatedBy;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(NoteHowItWasActivated);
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
    /// Another window is active. One of QuickMail's own, the tab list included, is not a way out: a message still loading
    /// takes focus when the user is back. Only <see cref="OnLeftProgram"/> ends that.
    /// </summary>
    private void OnDeactivated(object? sender, EventArgs e)
    {
        var pane = FocusedPane;
        var focused = FocusManager.GetFocusedElement(this);
        // Focus still on its way back, as while it waits outside the page for a dialog, is where the user was. Minimizing
        // and a dialog opening take focus away before this. What had it then says where it was, and what WPF will give it
        // back to does not: for a toolbar button, that is what had focus before the toolbar.
        if (pane == Pane.Nowhere) pane = PaneOf(_lostFocus);
        pane = _focus.ReturningTo ?? (pane == Pane.Nowhere ? _origin.PaneBefore ?? PaneOf(focused) : pane);
        _left = new PlaceLeft(pane, focused, ListOnShow?.SelectedItem);
        if (LogService.DebugMode) LogService.Debug($"[FOCUS] Deactivated, left {pane} {FocusInfo()}");
        _focus.WindowDeactivated();
    }

    /// <summary>The list in the message list's place, or null for a grouped tree, where focus and the selection go together.</summary>
    private Selector? ListOnShow =>
        !_vm.IsCalendarView ? ActiveGroupedTree is null ? MessageList : null
        : _vm.CalendarVm?.IsMonthView == true ? MonthGrid : CalendarList;

    /// <summary>
    /// The user went to another program. Raised by the application, for any of its windows, so this one can have been left
    /// for a message window some time before.
    /// </summary>
    internal void OnLeftProgram(object? sender, EventArgs e)
    {
        _isInAnotherProgram = true;
        _focus.LeftProgram();
    }

    /// <summary>
    /// The window is active again, from another program, another window of QuickMail's, a dialog, or the notification area.
    /// WPF puts focus back on most controls by itself. It fails for a row that was recycled meanwhile, and a page has to
    /// report its focus again to be read (#1408).
    /// </summary>
    private void OnActivated(object? sender, EventArgs e)
    {
        OnCameBackToProgram(sender, e);
        var by = _activatedBy;
        if (LogService.DebugMode) LogService.Debug($"[FOCUS] Activated, left {_left?.Pane}, by: {by} {FocusInfo()}");
        if (by != ActivatedBy.NoClick) _focus.UserMoved();
        else if (_left is { Pane: not Pane.Nowhere } left)
            _focus.Request(left.Pane, FocusRequestKind.Return, "the window is active again", FocusWait.Activation, at: SameRowAs(left));
        // On a later turn, when WPF has put focus back and a click has been counted.
        Dispatcher.InvokeAsync(() => ComeBack(by), DispatcherPriority.Input);
    }

    /// <summary>
    /// For a list left from one of its rows. WPF gives focus back to that row, which is right even when it is not selected,
    /// as while several are being chosen with Ctrl. When the selection has changed since, as after its message was deleted
    /// from a message window, that is no longer the place, and the list is entered at the selected row.
    /// </summary>
    private Func<bool>? SameRowAs(PlaceLeft left)
    {
        if (left is not { Pane: Pane.List, Focused: System.Windows.Controls.ListBoxItem } || ListOnShow is not { } list) return null;
        return () => ReferenceEquals(list.SelectedItem, left.Selected)
                     && Keyboard.FocusedElement is System.Windows.Controls.ListBoxItem && list.IsKeyboardFocusWithin;
    }

    private void ComeBack(ActivatedBy by)
    {
        // Active for a moment only, while one window handed over to another (#333).
        if (!IsActive) return;
        if (_menu is not null) CheckMenuHasClosed();
        // A click that landed on nothing. Windows can have given focus back to the page, which has yet to report it.
        if (by == ActivatedBy.ClickElsewhere && FocusedPane is Pane.Nowhere or Pane.Body && _left is { Pane: not Pane.Nowhere } left)
            _focus.Request(left.Pane, FocusRequestKind.Return, "a click that landed on nothing", FocusWait.Activation);
        _focus.WindowActivated();
        if (_left is { } place) RepairIfNowhere(place.Pane, "nothing has focus in the window that is active again");
        // A message still to come has the last word, so nothing is entered until then. WPF drops a key pressed with nothing
        // focused, so the window itself has focus meanwhile.
        if (Keyboard.FocusedElement is null && IsFocusNowhere) Keyboard.Focus(this);
    }

    // ── Windows opened over this one ────────────────────────────────────────

    /// <summary>
    /// Asks to go back to a pane as a window closes over this one. It waits for this window to be active, and for what
    /// closing it still has to do, which can ask for something stronger.
    /// </summary>
    private void ReturnOnALaterTurn(Pane pane, string reason, Func<bool>? at = null)
    {
        _focus.Request(pane, FocusRequestKind.Return, reason, FocusWait.Activation, at: at);
        Dispatcher.InvokeAsync(_focus.WindowActivated, DispatcherPriority.Input);
    }

    /// <summary>
    /// Goes back to where the user is now when <paramref name="window"/>, which is about to open, closes. One that closes
    /// behind another window leaves the user where they are, and this window goes back to its own place when they return.
    /// </summary>
    /// <param name="wayBack">For somewhere else, or for a place noted earlier. See <see cref="WayBack"/>.</param>
    private void ReturnWhenClosed(Window window, Action? wayBack = null)
    {
        wayBack ??= WayBack();
        var wasActive = false;
        window.Closing += (_, _) => wasActive = window.IsActive;
        window.Closed += (_, _) =>
        {
            if (wasActive && !_closedForGood) wayBack();
        };
    }

    /// <summary>
    /// Notes where the user is, and returns how to go back there: to the control, or to its pane when it has gone. Asked
    /// for from a key, a menu or the palette, that is where they were before it. In the message it is their place in the
    /// page.
    /// </summary>
    private Action WayBack()
    {
        var focused = Keyboard.FocusedElement as UIElement;
        // The window's own focus outlasts a menu and the palette.
        if (focused is null or Window || IsInMenu(focused) || GetWindow(focused) != this)
            focused = FocusManager.GetFocusedElement(this) as UIElement;
        if (_vm.IsMessageOpen && (_origin.Current ?? PlaceNow()).Pane == Pane.Body) return () => GoBackTo(Pane.Body);

        var pane = PaneOf(focused);
        if (pane == Pane.Nowhere) pane = _focus.ReturningTo ?? _origin.PaneBefore ?? Pane.List;
        // A list makes its rows again as it scrolls and refills. The list knows which one to go to.
        var isARow = focused is System.Windows.Controls.ListBoxItem or System.Windows.Controls.TreeViewItem
                     && pane is Pane.Accounts or Pane.Folders or Pane.List or Pane.TabStrip;
        return () => GoBackTo(pane, at: focused is null || isARow ? null : () => focused.IsVisible && focused.Focus());
    }

    private void GoBackTo(Pane pane, Func<bool>? at = null)
    {
        Activate();   // some of these windows have no owner for Windows to go back to
        ReturnOnALaterTurn(pane, "a window has closed", at);
    }

    private void RepairIfNowhere(Pane pane, string reason)
    {
        if (IsActive && IsFocusNowhere) _focus.Request(pane, FocusRequestKind.Repair, reason);
    }

    // ── Escape ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Escape, pressed in the window or in the message's page: one step back from where focus is, by
    /// <see cref="EscapeRule"/>. False when it has nothing to do here, so the key goes on to the commands on Escape.
    /// </summary>
    /// <param name="pressedIn">As for <see cref="GoToNextPane"/>.</param>
    private bool LeaveMessage(Pane? pressedIn = null)
    {
        var fillsTab = _vm.MessageOpenMode == MessageOpenMode.Tab && _vm.ActiveTab is MessageTabViewModel;
        switch (EscapeRule.Decide(pressedIn ?? FocusedPane, _vm.IsMessageOpen, fillsTab, _vm.IsLoadingMessage))
        {
            case EscapeAction.DropLoad:
                _vm.DropMessageLoad();
                _vm.LeaveTabOpen();
                _focus.PageClosed();   // no change to tell by: no message was open yet
                GoToMessageList("Escape");
                return true;
            case EscapeAction.CloseMessage:
                CloseReadingPane();
                return true;
            case EscapeAction.ShowListKeepTab:
                GoToMessageList("Escape");
                return true;
            case EscapeAction.ClearSearch:
                ClearMessageSearch();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// An Escape nothing used goes on as text, and WPF's type-ahead takes that character to match every name: it went to
    /// the first account, and in the tab strip to the list's tab, which closed the message.
    /// </summary>
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        if (e.Text == "\u001b") e.Handled = true;
        base.OnPreviewTextInput(e);
    }

    private void ClearMessageSearch()
    {
        var cleared = _vm.ClearSearchAndDescribe();
        // "Search cleared. N messages." is the whole result: drop the status bar's count the reload just queued, and
        // any "N messages found" still waiting out the typing debounce, which is for the search being cleared (#1326).
        // After the clear, as Search Server and Advanced Search do, so the reload's own count is caught too.
        CancelPendingListAnnouncements();
        // Said before the row is read.
        AccessibilityHelper.Announce(this, cleared, interrupt: true, category: AnnouncementCategory.Result);
        GoToPane(Pane.List, "the search was cleared");
    }

    // ── The user's own moves ────────────────────────────────────────────────

    /// <summary>
    /// Counts the user's keys and clicks for the director. Input reaches InputManager before any element sees it, so a
    /// key is counted before the command it runs asks for focus.
    /// </summary>
    private void WatchForUserMoves()
    {
        InputManager.Current.PreProcessInput += OnInputForFocus;
        InputManager.Current.LeaveMenuMode += OnLeftMenuMode;
        // Keys pressed in the page don't come through InputManager: the browser control raises them on itself. Added
        // before the window's own key handler, so these are counted first as well.
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnKeyInTheMessageBody), handledEventsToo: true);
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler(OnClickForFocus), handledEventsToo: true);
    }

    /// <summary>InputManager lives as long as the thread, and would keep the window alive.</summary>
    private void StopWatchingForUserMoves()
    {
        InputManager.Current.PreProcessInput -= OnInputForFocus;
        InputManager.Current.LeaveMenuMode -= OnLeftMenuMode;
    }

    private void OnInputForFocus(object sender, PreProcessInputEventArgs e)
    {
        var input = e.StagingItem.Input;
        if (input.RoutedEvent == Keyboard.PreviewKeyDownEvent && input is KeyEventArgs key
            && IsAMove(key) && IsFromThisWindow(key.InputSource)) NoteAKey();
    }

    // Clicks on menu items come here too, through the logical tree. They choose a command, and what the menu gives
    // focus back to still stands.
    private void OnClickForFocus(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject clicked || IsInMenu(clicked)) return;
        DropLandingAfterRemoval();
        _tabAskedFor?.UserActed();
        if (IsInARow(clicked)) _tabAskedFor = null;   // it can be the row that has focus already
        _openMessagesRow = null;
        _focus.UserMoved();
    }

    private void OnKeyInTheMessageBody(object sender, KeyEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, MessageBody) && IsAMove(e)) NoteAKey();
    }

    private void NoteAKey()
    {
        DropLandingAfterRemoval();
        _tabAskedFor?.UserActed();
        // Not a key in the search box: Backspace can still be repeating in it.
        if (FocusedPane == Pane.List) _openMessagesRow = null;
        _focus.UserPressedKey();
    }

    // The key for the tab list opens it over a message that is still loading, and goes nowhere itself.
    private bool IsAMove(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = e.KeyboardDevice.Modifiers;
        return FocusDirectedWindow.CountsAsMove(key, modifiers, _registry, MainMenuBar)
               && _registry.FindByGesture(key, modifiers)?.Id != "tabs.list";
    }

    // An open menu's own window is not this one.
    private bool IsFromThisWindow(PresentationSource? source) =>
        source?.RootVisual is DependencyObject root && ReferenceEquals(GetWindow(root), this);
}
