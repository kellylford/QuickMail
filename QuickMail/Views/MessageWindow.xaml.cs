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
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Standalone window that shows a single message outside the main window.
/// Opened via Ctrl+Enter or MessageOpenMode = Window.
/// Each has its own WebView2, in the one browser process they all share (see <see cref="KeptBrowser"/>).
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "_loadCts is cancelled and replaced in OnClosing; WPF never calls Dispose on a Window, so implementing IDisposable would be dead code.")]
public partial class MessageWindow : FocusDirectedWindow
{
    private readonly MessageWindowViewModel _vm;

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

    /// <summary>Follows a folder renamed in the main window (#1083); see <see cref="MessageWindowViewModel.ApplyFolderRename"/>.</summary>
    internal void ApplyFolderRename(FolderRename rename) => _vm.ApplyFolderRename(rename);

    /// <summary>
    /// True once focus has been in this window's browser, while that browser is running. A screen reader
    /// attaches to a browser process when focus first goes into it, so only such a process is worth
    /// keeping for the next message (#1481); see <see cref="KeptBrowser"/>.
    /// </summary>
    internal bool BrowserHasHadFocus { get; private set; }

    private protected override void OnBrowserTookFocus()
    {
        if (IsBrowserRunning) BrowserHasHadFocus = true;
    }

    private protected override void OnBrowserEnded() => BrowserHasHadFocus = false;

    // ── What the window is made of, for the focus director ───────────────────

    private protected override MessageBodyWebView Body { get => MessageBody; set => MessageBody = value; }
    private protected override Menu MenuBar => MainMenuBar;
    private protected override ToolBar Buttons => MessageToolbar;
    private protected override TextBox FirstField => SubjectField;
    private protected override TextBox LastField => DateField;
    private protected override ListBox Attachments => AttachmentList;
    private protected override ICommandRegistry Commands => _localRegistry;
    private protected override MailMessageDetail? MessageOnShow => _vm.MessageDetail;

    /// <summary>The message this window is opening, which is marked read once its page is on show.</summary>
    private MailMessageSummary? _toMarkRead;

    // Opening a message in a standalone window must mark it read on the server, same as the reading pane and tabs do.
    // Loading here is cache-first, so relying on the body fetch's \Seen side effect would leave prefetched (cache-hit)
    // messages unread in other clients (issue #225). MainWindow wires MarkReadOnOpenAction to MainViewModel.MarkOpened,
    // which updates the summary, the local store, and the server. Only for a message that was shown, and before a command
    // can act on it, so that Mark as Unread is never undone by it.
    private protected override void OnMessageIsOnShow(bool hasPage)
    {
        if (hasPage && _toMarkRead is { } opened)
        {
            _toMarkRead = null;
            _vm.MarkReadOnOpenAction?.Invoke(opened);
        }
        _vm.MessageIsOnShow();
    }

    private protected override Pane PaneMadeBy(DependencyObject part) =>
        ReferenceEquals(part, MessageBody) ? Pane.Body
        : ReferenceEquals(part, MessageToolbar) ? Pane.Toolbar
        : ReferenceEquals(part, MessageHeader) ? Pane.Header
        : Pane.Nowhere;

    private protected override string MessageViewStopped => Strings.MessageWindow_MessageViewStopped;

