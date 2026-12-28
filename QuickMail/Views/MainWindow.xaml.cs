using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using MimeKit;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Converts IsRead (bool) to FontWeight: false (unread) = Bold, true (read) = Normal.
/// </summary>
public class BoolToFontWeightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? FontWeights.Normal : FontWeights.Bold;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Converts a bool to a GridLength using a "trueValue|falseValue" parameter, e.g. "*|0" or
/// "Auto|*". Each token is parsed as a GridLength ("*", "Auto", "0", "2*", "200"). Used to swap
/// the message-list and reading-pane row sizes so a message opened in a tab fills the content
/// region instead of appearing as a sliver below the still-visible message list.
/// </summary>
public class BoolToGridLengthConverter : IValueConverter
{
    private static readonly GridLengthConverter _gridLength = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "*|0").Split('|');
        var token = value is true ? parts[0] : parts[^1];
        return (GridLength)_gridLength.ConvertFromString(token)!;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Converts a string to Visibility: empty/null → Collapsed, non-empty → Visible.
/// Used to hide the last sync time status bar item when there's no sync info to display.
/// </summary>
public class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Converts a hex color string (e.g. "#FF8C00") to a SolidColorBrush.
/// Returns Transparent when the string is null or empty (message is unflagged).
/// </summary>
public class StringToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrEmpty(hex))
        {
            try
            {
                var color = (System.Windows.Media.Color)
                    System.Windows.Media.ColorConverter.ConvertFromString(hex);
                return new System.Windows.Media.SolidColorBrush(color);
            }
            catch { }
        }
        return System.Windows.Media.Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class MainWindow : Window, IParksMessageBodyFocus
{
    private readonly MainViewModel _vm;
    private readonly ISendMailService _smtp;
    private readonly IAccountService _accountService;
    private readonly ICredentialService _credentials;
    private readonly IMailService _imap;
    private readonly IOAuthService _oauth;
    private readonly IFeatureGate _featureGate;
    private readonly IProviderCatalog _providerCatalog;
    private readonly IAutoDiscoverService? _autoDiscover;
    private readonly ICommandRegistry _registry;
    private readonly IRowLayoutService? _rowLayoutService;
    private RowFieldsWindow? _rowFieldsWindow;
    private WatchedConversationsWindow? _watchedConversationsWindow;
    // Null in tests that construct MainWindow without it; the manager command no-ops when absent.
    private readonly IWatchService? _watchService;

    // Window that VM announcements should be raised on instead of this one, set only for the
    // duration of a synchronous call made on another window's behalf. See AnnouncementRequested.
    private UIElement? _announceTarget;
    private bool _webViewReady;

    // The last link-menu failure this window put in the status bar, so a later success clears
    // only that and not whatever else has since been reported there.
    private string? _linkMenuStatusText;

    // Lets the link context menu claim the Escape that dismisses it (issue #671).
    private LinkContextMenuSupport.LinkMenuState? _linkMenu;

    // True while the reading pane's message body owns keyboard focus. Tracked rather than derived
    // from Keyboard.FocusedElement, which is null BOTH at startup before any pane has been focused
    // AND whenever Win32 focus sits inside the WebView2's child HWND — the two states this has to
    // tell apart (issue #672).
    private bool _messageBodyHasFocus;

    // Where the user was when they went into a menu, the toolbar or the palette, or pressed a key.
    private readonly CommandOrigin _origin = new();
    private CoreWebView2Environment? _webViewEnvironment;

    // Keeps message windows in one browser process while the reading pane has none (#1481).
    private KeptBrowser? _keptBrowser;

    // True while the reading pane's WebView2 holds that process open. Not _webViewReady, which stays
    // true after the process has crashed and the WebView2 with it.
    private bool _readingPaneHoldsBrowser;

    /// <summary>Pairs the reading pane's navigations with the links the user activated (#728 review).</summary>
    private readonly LinkActivationGate _linkGate = new();

    private readonly TypeAheadPrefixTracker _typeAhead = new();
    private int _messageBodyRenderVersion;

    // Tracks which pane (GetFocusedPaneIndex) was active when the window last deactivated
    // so we can restore focus on re-activation.  -1 = not yet deactivated / unknown.
    private int _paneIndexBeforeDeactivation = -1;

    // Set while OpenCommandPalette puts focus back into the message body itself, so that OnActivated stands
    // aside (#676): the palette's return runs after a chosen command, which may have moved focus or closed the
    // message, and OnActivated's own queued return would race it and could undo where the command put focus.
    private bool _paletteRestoresFocus;

    // Debounces StatusText announcements so rapid per-folder sync updates ("5 messages",
    // "12 messages", …) coalesce into a single final reading by the screen reader.
    private DispatcherTimer? _statusAnnounceTimer;
    private string? _pendingStatusText;
    // Category captured at queue time (issue #317) so delete/archive chatter announces under the
    // MessageAction toggle while sync/loading updates stay Status. Last queued write wins.
    private AnnouncementCategory _pendingStatusCategory = AnnouncementCategory.Status;
    private static readonly TimeSpan StatusAnnounceDebounce = TimeSpan.FromMilliseconds(500);

    // Debounces search result-count announcements so rapid keystrokes coalesce.
    private DispatcherTimer? _searchAnnounceTimer;
    private string? _pendingSearchAnnounceText;
    private static readonly TimeSpan SearchAnnounceDebounce = TimeSpan.FromMilliseconds(300);

    private readonly IContactService _contactService;
    private readonly IRecipientHistory? _recipientHistory;
    private readonly IContactSyncService? _contactSyncService;
    private readonly IGraphCalendarSyncService? _graphCalendarSyncService;
    private readonly IConfigService _configService;
    private readonly ILocalStoreService _localStore;
    private readonly IViewService _viewService;
    private readonly IRuleService _ruleService;
    private readonly IServerRuleService? _serverRuleService;
    private readonly ITemplateService _templateService;
    private readonly IFlagService? _flagService;
    private readonly ICustomDictionaryService? _customDictionary;
    private readonly IThemeService? _themeService;
    private readonly IBugReportService? _bugReportService;
    private readonly ConnectionTruthProbe? _truthProbe;
    private readonly IOutboxService? _outbox;
    private readonly IConnectivityService? _connectivity;
    private readonly INotificationService? _notificationService;

    // ── Close-to-tray / run-in-background ──────────────────────────────────────
    // Created lazily the first time the window hides to the tray; disposed in OnClosed.
    private TrayIconManager? _trayIcon;
    // Set when the user explicitly exits (File > Exit or the tray Exit item) so OnClosing does not
    // divert the close into hide-to-tray.
    private bool _explicitExit;
    // A notification click whose target account was not connected yet (cold start); replayed once
    // StartupConnectCompleted fires. Null when nothing is pending.
    private Services.NotificationActivation? _pendingActivation;

    // Last High Contrast state announced, so an HC transition is announced once
    // with the HC wording and everything else as "Theme changed to …".
    private bool _lastAnnouncedHighContrast;

    // True once InitializeComponent has returned. False for the whole life of a window whose XAML
    // failed to load: its named controls are null and it was never shown.
    private bool _xamlLoaded;

    // The single live Theme Manager, if open. The manager is modeless, so guard
    // against stacking two over the same themes folder — a second open activates
    // the existing one instead of creating a rival that could write concurrently.
    private ThemeManagerWindow? _themeManagerWindow;

    private TutorialViewModel? _tutorialVm;
    private SoundTutorialWindow? _soundTutorialWindow;

    // Tracks open compose windows so they can be explicitly closed when the main window
    // closes. Independent (unowned) windows are not auto-closed by WPF on owner close.
    private readonly List<ComposeWindow> _openComposeWindows = new();
    /// <summary>Set as this window closes for good, not when it only goes to the tray.</summary>
    private bool _closedForGood;

    // Tracks open standalone message windows (MessageOpenMode = Window) for the same reason as
    // compose windows: they are unowned, so WPF does not close them when the main window closes,
    // and a surviving one keeps the process (and single-instance mutex) alive — see OnClosed (#252).
    private readonly List<MessageWindow> _openMessageWindows = new();

    // ── Grouped-message tree controllers ──────────────────────────────────────
    private GroupedMessageTreeController? _convTreeController;
    private GroupedMessageTreeController? _senderTreeController;
    private GroupedMessageTreeController? _toTreeController;

    public MainWindow(
        MainViewModel vm,
        ISendMailService smtp,
        IAccountService accountService,
        ICredentialService credentials,
        IMailService imap,
        IOAuthService oauth,
        ICommandRegistry registry,
        IContactService contactService,
        IConfigService configService,
        ILocalStoreService localStore,
        IViewService viewService,
        IRuleService ruleService,
        ITemplateService templateService,
        IFeatureGate featureGate,
        IFlagService? flagService = null,
        ICustomDictionaryService? customDictionary = null,
        IThemeService? themeService = null,
        IBugReportService? bugReportService = null,
        INotificationService? notificationService = null,
        IContactSyncService? contactSyncService = null,
        IGraphCalendarSyncService? graphCalendarSyncService = null,
        IServerRuleService? serverRuleService = null,
        IProviderCatalog? providerCatalog = null,
        IAutoDiscoverService? autoDiscover = null,
        ConnectionTruthProbe? truthProbe = null,
        IRowLayoutService? rowLayoutService = null,
        IWatchService? watchService = null,
        IOutboxService? outbox = null,
        IConnectivityService? connectivity = null,
        IRecipientHistory? recipientHistory = null)
    {
        _vm = vm;
        _recipientHistory = recipientHistory;
        _watchService = watchService;
        _rowLayoutService = rowLayoutService;
        // Optional so existing test constructions keep compiling; a null catalog falls back to the
        // built-in table, which is a pure lookup with no dependencies of its own.
        _providerCatalog = providerCatalog ?? new ProviderCatalog();
        _autoDiscover = autoDiscover;
        _notificationService = notificationService;
        _smtp = smtp;
        _accountService = accountService;
        _credentials = credentials;
        _imap = imap;
        _oauth = oauth;
        _registry = registry;
        _contactService = contactService;
        _contactSyncService = contactSyncService;
        _graphCalendarSyncService = graphCalendarSyncService;
        _serverRuleService = serverRuleService;
        _configService = configService;
        _localStore = localStore;
        _viewService = viewService;
        _ruleService = ruleService;
        _templateService = templateService;
        _featureGate = featureGate;
        _flagService = flagService;
        _customDictionary = customDictionary;
        _themeService = themeService;
        _bugReportService = bugReportService;

        _truthProbe       = truthProbe;
        _outbox           = outbox;
        _connectivity     = connectivity;
        InitializeComponent();
        _xamlLoaded = true;
        DataContext = vm;
        CommandShortcut.SetRegistry(this, _registry);
        PreviewGotKeyboardFocus += (_, _) => _focusChanges++;
        // The region's own Visibility, not IsVisible: IsVisible also changes when the window hides to the tray, and
        // does not change at all when the region empties while the window is hidden (review of #806).
        SenderAddressRegionVisibility.AddValueChanged(SenderAddressStatusItem, SenderAddressStatusItem_VisibilityChanged);
        WireCalendarColumnFit(); // #547: agenda columns sized to their content

        // Focus moving to the message body, or away from it, is recorded in one place, so no pane
        // handler has to remember to clear it. handledEventsToo is needed for the CLEARING half:
        // focus landing on a control that marks the event handled must still reset the flag, and a
        // flag left set while another pane holds focus is the staleness the guards below reject.
        AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(TrackWhereFocusIs), handledEventsToo: true);
        // The setting half's other source (#1244). GotKeyboardFocus names the body only when something
        // calls Focus() on it (Enter on a message, F6). Tab from the Date field, and the Shift+Tab that
        // comes back in from the account list, go in through WPF's keyboard navigation, which hands focus
        // to the WebView2 with IKeyboardInputSink.TabInto and never gives the host WPF focus, so the flag
        // stayed false while the user was on a link, and Shift+F10 "repaired" focus to the message list.
        // The control raises GotFocus on itself whenever its browser takes focus, however it got there.
        MessageBody.GotFocus += MessageBody_GotFocus;
        // And a third (#1469): a click in the page from another pane. That GotFocus comes while WPF still names
        // the control being left, so it settles nothing; WPF then reports focus lost, to nothing. A turn later
        // Windows can say whether the browser has it.
        AddHandler(UIElement.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.NewFocus is null) Dispatcher.InvokeAsync(NoteFocusLeftForTheMessageBody, DispatcherPriority.Send);
        }), handledEventsToo: true);

        if (_themeService != null)
        {
            _lastAnnouncedHighContrast = _themeService.IsHighContrastActive;
            // Raised on the Dispatcher, never during a modal's nested message loop:
            // settings-driven applies run after the dialog closes (ApplySettings) and
            // OS-driven refreshes are debounced + dispatcher-posted by ThemeService.
            _themeService.ThemeChanged += OnThemeChanged;
            vm.ThemeManagerRequested += (_, _) => OpenThemeManager();
        }

        RowFieldsMenuItem.Click += (_, _) => OpenRowFieldsWindow();

        vm.ExitRequested += RequestExit;
        vm.ExportSettingsRequested += (_, _) => OpenExportSettings();   // #507
        vm.ImportSettingsRequested += (_, _) => OpenImportSettings();
        vm.StartupConnectCompleted += () => Dispatcher.BeginInvoke(TryProcessPendingActivation);
        // Windows logoff/shutdown must exit for real, not hide to tray (otherwise Windows shows the
        // "app is preventing sign-out" screen and force-kills us, leaking the tray icon). Subscribe
        // only when this ctor runs on the Application's own thread — SessionEnding's add accessor is
        // thread-affine and throws otherwise (tests construct MainWindow off the shared Application's
        // thread). CheckAccess() is itself safe to call cross-thread; in production the window is
        // always created on the UI thread, so this is true.
        var app = Application.Current;
        if (app != null && app.CheckAccess())
            app.SessionEnding += (_, e) =>
            {
                _explicitExit = true;
                // A message with nothing unsaved closes without asking while the session ends (#1349).
                if (!e.Cancel) ComposeWindow.SessionEnding = true;
            };
        vm.ComposeRequested += OpenComposeWindow;
        vm.SelectAttachmentsForForwardRequested += attachments => ShowForwardAttachmentDialogAsync(attachments, this);
        // With no accounts yet, Manage Accounts would only be an empty list and a disabled form; every
        // way in (toolbar, File menu, palette) goes to Add Account instead, as first run does (#834).
        vm.ManageAccountsRequested += () => { if (_vm.Accounts.Count == 0) OpenFirstAccountSetup(); else OpenAccountManager(); };
        vm.OpenAccountSettingsRequested += OpenAccountManagerForAccount;
        // It can come late, after a question answered over another window, so it never pulls focus into a message.
        vm.MessageListFocusRequested += () => { if (_vm.IsMessageListAreaVisible) ReturnFocusToMessageList(); };
        // Never out of another window, such as a reply being written, nor after a move out of a menu or the toolbar.
        vm.MessagePanelFocusRequested += afterMove => Dispatcher.InvokeAsync(() =>
        {
            if (!IsActive || (afterMove && (InputManager.Current.IsInMenuMode || IsMenuOrToolbarFocused()))) return;
            FocusActiveMessagePanel();
        }, DispatcherPriority.Input);
        // In Tab mode the list's tab is active before this window exists to hear of it.
        TabStrip.Loaded += (_, _) => SelectActiveTabInStrip();
        // A tab that closes because its message has gone leaves focus on the bare strip, where the arrow keys do
        // nothing, unless it has gone to the list by then: put it on the active tab, or on the list if there is none.
        vm.OpenTabs.CollectionChanged += (_, e) =>
        {
            if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Remove || !_vm.IsLeavingTabWithoutFocus || !TabStrip.IsKeyboardFocusWithin) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsActive || !(TabStrip.IsKeyboardFocused || Keyboard.FocusedElement is null or Window)) return;
                if (_vm.ActiveTab != null) FocusActiveTabStripItem();
                else FocusActiveMessagePanel();
            }, DispatcherPriority.Background);
        };
        // An opened .eml file or attached email (#939) gets its own message window.
        vm.OpenedMessageRequested += detail => OpenMessageInNewWindow(detail, detail);
        vm.MessageListFocusNowRequested += FocusSelectedMessageRowNow;
        vm.MessageListHasFocusQuery += () => IsActive && MessageList.IsKeyboardFocusWithin;
        vm.ReadingPaneHasFocusQuery += () => IsActive && IsReadingPaneFocused;
        vm.SidePaneHasFocusQuery += IsFocusInSidePane;
        // Normally the main window is where a VM announcement belongs. _announceTarget redirects it
        // for the duration of a call made on behalf of another window — a UIA notification raised on
        // a background window's peer is not what the user is looking at.
        vm.AnnouncementRequested += (_, args) =>
            AccessibilityHelper.Announce(_announceTarget ?? this, args.Text,
                                         interrupt: true, category: args.Category);
        vm.QueuedAnnouncementRequested += (_, args) =>
            AccessibilityHelper.Announce(_announceTarget ?? this, args.Text,
                                         interrupt: false, category: args.Category);
        vm.OpenInviteCardStatus += OnOpenInviteCardStatus;
        vm.LoadedMessagesRenamed += OnLoadedMessagesRenamed;   // #1083: message windows follow
        vm.FolderRenamed += OnFolderRenamed;   // and the Rules window
        // #1083: a rename from the modeless Rename Folder window can finish while a modal dialog is
        // open. The ViewModel then defers the tree rebuild, and it is committed here once the last
        // modal loop has ended, the way each folder picker's caller commits its own.
        vm.IsModalDialogOpen = () => ComponentDispatcher.IsThreadModal;
        ComponentDispatcher.LeaveThreadModal += OnLeaveThreadModal;
        vm.SearchRequested += (_, _) => OpenSearch();
        vm.SaveViewRequested    += (_, _) => OpenViewManager(createMode: true);
        vm.ManageViewsRequested += (_, _) => OpenViewManager(createMode: false);
        vm.SavedViewsChanged    += (_, _) => RebuildViewsMenu();
        vm.PropertyChanged      += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveView))
                UpdateViewMenuCheckmarks();
        };
        vm.FlagDefinitions.CollectionChanged += (_, _) => RebuildFlagSubmenuItems();
        FilterFlaggedItem.SubmenuOpened += (_, _) => UpdateFlagSubmenuChecks();

        // The toolbar's choice menus open on the choice in effect, the way the address book's Filter
        // menu does, rather than on their first item (#693).
        if (SyncRangeButton.ContextMenu is { } syncRangeMenu)
            ContextMenuInitialFocus.SetInitialItem(syncRangeMenu, ContextMenuInitialFocus.CheckedItem);
        if (ViewModeButton.ContextMenu is { } viewModeMenu)
            ContextMenuInitialFocus.SetInitialItem(viewModeMenu, ContextMenuInitialFocus.CheckedItem);

        ((ContextMenu)FindResource("MessageContextMenu")).Opened          += (_, _) => RebuildMessageContextFlagsSubmenu();
        var messageMenu = (ContextMenu)FindResource("MessageContextMenu");
        _createRuleSeparator = messageMenu.Items.OfType<Separator>().FirstOrDefault(s => Equals(s.Tag, "CreateRuleSeparator"));
        _createRuleItem      = messageMenu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Tag, "CreateRuleItem"));
        _createRuleIndex     = _createRuleSeparator is null ? 0 : messageMenu.Items.IndexOf(_createRuleSeparator);
        messageMenu.Opened += (_, _) => OfferCreateRuleItem();
        // Decide as the selection moves too, so the menu is already right before it opens. Opened may well
        // suffice on its own, running on the UI thread as the menu opens; this is insurance. Opened also
        // stays the backstop for anything that changes the answer without raising CanExecuteChanged.
        vm.CreateRuleFromMessageCommand.CanExecuteChanged += (_, _) =>
        {
            if (Dispatcher.CheckAccess()) ApplyCreateRuleOffer();
        };
        ((ContextMenu)FindResource("ConversationGroupContextMenu")).Opened += (_, _) => RebuildConversationContextFlagsSubmenu();
        ((ContextMenu)FindResource("SenderGroupContextMenu")).Opened       += (_, _) => RebuildSenderContextFlagsSubmenu();
        ((ContextMenu)FindResource("ToGroupContextMenu")).Opened           += (_, _) => RebuildToContextFlagsSubmenu();
        vm.ConfirmationRequested = (message, title) =>
            SafeModal.MessageBox(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
            == MessageBoxResult.Yes;
        // No is the default here, and the box is owned so it cannot open behind another window: the
        // question can come a server round trip after the key press (#999). These three can be asked
        // for from a message window, so they are owned by the window the user is in (OwnerFor), which
        // gets focus back when they close, rather than by this one.
        vm.DestructiveConfirmationRequested = (message, title) =>
            SafeModal.MessageBox(SafeModal.OwnerFor(this), message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                            MessageBoxResult.No)
            == MessageBoxResult.Yes;
        // Delete Folder's refusals (#1274): an OK box, with the Warning icon the Manage Accounts refusal
        // uses (#1132). Owned like the question above: the Trash refusal comes a server round trip
        // after the key press, by when the user may be in a message window. Otherwise that is this
        // window, the one whose folder tree the command came from; when the box closes, Windows
        // reactivates it and WPF gives focus back to the tree item it was on, which keeps it
        // (FolderList_GotKeyboardFocus, #1273).
        // Empty Trash goes by the folder tree's selection from the key, the menu, the toolbar and the
        // palette alike, when the tree is where the user was (#1278).
        vm.FolderTreePlaceRequested = () => (_origin.Current == FocusPlace.FolderTree, FolderList.SelectedItem as FolderTreeNode);
        vm.FolderTreeHoldsFocusRequested = IsFolderTreeLogicallyFocused;
        vm.InformationRequested = (message, title) =>
            SafeModal.MessageBox(SafeModal.OwnerFor(this), message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        // Win32 file dialogs are View-layer (CLAUDE.md MVVM rules); the VM requests a
        // path and the View owns the dialog.
        vm.SaveFilePathRequested = suggestedName =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = suggestedName,
                Title    = "Save Attachment",
            };
            return SafeModal.ShowDialog(dlg, SafeModal.OwnerFor(this)) == true ? dlg.FileName : null;
        };
        vm.SaveFolderPathRequested = title =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
            return SafeModal.ShowDialog(dlg, SafeModal.OwnerFor(this)) == true ? dlg.FolderName : null;
        };
        vm.RulesManagerRequested += (_, _) => OpenRulesManager();
        vm.CreateRuleFromMessageRequested += (_, template) => OpenRulesManager(template);
        vm.TutorialRequested += (_, _) => ShowTutorial();
        vm.SoundTutorialRequested += (_, _) => ShowSoundTutorial();
        vm.UpdateDialogRequested += (_, info) =>
        {
            var dialog = new UpdateDialog(info.Version, info.WhatsNewUrl, vm.RestartToUpdateAsync)
            {
                Owner = this,
            };
            SafeModal.ShowDialog(dialog);
            // Only reached when the dialog was dismissed (restart exits the process).
            // WPF's return-to-owner focus is unreliable; land in the message list explicitly.
            FocusActiveMessagePanel();
        };
        vm.UpdateInstalledDialogRequested += (_, info) =>
        {
            var dialog = new UpdateInstalledDialog(info.Version, info.WhatsNewUrl)
            {
                Owner = this,
            };
            SafeModal.ShowDialog(dialog);
            FocusActiveMessagePanel();
        };
        vm.DesktopShortcutOfferRequested += (_, _) =>
        {
            // Default is No, mirroring the old installer's unchecked desktop-icon option.
            var choice = SafeModal.MessageBox(this,
                "Add a desktop shortcut for QuickMail?\n\nYou can change this anytime in Settings, on the General page.",
                "QuickMail",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            vm.ApplyDesktopShortcutChoice(choice == MessageBoxResult.Yes);
            // Same unreliable return-to-owner focus as the update dialogs below.
            FocusActiveMessagePanel();
        };
        vm.AboutRequested += (_, _) => ShowAboutDialog();
        vm.ReportBugRequested += (_, _) => ShowReportBugWindow();
        vm.AdminConsentRequested += (_, _) => ShowAdminConsentWindow();
        vm.ConnectionDiagnosticsRequested += (_, _) => ShowConnectionDiagnosticsWindow();
        vm.PropertiesRequested += propertiesVm =>
        {
            var win = new PropertiesWindow(propertiesVm) { Owner = this };
            SafeModal.ShowDialog(win);
        };

        vm.TabPromoteToWindowRequested += PromoteTabToWindow;

        // Calendar list subscriptions
        vm.CalendarPaneFocusRequested += () => Dispatcher.InvokeAsync(
            () => FocusCalendarList(), System.Windows.Threading.DispatcherPriority.Input);
        if (vm.CalendarVm != null)
        {
            vm.CalendarVm.AnnouncementRequested += (text, category) =>
                AccessibilityHelper.Announce(this, text, interrupt: true, category: category);
            vm.CalendarVm.OpenSourceMessageRequested += (accountId, folder, messageId) =>
                vm.OpenCalendarSourceMessage(accountId, folder, messageId);
            vm.CalendarVm.EditorRequested += OpenEventEditor;
            vm.CalendarVm.GoToDateRequested += OpenGoToDateDialog;
            vm.CalendarVm.DeleteConfirmRequested += ConfirmDeleteAppointment;
            vm.CalendarVm.RecurringDeleteConfirmRequested += ConfirmDeleteRecurring;
            vm.CalendarVm.ListFocusRequested += () =>
                Dispatcher.InvokeAsync(FocusCalendarList, DispatcherPriority.Input);
            vm.CalendarVm.ExportRequested += SaveAppointmentIcs;
            vm.CalendarVm.ImportRequested += ImportCalendarFiles;
        }

        vm.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveTab))
            {
                SelectActiveTabInStrip();
                await OnActiveTabChangedAsync();
            }

            if (e.PropertyName == nameof(MainViewModel.IsMessageOpen) && !_vm.IsMessageOpen) _origin.MessageClosed();
            if (e.PropertyName == nameof(MainViewModel.IsMessageOpen) && !_vm.IsMessageOpen && _webViewReady)
                MessageBody.CoreWebView2.NavigateToString("<html><body></body></html>");

            // Lazy-initialize the reading pane WebView2 the first time the user switches
            // away from Window mode (the HWND was intentionally skipped at startup).
            if (e.PropertyName == nameof(MainViewModel.MessageOpenMode)
                && _vm.MessageOpenMode != MessageOpenMode.Window
                && !_webViewReady
                && _webViewEnvironment != null)
                _ = InitReadingPaneWebViewAsync();
        };

        // Where the user is in a grouped tree, read while the tree still holds the old groups. By the
        // time PropertyChanged runs the binding has already replaced them, so the old index was -1.
        vm.PropertyChanging += (_, e) =>
        {
            var tree = e.PropertyName switch
            {
                nameof(MainViewModel.Conversations) => ConversationTree,
                nameof(MainViewModel.SenderGroups)  => SenderGroupTree,
                nameof(MainViewModel.ToGroups)      => ToGroupTree,
                _ => null,
            };
            // No selection means the previous rebuild's restore has not run yet (mail arriving quickly):
            // the place it is restoring is still the user's place, so keep it.
            if (tree?.SelectedItem != null)
                _placeBeforeRebuild = new GroupedTreePlace(tree, _vm.SelectedFolder, tree.SelectedItem,
                    GroupedPlace.IndexOf(tree.Items.Cast<object>().ToList(), tree.SelectedItem));
        };

        // Re-focus the active message panel whenever the message collections are replaced
        // (happens after Refresh, Load More, folder changes, and view-mode switches).
        //
        // Conversations/SenderGroups use FocusTreeSelectedOrFirst rather than the old
        // FocusActiveMessagePanel so they enqueue exactly one dispatcher item (Y1').
        // LandOnX registers its own item (Y2) after this handler fires, so Y2 always
        // runs last and wins — the correct post-delete focus position is preserved.
        vm.PropertyChanged += (_, e) =>
        {
            // #719: a rebuild that finds focus in the folder tree, the account list or the status
            // bar, with the same folder still open, is background work — a sync, a removal the
            // server reported, F5 — and keeps focus where the user is. A different folder means the
            // user went somewhere (Enter or a click on a folder, a saved-view hotkey), and focus
            // follows it into the list as it always has.
            var sameFolderRebuild = e.PropertyName is nameof(MainViewModel.Messages) or nameof(MainViewModel.Conversations)
                                 or nameof(MainViewModel.SenderGroups) or nameof(MainViewModel.ToGroups)
                             && IsSameFolderAsLastRebuild();
            var stayInSidePane = sameFolderRebuild && IsFocusInSidePane() && _keyboardNavigationsPending == 0;

            // A replacement that is keeping the user's row. Once the new rows are laid out, WPF focuses
            // whichever row sits at the old focused index, and focusing a row selects it, so the row the
            // view model kept loses to its neighbour. That happens after an Input-priority operation
            // queued here would run (measured), so this runs at Background, after every focus move
            // queued below, and has the last word.
            if (e.PropertyName == nameof(MainViewModel.Messages) && vm.RowKeptByReplacement is { } kept)
            {
                var keysBefore = _messageListKeyPresses;
                Dispatcher.InvokeAsync(() =>
                {
                    if (keysBefore != _messageListKeyPresses) return;   // the user has moved on themselves
                    if (ReferenceEquals(MessageList.SelectedItem, kept) || !MessageList.Items.Contains(kept)) return;
                    LogService.Debug("[FOCUS] Replacement moved the selection; putting it back on the kept row");
                    MessageList.SelectedItem = kept;
                    if (IsActive && MessageList.IsKeyboardFocusWithin) FocusSelectedMessageRowNow();
                }, DispatcherPriority.Background);
            }

            if (e.PropertyName == nameof(MainViewModel.Messages) && IsActive)
            {
                LogService.Debug($"[FOCUS] PropChanged:Messages viewMode={_vm.ViewMode} {FocusInfo()}");
                if (IsMenuOrToolbarFocused())
                {
                    LogService.Debug("[FOCUS]   → skipped (menu/toolbar has focus)");
                }
                else if (vm.IsReplacingInBackground && vm.IsMessagesView && !MessageList.IsKeyboardFocusWithin)
                {
                    // Mail arrived in bulk, or a server search answered, while the user is elsewhere.
                    LogService.Debug("[FOCUS]   → skipped (background replacement, focus not in the list)");
                }
                else if (_vm.IsMessageOpen || _vm.IsMessageOpenInWindow)
                {
                    // Reading pane is open (or a message window is open) — the message
                    // collection changed but focus must not move.
                    LogService.Debug("[FOCUS]   → skipped (reading pane open)");
                }
                else if (stayInSidePane)
                {
                    LogService.Debug("[FOCUS]   → background rebuild, focus in a side pane; stays there");
                }
                else if (sameFolderRebuild && !vm.IsMessagesView)
                {
                    // The grouped tree is about to be rebuilt too, and its own branch below puts the
                    // user back on the group they were on rather than the top one.
                    LogService.Debug("[FOCUS]   → reload of a grouped view; its rebuild keeps the place");
                }
                else if (vm.IsConversationsView)
                {
                    LogService.Debug("[FOCUS]   → LandOnConversationAfterRebuild(0)");
                    LandOnConversationAfterRebuild(0);
                }
                else if (vm.IsFromView)
                {
                    LogService.Debug("[FOCUS]   → LandOnSenderGroupAfterRebuild(0)");
                    LandOnSenderGroupAfterRebuild(0);
                }
                else if (vm.IsToView)
                {
                    LogService.Debug("[FOCUS]   → LandOnToGroupAfterRebuild(0)");
                    LandOnToGroupAfterRebuild(0);
                }
                else
                {
                    LogService.Debug("[FOCUS]   → FocusActiveMessagePanel (dispatched)");
                    // Park focus on the ListView so the rebuild can't null out Keyboard.FocusedElement and cause Shift+F10 to fall through to the Win32 system menu.
                    if (MessageList.IsKeyboardFocusWithin)
                        MessageList.Focus();
                    Dispatcher.InvokeAsync(FocusActiveMessagePanel, DispatcherPriority.Input);
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.Conversations) && vm.IsConversationsView)
            {
                if (IsMenuOrToolbarFocused())
                {
                    LogService.Debug("[FOCUS] PropChanged:Conversations skipped (menu/toolbar has focus)");
                    RestoreGroupedPlace(ConversationTree, takeFocus: false);
                }
                else if (_vm.IsMessageOpen)
                {
                    // Reading pane is open — a background sync rebuilt the Conversations
                    // collection but focus must stay in the reading pane.
                    LogService.Debug("[FOCUS] PropChanged:Conversations skipped (reading pane open)");
                    RestoreGroupedPlace(ConversationTree, takeFocus: false);
                }
                else
                {
                    // With focus in another pane (#719) or another window, the tree keeps its place
                    // but focus stays with the user.
                    var takeFocus = IsActive && !stayInSidePane;
                    LogService.Debug($"[FOCUS] PropChanged:Conversations convCount={vm.Conversations.Count} takeFocus={takeFocus} {FocusInfo()}");
                    RestoreGroupedPlace(ConversationTree, takeFocus);
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.SenderGroups) && vm.IsFromView)
            {
                if (IsMenuOrToolbarFocused())
                {
                    LogService.Debug("[FOCUS] PropChanged:SenderGroups skipped (menu/toolbar has focus)");
                    RestoreGroupedPlace(SenderGroupTree, takeFocus: false);
                }
                else if (_vm.IsMessageOpen)
                {
                    // Reading pane is open — a background sync rebuilt the SenderGroups
                    // collection but focus must stay in the reading pane.
                    LogService.Debug("[FOCUS] PropChanged:SenderGroups skipped (reading pane open)");
                    RestoreGroupedPlace(SenderGroupTree, takeFocus: false);
                }
                else
                {
                    // With focus in another pane (#719) or another window, the tree keeps its place
                    // but focus stays with the user.
                    var takeFocus = IsActive && !stayInSidePane;
                    LogService.Debug($"[FOCUS] PropChanged:SenderGroups grpCount={vm.SenderGroups.Count} takeFocus={takeFocus} {FocusInfo()}");
                    RestoreGroupedPlace(SenderGroupTree, takeFocus);
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.ToGroups) && vm.IsToView)
            {
                if (IsMenuOrToolbarFocused())
                {
                    LogService.Debug("[FOCUS] PropChanged:ToGroups skipped (menu/toolbar has focus)");
                    RestoreGroupedPlace(ToGroupTree, takeFocus: false);
                }
                else if (_vm.IsMessageOpen)
                {
                    // Reading pane is open — a background sync rebuilt the ToGroups
                    // collection but focus must stay in the reading pane.
                    LogService.Debug("[FOCUS] PropChanged:ToGroups skipped (reading pane open)");
                    RestoreGroupedPlace(ToGroupTree, takeFocus: false);
                }
                else
                {
                    // With focus in another pane (#719) or another window, the tree keeps its place
                    // but focus stays with the user.
                    var takeFocus = IsActive && !stayInSidePane;
                    LogService.Debug($"[FOCUS] PropChanged:ToGroups grpCount={vm.ToGroups.Count} takeFocus={takeFocus} {FocusInfo()}");
                    RestoreGroupedPlace(ToGroupTree, takeFocus);
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.ViewMode))
            {
                LogService.Debug($"[FOCUS] ViewMode → {vm.ViewMode} {FocusInfo()}");
                _placeBeforeRebuild = null;   // a different view of the mail starts at its top
                if (!IsMenuOrToolbarFocused() && ShouldRestoreMessagePanelFocusAfterViewModeChange())
                {
                    LogService.Debug("[FOCUS]   → FocusActiveMessagePanel (view mode change)");
                    Dispatcher.InvokeAsync(FocusActiveMessagePanel, DispatcherPriority.Input);
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.SelectedFolder) ||
                     e.PropertyName == nameof(MainViewModel.FolderTree))
            {
                var changed = e.PropertyName;
                // A folder refresh raises SelectedFolder for the same folder, usually the same object
                // (the cache merges listings into its models); only a change of folder is somewhere
                // the tree should follow.
                var sameFolder = e.PropertyName == nameof(MainViewModel.SelectedFolder)
                                 && IsSameFolder(_treeSyncedFolder, vm.SelectedFolder);
                _treeSyncedFolder = vm.SelectedFolder;
                Dispatcher.InvokeAsync(() =>
                {
                    // Not for a refresh while the user is in the tree (#719). Selecting a
                    // TreeViewItem in a tree that has keyboard focus also focuses it, so following
                    // the open folder here pulled focus off the folder being arrowed onto and onto
                    // the open one ("All Mail") whenever a sync raised SelectedFolder. The tree
                    // follows the open folder again the next time focus comes into it
                    // (FolderList_GotKeyboardFocus). The same while a question or a menu opened from
                    // the tree has focus for a moment: the window's logical focus is still on the
                    // item, and focus goes back to it when that closes.
                    if (sameFolder && IsFolderTreeLogicallyFocused() && FolderList.SelectedItem is FolderTreeNode)
                    {
                        LogService.Debug($"[FOCUS] folder tree sync skipped ({changed}) — focus is in the tree");
                        return;
                    }
                    SyncFolderTreeSelection(false);
                }, DispatcherPriority.Input);
            }

            if (e.PropertyName == nameof(MainViewModel.StatusText) && !string.IsNullOrEmpty(vm.StatusText))
                QueueStatusAnnounce(vm.StatusText, vm.StatusAnnouncementCategory);

            if (e.PropertyName == nameof(MainViewModel.SearchAnnouncement) && !string.IsNullOrEmpty(vm.SearchAnnouncement))
                QueueSearchAnnounce(vm.SearchAnnouncement);
        };

        PreviewKeyDown += OnWindowKeyDown;
        ContextMenuOpening += OnWindowContextMenuOpening;
        MainStatusBar.PreviewKeyDown += StatusBar_PreviewKeyDown;
        Loaded      += OnLoaded;
        Deactivated += OnDeactivated;
        Activated   += OnActivated;

        // Debug: trace every SelectionChanged on the message list so we can see
        // when and why the selection is reset (only fires when /debug is active).
        MessageList.SelectionChanged += (_, args) =>
        {
            LogService.Debug(
                $"MessageList.SelectionChanged — added:{args.AddedItems.Count} removed:{args.RemovedItems.Count} " +
                $"total selected:{MessageList.SelectedItems.Count} " +
                $"focusedEl:{Keyboard.FocusedElement?.GetType().Name ?? "null"}");
        };

        // AutomationProperties.Name is set on each ListViewItem via ItemContainerStyle,
        // so WPF's built-in UIA focus events announce the selected message without a
        // separate notification event here.

        // ── Focus-enter / focus-leave traces for every message panel ────────────
        MessageList.GotKeyboardFocus       += (_, e) => LogService.Debug($"[FOCUS] GotFocus  MsgList   from={e.OldFocus?.GetType().Name ?? "null"}");
        MessageList.LostKeyboardFocus      += (_, e) => LogService.Debug($"[FOCUS] LostFocus MsgList   to={e.NewFocus?.GetType().Name ?? "null"}");
        ConversationTree.GotKeyboardFocus  += (_, e) => LogService.Debug($"[FOCUS] GotFocus  ConvTree  from={e.OldFocus?.GetType().Name ?? "null"} selectedItem={ConversationTree.SelectedItem?.GetType().Name ?? "null"}");
        ConversationTree.LostKeyboardFocus += (_, e) => LogService.Debug($"[FOCUS] LostFocus ConvTree  to={e.NewFocus?.GetType().Name ?? "null"}");
        SenderGroupTree.GotKeyboardFocus   += (_, e) => LogService.Debug($"[FOCUS] GotFocus  SenderTree from={e.OldFocus?.GetType().Name ?? "null"} selectedItem={SenderGroupTree.SelectedItem?.GetType().Name ?? "null"}");
        SenderGroupTree.LostKeyboardFocus  += (_, e) => LogService.Debug($"[FOCUS] LostFocus SenderTree to={e.NewFocus?.GetType().Name ?? "null"}");

        // ── Grouped-message tree controllers ──────────────────────────────────
        _convTreeController = new GroupedMessageTreeController(
            ConversationTree, _vm, "ConvTree",
            () => GetVisibleConversationItems(_vm.Conversations),
            TryHandleMessageTreeTypeAhead);

        _senderTreeController = new GroupedMessageTreeController(
            SenderGroupTree, _vm, "SenderTree",
            () => GetVisibleSenderItems(_vm.SenderGroups),
            TryHandleMessageTreeTypeAhead);

        _toTreeController = new GroupedMessageTreeController(
            ToGroupTree, _vm, "ToTree",
            () => GetVisibleSenderItems(_vm.ToGroups),
            TryHandleMessageTreeTypeAhead);
    }

    /// <summary>
    /// Restores the window from minimized and brings it to the foreground. Called when the user
    /// clicks a new-mail toast. WPF's <see cref="Window.Activate"/> alone does not reliably steal
    /// foreground from another app, so the window handle is pushed forward via Win32 as well.
    /// </summary>
    public void RestoreAndActivate()
    {
        try
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            WindowForeground.BringToFront(this);
        }
        catch (Exception ex)
        {
            LogService.Debug($"RestoreAndActivate: {ex.Message}");
        }
    }

    // ── Close-to-tray / run-in-background ──────────────────────────────────────

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // A window whose XAML never finished loading (a start that failed, #1117) is closed by
        // Application.Shutdown like any other. It has no tray icon to hide to and none of its
        // named controls exist, so none of the close handling below applies.
        if (!_xamlLoaded) { base.OnClosing(e); return; }

        // When close-to-tray is enabled, a normal window close hides to the notification area
        // instead of exiting so the new-mail watchers keep running. An explicit exit (File > Exit
        // or the tray Exit item) sets _explicitExit and falls through to a real close.
        var cfg = _configService.Load();
        if (cfg.CloseToTray && !_explicitExit)
        {
            e.Cancel = true;
            HideToTray(cfg);
            return;
        }
        // A real close with messages open, or still being cleaned up, goes the way File, Exit does
        // (#1323, #1349): each is asked about in turn, and the app waits for their saves and clean-up
        // before it ends. Closing them from OnClosed instead let the process end under that work.
        if (!_explicitExit && (_exitInProgress || HasComposeWorkForExit()))
        {
            e.Cancel = true;
            // After this handler returns: the questions are modal, and must not run inside Closing.
            if (!_exitInProgress) Dispatcher.BeginInvoke(new Action(RequestExit));
            return;
        }
        base.OnClosing(e);
    }

    private void HideToTray(Models.ConfigModel cfg)
    {
        _trayIcon ??= new TrayIconManager(onOpen: RestoreFromTray, onExit: RequestExit);
        _trayIcon.Show();
        Hide();

        // One-time hint so the app doesn't silently vanish. Delivered as a toast (announced natively
        // by screen readers), not baked into any control.
        if (!cfg.TrayHintShown)
        {
            _notificationService?.ShowInfo(
                "QuickMail is still running",
                "QuickMail is in the notification area. Open it from the tray icon or a new-mail " +
                "notification, or right-click the tray icon and choose Exit to quit.",
                silent: _vm.Sounds?.SilencesToasts == true);
            cfg.TrayHintShown = true;
            _configService.Save(cfg);
        }
    }

    // Invoked on the UI thread from the tray icon (activate or the Open item) and from App when
    // a second launch of the same profile signals the running instance to come forward.
    public void RestoreFromTray()
    {
        RestoreAndActivate();
        _trayIcon?.Hide(); // tray icon is only shown while the window is hidden
    }

    // Invoked from File > Exit (vm.ExitRequested) and the tray Exit item. Closes the compose windows
    // first, one at a time, each asking "Save Draft?" as it would on its own (#1323), and waits for
    // their saves and clean-up. Then flags an explicit exit so OnClosing performs a real close, and
    // shuts the app down. Cancel at any question stops the exit there.
    //
    // Shutdown closes every window with its Cancel ignored, so a compose window still saving when it
    // ran was closed from under its save, which then called Close on a window already closing (an
    // "unexpected error"), and the shutdown's own close asked the question a second time.
    private async void RequestExit()
    {
        if (_exitInProgress) return;
        _exitInProgress = true;
        try
        {
            // Let the menu item or key that asked for exit finish first. A File menu still closing
            // hands activation back to this window, over the first "Save Draft?" question, which
            // then sits behind it with focus in the message list.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (!await CloseComposeWindowsForExitAsync())
            {
                _exitInProgress = false;
                return;
            }
        }
        catch (Exception ex)
        {
            // Closing them ourselves is a courtesy; the shutdown below closes whatever is left.
            LogService.Log("Exit: closing the compose windows first failed", ex);
        }
        _explicitExit = true;
        Application.Current.Shutdown();
    }

    private bool _exitInProgress;

    /// <summary>How long exit waits for closed compose windows' draft clean-up (#1349).</summary>
    private static readonly TimeSpan ComposeCloseWorkWait = TimeSpan.FromSeconds(20);

    /// <summary>Compose windows closed with clean-up still running: see <see cref="ComposeWindow.PendingCloseWork"/>.</summary>
    private readonly List<ComposeWindow> _closingComposeWindows = new();

    /// <summary>True while a compose window is open, or a closed one is still cleaning up.</summary>
    private bool HasComposeWorkForExit()
    {
        _closingComposeWindows.RemoveAll(w => w.PendingCloseWork.IsCompleted);
        return _openComposeWindows.Count > 0 || _closingComposeWindows.Count > 0;
    }

    /// <summary>
    /// Closes each open compose window, waiting for each to close or be kept open, then waits
    /// (bounded) for the server clean-up closed ones started. Goes round again for any opened in
    /// the meantime. False when one was kept open.
    /// </summary>
    private async Task<bool> CloseComposeWindowsForExitAsync()
    {
        // The limit runs from when exit starts waiting, not from the first question: time spent
        // answering "Save Draft?" is not clean-up time.
        DateTime? deadline = null;
        var announced = false;
        // A few rounds at most: one that closed nothing must not spin the UI thread.
        for (var round = 0; round < 5 && HasComposeWorkForExit(); round++)
        {
            foreach (var window in _openComposeWindows.ToList())
            {
                if (!await window.CloseForExitAsync())
                    return false;
            }
            if (_closingComposeWindows.Count == 0) continue;
            deadline ??= DateTime.UtcNow + ComposeCloseWorkWait;
            var work = Task.WhenAll(_closingComposeWindows.Select(w => w.PendingCloseWork));
            // Silent when it is quick; said once when it is not (#1349). Only when a message was
            // discarded: after Yes or a clean close the wait is not removing anything the user threw away.
            var finished = await ExitWait.WaitAsync(work, announced ? TimeSpan.MaxValue : ExitWait.NoticeAfter,
                deadline.Value - DateTime.UtcNow, () =>
                {
                    if (!_closingComposeWindows.Any(w => w.DraftsDiscarded)) return;
                    announced = true;
                    AccessibilityHelper.Announce(this, "Removing discarded drafts", category: AnnouncementCategory.Status);
                });
            if (!finished)
            {
                // A save that never answers (#781) must not hold every later exit too.
                LogService.Log("Exit: draft clean-up after closing a message did not finish in time");
                _closingComposeWindows.Clear();
                break;
            }
        }
        return true;
    }

    /// <summary>
    /// What every compose window the main window opens is wired with: its commands that reach back
    /// here, its place in the open list, and the clean-up exit waits for.
    /// </summary>
    private void TrackComposeWindow(ComposeViewModel composeVm, ComposeWindow window)
    {
        composeVm.NewMessageAction = _vm.NewMessageFrom;   // Ctrl+N (#1350)
        composeVm.ForgetCachedDraftAction = _vm.ForgetRemovedDraftAsync;   // #1349
        composeVm.CloseRequested += window.Close;
        // Closing it hands activation back to the window the user opened it from.
        // During exit the next question, not the main window, is where focus goes.
        ReturnToOpener.Attach(window, SafeModal.ActiveWindow(), this, () => _closedForGood || _exitInProgress);
        _openComposeWindows.Add(window);
        window.Closed += (_, _) =>
        {
            _openComposeWindows.Remove(window);
            if (!window.PendingCloseWork.IsCompleted) _closingComposeWindows.Add(window);
        };
    }

    /// <summary>
    /// Handles a clicked new-mail toast: brings the window forward, then opens the message it
    /// referenced (deferring until the account is connected if the click cold-started the app).
    /// Called on the UI thread by App from <see cref="INotificationService.Activated"/>.
    /// </summary>
    public void HandleNotificationActivation(Services.NotificationActivation act)
    {
        // During a quiet start (#770), a toast that opens a message supersedes the held-back focus
        // and startup notices (see QuietStartGate). Before the restore, so its activation finds
        // nothing to run.
        if (_quietStartGate is not null && OpensMessage(act))
        {
            _quietStartGate.Supersede();
            Activated -= OnQuietStartActivated;
            // The startup work will not run now, so boxes for email files that did not open stop waiting for it.
            if (_emailFileFailures.StartupWorkStarting())
                Dispatcher.BeginInvoke(ShowPendingEmailFileOpenFailures, System.Windows.Threading.DispatcherPriority.Background);
        }
        RestoreFromTray();
        _pendingActivation = act;
        TryProcessPendingActivation();
    }

    private static bool OpensMessage(Services.NotificationActivation act) =>
        !string.IsNullOrEmpty(act.MessageId) && !string.IsNullOrEmpty(act.Folder) && act.AccountId != Guid.Empty;

    private void TryProcessPendingActivation()
    {
        var act = _pendingActivation;
        if (act is null) return;

        // No single target (the "N new messages" toast) or malformed args: the window is already
        // foregrounded, nothing more to open.
        if (string.IsNullOrEmpty(act.MessageId) || string.IsNullOrEmpty(act.Folder) || act.AccountId == Guid.Empty)
        {
            _pendingActivation = null;
            return;
        }

        // Cold start: the account isn't connected yet, so a detail fetch would fail. Keep it pending;
        // StartupConnectCompleted re-runs this once the account is reachable.
        if (!_vm.IsAccountReady(act.AccountId)) return;

        _pendingActivation = null;
        _ = ReportOpenFailureAsync(OpenMessageByIdentityAsync(act.AccountId, act.Folder, act.MessageId), "message");
    }

    /// <summary>
    /// Opens a message identified by (account, folder, id) in the user's configured MessageOpenMode.
    /// Mirrors <see cref="OpenMessageFromListAsync"/>'s mode routing but without its drafts check —
    /// a notification always targets an inbox message. <see cref="MainViewModel.SelectMessageAsync"/>
    /// fetches the detail by id (cache or IMAP), so the message need not be in the loaded list.
    /// </summary>
    private async Task OpenMessageByIdentityAsync(Guid accountId, string folder, string messageId)
    {
        // Prefer the real row from the loaded list when it's there: opening it then propagates
        // read-state to the visible row (clears the unread styling) and gives Window-mode Prev/Next
        // the correct surrounding list. Fall back to a stub when the message isn't currently loaded
        // (a different folder is selected); SelectMessageAsync still fetches its detail by id.
        var summary = _vm.Messages.FirstOrDefault(m =>
                          m.AccountId == accountId &&
                          string.Equals(m.FolderName, folder, StringComparison.OrdinalIgnoreCase) &&
                          m.MessageId == messageId)
                      ?? new MailMessageSummary
                      {
                          AccountId  = accountId,
                          FolderName = folder,
                          MessageId  = messageId,
                      };

        switch (_vm.MessageOpenMode)
        {
            case MessageOpenMode.Tab:
                _vm.OpenMessageTab(summary);
                break;

            case MessageOpenMode.Window:
                OpenMessageInNewWindow(summary);
                break;

            default: // ReadingPane
                await _vm.SelectMessageCommand.ExecuteAsync(summary);
                if (_vm.IsMessageOpen && _vm.MessageDetail != null)
                    await ShowMessageBodyAsync(_vm.MessageDetail);
                break;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_xamlLoaded) { base.OnClosed(e); return; }   // see OnClosing
        _closedForGood = true;   // the compose windows closed below hand nothing back (ReturnToOpener)

        // A message still opening in the reading pane stops quietly (no focus attempt, log line or
        // announcement after close), and the picture requests it was waiting on are answered now (#959).
        // OnClosed, not OnClosing: closing to the tray cancels the close and the message stays open.
        Interlocked.Increment(ref _messageBodyRenderVersion);
        _pictureHost?.End();
        foreach (var w in _openComposeWindows.ToList())
            w.Close();
        // Standalone message windows (MessageOpenMode = Window) are unowned, so WPF keeps the
        // process alive after the main window closes if any remain open — a zombie that still
        // holds the per-profile single-instance mutex and blocks relaunch (issue #252). Close
        // them explicitly on a real main-window close, the same way compose windows are handled.
        foreach (var w in _openMessageWindows.ToList())
            w.Close();
        _keptBrowser?.Dispose();
        _rulesWindow?.Close(); // unowned (#347), so not auto-closed with the main window
        _renameFolderWindow?.Close(); // unowned too (#1083)
        _viewManagerWindow?.Close(); // unowned too (#1307)
        ComponentDispatcher.LeaveThreadModal -= OnLeaveThreadModal;   // a static event would hold this window
        // A DependencyPropertyDescriptor holds its handlers strongly, so the window would never be collected.
        SenderAddressRegionVisibility.RemoveValueChanged(SenderAddressStatusItem, SenderAddressStatusItem_VisibilityChanged);
        UnwireCalendarColumnFit(); // #547: the same, for the calendar list's font descriptors
        _trayIcon?.Dispose(); // remove the tray icon so it doesn't linger after exit
        _vm.StopWatchingMessageMenu(); // the window can close with the menu open, and no SubmenuClosed
        // Cancels all in-flight VM operations (sync, prefetch, loads) and releases
        // their CTS handles. OnClosed, not OnClosing — the close cannot be cancelled here.
        _vm.Dispose();
        base.OnClosed(e);
    }

    // Debounced UIA notification for rapid status-text changes during sync. Multiple
    // per-folder updates ("5 messages", "12 messages", …) are coalesced so the screen
    // reader hears only the final count once sync settles.
    private void QueueStatusAnnounce(string text, AnnouncementCategory category = AnnouncementCategory.Status)
    {
        if (string.IsNullOrEmpty(text)) return;
        _pendingStatusText     = text;
        _pendingStatusCategory = category;   // captured now; the VM resets its one-shot override after this returns

        if (_statusAnnounceTimer == null)
        {
            _statusAnnounceTimer = new DispatcherTimer { Interval = StatusAnnounceDebounce };
            _statusAnnounceTimer.Tick += (_, _) =>
            {
                _statusAnnounceTimer!.Stop();
                var pending  = _pendingStatusText;
                var category = _pendingStatusCategory;
                _pendingStatusText = null;
                if (!string.IsNullOrEmpty(pending))
                    AccessibilityHelper.Announce(this, pending, category: category);
            };
        }

        _statusAnnounceTimer.Stop();
        _statusAnnounceTimer.Start();
    }

    private void QueueSearchAnnounce(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        _pendingSearchAnnounceText = text;

        if (_searchAnnounceTimer == null)
        {
            _searchAnnounceTimer = new DispatcherTimer { Interval = SearchAnnounceDebounce };
            _searchAnnounceTimer.Tick += (_, _) =>
            {
                _searchAnnounceTimer!.Stop();
                var pending = _pendingSearchAnnounceText;
                _pendingSearchAnnounceText = null;
                if (!string.IsNullOrEmpty(pending))
                    AccessibilityHelper.Announce(this, pending, interrupt: false, category: AnnouncementCategory.Result);
            };
        }

        _searchAnnounceTimer.Stop();
        _searchAnnounceTimer.Start();
    }

    private void OpenSearch()
    {
        // Ctrl+Shift+S is the one search gesture app-wide: in the calendar it opens
        // appointment search; everywhere else, the message search box.
        if (_vm.IsCalendarView)
        {
            OpenCalendarSearch();
            return;
        }
        _vm.IsSearchActive = true;
        Dispatcher.InvokeAsync(() =>
        {
            SearchBox.Focus();
            AccessibilityHelper.Announce(this, "Search box. Type to filter messages.", interrupt: true, category: AnnouncementCategory.Hint);
        }, DispatcherPriority.Input);
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            var cleared = _vm.ClearSearchAndDescribe();
            // "Search cleared. N messages." is the whole result: drop the status bar's count the
            // reload just queued, and any "N messages found" still waiting out the typing debounce,
            // which is for the search being cleared (#1326). After the clear, as Search Server and
            // Advanced Search do, so the reload's own count is caught too.
            CancelPendingListAnnouncements();
            ReturnFocusToMessageList();
            AccessibilityHelper.Announce(this, cleared, interrupt: true, category: AnnouncementCategory.Result);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            // Into the results; the search stays open, so Escape can clear it later.
            ReturnFocusToMessageList();
            e.Handled = true;
        }
        // Tab and Shift+Tab are both left to WPF, so they stay each other's reverse. Tab goes on to the
        // account list. It went to the results, which come before this box in the order, so Tab looped
        // results, Clear search, this box and never reached the accounts or folders (#1448). Shift+Tab goes
        // to Clear search, then the message list; the account list's Shift+Tab lands on this box.
    }

    /// <summary>
    /// Shift+Tab from Clear search goes to WPF's previous stop: the message body or tab strip when one
    /// is showing, else the message panel. WPF's reverse traversal cannot enter a TreeView, so when that
    /// panel is the conversation or sender tree it went on through the folder tree to the account list,
    /// and the reverse ring left out the messages and the folders.
    /// </summary>
    private void ClearSearchButton_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || Keyboard.Modifiers != ModifierKeys.Shift) return;
        e.Handled = true;
        var moved = ((UIElement)sender).MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
        if (!moved || AccountList.IsKeyboardFocusWithin || FolderList.IsKeyboardFocusWithin
            || IsFocusInMessagePanel())
            FocusActiveMessagePanel();
    }

    // Returns true when the main menu bar or toolbar currently holds keyboard focus,
    // meaning sync-triggered focus restoration should be suppressed so the user's
    // deliberate navigation is not interrupted.
    private bool IsMenuOrToolbarFocused() =>
        MainMenuBar.IsKeyboardFocusWithin || MainToolbar.IsKeyboardFocusWithin || SearchBox.IsKeyboardFocusWithin;

    // A pane beside the message list that the user moves around in on their own (#719). A rebuild
    // of the message list — a background sync, a removal the server reported — must not pull focus
    // out of one of these: the user did nothing to the list.
    private bool IsFocusInSidePane() =>
        FolderList.IsKeyboardFocusWithin || AccountList.IsKeyboardFocusWithin || MainStatusBar.IsKeyboardFocusWithin
        || TabStrip.IsKeyboardFocusWithin;

    private sealed record GroupedTreePlace(TreeView Tree, MailFolderModel? Folder, object Item, int Index);

    // Where the user was in a grouped tree. Only good for that tree, in that folder.
    private GroupedTreePlace? _placeBeforeRebuild;

    // How many LandOn…AfterRebuild listeners are waiting for a grouped tree to be replaced.
    private int _landingsPending;

    /// <summary>
    /// Puts a rebuilt grouped tree back where the user was: on the same message if they were inside
    /// a group, otherwise on the same group, and failing that on whatever now sits at that position.
    /// Deferred so the binding has finished replacing the items.
    /// </summary>
    private void RestoreGroupedPlace(TreeView tree, bool takeFocus)
    {
        // A folder change or a delete has said where the user lands; putting them back first would be a
        // second focus move, on a row in a list they have left.
        if (_landingsPending > 0) return;

        var place = _placeBeforeRebuild;
        if (place != null && (place.Tree != tree || !IsSameFolder(place.Folder, _vm.SelectedFolder)))
            place = null;
        var item = place?.Item;
        var index = place?.Index ?? 0;
        var messageOpen = _vm.IsMessageOpen;

        Dispatcher.InvokeAsync(() =>
        {
            if (tree.Items.Count == 0)
            {
                if (takeFocus) tree.Focus();
                return;
            }

            var groups = tree.Items.Cast<object>().ToList();
            var (group, message) = GroupedPlace.Find(groups, item, index, messageOpen, m => GroupKeyFor(tree, m));
            if (group == null) return;

            if (message != null)
            {
                var where = TreeViewItemRealizer.FocusMessage(tree, tree.Items.IndexOf(group), group, message,
                    GroupedPlace.MessagesOf(group)!.ToList().IndexOf(message), takeFocus);
                if (where != GroupedMessageFocus.None) return;
            }

            if (!TreeViewItemRealizer.SelectGroup(tree, tree.Items.IndexOf(group), group, takeFocus) && takeFocus)
                tree.Focus();
        }, DispatcherPriority.Input);
    }

    private string? GroupKeyFor(TreeView tree, MailMessageSummary message)
    {
        if (tree == ConversationTree) return ConversationBuilder.NormalizeSubject(message.Subject);
        return tree == ToGroupTree ? SenderGroupBuilder.ToKey(message) : SenderGroupBuilder.FromKey(message);
    }

    // Registered after a server call, a landing can outlive the rebuild it was waiting for, and the next
    // rebuild, perhaps long after, would take focus from wherever the user has gone since.
    private static bool IsStaleLanding(long registeredAtTicks) =>
        Environment.TickCount64 - registeredAtTicks > 60_000;

    // The open folder when a message collection was last rebuilt, and when the folder tree last
    // followed it (#719). Compared by account and name, not by object: a folder refresh raises
    // SelectedFolder for the very same mailbox, and an aggregate or a reconnect can hand it a new
    // object for it. One record for all four collections, not one each: a
    // collection seen for the first time (Conversations after a switch out of Messages view) would
    // otherwise count as a folder change once and then never again.
    private MailFolderModel? _folderAtLastRebuild;
    private MailFolderModel? _treeSyncedFolder;

    private bool IsSameFolderAsLastRebuild()
    {
        var before = _folderAtLastRebuild;
        _folderAtLastRebuild = _vm.SelectedFolder;
        return IsSameFolder(before, _vm.SelectedFolder);
    }

    private static bool IsSameFolder(MailFolderModel? a, MailFolderModel? b) =>
        a != null && b != null && TreeViewFocusHelper.FoldersMatch(a, b);

    // On startup: initialise WebView2, connect to first account, open INBOX, focus message list
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // First, before any await: see the quiet-start notes by BeginQuietStart.
        if (Application.Current is App app
            && StartupFocusPolicy.DefersStartupFocus(app.StartQuietly, app.OpensEmailFileAtStart))
            BeginQuietStart(atSignIn: app.StartQuietly);

        AccessibilityHelper.RegisterDebugInputTrace(this);

        // Register commands that require UI access (must run after InitializeComponent).
        _registry.Register(new CommandDefinition(
            id: "view.focusFolders", category: "View", title: "Focus Folder Tree",
            execute: FocusFolderTree,
            defaultKey: Key.D2, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "view.folderPicker", category: "View", title: "Go to Folder…",
            execute: OpenFolderPicker));

        // Outlook's Go to Inbox key. The "inbox" is whatever the user chose to open in.
        _registry.Register(new CommandDefinition(
            id: "view.goToStartupFolder", category: "View", title: "Go to Startup Folder",
            execute: GoToStartupFolder,
            defaultKey: Key.I, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            description: "Return to your inbox: the folder QuickMail opens in"));

        _registry.Register(new CommandDefinition(
            id: "view.searchFolders", category: "View", title: "Search Folders…",
            execute: OpenFolderPicker,
            defaultKey: Key.Y, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "view.openViewMenu", category: "View", title: "Open View Menu",
            execute: OpenViewMenu,
            defaultKey: Key.V, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "view.focusStatusBar", category: "View", title: "Focus Status Bar",
            execute: FocusStatusBar,
            defaultKey: Key.D9, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "view.showProperties", category: "View", title: "View Properties",
            execute: () =>
            {
                // Attachment list: it sits outside MessageBody in the visual tree so
                // GetFocusedPaneIndex() returns 0 for it. Handle here before the
                // pane-index path so the window handler doesn't shadow the attachment.
                if (ReadingPaneAttachmentList.IsKeyboardFocusWithin
                    && ReadingPaneAttachmentList.SelectedItem is AttachmentModel att)
                {
                    var (attTitle, attSections) = AttachmentPropertiesBuilder.Build(att);
                    SafeModal.ShowDialog(new PropertiesWindow(new PropertiesViewModel(attTitle, attSections)) { Owner = this });
                    return;
                }

                var pane = GetFocusedPaneIndex();

                // FolderList is a TreeView: arrow-key navigation updates TreeView.SelectedItem
                // but there is no SelectedItemChanged handler, so _vm.SelectedFolder lags
                // behind until Enter commits the selection. Pass the live node directly.
                var focusedFolder = pane == 2
                    ? (FolderList.SelectedItem as FolderTreeNode)?.Folder
                    : null;

                // Group headers in the grouped trees show group-level properties rather
                // than falling back to the first message. Individual message children
                // (SelectedItem is MailMessageSummary) fall through to ShowPropertiesAsync.
                if (pane == 3)
                {
                    if (ConversationTree.IsKeyboardFocusWithin
                        && ConversationTree.SelectedItem is ConversationGroup cg)
                    {
                        var (cgTitle, cgSections) = ConversationPropertiesBuilder.Build(cg);
                        SafeModal.ShowDialog(new PropertiesWindow(new PropertiesViewModel(cgTitle, cgSections)) { Owner = this });
                        return;
                    }
                    if (SenderGroupTree.IsKeyboardFocusWithin
                        && SenderGroupTree.SelectedItem is SenderGroup sg)
                    {
                        var (sgTitle, sgSections) = SenderGroupPropertiesBuilder.Build(sg);
                        SafeModal.ShowDialog(new PropertiesWindow(new PropertiesViewModel(sgTitle, sgSections)) { Owner = this });
                        return;
                    }
                    if (ToGroupTree.IsKeyboardFocusWithin
                        && ToGroupTree.SelectedItem is SenderGroup tg)
                    {
                        var (tgTitle, tgSections) = SenderGroupPropertiesBuilder.Build(tg, isToGroup: true);
                        SafeModal.ShowDialog(new PropertiesWindow(new PropertiesViewModel(tgTitle, tgSections)) { Owner = this });
                        return;
                    }
                }

                _ = _vm.ShowPropertiesAsync(pane, focusedFolder, focusedMessage: null);
            },
            defaultKey: Key.Return, defaultModifiers: ModifierKeys.Alt,
            isAvailable: () => _vm.CanActOnSelection()
                            || _vm.SelectedFolder  != null
                            || _vm.SelectedAccount != null));

        _registry.Register(new CommandDefinition(
            id: "contacts.grabAddresses", category: "Contacts", title: "Grab Addresses from Message",
            execute: GrabAddressesFromMessage,
            defaultKey: Key.G, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.IsMessageOpen && _vm.MessageDetail != null));

        _registry.Register(new CommandDefinition(
            id: "contacts.openAddressBook", category: "Contacts", title: "Address Book",
            execute: OpenAddressBook,
            defaultKey: Key.B, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "contacts.syncNow", category: "Contacts", title: "Sync Contacts Now",
            execute: SyncContactsNow,
            isAvailable: () => _contactSyncService != null));

        _registry.Register(new CommandDefinition(
            id: "calendar.syncNow", category: "Calendar", title: "Sync Calendars Now",
            execute: SyncCalendarsNow,
            isAvailable: () => _graphCalendarSyncService != null));

        // File > Settings… has shown Ctrl+, for a long time without anything handling it (#849).
        _registry.Register(new CommandDefinition(
            id: "settings.open", category: "Settings", title: "Settings…",
            execute: () => MenuSettings_Click(this, new RoutedEventArgs()),
            defaultKey: Key.OemComma, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "settings.toggleCustomAnnouncements", category: "Settings", title: "Toggle Custom Announcements",
            execute: ToggleCustomAnnouncements));

        _registry.Register(new CommandDefinition(
            id: "settings.toggleMuteSounds", category: "Settings", title: "Mute All Sounds",
            execute: ToggleMuteSounds));

        _registry.Register(new CommandDefinition(
            id: "view.togglePlainText", category: "View", title: "Toggle Plain Text View",
            execute: TogglePlainTextView,
            defaultKey: Key.H, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "view.loadPictures", category: "View", title: "Load Pictures",
            execute: LoadWebPictures,
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "mail.markRead", category: "Mail", title: "Mark as Read",
            execute: async () => await MarkReadCommand(),
            defaultKey: Key.Q, defaultModifiers: ModifierKeys.Control,
            // Not from the calendar, where it marked the last-selected email read (#1014).
            isAvailable: () => !CalendarHasFocus));

        _registry.Register(new CommandDefinition(
            id: "mail.markUnread", category: "Mail", title: "Mark as Unread",
            execute: async () => await MarkUnreadCommand(),
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => !CalendarHasFocus));

        _registry.Register(new CommandDefinition(
            id: "mail.jumpToFirstInGroup", category: "Mail", title: "First Message in Group",
            execute: JumpToFirstMessageInGroup,
            defaultKey: Key.OemComma, defaultModifiers: ModifierKeys.Shift,
            isAvailable: IsGroupedViewActive));

        _registry.Register(new CommandDefinition(
            id: "mail.jumpToLastInGroup", category: "Mail", title: "Last Message in Group",
            execute: JumpToLastMessageInGroup,
            defaultKey: Key.OemPeriod, defaultModifiers: ModifierKeys.Shift,
            isAvailable: IsGroupedViewActive));

        // Alt+Down / Alt+Up, gated on message-area focus for the reason the bare-K flag command
        // is (#255): unavailable leaves e.Handled false, so Alt+Down still opens the dropdown of
        // whatever ComboBox the user is actually in. The palette runs commands without consulting
        // IsAvailable, so gating costs nothing there.
        _registry.Register(new CommandDefinition(
            id: "mail.nextUnread", category: "Mail", title: "Next Unread Message",
            execute: GoToNextUnread,
            defaultKey: Key.Down, defaultModifiers: ModifierKeys.Alt,
            description: "Move to the nearest unread message below the current one.",
            isAvailable: IsMessageAreaFocused));

        _registry.Register(new CommandDefinition(
            id: "mail.previousUnread", category: "Mail", title: "Previous Unread Message",
            execute: GoToPreviousUnread,
            defaultKey: Key.Up, defaultModifiers: ModifierKeys.Alt,
            description: "Move to the nearest unread message above the current one.",
            isAvailable: IsMessageAreaFocused));

        _registry.Register(new CommandDefinition(
            id: "mail.selectAll", category: "Mail", title: "Select All Messages",
            execute: SelectAllMessages,
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Control,
            isAvailable: IsMessageListFocused));

        // Bare K only flags when the message area (flat list or a group tree) actually has
        // keyboard focus. Without the focus gate, K fired on the selected message even while
        // focus was in the folder tree — hijacking the tree's type-ahead (issue #255). Leaving
        // the command unavailable keeps e.Handled false, so the focused control's own type-ahead
        // (jump to a folder starting with "k") takes the key. Mirrors the calendar plain-key
        // gestures above, which scope to CalendarList focus for the same reason.
        // Which messages a command acts on depends on whether the user is reading, and on the group tree's
        // selection, neither of which the VM can see. Every message command goes through this, here and in
        // the VM (#566, #1469).
        _vm.MessageTargetResolver = CurrentMessageTarget;

        // No default gesture: like the Flag, Theme and Row Fields managers, this is reached from its
        // menu item or the palette. A free Ctrl+Shift chord is worth more to a per-message action.
        _registry.Register(new CommandDefinition(
            id: "mail.watchManager", category: "Mail", title: "Watched Conversations…",
            execute: OpenWatchedConversationsWindow,
            description: "Review, rename, and stop watching conversations."));

        _registry.Register(new CommandDefinition(
            id: "mail.toggleFlag", category: "Mail", title: "Toggle Flag",
            execute: async () => await ToggleFlagCommandAsync(),
            defaultKey: Key.K, defaultModifiers: ModifierKeys.None,
            isAvailable: () => IsMessageAreaFocused()
                && (_vm.HasSelectedMessage || IsGroupRowSelected())));

        _registry.Register(new CommandDefinition(
            id: "mail.pickFlag", category: "Mail", title: "Pick Flag…",
            execute: async () => await PickFlagCommandAsync(),
            defaultKey: Key.K, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: CanActOnSelectionOutsideCalendar));

        _registry.Register(new CommandDefinition(
            id: "mail.openFlagManager", category: "Mail", title: "Manage Flags…",
            execute: OpenFlagManager));

        // No default gesture: like the Flag and Theme managers, this is reached from its menu item
        // or the palette. Every free Ctrl+Shift chord is worth more to a per-message action.
        _registry.Register(new CommandDefinition(
            id: "view.rowFields", category: "View", title: "Message List Fields…",
            execute: OpenRowFieldsWindow,
            description: "Choose which fields message list rows speak, and in what order."));

        // Override the VM's mail.delete with one that deletes ALL selected messages.
        // When the message list has focus with multiple items selected, bypass the registry entirely
        // so MessageList_PreviewKeyDown handles it instead — that handler deletes them all.
        // Also bypass when a group tree has focus: those trees have their own PreviewKeyDown
        // handlers that call LandOn* before deleting so focus lands on the next item correctly.
        // And never in the calendar (#1014): this is registered before calendar.deleteEvent, so
        // whenever it is available it takes Delete from the appointment list.
        _registry.Register(new CommandDefinition(
            id: "mail.delete", category: "Mail", title: "Delete",
            execute: () => _vm.DeleteMessageCommand.Execute(null),
            defaultKey: Key.Delete, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CanActOnSelectionOutsideCalendar()
                && !(IsMessageListFocused() && MessageList.SelectedItems.Count > 1)
                && !IsGroupTreeFocused()
                && !FolderList.IsKeyboardFocusWithin)); // folder.delete owns Delete in the folder tree

        // Archive (issue #318) — same override rationale as mail.delete above: when the message list
        // has a multi-selection, or a group tree has focus, the control's own PreviewKeyDown handler
        // archives the whole selection/group (and lands focus correctly), so this registry command
        // bows out of those contexts. It stays available for single-selection / reading-pane focus.
        _registry.Register(new CommandDefinition(
            id: "mail.archive", category: "Mail", title: "Move to Archive",
            execute: () => _vm.ArchiveMessageCommand.Execute(null),
            defaultKey: Key.M, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => CanActOnSelectionOutsideCalendar()
                && !(IsMessageListFocused() && MessageList.SelectedItems.Count > 1)
                && !IsGroupTreeFocused()
                && !FolderList.IsKeyboardFocusWithin));

        // New Folder — creates a folder under the folder-tree selection (or the selected account's
        // root when nothing folder-specific is selected). Registered so it appears in the Command
        // Palette and keyboard customizations; before this the only entry point was the folder
        // context menu, leaving folder creation undiscoverable (issue #250). No default key —
        // users can bind one via keyboard customizations.
        _registry.Register(new CommandDefinition(
            id: "folder.new", category: "Mail", title: "New Folder…",
            execute: () => _ = NewFolderFromSelectionAsync(),
            isAvailable: () => _vm.Accounts.Count > 0));

        // Delete on a real folder in the folder tree deletes that folder, and on a saved view in the
        // Views section deletes the view (#1102). On anything else in the tree (a heading, an
        // account, All Inboxes) it says why it can't, as the context menu's Delete Folder does,
        // rather than doing nothing. Shares the Delete gesture with mail.delete, which bows out in
        // the folder tree; the registry prefers whichever command is available for the focus.
        _registry.Register(new CommandDefinition(
            id: "folder.delete", category: "Mail", title: "Delete Folder",
            execute: () => _ = DeleteSelectedFolderAsync(),
            defaultKey: Key.Delete, defaultModifiers: ModifierKeys.None,
            isAvailable: () => FolderList.IsKeyboardFocusWithin && FolderList.SelectedItem is FolderTreeNode));

        // Folder tree expansion (#590). No default keys — Right and Left arrow already expand and
        // collapse one level, and these do the whole branch; users can bind their own in keyboard
        // customizations. Registered so all four also appear in the Command Palette, which is the
        // third entry point the issue asks for alongside the context menu and the Folder menu.
        _registry.Register(new CommandDefinition(
            id: "folder.expand", category: "Mail", title: "Expand Folder",
            execute: () => ExpandSelectedFolder(true),
            isAvailable: () => CurrentFolderNode() is { Children.Count: > 0 }));

        _registry.Register(new CommandDefinition(
            id: "folder.collapse", category: "Mail", title: "Collapse Folder",
            execute: () => ExpandSelectedFolder(false),
            isAvailable: () => CurrentFolderNode() is { Children.Count: > 0 }));

        _registry.Register(new CommandDefinition(
            id: "folder.expandAll", category: "Mail", title: "Expand All Folders",
            execute: () => SetAllFoldersExpanded(true, null),
            isAvailable: () => _vm.HasExpandableFolders));

        _registry.Register(new CommandDefinition(
            id: "folder.collapseAll", category: "Mail", title: "Collapse All Folders",
            execute: () => SetAllFoldersExpanded(false, null),
            isAvailable: () => _vm.HasExpandableFolders));

        // Hidden folders (#963). No default keys; reachable from the folder tree's context menu, the
        // Folder menu and the Command Palette. Always available, so the palette never hides the way
        // back: each says why when it cannot act ("No folders are hidden.").
        _registry.Register(new CommandDefinition(
            id: "folder.hide", category: "Mail", title: "Hide Folder",
            execute: HideSelectedFolder,
            description: "Hide the selected folder, and the folders inside it, from the folder list"));

        // "Unhide" is the word people reach for (it is what the issue's reporter typed into the
        // palette and found nothing); the palette searches descriptions, so it lives here.
        _registry.Register(new CommandDefinition(
            id: "folder.showHidden", category: "Mail", title: "Show All Hidden Folders",
            execute: () => Report(_vm.ShowAllHiddenFolders()),
            description: "Unhide all hidden folders, in every account"));

        // Favorite folders (#1056). Ctrl+D toggles: the browsers' "add favorite" key, bound to nothing
        // else in QuickMail. Always available, and says why when it cannot act.
        _registry.Register(new CommandDefinition(
            id: "folder.toggleFavorite", category: "Mail", title: "Toggle Favorite Folder",
            execute: ToggleFavoriteFromSelection,
            defaultKey: Key.D, defaultModifiers: ModifierKeys.Control,
            description: "Add the folder to Favorites, or remove it from Favorites"));

        // Rename Folder (#1083). F2, as in File Explorer, bound to nothing else in QuickMail. Scoped
        // to the folder tree — including when the palette or the menu bar has taken focus from it for
        // a moment — so F2 does nothing in the message list or the reading pane. The Folder menu's
        // item reaches the open folder from anywhere, and every entry point says why when the folder
        // cannot be renamed.
        _registry.Register(new CommandDefinition(
            id: "folder.rename", category: "Mail", title: "Rename Folder…",
            execute: RenameSelectedFolder,
            defaultKey: Key.F2, defaultModifiers: ModifierKeys.None,
            isAvailable: IsFolderTreeLogicallyFocused,
            description: "Give the selected folder a new name"));

        // ── Pane navigation (Ctrl+Alt+1/2/3 — always work regardless of tab mode) ──
        _registry.Register(new CommandDefinition(
            id: "view.focusAccounts", category: "View", title: "Focus Account List",
            execute: () => ListRowFocus.FocusSelectedRow(AccountList),
            defaultKey: Key.D1, defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "view.focusMessages", category: "View", title: "Focus Message List",
            execute: FocusMessageListPane,
            defaultKey: Key.D3, defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "view.focusTabs", category: "View", title: "Focus Tab Strip",
            execute: () => { if (_vm.ShowTabStrip) FocusTabStrip(); },
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.ShowTabStrip));

        // Focus Attachment List (Alt+A, issue #350) — jumps straight to the reading-pane/tab
        // attachment list of the open message, so attachments are reachable without Tabbing
        // through the header fields (or, for window mode, MessageWindow's own copy of this command).
        // Available only when the open message actually has attachments; announces otherwise so
        // the keypress is never silently ignored.
        _registry.Register(new CommandDefinition(
            id: "view.focusAttachments", category: "View", title: "Focus Attachment List",
            execute: FocusAttachmentList,
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Alt,
            isAvailable: () => _vm.IsMessageOpen));

        // Close the contact-mail results (#370) and return to the folder the search started
        // from, the way Escape leaves any other search. Registered rather than hardcoded so it
        // reaches the palette and can be rebound. It is unavailable while the search box has
        // focus, so Escape there still clears the text search first; and the Escape cases
        // earlier in OnWindowKeyDown (open message, calendar) run before the registry, so
        // Escape keeps its existing meanings and only falls through to this one when nothing
        // else claims it.
        _registry.Register(new CommandDefinition(
            id: "view.closeContactMail", category: "View", title: "Close Contact Mail Results",
            execute: () => CloseContactMailResultsAsync().LogFaults("close contact mail results"),
            defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None,
            isAvailable: () => _vm.IsContactMailView && !SearchBox.IsKeyboardFocusWithin));

        // Advanced Search (#717). Ctrl+/ is free everywhere: / alone opens the search box from the lists,
        // and those handlers only take it with no modifier.
        _registry.Register(new CommandDefinition(
            id: "mail.advancedSearch", category: "Mail", title: "Advanced Search…",
            execute: OpenAdvancedSearch,
            defaultKey: Key.Oem2, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => !_vm.IsCalendarView));

        // Search Results extras (#717, phase 3): ask the servers too, and keep the search as a saved view.
        _registry.Register(new CommandDefinition(
            id: "mail.searchServer", category: "Mail", title: "Search the Server Too",
            execute: () => SearchServerTooAsync().LogFaults("search the server"),
            isAvailable: () => _vm.CanSearchServer));
        _registry.Register(new CommandDefinition(
            id: "mail.saveSearch", category: "Mail", title: "Save Search as View…",
            execute: () => OpenViewManager(createMode: true),
            isAvailable: () => _vm.IsSearchResultsView));

        // Close Search Results, the way Escape closes contact mail results above; the two share Escape and
        // the registry picks whichever is available.
        _registry.Register(new CommandDefinition(
            id: "view.closeSearchResults", category: "View", title: "Close Search Results",
            execute: () => CloseSearchResultsAsync().LogFaults("close search results"),
            defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None,
            isAvailable: () => _vm.IsSearchResultsView && !SearchBox.IsKeyboardFocusWithin));

        // ── Tab & Window Management commands ─────────────────────────────────────
        _registry.Register(new CommandDefinition(
            id: "tabs.next", category: "View", title: "Next Tab",
            execute: () => _vm.ActivateNextTab(),
            defaultKey: Key.Tab, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => _vm.OpenTabs.Count > 1));

        _registry.Register(new CommandDefinition(
            id: "tabs.previous", category: "View", title: "Previous Tab",
            execute: () => _vm.ActivatePrevTab(),
            defaultKey: Key.Tab, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.OpenTabs.Count > 1));

        _registry.Register(new CommandDefinition(
            id: "tabs.close", category: "View", title: "Close Tab",
            execute: () => { if (TabForCommands() is { } tab) CloseTabAndKeepFocus(tab); },
            defaultKey: Key.W, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => TabForCommands() is MessageTabViewModel));

        _registry.Register(new CommandDefinition(
            id: "mail.closeMessage", category: "Mail", title: "Close Message",
            execute: CloseReadingPane,
            defaultKey: Key.W, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => _vm.IsMessageOpen && _vm.MessageOpenMode == MessageOpenMode.ReadingPane));

        _registry.Register(new CommandDefinition(
            id: "tabs.closeOthers", category: "View", title: "Close Other Tabs",
            execute: () =>
            {
                // Someone already on the strip stays there; a tab that closes under them leaves focus on it.
                var chosen = ChooseFocusedStripTab();
                var onStrip = TabStrip.IsKeyboardFocused;
                _vm.CloseAllOtherTabs();
                // A tab just chosen takes focus itself when its message is ready.
                if (!chosen) PutLostFocusBack(tabClosed: !onStrip);
            },
            isAvailable: () => TabForCommands() != null && _vm.OpenTabs.Count > 1));

        _registry.Register(new CommandDefinition(
            id: "tabs.list", category: "View", title: "Tab List…",
            execute: OpenTabList,
            defaultKey: Key.OemTilde, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.OpenTabs.Count > 0));

        _registry.Register(new CommandDefinition(
            id: "tabs.moveLeft", category: "View", title: "Move Tab Left",
            execute: () => MoveTab(_vm.MoveTabLeft),
            isAvailable: () => TabForCommands() != null && _vm.OpenTabs.Count > 1));

        _registry.Register(new CommandDefinition(
            id: "tabs.moveRight", category: "View", title: "Move Tab Right",
            execute: () => MoveTab(_vm.MoveTabRight),
            isAvailable: () => TabForCommands() != null && _vm.OpenTabs.Count > 1));

        _registry.Register(new CommandDefinition(
            id: "tabs.promote", category: "View", title: "Move Tab to New Window",
            execute: () =>
            {
                if (TabForCommands() is not MessageTabViewModel) return;
                ChooseFocusedStripTab();
                _vm.PromoteActiveTabToWindow();
            },
            isAvailable: () => TabForCommands() is MessageTabViewModel));

        // On a group header these open its newest message, the one Reply answers — opening the
        // message the user happened to select before arrowing onto the header is never what they
        // asked for (issue #566).
        _registry.Register(new CommandDefinition(
            id: "mail.openInNewTab", category: "Mail", title: "Open in New Tab",
            execute: () => { if (MessageToOpen() is { Message: { } msg } target) _vm.OpenMessageTab(msg, target.OnShow); },
            isAvailable: CanActOnSelectionOutsideCalendar));

        _registry.Register(new CommandDefinition(
            id: "mail.openInWindow", category: "Mail", title: "Open in New Window",
            execute: OpenTargetInNewWindow,
            // Ctrl+Enter, which Settings → Windowing has always promised opens a new window in any
            // mode (#1010). The window's PreviewKeyDown dispatches it before the lists' own Enter, so it
            // is available only from the message list and group trees: elsewhere (the folder tree, the
            // account list, a text box, a message being read) Ctrl+Enter keeps doing what Enter does
            // there. Outbox and Drafts rows reopen in compose instead, as Enter does.
            defaultKey: Key.Return, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => CanActOnSelectionOutsideCalendar() && IsMessageAreaFocused()
                               && !_vm.IsSelectedFolderOutbox && !_vm.IsSelectedFolderDrafts));

        // Available on a selected group header too, not just a selected message: gating on
        // HasSelectedMessage alone meant a user's hotkey did nothing at all on a conversation
        // whose messages had never been selected (issue #566).
        _registry.Register(new CommandDefinition(
            id: "mail.moveToFolder", category: "Mail", title: "Move to Folder…",
            execute: async () => await MoveMessageToFolderAsync(null),
            isAvailable: CanActOnSelectionOutsideCalendar));

        _registry.Register(new CommandDefinition(
            id: "mail.copyToFolder", category: "Mail", title: "Copy to Folder…",
            execute: async () => await CopyMessageToFolderAsync(null),
            isAvailable: CanActOnSelectionOutsideCalendar));

        // Copy, cut and paste messages (#929). Scoped by focus, as Alt+Up/Down are to the account list:
        // Ctrl+C, Ctrl+X and Ctrl+V must keep their ordinary meaning in every text field and in the
        // message body, so each is available only in the message area (and, for paste, the folder
        // tree), and never while a text box has focus. Rename Folder (#1083) asks for the new name in
        // a window of its own, so no text box sits inside the folder tree; the text-box check is what
        // would keep one safe if it ever did.
        _registry.Register(new CommandDefinition(
            id: "mail.copyMessages", category: "Mail", title: "Copy Messages",
            description: "Copy the selected messages, to paste into another folder",
            execute: async () => await _vm.CopyMessagesToClipboardAsync(CurrentMessageTarget().Messages, ReportIfReading()),
            defaultKey: Key.C, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => IsMessageAreaFocused() && !IsTextEntryFocused() && _vm.CanActOnSelection()));

        _registry.Register(new CommandDefinition(
            id: "mail.cutMessages", category: "Mail", title: "Cut Messages",
            description: "Cut the selected messages; they move when you paste them into another folder",
            execute: async () => await _vm.CutMessagesToClipboardAsync(CurrentMessageTarget().Messages, ReportIfReading()),
            defaultKey: Key.X, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => IsMessageAreaFocused() && !IsTextEntryFocused() && _vm.CanActOnSelection()));

        _registry.Register(new CommandDefinition(
            id: "mail.pasteMessages", category: "Mail", title: "Paste Messages",
            description: "Paste copied or cut messages into the selected folder",
            execute: async () => await PasteMessagesAsync(),
            defaultKey: Key.V, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => (FolderList.IsKeyboardFocusWithin || IsMessageAreaFocused()) && !IsTextEntryFocused()));

        // Copy attachments to the Windows clipboard as files (#929). Ctrl+C shares its default with
        // mail.copyMessages; the scopes never overlap (the attachment list is not the message area).
        _registry.Register(new CommandDefinition(
            id: "mail.copyAttachment", category: "Mail", title: "Copy Attachment",
            description: "Copy the selected attachment, to paste into Explorer or a message",
            execute: async () =>
            {
                if (ReadingPaneAttachmentList.SelectedItem is AttachmentModel att)
                    await _vm.CopyAttachmentCommand.ExecuteAsync(att);
            },
            defaultKey: Key.C, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => ReadingPaneAttachmentList.IsKeyboardFocusWithin
                               && ReadingPaneAttachmentList.SelectedItem is AttachmentModel));

        _registry.Register(new CommandDefinition(
            id: "mail.copyAllAttachments", category: "Mail", title: "Copy All Attachments",
            description: "Copy every attachment of the open message, to paste into Explorer or a message",
            execute: async () => await _vm.CopyAllAttachmentsCommand.ExecuteAsync(null),
            isAvailable: () => _vm.IsMessageOpen && _vm.MessageDetail?.Attachments.Count > 0));

        // Save, Save As and Print (#728). Registered here rather than in the VM because what they act
        // on — a multi-selection, a group header's messages — is the window's to resolve, as for
        // Move/Copy above. Save writes the default format into the save folder without asking; Save
        // As is the dialog. Both act on the whole selection; Print on one message.
        _registry.Register(new CommandDefinition(
            id: "mail.save", category: "Mail", title: "Save",
            description: "Save the selected messages in your default format and folder, without asking",
            execute: async () => await SaveSelectedMessagesAsync(chooseLocation: false),
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Control,
            isAvailable: CanActOnSelectionOutsideCalendar));

        _registry.Register(new CommandDefinition(
            id: "mail.saveAs", category: "Mail", title: "Save As…",
            description: "Choose where to save the selected messages, and in which format",
            execute: async () => await SaveSelectedMessagesAsync(chooseLocation: true),
            defaultKey: Key.F12, defaultModifiers: ModifierKeys.None,
            isAvailable: CanActOnSelectionOutsideCalendar));

        // Save All Attachments from the message list, without opening the message (#931). Acts on
        // what Save As acts on. No default key: it is on the message context menus and in the palette.
        _registry.Register(new CommandDefinition(
            id: "mail.saveAttachments", category: "Mail", title: "Save All Attachments…",
            description: "Save every attachment of the selected messages into a folder you choose",
            execute: async () => await SaveSelectedAttachmentsAsync(),
            isAvailable: CanActOnSelectionOutsideCalendar));

        _registry.Register(new CommandDefinition(
            id: "mail.print", category: "Mail", title: "Print…",
            execute: async () => await PrintSelectedMessageAsync(),
            defaultKey: Key.P, defaultModifiers: ModifierKeys.Control,
            // Not HasOnePrintTarget: an unavailable command's key is dropped without a word, and
            // Ctrl+P with several messages selected has to say why it printed nothing. The menus
            // dim Print for that case (HasPrintTarget); PrintSelectedMessageCoreAsync says why.
            isAvailable: CanActOnSelectionOutsideCalendar));

        // ── Calendar list commands (T/Enter while the calendar list has focus) ──
        // F5 is not registered separately here: MainViewModel.RefreshAsync (mail.refresh)
        // itself delegates to the calendar's refresh while IsCalendarView, so every entry
        // point (menu, toolbar, Command Palette, F5) agrees without needing a second command.
        // Scoped to CalendarList.IsKeyboardFocusWithin (not just IsCalendarView) so these
        // plain-key gestures don't hijack type-ahead or other keys if focus is elsewhere
        // (e.g. the folder tree) while the Calendar folder happens to remain selected.
        _registry.Register(new CommandDefinition(
            id: "calendar.toggleTodayFilter", category: "View", title: "Toggle Today Filter",
            execute: () => _vm.CalendarVm?.ToggleTodayFilterCommand.Execute(null),
            defaultKey: Key.T, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarPaneFocused));

        _registry.Register(new CommandDefinition(
            id: "calendar.openSourceMessage", category: "View", title: "Open Calendar Event Source Message",
            execute: ActivateSelectedCalendarEvent,
            defaultKey: Key.Return, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarList.IsKeyboardFocusWithin && _vm.CalendarVm?.SelectedEvent != null));

        // ── Appointment authoring (Calendar category) ──
        _registry.Register(new CommandDefinition(
            id: "calendar.newEvent", category: "Calendar", title: "New Appointment",
            execute: () => _vm.CalendarVm?.NewEventCommand.Execute(null),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarPaneFocused));

        _registry.Register(new CommandDefinition(
            id: "calendar.editEvent", category: "Calendar", title: "Edit Appointment",
            execute: () => _vm.CalendarVm?.EditEventCommand.Execute(_vm.CalendarVm.SelectedEvent),
            defaultKey: Key.E, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarList.IsKeyboardFocusWithin && _vm.CalendarVm?.SelectedEvent != null));

        _registry.Register(new CommandDefinition(
            id: "calendar.deleteEvent", category: "Calendar", title: "Delete Appointment",
            execute: () => _vm.CalendarVm?.DeleteEventCommand.Execute(_vm.CalendarVm.SelectedEvent),
            defaultKey: Key.Delete, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarList.IsKeyboardFocusWithin && _vm.CalendarVm?.SelectedEvent != null));

        _registry.Register(new CommandDefinition(
            id: "calendar.exportEvent", category: "Calendar", title: "Export Appointment as .ics",
            execute: () => _vm.CalendarVm?.ExportEventCommand.Execute(_vm.CalendarVm.SelectedEvent),
            isAvailable: () => CalendarList.IsKeyboardFocusWithin && _vm.CalendarVm?.SelectedEvent != null));

        // #762. No default key; the File menu and the Calendar node's context menu carry it too.
        _registry.Register(new CommandDefinition(
            id: "calendar.importIcs", category: "Calendar", title: "Import Calendar File (.ics)…",
            execute: () => _vm.CalendarVm?.ImportIcsCommand.Execute(null),
            isAvailable: () => _vm.CalendarVm != null));

        // ── Default calendar for new appointments (issue #497) ──────────────────
        // No default key: both act on the folder tree's calendar selection, and the context menu on
        // that node is the primary entry point. Registered so they are also reachable — and
        // rebindable — from the Command Palette.
        _registry.Register(new CommandDefinition(
            id: "calendar.setDefaultCalendar", category: "Calendar",
            title: "Use as Default Calendar for New Appointments",
            execute: SetDefaultCalendarFromSelection,
            isAvailable: () => FolderList.IsKeyboardFocusWithin
                               && (FolderList.SelectedItem as FolderTreeNode)?.IsCalendarNode == true));

        _registry.Register(new CommandDefinition(
            id: "calendar.clearDefaultCalendar", category: "Calendar", title: "Clear Default Calendar",
            execute: () => Report(_vm.ClearDefaultCalendar()),
            isAvailable: () => _vm.CalendarVm != null));

        // ── Arranging: the Accounts list and the folder tree (#1058) ─────────────
        // Alt+arrows are the in-list gestures; they are registered rather than hardcoded so they show
        // up in keyboard customizations and the palette. The ids are still account.* (they began as
        // the Accounts list's), so keys people rebound keep working; since #1058 they also move an
        // account, a section or a favorite in the folder tree. isAvailable scopes them to those two
        // places: the window-level PreviewKeyDown sees every keystroke, and an unscoped Alt+Up would
        // reorder things from inside a message.
        //
        // Alt+Up and Alt+Down are shared with mail.previousUnread / mail.nextUnread, which are
        // scoped to the message area the same way. That is the registry's documented behaviour for
        // a shared default (as Delete is for mail.delete and folder.delete): FindByGesture returns
        // whichever command is available for the current focus, and the scopes never overlap.
        // Keep the gates focus-based — a scope that can be true in two panes at once makes which
        // command runs depend on registration order.
        _registry.Register(new CommandDefinition(
            id: "account.moveUp", category: "View", title: "Move Up",
            execute: () => MoveSelected(TreeMove.Up, _vm.MoveAccountUp),
            defaultKey: Key.Up, defaultModifiers: ModifierKeys.Alt,
            isAvailable: IsArrangeScope,
            description: "Move the selected account, section or favorite up one place"));

        _registry.Register(new CommandDefinition(
            id: "account.moveDown", category: "View", title: "Move Down",
            execute: () => MoveSelected(TreeMove.Down, _vm.MoveAccountDown),
            defaultKey: Key.Down, defaultModifiers: ModifierKeys.Alt,
            isAvailable: IsArrangeScope,
            description: "Move the selected account, section or favorite down one place"));

        _registry.Register(new CommandDefinition(
            id: "account.moveToStart", category: "View", title: "Move to Start",
            execute: () => MoveSelected(TreeMove.ToStart, _vm.MoveAccountToStart),
            defaultKey: Key.Home, defaultModifiers: ModifierKeys.Alt,
            isAvailable: IsArrangeScope,
            description: "Move the selected account, section or favorite to the start of its list"));

        _registry.Register(new CommandDefinition(
            id: "account.moveToEnd", category: "View", title: "Move to End",
            execute: () => MoveSelected(TreeMove.ToEnd, _vm.MoveAccountToEnd),
            defaultKey: Key.End, defaultModifiers: ModifierKeys.Alt,
            isAvailable: IsArrangeScope,
            description: "Move the selected account, section or favorite to the end of its list"));

        // ── Startup folder (#516) ──
        // No default key: the folder-tree context menu and Settings > Startup are the primary
        // entry points. Registered so both are reachable — and rebindable — from the palette.
        _registry.Register(new CommandDefinition(
            id: "folder.setStartupFolder", category: "Mail", title: "Set as Startup Folder",
            execute: SetStartupFolderFromSelection,
            isAvailable: () => FolderList.IsKeyboardFocusWithin && FolderList.SelectedItem != null));

        _registry.Register(new CommandDefinition(
            id: "folder.clearStartupFolder", category: "Mail", title: "Clear Startup Folder",
            execute: () => Report(_vm.ClearStartupFolder())));

        // ── Respond to a pending invitation (Enter opens the menu; these are the palette entries) ──
        // No default key: Enter (calendar.openSourceMessage) shows the response menu, which is the
        // primary entry point. These keep the actions discoverable and rebindable in the palette.
        bool PendingInviteFocused() =>
            CalendarList.IsKeyboardFocusWithin && _vm.CalendarVm?.SelectedEvent?.IsPendingInvite == true;
        void RespondSelected(string partStat, string actionLabel)
        {
            var evt = _vm.CalendarVm?.SelectedEvent;
            if (evt != null) _ = _vm.RespondToCalendarInviteAsync(evt, partStat, actionLabel);
        }

        _registry.Register(new CommandDefinition(
            id: "calendar.acceptInvite", category: "Calendar", title: "Accept Invitation",
            execute: () => RespondSelected("ACCEPTED", "accepted"),
            isAvailable: PendingInviteFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.tentativeInvite", category: "Calendar", title: "Tentative Invitation",
            execute: () => RespondSelected("TENTATIVE", "tentatively accepted"),
            isAvailable: PendingInviteFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.declineInvite", category: "Calendar", title: "Decline Invitation",
            execute: () => RespondSelected("DECLINED", "declined"),
            isAvailable: PendingInviteFocused));

        // No default key: Ctrl+Shift+S (view.search) routes here while the calendar is open,
        // so search is ONE gesture app-wide. Palette entry + rebindable id kept.
        _registry.Register(new CommandDefinition(
            id: "calendar.search", category: "Calendar", title: "Search Appointments",
            execute: OpenCalendarSearch,
            isAvailable: () => _vm.IsCalendarView));

        // ── Calendar views + period navigation (Calendar category) ──
        _registry.Register(new CommandDefinition(
            id: "calendar.viewAgenda", category: "Calendar", title: "Agenda View",
            execute: () => _vm.CalendarVm?.ShowAgendaCommand.Execute(null),
            defaultKey: Key.A, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarPaneFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.viewDay", category: "Calendar", title: "Day View",
            execute: () => _vm.CalendarVm?.ShowDayCommand.Execute(null),
            defaultKey: Key.D, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarPaneFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.viewWeek", category: "Calendar", title: "Week View",
            execute: () => _vm.CalendarVm?.ShowWeekCommand.Execute(null),
            defaultKey: Key.W, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarPaneFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.drillIntoDay", category: "Calendar", title: "Open Selected Day",
            execute: DrillIntoSelectedDay,
            defaultKey: Key.Return, defaultModifiers: ModifierKeys.None,
            isAvailable: () => MonthGrid.IsKeyboardFocusWithin && _vm.CalendarVm?.SelectedMonthCell != null));
        _registry.Register(new CommandDefinition(
            id: "calendar.viewMonth", category: "Calendar", title: "Month View",
            execute: () => _vm.CalendarVm?.ShowMonthCommand.Execute(null),
            defaultKey: Key.M, defaultModifiers: ModifierKeys.None,
            isAvailable: () => CalendarPaneFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.prevPeriod", category: "Calendar", title: "Previous Day or Week",
            execute: () => _vm.CalendarVm?.PreviousPeriodCommand.Execute(null),
            defaultKey: Key.Left, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => CalendarPaneFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.nextPeriod", category: "Calendar", title: "Next Day or Week",
            execute: () => _vm.CalendarVm?.NextPeriodCommand.Execute(null),
            defaultKey: Key.Right, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => CalendarPaneFocused));
        _registry.Register(new CommandDefinition(
            id: "calendar.goToDate", category: "Calendar", title: "Go to Date",
            execute: () => _vm.CalendarVm?.RequestGoToDateCommand.Execute(null),
            defaultKey: Key.G, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => _vm.IsCalendarView));

        // Install the WM_CONTEXTMENU hook before WebView2 init. WebView2 initialization
        // creates an out-of-process HWND that grabs Win32 focus without WPF tracking it,
        // leaving Keyboard.FocusedElement null. If the user presses Shift+F10 before the
        // Input-priority FocusActiveMessagePanel dispatches land, WPF routes WM_CONTEXTMENU
        // to DefWindowProc and the Win32 system menu appears instead of our context menu.
        // The hook intercepts WM_CONTEXTMENU first and synchronously parks WPF focus on the
        // active panel, giving WPF a non-null FocusedElement to route ContextMenuOpening from.
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnWmContextMenu);
        // Alt pressed while reading: see MenuBarAccess.
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnWmKeyMenu);
        MainMenuBar.IsKeyboardFocusWithinChanged += OnMenuBarFocusWithinChanged;

        // Create the WebView2 environment — always needed, shared with MessageWindow instances.
        try
        {
            // ui-probe (#180): an isolated, throwaway user-data folder under the
            // capture dir — the probe must never write outside its own dirs, and
            // must not contend with a live QuickMail's shared browser instance.
            var userDataFolder = (Application.Current as App)?.UiProbe is { } probeOptions
                ? Path.Combine(probeOptions.CaptureDir, "webview2-data")
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "QuickMail", "WebView2");
            _webViewEnvironment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        }
        catch (Exception ex)
        {
            LogService.Log("WebView2 environment creation failed", ex);
        }

        // Initialize the reading pane WebView2 only when it will actually be used.
        // In Window mode the reading pane is never shown, and creating the browser
        // HWND in the main window lets screen readers enter browse mode for it —
        // causing Down arrow to read message content instead of navigating the list.
        // Lazy initialization fires when the user switches away from Window mode.
        if (FirstOpenPrototype.FocusHiddenBrowserAtStart && _webViewEnvironment is { } firstEnvironment)
            await FocusHiddenBrowserAsync(firstEnvironment, keep: _vm.MessageOpenMode == MessageOpenMode.Window);   // prototype for #1481
        if (_vm.MessageOpenMode != MessageOpenMode.Window)
            await InitReadingPaneWebViewAsync();

        // ui-probe (#180): no update check, no background sync, no startup dialogs —
        // the probe boots offline against the fixture cache, drives to its surface,
        // captures, and exits. Everything network- or dialog-shaped is gated off.
        var uiProbe = (Application.Current as App)?.UiProbe;

        if (uiProbe is null)
        {
            _ = _vm.CheckForUpdateInBackgroundAsync();
            // #971: waits for startup to settle first, then at most once a day; never blocks anything.
            _ = _vm.WatchForSoundSchemeUpdatesAsync();
        }

        var firstAccount = _vm.Accounts.FirstOrDefault();
        if (firstAccount == null)
        {
            // Stamp the running version even on the account-less path (dialog suppressed —
            // Add Account is about to open) so an update applied before the first
            // account exists still gets its one installed notice later.
            _vm.MaybeShowUpdateInstalledNotice(dialogAllowed: false);
            // A quiet start (#770) must not open a modal at sign-in over a window never shown.
            _startupLoadFinished = true;
            if (IsQuietStart)
            {
                CompleteQuietStartLoad(() => { ShowEmailFileOpenFailuresBeforeStartupDialogs(); OpenFirstAccountSetup(); ShowSettingsImportResult(); });
            }
            else
            {
                // Why an email file did not open, before Add Account (ShowEmailFileOpenFailures).
                ShowEmailFileOpenFailuresBeforeStartupDialogs();
                OpenFirstAccountSetup();
                // An import that left no accounts (one that failed, or carried none) still reports
                // at this start (#507), once Add Account is out of the way.
                ShowSettingsImportResult();
            }
            return;
        }

        // Show local cache immediately so the UI is never blank on startup.
        await _vm.InitialLoadAsync();

        // A quiet start (#770) was shown minimized without activation; focusing into it now risks
        // activating it over whatever the user is doing, so focus waits with the startup dialogs.
        if (!IsQuietStart)
            FocusActiveMessagePanel();

        // Populate the Views menu from saved views loaded at startup.
        RebuildViewsMenu();

        if (uiProbe != null)
        {
            // Fire-and-forget by design: the driver owns the rest of the process
            // lifetime and exits the app with its own code when done.
            var capture = ((App)Application.Current).ScreenshotCapture!;
            _ = new UiProbeDriver(this, _vm, _registry, uiProbe, capture).RunAsync();
            return;
        }

        // Connect accounts and sync new mail in the background; messages trickle in via FolderSynced.
        _ = _vm.StartBackgroundSyncAsync();

        // From here an email file handed over by a later launch holds nothing back (HoldStartupFocusForEmailFile).
        _startupLoadFinished = true;
        if (IsQuietStart)
        {
            CompleteQuietStartLoad(() =>
            {
                FocusActiveMessagePanel();
                RunStartupNotices();
            });
            return;
        }

        RunStartupNotices();
    }

    // ── Quiet start at sign-in (#770) ───────────────────────────────────────────
    //
    // Started by Windows at sign-in with Start minimized on, the window holds its focus and its
    // one-time startup dialogs (or, with no accounts, the Account Manager) until the user first
    // brings QuickMail up — from the taskbar, Alt+Tab, the tray icon, a notification, or launching
    // it again. A dialog at sign-in would land over whatever the user had started doing. When that
    // work runs is QuietStartGate's decision; this is only the wiring. The listener and the tray
    // hide are set up at the very start of OnLoaded, before any await, so an activation during a
    // slow load is never missed and the window is never hidden from under a user who just opened it.

    // A start to open an email file from File Explorer holds back the same work, through the same gate,
    // so the file's window keeps focus (StartupFocusPolicy). That window is not minimized or hidden: the
    // main window is shown without activation behind the file's window, and the work runs when the user
    // first comes to it, by Alt+Tab or by closing the file's window.

    private QuietStartGate? _quietStartGate;   // non-null only for a quiet start or a start to open a file

    private bool IsQuietStart => _quietStartGate is not null;

    private void BeginQuietStart(bool atSignIn)
    {
        // A file handed over before Loaded may have started it already (HoldStartupFocusForEmailFile).
        if (_quietStartGate is not null) return;
        _quietStartGate = new QuietStartGate();
        if (IsActive && StartupFocusPolicy.EarlyActivationCounts(atSignIn))
        {
            // Already brought up between Show and Loaded: nothing to hide, nothing to wait for.
            _quietStartGate.Activated();
            return;
        }
        Activated += OnQuietStartActivated;
        if (!atSignIn) return;

        // With close-to-tray on, the notification area is where a background QuickMail lives;
        // otherwise it stays minimized on the taskbar.
        var cfg = _configService.Load();
        if (cfg.CloseToTray)
            HideToTray(cfg);
    }

    /// <summary>
    /// QuickMail was asked to open email files, at its start or by a later launch, and none opened (the
    /// file is gone, or is not an email). The main window comes forward after all, from minimized or the
    /// notification area too, rather than leave the user in File Explorer wondering, and runs any focus
    /// and startup work it was holding back for the file's window. The reason is then given in a box
    /// (<see cref="ShowEmailFileOpenFailures"/>).
    /// </summary>
    public void EndEmailFileStartWithNothingOpened()
    {
        RestoreFromTray();
        if (_quietStartGate is not null)
        {
            // The activation above has usually run it already, through OnQuietStartActivated; the gate hands
            // the work back only once, so asking again is harmless and covers a window that was active anyway.
            Activated -= OnQuietStartActivated;
            RunQuietStartWork(_quietStartGate.Activated());
        }
    }

    // Email files asked for from outside that could not be opened, and when their boxes are due.
    private readonly EmailFileFailureQueue _emailFileFailures = new();

    /// <summary>
    /// Every file of a request from outside has been tried, and the main window brought forward if none
    /// opened (<see cref="EndEmailFileStartWithNothingOpened"/>). Says why each failed one could not be
    /// opened, in an error box, as other programs do. When none opened, the boxes wait for the startup
    /// focus and come before the startup dialogs (<see cref="ShowEmailFileOpenFailuresBeforeStartupDialogs"/>),
    /// so they close onto the message list; see <see cref="EmailFileFailureQueue"/>.
    /// </summary>
    public void ShowEmailFileOpenFailures(IReadOnlyList<EmailFileOpenFailure> failures, bool anyOpened)
    {
        // Background: after the window a file that did open has asked for has been shown and activated.
        if (_emailFileFailures.Add(failures, anyOpened))
            Dispatcher.BeginInvoke(ShowPendingEmailFileOpenFailures, System.Windows.Threading.DispatcherPriority.Background);
    }

    // The startup focus has gone to the message list and its dialogs are next: boxes waiting for this go first.
    private void ShowEmailFileOpenFailuresBeforeStartupDialogs()
    {
        if (_emailFileFailures.StartupWorkStarting()) ShowPendingEmailFileOpenFailures();
    }

    private void ShowPendingEmailFileOpenFailures()
    {
        // One at a time: a request that fails while a box is up is queued and shown by this loop.
        if (!_emailFileFailures.TryBeginShowing()) return;
        var ownedByThis = false;
        try
        {
            while (_emailFileFailures.TakeNext() is { } failure)
            {
                // Owned by the window the user is in: this one when nothing opened, else a message window that did.
                var owner = SafeModal.OwnerFor(this);
                ownedByThis |= owner == this;
                SafeModal.MessageBox(owner, failure.Message, EmailFileOpenFailure.Caption,
                                     MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            _emailFileFailures.EndShowing();
            LogService.Log("Could not show why an email file did not open", ex);
        }
        // Back to a message, as after the startup notices: focus the startup work queued may have run while
        // the box had this window disabled, and the box closing does not reliably put it back.
        if (ownedByThis && IsActive) FocusActiveMessagePanel();
    }

    /// <summary>
    /// A later launch handed this QuickMail an email file to open while it was still starting, before its
    /// first load had finished. The file's window is where the user will be, so the main window holds
    /// back its focus and startup dialogs exactly as for a start with the file on its own command line.
    /// Nothing to do once load has finished (nothing is held back then) or when already holding back.
    /// </summary>
    public void HoldStartupFocusForEmailFile()
    {
        if (_startupLoadFinished || _quietStartGate is not null) return;
        BeginQuietStart(atSignIn: false);
    }

    // Set when OnLoaded has done its focus and startup work, or handed it to the gate.
    private bool _startupLoadFinished;

    private void OnQuietStartActivated(object? sender, EventArgs e)
    {
        Activated -= OnQuietStartActivated;
        RunQuietStartWork(_quietStartGate!.Activated());
    }

    private void CompleteQuietStartLoad(Action work) =>
        RunQuietStartWork(_quietStartGate!.LoadCompleted(work));

    private void RunQuietStartWork(Action? work)
    {
        // Out of the Activated handler, so a startup dialog never opens inside activation.
        if (work is not null)
            Dispatcher.BeginInvoke(work, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void RunStartupNotices()
    {
        // Why an email file this start was asked to open did not open: before anything else, since the
        // user has just asked for it (ShowEmailFileOpenFailures).
        ShowEmailFileOpenFailuresBeforeStartupDialogs();

        // A settings import applied at this start (#507) comes first: it is what the user restarted for.
        ShowSettingsImportResult();

        // One-time desktop shortcut offer for installed copies — after the window is up and
        // the background sync has been kicked off, so the dialog does not delay startup;
        // the offer handler restores focus to the message panel explicitly on close.
        _vm.MaybeOfferDesktopShortcut();

        // "QuickMail Update Installed" notice, once per applied update. After the shortcut
        // offer so a first-run-after-migration launch never stacks two dialogs.
        _vm.MaybeShowUpdateInstalledNotice();

        // "A native ARM build exists" notice, once per version, and only when this x64 copy is
        // emulated on an ARM64 device. Last of the startup notices: it is the least urgent of
        // them, and going last keeps it from talking over a dialog either of the two above may
        // have opened.
        _vm.MaybeAnnounceNativeArmAvailable();
    }

    // ── ui-probe hooks (#180) — internal, driver-only; never user-reachable ──

    /// <summary>Opens the Settings dialog exactly as the menu item would (modal).</summary>
    internal void ShowSettingsDialogForProbe() => MenuSettings_Click(this, new RoutedEventArgs());

    /// <summary>Opens the command palette exactly as Ctrl+Shift+P would (modal).</summary>
    internal void OpenCommandPaletteForProbe() => OpenCommandPalette();

    /// <summary>
    /// Opens AND renders a message exactly as a notification activation would —
    /// the VM command alone loads the detail but the body render lives in this
    /// window's open path, so the probe must come through here.
    /// </summary>
    internal Task OpenMessageForProbeAsync(Guid accountId, string folder, string messageId) =>
        OpenMessageByIdentityAsync(accountId, folder, messageId);

    /// <summary>
    /// Exits the app with the given code, bypassing close-to-tray (which would
    /// otherwise turn the probe's exit into a minimize and hang the orchestrator).
    /// </summary>
    internal void ForceExit(int exitCode)
    {
        _explicitExit = true;
        Application.Current.Shutdown(exitCode);
    }

    /// <summary>
    /// Raised when the reading pane has finished rendering a message body —
    /// after WebView2 NavigationCompleted and the idle turn that lets the frame
    /// present. The probe driver's settle signal for the reading-pane surface.
    /// </summary>
    internal event Action? MessageBodyRendered;

    // WM_CONTEXTMENU hook: fires synchronously before DefWindowProc so we can ensure
    // Keyboard.FocusedElement is non-null before WPF routes ContextMenuOpening.
    // Without this, the first Shift+F10 after startup shows the Win32 system menu
    // because WebView2 init steals Win32 focus without WPF tracking it (issue #148).
    // ── Alt from inside the message body ──────────────────────────────────────

    /// <summary>Set when the menu bar was entered by an Alt pressed in the message body, so leaving it goes back there.</summary>
    private bool _menuEnteredFromBody;

    /// <summary>
    /// Alt pressed while the message body has focus reaches Windows, not WPF, and came back as the
    /// system menu (Restore, Move, Size…). Answer it with the menu bar instead — File selected, as
    /// Alt does everywhere else in the window. Alt+Space still opens the system menu.
    /// </summary>
    private IntPtr OnWmKeyMenu(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!MenuBarAccess.IsKeyboardMenuKey(msg, wParam, lParam, out var letter)) return IntPtr.Zero;
        // Already in the menus (Alt+F just opened File, say): this is the Alt being released, not a new press.
        if (MainMenuBar.IsKeyboardFocusWithin) return IntPtr.Zero;
        // Only where WPF could not see the key itself: focus in the message body, or nowhere WPF knows of.
        if (!IsMessageBodyFocused && Keyboard.FocusedElement is not null) return IntPtr.Zero;

        handled = true;
        var fromBody = _vm.IsMessageOpen && IsMessageBodyFocused;
        Dispatcher.InvokeAsync(() =>
        {
            _menuEnteredFromBody = fromBody;
            if (letter == '\0') MenuBarAccess.EnterMenuMode(MainMenuBar);
            else if (!MenuBarAccess.OpenByAccessKey(MainMenuBar, letter)) _menuEnteredFromBody = false;
        }, DispatcherPriority.Input);
        return IntPtr.Zero;
    }

    /// <summary>
    /// Alt+letter pressed in the message body (relayed by <see cref="MenuBarAccess.AltKeyRelayScript"/>):
    /// a command bound to that gesture runs, as it would from anywhere else in the window; otherwise
    /// the menu with that access key opens.
    /// </summary>
    private void OnAltKeyFromBody(char letter)
    {
        if (Enum.TryParse<Key>(char.IsDigit(letter) ? "D" + letter : letter.ToString().ToUpperInvariant(), out var key)
            && _registry.FindByGesture(key, ModifierKeys.Alt) is { } command)
        {
            _origin.Run(FocusPlace.MessageBody, command.Execute);
            return;
        }
        _menuEnteredFromBody = _vm.IsMessageOpen;
        if (!MenuBarAccess.OpenByAccessKey(MainMenuBar, letter)) _menuEnteredFromBody = false;
    }

    /// <summary>
    /// Leaving a menu bar that was entered from the message body — Escape, or a command that did not
    /// put focus anywhere itself — goes back to the message, where WPF's own "restore focus" cannot
    /// reach: it only knows WPF elements, and the body is not one.
    /// </summary>
    private void OnMenuBarFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue || !_menuEnteredFromBody) return;
        Dispatcher.InvokeAsync(ReturnToBodyAfterMenu, DispatcherPriority.Input);
    }

    private void ReturnToBodyAfterMenu()
    {
        if (!_menuEnteredFromBody) return;
        if (!IsActive) return;              // a dialog opened from the menu; OnActivated finishes this
        _menuEnteredFromBody = false;
        var focused = Keyboard.FocusedElement;
        if (_vm.IsMessageOpen && (focused is null || ReferenceEquals(focused, this) || ReferenceEquals(focused, MessageBody)))
            ReturnFocusToMessageBody();
    }

    private IntPtr OnWmContextMenu(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_CONTEXTMENU = 0x007B;
        if (msg == WM_CONTEXTMENU)
        {
            var focused = Keyboard.FocusedElement;
            LogService.Debug($"[ATTLOG] WM_CONTEXTMENU: FocusedElement={focused?.GetType().Name ?? "null"}, " +
                           $"AttachListFocusWithin={ReadingPaneAttachmentList.IsKeyboardFocusWithin}, " +
                           $"AttachListFocused={ReferenceEquals(focused, ReadingPaneAttachmentList)}");

            // lParam is -1 for a keyboard-raised menu, screen coordinates for a mouse one. This
            // hook is on the top-level HWND, so a right-click anywhere in the window arrives here
            // too, and only the keyboard gesture is ours to answer.
            var keyboardRaised = (long)lParam == -1;

            var decision = ContextMenuFocusPolicy.Decide(
                ReadingPaneAttachmentList.IsKeyboardFocusWithin,
                _messageBodyHasFocus, _vm.IsMessageOpen, focused != null);

            // Belt and braces, not the operative fix for #672. In practice this hook does not see
            // the gesture while the body has focus at all: WM_CONTEXTMENU goes to the WebView2's
            // own child HWND and stops there — /debug logs across several sessions show no firing
            // here for a Shift+F10 pressed while reading. The guard covers the case where it does
            // arrive, since with no WPF focus DefWindowProc answers with the Win32 system menu
            // (issue #148). Only the keyboard gesture is suppressed, and the repair below still
            // answers everything else that reaches it. One behaviour does change: a right-click
            // inside the body while reading used to run the repair and pull keyboard focus out of
            // the message. It no longer does, which is the better answer — WPF routes a mouse
            // context menu from the hit-test target, not from Keyboard.FocusedElement.
            if (keyboardRaised && decision == ContextMenuFocusPolicy.Decision.LeaveFocusInMessageBody)
            {
                handled = true;
                return IntPtr.Zero;
            }

            if (decision == ContextMenuFocusPolicy.Decision.RepairFocus)
            {
                FocusPanelSynchronously();

                // On the very first Shift+F10 after launch, WebView2 still holds Win32 focus, so the
                // .Focus() above only takes effect on a later dispatcher tick — too late for THIS
                // message. WPF then has no focused element to route ContextMenuOpening from, falls
                // through to DefWindowProc, and the Win32 system menu (Move/Size/Close) appears
                // instead of our menu (issue #148, recurring). Swallow the message so that system
                // menu can't show, and open the active panel's context menu once focus has settled.
                // This branch is a no-op whenever .Focus() did establish focus synchronously, so it
                // only ever affects the otherwise-broken first press.
                if (Keyboard.FocusedElement == null)
                {
                    handled = true;
                    Dispatcher.BeginInvoke(OpenActivePanelContextMenu, DispatcherPriority.Input);
                }
            }
        }
        return IntPtr.Zero;
    }

    // Opens the context menu for whichever message panel is active, placed on that panel. Used only
    // as the deferred recovery when the first post-launch Shift+F10 arrived with no WPF focus (see
    // OnWmContextMenu). By the time this runs, Win32 focus has settled onto the main window, so the
    // panel's own selection-based menu resolves correctly.
    private void OpenActivePanelContextMenu()
    {
        FocusPanelSynchronously();

        ContextMenu? menu = null;
        FrameworkElement? target = null;

        if (_vm.IsConversationsView && ConversationTree.Items.Count > 0)
        {
            target = ConversationTree;
            menu = ConversationTree.SelectedItem is ConversationGroup
                ? (ContextMenu)FindResource("ConversationGroupContextMenu")
                : (ContextMenu)FindResource("MessageContextMenu");
        }
        else if (_vm.IsFromView && SenderGroupTree.Items.Count > 0)
        {
            target = SenderGroupTree;
            menu = SenderGroupTree.SelectedItem is SenderGroup
                ? (ContextMenu)FindResource("SenderGroupContextMenu")
                : (ContextMenu)FindResource("MessageContextMenu");
        }
        else if (_vm.IsToView && ToGroupTree.Items.Count > 0)
        {
            target = ToGroupTree;
            menu = ToGroupTree.SelectedItem is SenderGroup
                ? (ContextMenu)FindResource("ToGroupContextMenu")
                : (ContextMenu)FindResource("MessageContextMenu");
        }
        else if (_vm.IsMessagesView && MessageList.Items.Count > 0)
        {
            target = MessageList;
            menu = (ContextMenu)FindResource("MessageContextMenu");
        }

        if (menu == null || target == null) return;
        menu.PlacementTarget = target;
        // Shift+F10 reached Windows, not WPF, so WPF may think the mouse was last used: say it was
        // the keyboard, so a pointer resting where the menu opens cannot pick an item (#1121).
        MenuPointerGuard.TreatNextOpenAsKeyboard();
        menu.IsOpen = true;
    }

    // Synchronous panel focus — no Dispatcher.InvokeAsync — used from the Win32 hook
    // where we must update Keyboard.FocusedElement before the hook returns.
    private void FocusPanelSynchronously()
    {
        if (_vm.IsCalendarView)           CalendarList.Focus();
        else if (_vm.IsConversationsView)  ConversationTree.Focus();
        else if (_vm.IsFromView)           SenderGroupTree.Focus();
        else if (_vm.IsToView)             ToGroupTree.Focus();
        else                               MessageList.Focus();
    }

    // Fallback for when a rebuild removed the focused ListViewItem; WPF then routes ContextMenuOpening to the Window and Shift+F10 would show the Win32 system menu.
    private void OnWindowContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var srcType  = e.OriginalSource?.GetType().Name ?? "null";
        var inAttach = e.OriginalSource is DependencyObject x && IsDescendantOf(ReadingPaneAttachmentList, x);
        LogService.Debug($"[ATTLOG] OnWindowContextMenuOpening: Handled={e.Handled}, OrigSrc={srcType}, InAttachList={inAttach}");

        if (e.Handled) return;

        // Only act as the message-list fallback, and only for a gesture that has no menu of its own
        // to open.
        //
        // ContextMenuOpening BUBBLES. A gesture raised inside a control that owns a ContextMenu
        // passes through this Window-level handler on the way up, BEFORE WPF opens the menu it
        // found — so marking the event handled here cancels that control's menu and substitutes the
        // message one. Every control that owns a ContextMenu therefore has to bail out here:
        //
        //   FolderList                  — #255: Shift+F10 on a folder offered Reply/Reply All.
        //   AccountList                 — the same thing on an account. Missed when #255 fixed the
        //                                 folder tree, so Shift+F10 on an account gave the message
        //                                 menu unless the message list happened to be empty.
        //   ReadingPaneAttachmentList   — handles Shift+F10 itself and owns its menu.
        //   SyncRangeButton, ViewModeButton — toolbar buttons whose ContextMenu is their dropdown.
        //                                 Shift+F10 on one is the keyboard way to the same menu the
        //                                 Click handler opens.
        //   ConversationTree, SenderGroupTree, ToGroupTree — each declares a ContextMenu and swaps in
        //                                 the right one from its ContextMenuOpening handler, which marks the
        //                                 event handled ONLY when nothing is selected, so in every
        //                                 ordinary case the gesture arrives here unhandled. What
        //                                 kept them working was the IsMessagesView test below being
        //                                 false in their views — true today, and nothing states it
        //                                 has to stay true. Listed here so it does not matter.
        //
        // ContextMenuFallbackTests sweeps the XAML for a control that gains a menu and is not
        // listed here — the failure is invisible in review, since the XAML is correct and the menu
        // simply never appears.
        if (e.OriginalSource is DependencyObject src
            && (IsDescendantOf(FolderList, src)
                || IsDescendantOf(AccountList, src)
                || IsDescendantOf(ReadingPaneAttachmentList, src)
                || IsDescendantOf(SyncRangeButton, src)
                || IsDescendantOf(ViewModeButton, src)
                || IsDescendantOf(ConversationTree, src)
                || IsDescendantOf(SenderGroupTree, src)
                || IsDescendantOf(ToGroupTree, src)))
            return;

        if (_vm.IsMessagesView && MessageList.Visibility == Visibility.Visible
            && MessageList.Items.Count > 0)
        {
            var cm = (ContextMenu)FindResource("MessageContextMenu");
            cm.PlacementTarget = MessageList;
            cm.IsOpen = true;
            e.Handled = true;
        }
    }

    // Global key handler (PreviewKeyDown so it fires before any child can swallow the event).
    private async void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = e.KeyboardDevice.Modifiers;
        var key = e.Key == Key.System
            ? e.SystemKey
            : e.Key == Key.ImeProcessed
                ? e.ImeProcessedKey
                : e.Key;

        // ── Tutorial interception (must run before all other handling) ────────────
        if (_tutorialVm?.IsActive == true)
        {
            if (_tutorialVm.CheckKeyPress(key, modifiers))
            {
                e.Handled = true;
                return;
            }
            // Wrong key — announce what was pressed so the user gets feedback.
            // Skip bare modifier keys (Ctrl, Shift, Alt, Win) — they aren't
            // meaningful attempts and would just be noise.
            if (!IsModifierKey(key))
            {
                var pressed = FormatKeyGesture(key, modifiers);
                AccessibilityHelper.Announce(this,
                    $"You pressed {pressed}. Try again.",
                    interrupt: true, category: AnnouncementCategory.Result);
            }
            e.Handled = true;
            return;
        }

        // ── Escape inside an open menu, context menu or combo list belongs to it ───
        // This handler tunnels ahead of them, so without this an Escape that should close the
        // File menu closed the reading pane or a search under it instead.
        if (key == Key.Escape
            && (EscapeOwnership.BelongsToOpenUi(Keyboard.FocusedElement as DependencyObject, this)
                || EscapeOwnership.BelongsToOpenUi(e.OriginalSource as DependencyObject, this)))
            return;

        // ── Shift+F10 pre-focus ───────────────────────────────────────────────────
        // PreviewKeyDown fires before WM_CONTEXTMENU is generated by DefWindowProc.
        // If the active message panel doesn't have WPF keyboard focus yet (e.g. on
        // the very first press after startup, while the Input-priority row focus
        // dispatch is still pending), ContextMenuOpening has no WPF element to route
        // from and falls through to the Win32 system menu.  Synchronously moving focus
        // to the panel here gives ContextMenuOpening a real element to route from.
        if (key == Key.F10 && modifiers == ModifierKeys.Shift)
        {
            var focused = Keyboard.FocusedElement;
            LogService.Debug($"[ATTLOG] OnWindowKeyDown Shift+F10: FocusedElement={focused?.GetType().Name ?? "null"}, " +
                           $"AttachListFocusWithin={ReadingPaneAttachmentList.IsKeyboardFocusWithin}");
            // Unchanged: the attachment list opens its ContextMenu correctly via WM_CONTEXTMENU
            // and needs no focus redirect.
            if (ReadingPaneAttachmentList.IsKeyboardFocusWithin)
                return;

            switch (ContextMenuFocusPolicy.Decide(
                        ReadingPaneAttachmentList.IsKeyboardFocusWithin,
                        _messageBodyHasFocus, _vm.IsMessageOpen, focused != null))
            {
                // Reading the message body is NOT "no focus" (issue #672). This repair fired while
                // the user was simply reading and moved focus to the message list — the whole bug.
                // It never marks the event handled, so nothing here consumes the gesture: with
                // focus inside the WebView2's child HWND it goes to Chromium, which now answers it
                // with the link menu (#671).
                // break, not return: skipping the repair is the whole point, but the rest of this
                // handler must still run. Nothing binds Shift+F10 by default, so returning here
                // looked equivalent — except to someone who has remapped it in keyboard
                // customizations, whose command would then silently do nothing while reading.
                case ContextMenuFocusPolicy.Decision.LeaveFocusInMessageBody:
                    break;

                // Nothing holds focus and no message is open: the startup case this repair exists
                // for. Give ContextMenuOpening a real element to route from.
                case ContextMenuFocusPolicy.Decision.RepairFocus:
                    if (_vm.IsConversationsView)      ConversationTree.Focus();
                    else if (_vm.IsFromView)           SenderGroupTree.Focus();
                    else if (_vm.IsToView)             ToGroupTree.Focus();
                    else if (_vm.IsMessagesView)       MessageList.Focus();
                    break;

                // Focus is already in a real panel — the folder tree, the account list, a message
                // panel — so that panel's own menu opens. Redirecting on any non-message focus
                // wrongly replaced the folder tree's FolderContextMenu with the message menu
                // (#255 follow-up: Shift+F10 on the folder list showed Reply/Reply All instead of
                // New/Move/Delete Folder). Falls through to the rest of the handler exactly as
                // before, so a user-remapped binding on this gesture still dispatches.
                case ContextMenuFocusPolicy.Decision.LeaveAlone:
                    break;
            }
            // Do not mark e.Handled — WM_CONTEXTMENU must still fire so ContextMenuOpening
            // reaches the tree/list handler and opens the QuickMail context menu.
        }

        // ── Navigation shortcuts (hardcoded, not in the command registry) ──────────
        if (modifiers == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.D0: ToolbarFirstButton.Focus(); e.Handled = true; return;

                case Key.D1:
                    if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(1); e.Handled = true; return; }
                    ListRowFocus.FocusSelectedRow(AccountList); e.Handled = true; return;

                case Key.D2:
                    if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(2); e.Handled = true; return; }
                    FocusFolderTree(); e.Handled = true; return;

                case Key.NumPad2:
                case Key.Y:
                    FocusFolderTree(); e.Handled = true; return;

                case Key.D3:
                    if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(3); e.Handled = true; return; }
                    FocusMessageListPane();
                    e.Handled = true; return;

                case Key.D4: if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(4); e.Handled = true; return; } break;
                case Key.D5: if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(5); e.Handled = true; return; } break;
                case Key.D6: if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(6); e.Handled = true; return; } break;
                case Key.D7: if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(7); e.Handled = true; return; } break;
                case Key.D8: if (_vm.ShowTabStrip) { _vm.ActivateTabByIndex(8); e.Handled = true; return; } break;

                case Key.D9:
                    if (_vm.ShowTabStrip) { _vm.ActivateLastTab(); e.Handled = true; return; }
                    break; // falls through to registry (view.focusStatusBar)
            }
        }
        else if (modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
        {
            // Pane navigation via Ctrl+Alt+1/2/3 — always available regardless of tab mode.
            switch (key)
            {
                case Key.D1: ListRowFocus.FocusSelectedRow(AccountList); e.Handled = true; return;
                case Key.D2: FocusFolderTree();   e.Handled = true; return;
                case Key.D3:
                    FocusMessageListPane();
                    e.Handled = true; return;
            }
        }
        else if (modifiers == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.F6:
                    e.Handled = true;
                    await CycleFocusAsync(true);
                    return;
                case Key.Escape when _vm.IsCalendarView && CalendarPaneFocused
                                     && _vm.CalendarVm?.IsSearchActive == true:
                    // A search is active: first Escape clears it and stays in the list.
                    _vm.CalendarVm.ClearSearch();
                    AccessibilityHelper.Announce(this,
                        $"Search cleared. {_vm.CalendarVm.VisibleEvents.Count} appointment{(_vm.CalendarVm.VisibleEvents.Count == 1 ? "" : "s")}.",
                        interrupt: true, category: AnnouncementCategory.Result);
                    e.Handled = true;
                    return;
                case Key.Escape when _vm.IsCalendarView
                                     && CalendarHasFocus && !CalendarSearchBox.IsKeyboardFocusWithin:
                    // Escape from anywhere in the calendar (the list, grid, Details pane, view radio
                    // group or buttons) returns focus to the folder tree, matching the behaviour of
                    // Escape from the message list. The search box's own Escape clears the search.
                    FocusFolderTree();
                    e.Handled = true;
                    return;
                // Checked before either close, because a message tab renders into this same
                // WebView2 and so has the same link menu. Guarding only the reading-pane case left
                // Tab mode switching views out from under an open menu, with the key marked handled
                // so Chromium never saw it and the menu stayed up over a different view (#671).
                // Only while the body has focus. A claim left standing by a mouse dismissal would
                // otherwise swallow an Escape pressed from the message list or the folder tree,
                // with nothing to connect it to a link.
                // An email link's menu still waiting for its page has no menu on screen yet, so this
                // Escape is not one Chromium would use: it cancels the waiting menu, and is handled,
                // so the page does not relay it as "close the message" as well (#1196 review). Only
                // while the body has focus, as below.
                case Key.Escape when _messageBodyHasFocus && _linkMenu?.TryCancelPending() == true:
                    e.Handled = true;
                    return;
                case Key.Escape when _messageBodyHasFocus && _linkMenu?.TryConsumeEscape() == true:
                    // Deliberately NOT handled: this is a tunnelling handler, so leaving the key
                    // alone is what lets it reach Chromium to dismiss the menu.
                    return;

                case Key.Escape when _vm.MessageOpenMode == MessageOpenMode.Tab
                                     && _vm.ActiveTab is MessageTabViewModel:
                    // In Tab mode the open message fills the pane. Escape returns to the
                    // message-list tab (revealing the list) while leaving the message tab
                    // open in the strip — it does not close the tab (that is Ctrl+W).
                    _vm.ActivateMessageListTab();
                    e.Handled = true;
                    return;
                case Key.Escape when _vm.IsMessageOpen:
                    CloseReadingPane();
                    e.Handled = true;
                    return;
            }
        }
        else if (modifiers == ModifierKeys.Shift && key == Key.F6)
        {
            e.Handled = true;
            await CycleFocusAsync(false);
            return;
        }
        else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.P)
        {
            if (ReferenceEquals(e.OriginalSource, MessageBody))
                DeferWindowOpen("command palette", () => { if (BodyKeyRelay.CanRun(this)) OpenCommandPalette(); },
                    DispatcherPriority.Input, over: this);
            else OpenCommandPalette();
            e.Handled = true;
            return;
        }
        // A text box keeps the keys it edits with, whatever command has them: Delete in the search box takes a
        // character, not the selected message (#1469). Not a read-only one, such as a message's header fields.
        if (e.OriginalSource is TextBoxBase { IsReadOnly: false } && TextBoxKeys.Uses(key, modifiers)) return;

        // ── Registry-based action commands ───────────────────────────────────────
        var cmd = _registry.FindByGesture(key, modifiers);
        if (cmd != null)
        {
            var place = ReferenceEquals(e.OriginalSource, MessageBody) ? FocusPlace.MessageBody : PlaceNow();
            // Whether the command is available and what it acts on are both answered from the same place.
            _origin.Run(place, () =>
            {
                var available = cmd.IsAvailable?.Invoke() ?? true;
                LogService.Debug($"OnWindowKeyDown registry: id='{cmd.Id}' key={key} mod={modifiers} focused={Keyboard.FocusedElement?.GetType().Name} isAvailable={available}");
                if (!available) return;
                // A key from the message body arrives inside WebView2's AcceleratorKeyPressed callback. It
                // runs after that returns: see MessageWindow.DispatchRegistryGesture.
                if (ReferenceEquals(e.OriginalSource, MessageBody))
                    RelayCommandFromBody(() => { if (cmd.IsAvailable?.Invoke() ?? true) cmd.Execute(); });
                else cmd.Execute();
                e.Handled = true;
            });
        }
    }

    /// <param name="from">Where the user was, when that isn't where focus is now: chosen from a menu.</param>
    private void OpenCommandPalette(FocusPlace? from = null)
    {
        var place = from ?? PlaceNow();
        // Remember what had focus so it can be restored. Inside the message body WPF reports nothing focused
        // (#672), so note that separately: otherwise closing a palette opened while reading (#676) dropped
        // the user on the message list.
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var fromMessageBody = IsMessageBodyFocused;

        var palette = new CommandPaletteWindow(_registry) { Owner = this, RunChosen = command => _origin.Run(place, command) };

        if (!(fromMessageBody && _vm.IsMessageOpen))
        {
            // Restore what had focus, falling back to the message list. A chosen command runs after this, so
            // one that moves focus still ends where it put it.
            SafeModal.ShowDialog(palette);
            (previousFocus ?? MessageList).Focus();
            return;
        }

        // From inside the message body the palette is modeless. Opened modally from there it crashed a screen
        // reader, where opened from the message list it did not (#676, found by ear): the modal loop + WebView2 +
        // assistive technology combination CLAUDE.md describes for GrabAddresses, with the same fix.
        //
        // Closing it reactivates this window, and OnActivated would then queue a focus return of its own, racing
        // the one below, which has to wait for a chosen command and respect where that command put focus (or the
        // list, if it closed the message). The flag makes it stand aside until that return has run.
        _paletteRestoresFocus = true;
        _menuEnteredFromBody = false;   // chosen from a menu: the return to the message is the palette's now
        palette.Closed += (_, _) =>
        {
            // Queued at Input priority, behind a chosen command, which the palette queues before it closes. Going
            // back into the WebView2 first would open a dialog with a text box (Go to Folder, New Folder, Save
            // View) straight over a focused message body. While a dialog the command opened is up this window is
            // not active, so this does nothing; and after a command it leaves focus alone if the command put focus
            // somewhere of its own. A message the command closed without placing focus gets the message list, as
            // OnActivated would have given it.
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsActive) return;
                if (palette.CommandChosen)
                {
                    var focused = Keyboard.FocusedElement;
                    var untouched = focused is null || ReferenceEquals(focused, this)
                                    || ReferenceEquals(focused, previousFocus) || IsMessageBodyFocused;
                    if (!untouched) return;
                }
                if (_vm.IsMessageOpen) ReturnFocusToMessageBody();
                // A tab the command went to takes focus itself once it has its message. Sent to the list meanwhile,
                // focus would stay there, as if the user had gone to it.
                else if (_tabShownVersion == _tabChangedVersion) ReturnFocusToMessageList();
            }, DispatcherPriority.Input);

            // Cleared behind that return, so an activation that arrives late is covered too.
            Dispatcher.InvokeAsync(() => _paletteRestoresFocus = false, DispatcherPriority.Input);
        };
        palette.ShowModeless();
    }

    private void ViewModeButton_Click(object sender, RoutedEventArgs e) => OpenViewMenu();

    private void SyncRangeButton_Click(object sender, RoutedEventArgs e)
    {
        var cm = SyncRangeButton.ContextMenu;
        if (cm == null) return;
        cm.PlacementTarget = SyncRangeButton;
        cm.Placement = PlacementMode.Bottom;
        cm.IsOpen = true;
    }

    private void OpenViewMenu()
    {
        var cm = ViewModeButton.ContextMenu;
        if (cm == null) return;
        cm.PlacementTarget = ViewModeButton;
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        cm.IsOpen = true;
    }

    private void FocusFolderTree()
    {
        if (FolderList.Items.Count == 0)
        {
            Report("Folders are still loading.");
            return;
        }

        FolderList.Focus();
        Dispatcher.InvokeAsync(() =>
        {
            if (FolderList.SelectedItem is FolderTreeNode selected &&
                SelectTreeViewNode(FolderList, selected))
                return;

            if (FolderList.ItemContainerGenerator.ContainerFromIndex(0) is TreeViewItem first)
            {
                first.IsSelected = true;
                first.Focus();
                return;
            }

            FolderList.Focus();
        }, DispatcherPriority.Input);
    }

    private async void OpenFolderPicker()
    {
        if (!FoldersAreReady()) return;
        var acctMailFolders = _vm.Accounts
            .Where(a => _vm.CachedFolders.ContainsKey(a.Id))
            .ToDictionary(a => a.Id, a => MainViewModel.CreateAccountMailVirtualFolder(a));
        var picker = new FolderPickerWindow(
            _vm.Accounts,
            _vm.VisibleCachedFolders,   // hidden folders stay out of navigation (#963)
            new[]
            {
                MainViewModel.AllInboxesFolder, MainViewModel.AllMailFolder,
                MainViewModel.AllDraftsFolder,  MainViewModel.AllSentFolder,
                MainViewModel.AllArchiveFolder, MainViewModel.AllTrashFolder,
                MainViewModel.AllFlaggedFolder, MainViewModel.AllWatchedFolder
            },
            initialFolder: _vm.SelectedFolder,
            accountMailFolders: acctMailFolders,
            // Rename Folder in the list (#1083). Hidden folders stay out of it after a rename too.
            folderRenamer: PickerRenameSupport(visibleOnly: true)) { Owner = this };
        var chose = SafeModal.ShowDialog(picker) == true;
        // A folder renamed inside the picker: the tree catches up now the picker's loop is gone, and
        // before the choice is resolved against it, so a renamed folder is found by its new name.
        _vm.CommitPendingFolderTreeRebuild();
        if (chose && picker.SelectedFolder is MailFolderModel folder)
        {
            // Resolve to the live instance from the folder list
            var target = _vm.Folders.FirstOrDefault(f =>
                             !f.IsHeader &&
                             f.FullName.Equals(folder.FullName, StringComparison.OrdinalIgnoreCase) &&
                             (folder.AccountId == Guid.Empty || f.AccountId == folder.AccountId))
                         ?? folder;
            await NavigateThenFocusAsync(() => _vm.SelectFolderCommand.ExecuteAsync(target));
        }
    }

    /// <summary>
    /// Runs a navigation the user started from the keyboard, then puts focus in the message panel —
    /// unless they went somewhere else while it loaded. Focus already follows the cached list into
    /// the message area the moment it is shown (the Messages handler); the navigation itself goes on
    /// to wait for the server, which for All Mail is every account. Refocusing unconditionally at
    /// the end dragged back a user who had moved to another pane or opened a message meanwhile.
    /// </summary>
    private Task NavigateThenFocusAsync(Func<Task> navigate) =>
        NavigateThenFocusAsync(async () => { await navigate(); return true; });

    /// <param name="navigate">Returns false when it went nowhere, and focus is left alone.</param>
    private async Task NavigateThenFocusAsync(Func<Task<bool>> navigate)
    {
        var focusChangesBefore = _focusChanges;
        _keyboardNavigationsPending++;
        bool navigated;
        try { navigated = await navigate(); }
        finally { _keyboardNavigationsPending--; }

        if (NavigationFocusPolicy.ShouldFocusMessagePanel(
                navigated, IsActive, _focusChanges != focusChangesBefore, IsMessageAreaFocused()))
            FocusActiveMessagePanel();
    }

    /// <summary>Every keyboard focus change inside this window, for <see cref="NavigateThenFocusAsync"/>:
    /// "did focus move while it ran" has to count a trip away and back to the same element.</summary>
    private int _focusChanges;

    /// <summary>Keyboard navigations in flight. While one is, a list rebuild for the open folder is
    /// the user's own Enter, not background work, so focus follows it in (see stayInSidePane).</summary>
    private int _keyboardNavigationsPending;

    // Deferred like every other command that can arrive from the reading pane: there the key is
    // delivered inside WebView2's AcceleratorKeyPressed callback, and leaving the message calls
    // back into that WebView2 (NavigateToString) — the re-entrant pattern behind #181.
    private void GoToStartupFolder() =>
        Dispatcher.InvokeAsync(async () =>
        {
            await NavigateThenFocusAsync(_vm.GoToStartupFolderAsync);
        }, DispatcherPriority.Input);

    // When keyboard focus enters a list, ensure an item is selected and — for the
    // Tab while inside the toolbar exits to the adjacent tab stop instead of cycling
    // through every button.  WPF's ToolBar template hard-codes TabNavigation=Cycle on its
    // inner ToolBarPanel, which our XAML attribute cannot override, so we handle it here.
    private void Toolbar_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab) return;
        e.Handled = true;
        var dir = (e.KeyboardDevice.Modifiers & ModifierKeys.Shift) != 0
            ? FocusNavigationDirection.Previous
            : FocusNavigationDirection.Next;
        MainToolbar.MoveFocus(new TraversalRequest(dir));
    }

    // Enter on an account: connect and load folders; focus stays here
    private async void AccountList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            // WPF's own reverse wrap stops at the account list (#106), so it is done here, as the reverse
            // of where Tab came from (#1245): WPF's last stop, unless that is the message body.
            e.Handled = true;
            switch (ReadingPaneTabOrder.BeforeAccountList(_vm.IsMessageOpen, _webViewReady, HasTabStopsAfterBody()))
            {
                case ReadingPaneTabOrder.TabStop.MessageBodyEnd:   EnterMessageBodyFromEnd(); break;
                case ReadingPaneTabOrder.TabStop.LastHeaderField:  FocusLastHeaderField(); break;
                default:                                        FocusLastTabStopInWindow(); break;
            }
            return;
        }

        if (e.Key == Key.Enter && AccountList.SelectedItem is AccountModel account)
        {
            e.Handled = true;
            await _vm.SelectAccountCommand.ExecuteAsync(account);
        }
    }

    // Enter on a folder node: load messages then move focus to the active message panel.
    // Account-group nodes (IsHeader=true) and intermediate path nodes (Folder=null) are skipped.
    private async void FolderList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Unmatched text is not recorded here: the same keystroke comes again as text input.
        if (TryGetTypeAheadKeyText(e, out var searchText) &&
            _typeAhead.TrySelect(searchText, FolderList, SelectFolderByTypedName, recordUnmatched: false))
        {
            e.Handled = true;
            return;
        }

        if (TreeViewFocusHelper.TryTypeAheadBackspace(e, _typeAhead, FolderList)) return;

        if (e.Key == Key.Enter &&
            FolderList.SelectedItem is FolderTreeNode node &&
            node.Folder != null)
        {
            e.Handled = true;
            await NavigateThenFocusAsync(() => _vm.SelectFolderCommand.ExecuteAsync(node.Folder));
        }
    }

    private void TrackWhereFocusIs(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Before the body flag below moves on: it says whether the body is where focus is coming from. Leaving is
        // noted as well as landing: the browser can take focus with no report of it here, and WPF can lose track.
        NoteWhereTheUserIs(e.OldFocus);
        if (IsInMenuOrToolbar(e.NewFocus)) _origin.EnteredBar(IsInListContextMenu(e.NewFocus) ? FocusPlace.Elsewhere : ComingFrom(e.OldFocus));
        else LeaveBar();
        var backToTheMessage = NoteTheWayBackToTheMessage(e.OldFocus, e.NewFocus);
        _messageBodyHasFocus = MessageBodyFocusFlag.AfterWpfFocus(e.NewFocus, MessageBody);
        NoteWhereTheUserIs(e.NewFocus);
        // Last: giving the message focus comes back through here.
        if (backToTheMessage) GiveFocusBackAfterTheBar();
    }

    /// <summary>Set from going into a menu or the toolbar from the message body until focus comes out again.</summary>
    private bool _barEnteredFromBody;

    /// <summary>
    /// Keeps a menu or the toolbar, used from the message body, from giving focus back to a control left before it
    /// (#1473). They give it to the window's logical focus, which a click in the page does not move, so it can
    /// still name a folder in the tree. Forgotten on the way in, focus comes back to the window itself.
    /// </summary>
    /// <returns>Whether this is focus coming back that way: on to the message with it. Focus on any control was
    /// put there by a command or the user, and stays.</returns>
    private bool NoteTheWayBackToTheMessage(object? oldFocus, object? newFocus)
    {
        if (IsInMenuOrToolbar(newFocus))
        {
            // Not the status bar, which counts as the message for commands (#1469): focus goes back there.
            if (IsMessageBodyFocused) _barEnteredFromBody = true;
            // Already the message when F6 or Enter put focus there, and WPF gives it back by itself: too soon for a
            // button that opens a menu.
            if (_barEnteredFromBody && (!ReferenceEquals(FocusManager.GetFocusedElement(this), MessageBody) || OpensAMenu(newFocus)))
                FocusManager.SetFocusedElement(this, null);
            return false;
        }
        if (!_barEnteredFromBody) return false;
        var onTheWindow = ReferenceEquals(newFocus, this);
        // In another window by now: this comes again when they are back in this one.
        if (onTheWindow && !IsActive) return false;
        // The button opens its menu right after this. A menu's keys go to the window Windows has focus in,
        // so focus given to the page now would send the menu's Escape there, which closes the message.
        if (onTheWindow && OpensAMenu(oldFocus))
        {
            Dispatcher.InvokeAsync(GiveFocusBackUnlessAButtonsMenuOpened, DispatcherPriority.Input);
            return false;
        }
        _barEnteredFromBody = false;
        return onTheWindow;
    }

    private bool OpensAMenu(object? focused) =>
        ReferenceEquals(focused, SyncRangeButton) || ReferenceEquals(focused, ViewModeButton);

    // When the menu did open, closing it gives focus to the window again, and that goes on to the message.
    private void GiveFocusBackUnlessAButtonsMenuOpened()
    {
        if (!_barEnteredFromBody || !IsActive || !ReferenceEquals(Keyboard.FocusedElement, this)
            || SyncRangeButton.ContextMenu is { IsOpen: true } || ViewModeButton.ContextMenu is { IsOpen: true }) return;
        _barEnteredFromBody = false;
        GiveFocusBackAfterTheBar();
    }

    // At once, not queued: the command chosen runs after this, and has to find focus in the message, as it does
    // when WPF gives it back there. Dialogs, the palette and Delete all go by that.
    // After Alt, ReturnToBodyAfterMenu still follows, as it does without a click. Without its TabInto a screen reader
    // can stay silent in the page: a click in an empty part of it leaves no line to read on from.
    private void GiveFocusBackAfterTheBar()
    {
        if (_vm.IsMessageOpen) ReturnFocusToMessageBody();
        else ReturnFocusToMessageList();   // it closed while the menu was open
    }

    // The status bar, the toolbar and the menus are only passed through: they leave the note as it is.
    private void NoteWhereTheUserIs(object? focused)
    {
        if (!IsMessageBodyFocused
            && (focused is null || ReferenceEquals(focused, this) || IsInMenuOrToolbar(focused) || IsInStatusBar(focused))) return;
        _origin.WasIn(PlaceOf(focused));
    }

    private bool IsInStatusBar(object? focused) =>
        focused is DependencyObject element && IsDescendantOf(MainStatusBar, element);

    // The command still has to run: a menu queues its own at Render, and a toolbar button raises Click
    // after giving focus back. Background is behind both.
    private void LeaveBar()
    {
        if (_origin.LeftBar() is { } visit)
            Dispatcher.InvokeAsync(() => _origin.Forget(visit), DispatcherPriority.Background);
    }

    // Null when focus was already in a menu or the toolbar, or nowhere: the window was activated again.
    private FocusPlace? ComingFrom(object? oldFocus) =>
        IsInMenuOrToolbar(oldFocus) || (oldFocus is null && !IsMessageBodyFocused) ? null : PlaceOf(oldFocus);

    // The body is asked about first: while it has focus, nothing WPF reports can be where the user is.
    private FocusPlace PlaceOf(object? focused) =>
        IsMessageBodyFocused ? FocusPlace.MessageBody
        : focused is not DependencyObject element ? FocusPlace.Elsewhere
        : IsInStatusBar(element) ? _origin.LastIn
        : IsDescendantOf(FolderList, element) ? FocusPlace.FolderTree
        // The attachments are in the same panel as the fields.
        : DateField.Parent is { } fields && IsDescendantOf(fields, element) ? FocusPlace.MessageFields
        : FocusPlace.Elsewhere;

    // The message list's context menu, or a grouped tree's, is about the rows, wherever focus was before it.
    private bool IsInListContextMenu(object? focused) =>
        focused is DependencyObject element
        && FocusManager.GetFocusScope(element) is ContextMenu { PlacementTarget: { } on }
        && (IsDescendantOf(MessageList, on) || IsDescendantOf(ConversationTree, on)
            || IsDescendantOf(SenderGroupTree, on) || IsDescendantOf(ToGroupTree, on));

    // Where the user is as they press a key. In a menu or the toolbar, where they went in from.
    private FocusPlace PlaceNow() =>
        IsInMenuOrToolbar(Keyboard.FocusedElement)
            ? _origin.Current ?? FocusPlace.Elsewhere
            : PlaceOf(Keyboard.FocusedElement);

    private void FolderList_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Read before it is overwritten with where focus is arriving.
        var lastSpot = _folderTreeSpot;
        RememberFolderTreeSpot(e.NewFocus);

        // Focus was knocked off an item that has just been removed — a refresh found the folder
        // gone (#719). WPF puts it on the tree, the removed item's parent or the first item; land
        // beside where the user was instead of there or on the open folder, which can be anywhere.
        if (e.OldFocus is TreeViewItem removed &&
            lastSpot is { } spot && ReferenceEquals(removed, spot.Container) &&
            System.Windows.Media.VisualTreeHelper.GetParent(removed) == null &&
            LandNearRemovedFolderNode(spot))
            return;

        if (e.OldFocus is DependencyObject oldFocus && IsDescendantOf(FolderList, oldFocus))
            return;

        // Focus handed back to the item the user was on, by a menu or a window closing, stays there.
        // A context menu, the Folder menu or the command palette, a question or a refusal opened from
        // the tree: when it closes, WPF puts focus back on the tree item that had it, as a native tree
        // does, and that item is where the next Shift+F10 acts. Following the open folder here moved
        // focus and selection off it the moment the menu closed, so a second Delete Folder acted on
        // another folder. Only arriving from another pane of this window goes to the open folder.
        // The toolbar gives focus back the same way, and before its button's click is raised, so
        // following the open folder there changed which folder the button acted on (#1278).
        if (e.NewFocus is TreeViewItem &&
            (IsFocusReturning(e.OldFocus) || _origin is { InBar: true, Current: FocusPlace.FolderTree }))
        {
            LogService.Debug("[FOCUS] folder tree: focus returned from a menu, the toolbar or another window; the item keeps it");
            return;
        }

        if (SyncFolderTreeSelection(true))
            return;

        Dispatcher.InvokeAsync(() =>
        {
            if (FolderList.Items.Count == 0)
            {
                FolderList.Focus();
                return;
            }

            FolderList.UpdateLayout();
            if (FolderList.ItemContainerGenerator.ContainerFromIndex(0) is TreeViewItem first)
                first.Focus();
            else
                FolderList.Focus();
        }, DispatcherPriority.Input);
    }

    // Type-ahead for the folder TreeView. Hand-rolled because WPF's TextSearch is disabled by
    // default on TreeView/TreeViewItem, and even when enabled it only matches one level's
    // items — never the visible tree as a whole (see TreeViewFocusHelper.TrySelectNextMatch).
    private void FolderList_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        if (TreeViewFocusHelper.ModifiersAllowTypeAhead &&
            _typeAhead.TrySelect(e.Text, FolderList, SelectFolderByTypedName))
            e.Handled = true;
    }

    private bool SelectFolderByTypedName(string typed) =>
        TreeViewFocusHelper.TrySelectNextMatch(FolderList, FolderList.Items.OfType<FolderTreeNode>(), typed);

    private void MessageList_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (TryHandleMessageListTypeAhead(e.Text))
            e.Handled = true;
    }

    // Walks the TreeView container hierarchy to find and select the target node.
    private static bool SelectTreeViewNode(System.Windows.Controls.ItemsControl parent, FolderTreeNode target, bool focusNode = true)
        => TreeViewFocusHelper.SelectTreeViewNode(parent, target, focusNode);

    private bool SyncFolderTreeSelection(bool focusNode)
    {
        if (_vm.SelectedFolder == null)
            return false;

        var roots = FolderList.Items.OfType<FolderTreeNode>().ToList();
        if (roots.Count == 0)
            return false;

        // A deliberate collapse holds: while the folder the user collapsed around is still the open
        // one, returning to the tree keeps its visible selection rather than re-opening the branch
        // that holds the current folder. Without this, F6 or Ctrl+2 quietly undid Collapse All
        // Folders (#590) the moment the user came back to look at the result. Going to a different
        // folder clears it, so the tree still reveals wherever the user navigates next.
        if (IsStillCollapsedAround(_vm.SelectedFolder) &&
            FolderList.SelectedItem is FolderTreeNode shown &&
            FlattenVisibleFolderNodes(roots).Contains(shown))
            return SelectTreeViewNode(FolderList, shown, focusNode);

        // The copy the user left from, when it still shows the open folder: a favorite (#1056) or a
        // saved view's copy, rather than whichever copy comes first in the tree.
        // Only while it is visible: one inside a collapsed branch has no container to select.
        var current = FolderList.SelectedItem as FolderTreeNode;
        if (current != null &&
            ReferenceEquals(TreeViewFocusHelper.PreferredFolderTreeNode(roots, current, _vm.SelectedFolder), current) &&
            FlattenVisibleFolderNodes(roots).Contains(current))
            return SelectTreeViewNode(FolderList, current, focusNode);

        if (!FindAndExpandFolderPath(roots, _vm.SelectedFolder))
            return false;

        FolderList.UpdateLayout();
        var target = FindFolderTreeNode(roots, _vm.SelectedFolder);
        return target != null && SelectTreeViewNode(FolderList, target, focusNode);
    }

    private static FolderTreeNode? FindFolderTreeNode(System.Collections.Generic.IEnumerable<FolderTreeNode> nodes, MailFolderModel target)
        => TreeViewFocusHelper.FindFolderTreeNode(nodes, target);

    private static bool FindAndExpandFolderPath(System.Collections.Generic.IEnumerable<FolderTreeNode> nodes, MailFolderModel target)
        => TreeViewFocusHelper.FindAndExpandFolderPath(nodes, target);

    private static bool FolderMatches(MailFolderModel left, MailFolderModel right) =>
        left.AccountId == right.AccountId &&
        string.Equals(left.FullName, right.FullName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether keyboard focus is coming back rather than being moved: from nowhere WPF can see (a
    /// message box or another window was active), from an element of another window (a dialog, the
    /// command palette), or from a menu (a context menu or the menu bar), each of which returns focus
    /// to the element that had it when it closes.
    /// </summary>
    internal static bool IsFocusReturning(IInputElement? oldFocus, Window owner)
    {
        if (oldFocus is not DependencyObject old) return true;
        if (IsInMenu(old)) return true;
        return Window.GetWindow(old) is { } window && !ReferenceEquals(window, owner);
    }

    private bool IsFocusReturning(IInputElement? oldFocus) => IsFocusReturning(oldFocus, this);

    /// <summary>
    /// A menu, or an element inside one, a submenu's items included. A menu item only ever lives in a
    /// menu, so it answers on its own: a shown submenu's items sit in a popup whose visual tree ends
    /// at the popup's root, short of the menu. Otherwise the logical parent is tried first, since a
    /// popup's content has the popup as its logical parent but no visual one past the popup root.
    /// </summary>
    internal static bool IsInMenu(DependencyObject element)
    {
        for (DependencyObject? current = element; current != null;
             current = LogicalTreeHelper.GetParent(current)
                       ?? (current is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                              ? System.Windows.Media.VisualTreeHelper.GetParent(current) : null))
        {
            if (current is MenuItem or System.Windows.Controls.Primitives.MenuBase) return true;
        }
        return false;
    }

    private static bool IsDescendantOf(DependencyObject ancestor, DependencyObject descendant)
    {
        DependencyObject? current = descendant;
        while (current != null)
        {
            if (ReferenceEquals(current, ancestor))
                return true;

            current = current switch
            {
                System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D => System.Windows.Media.VisualTreeHelper.GetParent(current),
                FrameworkContentElement fce => fce.Parent,
                _ => null,
            };
        }

        return false;
    }

    private bool TryHandleMessageListTypeAhead(string? text)
        => TryBuildTypeAheadPrefix(text, MessageList, out var prefix)
           && TrySelectMessageListMatch(prefix);

    private bool TrySelectMessageListMatch(string prefix)
    {
        var items = MessageList.Items.OfType<MailMessageSummary>().ToList();
        var current = MessageList.SelectedItem as MailMessageSummary;
        var startIdx = current != null ? items.IndexOf(current) : -1;

        var idx = TypeAheadMatcher.FindNext(items, GetTypeAheadText, startIdx, prefix);
        if (idx < 0)
            return false;

        var candidate = items[idx];
        MessageList.SelectedItem = candidate;
        MessageList.ScrollIntoView(candidate);
        var targetIndex = MessageList.Items.IndexOf(candidate);
        Dispatcher.InvokeAsync(() => ListRowFocus.FocusRow(MessageList, targetIndex), DispatcherPriority.Input);
        return true;
    }

    // Commit route (PreviewTextInput): records the keystroke so the next one extends the prefix.
    private bool TryBuildTypeAheadPrefix(string? text, object scope, out string prefix)
    {
        prefix = string.Empty;
        return TreeViewFocusHelper.ModifiersAllowTypeAhead && _typeAhead.TryAppend(text, scope, out prefix);
    }

    // Peek route (PreviewKeyDown): computes the prefix without recording it. The KeyDown site
    // commits only on a match — a matched KeyDown is marked handled (suppressing the TextInput
    // for that keystroke), while an unmatched one falls through to PreviewTextInput, which
    // commits. Committing on both routes would append the same keystroke twice.
    private bool TryPeekTypeAheadPrefix(string? text, object scope, out string prefix)
    {
        prefix = string.Empty;
        return TreeViewFocusHelper.ModifiersAllowTypeAhead && _typeAhead.TryPeek(text, scope, out prefix);
    }

    // Commits the exact prefix the KeyDown route peeked and matched on.
    private void CommitTypeAheadPrefix(string prefix, object scope) => _typeAhead.Commit(prefix, scope);

    private static bool TryGetTypeAheadKeyText(KeyEventArgs e, out string text)
        => TreeViewFocusHelper.TryGetTypeAheadKeyText(e, out text);

    private static string GetTypeAheadText(object? item) => item switch
    {
        MailMessageSummary msg => string.IsNullOrWhiteSpace(msg.From)
            ? msg.Subject ?? string.Empty
            : msg.From,
        ConversationGroup group => group.Subject ?? string.Empty,
        SenderGroup group => group.SenderName ?? string.Empty,
        FolderTreeNode node => node.Label ?? string.Empty,
        _ => string.Empty,
    };

    private static System.Collections.Generic.IEnumerable<object> GetVisibleConversationItems(System.Collections.Generic.IEnumerable<ConversationGroup> groups)
        => ListEdgePosition.VisibleRows(groups);

    private static System.Collections.Generic.IEnumerable<object> GetVisibleSenderItems(System.Collections.Generic.IEnumerable<SenderGroup> groups)
        => ListEdgePosition.VisibleRows(groups);

    private static void FocusTreeItem(TreeView tree, object item)
    {
        tree.Dispatcher.InvokeAsync(() =>
        {
            tree.UpdateLayout();

            if (FindTreeViewItem(tree, item) is TreeViewItem tvi)
            {
                tvi.IsSelected = true;
                tvi.BringIntoView();
                tvi.Focus();
            }
        }, DispatcherPriority.Input);
    }

    private static TreeViewItem? FindTreeViewItem(ItemsControl parent, object target)
    {
        foreach (var item in parent.Items)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is not TreeViewItem container)
                continue;

            if (ReferenceEquals(item, target))
                return container;

            var child = FindTreeViewItem(container, target);
            if (child != null)
                return child;
        }

        return null;
    }

    private bool TryHandleMessageTreeTypeAhead(
        TreeView tree,
        object? currentSelection,
        System.Collections.Generic.List<object> visibleItems,
        string? text)
        => TryBuildTypeAheadPrefix(text, tree, out var prefix)
           && TrySelectTreeMatch(tree, currentSelection, visibleItems, prefix);

    private static bool TrySelectTreeMatch(
        TreeView tree,
        object? currentSelection,
        System.Collections.Generic.List<object> visibleItems,
        string prefix)
    {
        var startIdx = currentSelection != null ? visibleItems.IndexOf(currentSelection) : -1;
        var idx = TypeAheadMatcher.FindNext(visibleItems, GetTypeAheadText, startIdx, prefix);
        if (idx < 0)
            return false;

        FocusTreeItem(tree, visibleItems[idx]);
        return true;
    }

    // Focuses the first (or currently selected) ListViewItem so Up/Down arrow work
    // immediately after loading a folder.
    //
    // Why the two-step approach:
    //   After an async data load, WPF has queued DataBind (8), Render (7), and
    //   Loaded (6) dispatcher items to update the ListView.  Calling this method
    //   synchronously would run before those items, so ContainerFromIndex returns
    //   null and the fallback MessageList.Focus() gives the *control* focus — not
    //   any row — causing Down arrow to exit to the next tab stop (the toolbar).
    //
    //   Queuing at DispatcherPriority.Input (5) defers execution until all of those
    //   higher-priority items have been processed.  If the VirtualizingStackPanel
    //   still hasn't generated the container (rare first-load scenario), the
    //   ItemContainerGenerator.StatusChanged event covers the remaining gap.
    private void FocusMessageListFirstItem()
    {
        if (MessageList.Items.Count == 0) { MessageList.Focus(); return; }
        if (MessageList.SelectedIndex < 0) MessageList.SelectedIndex = 0;

        var idx = MessageList.SelectedIndex;
        MessageList.ScrollIntoView(MessageList.Items[idx]);

        Dispatcher.InvokeAsync(() => ListRowFocus.FocusRow(MessageList, idx), DispatcherPriority.Input);
    }

    // Focuses the calendar event list, selecting the first event if none is selected.
    // Called by FocusActiveMessagePanel when the calendar virtual folder is active,
    // and by the CalendarPaneFocusRequested event after SelectCalendarAsync loads events.
    private void FocusCalendarList()
    {
        // Month view focuses the grid; the ListBox routes focus to the selected cell.
        if (_vm.CalendarVm?.IsMonthView == true)
        {
            if (MonthGrid.SelectedItem != null
                && MonthGrid.ItemContainerGenerator.ContainerFromItem(MonthGrid.SelectedItem) is ListBoxItem cell)
                cell.Focus();
            else
                MonthGrid.Focus();
            return;
        }

        if (CalendarList.Items.Count == 0) { CalendarList.Focus(); return; }
        if (CalendarList.SelectedIndex < 0) CalendarList.SelectedIndex = 0;

        var idx = CalendarList.SelectedIndex;
        CalendarList.ScrollIntoView(CalendarList.Items[idx]);

        Dispatcher.InvokeAsync(() => ListRowFocus.FocusRow(CalendarList, idx), DispatcherPriority.Input);
    }

    // Enter/T are dispatched through the CommandRegistry (calendar.openSourceMessage,
    // calendar.toggleTodayFilter — registered in OnLoaded), and F5 through mail.refresh
    // (RefreshAsync delegates to the calendar while it's the active view). All three fire
    // before this handler since Window.PreviewKeyDown tunnels first. Arrow keys in an empty
    // list are held by the shared list style (EmptyListArrowKeys).
    // Escape is handled at the window level (returns focus to the folder tree).
    private void CalendarList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        TryShiftTabToFolderTree(e);
    }

    private void MonthGrid_PreviewKeyDown(object sender, KeyEventArgs e) => TryShiftTabToFolderTree(e);

    /// <summary>
    /// Shift+Tab from the pane after the folder tree (the message list or trees, the calendar's event list
    /// or Month grid) goes back to the folder tree, the stop Tab came from. The one
    /// place reverse Tab is routed by hand inside the ring: WPF's reverse traversal cannot enter a
    /// TreeView (TreeViewItem leaves IsTabStop false), so on its own it skipped the tree for the account
    /// list. From the calendar list that was a trap, as the account list's Shift+Tab came back to it.
    /// </summary>
    private bool TryShiftTabToFolderTree(KeyEventArgs e)
    {
        if (e.Key != Key.Tab || Keyboard.Modifiers != ModifierKeys.Shift) return false;
        e.Handled = true;
        if (!SyncFolderTreeSelection(true))
            FolderList.Focus();
        return true;
    }

    /// <summary>
    /// Shift+Tab from the account list with no message open: WPF's own last Tab stop in the window, the
    /// one Tab wraps to the account list from, whatever is showing (the calendar's Delete button, an
    /// open search bar, the tab strip, the message list). See <see cref="ReadingPaneTabOrder"/>.
    /// </summary>
    private void FocusLastTabStopInWindow()
    {
        var moved = MoveFocus(new TraversalRequest(FocusNavigationDirection.Last));

        // Two places WPF's answer needs help. Into a list or tree, focus goes to its selected row, as
        // Tab does, rather than whichever row WPF's reverse entry picks. And WPF's reverse entry cannot
        // enter a TreeView at all: when the last stop is the conversation or sender tree, it falls back
        // through the folder tree to the account list, or nowhere. The message panel is the last stop
        // then, as nothing after it is showing.
        if (!moved || AccountList.IsKeyboardFocusWithin || FolderList.IsKeyboardFocusWithin
            || IsFocusInMessagePanel())
            FocusActiveMessagePanel();
    }

    /// <summary>
    /// The list area comes after the reading pane's body in the window, and its bars and the calendar
    /// have no TabIndex, so when one is showing its stops follow the body in the Tab order and WPF's
    /// last stop is one of them, not the body. See <see cref="ReadingPaneTabOrder"/>.
    /// </summary>
    private bool HasTabStopsAfterBody() =>
        _vm.IsMessageListAreaVisible
        && (_vm.IsContactMailView || _vm.IsSearchResultsView || _vm.IsSearchActive || _vm.IsCalendarView);

    private bool IsFocusInMessagePanel() =>
        MessageList.IsKeyboardFocusWithin || ConversationTree.IsKeyboardFocusWithin
        || SenderGroupTree.IsKeyboardFocusWithin || ToGroupTree.IsKeyboardFocusWithin
        || CalendarList.IsKeyboardFocusWithin || MonthGrid.IsKeyboardFocusWithin;

    // ── Calendar authoring: toolbar buttons, editor launch, delete confirm, Enter activation ──

    /// <summary>Enter on a month cell: dispatched via the calendar.drillIntoDay registration.</summary>
    private void DrillIntoSelectedDay()
    {
        if (_vm.CalendarVm?.SelectedMonthCell == null) return;
        _vm.CalendarVm.DrillIntoDayCommand.Execute(null);
        Dispatcher.InvokeAsync(FocusCalendarList, DispatcherPriority.Input);
    }
    private void CalendarPrev_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.PreviousPeriodCommand.Execute(null);
    private void CalendarNext_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.NextPeriodCommand.Execute(null);
    private void CalendarToday_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.ToggleTodayFilterCommand.Execute(null);

    /// <summary>True when the calendar's main content (event list or Month grid) has focus.</summary>
    private bool CalendarPaneFocused =>
        CalendarList.IsKeyboardFocusWithin || MonthGrid.IsKeyboardFocusWithin;

    /// <summary>
    /// True when focus is anywhere in the calendar view: the list, the Month grid, the Details pane,
    /// the search box or the toolbar. Broader than <see cref="CalendarPaneFocused"/>, which scopes the
    /// calendar's own plain-key gestures.
    /// </summary>
    private bool CalendarHasFocus => CalendarPane.IsKeyboardFocusWithin;

    /// <summary>
    /// The availability of every window command that acts on the mail selection (#1014). The calendar
    /// shows appointments, so a mail command there would act on whatever email was selected last:
    /// one the user cannot see. That was the hazard for Delete, which shares its key with Delete
    /// Appointment and is registered first, so it won the key whenever it was available. Entering
    /// the calendar clears the selection, but opening an invitation's source message from the
    /// calendar sets it again while the calendar is still the view.
    /// </summary>
    private bool CanActOnSelectionOutsideCalendar() => _vm.CanActOnSelection() && !CalendarHasFocus;

    /// <summary>Print is one message: a group header's newest, or a selection of one. For the menus'
    /// dimming only: the command itself stays available so every route can say why it did nothing.</summary>
    private bool HasOnePrintTarget() => CurrentMessageTarget() is { Group: not null } or { Messages.Count: <= 1 };

    /// <summary>Recomputes what the menus' Print item shows as available, as a menu opens.</summary>
    private void RefreshPrintTarget() => _vm.HasPrintTarget = _vm.HasMessageTarget && HasOnePrintTarget();

    /// <summary>New selection loaded into the Details pane: start reading from the first line.</summary>
    private void CalendarDetails_TextChanged(object sender, TextChangedEventArgs e)
        => CalendarDetails.CaretIndex = 0;

    private void CalendarNew_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.NewEventCommand.Execute(null);

    private void CalendarEdit_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.EditEventCommand.Execute(_vm.CalendarVm.SelectedEvent);

    private void CalendarDelete_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.DeleteEventCommand.Execute(_vm.CalendarVm.SelectedEvent);

    /// <summary>
    /// Enter on the calendar list: edit a locally-created appointment, or open the source
    /// invitation email for a harvested invite (the original calendar behaviour).
    /// </summary>
    private void ActivateSelectedCalendarEvent()
    {
        var evt = _vm.CalendarVm?.SelectedEvent;
        if (evt == null) return;

        // A pending meeting invitation opens an RSVP context menu (Accept / Tentative / Decline /
        // Open full appointment) so the user can respond without leaving the calendar to find the
        // source email. Every other row keeps its existing behaviour.
        if (evt.IsPendingInvite)
        {
            ShowInviteResponseMenu(evt);
            return;
        }

        // Harvested email invites open their source message; everything else routes through
        // EditEvent, which itself edits what is editable (local rows, single Microsoft/Google
        // events) and announces the right read-only message otherwise — so Enter and E always
        // agree on the same row.
        if (!evt.IsUserCreated && !evt.IsGraph)
            _vm.CalendarVm?.OpenSourceMessageCommand.Execute(evt);
        else
            _vm.CalendarVm?.EditEventCommand.Execute(evt);
    }

    /// <summary>
    /// Shows the RSVP context menu for a pending meeting invitation, anchored below the focused
    /// calendar row. Accept / Tentative / Decline send the response through the VM (from the account
    /// that received the invite); "Open full appointment" opens the source email. Focus returns to
    /// the calendar list when the menu closes. UI-only concern (menu + keyboard + focus) — the
    /// respond logic itself lives in the ViewModel.
    /// </summary>
    private void ShowInviteResponseMenu(CalendarEvent evt)
    {
        var menu = new ContextMenu();

        // Each response names the calendar command it matches, so a key assigned to it shows here too
        // (#854). Open full appointment names none: its command's Enter is what opened this menu.
        MenuItem Item(string header, string? commandId, RoutedEventHandler onClick)
        {
            var mi = new MenuItem { Header = header };
            CommandShortcut.SetId(mi, commandId);
            mi.Click += onClick;
            return mi;
        }

        menu.Items.Add(Item("Accept", "calendar.acceptInvite", async (_, _) =>
        {
            await _vm.RespondToCalendarInviteAsync(evt, "ACCEPTED", "accepted");
            FocusCalendarList();
        }));
        menu.Items.Add(Item("Tentative", "calendar.tentativeInvite", async (_, _) =>
        {
            await _vm.RespondToCalendarInviteAsync(evt, "TENTATIVE", "tentatively accepted");
            FocusCalendarList();
        }));
        menu.Items.Add(Item("Decline", "calendar.declineInvite", async (_, _) =>
        {
            await _vm.RespondToCalendarInviteAsync(evt, "DECLINED", "declined");
            FocusCalendarList();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Open full appointment", null, (_, _) =>
            _vm.CalendarVm?.OpenSourceMessageCommand.Execute(evt)));

        // Anchor below the focused row when we can obtain its container; otherwise the list itself.
        UIElement target = CalendarList;
        if (CalendarList.SelectedIndex >= 0
            && CalendarList.ItemContainerGenerator.ContainerFromIndex(CalendarList.SelectedIndex) is ListBoxItem row)
            target = row;

        menu.PlacementTarget = target;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.Closed += (_, _) => Dispatcher.InvokeAsync(FocusCalendarList, DispatcherPriority.Input);

        // Opened from the keyboard (Enter on the row), ContextMenuInitialFocus has already put focus on
        // "Accept" as the menu opened, and this finds it there and does nothing (#693). It remains for
        // a menu opened by double-clicking the row, where WPF would otherwise leave focus on the menu.
        menu.Opened += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (menu.ItemContainerGenerator.ContainerFromIndex(0) is MenuItem first)
            {
                first.Focus();
                Keyboard.Focus(first);
            }
        }, DispatcherPriority.Input);

        // Short Hint (respects the user's hint preference) — the menu items self-voice on focus.
        AccessibilityHelper.Announce(this, "Respond to invitation.", category: AnnouncementCategory.Hint);
        menu.IsOpen = true;
    }

    /// <summary>Opens the modeless appointment editor and restores focus to the list on close.</summary>
    private void OpenEventEditor(EventEditorViewModel editorVm)
    {
        var editor = new EventEditorWindow(editorVm, _contactService, _configService, _recipientHistory, _vm.Sounds) { Owner = this };
        editor.Closed += (_, _) =>
        {
            // Return focus to the calendar list (virtualised — re-focus the selected row).
            Dispatcher.InvokeAsync(FocusCalendarList, DispatcherPriority.Input);
        };
        editor.Show();
    }

    private void CalendarGoToDate_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.RequestGoToDateCommand.Execute(null);

    private GoToDateWindow? _goToDateWindow;

    /// <summary>
    /// Opens the modeless Go To Date picker seeded with <paramref name="initial"/>. On confirm it
    /// jumps the calendar; either way focus returns to the calendar list on close. Modeless per the
    /// CLAUDE.md modal rules (editable DatePicker over the live WebView2 reading pane). Only one
    /// picker is shown at a time — a second request activates the existing one.
    /// </summary>
    private void OpenGoToDateDialog(DateTime initial)
    {
        if (_goToDateWindow != null)
        {
            _goToDateWindow.Activate();
            return;
        }

        var pickerVm = new GoToDateViewModel(initial);
        pickerVm.Saved += date => _vm.CalendarVm?.GoToDate(date);
        var picker = new GoToDateWindow(pickerVm) { Owner = this };
        _goToDateWindow = picker;
        picker.Closed += (_, _) =>
        {
            _goToDateWindow = null;
            Dispatcher.InvokeAsync(FocusCalendarList, DispatcherPriority.Input);
        };
        picker.Show();
    }

    // ── Calendar search (Ctrl+Shift+S while the calendar is open) ──

    private System.Windows.Threading.DispatcherTimer? _calSearchAnnounceTimer;

    private void OpenCalendarSearch()
    {
        if (_vm.CalendarVm == null) return;
        _vm.CalendarVm.IsSearchActive = true;

        // Debounced live count so the screen reader isn't chattering on every keystroke.
        if (_calSearchAnnounceTimer == null)
        {
            _calSearchAnnounceTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(600),
            };
            _calSearchAnnounceTimer.Tick += (_, _) =>
            {
                _calSearchAnnounceTimer!.Stop();
                var n = _vm.CalendarVm?.VisibleEvents.Count ?? 0;
                AccessibilityHelper.Announce(this, $"{n} appointment{(n == 1 ? "" : "s")}.",
                    interrupt: true, category: AnnouncementCategory.Result);
            };
            _vm.CalendarVm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CalendarViewModel.SearchText)
                    && _vm.CalendarVm!.IsSearchActive)
                {
                    _calSearchAnnounceTimer!.Stop();
                    _calSearchAnnounceTimer.Start();
                }
            };
        }

        Dispatcher.InvokeAsync(() =>
        {
            CalendarSearchBox.Focus();
            AccessibilityHelper.Announce(this, "Search appointments. Type to filter.",
                interrupt: true, category: AnnouncementCategory.Hint);
        }, DispatcherPriority.Input);
    }

    private void CalendarSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.CalendarVm == null) return;
        if (e.Key == Key.Escape)
        {
            _calSearchAnnounceTimer?.Stop();
            _vm.CalendarVm.ClearSearch();
            var n = _vm.CalendarVm.VisibleEvents.Count;
            FocusCalendarList();
            AccessibilityHelper.Announce(this, $"Search cleared. {n} appointment{(n == 1 ? "" : "s")}.",
                interrupt: true, category: AnnouncementCategory.Result);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.None)
        {
            // Into the (filtered) list; search stays active so Escape there can clear it later.
            // Tab is not routed here: it goes on to New, as the box sits before New in the Tab order,
            // so Tab and Shift+Tab stay each other's reverse with a search open.
            FocusCalendarList();
            e.Handled = true;
        }
    }

    /// <summary>Shows a Save dialog and writes the exported .ics file (View concern).</summary>
    private void SaveAppointmentIcs(string suggestedFileName, string icsBody)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = suggestedFileName,
            DefaultExt = ".ics",
            Filter = "Calendar file (*.ics)|*.ics|All files (*.*)|*.*",
        };
        if (SafeModal.ShowDialog(dialog, this) != true) return;

        try
        {
            System.IO.File.WriteAllText(dialog.FileName, icsBody);
            AccessibilityHelper.Announce(this,
                $"Appointment exported to {System.IO.Path.GetFileName(dialog.FileName)}.",
                category: AnnouncementCategory.Result);
        }
        catch (Exception ex)
        {
            LogService.Log("Export appointment .ics", ex);
            AccessibilityHelper.Announce(this,
                "Could not save the file. See the log for details.",
                category: AnnouncementCategory.Result);
        }
    }

    /// <summary>
    /// Shows the Open dialog for .ics files and passes their text to the calendar VM (#762).
    /// Cancelling announces nothing and leaves focus where it was. A file that could not be read,
    /// or held no event, is reported in a message box rather than spoken.
    /// </summary>
    private async void ImportCalendarFiles()
    {
        var calendarVm = _vm.CalendarVm;
        if (calendarVm == null) return;

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import Calendar File",
            Filter = "Calendar files (*.ics;*.ical;*.ifb)|*.ics;*.ical;*.ifb|All files (*.*)|*.*",
            Multiselect = true,
        };
        if (SafeModal.ShowDialog(dialog, this) != true) return;

        var files = new List<(string FileName, string Text)>();
        var problems = new List<string>();
        foreach (var path in dialog.FileNames)
        {
            try
            {
                files.Add((System.IO.Path.GetFileName(path), await System.IO.File.ReadAllTextAsync(path)));
            }
            catch (Exception ex)
            {
                LogService.Log("Import calendar .ics read", ex);
                problems.Add($"Could not read {System.IO.Path.GetFileName(path)}.");
            }
        }

        try
        {
            var error = await calendarVm.ImportFilesAsync(files, async () =>
            {
                // Started from the File menu somewhere else: show the calendar the events went into.
                if (!_vm.IsCalendarView)
                    await _vm.OpenCalendarCommand.ExecuteAsync(null);
            });
            if (error != null) problems.Add(error);
        }
        catch (Exception ex)
        {
            LogService.Log("Import calendar .ics", ex);
            problems.Add("The import failed. See the log for details.");
        }

        if (problems.Count > 0)
            SafeModal.MessageBox(this, string.Join("\n\n", problems), "Import Calendar File",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Confirms deleting an appointment (View concern); invokes the callback on Yes.</summary>
    private void ConfirmDeleteAppointment(CalendarEvent evt, Action confirmed)
    {
        var prompt = _vm.CalendarVm?.DeletePrompt(evt) ?? $"Delete the appointment “{evt.Summary}”?";
        var result = SafeModal.MessageBox(this, prompt,
            "Delete appointment",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (result == MessageBoxResult.Yes)
            confirmed();
    }

    /// <summary>
    /// Three-way confirm for deleting from a repeating series:
    /// Yes = just this occurrence, No = the entire series, Cancel = nothing.
    /// </summary>
    private void ConfirmDeleteRecurring(CalendarEvent evt, Action deleteOccurrence, Action deleteSeries)
    {
        var when = evt.StartTime is { } start
            ? RegionalDates.ShortWeekdayMonthDay(start) + " at " + RegionalDates.ShortTime(start)
            : "";
        var result = SafeModal.MessageBox(this,
            $"“{evt.Summary}” repeats.\n\n" +
            $"Yes: delete only this occurrence ({when}).\n" +
            "No: delete the entire series.\n" +
            "Cancel: keep everything.",
            "Delete repeating appointment",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (result == MessageBoxResult.Yes) deleteOccurrence();
        else if (result == MessageBoxResult.No) deleteSeries();
    }

    // One tracker per list: activating a row takes the press and the release landing on the same
    // row, which is what holds a double-click to a single activation and stops a drag across the
    // message list ending in one. See RowClickTracker for the three faults it fixes. The three
    // grouped trees share a tracker because only ever one of them is on screen.
    private readonly RowClickTracker _messageListClick = new();
    private readonly RowClickTracker _folderListClick  = new();
    private readonly RowClickTracker _accountListClick = new();
    private readonly RowClickTracker _groupTreeClick   = new();

    private void MessageList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _messageListClick.Press(MouseActivation.RowFromClick(e.OriginalSource), e.ClickCount);

    private void FolderList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _folderListClick.Press(MouseActivation.RowFromClick(e.OriginalSource), e.ClickCount);

    private void AccountList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _accountListClick.Press(MouseActivation.RowFromClick(e.OriginalSource), e.ClickCount);

    // A WPF ListBox does not select on right-click, and every item on the account menu acts on
    // SelectedItem — so right-clicking one account while another was selected would have deleted,
    // opened the settings of, or moved the selected one. Until the fix above the account menu was
    // effectively unreachable by mouse (the message menu opened instead), so this pairs with it.
    // The group trees route the same gesture through their controllers for the same reason.
    private void AccountList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (MouseActivation.RowFromClick(e.OriginalSource) is AccountModel account)
            AccountList.SelectedItem = account;
    }

    private void GroupTree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _groupTreeClick.Press(MouseActivation.RowFromClick(e.OriginalSource), e.ClickCount);

    // Single click: open the message, the same as Enter does. Resolved from the clicked row rather
    // than from SelectedItem, so a click on the empty space below the last message is a no-op — it
    // used to re-open whatever was selected, which in Window mode meant a second message window.
    private async void MessageList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Released before the modifier check so a Ctrl+click cannot leave a press pending.
        var row = _messageListClick.Release(MouseActivation.RowFromClick(e.OriginalSource));

        // Ctrl and Shift build an Extended selection here; adding a message to one is not opening it.
        if (MouseActivation.ExtendsSelection(Keyboard.Modifiers)) return;

        if (row is MailMessageSummary summary)
            await OpenMessageFromListAsync(summary);
    }

    // Single click on a folder loads it, the same as Enter — minus the move to the message panel,
    // which is a keyboard affordance: the mouse user is looking at the tree they just clicked.
    // Without this the click only highlighted the row (the tree has no SelectedItemChanged handler,
    // deliberately — arrowing must not fetch every folder it passes over), so the message list went
    // on showing the folder the user came from and the next F6 into the tree undid the highlight.
    private async void FolderList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var row = _folderListClick.Release(MouseActivation.RowFromClick(e.OriginalSource));
        if (MouseActivation.ActivatableFolder(row) is { } folder)
            await _vm.SelectFolderCommand.ExecuteAsync(folder);
    }

    // Single click on an account connects it, the same as Enter. The ListBox's SelectedItem binding
    // moved SelectedAccount on its own, which left the app naming an account it had never connected.
    private async void AccountList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var row = _accountListClick.Release(MouseActivation.RowFromClick(e.OriginalSource));
        if (row is AccountModel account)
            await _vm.SelectAccountCommand.ExecuteAsync(account);
    }

    // Single click on a message in any of the grouped trees opens it, matching the flat message
    // list — and on a single-message group it opens that message, which is what Enter does there
    // rather than expanding a branch holding one row. In Conversations view most rows are that
    // shape, so a click that only understood message rows left most of the view inert. Groups
    // holding more than one message stay plain selection: expanding is what the chevron is for.
    private async void GroupTree_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var row = _groupTreeClick.Release(MouseActivation.RowFromClick(e.OriginalSource));

        // Same reasoning as the flat list, for the same gesture on the same messages.
        if (MouseActivation.ExtendsSelection(Keyboard.Modifiers)) return;

        if (MouseActivation.ActivatableMessage(row) is not { } msg) return;

        // Set explicitly: on a single-message group the tree's selection is the group, so nothing
        // else has pointed SelectedMessage at the message about to open. The Enter path sets it
        // there for the same reason.
        _vm.SelectedMessage = msg;
        await OpenMessageFromListAsync(msg);
    }

    // Attachments open on double-click — the gesture a file row has everywhere else in Windows.
    // Single click stays selection only, so clicking through a list of attachments does not launch
    // each one in turn. Left button only: MouseDoubleClick is raised for any button, and a double
    // right-click must not shell-open a file.
    private void ReadingPaneAttachmentList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (MouseActivation.ItemFromClick<AttachmentModel>(e.OriginalSource) is { } attachment)
            _vm.OpenAttachmentCommand.Execute(attachment);
    }

    // Ctrl+Shift+M = Archive (issue #318). Used by the message list and all three group trees when
    // the registry command bows out (multi-selection / group-tree focus). No Alt, so no SystemKey
    // normalization is needed — the key arrives as Key.M directly.
    private static bool IsArchiveGesture(KeyEventArgs e) =>
        e.Key == Key.M
        && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt))
           == (ModifierKeys.Control | ModifierKeys.Shift);

    // Enter on a message: load body; Delete: delete all selected messages;
    // Shift+Up/Down: extend consecutive selection without opening the reading pane.
    private int _messageListKeyPresses;

    // Issue #923: Up/Home at the top of the message list, or Down/End at the bottom, leaves the
    // selection where it is, so nothing is reported. These hand the key and the focused row's place
    // to ListEdgeCue, which decides; the VM plays the sound or announces the hint. Every key press
    // in the list goes through, so one that moves ends a held key's single cue.
    private readonly ListEdgeCue _listEdgeCue = new();

    private void CueListEdge(KeyEventArgs e, Func<(int Index, int Count)> position)
    {
        var modifiers = Keyboard.Modifiers;
        var (index, count) = e.Key is Key.Up or Key.Down or Key.Home or Key.End && modifiers == ModifierKeys.None
            ? position()
            : (-1, 0);
        _vm.SignalListEdge(_listEdgeCue.Next(e.Key, modifiers, index, count, e.IsRepeat));
    }

    private async void MessageList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        _messageListKeyPresses++;
        LogService.Debug($"MessageList_PreviewKeyDown key={e.Key} mod={Keyboard.Modifiers} focused={Keyboard.FocusedElement?.GetType().Name}");
        CueListEdge(e, () => ListEdgePosition.InList(MessageList, Keyboard.FocusedElement));
        if (TryShiftTabToFolderTree(e)) return;

        if (e.Key == Key.Oem2 && Keyboard.Modifiers == ModifierKeys.None)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }

        // < and > (Shift+, and Shift+.) jump to group boundaries in grouped views only.
        // Consume them here so they are silent no-ops in the flat message list.
        if ((e.Key == Key.OemComma || e.Key == Key.OemPeriod) && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            e.Handled = true;
            return;
        }

        if (TryGetTypeAheadKeyText(e, out var searchText) &&
            TryPeekTypeAheadPrefix(searchText, MessageList, out var peeked) &&
            TrySelectMessageListMatch(peeked))
        {
            CommitTypeAheadPrefix(peeked, MessageList);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && MessageList.SelectedItem is MailMessageSummary summary)
        {
            e.Handled = true;
            await OpenMessageFromListAsync(summary);
        }
        else if (e.Key == Key.Delete && MessageList.SelectedItems.Count > 0)
        {
            e.Handled = true;
            var toDelete = MessageList.SelectedItems
                .OfType<MailMessageSummary>()
                .ToList();
            LogService.Debug($"Delete key: SelectedItems.Count={MessageList.SelectedItems.Count} toDelete={toDelete.Count}");
            // A No to the Delete-from-Trash question (#1282) leaves focus on the row it was on.
            if (await _vm.DeleteMessagesAsync(toDelete))
                FocusMessageListFirstItem();
        }
        else if (IsArchiveGesture(e) && MessageList.SelectedItems.Count > 0)
        {
            // Archive the whole selection (issue #318), mirroring the Delete branch above.
            e.Handled = true;
            var toArchive = MessageList.SelectedItems
                .OfType<MailMessageSummary>()
                .ToList();
            await _vm.ArchiveMessagesAsync(toArchive);
            FocusMessageListFirstItem();
        }
        else if ((e.Key == Key.Up || e.Key == Key.Down) && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            e.Handled = true;
            ExtendMessageSelection(e.Key == Key.Down ? 1 : -1);
        }
        else if (e.Key == Key.Home && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            ExtendSelectionToTop();
        }
        else if (e.Key == Key.End && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            ExtendSelectionToBottom();
        }
        else if (ListKeyboardSelection.IsCtrlHomeOrEnd(e.Key, Keyboard.Modifiers))
        {
            // WPF would move focus here and leave the selection behind (#1258).
            e.Handled = true;
            if (MessageList.Items.Count > 0)
                SelectOnlyMessageAt(e.Key == Key.Home ? 0 : MessageList.Items.Count - 1);
        }
    }

    // Ctrl+Home / Ctrl+End in the message list: the first or last message becomes the one selected
    // message and takes focus, as Home and End do (#1258). Selected before focused, so the row the
    // screen reader is told about already reports itself selected.
    private void SelectOnlyMessageAt(int index)
    {
        var item = MessageList.Items[index];
        ListKeyboardSelection.SelectOnly(MessageList, item);
        MessageList.ScrollIntoView(item);
        Dispatcher.InvokeAsync(() =>
        {
            // Found by item, not by the index at the key press: a sync can insert above it first.
            var at = MessageList.Items.IndexOf(item);
            if (at < 0) return;
            ListRowFocus.FocusRow(MessageList, at);
            ListKeyboardSelection.SetAnchor(MessageList, item);
        }, DispatcherPriority.Input);
    }

    // Ctrl+Home / Ctrl+End in the conversation and From/To trees. WPF's TreeView only scrolls on
    // these, leaving focus and selection where they were; in the message views they go to the first
    // or last row, as Home and End do (#1258). Focusing a TreeViewItem selects it.
    private static bool TryMoveTreeToEdge(TreeView tree, KeyEventArgs e, Func<List<object>> visibleRows)
    {
        if (!ListKeyboardSelection.IsCtrlHomeOrEnd(e.Key, Keyboard.Modifiers)) return false;
        e.Handled = true;

        var rows = visibleRows();
        if (rows.Count == 0) return true;

        // Scrolled first so a virtualized tree has realized the row FocusTreeItem looks for.
        if (FindVisualDescendant<ScrollViewer>(tree) is { } scroller)
        {
            if (e.Key == Key.Home) scroller.ScrollToTop();
            else scroller.ScrollToBottom();
        }
        FocusTreeItem(tree, e.Key == Key.Home ? rows[0] : rows[^1]);
        return true;
    }

    private void ConversationTree_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => _convTreeController?.OnPreviewTextInput(sender, e);

    // Extends (or shrinks) the MessageList selection by one step in the given direction.
    // Shift+Down adds the next item; Shift+Up adds the previous item (or de-selects
    // the focused item if moving back toward the anchor).
    private void ExtendMessageSelection(int direction)
    {
        // Prefer the focused container's index so repeated Shift+Arrow calls chain correctly.
        int focusedIndex = -1;
        if (Keyboard.FocusedElement is ListViewItem focused)
            focusedIndex = MessageList.ItemContainerGenerator.IndexFromContainer(focused);
        if (focusedIndex < 0)
            focusedIndex = MessageList.SelectedIndex;
        if (focusedIndex < 0) return;

        int targetIndex = Math.Max(0, Math.Min(MessageList.Items.Count - 1, focusedIndex + direction));
        if (targetIndex == focusedIndex) return;

        var targetItem = MessageList.Items[targetIndex] as MailMessageSummary;
        if (targetItem == null) return;

        LogService.Debug(
            $"ExtendMessageSelection dir={direction} focusedIdx={focusedIndex} targetIdx={targetIndex} " +
            $"selectedBefore={MessageList.SelectedItems.Count} targetAlreadySelected={MessageList.SelectedItems.Contains(targetItem)}");

        if (MessageList.SelectedItems.Contains(targetItem))
        {
            // Moving back into an already-selected item: de-select the item we're leaving.
            var leavingItem = MessageList.Items[focusedIndex] as MailMessageSummary;
            if (leavingItem != null && MessageList.SelectedItems.Count > 1)
                MessageList.SelectedItems.Remove(leavingItem);
        }
        else
        {
            MessageList.SelectedItems.Add(targetItem);
        }

        LogService.Debug($"ExtendMessageSelection after add/remove: selectedNow={MessageList.SelectedItems.Count}");

        MessageList.ScrollIntoView(targetItem);
        Dispatcher.InvokeAsync(() =>
        {
            LogService.Debug($"ExtendMessageSelection focus dispatch: selectedBeforeFocus={MessageList.SelectedItems.Count}");
            if (MessageList.ItemContainerGenerator.ContainerFromIndex(targetIndex) is ListViewItem container)
                container.Focus();
            LogService.Debug($"ExtendMessageSelection after Focus(): selectedAfterFocus={MessageList.SelectedItems.Count}");
        }, DispatcherPriority.Input);
    }

    private void SelectAllMessages()
    {
        if (MessageList.Items.Count == 0) return;
        MessageList.SelectAll();
        var count = MessageList.SelectedItems.Count;
        LogService.Debug($"SelectAllMessages: items={MessageList.Items.Count} selected={count}");
        AccessibilityHelper.Announce(this,
            $"{count} message{(count == 1 ? "" : "s")} selected.",
            category: AnnouncementCategory.Result);
    }

    private bool IsMessageListFocused()
    {
        var focused = Keyboard.FocusedElement;
        return focused == MessageList
            || (focused is DependencyObject dep && IsDescendantOf(MessageList, dep));
    }

    private bool IsGroupTreeFocused()
    {
        var focused = Keyboard.FocusedElement;
        if (focused == null) return false;
        if (focused == SenderGroupTree || focused == ToGroupTree || focused == ConversationTree)
            return true;
        if (focused is DependencyObject dep)
            return IsDescendantOf(SenderGroupTree, dep)
                || IsDescendantOf(ToGroupTree, dep)
                || IsDescendantOf(ConversationTree, dep);
        return false;
    }

    // True when keyboard focus is inside the message area — the flat message list or any of the
    // grouped trees. Plain-key mail gestures (e.g. K to flag) gate on this so they don't fire
    // while focus is elsewhere (folder tree, account list) and steal that control's type-ahead.
    private bool IsMessageAreaFocused() => IsMessageListFocused() || IsGroupTreeFocused();

    // Deliberately a type check rather than SelectedGroupTarget() != null: this runs from
    // isAvailable on every keystroke, and resolving the full target scans the view's collection
    // for the group's index.
    private bool IsGroupRowSelected()
    {
        if (_vm.IsConversationsView) return ConversationTree.SelectedItem is ConversationGroup;
        if (_vm.IsFromView)          return SenderGroupTree.SelectedItem is SenderGroup;
        if (_vm.IsToView)            return ToGroupTree.SelectedItem is SenderGroup;
        return false;
    }

    /// <summary>
    /// The group header selected in the active grouped view — the header itself and every message
    /// it holds, newest first. Null when no header is selected: a message node, the flat list, an
    /// ungrouped view, or an empty group.
    /// <para>Read only by <see cref="CurrentMessageTarget"/>, which commands ask instead. It comes before
    /// <see cref="GetSelectedMessages"/> there: selecting a header does not update <c>_vm.SelectedMessage</c>
    /// (<c>GroupedMessageTreeController.OnSelectedItemChanged</c>). The mail commands did not, so
    /// on a conversation they acted on whatever message had been selected before the user arrowed
    /// onto the header — or, when none had been, did nothing at all. That was issue #566.</para>
    /// </summary>
    private (object Header, IReadOnlyList<MailMessageSummary> Messages)? SelectedGroupTarget()
    {
        if (_vm.IsConversationsView && ConversationTree.SelectedItem is ConversationGroup cg && cg.Messages.Count > 0)
            return (cg, cg.Messages);
        if (_vm.IsFromView && SenderGroupTree.SelectedItem is SenderGroup sg && sg.Messages.Count > 0)
            return (sg, sg.Messages);
        if (_vm.IsToView && ToGroupTree.SelectedItem is SenderGroup tg && tg.Messages.Count > 0)
            return (tg, tg.Messages);
        return null;
    }

    /// <summary>
    /// Where a group sits in its view's collection, so focus can land on the row that replaces it
    /// once it is filed away. Kept apart from <see cref="SelectedGroupTarget"/> because only the
    /// move path needs it and the scan is wasted work everywhere else. Falls back to 0 when the
    /// collection was rebuilt out from under the selection.
    /// </summary>
    private int SelectedGroupIndex(object group) => group switch
    {
        ConversationGroup cg          => Math.Max(0, _vm.Conversations.IndexOf(cg)),
        SenderGroup sg when _vm.IsFromView => Math.Max(0, _vm.SenderGroups.IndexOf(sg)),
        SenderGroup sg                => Math.Max(0, _vm.ToGroups.IndexOf(sg)),
        _                             => 0,
    };

    /// <summary>
    /// What a message command acts on now, for the VM and this window alike. It goes by where the user is,
    /// or was when they opened the menu, toolbar or palette the command came from, so all of them agree.
    /// Ask before any dialog, await or later dispatcher turn: <see cref="_origin"/> holds only until then.
    /// </summary>
    private MessageTarget CurrentMessageTarget()
    {
        var place = _origin.Current ?? PlaceNow();
        return _vm.MessageTargetFor(
            reading: place is FocusPlace.MessageBody or FocusPlace.MessageFields,
            SelectedGroupTarget(),
            GetSelectedMessages,
            folderTreeFocused: place == FocusPlace.FolderTree);
    }

    // Keeps the Message menu's Watch Conversation check state, and which items are unavailable, honest: what
    // the commands act on can change without SelectedMessage changing (a group header selection), so it is
    // all recomputed as the menu opens.
    private void MessageMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        // SubmenuOpened bubbles: opening the Move to Folder submenu itself raises it here too, and
        // refilling that submenu as it opens would replace the items being shown.
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        FillMessageRecentFolderMenus((ItemsControl)sender);
        // The menu can open before it has taken focus and recorded where the user came from: see RefreshMessageMenu.
        RefreshMessageMenu();
        _vm.WatchMessageMenu(QueueMessageMenuRefresh);
    }

    private void MessageMenu_SubmenuClosed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender)) _vm.StopWatchingMessageMenu();
    }

    private void RefreshMessageMenu() =>
        _origin.Run(_origin.Current ?? PlaceNow(), () => _vm.RefreshMessageMenu(PasteDestination().Folder));

    private bool _messageMenuRefreshQueued;

    // Something finished or arrived while the menu is open, such as a delete or the message being loaded.
    // Queued: several of these change together, and in between they don't agree with each other.
    private void QueueMessageMenuRefresh()
    {
        if (_messageMenuRefreshQueued) return;
        _messageMenuRefreshQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _messageMenuRefreshQueued = false;
            if (_vm.IsMessageMenuWatched) RefreshMessageMenu();
        });
    }

    /// <summary>
    /// Open in New Window (#1010). An Outbox or Drafts row is not a message to read: it reopens in
    /// compose, as Enter does, rather than in a window that would find nothing on the server. While reading,
    /// the folder open in the list says nothing about the message (#1469): see <see cref="MainViewModel.ReopensInCompose"/>.
    /// </summary>
    private void OpenTargetInNewWindow()
    {
        var target = CurrentMessageTarget();
        if (target.One is not { } msg) return;
        if (_vm.ReopensInCompose(target))
            _ = ReportOpenFailureAsync(_vm.ReopenInComposeAsync(msg), "draft window");
        else
            OpenMessageInNewWindow(msg, onShow: target.IsOpenMessage ? _vm.MessageDetail : null);
    }

    /// <summary>
    /// What Open in New Tab acts on. While reading it is the open message, which is
    /// moved rather than opened, so it comes with what is on show (see <see cref="MainViewModel.OpenMessageTab"/>).
    /// </summary>
    private (MailMessageSummary? Message, MailMessageDetail? OnShow) MessageToOpen() =>
        CurrentMessageTarget() is var target && target.IsOpenMessage
            ? (target.One, _vm.MessageDetail)
            : (target.One, null);

    private void MenuOpenInWindow_Click(object sender, RoutedEventArgs e) => _registry.FindById("mail.openInWindow")?.Execute();

    private void MenuOpenInNewTab_Click(object sender, RoutedEventArgs e) => _registry.FindById("mail.openInNewTab")?.Execute();

    private void MenuWatchConversation_Click(object sender, RoutedEventArgs e) =>
        _vm.ToggleWatchConversation();

    private void MenuCreateRule_Click(object sender, RoutedEventArgs e) =>
        _vm.CreateRuleFromMessageOrSayWhy();

    private void MenuWatchedConversations_Click(object sender, RoutedEventArgs e) =>
        OpenWatchedConversationsWindow();

    /// <summary>
    /// Opens the Watched Conversations manager. Modeless (CLAUDE.md's modal-dialog rules — it has
    /// an editable field and opens over the reading pane's live WebView2), so a second invocation
    /// must resurface the existing window rather than opening a rival that would fight it over
    /// watches.json.
    /// </summary>
    private void OpenWatchedConversationsWindow()
    {
        if (_watchService == null) return;

        if (_watchedConversationsWindow is { IsLoaded: true })
        {
            _watchedConversationsWindow.Activate();
            return;
        }

        var returnFocus = FocusReturnAfterWindow();
        var vmWc = new WatchedConversationsViewModel(_watchService, _localStore, _vm.OnlineMode);
        vmWc.GoToRequested += subject =>
        {
            _watchedConversationsWindow?.Close();
            _ = _vm.ShowWatchedConversationAsync(subject);
        };
        // Stopping a watch from the manager must reach the VM, or the main window keeps showing
        // that conversation's rows as watched — and keeps them in the watched folder, which is
        // very likely visible behind this modeless window.
        vmWc.WatchesChanged += subject => _vm.RefreshWatchStateFor(subject);

        _watchedConversationsWindow = new WatchedConversationsWindow(vmWc) { Owner = this };
        _watchedConversationsWindow.Closed += (_, _) =>
        {
            _watchedConversationsWindow = null;
            // Modeless windows do not restore focus for us, and WPF's return-to-owner is not
            // reliable for virtualized list items.
            returnFocus();
        };
        _watchedConversationsWindow.Show();
    }

    private async Task ToggleFlagCommandAsync()
    {
        var target = CurrentMessageTarget();
        if (target.Group != null)
            await _vm.ToggleGroupFlagAsync(target.Messages);
        else if (target.One is { } message)
            await _vm.ToggleSingleFlagAsync(message);
    }

    private async Task PickFlagCommandAsync()
    {
        if (_flagService == null) return;
        // On a group header the chosen flag applies to the whole group, as K (toggle) already does;
        // the picker opens on the newest message's flag, which is what the row speaks (issue #566).
        var target = CurrentMessageTarget();
        if (target.One is not { } msg) return;

        var returnFocus = FocusReturnAfterWindow();
        var picker = new FlagPickerWindow(_flagService, msg.IsFlagged) { Owner = this };
        SafeModal.ShowDialog(picker);
        returnFocus();

        if (picker.DialogResult != true) return;

        if (target.Group != null)
            await _vm.SetGroupFlagAsync(target.Messages, picker.ResultFlagId);
        else
            await _vm.SetMessageFlagAsync(msg, picker.ResultFlagId);
    }

    /// <summary>
    /// Opens the Message List Fields chooser. Modeless (CLAUDE.md's modal-dialog rules: this sits
    /// over the reading pane's live WebView2), and deliberately so — the user can leave it open,
    /// reorder, and arrow the list behind it to hear the result immediately.
    /// </summary>
    private void OpenRowFieldsWindow()
    {
        if (_rowLayoutService == null) return;

        // Modeless, so a second invocation must resurface the existing window rather than
        // opening a second one that would fight it over the same file.
        if (_rowFieldsWindow is { IsLoaded: true })
        {
            _rowFieldsWindow.Activate();
            return;
        }

        var returnFocus = FocusReturnAfterWindow();
        // Preview the row the user is actually standing on, so the window shows what THIS message
        // says rather than a synthetic sample that is always flagged and always has an attachment.
        var sampleRow = CurrentTreeSelection() ?? (object?)_vm.SelectedMessage;
        var vmRf = new RowFieldsViewModel(_rowLayoutService, _configService, sampleRow);
        _rowFieldsWindow = new RowFieldsWindow(vmRf) { Owner = this };
        _rowFieldsWindow.Closed += (_, _) =>
        {
            _rowFieldsWindow = null;
            // Modeless windows do not restore focus for us, and WPF's return-to-owner is not
            // reliable for virtualized list items.
            returnFocus();
        };
        _rowFieldsWindow.Show();
    }

    /// <summary>
    /// Whichever tree row is selected in the current view, or null in the flat list. Used to seed
    /// the Message List Fields preview with a real row of the kind the user is looking at.
    /// </summary>
    private object? CurrentTreeSelection()
    {
        if (_vm.IsConversationsView) return ConversationTree.SelectedItem;
        if (_vm.IsFromView)          return SenderGroupTree.SelectedItem;
        if (_vm.IsToView)            return ToGroupTree.SelectedItem;
        return null;
    }

    private void OpenFlagManager()
    {
        if (_flagService == null) return;
        var returnFocus = FocusReturnAfterWindow();
        var vmFm = new FlagManagerViewModel(_flagService);
        var win  = new FlagManagerWindow(vmFm) { Owner = this };
        // The Flag Manager saves on every change, arrow presses in its colors included; refresh
        // this window's flags once, after the modal loop has ended (Modal Dialog Rules, #1080).
        _vm.DeferFlagDefinitionRefresh();
        try { SafeModal.ShowDialog(win); }
        finally { _ = _vm.ResumeFlagDefinitionRefresh(); }
        returnFocus();
    }

    private void ExtendSelectionToTop()
    {
        if (MessageList.Items.Count == 0) return;

        int anchorIndex = -1;
        if (MessageList.SelectedItems.Count > 0)
        {
            anchorIndex = MessageList.Items.Count;
            foreach (var item in MessageList.SelectedItems)
            {
                var idx = MessageList.Items.IndexOf(item);
                if (idx >= 0 && idx < anchorIndex)
                    anchorIndex = idx;
            }
        }

        if (anchorIndex < 0)
        {
            MessageList.SelectedIndex = 0;
            MessageList.ScrollIntoView(MessageList.Items[0]);
            Dispatcher.InvokeAsync(() =>
            {
                if (MessageList.ItemContainerGenerator.ContainerFromIndex(0) is ListViewItem container)
                    container.Focus();
            }, DispatcherPriority.Input);
            AccessibilityHelper.Announce(this, "1 message selected.", category: AnnouncementCategory.Result);
            return;
        }

        for (int i = 0; i <= anchorIndex; i++)
        {
            var item = MessageList.Items[i];
            if (!MessageList.SelectedItems.Contains(item))
                MessageList.SelectedItems.Add(item);
        }

        MessageList.ScrollIntoView(MessageList.Items[0]);
        Dispatcher.InvokeAsync(() =>
        {
            if (MessageList.ItemContainerGenerator.ContainerFromIndex(0) is ListViewItem container)
                container.Focus();
        }, DispatcherPriority.Input);

        var count = MessageList.SelectedItems.Count;
        AccessibilityHelper.Announce(this,
            $"{count} message{(count == 1 ? "" : "s")} selected.",
            category: AnnouncementCategory.Result);
    }

    private void ExtendSelectionToBottom()
    {
        if (MessageList.Items.Count == 0) return;

        int lastIndex = MessageList.Items.Count - 1;

        int anchorIndex = -1;
        if (MessageList.SelectedItems.Count > 0)
        {
            foreach (var item in MessageList.SelectedItems)
            {
                var idx = MessageList.Items.IndexOf(item);
                if (idx > anchorIndex)
                    anchorIndex = idx;
            }
        }

        if (anchorIndex < 0)
        {
            MessageList.SelectedIndex = lastIndex;
            MessageList.ScrollIntoView(MessageList.Items[lastIndex]);
            Dispatcher.InvokeAsync(() =>
            {
                if (MessageList.ItemContainerGenerator.ContainerFromIndex(lastIndex) is ListViewItem container)
                    container.Focus();
            }, DispatcherPriority.Input);
            AccessibilityHelper.Announce(this, "1 message selected.", category: AnnouncementCategory.Result);
            return;
        }

        for (int i = anchorIndex; i <= lastIndex; i++)
        {
            var item = MessageList.Items[i];
            if (!MessageList.SelectedItems.Contains(item))
                MessageList.SelectedItems.Add(item);
        }

        MessageList.ScrollIntoView(MessageList.Items[lastIndex]);
        Dispatcher.InvokeAsync(() =>
        {
            if (MessageList.ItemContainerGenerator.ContainerFromIndex(lastIndex) is ListViewItem container)
                container.Focus();
        }, DispatcherPriority.Input);

        var count = MessageList.SelectedItems.Count;
        AccessibilityHelper.Announce(this,
            $"{count} message{(count == 1 ? "" : "s")} selected.",
            category: AnnouncementCategory.Result);
    }

    // One-time setup of the reading pane WebView2. Skipped at startup in Window mode;
    // called lazily the first time the user switches to ReadingPane or Tab mode.
    private async Task InitReadingPaneWebViewAsync()
    {
        if (_webViewReady || _webViewEnvironment == null) return;
        try
        {
            await MessageBody.EnsureCoreWebView2Async(_webViewEnvironment);
            _webViewReady = true;
            // Pictures sent inside a message are served from the message itself (#729).
            _pictureHost = EmbeddedPictureHost.Attach(MessageBody.CoreWebView2, _webViewEnvironment);

            // Closed until the link-menu handler is attached below; see the note there.
            MessageBody.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;

            // Left enabled deliberately: WebView2 does not raise ContextMenuRequested when the
            // default menus are off, and that event is how the link menu is built (#671).
            // Chromium's own items never reach the user — LinkContextMenuSupport clears the
            // collection and adds only ours, so Save as / Inspect / Open in new window (the
            // in-app popup #483 was about) are gone either way.
            _linkMenu = LinkContextMenuSupport.Attach(
                MessageBody.CoreWebView2, _webViewEnvironment!, ClipboardService.Default,
                ReportLinkMenuResult, ComposeFromLink);
            // Off, then on again once the handler that empties the menu is attached. The
            // reordering alone bought nothing: this setting DEFAULTS to true, so a throw before
            // the handler is wired would have left Chromium's own menu live on untrusted content.
            // Turning it off first makes the window between the two genuinely closed. It has to end
            // up true because the event is not raised at all with it off.
            MessageBody.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            MessageBody.CoreWebView2.Settings.AreDevToolsEnabled = false;
            MessageBody.CoreWebView2.Settings.IsStatusBarEnabled = false;
            // IsScriptEnabled is deliberately left at its default of true. Turning it off looks
            // like free hardening on untrusted message content, and it does block page script —
            // but it also stops any callback a host-injected script registers from ever firing,
            // which takes the keydown relay below (Escape, F6, Ctrl+W, Alt+A) and the link menu's
            // status region with it. Measured against 1.0.4022.49, not assumed; the full result is
            // in the security note on MessageBodyHtmlBuilder.TryStripHeavyHtml.

            ApplyWebViewColorScheme();

            await MessageBody.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "window.addEventListener('keydown',function(e){"
                +"if(e.key==='Escape'){window.chrome.webview.postMessage('escape');e.preventDefault();}"
                +"else if(e.key==='F6'){window.chrome.webview.postMessage(e.shiftKey?'shift-f6':'f6');e.preventDefault();}"
                +"else if(e.ctrlKey&&!e.shiftKey&&(e.key==='2'||e.key==='y'||e.key==='Y')){window.chrome.webview.postMessage('focus-folders');e.preventDefault();}"
                // Shift+Tab moves to the previous link, and leaves for the last header field only from the
                // first one (#1245).
                + MessageBodyFocus.ShiftTabRelay
                +"else if(e.altKey&&(e.key==='a'||e.key==='A')){window.chrome.webview.postMessage('focus-attachments');e.preventDefault();}"
                // Not with Shift held: this branch runs before Ctrl+Shift+W's, and with Caps Lock on that key
                // arrives as a lowercase w, so it closed the message instead of watching the conversation.
                +"else if(e.ctrlKey&&!e.shiftKey&&(e.key==='w'||e.key==='W')){window.chrome.webview.postMessage('ctrl-w');e.preventDefault();}"
                // Watching a thread while reading it is the most natural moment to do so, and focus
                // is inside this WebView2 then. Either case is accepted: Caps Lock makes it lowercase with Shift held.
                +"else if(e.ctrlKey&&e.shiftKey&&(e.key==='w'||e.key==='W')){window.chrome.webview.postMessage('ctrl-shift-w');e.preventDefault();}"
                // The command palette, as the message window already relays it (#676): focus is inside this
                // document for as long as the user is reading, so the window's own key handling never sees it.
                +"else if(e.ctrlKey&&e.shiftKey&&(e.key==='p'||e.key==='P')){window.chrome.webview.postMessage('ctrl-shift-p');e.preventDefault();}"
                // Save, Save As and Print (#728). Plain Ctrl only: Ctrl+Shift+S is search, and Ctrl+Shift+P the
                // palette above. preventDefault also keeps the browser's own Save page / Print from running.
                +"else if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&(e.key==='s'||e.key==='S')){window.chrome.webview.postMessage('ctrl-s');e.preventDefault();}"
                +"else if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&(e.key==='p'||e.key==='P')){window.chrome.webview.postMessage('ctrl-p');e.preventDefault();}"
                // Mark as Unread (#1416). Ctrl+U is also the browser's View Source.
                +"else if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&(e.key==='u'||e.key==='U')){window.chrome.webview.postMessage('ctrl-u');e.preventDefault();}"
                +"else if(e.key==='F12'&&!e.ctrlKey&&!e.shiftKey&&!e.altKey){window.chrome.webview.postMessage('f12');e.preventDefault();}"
                +"});"
                // The live region the link menu writes outcomes into (issues #671, #329).
                + LinkContextMenuSupport.StatusRegionScript
                // And the one a command's outcome is spoken from while focus is in the message (#1416).
                + MessageBodyAnnouncer.RegionScript
                // Which link the user activated, so a navigation can be matched to it (#728 review).
                + LinkActivationGate.ReportActivationsScript
                // Alt+letter opens that menu, as it does outside the message.
                + MenuBarAccess.AltKeyRelayScript);

            MessageBody.CoreWebView2.WebMessageReceived += (_, args) =>
            {
                var msg = args.TryGetWebMessageAsString();
                // The relays that run a command or open a window catch a synchronous failure and report
                // it (#1123), which InvokeAsync alone would keep where nothing sees it. Async work a
                // command starts reports through App's handler. Either box goes through SafeModal, which
                // moves focus out of this body while it is up.
                //
                // A relayed escape means the DOCUMENT saw the keydown. While a native context menu
                // owns input the page sees nothing, so this is never the Escape that dismisses a
                // shown menu, and the shown menu's claim (TryConsumeEscape) is deliberately not
                // consulted: consuming it here would swallow a real "close the message" Escape. The
                // one exception is an email link's menu still waiting for this page to answer, when
                // no menu exists yet: that Escape cancels the waiting menu and closes nothing.
                if (msg == "escape")
                {
                    if (_linkMenu?.TryCancelPending() != true)
                        Dispatcher.InvokeAsync(CloseReadingPane, DispatcherPriority.Input);
                }
                else if (msg == "f6")
                    Dispatcher.InvokeAsync(() => _ = CycleFocusAsync(true), DispatcherPriority.Input);
                else if (msg == "shift-f6")
                    Dispatcher.InvokeAsync(() => _ = CycleFocusAsync(false), DispatcherPriority.Input);
                else if (msg == "focus-folders")
                    Dispatcher.InvokeAsync(FocusFolderTree, DispatcherPriority.Input);
                else if (msg == "shift-tab")
                    Dispatcher.InvokeAsync(FocusLastHeaderField, DispatcherPriority.Input);
                else if (msg == "focus-attachments")
                    Dispatcher.InvokeAsync(FocusAttachmentList, DispatcherPriority.Input);
                else if (msg == "ctrl-w")
                    RelayCommandFromBody(() => _registry.FindByGesture(Key.W, ModifierKeys.Control)?.Execute());
                else if (msg == "ctrl-shift-w")
                    RelayCommandFromBody(
                        () => _registry.FindByGesture(Key.W, ModifierKeys.Control | ModifierKeys.Shift)?.Execute());
                else if (msg == "ctrl-shift-p")
                    DeferWindowOpen("command palette", () => { if (BodyKeyRelay.CanRun(this)) OpenCommandPalette(); },
                        DispatcherPriority.Input, over: this);
                else if (msg?.StartsWith(MenuBarAccess.AltKeyMessagePrefix, StringComparison.Ordinal) == true
                         && msg.Length == MenuBarAccess.AltKeyMessagePrefix.Length + 1)
                {
                    var letter = msg[^1];
                    Dispatcher.InvokeAsync(() => OnAltKeyFromBody(letter), DispatcherPriority.Input);
                }
                else if (LinkActivationGate.TryReadActivation(msg, out var activatedHref, out var activatedToken))
                    _linkGate.NoteActivated(activatedHref, activatedToken);
                // Save / Print (#728) go through the registry, so a user's rebinding of the command is
                // what the relayed key runs — the relay carries the default key, the registry decides.
                else if (msg == "ctrl-s")
                    RelayCommandFromBody(() => _registry.FindByGesture(Key.S, ModifierKeys.Control)?.Execute());
                else if (msg == "ctrl-p")
                    RelayCommandFromBody(() => _registry.FindByGesture(Key.P, ModifierKeys.Control)?.Execute());
                else if (msg == "ctrl-u")
                    RelayCommandFromBody(() => _registry.FindByGesture(Key.U, ModifierKeys.Control)?.Execute());
                else if (msg == "f12")
                    RelayCommandFromBody(() => _registry.FindByGesture(Key.F12, ModifierKeys.None)?.Execute());
            };

            MessageBody.CoreWebView2.NavigationStarting += (_, args) =>
            {
                var uri = args.Uri;
                if (string.IsNullOrEmpty(uri) ||
                    uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                    uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    return;
                args.Cancel = true;
                // Only a navigation the USER started leaves the message: a link they activated. One the
                // document starts by itself — a <meta> refresh — is cancelled and goes nowhere. Handing
                // those on meant a crafted message opened a web page, or answered an invitation, merely
                // by being read (#728 security review). IsUserInitiated alone is not proof: it is also
                // true for a refresh that fires within seconds of any keypress in the page, so the
                // navigation must also match a link the host script saw the user activate.
                if (!args.IsUserInitiated)
                {
                    LogService.Debug("Reading pane: cancelled a navigation the document started on its own.");
                    return;
                }
                _linkGate.Request(uri, token => ActivatedLink.Open(uri, token, HandleQuickMailUri, OpenLink));
            };
            MessageBody.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                // As NavigationStarting: nothing opens that the user did not ask for.
                if (!args.IsUserInitiated) return;
                var target = args.Uri;
                // As NavigationStarting, so Ctrl+click on an invitation's Accept or Decline runs it.
                _linkGate.Request(target, token => ActivatedLink.Open(target, token, HandleQuickMailUri, OpenLink));
            };
            // A link carrying a download attribute raises DownloadStarting and nothing else — no
            // NavigationStarting, so none of the checks above — and WebView2's default is to save the
            // sender's file, under the sender's name, into Downloads. A message never downloads
            // anything; attachments are saved through QuickMail's own Save. #728 review, third pass.
            MessageBody.CoreWebView2.DownloadStarting += (_, args) =>
            {
                args.Cancel = true;
                args.Handled = true;
                LogService.Debug("Message body: refused a download started from the message.");
            };
            MessageBody.CoreWebView2.ProcessFailed += (_, args) =>
            {
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    _readingPaneHoldsBrowser = false;
                LogService.Log($"[ERROR] WebView2 ProcessFailed kind={args.ProcessFailedKind} exit={args.ExitCode} reason={args.Reason}");
            };
            _readingPaneHoldsBrowser = true;
        }
        catch (Exception ex)
        {
            LogService.Log("WebView2 reading pane init failed", ex);
        }
        if (_readingPaneHoldsBrowser)
        {
            // The reading pane's own WebView2 keeps the browser process running from here on.
            _keptBrowser?.Dispose();
            _keptBrowser = null;
            MessageBody.LoadEmptyPageForFirstOpen();   // prototype for #1481
            if (FirstOpenPrototype.WarmAtStart) _ = WarmBrowserAsync(_webViewEnvironment);   // prototype for #1481
        }
    }

    /// <summary>
    /// Keeps the browser process message windows share running between them, unless the reading pane's
    /// WebView2 already does; see <see cref="KeptBrowser"/> (#1481). Not awaited: a message window
    /// opens the same way whether or not it has started.
    ///
    /// Called when a message window opens, not when QuickMail starts. Measured with NVDA: in a browser
    /// that had been running since start-up, the first message was silent 10 times of 10; in one that
    /// started with the message window, 1 of 7.
    /// </summary>
    private void KeepBrowserForMessageWindows()
    {
        if (_readingPaneHoldsBrowser || _closedForGood || _webViewEnvironment is not { } environment) return;
        _ = (_keptBrowser ??= new KeptBrowser()).StartAsync(environment);
    }

    /// <summary>The theme's --qm-* CSS block for reading-pane documents, or null without a theme service.</summary>
    private string? BuildReadingPaneThemeCss() =>
        _themeService?.BuildMessageCss(_configService.Load().AppearanceForceMessageTheme);

    /// <summary>
    /// Handles an effective-theme change: announces it, updates the WebView2 color
    /// scheme, and re-renders the open message with the new theme CSS. Never moves
    /// focus — the reading-pane re-render is the only document-level change.
    /// </summary>
    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (_themeService is null) return;
        // Font, text scale and row density all live in the theme resources (#547).
        InvalidateCalendarColumnFit();

        var hc = _themeService.IsHighContrastActive;
        var text = hc && !_lastAnnouncedHighContrast
            ? "High contrast is on; colors are supplied by Windows."
            : $"Theme changed to {_themeService.ConfiguredThemeName}.";
        _lastAnnouncedHighContrast = hc;
        AccessibilityHelper.Announce(this, text, category: AnnouncementCategory.Status);

        ApplyWebViewColorScheme();
        _ = RerenderReadingPaneAsync();
    }

    /// <summary>Points WebView2's prefers-color-scheme at the resolved theme's base.</summary>
    private void ApplyWebViewColorScheme()
    {
        if (!_webViewReady || _themeService is null) return;
        try
        {
            MessageBody.CoreWebView2.Profile.PreferredColorScheme = _themeService.IsHighContrastActive
                ? CoreWebView2PreferredColorScheme.Auto
                : _themeService.ResolvedTheme.Base == "dark"
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
        }
        catch (Exception ex)
        {
            LogService.Log("ApplyWebViewColorScheme", ex);
        }
    }

    /// <summary>
    /// Re-renders the currently open message with fresh theme CSS, without the
    /// focus handoff that ShowMessageBodyAsync performs (theme switching must
    /// never move focus). Scroll position resets — accepted; theme changes are rare.
    /// </summary>
    private async Task RerenderReadingPaneAsync()
    {
        ReleaseLinkMenuClaim();
        if (!_webViewReady || !_vm.IsMessageOpen || _vm.MessageDetail is null) return;

        // Invalidate any in-flight render so its deferred focus logic bails out.
        var renderVersion = Interlocked.Increment(ref _messageBodyRenderVersion);
        var detail   = _vm.MessageDetail;
        var themeCss = BuildReadingPaneThemeCss();
        var plainText = _vm.ReadAsPlainText;
        var html = await BuildMessageDocumentAsync(detail, themeCss, plainText, renderVersion);
        if (renderVersion != _messageBodyRenderVersion) return;

        // Through the helper like every body, so the page's token names the message it shows (the
        // navigation stops the old page first, as the Stop here used to). Nothing waits for it.
        using var navigation = MessageBodyNavigation.Navigate(MessageBody.CoreWebView2, html, "RerenderReadingPane",
                                                              _rendered, detail);
    }

    /// <summary>The token a reading-pane document of render <paramref name="renderVersion"/> carries (#959).</summary>
    private static string RenderToken(int renderVersion) =>
        renderVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private EmbeddedPictureHost? _pictureHost;

    /// <summary>The message the user chose Load Pictures for (#508); it lasts while that message is open.</summary>
    private readonly WebPicturePermission _webPictures = new();

    /// <summary>How many pictures from the web the document on show left out.</summary>
    private int _blockedWebPictures;

    /// <summary>
    /// Builds the message document off the UI thread, with the pictures this message may show: its
    /// own (#729) unless that setting is off, and those from the web (#508) when the setting says
    /// so or the user chose Load Pictures for it. Hands the host the web addresses to serve. The
    /// document carries render <paramref name="renderVersion"/>'s token, for the focus script (#959).
    /// </summary>
    private async Task<string> BuildMessageDocumentAsync(MailMessageDetail detail, string? themeCss, bool plainText,
        int renderVersion)
    {
        var cfg = _configService.Load();
        var web = cfg.LoadWebPictures || _webPictures.IsAllowedFor(detail);
        var sources = _pictureHost?.BeginMessage(cfg.ShowEmbeddedPictures, web, plainText, detail,
                          () => _vm.LoadEmbeddedPicturesAsync(detail))
                      ?? PictureSources.None;
        var document = await Task.Run(() =>
            MessageBodyHtmlBuilder.BuildMessageDocument(detail, themeCss, plainText, _themeService, sources));
        _pictureHost?.ServeWebPictures(sources, document.WebPictures);
        _blockedWebPictures = document.BlockedWebPictures;
        return MessageBodyHtmlBuilder.WithRenderToken(document.Html, RenderToken(renderVersion));
    }

    /// <summary>
    /// Load Pictures (#508): shows the open message's pictures from the web, re-rendering it in
    /// place without moving focus. Lasts while this message is open; the next one starts blocked
    /// again unless the setting loads them everywhere.
    /// </summary>
    private void LoadWebPictures()
    {
        string text;
        if (!_vm.IsMessageOpen || _vm.MessageDetail is not { } detail)
            text = "No message is open.";
        else if (_vm.ReadAsPlainText)
            text = "Pictures are not shown in plain text view.";
        else if (_configService.Load().LoadWebPictures || _webPictures.IsAllowedFor(detail))
            text = "Pictures from the web are already shown.";
        else if (_blockedWebPictures == 0)
            text = "This message has no pictures from the web.";
        else
        {
            _webPictures.Allow(detail);
            _ = RerenderReadingPaneAsync();
            text = "Loading pictures.";
        }
        AccessibilityHelper.Announce(this, text, interrupt: true, category: AnnouncementCategory.Result);
    }

    // Render the message body in the browser and move focus into it, unless focus is to stay where it is
    private async Task ShowMessageBodyAsync(MailMessageDetail detail, Func<bool>? mayTakeFocus = null)
    {
        ReleaseLinkMenuClaim();
        if (!_webViewReady) return;

        var renderVersion = Interlocked.Increment(ref _messageBodyRenderVersion);
        var opened = System.Diagnostics.Stopwatch.StartNew();
        var themeCss = BuildReadingPaneThemeCss();
        var plainText = _vm.ReadAsPlainText;
        // A newly opened message starts with its pictures from the web blocked again.
        _webPictures.OnShowing(detail);
        var firstInProcess = MessageBody.TakeFirstOpenInProcess();
        var emptyPage = firstInProcess && mayTakeFocus?.Invoke() != false
            ? MessageBody.FocusEmptyPageAsync(detail.Subject, () => renderVersion == _messageBodyRenderVersion && _vm.IsMessageOpen,
                                               () => MessageBodyHoldsFocus) : Task.FromResult(true);
        // The builder prepends the calendar invite event card when this message is an invitation.
        var html = await BuildMessageDocumentAsync(detail, themeCss, plainText, renderVersion);
        var stillInMessage = await emptyPage;
        if (renderVersion != _messageBodyRenderVersion)
            return;

        // Wait for this render's own navigation to finish before focusing, so the screen reader gets
        // a document that has finished loading — but never past the grace period: the pictures no
        // longer hold the load (they are lazy, and their wait is bounded), and focus then retries
        // until the page on show carries this render's token (#959).
        LogService.Debug($"[FOCUS] Reading pane: UID {detail.MessageId}, render {renderVersion}, document built in {opened.ElapsedMilliseconds} ms.");
        using var navigation = MessageBodyNavigation.Navigate(MessageBody.CoreWebView2, html, "ShowMessageBody",
                                                              _rendered, detail);
        var completed = await navigation.WaitAsync(MessageOpenFocusPolicy.LoadGrace);
        if (!completed)
            LogService.Log($"ShowMessageBody: WebView navigation timed out for UID {detail.MessageId}");

        if (renderVersion != _messageBodyRenderVersion)
            return;

        // Debug screenshot capture (#175): the rendered reading pane is the surface
        // PrintWindow exists for. Deferred to ApplicationIdle because WebView2
        // presents its frame after NavigationCompleted — a synchronous capture can
        // still show the previous document. Skipped on timeout: the page may never
        // have rendered. No-op unless /debug and the session toggle are on.
        if (completed)
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                // A newer render may have started before idle — skip rather than
                // save the next message's pixels under this message's label.
                if (renderVersion != _messageBodyRenderVersion) return;
                (Application.Current as App)?.ScreenshotCapture?.Capture(this, $"ReadingPane-{detail.Subject}");
                MessageBodyRendered?.Invoke();
            });

        if (stillInMessage && mayTakeFocus?.Invoke() != false)
        {
            await FocusMessageBodyAsync(renderVersion, detail.Subject);
            if (firstInProcess)
                await MessageBody.RepeatFocusStepsAsync(
                    () => renderVersion == _messageBodyRenderVersion && _vm.IsMessageOpen && IsActive);
        }
    }

    // ---- PROTOTYPE for #1481, not for merging; see FirstOpenPrototype. ----

    private static CoreWebView2Controller? s_hiddenBrowser;

    /// <summary>Variant K: focus inside the browser process, in a window that is never active, so that a screen
    /// reader attaches to the process before the user goes there. The controller closes once the app's own
    /// WebView2 holds the process.</summary>
    private static async Task FocusHiddenBrowserAsync(CoreWebView2Environment environment, bool keep)
    {
        try
        {
            var controller = await environment.CreateCoreWebView2ControllerAsync(new IntPtr(-3));   // HWND_MESSAGE
            controller.Bounds = new System.Drawing.Rectangle(0, 0, 10, 10);
            controller.IsVisible = FirstOpenPrototype.HiddenBrowserIsVisible;
            var got = false;
            controller.GotFocus += (_, _) => got = true;
            var before = HostedWindowFocus.FocusedWindow();
            controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            await Task.Delay(150);
            LogService.Log($"[1481] K: browser {controller.CoreWebView2.BrowserProcessId} gotFocus={got} " +
                           $"our focus 0x{before:X} then 0x{HostedWindowFocus.FocusedWindow():X}");
            controller.IsVisible = false;
            if (keep) s_hiddenBrowser = controller;
            else _ = CloseLaterAsync(controller);
        }
        catch (Exception ex)
        {
            LogService.Log("FocusHiddenBrowserAsync", ex);
        }

        static async Task CloseLaterAsync(CoreWebView2Controller controller)
        {
            await Task.Delay(5000);
            try { controller.Close(); }
            catch (Exception ex) { LogService.Log("FocusHiddenBrowserAsync close", ex); }
        }
    }

    /// <summary>Variant B: shows another browser window of the same process for a moment, without focus.</summary>
    private async Task WarmBrowserAsync(CoreWebView2Environment environment)
    {
        try
        {
            var controller = await environment.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(this).Handle);
            controller.Bounds = new System.Drawing.Rectangle(0, 0, 1, 1);
            controller.IsVisible = true;
            controller.CoreWebView2.NavigateToString("<html><body></body></html>");
            await Task.Delay(2000);
            LogService.Log($"[1481] B: warmed browser process {controller.CoreWebView2.BrowserProcessId}");
            controller.Close();
        }
        catch (Exception ex)
        {
            LogService.Log("WarmBrowserAsync", ex);
        }
    }

    // ---- end of the prototype ----

    /// <param name="pageHasFocus">Focus is in the page already, put back there by a dialog that closed. Sent in
    /// again first, a screen reader hears the page arrive twice. The last step still runs: it moves focus from the
    /// first text to the body, which Ctrl+A needs (see <see cref="MessageBodyFocus"/>).</param>
    private async Task FocusMessageBodyAsync(int renderVersion, string? subject, bool pageHasFocus = false)
    {
        if (renderVersion != _messageBodyRenderVersion || !_webViewReady || !_vm.IsMessageOpen)
            return;

        // F6 back into the body while this render is still opening: the loop already running brings
        // focus in and announces; a second loop would announce twice (#959 review).
        if (!_openFocus.TryBegin(renderVersion))
        {
            if (!pageHasFocus) FocusMessageBodyHost();
            return;
        }
        // A second attempt sends focus in whatever was said: the first found it was not there.
        var sendFocusIn = !pageHasFocus;
        void FocusHost()
        {
            if (sendFocusIn) FocusMessageBodyHost();
            sendFocusIn = true;
        }
        try
        {
            if (!pageHasFocus) await Dispatcher.InvokeAsync(() =>
            {
                if (!_vm.IsMessageOpen) return;
                MessageBody.Focus();
                Keyboard.Focus(MessageBody);
            }, DispatcherPriority.Input);

            var focusLabel = MessageBodyFocus.Label(subject);
            // Stops quietly if the user moves focus elsewhere while the page arrives.
            var result = await MessageBodyFocus.FocusUntilReadyAsync(
                Dispatcher,
                () => renderVersion == _messageBodyRenderVersion && _vm.IsMessageOpen && MessageBodyHoldsFocus,
                FocusHost,
                ExecuteInMessageBodyAsync,
                RenderToken(renderVersion),
                "FocusMessageBody");

            if (renderVersion != _messageBodyRenderVersion || !_vm.IsMessageOpen)
                return;

            if (FirstOpenPrototype.PauseBetweenSteps) await Task.Delay(50);   // prototype for #1481
            await Dispatcher.InvokeAsync(() =>
            {
                if (!_vm.IsMessageOpen) return;
                // Not into another message's page, and not pulling back a user who moved on.
                if (!MessageOpenFocusPolicy.ShouldFinish(result, MessageBodyHoldsFocus)) return;
                FocusMessageBodyHost();
                AccessibilityHelper.Announce(this, focusLabel, interrupt: true, category: AnnouncementCategory.Result);
                AccessibilityHelper.Announce(this, "Press Escape to return to message list.", interrupt: false, category: AnnouncementCategory.Hint);
            }, DispatcherPriority.Input);
        }
        finally
        {
            _openFocus.End(renderVersion);
        }
    }

    /// <summary>The render whose open focus loop is running, if any (#959 review); see <see cref="MessageOpenFocusGate"/>.</summary>
    private readonly MessageOpenFocusGate _openFocus = new();

    /// <summary>For tests: true while the open message's focus loop is still running.</summary>
    internal bool IsOpeningMessageBody => _openFocus.IsRunning(_messageBodyRenderVersion);

    /// <summary>
    /// True while keyboard focus is on the message body or its host. A null focused element counts:
    /// it is what WPF reports while the WebView2's own window holds focus.
    /// </summary>
    private bool MessageBodyHoldsFocus => IsMessageBodyFocused || Keyboard.FocusedElement is null;

    private void FocusMessageBodyHost()
    {
        if (!_vm.IsMessageOpen) return;

        MessageBody.Focus();
        Keyboard.Focus(MessageBody);

        try
        {
            ((IKeyboardInputSink)MessageBody).TabInto(
                new TraversalRequest(FocusNavigationDirection.First));
        }
        catch (Exception ex)
        {
            LogService.Log("FocusMessageBodyHost", ex);
        }
    }

    // Focus goes to the message's first text, so a screen reader starts reading as soon as the
    // message opens without the body becoming an object that cuts Ctrl+A short; see MessageBodyFocus.
    // The scripts carry the render's token, so they touch nothing while an earlier page is on show (#959).
    private async Task<string?> ExecuteInMessageBodyAsync(string script) =>
        await MessageBody.CoreWebView2.ExecuteScriptAsync(script);

    /// <summary>Handles quickmail: pseudo-URIs from the event card buttons.</summary>
    // Update the open invite card's aria-live status region in place (#329). Because the region lives
    // in the document the screen reader is already reading, updating its text is announced reliably —
    // unlike a host-window notification, which is dropped while focus is inside the WebView2. The
    // reading-pane document persists across the RSVP because the quickmail: navigation is cancelled.
    private async void OnOpenInviteCardStatus(string text)
    {
        if (!_webViewReady || MessageBody.CoreWebView2 is null) return;
        var js = Helpers.EventCardHtmlBuilder.StatusScript(text);
        try { await MessageBody.CoreWebView2.ExecuteScriptAsync(js); }
        catch (Exception ex) { LogService.Log("OnOpenInviteCardStatus", ex); }
    }

    private void HandleQuickMailUri(string uri)
    {
        // Only QuickMail's own links, which carry this run's token; one the sender wrote does nothing.
        if (!QuickMailLinks.TryParse(uri, out var action))
        {
            LogService.Log("Reading pane: ignored a quickmail: link that QuickMail did not create.");
            return;
        }
        switch (action)
        {
            case "ics-accept":    _vm.AcceptInviteCommand.Execute(null);    break;
            case "ics-tentative": _vm.TentativeInviteCommand.Execute(null); break;
            case "ics-decline":   _vm.DeclineInviteCommand.Execute(null);   break;
            case MessageBodyHtmlBuilder.LoadPicturesAction: LoadWebPictures(); break;
        }
    }

    /// <summary>
    /// Reports a link-menu outcome where the reader actually is: a live region inside the open
    /// document, because a host-window announcement is dropped while focus is in the WebView2
    /// (issue #329). Empty text means the action succeeded and retires any notice an earlier
    /// failure left — success itself says nothing.
    /// </summary>
    private void ReportLinkMenuResult(string text)
    {
        if (!_linkNotice.ShouldSend(text)) return;
        UpdateLinkMenuStatusBar(text);
        _ = ReportLinkMenuResultAsync(text);
    }

    /// <summary>
    /// Two ordered steps: the region is made live (or not) BEFORE its text changes. A region made
    /// live in the same pass as its content is not reliably announced, which is the same reason it
    /// is created at document load rather than on demand.
    ///
    /// Whether it is live follows the AnnounceResults preference, like every other action outcome.
    /// </summary>

    private async Task ReportLinkMenuResultAsync(string text)
    {
        try
        {
            var core = MessageBody.CoreWebView2;
            if (core is null) return;

            // A clear is never live: removing text is the retraction, and an empty string is the
            // case AccessibilityHelper.Announce refuses outright. There is nothing to hear.
            await core.ExecuteScriptAsync(LinkContextMenuSupport.LiveScript(
                      text.Length > 0 && AccessibilityHelper.WouldAnnounce(AnnouncementCategory.Result)));
            await core.ExecuteScriptAsync(LinkContextMenuSupport.TextScript(text));
        }
        catch (Exception ex)
        {
            LogService.Log("ReportLinkMenuResult", ex);
        }
    }

    /// <summary>
    /// Mirrors a link-menu FAILURE into the status bar so Ctrl+9 can read it back, without
    /// speaking it twice.
    ///
    /// The status bar is shared: it carries message counts, sync progress, connection state and
    /// sync errors. So a success does not blank it — it clears only text this feature put there
    /// and that is still standing. Clearing unconditionally destroyed whatever a sync had just
    /// reported, every time a copy worked.
    /// </summary>
    private void UpdateLinkMenuStatusBar(string text)
    {
        if (text.Length > 0)
        {
            _linkMenuStatusText = text;
            _vm.SetStatusWithoutSpeaking(text);
            return;
        }

        if (_linkMenuStatusText is { Length: > 0 } mine && _vm.StatusText == mine)
            _vm.SetStatusWithoutSpeaking(string.Empty);

        _linkMenuStatusText = null;
    }

    /// <summary>
    /// Opens a link the user activated in the message: an email link in QuickMail's own compose
    /// window, with only its address and subject, and anything else through the allow-list to
    /// Windows. See <see cref="Helpers.MailtoLink"/>.
    /// </summary>
    private void OpenLink(string uri, string? token) =>
        MailtoLink.Activate(uri, request => ComposeFromLink(request, token), ReportLinkMenuResult);

    /// <summary>
    /// Which message each reading-pane page shows, by its render token; filled as each page is
    /// navigated to. A link reports its page's token, so it is answered from the account of the
    /// message it was actually in, however the loads were timed (#1196 review). Not
    /// <c>_vm.MessageDetail</c>, which a message window writes its own message into before Reply.
    /// </summary>
    private readonly RenderedMessages _rendered = new();

    /// <summary>A new message for an email link in the page with render token <paramref name="token"/>.</summary>
    private bool ComposeFromLink(MailtoRequest request, string? token) =>
        _vm.ComposeFromLink(request, _rendered.Find(token));

    /// <summary>Whether a link outcome is worth sending into the document (see <see cref="LinkNotice"/>).</summary>
    private readonly LinkNotice _linkNotice = new();

    /// <summary>
    /// The WebView2 raises GotFocus on itself when its browser takes focus, by any route (#1244); see
    /// <see cref="MessageBodyFocusFlag.AfterBrowserFocus"/>. WPF raises it too when the host itself is
    /// focused, which GotKeyboardFocus has already recorded.
    /// </summary>
    private void MessageBody_GotFocus(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MessageBody)) return;
        var before = _messageBodyHasFocus;
        var wpfFocused = Keyboard.FocusedElement;
        _messageBodyHasFocus = MessageBodyFocusFlag.AfterBrowserFocus(before, wpfFocused, MessageBody);
        // From the toolbar straight into the page, by a click, WPF reports no focus change at all.
        if (wpfFocused is null) LeaveBar();
        // Measures #1244's assumption that this is raised every time the browser takes focus, Tab-in included.
        if (LogService.DebugMode)
            LogService.Debug($"[FOCUS] MessageBody GotFocus flag {before}->{_messageBodyHasFocus} " +
                             $"wpfFocused={wpfFocused?.GetType().Name ?? "null"} inBody={HostedWindowFocus.IsWithin(MessageBody)}");
    }

    private void NoteFocusLeftForTheMessageBody()
    {
        if (Keyboard.FocusedElement is not null || !_vm.IsMessageOpen || !HostedWindowFocus.IsWithin(MessageBody)) return;
        _messageBodyHasFocus = true;
        LeaveBar();
    }

    // When the WebView2 host receives WPF keyboard focus (F6, Enter on a message, a programmatic
    // Focus()), push focus into the HTML document body so the user can read/navigate content. Tab
    // from a header field does not come through here: WPF tabs into the WebView2 with TabInto, which
    // puts the browser on its first focusable element without giving the host keyboard focus.
    private async void MessageBody_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // While a message is opening, its own focus loop raised this (moving focus to the host) and
        // decides when the page is ready; focusing it here would land in a page still loading (#959).
        if (_openFocus.IsRunning(_messageBodyRenderVersion)) return;
        // Focus going back to where the user was in the page (#1237, #1408).
        if (MessageBody.IsReturningFocus) return;
        // A menu or the palette entered from the page has closed. Its own return is queued and goes back to where the
        // user was. This would leave focus on the first text, a link in many newsletters.
        if (_menuEnteredFromBody || _paletteRestoresFocus) return;
        // Shift+Tab from the account list: the page is already on its last link (see MessageBodyWebView).
        if (MessageBody.IsEnteringFromEnd) return;

        if (_webViewReady)
        {
            try
            {
                // The user moved here themselves: a page still loading is focused, only an earlier one is not.
                await ExecuteInMessageBodyAsync(
                    MessageBodyFocus.FocusScriptFor(RenderToken(_messageBodyRenderVersion), waitForLoad: false));
            }
            catch (Exception ex)
            {
                LogService.Log("MessageBody_GotKeyboardFocus", ex);
            }
        }
    }

    // Alt+A (view.focusAttachments, issue #350): move focus to the open message's attachment
    // list. GotKeyboardFocus selects the first item so the screen reader lands on an attachment,
    // not the empty list shell. When the message has none, announce it rather than moving focus
    // to a collapsed control the user can't see.
    private void FocusAttachmentList()
    {
        if (ReadingPaneAttachmentList.Visibility == Visibility.Visible
            && ReadingPaneAttachmentList.Items.Count > 0)
        {
            ReadingPaneAttachmentList.Focus();
        }
        else
        {
            AccessibilityHelper.Announce(this, "No attachments.",
                interrupt: true, category: AnnouncementCategory.Result);
        }
    }

    /// <summary>
    /// Shift+Tab from the account list into the message (#1245): on the last element Tab reaches in the
    /// page, through TabInto(Last) as WPF's own reverse navigation enters a hosted window. Not Focus()
    /// first: the GotKeyboardFocus focus script would move the page to its first text. MessageBodyWebView
    /// makes the entry one focus change (the stock control's was heard as the last link twice), finishing
    /// it on a later turn with a programmatic focus of the host; a page with no link is entered the stock way.
    /// </summary>
    private void EnterMessageBodyFromEnd()
    {
        try
        {
            if (((IKeyboardInputSink)MessageBody).TabInto(new TraversalRequest(FocusNavigationDirection.Last)))
                return;
        }
        catch (Exception ex)
        {
            LogService.Log("EnterMessageBodyFromEnd", ex);
        }
        FocusLastHeaderField();
    }

    // Focuses the last visible field in the reading-pane header so Shift+Tab from the
    // WebView2 body lands in the right place (attachments list if present, else Date).
    private void FocusLastHeaderField()
    {
        if (ReadingPaneAttachmentList.Visibility == Visibility.Visible)
        {
            LogService.Debug($"[ATTLOG] FocusLastHeaderField: focusing ReadingPaneAttachmentList");
            ReadingPaneAttachmentList.Focus();
        }
        else
            DateField.Focus();
    }

    private void ReadingPaneAttachmentList_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var isShell = ReferenceEquals(e.OriginalSource, ReadingPaneAttachmentList);
        LogService.Debug($"[ATTLOG] RPAttachList_GotFocus: OrigSrc={e.OriginalSource?.GetType().Name ?? "null"}, " +
                       $"IsShell={isShell}, Items={ReadingPaneAttachmentList.Items.Count}, SelIdx={ReadingPaneAttachmentList.SelectedIndex}");

        // GotKeyboardFocus bubbles; only act when focus landed on the ListBox shell
        // itself, not on a child ListBoxItem that already has focus.
        if (!isShell) return;
        if (ReadingPaneAttachmentList.Items.Count == 0) return;

        if (ReadingPaneAttachmentList.SelectedIndex < 0)
            ReadingPaneAttachmentList.SelectedIndex = 0;

        var idx = ReadingPaneAttachmentList.SelectedIndex;
        var container = ReadingPaneAttachmentList.ItemContainerGenerator.ContainerFromIndex(idx);
        LogService.Debug($"[ATTLOG] RPAttachList_GotFocus: ContainerFromIndex({idx})={container?.GetType().Name ?? "null"}");
        if (container is ListBoxItem focusItem)
            focusItem.Focus();
    }

    // Shift+F10: open the attachment ContextMenu directly so the window-level
    // OnWindowContextMenuOpening fallback cannot intercept and open the message menu instead.
    // The Applications key is deliberately NOT handled here — Windows raises WM_CONTEXTMENU for it
    // on key up, so opening the menu on key down only gets it torn down again (issue #631). See
    // ContextMenuKeys for the full account.
    // Enter opens the selected attachment; Alt+Enter shows its properties.
    private void ReadingPaneAttachmentList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        LogService.Debug($"[ATTLOG] RPAttachList_PreviewKeyDown: eKey={e.Key}, sysKey={e.SystemKey}, computed={key}, mod={e.KeyboardDevice.Modifiers}");

        if (ContextMenuKeys.OpensMenuOnKeyDown(key, e.KeyboardDevice.Modifiers))
        {
            LogService.Debug($"[ATTLOG] RPAttachList_PreviewKeyDown: opening ContextMenu directly, IsNull={ReadingPaneAttachmentList.ContextMenu == null}");
            if (ReadingPaneAttachmentList.ContextMenu != null)
            {
                ReadingPaneAttachmentList.ContextMenu.PlacementTarget = ReadingPaneAttachmentList;
                ReadingPaneAttachmentList.ContextMenu.IsOpen = true;
            }
            e.Handled = true;
            return;
        }

        if (key == Key.Return && e.KeyboardDevice.Modifiers == ModifierKeys.None
            && ReadingPaneAttachmentList.SelectedItem is AttachmentModel openAtt)
        {
            _vm.OpenAttachmentCommand.Execute(openAtt);
            e.Handled = true;
            return;
        }
        if (key == Key.Return && e.KeyboardDevice.Modifiers == ModifierKeys.Alt
            && ReadingPaneAttachmentList.SelectedItem is AttachmentModel attachment)
        {
            var (title, sections) = AttachmentPropertiesBuilder.Build(attachment);
            var win = new PropertiesWindow(new PropertiesViewModel(title, sections)) { Owner = this };
            SafeModal.ShowDialog(win);
            e.Handled = true;
        }
    }

    // Close the reading pane safely: cancel any in-flight render/focus chain and
    // stop WebView2 navigation before flipping Visibility so the IsVisible=false
    // COM call doesn't race with a busy renderer (was a "Not Responding" stall).
    /// <summary>
    /// Drops any outstanding link-menu Escape claim. Called wherever the thing a menu belonged to
    /// goes away, so a menu dismissed by a click cannot leave a claim that outlives the message and
    /// swallows an Escape pressed much later from anywhere in the window (issue #671).
    /// </summary>
    private void ReleaseLinkMenuClaim() => _linkMenu?.Released();

    private void CloseReadingPane()
    {
        ReleaseLinkMenuClaim();
        Interlocked.Increment(ref _messageBodyRenderVersion);
        // Picture requests the closed message was still waiting on are answered now (#959).
        _pictureHost?.End();

        if (_webViewReady)
        {
            try { MessageBody.CoreWebView2.Stop(); }
            catch (Exception ex) { LogService.Log("CloseReadingPane/Stop", ex); }
        }

        _vm.IsMessageOpen = false;
        _vm.MessageDetail = null;
        _vm.LeaveTabOpen();
        ReturnFocusToMessageList();
    }

    // Puts keyboard focus on the selected message row before this method returns, rather than
    // queueing the move the way ReturnFocusToMessageList does.
    //
    // This exists for one caller: the ViewModel is about to remove rows from the list, and focus
    // has to be off the doomed rows BEFORE they go, or the user hears "unavailable" (issue #667 —
    // the reasoning is in MainViewModel.LandFocusBeforeRemoval). A queued focus move lands after
    // the removal has already happened, which is exactly the case being avoided, so this one
    // realizes the container synchronously and focuses it.
    // Returns whether keyboard focus actually reached the row; false leaves the ViewModel to fall
    // back to its queued MessageListFocusRequested.
    private bool FocusSelectedMessageRowNow()
    {
        // The flat list only, and only when it is the list on screen. ViewMode is orthogonal to
        // IsCalendarView — that one comes from the selected folder — so ViewMode == Messages alone
        // does not mean MessageList is visible; ReturnFocusToMessageList tests the same pair.
        if (_vm.IsCalendarView || _vm.ViewMode != ViewMode.Messages) return false;

        // Not while another window is active: a message window or the Watched Conversations manager that
        // unwatched a conversation, or wherever the user went during a slow move (#670). Focusing a row here
        // would pull them back. Reported as landed, so no queued focus move follows either; OnActivated puts
        // focus on the list's selection, the survivor, when they come back.
        if (!IsActive) return true;

        // From the ViewModel's own selection, not MessageList.SelectedIndex: the caller set
        // SelectedMessage a statement ago and the two-way binding is what would have to have
        // propagated for SelectedIndex to be right. Reading the source removes the assumption —
        // and a stale index here would focus the row that is about to be removed, which is the
        // whole bug.
        //
        // Nothing selected means every row is leaving (move or unwatch, #670): there is no survivor, so focus goes
        // to the list itself, about to be empty, rather than staying on a row that has gone or in a message the
        // reading pane has just cleared.
        if (_vm.SelectedMessage is not { } target)
            return MessageList.Focus();

        var idx = MessageList.Items.IndexOf(target);
        if (idx < 0) return false;

        MessageList.ScrollIntoView(target);
        // ScrollIntoView only schedules the panel's measure pass; without this the container for a
        // row that was off screen does not exist yet and there is nothing to focus.
        MessageList.UpdateLayout();

        return MessageList.ItemContainerGenerator.ContainerFromIndex(idx) is ListViewItem row
               && row.Focus();
    }

    // Return keyboard focus to the active message panel after reading a message.
    private void ReturnFocusToMessageList()
    {
        LogService.Debug($"[FOCUS] ReturnFocusToMessageList viewMode={_vm.ViewMode} {FocusInfo()}");
        if (FocusMessageIfListIsHidden()) return;

        // When the calendar view is active, return focus to the calendar list,
        // not the (collapsed) message list.
        if (_vm.IsCalendarView)
        {
            FocusCalendarList();
            return;
        }

        if (_vm.IsConversationsView)
        {
            FocusTreeSelectedOrFirst(ConversationTree);
            return;
        }
        if (_vm.IsFromView)
        {
            FocusTreeSelectedOrFirst(SenderGroupTree);
            return;
        }
        if (_vm.IsToView)
        {
            FocusTreeSelectedOrFirst(ToGroupTree);
            return;
        }
        if (MessageList.Items.Count == 0)
        {
            LogService.Debug("[FOCUS]   → MessageList.Focus() (empty list)");
            // Dispatch at Input priority so we queue AFTER any WPF-internal focus
            // restoration that was enqueued when items were removed from the list.
            Dispatcher.InvokeAsync(() => MessageList.Focus(), DispatcherPriority.Input);
            return;
        }
        var idx = MessageList.SelectedIndex >= 0 ? MessageList.SelectedIndex : 0;
        LogService.Debug($"[FOCUS]   → ListRowFocus.FocusRow(MessageList, {idx}) count={MessageList.Items.Count}");
        MessageList.ScrollIntoView(MessageList.Items[idx]);
        Dispatcher.InvokeAsync(() => ListRowFocus.FocusRow(MessageList, idx), DispatcherPriority.Input);
    }

    // Records the active pane when the window loses focus (Alt+Tab away, another window
    // comes foreground, etc.) so we can restore it when the window is re-activated.
    private void OnDeactivated(object? sender, EventArgs e)
    {
        _paneIndexBeforeDeactivation = GetFocusedPaneIndex();
        _messageBeforeDeactivation = _vm.IsMessageOpen && _vm.MessageDetail is { } open ? open : null;
        // IsWithin and the focused window measure whether GetFocus sees the browser's window from this thread (#1237).
        if (LogService.DebugMode)
            LogService.Debug($"[FOCUS] Deactivated pane={_paneIndexBeforeDeactivation} bodyFocused={IsMessageBodyFocused} " +
                             $"inBody={HostedWindowFocus.IsWithin(MessageBody)} getFocus=0x{HostedWindowFocus.FocusedWindow():X} " +
                             $"host=0x{MessageBody.Handle:X} wpfFocused={Keyboard.FocusedElement?.GetType().Name ?? "null"}");
    }

    /// <summary>Which message was open when the window was last deactivated if any. The message, not a key: a folder
    /// rename changes its folder.</summary>
    private MailMessageDetail? _messageBeforeDeactivation;

    // Restores keyboard focus when the window re-activates after Alt+Tab, or after a window it opened
    // closes (any reason the window regains foreground). See ActivationFocusPolicy.
    //
    // WPF's built-in focus restoration silently fails for virtualised list containers
    // (ListViewItem, TreeViewItem) because the container may have been recycled while
    // the window was inactive.  WPF leaves focus on the Window itself rather than on
    // the specific item row.  We compensate by explicitly calling ReturnFocusToMessageList,
    // which is already smart about view-mode and handles empty lists gracefully.
    //
    // Focus that was in the message body stays there (#1237): WPF gives the WebView2's window focus
    // back itself, and the page keeps the element it had focused, the link a new message was opened
    // from, say. The page still has to report that focus (#1408; see MessageBodyWebView.ReturnFocus).
    // Sending it on to the list, as this used to, let screen readers hear the link and then the list,
    // and keep either, so the next Enter could open the link again from what looked like the list. The
    // list still gets focus when the message the user was in is no longer the one open.
    //
    // All other panes (toolbar, account list, folder list, search, status bar) are
    // plain WPF controls whose focus WPF restores correctly on its own — we leave
    // those untouched.
    private void OnActivated(object? sender, EventArgs e)
    {
        LogService.Debug($"[FOCUS] Activated lastPane={_paneIndexBeforeDeactivation} {FocusInfo()}");
        if (_paletteRestoresFocus) return;   // OpenCommandPalette is putting focus back into the message (#676)
        if (_focusGoesToMovedMessage)
        {
            _menuEnteredFromBody = false;   // the menu the message window was opened from is long closed
            return;   // the closed message window's message is on show here
        }
        // Before the menu's return, which does nothing when no message is open any more.
        if (_checkFocusOnActivation)
        {
            _checkFocusOnActivation = false;
            PutLostFocusBack();
        }
        if (_menuEnteredFromBody)
        {
            // A dialog opened from a menu entered with Alt while reading has closed: back to the message.
            Dispatcher.InvokeAsync(ReturnToBodyAfterMenu, DispatcherPriority.Input);
            return;
        }

        var sameMessage = _messageBeforeDeactivation is { } before
                          && _vm.MessageDetail is { } now && MainViewModel.IsDetailOf(now, before);
        var decision = ActivationFocusPolicy.Decide(_paneIndexBeforeDeactivation, _vm.IsMessageOpen, sameMessage);
        if (LogService.DebugMode)
            LogService.Debug($"[FOCUS] Activated decision={decision} sameMessage={sameMessage} " +
                             $"wpfFocused={Keyboard.FocusedElement?.GetType().Name ?? "null"} inBody={HostedWindowFocus.IsWithin(MessageBody)} " +
                             $"getFocus=0x{HostedWindowFocus.FocusedWindow():X}");
        switch (decision)
        {
            // Re-check IsActive at callback time: a transient activation (e.g. a modeless child of the
            // Rules Manager closing and briefly bouncing foreground through here) must NOT pull focus
            // into this window's message list when another window ends up active. Otherwise this
            // unconditionally steals focus from the Rules Manager's rule list. (#333)
            case ActivationFocusPolicy.Target.MessagePanel:
                Dispatcher.InvokeAsync(
                    () => { if (IsActive) ReturnFocusToMessageList(); },
                    DispatcherPriority.Input);
                break;

            // Queued, as the list's is, so WPF's own restore has run when this looks.
            case ActivationFocusPolicy.Target.MessageBody:
                Dispatcher.InvokeAsync(() =>
                {
                    if (!IsActive || !_vm.IsMessageOpen)
                    {
                        LogService.Debug($"[FOCUS] Activated body check skipped active={IsActive} open={_vm.IsMessageOpen}");
                        return;
                    }
                    var focused = Keyboard.FocusedElement;
                    var inBody = HostedWindowFocus.IsWithin(MessageBody);
                    var refocus = ActivationFocusPolicy.BodyTakesFocus(focused, this, MessageBody);
                    // inBody measures whether WPF's own restore put focus back in the page (#1237).
                    if (LogService.DebugMode)
                        LogService.Debug($"[FOCUS] Activated body check wpfFocused={focused?.GetType().Name ?? "null"} " +
                                         $"inBody={inBody} getFocus=0x{HostedWindowFocus.FocusedWindow():X} refocus={refocus}");
                    if (refocus) ReturnFocusToMessageBody();
                }, DispatcherPriority.Input);
                break;
        }
    }

    /// <summary>Puts the user back in the message, where they were; see <see cref="MessageBodyWebView.ReturnFocus"/>.
    /// Not <see cref="FocusMessageBodyHost"/>, which is for a message that opens: it goes to the top.</summary>
    private void ReturnFocusToMessageBody()
    {
        if (!_vm.IsMessageOpen) return;
        MessageBody.ReturnFocus(IsMessageStillToOpen || _openFocus.IsRunning(_messageBodyRenderVersion));
    }

    /// <summary>See <see cref="TabMessageOpening"/>.</summary>
    private bool IsMessageStillToOpen => TabMessageOpening.IsStillToCome(
        tabChangeFinished: _tabShownVersion == _tabChangedVersion,
        tabListIsOpen: _tabList != null,
        shownBehindList: _tabShownVersion != _shownBeforeTheTabList,
        tabChosenInList: _vm.ActiveTab != null && _tabList?.DialogResult == true);

    /// <summary>Set from Move to Main Window, when the message is already on show, until the message has focus.</summary>
    private bool _focusGoesToMovedMessage;

    /// <summary>In Tab mode an open message covers the list, so focus for the list goes to the message.</summary>
    private bool FocusMessageIfListIsHidden()
    {
        if (_vm.IsMessageListAreaVisible) return false;
        if (_webViewReady) ReturnFocusToMessageBody();
        else FocusLastHeaderField();   // no body to focus yet, as for Shift+Tab from the account list
        return true;
    }

    // Routes focus to whichever message panel is currently visible.
    private void FocusActiveMessagePanel()
    {
        LogService.Debug($"[FOCUS] FocusActiveMessagePanel viewMode={_vm.ViewMode} {FocusInfo()}");
        if (FocusMessageIfListIsHidden()) return;
        if (_vm.IsCalendarView)
            FocusCalendarList();
        else if (_vm.IsConversationsView)
            FocusConversationTreeFirstItem();
        else if (_vm.IsFromView)
            FocusSenderGroupTreeFirstItem();
        else if (_vm.IsToView)
            FocusToGroupTreeFirstItem();
        else
            FocusMessageListFirstItem();
    }

    private bool ShouldRestoreMessagePanelFocusAfterViewModeChange() =>
        !IsMenuOrToolbarFocused() &&
        (MessageList.IsKeyboardFocusWithin ||
        ConversationTree.IsKeyboardFocusWithin ||
        SenderGroupTree.IsKeyboardFocusWithin ||
        ToGroupTree.IsKeyboardFocusWithin ||
        IsMessageBodyFocused ||
        ViewModeButton.IsKeyboardFocusWithin);

    // Focuses the first status bar region and announces it to screen readers.
    // The TextBox child exposes ControlType.Edit + ValuePattern, so screen readers
    // read its value natively on focus. The Announce call provides a redundant
    // spoken summary for screen readers with slow UIA update cycles.
    private void FocusStatusBar()
    {
        FocusStatusBarRegion(1);
        AccessibilityHelper.Announce(this, $"Status bar: {_vm.StatusText}",
            category: AnnouncementCategory.Result);
    }

    // ── Status bar Left/Right arrow navigation ───────────────────────────────

    /// <summary>
    /// Returns the 1-based index of the status bar region that currently has keyboard focus,
    /// or 0 if focus is not in the status bar.
    /// </summary>
    private int GetFocusedStatusBarRegion()
    {
        if (!MainStatusBar.IsKeyboardFocusWithin) return 0;

        if (StatusTextBox.IsKeyboardFocused)          return 1;
        if (ConnectionStatusTextBox.IsKeyboardFocused) return 2;
        if (RulesStatusButton.IsKeyboardFocused)       return 3;
        if (OfflineStatusTextBox.IsKeyboardFocused)    return 4;
        if (SenderAddressStatusTextBox.IsKeyboardFocused) return 5;
        if (StatusProgressBar.IsKeyboardFocused)       return 6;

        return 0;
    }

    /// <summary>
    /// Moves keyboard focus to the specified status bar region (1-based index).
    /// Regions 4 (offline reading), 5 (sender-address update) and 6 (sync progress) are skipped when not visible.
    /// </summary>
    private void FocusStatusBarRegion(int region)
    {
        switch (region)
        {
            case 1:
                StatusTextBox.Focus();
                break;
            case 2:
                ConnectionStatusTextBox.Focus();
                break;
            case 3:
                RulesStatusButton.Focus();
                break;
            case 4:
                if (OfflineStatusItem.Visibility == Visibility.Visible)
                    OfflineStatusTextBox.Focus();
                else
                    FocusStatusBarRegion(1); // fallback: wrap to first
                break;
            case 5:
                if (SenderAddressStatusItem.Visibility == Visibility.Visible)
                    SenderAddressStatusTextBox.Focus();
                else
                    FocusStatusBarRegion(1); // fallback: wrap to first
                break;
            case 6:
                if (StatusProgressItem.Visibility == Visibility.Visible)
                    StatusProgressBar.Focus();
                else
                    FocusStatusBarRegion(1); // fallback: wrap to first
                break;
        }
    }

    /// <summary>
    /// Moves focus to the next (forward=true) or previous (forward=false) visible
    /// status bar region. Wraps around at the boundaries.
    /// </summary>
    private void NavigateStatusBar(bool forward)
    {
        int current = GetFocusedStatusBarRegion();
        if (current == 0) { FocusStatusBarRegion(1); return; }

        // Build the ordered list of visible region indices.
        var visible = new List<int> { 1, 2, 3 };
        if (OfflineStatusItem.Visibility == Visibility.Visible)
            visible.Add(4);
        if (SenderAddressStatusItem.Visibility == Visibility.Visible)
            visible.Add(5);
        if (StatusProgressItem.Visibility == Visibility.Visible)
            visible.Add(6);

        int pos = visible.IndexOf(current);
        if (pos < 0) { FocusStatusBarRegion(visible[0]); return; }

        int nextPos = forward
            ? (pos + 1) % visible.Count
            : (pos - 1 + visible.Count) % visible.Count;

        FocusStatusBarRegion(visible[nextPos]);
    }

    /// <summary>
    /// The sender-address region hides itself when the update ends — quite possibly while someone is on it reading
    /// the count. Focus would be left on nothing, so it moves to the region before it, as Left would have taken it.
    /// Only for someone who was on the region; see <see cref="StatusBarFocusPolicy"/>. Hidden to the tray, only the
    /// window's remembered focus is moved, so restoring it does not land on the gone region.
    /// </summary>
    private static readonly DependencyPropertyDescriptor SenderAddressRegionVisibility =
        DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(StatusBarItem));

    private void SenderAddressStatusItem_VisibilityChanged(object? sender, EventArgs e)
    {
        if (!StatusBarFocusPolicy.ShouldMoveFocusOffHiddenRegion(
                nowVisible: SenderAddressStatusItem.Visibility == Visibility.Visible,
                hasKeyboardFocus: SenderAddressStatusTextBox.IsKeyboardFocused,
                hasLogicalFocus: ReferenceEquals(FocusManager.GetFocusedElement(this), SenderAddressStatusTextBox)))
            return;
        IInputElement target = OfflineStatusItem.Visibility == Visibility.Visible ? OfflineStatusTextBox : RulesStatusButton;
        // Logical focus set explicitly: with another application in front, Focus() leaves the window remembering
        // the hidden region, since it only fills in a remembered focus when there is none.
        FocusManager.SetFocusedElement(this, target);
        target.Focus();
    }

    /// <summary>
    /// Handles Left/Right arrow navigation within the status bar.
    /// Tab and Escape are allowed to bubble so they exit the status bar normally.
    /// </summary>
    private void StatusBar_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Right)
        {
            NavigateStatusBar(forward: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Left)
        {
            NavigateStatusBar(forward: false);
            e.Handled = true;
        }
        // Tab, Shift+Tab, Escape, F6, Shift+F6 all bubble to OnWindowKeyDown naturally.
    }

    // ── F6 pane-cycling helpers ──────────────────────────────────────────────

    private void ToggleCustomAnnouncements()
    {
        var cfg = _configService.Load();
        cfg.CustomAnnouncements = !cfg.CustomAnnouncements;
        _configService.Save(cfg);
        var msg = cfg.CustomAnnouncements ? "Custom announcements on." : "Custom announcements off.";
        AccessibilityHelper.Announce(this, msg, interrupt: true, category: AnnouncementCategory.Result, force: true);
    }

    private void ToggleMuteSounds()
    {
        var cfg = _configService.Load();
        cfg.MuteSounds = !cfg.MuteSounds;
        _configService.Save(cfg);
        _vm.MuteSounds = cfg.MuteSounds;
        var msg = cfg.MuteSounds ? "Sounds muted." : "Sounds on.";
        AccessibilityHelper.Announce(this, msg, interrupt: true, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// Flips the sticky "read as plain text" preference (issue #34): persists it, updates the VM
    /// (for the View-menu check state), re-renders the open message in place without moving focus,
    /// and announces the new state. Works in reading-pane and tab modes (both use this window's
    /// WebView2); the standalone MessageWindow has its own equivalent command.
    /// </summary>
    private void TogglePlainTextView()
    {
        var cfg = _configService.Load();
        cfg.ReadAsPlainText = !cfg.ReadAsPlainText;
        _configService.Save(cfg);
        _vm.ReadAsPlainText = cfg.ReadAsPlainText;
        _ = RerenderReadingPaneAsync();
        var msg = cfg.ReadAsPlainText ? "Plain text view on." : "Plain text view off.";
        AccessibilityHelper.Announce(this, msg, interrupt: true, category: AnnouncementCategory.Result);
    }

    private void ShowTutorial()
    {
        if (_tutorialVm?.IsActive == true) return;

        _tutorialVm = new TutorialViewModel();
        _tutorialVm.TutorialCompleted += OnTutorialCompleted;
        _tutorialVm.TutorialCancelled += OnTutorialCancelled;
        TutorialOverlayControl.SetViewModel(_tutorialVm);
        _tutorialVm.Start();
    }

    private void OnTutorialCompleted()
    {
        CleanupTutorial();
        var cfg = _configService.Load();
        cfg.TutorialCompleted = true;
        _configService.Save(cfg);
        AccessibilityHelper.Announce(this, "Tutorial complete. You can replay it anytime from the Help menu.",
            interrupt: true, category: AnnouncementCategory.Result);
    }

    private void OnTutorialCancelled()
    {
        CleanupTutorial();
        AccessibilityHelper.Announce(this, "Tutorial cancelled.",
            interrupt: true, category: AnnouncementCategory.Result);
    }

    private void CleanupTutorial()
    {
        if (_tutorialVm != null)
        {
            _tutorialVm.TutorialCompleted -= OnTutorialCompleted;
            _tutorialVm.TutorialCancelled -= OnTutorialCancelled;
        }
        _tutorialVm = null;
    }

    private void MenuKeyboardTutorial_Click(object sender, RoutedEventArgs e)
    {
        ShowTutorial();
    }

    private void ShowAboutDialog()
    {
        var dlg = new AboutDialog { Owner = this };
        SafeModal.ShowDialog(dlg);
    }

    // Modeless — see the class doc comment on ReportBugWindow for why (editable text
    // fields opened over this window's live WebView2 reading pane).
    private void ShowReportBugWindow()
    {
        if (_bugReportService == null) return;

        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var context = _vm.CaptureBugReportContext();
        var window = new ReportBugWindow(_bugReportService, context) { Owner = this };
        window.Closed += (_, _) => previousFocus?.Focus();
        window.Show();
    }

    private void MenuReportBug_Click(object sender, RoutedEventArgs e)
    {
        ShowReportBugWindow();
    }

    // Modeless for the same reason as the bug report window: it is opened over this window's live
    // WebView2 reading pane, and a modal nested message loop there can deadlock the UI thread.
    private void ShowConnectionDiagnosticsWindow()
    {
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var window = new ConnectionDiagnosticsWindow(
            _truthProbe,
            () => _vm.Accounts.ToList()) { Owner = this };
        window.SetFocusRestoreTarget(previousFocus);
        window.Show();
    }

    // Modeless for the same reason as Connection Diagnostics, and one at a time.
    private void ShowSoundTutorial()
    {
        if (_soundTutorialWindow is not null)
        {
            _soundTutorialWindow.Activate();
            return;
        }
        if (_vm.Sounds is not { } sounds) return;

        var previousFocus = Keyboard.FocusedElement;
        var window = new SoundTutorialWindow(new SoundTutorialViewModel(_configService, sounds)) { Owner = this };
        window.Closed += (_, _) =>
        {
            _soundTutorialWindow = null;
            previousFocus?.Focus();
        };
        _soundTutorialWindow = window;
        window.Show();
    }

    // Once the menu has closed and given focus back, so that's the place the window returns to on
    // closing, rather than a menu item that has gone.
    private void MenuSoundTutorial_Click(object sender, RoutedEventArgs e) =>
        DeferWindowOpen("sound tutorial", ShowSoundTutorial, System.Windows.Threading.DispatcherPriority.Background);

    private void MenuConnectionDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        ShowConnectionDiagnosticsWindow();
    }

    // #607: the org admin-consent window. Modeless for the same reason as the two above — it hosts a live
    // WebView2 (the Microsoft consent page) opened over this window's live reading-pane WebView2, where a
    // modal nested message loop can deadlock the UI thread. Focus returns to wherever it was on close.
    private void ShowAdminConsentWindow()
    {
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var window = new AdminConsentWindow { Owner = this };
        window.Closed += (_, _) => previousFocus?.Focus();
        window.Show();
    }

    private void MenuAdminConsent_Click(object sender, RoutedEventArgs e)
    {
        ShowAdminConsentWindow();
    }

    private void MenuAbout_Click(object sender, RoutedEventArgs e)
    {
        ShowAboutDialog();
    }

    /// <summary>
    /// Formats a key + modifiers combination into a human-readable string
    /// like "Ctrl+Shift+P" or "F6".
    /// </summary>
    private static string FormatKeyGesture(Key key, ModifierKeys modifiers)
    {
        var parts = new System.Collections.Generic.List<string>();
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    /// <summary>Returns true for bare modifier keys that shouldn't trigger
    /// a "wrong key" announcement in the tutorial.</summary>
    private static bool IsModifierKey(Key key) => key switch
    {
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin
            or Key.System => true,
        _ => false
    };

    // Returns the index of the pane that currently holds keyboard focus:
    //   0 = Toolbar, 1 = Account list, 2 = Folder list,
    //   3 = Message list / Conversation tree, 4 = Reading pane (WebView2),
    //   5 = Status bar.
    // Falls back to 0 if no match.
    /// <summary>
    /// Whether the reading pane's message body holds focus.
    ///
    /// <para>
    /// <c>MessageBody.IsKeyboardFocusWithin</c> alone is not enough, and is false in exactly the
    /// state it is being asked about: it is derived from the focused element's ancestor chain, and
    /// while the document holds focus there is no WPF focused element at all — Win32 focus has
    /// moved into the WebView2's child HWND. So the tracked flag answers the common case and the
    /// property covers the moment focus is on the host element itself, before it reaches the
    /// document (issue #673, the same root confusion as #672).
    /// </para>
    ///
    /// <para>
    /// Paired with <c>IsMessageOpen</c> for the reason the context-menu guards are: the flag is
    /// cleared only by focus landing on another element, so a path that closes the pane without
    /// moving focus would leave it standing. A stale flag cannot outlive the open message.
    /// </para>
    /// </summary>
    private bool IsMessageBodyFocused =>
        MessageBody.IsKeyboardFocusWithin || (_messageBodyHasFocus && _vm.IsMessageOpen);

    private int GetFocusedPaneIndex()
    {
        if (MainToolbar.IsKeyboardFocusWithin)  return 0;
        if (AccountList.IsKeyboardFocusWithin)  return 1;
        if (FolderList.IsKeyboardFocusWithin)   return 2;
        if (SearchBox.IsKeyboardFocusWithin)    return 6;
        // The whole calendar pane is pane 3: its list or grid, details, search box, view radio group and buttons.
        if (MessageList.IsKeyboardFocusWithin || ConversationTree.IsKeyboardFocusWithin || SenderGroupTree.IsKeyboardFocusWithin || ToGroupTree.IsKeyboardFocusWithin || CalendarHasFocus) return 3;
        if (TabStrip.IsKeyboardFocusWithin)     return 7; // between message list and reading pane
        if (IsMessageBodyFocused)               return 4;
        if (MainStatusBar.IsKeyboardFocusWithin) return 5;
        return 0;
    }

    // Moves keyboard focus to the pane at the given index.
    private async Task FocusPaneAtAsync(int index)
    {
        switch (index)
        {
            case 0: ToolbarFirstButton.Focus(); break;
            case 1: ListRowFocus.FocusSelectedRow(AccountList); break;
            case 2: FolderList.Focus(); break;
            case 6: SearchBox.Focus(); break;
            case 3: FocusActiveMessagePanel(); break;
            case 7: FocusTabStrip(); break;
            case 4:
                if (_vm.IsMessageOpen && _webViewReady)
                {
                    await FocusMessageBodyAsync(_messageBodyRenderVersion, _vm.MessageDetail?.Subject);
                }
                else
                {
                    FocusStatusBar();
                }
                break;
            case 5: FocusStatusBar(); break;
        }
    }

    // Cycles keyboard focus forward (F6) or backward (Shift+F6) through the pane ring.
    // The tab strip (index 7) is included when visible, between message list and reading pane.
    // The reading pane (index 4) is included only when a message is open.
    // StatusBar (index 5) is always the last stop before wrapping back to Toolbar.
    private async Task CycleFocusAsync(bool forward)
    {
        // Build the ordered list of active pane indices.
        var panes = new System.Collections.Generic.List<int> { 0, 1, 2 };
        if (_vm.IsSearchActive) panes.Add(6); // search box between folder tree and message list
        if (_vm.IsMessageListAreaVisible) panes.Add(3); // skipped when a message tab fills the pane
        if (_vm.ShowTabStrip) panes.Add(7);   // tab strip between message list and reading pane
        if (_vm.IsMessageOpen && _webViewReady) panes.Add(4);
        panes.Add(5); // StatusBar always included

        int current    = GetFocusedPaneIndex();
        int currentPos = panes.IndexOf(current);
        if (currentPos < 0) currentPos = 0;
        int nextPos = forward
            ? (currentPos + 1) % panes.Count
            : (currentPos - 1 + panes.Count) % panes.Count;
        await FocusPaneAtAsync(panes[nextPos]);
    }

    // Focuses the first (or currently selected) TreeViewItem in the conversation tree.
    // WPF TreeView manages its own focus state natively; we just call Focus() on the
    // control and let it route to the last-focused item (or the first if none).
    private void FocusConversationTreeFirstItem()
        => _convTreeController?.FocusFirstItem();

    // Focuses the selected TreeViewItem; falls back to the first item if nothing is selected.
    // fallbackIdx: index to use when tree.SelectedItem is null at dispatch time
    // (e.g. after DataBind cleared the selection during a background rebuild).
    // Pass -1 (default for direct calls) to use item 0; pass the old selected index
    // from PropChanged handlers to preserve position across background sync rebuilds.
    // takeFocus: false restores only the selection, for a rebuild while the user is in another pane
    // (#719). Selecting a TreeViewItem moves focus only when its tree already has it.
    private void FocusTreeSelectedOrFirst(TreeView tree, int fallbackIdx = -1, bool takeFocus = true)
    {
        var name = tree == ConversationTree ? "ConvTree" : "SenderTree";
        // Defer ALL logic to Input priority so WPF's DataBind pass (which runs at
        // higher priority) has already updated ItemsSource and recycled old containers
        // before we try to locate a TreeViewItem.  Capturing tvi synchronously here
        // and focusing it in the dispatch results in a stale/detached container when
        // the items source just changed, causing Focus() to silently fail.
        Dispatcher.InvokeAsync(() =>
        {
            if (tree.Items.Count == 0)
            {
                LogService.Debug($"[FOCUS] FocusTreeSelectedOrFirst({name}) empty — tree.Focus() takeFocus={takeFocus}");
                if (takeFocus) tree.Focus();
                return;
            }
            // Prefer the live selected item; fall back to the captured index position
            // (best match after a rebuild), then absolute first.
            object? item;
            string  source;
            if (tree.SelectedItem != null)
            {
                item   = tree.SelectedItem;
                source = "selected";
            }
            else if (fallbackIdx >= 0 && fallbackIdx < tree.Items.Count)
            {
                item   = tree.Items[fallbackIdx];
                source = $"fallback[{fallbackIdx}]";
            }
            else
            {
                item   = tree.Items[0];
                source = "fallback[0]";
            }
            if (tree.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem tvi)
            {
                LogService.Debug($"[FOCUS] FocusTreeSelectedOrFirst({name}) {source} containerFound=true — tvi.Focus() takeFocus={takeFocus}");
                tvi.IsSelected = true;
                if (takeFocus) tvi.Focus();
                return;
            }
            LogService.Debug($"[FOCUS] FocusTreeSelectedOrFirst({name}) {source} containerFound=false — tree.Focus() takeFocus={takeFocus}");
            if (takeFocus) tree.Focus();
        }, DispatcherPriority.Input);
    }

    // Returns a compact string describing where keyboard focus currently is.
    private string FocusInfo()
    {
        if (ConversationTree.IsKeyboardFocusWithin)  return $"focus=ConvTree/{Keyboard.FocusedElement?.GetType().Name}";
        if (SenderGroupTree.IsKeyboardFocusWithin)   return $"focus=SenderTree/{Keyboard.FocusedElement?.GetType().Name}";
        if (ToGroupTree.IsKeyboardFocusWithin)        return $"focus=ToTree/{Keyboard.FocusedElement?.GetType().Name}";
        if (MessageList.IsKeyboardFocusWithin)        return $"focus=MsgList/{Keyboard.FocusedElement?.GetType().Name}";
        if (MessageBody.IsKeyboardFocusWithin)        return "focus=MsgBody";
        if (FolderList.IsKeyboardFocusWithin)         return "focus=FolderList";
        if (AccountList.IsKeyboardFocusWithin)        return "focus=AccountList";
        if (MainToolbar.IsKeyboardFocusWithin)        return "focus=Toolbar";
        return $"focus=other/{Keyboard.FocusedElement?.GetType().Name ?? "null"}";
    }

    // ── Conversation tree event handlers ────────────────────────────────────────

    private void ConversationTree_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        => _convTreeController?.OnGotKeyboardFocus(sender, e);

    private void ConversationTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        => _convTreeController?.OnSelectedItemChanged(sender, e);

    // Keyboard actions in the conversation tree.
    private async void ConversationTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        LogService.Debug($"[FOCUS] ConvTree KeyDown key={e.Key} mod={Keyboard.Modifiers} {FocusInfo()} items={ConversationTree.Items.Count} selected={ConversationTree.SelectedItem?.GetType().Name ?? "null"}");
        CueListEdge(e, () => ListEdgePosition.InTree(ConversationTree, GetVisibleConversationItems(_vm.Conversations).ToList(), Keyboard.FocusedElement));
        if (TryMoveTreeToEdge(ConversationTree, e, () => GetVisibleConversationItems(_vm.Conversations).ToList())) return;
        if (TryShiftTabToFolderTree(e)) return;

        if (e.Key == Key.Oem2 && Keyboard.Modifiers == ModifierKeys.None)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }

        if (TryGetTypeAheadKeyText(e, out var searchText) &&
            TryPeekTypeAheadPrefix(searchText, ConversationTree, out var peeked) &&
            TrySelectTreeMatch(
                ConversationTree,
                ConversationTree.SelectedItem,
                GetVisibleConversationItems(_vm.Conversations).ToList(),
                peeked))
        {
            CommitTypeAheadPrefix(peeked, ConversationTree);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (ConversationTree.SelectedItem is MailMessageSummary msg)
            {
                e.Handled = true;
                await OpenMessageFromListAsync(msg);
            }
            else if (ConversationTree.SelectedItem is ConversationGroup group)
            {
                e.Handled = true;
                if (group.Messages.Count == 1)
                {
                    var singleMsg = group.Messages[0];
                    _vm.SelectedMessage = singleMsg;
                    await OpenMessageFromListAsync(singleMsg);
                }
                else
                {
                    // Toggle expand/collapse on the selected conversation node.
                    if (ConversationTree.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem tvi)
                        tvi.IsExpanded = !tvi.IsExpanded;
                }
            }
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            if (ConversationTree.SelectedItem is MailMessageSummary toDelete)
            {
                var parentGroup = _vm.Conversations.FirstOrDefault(g => g.Messages.Contains(toDelete));
                var groupIdx    = parentGroup != null ? _vm.Conversations.IndexOf(parentGroup) : 0;
                // Where focus lands is registered only once the delete is going ahead: a No to the
                // Delete-from-Trash question (#1282) must leave no landing to fire on a later rebuild.
                await _vm.DeleteMessagesAsync([toDelete], beforeRemoval: () =>
                {
                    if (parentGroup != null && parentGroup.Messages.Count > 1)
                    {
                        int msgIdx = 0;
                        for (int i = 0; i < parentGroup.Messages.Count; i++)
                            if (parentGroup.Messages[i] == toDelete) { msgIdx = i; break; }
                        LandOnConversationMessageAfterRebuild(parentGroup.NormalizedSubject, msgIdx, groupIdx);
                    }
                    else
                        LandOnConversationAfterRebuild(groupIdx);
                });
            }
            else if (ConversationTree.SelectedItem is ConversationGroup group)
            {
                var targetIdx = _vm.Conversations.IndexOf(group);
                // Registered before the rebuild fires, and only once the delete is going ahead (#1282).
                await _vm.DeleteMessagesAsync(group.Messages, beforeRemoval: () => LandOnConversationAfterRebuild(targetIdx));
            }
        }
        else if (IsArchiveGesture(e))
        {
            // Archive (issue #318), mirroring the Delete branch: a message node archives that message;
            // a conversation node archives the whole conversation. Focus lands via LandOn* after the
            // rebuild, exactly as Delete does.
            e.Handled = true;
            if (ConversationTree.SelectedItem is MailMessageSummary toArchive)
            {
                var parentGroup = _vm.Conversations.FirstOrDefault(g => g.Messages.Contains(toArchive));
                var groupIdx    = parentGroup != null ? _vm.Conversations.IndexOf(parentGroup) : 0;
                _vm.SelectedMessage = toArchive;
                if (parentGroup != null && parentGroup.Messages.Count > 1)
                {
                    int msgIdx = 0;
                    for (int i = 0; i < parentGroup.Messages.Count; i++)
                        if (parentGroup.Messages[i] == toArchive) { msgIdx = i; break; }
                    LandOnConversationMessageAfterRebuild(parentGroup.NormalizedSubject, msgIdx, groupIdx);
                }
                else
                    LandOnConversationAfterRebuild(groupIdx);
                await _vm.ArchiveMessageCommand.ExecuteAsync(null);
            }
            else if (ConversationTree.SelectedItem is ConversationGroup group)
            {
                var targetIdx = _vm.Conversations.IndexOf(group);
                LandOnConversationAfterRebuild(targetIdx);   // register before the rebuild fires
                await _vm.ArchiveMessagesAsync(group.Messages);
            }
        }
    }

    // Click handler for the 16px transparent flag hit area in all message row DataTemplates.
    // Tag is set to the MailMessageSummary, ConversationGroup, or SenderGroup in the template.
    private async void FlagHitArea_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        e.Handled = true;
        if (fe.Tag is MailMessageSummary msg)
            await _vm.ToggleSingleFlagAsync(msg);
        else if (fe.Tag is ConversationGroup cg)
            await _vm.ToggleGroupFlagAsync(cg.Messages);
        else if (fe.Tag is SenderGroup sg)
            await _vm.ToggleGroupFlagAsync(sg.Messages);
    }

    // After an async conversation rebuild, selects and focuses the conversation
    // at the given index (clamped to the new list size).
    private void LandOnConversationAfterRebuild(int targetIdx, bool takeFocus = true)
    {
        LogService.Debug($"[FOCUS] LandOnConv: registered listener targetIdx={targetIdx} {FocusInfo()}");
        var registeredAt = Environment.TickCount64;
        void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(_vm.Conversations)) return;
            _vm.PropertyChanged -= OnPropertyChanged;
            _landingsPending--;
            if (IsStaleLanding(registeredAt)) return;
            LogService.Debug($"[FOCUS] LandOnConv: listener fired count={_vm.Conversations.Count} targetIdx={targetIdx} {FocusInfo()}");
            Dispatcher.InvokeAsync(() =>
            {
                if (_vm.Conversations.Count == 0)
                {
                    LogService.Debug("[FOCUS] LandOnConv: dispatch skipped — Conversations empty");
                    return;
                }
                var idx = Math.Max(0, Math.Min(targetIdx, _vm.Conversations.Count - 1));
                var conv = _vm.Conversations[idx];
                if (ConversationTree.ItemContainerGenerator.ContainerFromItem(conv) is TreeViewItem tvi)
                {
                    LogService.Debug($"[FOCUS] LandOnConv: tvi.Focus() idx={idx} {FocusInfo()}");
                    tvi.IsSelected = true;
                    if (takeFocus) tvi.Focus();
                }
                else
                {
                    LogService.Debug($"[FOCUS] LandOnConv: container not realized idx={idx} — retry at Background");
                    // Container not yet realized — retry at a lower priority.
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (ConversationTree.ItemContainerGenerator.ContainerFromItem(conv) is TreeViewItem tvi2)
                        {
                            LogService.Debug($"[FOCUS] LandOnConv: retry tvi.Focus() idx={idx}");
                            tvi2.IsSelected = true;
                            if (takeFocus) tvi2.Focus();
                        }
                        else
                        {
                            LogService.Debug($"[FOCUS] LandOnConv: retry also failed idx={idx} — giving up");
                        }
                    }, DispatcherPriority.Background);
                }
            }, DispatcherPriority.Input);
        }
        _landingsPending++;
        _vm.PropertyChanged += OnPropertyChanged;
    }

    // ── SenderGroup tree focus helpers ───────────────────────────────────────

    private void FocusSenderGroupTreeFirstItem()
        => _senderTreeController?.FocusFirstItem();

    private void FocusToGroupTreeFirstItem()
        => _toTreeController?.FocusFirstItem();

    // After an async sender-group rebuild, selects and focuses the sender group
    // at the given index (clamped to the new list size).
    private void LandOnSenderGroupAfterRebuild(int targetGroupIdx, bool takeFocus = true)
    {
        LogService.Debug($"[FOCUS] LandOnSender: registered listener targetIdx={targetGroupIdx} {FocusInfo()}");
        var registeredAt = Environment.TickCount64;
        void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(_vm.SenderGroups)) return;
            _vm.PropertyChanged -= OnPropertyChanged;
            _landingsPending--;
            if (IsStaleLanding(registeredAt)) return;
            LogService.Debug($"[FOCUS] LandOnSender: listener fired count={_vm.SenderGroups.Count} targetIdx={targetGroupIdx} {FocusInfo()}");
            Dispatcher.InvokeAsync(() =>
            {
                if (_vm.SenderGroups.Count == 0)
                {
                    LogService.Debug("[FOCUS] LandOnSender: dispatch skipped — SenderGroups empty");
                    return;
                }
                var idx   = Math.Max(0, Math.Min(targetGroupIdx, _vm.SenderGroups.Count - 1));
                var group = _vm.SenderGroups[idx];
                if (SenderGroupTree.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem tvi)
                {
                    LogService.Debug($"[FOCUS] LandOnSender: tvi.Focus() idx={idx} {FocusInfo()}");
                    tvi.IsSelected = true;
                    if (takeFocus) tvi.Focus();
                }
                else
                {
                    LogService.Debug($"[FOCUS] LandOnSender: container not realized idx={idx} — retry at Background");
                    // Container not yet realized — retry at a lower priority.
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (SenderGroupTree.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem tvi2)
                        {
                            LogService.Debug($"[FOCUS] LandOnSender: retry tvi.Focus() idx={idx}");
                            tvi2.IsSelected = true;
                            if (takeFocus) tvi2.Focus();
                        }
                        else
                        {
                            LogService.Debug($"[FOCUS] LandOnSender: retry also failed idx={idx} — giving up");
                        }
                    }, DispatcherPriority.Background);
                }
            }, DispatcherPriority.Input);
        }
        _landingsPending++;
        _vm.PropertyChanged += OnPropertyChanged;
    }

    // After an async to-group rebuild, selects and focuses the recipient group
    // at the given index (clamped to the new list size).
    private void LandOnToGroupAfterRebuild(int targetGroupIdx, bool takeFocus = true)
    {
        LogService.Debug($"[FOCUS] LandOnToGroup: registered listener targetIdx={targetGroupIdx} {FocusInfo()}");
        var registeredAt = Environment.TickCount64;
        void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(_vm.ToGroups)) return;
            _vm.PropertyChanged -= OnPropertyChanged;
            _landingsPending--;
            if (IsStaleLanding(registeredAt)) return;
            LogService.Debug($"[FOCUS] LandOnToGroup: listener fired count={_vm.ToGroups.Count} targetIdx={targetGroupIdx} {FocusInfo()}");
            Dispatcher.InvokeAsync(() =>
            {
                if (_vm.ToGroups.Count == 0)
                {
                    LogService.Debug("[FOCUS] LandOnToGroup: dispatch skipped — ToGroups empty");
                    return;
                }
                var idx   = Math.Max(0, Math.Min(targetGroupIdx, _vm.ToGroups.Count - 1));
                var group = _vm.ToGroups[idx];
                if (ToGroupTree.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem tvi)
                {
                    LogService.Debug($"[FOCUS] LandOnToGroup: tvi.Focus() idx={idx} {FocusInfo()}");
                    tvi.IsSelected = true;
                    if (takeFocus) tvi.Focus();
                }
                else
                {
                    LogService.Debug($"[FOCUS] LandOnToGroup: container not realized idx={idx} — retry at Background");
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (ToGroupTree.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem tvi2)
                        {
                            LogService.Debug($"[FOCUS] LandOnToGroup: retry tvi.Focus() idx={idx}");
                            tvi2.IsSelected = true;
                            if (takeFocus) tvi2.Focus();
                        }
                        else
                        {
                            LogService.Debug($"[FOCUS] LandOnToGroup: retry also failed idx={idx} — giving up");
                        }
                    }, DispatcherPriority.Background);
                }
            }, DispatcherPriority.Input);
        }
        _landingsPending++;
        _vm.PropertyChanged += OnPropertyChanged;
    }

    // ── Group-boundary navigation (< / >) ────────────────────────────────────

    /// <summary>Returns true when the active view mode uses grouped trees.</summary>
    private bool IsGroupedViewActive() =>
        _vm.IsConversationsView || _vm.IsFromView || _vm.IsToView;

    private void JumpToFirstMessageInGroup() => JumpToGroupBoundary(first: true);
    private void JumpToLastMessageInGroup()  => JumpToGroupBoundary(first: false);

    /// <summary>
    /// Jumps to the first (newest, <paramref name="first"/>=true) or last (oldest,
    /// <paramref name="first"/>=false) message in whichever group the current selection
    /// belongs to.  Works whether a group header or a child message is selected, and
    /// expands a collapsed group automatically.
    /// </summary>
    private void JumpToGroupBoundary(bool first)
    {
        if (_vm.IsConversationsView)
        {
            var group = ConversationTree.SelectedItem switch
            {
                ConversationGroup g    => g,
                MailMessageSummary msg => _vm.Conversations.FirstOrDefault(g => g.Messages.Contains(msg)),
                _                      => null
            };
            if (group?.Messages.Count > 0)
                FocusConversationMessage(group, first ? 0 : group.Messages.Count - 1);
        }
        else if (_vm.IsFromView)
        {
            var group = SenderGroupTree.SelectedItem switch
            {
                SenderGroup g          => g,
                MailMessageSummary msg => _vm.SenderGroups.FirstOrDefault(g => g.Messages.Contains(msg)),
                _                      => null
            };
            if (group?.Messages.Count > 0)
                FocusSenderGroupMessage(group, first ? 0 : group.Messages.Count - 1);
        }
        else if (_vm.IsToView)
        {
            var group = ToGroupTree.SelectedItem switch
            {
                SenderGroup g          => g,
                MailMessageSummary msg => _vm.ToGroups.FirstOrDefault(g => g.Messages.Contains(msg)),
                _                      => null
            };
            if (group?.Messages.Count > 0)
                FocusToGroupMessage(group, first ? 0 : group.Messages.Count - 1);
        }
    }

    // ── Next / previous unread message (Alt+Down / Alt+Up) ──────────────────

    private void GoToNextUnread()     => GoToUnread(forward: true);
    private void GoToPreviousUnread() => GoToUnread(forward: false);

    /// <summary>
    /// Moves the selection to the nearest unread message below (<paramref name="forward"/>) or
    /// above the current one, and puts focus on it. In the grouped views the search runs over
    /// every message the tree holds, collapsed groups included, and the group it lands in is
    /// expanded — the same thing <see cref="JumpToGroupBoundary"/> does (issue #617).
    /// <para>The search does not wrap. Running out of unread mail is announced, because nothing
    /// moving is the one outcome the platform does not report on its own.</para>
    /// </summary>
    private void GoToUnread(bool forward)
    {
        // Both guards are reachable only from the palette, which runs a command without consulting
        // IsAvailable. Neither is silent: a command that declines to act has to say so, for the same
        // reason running out of unread mail does.
        //
        // Tab mode is IsMessageListAreaVisible, not MessageList.IsVisible: an active message tab
        // hides the list by collapsing its grid row to zero height, which leaves Visibility — and so
        // IsVisible — untouched. Focusing a row in a zero-height list strands the user on something
        // they cannot see or scroll to.
        // Neither says "no unread messages": no search has run, and there may be plenty.
        if (_vm.IsCalendarView)
        {
            AccessibilityHelper.Announce(this, "Cannot move to an unread message while the calendar is open.",
                category: AnnouncementCategory.Result);
            return;
        }
        if (!_vm.IsMessageListAreaVisible)
        {
            AccessibilityHelper.Announce(this, "Cannot move to an unread message while the message list is hidden.",
                category: AnnouncementCategory.Result);
            return;
        }

        if (_vm.IsConversationsView)
            GoToUnreadInGroupTree(ConversationTree, _vm.Conversations, g => g.Messages, (g, i) => FocusConversationMessage(g, i), forward);
        else if (_vm.IsFromView)
            GoToUnreadInGroupTree(SenderGroupTree, _vm.SenderGroups, g => g.Messages, (g, i) => FocusSenderGroupMessage(g, i), forward);
        else if (_vm.IsToView)
            GoToUnreadInGroupTree(ToGroupTree, _vm.ToGroups, g => g.Messages, (g, i) => FocusToGroupMessage(g, i), forward);
        else
            GoToUnreadInMessageList(forward);
    }

    private void GoToUnreadInMessageList(bool forward)
    {
        var messages = _vm.Messages;

        // The focused row, not SelectedIndex: SelectedIndex is the FIRST item added to an Extended
        // selection, not the topmost one, and ExtendMessageSelection builds Shift+Up selections by
        // adding rows downward-to-upward. Searching out from SelectedIndex after Shift+Up therefore
        // started below the caret, and Alt+Up could land on a message below where the user was.
        // Same resolution order ExtendMessageSelection uses, for the same reason.
        var focusedIndex = Keyboard.FocusedElement is ListViewItem focusedRow
            ? MessageList.ItemContainerGenerator.IndexFromContainer(focusedRow)
            : -1;
        if (focusedIndex < 0) focusedIndex = MessageList.SelectedIndex;

        // Still -1 when nothing is selected at all: the search then covers the whole list from
        // whichever end it is travelling away from.
        var from = focusedIndex >= 0
            ? focusedIndex
            : UnreadNavigator.SearchOriginForNoSelection(messages.Count, forward);

        var idx = UnreadNavigator.FindNextUnread(messages, from, forward);
        if (idx < 0) { AnnounceNoMoreUnread(forward); return; }

        // Assigning SelectedIndex replaces an Extended selection rather than adding to it, so the
        // message landed on is the only one selected — what arrowing onto it would have done.
        MessageList.SelectedIndex = idx;
        MessageList.ScrollIntoView(MessageList.Items[idx]);
        ListRowFocus.FocusRow(MessageList, idx);
    }

    private void GoToUnreadInGroupTree<TGroup>(
        TreeView tree,
        IReadOnlyList<TGroup> groups,
        Func<TGroup, IReadOnlyList<MailMessageSummary>> messagesOf,
        Func<TGroup, int, GroupedMessageFocus> focusMessage,
        bool forward) where TGroup : class
    {
        var flat = UnreadNavigator.Flatten(groups, messagesOf);

        int from;
        switch (tree.SelectedItem)
        {
            case MailMessageSummary msg when UnreadNavigator.IndexOfMessage(flat, msg) is var i and >= 0:
                from = i;
                break;
            case TGroup group when UnreadNavigator.IndexOfGroupStart(flat, group) is var start and >= 0:
                from = UnreadNavigator.SearchOriginForGroupHeader(start, forward);
                break;
            default:
                from = UnreadNavigator.SearchOriginForNoSelection(flat.Count, forward);
                break;
        }

        var idx = UnreadNavigator.FindNextUnread(flat, e => e.Message.IsUnread, from, forward);
        if (idx < 0) { AnnounceNoMoreUnread(forward); return; }

        // Only None is announced. Landing on the group header instead of the message is still a
        // focus move, and the platform reports that one itself.
        if (focusMessage(flat[idx].Group, flat[idx].MessageIndex) == GroupedMessageFocus.None)
            AccessibilityHelper.Announce(this, "Could not move to the unread message.",
                category: AnnouncementCategory.Result);
    }

    // "Below"/"above" rather than "newer"/"older": which of those a direction means depends on the
    // sort, but the direction on screen is the same whichever way the list is sorted.
    private void AnnounceNoMoreUnread(bool forward) =>
        AccessibilityHelper.Announce(this,
            forward ? "No unread messages below." : "No unread messages above.",
            category: AnnouncementCategory.Result);

    // ── Mark as Read, Mark as Unread ─────────────────────────────────────────

    private Task MarkReadCommand() =>
        _vm.MarkMessagesReadAsync(CurrentMessageTarget().ForMarkAsRead(_vm.LoadedMessages), SayWhereFocusIs);

    private Task MarkUnreadCommand() =>
        _vm.MarkMessagesUnreadAsync(CurrentMessageTarget().Messages, SayWhereFocusIs);

    /// <summary>
    /// Says a command's outcome once, in the message when focus is there (see <see cref="MessageBodyAnnouncer"/>).
    /// A command chosen from the menu bar or the palette, opened while reading, runs before focus is back in
    /// the message, so its outcome waits for that: both returns are queued at Input priority.
    /// </summary>
    private void SayWhereFocusIs(string text) => SayWhereFocusIs(text, AnnouncementCategory.Result);

    /// <summary>How a command says its outcome if the user is in the message, or was when they opened the menu or
    /// palette it was chosen from. Null, for the ordinary announcement, anywhere else.</summary>
    private Action<string, AnnouncementCategory>? ReportIfReading() =>
        IsMessageBodyFocused || _menuEnteredFromBody || _paletteRestoresFocus ? SayWhereFocusIs : null;

    private void SayWhereFocusIs(string text, AnnouncementCategory category)
    {
        // The same wait when the command has just closed the message focus was in: focus is about to go to the list.
        if (_menuEnteredFromBody || _paletteRestoresFocus || (_messageBodyHasFocus && !_vm.IsMessageOpen))
            Dispatcher.InvokeAsync(Say, DispatcherPriority.Background);
        else
            Say();

        void Say()
        {
            var core = IsMessageBodyFocused && _webViewReady ? MessageBody.CoreWebView2 : null;
            MessageBodyAnnouncer.SayAsync(
                    text,
                    AccessibilityHelper.WouldAnnounce(category),
                    core is null ? null : core.ExecuteScriptAsync,
                    said => AccessibilityHelper.Announce(this, said, interrupt: true, category: category))
                .LogFaults("say command outcome");
        }
    }

    // Focus itself, so not the status bar, which PlaceOf can count as the message.
    private bool IsReadingPaneFocused =>
        !IsInStatusBar(Keyboard.FocusedElement) &&
        PlaceOf(Keyboard.FocusedElement) is FocusPlace.MessageBody or FocusPlace.MessageFields;

    private void MenuMarkRead_Click(object sender, RoutedEventArgs e) => _registry.FindById("mail.markRead")?.Execute();

    private void MenuMarkUnread_Click(object sender, RoutedEventArgs e) => _registry.FindById("mail.markUnread")?.Execute();

    // ── Message-level focus helpers for grouped views ────────────────────────

    // All three delegate to TreeViewItemRealizer, which explains why realizing the container by
    // index is the only thing that works here and why the scroll-and-wait version this replaced
    // silently did nothing whenever the target group sat outside the viewport (#617).

    private GroupedMessageFocus FocusSenderGroupMessage(SenderGroup group, int msgIdx)
    {
        if (msgIdx < 0 || msgIdx >= group.Messages.Count) return GroupedMessageFocus.None;
        return TreeViewItemRealizer.FocusMessage(
            SenderGroupTree, _vm.SenderGroups.IndexOf(group), group, group.Messages[msgIdx], msgIdx);
    }

    private GroupedMessageFocus FocusToGroupMessage(SenderGroup group, int msgIdx)
    {
        if (msgIdx < 0 || msgIdx >= group.Messages.Count) return GroupedMessageFocus.None;
        return TreeViewItemRealizer.FocusMessage(
            ToGroupTree, _vm.ToGroups.IndexOf(group), group, group.Messages[msgIdx], msgIdx);
    }

    private GroupedMessageFocus FocusConversationMessage(ConversationGroup group, int msgIdx)
    {
        if (msgIdx < 0 || msgIdx >= group.Messages.Count) return GroupedMessageFocus.None;
        return TreeViewItemRealizer.FocusMessage(
            ConversationTree, _vm.Conversations.IndexOf(group), group, group.Messages[msgIdx], msgIdx);
    }

    private void LandOnSenderMessageAfterRebuild(string senderKey, int msgIdx, int fallbackGroupIdx)
    {
        var registeredAt = Environment.TickCount64;
        void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(_vm.SenderGroups)) return;
            _vm.PropertyChanged -= OnPropertyChanged;
            _landingsPending--;
            if (IsStaleLanding(registeredAt)) return;
            Dispatcher.InvokeAsync(() =>
            {
                var group = _vm.SenderGroups.FirstOrDefault(g =>
                    string.Equals(g.SenderKey, senderKey, StringComparison.OrdinalIgnoreCase));
                if (group != null && group.Messages.Count > 0)
                {
                    FocusSenderGroupMessage(group, Math.Min(msgIdx, group.Messages.Count - 1));
                }
                else
                {
                    if (_vm.SenderGroups.Count == 0) return;
                    var idx      = Math.Max(0, Math.Min(fallbackGroupIdx, _vm.SenderGroups.Count - 1));
                    var fallback = _vm.SenderGroups[idx];
                    if (SenderGroupTree.ItemContainerGenerator.ContainerFromItem(fallback) is TreeViewItem tvi)
                    { tvi.IsSelected = true; tvi.Focus(); }
                    else
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (SenderGroupTree.ItemContainerGenerator.ContainerFromItem(fallback) is TreeViewItem tvi2)
                            { tvi2.IsSelected = true; tvi2.Focus(); }
                        }, DispatcherPriority.Background);
                }
            }, DispatcherPriority.Input);
        }
        _landingsPending++;
        _vm.PropertyChanged += OnPropertyChanged;
    }

    private void LandOnToMessageAfterRebuild(string senderKey, int msgIdx, int fallbackGroupIdx)
    {
        var registeredAt = Environment.TickCount64;
        void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(_vm.ToGroups)) return;
            _vm.PropertyChanged -= OnPropertyChanged;
            _landingsPending--;
            if (IsStaleLanding(registeredAt)) return;
            Dispatcher.InvokeAsync(() =>
            {
                var group = _vm.ToGroups.FirstOrDefault(g =>
                    string.Equals(g.SenderKey, senderKey, StringComparison.OrdinalIgnoreCase));
                if (group != null && group.Messages.Count > 0)
                {
                    FocusToGroupMessage(group, Math.Min(msgIdx, group.Messages.Count - 1));
                }
                else
                {
                    if (_vm.ToGroups.Count == 0) return;
                    var idx      = Math.Max(0, Math.Min(fallbackGroupIdx, _vm.ToGroups.Count - 1));
                    var fallback = _vm.ToGroups[idx];
                    if (ToGroupTree.ItemContainerGenerator.ContainerFromItem(fallback) is TreeViewItem tvi)
                    { tvi.IsSelected = true; tvi.Focus(); }
                    else
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (ToGroupTree.ItemContainerGenerator.ContainerFromItem(fallback) is TreeViewItem tvi2)
                            { tvi2.IsSelected = true; tvi2.Focus(); }
                        }, DispatcherPriority.Background);
                }
            }, DispatcherPriority.Input);
        }
        _landingsPending++;
        _vm.PropertyChanged += OnPropertyChanged;
    }

    private void LandOnConversationMessageAfterRebuild(string normalizedSubject, int msgIdx, int fallbackGroupIdx)
    {
        var registeredAt = Environment.TickCount64;
        void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(_vm.Conversations)) return;
            _vm.PropertyChanged -= OnPropertyChanged;
            _landingsPending--;
            if (IsStaleLanding(registeredAt)) return;
            Dispatcher.InvokeAsync(() =>
            {
                var group = _vm.Conversations.FirstOrDefault(g =>
                    string.Equals(g.NormalizedSubject, normalizedSubject, StringComparison.OrdinalIgnoreCase));
                if (group != null && group.Messages.Count > 0)
                {
                    FocusConversationMessage(group, Math.Min(msgIdx, group.Messages.Count - 1));
                }
                else
                {
                    if (_vm.Conversations.Count == 0) return;
                    var idx      = Math.Max(0, Math.Min(fallbackGroupIdx, _vm.Conversations.Count - 1));
                    var fallback = _vm.Conversations[idx];
                    if (ConversationTree.ItemContainerGenerator.ContainerFromItem(fallback) is TreeViewItem tvi)
                    { tvi.IsSelected = true; tvi.Focus(); }
                    else
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (ConversationTree.ItemContainerGenerator.ContainerFromItem(fallback) is TreeViewItem tvi2)
                            { tvi2.IsSelected = true; tvi2.Focus(); }
                        }, DispatcherPriority.Background);
                }
            }, DispatcherPriority.Input);
        }
        _landingsPending++;
        _vm.PropertyChanged += OnPropertyChanged;
    }

    // ── SenderGroup tree event handlers ─────────────────────────────────────

    private void SenderGroupTree_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        => _senderTreeController?.OnGotKeyboardFocus(sender, e);

    private void SenderGroupTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        => _senderTreeController?.OnSelectedItemChanged(sender, e);

    private async void SenderGroupTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        LogService.Debug($"[FOCUS] SenderTree KeyDown key={e.Key} mod={Keyboard.Modifiers} {FocusInfo()} items={SenderGroupTree.Items.Count} selected={SenderGroupTree.SelectedItem?.GetType().Name ?? "null"}");
        CueListEdge(e, () => ListEdgePosition.InTree(SenderGroupTree, GetVisibleSenderItems(_vm.SenderGroups).ToList(), Keyboard.FocusedElement));
        if (TryMoveTreeToEdge(SenderGroupTree, e, () => GetVisibleSenderItems(_vm.SenderGroups).ToList())) return;
        if (TryShiftTabToFolderTree(e)) return;

        if (e.Key == Key.Oem2 && Keyboard.Modifiers == ModifierKeys.None)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }

        if (TryGetTypeAheadKeyText(e, out var searchText) &&
            TryPeekTypeAheadPrefix(searchText, SenderGroupTree, out var peeked) &&
            TrySelectTreeMatch(
                SenderGroupTree,
                SenderGroupTree.SelectedItem,
                GetVisibleSenderItems(_vm.SenderGroups).ToList(),
                peeked))
        {
            CommitTypeAheadPrefix(peeked, SenderGroupTree);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (SenderGroupTree.SelectedItem is MailMessageSummary msg)
            {
                e.Handled = true;
                await OpenMessageFromListAsync(msg);
            }
            else if (SenderGroupTree.SelectedItem is SenderGroup group)
            {
                e.Handled = true;
                if (group.Messages.Count == 1)
                {
                    var singleMsg = group.Messages[0];
                    _vm.SelectedMessage = singleMsg;
                    await OpenMessageFromListAsync(singleMsg);
                }
                else
                {
                    if (SenderGroupTree.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem tvi)
                        tvi.IsExpanded = !tvi.IsExpanded;
                }
            }
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            if (SenderGroupTree.SelectedItem is MailMessageSummary toDelete)
            {
                var parentGroup = _vm.SenderGroups.FirstOrDefault(g => g.Messages.Contains(toDelete));
                var groupIdx    = parentGroup != null ? _vm.SenderGroups.IndexOf(parentGroup) : 0;
                // Landing registered only once the delete is going ahead (#1282), as in the conversations tree.
                await _vm.DeleteMessagesAsync([toDelete], beforeRemoval: () =>
                {
                    if (parentGroup != null && parentGroup.Messages.Count > 1)
                    {
                        int msgIdx = 0;
                        for (int i = 0; i < parentGroup.Messages.Count; i++)
                            if (parentGroup.Messages[i] == toDelete) { msgIdx = i; break; }
                        LandOnSenderMessageAfterRebuild(parentGroup.SenderKey, msgIdx, groupIdx);
                    }
                    else
                        LandOnSenderGroupAfterRebuild(groupIdx);
                });
            }
            else if (SenderGroupTree.SelectedItem is SenderGroup group && group.Messages.Count > 0)
            {
                var targetIdx = _vm.SenderGroups.IndexOf(group);
                // Registered before the rebuild fires, and only once the delete is going ahead (#1282).
                await _vm.DeleteMessagesAsync(group.Messages, beforeRemoval: () => LandOnSenderGroupAfterRebuild(targetIdx));
            }
        }
        else if (IsArchiveGesture(e))
        {
            // Archive (issue #318), mirroring the Delete branch above.
            e.Handled = true;
            if (SenderGroupTree.SelectedItem is MailMessageSummary toArchive)
            {
                var parentGroup = _vm.SenderGroups.FirstOrDefault(g => g.Messages.Contains(toArchive));
                var groupIdx    = parentGroup != null ? _vm.SenderGroups.IndexOf(parentGroup) : 0;
                _vm.SelectedMessage = toArchive;
                if (parentGroup != null && parentGroup.Messages.Count > 1)
                {
                    int msgIdx = 0;
                    for (int i = 0; i < parentGroup.Messages.Count; i++)
                        if (parentGroup.Messages[i] == toArchive) { msgIdx = i; break; }
                    LandOnSenderMessageAfterRebuild(parentGroup.SenderKey, msgIdx, groupIdx);
                }
                else
                    LandOnSenderGroupAfterRebuild(groupIdx);
                await _vm.ArchiveMessageCommand.ExecuteAsync(null);
            }
            else if (SenderGroupTree.SelectedItem is SenderGroup group)
            {
                var targetIdx = _vm.SenderGroups.IndexOf(group);
                LandOnSenderGroupAfterRebuild(targetIdx);   // register before the rebuild fires
                await _vm.ArchiveSenderGroupCommand.ExecuteAsync(group);
            }
        }
    }

    private void SenderGroupTree_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => _senderTreeController?.OnPreviewTextInput(sender, e);

    private void SenderGroupTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        => _senderTreeController?.OnPreviewMouseRightButtonDown(sender, e);

    // The tree also declares a ContextMenu in XAML. WPF decides whether there is a menu to open before
    // this instance handler runs, so with none set, the first Shift+F10 in a view found nothing and
    // the window answered with its system menu (#1233 acceptance). This handler only swaps in the right one.
    private void SenderGroupTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        switch (SenderGroupTree.SelectedItem)
        {
            case SenderGroup:
                SenderGroupTree.ContextMenu = (ContextMenu)FindResource("SenderGroupContextMenu");
                break;
            case MailMessageSummary:
                // Open MessageContextMenu at the tree level so PlacementTarget.DataContext
                // resolves to MainViewModel (not MailMessageSummary), giving commands
                // like ReplyCommand and DeleteMessageCommand access to the right bindings.
                SenderGroupTree.ContextMenu = (ContextMenu)FindResource("MessageContextMenu");
                break;
            default:
                e.Handled = true;
                break;
        }
    }

    // ── SenderGroup context menu handlers ────────────────────────────────────

    private async void SenderGroupContextMenu_MoveToFolder_Click(object sender, RoutedEventArgs e)
        => await MoveSenderGroupAsync(null);

    private async void SenderGroupContextMenu_CopyToFolder_Click(object sender, RoutedEventArgs e)
        => await CopySenderGroupAsync(null);

    private async Task MoveSenderGroupAsync(MailFolderModel? destination)
    {
        if (SenderGroupTree.SelectedItem is not SenderGroup group || group.Messages.Count == 0) return;

        var targetIdx = _vm.SenderGroups.IndexOf(group);
        if (await FileMessagesAsync(group.Messages, destination, copy: false, "Move to Folder"))
            LandOnSenderGroupAfterRebuild(targetIdx);
    }

    private async Task CopySenderGroupAsync(MailFolderModel? destination)
    {
        if (SenderGroupTree.SelectedItem is not SenderGroup group || group.Messages.Count == 0) return;
        await FileMessagesAsync(group.Messages, destination, copy: true, "Copy to Folder");
    }

    // ── ToGroup tree event handlers ──────────────────────────────────────────

    private void ToGroupTree_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        => _toTreeController?.OnGotKeyboardFocus(sender, e);

    private void ToGroupTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        => _toTreeController?.OnSelectedItemChanged(sender, e);

    private async void ToGroupTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        LogService.Debug($"[FOCUS] ToTree KeyDown key={e.Key} mod={Keyboard.Modifiers} {FocusInfo()} items={ToGroupTree.Items.Count} selected={ToGroupTree.SelectedItem?.GetType().Name ?? "null"}");
        CueListEdge(e, () => ListEdgePosition.InTree(ToGroupTree, GetVisibleSenderItems(_vm.ToGroups).ToList(), Keyboard.FocusedElement));
        if (TryMoveTreeToEdge(ToGroupTree, e, () => GetVisibleSenderItems(_vm.ToGroups).ToList())) return;
        if (TryShiftTabToFolderTree(e)) return;

        if (e.Key == Key.Oem2 && Keyboard.Modifiers == ModifierKeys.None)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }

        if (TryGetTypeAheadKeyText(e, out var searchText) &&
            TryPeekTypeAheadPrefix(searchText, ToGroupTree, out var peeked) &&
            TrySelectTreeMatch(
                ToGroupTree,
                ToGroupTree.SelectedItem,
                GetVisibleSenderItems(_vm.ToGroups).ToList(),
                peeked))
        {
            CommitTypeAheadPrefix(peeked, ToGroupTree);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (ToGroupTree.SelectedItem is MailMessageSummary msg)
            {
                e.Handled = true;
                await OpenMessageFromListAsync(msg);
            }
            else if (ToGroupTree.SelectedItem is SenderGroup group)
            {
                e.Handled = true;
                if (group.Messages.Count == 1)
                {
                    var singleMsg = group.Messages[0];
                    _vm.SelectedMessage = singleMsg;
                    await OpenMessageFromListAsync(singleMsg);
                }
                else
                {
                    if (ToGroupTree.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem tvi)
                        tvi.IsExpanded = !tvi.IsExpanded;
                }
            }
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            if (ToGroupTree.SelectedItem is MailMessageSummary toDelete)
            {
                var parentGroup = _vm.ToGroups.FirstOrDefault(g => g.Messages.Contains(toDelete));
                var groupIdx    = parentGroup != null ? _vm.ToGroups.IndexOf(parentGroup) : 0;
                // Landing registered only once the delete is going ahead (#1282), as in the conversations tree.
                await _vm.DeleteMessagesAsync([toDelete], beforeRemoval: () =>
                {
                    if (parentGroup != null && parentGroup.Messages.Count > 1)
                    {
                        int msgIdx = 0;
                        for (int i = 0; i < parentGroup.Messages.Count; i++)
                            if (parentGroup.Messages[i] == toDelete) { msgIdx = i; break; }
                        LandOnToMessageAfterRebuild(parentGroup.SenderKey, msgIdx, groupIdx);
                    }
                    else
                        LandOnToGroupAfterRebuild(groupIdx);
                });
            }
            else if (ToGroupTree.SelectedItem is SenderGroup group && group.Messages.Count > 0)
            {
                var targetIdx = _vm.ToGroups.IndexOf(group);
                // Registered before the rebuild fires, and only once the delete is going ahead (#1282).
                await _vm.DeleteMessagesAsync(group.Messages, beforeRemoval: () => LandOnToGroupAfterRebuild(targetIdx));
            }
        }
        else if (IsArchiveGesture(e))
        {
            // Archive (issue #318), mirroring the Delete branch above.
            e.Handled = true;
            if (ToGroupTree.SelectedItem is MailMessageSummary toArchive)
            {
                var parentGroup = _vm.ToGroups.FirstOrDefault(g => g.Messages.Contains(toArchive));
                var groupIdx    = parentGroup != null ? _vm.ToGroups.IndexOf(parentGroup) : 0;
                _vm.SelectedMessage = toArchive;
                if (parentGroup != null && parentGroup.Messages.Count > 1)
                {
                    int msgIdx = 0;
                    for (int i = 0; i < parentGroup.Messages.Count; i++)
                        if (parentGroup.Messages[i] == toArchive) { msgIdx = i; break; }
                    LandOnToMessageAfterRebuild(parentGroup.SenderKey, msgIdx, groupIdx);
                }
                else
                    LandOnToGroupAfterRebuild(groupIdx);
                await _vm.ArchiveMessageCommand.ExecuteAsync(null);
            }
            else if (ToGroupTree.SelectedItem is SenderGroup group)
            {
                var targetIdx = _vm.ToGroups.IndexOf(group);
                LandOnToGroupAfterRebuild(targetIdx);
                await _vm.ArchiveToGroupCommand.ExecuteAsync(group);
            }
        }
    }

    private void ToGroupTree_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => _toTreeController?.OnPreviewTextInput(sender, e);

    private void ToGroupTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        => _toTreeController?.OnPreviewMouseRightButtonDown(sender, e);

    // The tree also declares a ContextMenu in XAML. WPF decides whether there is a menu to open before
    // this instance handler runs, so with none set, the first Shift+F10 in a view found nothing and
    // the window answered with its system menu (#1233 acceptance). This handler only swaps in the right one.
    private void ToGroupTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        switch (ToGroupTree.SelectedItem)
        {
            case SenderGroup:
                ToGroupTree.ContextMenu = (ContextMenu)FindResource("ToGroupContextMenu");
                break;
            case MailMessageSummary:
                ToGroupTree.ContextMenu = (ContextMenu)FindResource("MessageContextMenu");
                break;
            default:
                e.Handled = true;
                break;
        }
    }

    // ── ToGroup context menu handlers ─────────────────────────────────────────

    private async void ToGroupContextMenu_MoveToFolder_Click(object sender, RoutedEventArgs e)
        => await MoveToGroupAsync(null);

    private async void ToGroupContextMenu_CopyToFolder_Click(object sender, RoutedEventArgs e)
        => await CopyToGroupAsync(null);

    private async Task MoveToGroupAsync(MailFolderModel? destination)
    {
        if (ToGroupTree.SelectedItem is not SenderGroup group || group.Messages.Count == 0) return;

        var targetIdx = _vm.ToGroups.IndexOf(group);
        if (await FileMessagesAsync(group.Messages, destination, copy: false, "Move to Folder"))
            LandOnToGroupAfterRebuild(targetIdx);
    }

    private async Task CopyToGroupAsync(MailFolderModel? destination)
    {
        if (ToGroupTree.SelectedItem is not SenderGroup group || group.Messages.Count == 0) return;
        await FileMessagesAsync(group.Messages, destination, copy: true, "Copy to Folder");
    }

    private void OpenComposeWindow(ComposeModel composeModel)
    {
        // Open on a fresh dispatcher turn rather than inline (issue #181).
        //
        // This handler can be reached synchronously from inside the reading-pane
        // WebView2's AcceleratorKeyPressed COM callback: focus is in the WebView2
        // and the user presses a Reply / Reply-All / Forward shortcut, which the
        // out-of-process browser marshals back into the STA UI thread. Building and
        // Show()-ing the compose window inline would run Window.Show()'s first layout
        // pass — which fires cross-process UIA property-changed events to a listening
        // screen reader — while the UI thread is still servicing that inbound WebView2
        // COM call. Issuing an outbound cross-apartment COM call while inside an inbound
        // one re-enters the STA in a way that never unblocks (the captured hang: pumping
        // wait in get_HostRawElementProvider under Window.Show, rooted in
        // CoreWebView2Controller_AcceleratorKeyPressed).
        //
        // InvokeAsync at Input priority lets the WebView2 callback return and the inbound
        // COM stack unwind first, so the window opens on a clean, non-re-entrant turn.
        // Compose windows are modeless, so the one-turn delay is imperceptible.
        //
        // InvokeAsync keeps any exception in the operation it returns, where nothing sees it, so the
        // open is guarded inside the delegate: a failure is logged, the half-built window closed, and
        // the user told, rather than the key press doing nothing (#1123).
        Dispatcher.InvokeAsync(() =>
        {
            // A window the guard closes leaves _openComposeWindows through its own Closed handler,
            // so only once it is really gone.
            var what = ComposeWindowName(composeModel.Kind);
            WindowOpenGuard.Open(what,
                build: () =>
                {
                    var composeVm = new ComposeViewModel(_smtp, _accountService, _credentials, _imap, _templateService, outbox: _outbox, connectivity: _connectivity, isAccountConnected: _vm.IsAccountReady, sounds: _vm.Sounds);
                    composeVm.Seed(composeModel);
                    composeVm.OpenComposeAction = OpenComposeWindow;   // the preview's email links (#1225)
                    var window = new ComposeWindow(composeVm, _contactService, _templateService, _configService, _customDictionary, _themeService, _recipientHistory);
                    TrackComposeWindow(composeVm, window);
                    return window;
                },
                show: window =>
                {
                    window.Show();
                    // Every compose window. For one asked for by an email file from File Explorer (#1151)
                    // another program has the foreground as it opens; see WindowForeground. For the rest
                    // QuickMail already has it, and this does nothing.
                    WindowForeground.BringToFront(window);
                },
                reportFailure: (ex, openedAnyway) => ReportWindowOpenFailure(what, ex, openedAnyway),
                beforeClose: SkipSaveDraftPrompt);
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// What a compose window is called in a failure report: "message window" is the reading window, so
    /// a compose window is named for what it is writing.
    /// </summary>
    internal static string ComposeWindowName(ComposeKind kind) => kind switch
    {
        ComposeKind.Reply or ComposeKind.ReplyAll => "reply window",
        ComposeKind.Forward                       => "forward window",
        ComposeKind.EditDraft or ComposeKind.NewDraft => "draft window",
        ComposeKind.EditTemplate                  => "template window",
        _                                         => "new message window",
    };

    /// <summary>
    /// Before a compose window that failed to open is closed: no "Save Draft?" prompt from a window the
    /// user never saw. With no prompt to ask, a dirty compose window discards and closes; one that
    /// asked could have its close cancelled, and stay listed as the zombie of #252.
    /// </summary>
    internal static void SkipSaveDraftPrompt(Window window)
    {
        if (window is ComposeWindow compose) compose.ConfirmSaveOnClose = null;
    }

    /// <summary>
    /// Tells the user that a window they asked for did not open (#1123), once
    /// <see cref="WindowOpenGuard"/> has logged the failure and closed what it left behind: a standard
    /// message box through <see cref="SafeModal"/>, owned by the window the user is in. Shown from the
    /// guard's catch on the same dispatcher turn as the failed open, not from inside any callback of the
    /// window that failed. A window that was on screen before the error stays open, so the report says
    /// that instead of claiming the open failed, and is never owned by that window.
    /// </summary>
    private void ReportWindowOpenFailure(string what, Exception ex, Window? openedAnyway = null, Window? over = null) =>
        FailureReport.Show(
            openedAnyway is null ? FailureReport.WindowFailed(what) : FailureReport.WindowOpenedWithError(what),
            ex, FailureReport.ChooseOwner(over, this, exclude: openedAnyway));

    /// <summary>
    /// Runs a command relayed out of the message body on a later dispatcher turn (as #181 needs). A
    /// synchronous failure is reported through <see cref="FailureReport.RunCommand"/>; async work the
    /// command starts reports through App's handler (see RunCommand). Both show their box via SafeModal.
    /// </summary>
    private void RelayCommandFromBody(Action command) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (BodyKeyRelay.CanRun(this))
                FailureReport.RunCommand(() => _origin.Run(FocusPlace.MessageBody, command), FailureReport.ChooseOwner(this, this));
        }, DispatcherPriority.Input);

    Action? IParksMessageBodyFocus.MoveFocusOutOfMessageBody() => MoveFocusOutOfMessageBody();

    /// <summary>
    /// Runs a whole window open on a later dispatcher turn, guarded as <see cref="OpenComposeWindow"/>
    /// is: a bare <c>Dispatcher.InvokeAsync</c> would keep its failure where nothing sees it (#1123).
    /// </summary>
    private void DeferWindowOpen(string what, Action open, DispatcherPriority priority, Window? over = null) =>
        Dispatcher.InvokeAsync(
            () => WindowOpenGuard.Run(what, open, (ex, openedAnyway) => ReportWindowOpenFailure(what, ex, openedAnyway, over)),
            priority);

    /// <summary>
    /// Observes a fire-and-forget open, so a failure reaches the user now instead of the finalizer's
    /// UnobservedTask log line later (#1123). Never throws.
    /// </summary>
    private async Task ReportOpenFailureAsync(Task open, string what)
    {
        try
        {
            await open;
        }
        catch (OperationCanceledException)
        {
            // Cancelled (the window closing, a newer open): nothing failed.
        }
        catch (Exception ex)
        {
            LogService.Log($"Could not open the {what}", ex);
            ReportWindowOpenFailure(what, ex);
        }
    }

    private Task<IReadOnlyList<AttachmentModel>?> ShowForwardAttachmentDialogAsync(
        IReadOnlyList<AttachmentModel> attachments, Window askedFrom)
    {
        var vm = new ForwardAttachmentDialogViewModel(attachments);
        // Owned by the window Forward was pressed in. Owned by this one when it came from a message window,
        // the dialog brought the main window forward and left the message window disabled behind it. Not
        // the active window: fetching the message first can take long enough for the user to move on.
        var dialog = new ForwardAttachmentDialogWindow(vm) { Owner = askedFrom is { IsVisible: true, WindowState: not WindowState.Minimized }
                ? askedFrom : SafeModal.OwnerFor(this) };
        void OnClose() => dialog.Close();
        vm.CloseRequested += OnClose;
        SafeModal.ShowDialog(dialog);
        vm.CloseRequested -= OnClose;
        return Task.FromResult(vm.Result);
    }

    private AccountManagerViewModel CreateAccountManagerViewModel()
    {
        var accountVm = new AccountManagerViewModel(_accountService, _credentials, _imap, _oauth, _localStore, _configService, _featureGate, _providerCatalog, _autoDiscover, _smtp, _contactSyncService, _graphCalendarSyncService);
        // #529 step 4: keep the main sync loop safe in-session after an IMAP→Graph convert (disconnect,
        // flip our copy, seed the rule-refire baseline, rebind the router).
        accountVm.AccountConvertedToGraph = id => _vm.OnAccountConvertedToGraphAsync(id);
        return accountVm;
    }

    /// <summary>
    /// First run, with no accounts (#834): Add Account straight away, rather than Manage Accounts —
    /// mostly a greyed-out settings form at that point, where the user had to find New. On a new
    /// install Add Account also offers Import Settings (#507), which used to sit beside New.
    /// </summary>
    private void OpenFirstAccountSetup()
    {
        var accountVm = CreateAccountManagerViewModel();
        var outcome = AddAccountDialog.RunUntilDone(this, accountVm, offerImportSettings: _vm.IsNewInstall);
        _vm.RefreshAccountList();

        if (outcome == AddAccountOutcome.ImportSettings)
        {
            // After the dialog has closed: the import's own dialogs must not open inside its loop.
            OpenImportSettings(fromNewInstallOffer: true);
            return;
        }

        if (accountVm.LastAddedAccountId == null)
        {
            // Cancelled before adding anything. With no accounts the main window has nothing to land
            // on, and focus was left on the window itself. Put it on the toolbar's Accounts button —
            // the way back in, so Enter is all it takes — and say so.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                // A narrow window can push the button into the toolbar's overflow, where it cannot
                // take focus; the Accounts list is the next best place, and Ctrl+1 reaches it too.
                if (!ManageAccountsToolbarButton.Focus()) AccountList.Focus();
            }), DispatcherPriority.Input);
            Dispatcher.BeginInvoke(new Action(() => AccessibilityHelper.Announce(this,
                    "No account added. Press Enter here to add one, or choose Manage Accounts on the File menu.",
                    category: AnnouncementCategory.Hint)),
                DispatcherPriority.Background);
            return;
        }

        // Done, Escape or the close box at the "added" step — or Cancel on the form after Add another
        // account: either way accounts exist now, and the last one is where the user should land.
        accountVm.ShowAddedAccountAfterClose = true;
        FocusAddedAccountIfDone(accountVm);
        ReportNewAccountFollowUpsAsync(accountVm).LogFaults("new-account follow-up report");
    }

    private void OpenAccountManager()
    {
        var accountVm = CreateAccountManagerViewModel();
        // #507: a new install with no account yet is offered Import Settings beside New.
        accountVm.OfferImportSettings = _vm.IsNewInstall;
        var dialog = new AccountManagerDialog(accountVm) { Owner = this, IsAppExiting = () => _explicitExit };
        SafeModal.ShowDialog(dialog);
        // Refresh regardless of the dialog result: the contact- and calendar-sync toggles apply
        // immediately (persisted without a Save step), so the calendar tree must reflect them even
        // when the dialog is closed with Cancel.
        _vm.RefreshAccountList();
        FocusAddedAccountIfDone(accountVm);
        ReportNewAccountFollowUpsAsync(accountVm).LogFaults("new-account follow-up report");

        // After the dialog has closed: the import's own dialogs must not open inside its modal loop.
        // This path does not need AllowSettingsTransfer; the offer was the user's way in.
        if (accountVm.ImportSettingsChosen)
            OpenImportSettings(fromNewInstallOffer: true);
    }

    private void OpenAccountManagerForAccount(AccountModel account)
    {
        var accountVm = CreateAccountManagerViewModel();
        var dialog    = new AccountManagerDialog(accountVm) { Owner = this, IsAppExiting = () => _explicitExit };
        // Pre-select the account in the manager
        accountVm.SelectedAccount = accountVm.Accounts.FirstOrDefault(a => a.Id == account.Id);
        SafeModal.ShowDialog(dialog);
        _vm.RefreshAccountList();   // see note above — reflect immediate sync toggles
        FocusAddedAccountIfDone(accountVm);
        ReportNewAccountFollowUpsAsync(accountVm).LogFaults("new-account follow-up report");
    }

    /// <summary>
    /// A new account's contact and calendar consent can still be running when Manage Accounts closes
    /// — Done closes it straight after adding (#834). Wait for it here, and if it failed, say so from
    /// this window and refresh, so the calendar tree and the account's sync flags match what was saved.
    /// </summary>
    private async Task ReportNewAccountFollowUpsAsync(AccountManagerViewModel accountVm)
    {
        await accountVm.NewAccountFollowUpsCompletion;
        var failures = accountVm.TakeNewAccountFailures();
        if (failures.Count == 0) return;
        _vm.RefreshAccountList();
        Report(string.Join(" ", failures));
    }

    /// <summary>
    /// #834: an account was added and the user chose Done. Select it in the Accounts list and put
    /// focus on its row, so the user lands on what they just made — on first run especially, where
    /// focus was otherwise left on the window itself with nothing focused. The row reads the
    /// account and its connection state; Enter opens it.
    /// </summary>
    private void FocusAddedAccountIfDone(AccountManagerViewModel accountVm)
    {
        if (!accountVm.ShowAddedAccountAfterClose || accountVm.LastAddedAccountId is not { } id) return;
        var account = _vm.Accounts.FirstOrDefault(a => a.Id == id);
        if (account == null) return;

        _vm.SelectedAccount = account;   // AccountList.SelectedItem is bound two-way to this
        Dispatcher.InvokeAsync(() => ListRowFocus.FocusRow(AccountList, account), DispatcherPriority.Input);
    }

    // ── Tab & Window Management handlers ────────────────────────────────────────

    /// <summary>
    /// Routes message opening based on the configured MessageOpenMode.
    /// Drafts always open in a compose window regardless of mode.
    /// </summary>
    private async Task OpenMessageFromListAsync(MailMessageSummary summary)
    {
        // An Outbox row is a message that has not gone anywhere yet; it reopens in compose (#637), as a draft does.
        // The row is judged, not only the open folder: the last folder's rows show until the next one's arrive.
        if (_vm.ReopensInCompose(new MessageTarget([summary], FolderTreeFocused: false)))
        {
            await _vm.ReopenInComposeAsync(summary);
            return;
        }

        switch (_vm.MessageOpenMode)
        {
            case MessageOpenMode.Tab:
                _vm.OpenMessageTab(summary);
                break;

            case MessageOpenMode.Window:
                OpenMessageInNewWindow(summary);
                break;

            default: // ReadingPane
                await _vm.SelectMessageCommand.ExecuteAsync(summary);
                if (_vm.IsMessageOpen && _vm.MessageDetail != null)
                    await ShowMessageBodyAsync(_vm.MessageDetail);
                break;
        }
    }

    private void TabCloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: TabSessionViewModel tab }) return;
        CloseTabAndKeepFocus(tab);
    }

    private void CloseTabAndKeepFocus(TabSessionViewModel tab)
    {
        // Closing the active tab moves focus with the change of tab. Any other tab would take focus with it, if it
        // is on that tab in the strip, so focus leaves first.
        var wasActive = ReferenceEquals(tab, _vm.ActiveTab);
        var focusLeavesFirst = !wasActive && ReferenceEquals(FocusedStripTab(), tab);
        if (focusLeavesFirst) FocusWhatIsOnShow();
        // Focus can be in the message, where NVDA ignores what the window says (#329). A page about to be replaced
        // would take the words with it, so the window says them then.
        _vm.CloseTab(tab, wasActive || IsMessageStillToOpen ? null : SayWhereFocusIs);
        SelectActiveTabInStrip();
        if (!wasActive) PutLostFocusBack(tabClosed: true);
    }

    /// <summary>
    /// Shows the tab chosen in the strip with the mouse or by a screen reader. Enter and the number keys choose one too.
    /// The strip's selection is not bound to the active tab, because the arrow keys select a tab without showing it.
    /// While they made it the active one, commands acted on a tab that wasn't on show (#1523).
    /// </summary>
    private void TabStrip_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_settingStripSelection && TabStrip.SelectedItem is TabSessionViewModel tab) _vm.ActiveTab = tab;
    }

    // A tab the arrow keys went to is selected already, so clicking it changes no selection.
    private void TabStrip_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || IsOnAButton(source)) return;
        if (ItemsControl.ContainerFromElement(TabStrip, source) is ListBoxItem { DataContext: TabSessionViewModel tab }) _vm.ActiveTab = tab;
    }

    private static bool IsOnAButton(DependencyObject source)
    {
        for (var at = source; at is System.Windows.Media.Visual and not ListBoxItem; at = System.Windows.Media.VisualTreeHelper.GetParent(at))
            if (at is Button) return true;
        return false;
    }

    private void SelectInStrip(Action select)
    {
        _settingStripSelection = true;
        try { select(); }
        finally { _settingStripSelection = false; }
    }

    private void SelectActiveTabInStrip() => SelectInStrip(() => TabStrip.SelectedItem = _vm.ActiveTab);

    private async Task OnActiveTabChangedAsync()
    {
        var version = Interlocked.Increment(ref _tabChangedVersion);

        // Read before any await. Whether focus moves is decided when it is about to: a message can take a while.
        var leaving = _vm.IsLeavingTabWithoutFocus;
        // On a tab itself, not the bare strip, which is where focus is left if that tab goes.
        var onATab = TabStrip.IsKeyboardFocusWithin && !TabStrip.IsKeyboardFocused;
        _paneToLeave = PaneToLeave();
        if (_paneToLeave is null && _tabList is null) FindPaneToLeaveOnceFocusIsBack();
        bool MayTakeFocus() => !leaving && MayMoveFocus();

        // The tab just left may be one kept only while it was being read. Queued: the strip is still changing.
        _ = Dispatcher.InvokeAsync(_vm.CloseTabsNoLongerRead, DispatcherPriority.Input);

        if (_vm.IsLeavingTabOpen)
        {
            _tabShownVersion = version;
            return;
        }

        var tab = _vm.ActiveTab;
        if (tab == null)
        {
            // The last message tab has closed in reading-pane mode.
            _vm.IsMessageOpen = false;
            if (MayTakeFocus()) FocusListShownForTab();
            _tabShownVersion = version;
            return;
        }

        // Message-list tab: show the list, hide reading pane, done.
        if (tab is MessageListTabViewModel)
        {
            _vm.IsMessageOpen = false;
            _vm.MessageDetail = null;
            // Back to a list that is showing the calendar: the message tab's email is not in it (#1014).
            if (_vm.IsCalendarView) _vm.SelectedMessage = null;
            if (MayTakeFocus()) FocusListShownForTab();
            _tabShownVersion = version;
            return;
        }

        _vm.ClosedTabsRow = null;
        if (tab is not MessageTabViewModel msgTab) return;

        // Scroll active tab into view in the strip (fire-and-forget).
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (TabStrip.SelectedItem != null)
                TabStrip.ScrollIntoView(TabStrip.SelectedItem);
        }, System.Windows.Threading.DispatcherPriority.Loaded);

        try { await ShowTabMessageAsync(msgTab, version, onATab, MayTakeFocus); }
        // Also when it failed: a return to the message must not wait for good for something else to open it.
        finally { if (version == _tabChangedVersion) _tabShownVersion = version; }
    }

    private async Task ShowTabMessageAsync(MessageTabViewModel msgTab, int version, bool onATab, Func<bool> mayTakeFocus)
    {
        // Handles SelectedMessage and the cache, and marks the message read if this is opening it.
        await _vm.ShowTabMessageAsync(msgTab);
        if (version != _tabChangedVersion) return;

        // Use MessageDetail directly rather than IsMessageOpen: IsMessageOpen is set by
        // SelectMessageAsync and reflects MessageOpenMode, but tabs always need the reading
        // pane visible regardless of the mode (e.g. a tab opened via Move to Main Window
        // while in Window mode). Force it true whenever we have a loaded detail.
        if (_vm.MessageDetail != null)
        {
            _vm.IsMessageOpen = true;
            // Another message may have been opened while this one loaded.
            if (MainViewModel.IsDetailOf(_vm.MessageDetail, msgTab.Summary))
            {
                msgTab.Detail   = _vm.MessageDetail;
                msgTab.IsLoaded = true;
            }
            await ShowMessageBodyAsync(_vm.MessageDetail, mayTakeFocus);
        }
        if (version != _tabChangedVersion) return;

        // The message could not be loaded, so the page that had focus has gone and no other took it.
        if (_vm.MessageDetail == null && mayTakeFocus()) PutLostFocusBack(tabClosed: onATab);
    }

    /// <summary>The <see cref="_tabChangedVersion"/> that has finished showing its tab.</summary>
    private int _tabShownVersion;

    /// <summary>Set when focus was left alone because another window was in front: it is looked at on the way back.</summary>
    private bool _checkFocusOnActivation;

    /// <summary>The pane the latest change of tab started from. Focus in any other by the time the message shows was
    /// put there by the user, and stays.</summary>
    private int? _paneToLeave;

    /// <summary>The pane focus is in, or null when that says nothing about where the user is: in the tab list, a
    /// menu or the toolbar, focus is about to be given back somewhere else.</summary>
    private int? PaneToLeave() =>
        _tabList != null || IsMenuOrToolbarFocused() || Keyboard.FocusedElement is Window ? null
        : IsMessageBodyFocused || IsKeyboardFocusWithin ? GetFocusedPaneIndex()
        : null;

    /// <summary>
    /// Whether a change of tab may move focus now: not out of the tab list, a menu or another window, and not from
    /// a pane the user has gone to since it began.
    /// </summary>
    private bool MayMoveFocus()
    {
        if (_tabList != null) return false;   // OpenTabList moves it afterwards
        if (!IsActive)
        {
            _checkFocusOnActivation = true;
            return false;
        }
        if (_paneToLeave is not { } from) return true;
        if (IsMenuOrToolbarFocused())
        {
            // A menu gives focus back to what had it before, which the message may have covered.
            if (InputManager.Current.IsInMenuMode) CheckFocusAfterTheMenu();
            return false;
        }
        // Panes 0 and 4 are the message, its header, or nowhere.
        var now = GetFocusedPaneIndex();
        return now is 0 or 4 || now == from;
    }

    // Queued, so that the menu, the palette or the tab list the change came from has given focus back.
    private void FindPaneToLeaveOnceFocusIsBack()
    {
        var version = _tabChangedVersion;
        Dispatcher.InvokeAsync(() =>
        {
            if (version == _tabChangedVersion && _tabList is null && !IsMenuOrToolbarFocused()) _paneToLeave = GetFocusedPaneIndex();
        }, DispatcherPriority.Background);
    }

    private void CheckFocusAfterTheMenu()
    {
        InputManager.Current.LeaveMenuMode -= OnLeftMenuCheckFocus;
        InputManager.Current.LeaveMenuMode += OnLeftMenuCheckFocus;
    }

    /// <summary>
    /// Ask before opening a window over this one, and call the result when it closes: focus goes back to what had
    /// it, or to the message list. For someone reading when they asked, by a key, a menu or the palette, it goes
    /// back to the message, which returning to this window does by itself; only focus left with nowhere to be is
    /// moved here (#1408). WPF reports nothing focused while the page has focus, so that can't be told from
    /// <see cref="Keyboard.FocusedElement"/>.
    /// </summary>
    private Action FocusReturnAfterWindow()
    {
        if (_vm.IsMessageOpen && (_origin.Current ?? PlaceNow()) == FocusPlace.MessageBody)
            return () => PutLostFocusBack();
        var previous = Keyboard.FocusedElement;
        return () => (previous is DependencyObject d && GetWindow(d) == this ? previous : MessageList).Focus();
    }

    private void OnLeftMenuCheckFocus(object? sender, EventArgs e)
    {
        InputManager.Current.LeaveMenuMode -= OnLeftMenuCheckFocus;
        PutLostFocusBack();
    }

    /// <summary>Focuses the list a tab gave way to. After a tab closes in a grouped view, on its message's row, or
    /// on its group's if that is collapsed.</summary>
    private void FocusListShownForTab()
    {
        var row = _vm.ClosedTabsRow;
        _vm.ClosedTabsRow = null;
        if (row is null || _vm.IsCalendarView || !(_vm.IsConversationsView || _vm.IsFromView || _vm.IsToView))
        {
            FocusActiveMessagePanel();
            return;
        }
        // Queued: the tree has only just come into view.
        Dispatcher.InvokeAsync(() => { if (IsActive && !FocusGroupedRow(row)) FocusActiveMessagePanel(); }, DispatcherPriority.Input);
    }

    private bool FocusGroupedRow(MailMessageSummary row)
    {
        var (tree, groups) = _vm.IsConversationsView
            ? (ConversationTree, _vm.Conversations.Select(g => ((object)g, g.Messages)).ToList())
            : _vm.IsFromView
                ? (SenderGroupTree, _vm.SenderGroups.Select(g => ((object)g, g.Messages)).ToList())
                : (ToGroupTree, _vm.ToGroups.Select(g => ((object)g, g.Messages)).ToList());
        var index = groups.FindIndex(g => g.Item2.Contains(row));
        if (index < 0) return false;
        var (group, messages) = groups[index];
        tree.UpdateLayout();
        // One move of focus, not one to the group and another to the message in it.
        if (!TreeViewItemRealizer.SelectGroup(tree, index, group, takeFocus: false)) return false;
        if (tree.ItemContainerGenerator.ContainerFromItem(group) is not TreeViewItem groupRow) return false;
        if (groupRow.IsExpanded && groupRow.HasItems)
            return TreeViewItemRealizer.FocusMessage(tree, index, group, row, messages.ToList().IndexOf(row)) != GroupedMessageFocus.None;
        return groupRow.Focus();
    }

    /// <summary>
    /// Puts focus in the message on show, or in the list, if what had it has gone: it is on the window itself, on
    /// nowhere, and most keys do nothing there. Focus anywhere else is left alone.
    /// </summary>
    /// <param name="tabClosed">A tab closed under focus, which leaves it on the bare tab strip. At other times the
    /// user can have gone there themselves.</param>
    private void PutLostFocusBack(bool tabClosed = false) => Dispatcher.InvokeAsync(() =>
    {
        if (!IsActive) return;
        var lost = Keyboard.FocusedElement switch
        {
            // WPF also reports nothing focused while the page has the keyboard.
            null => !(_vm.IsMessageOpen && HostedWindowFocus.IsWithin(MessageBody)),
            var focused => focused is Window || (tabClosed && ReferenceEquals(focused, TabStrip)),
        };
        if (lost) FocusWhatIsOnShow();
    }, DispatcherPriority.Background);

    /// <summary>
    /// The message on show, or the list if there is none. For focus that is nowhere, or comes from outside the page.
    /// </summary>
    private void FocusWhatIsOnShow()
    {
        if (_vm.IsMessageOpen && _webViewReady) ReturnFocusToMessageBody();
        else FocusActiveMessagePanel();
    }

    /// <summary>Goes to the message list. In Tab mode an open message covers it, so its tab is chosen first, and
    /// focus follows the change of tab (#1517).</summary>
    private void FocusMessageListPane()
    {
        if (_vm.ActiveTab is MessageTabViewModel && _vm.ActivateMessageListTab()) return;
        if (_vm.IsConversationsView) ConversationTree.Focus();
        else if (_vm.IsFromView)     SenderGroupTree.Focus();
        else if (_vm.IsToView)       ToGroupTree.Focus();
        else                         ListRowFocus.FocusSelectedRow(MessageList);
    }

    /// <summary>Set while the tab list is up: a tab closed from it changes what shows here, but not focus.</summary>
    private TabListWindow? _tabList;

    /// <summary>The <see cref="_tabShownVersion"/> when the tab list opened. A tab shown since then, whether it was
    /// changed in the list or still loading when the list opened, has not been given focus.</summary>
    private int _shownBeforeTheTabList;

    private void OpenTabList()
    {
        var tabListWindow = new TabListWindow(_vm);
        tabListWindow.Owner = this;

        // Position the overlay near the centre/top of the main window.
        tabListWindow.Left = Left + (ActualWidth  - tabListWindow.Width)  / 2;
        tabListWindow.Top  = Top  + (ActualHeight - 400) / 3;

        var before = _vm.ActiveTab;
        _shownBeforeTheTabList = _tabShownVersion;
        _tabList = tabListWindow;
        try { SafeModal.ShowDialog(tabListWindow); }
        finally
        {
            _tabList = null;
        }

        // If the user chose a tab, or closed the active one, show what is active now and give it focus.
        var sameTab = ReferenceEquals(before, _vm.ActiveTab);
        // With no tab active, the list closed itself after its last tab, behind a message opened from the list.
        if (sameTab && before != null && tabListWindow.DialogResult == true) _ = OnActiveTabChangedAsync();
        // Still loading, it takes focus itself when it is done. Already shown, it is not loaded a second time.
        else if (_tabShownVersion != _tabChangedVersion)
        {
            if (!sameTab) FindPaneToLeaveOnceFocusIsBack();
        }
        // The same tab's message can have finished loading behind the list. It is opened now, unless the user had
        // gone to another pane by then.
        else if (!sameTab || (_tabShownVersion != _shownBeforeTheTabList && MayMoveFocus()))
        {
            if (_vm.ActiveTab is MessageTabViewModel && _vm.IsMessageOpen && _webViewReady)
                _ = FocusMessageBodyAsync(_messageBodyRenderVersion, _vm.MessageDetail?.Subject, pageHasFocus: IsMessageBodyFocused);
            else FocusListShownForTab();
        }
    }

    /// <param name="opened">
    /// A message in no mailbox (an opened .eml file or attached email, #939), shown as it is: it is not in
    /// the list, so there is nothing to step through, the reading pane is left alone, and Reply, Reply All
    /// and Forward go to it directly instead of through the list's selection.
    /// </param>
    /// <param name="onShow">When the message is being moved here from the reading pane or a tab, what that was
    /// showing. Null when it is being opened, which marks it read (see <see cref="MainViewModel.OpenMessageTab"/>).</param>
    private void OpenMessageInNewWindow(MailMessageSummary summary, MailMessageDetail? opened = null, MailMessageDetail? onShow = null)
    {
        var winVm = new MessageWindowViewModel
        {
            OriginalSummary = opened == null ? summary : null,
            SelectedMessage = summary,
            IsInMailbox     = opened == null,
        };

        // Where an opened message came from (often another message window, for an attached email),
        // so closing it goes back there rather than to the message list.
        var cameFrom = opened == null ? null : Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        // Within this window, the element itself (the reading pane's attachment list), so closing an
        // attached email opened from the reading pane returns to that attachment, not the message list.
        var cameFromElement = opened != null && ReferenceEquals(cameFrom, this) ? Keyboard.FocusedElement as UIElement : null;

        if (opened != null)
        {
            winVm.MessageList.Add(opened);
            winVm.MessageDetail = opened;
        }
        else
        {
            // Populate the surrounding message list so Prev/Next navigation works (issue 41).
            foreach (var msg in _vm.Messages)
                winVm.MessageList.Add(msg);

            // Pre-populate detail if this message is showing in the reading pane or a tab (issue 48). A window
            // that loads for itself marks the message read once it has; this one doesn't load, so that is
            // done here, unless the message is only being moved.
            if (onShow != null && MainViewModel.IsDetailOf(onShow, summary))
            {
                winVm.MessageDetail = onShow;
            }
            else if (_vm.IsMessageOpen && _vm.LoadedDetailFor(summary) is { } loaded)
            {
                winVm.MessageDetail = loaded;
                _vm.MarkOpened(summary);
            }

            // The reading pane must not show while the message is in a separate window.
            _vm.IsMessageOpen = false;
            _vm.LeaveTabOpen();
        }

        // Track that a message window is open so sync guards and commands work (issue 43).
        _vm.IsMessageOpenInWindow = true;

        // Capture the originating message list item for focus restoration on close (issue 46).
        var originatingIndex = opened == null ? _vm.Messages.IndexOf(summary) : -1;

        // Do NOT set Owner = this. Owned windows share the main window's HWND context,
        // which causes screen readers to keep browse mode active for the message window's
        // WebView2 even after the user alt-tabs back to the main window. As an independent
        // window, the AT cleanly exits browse mode when focus leaves the message window.
        var win = new MessageWindow(winVm, _imap, _localStore, _webViewEnvironment, _themeService, _configService);
        // Ctrl+Shift+W in the message window routes here so the watch list keeps one writer and the
        // main window's rows (and the watched folder, if it is open) update with it.
        win.WatchToggleRequested += subject =>
        {
            // ToggleWatchConversationFor announces synchronously, so redirecting for the duration
            // of the call puts the announcement on the window the user is actually in.
            _announceTarget = win;
            try { _vm.ToggleWatchConversationFor(subject); }
            finally { _announceTarget = null; }
        };
        // RSVP from the window's own invite card. Routed here for the same reason as the watch
        // toggle: MainViewModel owns sending the reply and updating the calendar row. Both feedback
        // channels are passed in as sinks aimed at that window, rather than flipping _announceTarget:
        // the send spans an await of a network round trip, and a shared field held that long would
        // drag every unrelated announcement onto this window (and be cleared early by a second RSVP).
        win.InviteResponseRequested += async (detail, response) =>
        {
            // async void by way of the event signature, so nothing above catches for us.
            try
            {
                await _vm.RespondToOpenInviteAsync(detail, response, win.SetInviteCardStatus,
                    text => AccessibilityHelper.Announce(win, text, interrupt: true,
                                                         category: AnnouncementCategory.Result));
            }
            catch (Exception ex)
            {
                LogService.Log("MessageWindow invite response", ex);
            }
        };
        _openMessageWindows.Add(win);

        // Wire mail action delegates so the window has full message operations. Each one acts on the
        // window's own current message, passed in, so Prev/Next in the window cannot make an action land
        // on the wrong message. None of them writes the main view model's SelectedMessage or
        // MessageDetail: a window's message left in MessageDetail made every later window open showing
        // it (#1016), and going through ReplyCommand let a selected conversation header retarget the
        // reply to that conversation's newest message.
        // Ctrl+N (#1350): the account the main window would choose with this message's folder selected.
        winVm.NewMessageAction = () => _vm.NewMessageFrom(winVm.MessageDetail?.AccountId ?? winVm.SelectedMessage?.AccountId);
        if (opened != null)
        {
            winVm.ReplyAction    = () => _vm.ReplyToMessage(winVm.MessageDetail ?? opened, all: false);
            winVm.ReplyAllAction = () => _vm.ReplyToMessage(winVm.MessageDetail ?? opened, all: true);
            winVm.ForwardAction  = () => _vm.ForwardMessageAsync(winVm.MessageDetail ?? opened,
                attachments => ShowForwardAttachmentDialogAsync(attachments, win));
            winVm.EditAsNewAction = () => _vm.EditAsNewMessageAsync(winVm.MessageDetail ?? opened);
        }
        else
        {
            winVm.ReplyAction    = () => _vm.ReplyFromWindowAsync(winVm.SelectedMessage, winVm.MessageDetail, all: false)
                                        .LogFaults("MessageWindow reply");
            winVm.ReplyAllAction = () => _vm.ReplyFromWindowAsync(winVm.SelectedMessage, winVm.MessageDetail, all: true)
                                        .LogFaults("MessageWindow reply all");
            winVm.ForwardAction  = () => _vm.ForwardFromWindowAsync(winVm.SelectedMessage, winVm.MessageDetail,
                attachments => ShowForwardAttachmentDialogAsync(attachments, win));
            winVm.EditAsNewAction = () => _vm.EditAsNewFromWindowAsync(winVm.SelectedMessage, winVm.MessageDetail);
        }
        winVm.DeleteAction = () =>
        {
            // The window's own message, directly: not through the main selection, which is what the
            // Message menu's Delete acts on and which must stay clear while the calendar shows (#1014).
            // A message in Trash is asked about first (#1282), in a box owned by this window. The
            // question comes before the delete's first await, so a No is known here at once: the
            // window then stays open on the message, which is where the user was.
            if (winVm.SelectedMessage is { } toDelete)
            {
                var going = false;
                _vm.DeleteMessagesAsync([toDelete], beforeRemoval: () => going = true)
                   .LogFaults("MessageWindow delete");
                if (!going) return;
            }
            win.Close();
        };
        winVm.MarkReadAction = () =>
        {
            _vm.MarkMessagesReadAsync(WindowMessage(), win.SayWhereFocusIs).LogFaults("MessageWindow mark read");
        };
        winVm.MarkUnreadAction = () =>
        {
            _vm.MarkMessagesUnreadAsync(WindowMessage(), win.SayWhereFocusIs).LogFaults("MessageWindow mark unread");
        };
        // Opening a message is not a command to report on.
        winVm.MarkReadOnOpenAction = _vm.MarkOpened;
        // Mark as Read and Mark as Unread (#1416) act on this window's message and say so here, where the user is.
        IReadOnlyList<MailMessageSummary> WindowMessage() => winVm.SelectedMessage is { } shown ? [shown] : [];
        // Move to Archive (#1010): the window's own message, and the window closes as after Delete. When
        // there is nothing to do (no Archive folder, or already in it) it says why, here, and stays open.
        winVm.ArchiveAction = () =>
        {
            // The palette offers it even for an opened .eml or attached email, which is in no account.
            var toArchive = winVm.IsInMailbox ? winVm.SelectedMessage : null;
            var why = toArchive is null ? "This message is not in any of your accounts."
                : _vm.ArchiveRefusalFor(toArchive);
            if (why is not null)
            {
                AccessibilityHelper.Announce(win, why, interrupt: true, category: AnnouncementCategory.Result);
                return;
            }
            _ = _vm.ArchiveMessagesAsync([toArchive!]);   // why is set whenever toArchive is null
            win.Close();
        };
        winVm.ComposeToAction = _vm.ComposeFromLink;

        // Rules from the message being read: its own message and account, not the main list's
        // selection, and focus comes back to this window when the Rules Manager closes. A refusal
        // (a shared mailbox's message) is announced synchronously, so it is spoken here, where the user is.
        // Deferred to Input priority: the keys usually arrive from the WebView2 body, inside its
        // accelerator callback, and opening a window from there is the re-entrancy #181 is about —
        // the same reason OpenComposeWindow defers.
        // Guarded, so a failure is reported in this window rather than kept unseen in the deferred
        // operation (#1123).
        winVm.CreateRuleAction = () => DeferWindowOpen("Rules Manager", () =>
        {
            if (!win.IsLoaded) return;
            _announceTarget = win;
            MailRule? template;
            try { template = _vm.RuleTemplateForOpenMessage(winVm.SelectedMessage); }
            finally { _announceTarget = null; }
            if (template != null)
                OpenRulesManager(template, returnTo: win, accountContext: template.AccountId);
        }, DispatcherPriority.Input, over: win);
        winVm.ManageRulesAction = () => DeferWindowOpen("Rules Manager", () =>
        {
            if (!win.IsLoaded) return;
            OpenRulesManager(returnTo: win, accountContext: _vm.RulesAccountContextFor(winVm.SelectedMessage));
        }, DispatcherPriority.Input, over: win);

        winVm.GrabAddressesAction = () =>
        {
            if (winVm.MessageDetail is not { } detail) return;
            var list = new InternetAddressList();
            AddressParser.AddAddresses(list, detail.From);
            AddressParser.AddAddresses(list, detail.To);
            AddressParser.AddAddresses(list, detail.Cc);
            var addresses = list.OfType<MailboxAddress>()
                .Select(a => (Name: a.Name ?? string.Empty, a.Address))
                .DistinctBy(x => x.Address, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (addresses.Count == 0) return;
            new GrabAddressesDialog(addresses, _contactService) { Owner = win }.Show();
        };
        // Attachments of this window's message, passed straight in rather than written into the main view
        // model's MessageDetail: for an opened message (#939) that would show it in the reading pane, and
        // for any message it would be left there for the next window to pick up (#1016). A window with
        // no detail yet has no attachments to act on.
        MailMessageDetail? WindowDetail() => winVm.MessageDetail ?? opened;
        winVm.OpenAttachmentAction = attachment => attachment == null || WindowDetail() is not { } detail
            ? Task.CompletedTask
            : _vm.OpenAttachmentOfAsync(detail, attachment);
        winVm.SaveAttachmentAction = attachment => attachment == null || WindowDetail() is not { } detail
            ? Task.CompletedTask
            : _vm.SaveAttachmentOfAsync(detail, attachment);
        winVm.SaveAllAttachmentsAction = () => WindowDetail() is { } detail
            ? _vm.SaveAllAttachmentsOfAsync(detail)
            : Task.CompletedTask;
        // Copy attachments (#929): this window's message, passed rather than written into the main
        // VM's MessageDetail, and the outcome spoken in this window.
        void CopyReport(string text) =>
            AccessibilityHelper.Announce(win, text, interrupt: true, category: AnnouncementCategory.Result);
        winVm.CopyAttachmentAction = attachment => attachment == null
            ? Task.CompletedTask
            : _vm.CopyAttachmentsToClipboardAsync(winVm.MessageDetail, [attachment], CopyReport);
        winVm.CopyAllAttachmentsAction = () =>
            _vm.CopyAttachmentsToClipboardAsync(winVm.MessageDetail, winVm.MessageDetail?.Attachments.ToList() ?? [], CopyReport);

        // Save / Save As / Print (#728): this window's message, this window's dialogs, and the outcome
        // spoken in this window - a notification raised on the main window is not heard while the
        // user is in this one. Deferred a dispatcher turn for the reason SaveSelectedMessagesAsync is.
        void SaveReport(string text) =>
            AccessibilityHelper.Announce(win, text, interrupt: true, category: AnnouncementCategory.Result);
        Task SaveFromWindow(bool chooseLocation) =>
            Dispatcher.InvokeAsync(async () =>
            {
                if ((winVm.SelectedMessage ?? winVm.MessageDetail) is not { } message) return;
                await _vm.SaveMessagesAsync([message], chooseLocation, win.SaveUi, SaveReport);
            }, DispatcherPriority.Input).Task.Unwrap();
        winVm.SaveAction   = () => SaveFromWindow(chooseLocation: false);
        winVm.SaveAsAction = () => SaveFromWindow(chooseLocation: true);
        winVm.PrintAction  = () =>
            Dispatcher.InvokeAsync(
                () => _vm.PrintMessageAsync(winVm.SelectedMessage ?? winVm.MessageDetail, win.SaveUi, SaveReport),
                DispatcherPriority.Input).Task.Unwrap();

        win.MoveToMainWindowRequested += (_, vm) =>
        {
            // The message on show, which Previous and Next may have changed since the window opened.
            if (vm.IsInMailbox && vm.SelectedMessage is { } showing)
                _focusGoesToMovedMessage = _vm.OpenMessageTab(showing, vm.MessageDetail);
        };
        win.Closed += (_, _) =>
        {
            _openMessageWindows.Remove(win);
            _vm.IsMessageOpenInWindow = _openMessageWindows.Count > 0;

            if (opened != null)
            {
                _vm.OpenedMessages?.Close(opened.MessageId);
                // Back to the window it was opened from, if that is still open; an opened file from
                // Explorer came from nowhere in QuickMail and lands on the message list as usual.
                if (cameFrom is { IsLoaded: true } && !ReferenceEquals(cameFrom, this))
                {
                    Dispatcher.InvokeAsync(() => cameFrom.Activate(), System.Windows.Threading.DispatcherPriority.Input);
                    return;
                }
                if (cameFromElement is { IsVisible: true, Focusable: true })
                {
                    Dispatcher.InvokeAsync(() => { Activate(); cameFromElement.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
                    return;
                }
                // A file opened from Explorer while this window was minimized or in the notification area
                // leaves it there (StartupFocusPolicy.RestoresMainWindow): focus into a window the user
                // cannot see would be focus nowhere. Windows gives it to the window underneath instead.
                if (!IsVisible || WindowState == WindowState.Minimized) return;
            }
            // Restore focus to the originating message list item (issue 46).
            Dispatcher.InvokeAsync(() =>
            {
                if (_focusGoesToMovedMessage)
                {
                    _focusGoesToMovedMessage = false;
                    if (_vm.IsMessageOpen)
                    {
                        ReturnFocusToMessageBody();
                        return;
                    }
                }
                FocusActiveMessagePanel();
                if (originatingIndex >= 0 && originatingIndex < MessageList.Items.Count)
                    MessageList.ScrollIntoView(MessageList.Items[originatingIndex]);
            }, System.Windows.Threading.DispatcherPriority.Input);
        };

        // Offset from previous windows so they don't stack exactly. From where this window sits when it
        // is restored: an email file can open while it is minimized, and Left and Top then say nothing
        // useful about where it is.
        var offset = _openMessageWindows.Count * 24;
        var basis = WindowState == WindowState.Minimized && !RestoreBounds.IsEmpty ? RestoreBounds.TopLeft : new Point(Left, Top);
        win.Left = basis.X + 60 + offset;
        win.Top  = basis.Y + 40 + offset;

        win.Show();
        KeepBrowserForMessageWindows();   // after Show, which starts the window's own browser
        // An email file opened from File Explorer (#939) opens while another program has the foreground.
        if (opened != null) WindowForeground.BringToFront(win);
    }

    private void PromoteTabToWindow(MessageTabViewModel tab)
    {
        _vm.CloseTabMovingToWindow(tab);
        _checkFocusOnActivation = true;   // the page that had focus closed with the tab
        OpenMessageInNewWindow(tab.Summary, onShow: tab.IsOpening ? null : tab.Detail);
    }

    // ── Tab strip keyboard navigation (issue 52 Bug 1) ─────────────────────────

    // True while code, not the user, changes which tab the strip has selected.
    private bool _settingStripSelection;

    // Incremented at the start of every OnActiveTabChangedAsync invocation so that
    // concurrent calls can detect they've been superseded and bail out after each await.
    private int _tabChangedVersion;

    /// <summary>The tab the user is on in the strip, which need not be the active one.</summary>
    private TabSessionViewModel? FocusedStripTab() =>
        TabStrip.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as FrameworkElement)?.DataContext as TabSessionViewModel : null;

    /// <summary>Shows the tab the arrow keys went to. False when the user isn't on one, or it is the active tab.</summary>
    private bool ChooseFocusedStripTab()
    {
        if (FocusedStripTab() is not { } tab || ReferenceEquals(tab, _vm.ActiveTab)) return false;
        _vm.ActiveTab = tab;
        return true;
    }

    // A move can make a new item for the tab, which leaves focus behind.
    private void MoveTab(Action<TabSessionViewModel?> move)
    {
        var tab = FocusedStripTab();
        move(tab);
        if (tab == null) return;
        TabStrip.UpdateLayout();
        if (ReferenceEquals(FocusedStripTab(), tab)) return;
        (TabStrip.ItemContainerGenerator.ContainerFromItem(tab) as ListBoxItem)?.Focus();
    }

    /// <summary>The tab a command acts on: the one the user is on in the strip, or else the active one.</summary>
    private TabSessionViewModel? TabForCommands() => FocusedStripTab() ?? _vm.ActiveTab;

    /// <summary>With no tab active, focus goes to the first: on the strip itself the keys would have no tab to act on.</summary>
    private void FocusTabStrip()
    {
        SelectActiveTabInStrip();
        if (_vm.ActiveTab != null) TabStrip.Focus();
        else FocusActiveTabStripItem();
    }

    private void FocusActiveTabStripItem()
    {
        // No tab is active while a message opened from the list is on show. Going to the strip doesn't choose one.
        var idx = _vm.ActiveTab is { } active ? Math.Max(TabStrip.Items.IndexOf(active), 0) : 0;
        if (idx >= TabStrip.Items.Count) return;
        if (TabStrip.ItemContainerGenerator.ContainerFromIndex(idx) is ListBoxItem item)
        {
            TabStrip.ScrollIntoView(TabStrip.Items[idx]);
            item.Focus();
        }
    }

    private void TabStrip_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Left:
                SelectAdjacentTab(-1);
                e.Handled = true;
                break;
            case Key.Right:
                SelectAdjacentTab(+1);
                e.Handled = true;
                break;
            case Key.Up:
            case Key.Down:
                e.Handled = true;
                break;
            // On a tab itself. On its close button they are the button's, and close the tab.
            case Key.Return or Key.Space when e.OriginalSource is not Button:
                if (!ChooseFocusedStripTab() && _vm.ActiveTab != null) _ = OnActiveTabChangedAsync();
                e.Handled = true;
                break;
        }
    }

    // Arrow navigation within the tab strip. Stops are: tab item, close button (if visible), next tab item, ...
    // PreviewKeyDown fires on the ListBox even when focus is inside a child (e.g. the close button),
    // so this method handles both cases.
    private void SelectAdjacentTab(int delta)
    {
        var focused = Keyboard.FocusedElement as UIElement;
        var isOnClose = focused is Button;

        // Find the ListBoxItem that currently owns focus.
        DependencyObject? walk = focused;
        ListBoxItem? currentItem = null;
        while (walk != null)
        {
            if (walk is ListBoxItem lbi) { currentItem = lbi; break; }
            walk = System.Windows.Media.VisualTreeHelper.GetParent(walk);
        }
        var currentIdx = currentItem != null
            ? TabStrip.ItemContainerGenerator.IndexFromContainer(currentItem)
            : TabStrip.SelectedIndex;
        if (currentIdx < 0) { FocusActiveTabStripItem(); return; }   // on the bare strip, with no tab active

        if (delta > 0) // Right
        {
            if (!isOnClose)
            {
                // Try the close button of the current tab first.
                var closeBtn = FindTabCloseButton(currentIdx);
                if (closeBtn != null) { closeBtn.Focus(); return; }
            }
            // Move to the next tab item.
            var nextIdx = currentIdx + 1;
            if (nextIdx >= TabStrip.Items.Count) return;
            SelectInStrip(() => TabStrip.SelectedIndex = nextIdx);
            (TabStrip.ItemContainerGenerator.ContainerFromIndex(nextIdx) as ListBoxItem)?.Focus();
        }
        else // Left
        {
            if (isOnClose)
            {
                // Back to the tab item itself.
                currentItem?.Focus();
                return;
            }
            // Move to the previous tab. Land on its close button if it has one.
            var prevIdx = currentIdx - 1;
            if (prevIdx < 0) return;
            SelectInStrip(() => TabStrip.SelectedIndex = prevIdx);
            var prevItem = TabStrip.ItemContainerGenerator.ContainerFromIndex(prevIdx) as ListBoxItem;
            var prevClose = prevItem != null ? FindTabCloseButton(prevIdx) : null;
            if (prevClose != null) prevClose.Focus();
            else prevItem?.Focus();
        }
    }

    private Button? FindTabCloseButton(int tabIndex)
    {
        if (TabStrip.ItemContainerGenerator.ContainerFromIndex(tabIndex) is not ListBoxItem item)
            return null;
        return FindVisualDescendant<Button>(item, b => b.IsVisible);
    }

    private static T? FindVisualDescendant<T>(DependencyObject parent, Func<T, bool>? predicate = null)
        where T : DependencyObject
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T match && (predicate == null || predicate(match))) return match;
            var found = FindVisualDescendant<T>(child, predicate);
            if (found != null) return found;
        }
        return null;
    }

    // Left without choosing, the strip shows which tab is active again.
    private void TabStrip_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!IsInTabStrip(e.NewFocus)) SelectActiveTabInStrip();
    }

    private bool IsInTabStrip(object? focused) =>
        focused is System.Windows.Media.Visual at && (ReferenceEquals(at, TabStrip) || TabStrip.IsAncestorOf(at));

    private void TabStrip_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Back from a menu or another window, the tab the user is on is the selected one again.
        if (FocusedStripTab() is { } tab) SelectInStrip(() => TabStrip.SelectedItem = tab);
        // The keys are said on arrival, not at every arrow key. Focus from something no longer in the window comes
        // from a tab that was closed here.
        if (IsInTabStrip(e.OldFocus) || e.OldFocus is System.Windows.Media.Visual old && PresentationSource.FromVisual(old) is null) return;
        AccessibilityHelper.Announce(
            this,
            "Ctrl+Tab for next tab, Ctrl+Shift+Tab for previous, Ctrl+W to close.",
            category: AnnouncementCategory.Hint);
    }

    // ── Folder context menu handlers ─────────────────────────────────────────

    // Walks up through submenus (Reorder, #1058) to the context menu and the tree item it opened on.
    internal static FolderTreeNode? GetContextMenuFolderNode(object sender)
    {
        object? current = sender as MenuItem;
        while (current is MenuItem item) current = item.Parent;
        return ((current as ContextMenu)?.PlacementTarget as TreeViewItem)?.DataContext as FolderTreeNode;
    }

    private async void FolderContextMenu_NewFolder_Click(object sender, RoutedEventArgs e)
        => await CreateFolderUnderNodeAsync(GetContextMenuFolderNode(sender));

    // Entry point for the New Folder command (menu / Command Palette / customizable hotkey).
    // Uses the folder tree's current selection so the same "create under here" behaviour as the
    // context menu is reachable without a mouse — the context menu was the only path before, which
    // left folder creation undiscoverable for keyboard and screen-reader users (issue #250).
    private async Task NewFolderFromSelectionAsync()
        => await CreateFolderUnderNodeAsync(FolderList.SelectedItem as FolderTreeNode);

    private async Task CreateFolderUnderNodeAsync(FolderTreeNode? node)
    {
        // Determine the parent: a header node (account) creates at root; a folder node creates
        // beneath it. With no folder-tree selection, fall back to the selected account's root.
        // A view standing in the tree — the account's All Mail, say — is no folder to create in, so
        // it creates at its account's root, as the header above it does (#794). A view's FullName
        // starts with NUL, which no real folder name can.
        var parentFolder = node is { IsHeader: false } ? node.Folder : null;
        Guid? viewAccount = null;
        if (parentFolder is { FullName.Length: > 0 } && parentFolder.FullName[0] == '\0')
        {
            // A view across every account (All Inboxes, say) belongs to none of them, and falling back
            // to whichever account was last selected would put the folder somewhere the user never
            // chose. Say what is needed instead.
            if (parentFolder.AccountId == Guid.Empty)
            {
                // A saved view can cover one account or several, so it is not said to cover every one (#1102).
                Report(_vm.SavedViewForNode(node) != null
                    ? $"'{node!.Label}' is a saved view, not a folder. Choose an account or a folder to create the folder in."
                    : $"'{node!.Label}' covers every account. Choose an account or a folder to create the folder in.");
                return;
            }
            viewAccount  = parentFolder.AccountId;
            parentFolder = null;
        }
        var accountId    = parentFolder?.AccountId
                          ?? viewAccount
                          ?? (node != null ? _vm.Accounts.FirstOrDefault(a => a.AccountLabel == node.Label)?.Id : null)
                          ?? _vm.SelectedAccount?.Id;
        if (accountId == null || accountId == Guid.Empty) return;

        var dlg = new NewFolderDialog
        {
            Owner = this,
            ParentFolderName = parentFolder?.DisplayName
                               ?? (viewAccount is { } va ? _vm.Accounts.FirstOrDefault(a => a.Id == va)?.AccountLabel : null)
                               ?? node?.Label ?? string.Empty
        };
        if (SafeModal.ShowDialog(dlg) != true) return;

        await _vm.CreateFolderAndRefreshAsync(accountId.Value, parentFolder?.FullName, dlg.FolderName);
    }

    // ── Move / copy folder (issue #431) ───────────────────────────────────────
    // The context menu is attached to every folder-tree item, including the virtual nodes, so both
    // handlers have to reject a node that is not a real server folder before anything else. The
    // check is the one FolderContextMenu_SetArchive_Click uses: the aggregate views (All Inboxes,
    // All Mail, …) carry no AccountId, and a per-account "All Mail" node carries a real AccountId
    // with a \0-prefixed sentinel FullName that no server would accept. Left unguarded, the first
    // reports "no other folder in this account" (untrue — it is not a folder at all) and the second
    // opens a full picker and fails at the server.
    private bool IsMovableFolder(FolderTreeNode? node, string verb)
    {
        if (node is { IsHeader: false, Folder: { } folder } &&
            folder.AccountId != Guid.Empty &&
            folder.FullName.Length > 0 && folder.FullName[0] != '\0')
            return true;

        // Say why. Silently ignoring a menu item the user just activated is the dead end this whole
        // change is about; a header is the only case the user can reasonably predict.
        if (node is { IsHeader: false })
            Report($"'{node.Label}' is a view, not a folder, so there is nothing to {verb}.");
        return false;
    }

    /// <summary>
    /// Refuses to move or delete a folder the account cannot do without — a POP3 account's built-in
    /// four (#794). Whether the folder can be managed, and how the refusal reads, both come from the
    /// ViewModel (<see cref="MainViewModel.FolderCrudRefusal"/>) — this is only the reporting. Same
    /// contract as <see cref="IsMovableFolder"/>: say why, rather than ask for a confirmation and then
    /// surface the backend's refusal as "Failed to delete folder".
    /// </summary>
    private bool CanManageFolder(MailFolderModel folder, string verb)
    {
        if (_vm.FolderCrudRefusal(folder, verb) is not { } refusal) return true;
        Report(refusal);
        return false;
    }

    // Status bar and one announcement, as a Result: setting StatusText as well as announcing said it
    // twice, since a StatusText change is spoken too (#1365).
    private void Report(string message) => _vm.ReportResult(message);

    private async void FolderContextMenu_MoveFolder_Click(object sender, RoutedEventArgs e)
    {
        var node = GetContextMenuFolderNode(sender);
        if (!IsMovableFolder(node, "move")) return;
        if (!CanManageFolder(node!.Folder!, "moved")) return;

        if (_vm.CachedFolders.Count == 0) return;
        var picker = FolderPickerWindow.ForFolderMoveCopy(
            _vm.Accounts, _vm.CachedFolders, node!.Folder!, "Move Folder To", PickerRenameSupport());
        if (picker == null)
        {
            Report($"There is no other folder in this account to move '{node.Label}' into.");
            return;
        }
        picker.Owner = this;
        var pickerOpened = SafeModal.ShowDialog(picker);
        _vm.CommitPendingFolderTreeRebuild(); // apply a folder created inside the picker, even on cancel (no-op otherwise)
        if (pickerOpened != true || (picker.SelectedFolder == null && !picker.SelectedAccountRoot)) return;

        // A null folder with SelectedAccountRoot is the top level of the account (#954).
        await _vm.MoveFolderToAsync(node, picker.SelectedAccountRoot ? null : picker.SelectedFolder);
    }

    private async void FolderContextMenu_CopyFolder_Click(object sender, RoutedEventArgs e)
    {
        var node = GetContextMenuFolderNode(sender);
        if (!IsMovableFolder(node, "copy")) return;

        if (_vm.CachedFolders.Count == 0) return;
        var picker = FolderPickerWindow.ForFolderMoveCopy(
            _vm.Accounts, _vm.CachedFolders, node!.Folder!, "Copy Folder To", PickerRenameSupport());
        if (picker == null)
        {
            Report($"There is no other folder in this account to copy '{node.Label}' into.");
            return;
        }
        picker.Owner = this;
        var pickerOpened = SafeModal.ShowDialog(picker);
        _vm.CommitPendingFolderTreeRebuild(); // apply a folder created inside the picker, even on cancel (no-op otherwise)
        if (pickerOpened != true || (picker.SelectedFolder == null && !picker.SelectedAccountRoot)) return;

        // A null folder with SelectedAccountRoot is the top level of the account (#954).
        await _vm.CopyFolderToAsync(node, picker.SelectedAccountRoot ? null : picker.SelectedFolder);
    }

    private async void FolderContextMenu_DeleteFolder_Click(object sender, RoutedEventArgs e)
        => await DeleteTreeItemAsync(GetContextMenuFolderNode(sender));

    /// <summary>
    /// Every way into Delete from the folder tree comes through here (#1102). A saved view is deleted
    /// as a view; anything else that is not a real folder (a heading, an account, All Inboxes, a POP3
    /// account's built-in folder) is refused with the reason, in the same OK box as the view model's
    /// own refusals (Inbox, Trash), before a confirmation is asked and before anything reaches the
    /// mail backend.
    /// </summary>
    private async Task DeleteTreeItemAsync(FolderTreeNode? node)
    {
        if (_vm.SavedViewForNode(node) is { } view)
        {
            await DeleteTreeNodeWithFocusAsync(node!, () => _vm.DeleteSavedViewAsync(view), landLast: true);
            return;
        }
        if (_vm.DeleteFolderRefusal(node) is { } refusal)
        {
            _vm.RefuseFolderDelete(refusal);
            return;
        }
        await DeleteFolderWithFocusAsync(node!);
    }

    // ── Archive folder assignment (issue #318) ────────────────────────────────
    // Per-account, no global archive folder. "Set as Archive Folder" stores the folder's FullName on
    // its account; "Use Automatic Archive Folder" clears it so QuickMail falls back to the server's
    // flagged Archive folder. Both are keyboard-reachable from the folder tree context menu.
    // async void: the VM returns the All Archive reload when that aggregate is displayed, so the
    // list stops showing the previous archive's messages. Nothing waits on these handlers.
    private async void FolderContextMenu_SetArchive_Click(object sender, RoutedEventArgs e)
    {
        var node = GetContextMenuFolderNode(sender);
        if (node is null || node.IsHeader || node.Folder is not { } folder ||
            folder.AccountId == Guid.Empty || folder.FullName.Length == 0 || folder.FullName[0] == '\0')
        {
            // Said rather than ignored (#1102): a saved view or a heading is no folder to file into.
            if (node != null)
                ReportResult($"'{node.Label}' is not a folder, so it cannot be the Archive folder.");
            return;
        }
        var reload = _vm.SetArchiveFolderAsync(folder.AccountId, folder.FullName);
        AccessibilityHelper.Announce(this,
            $"{folder.DisplayName} set as the Archive folder for this account.",
            category: AnnouncementCategory.Result);
        await reload;
    }

    private async void FolderContextMenu_ClearArchive_Click(object sender, RoutedEventArgs e)
    {
        var node = GetContextMenuFolderNode(sender);
        if (node?.Folder is not { } folder || folder.AccountId == Guid.Empty)
        {
            // A saved view, All Inboxes or a heading names no one account whose Archive folder
            // could change (#1102). Said rather than ignored.
            if (node != null)
                ReportResult("Choose a folder in the account whose Archive folder you want to change.");
            return;
        }
        var reload = _vm.SetArchiveFolderAsync(folder.AccountId, null);
        AccessibilityHelper.Announce(this,
            "This account will use its automatic Archive folder.",
            category: AnnouncementCategory.Result);
        await reload;
    }

    // ── Startup folder (#516) ────────────────────────────────────────────────

    private void FolderContextMenu_SetStartupFolder_Click(object sender, RoutedEventArgs e)
        => Report(_vm.SetStartupFolder(GetContextMenuFolderNode(sender)));

    private void FolderContextMenu_ClearStartupFolder_Click(object sender, RoutedEventArgs e)
        => Report(_vm.ClearStartupFolder());

    // Selection-based twins. The context menu must never be the only way to reach an action
    // (issue #250) — these are what the command palette and any user-assigned hotkey invoke.
    private void SetStartupFolderFromSelection()
        => Report(_vm.SetStartupFolder(FolderList.SelectedItem as FolderTreeNode));

    // ── Hidden folders (#963) ────────────────────────────────────────────────

    private void FolderContextMenu_HideFolder_Click(object sender, RoutedEventArgs e)
        => HideFolderWithFocus(GetContextMenuFolderNode(sender), fromFolderTree: true);

    private void FolderContextMenu_ShowHiddenFolders_Click(object sender, RoutedEventArgs e)
        => Report(_vm.ShowAllHiddenFolders());

    private void MenuHideFolder_Click(object sender, RoutedEventArgs e) => HideSelectedFolder();

    private void MenuShowHiddenFolders_Click(object sender, RoutedEventArgs e)
        => Report(_vm.ShowAllHiddenFolders());

    // The Folder menu and Command Palette entry: the tree's selection, or the open folder. Whether
    // focus is put back in the tree depends on whether the user was standing in it — the window's
    // logical focus survives the menu bar and the palette taking keyboard focus for a moment.
    private void HideSelectedFolder()
        => HideFolderWithFocus(CurrentFolderNode(), IsFolderTreeLogicallyFocused());

    // Hides the folder and, when the user is in the tree, lands focus on the folder above it — the
    // item that had focus is removed with the folder, the same situation as Delete Folder.
    private void HideFolderWithFocus(FolderTreeNode? node, bool fromFolderTree)
    {
        if (_vm.HideFolderRefusal(node) is { } refusal)
        {
            Report(refusal);
            return;
        }

        var visibleBefore = FlattenVisibleFolderNodes(_vm.FolderTree).ToList();
        var landing = HideLandingNode(visibleBefore, node!);
        // Where FolderList_GotKeyboardFocus lands if the removed item still held focus (#719). Set
        // before the hide, because the item goes during the rebuild.
        if (_folderTreeSpot is { } spot && ReferenceEquals(spot.Node, node))
            _folderTreeSpot = spot with { Above = landing };

        Report(_vm.HideFolder(node));
        AccessibilityHelper.Announce(this, MainViewModel.HiddenFoldersHint, category: AnnouncementCategory.Hint);

        // A saved view's copy of the folder stays where it is, and so does focus.
        if (!fromFolderTree || IsInFolderTree(node!)) return;

        // The prediction can only miss toward something that is gone; walk on up if it did.
        if (landing != null && !IsInFolderTree(landing))
            landing = visibleBefore.Take(Math.Max(0, visibleBefore.FindIndex(n => ReferenceEquals(n, node))))
                                   .LastOrDefault(IsInFolderTree);
        if (landing == null) return;
        // Queued behind the menu or palette closing, which restores focus to where it was taken
        // from: the item that no longer exists.
        Dispatcher.InvokeAsync(() => FocusTreeItem(FolderList, landing), DispatcherPriority.Input);
    }

    // The node above `node` that will still be in the tree once it is hidden. Path segments that hold
    // `node` are skipped: the builder drops a segment that hiding leaves empty, and landing on one
    // that is about to vanish loses focus entirely.
    internal static FolderTreeNode? HideLandingNode(List<FolderTreeNode> visible, FolderTreeNode node)
    {
        var index = visible.FindIndex(n => ReferenceEquals(n, node));
        for (int i = index - 1; i >= 0; i--)
        {
            var candidate = visible[i];
            if (candidate.Folder == null && !candidate.IsHeader && ContainsNode(candidate, node)) continue;
            return candidate;
        }
        return null;

        static bool ContainsNode(FolderTreeNode parent, FolderTreeNode target) =>
            parent.Children.Any(c => ReferenceEquals(c, target) || ContainsNode(c, target));
    }

    // ── Rename Folder (#1083) ────────────────────────────────────────────────

    // Modeless and unowned (see RenameFolderWindow), so tracked here: one at a time, brought forward
    // rather than opened twice, and closed with this window.
    private RenameFolderWindow? _renameFolderWindow;

    private void FolderContextMenu_RenameFolder_Click(object sender, RoutedEventArgs e)
        => OpenRenameFolder(GetContextMenuFolderNode(sender), fromFolderTree: true);

    private void MenuRenameFolder_Click(object sender, RoutedEventArgs e) => RenameSelectedFolder();

    // F2, the Command Palette and the Folder menu: the tree's selection when the user is in the tree,
    // otherwise the folder whose messages are showing — the rule Favorite Folder follows.
    private void RenameSelectedFolder()
    {
        var node = FavoriteTarget(out var inTree);
        OpenRenameFolder(node, inTree);
    }

    /// <summary>
    /// Opens the Rename Folder window on <paramref name="node"/>, or says why it cannot be renamed.
    /// After a rename, focus lands on the renamed folder in the tree when the user came from the
    /// tree, where its new name is read as focus arrives; otherwise it goes back where it was.
    /// </summary>
    private void OpenRenameFolder(FolderTreeNode? node, bool fromFolderTree)
    {
        if (_vm.RenameFolderRefusal(node) is { } refusal)
        {
            ReportResult(refusal);
            return;
        }
        if (_renameFolderWindow is { } open)
        {
            open.Activate();
            return;
        }

        var folder = node!.Folder!;
        var rootKey = FolderTreeRootKeyOf(node);
        // Logical focus, which survives the menu bar and the palette taking keyboard focus.
        var previousFocus = FocusManager.GetFocusedElement(this);

        var vm = new RenameFolderViewModel(folder.DisplayName, name => _vm.RenameFolderAsync(folder, name));
        var window = new RenameFolderWindow(vm);
        _renameFolderWindow = window;
        window.Closed += (_, _) =>
        {
            _renameFolderWindow = null;
            var result = window.Result;
            // Queued behind the folder tree's own catching up after the rebuild (the FolderTree
            // handler's selection sync), so this has the last word on where focus is.
            Dispatcher.InvokeAsync(() =>
            {
                Activate();
                if (fromFolderTree)
                {
                    var landOn = result?.Rename is { } rename
                        ? new MailFolderModel { AccountId = rename.AccountId, FullName = rename.NewFullName }
                        : folder;
                    if (!FocusFolderInTree(landOn, rootKey)) FolderList.Focus();
                }
                else
                {
                    (previousFocus is DependencyObject d && GetWindow(d) == this ? previousFocus : MessageList).Focus();
                }

                // What else changed, after focus, so it is not cut off by the folder's name being read.
                if (result is { Succeeded: true, Announcement.Length: > 0 } done)
                    Dispatcher.InvokeAsync(
                        () => AccessibilityHelper.Announce(this, done.Announcement, category: AnnouncementCategory.Result),
                        DispatcherPriority.ContextIdle);
            }, DispatcherPriority.Input);
        };
        window.Show();
        window.Activate();
    }

    /// <summary>
    /// Selects and focuses <paramref name="folder"/> in the folder tree, expanding the branch it is in,
    /// in the same top-level part of the tree the user was in — a favorite's copy in Favorites, say,
    /// rather than the folder under its account. Returns false when it is not in the tree.
    /// </summary>
    private bool FocusFolderInTree(MailFolderModel folder, string? rootKey)
    {
        if (_vm.FolderTree is not { } roots) return false;
        var scope = rootKey == null
            ? null
            : roots.FirstOrDefault(r => string.Equals(FolderTreeRootKey(r), rootKey, StringComparison.Ordinal));
        IEnumerable<FolderTreeNode> search = scope != null ? new[] { scope } : roots;
        if (TreeViewFocusHelper.FindFolderTreeNode(search, folder) == null) search = roots;

        if (!TreeViewFocusHelper.FindAndExpandFolderPath(search, folder)) return false;
        FolderList.UpdateLayout();
        if (TreeViewFocusHelper.FindFolderTreeNode(search, folder) is not { } node) return false;
        FocusTreeItem(FolderList, node);
        return true;
    }

    // Which top-level item of the folder tree holds the node: an account, or a section.
    private string? FolderTreeRootKeyOf(FolderTreeNode node)
    {
        if (_vm.FolderTree is not { } roots) return null;
        foreach (var root in roots)
            if (ReferenceEquals(root, node) || ContainsNode(root, node)) return FolderTreeRootKey(root);
        return null;

        static bool ContainsNode(FolderTreeNode parent, FolderTreeNode target) =>
            parent.Children.Any(c => ReferenceEquals(c, target) || ContainsNode(c, target));
    }

    private static string FolderTreeRootKey(FolderTreeNode root) =>
        root.SectionKey ?? (root.AccountId is { } id ? id.ToString("N") : root.Label);

    /// <summary>
    /// What a folder picker needs to rename in place (#1083). The picker is modal, so the rename defers
    /// the main window's catching up until it closes — every picker's caller then runs
    /// <see cref="MainViewModel.CommitPendingFolderTreeRebuild"/>. <paramref name="visibleOnly"/> keeps
    /// hidden folders out of a picker that leaves them out (Go to Folder, #963) when it rebuilds.
    /// </summary>
    private FolderRenameSupport PickerRenameSupport(bool visibleOnly = false) => new(
        folder => _vm.RenameFolderRefusal(folder),
        async (folder, name) =>
        {
            var result = await _vm.RenameFolderAsync(folder, name, insideModal: true);
            if (visibleOnly && result.AccountFolders is { } all && result.Rename is { } rename &&
                _vm.ResolveAccountById(rename.AccountId) is { } account)
                result = result with { AccountFolders = FolderTreeBuilder.VisibleFolders(all, account.HiddenFolders) };
            return result;
        });

    /// <summary>
    /// A result in the status bar, said once as a Result. <see cref="Report"/> sets the status text
    /// the ordinary way, which speaks it as Status as well.
    /// </summary>
    private void ReportResult(string message)
    {
        _vm.SetStatusWithoutSpeaking(message);
        AccessibilityHelper.Announce(this, message, category: AnnouncementCategory.Result);
    }

    // Queued rather than run in the event: it is raised while the dialog's loop is still unwinding.
    // Skipped while another modal is still open (a palette over Settings, say); that one's own end
    // brings it back here.
    private void OnLeaveThreadModal(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!ComponentDispatcher.IsThreadModal) _vm.CommitPendingFolderTreeRebuild();
        }));

    /// <summary>Follows a folder renamed anywhere (#1083) in the windows that hold folder names of their own.</summary>
    private void OnLoadedMessagesRenamed(FolderRename rename)
    {
        foreach (var w in _openMessageWindows.ToList())
            w.ApplyFolderRename(rename);
    }

    private void OnFolderRenamed(FolderRename rename)
    {
        _rulesVm?.ApplyFolderRenameAsync(rename).LogFaults("Rules window: follow folder rename");
    }

    // ── Calendar context menu handlers (issue #497) ──────────────────────────

    private void CalendarContextMenu_SetDefault_Click(object sender, RoutedEventArgs e)
        => Report(_vm.SetDefaultCalendar(GetContextMenuFolderNode(sender)));

    private void CalendarContextMenu_ClearDefault_Click(object sender, RoutedEventArgs e)
        => Report(_vm.ClearDefaultCalendar());

    private void MenuImportCalendarFile_Click(object sender, RoutedEventArgs e)
        => _vm.CalendarVm?.ImportIcsCommand.Execute(null);

    // Entry point for the calendar.setDefaultCalendar command (Command Palette / customizable
    // hotkey), acting on the folder tree's selection. The context menu must not be the only way in:
    // that is the dead end #250 filed against folder creation.
    private void SetDefaultCalendarFromSelection()
        => Report(_vm.SetDefaultCalendar(FolderList.SelectedItem as FolderTreeNode));

    // ── Arranging the folder tree (#1058) ─────────────────────────────────────────

    // Where the move commands act: the Accounts list, or the folder tree.
    private bool IsArrangeScope() => AccountList.IsKeyboardFocusWithin || FolderList.IsKeyboardFocusWithin;

    // A menu or the toolbar, which borrow keyboard focus and leave the window's logical focus alone:
    // each is a focus scope of its own.
    private bool IsInMenuOrToolbar(object? focused) =>
        focused is DependencyObject element && FocusManager.GetFocusScope(element) is { } scope && !ReferenceEquals(scope, this);

    // The folder tree has keyboard focus, or had it when the menu bar or the Command Palette took it
    // for a moment: the window's logical focus survives both. The message body is checked first:
    // while the WebView2 has focus WPF reports nothing focused, and the window's logical focus can
    // still name the tree item the user left (#672). While a command is being asked for, where it was
    // asked from is recorded, and that settles it (#1278).
    private bool IsFolderTreeLogicallyFocused() =>
        _origin.Current is { } place ? place == FocusPlace.FolderTree :
        !IsMessageBodyFocused &&
        (FolderList.IsKeyboardFocusWithin ||
         (FocusManager.GetFocusedElement(this) is DependencyObject logical && IsDescendantOf(FolderList, logical)));

    // The move commands: in the Accounts list, today's account move; in the folder tree (or a palette
    // opened from it), the tree's selection; anywhere else, the account selected in the Accounts list.
    private void MoveSelected(TreeMove move, Func<AccountModel?, string> moveAccount)
    {
        if (!AccountList.IsKeyboardFocusWithin && IsFolderTreeLogicallyFocused())
            MoveTreeNode(FolderList.SelectedItem as FolderTreeNode, move);
        else
            MoveSelectedAccount(moveAccount);
    }

    private void FolderTreeReorder_MoveUp_Click(object sender, RoutedEventArgs e)
        => MoveTreeNode(GetContextMenuFolderNode(sender), TreeMove.Up);

    private void FolderTreeReorder_MoveDown_Click(object sender, RoutedEventArgs e)
        => MoveTreeNode(GetContextMenuFolderNode(sender), TreeMove.Down);

    private void FolderTreeReorder_MoveToStart_Click(object sender, RoutedEventArgs e)
        => MoveTreeNode(GetContextMenuFolderNode(sender), TreeMove.ToStart);

    private void FolderTreeReorder_MoveToEnd_Click(object sender, RoutedEventArgs e)
        => MoveTreeNode(GetContextMenuFolderNode(sender), TreeMove.ToEnd);

    // Runs the move, reports where the item landed, and puts keyboard focus back on it. The move is a
    // Move inside the live collection, which regenerates the item's TreeViewItem, so without the
    // re-focus the user is left on a container that no longer exists. Queued behind a menu or the
    // palette closing, which restore focus to where it was taken from.
    private void MoveTreeNode(FolderTreeNode? node, TreeMove move)
    {
        Report(_vm.MoveFolderTreeNode(node, move));
        if (node == null || !IsInFolderTree(node)) return;
        Dispatcher.InvokeAsync(() => FocusTreeItem(FolderList, node), DispatcherPriority.Input);
    }

    // ── Favorite folders (#1056) ─────────────────────────────────────────────────

    private void FolderContextMenu_ToggleFavorite_Click(object sender, RoutedEventArgs e)
        => ToggleFavoriteWithFocus(GetContextMenuFolderNode(sender), fromFolderTree: true);

    private void MenuToggleFavorite_Click(object sender, RoutedEventArgs e) => ToggleFavoriteFromSelection();

    // Each time the menu opens, so the platform reports whether the folder is a favorite. Clicking a
    // checkable item toggles its own check even when the toggle is refused, so the state is always
    // re-derived here rather than left from last time.
    private void FolderContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var node = (menu.PlacementTarget as TreeViewItem)?.DataContext as FolderTreeNode;
        var isView = _vm.SavedViewForNode(node) != null;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag as string == "favoriteFolder") item.IsChecked = _vm.IsFavoriteFolder(node);
            // On a saved view, Delete deletes the view (#1102), so the item says so.
            if (item.Tag as string == "deleteFolder")
            {
                item.Header = isView ? "_Delete View" : "_Delete Folder";
                System.Windows.Automation.AutomationProperties.SetName(item, isView ? "Delete View" : "Delete Folder");
            }
        }
    }

    private void FolderMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        // Raised for nested submenus too; only the Folder menu's own opening matters.
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        MenuFavoriteFolderItem.IsChecked = _vm.IsFavoriteFolder(FavoriteTarget(out _));
    }

    // The Folder menu, the Command Palette and Ctrl+D act on the tree's selection when the user is in
    // the tree, and otherwise on the folder whose messages are on screen.
    private void ToggleFavoriteFromSelection()
        => ToggleFavoriteWithFocus(FavoriteTarget(out var inTree), inTree);

    private FolderTreeNode? FavoriteTarget(out bool inTree)
    {
        inTree = IsFolderTreeLogicallyFocused();
        if (inTree) return FolderList.SelectedItem as FolderTreeNode;
        return _vm.SelectedFolder is { } open && _vm.FolderTree is { } tree
            ? TreeViewFocusHelper.PreferredFolderTreeNode(tree, FolderList.SelectedItem as FolderTreeNode, open)
            : null;
    }

    // Toggles the favorite. Removing it while standing on its copy in Favorites takes that item out
    // of the tree, so focus lands on the item above — the previous favorite, or the heading — or,
    // when the heading goes with it, the nearest item above that survives: the Hide Folder rule.
    private void ToggleFavoriteWithFocus(FolderTreeNode? node, bool fromFolderTree)
    {
        if (_vm.FavoriteFolderRefusal(node) is { } refusal)
        {
            Report(refusal);
            return;
        }

        var leaving = fromFolderTree && _vm.IsInFavoritesGroup(node!) && _vm.IsFavoriteFolder(node);
        var visibleBefore = leaving ? FlattenVisibleFolderNodes(_vm.FolderTree).ToList() : [];
        var index = visibleBefore.FindIndex(n => ReferenceEquals(n, node));
        var landing = index > 0 ? visibleBefore[index - 1] : null;
        // Where FolderList_GotKeyboardFocus lands if the removed item still held focus (#719).
        if (leaving && _folderTreeSpot is { } spot && ReferenceEquals(spot.Node, node))
            _folderTreeSpot = spot with { Above = landing };

        Report(_vm.ToggleFavoriteFolder(node));

        if (!leaving || IsInFolderTree(node!)) return;
        if (landing != null && !IsInFolderTree(landing))
            landing = visibleBefore.Take(Math.Max(0, index)).LastOrDefault(IsInFolderTree);
        landing ??= _vm.FolderTree?.FirstOrDefault();
        if (landing == null) return;
        Dispatcher.InvokeAsync(() => FocusTreeItem(FolderList, landing), DispatcherPriority.Input);
    }

    // ── Account order ────────────────────────────────────────────────────────────

    private void AccountContextMenu_MoveUp_Click(object sender, RoutedEventArgs e)
        => MoveSelectedAccount(_vm.MoveAccountUp);

    private void AccountContextMenu_MoveDown_Click(object sender, RoutedEventArgs e)
        => MoveSelectedAccount(_vm.MoveAccountDown);

    private void AccountContextMenu_MoveToStart_Click(object sender, RoutedEventArgs e)
        => MoveSelectedAccount(_vm.MoveAccountToStart);

    private void AccountContextMenu_MoveToEnd_Click(object sender, RoutedEventArgs e)
        => MoveSelectedAccount(_vm.MoveAccountToEnd);

    // Runs the move, reports the outcome ("Moved above Work."), and puts keyboard focus back on the
    // row that moved. The re-focus is not optional: ObservableCollection.Move regenerates the
    // ListBoxItem containers, so without it the user is dropped out of the list after one Alt+Up
    // and cannot press it again.
    private void MoveSelectedAccount(Func<AccountModel?, string> move)
    {
        var account = AccountList.SelectedItem as AccountModel;
        Report(move(account));
        if (account == null) return;

        // Queued so the moved row has its new container; ListRowFocus scrolls it into view.
        Dispatcher.InvokeAsync(() => ListRowFocus.FocusRow(AccountList, account), DispatcherPriority.Input);
    }

    // Deletes the folder and lands focus on the folder above. The VM usually splices the node out of
    // the tree in place, so the captured neighbour stays valid; but deleting a favorite (#1056)
    // rebuilds the tree to take out its other copy, which can remove the neighbour too — the
    // Favorites heading when the last favorite goes, or a favorite inside the deleted folder. Then
    // land on the nearest item above that survived, else the first item in the tree.
    private Task DeleteFolderWithFocusAsync(FolderTreeNode node)
        => DeleteTreeNodeWithFocusAsync(node, () => _vm.DeleteFolderAsync(node));

    // The focus half of the above, shared with deleting a saved view (#1102), whose rebuild of the
    // tree can take the neighbour with it the same way: the view's "— All" entry goes with the view.
    //
    // <paramref name="landLast"/>: deleting a view rebuilds the tree and, when the view was showing,
    // changes the open folder; each of those queues a tree-selection sync at Input priority, and a
    // selection in a focused tree takes focus. Landing is then queued behind them, so it is the last
    // word rather than racing them. (Who owns focus after a node leaves the tree is spread over
    // several handlers; this keeps the view delete from adding a race, it does not unify them.)
    private async Task DeleteTreeNodeWithFocusAsync(FolderTreeNode node, Func<Task<bool>> delete, bool landLast = false)
    {
        var visibleBefore = FlattenVisibleFolderNodes(_vm.FolderTree).ToList();
        var index = visibleBefore.FindIndex(n => ReferenceEquals(n, node));
        var above = FindVisibleFolderNodeAbove(node);
        // Where FolderList_GotKeyboardFocus lands when the node's item is removed with focus on it
        // (#719). Refreshed here so both land on this node, not on one taken when focus arrived.
        if (_folderTreeSpot is { } spot && ReferenceEquals(spot.Node, node))
            _folderTreeSpot = spot with { Above = above };
        // Only move focus if the delete actually happened — a cancelled confirmation must leave the
        // user where they were.
        if (!await delete()) return;

        void Land()
        {
            // Deleting the view on screen leaves it, which can mean a fetch from the server before
            // the delete returns. If the user has gone on meanwhile (F6 to the message list, say),
            // focus stays where they put it (#1102; #1219 is about one owner for tree focus).
            if (landLast && !FolderList.IsKeyboardFocusWithin &&
                Keyboard.FocusedElement is not null && !ReferenceEquals(Keyboard.FocusedElement, this))
                return;
            var target = above;
            if (target != null && !IsInFolderTree(target))
                target = visibleBefore.Take(Math.Max(0, index)).LastOrDefault(IsInFolderTree)
                         ?? _vm.FolderTree?.FirstOrDefault();
            if (target != null)
                FocusTreeItem(FolderList, target);
        }

        if (landLast) _ = Dispatcher.InvokeAsync(Land, DispatcherPriority.Input);
        else Land();
    }

    // Invoked by the folder.delete command (Delete key on the folder tree).
    private Task DeleteSelectedFolderAsync() => DeleteTreeItemAsync(FolderList.SelectedItem as FolderTreeNode);

    // The folder node visually above the given one, honoring expansion: its previous sibling, or its
    // parent when it is the first child. Null when it is the first node in the tree.
    private FolderTreeNode? FindVisibleFolderNodeAbove(FolderTreeNode node)
    {
        FolderTreeNode? prev = null;
        foreach (var n in FlattenVisibleFolderNodes(_vm.FolderTree))
        {
            if (ReferenceEquals(n, node)) return prev;
            prev = n;
        }
        return null;
    }

    private static System.Collections.Generic.IEnumerable<FolderTreeNode> FlattenVisibleFolderNodes(
        System.Collections.Generic.IEnumerable<FolderTreeNode> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            if (n.IsExpanded)
                foreach (var c in FlattenVisibleFolderNodes(n.Children))
                    yield return c;
        }
    }

    // ── Folder tree expansion (#590) ─────────────────────────────────────────
    // Before this, Right and Left arrow on a tree item were the only way to expand or collapse
    // anything, and there was no way at all to fold the whole tree away. All four actions are
    // reachable three ways, per the issue: the folder tree's context menu, the Folder menu, and
    // the Command Palette (folder.expand / folder.collapse / folder.expandAll / folder.collapseAll,
    // rebindable in keyboard customizations).
    //
    // "Expand Folder" and "Collapse Folder" act on the whole branch, not one level: one level is
    // what the arrow keys already do, so a command repeating it would add nothing, while folding a
    // deeply nested folder back to one line has no keyboard equivalent at all.

    // The folder that was open when the user last collapsed something. Read by
    // SyncFolderTreeSelection to decide whether re-entering the tree may expand a path.
    //
    // Compared by identity rather than by object reference: RebuildFolderListFromCache re-resolves
    // SelectedFolder against a freshly fetched folder list, so the very same mailbox arrives as a
    // new MailFolderModel after any folder refresh. A reference comparison therefore stopped
    // matching a few seconds after the collapse, and the branch re-opened after all.
    private MailFolderModel? _collapsedWhileViewing;

    private bool IsStillCollapsedAround(MailFolderModel? folder) =>
        _collapsedWhileViewing is { } collapsed && folder != null &&
        TreeViewFocusHelper.FoldersMatch(collapsed, folder);

    private void FolderContextMenu_ExpandFolder_Click(object sender, RoutedEventArgs e)
        => SetFolderBranchExpanded(GetContextMenuFolderNode(sender), true, focusNode: true);

    private void FolderContextMenu_CollapseFolder_Click(object sender, RoutedEventArgs e)
        => SetFolderBranchExpanded(GetContextMenuFolderNode(sender), false, focusNode: true);

    private void FolderContextMenu_ExpandAllFolders_Click(object sender, RoutedEventArgs e)
        => SetAllFoldersExpanded(true, GetContextMenuFolderNode(sender));

    private void FolderContextMenu_CollapseAllFolders_Click(object sender, RoutedEventArgs e)
        => SetAllFoldersExpanded(false, GetContextMenuFolderNode(sender));

    // Menu-bar and Command Palette twins. They act on the folder tree's selection, so the same
    // action is reachable without the context menu — the dead end #250 was filed about. They do not
    // pull focus into the tree: the user may be in the message list and only wanted the tree tidied.
    private void MenuExpandFolder_Click(object sender, RoutedEventArgs e) => ExpandSelectedFolder(true);

    private void MenuCollapseFolder_Click(object sender, RoutedEventArgs e) => ExpandSelectedFolder(false);

    private void MenuExpandAllFolders_Click(object sender, RoutedEventArgs e) => SetAllFoldersExpanded(true, null);

    private void MenuCollapseAllFolders_Click(object sender, RoutedEventArgs e) => SetAllFoldersExpanded(false, null);

    private void ExpandSelectedFolder(bool expanded)
    {
        if (CurrentFolderNode() is { } node)
            SetFolderBranchExpanded(node, expanded, focusNode: false);
        else
            Report("Select a folder first.");
    }

    // The folder the menu-bar and palette entries act on. The tree's own selection when there is
    // one, and otherwise the folder currently open — the tree does not get a selection until it is
    // first focused, and "select a folder first" is a poor answer to someone sitting in the very
    // folder they meant.
    private FolderTreeNode? CurrentFolderNode() =>
        FolderList.SelectedItem as FolderTreeNode
        ?? (_vm.SelectedFolder is { } folder
            ? TreeViewFocusHelper.FindFolderTreeNode(_vm.FolderTree, folder)
            : null);

    private void SetFolderBranchExpanded(FolderTreeNode? node, bool expanded, bool focusNode)
    {
        if (node == null) return;

        // Say why rather than do nothing. A leaf has no expansion state to change, and silence
        // there reads as a broken menu item.
        if (node.Children.Count == 0)
        {
            Report($"'{node.Label}' has nothing inside it to {(expanded ? "expand" : "collapse")}.");
            return;
        }

        MainViewModel.SetFolderBranchExpanded(node, expanded);
        _collapsedWhileViewing = expanded ? null : _vm.SelectedFolder;

        var outcome = $"'{node.Label}' {(expanded ? "expanded" : "collapsed")}.";

        if (focusNode)
        {
            // The node keeps focus and the platform reports its own expanded state, so announcing
            // on top of that would say it twice; the status bar takes it without speaking.
            _vm.SetStatusWithoutSpeaking(outcome);
            FocusTreeItem(FolderList, node);
            return;
        }

        KeepFolderSelectionVisible();

        // Reached from the Folder menu or the Command Palette. If focus is not in the tree it never
        // moves there, nothing has an expanded state to report, and the action would land in
        // silence — the dead end this change exists to remove. Announce it ourselves in that case
        // only; when focus is already in the tree the platform has it covered.
        if (!FolderList.IsKeyboardFocusWithin) Report(outcome);
        else _vm.SetStatusWithoutSpeaking(outcome);
    }

    // <paramref name="cameFrom"/> is the context-menu node when the action came from the tree, and
    // null from the menu bar or the palette. It is the difference between landing focus in the tree
    // (the user was there) and leaving focus alone (they were not).
    private void SetAllFoldersExpanded(bool expanded, FolderTreeNode? cameFrom)
    {
        if (!_vm.HasExpandableFolders)
        {
            Report("There are no folders to expand or collapse.");
            return;
        }

        _vm.SetAllFoldersExpanded(expanded);
        _collapsedWhileViewing = expanded ? null : _vm.SelectedFolder;

        // This one is announced: it can be invoked from the menu bar with focus anywhere, and a
        // whole tree folding away with nothing said is exactly the silence #590 reports.
        Report(expanded ? "All folders expanded." : "All folders collapsed.");

        var landing = cameFrom ?? CurrentFolderNode();
        if (landing == null) return;

        if (DeepestVisibleAncestor(landing) is not { } visible) return;
        if (cameFrom != null || FolderList.IsKeyboardFocusWithin)
            FocusTreeItem(FolderList, visible);
        else
            SelectTreeViewNode(FolderList, visible, focusNode: false);
    }

    // Collapsing can hide the selected folder. A TreeView left selecting a node inside a collapsed
    // branch has no visible selection at all, so the next arrow key starts from nowhere.
    private void KeepFolderSelectionVisible()
    {
        if (FolderList.SelectedItem is not FolderTreeNode selected) return;
        if (DeepestVisibleAncestor(selected) is not { } visible || ReferenceEquals(visible, selected))
            return;

        if (FolderList.IsKeyboardFocusWithin)
            FocusTreeItem(FolderList, visible);
        else
            SelectTreeViewNode(FolderList, visible, focusNode: false);
    }

    // The deepest node on the path to <paramref name="node"/> that is still on screen — the node
    // itself when every ancestor is expanded. Null when the node is not in the tree at all.
    private FolderTreeNode? DeepestVisibleAncestor(FolderTreeNode node)
    {
        var path = new List<FolderTreeNode>();
        if (!TryFindFolderPath(_vm.FolderTree, node, path) || path.Count == 0) return null;

        var visible = path[0];   // root nodes are always on screen
        for (var i = 1; i < path.Count; i++)
        {
            if (!path[i - 1].IsExpanded) break;
            visible = path[i];
        }
        return visible;
    }

    // Fills <paramref name="path"/> with the nodes from a root down to (and including) the target.
    private static bool TryFindFolderPath(
        IEnumerable<FolderTreeNode>? nodes, FolderTreeNode target, List<FolderTreeNode> path)
    {
        if (nodes == null) return false;
        foreach (var n in nodes)
        {
            path.Add(n);
            if (ReferenceEquals(n, target) || TryFindFolderPath(n.Children, target, path))
                return true;
            path.RemoveAt(path.Count - 1);
        }
        return false;
    }

    // ── Folder tree focus across a refresh (#719) ────────────────────────────
    // A folder refresh merges into the live tree (MainViewModel.MergeFolderNodes), so the item with
    // focus normally survives it untouched. The one case left is that item itself going away — the
    // folder was deleted or renamed elsewhere, or its account removed. WPF then moves focus to the
    // removed item's parent or the tree's first item, and FolderList_GotKeyboardFocus would go on
    // to the open folder. Instead it lands on the visible folder above where the user was — the
    // same node DeleteFolderWithFocusAsync lands on, so a delete from the tree ends up in one place.

    // Where focus last sat in the tree: the item's container (to recognise it once it is detached),
    // its node, the visible node above it and its parent. Above and parent are captured while the
    // node is still in the tree; once it has been removed there is no position left to ask about.
    private (TreeViewItem Container, FolderTreeNode Node, FolderTreeNode? Above, FolderTreeNode? Parent)? _folderTreeSpot;

    private void RememberFolderTreeSpot(IInputElement? newFocus)
    {
        if (newFocus is not TreeViewItem { DataContext: FolderTreeNode node } tvi) return;

        var parent = (ItemsControl.ItemsControlFromItemContainer(tvi) as TreeViewItem)?.DataContext as FolderTreeNode;
        _folderTreeSpot = (tvi, node, FindVisibleFolderNodeAbove(node), parent);
    }

    private bool LandNearRemovedFolderNode((TreeViewItem Container, FolderTreeNode Node, FolderTreeNode? Above, FolderTreeNode? Parent) spot)
    {
        // Still in the tree: focus left it for some other reason, and the ordinary rules apply.
        if (IsInFolderTree(spot.Node)) return false;

        // The folder above, else the parent (the node above can have gone too — a whole branch
        // renamed), shown through any branch collapsed since. Neither left (an account removed):
        // the ordinary rules apply.
        var near = spot.Above is { } above && IsInFolderTree(above) ? above
                 : spot.Parent is { } parent && IsInFolderTree(parent) ? parent
                 : null;
        if (near == null || DeepestVisibleAncestor(near) is not { } target) return false;

        LogService.Debug($"[FOCUS] folder tree: focused '{spot.Node.Label}' was removed — landing on '{target.Label}'");
        FocusTreeItem(FolderList, target);
        return true;
    }

    private bool IsInFolderTree(FolderTreeNode node) =>
        TryFindFolderPath(_vm.FolderTree, node, new List<FolderTreeNode>());

    // ── Message context menu handlers ────────────────────────────────────────

    private List<MailMessageSummary> GetSelectedMessages()
    {
        // MessageList (standard view)
        if (MessageList.IsVisible && MessageList.SelectedItems.Count > 0)
            return MessageList.SelectedItems.OfType<MailMessageSummary>().ToList();

        // ConversationTree child node (individual message)
        if (ConversationTree.IsVisible && ConversationTree.SelectedItem is MailMessageSummary convMsg)
            return [convMsg];

        // SenderGroupTree child node (individual message)
        if (SenderGroupTree.IsVisible && SenderGroupTree.SelectedItem is MailMessageSummary senderMsg)
            return [senderMsg];

        // Fallback: VM's selected message
        if (_vm.SelectedMessage != null)
            return [_vm.SelectedMessage];

        return [];
    }

    // ── Menu bar handlers ────────────────────────────────────────────────────

    private void MenuAddressBook_Click(object sender, RoutedEventArgs e)
        => OpenAddressBook();

    // Fire-and-forget contact sync from the command palette / Sync Contacts Now (issue #256).
    // Announcements respect the user's Status/Result announcement settings.
    private async void SyncContactsNow()
    {
        if (_contactSyncService is null) return;
        AccessibilityHelper.Announce(this, "Syncing contacts…", category: AnnouncementCategory.Status);
        try
        {
            var result = await _contactSyncService.SyncAllAsync();
            var message = result.Error is not null
                ? $"Contact sync failed: {result.Error}"
                : result.AccountsSynced == 0
                    ? "No accounts are set up to sync contacts."
                    : $"Contacts synced, {result.ContactsFetched} total.";
            AccessibilityHelper.Announce(this, message, category: AnnouncementCategory.Result);
        }
        catch (Exception ex)
        {
            LogService.Log("SyncContactsNow", ex);
            AccessibilityHelper.Announce(this, $"Contact sync failed: {ex.Message}", category: AnnouncementCategory.Result);
        }
    }

    // Manual "Sync Calendars Now" (#282) — mirrors SyncContactsNow. Syncs every account the user
    // opted into calendar sync for. F5 already refreshes the open calendar; this is the app-wide
    // palette action so it works from anywhere.
    private async void SyncCalendarsNow()
    {
        if (_graphCalendarSyncService is null) return;
        AccessibilityHelper.Announce(this, "Syncing calendars…", category: AnnouncementCategory.Status);
        try
        {
            var result = await _graphCalendarSyncService.SyncAllAsync();
            var message = result.Error is not null
                ? $"Calendar sync failed: {result.Error}"
                : result.AccountsSynced == 0
                    ? "No accounts are set up to sync calendars."
                    : $"Calendars synced, {result.EventsFetched} event{(result.EventsFetched == 1 ? "" : "s")} total.";
            AccessibilityHelper.Announce(this, message, category: AnnouncementCategory.Result);
            _vm.CalendarVm?.ApplyFiltersFromExternalUpdate();
        }
        catch (Exception ex)
        {
            LogService.Log("SyncCalendarsNow", ex);
            AccessibilityHelper.Announce(this, $"Calendar sync failed: {ex.Message}", category: AnnouncementCategory.Result);
        }
    }

    private void OpenAddressBook()
    {
        var vm = new AddressBookViewModel(_contactService, _contactSyncService, _accountService, _configService, _recipientHistory);

        // When the address book is opened standalone (not from a compose window) the
        // insert actions open a new compose window on demand.  All calls from a single
        // address-book session share the same compose window (lazily created on the
        // first insert) so picking a group inserts all members into one message.
        ComposeWindow? pending = null;
        AddressBookWindow? win = null;
        // Guarded like OpenComposeWindow (#1123): a failed open closes its half-built window, which
        // would otherwise stay listed and block shutdown (#252), and is reported over the address book.
        ComposeWindow? GetOrOpenCompose()
        {
            if (pending is { IsLoaded: true } or { IsVisible: true }) return pending;   // on screen, as WindowOpenGuard judges it
            pending = WindowOpenGuard.Open("message window",
                build: () =>
                {
                    var cvm = new ComposeViewModel(_smtp, _accountService, _credentials, _imap, _templateService, outbox: _outbox, connectivity: _connectivity, isAccountConnected: _vm.IsAccountReady, sounds: _vm.Sounds);
                    // Seed with an empty new-message model so the sender-account list is populated and the
                    // default account + signature are applied — same as the normal "New message" path. Without
                    // this the From picker is empty and the user can't choose who to send from (a pre-existing
                    // bug the address book exposes whenever To/Cc opens a compose window).
                    cvm.Seed(new ComposeModel());
                    cvm.OpenComposeAction = OpenComposeWindow;   // the preview's email links (#1225)
                    var window = new ComposeWindow(cvm, _contactService, _templateService, _configService, _customDictionary, _themeService, _recipientHistory);
                    TrackComposeWindow(cvm, window);
                    return window;
                },
                show: window => window.Show(),
                reportFailure: (ex, openedAnyway) => ReportWindowOpenFailure("new message window", ex, openedAnyway, over: win),
                beforeClose: SkipSaveDraftPrompt);
            return pending;
        }
        // False when the compose window could not open (already reported), so a group insert stops at
        // the first member instead of reporting once per member and then claiming it inserted them.
        bool InsertInto(ContactModel c, Action<ComposeWindow, string, string> add)
        {
            if (GetOrOpenCompose() is not { } compose) return false;
            add(compose, c.DisplayName ?? string.Empty, c.EmailAddress);
            return true;
        }
        vm.SetInsertActionsThatMayFail(
            toAction:  c => InsertInto(c, (w, name, address) => w.AddToAddress(name, address)),
            ccAction:  c => InsertInto(c, (w, name, address) => w.AddCcAddress(name, address)),
            bccAction: c => InsertInto(c, (w, name, address) => w.AddBccAddress(name, address)));

        // "Find mail from / to this contact" (issue #370). The results replace this window's
        // message list, which must not be touched while the address book's modal message loop
        // is still running (see the modal-dialog rules in CLAUDE.md). So the action only
        // records the request and closes the address book; the search runs below, once
        // ShowDialog has returned and the nested loop is gone.
        ContactModel? searchContact = null;
        var searchDirection = MainViewModel.ContactMailDirection.From;
        vm.SetSearchActions(
            searchFromAction: c =>
            {
                searchContact   = c;
                searchDirection = MainViewModel.ContactMailDirection.From;
                win?.Close();
            },
            searchToAction: c =>
            {
                searchContact   = c;
                searchDirection = MainViewModel.ContactMailDirection.To;
                win?.Close();
            });

        win = new AddressBookWindow(vm) { Owner = this };
        SafeModal.ShowDialog(win);

        if (searchContact is { } contact && !string.IsNullOrWhiteSpace(contact.EmailAddress))
            ShowContactMailAsync(contact, searchDirection).LogFaults("contact mail search");
    }

    /// <summary>
    /// Loads the "mail from / to this contact" results view, moves focus to the message list,
    /// and announces the count. Fire-and-forget from <see cref="OpenAddressBook"/>: a failure
    /// is logged and announced rather than left as a silently empty list.
    /// </summary>
    private async Task ShowContactMailAsync(ContactModel contact, MainViewModel.ContactMailDirection direction)
    {
        var label = string.IsNullOrWhiteSpace(contact.DisplayName)
            ? contact.EmailAddress
            : contact.DisplayName;
        var kind = direction == MainViewModel.ContactMailDirection.From ? "from" : "to";
        try
        {
            await _vm.ShowContactMailAsync(contact.EmailAddress, direction, label);
            ReturnFocusToMessageList();
            var n = _vm.Messages.Count;
            AccessibilityHelper.Announce(this,
                n == 0
                    ? $"No messages {kind} {label}."
                    : $"{n} {(n == 1 ? "message" : "messages")} {kind} {label}.",
                interrupt: true, category: AnnouncementCategory.Result);
        }
        catch (Exception ex)
        {
            LogService.Log($"ShowContactMail {kind}", ex);
            AccessibilityHelper.Announce(this, $"Could not search for mail {kind} {label}.",
                interrupt: true, category: AnnouncementCategory.Result);
        }
    }

    private void CloseContactMailResults_Click(object sender, RoutedEventArgs e)
        => CloseContactMailResultsAsync().LogFaults("close contact mail results");

    // ── Advanced Search (#717) ────────────────────────────────────────────────

    private AdvancedSearchWindow? _advancedSearchWindow;

    private void MenuAdvancedSearch_Click(object sender, RoutedEventArgs e) => OpenAdvancedSearch();
    private void ChangeSearch_Click(object sender, RoutedEventArgs e) => OpenAdvancedSearch();
    private void CloseSearchResults_Click(object sender, RoutedEventArgs e)
        => CloseSearchResultsAsync().LogFaults("close search results");
    private void SearchServer_Click(object sender, RoutedEventArgs e)
        => SearchServerTooAsync().LogFaults("search the server");

    /// <summary>
    /// Asks the servers for the search on screen and says what came of it: how many more were found, that
    /// none were, or which accounts could not be asked. Focus stays where it is.
    /// </summary>
    private async Task SearchServerTooAsync()
    {
        if (!_vm.CanSearchServer) return;
        AccessibilityHelper.Announce(this, "Searching the server…", category: AnnouncementCategory.Status);
        var outcome = await _vm.SearchServerTooAsync();
        // The list's own count would be announced behind the outcome.
        CancelPendingListAnnouncements();
        if (outcome.Cancelled) return;
        string text;
        if (outcome.Asked == 0)
            text = "No connected account can be searched on the server.";
        else if (outcome.FailedAccounts.Count == outcome.Asked)
            text = "Could not search the server.";
        else
        {
            text = outcome.Added switch
            {
                0 => "No more messages on the server.",
                1 => "1 more message from the server.",
                _ => $"{outcome.Added} more messages from the server.",
            };
            if (outcome.FailedAccounts.Count > 0)
                text += $" Could not search {string.Join(", ", outcome.FailedAccounts)}.";
        }
        AccessibilityHelper.Announce(this, text, interrupt: true, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// Opens Advanced Search, filled in with the search already on screen — the Search Results folder's, or
    /// the search box's — so it can be changed rather than retyped. One window at a time: a second Ctrl+/
    /// brings the open one forward.
    /// </summary>
    private void OpenAdvancedSearch()
    {
        if (_vm.IsCalendarView) return;
        if (_advancedSearchWindow != null)
        {
            _advancedSearchWindow.Activate();
            return;
        }

        var returnFocus = Keyboard.FocusedElement as UIElement;
        var openedIn = _vm.SelectedFolder?.FullName;
        var previous = _vm.CurrentSearchResultsRequest
            ?? (_vm.IsSearchFiltering
                ? new AdvancedSearchRequest(_vm.SearchText, InCurrentFolder: true, [])
                : null);
        var folder = _vm.SelectedFolder is { IsHeader: false } f && !_vm.IsSearchResultsView ? f.DisplayName : null;
        var accounts = _vm.Accounts.Where(a => !a.IsShared).Select(a => (a.Id, a.AccountLabel));
        var vm = new AdvancedSearchViewModel(accounts, folder, previous);

        var window = new AdvancedSearchWindow(vm) { Owner = this };
        window.SearchRunner = async request =>
        {
            var outcome = await _vm.RunAdvancedSearchAsync(request);
            // The list's own count and status announcements would repeat what the form or the close says next.
            CancelPendingListAnnouncements();
            return outcome;
        };
        window.Closed += (_, _) =>
        {
            _advancedSearchWindow = null;
            if (window.ClosedWithResults)
            {
                ReturnFocusToMessageList();
                var n = _vm.Messages.Count;
                var text = $"{n} {(n == 1 ? "message" : "messages")} found.";
                // Asked the servers and some could not be: say which, as the results bar's button does.
                if (window.LastOutcome?.Server is { Asked: 0 })
                    text += " No account's mail server could be searched.";
                else if (window.LastOutcome?.Server is { FailedAccounts.Count: > 0 } server)
                    text += $" Could not search {string.Join(", ", server.FailedAccounts)}.";
                AccessibilityHelper.Announce(this, text, interrupt: true, category: AnnouncementCategory.Result);
            }
            else if (returnFocus is { IsVisible: true } element
                     && element is not MenuItem
                     && PresentationSource.FromVisual(element) != null
                     && string.Equals(openedIn, _vm.SelectedFolder?.FullName, StringComparison.Ordinal))
            {
                element.Focus();
            }
            else
            {
                // Opened from the menu (whose item is gone), or the list under it was rebuilt meanwhile.
                ReturnFocusToMessageList();
            }
        };
        _advancedSearchWindow = window;
        window.Show();
    }

    /// <summary>Drops a list count or status announcement that is still waiting to be spoken.</summary>
    private void CancelPendingListAnnouncements()
    {
        _statusAnnounceTimer?.Stop();
        _pendingStatusText = null;
        _searchAnnounceTimer?.Stop();
        _pendingSearchAnnounceText = null;
    }

    /// <summary>Leaves Search Results for the folder the search started from, announcing where focus landed.</summary>
    private async Task CloseSearchResultsAsync()
    {
        if (!_vm.IsSearchResultsView) return;
        await _vm.CloseSearchResultsCommand.ExecuteAsync(null);
        ReturnFocusToMessageList();
        var n     = _vm.Messages.Count;
        var where = _vm.SelectedFolder?.DisplayName ?? "Mail";
        AccessibilityHelper.Announce(this,
            $"Search closed. {where}, {n} {(n == 1 ? "message" : "messages")}.",
            interrupt: true, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// Leaves the contact-mail results view: back to the folder the search started from, focus
    /// to the message list, and the destination announced with its count — the same shape as
    /// clearing a message search.
    /// </summary>
    private async Task CloseContactMailResultsAsync()
    {
        if (!_vm.IsContactMailView) return;
        await _vm.CloseContactMailCommand.ExecuteAsync(null);
        ReturnFocusToMessageList();
        var n     = _vm.Messages.Count;
        var where = _vm.SelectedFolder?.DisplayName ?? "Mail";
        AccessibilityHelper.Announce(this,
            $"Search closed. {where}, {n} {(n == 1 ? "message" : "messages")}.",
            interrupt: true, category: AnnouncementCategory.Result);
    }

    private void MenuPlainText_Click(object sender, RoutedEventArgs e) => TogglePlainTextView();

    private void MenuMuteSounds_Click(object sender, RoutedEventArgs e) => ToggleMuteSounds();

    private void MenuLoadPictures_Click(object sender, RoutedEventArgs e) => LoadWebPictures();

    private async void MenuNewFolder_Click(object sender, RoutedEventArgs e)
        => await NewFolderFromSelectionAsync();

    private void MenuSettings_Click(object sender, RoutedEventArgs e)
    {
        // Font enumeration is a View-layer concern; the VM receives plain strings.
        var fontNames = System.Windows.Media.Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var vm = new SettingsViewModel(_configService, _registry, _themeService, fontNames,
            (Application.Current as App)?.ScreenshotCapture,
            (Application.Current as App)?.LaunchAtSignIn,
            _vm.Sounds);
        // Before the dialog is built, so Browse schemes is there from the start (#937).
        vm.SoundGallery = (Application.Current as App)?.SoundGallery;
        vm.RecipientHistory = _recipientHistory;
        var dialog = new SettingsDialog(vm) { Owner = this };

        // A sound file for an event (#912). The Windows file dialog, over the Settings dialog, which
        // hosts no WebView2.
        vm.PickSoundFileRequested = () =>
        {
            var fileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose Sound File",
                Filter = "Sound files (*.wav;*.mp3)|*.wav;*.mp3",
            };
            return SafeModal.ShowDialog(fileDialog, dialog) == true ? fileDialog.FileName : null;
        };

        // Sharing a sound scheme (#932): Windows file dialogs over Settings, as for a sound file.
        vm.PickSchemeExportPathRequested = suggested =>
        {
            var saveDialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Sound Scheme",
                Filter = SoundSchemeFile.FileFilter,
                DefaultExt = SoundSchemeFile.FileExtension,
                FileName = suggested,
            };
            return SafeModal.ShowDialog(saveDialog, dialog) == true ? saveDialog.FileName : null;
        };
        vm.PickSchemeImportPathRequested = () =>
        {
            var openDialog = new Microsoft.Win32.OpenFileDialog { Title = "Import Sound Scheme", Filter = SoundSchemeFile.FileFilter };
            return SafeModal.ShowDialog(openDialog, dialog) == true ? openDialog.FileName : null;
        };
        // Picking a startup folder needs a window, which is the View's job — the VM asks and gets a
        // plain record back (#516). Wired here rather than in SettingsDialog because this is where
        // the accounts and the folder cache live. The picker is a ShowDialog over the Settings
        // dialog, which hosts no WebView2, so the modal-nesting rule does not bite.
        vm.PickStartupFolderRequested = () =>
        {
            var picker = FolderPickerWindow.ForStartupFolder(
                _vm.Accounts, _vm.CachedFolders, MainViewModel.AllVirtualFolders,
                vm.StartupFolder,
                Guid.TryParse(vm.StartupFolderAccount, out var acct) ? acct : null);
            picker.Owner = dialog;
            // Hand back the folder itself; converting it to storage form is the VM's job.
            return SafeModal.ShowDialog(picker) == true ? picker.SelectedFolder : null;
        };

        // The save folder for Save (#728). The Windows folder dialog, over the Settings dialog, which
        // hosts no WebView2.
        vm.PickSaveFolderRequested = start =>
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose Save Folder" };
            if (!string.IsNullOrWhiteSpace(start) && Directory.Exists(start))
                folderDialog.InitialDirectory = start;
            return SafeModal.ShowDialog(folderDialog, dialog) == true ? folderDialog.FolderName : null;
        };

        if (SafeModal.ShowDialog(dialog) == true)
        {
            // The dialog's message loop is dead here, so ApplySettings may safely
            // apply the theme (ThemeChanged handlers rebuild parent UI).
            var cfg = _configService.Load();
            _vm.ApplySettings(cfg);
            PutLostFocusBack();   // a change of how messages open closes the message focus came back to
            _registry.ApplyUserOverrides(cfg.CustomHotkeys);
            // Open message windows keep their own registry; give them the new keys too, so what
            // they run, show and report matches Settings without being reopened (#849).
            foreach (var messageWindow in Application.Current.Windows.OfType<MessageWindow>())
                messageWindow.ApplyMainWindowKeys(cfg.CustomHotkeys);
            // The plain-text preference may have changed; re-render the open message so a
            // Settings change takes effect live (focus is preserved). Theme changes already
            // re-render via ThemeChanged; this covers the plain-text flag when the theme is
            // unchanged. RerenderReadingPaneAsync no-ops when no message is open.
            _ = RerenderReadingPaneAsync();
        }
    }

    /// <summary>
    /// Opens the Theme Manager (command palette: "Manage Themes"). Modeless per
    /// the modal-dialog rules: Apply restyles this window (live WebView2) while
    /// the manager is open, and its rename panel has an editable text field.
    /// </summary>
    private void OpenThemeManager()
    {
        if (_themeService is null) return;

        // Single-instance: a second invocation activates the open manager rather
        // than stacking a rival over the same {profile}\themes folder.
        if (_themeManagerWindow != null)
        {
            _themeManagerWindow.Activate();
            return;
        }

        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var vm = new ThemeManagerViewModel(_themeService, _configService);
        var window = new ThemeManagerWindow(vm) { Owner = this };
        window.Closed += (_, _) =>
        {
            _themeManagerWindow = null;
            // Safe point for parent updates — no nested message loop is running.
            // Re-register theme.apply.{id} commands for imported/renamed/deleted themes.
            _vm.RegisterThemeCommands();
            previousFocus?.Focus();
        };
        _themeManagerWindow = window;
        window.Show();
    }

    // ── View menu theme entry (moved from Tools; Next/Previous Theme are
    //    palette-only commands — theme.next / theme.previous — by design) ──
    private void MenuManageThemes_Click(object sender, RoutedEventArgs e) => OpenThemeManager();

    private void MenuGrabAddresses_Click(object sender, RoutedEventArgs e)
        => GrabAddressesFromMessage();

    private void GrabAddressesFromMessage()
    {
        // The reading pane's (or tab's) message only. A message window has its own Grab Addresses, and
        // MessageDetail with nothing open is no message the user is looking at (#1016). Checked here, not
        // only where it is asked for: the message can close in between. The Message menu's item is unavailable
        // without one, and doesn't get here (#1478).
        if (!_vm.IsMessageOpen || _vm.MessageDetail is not { } detail)
        {
            AccessibilityHelper.Announce(this, "No message is open.", interrupt: true, category: AnnouncementCategory.Result);
            return;
        }

        var addresses = MainViewModel.GrabbableAddresses(detail);
        if (addresses.Count == 0) return;

        new GrabAddressesDialog(addresses, _contactService) { Owner = this }.Show();
    }

    private void MenuCommandPalette_Click(object sender, RoutedEventArgs e)
        => OpenCommandPalette(_origin.Current ?? FocusPlace.Elsewhere);

    private void MenuFolderPicker_Click(object sender, RoutedEventArgs e)
        => OpenFolderPicker();

    private void MenuSearchFolders_Click(object sender, RoutedEventArgs e)
        => OpenFolderPicker();

    private void MenuGoToStartupFolder_Click(object sender, RoutedEventArgs e)
        => GoToStartupFolder();

    // The menu-bar items are the same action as the command; they delegate so the two entry points
    // cannot drift (they were duplicate copies of the body below).
    private async void MenuMoveToFolder_Click(object sender, RoutedEventArgs e)
        => await MoveMessageToFolderAsync(null);

    private async void MenuCopyToFolder_Click(object sender, RoutedEventArgs e)
        => await CopyMessageToFolderAsync(null);

    private async void MenuCopyMessages_Click(object sender, RoutedEventArgs e)
        => await _vm.CopyMessagesToClipboardAsync(CurrentMessageTarget().Messages, ReportIfReading());

    private async void MenuCutMessages_Click(object sender, RoutedEventArgs e)
        => await _vm.CutMessagesToClipboardAsync(CurrentMessageTarget().Messages, ReportIfReading());

    private async void MenuPasteMessages_Click(object sender, RoutedEventArgs e)
        => await PasteMessagesAsync();

    /// <summary>Pastes into the folder the context menu was opened on, and leaves focus in the tree.</summary>
    private async void FolderContextMenu_PasteMessages_Click(object sender, RoutedEventArgs e)
        => await _vm.PasteMessagesAsync(GetContextMenuFolderNode(sender)?.Folder, moveFocus: false);

    /// <param name="destination">
    /// A recent folder chosen from the Move to Folder submenu, or null to open the folder picker.
    /// </param>
    internal async Task MoveMessageToFolderAsync(MailFolderModel? destination)
    {
        var target = CurrentMessageTarget();
        if (target.Messages.Count == 0) return;

        // Read now, not after the move: by then the view has been rebuilt and the group this came
        // from is no longer in the collection to be found. The group context menus do the same.
        var targetIdx = target.Group is { } header ? SelectedGroupIndex(header) : 0;
        // The message being read, with something else selected in the tree: that keeps its place.
        var treeKeepsPlace = target.IsOpenMessage && !ReferenceEquals(CurrentTreeSelection(), target.One);

        // Naming the conversation is the only signal the picker gives that this files the whole
        // thread rather than one message, and its title is what a screen reader reads on open.
        if (!await FileMessagesAsync(target.Messages, destination, copy: false,
                target.Group is ConversationGroup ? "Move Conversation to Folder" : "Move to Folder")
            || treeKeepsPlace)
            return;

        // Conversations/From: LandOnX waits for the async rebuild before focusing.
        // Messages view: MoveSelectedMessagesToFolderAsync lands focus before the rows leave (#670), with
        // MessageListFocusRequested only as its fallback.
        // Filing a whole group empties its row, so land where it was — the row that takes its place,
        // as the group context menus do — rather than jumping the user back to the top of the list.
        if (_vm.IsConversationsView)
            LandOnConversationAfterRebuild(targetIdx);
        else if (_vm.IsFromView)
            LandOnSenderGroupAfterRebuild(targetIdx);
        else if (_vm.IsToView)
            LandOnToGroupAfterRebuild(targetIdx);
    }

    /// <summary>
    /// True when there are cached folders to file into. Otherwise says so — in the status bar and,
    /// for anyone not watching it, as an announcement. Returning in silence is what made #566 read
    /// as "nothing happened", and an unsynced folder list would have produced exactly that again.
    /// </summary>
    private bool FoldersAreReady()
    {
        if (_vm.CachedFolders.Count > 0) return true;

        Report("Folders are still loading.");
        return false;
    }

    /// <param name="destination">
    /// A recent folder chosen from the Copy to Folder submenu, or null to open the folder picker.
    /// </param>
    private async Task CopyMessageToFolderAsync(MailFolderModel? destination)
    {
        var target = CurrentMessageTarget();
        if (target.Messages.Count == 0) return;

        await FileMessagesAsync(target.Messages, destination, copy: true,
            target.Group is ConversationGroup ? "Copy Conversation to Folder" : "Copy to Folder");
    }

    /// <summary>
    /// Moves or copies <paramref name="messages"/> to <paramref name="destination"/> — a recent folder
    /// chosen from a Move or Copy to Folder submenu — or, when it is null, to the folder the user picks
    /// in the folder picker titled <paramref name="pickerTitle"/>. True when messages were filed: a copy that
    /// succeeded, or a move that took at least some rows out of the list. A caller lands focus only on true.
    /// </summary>
    private async Task<bool> FileMessagesAsync(IReadOnlyList<MailMessageSummary> messages,
        MailFolderModel? destination, bool copy, string pickerTitle)
    {
        var report = ReportIfReading();   // before the picker, which takes the menu's or palette's place
        if (destination == null)
        {
            if (!FoldersAreReady()) return false;

            var picker = BuildMessageFolderPicker(messages, pickerTitle, copy);
            var pickerOpened = SafeModal.ShowDialog(picker);
            _vm.CommitPendingFolderTreeRebuild(); // apply a folder created inside the picker, even on cancel (no-op otherwise)
            if (pickerOpened != true || picker.SelectedFolder == null) return false;
            destination = picker.SelectedFolder;
        }

        if (copy) return await _vm.CopySelectedMessagesToFolderAsync(messages, destination, report);

        // Lands focus only if rows actually left: a partial move rebuilds the view as a full one does,
        // while a failed or refused move leaves it alone, and a landing armed for a rebuild that never
        // comes would pull the user back to this row on the next background sync.
        var moved = new List<MailMessageSummary>();
        await _vm.MoveSelectedMessagesToFolderAsync(messages, destination, movedOut: moved, report: report);
        return moved.Count > 0;
    }

    // ── Copy, cut and paste messages (#929) ──────────────────────────────────

    /// <summary>
    /// True when a text box has focus, so Ctrl+C, Ctrl+X and Ctrl+V edit its text. A guard on top of
    /// the pane-level scopes for any text box inside the message area or the folder tree. There is
    /// none in the folder tree: Rename Folder (#1083) asks for the new name in a window of its own,
    /// rather than editing the tree item in place.
    /// </summary>
    private static bool IsTextEntryFocused() => Keyboard.FocusedElement is TextBoxBase;

    /// <summary>
    /// Where Paste Messages pastes: the folder selected in the folder tree if the user is there, or was when
    /// they opened the menu or palette, or else the folder the message list is showing. Not live focus: a
    /// closing menu can give that to a tree item left long ago (#1278, #1511).
    /// </summary>
    private (MailFolderModel? Folder, bool InTree) PasteDestination() =>
        IsFolderTreeLogicallyFocused()
            ? ((FolderList.SelectedItem as FolderTreeNode)?.Folder, true)
            : (_vm.SelectedFolder, false);

    /// <summary>Pastes into <see cref="PasteDestination"/>. From the tree focus stays put; the paste is about
    /// that folder.</summary>
    private Task PasteMessagesAsync()
    {
        var (folder, inTree) = PasteDestination();
        return _vm.PasteMessagesAsync(folder, moveFocus: !inTree, ReportIfReading());
    }

    // ── Save / Save As / Print (#728) ────────────────────────────────────────

    private MessageSaveUi? _messageSaveUi;
    private MessageSaveUi SaveUi => _messageSaveUi ??= new MessageSaveUi(this, () => _webViewEnvironment);

    /// <summary>
    /// Before a modal dialog: if focus is in the message body, park it on the Date header field (a
    /// read-only WPF field just above the body) and return how to put it back. See MessageSaveUi.
    /// </summary>
    private Action? MoveFocusOutOfMessageBody()
    {
        if (!(_vm.IsMessageOpen && IsMessageBodyFocused)) return null;
        DateField.Focus();
        return ReturnFocusToMessageBody;
    }

    // Every entry point defers to a fresh dispatcher turn before any dialog opens. A shortcut pressed
    // while the reading pane has focus arrives inside WebView2's AcceleratorKeyPressed COM callback,
    // and opening a modal dialog there — a nested message loop inside an inbound cross-process call —
    // is the re-entrancy that hung compose (#181; see OpenComposeWindow). What it acts on is worked out
    // first: by that turn, where the command was asked for is forgotten.
    private Task SaveSelectedMessagesAsync(bool chooseLocation)
    {
        var messages = CurrentMessageTarget().Messages;
        return Dispatcher.InvokeAsync(() => SaveSelectedMessagesCoreAsync(messages, chooseLocation), DispatcherPriority.Input).Task.Unwrap();
    }

    private Task PrintSelectedMessageAsync()
    {
        var target = CurrentMessageTarget();
        return Dispatcher.InvokeAsync(() => PrintSelectedMessageCoreAsync(target), DispatcherPriority.Input).Task.Unwrap();
    }

    private async Task SaveSelectedMessagesCoreAsync(IReadOnlyList<MailMessageSummary> messages, bool chooseLocation)
    {
        if (messages.Count == 0) return;
        await _vm.SaveMessagesAsync(messages, chooseLocation, SaveUi);
    }

    private async Task PrintSelectedMessageCoreAsync(MessageTarget target)
    {
        // Print is one message: the one being read, the newest in a selected group, or the selection, if it
        // is one message.
        if (target is { Group: null, Messages.Count: > 1 })
        {
            Report("Print works on one message at a time. Select a single message.");
            return;
        }
        await _vm.PrintMessageAsync(target.One, SaveUi);
    }

    private async void MenuSave_Click(object sender, RoutedEventArgs e) => await SaveSelectedMessagesAsync(chooseLocation: false);
    private async void MenuSaveAs_Click(object sender, RoutedEventArgs e) => await SaveSelectedMessagesAsync(chooseLocation: true);
    private async void MenuPrint_Click(object sender, RoutedEventArgs e) => await PrintSelectedMessageAsync();

    // Deferred a dispatcher turn before the folder dialog opens, for the reason SaveSelectedMessagesAsync is.
    private Task SaveSelectedAttachmentsAsync()
    {
        var messages = CurrentMessageTarget().Messages;
        return messages.Count == 0
            ? Task.CompletedTask
            : Dispatcher.InvokeAsync(() => _vm.SaveAttachmentsOfMessagesAsync(messages), DispatcherPriority.Input).Task.Unwrap();
    }

    private async void MenuSaveAttachments_Click(object sender, RoutedEventArgs e) => await SaveSelectedAttachmentsAsync();

    private void FileMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        _vm.RefreshMessageTarget();
        RefreshPrintTarget();
    }

    private async void MessageContextMenu_MoveToFolder_Click(object sender, RoutedEventArgs e)
        => await MoveMessageToFolderAsync(null);

    private async void MessageContextMenu_CopyToFolder_Click(object sender, RoutedEventArgs e)
        => await CopyMessageToFolderAsync(null);

    // Context-menu Delete must act on the whole selection, exactly like the Delete key and the
    // Move/Copy context-menu items. Binding to the VM's DeleteMessageCommand deleted only
    // SelectedMessage (a single item), which is why Ctrl+A then context-menu Delete removed just
    // the focused message. GetSelectedMessages() returns every selected row in the flat list, or
    // the single message node in a grouped tree.
    private async void MessageContextMenu_Delete_Click(object sender, RoutedEventArgs e)
    {
        var messages = GetSelectedMessages();
        if (messages.Count == 0) return;

        // A No to the Delete-from-Trash question (#1282) leaves focus where it was.
        if (!await _vm.DeleteMessagesAsync(messages)) return;

        // Land focus the same way the Move context-menu handler does.
        if (_vm.IsConversationsView)
            LandOnConversationAfterRebuild(0);
        else if (_vm.IsFromView)
            LandOnSenderGroupAfterRebuild(0);
        else if (_vm.IsToView)
            LandOnToGroupAfterRebuild(0);
        else
            FocusMessageListFirstItem();
    }

    // Context-menu Archive — acts on the whole selection, mirroring the Delete context-menu handler
    // (issue #318). Focus lands the same way afterwards.
    private async void MessageContextMenu_Archive_Click(object sender, RoutedEventArgs e)
    {
        var messages = GetSelectedMessages();
        if (messages.Count == 0) return;

        await _vm.ArchiveMessagesAsync(messages);

        if (_vm.IsConversationsView)
            LandOnConversationAfterRebuild(0);
        else if (_vm.IsFromView)
            LandOnSenderGroupAfterRebuild(0);
        else if (_vm.IsToView)
            LandOnToGroupAfterRebuild(0);
        else
            FocusMessageListFirstItem();
    }

    // ── Conversation context menu handlers ───────────────────────────────────

    private async void ConversationContextMenu_MoveToFolder_Click(object sender, RoutedEventArgs e)
        => await MoveConversationAsync(null);

    private async void ConversationContextMenu_CopyToFolder_Click(object sender, RoutedEventArgs e)
        => await CopyConversationAsync(null);

    private async Task MoveConversationAsync(MailFolderModel? destination)
    {
        if (ConversationTree.SelectedItem is not ConversationGroup group || group.Messages.Count == 0) return;

        var targetIdx = _vm.Conversations.IndexOf(group);
        if (await FileMessagesAsync(group.Messages, destination, copy: false, "Move Conversation to Folder"))
            LandOnConversationAfterRebuild(targetIdx);
    }

    private async Task CopyConversationAsync(MailFolderModel? destination)
    {
        if (ConversationTree.SelectedItem is not ConversationGroup group || group.Messages.Count == 0) return;
        await FileMessagesAsync(group.Messages, destination, copy: true, "Copy Conversation to Folder");
    }

    // ── ConversationTree right-click helpers ─────────────────────────────────

    private void ConversationTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        => _convTreeController?.OnPreviewMouseRightButtonDown(sender, e);

    // The tree also declares a ContextMenu in XAML. WPF decides whether there is a menu to open before
    // this instance handler runs, so with none set, the first Shift+F10 in a view found nothing and
    // the window answered with its system menu (#1233 acceptance). This handler only swaps in the right one.
    private void ConversationTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        switch (ConversationTree.SelectedItem)
        {
            case ConversationGroup:
                ConversationTree.ContextMenu = (ContextMenu)FindResource("ConversationGroupContextMenu");
                break;
            case MailMessageSummary:
                // Assign at the tree level so PlacementTarget.DataContext resolves to MainViewModel
                // (not MailMessageSummary), giving all context menu commands access to the right bindings.
                ConversationTree.ContextMenu = (ContextMenu)FindResource("MessageContextMenu");
                break;
            default:
                e.Handled = true;
                break;
        }
    }

    // ── View Manager ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Centers an unowned <paramref name="dialog"/> over this window, so it opens on the same monitor:
    /// CenterOwner needs an owner, and CenterScreen is the primary monitor's center. A maximized or
    /// minimized window's restore bounds are on the monitor it is on.
    /// </summary>
    private void PlaceOverThisWindow(Window dialog)
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (bounds.IsEmpty || double.IsNaN(bounds.Left) || double.IsNaN(dialog.Width) || double.IsNaN(dialog.Height))
            return;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = bounds.Left + Math.Max(0, (bounds.Width - dialog.Width) / 2);
        dialog.Top = bounds.Top + Math.Max(0, (bounds.Height - dialog.Height) / 2);
    }

    // The View Manager or Save View window while it is open: unowned, so closed with this window by hand.
    private ViewManagerWindow? _viewManagerWindow;

    // Synchronous, so a fault building the dialog, showing it or reloading the views reaches the
    // app's normal error handling rather than only the log. Only leaving a deleted view, which may
    // fetch, runs on, and says so if it fails.
    private void OpenViewManager(bool createMode = false)
    {
        var vmVm = new ViewManagerViewModel(
            viewService:    _viewService,
            configService:  _configService,
            registry:       _registry,
            savedViews:     _vm.SavedViews,
            currentFolder:  _vm.SelectedFolder,
            currentAccount: _vm.SelectedAccount,
            currentViewMode:  _vm.ViewMode,
            currentFilter:    _vm.ActiveFilter,
            currentSort:      _vm.ActiveSort,
            currentDayLimit:  _vm.ActiveDayLimit,
            isCreateMode:     createMode,
            activeFlagFilterId: _vm.ActiveFlagFilterId,
            accounts:         _vm.Accounts);

        // Unowned, so the window is read with its own title: an owned window was read as the main
        // window's ("All Inboxes - QuickMail") by NVDA+T (#1307). Still modal: ShowDialog disables every
        // other window on this thread, and gives activation back to this one when it closes. Being
        // unowned, it does by hand what an owner would: it opens over this window, on its monitor;
        // Windows no longer sends this window's activation (Alt+Tab or the taskbar to it, disabled under
        // the dialog) on to the dialog, so that is done here; the two minimize and restore together;
        // and it is closed with this window.
        var dialog = new ViewManagerWindow(vmVm, createMode);
        var dialogClosed = false;
        void OnDialogClosed(object? s, EventArgs e) => dialogClosed = true;
        void FollowMainWindowState(object? s, EventArgs e)
        {
            if (WindowState == WindowState.Minimized)
            {
                dialog.WindowState = WindowState.Minimized;
            }
            else if (dialog.WindowState == WindowState.Minimized)
            {
                WindowForeground.RestoreFromMinimized(dialog);
                dialog.Activate();
            }
        }
        // The dialog restored on its own (Alt+Tab or the taskbar to it after Win+M): this window comes
        // back with it, as an owner would, in the state it had (a maximized window comes back maximized).
        void FollowDialogState(object? s, EventArgs e)
        {
            if (dialog.WindowState != WindowState.Minimized)
                WindowForeground.RestoreFromMinimized(this);
        }
        void SendActivationToDialog(object? s, EventArgs e) =>
            Dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(_viewManagerWindow, dialog) || !dialog.IsVisible) return;
                WindowForeground.RestoreFromMinimized(dialog);
                dialog.Activate();
            }, DispatcherPriority.Input);
        _viewManagerWindow = dialog;
        dialog.Closed += OnDialogClosed;
        dialog.StateChanged += FollowDialogState;
        StateChanged += FollowMainWindowState;
        Activated += SendActivationToDialog;
        try
        {
            PlaceOverThisWindow(dialog);
            SafeModal.ShowDialog(dialog);
        }
        finally
        {
            StateChanged -= FollowMainWindowState;
            Activated -= SendActivationToDialog;
            dialog.StateChanged -= FollowDialogState;
            dialog.Closed -= OnDialogClosed;
            _viewManagerWindow = null;
            // Built but never shown, or shown and not closed (ShowDialog threw): a window joins
            // Application.Windows when it is made and leaves only on Close, so one left open keeps
            // the process alive after the main window closes (#252).
            if (!dialogClosed) dialog.Close();
        }
        // This window closed under the dialog (Windows signing out): nothing is left to update.
        if (_closedForGood) return;

        // Sync the main VM after the dialog is fully closed.  This is the ONLY safe
        // point to do UI-touching work (menu rebuild, folder-tree sync).
        //
        // Do NOT subscribe to vmVm.ViewsChanged and call UpdateSavedViews() from
        // inside that handler.  ViewsChanged fires while ShowDialog() is blocking
        // (e.g. the user clicks Delete or Save inside the dialog), which means
        // UpdateSavedViews() would mutate the main window's menu and folder tree
        // while the dialog's message loop is still running — a re-entrant COM
        // apartment violation that crashes the app (STATUS_CALLBACK_RETURNED_THREAD_APT_CHANGED).
        // The same reload the folder tree's delete uses, so a view deleted here while it is applied
        // is left the way Clear View leaves it (#1102).
        var shownViewGone = _vm.ReloadSavedViews();

        // Apply View was pressed: activate the view now that the dialog loop is dead, before control
        // returns to the user, so no other modal can be open yet. It replaces whatever was on screen,
        // so a deleted view needs no leaving first.
        if (vmVm.ViewRequestedToApply is { } viewToApply)
            _vm.SelectViewCommand.Execute(viewToApply.Id.ToString());
        else if (shownViewGone)
            _ = LeaveDeletedViewAsync();
    }

    private async Task LeaveDeletedViewAsync()
    {
        try
        {
            await _vm.LeaveDeletedViewAsync();
        }
        catch (Exception ex)
        {
            LogService.Log("View Manager: leave the deleted view", ex);
            ReportResult($"The deleted view is still showing, because QuickMail could not leave it: {ex.Message} Choose View, Views, Clear View.");
        }
    }

    private Window? _rulesWindow;
    private UnifiedRulesViewModel? _rulesVm;

    // Where focus goes when the Rules Manager closes. Fields, not locals captured by its Closed handler:
    // a request that finds it already open (Tools > Rules here, then Ctrl+Shift+T in a message window)
    // moves the return point to where that request came from.
    private Window? _rulesReturnTo;
    private Action? _rulesReturnFocus;

    /// <param name="returnTo">
    /// The window to give focus back to when the Rules Manager closes, when it was opened from one
    /// other than this — a message window. Null returns to this window.
    /// </param>
    /// <param name="accountContext">The account to open on; null uses the main window's view.</param>
    private void OpenRulesManager(MailRule? template = null, Window? returnTo = null, Guid? accountContext = null)
    {
        void NoteWhereRulesReturns()
        {
            _rulesReturnTo = returnTo;
            // A message window gives focus back to its own message; one of its other controls is noted here.
            _rulesReturnFocus = returnTo is null ? FocusReturnAfterWindow()
                : Keyboard.FocusedElement is DependencyObject inIt and IInputElement element && GetWindow(inIt) == returnTo
                    ? () => element.Focus()
                    : null;
        }

        // Single-instance: this window is modeless (see below), so a second open request
        // would otherwise stack another copy. Bring the existing one forward — and if this
        // request carries a rule prefilled from the current message (Ctrl+Shift+T), add it
        // to the open window rather than silently dropping it.
        if (_rulesWindow is { IsLoaded: true } existing)
        {
            // Forward first: the rule editor the template opens then keeps focus, instead of the owner taking
            // activation back, and anything the window announces comes from the active window.
            NoteWhereRulesReturns();
            existing.Activate();
            if (template != null && existing is UnifiedRulesWindow urw)
                urw.PrefillFromTemplate(template);
            return;
        }

        // Remember what had focus so we can restore it when the (modeless) window closes;
        // modal ShowDialog() returned focus to the owner automatically, Show() does not.
        NoteWhereRulesReturns();

        var accounts = _vm.Accounts.ToList();

        // On-demand "Run on Existing Mail" (issue #346): the VM has no local store, so the owner runs
        // client rules over cached mail off the UI thread and returns what each rule moved or deleted (#949).
        async Task<ExistingMailRunReport> RunClientRulesOnExisting(Guid? accountScope)
        {
            // Client rules act on the Inbox only (issue #346 follow-up). Resolve each account's Inbox
            // here, where folder kinds are known, and hand the map to the rule service so it never
            // moves or deletes mail out of Sent/Archive/Junk/Trash/custom folders. A Graph inbox's id
            // is never "INBOX", so Kind == Inbox is the load-bearing check; the name match only covers
            // IMAP accounts whose folder tree isn't yet kind-tagged.
            //
            // accountScope (#493): the unified window is one account at a time, so it passes the account
            // in its picker and we run only that one — never rules the user can't see. The parameter stays
            // nullable (null = every account) so a future all-accounts caller can reuse this unchanged.
            var inboxByAccount = new Dictionary<Guid, string>();
            foreach (var (accountId, folders) in _vm.CachedFolders)
            {
                if (accountScope is { } scope && accountId != scope) continue;
                // Client-side rules do not run on a shared mailbox (#678).
                if (_vm.ResolveAccountById(accountId) is { IsShared: true }) continue;
                // Since #516 the folder cache is restored from disk at launch, so an entry here no
                // longer implies the account connected. The fail-closed rule below depends on
                // "couldn't resolve an Inbox" meaning "not connected", so ask directly.
                if (!_vm.IsAccountReady(accountId)) continue;
                var inbox = folders.FirstOrDefault(f =>
                    f.Kind == SpecialFolderKind.Inbox ||
                    string.Equals(f.FullName, "INBOX", StringComparison.OrdinalIgnoreCase));
                if (inbox != null) inboxByAccount[accountId] = inbox.FullName;
            }

            // Fail-closed: any in-scope account whose Inbox we couldn't resolve (not connected/enumerated
            // yet) is skipped by the rule service rather than guessed at. Log which ones so a "my rules
            // didn't run on account X" report is diagnosable — the run is otherwise silent about it.
            var skipped = _vm.Accounts
                .Where(a => (accountScope is null || a.Id == accountScope) && !a.IsShared && !inboxByAccount.ContainsKey(a.Id))
                .ToList();
            if (skipped.Count > 0)
                LogService.Log($"Run on Existing Mail: skipping {skipped.Count} account(s) with no resolved Inbox: " +
                    string.Join(", ", skipped.Select(a => a.AccountLabel)));

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var report = await Task.Run(() => _ruleService.ApplyRulesToExistingAsync(_localStore, inboxByAccount, cts.Token));
            if (report.Removed.Count > 0)
                _vm.RefreshCommand.Execute(null);
            return report;
        }

        // Unowned (issue #347) so the window reads its own title, not the main window's. Modeless
        // (.Show) — a modal loop over the live WebView2 reading pane hard-deadlocks with a screen
        // reader (GrabAddresses). The shared Closed handler below works for the window.
        // Messages the Test Rule action runs against.
        var selectedMessages = _vm.Messages.ToList();

        // Lets the rule editors' target-folder picker create a folder on the spot (#645). The two
        // halves are separated because the picker is modal: creation only refreshes the cache, and
        // the main-window folder tree rebuild waits until the picker has closed (CLAUDE.md, "Modal
        // Dialog Rules"). ForRuleTarget decides whether to offer the button, since which account the
        // folder would go in only settles once the rule the user is editing is known.
        var folderCreation = new FolderCreationSupport(
            (accountId, parentFullName, name) =>
                _vm.CreateFolderReturningFoldersAsync(accountId, parentFullName, name),
            _vm.CommitPendingFolderTreeRebuild,
            // Rename Folder in the same picker (#1083), deferred the same way.
            PickerRenameSupport());

        // One rules window for every account (#550). The unified single-list manager (spec §20) is now
        // THE rules UI: an IMAP or personal-Graph account simply shows its client rules — the same set
        // the retired client-only manager showed — in the same window a work/school Graph account sees
        // its server rules in, and the window adapts per selected account via AccountSupportsServerRules.
        // There is no longer a chooser to drift out of step with that gate.
        //
        // The server-rule service is always passed in: server-side rules are a shipped capability, no
        // longer feature-gated. Whether any actually load is still a per-account question the VM answers
        // (AccountSupportsServerRules is false for non-work/school-Graph accounts, so nothing server-side
        // loads for them). Seed the picker with the account the user is in; from a view that spans
        // accounts this is null, and the VM falls back to the default account, then the first.
        var unifiedVm = new UnifiedRulesViewModel(
            _ruleService, _serverRuleService, accounts, _vm.CachedFolders, accountContext ?? _vm.RulesAccountContext,
            selectedMessagesForTest: selectedMessages, configService: _configService, sounds: _vm.Sounds);
        unifiedVm.RunOnExistingRequested += RunClientRulesOnExisting;
        // The window prefills from the template (Ctrl+Shift+T) in its Loaded handler, once shown.
        Window dialog = new UnifiedRulesWindow(unifiedVm, accounts, _vm.CachedFolders, template, folderCreation);

        _rulesWindow = dialog;
        // A folder renamed while the window is open (#1083) is followed in its list and its editors:
        // see OnFolderRenamed. Cleared in the Closed handler below.
        _rulesVm = unifiedVm;

        // Modeless (.Show, NOT .ShowDialog). Opening this window modally over MainWindow's
        // live WebView2 reading pane hard-deadlocks the UI thread when a screen reader focuses
        // one of its editable TextBoxes — e.g. arrow to a rule and Tab into the Name field.
        // That is the GrabAddresses lockup class: a modal nested message loop + editable text +
        // out-of-process WebView2 UIA provider + screen reader combine into a cross-apartment
        // STA wait that never resolves. See CLAUDE.md "Modal Dialog Rules". Because Show() does
        // not block, the after-close work runs from the Closed handler rather than inline.
        dialog.Closed += (_, _) =>
        {
            _rulesWindow = null;
            _rulesVm = null;
            var returnTo = _rulesReturnTo;
            var returnFocus = _rulesReturnFocus;
            _rulesReturnTo = null;
            _rulesReturnFocus = null;

            // Return focus to where it was before opening (falling back to the message list);
            // Show() does not restore owner focus the way ShowDialog() did. Opened from a message
            // window that is still open, that window is where the user goes back to.
            if (returnTo is { IsLoaded: true })
            {
                returnTo.Activate();
                returnFocus?.Invoke();
            }
            else
            {
                Activate();
                if (returnTo is null) returnFocus?.Invoke();
                else PutLostFocusBack();   // the message window has closed
            }

            // Refresh the rules status text now that the window has closed.
            _vm.UpdateRulesStatusText();

            // #336: closing the Rules Manager no longer reprocesses the whole cache. Client rules
            // apply to newly-arrived Inbox mail only; retroactively tidying existing mail is now an
            // explicit, user-invoked action ("Run on Existing Mail", #346) rather than an implicit
            // side-effect of closing this dialog, which used to silently move/delete cached mail and
            // could double-act on messages a server-side rule had already filed elsewhere.
        };

        dialog.Show();
    }

    private void RulesStatusButton_Click(object sender, RoutedEventArgs e) => OpenRulesManager();

    /// <summary>
    /// Creates a <see cref="FolderPickerWindow"/> offering the accounts that own the given messages,
    /// and every other account that can take messages from elsewhere (#929). The server's MOVE and COPY
    /// are connection-scoped and reach only the source account's folders, so a destination in another
    /// account is filled by copying each original across (MainViewModel.TransferAsync), which routes by
    /// the destination's AccountId and never by folder name alone. An account that cannot take messages
    /// from elsewhere (Microsoft 365, for now) is offered only for its own messages.
    /// </summary>
    /// <param name="copy">
    /// Whether this is a copy rather than a move. Passed rather than inferred from the title
    /// because it selects which remembered destination the picker opens on, and reading that off
    /// display text would break the moment a title was reworded.
    /// </param>
    private FolderPickerWindow BuildMessageFolderPicker(
        IEnumerable<MailMessageSummary> messages, string title, bool copy)
    {
        var list     = messages.ToList();
        var ids      = list.Select(m => m.AccountId).ToHashSet();
        bool Offered(Guid accountId) => ids.Contains(accountId) || _vm.CanTakeMessagesFromOtherAccounts(accountId);
        var accounts = _vm.Accounts.Where(a => Offered(a.Id));
        var folders  = _vm.CachedFolders
                          .Where(kv => Offered(kv.Key))
                          .ToDictionary(kv => kv.Key, kv => kv.Value);
        return new FolderPickerWindow(accounts, folders, title: title, useTreeView: true,
            // Where this account last filed, falling back to where the messages are now (#490).
            // Filing is repetitive, so the place the user keeps choosing beats the place they
            // are leaving (#515).
            initialFolder: _vm.LastDestinationFor(list, copy) ?? CurrentFolderOf(list, folders),
            // Every backend can create folders, POP3 included since #794 (in the store, not on a
            // server), so the picker always offers New Folder.
            folderCreator: (accountId, parentFullName, name) =>
                _vm.CreateFolderReturningFoldersAsync(accountId, parentFullName, name),
            // Rename Folder (#1083). Every caller commits the deferred tree rebuild on close.
            folderRenamer: PickerRenameSupport())
            { Owner = this };
    }

    /// <summary>
    /// The folder the messages are being moved out of, so the picker opens there rather than on an
    /// empty tree. Taken from the messages themselves, not the folder-tree selection, so it is still
    /// right in the aggregate views, where the selection is All Inboxes and each message's real
    /// folder is the only meaningful "here". Null when the selection spans folders — there is no
    /// single place the user came from — and the picker falls back to the first folder.
    /// </summary>
    private static MailFolderModel? CurrentFolderOf(
        IReadOnlyCollection<MailMessageSummary> messages,
        Dictionary<Guid, List<MailFolderModel>> folders)
    {
        var origins = messages.Select(m => (m.AccountId, m.FolderName)).Distinct().ToList();
        if (origins.Count != 1 || !folders.TryGetValue(origins[0].AccountId, out var list))
            return null;

        return list.FirstOrDefault(f =>
            string.Equals(f.FullName, origins[0].FolderName, StringComparison.Ordinal));
    }

    private void RebuildViewsMenu()
    {
        // Remove all dynamically-inserted view items (everything before the separator).
        while (ViewsMenuItem.Items.Count > 0 &&
               ViewsMenuItem.Items[0] is not Separator)
            ViewsMenuItem.Items.RemoveAt(0);

        var views = _vm.SavedViews;

        // Show/hide the separator.
        ViewsMenuSeparator.Visibility = views.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Insert one item per saved view, in order.
        for (int i = 0; i < views.Count; i++)
        {
            var view    = views[i];
            var item    = new MenuItem
            {
                Header      = view.Name,
                IsCheckable = true,
                IsChecked   = view.Id == _vm.ActiveView?.Id,
                Tag         = view.Id,
            };
            var viewId  = view.Id.ToString();
            item.Click += (_, _) => _vm.SelectViewCommand.Execute(viewId);

            // The view's hotkey, if one is assigned, shown and spoken from its registry command (#849).
            CommandShortcut.SetId(item, $"view.saved.{viewId}");

            ViewsMenuItem.Items.Insert(i, item);
        }
    }

    /// <summary>
    /// Updates IsChecked on the dynamic view menu items to reflect the currently active view.
    /// Called when ActiveView changes; faster than a full menu rebuild.
    /// </summary>
    private void UpdateViewMenuCheckmarks()
    {
        foreach (var obj in ViewsMenuItem.Items)
        {
            if (obj is MenuItem { Tag: Guid id } item)
                item.IsChecked = id == _vm.ActiveView?.Id;
        }
    }

    // ── Context-menu Flags submenus ──────────────────────────────────────────

    /// <summary>
    /// Puts Create Rule from Message, and the separator above it, into the menu or takes them out. Taken
    /// out on a shared mailbox's message (#678), not grayed or collapsed: WPF skips a disabled menu item
    /// when arrowing, so a grayed one could be seen but never reached; and a collapsed one stays in the
    /// accessibility tree and in every item's position and set size (a screen reader heard 9 items with 8
    /// reachable). Out of the menu, it is simply not there, and WPF's own counting is right.
    /// <paramref name="index"/> is where the separator sits when both are in.
    /// </summary>
    internal static void ShowCreateRuleItem(ContextMenu menu, int index, Separator separator, MenuItem item, bool offered)
    {
        if (offered == menu.Items.Contains(item)) return;
        if (offered)
        {
            var at = Math.Min(index, menu.Items.Count);
            menu.Items.Insert(at, separator);
            menu.Items.Insert(at + 1, item);
        }
        else
        {
            menu.Items.Remove(item);
            menu.Items.Remove(separator);
        }
    }

    // Held here because they leave the menu's Items while withdrawn; found by their tags at construction.
    private Separator? _createRuleSeparator;
    private MenuItem? _createRuleItem;
    private int _createRuleIndex;

    private void ApplyCreateRuleOffer()
    {
        if (_createRuleSeparator is null || _createRuleItem is null) return;
        ShowCreateRuleItem((ContextMenu)FindResource("MessageContextMenu"), _createRuleIndex,
                           _createRuleSeparator, _createRuleItem, _vm.CanCreateRuleFromMessage());
    }

    private void OfferCreateRuleItem()
    {
        // Re-check the enabled state too, which otherwise updates only as the selection moves, so an item
        // in the menu is never a grayed one (an account list reload can change the answer under a selection).
        _vm.CreateRuleFromMessageCommand.NotifyCanExecuteChanged();
        ApplyCreateRuleOffer();
    }

    private static MenuItem? FindFlagsSubmenu(ContextMenu menu)
    {
        foreach (var item in menu.Items)
            if (item is MenuItem { Tag: "FlagsSubmenu" } m) return m;
        return null;
    }

    private void PopulateFlagSubmenuForMessage(MenuItem flagsMenu, MailMessageSummary? msg)
    {
        flagsMenu.Items.Clear();
        foreach (var flag in _vm.FlagDefinitions)
        {
            var flagId   = flag.Id.ToString();
            var flagName = flag.Name;
            var item     = new MenuItem
            {
                Header      = flagName,
                IsCheckable = true,
                IsChecked   = msg?.FlagId == flagId,
            };
            item.Click += (_, _) =>
            {
                if (msg == null) return;
                var newId = msg.FlagId == flagId ? null : flagId;
                _ = _vm.SetMessageFlagAsync(msg, newId);
            };
            flagsMenu.Items.Add(item);
        }
        flagsMenu.Items.Add(new Separator());
        var clearItem = new MenuItem { Header = "C_lear Flag", IsEnabled = msg?.IsFlagged == true };
        clearItem.Click += (_, _) => { if (msg != null) _ = _vm.SetMessageFlagAsync(msg, null); };
        flagsMenu.Items.Add(clearItem);
        flagsMenu.Items.Add(new Separator());
        var manageItem = new MenuItem { Header = "_Manage Flags…" };
        CommandShortcut.SetId(manageItem, "mail.openFlagManager");
        manageItem.Click += (_, _) => OpenFlagManager();
        flagsMenu.Items.Add(manageItem);
    }

    private void PopulateFlagSubmenuForGroup(MenuItem flagsMenu, IReadOnlyList<MailMessageSummary> messages)
    {
        flagsMenu.Items.Clear();
        foreach (var flag in _vm.FlagDefinitions)
        {
            var flagId   = flag.Id.ToString();
            var flagName = flag.Name;
            var item     = new MenuItem { Header = flagName };
            item.Click += (_, _) => _ = _vm.SetGroupFlagAsync(messages, flagId);
            flagsMenu.Items.Add(item);
        }
        flagsMenu.Items.Add(new Separator());
        var clearItem = new MenuItem { Header = "C_lear Flag", IsEnabled = messages.Any(m => m.IsFlagged) };
        clearItem.Click += (_, _) => _ = _vm.SetGroupFlagAsync(messages, null);
        flagsMenu.Items.Add(clearItem);
        flagsMenu.Items.Add(new Separator());
        var manageItem = new MenuItem { Header = "_Manage Flags…" };
        CommandShortcut.SetId(manageItem, "mail.openFlagManager");
        manageItem.Click += (_, _) => OpenFlagManager();
        flagsMenu.Items.Add(manageItem);
    }

    private void RebuildMessageContextFlagsSubmenu()
    {
        var menu = (ContextMenu)FindResource("MessageContextMenu");
        if (FindFlagsSubmenu(menu) is not { } sub) return;
        PopulateFlagSubmenuForMessage(sub, _vm.SelectedMessage);
    }

    private void RebuildConversationContextFlagsSubmenu()
    {
        var menu = (ContextMenu)FindResource("ConversationGroupContextMenu");
        if (FindFlagsSubmenu(menu) is not { } sub) return;
        if (ConversationTree.SelectedItem is ConversationGroup group)
            PopulateFlagSubmenuForGroup(sub, group.Messages);
        else
            sub.Items.Clear();
    }

    private void RebuildSenderContextFlagsSubmenu()
    {
        var menu = (ContextMenu)FindResource("SenderGroupContextMenu");
        if (FindFlagsSubmenu(menu) is not { } sub) return;
        if (SenderGroupTree.SelectedItem is SenderGroup group)
            PopulateFlagSubmenuForGroup(sub, group.Messages);
        else
            sub.Items.Clear();
    }

    private void RebuildToContextFlagsSubmenu()
    {
        var menu = (ContextMenu)FindResource("ToGroupContextMenu");
        if (FindFlagsSubmenu(menu) is not { } sub) return;
        if (ToGroupTree.SelectedItem is SenderGroup group)
            PopulateFlagSubmenuForGroup(sub, group.Messages);
        else
            sub.Items.Clear();
    }

    private void RebuildFlagSubmenuItems()
    {
        // Items 0 = "All Flagged", 1 = Separator — keep those, remove the rest.
        while (FilterFlaggedItem.Items.Count > 2)
            FilterFlaggedItem.Items.RemoveAt(2);

        foreach (var flag in _vm.FlagDefinitions)
        {
            var flagId = flag.Id.ToString();
            var item = new MenuItem { Header = flag.Name, IsCheckable = true, Tag = flagId };
            // The flag's own command (#1010), so a key the user gives it is shown and reported here.
            CommandShortcut.SetId(item, MainViewModel.FlagFilterCommandPrefix + flagId);
            item.Click += (_, _) => _vm.SetFlagFilterCommand.Execute(flagId);
            FilterFlaggedItem.Items.Add(item);
        }
        UpdateFlagSubmenuChecks();
    }

    private void UpdateFlagSubmenuChecks()
    {
        for (int i = 2; i < FilterFlaggedItem.Items.Count; i++)
        {
            if (FilterFlaggedItem.Items[i] is MenuItem { Tag: string flagId } item)
                item.IsChecked = _vm.ActiveFilter == MessageFilter.Flagged
                    && _vm.ActiveFlagFilterId == flagId;
        }
    }

}
