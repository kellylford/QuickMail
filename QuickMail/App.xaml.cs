using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using System.Windows;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;

namespace QuickMail;

[SuppressMessage("Design", "CA1001", Justification = "Disposable fields are disposed in OnExit; WPF Application does not support IDisposable.")]
public partial class App : Application
{
    /// <summary>
    /// Debug screenshot capture (#175). Exposed so view code-behind (Settings
    /// composition, reading-pane render-complete) can reach the session service
    /// without threading it through every constructor; NullScreenshotCaptureService
    /// outside /debug.
    /// </summary>
    public IScreenshotCaptureService? ScreenshotCapture { get; private set; }

    /// <summary>Non-null only in --ui-probe automation mode (#180).</summary>
    public UiProbeOptions? UiProbe { get; private set; }

    /// <summary>
    /// The active profile. Exposed so Settings can clean profile-scoped
    /// artifacts (debug screenshots, #436) regardless of which capture service
    /// is wired — leftovers from an earlier /debug session must be deletable
    /// from a normal launch too.
    /// </summary>
    public ProfileContext? Profile { get; private set; }

    /// <summary>Start at Windows sign-in (#770). Exposed for Settings, like <see cref="Profile"/>.</summary>
    public ILaunchAtSignInService? LaunchAtSignIn { get; private set; }

    /// <summary>The sound scheme gallery (#937): GitHub Pages, or the --soundGallery folder or URL.</summary>
    public SoundGalleryService? SoundGallery { get; private set; }

    /// <summary>
    /// True when Windows started this process at sign-in and the user wants that to be unobtrusive
    /// (StartMinimizedAtSignIn): the main window starts minimized without taking focus, moves to the
    /// notification area if close-to-tray is on, and holds its one-time startup dialogs until the
    /// user first brings it up.
    /// </summary>
    public bool StartQuietly { get; private set; }

    /// <summary>
    /// True when this process was started to open an email file (#939, #1151), from File Explorer: the
    /// main window is shown without activation and holds its focus and startup dialogs, as for
    /// <see cref="StartQuietly"/>, so the file's window keeps the foreground (StartupFocusPolicy).
    /// </summary>
    public bool OpensEmailFileAtStart { get; private set; }

    // Held so OnExit can dispose them.
    private GraphSendMailService? _graphSendMail;
    private ContactService? _contactService;
    private RecipientHistoryService? _recipientHistory;
    private GooglePeopleClient? _googlePeopleClient;
    private GoogleCalendarClient? _googleCalendarClient;
    private CalDavCalendarClient? _calDavCalendarClient;
    private CardDavContactClient? _cardDavContactClient;
    private TemplateService? _templateService;
    private ChangeNotifierRouter? _changeNotifier;
    private GraphChangeNotifier? _graphNotifier;
    private ImapMailService? _imapBackend;
    private GraphMailService? _graphBackend;
    private Pop3MailService? _pop3Backend;
    private OutboxService? _outboxService;
    private ConnectivityService? _connectivity;
    private UpdateCheckService? _updateCheckService;
    private ThemeService? _themeService;
    private BugReportService? _bugReportService;
    private WindowsToastNotificationService? _notificationService;
    private SoundService? _soundService;
    // Files QuickMail has put on the Windows clipboard (#929): tidied at start, deleted at exit.
    private ClipboardStaging? _clipboardStaging;
    // Messages in no mailbox: opened .eml files and attached emails (#939).
    private OpenedMessageService? _openedMessages;
    private AutoDiscoverService? _autoDiscoverService;
    private ConnectionTruthProbe? _truthProbe;

    // Owned by Main (acquired before WPF starts, disposed after Run returns); OnStartup
    // wires its activation signal to the main window.
    private static SingleInstanceService? _singleInstance;

    // True once the main window has been shown. Before that an unhandled error cannot be
    // "logged and carried on from": there is no window to carry on in (#1117).
    private static bool _mainWindowShown;

    // Explicit entry point (App.xaml compiles as Page; see csproj StartupObject). Velopack must
    // run before any WPF initialization: on install/update/uninstall its hooks handle the event
    // and exit the process, and on a normal launch after an update it finalizes the new version.
    [STAThread]
    public static void Main(string[] args)
    {
        Velopack.VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ =>
            {
                RemoveStartupEntries();
                RunHookStep("email file removal", () => EmailFileAssociation.Unregister());
                LaunchUninstallDataPrompt();
            })
            // A Windows Installer upgrade runs the OLD copy's uninstall hook before installing
            // this one (#245), which took the startup entries away; put them back (#770).
            .OnAfterInstallFastCallback(_ =>
            {
                RestoreStartupEntries();
                RegisterEmailFiles();
            })
            // An update registers too, so copies installed before .eml opening (#939) get it.
            .OnAfterUpdateFastCallback(_ => RegisterEmailFiles())
            .Run();

        // One instance per profile (issue #240): with close-to-tray the process can be running
        // with no visible window, and relaunching from the Start menu must restore that window
        // rather than pile up processes sharing one SQLite store. When another instance owns
        // this profile, TryAcquire has already signaled it to come to the foreground, so this
        // launch simply ends. --help is exempt so usage is always available.
        // A launch by Windows at sign-in (#770) that finds QuickMail already running — the user
        // opened it before Windows got round to its startup apps — ends without signaling, so
        // it never pulls that window to the front.
        // A restart (#507) waits for the process it replaces to let go of the profile first.
        Helpers.AppRestart.WaitForPreviousInstance(args);

        if (!IsHelpRequest(args))
        {
            // A restart never signals the instance it replaces (that would bring the closing window
            // forward), and keeps trying a while longer if it is slow to let go of the profile.
            var isRestart = Helpers.AppRestart.IsReplacement(args);
            _singleInstance = SingleInstanceService.TryAcquire(args, signalExisting: !isRestart && !IsSignInLaunch(args));
            for (var attempt = 0; _singleInstance is null && isRestart && attempt < 60; attempt++)
            {
                System.Threading.Thread.Sleep(1000);
                _singleInstance = SingleInstanceService.TryAcquire(args, signalExisting: false);
            }
            if (_singleInstance is null) return;
        }

        using (_singleInstance)
        {
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
    }

    // Uninstall cleanup for start at sign-in (#770): an uninstalled QuickMail must not leave an
    // entry in Task Manager's Startup apps. Removes every profile's entry that starts this copy,
    // and hands what it removed to the next install in case this is the first half of an
    // upgrade (StartupEntryHandoff). Runs before the data prompt and, like it, must never fail
    // the uninstall.
    private static void RemoveStartupEntries()
    {
        try
        {
            if (Environment.ProcessPath is { } exe)
            {
                var removed = LaunchAtSignInService.RemoveAllFor(exe);
                StartupEntryHandoff.Save(StartupEntryHandoff.DefaultPath, removed, DateTimeOffset.Now);
            }
        }
        catch (Exception ex)
        {
            WriteHookDiagnostic($"startup entry removal failed: {ex}");
        }
    }

    // Install hook: restores the startup entries an upgrade's uninstall half removed (see
    // RemoveStartupEntries). On an ordinary install there is no hand-off and nothing happens.
    // Must never fail the install.
    private static void RestoreStartupEntries()
    {
        try
        {
            var entries = StartupEntryHandoff.Take(StartupEntryHandoff.DefaultPath, DateTimeOffset.Now);
            if (entries.Count == 0 || Environment.ProcessPath is not { } exe) return;
            var restored = LaunchAtSignInService.Restore(entries, exe);
            WriteHookDiagnostic($"install hook: restored {restored} of {entries.Count} startup entr{(entries.Count == 1 ? "y" : "ies")}");
        }
        catch (Exception ex)
        {
            WriteHookDiagnostic($"startup entry restore failed: {ex}");
        }
    }

