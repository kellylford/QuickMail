using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Standalone window that shows a single message outside the main window.
/// Opened via Ctrl+Enter or MessageOpenMode = Window.
/// Each has its own WebView2, in the one browser process they all share (see <see cref="KeptBrowser"/>).
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "_loadCts is cancelled and replaced in OnClosing; WPF never calls Dispose on a Window, so implementing IDisposable would be dead code.")]
public partial class MessageWindow : Window, IParksMessageBodyFocus
{
    private readonly MessageWindowViewModel _vm;
    private bool _webViewReady;
    private int  _renderVersion;

    private CancellationTokenSource _loadCts = new();
    private PropertyChangedEventHandler? _vmPropertyChangedHandler;

    // Services needed for loading message bodies.
    private readonly IMailService        _imap;
    private readonly ILocalStoreService  _localStore;
    private readonly CoreWebView2Environment? _sharedEnv;
    private readonly IThemeService?      _themeService;
    private readonly IConfigService?     _configService;

    // Local command registry for the command palette (issue 53).
    private readonly CommandRegistry _localRegistry = new();

    /// <summary>Pairs this window's navigations with the links the user activated (#728 review).</summary>
    private readonly LinkActivationGate _linkGate = new();

    // F6 focus cycle: 0=Toolbar, 1=Headers, 2=Body
    private int _f6FocusStop;

    // Lets the link context menu claim the Escape that dismisses it (issue #671).
    private LinkContextMenuSupport.LinkMenuState? _linkMenu;

    /// <summary>Follows a folder renamed in the main window (#1083); see <see cref="MessageWindowViewModel.ApplyFolderRename"/>.</summary>
    internal void ApplyFolderRename(FolderRename rename) => _vm.ApplyFolderRename(rename);

    /// <summary>
    /// True once focus has been in this window's browser, while that browser is running. A screen reader
    /// attaches to a browser process when focus first goes into it, so only such a process is worth
    /// keeping for the next message (#1481); see <see cref="KeptBrowser"/>.
    /// </summary>
    internal bool BrowserHasHadFocus { get; private set; }

    /// <summary>True once this window's browser process has crashed, which its WebView2 does not recover from.</summary>
    private bool _browserEnded;

    public MessageWindow(
        MessageWindowViewModel vm,
        IMailService imap,
        ILocalStoreService localStore,
        CoreWebView2Environment? sharedEnv = null,
        IThemeService? themeService = null,
        IConfigService? configService = null)
    {
        _vm            = vm;
        _imap          = imap;
        _localStore    = localStore;
        _sharedEnv     = sharedEnv;
        _themeService  = themeService;
        _configService = configService;

        InitializeComponent();
        DataContext = vm;

        if (_themeService != null)
            _themeService.ThemeChanged += OnThemeChanged;

        vm.RequestClose            += _ => Close();
        vm.RequestMoveToMainWindow += OnMoveToMainWindowRequested;
        _vmPropertyChangedHandler   = async (_, e) =>
        {
            if (e.PropertyName == nameof(MessageWindowViewModel.SelectedMessage))
                await LoadSelectedMessageAsync();
        };
        vm.PropertyChanged += _vmPropertyChangedHandler;

        RegisterLocalCommands();
        if (_configService != null)
            _localRegistry.ApplyUserOverrides(TranslateMainOverrides(_configService.Load().CustomHotkeys));
        // After the commands and the user's keys, so the menus and toolbar show them at once (#849).
        CommandShortcut.SetRegistry(this, _localRegistry);

        // The control raises GotFocus on itself whenever its browser takes focus, however it got there.
        MessageBody.GotFocus += (_, _) => { if (_webViewReady && !_browserEnded) BrowserHasHadFocus = true; };

        Loaded += OnLoaded;
    }

