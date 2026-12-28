using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;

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
            if (IsMessageBodyFocused
                || (Keyboard.FocusedElement is null && _vm.IsMessageOpen && HostedWindowFocus.IsWithin(MessageBody)))
                return Pane.Body;
            if (MainToolbar.IsKeyboardFocusWithin) return Pane.Toolbar;
            if (AccountList.IsKeyboardFocusWithin) return Pane.Accounts;
            if (FolderList.IsKeyboardFocusWithin) return Pane.Folders;
            // Inside the list area, so asked first.
            if (SearchBar.IsKeyboardFocusWithin) return Pane.Search;
            if (MessageListArea.IsKeyboardFocusWithin) return Pane.List;
            if (TabStrip.IsKeyboardFocusWithin) return Pane.TabStrip;
            if (MessageHeader.IsKeyboardFocusWithin) return Pane.Header;
            return MainStatusBar.IsKeyboardFocusWithin ? Pane.StatusBar : Pane.Nowhere;
        }
    }

    bool IFocusSurface.IsAvailable(Pane pane) => IsPaneAvailable(pane);

    private bool IsPaneAvailable(Pane pane) => new MainWindowPanes(
        ToolbarReady: FirstToolbarStop() is not null,
        ListShown: _vm.IsMessageListAreaVisible,
        SearchActive: _vm.IsSearchActive,
        TabStripShown: _vm.ShowTabStrip,
        MessageOpen: _vm.IsMessageOpen,
        BodyReady: _webViewReady).IsAvailable(pane);

    private ButtonBase? FirstToolbarStop() =>
        MainToolbar.Items.OfType<ButtonBase>().FirstOrDefault(b => b is { IsVisible: true, IsEnabled: true, Focusable: true });

    // ── Going into a pane ───────────────────────────────────────────────────

    bool IFocusSurface.Enter(Pane pane, FocusRequest request)
    {
        switch (pane)
        {
            case Pane.Toolbar:
                return FirstToolbarStop()?.Focus() == true;
            case Pane.Accounts:
                ListRowFocus.FocusSelectedRow(AccountList);
                return AccountList.IsKeyboardFocusWithin;
            case Pane.Folders:
                return EnterFolderTree(request);
            case Pane.Search:
                return SearchBox.Focus();
            case Pane.List:
                return EnterMessageListArea();
            case Pane.TabStrip:
                FocusTabStrip();
                return TabStrip.IsKeyboardFocusWithin;
            case Pane.Header:
                return SubjectField.Focus();
            case Pane.Body:
                _ = FocusMessageBodyAsync(_messageBodyRenderVersion, _vm.MessageDetail?.Subject,
                    stillWanted: () => _focus.IsStillWanted(request));
                return true;
            case Pane.StatusBar:
                FocusStatusBarRegion(1);
                return MainStatusBar.IsKeyboardFocusWithin;
            default:
                return false;
        }
    }

    private bool EnterFolderTree(FocusRequest request)
    {
        FolderList.Focus();
        Dispatcher.InvokeAsync(() =>
        {
            // Another pane's key, pressed right after this one, has the last word.
            if (!_focus.IsStillWanted(request)) return;
            if (FolderList.SelectedItem is FolderTreeNode selected && SelectTreeViewNode(FolderList, selected)) return;
            if (FolderList.ItemContainerGenerator.ContainerFromIndex(0) is System.Windows.Controls.TreeViewItem first)
            {
                first.IsSelected = true;
                first.Focus();
                return;
            }
            FolderList.Focus();
        }, DispatcherPriority.Input);
        return FolderList.IsKeyboardFocusWithin;
    }

    /// <summary>Whatever fills the message list's place: the calendar, a grouped tree or the list.</summary>
    private bool EnterMessageListArea()
    {
        if (_vm.IsCalendarView)
        {
            if (_vm.CalendarVm?.IsMonthView == true) FocusCalendarList();
            else ListRowFocus.FocusSelectedRow(CalendarList);
        }
        else if (ActiveGroupedTree is { } tree)
        {
            tree.UpdateLayout();   // it may only just have come into view, with no row for its selection yet
            tree.Focus();
        }
        else ListRowFocus.FocusSelectedRow(MessageList);
        return MessageListArea.IsKeyboardFocusWithin;
    }

    private System.Windows.Controls.TreeView? ActiveGroupedTree =>
        _vm.IsConversationsView ? ConversationTree
        : _vm.IsFromView ? SenderGroupTree
        : _vm.IsToView ? ToGroupTree
        : null;

    // ── The keys that go to a pane ──────────────────────────────────────────

    private void GoToPane(Pane pane, string reason) => _focus.Request(pane, FocusRequestKind.Move, reason);

    /// <summary>F6 and Shift+F6.</summary>
    private void GoToNextPane(bool forward) =>
        GoToPane(FocusRing.Next(FocusedPane, IsPaneAvailable, forward), forward ? "F6" : "Shift+F6");

    private void FocusAccountList() => GoToPane(Pane.Accounts, "go to the accounts");

    private void FocusFolderTree()
    {
        if (FolderList.Items.Count == 0)
        {
            Report("Folders are still loading.");
            return;
        }
        GoToPane(Pane.Folders, "go to the folders");
    }

    private void FocusStatusBar() => GoToPane(Pane.StatusBar, "go to the status bar");

    /// <summary>Ctrl+4. From inside the message it does nothing: going in again would lose the user's place.</summary>
    private void FocusMessage()
    {
        if (_vm.IsMessageOpen) GoToPane(Pane.Body, "go to the message");
        else AccessibilityHelper.Announce(this, "No message is open.", interrupt: true, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// Goes to the message list. A message that fills a tab covers it, so the list is shown first, and the message's
    /// tab stays in the strip (#1517).
    /// </summary>
    private void GoToMessageList(string reason)
    {
        if (_vm.ActiveTab is MessageTabViewModel)
        {
            _focusIsAskedForSeparately = true;
            try { _vm.ActivateMessageListTab(); }
            finally { _focusIsAskedForSeparately = false; }
        }
        _focus.Request(Pane.List, FocusRequestKind.Move, reason, MessageListHasItsRow() ? FocusWait.None : FocusWait.Row);
    }

    /// <summary>Set while a tab is changed by something that asks for focus itself, so the change of tab doesn't.</summary>
    private bool _focusIsAskedForSeparately;

    /// <summary>
    /// Whether the row to land on exists, making it if it can be made now. While the list is being rebuilt it can't,
    /// and the director is told when the list next makes its rows.
    /// </summary>
    private bool MessageListHasItsRow()
    {
        if (_vm.IsCalendarView || !_vm.IsMessagesView || MessageList.Items.Count == 0) return true;
        var item = MessageList.SelectedItem ?? MessageList.Items[0];
        var generator = MessageList.ItemContainerGenerator;
        if (generator.ContainerFromItem(item) is not null) return true;
        MessageList.ScrollIntoView(item);
        MessageList.UpdateLayout();
        if (generator.ContainerFromItem(item) is not null) return true;

        generator.StatusChanged -= OnMessageRowsMade;
        generator.StatusChanged += OnMessageRowsMade;
        return false;
    }

    private void OnMessageRowsMade(object? sender, EventArgs e)
    {
        var generator = MessageList.ItemContainerGenerator;
        if (generator.Status != GeneratorStatus.ContainersGenerated) return;
        generator.StatusChanged -= OnMessageRowsMade;
        // Queued: the list is in the middle of its layout.
        Dispatcher.InvokeAsync(_focus.RowReady, DispatcherPriority.Input);
    }

    // ── Escape ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Escape, pressed in the window or in the message's page: one step back from where focus is, by
    /// <see cref="EscapeRule"/>. False when it has nothing to do here, so the key goes on to the commands on Escape.
    /// </summary>
    private bool LeaveMessage()
    {
        var fillsTab = _vm.MessageOpenMode == MessageOpenMode.Tab && _vm.ActiveTab is MessageTabViewModel;
        switch (EscapeRule.Decide(FocusedPane, _vm.IsMessageOpen, fillsTab))
        {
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
        ReturnFocusToMessageList();
        AccessibilityHelper.Announce(this, cleared, interrupt: true, category: AnnouncementCategory.Result);
    }

    // ── The user's own moves ────────────────────────────────────────────────

    /// <summary>
    /// Counts the user's keys and clicks for the director. Input reaches InputManager before any element sees it, so a
    /// key is counted before the command it runs asks for focus.
    /// </summary>
    private void WatchForUserMoves()
    {
        InputManager.Current.PreProcessInput += OnInputForFocus;
        // Keys pressed in the page don't come through InputManager: the browser control raises them on itself. Added
        // before the window's own key handler, so these are counted first as well.
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnKeyInTheMessageBody), handledEventsToo: true);
    }

    /// <summary>InputManager lives as long as the thread, and would keep the window alive.</summary>
    private void StopWatchingForUserMoves() => InputManager.Current.PreProcessInput -= OnInputForFocus;

    private void OnInputForFocus(object sender, PreProcessInputEventArgs e)
    {
        var input = e.StagingItem.Input;
        if (input.RoutedEvent == Keyboard.PreviewKeyDownEvent && input is KeyEventArgs key)
        {
            if (IsAMove(key) && IsFromThisWindow(key.InputSource)) _focus.UserPressedKey();
        }
        else if (input.RoutedEvent == Mouse.PreviewMouseDownEvent && input is MouseButtonEventArgs mouse
                 && IsFromThisWindow(mouse.MouseDevice.ActiveSource)
                 && !(mouse.MouseDevice.DirectlyOver is DependencyObject over && IsInMenu(over)))
            _focus.UserClicked();
    }

    private void OnKeyInTheMessageBody(object sender, KeyEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, MessageBody) && IsAMove(e)) _focus.UserPressedKey();
    }

    private static bool IsAMove(KeyEventArgs e) => FocusIntent.CountsAsMove(e.Key == Key.System ? e.SystemKey : e.Key);

    // An open menu's own window is not this one.
    private bool IsFromThisWindow(PresentationSource? source) =>
        source?.RootVisual is DependencyObject root && ReferenceEquals(GetWindow(root), this);
}