    // Install and update hook: offers QuickMail in Open with for .eml files (#939). Never fails the install.
    private static void RegisterEmailFiles() => RunHookStep("email file registration", () =>
    {
        if (Environment.ProcessPath is { } exe) EmailFileAssociation.Register(exe);
    });

    private static void RunHookStep(string what, Action step)
    {
        try { step(); }
        catch (Exception ex) { WriteHookDiagnostic($"{what} failed: {ex}"); }
    }
    // The install/uninstall hooks run before OnStartup, so LogService is not configured; they
    // write here instead (%TEMP%\quickmail-uninstall.log, which the data prompt also uses).
    private static void WriteHookDiagnostic(string text)
    {
#pragma warning disable RCS1075 // last-resort diagnostics writer in the install/uninstall hooks — LogService is not configured here, and a failure to write the diagnostic has no further channel
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quickmail-uninstall.log"),
                $"{DateTime.Now:s} {text}\r\n");
        }
        catch (Exception) { }
#pragma warning restore RCS1075
    }

    private static bool IsSignInLaunch(string[] args) =>
        args.Contains(LaunchAtSignInService.StartupArg, StringComparer.OrdinalIgnoreCase);

    // Uninstall-time offer to remove user data, mirroring the old installer's prompt. The prompt
    // runs in a detached PowerShell process that outlives the uninstall, and first works out
    // whether this "uninstall" is really the first half of an upgrade, in which case it asks
    // nothing (see Helpers/UninstallDataPrompt). The default answer keeps everything; only an
    // explicit Yes deletes the default profile (%APPDATA%\QuickMail) and QuickMail entries in
    // Windows Credential Manager. Custom --profileDir locations are never touched. The whole
    // mechanism is best-effort: on script-restricted machines (AppLocker, Constrained Language
    // Mode) the prompt may never appear, in which case data is kept — the safe default.
    // Diagnostics go to %TEMP%\quickmail-uninstall.log: LogService is not configured in the hook
    // context (OnStartup never runs), so it cannot be used here.
    private static void LaunchUninstallDataPrompt()
    {
        var diagLog = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quickmail-uninstall.log");
        try
        {
            var dataDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickMail");
            if (!System.IO.Directory.Exists(dataDir)) return;
            if (Environment.ProcessPath is not { } exe) return;

            // A name of its own: an earlier prompt still waiting would otherwise delete this one's
            // script on its way out (the script removes itself).
            var script = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"quickmail-uninstall-prompt-{Guid.NewGuid():N}.ps1");
            System.IO.File.WriteAllText(script, UninstallDataPrompt.Script);

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = UninstallDataPrompt.Arguments(script, exe, dataDir, diagLog),
                UseShellExecute = false,
                CreateNoWindow = true,
                // Not the hook's own working directory, which Velopack sets to the install's
                // current\ folder: a process's working directory cannot be deleted, so the
                // waiting prompt would keep that folder from being removed by the uninstall.
                WorkingDirectory = System.IO.Path.GetTempPath(),
            });
            WriteHookDiagnostic("uninstall hook: prompt process launched");
        }
        catch (Exception ex)
        {
            // The uninstall itself must never fail or stall because of this prompt.
            WriteHookDiagnostic($"uninstall hook failed: {ex}");
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --help / -h / /? — show usage and exit before anything else.
        if (IsHelpRequest(e.Args))
        {
            // Before UiLanguage.Apply: worded through its gate, and shown at once.
            SafeModal.MessageBox(
                UiLanguage.BeforeApply(UsageText),
                "QuickMail",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Resolve the profile directory first so all logging goes to the right place.
        var profile = ResolveProfile(e.Args);
        if (profile is null)
        {
            Shutdown();
            return;
        }
        Profile = profile;

        LogService.Configure(profile.ProfileDir);

        // Point the journal at the profile now; whether it actually records is decided below from
        // the ConnectionDiagnostics setting (off by default).
        ConnectionJournal.Configure(profile.ProfileDir);

        // A new install (#507): no account has ever been saved here, so Manage Accounts offers to import
        // settings instead of starting from nothing. Read before a staged import can write accounts.json.
        var isNewInstall = SettingsImporter.IsNewInstall(profile.ProfileDir);

        // A settings import staged by the last session (#507) is applied here, before any service
        // has read a file it replaces, so nothing in memory can write the old settings back over it.
        var settingsImport = SettingsImporter.ApplyPendingAtStartup(profile.ProfileDir, DateTime.Now);
        if (settingsImport is not null)
            LogService.Log($"Settings import applied at startup: {(settingsImport.Succeeded ? "succeeded" : "failed")}.");

        // /debug enables verbose debug logging to the log file.
        if (e.Args.Contains("/debug", StringComparer.OrdinalIgnoreCase))
        {
            LogService.DebugMode = true;
            LogService.Log("Debug mode enabled.");
        }

        // --ui-probe (#180): automation launch mode — implies /debug, forces the
        // app offline, drives to a surface, captures, exits. Never user-reachable.
        UiProbe = UiProbeOptions.Parse(e.Args, out var probeError);
        if (probeError != null)
        {
            LogService.Log($"ui-probe: {probeError}");
            Shutdown(64); // EX_USAGE — the orchestrator must see a hard failure
            return;
        }
        if (UiProbe != null)
        {
            LogService.DebugMode = true;
            LogService.Log($"ui-probe mode: surfaces=[{string.Join(";", UiProbe.Surfaces)}] theme={UiProbe.ThemeId ?? "(configured)"} scale={UiProbe.TextScale?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(configured)"}");
        }

        var onlineMode = e.Args.Contains("--online", StringComparer.OrdinalIgnoreCase);
        if (onlineMode && UiProbe != null)
        {
            LogService.Debug("ui-probe forces offline; --online ignored.");
            onlineMode = false;
        }
        if (onlineMode)
            LogService.Log("Online mode enabled — SQLite cache bypassed.");

        // Start at sign-in (#770): installed copies only — their path survives updates, so the
        // entry never goes stale. Never from a ui-probe run, which must not touch the registry.
        LaunchAtSignIn = new LaunchAtSignInService(
            Environment.ProcessPath,
            ProfileContext.ParseProfileDir(e.Args) is null ? null : profile.ProfileDir,
            isSupported: VelopackRuntime.IsInstalled && UiProbe == null);

        // Left/Right/Home/End through a wrapped tab strip (#528). A class handler so a window
        // with tabs added later cannot be left out.
        TabStripNavigation.Install();

        // A context menu opened from the keyboard takes focus once, on its first item, rather than
        // on the menu and then the item (#693). A class handler, so no menu can be left out.
        ContextMenuInitialFocus.Install();

        // A menu opened from the keyboard stays on the item the keyboard chose: a pointer that has
        // not moved does not pick the item that opened under it (#1121).
        MenuPointerGuard.Install();

        // Debug screenshot capture (#175): the real engine exists only under /debug;
        // otherwise a null object keeps the feature structurally unreachable. One
        // class handler covers all Window subclasses — no per-window edits.
        ScreenshotCapture = LogService.DebugMode
            ? new ScreenshotCaptureService(profile)
            : new NullScreenshotCaptureService();
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is Window w) ScreenshotCapture?.OnWindowLoaded(w);
            }));

        // Install global exception handlers BEFORE anything else so an exception
        // in startup wiring or any background task is captured in the log instead
        // of disappearing with the process. (review §1.2)
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // Sweep stale temp attachments (review §3.2). %TEMP%\QuickMail accumulated every
        // attachment ever opened — gigabytes over a year of use. Each attachment now
        // lives in its own Guid subfolder; delete subfolders older than 24h.
        _ = Task.Run(CleanupStaleTempAttachments);

        // Every message body is shown by the Microsoft Edge WebView2 Runtime (#1213). Without it
        // QuickMail used to open, fail to create its browser, and then stop on a general "An unexpected
        // error occurred" that said nothing about why. Say what is missing and where to get it instead.
        if (!WebView2RuntimeIsAvailable())
            return;

        try
        {
            var accountService    = new AccountService(profile);
            var credentialService = new CredentialService();
            var configService     = new ConfigService(profile);
            var startupCfg = configService.Load();
            // #1313: the UI language, before any window, view model or service reads a string. The
            // provider catalog below reads its names when it is built, so this comes first. Following
            // Windows (the default) leaves the culture untouched when Windows' language is offered,
            // and shows English when it isn't.
            UiLanguage.Apply(startupCfg.UILanguage);
            // The pseudo-language, for finding text still hard-coded in English. This run only;
            // never saved. Findings go to their own file in the profile, not quickmail.log.
            if (e.Args.Contains(UiLanguage.PseudoLocaleArg, StringComparer.OrdinalIgnoreCase))
                UiLanguage.ApplyPseudo(profile.ProfileDir);
            // Provider presets + settings discovery for the Add Account dialog. The catalog is a
            // pure lookup table; the discovery service owns an HttpClient, so it is disposed in OnExit.
            var providerCatalog   = new ProviderCatalog();
            _autoDiscoverService  = new AutoDiscoverService(providerCatalog, configService);
            var msOAuthService    = new OAuthService(profile);
            var googleOAuth       = new GoogleOAuthService(credentialService);
            var oauthService      = new OAuthRouter(msOAuthService, googleOAuth);
            _imapBackend          = new ImapMailService(oauthService, configService);
            var imapBackend       = _imapBackend;
            _graphBackend         = new GraphMailService(msOAuthService, configService);
            var graphBackend      = _graphBackend;
            _graphSendMail        = new GraphSendMailService(msOAuthService);
            var smtpService       = new SmtpService(oauthService, _graphSendMail);

            // The local store is built before the backends because the POP3 backend reads and writes
            // it directly: a POP3 mailbox has no server-side state to consult, so the store is not a
            // cache of the account but the account itself.
            // One ledger for the store, the router, the sync and the view model: a read or unread mark one of
            // them sends has to be known to all that apply fetched state (#1416).
            var readStates = new ReadStateLedger();
            var localStore = new LocalStoreService(profile, readStates);
            if (!onlineMode)
            {
                localStore.Initialize();
                // Full-text search (#717): index whatever is waiting — every cached message, the first
                // launch after upgrading — without holding up startup.
                localStore.StartBackgroundSearchIndexing();

                // The Local Calendar from a settings import (#507) needs the store, so it lands here.
                // Off the UI thread: the store's continuations must not need this thread back.
                if (System.IO.File.Exists(System.IO.Path.Combine(profile.ProfileDir, SettingsImporter.PendingCalendarFileName)))
                    Task.Run(() => SettingsImporter.ApplyPendingCalendarAsync(profile.ProfileDir, localStore)).GetAwaiter().GetResult();
            }

            _pop3Backend          = new Pop3MailService(localStore, onlineMode);
            var pop3Backend       = _pop3Backend;

            // Per-account mail backend router. Each account is registered to the backend its
            // BackendKind selects (IMAP by default, Graph for Microsoft 365 accounts, POP3 for
            // POP3/SMTP accounts).
            IMailService BackendFor(AccountModel a) => a.BackendKind switch
            {
                BackendKind.MicrosoftGraph => graphBackend,
                BackendKind.Pop3Smtp       => pop3Backend,
                _                          => imapBackend,
            };
            // BackendFor is also handed to the router so an account it has never been told about —
            // the throwaway probe account Test Connection builds, for instance — is routed by its
            // BackendKind rather than defaulting to IMAP.
            var mailRouter = new MailServiceRouter(new IMailService[] { imapBackend, graphBackend, pop3Backend }, BackendFor, readStates);
            // Opened .eml files and attached emails live under one reserved account id (#939), so every
            // path that reads a message through the router (pictures, attachments, Save, Print, Forward)
            // works on them unchanged.
            _openedMessages = new OpenedMessageService();
            mailRouter.RegisterAccount(OpenedMessageService.AccountId, _openedMessages);

            // ui-probe (#180 Decision D): network hard-off at the DI root. EVERY
            // consumer of the mail/send/oauth services gets the offline no-op —
            // including RuleService (whose rules-apply path runs when the rules
            // window closes) and SyncService — so the probe is structurally
            // incapable of connecting, syncing, or sending, not merely unlikely to.
            var probeMode = UiProbe != null;
            IMailService effectiveMail = probeMode ? new ProbeOfflineMailService() : mailRouter;
            ISendMailService effectiveSmtp = probeMode ? new ProbeOfflineSendMailService() : smtpService;
            IOAuthService effectiveOAuth = probeMode ? new ProbeOfflineOAuthService() : oauthService;

            // Change-notification router (new-mail + reachability). IMAP's strategy is a held IDLE
            // connection, implemented by ImapMailService itself because it is bound to the IMAP
            // connection lifecycle. Graph uses delta polling, which needs the local store for its
            // delta cursor — hence wired after localStore. Each notifier filters to its own accounts.
            _graphNotifier  = new GraphChangeNotifier(graphBackend.Client, localStore, configService);
            _changeNotifier = new ChangeNotifierRouter(new IChangeNotifier[] { imapBackend, _graphNotifier });

            // The app's one answer to "are we online?" (#637): Windows' network signal plus what real
            // operations report per account. Null in ui-probe mode, which is structurally offline and
            // must not say so in its captures.
            _connectivity = probeMode ? null : new ConnectivityService(new NetworkChangeAvailabilitySource());

            // Load accounts once — after the store is initialized — and reuse the list for the VM.
            // Router registration runs via mainVm.RegisterAccountBackend (set below), which also
            // covers accounts added at runtime through RefreshAccountList.
            var accounts = accountService.LoadAccounts();

            // One-time immutable-id cache rebuild (#366): clear cached mail for Graph accounts so the
            // next sync repopulates with immutable ids (mutable and immutable ids must not be mixed).
            // Graph-scoped so IMAP bodies — and the IMAP calendar-invite source links that depend on
            // them — survive; a marker file gates it to run exactly once. The VM announces the
            // resulting one-time re-sync. Skipped in --online mode (no local store).
            bool immutableIdRebuilt = false;
            var rebuiltGraphAccountIds = new List<Guid>(); // seeded to SyncService below so the first
                                                           // post-wipe sync doesn't re-run rules (#366/N5)
            if (!onlineMode && !probeMode) // never touch a --ui-probe fixture profile (review nit)
            {
                var rebuildMarker = System.IO.Path.Combine(profile.ProfileDir, ".immutable-id-rebuilt");
                if (!System.IO.File.Exists(rebuildMarker))
                {
                    var graphIds = new List<Guid>();
                    foreach (var a in accounts)
                        if (a.BackendKind == BackendKind.MicrosoftGraph) graphIds.Add(a.Id);

                    if (graphIds.Count == 0)
                    {
                        // No Graph accounts → nothing to rebuild. Mark done so we don't re-scan every
                        // launch; a Graph account added later starts fresh with immutable ids anyway.
                        try { System.IO.File.WriteAllText(rebuildMarker, DateTime.UtcNow.ToString("o")); } catch { }
                    }
                    else
                    {
                        // Isolate the clear so a failure (locked/corrupt SQLite, disk full) can NEVER
                        // crash startup: the outer OnStartup catch rethrows, so an unguarded throw here
                        // would kill the process before the marker is written — a permanent startup
                        // crash-loop the user could only escape by deleting the profile. On failure we
                        // log and leave the marker unwritten so the next launch retries; only a
                        // successful clear marks it done and announces the one-time re-sync.
                        try
                        {
                            localStore.ClearCachedMailAsync(graphIds).GetAwaiter().GetResult();
                            immutableIdRebuilt = true;
                            rebuiltGraphAccountIds = graphIds;
                            System.IO.File.WriteAllText(rebuildMarker, DateTime.UtcNow.ToString("o"));
                        }
                        catch (Exception rebuildEx)
                        {
                            LogService.Log("Immutable-id cache rebuild failed; will retry next launch.", rebuildEx);
                        }
                    }
                }

                // One-time drop of IMAP bodies cached with the wrong charset (#1280). It reads every cached
                // body, so it runs off the UI thread rather than holding the window back; a message opened
                // before it reaches it shows the old copy that once. RunOnceAsync never throws.
                var repairAccounts = accounts.ToList();
                _ = Task.Run(() => LegacyCharsetCacheRepair.RunOnceAsync(profile.ProfileDir, repairAccounts, localStore));
            }

            // One-time sender-address backfill (#803): rows cached before from_email existed get it filled in
            // place. Unlike the #366 rebuild above, nothing is cleared — POP3's cache is the only copy of its mail.
            // The local half runs here, before the first list is shown, so an older Microsoft row already reads by
            // name (#801). IMAP rows with no cached body are fetched by the first sync's trickle, and the
            // marker is written only once that has worked through every IMAP account in the profile, connected at
            // startup or not; until then each launch resumes it (both halves only touch rows still lacking an
            // address). Each part is recorded as it finishes, so a launch repeats only what is left: the local half
            // runs once, and an account the server half has worked through is not asked again while another one
            // can't connect (review of #806). Skipped in --online mode (no local store).
            var senderBackfill = new SenderAddressBackfillProgress(profile.ProfileDir);
            var senderBackfillPending = !onlineMode && !probeMode && !senderBackfill.IsDone;
            if (senderBackfillPending && !senderBackfill.IsLocalDone)
            {
                // Isolated like the #366 clear: a failure here must never stop startup.
                try
                {
                    var graphIds = accounts.Where(a => a.BackendKind == BackendKind.MicrosoftGraph).Select(a => a.Id).ToList();
                    // Timed: it holds up the first window, once (review of #806). About a second per 100,000 rows.
                    var senderTimer = System.Diagnostics.Stopwatch.StartNew();
                    var filled = localStore.BackfillSenderEmailsLocallyAsync(graphIds).GetAwaiter().GetResult();
                    LogService.Log($"Sender-address backfill: {filled} cached row(s) filled locally in {senderTimer.ElapsedMilliseconds} ms.");
                    senderBackfill.RecordLocalDone();
                }
                catch (Exception senderEx)
                {
                    senderBackfillPending = false;
                    LogService.Log("Sender-address backfill failed locally; will retry next launch.", senderEx);
                }
            }

            // Before anything connects: an account hand-configured before the provider catalog
            // existed can be pointed at one of our hosts with the wrong encryption mode, which fails
            // every send with an error about the socket rather than the setting; and one holding a
            // login name where its email address belongs needs that login preserved before the user
            // is asked to correct the address (#396). Persisted right away so both survive the
            // session that made them.
            var repaired = AccountStartupRepair.Apply(accounts, providerCatalog);
            if (repaired.Count > 0)
            {
                accountService.SaveAccounts(accounts);
                LogService.Log($"AccountStartupRepair: repaired {repaired.Count} account(s).");
            }

            _contactService = new ContactService(profile);
            var contactService = _contactService;
            _recipientHistory = new RecipientHistoryService(profile);
            // Your own addresses are never remembered (#1037), but an earlier build did remember them, and
            // an address can become yours later by being added as an account. Forget them each start; it
            // writes nothing when none are there. Off the startup path, and best effort.
            var ownAddresses = ViewModels.ComposeViewModel.OwnAddresses(accounts);
            var history = _recipientHistory;
            _ = Task.Run(async () =>
            {
                try { await history.ForgetAsync(ownAddresses); }
                catch (Exception ex) { LogService.Log("Startup: could not forget the user's own addresses from the remembered people", ex); }
            });
            _templateService = new TemplateService(profile);
            var templateService = _templateService;
            // accountService drives the one-time "All accounts" → per-account rule migration (#333 D1).
            var ruleService = new RuleService(effectiveMail, localStore, profile.ProfileDir, accountService);
            // Server-side (Exchange/Graph) Inbox rules — read/manage a Graph account's messageRules.
            // Reuses the shared GraphClient (no own disposables), so no disposal wiring needed.
            var serverRuleService = new GraphServerRuleService(accountService, graphBackend.Client);
            var syncService = new SyncService(effectiveMail, localStore, configService, ruleService, probeMode: probeMode, connectivity: _connectivity, readStates: readStates);
            // The Outbox (#637): mail written while the server could not be reached. Drains through the
            // same router and send service as a live send, so a queued message leaves exactly as an
            // online one would have. It drains on reconnect, after the startup connect, on the fallback
            // sync tick, and on Send Outbox Now.
            _outboxService = new OutboxService(localStore, effectiveMail, effectiveSmtp, accountService, credentialService, connectivity: _connectivity, onlineMode: onlineMode);
            var outboxService = _outboxService;
            // The one-time immutable-id wipe emptied these accounts' store, so their first re-sync would
            // read old mail as new and re-run rules over it on upgrade day. Baseline it (#366/N5).
            if (immutableIdRebuilt) syncService.SeedRebuildBaseline(rebuiltGraphAccountIds);

            // The server half of the sender-address backfill (#803, above): marks it done once every IMAP account in
            // the profile has been worked through. The list is taken here, from all of them, because the sync itself
            // is handed the connected ones only — an account that can't connect at startup must keep the marker
            // unwritten, not be silently left out (review of #806). Accounts an earlier launch finished are not owed.
            if (senderBackfillPending)
                syncService.RequestSenderEmailBackfill(
                    senderBackfill.Owed(accounts.Where(a => a.BackendKind == BackendKind.ImapSmtp && !a.IsShared).Select(a => a.Id)),
                    senderBackfill.RecordDone,
                    senderBackfill.RecordAccountDone);

            // #529 step 4: an IMAP→Graph convert purges the account's store before it re-syncs. If the
            // app closed (or crashed) between the purge and the first baselined sync, the store is empty
            // and the in-memory baseline is gone, so the first re-sync would read all pre-existing mail as
            // new and re-fire client rules over it (the #454 failure). The persisted GraphConversionPending
            // marker survives that, so seed the baseline for every account still mid-convert — before any
            // sync runs (the sync service is built above; StartBackgroundSyncAsync runs later).
            var convertingAccountIds = accounts.Where(a => a.GraphConversionPending).Select(a => a.Id).ToList();
            if (convertingAccountIds.Count > 0) syncService.SeedRebuildBaseline(convertingAccountIds);

            // Contact sync (issue #256): Graph source reuses the Graph backend's client; Google source
            // gets its own People API client (owns an HttpClient → disposed in OnExit).
            var graphContactSource  = new GraphContactSource(graphBackend.Client);
            _googlePeopleClient     = new GooglePeopleClient(googleOAuth);
            var googleContactSource = new GoogleContactSource(_googlePeopleClient);
            // iCloud contacts run per-account over CardDAV: for each account the user opted into whose
            // IMAP host is imap.mail.me.com, the source discovers/fetches its address book using the
            // account's own app-specific password (no separate credential, no OAuth).
            _cardDavContactClient   = new CardDavContactClient();
            var iCloudContactSource = new ICloudContactSource(_cardDavContactClient, credentialService);
            var contactSyncService  = new ContactSyncService(accountService, contactService, graphContactSource, googleContactSource, iCloudContactSource);

            // #300: before any window with a text field exists, so every editor that loads from
            // here on sends Space to screen readers as a typed character.
            TypedSpaceFix.Register();
            TypedSpaceFix.SetEnabled(startupCfg.NvdaTypingFix);
            // ui-probe (#180): theme/scale land in the loaded config BEFORE
            // ThemeService.Initialize so the first render is already correct;
            // ThemeService never persists, so config.ini is untouched.
            if (UiProbe is { } probeOpts)
            {
                if (probeOpts.ThemeId != null) startupCfg.AppearanceThemeId = probeOpts.ThemeId;
                if (probeOpts.TextScale != null) startupCfg.AppearanceTextScale = probeOpts.TextScale.Value;
            }
            Views.AccessibilityHelper.Configure(startupCfg);
            LogService.Format  = startupCfg.LogFormat;
            LogService.Enabled = startupCfg.EnableLogging;
            // Which runtime will show messages (#1213), written only now that the logging setting
            // is known: with logging off, a launch must not create or grow the log.
            LogService.Log(_webView2Status!.LogLine);

            // Theme tokens must be published before the first window parses so every
            // Theme.* DynamicResource resolves on first render.
            _themeService = new ThemeService(new ThemeStore(profile));
            _themeService.Initialize(startupCfg);
            var themeService = _themeService;

            // Feature gate: CLI --feature/--no-feature > config.ini [features] section > built-in defaults.
            var (enableFlags, disableFlags) = ParseFeatureFlags(e.Args);
            var featureGate = new ConfigFeatureGate(startupCfg, enableFlags, disableFlags);

            var commandRegistry = new CommandRegistry();
            commandRegistry.ApplyUserOverrides(startupCfg.CustomHotkeys);

            var viewService = new ViewService(profile);

            // One-time: convert an old "default view (applied on startup)" into the startup folder
            // setting that replaced it (#516). No-ops once a startup folder is configured, and
            // rewrites views.json so the retired IsDefault flag cannot come back.
            StartupFolderMigration.Run(profile, startupCfg, configService, viewService);

            var folderViewState = new FolderViewStateService(profile);
            var watchService = new WatchService(profile);
            var rowLayoutService = new RowLayoutService(profile, configService);
            var flagService = new FlagService(profile, configService, localStore, effectiveMail);
            var customDictionary = new CustomDictionaryService(profile);

            // Calendar service: harvests events from the local message cache.
            var calendarProvider = new LocalCacheCalendarProvider(localStore);
            var calendarService = new CalendarService(calendarProvider);

            // Calendar sync (read-down v1): pulls each server-backed account's primary calendar
            // into the local store — Microsoft via the Graph backend's client (owned + disposed
            // with the backend) and Google via its own Calendar API client (owns an HttpClient →
            // disposed in OnExit, like the People client). The sync timer and its CTS live in
            // MainViewModel (disposed in MainViewModel.Dispose).
            _googleCalendarClient = new GoogleCalendarClient(googleOAuth);
            // iCloud CalDAV runs per-account (#282): for each account the user opted into whose IMAP
            // host is imap.mail.me.com, the sync service discovers/fetches its calendar using the
            // account's own app-specific password from Windows Credential Manager.
            _calDavCalendarClient = new CalDavCalendarClient();
            var graphCalendarSync = new GraphCalendarSyncService(accountService, localStore, graphBackend.Client,
                                                                 _googleCalendarClient,
                                                                 _calDavCalendarClient, credentialService);

            _updateCheckService = new UpdateCheckService(configService, ParseUpdateFeed(e.Args));
            try
            {
                SoundGallery = new SoundGalleryService(ParseArgValue(e.Args, "--soundGallery"));
            }
            catch (ArgumentException ex)
            {
                LogService.Log("--soundGallery was not an https address or a folder; using the published gallery", ex);
                SoundGallery = new SoundGalleryService();
            }
            _bugReportService   = new BugReportService(credentialService);
            _notificationService = new WindowsToastNotificationService();
            var soundsFolder = System.IO.Path.Combine(profile.ProfileDir, SoundCatalog.CustomFolderName);
            // The one-time move of 0.8.69's shared sound files into each scheme's folder (#948), before
            // the sound service starts, so nothing plays from a folder being changed.
            if (!probeMode) SoundFolderMigration.RunAtStartup(profile.ProfileDir, ruleService.LoadRules);
            // Then the folders of schemes that are no longer anywhere (#955), such as a new scheme
            // left by QuickMail stopping while Settings was open. Nothing else is open at this point.
            if (!probeMode) SoundSchemeFolderCleanup.RunAtStartup(profile.ProfileDir);
            _soundService = probeMode ? null : new SoundService(
                configService, soundsFolder, new NAudioSoundOutput(), isQuiet: WindowsQuietState.IsQuiet);
            ruleService.Sounds = _soundService;
            // Answers the question the app cannot answer about itself: when an account shows as
            // disconnected, is it actually unreachable? Probes on a connection that shares nothing
            // with the pools or watchers. Label resolution reads the live account list.
            // Through the ROUTER, not the IMAP backend: each account must be probed by the backend
            // that actually owns it. Probing a Graph account with the IMAP backend is what produced
            // the first live false alarm.
            _truthProbe = probeMode ? null : new ConnectionTruthProbe(
                mailRouter,
                id => accounts.FirstOrDefault(a => a.Id == id)?.AccountLabel ?? id.ToString());

            // Off the startup path: tidying folders a crashed QuickMail left behind is not worth a delay.

            _clipboardStaging = probeMode ? null : new ClipboardStaging();

            if (_clipboardStaging is { } staging) _ = Task.Run(() => staging.DeleteAbandoned());

            var mainVm = new MainViewModel(
                effectiveMail, accountService, credentialService, localStore, effectiveOAuth, syncService, configService, commandRegistry, viewService, ruleService, effectiveSmtp,
                onlineMode: onlineMode, flagService: flagService, calendarService: calendarService,
                changeNotifier: probeMode ? null : _changeNotifier,
                updateCheckService: probeMode ? null : _updateCheckService,
                screenshotCapture: ScreenshotCapture,
                themeService: themeService, notificationService: _notificationService,
                contactSyncService: probeMode ? null : contactSyncService,
                graphCalendarSyncService: probeMode ? null : graphCalendarSync,
                truthProbe: probeMode ? null : _truthProbe,
                rowLayoutService: rowLayoutService,
                watchService: watchService,
                folderViewState: folderViewState,
                outboxService: outboxService,
                connectivity: _connectivity,
                soundService: _soundService,
                clipboard: probeMode ? null : ClipboardService.Default,
                clipboardStaging: _clipboardStaging,
                openedMessages: probeMode ? null : _openedMessages,
                readStates: readStates,
                soundGallery: probeMode ? null : SoundGallery);   // #971: the daily check for scheme updates
            mainVm.RegisterAccountBackend = a => { if (!probeMode) mailRouter.RegisterAccount(a.Id, BackendFor(a)); };
            // #31: a credential-less shared mailbox borrows its parent account's token. The resolver runs
            // on background sweep threads, so it goes through ResolveAccountById — a thread-safe snapshot
            // of the account list — never the UI-thread-owned Accounts collection directly.
            msOAuthService.ResolveAccount = mainVm.ResolveAccountById;
            mainVm.ImmutableIdRebuildAnnouncePending = immutableIdRebuilt;   // #366 one-time re-sync notice
            mainVm.ProfileDirectory = profile.ProfileDir;   // #507 folder heal after a settings import
            mainVm.IsNewInstall = isNewInstall;               // #507 import offer in Manage Accounts
            // Registers/unregisters the Help command and shows or hides the menu item, and sets
            // ConnectionJournal.Enabled — so nothing records until the user opts in.
            mainVm.ApplyConnectionDiagnosticsSetting(startupCfg.ConnectionDiagnostics);
            mainVm.ApplySettingsTransferSetting(startupCfg.AllowSettingsTransfer);   // #507, off by default
            mainVm.LoadAccountList(accounts);

            var mainWindow = new MainWindow(mainVm, effectiveSmtp, accountService, credentialService, effectiveMail, effectiveOAuth, commandRegistry, contactService, configService, localStore, viewService, ruleService, templateService, featureGate, flagService, customDictionary, themeService, _bugReportService, _notificationService, contactSyncService, graphCalendarSync, serverRuleService, providerCatalog, _autoDiscoverService, _truthProbe, rowLayoutService, watchService, outboxService, _connectivity, _recipientHistory);

            // Clicking a new-mail toast brings QuickMail to the foreground and opens the referenced
            // message. OnActivated may fire on a background thread, so marshal to the UI thread first.
            _notificationService.Activated += act =>
                mainWindow.Dispatcher.BeginInvoke(() => mainWindow.HandleNotificationActivation(act));

            if (IsSignInLaunch(e.Args) && UiProbe == null)
            {
                StartQuietly = startupCfg.StartMinimizedAtSignIn;
                LogService.Log(StartQuietly
                    ? "Started by Windows at sign-in; starting minimized."
                    : "Started by Windows at sign-in.");
            }
            // Started to open a .eml file (#939), from Explorer's Open with. The file's window is to have
            // the foreground, so the main window is shown without taking it, and holds its focus and its
            // startup dialogs until the user brings it up (StartupFocusPolicy).
            var startupFile = probeMode ? null : SingleInstanceService.EmailFileFrom(e.Args);
            OpensEmailFileAtStart = startupFile is not null;
            if (!StartupFocusPolicy.ShowsMainWindowActivated(StartQuietly, OpensEmailFileAtStart))
                mainWindow.ShowActivated = false;
            if (StartQuietly)
                mainWindow.WindowState = WindowState.Minimized;

            mainWindow.Show();
            _mainWindowShown = true;

            // A second launch of the same profile signals this handle instead of starting
            // another process. With no file, restore the window (and drop the tray icon) exactly as the
            // tray icon's Open action would. With files, their windows come forward instead, and the
            // main window only if none of them opened. The launch handed this process its right to
            // take the foreground before signalling (SingleInstanceService.TryAcquire), which is what
            // lets either come in front of the window the user launched from. The signal arrives on a
            // thread-pool thread.
            _singleInstance?.ListenForActivation(() =>
                mainWindow.Dispatcher.BeginInvoke(() =>
                {
                    var files = _singleInstance?.TakeOpenRequests() ?? [];
                    if (StartupFocusPolicy.RestoresMainWindow(files.Count, anyWindowOpened: true))
                    {
                        mainWindow.RestoreFromTray();
                        return;
                    }
                    // Still starting: its focus and startup dialogs wait, as for a file on its command line.
                    mainWindow.HoldStartupFocusForEmailFile();
                    OpenRequestedEmailFiles(mainVm, files, (anyOpened, failures) =>
                    {
                        if (StartupFocusPolicy.RestoresMainWindow(files.Count, anyOpened)) mainWindow.EndEmailFileStartWithNothingOpened();
                        // Then a box for each file that did not open, over the window the user is in.
                        mainWindow.ShowEmailFileOpenFailures(failures, anyOpened);
                    });
                }));

            // The file is opened once the main window has drawn, so the message window opens over it
            // rather than behind it. Anything another launch left while this one was starting is taken
            // up too.
            if (!probeMode)
            {
                var atStart = startupFile is not null ? new List<string> { startupFile } : [];
                void OnRendered(object? s, EventArgs a)
                {
                    mainWindow.ContentRendered -= OnRendered;
                    atStart.AddRange(_singleInstance?.TakeOpenRequests() ?? []);
                    // Files another launch left while this one was starting hold back focus the same way.
                    if (atStart.Count > 0) mainWindow.HoldStartupFocusForEmailFile();
                    OpenRequestedEmailFiles(mainVm, atStart, (anyOpened, failures) =>
                    {
                        // Nothing opened (the file is gone, or is not an email): the main window comes
                        // forward after all, and stops holding back its focus.
                        if (!anyOpened) mainWindow.EndEmailFileStartWithNothingOpened();
                        mainWindow.ShowEmailFileOpenFailures(failures, anyOpened);
                    });
                }
                mainWindow.ContentRendered += OnRendered;
            }
        }
        catch (Exception ex)
        {
            // Log the exception chain so the cause survives in quickmail.log. Logging is off by
            // default (EnableLogging), and a start that failed is exactly when the log is needed
            // and the user is about to be told to look in it (#1117): turn it on for this.
            LogService.Enabled = true;
            for (var cur = ex; cur != null; cur = cur.InnerException)
                LogService.Log("Startup", cur);
            throw;
        }
    }

    /// <summary>
    /// Opens each .eml file asked for, in its own message window (#939), or in a compose window for one
    /// marked X-Unsent: 1 (#1151).
    /// </summary>
    /// <param name="whenDone">
    /// Told whether any of them asked for a window, and which could not be opened and why; not called when
    /// there were none to open.
    /// </param>
    private static async void OpenRequestedEmailFiles(MainViewModel vm, IReadOnlyList<string> paths,
                                                      Action<bool, IReadOnlyList<EmailFileOpenFailure>> whenDone)
    {
        // async void: an event-style reaction on the UI thread. OpenEmailFileAsync reports a failure through
        // EmailFileOpenFailed, raised before it returns. Another request may be opening its own files
        // between this one's awaits, so only the failure of the file this request is opening is its own.
        if (paths.Count == 0) return;
        var anyOpened = false;
        var failures = new List<EmailFileOpenFailure>();
        string? current = null;
        void OnFailed(EmailFileOpenFailure f) { if (current is not null && f.FilePath == current) failures.Add(f); }
        vm.EmailFileOpenFailed += OnFailed;
        try
        {
            foreach (var path in paths)
            {
                current = path;
                try { anyOpened |= await vm.OpenEmailFileAsync(path); }
                catch (Exception ex) { LogService.Log("OpenRequestedEmailFiles", ex); }
            }
        }
        finally { vm.EmailFileOpenFailed -= OnFailed; }
        try { whenDone(anyOpened, failures); }
        catch (Exception ex) { LogService.Log("OpenRequestedEmailFiles", ex); }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        // Copied messages and attachments. Kept while the clipboard still offers them: Windows holds the
        // paths after QuickMail has gone, and pasting into Explorer afterwards would find nothing. The next
        // start tidies them (DeleteAbandoned), and any left because the clipboard could not be read.
        // Otherwise nothing can paste them, so they go now.
        _openedMessages?.Dispose();
        if (_clipboardStaging != null && ClipboardService.Default.TryGetMarker(out var marker) && marker == null)
            _clipboardStaging.DeleteMine();
        _changeNotifier?.Dispose(); // stops all watchers (IDLE + Graph poll) + severs the event chain
        _connectivity?.Dispose();   // stops listening to NetworkChange; after the notifiers, which feed it
        _graphNotifier?.Dispose();  // disposes the Graph poll CTS (StopWatchers already ran; idempotent)
        _outboxService?.Dispose();  // cancels an in-flight drain before the pools it sends through go away
        _imapBackend?.Dispose();    // closes connection pools (StopWatchers already ran, and is idempotent)
        _graphBackend?.Dispose();   // releases GraphClient/HttpClient; after the notifiers, which poll through its client
        _pop3Backend?.Dispose();    // releases the per-account session locks (POP3 holds no open connection)
        _graphSendMail?.Dispose();
        _googlePeopleClient?.Dispose();
        _googleCalendarClient?.Dispose();
        _calDavCalendarClient?.Dispose();
        _cardDavContactClient?.Dispose();
        _contactService?.Dispose();
        _recipientHistory?.Dispose();
        _templateService?.Dispose();
        _updateCheckService?.Dispose();
        _bugReportService?.Dispose();
        _themeService?.Dispose();   // unsubscribes SystemParameters/SystemEvents static events
        _notificationService?.Dispose(); // unhooks the toast-activation static event
        _soundService?.Dispose();   // ends the sound worker; after everything that could ask for a sound
        SoundGallery?.Dispose();
        _autoDiscoverService?.Dispose(); // releases the autoconfig HttpClient
        _truthProbe?.Dispose();     // cancels in-flight probes before releasing their token source
        ScreenshotCapture?.Dispose(); // flushes any in-flight PNG save (best effort, bounded)
        base.OnExit(e);
    }

    /// <summary>
    /// Parses repeated <c>--feature &lt;Name&gt;</c> (force-on) and <c>--no-feature &lt;Name&gt;</c>
    /// (force-off) CLI flags. CLI flags are the highest-precedence feature-gate source; for a given
    /// flag an explicit <c>--no-feature</c> wins over <c>--feature</c>.
    /// </summary>
    private static (List<string> Enable, List<string> Disable) ParseFeatureFlags(string[] args)
    {
        var enable = new List<string>();
        var disable = new List<string>();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--feature", StringComparison.OrdinalIgnoreCase))
                enable.Add(args[i + 1]);
            else if (args[i].Equals("--no-feature", StringComparison.OrdinalIgnoreCase))
                disable.Add(args[i + 1]);
        }
        return (enable, disable);
    }

    /// <summary>The value after a flag such as --soundGallery, or null if it isn't given.</summary>
    private static string? ParseArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    /// <summary>
    /// What --help shows. Each description is one string in Strings.resx, wrapped here to the column the
    /// option names leave, so a translation needs no line breaks of its own. The option names and the
    /// file name are typed as they are on the command line, in every language.
    /// </summary>
    internal static string UsageText()
    {
        (string Name, string Text)[] options =
        [
            ("--profileDir <path>", Strings.App_HelpProfileDir),
            ("--online", Strings.App_HelpOnline),
            ("--soundGallery <path>", Strings.App_HelpSoundGallery),
            ("--updateFeed <path>", Strings.App_HelpUpdateFeed),
            ("--pseudoLocale", Strings.App_HelpPseudoLocale),
            ("--startup", Strings.App_HelpStartup),
            ("--help", Strings.App_HelpHelp),
            ("/debug", Strings.App_HelpDebug),
        ];
        return Strings.App_HelpUsage + "\n\n" +
               HelpEntry("file.eml", Strings.App_HelpFile) + "\n\n" +
               Strings.App_HelpOptions + "\n" +
               string.Join("\n\n", options.Select(o => HelpEntry(o.Name, o.Text)));
    }

    private const int HelpTextColumn = 24, HelpLineWidth = 78;

    /// <summary>
    /// One entry of <see cref="UsageText"/>: the name indented by two, then the text from
    /// <see cref="HelpTextColumn"/>, its words wrapped to lines of at most <see cref="HelpLineWidth"/>
    /// characters. A word longer than a line has one to itself.
    /// </summary>
    internal static string HelpEntry(string name, string text)
    {
        var indent = new string(' ', HelpTextColumn);
        var head = "  " + name;
        var lines = new List<string>();
        string line;
        if (head.Length < HelpTextColumn)
            line = head.PadRight(HelpTextColumn);
        else
        {
            // A name too long for its column has a line of its own.
            lines.Add(head);
            line = indent;
        }
        var atStart = true;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!atStart && line.Length + 1 + word.Length > HelpLineWidth)
            {
                lines.Add(line);
                line = indent;
                atStart = true;
            }
            line += atStart ? word : " " + word;
            atStart = false;
        }
        lines.Add(line);
        return string.Join("\n", lines);
    }

    private static bool IsHelpRequest(string[] args)
    {
        var helpFlags = new[] { "--help", "-help", "-h", "/?" };
        foreach (var arg in args)
            foreach (var flag in helpFlags)
                if (arg.Equals(flag, StringComparison.OrdinalIgnoreCase))
                    return true;
        return false;
    }

    /// <summary>
    /// Parses --updateFeed from args: a local folder or URL holding Velopack packages,
    /// overriding the GitHub Releases source. Lets the full update cycle (check, download,
    /// apply on relaunch) be tested against local vpk pack output without publishing.
    /// </summary>
    private static string? ParseUpdateFeed(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--updateFeed", StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    /// <summary>
    /// Parses --profileDir from args, validates the path, and returns a ProfileContext.
    /// Returns null (and shows an error dialog) if the path is unusable.
    /// </summary>
    private static ProfileContext? ResolveProfile(string[] args)
    {
        var rawDir = ProfileContext.ParseProfileDir(args);
        if (rawDir is null)
            return ProfileContext.Default();

        // Before UiLanguage.Apply: the reason is worded through its gate, and shown at once.
        return UiLanguage.BeforeApply(() =>
        {
            var profile = ProfileContext.TryCreate(rawDir, out var error);
            if (profile is null)
                ShowProfileError(rawDir, error!);
            return profile;
        });
    }

    private static void ShowProfileError(string dir, string reason)
    {
        SafeModal.MessageBox(
            ProfileErrorText(dir, reason),
            Strings.App_ProfileDirCaption,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    /// <summary>The box a --profileDir that can't be used shows: the folder, why, and what to do.</summary>
    internal static string ProfileErrorText(string dir, string reason) =>
        Strings.App_ProfileDirCannotUse + "\n  " + dir + "\n\n" + reason + "\n\n" + Strings.App_ProfileDirCheck;

    /// <summary>
    /// The first line of the box for an error nothing else handled. It says the details are in the
    /// log only when the log was written: logging is off by default once the main window is up.
    /// </summary>
    internal static string UnexpectedErrorText(bool logged)
    {
        try { return logged ? Strings.App_UnexpectedErrorLogged : Strings.App_UnexpectedError; }
        catch   // the resources may be what failed
        {
            return logged ? "An unexpected error occurred. The details are in the log." : "An unexpected error occurred.";
        }
    }

    private static void OnDispatcherUnhandledException(
        object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        // Before the main window is up the user is sent to the log, so it has to be written
        // whatever the logging setting says (#1117).
        if (!_mainWindowShown) LogService.Enabled = true;
        for (var cur = e.Exception; cur != null; cur = cur.InnerException)
            LogService.Log("Dispatcher", cur);

        // ui-probe (#180): unattended — a modal error box would park the run on an
        // invisible dialog until the orchestrator's kill timeout and destroy the
        // diagnostic exit code. Log (done above) and exit distinctly instead.
        if ((Current as App)?.UiProbe != null)
        {
            e.Handled = true;
            Current!.Shutdown(3);
            return;
        }

        // #1117: the main window never appeared, so there is nothing to keep alive for. Staying
        // would leave a process with no window that holds this profile's single-instance lock:
        // every later start signals it and exits, and QuickMail cannot be opened again until the
        // PC is restarted. Say what happened and go.
        if (!_mainWindowShown)
        {
            // The innermost error: the outer one is usually XAML's "Provide value on … threw an
            // exception", which says nothing about what was missing.
            var cause = $"{e.Exception.GetBaseException().GetType().Name}: {e.Exception.GetBaseException().Message}";
            string text;
            try
            {
                // This can come before UiLanguage.Apply: worded through its gate.
                text = UiLanguage.BeforeApply(() =>
                    Strings.App_CouldNotStart + Environment.NewLine + Environment.NewLine + cause + Environment.NewLine + Environment.NewLine +
                    Strings.FailureReport_DetailsInFile + Environment.NewLine + LogService.LogFilePath);
            }
            catch
            {
                // The resources may be what failed to load. A box in English beats no box.
                text = "QuickMail could not start." + Environment.NewLine + Environment.NewLine + cause + Environment.NewLine + Environment.NewLine +
                       "The details are in this file:" + Environment.NewLine + LogService.LogFilePath;
            }
            try
            {
                SafeModal.MessageBox(
                    text,
                    "QuickMail",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch { /* MessageBox itself can fail in extreme cases: still exit. */ }
            e.Handled = true;
            Current?.Shutdown(1);
            return;
        }

        // Keep the process alive so the user isn't left staring at a vanished window.
        // The log captures the cause; the next user action will either succeed or
        // fault again, by which point we want it diagnosed rather than swallowed.
        var unexpected = UnexpectedErrorText(logged: LogService.Enabled || LogService.DebugMode);
        try
        {
            SafeModal.MessageBox(
                unexpected + $"\n\n{e.Exception.GetType().Name}: {e.Exception.Message}",
                "QuickMail",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch { /* MessageBox itself can fail in extreme cases — swallow. */ }

        e.Handled = true;
    }

    /// <summary>
    /// Logs which WebView2 Runtime is installed and, when there is none, tells the user what to
    /// install, offers Microsoft's download page, and shuts down (#1213). Returns false when
    /// QuickMail is shutting down. A check that fails for any other reason lets startup carry on:
    /// it does not show the runtime is missing, and blocking on it would lock people out wrongly.
    /// </summary>
    private bool WebView2RuntimeIsAvailable()
    {
        var status = _webView2Status = WebView2Runtime.Check();
        if (status.State != WebView2RuntimeState.Missing)
            return true;   // logged once the logging setting has been read

        // QuickMail is about to close without its window; this is when the log is wanted, so it is
        // written whatever the logging setting says, as for any failed start (#1117).
        LogService.Enabled = true;
        LogService.Log(status.LogLine);

        // ui-probe runs have no one to answer a box; the log line above is the report.
        if (UiProbe == null)
        {
            try
            {
                var answer = SafeModal.MessageBox(
                    UiLanguage.BeforeApply(() => WebView2Runtime.MissingMessage),
                    "QuickMail",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Error);
                if (answer == MessageBoxResult.Yes)
                    ExternalUriPolicy.TryOpenExternal(WebView2Runtime.DownloadUrl);
            }
            catch (Exception ex)
            {
                LogService.Log("WebView2 Runtime missing: the message could not be shown", ex);
            }
        }

        // 5: no other exit uses it. 2 is a ui-probe surface that failed and 4 a locked session
        // (UiProbeDriver); 64 bad ui-probe arguments; 3 an unhandled error in a ui-probe run; 1 an
        // unhandled error before the main window was shown.
        Shutdown(WebView2MissingExitCode);
        return false;
    }

    /// <summary>The exit code when QuickMail closes because the WebView2 Runtime is missing (#1213).</summary>
    internal const int WebView2MissingExitCode = 5;

    /// <summary>What the startup check for the WebView2 Runtime found; logged once logging is configured.</summary>
    private WebView2RuntimeStatus? _webView2Status;

    private static void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // Non-recoverable: the runtime is tearing down. Just log every frame we can.
        if (e.ExceptionObject is Exception ex)
            for (var cur = ex; cur != null; cur = cur.InnerException)
                LogService.Log("AppDomain", cur);
        else
            LogService.Log($"AppDomain: non-Exception unhandled object: {e.ExceptionObject}");
    }

    private static void CleanupStaleTempAttachments()
    {
        try
        {
            var tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "QuickMail");
            if (!System.IO.Directory.Exists(tempRoot)) return;

            var cutoff = DateTime.UtcNow.AddHours(-24);

            // Each attachment lives under a Guid subdir.  An external process might still
            // hold the file open from a previous session; let those failures slide.
            foreach (var dir in System.IO.Directory.EnumerateDirectories(tempRoot))
            {
                try
                {
                    // Folders that tidy themselves, by their own rules (#929, #939): the files QuickMail has
                    // on the clipboard, and .eml files waiting to be opened. A folder's own timestamp does
                    // not change when files deeper inside it do, so age would delete them from under use.
                    var name = System.IO.Path.GetFileName(dir);
                    if (name is "Clipboard" or "Open") continue;                    if (System.IO.Directory.GetLastWriteTimeUtc(dir) < cutoff)
                        System.IO.Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex)
                {
                    LogService.Debug($"Temp-cleanup: could not delete {dir}: {ex.Message}");
                }
            }

            // Sweep loose files at the root (older code wrote attachments directly there
            // without a Guid subfolder — clean those up too).
            foreach (var file in System.IO.Directory.EnumerateFiles(tempRoot))
            {
                try
                {
                    if (System.IO.File.GetLastWriteTimeUtc(file) < cutoff)
                        System.IO.File.Delete(file);
                }
                catch (Exception ex)
                {
                    LogService.Debug($"Temp-cleanup: could not delete {file}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Log("CleanupStaleTempAttachments", ex);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        for (var cur = e.Exception as Exception; cur != null; cur = cur.InnerException)
            LogService.Log("UnobservedTask", cur);

        // Mark as observed so the GC finaliser doesn't crash the process on .NET <4.5
        // semantics or on a future hardening change.
        e.SetObserved();
    }
}