    /// <summary>
    /// This window's commands that are the main window's commands for the same action, keyed by this
    /// window's id. Keys are customized in Settings against the main window's ids, so a key the user
    /// reassigned there is carried over to the same action here through this table. Without it the
    /// message window kept the default keys whatever the user had chosen.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> MainCommandIds =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["message.newMessage"]      = "mail.new",
            ["message.reply"]           = "mail.reply",
            ["message.replyAll"]        = "mail.replyAll",
            ["message.forward"]         = "mail.forward",
            ["message.editAsNew"]       = "mail.editAsNew",
            ["message.delete"]          = "mail.delete",
            ["message.archive"]         = "mail.archive",
            ["message.markRead"]        = "mail.markRead",
            ["message.markUnread"]      = "mail.markUnread",
            ["message.copyAttachment"]  = "mail.copyAttachment",
            ["message.copyAllAttachments"] = "mail.copyAllAttachments",
            ["message.grabAddresses"]   = "contacts.grabAddresses",
            ["message.createRule"]      = "mail.createRuleFromMessage",
            ["window.manageRules"]      = "mail.rules",
            ["window.togglePlainText"]  = "view.togglePlainText",
            ["window.loadPictures"]     = "view.loadPictures",
            ["window.focusAttachments"] = "view.focusAttachments",
            ["message.save"]            = "mail.save",
            ["message.saveAs"]          = "mail.saveAs",
            ["message.print"]           = "mail.print",
            ["window.toggleWatch"]      = "mail.toggleWatch",
            ["window.acceptInvite"]     = "mail.acceptInvite",
            ["window.tentativeInvite"]  = "mail.tentativeInvite",
            ["window.declineInvite"]    = "mail.declineInvite",
            ["window.close"]            = "mail.closeMessage",
        };

    /// <summary>Takes the main window's key assignments after Settings has changed them (#849).</summary>
    internal void ApplyMainWindowKeys(IEnumerable<HotkeyBinding> mainBindings) =>
        _localRegistry.ApplyUserOverrides(TranslateMainOverrides(mainBindings));

    /// <summary>The user's key assignments for the main window's commands, re-keyed to this window's ids.</summary>
    internal static List<HotkeyBinding> TranslateMainOverrides(IEnumerable<HotkeyBinding> mainBindings)
    {
        var byMainId = mainBindings
            .Where(b => !string.IsNullOrEmpty(b.CommandId))
            .GroupBy(b => b.CommandId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var local = new List<HotkeyBinding>();
        foreach (var (localId, mainId) in MainCommandIds)
        {
            if (!byMainId.TryGetValue(mainId, out var bindings)) continue;
            local.AddRange(bindings.Select(b => new HotkeyBinding
            {
                CommandId = localId, Gesture = b.Gesture, Key = b.Key, Modifiers = b.Modifiers,
            }));
        }
        return local;
    }

    private void RegisterLocalCommands()
    {
        // New Message (#1350), as in the main window and Outlook's message window.
        _localRegistry.Register(new CommandDefinition(
            id: "message.newMessage", category: "Mail", title: "New Message",
            execute: () => _vm.NewMessageCommand.Execute(null),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control));

        _localRegistry.Register(new CommandDefinition(
            id: "message.reply", category: "Mail", title: "Reply",
            execute: () => _vm.ReplyCommand.Execute(null),
            defaultKey: Key.R, defaultModifiers: ModifierKeys.Control));

        _localRegistry.Register(new CommandDefinition(
            id: "message.replyAll", category: "Mail", title: "Reply All",
            execute: () => _vm.ReplyAllCommand.Execute(null),
            defaultKey: Key.R, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "message.forward", category: "Mail", title: "Forward",
            execute: () => _vm.ForwardCommand.Execute(null),
            defaultKey: Key.F, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        // Edit as New Message (#1151), for any message, an opened .eml file included. No default key,
        // as on the main window; a key assigned there to mail.editAsNew is carried over (MainCommandIds).
        _localRegistry.Register(new CommandDefinition(
            id: "message.editAsNew", category: "Mail", title: "Edit as New Message",
            description: "Start a new message with this message's recipients, subject, body and attachments",
            execute: () => _vm.EditAsNewMessageCommand.Execute(null)));

        _localRegistry.Register(new CommandDefinition(
            id: "message.delete", category: "Mail", title: "Delete",
            execute: () => _vm.DeleteMessageCommand.Execute(null),
            defaultKey: Key.Delete, defaultModifiers: ModifierKeys.None,
            isAvailable: () => _vm.IsInMailbox));

        // The main window's Move to Archive, on this window's message (#1010).
        _localRegistry.Register(new CommandDefinition(
            id: "message.archive", category: "Mail", title: "Move to Archive",
            execute: () => _vm.ArchiveMessageCommand.Execute(null),
            defaultKey: Key.M, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "message.markRead", category: "Mail", title: "Mark as Read",
            execute: () => _vm.MarkReadCommand.Execute(null),
            defaultKey: Key.Q, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "message.markUnread", category: "Mail", title: "Mark as Unread",
            execute: () => _vm.MarkUnreadCommand.Execute(null),
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "message.grabAddresses", category: "Contacts", title: "Grab Addresses from Message",
            execute: () => _vm.GrabAddressesCommand.Execute(null),
            defaultKey: Key.G, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        // The main window's gestures for the same two actions. Neither was here, so a message read in
        // its own window could not become a rule, nor could the Rules Manager be reached from it.
        _localRegistry.Register(new CommandDefinition(
            id: "message.createRule", category: "Mail", title: "Create Rule from Message",
            execute: () => _vm.CreateRuleFromMessageCommand.Execute(null),
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "window.manageRules", category: "Mail", title: "Manage Rules",
            execute: () => _vm.ManageRulesCommand.Execute(null),
            defaultKey: Key.L, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "window.togglePlainText", category: "View", title: "Toggle Plain Text View",
            execute: TogglePlainTextView,
            defaultKey: Key.H, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "window.loadPictures", category: "View", title: "Load Pictures",
            execute: LoadWebPictures,
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "window.previousMessage", category: "Mail", title: "Previous Message",
            execute: () => _vm.PreviousMessageCommand.Execute(null),
            defaultKey: Key.Left, defaultModifiers: ModifierKeys.Alt,
            isAvailable: () => _vm.CanNavigatePrevious));

        _localRegistry.Register(new CommandDefinition(
            id: "window.nextMessage", category: "Mail", title: "Next Message",
            execute: () => _vm.NextMessageCommand.Execute(null),
            defaultKey: Key.Right, defaultModifiers: ModifierKeys.Alt,
            isAvailable: () => _vm.CanNavigateNext));

        _localRegistry.Register(new CommandDefinition(
            id: "window.focusAttachments", category: "View", title: "Focus Attachment List",
            execute: FocusAttachmentList,
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Alt));

        _localRegistry.Register(new CommandDefinition(
            id: "window.moveToMainWindow", category: "View", title: "Move to Main Window",
            execute: () => _vm.MoveToMainWindowCommand.Execute(null),
            isAvailable: () => _vm.IsInMailbox));

        // Copy attachments to the Windows clipboard as files (#929). Scoped to the attachment list,
        // so Ctrl+C anywhere else in this window keeps copying text.
        _localRegistry.Register(new CommandDefinition(
            id: "message.copyAttachment", category: "Mail", title: "Copy Attachment",
            description: "Copy the selected attachment, to paste into Explorer or a message",
            execute: async () =>
            {
                if (AttachmentList.SelectedItem is AttachmentModel att)
                    await _vm.CopyAttachmentCommand.ExecuteAsync(att);
            },
            defaultKey: Key.C, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => AttachmentList.IsKeyboardFocusWithin && AttachmentList.SelectedItem is AttachmentModel));

        _localRegistry.Register(new CommandDefinition(
            id: "message.copyAllAttachments", category: "Mail", title: "Copy All Attachments",
            description: "Copy every attachment of this message, to paste into Explorer or a message",
            execute: async () => await _vm.CopyAllAttachmentsCommand.ExecuteAsync(null),
            isAvailable: () => _vm.MessageDetail?.Attachments.Count > 0));

        // Save, Save As and Print (#728) - the same gestures as the main window's. The work is routed
        // back to MainViewModel (SaveAction and friends), with this window's own dialogs (SaveUi).
        _localRegistry.Register(new CommandDefinition(
            id: "message.save", category: "Mail", title: "Save",
            description: "Save this message in your default format and folder, without asking",
            execute: () => _vm.SaveMessageCommand.Execute(null),
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Control));

        _localRegistry.Register(new CommandDefinition(
            id: "message.saveAs", category: "Mail", title: "Save As…",
            description: "Choose where to save this message, and in which format",
            execute: () => _vm.SaveMessageAsCommand.Execute(null),
            defaultKey: Key.F12, defaultModifiers: ModifierKeys.None));

        _localRegistry.Register(new CommandDefinition(
            id: "message.print", category: "Mail", title: "Print…",
            execute: () => _vm.PrintMessageCommand.Execute(null),
            defaultKey: Key.P, defaultModifiers: ModifierKeys.Control));

        // Ctrl+Shift+W here too, so watching a thread works at the moment you are actually reading
        // it. This window owns a separate registry, which is why the main window's registration
        // does not reach it. The work itself is routed back to MainViewModel (see
        // WatchToggleRequested) rather than done here: the watch list is one thing, and the main
        // window has rows and a possibly-open watched folder to keep in step with it.
        _localRegistry.Register(new CommandDefinition(
            id: "window.toggleWatch", category: "Mail", title: "Watch Conversation",
            description: "Watch or unwatch this message's conversation",
            execute: RequestWatchToggle,
            defaultKey: Key.W, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            // Any open message, a blank subject included: the main window's toggle says why a
            // blank or "Re:"-only subject cannot be watched. An unavailable key would say nothing.
            isAvailable: () => _vm.SelectedMessage is not null));

        // Answering an invitation is otherwise reachable only by tabbing to the links inside the
        // card's document. No default keys — the palette is the discoverable route, and the New
        // Window Checklist wants window-scoped actions there whether or not they have a gesture.
        // Category "Mail" matches mail.acceptInvite and friends in MainViewModel: the same three
        // actions must not group differently depending on which palette the user opened.
        _localRegistry.Register(new CommandDefinition(
            id: "window.acceptInvite", category: "Mail", title: "Accept Invitation",
            execute: () => RespondToInvite(InviteResponse.Accept),
            isAvailable: CanRespondToInvite));

        _localRegistry.Register(new CommandDefinition(
            id: "window.tentativeInvite", category: "Mail", title: "Tentatively Accept Invitation",
            execute: () => RespondToInvite(InviteResponse.Tentative),
            isAvailable: CanRespondToInvite));

        _localRegistry.Register(new CommandDefinition(
            id: "window.declineInvite", category: "Mail", title: "Decline Invitation",
            execute: () => RespondToInvite(InviteResponse.Decline),
            isAvailable: CanRespondToInvite));

        _localRegistry.Register(new CommandDefinition(
            id: "window.close", category: "View", title: "Close Window",
            execute: Close,
            defaultKey: Key.W, defaultModifiers: ModifierKeys.Control));
    }

    /// <summary>
    /// Raised when the user asks to watch or unwatch the open message's conversation. The main
    /// window handles it, so the watch list has exactly one writer and the main window's rows and
    /// watched folder stay in step. Carries the subject because that is the whole input.
    /// </summary>
    public event Action<string>? WatchToggleRequested;

    // A blank subject is passed on too: the main window's toggle refuses it with one result,
    // spoken in this window, as it does for "Re:" alone. Dropping it here said nothing at all.
    private void RequestWatchToggle()
    {
        if (_vm.SelectedMessage is { } message)
            WatchToggleRequested?.Invoke(message.Subject);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        AccessibilityHelper.RegisterDebugInputTrace(this);

        // Alt pressed while reading: see MenuBarAccess.
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnWmKeyMenu);
        MainMenuBar.IsKeyboardFocusWithinChanged += OnMenuBarFocusWithinChanged;
        Deactivated += (_, _) => _bodyFocusedBeforeDeactivation = HostedWindowFocus.IsWithin(MessageBody);
        Activated += OnActivated;

        try
        {
            var env = _sharedEnv ?? await CoreWebView2Environment.CreateAsync(null,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                             "QuickMail", "WebView2"));
            await MessageBody.EnsureCoreWebView2Async(env);
            _webViewReady = true;
            // Pictures sent inside a message are served from the message itself (#729).
            _pictureHost = EmbeddedPictureHost.Attach(MessageBody.CoreWebView2, env);

            // Off, then on again once the handler that empties the menu is attached. The setting
            // DEFAULTS to true, so without turning it off first a throw before the handler was
            // wired would leave Chromium's own menu live on untrusted content. It has to end up
            // true because ContextMenuRequested is not raised at all with it off, and that event
            // is how the link menu is built (#671). Chromium's own items never reach the user —
            // LinkContextMenuSupport clears the collection and adds only ours, so Save as,
            // Inspect and Open link in new window (the in-app popup #483 was about) are gone.
            MessageBody.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _linkMenu = LinkContextMenuSupport.Attach(
                MessageBody.CoreWebView2, env, ClipboardService.Default,
                ReportLinkMenuResult, ComposeFromLink);
            MessageBody.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            MessageBody.CoreWebView2.Settings.AreDevToolsEnabled             = false;
            MessageBody.CoreWebView2.Settings.IsStatusBarEnabled             = false;
            // IsScriptEnabled is deliberately left at its default of true — see the note at the
            // matching block in MainWindow. Turning it off blocks page script but also stops every
            // callback a host-injected script registers, which would strand focus inside this
            // document by killing the keydown relay below.

            ApplyWebViewColorScheme();

            // Relay Escape, Shift+Tab, F6 / Shift+F6, Ctrl+W, Ctrl+F4 and Ctrl+Shift+W from inside the WebView.
            //
            // Focus lands INSIDE this document as soon as the window opens, so a gesture that is
            // only handled by the WPF key ladder is unreachable in practice — which is why watching
            // a thread had to be relayed here as well as registered there. Both Ctrl+W tests accept
            // either case, since Caps Lock flips it, so Ctrl+W's checks that Shift is up: the case of
            // the key says nothing about Shift.
            await MessageBody.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "window.addEventListener('keydown',function(e){" +
                "if(e.key==='Escape'){window.chrome.webview.postMessage('escape');e.preventDefault();}" +
                // Shift+Tab moves to the previous link, and leaves for the last header field only from
                // the first one (#1245).
                MessageBodyFocus.ShiftTabRelay +
                "else if(e.key==='F6'&&!e.shiftKey){window.chrome.webview.postMessage('f6');e.preventDefault();}" +
                "else if(e.key==='F6'&&e.shiftKey){window.chrome.webview.postMessage('shift-f6');e.preventDefault();}" +
                "else if(e.altKey&&(e.key==='a'||e.key==='A')){window.chrome.webview.postMessage('focus-attachments');e.preventDefault();}" +
                "else if(e.ctrlKey&&e.shiftKey&&(e.key==='w'||e.key==='W')){window.chrome.webview.postMessage('ctrl-shift-w');e.preventDefault();}" +
                "else if(e.ctrlKey&&!e.shiftKey&&(e.key==='w'||e.key==='W')){window.chrome.webview.postMessage('ctrl-w');e.preventDefault();}" +
                // Ctrl+F4, Windows' Close Document Window key, closes the window as Ctrl+W does.
                "else if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&e.key==='F4'){window.chrome.webview.postMessage('ctrl-f4');e.preventDefault();}" +
                "else if(e.ctrlKey&&e.shiftKey&&(e.key==='p'||e.key==='P')){window.chrome.webview.postMessage('ctrl-shift-p');e.preventDefault();}" +
                // Create Rule from Message and Manage Rules, for the same reason as Ctrl+Shift+W.
                "else if(e.ctrlKey&&e.shiftKey&&!e.altKey&&(e.key==='t'||e.key==='T')){window.chrome.webview.postMessage('ctrl-shift-t');e.preventDefault();}" +
                "else if(e.ctrlKey&&e.shiftKey&&!e.altKey&&(e.key==='l'||e.key==='L')){window.chrome.webview.postMessage('ctrl-shift-l');e.preventDefault();}" +
                // Save, Save As and Print (#728); see the reading pane's copy of this script.
                "else if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&(e.key==='s'||e.key==='S')){window.chrome.webview.postMessage('ctrl-s');e.preventDefault();}" +
                "else if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&(e.key==='p'||e.key==='P')){window.chrome.webview.postMessage('ctrl-p');e.preventDefault();}" +
                // Mark as Unread (#1416). Ctrl+U is also the browser's View Source.
                "else if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&(e.key==='u'||e.key==='U')){window.chrome.webview.postMessage('ctrl-u');e.preventDefault();}" +
                "else if(e.key==='F12'&&!e.ctrlKey&&!e.shiftKey&&!e.altKey){window.chrome.webview.postMessage('f12');e.preventDefault();}" +
                "});" +
                // The live region that link outcomes, such as "Could not open the link.", are written
                // into, as in the reading pane. Without it TextScript finds nowhere to write and the
                // outcome is silent (found in the VM test of #1196).
                LinkContextMenuSupport.StatusRegionScript +
                // And the one a command's outcome is spoken from while focus is in the message (#1416).
                MessageBodyAnnouncer.RegionScript +
                // Which link the user activated, so a navigation can be matched to it (#728 review).
                LinkActivationGate.ReportActivationsScript +
                // Alt+letter opens that menu, as it does outside the message.
                MenuBarAccess.AltKeyRelayScript);

            MessageBody.CoreWebView2.WebMessageReceived += (_, args) =>
            {
                var msg = args.TryGetWebMessageAsString();
                switch (msg)
                {
                    // A relayed escape means the DOCUMENT saw the keydown. While a native context
                    // menu owns input the page sees nothing, so this is never the Escape that
                    // dismisses a shown menu, and the shown menu's claim is deliberately not
                    // consulted. The one exception is an email link's menu still waiting for this
                    // page to answer, when no menu exists yet: that Escape cancels the waiting menu
                    // and closes nothing.
                    case "escape":
                        if (_linkMenu?.TryCancelPending() != true)
                            Dispatcher.InvokeAsync(Close, DispatcherPriority.Input);
                        break;
                    // The relayed gestures run whatever the registry has on that key, so a key the user
                    // reassigned in Settings means here what it means everywhere else in the window.
                    case "ctrl-w":       RelayGesture(Key.W, ModifierKeys.Control); break;
                    case "ctrl-shift-w": RelayGesture(Key.W, ModifierKeys.Control | ModifierKeys.Shift); break;
                    // Whatever the user assigned to Ctrl+F4 in Settings, else close the window.
                    case "ctrl-f4":      RelayGesture(Key.F4, ModifierKeys.Control, Close); break;
                    case "ctrl-shift-t": RelayGesture(Key.T, ModifierKeys.Control | ModifierKeys.Shift); break;
                    case "ctrl-shift-l": RelayGesture(Key.L, ModifierKeys.Control | ModifierKeys.Shift); break;
                    case "ctrl-shift-p": RelayCommandPalette(); break;
                    case "ctrl-s":       RelayGesture(Key.S, ModifierKeys.Control); break;
                    case "ctrl-p":       RelayGesture(Key.P, ModifierKeys.Control); break;
                    case "ctrl-u":       RelayGesture(Key.U, ModifierKeys.Control); break;
                    case "f12":          RelayGesture(Key.F12, ModifierKeys.None); break;
                    case { } alt when alt.StartsWith(MenuBarAccess.AltKeyMessagePrefix, StringComparison.Ordinal)
                                      && alt.Length == MenuBarAccess.AltKeyMessagePrefix.Length + 1:
                        var altLetter = alt[^1];
                        Dispatcher.InvokeAsync(() => OnAltKeyFromBody(altLetter), DispatcherPriority.Input);
                        break;
                    case { } activated when LinkActivationGate.TryReadActivation(activated, out var activatedHref, out var activatedToken):
                        _linkGate.NoteActivated(activatedHref, activatedToken);
                        break;
                    case "shift-tab":  Dispatcher.InvokeAsync(FocusLastHeaderField,  DispatcherPriority.Input); break;
                    case "focus-attachments": Dispatcher.InvokeAsync(FocusAttachmentList, DispatcherPriority.Input); break;
                    case "f6":         Dispatcher.InvokeAsync(() => CycleFocus(true),  DispatcherPriority.Input); break;
                    case "shift-f6":   Dispatcher.InvokeAsync(() => CycleFocus(false), DispatcherPriority.Input); break;
                }
            };

            MessageBody.CoreWebView2.NavigationStarting += (_, args) =>
            {
                var uri = args.Uri;
                if (string.IsNullOrEmpty(uri) ||
                    uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                    uri.StartsWith("data:",  StringComparison.OrdinalIgnoreCase))
                    return;
                args.Cancel = true;
                // Only a navigation the user started leaves the message; one the document starts by
                // itself (a <meta> refresh) goes nowhere. See the reading pane's handler. #728 review.
                if (!args.IsUserInitiated)
                {
                    LogService.Debug("MessageWindow: cancelled a navigation the document started on its own.");
                    return;
                }
                // The event card's RSVP buttons are quickmail: links. Cancelling the navigation is
                // what keeps this document — and its aria-live status region — alive across the reply.
                // Matched to the link the user activated, as in the reading pane.
                _linkGate.Request(uri, token => ActivatedLink.Open(uri, token, HandleQuickMailUri, OpenLink));
            };

            // A link with target="_blank" — or one activated with Ctrl/Shift/middle-click —
            // raises NewWindowRequested INSTEAD of NavigationStarting, so the handler above
            // never sees it. Left unhandled, WebView2's default is to open the URL in its own
            // popup window using QuickMail's user-data folder: no default-browser cookies,
            // passkeys, or extensions. Issue #483.
            MessageBody.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (!args.IsUserInitiated) return;   // as NavigationStarting above
                var target = args.Uri;
                // As NavigationStarting, so Ctrl+click on an invitation's Accept or Decline runs it.
                _linkGate.Request(target, token => ActivatedLink.Open(target, token, HandleQuickMailUri, OpenLink));
            };
            // A link carrying a download attribute raises DownloadStarting and nothing else — no
            // NavigationStarting, so none of the checks above — and WebView2's default is to save the
            // sender's file, under the sender's name, into Downloads. A message never downloads
            // anything; attachments are saved through QuickMail's own Save. #728 review, third pass.
            MessageBody.CoreWebView2.ProcessFailed += (_, args) =>
            {
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    _browserEnded = true;
                    BrowserHasHadFocus = false;
                }
                LogService.Log($"[ERROR] MessageWindow WebView2 ProcessFailed kind={args.ProcessFailedKind} exit={args.ExitCode} reason={args.Reason}");
            };
            MessageBody.CoreWebView2.DownloadStarting += (_, args) =>
            {
                args.Cancel = true;
                args.Handled = true;
                LogService.Debug("Message body: refused a download started from the message.");
            };

            if (_vm.MessageDetail != null)
                await ShowMessageBodyAsync(_vm.MessageDetail);
            else if (_vm.SelectedMessage != null)
                await LoadSelectedMessageAsync();
        }
        catch (Exception ex)
        {
            LogService.Log("MessageWindow WebView2 init failed", ex);
        }
    }

    private async Task LoadSelectedMessageAsync()
    {
        var summary = _vm.SelectedMessage;
        if (summary == null) return;

        // Cancel any in-flight load from a previous navigation (issue 42).
        _loadCts.Cancel();
        _loadCts.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        _vm.IsLoading = true;
        try
        {
            MailMessageDetail? detail = null;
            try
            {
                detail = await _localStore.LoadDetailAsync(
                    summary.AccountId, summary.FolderName, summary.MessageId);
            }
            catch { /* local store unavailable — fetch from IMAP below */ }

            if (detail == null)
            {
                detail = await _imap.GetMessageDetailAsync(
                    summary.AccountId, summary.FolderName, summary.MessageId, ct);
            }
            else
            {
                // A detail cached before the from_addr column existed carries the summary's display
                // name in place of the sender's address, so this window's From line — and a reply
                // started from it — would show a bare name (issue #636). Re-fetching is the only
                // repair: the address is stored nowhere else in the database.
                detail = await DetailFromAddressRepair.RepairAsync(
                    detail, _localStore, _imap, background: false, ct);
            }

            ct.ThrowIfCancellationRequested();
            if (detail == null) return;

            _vm.MessageDetail = detail;
            await ShowMessageBodyAsync(detail);

            // Opening a message in a standalone window must mark it read on the server, same as
            // the reading pane and tabs do. Loading here is cache-first, so relying on the body
            // fetch's \Seen side effect would leave prefetched (cache-hit) messages unread in
            // other clients (issue #225). MainWindow wires MarkReadOnOpenAction to
            // MainViewModel.MarkOpened — that updates the summary, the local store, and
            // the server. Runs after the body is shown so a load failure never marks an unread message.
            _vm.MarkReadOnOpenAction?.Invoke(summary);
        }
        catch (OperationCanceledException) { /* window closed mid-load — normal */ }
        catch (Exception ex)
        {
            LogService.Log("MessageWindow.LoadSelectedMessageAsync", ex);
        }
        finally
        {
            _vm.IsLoading = false;
        }
    }

    /// <summary>The theme's --qm-* CSS block for this window's documents, or null.</summary>
    private string? BuildThemeCss() =>
        _themeService?.BuildMessageCss(_configService?.Load().AppearanceForceMessageTheme ?? false);

    /// <summary>The sticky "read as plain text" preference (issue #34), read live at render time.</summary>
    private bool ReadAsPlainText() => _configService?.Load().ReadAsPlainText ?? false;

    private EmbeddedPictureHost? _pictureHost;

    /// <summary>The message the user chose Load Pictures for (#508); it lasts while that message is open.</summary>
    private readonly WebPicturePermission _webPictures = new();

    /// <summary>How many pictures from the web the document on show left out.</summary>
    private int _blockedWebPictures;

    /// <summary>
    /// Builds the message document off the UI thread, with the pictures this message may show: its
    /// own (#729) unless that setting is off, and those from the web (#508) when the setting says
    /// so or the user chose Load Pictures for it. Hands the host the web addresses to serve. The
    /// document carries render <paramref name="version"/>'s token, for the focus script (#959).
    /// </summary>
    private async Task<string> BuildMessageDocumentAsync(MailMessageDetail detail, bool plainText, int version)
    {
        var cfg = _configService?.Load();
        var web = (cfg?.LoadWebPictures ?? false) || _webPictures.IsAllowedFor(detail);
        var sources = _pictureHost?.BeginMessage(cfg?.ShowEmbeddedPictures ?? true, web, plainText, detail,
                          () => EmbeddedPictureLoader.LoadAsync(_imap, detail))
                      ?? PictureSources.None;
        var themeCss = BuildThemeCss();
        var document = await Task.Run(() =>
            MessageBodyHtmlBuilder.BuildMessageDocument(detail, themeCss, plainText, _themeService, sources));
        _pictureHost?.ServeWebPictures(sources, document.WebPictures);
        _blockedWebPictures = document.BlockedWebPictures;
        return MessageBodyHtmlBuilder.WithRenderToken(document.Html, RenderToken(version));
    }

    /// <summary>Re-renders the open message in place. Never moves focus.</summary>
    private void RerenderInPlace()
    {
        // A re-render replaces the document, so any menu it belonged to is gone with it.
        _linkMenu?.Released();
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (!_webViewReady || _vm.MessageDetail is not { } detail) return;
            var version = Interlocked.Increment(ref _renderVersion);
            var html = await BuildMessageDocumentAsync(detail, ReadAsPlainText(), version);
            if (version != _renderVersion) return;
            // Through the helper like every body, so the page's token names the message it shows:
            // overtaking a Previous/Next render, this one shows the new message (#1196 review).
            using var navigation = MessageBodyNavigation.Navigate(MessageBody.CoreWebView2, html, "MessageWindow.RerenderInPlace",
                                                                  _rendered, detail);
        });
    }

    /// <summary>
    /// Load Pictures (#508): shows this message's pictures from the web, re-rendering it in place.
    /// Lasts while this message is open; Previous and Next start the next one blocked again.
    /// </summary>
    private void LoadWebPictures()
    {
        string text;
        if (_vm.MessageDetail is not { } detail)
            text = "No message is open.";
        else if (ReadAsPlainText())
            text = "Pictures are not shown in plain text view.";
        else if ((_configService?.Load().LoadWebPictures ?? false) || _webPictures.IsAllowedFor(detail))
            text = "Pictures from the web are already shown.";
        else if (_blockedWebPictures == 0)
            text = "This message has no pictures from the web.";
        else
        {
            _webPictures.Allow(detail);
            RerenderInPlace();
            text = "Loading pictures.";
        }
        AccessibilityHelper.Announce(this, text, interrupt: true, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// UID of the invite the in-flight RSVP belongs to. A send takes seconds, and this window has
    /// Previous/Next navigation, so the user can be on another message by the time the reply lands.
    /// Without this, a confirmation would be written into whatever card is showing — announcing
    /// "you accepted this meeting" inside a different invitation.
    /// </summary>
    private string? _pendingRsvpUid;

    /// <summary>
    /// Writes RSVP feedback into this window's own card, inside the document the screen reader is
    /// reading. A host-window announcement is dropped while focus is in the WebView2 (issue #329),
    /// and the main window's reading pane is not showing this message in Window mode.
    /// </summary>
    internal async void SetInviteCardStatus(string text)
    {
        if (!_webViewReady || MessageBody.CoreWebView2 is null) return;
        // Only while this window is still showing the invite the reply was sent for.
        if (!string.Equals(_vm.MessageDetail?.CalendarInvite?.Uid, _pendingRsvpUid, StringComparison.Ordinal))
            return;
        try { await MessageBody.CoreWebView2.ExecuteScriptAsync(EventCardHtmlBuilder.StatusScript(text)); }
        catch (Exception ex) { LogService.Log("MessageWindow.SetInviteCardStatus", ex); }
    }

    /// <summary>
    /// Raised when the user answers the open invitation from this window, with the message the window
    /// has open. The main window handles it, because sending the reply, updating the calendar row,
    /// and announcing the outcome all belong to MainViewModel — the same routing Ctrl+Shift+W uses
    /// (see WatchToggleRequested). The response travels as an <see cref="InviteResponse"/> so the ICS
    /// PARTSTAT and the wording of the confirmation stay in the ViewModel.
    /// </summary>
    public event Action<MailMessageDetail, InviteResponse>? InviteResponseRequested;

    /// <summary>Handles quickmail: pseudo-URIs from this window's event card buttons.</summary>
    private void HandleQuickMailUri(string uri)
    {
        // Only QuickMail's own links, which carry this run's token; one the sender wrote does nothing.
        if (!QuickMailLinks.TryParse(uri, out var action))
        {
            LogService.Log("MessageWindow: ignored a quickmail: link that QuickMail did not create.");
            return;
        }
        switch (action)
        {
            case "ics-accept":    RespondToInvite(InviteResponse.Accept);    break;
            case "ics-tentative": RespondToInvite(InviteResponse.Tentative); break;
            case "ics-decline":   RespondToInvite(InviteResponse.Decline);   break;
            case MessageBodyHtmlBuilder.LoadPicturesAction: LoadWebPictures(); break;
        }
    }

    private void RespondToInvite(InviteResponse response)
    {
        if (_vm.MessageDetail is not { } detail) return;
        _pendingRsvpUid = detail.CalendarInvite?.Uid;
        InviteResponseRequested?.Invoke(detail, response);
    }

    /// <summary>True when this window has an invitation open that can still be answered.</summary>
    private bool CanRespondToInvite() =>
        _vm.MessageDetail?.CalendarInvite is { } invite &&
        !string.Equals(invite.Method, "CANCEL", StringComparison.OrdinalIgnoreCase);

    /// <summary>Re-renders the open message with fresh theme CSS. Never moves focus.</summary>
    private void OnThemeChanged(object? sender, EventArgs e)
    {
        // A re-render replaces the document, so any menu it belonged to is gone with it.
        _linkMenu?.Released();
        ApplyWebViewColorScheme();
        RerenderInPlace();
    }

    /// <summary>
    /// Flips the sticky plain-text preference (issue #34) and re-renders this window's message
    /// in place without moving focus. Shares <see cref="ConfigModel.ReadAsPlainText"/> with the
    /// main window, so the choice sticks everywhere. Announces the new state.
    /// </summary>
    private void TogglePlainTextView()
    {
        // A re-render replaces the document, so any menu it belonged to is gone with it.
        _linkMenu?.Released();
        if (_configService is null) return;
        var cfg = _configService.Load();
        cfg.ReadAsPlainText = !cfg.ReadAsPlainText;
        _configService.Save(cfg);

        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (_webViewReady && _vm.MessageDetail is { } detail)
            {
                var version = Interlocked.Increment(ref _renderVersion);
                var html = await BuildMessageDocumentAsync(detail, cfg.ReadAsPlainText, version);
                if (version != _renderVersion) return;
                using var navigation = MessageBodyNavigation.Navigate(MessageBody.CoreWebView2, html, "MessageWindow.PlainTextToggle",
                                                                      _rendered, detail);
            }
        });

        var msg = cfg.ReadAsPlainText ? "Plain text view on." : "Plain text view off.";
        AccessibilityHelper.Announce(this, msg, interrupt: true, category: AnnouncementCategory.Result);
    }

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
            LogService.Log("MessageWindow.ApplyWebViewColorScheme", ex);
        }
    }

    private async Task ShowMessageBodyAsync(MailMessageDetail detail)
    {
        // A re-render replaces the document, so any menu it belonged to is gone with it.
        _linkMenu?.Released();
        if (!_webViewReady) return;

        var version = Interlocked.Increment(ref _renderVersion);
        var opened = System.Diagnostics.Stopwatch.StartNew();
        var plainText = ReadAsPlainText();
        // A newly shown message starts with its pictures from the web blocked again.
        _webPictures.OnShowing(detail);
        // The builder prepends the calendar invite event card when this message is an invitation.
        var html = await BuildMessageDocumentAsync(detail, plainText, version);
        if (version != _renderVersion) return;

        // As the reading pane: this render's own completion, or the grace period, then focus
        // retries until the page on show carries this render's token (#959).
        LogService.Debug($"[FOCUS] Message window: UID {detail.MessageId}, render {version}, document built in {opened.ElapsedMilliseconds} ms.");
        using var navigation = MessageBodyNavigation.Navigate(MessageBody.CoreWebView2, html, "MessageWindow.ShowMessageBody",
                                                              _rendered, detail);
        var completed = await navigation.WaitAsync(MessageOpenFocusPolicy.LoadGrace);
        if (!completed)
            LogService.Log($"MessageWindow.ShowMessageBody: WebView navigation timed out for UID {detail.MessageId}");

        if (version != _renderVersion) return;

        // Debug screenshot capture (#175): deferred to ApplicationIdle so WebView2
        // has presented the frame; skipped on timeout (page may never have rendered).
        if (completed)
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                // A newer render may have started before idle — skip rather than
                // save the next message's pixels under this message's label.
                if (version != _renderVersion) return;
                (Application.Current as App)?.ScreenshotCapture?.Capture(this, $"MessageWindow-{detail.Subject}");
            });

        await FocusMessageBodyAsync(version, detail.Subject);
    }

    private async Task FocusMessageBodyAsync(int version, string? subject)
    {
        // One loop per render: a second would announce twice (#959 review).
        if (!_openFocus.TryBegin(version))
        {
            FocusMessageBodyHost();
            return;
        }
        try
        {
            var focusLabel = MessageBodyFocus.Label(subject);

            await Dispatcher.InvokeAsync(() =>
            {
                MessageBody.Focus();
                Keyboard.Focus(MessageBody);
            }, DispatcherPriority.Input);

            // Prototype for #1481; see FirstOpenPrototype.
            bool GoesOn() => IsActive && version == _renderVersion && MessageBodyHoldsFocus;
            var first = GoesOn() && FirstOpenPrototype.TakeFirst(MessageBody.CoreWebView2);
            if (first && FirstOpenPrototype.EntersInTwoParts && !await FirstOpenPrototype.WaitAsync(MessageBody.CoreWebView2)) return;
            if (first && FirstOpenPrototype.LoadsAgain && !await FirstOpenPrototype.LoadAgainAsync(MessageBody.CoreWebView2)) return;

            // Stops quietly if the user moves focus elsewhere while the page arrives.
            var result = await MessageBodyFocus.FocusUntilReadyAsync(
                Dispatcher,
                () => version == _renderVersion && MessageBodyHoldsFocus,
                FocusMessageBodyHost,
                ExecuteInMessageBodyAsync,
                RenderToken(version),
                "MessageWindow.FocusMessageBody");

            if (version != _renderVersion) return;

            await Dispatcher.InvokeAsync(() =>
            {
                // Not into another message's page, and not pulling back a user who moved on.
                if (!MessageOpenFocusPolicy.ShouldFinish(result, MessageBodyHoldsFocus)) return;
                FocusMessageBodyHost();
                _f6FocusStop = 2; // body is now focused
                AccessibilityHelper.Announce(this, focusLabel, interrupt: true, category: AnnouncementCategory.Result);
            }, DispatcherPriority.Input);
            if (first) FirstOpenPrototype.Log("the usual entry is done");
            if (first && FirstOpenPrototype.EntersAgain && await FirstOpenPrototype.WaitAsync(MessageBody.CoreWebView2)
                && GoesOn() && HostedWindowFocus.IsWithin(MessageBody))
            {
                FirstOpenPrototype.Log("entering again");
                await ExecuteInMessageBodyAsync(MessageBodyFocus.ReturnScript);
            }
        }
        finally
        {
            _openFocus.End(version);
        }
    }

    /// <summary>The render whose open focus loop is running, if any (#959 review); see <see cref="MessageOpenFocusGate"/>.</summary>
    private readonly MessageOpenFocusGate _openFocus = new();

    /// <summary>For tests: true while the open message's focus loop is still running, as in the main window.</summary>
    internal bool IsOpeningMessageBody => _openFocus.IsRunning(_renderVersion);

    /// <summary>
    /// True while keyboard focus is on the message body or its host. A null focused element counts:
    /// it is what WPF reports while the WebView2's own window holds focus.
    /// </summary>
    private bool MessageBodyHoldsFocus => MessageBody.IsKeyboardFocusWithin || Keyboard.FocusedElement is null;

    /// <summary>Set when the menu bar was entered by an Alt pressed in the message body.</summary>
    private bool _menuEnteredFromBody;

    /// <summary>
    /// Alt pressed while the message body has focus reaches Windows, not WPF, and came back as the
    /// system menu. Answer it with the menu bar instead, as the main window does. Alt+Space still
    /// opens the system menu.
    /// </summary>
    private IntPtr OnWmKeyMenu(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!MenuBarAccess.IsKeyboardMenuKey(msg, wParam, lParam, out var letter)) return IntPtr.Zero;
        // Already in the menus (Alt+F just opened File, say): this is the Alt being released, not a new press.
        if (MainMenuBar.IsKeyboardFocusWithin) return IntPtr.Zero;
        var focused = Keyboard.FocusedElement;
        var inBody = MessageBody.IsKeyboardFocusWithin || focused is null || ReferenceEquals(focused, this);
        if (!inBody) return IntPtr.Zero;

        handled = true;
        Dispatcher.InvokeAsync(() =>
        {
            _menuEnteredFromBody = true;
            if (letter == '\0') MenuBarAccess.EnterMenuMode(MainMenuBar);
            else if (!MenuBarAccess.OpenByAccessKey(MainMenuBar, letter)) _menuEnteredFromBody = false;
        }, DispatcherPriority.Input);
        return IntPtr.Zero;
    }

    /// <summary>Alt+letter pressed in the message body: that gesture's command, else that menu.</summary>
    private void OnAltKeyFromBody(char letter)
    {
        if (Enum.TryParse<Key>(char.IsDigit(letter) ? "D" + letter : letter.ToString().ToUpperInvariant(), out var key)
            && _localRegistry.FindByGesture(key, ModifierKeys.Alt) is { } command)
        {
            command.Execute();
            return;
        }
        _menuEnteredFromBody = true;
        if (!MenuBarAccess.OpenByAccessKey(MainMenuBar, letter)) _menuEnteredFromBody = false;
    }

    private void OnMenuBarFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue || !_menuEnteredFromBody) return;
        Dispatcher.InvokeAsync(ReturnToBodyAfterMenu, DispatcherPriority.Input);
    }

    /// <summary>Whether focus was in the message when the window was last deactivated.</summary>
    private bool _bodyFocusedBeforeDeactivation;

    // Windows gives the page focus back, but the page has to report it (#1408); see MessageBodyWebView.ReturnFocus.
    // Queued, so that a click that activated the window has put focus where it goes.
    private void OnActivated(object? sender, EventArgs e)
    {
        if (_paletteOpenedFromBody) return;   // the palette's own return, which waits for a chosen command
        if (_menuEnteredFromBody) Dispatcher.InvokeAsync(ReturnToBodyAfterMenu, DispatcherPriority.Input);
        else if (_bodyFocusedBeforeDeactivation) Dispatcher.InvokeAsync(() =>
        {
            if (IsActive && ActivationFocusPolicy.BodyTakesFocus(Keyboard.FocusedElement, this, MessageBody))
                ReturnFocusToMessageBody();
        }, DispatcherPriority.Input);
    }

    /// <summary>Puts the user back in the message, where they were; see <see cref="MessageBodyWebView.ReturnFocus"/>.</summary>
    private void ReturnFocusToMessageBody() => MessageBody.ReturnFocus(pageIsOpening: _openFocus.IsRunning(_renderVersion));

    private void ReturnToBodyAfterMenu()
    {
        if (!_menuEnteredFromBody || !IsActive) return;
        _menuEnteredFromBody = false;
        var focused = Keyboard.FocusedElement;
        if (focused is null || ReferenceEquals(focused, this) || ReferenceEquals(focused, MessageBody))
            ReturnFocusToMessageBody();
    }

    private MessageSaveUi? _messageSaveUi;

    /// <summary>This window's Save As / Print dialogs and PDF renderer (#728), owned by this window.</summary>
    internal MessageSaveUi SaveUi => _messageSaveUi ??= new MessageSaveUi(this, () => _sharedEnv);

    /// <summary>
    /// Before a modal dialog, parks focus on the Date header field if it is in the message body (or
    /// WPF reports nothing focused, which is what focus inside the WebView2 looks like, #672), and
    /// returns how to put it back. See <see cref="MessageSaveUi"/> for why.
    /// </summary>
    private Action? MoveFocusOutOfMessageBody()
    {
        var focused = Keyboard.FocusedElement;
        var inBody = MessageBody.IsKeyboardFocusWithin || focused is null || ReferenceEquals(focused, this);
        if (!inBody) return null;
        DateField.Focus();
        return ReturnFocusToMessageBody;
    }

    private void FocusMessageBodyHost()
    {
        MessageBody.Focus();
        Keyboard.Focus(MessageBody);
        try
        {
            ((System.Windows.Interop.IKeyboardInputSink)MessageBody).TabInto(
                new TraversalRequest(FocusNavigationDirection.First));
        }
        catch { /* ignore */ }
    }

    private void MessageBody_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _f6FocusStop = 2;

        // While a message is opening, its own focus loop raised this (moving focus to the host) and
        // decides when the page is ready; focusing it here would land in a page still loading (#959).
        if (_openFocus.IsRunning(_renderVersion)) return;
        // Shift+Tab from the toolbar: the page is already on its last link (see MessageBodyWebView).
        if (MessageBody.IsEnteringFromEnd) return;
        // Focus going back to where the user was in the page (#1408).
        if (MessageBody.IsReturningFocus) return;
        // A menu or the palette entered from the page has closed, and its own return is queued (see MainWindow).
        if (_menuEnteredFromBody || _paletteOpenedFromBody) return;

        _ = TryFocusDocumentAsync();
    }

    // The user moved here themselves: a page still loading is focused, only an earlier one is not (#959).
    private async Task<bool> TryFocusDocumentAsync() =>
        MessageOpenFocusPolicy.Parse(await ExecuteInMessageBodyAsync(
            MessageBodyFocus.FocusScriptFor(RenderToken(_renderVersion), waitForLoad: false))) == FocusScriptResult.Focused;

    /// <summary>
    /// Runs a script in the message body. Focus goes to the message's first text so reading starts on
    /// open; see MessageBodyFocus. The scripts carry the render's token, so they touch nothing while
    /// another page is on show (#959).
    /// </summary>
    private async Task<string?> ExecuteInMessageBodyAsync(string script)
    {
        if (MessageBody.CoreWebView2 == null) return null;
        return await MessageBody.CoreWebView2.ExecuteScriptAsync(script);
    }

    /// <summary>The token a document of render <paramref name="version"/> carries (#959).</summary>
    private static string RenderToken(int version) =>
        version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // ── F6 focus cycle (issue 53 Bug 1) ──────────────────────────────────────────
    // Three stops: 0 = toolbar, 1 = header fields, 2 = message body.

    private void CycleFocus(bool forward)
    {
        _f6FocusStop = forward
            ? (_f6FocusStop + 1) % 3
            : (_f6FocusStop - 1 + 3) % 3;

        switch (_f6FocusStop)
        {
            // No button can take focus (all disabled, or pushed into the overflow): go on to the
            // next stop rather than leave F6 doing nothing with the count moved on.
            case 0: if (!ToolbarFirstFocus()) CycleFocus(forward); break;
            case 1: SubjectField.Focus(); break;
            case 2: FocusMessageBodyHost(); break;
        }
    }

    private bool ToolbarFirstFocus()
    {
        // The first button that can take focus. Previous is disabled on the first message, and
        // Focus() on it then did nothing, leaving F6 stranded where it was.
        foreach (var item in MessageToolbar.Items)
            if (item is Button { IsEnabled: true, IsVisible: true } b && b.Focus())
                return true;
        return false;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mod = Keyboard.Modifiers;

        // A link menu is up: skip the close, and leave the key UNHANDLED. Handling it here would
        // keep the key from reaching Chromium, and the menu could then not be dismissed at all.
        // Left alone, it passes down and Chromium closes its own menu (#671).
        //
        // Only while the body actually has focus: a claim left standing by a mouse dismissal would
        // otherwise swallow an Escape pressed from the toolbar or a header field, with nothing to
        // connect it to a link.
        // An email link's menu still waiting for its page has no menu on screen yet: this Escape
        // cancels it, and is handled, so the page does not relay it as "close the window" as well
        // (#1196 review).
        if (key == Key.Escape && MessageBody.IsKeyboardFocusWithin
            && _linkMenu?.TryCancelPending() == true)
        {
            e.Handled = true;
        }
        else if (key == Key.Escape && MessageBody.IsKeyboardFocusWithin
            && _linkMenu?.TryConsumeEscape() == true)
        {
            // Deliberately not handled.
        }
        else if (key == Key.Escape
                 && (EscapeOwnership.BelongsToOpenUi(Keyboard.FocusedElement as DependencyObject, this)
                     || EscapeOwnership.BelongsToOpenUi(e.OriginalSource as DependencyObject, this)))
        {
            // A menu, context menu or combo list is open: leave the key to it, or Escape inside
            // the File menu closes the whole window.
        }
        else if (key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (key == Key.F6 && mod == ModifierKeys.None)
        {
            CycleFocus(true);
            e.Handled = true;
        }
        else if (key == Key.F6 && mod == ModifierKeys.Shift)
        {
            CycleFocus(false);
            e.Handled = true;
        }
        else if (key == Key.P && mod == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (ReferenceEquals(e.OriginalSource, MessageBody)) RelayCommandPalette();
            else OpenCommandPalette();
            e.Handled = true;
        }
        // Everything else through the registry, so the keys the user assigned in Settings apply here.
        // Handled whenever a command owns the key, available or not, as the hand-written ladder this
        // replaces did: Alt+Left on the first message must not fall through to the page. The exception
        // is a text-editing gesture whose command is unavailable: Copy Attachment's Ctrl+C outside the
        // attachment list must reach the header field or the page, or nothing in this window can be
        // copied with Ctrl+C (#978).
        else if (_localRegistry.FindByGesture(key, mod) is { } command)
        {
            e.Handled = DispatchRegistryGesture(command, key, mod,
                ReferenceEquals(e.OriginalSource, MessageBody) ? RelayCommandFromBody : null);
        }
        // Ctrl+F4 closes the window, after the registry so a key the user gave it in Settings comes first.
        // A key from the body is closed on a later turn, as RelayCommandFromBody does for Ctrl+W.
        else if (IsCloseDocumentGesture(key, mod))
        {
            if (ReferenceEquals(e.OriginalSource, MessageBody)) RelayCommandFromBody(Close);
            else Close();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Ctrl+F4, Windows' Close Document Window key. It closes the window wherever Ctrl+W does, as a second
    /// gesture for <c>window.close</c> kept out of the registry so the palette has one Close Window entry.
    /// </summary>
    internal static bool IsCloseDocumentGesture(Key key, ModifierKeys modifiers) =>
        key == Key.F4 && modifiers == ModifierKeys.Control;

    /// <summary>
    /// Runs <paramref name="command"/> if it is available, and says whether the key should be marked
    /// handled: always when it ran, and when it did not unless the key is a text-editing gesture (#978).
    ///
    /// <para><paramref name="relay"/> is given when the key came from the message body. WebView2 raises
    /// that key inside its AcceleratorKeyPressed callback, with the browser process waiting for the answer.
    /// A command that opens a modal dialog there holds the callback open for as long as the dialog is up,
    /// and the keyboard locks up (Forward's attachment dialog did). The relay runs the command once the
    /// callback has returned, so no command has to remember to defer itself.</para>
    /// </summary>
    internal static bool DispatchRegistryGesture(CommandDefinition command, Key key, ModifierKeys mod,
        Action<Action>? relay = null)
    {
        if (command.IsAvailable?.Invoke() ?? true)
        {
            if (relay is null) command.Execute();
            else relay(() =>
            {
                if (command.IsAvailable?.Invoke() ?? true) command.Execute();
            });
            return true;
        }
        return TextEditingGestures.SwallowWhenUnavailable(key, mod);
    }

    /// <summary>Runs a command whose key came from the message body on a later dispatcher turn.</summary>
    private void RelayCommandFromBody(Action command) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (BodyKeyRelay.CanRun(this)) FailureReport.RunCommand(command, this);
        }, DispatcherPriority.Input);

    /// <summary>
    /// A gesture relayed out of the message body: run what the registry has on it, once input settles.
    /// A synchronous failure is logged and reported (#1123), rather than kept in the InvokeAsync operation
    /// where nothing sees it. Save, Save As and Print are AsyncRelayCommands, whose async failures rethrow
    /// on the dispatcher to App's handler. Both boxes go through SafeModal, which parks body focus.
    /// <paramref name="fallback"/> runs when no command owns the key (Ctrl+F4 closes the window).
    /// </summary>
    private void RelayGesture(Key key, ModifierKeys modifiers, Action? fallback = null) =>
        Dispatcher.InvokeAsync(() => FailureReport.RunCommand(() =>
        {
            if (!BodyKeyRelay.CanRun(this)) return;
            if (_localRegistry.FindByGesture(key, modifiers) is { } command)
            {
                if (command.IsAvailable?.Invoke() ?? true) command.Execute();
            }
            else
            {
                fallback?.Invoke();
            }
        }, this), DispatcherPriority.Input);

    /// <summary>Opens the command palette from the message body, reporting a failure (see RelayGesture).</summary>
    private void RelayCommandPalette() =>
        Dispatcher.InvokeAsync(() =>
        {
            if (!BodyKeyRelay.CanRun(this)) return;
            WindowOpenGuard.Run("command palette", OpenCommandPalette,
                (ex, _) => FailureReport.Show(FailureReport.WindowFailed("command palette"), ex, this));
        }, DispatcherPriority.Input);

    Action? IParksMessageBodyFocus.MoveFocusOutOfMessageBody() => MoveFocusOutOfMessageBody();

    /// <summary>Set while a palette opened from the message body is up, until focus is back in the body.</summary>
    private bool _paletteOpenedFromBody;

    /// <summary>
    /// Says a command's outcome once, in the message when focus is there (see <see cref="MessageBodyAnnouncer"/>).
    /// One chosen from the menu bar or the palette, opened while reading, waits until focus is back in the
    /// message: both returns are queued at Input priority.
    /// </summary>
    internal void SayWhereFocusIs(string text)
    {
        if (_menuEnteredFromBody || _paletteOpenedFromBody)
            Dispatcher.InvokeAsync(Say, DispatcherPriority.Background);
        else
            Say();

        void Say()
        {
            // Inside the WebView2 body WPF reports nothing focused, or this window (#672).
            var inBody = MessageBodyHoldsFocus || ReferenceEquals(Keyboard.FocusedElement, this);
            var core = inBody && _webViewReady ? MessageBody.CoreWebView2 : null;
            MessageBodyAnnouncer.SayAsync(
                    text,
                    AccessibilityHelper.WouldAnnounce(AnnouncementCategory.Result),
                    core is null ? null : core.ExecuteScriptAsync,
                    said => AccessibilityHelper.Announce(this, said, category: AnnouncementCategory.Result))
                .LogFaults("say command outcome");
        }
    }

    private void OpenCommandPalette()
    {
        var prev = Keyboard.FocusedElement as IInputElement;
        // Inside the WebView2 body WPF reports nothing focused, or this window (#672).
        var fromMessageBody = MessageBody.IsKeyboardFocusWithin || prev is null || ReferenceEquals(prev, this);
        var palette = new CommandPaletteWindow(_localRegistry) { Owner = this };

        if (!fromMessageBody)
        {
            SafeModal.ShowDialog(palette);
            prev?.Focus();
            return;
        }

        // From inside the message body the palette is modeless, as the main window's is: opened modally
        // from there it crashed a screen reader (#676), the modal loop + WebView2 combination CLAUDE.md
        // describes. Focus goes back to where it was in the body, once a chosen command,
        // queued before the palette closes, has run, unless that command put focus somewhere of its own.
        _paletteOpenedFromBody = true;
        palette.Closed += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            _paletteOpenedFromBody = false;
            if (!IsActive) return;
            if (palette.CommandChosen)
            {
                var focused = Keyboard.FocusedElement;
                var untouched = focused is null || ReferenceEquals(focused, this) || MessageBody.IsKeyboardFocusWithin;
                if (!untouched) return;
            }
            ReturnFocusToMessageBody();
        }, DispatcherPriority.Input);
        palette.ShowModeless();
    }

    private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        // Unsubscribe before disposing _loadCts — a queued PropertyChanged event
        // would otherwise call LoadSelectedMessageAsync on the disposed CTS.
        if (_vmPropertyChangedHandler != null)
            _vm.PropertyChanged -= _vmPropertyChangedHandler;
        if (_themeService != null)
            _themeService.ThemeChanged -= OnThemeChanged;
        _loadCts.Cancel();
        _loadCts.Dispose();
        // A message still opening stops quietly (no "focus did not land", no announcement on a closed
        // window), and the picture requests it was waiting on are answered now (#959).
        Interlocked.Increment(ref _renderVersion);
        _pictureHost?.End();
    }

    private void AttachmentList_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var isShell = ReferenceEquals(e.OriginalSource, AttachmentList);
        LogService.Debug($"[ATTLOG] MsgWin_AttachList_GotFocus: OrigSrc={e.OriginalSource?.GetType().Name ?? "null"}, " +
                       $"IsShell={isShell}, Items={AttachmentList.Items.Count}, SelIdx={AttachmentList.SelectedIndex}");

        // GotKeyboardFocus bubbles; only act when focus landed on the ListBox shell
        // itself, not on a child ListBoxItem that already has focus.
        if (!isShell) return;
        if (AttachmentList.Items.Count == 0) return;

        if (AttachmentList.SelectedIndex < 0)
            AttachmentList.SelectedIndex = 0;

        var idx = AttachmentList.SelectedIndex;
        var container = AttachmentList.ItemContainerGenerator.ContainerFromIndex(idx);
        LogService.Debug($"[ATTLOG] MsgWin_AttachList_GotFocus: ContainerFromIndex({idx})={container?.GetType().Name ?? "null"}");
        if (container is ListBoxItem focusItem)
            focusItem.Focus();
    }

    // Shift+F10: open the attachment ContextMenu directly. The Applications key is deliberately
    // NOT handled here — Windows raises WM_CONTEXTMENU for it on key up, so opening the menu on key
    // down only gets it torn down again (issue #631). See ContextMenuKeys for the full account.
    // Enter opens the selected attachment; Alt+Enter shows its properties.
    private void AttachmentList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        LogService.Debug($"[ATTLOG] MsgWin_AttachList_PreviewKeyDown: eKey={e.Key}, sysKey={e.SystemKey}, computed={key}, mod={e.KeyboardDevice.Modifiers}");

        if (ContextMenuKeys.OpensMenuOnKeyDown(key, e.KeyboardDevice.Modifiers))
        {
            LogService.Debug($"[ATTLOG] MsgWin_AttachList_PreviewKeyDown: opening ContextMenu directly, IsNull={AttachmentList.ContextMenu == null}");
            if (AttachmentList.ContextMenu != null)
            {
                AttachmentList.ContextMenu.PlacementTarget = AttachmentList;
                AttachmentList.ContextMenu.IsOpen = true;
            }
            e.Handled = true;
            return;
        }

        if (key == Key.Return && e.KeyboardDevice.Modifiers == ModifierKeys.None
            && AttachmentList.SelectedItem is AttachmentModel openAtt)
        {
            _ = _vm.OpenAttachmentCommand.ExecuteAsync(openAtt);
            e.Handled = true;
            return;
        }
        if (key == Key.Return && e.KeyboardDevice.Modifiers == ModifierKeys.Alt
            && AttachmentList.SelectedItem is AttachmentModel attachment)
        {
            var (title, sections) = AttachmentPropertiesBuilder.Build(attachment);
            var win = new PropertiesWindow(new PropertiesViewModel(title, sections)) { Owner = this };
            SafeModal.ShowDialog(win);
            e.Handled = true;
        }
    }

    // Attachments open on double-click, the mouse counterpart of Enter above. Single click stays
    // selection only, so clicking down a list of attachments does not launch each one in turn.
    // Left button only: MouseDoubleClick is raised for any button, and a double right-click must
    // not shell-open a file.
    private void AttachmentList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (MouseActivation.ItemFromClick<AttachmentModel>(e.OriginalSource) is { } attachment)
            _ = _vm.OpenAttachmentCommand.ExecuteAsync(attachment);
    }

    // Alt+A (window.focusAttachments, issue #350): move focus to this message's attachment list.
    // GotKeyboardFocus selects the first item so the screen reader lands on an attachment rather
    // than the empty list shell. When the message has none, announce it instead of moving focus
    // to a collapsed control.
    private void FocusAttachmentList()
    {
        if (AttachmentList.Visibility == Visibility.Visible && AttachmentList.Items.Count > 0)
        {
            AttachmentList.Focus();
        }
        else
        {
            AccessibilityHelper.Announce(this, "No attachments.",
                interrupt: true, category: AnnouncementCategory.Result);
        }
    }

    // Shift+Tab from the WebView2 body lands on the last visible header stop: the attachment
    // list when the message has attachments (issue #350), otherwise the Date field. Previously
    // this always jumped to Subject (the first field), leaving attachments unreachable by
    // Shift+Tab in window mode.
    private void FocusLastHeaderField()
    {
        if (AttachmentList.Visibility == Visibility.Visible && AttachmentList.Items.Count > 0)
            AttachmentList.Focus();
        else
            DateField.Focus();
    }

    private void OnMoveToMainWindowRequested(MessageWindowViewModel vm)
    {
        MoveToMainWindowRequested?.Invoke(this, vm);
        Close();
    }

    /// <summary>
    /// Raised when the user selects "Move to Main Window".
    /// The owning code (App.xaml.cs or MainWindow) should open the message as a tab.
    /// </summary>
    public event EventHandler<MessageWindowViewModel>? MoveToMainWindowRequested;

    // Message content is untrusted; only allow-listed schemes (http/https/mailto)
    // may leave the app via ShellExecute. See ExternalUriPolicy.
    /// <summary>
    /// Reports a link-menu outcome into the open document: a host-window announcement is dropped
    /// while focus is inside the WebView2 (issue #329), and it is there for the whole life of this
    /// menu. Empty text means the action succeeded and retires any notice an earlier failure left —
    /// success itself says nothing.
    ///
    /// Whether the region is LIVE, and so spoken without being sought, follows the AnnounceResults
    /// preference like every other action outcome. This window has no free-text status bar to
    /// mirror it into — its bar carries the position text — so the document is the only channel.
    /// </summary>
    private void ReportLinkMenuResult(string text)
    {
        if (!_linkNotice.ShouldSend(text)) return;
        _ = ReportLinkMenuResultAsync(text);
    }

    /// <summary>Whether a link outcome is worth sending into the document (see <see cref="Helpers.LinkNotice"/>).</summary>
    private readonly Helpers.LinkNotice _linkNotice = new();

    /// <summary>
    /// Two ordered steps: the region is made live (or not) BEFORE its text changes. A region made
    /// live in the same pass as its content is not reliably announced, which is the same reason it
    /// is created at document load rather than on demand.
    /// </summary>
    private async Task ReportLinkMenuResultAsync(string text)
    {
        var core = MessageBody.CoreWebView2;
        if (!_webViewReady || core is null) return;

        try
        {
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
    /// Opens a link the user activated in the message: an email link in QuickMail's own compose
    /// window, with only its address and subject, and anything else through the allow-list to
    /// Windows. See <see cref="Helpers.MailtoLink"/>.
    /// </summary>
    private void OpenLink(string uri, string? token) =>
        Helpers.MailtoLink.Activate(uri, request => ComposeFromLink(request, token), ReportLinkMenuResult);

    /// <summary>
    /// Which message each page of this window shows, by its render token; filled as each page is
    /// navigated to. A link reports its page's token, so it is answered from the account of the
    /// message it was actually in, not the one the window is moving to (#1196 review).
    /// </summary>
    private readonly Helpers.RenderedMessages _rendered = new();

    /// <summary>A new message for an email link in the page with render token <paramref name="token"/>.</summary>
    private bool ComposeFromLink(Helpers.MailtoRequest request, string? token) =>
        _vm.ComposeFromLink(request, _rendered.Find(token));
}