    public MessageWindow(
        MessageWindowViewModel vm,
        IMailService imap,
        ILocalStoreService localStore,
        CoreWebView2Environment? sharedEnv = null,
        IThemeService? themeService = null,
        IConfigService? configService = null) : base("message window")
    {
        _vm            = vm;
        _imap          = imap;
        _localStore    = localStore;
        _sharedEnv     = sharedEnv;
        _themeService  = themeService;
        _configService = configService;

        InitializeComponent();
        DataContext = vm;
        WatchFocus();
        PreviewKeyDown += OnPreviewKeyDown;

        if (_themeService != null)
            _themeService.ThemeChanged += OnThemeChanged;

        vm.SayAction                = SayWhereFocusIs;
        vm.RequestClose            += _ => Close();
        vm.RequestMoveToMainWindow += OnMoveToMainWindowRequested;
        _vmPropertyChangedHandler   = async (_, e) =>
        {
            // Before the window shows, OnLoaded loads whichever message it then has.
            if (e.PropertyName == nameof(MessageWindowViewModel.SelectedMessage) && IsLoaded)
                await LoadSelectedMessageAsync();
        };
        vm.PropertyChanged += _vmPropertyChangedHandler;

        RegisterLocalCommands();
        if (_configService != null)
            _localRegistry.ApplyUserOverrides(TranslateMainOverrides(_configService.Load().CustomHotkeys));
        // After the commands and the user's keys, so the menus and toolbar show them at once (#849).
        CommandShortcut.SetRegistry(this, _localRegistry);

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
            id: "message.newMessage", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdNewMessage,
            execute: () => _vm.NewMessageCommand.Execute(null),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control));

        _localRegistry.Register(new CommandDefinition(
            id: "message.reply", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdReply,
            execute: () => _vm.ReplyCommand.Execute(null),
            defaultKey: Key.R, defaultModifiers: ModifierKeys.Control));

        _localRegistry.Register(new CommandDefinition(
            id: "message.replyAll", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdReplyAll,
            execute: () => _vm.ReplyAllCommand.Execute(null),
            defaultKey: Key.R, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "message.forward", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdForward,
            execute: () => _vm.ForwardCommand.Execute(null),
            defaultKey: Key.F, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        // Edit as New Message (#1151), for any message, an opened .eml file included. No default key,
        // as on the main window; a key assigned there to mail.editAsNew is carried over (MainCommandIds).
        _localRegistry.Register(new CommandDefinition(
            id: "message.editAsNew", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdEditAsNewMessage,
            description: Strings.MainVm_CmdEditAsNewMessageDescription,
            execute: () => _vm.EditAsNewMessageCommand.Execute(null)));

        _localRegistry.Register(new CommandDefinition(
            id: "message.delete", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailDelete,
            execute: () => _vm.DeleteMessageCommand.Execute(null),
            defaultKey: Key.Delete, defaultModifiers: ModifierKeys.None,
            isAvailable: () => _vm.IsInMailbox));

        // The main window's Move to Archive, on this window's message (#1010).
        _localRegistry.Register(new CommandDefinition(
            id: "message.archive", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailArchive,
            execute: () => _vm.ArchiveMessageCommand.Execute(null),
            defaultKey: Key.M, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "message.markRead", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailMarkRead,
            execute: () => _vm.MarkReadCommand.Execute(null),
            defaultKey: Key.Q, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "message.markUnread", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailMarkUnread,
            execute: () => _vm.MarkUnreadCommand.Execute(null),
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "message.grabAddresses", category: Strings.Commands_CategoryContacts, title: Strings.MainWindow_CmdContactsGrabAddresses,
            execute: () => _vm.GrabAddressesCommand.Execute(null),
            defaultKey: Key.G, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        // The main window's gestures for the same two actions. Neither was here, so a message read in
        // its own window could not become a rule, nor could the Rules Manager be reached from it.
        _localRegistry.Register(new CommandDefinition(
            id: "message.createRule", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdCreateRuleFromMessage,
            execute: () => _vm.CreateRuleFromMessageCommand.Execute(null),
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => _vm.IsInMailbox));

        _localRegistry.Register(new CommandDefinition(
            id: "window.manageRules", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdManageRules,
            execute: () => _vm.ManageRulesCommand.Execute(null),
            defaultKey: Key.L, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "window.togglePlainText", category: Strings.Commands_CategoryView, title: Strings.MainWindow_CmdViewTogglePlainText,
            execute: TogglePlainTextView,
            defaultKey: Key.H, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "window.loadPictures", category: Strings.Commands_CategoryView, title: Strings.MainWindow_CmdViewLoadPictures,
            execute: LoadWebPictures,
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _localRegistry.Register(new CommandDefinition(
            id: "window.previousMessage", category: Strings.Commands_CategoryMail, title: Strings.MessageWindow_CmdPreviousMessage,
            execute: () => _vm.PreviousMessageCommand.Execute(null),
            defaultKey: Key.Left, defaultModifiers: ModifierKeys.Alt,
            isAvailable: () => _vm.CanNavigatePrevious));

        _localRegistry.Register(new CommandDefinition(
            id: "window.nextMessage", category: Strings.Commands_CategoryMail, title: Strings.MessageWindow_CmdNextMessage,
            execute: () => _vm.NextMessageCommand.Execute(null),
            defaultKey: Key.Right, defaultModifiers: ModifierKeys.Alt,
            isAvailable: () => _vm.CanNavigateNext));

        _localRegistry.Register(new CommandDefinition(
            id: "window.focusAttachments", category: Strings.Commands_CategoryView, title: Strings.MainWindow_CmdViewFocusAttachments,
            execute: FocusAttachmentList,
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Alt));

        // For a message that did not load, or whose browser stopped or could not start. No key: the main window's Ctrl+4
        // goes to a pane, and Ctrl and a number does nothing here.
        _localRegistry.Register(new CommandDefinition(
            id: "window.showMessageAgain", category: Strings.Commands_CategoryView, title: Strings.MessageWindow_CmdShowMessageAgain,
            description: Strings.MessageWindow_CmdShowMessageAgainDesc,
            execute: () => (_vm.MessageDetail is { } detail ? ShowMessageAsync(detail, "show the message again") : LoadSelectedMessageAsync())
                .LogFaults("show the message again"),
            isAvailable: () => IsMessageNotShown || (_vm is { MessageDetail: null, IsLoading: false, SelectedMessage: not null })));

        _localRegistry.Register(new CommandDefinition(
            id: "window.moveToMainWindow", category: Strings.Commands_CategoryView, title: Strings.MessageWindow_CmdMoveToMainWindow,
            execute: () => _vm.MoveToMainWindowCommand.Execute(null),
            isAvailable: () => _vm.IsInMailbox));

        // Copy attachments to the Windows clipboard as files (#929). Scoped to the attachment list,
        // so Ctrl+C anywhere else in this window keeps copying text.
        _localRegistry.Register(new CommandDefinition(
            id: "message.copyAttachment", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailCopyAttachment,
            description: Strings.MainWindow_CmdMailCopyAttachmentDesc,
            execute: async () =>
            {
                if (AttachmentList.SelectedItem is AttachmentModel att)
                    await _vm.CopyAttachmentCommand.ExecuteAsync(att);
            },
            defaultKey: Key.C, defaultModifiers: ModifierKeys.Control,
            isAvailable: () => AttachmentList.IsKeyboardFocusWithin && AttachmentList.SelectedItem is AttachmentModel));

        _localRegistry.Register(new CommandDefinition(
            id: "message.copyAllAttachments", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailCopyAllAttachments,
            description: Strings.MessageWindow_CmdCopyAllAttachmentsDesc,
            execute: async () => await _vm.CopyAllAttachmentsCommand.ExecuteAsync(null),
            isAvailable: () => _vm.MessageDetail?.Attachments.Count > 0));

        // Save, Save As and Print (#728) - the same gestures as the main window's. The work is routed
        // back to MainViewModel (SaveAction and friends), with this window's own dialogs (SaveUi).
        _localRegistry.Register(new CommandDefinition(
            id: "message.save", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailSave,
            description: Strings.MessageWindow_CmdSaveDesc,
            execute: () => _vm.SaveMessageCommand.Execute(null),
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Control));

        _localRegistry.Register(new CommandDefinition(
            id: "message.saveAs", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailSaveAs,
            description: Strings.MessageWindow_CmdSaveAsDesc,
            execute: () => _vm.SaveMessageAsCommand.Execute(null),
            defaultKey: Key.F12, defaultModifiers: ModifierKeys.None));

        _localRegistry.Register(new CommandDefinition(
            id: "message.print", category: Strings.Commands_CategoryMail, title: Strings.MainWindow_CmdMailPrint,
            execute: () => _vm.PrintMessageCommand.Execute(null),
            defaultKey: Key.P, defaultModifiers: ModifierKeys.Control));

        // Ctrl+Shift+W here too, so watching a thread works at the moment you are actually reading
        // it. This window owns a separate registry, which is why the main window's registration
        // does not reach it. The work itself is routed back to MainViewModel (see
        // WatchToggleRequested) rather than done here: the watch list is one thing, and the main
        // window has rows and a possibly-open watched folder to keep in step with it.
        _localRegistry.Register(new CommandDefinition(
            id: "window.toggleWatch", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdWatchConversation,
            description: Strings.MessageWindow_CmdWatchConversationDesc,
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
            id: "window.acceptInvite", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdAcceptInvitation,
            execute: () => RespondToInvite(InviteResponse.Accept),
            isAvailable: CanRespondToInvite));

        _localRegistry.Register(new CommandDefinition(
            id: "window.tentativeInvite", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdTentativelyAcceptInvitation,
            execute: () => RespondToInvite(InviteResponse.Tentative),
            isAvailable: CanRespondToInvite));

        _localRegistry.Register(new CommandDefinition(
            id: "window.declineInvite", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdDeclineInvitation,
            execute: () => RespondToInvite(InviteResponse.Decline),
            isAvailable: CanRespondToInvite));

        _localRegistry.Register(new CommandDefinition(
            id: "window.close", category: Strings.Commands_CategoryView, title: Strings.MessageWindow_CmdCloseWindow,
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
        if (_vm.ShownMessage is { } message) WatchToggleRequested?.Invoke(message.Subject);
        else if (_vm.WhyNoMessage is { } why) SayWhereFocusIs(why);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        AccessibilityHelper.RegisterDebugInputTrace(this);

        // The message and the browser it is shown in, side by side. Showing one waits for the other.
        _ = StartBrowserAsync();
        try
        {
            if (_vm.MessageDetail is { } detail) await ShowMessageAsync(detail, "open a message");
            else await LoadSelectedMessageAsync();
        }
        catch (Exception ex)
        {
            LogService.Log("Opening a message window's message", ex);
        }
    }

    private protected override async Task<CoreWebView2Environment> BrowserEnvironmentAsync() =>
        _sharedEnv ?? await CoreWebView2Environment.CreateAsync(null,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "QuickMail", "WebView2"));

    private protected override async Task PrepareBrowserAsync(CoreWebView2 core, CoreWebView2Environment environment)
    {
            // Pictures sent inside a message are served from the message itself (#729).
            _pictureHost = EmbeddedPictureHost.Attach(core, environment);

            // Off, then on again once the handler that empties the menu is attached. The setting
            // DEFAULTS to true, so without turning it off first a throw before the handler was
            // wired would leave Chromium's own menu live on untrusted content. It has to end up
            // true because ContextMenuRequested is not raised at all with it off, and that event
            // is how the link menu is built (#671). Chromium's own items never reach the user —
            // LinkContextMenuSupport clears the collection and adds only ours, so Save as,
            // Inspect and Open link in new window (the in-app popup #483 was about) are gone.
            core.Settings.AreDefaultContextMenusEnabled = false;
            _linkMenu = LinkContextMenuSupport.Attach(
                core, environment, ClipboardService.Default,
                ReportLinkMenuResult, ComposeFromLink);
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled             = false;
            core.Settings.IsStatusBarEnabled             = false;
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
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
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

            core.WebMessageReceived += (_, args) =>
            {
                var msg = args.TryGetWebMessageAsString();
                if (MessageBodyFocus.TryReadReturned(msg, out var returned))
                {
                    FinishReturnToThePage(returned);
                    return;
                }
                // Every other message is a key pressed in the page or a link activated there. Counted before what it runs.
                if (msg?.StartsWith(MenuBarAccess.AltKeyMessagePrefix, StringComparison.Ordinal) != true || IsAMoveWithAlt(msg[^1]))
                    _focus.UserPressedKey();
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
                            Dispatcher.InvokeAsync(() =>
                            {
                                if (EscapeRule.ClosesAMessageWindow(PaneOfARelayedKey)) Close();
                            }, DispatcherPriority.Input);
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
                    case "f6":         Dispatcher.InvokeAsync(() => GoToNextPane(true, PaneOfARelayedKey),  DispatcherPriority.Input); break;
                    case "shift-f6":   Dispatcher.InvokeAsync(() => GoToNextPane(false, PaneOfARelayedKey), DispatcherPriority.Input); break;
                }
            };

            core.NavigationStarting += (_, args) =>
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
            core.NewWindowRequested += (_, args) =>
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
            core.DownloadStarting += (_, args) =>
            {
                args.Cancel = true;
                args.Handled = true;
                LogService.Debug("Message body: refused a download started from the message.");
            };
    }

    /// <summary>
    /// Loads and shows the window's message. Focus is asked for now, not once it has loaded, so whatever the user does
    /// meanwhile has the last word.
    /// </summary>
    private async Task LoadSelectedMessageAsync()
    {
        var summary = _vm.SelectedMessage;
        if (summary == null) return;

        // Cancel any in-flight load from a previous navigation (issue 42).
        _loadCts.Cancel();
        _loadCts.Dispose();
        var load = _loadCts = new CancellationTokenSource();
        var ct = load.Token;

        _vm.IsLoading = true;
        var open = _focus.Request(Pane.Body, FocusRequestKind.Move, "open a message", FocusWait.Render);
        var shown = false;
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

            await MenusHaveClosedAsync();
            ct.ThrowIfCancellationRequested();
            if (detail == null)
            {
                ReportNotLoaded(Strings.MainVm_MessageNotOffline);
                return;
            }

            _toMarkRead = summary;
            _vm.MessageDetail = detail;
            shown = await RenderMessageAsync(detail, sameMessage: false);
        }
        // Another message was asked for, or the window closed. A server that took too long is a failure like any other.
        catch (Exception ex) when (ct.IsCancellationRequested)
        {
            LogService.Debug($"MessageWindow: a load was dropped ({ex.GetType().Name}).");
        }
        catch (Exception ex)
        {
            LogService.Log("MessageWindow.LoadSelectedMessageAsync", ex);
            await MenusHaveClosedAsync();
            if (!ct.IsCancellationRequested) ReportNotLoaded(StringsHelper.Format(Strings.MainVm_FailedToLoadMessage, ex.Message));
        }
        finally
        {
            if (!shown) _focus.Cancel(open);
            if (ReferenceEquals(load, _loadCts)) _vm.IsLoading = false;
        }
    }

    /// <summary>
    /// The window's message did not load. The one before it goes from the window, which has no message for a command to act
    /// on. Focus that was in its page goes to the header fields.
    /// </summary>
    private void ReportNotLoaded(string why)
    {
        _toMarkRead = null;
        _vm.MessageDetail = null;
        ClosePage();
        SayOnceTheUserIsHere(why);
    }

    /// <summary>The theme's --qm-* CSS block for this window's documents, or null.</summary>
    private string? BuildThemeCss() =>
        _themeService?.BuildMessageCss(_configService?.Load().AppearanceForceMessageTheme ?? false);

    /// <summary>The sticky "read as plain text" preference (issue #34), read live at render time.</summary>
    private bool ReadAsPlainText() => _configService?.Load().ReadAsPlainText ?? false;

    /// <summary>How many pictures from the web the document on show left out.</summary>
    private int _blockedWebPictures;

    /// <summary>
    /// Builds the message document off the UI thread, with the pictures this message may show: its
    /// own (#729) unless that setting is off, and those from the web (#508) when the setting says
    /// so or the user chose Load Pictures for it. Hands the host the web addresses to serve. The
    /// document carries render <paramref name="version"/>'s token, for the focus script (#959).
    /// </summary>
    private protected override async Task<string> BuildPageAsync(MailMessageDetail detail, int version)
    {
        var plainText = ReadAsPlainText();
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

    /// <summary>
    /// Renders the message on show again. Focus stays where it is, and goes back to the message if it was there.
    /// </summary>
    private void RerenderInPlace()
    {
        if (_vm.MessageDetail is { } detail)
            RenderMessageAsync(detail, sameMessage: true).LogFaults("render a message window's message again");
    }

    // Debug screenshot capture (#175): deferred to ApplicationIdle so WebView2 has presented the frame.
    private protected override void OnPageLoaded(MailMessageDetail detail, int renderVersion) =>
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            // A newer render may have started before idle: skip rather than save the next message's pixels under this
            // message's label.
            if (renderVersion != _messageBodyRenderVersion) return;
            (Application.Current as App)?.ScreenshotCapture?.Capture(this, $"MessageWindow-{detail.Subject}");
        });

    /// <summary>
    /// Load Pictures (#508): shows this message's pictures from the web, re-rendering it in place.
    /// Lasts while this message is open; Previous and Next start the next one blocked again.
    /// </summary>
    private void LoadWebPictures()
    {
        string text;
        if (_vm.WhyNoMessage is not null || _vm.MessageDetail is not { } detail)
            text = _vm.WhyNoMessage ?? Strings.MainWindow_NoMessageOpen;
        else if (ReadAsPlainText())
            text = Strings.MainWindow_PicturesNotInPlainText;
        else if ((_configService?.Load().LoadWebPictures ?? false) || _webPictures.IsAllowedFor(detail))
            text = Strings.MainWindow_PicturesAlreadyShown;
        else if (_blockedWebPictures == 0)
            text = Strings.MainWindow_NoWebPictures;
        else
        {
            _webPictures.Allow(detail);
            RenderAgainAndSayAsync(detail, Strings.MainWindow_LoadingPictures).LogFaults("load pictures");
            return;
        }
        SayWhereFocusIs(text);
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
    /// <param name="token">The render token of the page the button is in.</param>
    internal void HandleQuickMailUri(string uri, string? token)
    {
        // Only QuickMail's own links, which carry this run's token; one the sender wrote does nothing.
        if (!QuickMailLinks.TryParse(uri, out var action))
        {
            LogService.Log("MessageWindow: ignored a quickmail: link that QuickMail did not create.");
            return;
        }
        // Pressed in the page of the message before, which has gone since. With none on show yet, the action says so.
        if (_vm.WhyNoMessage is null && !IsPageOfThisMessage(token))
        {
            LogService.Log("MessageWindow: ignored a button of a message that is no longer on show.");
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
        if (_vm.WhyNoMessage is { } why)
        {
            SayWhereFocusIs(why);
            return;
        }
        if (_vm.MessageDetail is not { } detail) return;
        _pendingRsvpUid = detail.CalendarInvite?.Uid;
        InviteResponseRequested?.Invoke(detail, response);
    }

    /// <summary>True when this window has an invitation open that can still be answered.</summary>
    private bool CanRespondToInvite() =>
        _vm.MessageDetail?.CalendarInvite is { } invite &&
        !string.Equals(invite.Method, "CANCEL", StringComparison.OrdinalIgnoreCase);

    /// <summary>Renders the message again with the new theme's CSS.</summary>
    private void OnThemeChanged(object? sender, EventArgs e)
    {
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
        if (_configService is null) return;
        var cfg = _configService.Load();
        cfg.ReadAsPlainText = !cfg.ReadAsPlainText;
        _configService.Save(cfg);

        var msg = cfg.ReadAsPlainText ? Strings.MainWindow_PlainTextViewOn : Strings.MainWindow_PlainTextViewOff;
        if (_vm.MessageDetail is { } detail) RenderAgainAndSayAsync(detail, msg).LogFaults("change the plain text view");
        else SayWhereFocusIs(msg);
    }

    private void ApplyWebViewColorScheme()
    {
        if (_themeService is null) return;
        try
        {
            if (MessageBody.CoreWebView2 is not { } core) return;   // reading it throws once the browser has exited
            core.Profile.PreferredColorScheme = _themeService.IsHighContrastActive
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

    private MessageSaveUi? _messageSaveUi;

    /// <summary>This window's Save As / Print dialogs and PDF renderer (#728), owned by this window.</summary>
    internal MessageSaveUi SaveUi => _messageSaveUi ??= new MessageSaveUi(this, () => _sharedEnv);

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
            // From the key's own source: focus says nothing of a key raised in the page.
            if (!EscapeRule.ClosesAMessageWindow(PaneOf(e.OriginalSource))) return;
            Close();
            e.Handled = true;
        }
        else if (key == Key.F6 && mod is ModifierKeys.None or ModifierKeys.Shift)
        {
            GoToNextPane(forward: mod == ModifierKeys.None);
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
            // The key only: the menu item and the button for it are unavailable then, which says as much.
            if (!e.IsRepeat && command.Id is "window.previousMessage" or "window.nextMessage" && command.IsAvailable?.Invoke() == false)
                RelayCommandFromBody(() => SayWhereFocusIs(Strings.MessageWindow_NoMoreMessages));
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
            WindowOpenGuard.Run(FailureReport.LogName(ReportedWindow.CommandPalette), OpenCommandPalette,
                (ex, _) => FailureReport.Show(FailureReport.WindowFailed(ReportedWindow.CommandPalette), ex, this));
        }, DispatcherPriority.Input);

    private void OpenCommandPalette()
    {
        var fromMessageBody = IsFocusInThePage;   // before the palette takes focus
        ShowPalette(new CommandPaletteWindow(_localRegistry) { Owner = this }, fromMessageBody);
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
        EndRender();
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

    /// <summary>A new message for an email link in the page with render token <paramref name="token"/>.</summary>
    private bool ComposeFromLink(Helpers.MailtoRequest request, string? token) =>
        _vm.ComposeFromLink(request, _rendered.Find(token));
}
