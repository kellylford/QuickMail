using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IMailService _imap;
    private readonly IChangeNotifier? _changeNotifier;

    // Verifies, independently of the app's own connection state, whether an account shown as
    // disconnected really is. Optional so tests and the stub-service constructors are unaffected.
    private readonly ConnectionTruthProbe? _truthProbe;
    private readonly IScreenshotCaptureService? _screenshotCapture;
    private readonly IAccountService _accountService;
    private readonly ICredentialService _credentials;
    private readonly ILocalStoreService _localStore;
    private readonly IOAuthService _oauthService;
    private readonly ISyncService _syncService;
    private readonly IContactSyncService? _contactSync;
    private readonly IConfigService _configService;
    private readonly IViewService _viewService;
    /// <summary>Per-folder presentation memory (#520). Null in tests that do not exercise it.</summary>
    private readonly IFolderViewStateService? _folderViewState;
    private readonly ICommandRegistry _commandRegistry;
    private readonly IRuleService _ruleService;
    private readonly ISendMailService _smtp;
    private readonly IFlagService? _flagService;
    // Null in tests that construct the VM without it; every use site treats a null service as
    // "nothing is watched", mirroring how _flagService degrades in ResolveFlagNamesAsync.
    private readonly IWatchService? _watchService;
    private readonly ICalendarService? _calendarService;
    private readonly IGraphCalendarSyncService? _graphCalendarSync;

    // Distinct per-account server calendars (from the local store), cached on the UI thread so the
    // synchronous BuildFolderTree can add a grandchild node per calendar. Refreshed after each
    // calendar sync and on initial load.
    private IReadOnlyList<CalendarSourceInfo> _calendarSources = [];
    private readonly IUpdateCheckService? _updateCheckService;
    // Windows toast notifications for new mail. Null in tests and when the OS/platform is
    // unsupported. Calling into it is an OS side-effect a service owns, not a View-layer type,
    // so it does not violate the no-UI-types-in-ViewModels rule.
    private readonly INotificationService? _notifications;
    // New-mail notification state (UI-thread-owned): threshold excludes the startup backlog;
    // the key set de-dupes across repeated IDLE fires within the session.
    private readonly DateTimeOffset _notifyThresholdUtc = DateTimeOffset.UtcNow;
    private readonly HashSet<string> _notifiedMessageKeys = new();
    private readonly HashSet<string> _soundedMessageKeys = new();   // See MaybePlayMailSounds.
    private readonly ISoundService? _sounds;

    /// <summary>For the windows that play or preview sounds; null where sound isn't available.</summary>
    internal ISoundService? Sounds => _sounds;

    // A single evaluation yielding more genuinely-new messages than this is a catch-up backlog
    // (mail that piled up while the machine slept or the connection was down), not real-time
    // arrivals — so it does not raise a toast. See MaybeNotifyNewMail.
    private const int MaxNotifyBatchSize = 5;
    // Exposes hex strings only, so consuming it here does not violate the
    // no-UI-types-in-ViewModels rule. Null in tests that don't exercise theming.
    private readonly IThemeService? _themeService;
    // UI-thread marshaller — ViewModels must not touch Dispatcher directly (CLAUDE.md MVVM rules).
    private readonly IUiDispatcher _ui;

    // Separate CTS per operation type so they can't cancel each other accidentally
    private CancellationTokenSource? _connectCts;
    private CancellationTokenSource? _folderCts;
    private CancellationTokenSource? _messageLoadCts;
    private CancellationTokenSource? _flagActionCts;

    // Message actions (delete/move) each get their own token linked to this shutdown source instead
    // of sharing one replaceable CTS. Sharing meant a second Delete/Move cancelled the previous one's
    // in-flight IMAP work mid-operation (issue #311: a rapid series of deletes aborted each other,
    // surfacing as "Delete may not have completed"). Cancelled only at shutdown, in Dispose.
    private readonly CancellationTokenSource _messageActionShutdownCts = new();
    private CancellationTokenSource? _prefetchCts;

    private const int PrefetchRadiusAroundOpen = 5;
    private const int PrefetchTopOnFolderLoad  = 10;
    private CancellationTokenSource? _bgSyncCts;

    // Debounced calendar harvest: re-harvests events 2s after the last FolderSynced
    // event so we don't harvest on every folder during a multi-folder sync.
    private System.Threading.Timer? _calendarHarvestTimer;

    // Periodic Graph calendar pull (read-down v1): first pass right after the startup mail sync,
    // then every 15 minutes. Callback marshals to the UI thread via _ui.Post (like the harvest
    // timer above). Disposed in Dispose; in-flight HTTP is cancelled via _graphCalSyncCts.
    private System.Threading.Timer? _graphCalendarSyncTimer;
    private CancellationTokenSource? _graphCalSyncCts;
    private bool _graphCalendarSyncRunning; // UI-thread-owned re-entrancy guard (timer vs. F5)
    private static readonly TimeSpan GraphCalendarSyncInterval = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long after a pull opening the calendar will not start another one. Opening the calendar
    /// is a deliberate action a user can repeat freely — out to the mail list and back — and each
    /// one would otherwise be a fresh round of Graph and Google requests.
    /// </summary>
    private static readonly TimeSpan CalendarOpenSyncThrottle = TimeSpan.FromSeconds(30);
    private DateTime _lastCalendarPullUtc = DateTime.MinValue;

    /// <summary>What a finished calendar pull should do to the list the user is looking at.</summary>
    private enum CalendarSyncFollowUp
    {
        /// <summary>Reload and announce the count — the background timer's pass.</summary>
        RefreshAndAnnounce,

        /// <summary>Nothing: the caller reloads and announces for itself (the F5 path).</summary>
        CallerHandlesIt,

        /// <summary>
        /// Reload, and speak only if the reload actually changed the list — the open-the-calendar
        /// pass.
        ///
        /// <para>
        /// Opening the calendar has just announced the view and how many events it holds, so
        /// repeating that number a moment later is chatter. Staying silent unconditionally is not
        /// right either: when the pull does bring something down, the count the user was just given
        /// is now wrong and the list has grown underneath them, which is not something the platform
        /// reports. So: nothing at all in the common case where the server had nothing new, and one
        /// Status announcement when there is something to say.
        /// </para>
        /// </summary>
        RefreshAndAnnounceIfChanged,
    }

    /// <summary>
    /// Cancels and disposes the old CTS, creates a new one, and outputs its token.
    /// Thread-safe: the slot is atomically replaced via Interlocked.Exchange.
    /// </summary>
    private static void ReplaceCts(ref CancellationTokenSource? slot, out CancellationToken token)
    {
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref slot, cts);
        try { previous?.Cancel(); previous?.Dispose(); } catch { /* best effort */ }
        token = cts.Token;
    }

    /// <summary>
    /// Called by MainWindow.OnClosed (app shutdown). Cancels all in-flight operations so
    /// background work (sync, prefetch, message loads) unwinds via OperationCanceledException
    /// instead of being killed with the process, then releases the CTS handles and timer.
    /// </summary>
    private void OnScreenshotCaptureEnabledChanged(object? sender, EventArgs e) =>
        OnPropertyChanged(nameof(WindowTitle));

    public void Dispose()
    {
        if (_screenshotCapture != null)
            _screenshotCapture.EnabledChanged -= OnScreenshotCaptureEnabledChanged;
        if (CalendarVm != null)
            CalendarVm.PropertyChanged -= OnCalendarVmPropertyChanged;
        if (_outbox != null)
        {
            _outbox.Changed        -= OnOutboxChanged;
            _outbox.FlushCompleted -= OnOutboxFlushCompleted;
        }
        UnsubscribeConnectivity();
        DrainCts(ref _offlineRetryCts);
        _syncService.OfflineBodyPassCompleted -= OnOfflineBodyPassCompleted;
        _syncService.OfflineBodyProgressChanged -= OnOfflineBodyProgress;
        _syncService.SenderEmailBackfillProgressChanged -= OnSenderEmailBackfillProgress;
        _syncService.SenderEmailBackfillEnded -= OnSenderEmailBackfillEnded;
        _syncService.AttachmentFlagsFound -= OnAttachmentFlagsFound;
        DrainCts(ref _offlineBodyStatusCts);
        if (_rowLayoutService != null && _onRowLayoutsChanged != null)
        {
            _rowLayoutService.LayoutsChanged -= _onRowLayoutsChanged;
            _onRowLayoutsChanged = null;
        }
        DrainCts(ref _connectCts);
        DrainCts(ref _folderCts);
        DrainCts(ref _messageLoadCts);
        DrainCts(ref _searchIndexCts);
        try { _messageActionShutdownCts.Cancel(); _messageActionShutdownCts.Dispose(); } catch { /* best effort at shutdown */ }
        DrainCts(ref _flagActionCts);
        DrainCts(ref _prefetchCts);
        DrainCts(ref _bgSyncCts);
        foreach (var cts in _folderCountCts.Values)
        {
            try { cts.Cancel(); cts.Dispose(); } catch { /* best effort at shutdown */ }
        }
        _folderCountCts.Clear();
        _calendarHarvestTimer?.Dispose();
        _calendarHarvestTimer = null;
        _graphCalendarSyncTimer?.Dispose();
        _graphCalendarSyncTimer = null;
        DrainCts(ref _graphCalSyncCts);
        DrainCts(ref _soundUpdateCheckCts);
        _reminderTimer?.Dispose();
        _reminderTimer = null;
        GC.SuppressFinalize(this);
    }

    private static void DrainCts(ref CancellationTokenSource? slot)
    {
        var cts = Interlocked.Exchange(ref slot, null);
        // Cancel before Dispose so in-flight tasks get OperationCanceledException
        // rather than ObjectDisposedException.
        try { cts?.Cancel(); cts?.Dispose(); } catch { /* best effort at shutdown */ }
    }

    // How many days of mail to sync (0 = all); set via the Sync Range menu
    private int _syncDays = 30;

    // When true, FolderSynced events are ignored so that the initial startup sync
    // can run silently and update the UI once at the end instead of N times.
    private bool _suppressFolderSyncUpdates;

    // When true, OnActiveFilterChanged and OnSearchTextChanged skip ApplyFiltersAndSearch.
    // Set during SelectFolderAsync's property-reset block to prevent showing the previous
    // folder's messages through the new filter while the new folder's IMAP fetch is pending.
    private bool _suppressFilterRebuild;

    // Version stamps; latest wins, stale results discarded
    private int _folderLoadVersion;
    private int _conversationRebuildVersion;
    private int _senderGroupRebuildVersion;
    private int _toGroupRebuildVersion;

    // Version stamp for message body loads; latest selection wins.
    private int _messageLoadVersion;

    private bool _announceFlagStatus;

    // Spoken field layouts for list rows. Optional so the stub-service test constructors and
    // --probe runs are unaffected; a null service means "shipped defaults".
    private readonly IRowLayoutService? _rowLayoutService;
    private EventHandler? _onRowLayoutsChanged;

    private string? _activeFlagFilterId;
    private EventHandler? _onFlagDefinitionsChanged;
    private bool _flagRefreshDeferred;
    private bool _flagRefreshPending;
    private Action<Guid, bool>? _onReachabilityChanged;

    // Folder lists per account. Since #516 this is ALSO seeded from the local store at startup, so
    // presence here no longer implies the account connected — see _connectedAccountIds below.
    private readonly Dictionary<Guid, List<MailFolderModel>> _cachedFolders = new();
    public IReadOnlyDictionary<Guid, List<MailFolderModel>> CachedFolders => _cachedFolders;

    /// <summary>
    /// An account's folders as the folder tree has them, or null when they aren't loaded. What a
    /// folder known only by its path and stored name (a saved view's, the startup folder) is looked
    /// up in, so it is shown by the same name as in the tree (<see cref="FolderPaths.Shown(string?, string, IReadOnlyList{MailFolderModel}?)"/>).
    /// </summary>
    public IReadOnlyList<MailFolderModel>? FoldersOf(Guid accountId) =>
        _cachedFolders.TryGetValue(accountId, out var folders) ? folders : null;

    /// <summary><see cref="FoldersOf(Guid)"/> for an account id as config.ini stores it.</summary>
    public IReadOnlyList<MailFolderModel>? FoldersOf(string? accountId) =>
        Guid.TryParse(accountId, out var id) ? FoldersOf(id) : null;

    /// <summary>
    /// Accounts that have actually connected this session. Before #516, <c>_cachedFolders.Count</c>
    /// carried this meaning — an account appeared there only after <c>GetFoldersAsync</c> succeeded.
    /// Now the dictionary is pre-filled from SQLite at launch so the startup folder can be resolved
    /// and the tree drawn offline, which would make that count report "connected" for accounts that
    /// never came up. Anything asking "did we connect?" must use this set, not the dictionary.
    /// </summary>
    private readonly HashSet<Guid> _connectedAccountIds = [];

    /// <summary>
    /// Set when <see cref="InitialLoadAsync"/> had a startup folder configured but no persisted
    /// folder list to resolve it against — the first launch after upgrading (the migration has just
    /// written one), a fresh <c>--profileDir</c>, or a rebuilt <c>mail.db</c>. Consumed once by
    /// <see cref="StartBackgroundSyncAsync"/> after the connect pass, so the user's choice is
    /// honoured in that same session rather than only from the next launch.
    /// </summary>
    private bool _startupFolderNeedsRetry;

    /// <summary>
    /// Records an account's folder list and persists it so the next launch can
    /// resolve the startup folder and draw the tree before any network call (#516). Every write to
    /// <see cref="_cachedFolders"/> that comes from a live server fetch goes through here.
    /// The save is fire-and-forget: a failed cache write must never break the folder list in hand.
    /// <para>The list is MERGED into the models already cached for the account, never swapped in:
    /// the folder tree, <see cref="Folders"/>, <see cref="SelectedFolder"/> and the favorites hold
    /// those objects, and <see cref="ApplyFolderCounts"/> updates counts on whatever the cache holds.
    /// Swapping in a new list without rebuilding the tree cut the two apart, and every later count
    /// refresh then changed models nothing showed. That was the fourth stale-count bug in the tree
    /// (#227, #491, #794, then folder counts frozen after Send and Receive or Refresh), each fixed at
    /// one writer; merging here fixes it for every writer. Counts that changed reach the tree's nodes
    /// here too, so a caller rebuilds only when this returns true.</para>
    /// </summary>
    /// <returns>True when the tree's shape changed — a folder added, removed or reordered, or one
    /// renamed, moved or re-kinded under the same name — so the caller has to rebuild (or defer a
    /// rebuild of) the tree. False when only counts and other data changed.</returns>
    private bool SetCachedFolders(Guid accountId, List<MailFolderModel> folders)
    {
        _cachedFolders.TryGetValue(accountId, out var live);
        var (merged, structural) = MergeFolderList(live, folders);
        folders = merged;
        _cachedFolders[accountId] = folders;
        _searchFolderNames = null;   // folder: looks names up here (#717); a new list may rename or add some
        // Whether the account is connected is not decided here (#1137): a list from the local store
        // (POP3) proves nothing about the server. Callers report what their result says through
        // ApplyConnectResult / ApplyFolderListing (MainViewModel.AccountConnection.cs).

        // The merge changed counts on models the tree already shows; tell their nodes. A rebuild
        // would not: it compares each node's words before and after, and the counts on the shared
        // model have already moved.
        RefreshFolderCountDisplays(accountId);

        PersistCachedFolders(accountId, folders);
        return structural;
    }

    private void PersistCachedFolders(Guid accountId, List<MailFolderModel> folders)
    {

        // Never let an empty result overwrite a good cache. SaveFoldersAsync is replace-all, so
        // persisting [] erases the account's folders — and an empty list is reachable from a
        // SUCCESSFUL call: ProbeOfflineMailService returns one by design, and a server can answer a
        // LIST with nothing during a partial outage. The in-memory cache still takes the empty value
        // (this session genuinely has no folders for that account), but the last good copy on disk
        // survives to be restored at the next launch. A real "this account has no folders at all" is
        // indistinguishable here and not worth the cost of getting the common case wrong.
        if (folders.Count == 0)
        {
            LogService.Debug($"SetCachedFolders: {accountId} returned no folders — keeping the stored list.");
            return;
        }

        // After a settings import, the first real folder list is what imported references are matched against (#507).
        HealImportedFolderReferences(accountId, folders);

        // --online never initializes the local store, and the connection string is ReadWriteCreate,
        // so writing here would create an empty mail.db in the profile and then throw "no such
        // table: Folder" on every account. Every other store write in this class is guarded the
        // same way.
        if (OnlineMode) return;

        _localStore.SaveFoldersAsync(accountId, folders).LogFaults("persist folder list");
    }

    /// <summary>
    /// Merges a fresh folder listing into the cached models for one account. Each fresh folder that
    /// matches a cached one by (AccountId, FullName) has its data copied onto the cached object, which
    /// takes its place; the rest are added as they are, cached folders the listing no longer has are
    /// dropped, and the result is in the listing's order.
    /// </summary>
    /// <returns>The merged list, and whether the change is one the tree has to be rebuilt for: the set
    /// or order of folders changed, or a folder's DisplayName, ParentId or Kind did (a rename or move
    /// that keeps its id, as Microsoft 365 and POP3 folders do). Counts, totals and the rest are not.</returns>
    internal static (List<MailFolderModel> Merged, bool Structural) MergeFolderList(
        List<MailFolderModel>? live, List<MailFolderModel> fresh)
    {
        if (live is null)
        {
            FolderPaths.DecideSpecialNames(fresh);
            return (fresh, true);
        }

        var shownBefore = new Dictionary<MailFolderModel, string>(ReferenceEqualityComparer.Instance);
        foreach (var l in live) shownBefore.TryAdd(l, l.ShownName);

        var byKey = new Dictionary<(Guid, string), MailFolderModel>();
        foreach (var l in live) byKey.TryAdd((l.AccountId, l.FullName), l);

        var structural = live.Count != fresh.Count;
        var used = new HashSet<MailFolderModel>(ReferenceEqualityComparer.Instance);
        var merged = new List<MailFolderModel>(fresh.Count);
        for (var i = 0; i < fresh.Count; i++)
        {
            var f = fresh[i];
            if (byKey.TryGetValue((f.AccountId, f.FullName), out var l) && used.Add(l))
            {
                if (!ReferenceEquals(l, f))
                {
                    if (!string.Equals(l.DisplayName, f.DisplayName, StringComparison.Ordinal)
                        || !string.Equals(l.ParentId, f.ParentId, StringComparison.Ordinal)
                        || l.Kind != f.Kind)
                        structural = true;
                    l.IsHeader           = f.IsHeader;
                    l.DisplayName        = f.DisplayName;
                    l.ParentId           = f.ParentId;
                    l.HierarchySeparator = f.HierarchySeparator;
                    l.UnreadCount        = f.UnreadCount;
                    l.MessageCount       = f.MessageCount;
                    l.ExcludeFromAllMail = f.ExcludeFromAllMail;
                    l.Kind               = f.Kind;
                    l.IsOwnStandard      = f.IsOwnStandard;
                }
                merged.Add(l);
            }
            else
            {
                merged.Add(f);
                structural = true;
            }
            // Same folders in another order: the tree is built in list order.
            if (!structural && !ReferenceEquals(merged[i], live[i])) structural = true;
        }

        // A folder whose shown name changed is a rename to the tree, whose labels are set when it is
        // built: a special folder becomes the account's own or stops being (IsOwnStandard), or comes
        // to share its word with another folder (FolderPaths.DecideSpecialNames).
        FolderPaths.DecideSpecialNames(merged);
        if (!structural)
            foreach (var m in merged)
                if (shownBefore.TryGetValue(m, out var before) && !string.Equals(before, m.ShownName, StringComparison.Ordinal))
                {
                    structural = true;
                    break;
                }
        return (merged, structural);
    }

    // Debounced folder-unread-count refresh (issue #227). Folder counts are server-authoritative
    // (IMAP STATUS), which matters for Gmail where marking one message read propagates \Seen across
    // every label/folder it belongs to. One pending refresh per account; a burst of mark-reads
    // coalesces into a single STATUS sweep after a short quiet period.
    private readonly Dictionary<Guid, CancellationTokenSource> _folderCountCts = new();
    private static readonly TimeSpan FolderCountRefreshDelay = TimeSpan.FromSeconds(1);
    // Minimum spacing between STATUS sweeps for one account, so steady reading (each open marks a
    // message read → one refresh request) doesn't fire a full folder STATUS sweep per message (#227).
    private static readonly TimeSpan FolderCountMinInterval = TimeSpan.FromSeconds(6);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastFolderCountSweep = new();

    // ── Virtual folder sentinels ─────────────────────────────────────────────────
    // IMPORTANT: use \u0000 (Unicode escape, always exactly 4 hex digits) rather than
    // \x00 in embedded string literals.  C#'s \x escape greedily consumes up to 4 hex
    // digits, so "\x00AllMail" parses as \x00A (0x0A = LF) + "llMail", not NUL + "AllMail".
    // A-F are valid hex digits, and every virtual-folder name starts with "All…" or
    // "Account…", both beginning with A.
    //
    // These are singletons compared by reference (SelectedFolder == AllMailFolder), so they stay
    // static readonly objects. Their DisplayName is read from Strings once, when the type loads,
    // in the UI language then in force: nothing may touch MainViewModel before UiLanguage.Apply
    // runs in App.OnStartup, or these names would stay in the language Windows started with.

    /// <summary>Child under the All Mail group: all non-excluded folders across all accounts.</summary>
    public static readonly MailFolderModel AllMailFolder = new()
    {
        FullName    = "\u0000AllMail",
        DisplayName = Strings.MainVm_AllMail
    };
    public static readonly MailFolderModel AllInboxesFolder = new()
    {
        FullName    = "\u0000AllInboxes",
        DisplayName = Strings.MainVm_AllInboxes
    };
    public static readonly MailFolderModel AllDraftsFolder = new()
    {
        FullName    = "\u0000AllDrafts",
        DisplayName = Strings.MainVm_AllDrafts
    };
    public static readonly MailFolderModel AllSentFolder = new()
    {
        FullName    = "\u0000AllSent",
        DisplayName = Strings.MainVm_AllSent
    };
    public static readonly MailFolderModel AllTrashFolder = new()
    {
        FullName    = "\u0000AllTrash",
        DisplayName = Strings.MainVm_AllTrash
    };

    /// <summary>
    /// Every account's Archive destination merged into one list (issue #452). Unlike the other
    /// kind-scoped aggregates this resolves through <see cref="ResolveArchiveFolder"/>, so it lists
    /// exactly the folders <c>Move to Archive</c> writes to — including a per-account override that
    /// points at a folder the server does not flag as Archive.
    /// </summary>
    public static readonly MailFolderModel AllArchiveFolder = new()
    {
        FullName    = "\u0000AllArchive",
        DisplayName = Strings.MainVm_AllArchive
    };
    public static readonly MailFolderModel AllFlaggedFolder = new()
    {
        FullName    = "\u0000AllFlagged",
        DisplayName = Strings.MainVm_AllFlagged
    };

    /// <summary>
    /// Every message belonging to a conversation the user chose to watch (Ctrl+Shift+W), across all
    /// accounts and folders. Membership is a predicate over <see cref="IWatchService"/> rather than
    /// per-message state, so a reply that has not arrived yet is already a member — that is what
    /// makes a watch a subscription rather than a second kind of flag.
    /// </summary>
    public static readonly MailFolderModel AllWatchedFolder = new()
    {
        FullName    = "\u0000AllWatched",
        DisplayName = Strings.MainVm_WatchedConversations
    };

    /// <summary>Virtual folder sentinel that opens the calendar event list.</summary>
    public static readonly MailFolderModel CalendarFolder = new()
    {
        FullName    = "\u0000Calendar",
        DisplayName = Strings.MainVm_Calendar
    };

    // Per-source calendar children under the Calendar node: "\u0000Calendar:{guid}" for one
    // account, "local" for locally-authored appointments, "all" for the merged view, and
    // "{guid}|{escapedCalId}" for a single specific calendar of that account.
    internal const string CalendarSourcePrefix = "\u0000Calendar:";

    /// <summary>True for the Calendar node or any of its per-source children.</summary>
    internal static bool IsCalendarFolderName(string? fullName) =>
        fullName != null
        && (string.Equals(fullName, CalendarFolder.FullName, StringComparison.Ordinal)
            || fullName.StartsWith(CalendarSourcePrefix, StringComparison.Ordinal));

    /// <summary>
    /// Maps a calendar folder name to the source filter it selects. Returns null only for a name that
    /// is not a per-source child (e.g. the bare Calendar node); the "all" child returns a filter that
    /// matches every source. See <see cref="CalendarSourcePrefix"/> for the tail encoding.
    /// </summary>
    internal static CalendarFilter? CalendarFilterFor(string fullName)
    {
        if (!fullName.StartsWith(CalendarSourcePrefix, StringComparison.Ordinal)) return null;
        var tail = fullName[CalendarSourcePrefix.Length..];
        if (tail == "all")   return new CalendarFilter(null, null);
        if (tail == "local") return new CalendarFilter(Guid.Empty, null);

        // "{guid}|{escapedCalId}" selects one specific calendar; "{guid}" selects all of that
        // account's calendars.
        var sep = tail.IndexOf('|');
        if (sep >= 0)
        {
            var calId = Uri.UnescapeDataString(tail[(sep + 1)..]);
            return Guid.TryParse(tail[..sep], out var gid) ? new CalendarFilter(gid, calId) : null;
        }
        return Guid.TryParse(tail, out var id) ? new CalendarFilter(id, null) : null;
    }

    /// <summary>
    /// Which calendar source(s) the calendar list shows. <see cref="Account"/> null = every source
    /// merged; <see cref="Guid.Empty"/> = locally-authored appointments only; otherwise that
    /// account's rows. <see cref="CalendarId"/> null = all of that account's calendars; otherwise the
    /// single tagged calendar.
    /// </summary>
    public sealed record CalendarFilter(Guid? Account, string? CalendarId);

    // ── Default calendar for new appointments (issue #497) ────────────────────────
    //
    // Stored as the calendar tree node's tail encoding ("local", "{guid}", "{guid}|{escapedCalId}")
    // rather than as a pair of fields, so the one string the user picked in the tree round-trips
    // through CalendarFilterFor with no second parser to keep in step. Empty = no preference.
    private string _defaultCalendarSource = string.Empty;

    /// <summary>The chosen default calendar as a filter, or null when the user has set no default.</summary>
    private CalendarFilter? DefaultCalendarFilter =>
        string.IsNullOrEmpty(_defaultCalendarSource)
            ? null
            : CalendarFilterFor(CalendarSourcePrefix + _defaultCalendarSource);

    /// <summary>
    /// Makes <paramref name="node"/> the calendar new appointments are created on, and returns the
    /// sentence the View reports. Refuses the nodes that are not one calendar: the bare Calendar
    /// node, which selects nothing, and All Calendars, which selects every source at once and so
    /// names no single place to save to.
    /// </summary>
    public string SetDefaultCalendar(FolderTreeNode? node)
    {
        if (node?.Folder is not { } folder || !IsCalendarFolderName(folder.FullName))
            return Strings.MainVm_SelectCalendarFirst;

        var tail = folder.FullName.StartsWith(CalendarSourcePrefix, StringComparison.Ordinal)
            ? folder.FullName[CalendarSourcePrefix.Length..]
            : string.Empty;
        if (tail.Length == 0 || tail == "all")
            return StringsHelper.Format(Strings.MainVm_NotASingleCalendar, node.Label);

        _defaultCalendarSource = tail;
        PersistDefaultCalendar();
        return StringsHelper.Format(Strings.MainVm_DefaultCalendarSet, node.Label);
    }

    /// <summary>
    /// Drops the default calendar, so the appointment editor opens on the local calendar again.
    /// Returns the sentence the View reports.
    /// </summary>
    public string ClearDefaultCalendar()
    {
        if (string.IsNullOrEmpty(_defaultCalendarSource))
            return Strings.MainVm_NoDefaultCalendar;
        _defaultCalendarSource = string.Empty;
        PersistDefaultCalendar();
        return Strings.MainVm_DefaultCalendarCleared;
    }

    /// <summary>
    /// Makes the given folder-tree node the startup folder (#516). Returns the sentence the View
    /// reports — status bar plus a Result announcement, the pairing every folder context-menu
    /// outcome uses.
    ///
    /// <para>Unlike the move/copy guard this accepts a top-level virtual aggregate: "open me in All
    /// Inboxes" is the single most-requested form of this setting. What it must still reject is
    /// anything that is not a place mail lives — account headers, calendar nodes, and the
    /// per-account All Mail sentinels — and it says why rather than doing nothing, because a menu
    /// item that silently no-ops is the dead end #250 was about.</para>
    /// </summary>
    public string SetStartupFolder(FolderTreeNode? node)
    {
        if (node is null || node.IsHeader || node.Folder is not { } folder)
            return Strings.MainVm_SelectFolderFirst;

        if (IsCalendarFolderName(folder.FullName))
            return StringsHelper.Format(Strings.MainVm_StartupIsCalendar, node.Label);

        var isVirtual = AllVirtualFolders.Any(v =>
            string.Equals(v.FullName, folder.FullName, StringComparison.Ordinal));

        if (!isVirtual &&
            (folder.AccountId == Guid.Empty || folder.FullName.Length == 0 || folder.FullName[0] == '\0'))
            return StringsHelper.Format(Strings.MainVm_StartupIsView, node.Label);

        var cfg = _configService.Load();
        if (isVirtual)
        {
            // Stored without the NUL sentinel prefix — an INI file cannot carry one.
            cfg.StartupFolder        = folder.FullName[1..];
            cfg.StartupFolderAccount = string.Empty;
        }
        else
        {
            cfg.StartupFolder        = folder.FullName;
            cfg.StartupFolderAccount = folder.AccountId.ToString();
        }
        // A virtual folder is worded when shown (StartupFolderMigration.ShownLabel), so its name is
        // never stored in the language of the run that chose it.
        cfg.StartupFolderLabel = isVirtual ? string.Empty : folder.DisplayName;
        _configService.Save(cfg);

        return StringsHelper.Format(Strings.MainVm_StartupFolderSet, folder.ShownName);
    }

    /// <summary>
    /// Drops the startup folder, so QuickMail opens in All Mail again. Returns the sentence the
    /// View reports.
    /// </summary>
    public string ClearStartupFolder()
    {
        var cfg = _configService.Load();
        if (string.IsNullOrEmpty(cfg.StartupFolder))
            return Strings.MainVm_NoStartupFolder;

        var previous = StartupFolderMigration.ShownLabel(cfg.StartupFolder, cfg.StartupFolderAccount, cfg.StartupFolderLabel,
                                                         FoldersOf(cfg.StartupFolderAccount));
        cfg.StartupFolder        = string.Empty;
        cfg.StartupFolderAccount = string.Empty;
        cfg.StartupFolderLabel   = string.Empty;
        _configService.Save(cfg);

        return StringsHelper.Format(Strings.MainVm_StartupFolderCleared, previous);
    }

    /// <summary>
    /// Goes back to the startup folder — the "Go to Inbox" of a client whose inbox is whatever the
    /// user chose to open in, All Mail by default. Reads the setting afresh, so a startup folder
    /// changed mid-session is the one it goes to. A folder that no longer resolves lands in All
    /// Mail and says why, as startup does. Returns false when nothing was selected (the account's
    /// folder list has not loaded yet), so the View knows not to move focus.
    /// </summary>
    public async Task<bool> GoToStartupFolderAsync()
    {
        var cfg = _configService.Load();
        var view = StartupView(cfg);
        string? fallbackReason = null;
        var folder = view == null ? ResolveStartupFolder(cfg, out fallbackReason) : null;

        if (fallbackReason != null && string.IsNullOrWhiteSpace(cfg.StartupFolderAccount))
        {
            // A virtual aggregate needs no folder list: before the tree is built (or in --online
            // mode before connect) the sentinel singleton is the folder.
            var sentinel = "\x00" + cfg.StartupFolder;
            if (AllVirtualFolders.FirstOrDefault(f =>
                    string.Equals(f.FullName, sentinel, StringComparison.Ordinal)) is { } aggregate)
            {
                folder = aggregate;
                fallbackReason = null;
            }
        }
        else if (fallbackReason != null &&
                 Guid.TryParse(cfg.StartupFolderAccount, out var accountId) &&
                 Accounts.Any(a => a.Id == accountId) &&
                 !_cachedFolders.ContainsKey(accountId))
        {
            // The account is there but its folders are not known yet; that is not the folder being gone.
            SetStatusAndAnnounce(Strings.MainVm_FoldersStillLoading);
            return false;
        }

        // In Tab mode a message tab may be in front; going home means the list tab.
        ActivateMessageListTab();
        _messagesShownFor = null;   // going somewhere; see SelectFolderAsync

        if (view != null)
        {
            await ApplyViewAsync(view);
            return true;
        }

        folder ??= AllMailFolder;
        // The tree holds its own instances; select the one it shows so the tree follows.
        var target = Folders.FirstOrDefault(f =>
                         !f.IsHeader &&
                         f.AccountId == folder.AccountId &&
                         string.Equals(f.FullName, folder.FullName, StringComparison.Ordinal))
                     ?? folder;
        await SelectFolderAsync(target);

        if (fallbackReason != null)
        {
            // After the fetch, which writes its own count to the status bar.
            SetStatus(fallbackReason, AnnouncementCategory.Result);
            LogService.Log($"GoToStartupFolder: {fallbackReason}");
        }
        return true;
    }

    // ── Folder tree expansion (#590) ─────────────────────────────────────────
    // Expanding and collapsing was arrow-keys-only: there was no way to fold a whole account away,
    // and no way to reach either action from a menu, the context menu, or the Command Palette.
    //
    // Both operate on the branch, not one level. Right and Left arrow already do one level, so a
    // command that did the same would be a duplicate; what neither arrow can do is fold a folder
    // with nested subfolders back to a single line, or open one all the way down.

    /// <summary>
    /// Expands or collapses <paramref name="node"/> and every node beneath it.
    /// </summary>
    public static void SetFolderBranchExpanded(FolderTreeNode? node, bool expanded)
    {
        if (node == null) return;
        foreach (var n in FlattenAllNodes([node]))
            n.IsExpanded = expanded;
    }

    /// <summary>
    /// Expands or collapses every node in the folder tree, account headers included — collapsing
    /// all is how a many-account tree gets back to a list of accounts.
    /// </summary>
    public void SetAllFoldersExpanded(bool expanded)
    {
        if (FolderTree == null) return;
        foreach (var n in FlattenAllNodes(FolderTree))
            n.IsExpanded = expanded;
    }

    /// <summary>Whether the folder tree holds a node whose expansion state could be changed.</summary>
    public bool HasExpandableFolders =>
        FolderTree != null && FlattenAllNodes(FolderTree).Any(n => n.Children.Count > 0);

    private void PersistDefaultCalendar()
    {
        var cfg = _configService.Load();
        cfg.DefaultCalendarSource = _defaultCalendarSource;
        _configService.Save(cfg);
        if (CalendarVm != null) CalendarVm.DefaultCalendar = DefaultCalendarFilter;
        // The marker moves between existing node objects rather than rebuilding the tree, which
        // would replace every node and throw keyboard focus out of the item the user just acted on.
        MarkDefaultCalendarNodes();
    }

    /// <summary>Puts the "(default)" marker on the one calendar node that matches the setting.</summary>
    private void MarkDefaultCalendarNodes()
    {
        if (FolderTree == null) return;
        foreach (var n in FlattenAllNodes(FolderTree))
            if (n.IsCalendarNode && n.Folder is { } f)
                n.IsDefaultCalendar = _defaultCalendarSource.Length > 0
                    && string.Equals(f.FullName, CalendarSourcePrefix + _defaultCalendarSource,
                                     StringComparison.Ordinal);
    }

    /// <summary>
    /// True for accounts with a server calendar the app can push appointments to: Microsoft
    /// (Graph backend), Google-signed-in accounts (keyed by auth type — Gmail mail is IMAP), and
    /// iCloud accounts (IMAP host imap.mail.me.com — CalDAV over the app-specific password). Plain
    /// IMAP/password accounts have no server calendar. Mirrors the sync service's per-provider
    /// eligibility; membership here also drives edit/delete write-back (ServerAccountFor).
    /// </summary>
    internal static bool IsCalendarPushAccount(AccountModel a)
        => a.SyncCalendar
           && (a.BackendKind == BackendKind.MicrosoftGraph
               || a.AuthType == AuthType.OAuth2Microsoft
               || a.AuthType == AuthType.OAuth2Google
               || ProviderCatalog.IsICloud(a));

    // Sentinel prefix for per-account "All Mail" virtual folders, e.g. "\u0000AccountMail:{guid}".
    internal const string AccountMailPrefix = "\u0000AccountMail:";

    // Sentinel prefixes for saved-view virtual folders.
    internal const string ViewPrefix    = "\u0000View:";
    internal const string ViewAllPrefix = "\u0000ViewAll:";

    // Sentinel prefix for the "mail from / to this contact" results view launched from the
    // address book (issue #370), e.g. ContactMailPrefix + "from|bob%40example.com". The address
    // is percent-escaped so a '|' inside it can never be mistaken for the field separator.
    internal const string ContactMailPrefix = "\u0000ContactMail:";

    /// <summary>Which header the contact-mail results view matches an address against.</summary>
    public enum ContactMailDirection
    {
        /// <summary>Mail the contact sent (matches the From header).</summary>
        From,
        /// <summary>Mail addressed to the contact (matches the To header).</summary>
        To,
    }

    /// <summary>
    /// Builds the virtual folder that shows every cached message from (or to) one address.
    /// <paramref name="label"/> is the contact's display name when there is one; it appears in
    /// the window title and status bar, while the sentinel always carries the raw address.
    /// </summary>
    public static MailFolderModel CreateContactMailVirtualFolder(
        string address, ContactMailDirection direction, string? label = null)
    {
        var who  = string.IsNullOrWhiteSpace(label) ? address : label!.Trim();
        var kind = direction == ContactMailDirection.From ? "from" : "to";
        return new MailFolderModel
        {
            FullName    = $"{ContactMailPrefix}{kind}|{Uri.EscapeDataString(address)}",
            DisplayName = StringsHelper.Format(
                direction == ContactMailDirection.From ? Strings.MainVm_MailFrom : Strings.MainVm_MailTo, who),
        };
    }

    /// <summary>
    /// Extracts the address and direction from a contact-mail sentinel. Returns false for any
    /// other folder name, so callers can use it as the branch test for this view.
    /// </summary>
    internal static bool TryGetContactMailFromSentinel(
        string? fullName, out string address, out ContactMailDirection direction)
    {
        address   = string.Empty;
        direction = ContactMailDirection.From;
        if (fullName == null || !fullName.StartsWith(ContactMailPrefix, StringComparison.Ordinal))
            return false;

        var tail = fullName[ContactMailPrefix.Length..];
        var sep  = tail.IndexOf('|', StringComparison.Ordinal);
        if (sep <= 0) return false;

        direction = tail[..sep].Equals("to", StringComparison.Ordinal)
            ? ContactMailDirection.To
            : ContactMailDirection.From;
        address = Uri.UnescapeDataString(tail[(sep + 1)..]);
        return address.Length > 0;
    }

    /// <summary>
    /// True when the message's From (or To) header names this address. The headers are display
    /// strings — a name plus an address, and a whole list of them for To — so the address is
    /// looked for inside them rather than compared whole.
    /// </summary>
    private static bool MatchesContactAddress(
        MailMessageSummary msg, string address, ContactMailDirection direction) =>
        AddressMatch.Names(
            // From alone is the display name on an IMAP or POP3 row, so the address is read from FromEmail (#803);
            // only there where the row has it, since the display name is the sender's to write and can be made to
            // look like a contact's address (review of #806). A row not yet backfilled has only From.
            direction == ContactMailDirection.From
                ? (string.IsNullOrEmpty(msg.FromEmail) ? msg.From : msg.FromEmail)
                : msg.To,
            address);

    internal static bool TryGetViewIdFromSentinel(string? fullName, out Guid viewId)
    {
        if (fullName != null &&
            fullName.StartsWith(ViewPrefix, StringComparison.Ordinal) &&
            Guid.TryParse(fullName.AsSpan(ViewPrefix.Length), out viewId))
            return true;
        viewId = Guid.Empty;
        return false;
    }

    internal static bool TryGetViewAllIdFromSentinel(string? fullName, out Guid viewId)
    {
        if (fullName != null &&
            fullName.StartsWith(ViewAllPrefix, StringComparison.Ordinal) &&
            Guid.TryParse(fullName.AsSpan(ViewAllPrefix.Length), out viewId))
            return true;
        viewId = Guid.Empty;
        return false;
    }

    /// <summary>True for the synthetic folder a multi-folder saved view selects.</summary>
    private static bool IsViewSentinel(string? fullName) =>
        TryGetViewIdFromSentinel(fullName, out _) || TryGetViewAllIdFromSentinel(fullName, out _);

    /// <summary>
    /// Creates the <see cref="MailFolderModel"/> that represents the "All Mail" virtual
    /// folder for a specific account.  Used by both the main folder tree and the folder picker.
    /// </summary>
    public static MailFolderModel CreateAccountMailVirtualFolder(AccountModel account) => new()
    {
        FullName    = $"{AccountMailPrefix}{account.Id}",
        DisplayName = StringsHelper.Format(Strings.MainVm_AccountAllMail, account.AccountLabel),
        AccountId   = account.Id,
    };

    /// <summary>
    /// Extracts the account GUID from a per-account "All Mail" sentinel,
    /// e.g. "\x00AccountMail:f47ac10b-…" → true, id = f47ac10b-….
    /// </summary>
    private static bool TryGetAccountIdFromSentinel(string? fullName, out Guid accountId)
    {
        if (fullName != null &&
            fullName.StartsWith(AccountMailPrefix, StringComparison.Ordinal) &&
            Guid.TryParse(fullName.AsSpan(AccountMailPrefix.Length), out accountId))
            return true;

        accountId = Guid.Empty;
        return false;
    }

    /// <summary>
    /// The account the Rules Manager opens on: the one the user is in, or null from a view that spans
    /// accounts (All Inboxes, a saved view over several accounts, a contact's mail), so the rules window
    /// falls back to the default account.
    /// </summary>
    public Guid? RulesAccountContext => AccountContextForRules(SelectedFolder, SelectedAccount?.Id, SavedViews);

    /// <summary>
    /// Pure form of <see cref="RulesAccountContext"/>, decided by the VIEW the user is in.
    /// <list type="bullet">
    /// <item>A folder that belongs to one account names it: a per-account "All Mail" (virtual, with its
    /// account in its sentinel) or any folder carrying an account id. <paramref name="selectedAccountId"/>
    /// cannot be trusted for this, because choosing a virtual folder never updates it; it still holds
    /// whichever account was last visited.</item>
    /// <item>A saved view names its account when all its folders are in one; over several accounts it
    /// gives null, as it does when the view no longer exists.</item>
    /// <item>Any other virtual folder with no account of its own spans accounts, and gives null.</item>
    /// <item>With nothing selected, the selected account is all there is.</item>
    /// </list>
    /// </summary>
    internal static Guid? AccountContextForRules(
        MailFolderModel? folder, Guid? selectedAccountId, IEnumerable<SavedView> savedViews)
    {
        if (folder is null) return selectedAccountId;

        if (TryGetAccountIdFromSentinel(folder.FullName, out var ownAccount)) return ownAccount;
        if (folder.AccountId != Guid.Empty) return folder.AccountId;

        if (TryGetViewIdFromSentinel(folder.FullName, out var viewId) ||
            TryGetViewAllIdFromSentinel(folder.FullName, out viewId))
        {
            var accounts = savedViews.FirstOrDefault(v => v.Id == viewId)?.Folders
                .Select(f => f.AccountId).Distinct().ToList();
            return accounts is { Count: 1 } ? accounts[0] : null;
        }

        return IsVirtualFolder(folder) ? null : selectedAccountId;
    }

    private static bool IsVirtualFolder(MailFolderModel? folder)
    {
        if (folder == null) return false;

        // Per-account "All Mail" sentinels have a real AccountId, not Guid.Empty.
        if (TryGetAccountIdFromSentinel(folder.FullName, out _)) return true;

        // Saved-view sentinels.
        if (TryGetViewIdFromSentinel(folder.FullName, out _))    return true;
        if (TryGetViewAllIdFromSentinel(folder.FullName, out _)) return true;

        // Address-book "mail from / to this contact" results (#370).
        if (TryGetContactMailFromSentinel(folder.FullName, out _, out _)) return true;

        // Advanced Search results across accounts (#717).
        if (TryGetSearchResultsFromSentinel(folder.FullName, out _, out _)) return true;

        if (folder.AccountId != Guid.Empty) return false;

        return string.Equals(folder.FullName, AllMailFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, AllInboxesFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, AllDraftsFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, AllSentFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, AllTrashFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, AllArchiveFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, AllFlaggedFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, OutboxFolder.FullName, StringComparison.Ordinal) ||
               string.Equals(folder.FullName, AllWatchedFolder.FullName, StringComparison.Ordinal) ||
               IsCalendarFolderName(folder.FullName);
    }

    // ── Saved views ───────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedViews))]
    private ObservableCollection<SavedView> _savedViews = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private SavedView? _activeView;

    /// <summary>
    /// When set by a view's DaysOfMail property, only messages this many days old or newer are shown.
    /// Cleared when the view is cleared or the user navigates to a folder directly.
    /// </summary>
    [ObservableProperty]
    private int? _activeDayLimit;

    public bool HasSavedViews => SavedViews.Count > 0;

    // ── List presentation state (#520) ────────────────────────────────────────────
    //
    // Grouping, filter, flag sub-filter, sort and day limit are resolved from three layers,
    // highest first:
    //
    //   1. the active saved view   — an explicit, temporary overlay
    //   2. the folder's own memory — what this folder was last given
    //   3. the global default      — config.ini ViewMode + Sort
    //
    // Every navigation and every deactivation applies the resolved record wholesale, so a
    // partial restore cannot be written by accident. Before this, "clear view" reset two of the
    // six properties "apply view" had set, which is issue #520.

    /// <summary>Set while a resolved state is being applied. Nothing persists to disk while it
    /// is set, and an active view is not detached — a programmatic apply is never a preference.</summary>
    private bool _applyingListState;

    /// <summary>Mirrors <c>ConfigModel.RememberViewPerFolder</c>; when false layer 2 is skipped.</summary>
    private bool _rememberViewPerFolder = true;

    /// <summary>Layer 3. Filter, flag sub-filter and day limit have no global form — they always
    /// start clear — so only Mode and Sort are read from config.</summary>
    private ListState _defaultListState = ListState.Default;

    private static ListState DefaultListStateFrom(ConfigModel cfg) => new(
        ConfigModel.ParseViewMode(cfg.ViewMode),
        MessageFilter.All,
        null,
        ConfigModel.ParseSort(cfg.Sort),
        null);

    /// <summary>The presentation currently on screen.</summary>
    private ListState CurrentListState =>
        new(ViewMode, ActiveFilter, _activeFlagFilterId, ActiveSort, ActiveDayLimit);

    private static ListState ToListState(SavedView view) => new(
        ConfigModel.ParseViewMode(view.ViewMode),
        ConfigModel.ParseFilter(view.Filter),
        string.IsNullOrEmpty(view.FlagFilterId) ? null : view.FlagFilterId,
        ConfigModel.ParseSort(view.Sort),
        view.DaysOfMail);

    /// <summary>Walks the three layers for a folder. Callers must set <see cref="ActiveView"/> to
    /// its intended value first — clearing a view means clearing it, then resolving.</summary>
    private ListState ResolveListState(MailFolderModel? folder)
    {
        if (ActiveView != null) return ToListState(ActiveView);

        if (_rememberViewPerFolder && _folderViewState != null && folder != null &&
            !string.IsNullOrEmpty(folder.FullName))
        {
            var remembered = _folderViewState.Recall(folder.AccountId, folder.FullName);
            if (remembered.HasValue) return DropDeletedFlagFilter(remembered.Value);
        }

        return _defaultListState;
    }

    /// <summary>
    /// Drops a named-flag sub-filter whose flag has since been deleted, the same degradation
    /// <see cref="ApplyViewStateAsync"/> performs for saved views. Without it a folder remembered
    /// as "flagged Waiting" opens empty for ever once "Waiting" is deleted, with nothing on screen
    /// to say why — the silent-empty-state failure CLAUDE.md's feature checklist calls out.
    ///
    /// Checked against the loaded definitions rather than re-reading them, so this stays
    /// synchronous; an empty collection means they have not loaded yet, and a filter is kept
    /// rather than wrongly discarded.
    /// </summary>
    private ListState DropDeletedFlagFilter(ListState state)
    {
        if (state.FlagFilterId == null || FlagDefinitions.Count == 0) return state;
        if (!Guid.TryParse(state.FlagFilterId, out var id)) return state with { FlagFilterId = null };

        return FlagDefinitions.Any(d => d.Id == id) ? state : state with { FlagFilterId = null };
    }

    /// <summary>
    /// Applies a resolved state as one unit. Does not rebuild the list — every caller either
    /// fetches straight afterwards (which rebuilds) or calls <c>ApplyFiltersAndSearch</c> itself.
    ///
    /// Both guards are saved and restored rather than set and cleared: <c>SelectFolderAsync</c>
    /// already holds <c>_suppressFilterRebuild</c> when it calls in here.
    /// </summary>
    private void ApplyListState(ListState state)
    {
        var prevApplying = _applyingListState;
        var prevSuppress = _suppressFilterRebuild;
        _applyingListState     = true;
        _suppressFilterRebuild = true;
        try
        {
            ViewMode     = state.Mode;
            ActiveFilter = state.Filter;
            SetActiveFlagFilterId(state.FlagFilterId);
            ActiveSort     = state.Sort;
            ActiveDayLimit = state.DayLimit;
        }
        finally
        {
            _suppressFilterRebuild = prevSuppress;
            _applyingListState     = prevApplying;
        }
    }

    /// <summary>Which presentation field a change handler owns. Passed to
    /// <see cref="NoteListStateChanged"/> so a detach keeps only what the user actually chose.</summary>
    private enum ListField { Mode, Filter, Sort, DayLimit }

    /// <summary>
    /// Called by every presentation-property change handler. A programmatic apply returns early;
    /// a user gesture detaches any active view and records the folder's new state.
    ///
    /// The global default is deliberately NOT written here — each of ViewMode and Sort is written
    /// by its own handler, so only the field the user actually changed moves. Writing the whole
    /// record here would mean that changing the sort while a Conversations view is active promotes
    /// that view's grouping to the global default, which is issue #520 in miniature.
    /// </summary>
    private void NoteListStateChanged(ListField changed)
    {
        if (_applyingListState) return;

        if (ActiveView != null)
            DetachFromActiveView(changed);

        RememberCurrentListState();
    }

    /// <summary>
    /// Leaves the active view, keeping the field the user just changed and dropping the rest back
    /// to what this folder shows on its own.
    ///
    /// Carrying the whole on-screen state across was wrong: the view's filter and day limit were
    /// never chosen for this folder, and writing them into its memory left the user pinned to them
    /// with no way out — Clear View resolves to that same stored record and so changes nothing, and
    /// there is no UI control for the day limit at all. This is the same principle as the per-field
    /// global default in <see cref="PersistGlobalViewMode"/>: the field you touched is the field
    /// you chose, and nothing else follows it.
    /// </summary>
    private void DetachFromActiveView(ListField changed)
    {
        var kept = CurrentListState;
        ActiveView = null;                                  // resolver now skips the view layer
        var basis = ResolveListState(SelectedFolder);

        ApplyListState(changed switch
        {
            ListField.Mode     => basis with { Mode = kept.Mode },
            ListField.Sort     => basis with { Sort = kept.Sort },
            ListField.Filter   => basis with { Filter = kept.Filter, FlagFilterId = kept.FlagFilterId },
            ListField.DayLimit => basis with { DayLimit = kept.DayLimit },
            _                  => basis,
        });

        // ApplyListState suppresses the rebuild, and the fields it just changed are not the ones
        // the calling handler is about to rebuild for — so drive one here.
        ApplyFiltersAndSearch();
    }

    private void RememberCurrentListState()
    {
        if (!_rememberViewPerFolder || _folderViewState == null) return;

        var folder = SelectedFolder;
        if (folder == null || folder.IsHeader || string.IsNullOrEmpty(folder.FullName)) return;

        // The calendar replaces the message list entirely; it has no presentation to remember.
        if (IsCalendarFolderName(folder.FullName)) return;

        // A multi-folder view's sentinel folder is never resolved through ResolveListState —
        // SelectFolderAsync intercepts view sentinels and routes to ApplyViewByIdAsync before the
        // resolver runs — so an entry written against one could never be read back. Storing it
        // would only add rows to a file nothing prunes.
        if (IsViewSentinel(folder.FullName)) return;

        _folderViewState.Remember(folder.AccountId, folder.FullName, CurrentListState);
    }

    /// <summary>
    /// Selects a folder on a startup path and applies its remembered presentation.
    ///
    /// The startup paths assign <see cref="SelectedFolder"/> directly rather than going through
    /// <c>SelectFolderAsync</c> (they load from the cache, not the network), so without this the
    /// one folder the user opens into would be the one folder that ignored its own settings.
    /// CLAUDE.md's startup rule: anything affecting what the user first sees must be applied in
    /// the initial load, not after sync.
    /// </summary>
    private void SelectStartupFolder(MailFolderModel folder)
    {
        SelectedFolder = folder;
        ApplyListState(ResolveListState(folder));
    }

    /// <summary>
    /// Lands on All Mail when the current folder or account has been deleted out from under the
    /// selection. Both callers used to assign <see cref="SelectedFolder"/> bare, which left the
    /// deleted folder's grouping and filter applied to All Mail — and, worse, live, so the next
    /// change the user made wrote them into All Mail's own record.
    /// </summary>
    private void FallBackToAllMail()
    {
        ActiveView     = null;
        SelectedFolder = AllMailFolder;
        ApplyListState(ResolveListState(AllMailFolder));
    }

    private void PersistGlobalViewMode(ViewMode value)
    {
        var cfg = _configService.Load();
        cfg.ViewMode = ConfigModel.ToConfigString(value);
        _configService.Save(cfg);
        _defaultListState = _defaultListState with { Mode = value };
    }

    private void PersistGlobalSort(MessageSort value)
    {
        var cfg = _configService.Load();
        cfg.Sort = ConfigModel.ToConfigString(value);
        _configService.Save(cfg);
        _defaultListState = _defaultListState with { Sort = value };
    }

    /// <summary>Raised when the view list changes so the Views menu can be rebuilt.</summary>
    public event EventHandler? SavedViewsChanged;

    /// <summary>Raised to ask MainWindow to open the View Manager dialog to create a new view from the current state.</summary>
    public event EventHandler? SaveViewRequested;

    /// <summary>Raised to ask MainWindow to open the View Manager dialog in manage mode.</summary>
    public event EventHandler? ManageViewsRequested;

    // ── Account / folder tree ─────────────────────────────────────────────────────

    [ObservableProperty]
    private ObservableCollection<AccountModel> _accounts = [];

    // #31: a thread-safe id→account snapshot for the OAuthService shared-mailbox token resolver, which
    // runs on background sweep threads (GraphClient acquires the token deep in a ConfigureAwait(false)
    // flow). Accounts is a UI-thread-owned ObservableCollection — enumerating it off the UI thread while
    // the user adds/removes an account throws "Collection was modified". Instead the resolver reads this
    // volatile reference to an immutable map, rebuilt on the UI thread whenever the collection changes
    // (reassignment via the generated OnAccountsChanged, and in-place add/remove via CollectionChanged).
    private volatile Dictionary<Guid, AccountModel> _accountsById = new();
    private ObservableCollection<AccountModel>? _accountsSubscription;

    /// <summary>Thread-safe by-id account lookup for the shared-mailbox token resolver (App wires this to
    /// <see cref="Services.OAuthService.ResolveAccount"/>). Safe to call from any thread.</summary>
    public AccountModel? ResolveAccountById(Guid id) => _accountsById.TryGetValue(id, out var a) ? a : null;

    partial void OnAccountsChanged(ObservableCollection<AccountModel> value)
    {
        // Re-subscribe when the whole collection is replaced (LoadAccountList), so in-place add/remove on
        // the new instance keeps the snapshot current.
        if (_accountsSubscription is not null) _accountsSubscription.CollectionChanged -= OnAccountsCollectionChanged;
        _accountsSubscription = value;
        if (value is not null) value.CollectionChanged += OnAccountsCollectionChanged;
        RebuildAccountsById();
    }

    private void OnAccountsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildAccountsById();

    // Runs on the UI thread (collection mutations are UI-thread-owned). Publishes a fresh immutable map;
    // readers on other threads see the new reference atomically via the volatile field. Last-wins on the
    // (unexpected) duplicate-id case so a rebuild never throws.
    private void RebuildAccountsById()
    {
        var map = new Dictionary<Guid, AccountModel>(Accounts.Count);
        foreach (var a in Accounts) map[a.Id] = a;
        _accountsById = map;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAccount))]
    private AccountModel? _selectedAccount;

    [ObservableProperty]
    private ObservableCollection<MailFolderModel> _folders = [];

    [ObservableProperty]
    private ObservableCollection<FolderTreeNode> _folderTree = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedFolder))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(IsCalendarView))]
    [NotifyPropertyChangedFor(nameof(IsContactMailView))]
    [NotifyPropertyChangedFor(nameof(IsSearchResultsView))]
    [NotifyPropertyChangedFor(nameof(SearchResultsQuery))]
    private MailFolderModel? _selectedFolder;

    // Selecting the calendar folder (or leaving it) swaps the View Mode menu between the mail
    // groupings and the calendar slices — see RebuildViewModeOptions and issue #663.
    partial void OnSelectedFolderChanged(MailFolderModel? value)
    {
        RebuildViewModeOptions();
        UpdateRulesStatusText();   // the rule summary shows what applies in a shared mailbox's folders (#678)
    }

    partial void OnSelectedAccountChanged(AccountModel? value) => UpdateRulesStatusText();

    [ObservableProperty]
    private BatchObservableCollection<MailMessageSummary> _messages = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedMessage))]
    [NotifyCanExecuteChangedFor(nameof(CreateRuleFromMessageCommand))]
    private MailMessageSummary? _selectedMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private MailMessageDetail? _messageDetail;

    /// <summary>
    /// The message <see cref="MessageDetail"/> is of, set and cleared with it. Not
    /// <see cref="SelectedMessage"/>, which is the list's selection: that moves while a message stays open,
    /// and is cleared when a refresh or a filter takes the open message's row away (#1416).
    /// </summary>
    public MailMessageSummary? OpenMessage { get; private set; }

    partial void OnMessageDetailChanged(MailMessageDetail? value)
    {
        if (value is null) OpenMessage = null;
    }

    /// <summary>True when a message body has been loaded and the reading pane should be shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(IsMessageListAreaVisible))]
    private bool _isMessageOpen;


    [ObservableProperty]
    private ViewMode _viewMode = ViewMode.Messages;

    [ObservableProperty]
    private MessageFilter _activeFilter = MessageFilter.All;

    [ObservableProperty]
    private MessageSort _activeSort = MessageSort.DateDescending;

    // ── Search ───────────────────────────────────────────────────────────────────

    /// <summary>Which messages were marked read or unread here lately. Every fetched or cached message is
    /// checked against it as it enters the list (#1416).</summary>
    private readonly ReadStateLedger _readStates;

    // Raw messages before search filtering; repopulated by SetMessages().
    private List<MailMessageSummary> _rawMessages = [];

    /// <summary>
    /// The aggregate/virtual view whose folder labels <see cref="_rawMessages"/> was stamped for by
    /// <see cref="SetMessages"/>, or null when the list belongs to a single real folder (whose rows
    /// carry no label). Lets <see cref="RestampDisplayedFolderLabels"/> re-label exactly the rows it
    /// labelled before, and never a single folder's rows caught mid-navigation (#451).
    /// </summary>
    private string? _rawMessagesStampedForView;

    /// <summary>All messages loaded for the current folder/view, before filtering.</summary>
    public IReadOnlyList<MailMessageSummary> LoadedMessages => _rawMessages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isSearchActive = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string _searchText = string.Empty;

    // Updated by ApplyFiltersAndSearch(); the View debounces this to announce count.
    [ObservableProperty]
    private string _searchAnnouncement = string.Empty;

    /// <summary>Raised when the search box should receive focus (View concern).</summary>
    public event EventHandler? SearchRequested;

    partial void OnSearchTextChanged(string value)
    {
        // Any index query still out is for the old text (#717); a rebuild it triggered would show the
        // wrong results.
        if (_suppressFilterRebuild)
        {
            DrainCts(ref _searchIndexCts);
            return;
        }
        if (!StartSearchIndexQuery()) ApplyFiltersAndSearch();
    }

    [ObservableProperty]
    private ObservableCollection<ConversationGroup> _conversations = [];

    [ObservableProperty]
    private ObservableCollection<SenderGroup> _senderGroups = [];

    [ObservableProperty]
    private ObservableCollection<SenderGroup> _toGroups = [];

    public bool IsMessagesView      => ViewMode == ViewMode.Messages;
    public bool IsConversationsView => ViewMode == ViewMode.Conversations;
    public bool IsFromView          => ViewMode == ViewMode.From;
    public bool IsToView            => ViewMode == ViewMode.To;

    /// <summary>
    /// True when the calendar virtual folder is the active selection and the
    /// calendar event list is shown in place of the message list.
    /// </summary>
    public bool IsCalendarView => SelectedFolder != null &&
        IsCalendarFolderName(SelectedFolder.FullName);

    public ObservableCollection<FlagDefinition> FlagDefinitions { get; } = [];

    public bool IsFilterAll             => ActiveFilter == MessageFilter.All;
    public bool IsFilterUnread          => ActiveFilter == MessageFilter.Unread;
    public bool IsFilterRead            => ActiveFilter == MessageFilter.Read;
    public bool IsFilterWithAttachments => ActiveFilter == MessageFilter.WithAttachments;
    public bool IsFilterReplied         => ActiveFilter == MessageFilter.Replied;
    public bool IsFilterForwarded       => ActiveFilter == MessageFilter.Forwarded;
    public bool IsFilterToMe            => ActiveFilter == MessageFilter.ToMe;
    public bool IsFilterFlagged         => ActiveFilter == MessageFilter.Flagged;
    public bool IsFilterWatched         => ActiveFilter == MessageFilter.Watched;
    public bool IsFilterAllFlagged      => ActiveFilter == MessageFilter.Flagged && _activeFlagFilterId == null;
    public bool IsFilterActive          => ActiveFilter != MessageFilter.All;
    public bool AnnounceFlagStatus      => _announceFlagStatus;

    /// <summary>
    /// The spoken field layout, as last loaded. List rows don't bind to this: they read
    /// <see cref="RowSpeechSource"/>, which <see cref="ReloadRowSpeech"/> also updates, and that is what
    /// pushes a layout change out to rows already on screen (#928).
    /// </summary>
    public RowSpeechSettings RowSpeech { get; private set; } = RowSpeechSettings.Default;

    // Captured here, on the UI thread: the source is per thread, and it's the one the rows bind to.
    private readonly RowSpeechSource _rowSpeechSource = RowSpeechSource.Current;

    /// <summary>
    /// Re-reads the layouts, the labels preference and the field separator (#802), and re-speaks
    /// every realized row.
    /// </summary>
    public void ReloadRowSpeech()
    {
        if (_rowLayoutService is null) return;
        var showLabels = false;
        var separator  = RowFieldSeparator.Period;
        try
        {
            var cfg = _configService.Load();
            showLabels = cfg.MessageListShowFieldLabels;
            separator  = cfg.MessageListFieldSeparator;
        }
        catch { /* config unreadable — fall back to unlabelled, period-separated */ }
        RowSpeech = new RowSpeechSettings(_rowLayoutService.Load(), showLabels, separator);
        _rowSpeechSource.Settings = RowSpeech;
    }
    /// <summary>Named-flag sub-filter id, set by saved views. Null = show all flagged messages.</summary>
    public string? ActiveFlagFilterId   => _activeFlagFilterId;
    public string FilterLabel => ActiveFilter switch
    {
        MessageFilter.Unread          => Strings.MainVm_FilterUnread,
        MessageFilter.Read            => Strings.MainVm_FilterRead,
        MessageFilter.WithAttachments => Strings.MainVm_FilterWithAttachments,
        MessageFilter.Replied         => Strings.MainVm_FilterReplied,
        MessageFilter.Forwarded       => Strings.MainVm_FilterForwarded,
        MessageFilter.ToMe            => Strings.MainVm_FilterToMe,
        MessageFilter.Flagged         => Strings.MainVm_FilterFlagged,
        MessageFilter.Watched         => Strings.MainVm_FilterWatched,
        _                             => string.Empty,
    };

    public bool IsSortDateDesc    => ActiveSort == MessageSort.DateDescending;
    public bool IsSortDateAsc     => ActiveSort == MessageSort.DateAscending;
    public bool IsSortAlphaAsc    => ActiveSort == MessageSort.AlphaAscending;
    public bool IsSortAlphaDesc   => ActiveSort == MessageSort.AlphaDescending;
    public bool IsSortCountDesc   => ActiveSort == MessageSort.CountDescending;
    public bool IsSortCountAsc    => ActiveSort == MessageSort.CountAscending;
    public bool IsSortFlaggedFirst => ActiveSort == MessageSort.FlaggedFirst;
    public bool IsCountSortAvailable => ViewMode != ViewMode.Messages;
    public string SortLabel => ActiveSort switch
    {
        MessageSort.DateAscending   => Strings.MainVm_SortOldestFirst,
        MessageSort.AlphaAscending  => Strings.MainVm_SortAToZ,
        MessageSort.AlphaDescending => Strings.MainVm_SortZToA,
        MessageSort.CountDescending => Strings.MainVm_SortMostMessages,
        MessageSort.CountAscending  => Strings.MainVm_SortFewestMessages,
        MessageSort.FlaggedFirst    => Strings.MainVm_SortFlaggedFirst,
        _                           => string.Empty,
    };

    /// <summary>
    /// Snapshot of current UI state (theme, view, sort) for a bug report's Environment section.
    /// Captured when the report window opens — see <see cref="Models.BugReportContext"/>.
    /// </summary>
    public Models.BugReportContext CaptureBugReportContext() => new()
    {
        Theme = _themeService?.ConfiguredThemeName ?? "Default",
        View  = ActiveView?.Name is { Length: > 0 } viewName
                    ? $"{viewName} ({ViewModeName})"
                    : ViewModeName,
        Sort  = ActiveSort switch
        {
            MessageSort.DateDescending  => "Newest First",
            MessageSort.DateAscending   => "Oldest First",
            MessageSort.AlphaAscending  => "A → Z",
            MessageSort.AlphaDescending => "Z → A",
            MessageSort.CountDescending => "Most Messages",
            MessageSort.CountAscending  => "Fewest Messages",
            MessageSort.FlaggedFirst    => "Flagged First",
            _                           => ActiveSort.ToString(),
        },
        MessageOpenMode = MessageOpenMode switch
        {
            Models.MessageOpenMode.ReadingPane => "Reading pane",
            Models.MessageOpenMode.Tab         => "Tab",
            Models.MessageOpenMode.Window      => "Window",
            _                                  => MessageOpenMode.ToString(),
        },
        Accounts = DescribeAccounts(this.Accounts),
    };

    /// <summary>
    /// The account line for a bug report's Environment section: how many accounts are configured
    /// and which protocols they connect over — <c>"2 (IMAP, Microsoft 365)"</c>, or
    /// <c>"1 (Microsoft 365), plus 2 shared mailboxes"</c>. Backend now changes behaviour in draft
    /// handling, folder semantics, rules, and attachment fetch, so a report that omits it costs a
    /// source read to triage (#639).
    /// <para>Protocol kind only — no address, host name, or display name goes near this string: it
    /// is published verbatim into a public issue. Kinds are listed in <see cref="BackendKind"/>
    /// order rather than account order so the same setup always produces the same line; the
    /// examples above are in that order (ImapSmtp precedes MicrosoftGraph), and
    /// <c>DescribeAccounts_OrdersKindsIndependentlyOfAccountOrder</c> pins it.</para>
    /// Pure/static so the redaction boundary is unit-testable without standing up the view model.
    /// </summary>
    internal static string DescribeAccounts(IEnumerable<AccountModel>? accounts)
    {
        var all = accounts?.ToList() ?? [];
        if (all.Count == 0) return "0";

        var distinct = all.Select(a => a.BackendKind).Distinct().OrderBy(k => k).Select(k => k switch
        {
            BackendKind.MicrosoftGraph => "Microsoft 365",
            BackendKind.Pop3Smtp       => "POP3",
            BackendKind.ImapSmtp       => "IMAP",
            _                          => k.ToString(),
        });

        // Shared mailboxes are counted apart from the user's own accounts (#31). Folding them into
        // one number is both misleading — three "accounts" can be one account and two mailboxes
        // someone shared with it — and a wasted signal: a shared mailbox reads through its parent's
        // token and diverges from an ordinary account in ways that are worth knowing up front.
        var shared = all.Count(a => a.IsShared);
        var line   = $"{all.Count - shared} ({string.Join(", ", distinct)})";

        return shared switch
        {
            0 => line,
            1 => line + ", plus 1 shared mailbox",
            _ => line + $", plus {shared} shared mailboxes",
        };
    }

    private string ViewModeName => ViewMode switch
    {
        ViewMode.Conversations => "Conversations",
        ViewMode.From          => "From",
        ViewMode.To            => "To",
        _                      => "Messages",
    };

    public bool IsSyncDays7   => _syncDays == 7;
    public bool IsSyncDays30  => _syncDays == 30;
    public bool IsSyncDays180 => _syncDays == 180;
    public bool IsSyncDays365 => _syncDays == 365;
    public bool IsSyncDaysAll => _syncDays == 0;

    public string SyncRangeLabel => _syncDays switch
    {
        7   => Strings.MainVm_Sync7Days,
        30  => Strings.MainVm_Sync30Days,
        180 => Strings.MainVm_Sync6Months,
        365 => Strings.MainVm_Sync1Year,
        _   => Strings.MainVm_SyncAll,
    };

    public string ViewModeLabel => ViewMode switch
    {
        ViewMode.Conversations => Strings.MainVm_ViewConversations,
        ViewMode.From          => Strings.MainVm_ViewFrom,
        ViewMode.To            => Strings.MainVm_ViewTo,
        _                      => Strings.MainVm_ViewMessages,
    };

    [ObservableProperty]
    private string _statusText = Strings.MainVm_Ready;

    /// <summary>
    /// Category the View should use when announcing the *current* <see cref="StatusText"/> change to a
    /// screen reader. A one-shot override: <see cref="SetStatus"/> sets it, assigns StatusText (whose
    /// change the View handles synchronously and reads this value), then resets it to
    /// <see cref="AnnouncementCategory.Status"/>. So a plain <c>StatusText = …</c> always announces as
    /// Status, while delete/archive route their chatter through <see cref="AnnouncementCategory.MessageAction"/>
    /// so it can be silenced independently (issue #317).
    /// </summary>
    public AnnouncementCategory StatusAnnouncementCategory { get; private set; } = AnnouncementCategory.Status;

    /// <summary>
    /// Sets the visible status text and tags the accompanying announcement with <paramref name="category"/>.
    /// See <see cref="StatusAnnouncementCategory"/> for why the reset is safe (StatusText's PropertyChanged
    /// fires synchronously, so the View captures the category before this method returns).
    /// </summary>
    private void SetStatus(string text, AnnouncementCategory category)
    {
        StatusAnnouncementCategory = category;
        StatusText = text;
        StatusAnnouncementCategory = AnnouncementCategory.Status;
    }

    /// <summary>
    /// Puts <paramref name="text"/> in the status bar without speaking it. For an outcome the user
    /// already has from the UI itself — see <see cref="AnnouncementCategory.Silent"/>.
    /// </summary>
    private void SetStatusSilently(string text) => SetStatus(text, AnnouncementCategory.Silent);

    /// <summary>
    /// Puts an action's result in the status bar and says it once, at once, in <paramref name="category"/>
    /// (a Result unless said otherwise). Not through
    /// <see cref="SetStatus"/>: that speaks by way of StatusText's change, which is debounced (a sync
    /// status arriving in the gap replaces the result) and raises nothing when the same text is set
    /// again, so a second "already in Archive" was silent. Not as <c>StatusText = …</c> plus
    /// <see cref="Announce"/> either, which said it twice: once as Result, then again as Status (#1233).
    /// </summary>
    private void SetStatusAndAnnounce(string text, AnnouncementCategory category = AnnouncementCategory.Result)
    {
        SetStatusSilently(text);
        Announce(text, category);
    }

    /// <summary>
    /// Status-bar text for an outcome the View has already spoken through its own channel — the
    /// link menu writes into a live region inside the message document, because a host-window
    /// announcement is dropped while focus is in the WebView2 (issue #329). Speaking it here as
    /// well would say it twice, and a plain <c>StatusText = …</c> would say it in the Status
    /// category, which is the wrong one for an action outcome.
    /// </summary>
    public void SetStatusWithoutSpeaking(string text) => SetStatusSilently(text);

    /// <summary>
    /// For the View: an outcome for the status bar, said once in <paramref name="category"/>. See
    /// <see cref="SetStatusAndAnnounce"/>; <c>StatusText = …</c> plus an announcement says it twice.
    /// </summary>
    public void ReportResult(string text, AnnouncementCategory category = AnnouncementCategory.Result) =>
        SetStatusAndAnnounce(text, category);

    /// <summary>
    /// Backs the dimming of Print in the File menu and the message context menu: false when there is
    /// no message to print, or several are selected (Print is one message). Set by the View as those
    /// menus open, since only it can tell how many rows are selected.
    /// </summary>
    [ObservableProperty]
    private bool _hasPrintTarget;

    [ObservableProperty]
    private string _rulesStatusText = string.Empty;

    [ObservableProperty]
    private string _connectionStatusText = Strings.MainVm_Offline;

    [ObservableProperty]
    private string _lastSyncText = Strings.MainVm_NeverSynced;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Sticky "read as plain text" preference (issue #34). Bound one-way to the View-menu
    /// check state; the View reads it when rendering a message body. Kept in sync with
    /// <see cref="ConfigModel.ReadAsPlainText"/> by the toggle command and <see cref="ApplySettings"/>.
    /// </summary>
    [ObservableProperty]
    private bool _readAsPlainText;

    /// <summary>
    /// Bound one-way to the Tools-menu check state (#912). Kept in sync with
    /// <see cref="ConfigModel.MuteSounds"/> by the toggle command and <see cref="ApplySettings"/>.
    /// </summary>
    [ObservableProperty]
    private bool _muteSounds;

    // Numeric running version, e.g. "0.7.9" (or "0.7.9.1" for a hotfix), for everything here that
    // stores, compares or parses it: LastRunVersion, the update-installed notice, the native-ARM
    // notice. Deliberately not the informational version, which a test build suffixes with
    // "-test.<run>.<attempt>" and which Version.TryParse would reject.
    private static readonly string CurrentVersion = Helpers.AppVersion.Display;

    // Resting state of the update entry: no newer release, so surface the running version instead
    // (issue #169) so the Help menu always answers "what am I running?". Display text only, so it
    // uses the full version: a test build reads "0.8.77-test.110.1" here, as in the About dialog.
    internal static string NoUpdateText => StringsHelper.Format(Strings.MainVm_NoUpdates, Helpers.AppVersion.Full);

    // Help-menu label for the update entry. Always shown so users know the check exists and is
    // available on demand; NoUpdateText is the resting state, replaced with the version
    // string when a newer release is found. UpdateReleaseUrl being non-empty is the signal that an
    // update is actually available (drives the status-bar button and the menu's activation behavior).
    [ObservableProperty]
    private string _updateAvailableText = NoUpdateText;

    [ObservableProperty]
    private string _updateReleaseUrl = string.Empty;

    /// <summary>
    /// True when this x64 copy is running under emulation on an ARM64 device, so a native
    /// ARM build would be faster (issue #18). Drives the Help menu entry's visibility.
    /// Evaluated once — the hardware does not change underneath us — and kept an instance
    /// property because the menu binds to it through the DataContext.
    /// </summary>
    public bool IsNativeArmAvailable { get; } = Helpers.ProcessArchitectureInfo.IsEmulatedOnArm64;

    private bool _showPreview;
    private int  _previewLines;

    public bool HasSelectedAccount  => SelectedAccount  != null;
    public bool HasSelectedFolder   => SelectedFolder   != null;
    public bool HasSelectedMessage  => SelectedMessage  != null;

    public string WindowTitle
    {
        get
        {
            // The suffix lives in the getter (not applied externally) so any
            // WindowTitle recompute keeps the capture warning while enabled.
            var title = ComputeWindowTitle();
            return _screenshotCapture?.Enabled == true
                ? title + IScreenshotCaptureService.TitleSuffix
                : title;
        }
    }

    private string ComputeWindowTitle()
    {
            if (IsMessageOpen && !string.IsNullOrWhiteSpace(MessageDetail?.Subject))
                return StringsHelper.Format(Strings.MainVm_WindowTitle, SubjectText.Shown(MessageDetail.Subject));
            if (ActiveView != null)
                return WindowTitleFor(ActiveView.Name);
            if (SelectedFolder != null && !SelectedFolder.IsHeader)
            {
                var accountLabel = SelectedFolder.AccountId != Guid.Empty
                    ? Accounts.FirstOrDefault(a => a.Id == SelectedFolder.AccountId)?.AccountLabel
                    : null;
                var folderPart = string.IsNullOrWhiteSpace(accountLabel)
                    ? SelectedFolder.ShownName
                    : StringsHelper.Format(Strings.MainVm_WindowTitleFolderAccount, SelectedFolder.ShownName, accountLabel);
                return WindowTitleFor(folderPart);
            }
            return "QuickMail";
    }

    /// <summary>The window title for a folder or view: its name, then the search or filter, then the app.</summary>
    private string WindowTitleFor(string place) =>
        WindowTitleText(place, IsSearchFiltering ? SearchText : null, IsFilterActive ? FilterLabel : null);

    /// <summary>
    /// The title for <paramref name="place"/>: with what is being searched for when
    /// <paramref name="search"/> is not null, else with the filter's name when <paramref name="filter"/>
    /// is not null, else the place alone. Each is one whole sentence in Strings.
    /// </summary>
    internal static string WindowTitleText(string place, string? search, string? filter) =>
        search != null   ? StringsHelper.Format(Strings.MainVm_WindowTitleSearch, place, search)
        : filter != null ? StringsHelper.Format(Strings.MainVm_WindowTitleFilter, place, filter)
        : StringsHelper.Format(Strings.MainVm_WindowTitle, place);

    // ── Tab & Window Management (Phase 6) ────────────────────────────────────────

    [ObservableProperty]
    private BatchObservableCollection<TabSessionViewModel> _openTabs = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadingPaneVisible))]
    [NotifyPropertyChangedFor(nameof(IsMessageListAreaVisible))]
    private TabSessionViewModel? _activeTab;

    /// <summary>
    /// True when the message-list area (flat list plus conversation and sender/recipient trees)
    /// should occupy the content region. False only when a message tab is active in Tab mode and
    /// its body is actually open — then the message fills the whole content region so the tab shows
    /// just the message, rather than a copy of the message list with the body as a sliver below it.
    /// The <see cref="IsMessageOpen"/> term matters: it keeps the list visible while the tab's
    /// message is still loading, and leaves it visible if the load fails (MessageDetail stays null),
    /// so a failed/slow open never blanks the whole pane.
    /// </summary>
    public bool IsMessageListAreaVisible =>
        !(MessageOpenMode == MessageOpenMode.Tab && ActiveTab is MessageTabViewModel && IsMessageOpen);

    /// <summary>
    /// True when a message is open in a standalone MessageWindow (Window mode).
    /// Used to suppress background-sync focus interruptions and gate commands
    /// (e.g. Grab Addresses) while the main window's reading pane is empty.
    /// </summary>
    [ObservableProperty]
    private bool _isMessageOpenInWindow;

    /// <summary>True when the tab strip should be visible.</summary>
    public bool ShowTabStrip => OpenTabs.Count > 0 || MessageOpenMode == MessageOpenMode.Tab;

    /// <summary>
    /// True when the inline reading pane should be shown.
    /// In ReadingPane mode this is driven by IsMessageOpen.
    /// In Tab/Window mode the reading pane is driven by the active tab, but the
    /// existing IsMessageOpen flag is still used as the gate (it is set when
    /// the active tab activates its message).
    /// </summary>
    public bool ReadingPaneVisible => IsMessageOpen;

    /// <summary>Current message open mode, read from config on startup.</summary>
    public MessageOpenMode MessageOpenMode { get; private set; } = MessageOpenMode.ReadingPane;

    // ── Calendar ──────────────────────────────────────────────────────────────────

    /// <summary>ViewModel for the calendar event list. Null when no calendar service is wired (e.g. tests).</summary>
    public CalendarViewModel? CalendarVm { get; private set; }

    // ── Tab commands ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Shows a message in a tab. Choosing a message to read is opening it, which marks it read, also when it
    /// has a tab already. Showing again what is already on show is not: switching tabs, or moving a message
    /// between the reading pane, a tab and a window, leaves it as it is (#1416).
    /// </summary>
    /// <param name="onShow">When the message is being moved here from the reading pane or a window, what
    /// that was showing. Null when it is being opened.</param>
    /// <returns>True when the message moved here was already on show in its tab. Nothing is loaded then, so
    /// giving the message focus is left to the caller.</returns>
    public bool OpenMessageTab(MailMessageSummary summary, MailMessageDetail? onShow = null)
    {
        EnsureMessageListTab(); // no-op unless Tab mode is active
        // A window moved before its message had loaded has not opened it yet.
        if (onShow != null && !IsDetailOf(onShow, summary)) onShow = null;

        // Duplicate: activate the existing tab if already open.
        var existing = OpenTabs.OfType<MessageTabViewModel>()
                               .FirstOrDefault(t => t.Summary.MessageId == summary.MessageId
                                                 && t.Summary.AccountId == summary.AccountId
                                                 // An IMAP id is only unique within its folder.
                                                 && t.Summary.FolderName == summary.FolderName);
        if (existing != null)
        {
            // A message moved here has been opened, even if this tab's own first load never finished.
            existing.IsOpening = onShow == null;
            if (onShow == null) existing.IsMessageGone = false;   // it is back, or it could not have been chosen
            if (onShow != null) existing.Detail = onShow;
            if (!ReferenceEquals(ActiveTab, existing)) ActiveTab = existing;
            // Already the active tab, but the reading pane may be showing another message, or nothing if this one
            // was in a window. The window loads a tab on this change.
            else if (onShow == null || !IsMessageOpen || LoadedDetailFor(summary) == null) OnPropertyChanged(nameof(ActiveTab));
            else return true;
            return false;
        }

        var tab = new MessageTabViewModel(summary)
        {
            SourceFolderName = summary.FolderName,
            AccountId        = summary.AccountId,
            Detail           = onShow,
            IsOpening        = onShow == null,
        };
        tab.CloseRequested += t => CloseTab(t);
        OpenTabs.Add(tab);
        ActiveTab = tab;
        OnPropertyChanged(nameof(ShowTabStrip));
        var msgTabCount = OpenTabs.OfType<MessageTabViewModel>().Count();
        Announce(StringsHelper.Format(Strings.Tabs_Opened, tab.Title,
            StringsHelper.Count(msgTabCount, Strings.Tabs_OpenCount_One, Strings.Tabs_OpenCount_Other)));
        return false;
    }

    public void CloseTab(TabSessionViewModel tab) => CloseTab(tab, messageGone: false);

    /// <param name="messageGone">The message left its folder, so the tab closes with it: silently, as the command
    /// says its own outcome, and back to the list, where the command puts focus, not on to the next tab.</param>
    private void CloseTab(TabSessionViewModel tab, bool messageGone)
    {
        if (tab is MessageListTabViewModel) return; // permanent tab, never closed by user

        var idx = OpenTabs.IndexOf(tab);
        if (idx < 0) return;

        // Before the tab goes: the strip's selection is bound to ActiveTab, and removing the selected item clears it.
        if (messageGone && ActiveTab == tab) ShowListInPlaceOfTab();

        OpenTabs.Remove(tab);
        OnPropertyChanged(nameof(ShowTabStrip));
        if (messageGone) return;

        var remaining = OpenTabs.OfType<MessageTabViewModel>().Count();
        Announce(StringsHelper.Count(remaining, Strings.MainVm_ClosedTab_One, Strings.MainVm_ClosedTab_Other, tab.Title));

        if (ActiveTab == tab)
        {
            var msgListTab = OpenTabs.OfType<MessageListTabViewModel>().FirstOrDefault();
            if (OpenTabs.Count == 0 || (msgListTab != null && OpenTabs.Count == 1))
            {
                // Only the message list tab (or nothing) remains.
                ActiveTab     = msgListTab;
                IsMessageOpen = false;
                MessageDetail = null;
            }
            else
            {
                // Activate the tab at the same position, or the last one.
                ActiveTab = OpenTabs[Math.Min(idx, OpenTabs.Count - 1)];
            }
        }
    }

    /// <summary>Raised to put focus on the list, grouped view or calendar that is showing. True after a move, which
    /// can finish long after it was asked for, when the user may be in a menu or the toolbar.</summary>
    public event Action<bool>? MessagePanelFocusRequested;

    /// <summary>True while a tab is being left because its message was taken away. The command that took it puts
    /// focus where it belongs, so the window's own focus move for a change of tab would be a second one.</summary>
    internal bool IsLeavingTabWithoutFocus { get; private set; }

    /// <summary>No tab is active, or the message-list tab in Tab mode, and no message is on show.</summary>
    private void ShowListInPlaceOfTab()
    {
        ActiveTab     = OpenTabs.OfType<MessageListTabViewModel>().FirstOrDefault();
        IsMessageOpen = false;
        MessageDetail = null;
    }

    private bool IsOnShow(MessageTabViewModel tab) =>
        IsMessageOpen && OpenMessage is { } open && IsSameMessage(tab.Summary, open);

    /// <summary>
    /// Closes the tabs of messages that have left their folder by a command, or going back to one would show a
    /// message that isn't there (#1469).
    /// </summary>
    /// <param name="pageClosed">The command closed the message on show, whichever it was, so no message tab is
    /// active any more.</param>
    private void CloseTabsOf(IReadOnlyList<MailMessageSummary> gone, bool pageClosed)
    {
        IsLeavingTabWithoutFocus = true;
        try
        {
            foreach (var tab in TabsOf(gone)) CloseTab(tab, messageGone: true);
            if (pageClosed && ActiveTab is MessageTabViewModel) ShowListInPlaceOfTab();
        }
        finally { IsLeavingTabWithoutFocus = false; }
    }

    /// <summary>
    /// The same for a removal nobody here asked for. The page is not taken from someone reading it: a tab whose
    /// message is still on show closes once another is shown (<see cref="CloseTabsNoLongerRead"/>).
    /// </summary>
    private void CloseTabsAfterBackgroundRemoval(IReadOnlyList<MailMessageSummary> gone)
    {
        foreach (var tab in TabsOf(gone)) tab.IsMessageGone = true;
        CloseTabsNoLongerRead();
    }

    /// <summary>Closes each tab whose message has gone and is not on show. The window asks after a change of tab.</summary>
    internal void CloseTabsNoLongerRead()
    {
        var closing = OpenTabs.OfType<MessageTabViewModel>().Where(t => t.IsMessageGone && !IsOnShow(t)).ToList();
        CloseTabsOf(closing.ConvertAll(t => t.Summary), pageClosed: false);
    }

    private List<MessageTabViewModel> TabsOf(IReadOnlyList<MailMessageSummary> messages) =>
        OpenTabs.OfType<MessageTabViewModel>().Where(t => messages.Any(m => IsSameMessage(m, t.Summary))).ToList();

    /// <summary>
    /// True when taking <paramref name="leaving"/> away changes nothing in a grouped view or the calendar, as with
    /// a tab's message from another folder. A grouped view takes focus only when its groups change, so focus would
    /// be left in the page that closed. The command then asks for it with <see cref="MessagePanelFocusRequested"/>.
    /// </summary>
    private bool LeavesTheListAsItIs(IReadOnlyList<MailMessageSummary> leaving) =>
        (ViewMode != ViewMode.Messages || IsCalendarView) && !leaving.Any(Messages.Contains);

    /// <summary>True when the flat list has no row left to land on. A grouped view's rebuild puts focus on its empty
    /// tree; asking as well would first focus the row that is going.</summary>
    private bool LeavesNoRow(IReadOnlyList<MailMessageSummary> leaving) =>
        ViewMode == ViewMode.Messages && Messages.All(leaving.Contains);

    /// <summary>
    /// Activates the permanent message-list tab (Tab mode), revealing the message list while
    /// leaving any open message tabs in the strip. Returns false when there is no message-list
    /// tab (i.e. not in Tab mode).
    /// </summary>
    public bool ActivateMessageListTab()
    {
        var listTab = OpenTabs.OfType<MessageListTabViewModel>().FirstOrDefault();
        if (listTab == null) return false;
        ActiveTab = listTab;
        return true;
    }

    public void ActivateNextTab()
    {
        var messageTabs = OpenTabs.OfType<MessageTabViewModel>().ToList();
        if (messageTabs.Count == 0) return;
        var cur = ActiveTab as MessageTabViewModel;
        var idx = cur == null ? 0 : (messageTabs.IndexOf(cur) + 1) % messageTabs.Count;
        ActiveTab = messageTabs[idx];
        Announce(StringsHelper.Format(Strings.MainVm_TabPosition, idx + 1, messageTabs.Count, ActiveTab.Title));
    }

    public void ActivatePrevTab()
    {
        var messageTabs = OpenTabs.OfType<MessageTabViewModel>().ToList();
        if (messageTabs.Count == 0) return;
        var cur = ActiveTab as MessageTabViewModel;
        var idx = cur == null ? messageTabs.Count - 1
                              : (messageTabs.IndexOf(cur) - 1 + messageTabs.Count) % messageTabs.Count;
        ActiveTab = messageTabs[idx];
        Announce(StringsHelper.Format(Strings.MainVm_TabPosition, idx + 1, messageTabs.Count, ActiveTab.Title));
    }

    public void ActivateTabByIndex(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > OpenTabs.Count) return;
        ActiveTab = OpenTabs[oneBasedIndex - 1];
    }

    public void ActivateLastTab()
    {
        if (OpenTabs.Count == 0) return;
        ActiveTab = OpenTabs[^1];
    }

    public void MoveTabLeft()
    {
        if (ActiveTab is not MessageTabViewModel) return;
        var idx = OpenTabs.IndexOf(ActiveTab);
        // Don't move before the message list tab (always index 0 in Tab mode).
        var minIdx = OpenTabs.OfType<MessageListTabViewModel>().Any() ? 1 : 0;
        if (idx <= minIdx) return;
        OpenTabs.Move(idx, idx - 1);
        Announce(StringsHelper.Format(Strings.MainVm_TabMoved, idx));
    }

    public void MoveTabRight()
    {
        if (ActiveTab is not MessageTabViewModel) return;
        var idx = OpenTabs.IndexOf(ActiveTab);
        if (idx < 0 || idx >= OpenTabs.Count - 1) return;
        OpenTabs.Move(idx, idx + 1);
        Announce(StringsHelper.Format(Strings.MainVm_TabMoved, idx + 2));
    }

    public void CloseAllOtherTabs()
    {
        if (ActiveTab == null || OpenTabs.Count <= 1) return;
        var toClose = OpenTabs.Where(t => t != ActiveTab && t is not MessageListTabViewModel).ToList();
        if (toClose.Count == 0) return;
        using (OpenTabs.BeginBatchScope())
            foreach (var t in toClose) OpenTabs.Remove(t);
        OnPropertyChanged(nameof(ShowTabStrip));
    }

    /// <summary>
    /// Raised to ask MainWindow to promote the given tab to a new MessageWindow.
    /// </summary>
    public event Action<MessageTabViewModel>? TabPromoteToWindowRequested;

    public void PromoteActiveTabToWindow()
    {
        if (ActiveTab is not MessageTabViewModel msgTab) return;
        TabPromoteToWindowRequested?.Invoke(msgTab);
    }

    // ── Message-list tab (Tab mode) ───────────────────────────────────────────────

    /// <summary>
    /// Ensures the permanent message-list tab is first in OpenTabs when Tab mode is active.
    /// No-op in ReadingPane or Window mode, and no-op if the tab already exists.
    /// </summary>
    public void EnsureMessageListTab()
    {
        if (MessageOpenMode != MessageOpenMode.Tab) return;
        if (OpenTabs.OfType<MessageListTabViewModel>().Any()) return;

        var tab = new MessageListTabViewModel();
        OpenTabs.Insert(0, tab);
        if (ActiveTab == null) ActiveTab = tab;
        OnPropertyChanged(nameof(ShowTabStrip));
    }

    /// <summary>Removes the message-list tab when leaving Tab mode.</summary>
    private void RemoveMessageListTab()
    {
        var tab = OpenTabs.OfType<MessageListTabViewModel>().FirstOrDefault();
        if (tab == null) return;
        OpenTabs.Remove(tab);
        if (ActiveTab == tab)
        {
            ActiveTab     = OpenTabs.Count > 0 ? OpenTabs[0] : null;
            IsMessageOpen = false;
            MessageDetail = null;
        }
        OnPropertyChanged(nameof(ShowTabStrip));
    }

    /// <summary>When true the app was launched with --online: all folder/message data is fetched
    /// live from IMAP and nothing is read from or written to the local SQLite cache.</summary>
    public bool OnlineMode { get; }

    public MainViewModel(
        IMailService imap,
        IAccountService accountService,
        ICredentialService credentials,
        ILocalStoreService localStore,
        IOAuthService oauthService,
        ISyncService syncService,
        IConfigService configService,
        ICommandRegistry commandRegistry,
        IViewService viewService,
        IRuleService ruleService,
        ISendMailService smtpService,
        bool onlineMode = false,
        IFlagService? flagService = null,
        ICalendarService? calendarService = null,
        IChangeNotifier? changeNotifier = null,
        IUpdateCheckService? updateCheckService = null,
        IUiDispatcher? uiDispatcher = null,
        IThemeService? themeService = null,
        INotificationService? notificationService = null,
        IContactSyncService? contactSyncService = null,
        IGraphCalendarSyncService? graphCalendarSyncService = null,
        ConnectionTruthProbe? truthProbe = null,
        IScreenshotCaptureService? screenshotCapture = null,
        IRowLayoutService? rowLayoutService = null,
        IWatchService? watchService = null,
        IFolderViewStateService? folderViewState = null,
        IOutboxService? outboxService = null,
        IConnectivityService? connectivity = null,
        ISoundService? soundService = null,
        IClipboardService? clipboard = null,
        ClipboardStaging? clipboardStaging = null,
        OpenedMessageService? openedMessages = null,
        ISoundGalleryService? soundGallery = null,
        ReadStateLedger? readStates = null)
    {
        _readStates = readStates ?? new ReadStateLedger();
        _openedMessages = openedMessages;
        _soundGallery = soundGallery;
        _sounds = soundService;
        _clipboard = clipboard;
        _clipboardStaging = clipboardStaging;
        _folderViewState = folderViewState;
        _outbox = outboxService;
        _connectivity = connectivity;
        SubscribeConnectivity();
        if (_outbox != null)
        {
            _outbox.Changed        += OnOutboxChanged;
            _outbox.FlushCompleted += OnOutboxFlushCompleted;
        }
        _watchService = watchService;
        _rowLayoutService = rowLayoutService;
        _truthProbe = truthProbe;
        _screenshotCapture = screenshotCapture;
        if (_screenshotCapture != null)
            _screenshotCapture.EnabledChanged += OnScreenshotCaptureEnabledChanged;
        _imap            = imap;
        _ui              = uiDispatcher ?? new WpfUiDispatcher();
        _changeNotifier  = changeNotifier;
        _accountService  = accountService;
        _credentials     = credentials;
        _localStore      = localStore;
        _oauthService    = oauthService;
        _syncService     = syncService;
        _configService   = configService;
        _commandRegistry = commandRegistry;
        _viewService     = viewService;
        _ruleService     = ruleService;
        _smtp            = smtpService;
        _flagService          = flagService;
        _calendarService      = calendarService;
        _updateCheckService   = updateCheckService;
        _themeService         = themeService;
        _notifications        = notificationService;
        _contactSync          = contactSyncService;
        _graphCalendarSync    = graphCalendarSyncService;
        OnlineMode            = onlineMode;

        var cfg = _configService.Load();
        _readAsPlainText = cfg.ReadAsPlainText;
        _muteSounds = cfg.MuteSounds;
        _previewLines = cfg.PreviewLines;
        _showPreview = _previewLines > 0;
        _syncDays = cfg.SyncDays;
        _offlineBodyDays = cfg.EffectiveOfflineBodyDays;
        _offlineBodyAllFolders = cfg.OfflineBodyAllFolders;
        _syncService.OfflineBodyPassCompleted += OnOfflineBodyPassCompleted;
        _syncService.OfflineBodyProgressChanged += OnOfflineBodyProgress;
        _syncService.SenderEmailBackfillProgressChanged += OnSenderEmailBackfillProgress;
        _syncService.SenderEmailBackfillEnded += OnSenderEmailBackfillEnded;
        _viewMode = ConfigModel.ParseViewMode(cfg.ViewMode);
        _listDensity = cfg.AppearanceListDensity == "compact" ? "compact" : "comfortable";
        MessageOpenMode = cfg.Windowing.MessageOpenMode;
        EnsureMessageListTab();
        _activeSort = ConfigModel.ParseSort(cfg.Sort);
        _rememberViewPerFolder = cfg.RememberViewPerFolder;
        _defaultListState      = DefaultListStateFrom(cfg);
        _announceFlagStatus = cfg.AnnounceFlagStatus;
        // Before the first tree is built, so the arranged tree shows from the first paint (#1058).
        _folderTreeOrderStored = FolderTreeOrder.Parse(cfg.FolderTreeOrder);

        // Calendar — only when a calendar service is wired (skipped in tests).
        if (_calendarService != null)
        {
            // The accounts provider is deferred (evaluated when the editor opens) because the
            // account list loads after this constructor. Server calendars the app can write to:
            // Microsoft (Graph backend) accounts and Google-signed-in accounts (Gmail mail is
            // IMAP — the identity provider, not the mail backend, is what makes calendar push
            // possible, mirroring calendar sync eligibility). Plain IMAP/password accounts have
            // no server calendar and are excluded.
            CalendarVm = new CalendarViewModel(_calendarService, onlineMode, cfg.ShowDeclinedEvents,
                                               cfg.CalendarListShowFieldLabels,
                                               _graphCalendarSync,
                                               () => Accounts.Where(IsCalendarPushAccount).ToList(),
                                               () => Accounts.ToList(),
                                               // Each account's calendars feed the save-target picker, so
                                               // every calendar the user can write to is its own target.
                                               () => _calendarSources,
                                               // Meeting invitations (#866): reported for the servers that
                                               // send them, emailed from the account where none does.
                                               _graphCalendarSync is null
                                                   ? null
                                                   : new CalendarInvitationService(_graphCalendarSync, _smtp, _credentials));
            _defaultCalendarSource = cfg.DefaultCalendarSource ?? string.Empty;
            CalendarVm.DefaultCalendar = DefaultCalendarFilter;
            RemindersEnabled = cfg.CalendarReminders;
            ReminderLeadMinutes = cfg.CalendarReminderMinutes;
            StartReminderTimer();
            // Keeps the View Mode menu's check mark on the calendar slice actually in effect,
            // whichever way the user switched (menu, hotkey, or drilling into a month cell).
            CalendarVm.PropertyChanged += OnCalendarVmPropertyChanged;
        }

        RebuildViewModeOptions();

        _syncService.FolderSynced    += OnFolderSynced;
        _syncService.MessagesRemoved += OnMessagesRemoved;
        _syncService.FolderReadStatesReconciled += OnFolderReadStatesReconciled;
        _syncService.AttachmentFlagsFound += OnAttachmentFlagsFound;
        _syncService.RulesApplied    += OnRulesApplied;
        if (_changeNotifier != null)
        {
            _changeNotifier.InboxNewMailDetected += OnInboxNewMailDetected;
            _changeNotifier.InboxMessagesRemoved += OnInboxMessagesRemoved;
        }
        if (_flagService != null)
        {
            _onFlagDefinitionsChanged = (_, _) =>
            {
                if (_flagRefreshDeferred) { _flagRefreshPending = true; return; }
                _ = OnFlagDefinitionsChangedAsync();
            };
            _flagService.FlagDefinitionsChanged += _onFlagDefinitionsChanged;
        }
        if (_rowLayoutService != null)
        {
            // Saved on every mutation in the Message List Fields window, so rows re-speak while
            // it is still open — the user hears the new order without closing anything.
            _onRowLayoutsChanged = (_, _) => ReloadRowSpeech();
            _rowLayoutService.LayoutsChanged += _onRowLayoutsChanged;
            ReloadRowSpeech();
        }

        // #31: subscribe the initial account collection so ResolveAccountById reflects add/remove even
        // before the first LoadAccountList reassigns it (which re-subscribes the new instance).
        OnAccountsChanged(Accounts);

        // Load saved views and register their commands before the UI is shown.
        LoadSavedViews();
        RegisterCommands(commandRegistry);
        RegisterThemeCommands();
        UpdateRulesStatusText();
    }

    /// <summary>
    /// Set by the composition root to bind each account to its mail backend (IMAP or Graph) in the
    /// router before the account is connected. Invoked for every account on load/refresh, so accounts
    /// added at runtime via <see cref="RefreshAccountList"/> are registered to the correct backend.
    /// </summary>
    public Action<AccountModel>? RegisterAccountBackend { get; set; }

    /// <summary>
    /// #529 step 4: the Account Manager just converted an account to the Graph backend (it flipped its
    /// own copy, persisted the <see cref="AccountModel.GraphConversionPending"/> marker, and purged the
    /// local cache). Bring THIS window's live copy in line so nothing re-syncs the account over IMAP this
    /// session: disconnect the IMAP session, flip our copy to Graph, seed the in-session rule-refire
    /// baseline (so the Graph re-download does not run client rules over the pre-existing mail — the #454
    /// safeguard, matching the startup seed), and rebind the router to the Graph backend. The normal sync
    /// then re-downloads the account over Graph. The marker clear and folder-reference remap are the
    /// follow-up; the marker keeps it crash-safe until then.
    /// </summary>
    public async Task OnAccountConvertedToGraphAsync(Guid accountId)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null) return;

        // Best effort — the IMAP session may already be down; either way stop it before rebinding.
        try { await _imap.DisconnectAsync(accountId); } catch { }

        account.GraphConversionPending = true;
        account.BackendKind = BackendKind.MicrosoftGraph;
        _syncService.SeedRebuildBaseline([accountId]);
        RegisterAccountBackend?.Invoke(account);

        // Drop this account's cached folder models. They are the pre-convert IMAP list — the purge
        // cleared only the SQLite rows — and their FullNames are IMAP paths, which are not valid Graph
        // folder ids. Left in place they draw a tree of folders that no longer resolve, so selecting
        // one lands on nothing. Assigning the cache directly rather than calling SetCachedFolders,
        // which would also mark the account connected (it is not — the IMAP session just went down and
        // Graph has not connected yet) and skip an empty write anyway.
        //
        // The tree is deliberately NOT rebuilt here: this runs inside the Account Manager's modal
        // message loop, and rebuilding parent-window UI from there is exactly the re-entrancy the
        // modal-dialog rule forbids. RefreshAccountList rebuilds from this cache the moment the dialog
        // closes, and FinishGraphConversionAsync refills it with the real Graph folders when they land.
        _cachedFolders[accountId] = [];

        // Drive the re-download + folder-reference remap + marker clear in the background so the convert
        // returns promptly. If the app closes before it finishes, the persisted marker makes startup
        // resume it (see StartBackgroundSyncAsync).
        FinishGraphConversionAsync(accountId, CancellationToken.None).LogFaults("FinishGraphConversion");
    }

    /// <summary>
    /// #529 step 4: completes a conversion — connect the now-Graph account, force its Inbox to sync so the
    /// rule-refire baseline is consumed, remap the account's folder-referencing settings to the new Graph
    /// folder ids (§5.2), and finally clear the <see cref="AccountModel.GraphConversionPending"/> marker.
    /// Runs both from the in-session handoff and from the startup crash-resume; idempotent — a re-run
    /// re-connects and re-syncs harmlessly, and it no-ops once the marker is clear.
    /// </summary>
    private async Task FinishGraphConversionAsync(Guid accountId, CancellationToken ct)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null || !account.GraphConversionPending) return;

        // One finisher per account. Converting while the startup sweep is still running reaches this
        // twice for the same account: the in-session handoff fires immediately, and StartBackgroundSyncAsync's
        // resume loop then sees the same live AccountModel still carrying the marker when SyncAllAccountsAsync
        // returns. Both would connect and force-sync the same Inbox concurrently. Dropping the second is
        // right rather than merely cheaper — the first is already driving the account to the same end state,
        // and if it fails the marker survives for the next launch either way.
        lock (_graphConversionsInFlight)
        {
            if (!_graphConversionsInFlight.Add(accountId)) return;
        }

        try
        {
            await FinishGraphConversionCoreAsync(account, accountId, ct);
        }
        finally
        {
            lock (_graphConversionsInFlight) _graphConversionsInFlight.Remove(accountId);
        }
    }

    /// <summary>Accounts with a <see cref="FinishGraphConversionAsync"/> already running, so the
    /// in-session handoff and the startup resume loop cannot both drive the same one (#529 step 4).</summary>
    private readonly HashSet<Guid> _graphConversionsInFlight = [];

    /// <summary>
    /// Rewrites a converted account's folder references — move-to-folder rules, saved views, the startup folder —
    /// against its Graph folders, and saves what changed. Returns false when the rules couldn't be read (#700):
    /// the saved views and settings are remapped and saved anyway, the rules are left alone, and the caller keeps
    /// the conversion marker so the rules get this remap at a later launch. Reading them as none, as this once
    /// did, saved that empty list over them whenever a view or setting needed remapping. Running the remap again
    /// over views already done is harmless (the remapper keeps an already-remapped reference).
    /// </summary>
    internal bool RemapFolderReferencesAfterConversion(
        Guid accountId, IReadOnlyList<MailFolderModel> graphFolders, out FolderReferenceRemapper.Report report)
    {
        List<MailRule>? rules;
        try { rules = _ruleService.LoadRules(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rules = null; }
        var views = _viewService.Load();
        var cfg = _configService.Load();
        // Hidden (#963) and favorite (#1056) folders hold IMAP paths until now; rewrite them to the
        // Graph ids too.
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        report = FolderReferenceRemapper.Remap(accountId, graphFolders, rules ?? [], views, cfg,
                                               account?.HiddenFolders, account?.FavoriteFolders);
        if (report.AnythingChanged)
        {
            if (rules is not null) _ruleService.SaveRules(rules);
            _viewService.Save(views);
            _configService.Save(cfg);
        }
        if (report.HiddenFoldersChanged || report.FavoriteFoldersChanged)
        {
            _accountService.SaveAccounts([.. Accounts]);
            BuildFolderTree();
        }
        return rules is not null;
    }

    /// <summary>The body of <see cref="FinishGraphConversionAsync"/>, which owns the one-at-a-time guard.</summary>
    private async Task FinishGraphConversionCoreAsync(AccountModel account, Guid accountId, CancellationToken ct)
    {
        // Connect the Graph account and take the folders it returns DIRECTLY, never a read-back through
        // _cachedFolders. The remap has to run against folders this account genuinely exposes now: a
        // transient no-folders connect must retry next launch rather than remap against whatever the
        // cache happens to hold. (The handoff clears that cache of its pre-convert IMAP models, but the
        // startup-resume path does not go through the handoff, so this cannot rely on it being empty.)
        // One connect per account at a time (#1137), owned from claim to release by WithConnectClaimAsync.
        // The account list says what the connect found, either way (this path once never did, so a
        // failed Graph connect left the row saying whatever it said before the conversion), unless the
        // account was removed or its settings changed meanwhile.
        var (claimed, folders) = await WithConnectClaimAsync(accountId, async claim =>
        {
            List<MailFolderModel>? found = null;
            try { found = (await ConnectOneAccountAsync(claim.Account)).Folders; }
            catch (Exception ex) { LogService.Log($"Conversion of {account.AccountLabel}: connect", ex); }
            var applied = false;
            _ui.Invoke(() =>
            {
                lock (_connectApplyGate)
                {
                    try
                    {
                        applied = ClaimIsCurrent(claim);
                        if (applied) ApplyClaimedResult(claim, found, "graph-conversion", rebuildTree: false);
                    }
                    catch (Exception ex)
                    {
                        applied = false;
                        LogService.Log($"Conversion of {account.AccountLabel}: apply the connect", ex);
                    }
                }
            });
            return applied ? found : null;
        });
        if (!claimed)
        {
            // Another path is connecting it: finish when that connect's claim is released
            // (ReleaseConnectClaim), not at the next launch. If it was released in the meantime,
            // finish now.
            var retryNow = false;
            _ui.Invoke(() =>
            {
                if (ConnectInFlight(accountId)) _conversionWaitingForClaim.Add(accountId);
                else retryNow = Accounts.Any(a => a.Id == accountId);
            });
            LogService.Log($"Conversion of {account.AccountLabel} to Microsoft 365: another connect is in flight; finishing when it is done.");
            if (retryNow)
                _ui.Post(() => FinishGraphConversionAsync(accountId, CancellationToken.None)
                    .LogFaults("FinishGraphConversion after another connect finished"));
            return;
        }
        if (folders is not { Count: > 0 }) return;   // cached by ApplyClaimedResult when there were any
        var graphFolders = folders;

        // Force an Inbox sync so its rule-refire baseline is consumed BEFORE the marker clears (client
        // rules only ever run on the Inbox, so it is the one that matters). No Inbox exposed yet → do NOT
        // clear the marker; retry next launch, because clearing without a baselined Inbox and then crashing
        // would leave the next launch re-firing rules over the pre-existing mail (#454, §5.3).
        var inbox = graphFolders.FirstOrDefault(f => f.Kind == SpecialFolderKind.Inbox);
        if (inbox is null) return;
        await _syncService.SyncFolderFullAsync(account, inbox, ct);

        // Remap folder-referencing settings now that the Graph folders exist.
        if (!RemapFolderReferencesAfterConversion(accountId, graphFolders, out var report))
        {
            // The marker stays: the rules still need this remap, at a later launch once rules.json can be read (#700).
            // Say what did change — saved views, the startup folder — when it changes. A later launch finds those
            // already done and has nothing new to say, so this is heard once, not at every launch.
            var changed = report.Summary();
            var logged = report.LogText();
            LogService.Log($"Conversion of {account.AccountLabel} to Microsoft 365 is waiting for its client-side rules, which can't be read."
                           + (logged.Length > 0 ? $" Already updated: {logged}." : string.Empty));
            if (changed.Length > 0)
                Announce(StringsHelper.Format(Strings.MainVm_ConvertedExceptRules, account.AccountLabel, changed),
                         AnnouncementCategory.Result);
            return;
        }

        // Clear the marker — resolve the CURRENT instance (a reload may have replaced it) and persist.
        var current = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (current != null)
        {
            current.GraphConversionPending = false;
            _accountService.SaveAccounts([.. Accounts]);
        }

        var summary = report.Summary();
        Announce(
            summary.Length > 0
                ? StringsHelper.Format(Strings.MainVm_ConversionFinishedWithSummary, account.AccountLabel, summary)
                : StringsHelper.Format(Strings.MainVm_ConversionFinished, account.AccountLabel),
            AnnouncementCategory.Result);
    }

    public void LoadAccountList(List<AccountModel>? preloaded = null)
    {
        var accounts = preloaded ?? _accountService.LoadAccounts();

        // Carry live connection state across the reload.
        //
        // These AccountModel objects are rebuilt from accounts.json, and IsConnected / TotalUnread
        // are runtime state that is deliberately never persisted — so every reloaded account arrives
        // reporting "disconnected" regardless of what its backend is actually doing. Replacing the
        // Accounts collection then makes every account in the list read as disconnected at once.
        //
        // That is the whole "adding an account disconnects the others" symptom. Nothing disconnects:
        // the pools, the IDLE watchers and the sockets are untouched (the journal shows
        // watchers-reconciled stopping=0 across an add), and RefreshAccountList deliberately skips
        // reconnecting accounts that are already healthy — so nothing ever sets IsConnected back to
        // true for them, and the false status sticks until the next restart.
        //
        // This was invisible to the status instrumentation because the state is lost by object
        // replacement, not by assignment. See docs/planning/connection-drop-diagnostics.md. Since
        // #1137 the row's IsConnected is not carried from the old object at all: it is re-derived
        // from the connected set (ReconcileConnectionStateAfterReload), which survives the reload.
        // Not ToDictionary: a duplicated id in accounts.json would throw, turning a tolerable data
        // oddity into a UI-thread crash on every Manage Accounts close. Last one wins, as before.
        var previous = new Dictionary<Guid, AccountModel>();
        foreach (var existing in Accounts) previous[existing.Id] = existing;

        var carried = 0;
        var reconfigured = new HashSet<Guid>();
        foreach (var account in accounts)
        {
            if (!previous.TryGetValue(account.Id, out var prior)) continue;

            // Only carry status when the connection itself is unchanged. If the user just edited the
            // host, port, login or security settings, the pooled connections are for the OLD server:
            // reporting "connected" would vouch for a connection that no longer matches the account.
            // Forgetting it is both honest and useful — out of the connected set, it is in
            // AccountsNeedingConnect, so the reconnect pass actually re-establishes it.
            if (!SameConnectionIdentity(prior, account))
            {
                reconfigured.Add(account.Id);
                continue;
            }

            account.TotalUnread = prior.TotalUnread;
            carried++;
        }

        foreach (var account in accounts)
            RegisterAccountBackend?.Invoke(account);
        Accounts = new ObservableCollection<AccountModel>(accounts);
        ReconcileConnectionStateAfterReload(previous, accounts, reconfigured);

        // An account deleted while it was showing disconnected never receives a NoteConnected call,
        // so its verification loop would otherwise keep probing a mailbox the user has removed.
        _truthProbe?.RetainOnly(accounts.Select(a => a.Id));

        // The status bar's rule count leaves out rules on shared mailboxes (#678), which it can only tell
        // apart once the accounts are known; the count made in the constructor ran before they loaded.
        UpdateRulesStatusText();
        // Whether Create Rule from Message is offered can change under an unmoved selection too.
        CreateRuleFromMessageCommand.NotifyCanExecuteChanged();

        if (previous.Count > 0)
        {
            var carriedCount = carried;
            ConnectionJournal.Record(
                ConnectionEventKind.Status, "-", "-", "accounts-reloaded",
                () => $"rebuilt {accounts.Count} account object(s) from disk; " +
                      $"carried live status for {carriedCount}; " +
                      $"{accounts.Count - carriedCount} new, removed or reconfigured");
        }
    }

    /// <summary>
    /// Whether two snapshots of an account describe the same server connection. Used to decide
    /// whether live connection status may be carried across a reload — a changed host, port, login
    /// or security setting means the existing connections no longer belong to this account.
    /// </summary>
    private static bool SameConnectionIdentity(AccountModel left, AccountModel right) =>
        left.BackendKind == right.BackendKind &&
        left.Username == right.Username &&
        left.LoginUsername == right.LoginUsername &&
        left.AuthType == right.AuthType &&
        // The INCOMING leg, whichever protocol serves it: reading the IMAP fields directly missed a
        // repointed POP3 account entirely (its IMAP fields never change), so live "connected" status
        // was carried over to a connection that no longer existed.
        left.IncomingHost == right.IncomingHost &&
        left.IncomingPort == right.IncomingPort &&
        left.IncomingUseSsl == right.IncomingUseSsl &&
        left.RequireStartTls == right.RequireStartTls &&
        left.IncomingAcceptInvalidCert == right.IncomingAcceptInvalidCert;

    // ── Account order ─────────────────────────────────────────────────────────────
    //
    // There is no ordering field on AccountModel: the order IS the array order in accounts.json,
    // and every consumer reads it straight through — the account list, the folder tree's account
    // roots, the calendar's per-account sources, and the compose window's From picker, which
    // re-reads the file rather than sharing this collection. So one Move plus one SaveAccounts is
    // the whole feature; nothing else has to be told.

    /// <summary>Moves the account one place up the list. Returns the sentence the View reports.</summary>
    public string MoveAccountUp(AccountModel? account) => MoveAccountBy(account, -1);

    /// <summary>Moves the account one place down the list. Returns the sentence the View reports.</summary>
    public string MoveAccountDown(AccountModel? account) => MoveAccountBy(account, +1);

    /// <summary>Moves the account to the top of the list. Returns the sentence the View reports.</summary>
    public string MoveAccountToStart(AccountModel? account) => MoveAccount(account, 0);

    /// <summary>Moves the account to the bottom of the list. Returns the sentence the View reports.</summary>
    public string MoveAccountToEnd(AccountModel? account) => MoveAccount(account, Accounts.Count - 1);

    /// <summary>
    /// Moves <paramref name="account"/> to <paramref name="target"/> and persists the new order.
    /// The sentence names the account it is now next to rather than a position number: "moved above
    /// Work" is what tells someone arrowing the list what actually happened, where "moved to
    /// position 2" makes them count.
    /// </summary>
    private string MoveAccountBy(AccountModel? account, int delta)
    {
        var from = account == null ? -1 : Accounts.IndexOf(account);
        return from < 0 ? Strings.MainVm_SelectAccountFirst : MoveAccount(account, from + delta);
    }

    private string MoveAccount(AccountModel? account, int target)
    {
        if (account == null) return Strings.MainVm_SelectAccountFirst;

        var from = Accounts.IndexOf(account);
        if (from < 0) return Strings.MainVm_SelectAccountFirst;
        if (Accounts.Count < 2) return Strings.MainVm_OnlyOneAccount;

        if (target < 0)                return Strings.MainVm_AccountAlreadyFirst;
        if (target >= Accounts.Count)  return Strings.MainVm_AccountAlreadyLast;
        if (target == from)
            return from == 0 ? Strings.MainVm_AccountAlreadyFirst
                             : Strings.MainVm_AccountAlreadyLast;

        Accounts.Move(from, target);
        _accountService.SaveAccounts([.. Accounts]);

        // Both the flat Folders list and the tree's account roots are built from Accounts in
        // order, so both have to be rebuilt to follow — the same pair the account-delete path
        // rebuilds. MergeFolderNodes re-sequences the live tree nodes in place, so nothing the user
        // has expanded — or has keyboard focus on — is thrown away (#719).
        RebuildFolderListFromCache();

        var moved = target < from;
        var neighbour = moved ? Accounts[target + 1] : Accounts[target - 1];
        return moved
            ? StringsHelper.Format(Strings.MainVm_AccountMovedAbove, neighbour.AccountLabel)
            : StringsHelper.Format(Strings.MainVm_AccountMovedBelow, neighbour.AccountLabel);
    }

    // ── Saved-views lifecycle ─────────────────────────────────────────────────────

    /// <summary>Loads views from disk and registers a command for each one.</summary>
    private void LoadSavedViews()
    {
        var views = _viewService.Load();
        SavedViews = new ObservableCollection<SavedView>(views);
        RegisterViewCommands();
    }

    /// <summary>
    /// Called by the code-behind after the View Manager dialog closes with changes.
    /// Reloads views from disk, refreshes commands, and rebuilds the folder tree.
    /// </summary>
    public void UpdateSavedViews()
    {
        var views = _viewService.Load();
        SavedViews = new ObservableCollection<SavedView>(views);
        RegisterViewCommands();
        BuildFolderTree();
        // An edited view can now cover only a shared mailbox, or no longer (#678).
        UpdateRulesStatusText();
        SavedViewsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Registers (or re-registers) one command per saved view.</summary>
    private void RegisterViewCommands()
    {
        // Remove any commands from previous view registrations.
        var stale = _commandRegistry.GetAll()
            .Where(c => c.Id.StartsWith("view.saved.", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id)
            .ToList();
        foreach (var id in stale)
            _commandRegistry.Unregister(id);

        foreach (var view in SavedViews)
            RegisterOneViewCommand(view);

        // Sweep orphan view.saved.* entries from hotkeys.json. These accumulate when a
        // view is deleted (or views.json is lost) but the binding survives in the config
        // — they used to swallow the keypress in FindByGesture and now also crowd out the
        // gesture conflict detection in the View Manager dialog.
        PruneOrphanHotkeys();
    }

    private void PruneOrphanHotkeys()
    {
        var orphans = _commandRegistry.GetOrphanOverrideCommandIds();
        if (orphans.Count == 0) return;

        var cfg = _configService.Load();
        var before = cfg.CustomHotkeys.Count;
        cfg.CustomHotkeys.RemoveAll(h =>
            orphans.Contains(h.CommandId, StringComparer.OrdinalIgnoreCase) &&
            // Only prune our own view bindings — never touch user overrides for built-in commands
            // (the user might have an override for a command that isn't registered yet during a
            // mid-startup window).
            h.CommandId.StartsWith("view.saved.", StringComparison.OrdinalIgnoreCase));

        if (cfg.CustomHotkeys.Count == before) return;

        _configService.Save(cfg);
        _commandRegistry.ApplyUserOverrides(cfg.CustomHotkeys);
        LogService.Debug($"Pruned {before - cfg.CustomHotkeys.Count} orphan view hotkey binding(s).");
    }

    private void RegisterOneViewCommand(SavedView view)
    {
        var commandId = $"view.saved.{view.Id}";
        var cfg       = _configService.Load();
        var binding   = cfg.CustomHotkeys.FirstOrDefault(h => h.CommandId == commandId);
        // A "no key" override (#1044) means no key at all, not the view's own hotkey.
        var gesture   = binding?.IsNoKey == true ? null : binding?.Gesture ?? view.Hotkey;

        Key defaultKey         = Key.None;
        ModifierKeys defaultMods = ModifierKeys.None;
        if (!string.IsNullOrEmpty(gesture))
            _ = GestureHelper.TryParse(gesture, out defaultKey, out defaultMods);

        // Capture the ID (not the SavedView reference) to avoid closure-captures
        // that would break if the collection is replaced.
        var capturedId = view.Id;
        _commandRegistry.Register(new CommandDefinition(
            id:               commandId,
            category:         Strings.Commands_CategoryViews,
            title:            view.Name,
            execute:          () => _ = ApplyViewByIdAsync(capturedId, allFolders: false),
            defaultKey:       defaultKey,
            defaultModifiers: defaultMods));
    }

    // ── Theme commands ────────────────────────────────────────────────────────────

    /// <summary>Raised when the user invokes "Manage themes"; the View opens the Theme Manager.</summary>
    public event EventHandler? ThemeManagerRequested;

    /// <summary>
    /// Registers (or re-registers) the theme commands: manager, cycle, and one
    /// hotkey-assignable apply command per available theme (like view.saved.{id}).
    /// Called at startup and again after the Theme Manager closes with changes.
    /// </summary>
    public void RegisterThemeCommands()
    {
        if (_themeService is null) return;

        var stale = _commandRegistry.GetAll()
            .Where(c => c.Id.StartsWith("theme.", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id)
            .ToList();
        foreach (var id in stale)
            _commandRegistry.Unregister(id);

        _commandRegistry.Register(new CommandDefinition(
            id: "theme.manager.open", category: Strings.Commands_CategorySettings, title: Strings.MainVm_CmdManageThemes,
            execute: () => ThemeManagerRequested?.Invoke(this, EventArgs.Empty)));

        _commandRegistry.Register(new CommandDefinition(
            id: "theme.next", category: Strings.Commands_CategorySettings, title: Strings.MainVm_CmdNextTheme,
            execute: () => CycleTheme(+1)));

        _commandRegistry.Register(new CommandDefinition(
            id: "theme.previous", category: Strings.Commands_CategorySettings, title: Strings.MainVm_CmdPreviousTheme,
            execute: () => CycleTheme(-1)));

        var cfg = _configService.Load();
        foreach (var theme in _themeService.GetAvailableThemes())
        {
            var commandId = $"theme.apply.{theme.Id}";
            var binding = cfg.CustomHotkeys.FirstOrDefault(h => h.CommandId == commandId);
            Key defaultKey = Key.None;
            ModifierKeys defaultMods = ModifierKeys.None;
            if (!string.IsNullOrEmpty(binding?.Gesture) && !binding.IsNoKey)   // "no key" (#1044) leaves it unbound
                _ = GestureHelper.TryParse(binding.Gesture, out defaultKey, out defaultMods);

            var capturedId = theme.Id;
            _commandRegistry.Register(new CommandDefinition(
                id: commandId,
                category: Strings.Commands_CategorySettings,
                title: StringsHelper.Format(Strings.MainVm_CmdTheme, theme.Name),
                execute: () => ApplyThemeById(capturedId),
                defaultKey: defaultKey,
                defaultModifiers: defaultMods));
        }
    }

    /// <summary>Applies a theme and persists the choice (the service never writes config).</summary>
    public void ApplyThemeById(string themeId)
    {
        if (_themeService is null) return;
        var resolvedBefore = _themeService.ResolvedTheme.Id;
        _themeService.ApplyTheme(themeId);
        Helpers.ThemePersistence.PersistConfiguredTheme(_themeService, _configService);

        // When the selection changes but the effective palette does not (e.g.
        // System → Parchment while the OS is in light mode), ThemeChanged never
        // fires and the window's handler stays silent — announce the switch here so
        // cycling always reports the new theme. ConfiguredThemeName (not the
        // resolved name) so cycling to System announces "System", not "Parchment".
        if (_themeService.ResolvedTheme.Id == resolvedBefore)
            Announce(StringsHelper.Format(Strings.MainVm_ThemeChanged, _themeService.ConfiguredThemeName), AnnouncementCategory.Status);
    }

    /// <summary>Steps to the next/previous theme in display order (System first, then built-ins, then user themes).</summary>
    private void CycleTheme(int direction)
    {
        if (_themeService is null) return;
        var themes = _themeService.GetAvailableThemes();
        if (themes.Count == 0) return;
        var index = 0;
        for (int i = 0; i < themes.Count; i++)
        {
            if (string.Equals(themes[i].Id, _themeService.ConfiguredThemeId, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        var next = themes[(index + direction + themes.Count) % themes.Count];
        ApplyThemeById(next.Id);
    }

    // ── View application ──────────────────────────────────────────────────────────

    [RelayCommand]
    private void SaveView() => SaveViewRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ManageViews() => ManageViewsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private async Task SelectViewAsync(string? viewIdString)
    {
        if (!Guid.TryParse(viewIdString, out var id)) return;
        await ApplyViewByIdAsync(id, allFolders: false);
    }

    private async Task ApplyViewByIdAsync(Guid viewId, bool allFolders)
    {
        _messagesShownFor = null;   // choosing a view is going somewhere; see SelectFolderAsync
        var view = SavedViews.FirstOrDefault(v => v.Id == viewId);
        if (view == null) return;
        await ApplyViewAsync(view, allFolders);
    }

    private async Task ApplyViewAsync(SavedView view, bool allFolders = false)
    {
        await ApplyViewStateAsync(view);

        if (view.Folders.Count == 0)
        {
            if (!string.IsNullOrEmpty(view.VirtualFolderKey))
            {
                // VirtualFolderKey is stored without the \x00 sentinel prefix.
                // Reconstruct the full sentinel name to look up the folder.
                var sentinelName  = "\x00" + view.VirtualFolderKey;
                var virtualFolder = Folders.FirstOrDefault(f =>
                    string.Equals(f.FullName, sentinelName, StringComparison.Ordinal))
                    ?? new MailFolderModel { FullName = sentinelName, DisplayName = view.Name };
                SelectedFolder = virtualFolder;
                await FetchVirtualAsync(virtualFolder);
                return;
            }
            // Legacy view (null key or pre-fix garbled key): default to All Mail and
            // patch the key so a future Save will persist the correct value.
            view.VirtualFolderKey = AllMailFolder.FullName.Substring(1); // "AllMail"
            SelectedFolder = AllMailFolder;
            await FetchVirtualAsync(AllMailFolder);
            return;
        }

        await ApplyViewFoldersAsync(view, allFolders);
    }

    /// <summary>
    /// Applies a saved view's presentation state — mode, filter, sort, flag filter, day limit — and
    /// clears search and open-message state. Split out of <see cref="ApplyViewAsync"/> so the startup
    /// path can adopt a view's state while loading its messages from the local store instead of the
    /// network (#516); everything here is pure VM state with no fetch of its own.
    /// </summary>
    private async Task ApplyViewStateAsync(SavedView view)
    {
        ActiveView = view;

        var state = ToListState(view);

        // Validate the flag filter id against current flag definitions before applying.
        // If the referenced flag has been deleted, treat it as no filter rather than
        // showing an empty list with no explanation.
        if (state.FlagFilterId != null && _flagService != null &&
            Guid.TryParse(state.FlagFilterId, out var flagGuid))
        {
            var defs = await _flagService.LoadFlagDefinitionsAsync();
            if (!defs.Exists(d => d.Id == flagGuid))
                state = state with { FlagFilterId = null };
        }

        // Apply the view's mode/filter/sort before clearing search so rebuild schedulers
        // triggered by the ViewMode change operate on the right data. Applying through
        // ApplyListState is what keeps the view from writing itself into the user's
        // preferences — see NoteListStateChanged.
        ApplyListState(state);

        SearchText     = string.Empty;
        IsSearchActive = false;
        MessageDetail  = null;
        IsMessageOpen  = false;
    }

    /// <summary>
    /// Selects and fetches the folder(s) a saved view covers. Assumes the view's presentation state
    /// has already been applied by <see cref="ApplyViewStateAsync"/>.
    /// </summary>
    private async Task ApplyViewFoldersAsync(SavedView view, bool allFolders)
    {
        bool multiFolder = view.Folders.Count > 1 || allFolders;

        if (!multiFolder)
        {
            // Single-folder view: navigate to the real folder so Refresh / sync work naturally.
            var vf = view.Folders[0];
            var realFolder = Folders.FirstOrDefault(f =>
                !f.IsHeader &&
                f.AccountId == vf.AccountId &&
                string.Equals(f.FullName, vf.FolderFullName, StringComparison.OrdinalIgnoreCase));

            if (realFolder != null)
            {
                SelectedFolder  = realFolder;
                SelectedAccount = Accounts.FirstOrDefault(a => a.Id == vf.AccountId) ?? SelectedAccount;
                await FetchFolderAsync();
                return;
            }
        }

        // Multi-folder view: use a view-sentinel as the selected folder.
        SelectedFolder = new MailFolderModel
        {
            FullName    = allFolders ? $"{ViewAllPrefix}{view.Id}" : $"{ViewPrefix}{view.Id}",
            DisplayName = view.Name,
        };
        await FetchViewFoldersAsync(view);
    }

    private async Task FetchViewFoldersAsync(SavedView view)
    {
        var expectedFolder = SelectedFolder;
        var loadVersion    = Interlocked.Increment(ref _folderLoadVersion);
        ClearMessagesUnlessReloading();
        StatusText = StringsHelper.Format(Strings.MainVm_LoadingName, view.Name);
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        try
        {
            if (!OnlineMode)
            {
                // ── Phase 1: show cache immediately ──────────────────────────────────
                var cached = new List<MailMessageSummary>();
                foreach (var vf in view.Folders)
                {
                    // Guard: skip any sentinel folder names accidentally stored in older views.
                    if (vf.FolderFullName.StartsWith('\x00')) continue;
                    var msgs = await _localStore.LoadFolderSummariesAsync(vf.AccountId, vf.FolderFullName);
                    cached.AddRange(msgs);
                }
                if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

                await ResolveFlagNamesAsync(cached);
                SetMessages(cached.OrderByDescending(m => m.Date));
                StatusText = cached.Count > 0
                    ? StringsHelper.Format(Strings.MainVm_CachedCheckingForNew, cached.Count)
                    : StringsHelper.Format(Strings.MainVm_LoadingName, view.Name);
                IsBusy = false;
            }

            // ── Phase 2: IMAP fetch ────────────────────────────────────────────────
            ct.ThrowIfCancellationRequested();
            IsBusy = true;
            var newMessages = new List<MailMessageSummary>();
            foreach (var vf in view.Folders)
            {
                if (vf.FolderFullName.StartsWith('\x00')) continue;
                ct.ThrowIfCancellationRequested();
                try
                {
                    List<MailMessageSummary> msgs;
                    if (OnlineMode)
                    {
                        msgs = _syncDays > 0
                            ? await _imap.GetMessagesSinceDateAsync(
                                vf.AccountId, vf.FolderFullName, DateTime.UtcNow.AddDays(-_syncDays), ct)
                            : await _imap.GetMessageSummariesAsync(vf.AccountId, vf.FolderFullName, 50000, ct);
                    }
                    else
                    {
                        var maxKey = await _localStore.GetMaxMessageKeyAsync(vf.AccountId, vf.FolderFullName);
                        if (maxKey == "0" && _syncDays > 0)
                            msgs = await _imap.GetMessagesSinceDateAsync(
                                vf.AccountId, vf.FolderFullName, DateTime.UtcNow.AddDays(-_syncDays), ct);
                        else
                        {
                            var initialCount = _configService.Load().InitialSyncCount;
                            msgs = await _imap.GetMessagesSinceAsync(
                                vf.AccountId, vf.FolderFullName, maxKey, initialCount, ct);
                        }
                    }
                    // Aggregate view — stamp each message with the stored view's plain folder name as a
                    // fallback; ApplyFolderDisplayNames below overwrites it with the account-qualified
                    // form for folders known to the cache (#423). Single-folder loads don't come here.
                    var shownFolder = FolderPaths.Shown(vf.FolderFullName, vf.FolderDisplayName, FoldersOf(vf.AccountId));
                    foreach (var m in msgs) m.FolderDisplayName = shownFolder;
                    newMessages.AddRange(msgs);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    LogService.Log($"ViewFolders fetch {vf.AccountDisplayName}/{vf.FolderDisplayName}", ex);
                }
            }
            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            // #423 (Kelly round 2): Phase 2 inserts via InsertMessageSorted (not SetMessages), so these
            // freshly-fetched rows must be account-qualified here too — otherwise a multi-account saved
            // view shows qualified cached rows next to unqualified fresh ones. Keeps the plain stamp
            // above as the miss fallback for folders not in the cache.
            ApplyFolderDisplayNames(newMessages);
            // Same reason, same rows: these bypass SetMessages, so the derived watch flag has to be
            // stamped here too or the newest rows speak no watch state while the cached ones do.
            StampWatchedFlags(newMessages);
            _readStates.BringUpToDate(newMessages);

            // A saved view can span folders (and Gmail copies), so key by global message identity
            // to collapse duplicate copies against what is already shown (issue #220).
            var existingById = Messages
                .ToDictionary(MessageDeduplicator.CollapseKeyFor, StringComparer.Ordinal);

            foreach (var msg in newMessages.OrderByDescending(m => m.Date))
            {
                if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;
                var key = MessageDeduplicator.CollapseKeyFor(msg);
                if (existingById.TryGetValue(key, out var prior))
                {
                    ReconcileMessageState(prior, msg);
                    continue;
                }
                if (!MatchesFilter(msg) || !MatchesDayLimit(msg)) continue;
                InsertMessageSorted(msg);
                existingById[key] = msg;
            }

            RemoveVanishedMessages(newMessages);

            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            if (!OnlineMode && newMessages.Count > 0)
                CacheAndSettleRules(newMessages);

            var count = Messages.Count;
            StatusText = count == 0
                ? StringsHelper.Format(Strings.MainVm_NoMessagesIn, view.Name)
                : StringsHelper.Format(Strings.MainVm_MessagesIn, count, view.Name);

            RebuildActiveGroupView();

            StartPrefetchTopOfFolder();
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = StringsHelper.Format(Strings.MainVm_LoadCancelledName, view.Name);
        }
        catch (Exception ex)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = StringsHelper.Format(Strings.MainVm_FailedToLoadName, view.Name, ex.Message);
            LogService.Log("FetchViewFolders", ex);
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    internal void ApplySettings(ConfigModel cfg)
    {
        // Theme + vision-assist first, after the modal Settings dialog has closed —
        // ThemeChanged handlers rebuild UI and must never run inside a nested
        // message loop (CLAUDE.md modal-dialog rules). ApplyAppearance coalesces
        // both mutations into one re-publish so a combined save (theme + a vision
        // setting) raises ThemeChanged once, not twice.
        _themeService?.ApplyAppearance(cfg);

        ApplyConnectionDiagnosticsSetting(cfg.ConnectionDiagnostics);
        ApplySettingsTransferSetting(cfg.AllowSettingsTransfer);
        ApplyOfflineBodySetting(cfg);

        // Keep the View menu's density check marks in sync with a Settings save.
        ListDensity = cfg.AppearanceListDensity == "compact" ? "compact" : "comfortable";

        ReadAsPlainText   = cfg.ReadAsPlainText;
        MuteSounds        = cfg.MuteSounds;
        _announceFlagStatus = cfg.AnnounceFlagStatus;
        OnPropertyChanged(nameof(AnnounceFlagStatus));

        // Push the calendar field-labels preference live (re-stamps the event list).
        if (CalendarVm != null)
            CalendarVm.ShowFieldLabels = cfg.CalendarListShowFieldLabels;
        RemindersEnabled = cfg.CalendarReminders;
        ReminderLeadMinutes = cfg.CalendarReminderMinutes;

        var newPreviewLines = cfg.PreviewLines;
        var newShowPreview  = newPreviewLines > 0;
        if (_showPreview && !newShowPreview)
            foreach (var m in _rawMessages) m.Preview = string.Empty;
        else if (newShowPreview && newPreviewLines < _previewLines)
            foreach (var m in _rawMessages) m.Preview = TruncatePreview(m.Preview, newPreviewLines);
        _previewLines = newPreviewLines;
        _showPreview  = newShowPreview;

        // Settings is the one place the global default is edited directly. Take the new default,
        // then re-resolve so a folder with its own memory (or an active view) keeps precedence.
        // Only Mode and Sort are taken from the resolution: Settings must not clear a filter or
        // day limit the user applied in this session, which is what a whole-record apply would do.
        _rememberViewPerFolder = cfg.RememberViewPerFolder;
        _defaultListState      = DefaultListStateFrom(cfg);
        var resolved = ResolveListState(SelectedFolder);
        ApplyListState(CurrentListState with { Mode = resolved.Mode, Sort = resolved.Sort });

        var prevSyncDays = _syncDays;
        _syncDays = cfg.SyncDays;
        OnPropertyChanged(nameof(IsSyncDays7));
        OnPropertyChanged(nameof(IsSyncDays30));
        OnPropertyChanged(nameof(IsSyncDays180));
        OnPropertyChanged(nameof(IsSyncDays365));
        OnPropertyChanged(nameof(IsSyncDaysAll));
        OnPropertyChanged(nameof(SyncRangeLabel));

        // (Sort is applied above, through the resolver — a bare assignment from cfg here would
        // override the folder's own remembered sort every time Settings was closed.)

        var prevMode    = MessageOpenMode;
        MessageOpenMode = cfg.Windowing.MessageOpenMode;
        OnPropertyChanged(nameof(IsMessageListAreaVisible));
        if (prevMode != MessageOpenMode && MessageOpenMode != MessageOpenMode.ReadingPane)
        {
            // Switched away from Reading Pane — hide the inline reading pane.
            IsMessageOpen = false;
            MessageDetail = null;
        }
        if (prevMode == MessageOpenMode.Tab && MessageOpenMode != MessageOpenMode.Tab)
        {
            // Clear all tabs — both message tabs and the sentinel — so the strip
            // is not visible in the new mode with blank, unrenderable tabs.
            OpenTabs.Clear();
            ActiveTab = null;
            OnPropertyChanged(nameof(ShowTabStrip));
        }
        else
            EnsureMessageListTab();

        if (_syncDays != prevSyncDays)
            _ = RefreshAsync();
    }

    private void RegisterCommands(ICommandRegistry registry)
    {
        registry.Register(new CommandDefinition(
            id: "mail.new", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdNewMessage,
            execute: () => NewMessageCommand.Execute(null),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control));

        // These gate on CanActOnSelection, not HasSelectedMessage: a selected group header is a
        // target too, and gating on the selected message alone left them unavailable — the hotkey
        // doing nothing at all — whenever no message had been selected yet (issue #566).
        registry.Register(new CommandDefinition(
            id: "mail.reply", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdReply,
            execute: () => ReplyCommand.Execute(null),
            defaultKey: Key.R, defaultModifiers: ModifierKeys.Control,
            isAvailable: CanActOnSelection));

        registry.Register(new CommandDefinition(
            id: "mail.replyAll", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdReplyAll,
            execute: () => ReplyAllCommand.Execute(null),
            defaultKey: Key.R, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: CanActOnSelection));

        registry.Register(new CommandDefinition(
            id: "mail.forward", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdForward,
            execute: () => ForwardCommand.Execute(null),
            defaultKey: Key.F, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: CanActOnSelection));

        // Edit as New Message (#1151): a new message holding a copy of the selected one. No default key,
        // as in Outlook, where it has none either.
        registry.Register(new CommandDefinition(
            id: "mail.editAsNew", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdEditAsNewMessage,
            description: Strings.MainVm_CmdEditAsNewMessageDescription,
            execute: () => EditAsNewMessageCommand.Execute(null),
            isAvailable: CanActOnSelection));

        registry.Register(new CommandDefinition(
            id: "mail.delete", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdDelete,
            execute: () => DeleteMessageCommand.Execute(null),
            defaultKey: Key.Delete, defaultModifiers: ModifierKeys.None,
            isAvailable: CanActOnSelection));

        // Archive (issue #318) — moves the selection to the account's Archive folder instead of
        // deleting. Default gesture Ctrl+Shift+M. (Not Alt+Delete: that collides with the common
        // screen-reader "announce cursor position" command.) Like mail.delete this base registration
        // is overridden in MainWindow with a focus-aware guard so the message list and group trees
        // can archive the whole selection/group via their PreviewKeyDown handlers.
        registry.Register(new CommandDefinition(
            id: "mail.archive", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdMoveToArchive,
            execute: () => ArchiveMessageCommand.Execute(null),
            defaultKey: Key.M, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: CanActOnSelection));

        registry.Register(new CommandDefinition(
            id: "mail.refresh", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdRefresh,
            // Searchable in the palette, so "reload" and "folder" find it as well as its title (#874).
            description: Strings.MainVm_CmdRefreshDescription,
            // RefreshAsync itself delegates to the calendar's refresh while it's the active
            // view, so this single command is correct from every entry point (menu, toolbar,
            // Command Palette, F5) — no isAvailable disambiguation needed here.
            execute: () => RefreshCommand.Execute(null),
            defaultKey: Key.F5, defaultModifiers: ModifierKeys.None));

        // F9, as in other mail programs (#874): send what is waiting, then check every Inbox.
        registry.Register(new CommandDefinition(
            id: "mail.sendReceive", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdSendAndReceive,
            description: Strings.MainVm_CmdSendAndReceiveDescription,
            execute: () => SendAndReceiveCommand.Execute(null),
            defaultKey: Key.F9, defaultModifiers: ModifierKeys.None));

        registry.Register(new CommandDefinition(
            id: "mail.emptyTrash", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdEmptyTrash,
            execute: () => EmptyTrashCommand.Execute(null),
            defaultKey: Key.E, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        // No default key: a rare, deliberate action that the Outbox drains on its own anyway (#637).
        registry.Register(new CommandDefinition(
            id: "mail.sendOutboxNow", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdSendOutboxNow,
            description: Strings.MainVm_CmdSendOutboxNowDescription,
            execute: () => SendOutboxNowCommand.Execute(null),
            isAvailable: () => ShowOutboxFolder));

        // Ctrl+Shift+W, not Ctrl+W: Ctrl+W already closes a tab / the reading pane / a child window.
        registry.Register(new CommandDefinition(
            id: "mail.toggleWatch", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdWatchConversation,
            description: Strings.MainVm_CmdWatchConversationDescription,
            execute: ToggleWatchConversation,
            defaultKey: Key.W, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            // Not HasSelectedMessage: on a From/To group header the resolver returns null even
            // though a stale message is still selected, and the command must be unavailable there.
            // Not HasWatchableSubject either: a message whose subject is blank or only "Re:" is a
            // target, and Ctrl+Shift+W on it has to reach ToggleWatchConversationFor to be told why
            // nothing was watched. An unavailable command's key is dropped without a word. The menu
            // item still dims for it (HasWatchTarget).
            // Deliberately reads the target without storing it: availability is asked on every key
            // press that matches, and must not mutate VM state or raise change notifications.
            isAvailable: () => _watchService != null && ResolveWatchTarget() is not null));

        registry.Register(new CommandDefinition(
            id: "view.toggleConversation", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdCycleViewMode,
            execute: () => ViewMode = (ViewMode)(((int)ViewMode + 1) % 4)));

        // Density (#421): the same setting the Settings dialog persists, adjustable
        // from the View menu, the palette, and (via these registrations) a hotkey.
        registry.Register(new CommandDefinition(
            id: "view.density.comfortable", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdDensityComfortable,
            execute: () => SetListDensity("comfortable")));

        registry.Register(new CommandDefinition(
            id: "view.density.compact", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdDensityCompact,
            execute: () => SetListDensity("compact")));

        // Clear View has existed on the View menu since saved views shipped but was never
        // registered, so it was absent from the palette and could not be bound to a key.
        registry.Register(new CommandDefinition(
            id: "view.clearView", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdClearView,
            execute: () => ClearViewCommand.Execute(null),
            isAvailable: () => ActiveView != null));

        registry.Register(new CommandDefinition(
            id: "view.resetFolderView", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdResetFolderView,
            execute: () => ResetFolderViewCommand.Execute(null),
            isAvailable: () => SelectedFolder != null && !SelectedFolder.IsHeader));

        registry.Register(new CommandDefinition(
            id: "account.manage", category: Strings.Commands_CategoryAccount, title: Strings.MainVm_CmdManageAccounts,
            execute: () => ManageAccountsCommand.Execute(null)));

        // #615: no default key. Acts on the account selected in the account list; the account list's
        // context menu passes its row explicitly. Always available: on a connected account, or with
        // none selected, it says so rather than a bound key silently doing nothing.
        registry.Register(new CommandDefinition(
            id: "account.reconnect", category: Strings.Commands_CategoryAccount, title: Strings.MainVm_CmdReconnectAccount,
            execute: () => ReconnectAccountCommand.Execute(null)));

        registry.Register(new CommandDefinition(
            id: "help.userGuide", category: Strings.Commands_CategoryHelp, title: Strings.MainVm_CmdOpenUserGuide,
            execute: () => ViewUserGuideCommand.Execute(null),
            defaultKey: Key.F1, defaultModifiers: ModifierKeys.None));

        // Registered unconditionally so the palette listing does not vary by machine, matching
        // how every other Help command is registered. The menu entry is what hides on
        // non-ARM hardware; running this on an x64 PC simply opens the releases page.
        registry.Register(new CommandDefinition(
            id: "help.armVersion", category: Strings.Commands_CategoryHelp, title: Strings.MainVm_CmdGetTheARMVersion,
            execute: () => OpenArmDownloadPageCommand.Execute(null)));

        registry.Register(new CommandDefinition(
            id: "view.search", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSearchMessages,
            execute: () =>
            {
                // Context-aware: in the calendar this routes to appointment search (the View
                // checks IsCalendarView); only mail search uses the mail search box state.
                if (!IsCalendarView) IsSearchActive = true;
                SearchRequested?.Invoke(this, EventArgs.Empty);
            },
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        registry.Register(new CommandDefinition(
            id: "view.filterAll", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowAllMessages,
            execute: () => SetFilterCommand.Execute("all")));

        registry.Register(new CommandDefinition(
            id: "view.filterUnread", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowUnreadOnly,
            execute: () => SetFilterCommand.Execute("unread")));

        registry.Register(new CommandDefinition(
            id: "view.filterRead", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowReadOnly,
            execute: () => SetFilterCommand.Execute("read")));

        registry.Register(new CommandDefinition(
            id: "view.filterWithAttachments", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowMessagesWithAttachments,
            execute: () => SetFilterCommand.Execute("attachments")));

        registry.Register(new CommandDefinition(
            id: "view.filterReplied", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowRepliedOnly,
            execute: () => SetFilterCommand.Execute("replied")));

        registry.Register(new CommandDefinition(
            id: "view.filterForwarded", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowForwardedOnly,
            execute: () => SetFilterCommand.Execute("forwarded")));

        registry.Register(new CommandDefinition(
            id: "view.filterToMe", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowMessagesAddressedToMe,
            execute: () => SetFilterCommand.Execute("tome")));

        registry.Register(new CommandDefinition(
            id: "view.filterWatched", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowWatchedConversationsOnly,
            execute: () => SetFilterCommand.Execute("watched")));

        // View → Filter → Flagged → All Flagged. Each named flag is a command of its own, registered
        // by RegisterFlagFilterCommands as the flags load (#1010).
        registry.Register(new CommandDefinition(
            id: "view.filterFlagged", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdShowFlaggedOnly,
            execute: () => SetFilterCommand.Execute("flagged")));

        registry.Register(new CommandDefinition(
            id: "view.sortDateDesc", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSortNewestFirst,
            execute: () => SetSortCommand.Execute("dateDesc")));

        registry.Register(new CommandDefinition(
            id: "view.sortDateAsc", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSortOldestFirst,
            execute: () => SetSortCommand.Execute("dateAsc")));

        registry.Register(new CommandDefinition(
            id: "view.sortAlphaAsc", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSortAToZ,
            execute: () => SetSortCommand.Execute("alphaAsc")));

        registry.Register(new CommandDefinition(
            id: "view.sortAlphaDesc", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSortZToA,
            execute: () => SetSortCommand.Execute("alphaDesc")));

        registry.Register(new CommandDefinition(
            id: "view.sortCountDesc", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSortMostMessages,
            execute: () => SetSortCommand.Execute("countDesc"),
            isAvailable: () => IsCountSortAvailable));

        registry.Register(new CommandDefinition(
            id: "view.sortCountAsc", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSortFewestMessages,
            execute: () => SetSortCommand.Execute("countAsc"),
            isAvailable: () => IsCountSortAvailable));

        registry.Register(new CommandDefinition(
            id: "view.sortFlaggedFirst", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdSortFlaggedFirst,
            execute: () => SetSortCommand.Execute("flaggedFirst")));

        registry.Register(new CommandDefinition(
            id: "mail.rules", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdManageRules,
            execute: () => OpenRulesManagerCommand.Execute(null),
            defaultKey: Key.L, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        registry.Register(new CommandDefinition(
            id: "view.calendar", category: Strings.Commands_CategoryView, title: Strings.MainVm_CmdCalendar,
            execute: () => OpenCalendarCommand.Execute(null),
            defaultKey: Key.C, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: () => CalendarVm != null));

        registry.Register(new CommandDefinition(
            id: "mail.createRuleFromMessage", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdCreateRuleFromMessage,
            execute: CreateRuleFromMessageOrSayWhy,
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            // Available on any selection, even a shared mailbox's message where execute does nothing (#678):
            // the registry hands a key to the first AVAILABLE command bound to it, and Ctrl+Shift+T is also
            // Focus Tab Strip's default, so an unavailable Create Rule would pass the key on to the tab strip.
            isAvailable: CanActOnSelection));

        registry.Register(new CommandDefinition(
            id: "mail.acceptInvite", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdAcceptInvitation,
            execute: () => AcceptInviteCommand.Execute(null),
            isAvailable: () => HasCalendarInvite));

        registry.Register(new CommandDefinition(
            id: "mail.declineInvite", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdDeclineInvitation,
            execute: () => DeclineInviteCommand.Execute(null),
            isAvailable: () => HasCalendarInvite));

        registry.Register(new CommandDefinition(
            id: "mail.tentativeInvite", category: Strings.Commands_CategoryMail, title: Strings.MainVm_CmdTentativelyAcceptInvitation,
            execute: () => TentativeInviteCommand.Execute(null),
            isAvailable: () => HasCalendarInvite));

        registry.Register(new CommandDefinition(
            id: "help.keyboardTutorial", category: Strings.Commands_CategoryHelp, title: Strings.MainVm_CmdKeyboardTutorial,
            execute: () => TutorialRequested?.Invoke(this, EventArgs.Empty)));

        registry.Register(new CommandDefinition(
            id: "help.soundTutorial", category: Strings.Commands_CategoryHelp, title: Strings.MainVm_CmdSoundTutorial,
            execute: () => SoundTutorialRequested?.Invoke(this, EventArgs.Empty)));

        registry.Register(new CommandDefinition(
            id: "help.about", category: Strings.Commands_CategoryHelp, title: Strings.MainVm_CmdAboutQuickMail,
            execute: () => AboutRequested?.Invoke(this, EventArgs.Empty)));

        registry.Register(new CommandDefinition(
            id: "help.reportBug", category: Strings.Commands_CategoryHelp, title: Strings.MainVm_CmdReportABug,
            execute: () => ReportBugRequested?.Invoke(this, EventArgs.Empty)));

        // #607: a Global Admin grants QuickMail's Graph permissions org-wide in one screen. No default
        // hotkey — it is a rare, one-time setup action, discoverable via the Help menu and the palette.
        registry.Register(new CommandDefinition(
            id: "help.adminConsent", category: Strings.Commands_CategoryHelp,
            title: Strings.MainVm_CmdGrantAdminConsent,
            execute: () => AdminConsentRequested?.Invoke(this, EventArgs.Empty)));

        // help.connectionDiagnostics is deliberately NOT registered here. It is registered and
        // unregistered by ApplyConnectionDiagnosticsSetting so the command palette only offers it
        // while the feature is switched on, matching the Help menu. No default hotkey either way.
    }

    // ── Startup ──────────────────────────────────────────────────────────────────

    /// <summary>Set by App startup when the one-time Graph immutable-id cache rebuild (#366) cleared
    /// cached mail; InitialLoadAsync announces the resulting re-sync so the empty inbox isn't a mystery.</summary>
    public bool ImmutableIdRebuildAnnouncePending { get; set; }

    // The one-time re-sync notice, shared between the immediate announce and the visible status.
    private static string ImmutableIdRebuildNotice => Strings.MainVm_ImmutableIdRebuild;

    /// <summary>
    /// The saved view a <c>view:{guid}</c> startup value points at, or null. Only the one-time
    /// migration off <c>SavedView.IsDefault</c> writes that form (#516).
    /// </summary>
    private SavedView? StartupView(ConfigModel cfg) =>
        cfg.StartupFolder.StartsWith("view:", StringComparison.Ordinal) &&
        Guid.TryParse(cfg.StartupFolder["view:".Length..], out var id)
            ? SavedViews.FirstOrDefault(v => v.Id == id)
            : null;

    /// <summary>
    /// The folder the configured startup folder names, or null to mean All Mail. Resolves entirely
    /// against <see cref="_cachedFolders"/> — restored from the local store moments earlier — so it
    /// works with no network, which is the whole point: applying the choice after connect is what
    /// produced the All Mail flash users complained about.
    /// <paramref name="fallbackReason"/> is set when a folder was configured but could not be
    /// resolved, so the caller can say why rather than silently showing the wrong thing.
    /// </summary>
    private MailFolderModel? ResolveStartupFolder(ConfigModel cfg, out string? fallbackReason)
    {
        fallbackReason = null;
        var key = cfg.StartupFolder;
        if (string.IsNullOrWhiteSpace(key)) return null;    // empty == All Mail, the default

        var label = StartupFolderMigration.ShownLabel(key, cfg.StartupFolderAccount, cfg.StartupFolderLabel);

        // A real folder on a specific account.
        if (!string.IsNullOrWhiteSpace(cfg.StartupFolderAccount))
        {
            if (!Guid.TryParse(cfg.StartupFolderAccount, out var accountId) ||
                !Accounts.Any(a => a.Id == accountId))
            {
                fallbackReason = StringsHelper.Format(Strings.MainVm_StartupAccountGone, label);
                return null;
            }
            // The trimmed comparison is the fallback, not the rule. config.ini is hand-parsed and
            // trims every value, so a mailbox legitimately named "Work " (IMAP permits it) comes
            // back as "Work" and would otherwise never resolve again — the user would see the
            // fallback notice on every launch with no way to fix it from the UI, since re-picking
            // writes the same untrimmable value.
            var match = _cachedFolders.TryGetValue(accountId, out var folders)
                ? folders.FirstOrDefault(f => string.Equals(f.FullName, key, StringComparison.OrdinalIgnoreCase))
                  ?? folders.FirstOrDefault(f => string.Equals(f.FullName.Trim(), key, StringComparison.OrdinalIgnoreCase))
                : null;
            if (match == null)
            {
                fallbackReason = StringsHelper.Format(Strings.MainVm_StartupFolderNotFound, label);
                return null;
            }
            return match;
        }

        // A saved view (migration-only form). Its own folders are resolved by the caller.
        if (key.StartsWith("view:", StringComparison.Ordinal))
        {
            if (StartupView(cfg) != null) return null;      // handled separately, not a folder
            fallbackReason = StringsHelper.Format(Strings.MainVm_StartupViewGone, label);
            return null;
        }

        // A virtual folder, stored without the NUL sentinel prefix (an INI cannot carry one).
        var sentinel = "\x00" + key;
        var virtualFolder = Folders.FirstOrDefault(f =>
            string.Equals(f.FullName, sentinel, StringComparison.Ordinal));
        if (virtualFolder != null) return virtualFolder;

        fallbackReason = StringsHelper.Format(Strings.MainVm_StartupFolderUnavailable, label);
        return null;
    }

    /// <summary>
    /// The startup folder for <c>--online</c>, where there is no local store and so no folder cache
    /// to match against. Virtual keys resolve to their sentinel singletons; a real folder is
    /// fabricated from the configured account, name, and label, which is enough for the fetch that
    /// follows connect. Returns null to mean All Mail.
    /// </summary>
    private MailFolderModel? ResolveOnlineStartupFolder(ConfigModel cfg)
    {
        var key = cfg.StartupFolder;
        if (string.IsNullOrWhiteSpace(key) || key.StartsWith("view:", StringComparison.Ordinal))
            return null;

        if (!string.IsNullOrWhiteSpace(cfg.StartupFolderAccount))
        {
            if (!Guid.TryParse(cfg.StartupFolderAccount, out var accountId) ||
                !Accounts.Any(a => a.Id == accountId))
                return null;
            return new MailFolderModel
            {
                AccountId   = accountId,
                FullName    = key,
                DisplayName = string.IsNullOrWhiteSpace(cfg.StartupFolderLabel) ? key : cfg.StartupFolderLabel,
            };
        }

        var sentinel = "\x00" + key;
        return AllVirtualFolders.FirstOrDefault(f =>
            string.Equals(f.FullName, sentinel, StringComparison.Ordinal));
    }

    /// <summary>Every top-level virtual aggregate, in folder-tree order. Shared by the startup
    /// resolver, the context-menu guard, and the Settings picker. (RebuildFolderListFromCache and
    /// BuildFolderTree still list them separately — worth unifying, but not in #516.)</summary>
    internal static readonly MailFolderModel[] AllVirtualFolders =
    [
        AllMailFolder, AllInboxesFolder, AllDraftsFolder, AllSentFolder,
        AllArchiveFolder, AllTrashFolder, AllFlaggedFolder, AllWatchedFolder,
    ];

    /// <summary>
    /// Cached messages for a saved view's folders, read from the local store only. Used at startup
    /// for the migration-only <c>view:{guid}</c> form, where a multi-folder view has no single
    /// folder to select (#516).
    /// </summary>
    private async Task<List<MailMessageSummary>> LoadViewSummariesAsync(SavedView view)
    {
        if (view.Folders.Count == 0)
            return ExcludeSharedMail(await _localStore.LoadAllSummariesAsync());

        var all = new List<MailMessageSummary>();
        foreach (var vf in view.Folders)
        {
            // Legacy views could carry a virtual sentinel in Folders; it names no real folder and
            // would query the store for a row that cannot exist. Same guard FetchViewFoldersAsync has.
            if (string.IsNullOrEmpty(vf.FolderFullName) || vf.FolderFullName[0] == '\0') continue;
            all.AddRange(await _localStore.LoadFolderSummariesAsync(vf.AccountId, vf.FolderFullName));
        }
        return [.. all.OrderByDescending(m => m.Date)];
    }

    /// <summary>
    /// Cached messages for the startup selection, read from the local store only — no network.
    /// All Mail keeps loading the whole cache as it always has; a real folder reads just its own
    /// rows; a folder-scoped aggregate unions the folders it spans, which is resolvable offline
    /// now that folder kinds are persisted (#516).
    /// </summary>
    private async Task<List<MailMessageSummary>> LoadStartupSummariesAsync(MailFolderModel folder)
    {
        if (string.Equals(folder.FullName, AllMailFolder.FullName, StringComparison.Ordinal))
            return ExcludeSharedMail(await _localStore.LoadAllSummariesAsync());   // #31

        if (IsFolderScopedAggregate(folder.FullName))
        {
            var all = new List<MailMessageSummary>();
            foreach (var (account, source) in FolderScopedAggregateSources(folder.FullName))
                all.AddRange(await _localStore.LoadFolderSummariesAsync(account.Id, source.FullName));
            return [.. all.OrderByDescending(m => m.Date)];
        }

        if (folder.AccountId != Guid.Empty && folder.FullName.Length > 0 && folder.FullName[0] != '\0')
            return await _localStore.LoadFolderSummariesAsync(folder.AccountId, folder.FullName);

        // The Outbox is local by definition (#637); its listing needs no network at any time.
        if (string.Equals(folder.FullName, OutboxFolder.FullName, StringComparison.Ordinal))
            return await BuildOutboxSummariesAsync();

        // Any other sentinel (All Flagged, Watched, a view, contact mail…) has no cheap cached
        // form here; fall back to the whole cache and let the post-connect refresh narrow it.
        return ExcludeSharedMail(await _localStore.LoadAllSummariesAsync());
    }

    /// <summary>
    /// Shows the startup folder's cached mail immediately (no network) — All Mail unless the user
    /// chose otherwise. Called first in OnLoaded so the UI is populated before any IMAP work begins.
    /// </summary>
    public async Task InitialLoadAsync()
    {
        SelectedFolder = AllMailFolder;
        LastSyncText = Strings.MainVm_NeverSynced;  // Ensure sync time is visible in status bar
        if (_flagService != null)
        {
            var defs = await _flagService.LoadFlagDefinitionsAsync();
            FlagDefinitions.Clear();
            foreach (var d in defs.OrderBy(d => d.SortOrder))
                FlagDefinitions.Add(d);
            RegisterFlagFilterCommands();
        }
        var rebuildNotice = ImmutableIdRebuildAnnouncePending;
        if (rebuildNotice)
        {
            // One-time: cached Microsoft 365 mail was cleared to switch to immutable ids; the sync
            // below repopulates it. Say so rather than showing a silent empty inbox. Announce it via
            // the IMMEDIATE (interrupt) path, not SetStatus — the debounced status announce would be
            // overwritten within 500 ms by the "Connecting and syncing…" write below and never spoken
            // (review N1). This announce channel is the one that reliably reaches the user. (The
            // visible status bar shows the notice briefly too — set below when the cache is empty — but
            // StartBackgroundSyncAsync overwrites it with a connect/sync status moments later, so don't
            // rely on the status bar for the explanation; review F1.)
            ImmutableIdRebuildAnnouncePending = false;
            Announce(ImmutableIdRebuildNotice, AnnouncementCategory.Status);
        }
        var startupCfg = _configService.Load();

        if (OnlineMode)
        {
            // Online mode never initializes the local store, so there is no folder cache to resolve
            // against. Select what the config names anyway — the fetch that follows connect reads
            // SelectedFolder — so the choice is honoured here too. It was not before: the old
            // default-view application sat after an early return on this path.
            SelectStartupFolder(ResolveOnlineStartupFolder(startupCfg) ?? AllMailFolder);
            if (IsKnownOffline)
            {
                // No store to fall back on: say so at once rather than "connecting…" (#637).
                StatusText = Strings.MainVm_OnlineModeOffline;
                AnnounceOfflineOnce(atStartup: true);
                SetConnectionPhase(ConnectionPhase.Idle);
                return;
            }
            StatusText = Strings.MainVm_OnlineModeConnecting;
            SetConnectionPhase(ConnectionPhase.Connecting);
            return;
        }

        // Drop calendar events left behind by accounts that no longer exist — e.g. an account removed
        // and re-added during setup gets a new id, so its old events would otherwise linger and show
        // as duplicates (one per stale id). Local events (empty account id) are kept.
        var knownAccountIds = Accounts.Select(a => a.Id).ToList();
        await _localStore.PurgeCalendarEventsForUnknownAccountsAsync(knownAccountIds);

        // Restore the folder list from the local store (#516) — BEFORE resolving the startup folder
        // and loading messages, because both depend on it. Until this landed, _cachedFolders was
        // empty until ConnectAllAccountsAsync returned, so the tree showed only the virtual
        // aggregates and nothing could tell which folders were Inboxes — which is why a startup
        // folder could not be honoured before the network came up. Purge first so an account removed
        // while the app was closed does not reappear in the tree. Failure here is not fatal: the
        // cache repopulates on connect, exactly as it did before, and the startup folder falls back
        // to All Mail.
        try
        {
            await _localStore.PurgeFoldersForUnknownAccountsAsync(knownAccountIds);
            foreach (var (accountId, folders) in await _localStore.LoadFoldersAsync())
                if (folders.Count > 0)
                {
                    FolderPaths.DecideSpecialNames(folders);   // which special folders are worded, as SetCachedFolders does
                    _cachedFolders[accountId] = folders;   // NOT SetCachedFolders — nothing has connected yet
                }
        }
        catch (Exception ex)
        {
            LogService.Log("InitialLoad: restoring cached folder list", ex);
        }

        // Build the folder list now: ResolveStartupFolder matches virtual sentinels against Folders,
        // and the tree is worth drawing before the message load either way.
        await ReloadCalendarSourcesAsync(); // populate before the tree is built so calendars show at startup
        RebuildFolderListFromCache();

        // Apply the startup folder here, not after sync. CLAUDE.md's startup rule is explicit about
        // this, and the alternative is what users reported: All Mail on screen for the first seconds,
        // then a jarring switch once connections came up.
        var startupView   = StartupView(startupCfg);
        var startupFolder = ResolveStartupFolder(startupCfg, out var fallbackReason);
        if (startupView != null)
        {
            await ApplyViewStateAsync(startupView);        // mode/filter/sort only — no fetch
            // Select the view sentinel, the same shape ApplyViewFoldersAsync uses for a multi-folder
            // view, so RefreshAsync and the post-sync reload resolve it like any other selection.
            SelectedFolder = new MailFolderModel
            {
                FullName    = $"{ViewPrefix}{startupView.Id}",
                DisplayName = startupView.Name,
            };
        }
        else
        {
            SelectStartupFolder(startupFolder ?? AllMailFolder);
        }

        var cached = startupView != null
            ? await LoadViewSummariesAsync(startupView)
            : await LoadStartupSummariesAsync(SelectedFolder);
        await ResolveFlagNamesAsync(cached);
        SetMessages(cached);

        var where = SelectedFolder == AllMailFolder && startupView == null
            ? null : startupView?.Name ?? SelectedFolder.ShownName;
        // Launched with no network (#637): say so now, before the user touches anything, rather
        // than showing "syncing…" for a sync that cannot start.
        if (IsKnownOffline)
        {
            StatusText = cached.Count > 0
                ? where == null
                    ? StringsHelper.Format(Strings.MainVm_CachedOffline, cached.Count)
                    : StringsHelper.Format(Strings.MainVm_CachedOfflineIn, cached.Count, where)
                : Strings.MainVm_OfflineNoCached;
            AnnounceOfflineOnce(atStartup: true);
        }
        else
        {
            StatusText = cached.Count > 0
                ? where == null
                    ? StringsHelper.Format(Strings.MainVm_CachedSyncing, cached.Count)
                    : StringsHelper.Format(Strings.MainVm_CachedSyncingIn, cached.Count, where)
                : rebuildNotice ? ImmutableIdRebuildNotice : Strings.MainVm_ConnectingAndSyncing;
        }

        // A configured startup folder that no longer resolves must say so. Silently showing All Mail
        // looks like the setting was ignored, and the user has no way to tell which it was.
        //
        // Unless we simply had nothing to resolve against. On the FIRST launch after upgrading —
        // exactly when the migration writes a startup folder — the Folder table is still empty,
        // because nothing has ever persisted it. Same for a fresh --profileDir or a rebuilt mail.db.
        // Announcing "not found" there would be wrong twice over: it is not missing, and the old
        // post-connect application (deleted in #516) did honour it in that session. So defer instead
        // and retry once the folder lists arrive.
        if (fallbackReason != null && _cachedFolders.Count == 0)
        {
            _startupFolderNeedsRetry = true;
            LogService.Log("InitialLoad: no cached folder list yet — deferring the startup folder " +
                           "until the first connect completes.");
        }
        else if (fallbackReason != null)
        {
            SetStatusAndAnnounce(fallbackReason, AnnouncementCategory.Status);
            LogService.Log($"InitialLoad: {fallbackReason}");
        }

        SetConnectionPhase(IsKnownOffline ? ConnectionPhase.Idle : ConnectionPhase.Connecting);
        StartPrefetchTopOfFolder();
    }

    /// <summary>
    /// Applies the startup folder that <see cref="InitialLoadAsync"/> had to defer because no folder
    /// list was cached yet (#516). Runs at most once per session, after the connect pass has filled
    /// the cache. If it still cannot resolve, the folder really is gone and the user is told so —
    /// the message deferred earlier.
    /// </summary>
    private async Task RetryStartupFolderIfDeferredAsync()
    {
        if (!_startupFolderNeedsRetry) return;
        _startupFolderNeedsRetry = false;

        var cfg      = _configService.Load();
        var resolved = ResolveStartupFolder(cfg, out var fallbackReason);
        var view     = StartupView(cfg);

        if (view == null && resolved == null)
        {
            if (fallbackReason == null) return;      // nothing was configured after all
            SetStatusAndAnnounce(fallbackReason, AnnouncementCategory.Status);
            LogService.Log($"StartupFolder retry: {fallbackReason}");
            return;
        }

        if (view != null) await ApplyViewAsync(view);
        else
        {
            SelectStartupFolder(resolved!);
            await RefreshAsync();
        }
    }

    /// <summary>
    /// Connects all accounts then runs a background incremental sync.
    /// New messages trickle into the UI via the FolderSynced event.
    /// Fire-and-forget from OnLoaded; does not block the UI.
    /// </summary>
    public async Task StartBackgroundSyncAsync()
    {
        _bgSyncCts?.Cancel();
        ReplaceCts(ref _bgSyncCts, out var ct);

        await ConnectAllAccountsAsync();

        // Start the change-notifier watchers (Graph delta poll / IMAP IDLE) and the reachability
        // handler for whatever connected, and refresh the status labels. Runs even when nothing
        // connected yet; it is also invoked from the manual-activation and runtime-add paths, so an
        // account that connects OUTSIDE this startup pipeline still gets polled for new mail.
        WireUpWatchers();

        // Signal that the startup connect finished so a notification click that cold-started the app
        // (its account wasn't connected yet when the toast was activated) can now open its message.
        StartupConnectCompleted?.Invoke();

        // Anything queued while the app was closed goes out now that accounts are up (#637). The
        // reconnect-driven drain cannot see a cold start, so this is its startup counterpart.
        _outbox?.FlushAsync(ct: ct).LogFaults("startup Outbox drain");

        // Contact sync (issue #256): best-effort, fire-and-forget, after mail accounts have connected
        // so their OAuth tokens are warm — contact-scope acquisition is then silent (no sign-in popup).
        // Runs before the early-return paths below so it happens in every mode. Throttled (12h): this
        // method also runs on manual account activation and runtime add, so an unthrottled call would
        // re-fetch every account's full contact list each time. Silent by design; the manual "Sync
        // Contacts Now" command is the one that announces and bypasses the throttle. A failure here is
        // logged and never affects mail sync.
        _contactSync?.SyncAllDueAsync(TimeSpan.FromHours(12), ct).LogFaults("startup contact sync");

        // Nothing connected — skip the heavy full sync. Watchers/labels are already handled above, and
        // WireUpWatchers will start the watcher once an account connects later.
        // Must ask _connectedAccountIds, not _cachedFolders: since #516 the folder cache is restored
        // from SQLite at launch, so it is non-empty even when every connect failed. Testing the
        // dictionary here would send the full sync at accounts that have no connection (#516).
        if (_connectedAccountIds.Count == 0)
        {
            // A launch into a dead or captive network: keep trying on a backoff, so the user is not
            // stuck offline until a restart or an F5 (#637). The network-returned handler covers the
            // no-NIC case; this covers the NIC-up-but-nothing-answers case.
            if (Accounts.Count > 0) StartOfflineRetryLoop();
            return;
        }

        // Connected accounts only. Everything downstream of this list needs a live connection —
        // the full sync, the folder-count STATUS sweep, and the NOOP heartbeat — and since #516 the
        // folder cache no longer implies one.
        var accountList = Accounts.Where(a => _connectedAccountIds.Contains(a.Id)).ToList();

        // Subscribe to sync progress updates.
        // Announce every 10 folders to avoid excessive screen reader chatter.
        int lastAnnouncedAt = 0;
        _syncService.SyncProgressChanged += (done, total) =>
        {
            if (total > 0)
            {
                // Announce progress every 10 folders or at the end.
                // Do not update StatusText here — it would trigger automatic screen reader
                // announcements in addition to the explicit Announce() calls, creating duplicates.
                if (done % 10 == 0 && done > lastAnnouncedAt)
                {
                    Announce(StringsHelper.Format(Strings.MainVm_SyncedFolders, done, total), AnnouncementCategory.Status);
                    lastAnnouncedAt = done;
                }
                else if (done == total && done > lastAnnouncedAt)
                {
                    Announce(Strings.MainVm_SyncComplete, AnnouncementCategory.Status);
                    lastAnnouncedAt = done;
                }
            }
        };

        if (SelectedFolder?.FullName == AllMailFolder.FullName && ViewMode == ViewMode.To)
        {
            var missingRecipients = Messages.Any(m => string.IsNullOrWhiteSpace(m.To))
                || await _localStore.HasSummariesMissingRecipientsAsync();
            if (missingRecipients)
            {
                await FetchAllMailAsync();
                StartGraphCalendarSyncTimer(); // this path skips the full sync below but still counts as "startup done"
                return;
            }
        }

        if (OnlineMode)
        {
            // In online mode there is no background sync — just load the current folder live.
            // RefreshAsync rather than a hardcoded All Mail fetch: InitialLoadAsync has already
            // selected the startup folder, and it handles every sentinel and view shape (#516).
            await RefreshAsync();
            return;
        }

        // The startup folder is applied in InitialLoadAsync now, before this method runs — no
        // post-connect view switch here. Applying it at this point is what produced the All Mail
        // flash: #57 moved it from post-sync to post-connect, which shortened the flash without
        // removing it. #516 moved it to the cached load, which removes it.
        //
        // The one exception is the launch where there was no persisted folder list to resolve
        // against, so InitialLoadAsync could not apply it at all — see _startupFolderNeedsRetry.
        // Now that the folder lists are in, resolve once. This is the first launch after upgrade,
        // which is precisely when a migrated setting must be seen to work.
        await RetryStartupFolderIfDeferredAsync();

        StatusText = Strings.MainVm_SyncingMail;
        SetConnectionPhase(ConnectionPhase.Syncing);
        // If we've never synced before, show "In progress" instead of "Never synced"
        // to avoid the confusing impression that syncing will never happen
        if (LastSyncText == Strings.MainVm_NeverSynced)
            LastSyncText = Strings.MainVm_InProgress;
        _suppressFolderSyncUpdates = true;

        // Start progress announcements for long syncs (10-second interval).
        using var progressCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var progressTask = AnnounceLoadingProgressAsync(progressCts.Token);

        try
        {
            await _syncService.SyncAllAccountsAsync(accountList, _cachedFolders, ct);

            // #529 step 4 crash-resume: an account whose convert didn't finish (marker still set, e.g. the
            // app closed mid-convert) had its rule-refire baseline seeded before this sweep. Complete it
            // now — remap its folder references and clear the marker. Fire-and-forget so a slow account
            // doesn't hold up the rest of startup; the marker keeps it recoverable if this is interrupted.
            foreach (var acct in accountList.Where(a => a.GraphConversionPending))
                FinishGraphConversionAsync(acct.Id, ct).LogFaults("resume Graph conversion");

            // Sync done — refresh the current view/folder once so the UI reflects every
            // folder that was synced without N intermediate screen-reader announcements.
            // RefreshAsync handles all virtual-folder and saved-view types correctly.
            await RefreshAsync();

            // Refresh every account's folder unread counts to reflect reads/arrivals picked up
            // during the sync (issue #227). Debounced, so this coalesces with any per-event refreshes.
            foreach (var acct in accountList)
                ScheduleFolderCountRefresh(acct.Id);

            var count = Messages.Count;
            StatusText = StringsHelper.Format(Strings.MainVm_MessagesCount, count);
            LastSyncText = StringsHelper.Format(Strings.MainVm_SyncedAt, DateTime.Now);
            // Report accounts that connected, not accounts configured — this label read
            // "3 accounts connected" with two of them offline.
            SetConnectionPhase(ConnectionPhase.Idle);
            Announce(StringsHelper.Count(count, Strings.MainVm_MessagesLoaded_One, Strings.MainVm_MessagesLoaded_Other), AnnouncementCategory.Status);

            // Start periodic NOOP heartbeat (10-minute interval) to keep connections alive
            // and detect mid-session drops on non-INBOX folders.
            _ = StartPeriodicNoOpAsync(accountList, ct);

            // Start the fallback mail-sync loop (issue #267) — a safety net behind IMAP IDLE that
            // periodically re-syncs inboxes on a user-configurable interval.
            _ = StartFallbackSyncAsync(ct);
        }
        catch (OperationCanceledException) { /* sync cancelled — normal */ }
        catch (Exception ex)
        {
            LogService.Log("BackgroundSync", ex);
            SetStatusAndAnnounce(StringsHelper.Format(Strings.MainVm_SyncError, ex.Message), AnnouncementCategory.Status);
            // With nothing connected the derived label reads "Offline", which is the truth the old
            // "Connection error" was gesturing at (#637).
            SetConnectionPhase(ConnectionPhase.Idle);
        }
        finally
        {
            _suppressFolderSyncUpdates = false;
            progressCts.Cancel();
            try { await progressTask.ConfigureAwait(false); } catch { }

            // Graph calendar sync: first pass now that the initial mail sync has finished (tokens
            // are warm, so acquisition is silent), then every 15 minutes. In the finally so a sync
            // error or cancellation doesn't leave the calendar permanently unsynced.
            StartGraphCalendarSyncTimer();
        }
    }

    // Tracks the connected-account set the watchers were last started for, so WireUpWatchers only
    // restarts them when the set actually changes (StartWatchers is a full stop-and-restart). Extracted
    // into a small gate so the anti-thrash contract is unit-testable (WatcherStartGateTests).
    private readonly WatcherStartGate _watcherGate = new();

    /// <summary>
    /// Ensures the change-notifier watchers (Graph delta poll / IMAP IDLE) are running for every
    /// currently-connected account, the reachability handler is subscribed against the live account
    /// list, and the connection/last-sync labels reflect reality. Idempotent and cheap — safe to call
    /// after the startup connect, a manual sign-in/activation (<see cref="SelectAccountAsync"/>), or a
    /// runtime account add (<see cref="RefreshAccountList"/>). Without this, an account that connects
    /// outside the startup pipeline is never polled for new mail and the status bar stays stuck at
    /// "Offline / Never synced".
    /// </summary>
    private void WireUpWatchers()
    {
        // Connected means "this session reached the server", not "we have folders for it" — the
        // folder cache is restored from SQLite at launch (#516), so keying off it here would start
        // watchers against accounts that never connected.
        //
        // #31: a shared mailbox never gets a live watcher. A Graph shared mailbox's .Shared scopes can't
        // hold change-notification subscriptions (and delta over them is out of scope), so its only
        // freshness is the #456 sweep (which still includes it — it filters on the folder flag, not
        // IsShared). An IMAP-parent shared mailbox (PR 3) reads through its parent's connection and gets
        // no watcher of its own either. Excluding here covers every notifier type in one place.
        var connected    = Accounts.Where(a => _connectedAccountIds.Contains(a.Id) && !a.IsShared).ToList();
        var connectedIds = connected.Select(a => a.Id).ToHashSet();

        // Only (re)start watchers when the connected set changed — StartWatchers stops and restarts
        // every watcher, so calling it on each activation would thrash the poll loops for no reason.
        if (_changeNotifier != null && _watcherGate.HasChanged(connectedIds))
        {
            // Watchers run under the background-sync lifetime. In the normal launch order
            // StartBackgroundSyncAsync runs first and creates _bgSyncCts; guard against a null/cancelled
            // token so we never start watchers against a dead one. Log rather than skip silently — a
            // silent skip would leave a connected account unpolled with no trace (#215 review). This is
            // reachable only if a connect path (SelectAccountAsync / RefreshAccountList) somehow runs
            // before the first StartBackgroundSyncAsync, which the normal startup sequence prevents.
            if (_bgSyncCts is not { IsCancellationRequested: false })
            {
                LogService.Log("WireUpWatchers: connected set changed but the background-sync token is not " +
                               "active; watchers not started (only expected if a connect path runs before " +
                               "StartBackgroundSyncAsync).");
            }
            else
            {
                _changeNotifier.StartWatchers(connected, _bgSyncCts.Token);
                _watcherGate.MarkStarted(connectedIds); // advance state only when watchers actually start

                // (Re)subscribe the reachability handler. It resolves from the LIVE Accounts collection
                // (not a snapshot), so it never goes stale (issue #126). Unsubscribe first so repeated
                // calls don't stack handlers; it fires on the ThreadPool, so marshal UI work onto the UI thread.
                if (_onReachabilityChanged != null)
                    _changeNotifier.AccountReachabilityChanged -= _onReachabilityChanged;
                // The watcher talks to the server (IMAP IDLE; Graph's delta poll raises no reachability
                // events; POP3 has no watcher), so its word is real evidence either way. The owner
                // resolves the account by id and ignores a removed one.
                _onReachabilityChanged = (accountId, isReachable) => _ui.Post(() =>
                {
                    if (isReachable)
                        MarkAccountConnected(accountId,
                            _cachedFolders.TryGetValue(accountId, out var f) ? f : null,
                            ServerEvidence.Reachable, "reachability-event");
                    else
                        MarkAccountDisconnected(accountId, EvidenceFromConnectFailure(accountId), "reachability-event");
                });
                _changeNotifier.AccountReachabilityChanged += _onReachabilityChanged;
            }
        }

        SetConnectionPhase(ConnectionPhase.Idle);

        // Don't leave the label stuck at its pre-sync defaults once an account is actually connected;
        // the sync/poll paths (OnFolderSynced, StartBackgroundSyncAsync) keep it current from here.
        if (_connectedAccountIds.Count > 0 && (LastSyncText == Strings.MainVm_NeverSynced || LastSyncText == Strings.MainVm_InProgress))
            LastSyncText = StringsHelper.Format(Strings.MainVm_SyncedAt, DateTime.Now);
    }

    private async Task AnnounceLoadingProgressAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(10_000, ct);
                var count = Messages.Count;
                Announce(StringsHelper.Count(count, Strings.MainVm_MessagesLoadedSoFar_One, Strings.MainVm_MessagesLoadedSoFar_Other), AnnouncementCategory.Status);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task StartPeriodicNoOpAsync(IReadOnlyList<AccountModel> accounts, CancellationToken ct)
    {
        // 10-minute heartbeat: NOOPs one pooled connection per account to detect mid-session drops
        // and keep at least one connection warm. Other idle pooled clients may still go stale and are
        // lazily discarded on the next rent (IsClientUsable). Runs fire-and-forget; cancelled via the app ct.
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMinutes(10), ct);
                foreach (var account in accounts)
                {
                    if (ct.IsCancellationRequested) break;
                    try { await _imap.NoOpAsync(account.Id, ct); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { LogService.Log($"NOOP for {account.AccountLabel}", ex); }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Stands in for the configured poll interval when set, so tests can run sweep cycles without waiting minutes.</summary>
    internal TimeSpan? FallbackSyncIntervalOverride { get; set; }

    // Fallback mail sync behind IMAP IDLE (issue #267). IDLE is the primary new-mail signal, but if a
    // server never pushes, the held IDLE connection dies quietly, or a message's read/flag state
    // changes in another client (which IDLE never reports), nothing updates until the user acts. This
    // loop periodically re-syncs each IMAP account's inbox as the safety net. The interval is
    // user-configurable (config.MailSyncPollMinutes); 0 disables it. Re-reads the setting at the top of
    // each cycle so a Settings change applies without a restart — note the change takes effect after the
    // current wait elapses (up to one interval of lag; Off→enabled is bounded at ≤5 min). Non-online
    // only — online mode has no local store to sync into and StartBackgroundSyncAsync returns first.
    //
    // Threading: the loop body runs on a threadpool thread (ConfigureAwait(false) on the delay), so the
    // fetch + SQLite upsert never touch the UI thread. Accounts/_cachedFolders are UI-thread-owned, so
    // the work list is snapshotted via _ui.Invoke, and the UI-owned follow-ups (notify, count refresh)
    // are marshalled back via _ui.Post. This mirrors OnInboxNewMailDetected but makes the thread
    // ownership explicit rather than relying on an ambient sync context.
    private async Task StartFallbackSyncAsync(CancellationToken ct)
    {
        try
        {
            long sweepCycle = 0;   // #462: numbers the "Sweep cycle" log lines
            while (!ct.IsCancellationRequested)
            {
                var minutes = _configService.Load().MailSyncPollMinutes;

                // Disabled: re-check the setting every 5 minutes so re-enabling it doesn't need a restart.
                var delay = minutes <= 0 ? TimeSpan.FromMinutes(5) : FallbackSyncIntervalOverride ?? TimeSpan.FromMinutes(minutes);
                await Task.Delay(delay, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) break;

                if (_configService.Load().MailSyncPollMinutes <= 0) continue; // still disabled after the wait

                // Time the whole cycle body — reconcile + snapshot + every folder — because the question
                // #462 asks is "does one full cycle run longer than the interval?", and that's the whole
                // loop, not just the folder fetches. Start above ReconcileCurrentFolderAsync. Debug-only,
                // so a normal run pays nothing at the cycle level either.
                var sweepTimer = LogService.DebugMode ? System.Diagnostics.Stopwatch.StartNew() : null;

                // Reconcile the folder the user is currently viewing (#366). It's the one folder with
                // no other live removal signal — a custom folder (any backend) the user is staring at
                // while a message is deleted/moved elsewhere. Reconcile-on-open catches it on
                // navigation; this catches it while they sit on it. Skips virtual/aggregate folders
                // (no single server folder to list) and online mode (no store). One id-only listing.
                //
                // This MUST stay below the poll-disabled check: the setting reads "Off (server push
                // only)" in Settings, so a user who picks it has been told QuickMail will not contact
                // the server on a timer. Reconciling here regardless would make that label untrue for
                // anyone who chose it to avoid exactly that (metered or locked-down networks).
                await ReconcileCurrentFolderAsync(ct).ConfigureAwait(false);

                // Queued mail rides the same timer (#637): a network that came back without Windows
                // noticing, or an account that reconnected quietly, still drains within one poll.
                await DrainOutboxQuietlyAsync(ct).ConfigureAwait(false);

                // A POP3 account that is not connected is tried again here, once per interval, as
                // other mail programs' scheduled checks try every account (#1137). It has no new-mail
                // watcher, and while other accounts keep the app online nothing else retries it. While
                // the app is offline the offline retry loop owns reconnecting, on its own backoff.
                await RetryDisconnectedStoreAccountsAsync().ConfigureAwait(false);

                // Snapshot EVERY non-excluded folder for EVERY account (all backends). Non-Inbox folders
                // have no live watcher — Graph's delta poll and IMAP's IDLE both cover only the Inbox —
                // so mail a server-side rule files into a custom folder at delivery is invisible until the
                // folder is opened or the app restarts (#366). This periodic sweep syncs each folder fully
                // (fetch new + reconcile deletions). The Inbox is included but cheap (kept current by the
                // live watcher). Accounts/_cachedFolders are UI-thread-owned, so snapshot on the UI thread.
                var jobs = new List<(AccountModel Account, MailFolderModel Folder, bool IsInbox)>();
                _ui.Invoke(() =>
                {
                    foreach (var account in Accounts)
                    {
                        // Sweep only accounts that actually connected — the folder cache is restored
                        // from SQLite at launch (#516), so it lists folders for offline accounts too
                        // and every job queued for one of those would just fail.
                        if (!_connectedAccountIds.Contains(account.Id)) continue;
                        if (!_cachedFolders.TryGetValue(account.Id, out var folders)) continue;
                        foreach (var folder in folders)
                        {
                            if (folder.ExcludeFromAllMail) continue;
                            var isInbox = folder.Kind == Models.SpecialFolderKind.Inbox ||
                                          string.Equals(folder.FullName, "INBOX", StringComparison.OrdinalIgnoreCase);
                            jobs.Add((account, folder, isInbox));
                        }
                    }
                });

                // Per-folder cached item counts for the instrumentation (#462, /debug only): one grouped
                // query per account, snapshotted here with the cycle timer PAUSED so the measurement never
                // measures itself (review A). Per folder is then a dictionary lookup, not a query.
                Dictionary<Guid, Dictionary<string, int>>? folderCounts = null;
                if (sweepTimer != null)
                {
                    sweepTimer.Stop();
                    folderCounts = new Dictionary<Guid, Dictionary<string, int>>();
                    foreach (var acctId in jobs.Select(j => j.Account.Id).Distinct())
                        folderCounts[acctId] = await _localStore.CountSummariesByFolderAsync(acctId).ConfigureAwait(false);
                    sweepTimer.Start();
                }

                var sweepNew = 0;
                var pacedDelays = 0;

                foreach (var (account, folder, isInbox) in jobs)
                {
                    if (ct.IsCancellationRequested) break;
                    try
                    {
                        // Per-folder cost instrumentation (#462) — /debug only, so normal runs pay nothing.
                        // Times this one folder and counts the Graph requests it makes, scoped to this async
                        // flow via `using` (so a throwing folder can't leak the scope, and the concurrent
                        // delta poll / navigation isn't misattributed here). The counter is Graph-only, so an
                        // IMAP folder shows "req n/a" rather than a misleading 0 next to a slow time.
                        var debug = LogService.DebugMode;
                        var isGraph = account.BackendKind == BackendKind.MicrosoftGraph;
                        var folderTimer = debug ? Stopwatch.StartNew() : null;
                        using var reqScope = (debug && isGraph) ? Services.Graph.GraphClient.BeginRequestCount() : null;

                        // Fetch new (FolderSynced merges them into the current view) + reconcile
                        // deletions (MessagesRemoved). Runs off the UI thread; the events marshal back.
                        var incoming = await _syncService.SyncFolderFullAsync(account, folder, ct)
                            .ConfigureAwait(false);
                        sweepNew += incoming.Count;
                        // A POP3 Inbox sync is a collection: its server's word on the account (#1137).
                        // Quiet for an account already connected.
                        if (isInbox)
                            _ui.Post(() => ApplyCollectOutcome(account.Id, folder.FullName, true, null, "periodic-check"));

                        if (folderTimer != null)
                        {
                            folderTimer.Stop();
                            var items = folderCounts != null && folderCounts.TryGetValue(account.Id, out var byFolder)
                                ? byFolder.GetValueOrDefault(folder.FullName) : 0;
                            var reqStr = reqScope != null ? $"{reqScope.Count} req" : "req n/a";
                            LogService.Debug(
                                $"Sweep folder [{account.AccountLabel}]/{folder.FullName}: " +
                                $"{folderTimer.Elapsed.TotalSeconds:F1}s, {reqStr}, {items} items, {incoming.Count} new");
                        }

                        if (incoming.Count > 0)
                            _ui.Post(() =>
                            {
                                // Watched conversations first, and in EVERY folder — a watched thread's
                                // next message can land anywhere, which is the point of the folder.
                                // Ordering is load-bearing: both paths share _notifiedMessageKeys, so
                                // running this first means a watched inbox message gets the watched
                                // toast (which says more) rather than the generic one, and gets it once.
                                MaybePlayMailSounds(account, incoming, isInbox);
                                MaybeNotifyWatchedMail(account, incoming);
                                // Toast only for the Inbox (as before) — filtered mail in custom folders
                                // shouldn't pop notifications — but refresh counts for any folder change.
                                if (isInbox)
                                    MaybeNotifyNewMail(account, incoming);
                                ScheduleFolderCountRefresh(account.Id);
                            });
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        LogService.Log($"Sweep sync {account.AccountLabel}/{folder.FullName}", ex);
                        if (isInbox)
                            _ui.Post(() => ApplyCollectOutcome(account.Id, folder.FullName, false, ex, "periodic-check"));
                    }

                    // Pace between folders so a full sweep of a large mailbox doesn't burst Graph into a
                    // 503 "application request queue is full". Sequential + a short gap keeps it gentle.
                    try { await Task.Delay(TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false); pacedDelays++; }
                    catch (OperationCanceledException) { break; }
                }

                // The offline-bodies pass (#637) rides the same timer, after the folders: it picks up
                // where the startup pass stopped (the per-pass cap), and covers an account that was
                // unreachable at launch. Quiet: never lets the sweep die for it.
                if (!ct.IsCancellationRequested)
                    await BackfillOfflineBodiesQuietlyAsync(
                        jobs.Select(j => j.Account).Distinct().ToList(), ct).ConfigureAwait(false);

                // Per-cycle summary at Debug (a measurement aid, not always-on telemetry; #462). The paced
                // figure is the count of delays actually executed × 250 ms — measured, not derived from the
                // folder count, so a cycle cancelled partway doesn't report paced time it never spent (review C).
                if (sweepTimer != null)
                {
                    sweepTimer.Stop();
                    var sweepAccounts = jobs.Select(j => j.Account.Id).Distinct().Count();
                    LogService.Debug(
                        $"Sweep cycle {sweepCycle}: {jobs.Count} folder(s) / {sweepAccounts} account(s), " +
                        $"{sweepTimer.Elapsed.TotalSeconds:F1}s total ({pacedDelays * 0.250:F1}s paced), {sweepNew} new.");
                }
                sweepCycle++;
            }
        }
        catch (OperationCanceledException) { }
    }

    // Reconciles the single real folder currently displayed against the server, purging any message
    // removed elsewhere from the store and the view (#366). Snapshots the UI-thread-owned SelectedFolder
    // /Accounts, then does the id-listing off the UI thread. No-op for virtual/aggregate folders (no one
    // server folder to list) and online mode (no store to reconcile).
    private async Task ReconcileCurrentFolderAsync(CancellationToken ct)
    {
        if (OnlineMode) return;

        AccountModel? account = null;
        MailFolderModel? folder = null;
        _ui.Invoke(() =>
        {
            var f = SelectedFolder;
            if (f == null || f.AccountId == Guid.Empty || IsVirtualFolder(f)) return;
            account = Accounts.FirstOrDefault(a => a.Id == f.AccountId);
            folder  = f;
        });
        if (account == null || folder == null) return;

        try { await _syncService.ReconcileFolderAsync(account, folder, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { LogService.Log("Periodic reconcile of current folder", ex); }
    }

    // ── FolderSynced merge ───────────────────────────────────────────────────────

    // Called on the UI thread by SyncService after each folder sync.
    // Inserts truly new messages into the live collection in sorted order.
    private void OnFolderSynced(IReadOnlyList<MailMessageSummary> incoming)
    {
        // During startup background sync the UI is updated once at the end
        // (in StartBackgroundSyncAsync) rather than folder-by-folder, so that
        // screen readers don't re-announce the focused message on every insert.
        if (_suppressFolderSyncUpdates) return;

        // This was posted from the sync's thread, some time after the server was asked (#1416).
        _readStates.BringUpToDate(incoming);

        // Update sync time whenever any folder syncs (targeted IDLE syncs, manual refreshes, etc.)
        LastSyncText = StringsHelper.Format(Strings.MainVm_SyncedAt, DateTime.Now);

        var selected = SelectedFolder;
        if (selected == null) return;

        IEnumerable<MailMessageSummary> relevant;
        if (selected.FullName == AllMailFolder.FullName)
        {
            // Global "All Mail" - accept messages from every account except shared mailboxes (#31).
            relevant = incoming.Where(m => !IsSharedAccountId(m.AccountId));
        }
        else if (TryGetAccountIdFromSentinel(selected.FullName, out var watchedAccountId))
        {
            // Per-account "All Mail" - only messages belonging to that account.
            relevant = incoming.Where(m => m.AccountId == watchedAccountId);
        }
        else if (selected.FullName == AllFlaggedFolder.FullName)
        {
            // All Flagged Mail — only accept flagged incoming messages (shared mailboxes excluded, #31).
            relevant = incoming.Where(m => m.IsFlagged && !IsSharedAccountId(m.AccountId));
        }
        else if (selected.FullName == AllWatchedFolder.FullName)
        {
            // Watched Conversations — accept arrivals belonging to a watched conversation. This
            // branch IS the feature: a reply to a watched thread joins the open folder during sync
            // with no user action. It must stay above the real-folder branch below, which would
            // otherwise never let an aggregate see these messages. Shared mailboxes are excluded here
            // too (#31), so the live path agrees with the cache read in FetchWatchedAsync.
            relevant = incoming.Where(m => IsWatchedMessage(m) && !IsSharedAccountId(m.AccountId));
        }
        else if (selected.FullName == OutboxFolder.FullName)
        {
            // The Outbox lists the local queue, never synced mail (#637).
            relevant = [];
        }
        else if (IsFolderScopedAggregate(selected.FullName))
        {
            // Folder-scoped virtual folders (All Inboxes / Drafts / Sent / Trash / Archive) —
            // accept messages that came from one of the real folders the aggregate spans.
            // Build a lookup set once so the per-message check is O(1). Sourcing it from the
            // same helper the fetch uses keeps live arrivals and the loaded list in agreement.
            var matchingFolderKeys = new HashSet<(Guid, string)>(
                FolderScopedAggregateSources(selected.FullName)
                    .Select(s => (s.Account.Id, s.Folder.FullName.ToUpperInvariant())));
            relevant = incoming.Where(m =>
                matchingFolderKeys.Contains((m.AccountId, m.FolderName.ToUpperInvariant())));
        }
        else if (TryGetContactMailFromSentinel(selected.FullName, out var contactAddress, out var contactDirection))
        {
            // Contact mail results (#370) — only accept messages that still match the address, and
            // never from a shared mailbox (#31), so the live path agrees with the cache read.
            relevant = incoming.Where(m =>
                MatchesContactAddress(m, contactAddress, contactDirection) && !IsSharedAccountId(m.AccountId));
        }
        else if (TryGetSearchResultsFromSentinel(selected.FullName, out var searchQuery, out var searchAccounts))
        {
            // Search Results (#717): an arrival joins if its row matches. A word only in its body is not
            // known yet — the index has not read it — so such a message joins on the next refresh.
            relevant = incoming.Where(m => BelongsInSearchResults(m, searchQuery, searchAccounts));
        }
        else if (!selected.IsHeader && selected.AccountId != Guid.Empty)
        {
            // Regular folder — only accept messages for this specific folder.
            relevant = incoming.Where(m =>
                m.AccountId == selected.AccountId &&
                string.Equals(m.FolderName, selected.FullName, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            return;
        }

        // Build a lookup map once so dedupe and flag-reconciliation are both O(1) per incoming
        // item instead of O(n) scans — critical in All Mail views with thousands of messages.
        // In aggregate/virtual views, key by the global message identity so an incoming copy from a
        // different folder (e.g. the Gmail All Mail copy of an already-shown INBOX message) is
        // recognized as a duplicate and skipped (issue #220). Real-folder views key by per-folder UID.
        Func<MailMessageSummary, string> keyOf = IsVirtualFolder(selected)
            ? MessageDeduplicator.CollapseKeyFor
            : MessageDeduplicator.PerFolderKeyFor;
        var rawByKey = new Dictionary<string, MailMessageSummary>(_rawMessages.Count);
        foreach (var e in _rawMessages)
            rawByKey.TryAdd(keyOf(e), e);
        var seen = new HashSet<string>(rawByKey.Keys);

        // Collect truly new messages; add them to _rawMessages immediately so the
        // search pool stays in sync with what the list will eventually show.
        var toInsert = new List<MailMessageSummary>();
        // Existing messages whose read-state was reconciled from the server (#269). Their filter
        // membership may have changed (e.g. now-read messages must leave the Unread view), so their
        // presence in the visible list is reconciled after the loop.
        var readReconciled = new List<MailMessageSummary>();
        foreach (var msg in relevant.OrderByDescending(m => m.Date))
        {
            // Reconcile server-flagged state for new incoming messages: a message with
            // \Flagged set on the server but no local flag assignment gets the built-in flag
            // id so it displays correctly.  FlagName/FlagColorHex stay null until the next
            // ResolveFlagNamesAsync call, but FlagId ensures IsFlagged and MatchesFilter work.
            if (msg.IsServerFlagged && msg.FlagId == null)
                msg.FlagId = Models.FlagDefinition.BuiltInFlagId.ToString();

            var key = keyOf(msg);
            if (!seen.Add(key))
            {
                // Existing message: reconcile external state changes made by another client.
                if (rawByKey.TryGetValue(key, out var existing))
                {
                    // Read/unread (#269): a message read (or marked unread) elsewhere — e.g. Gmail
                    // web — must not keep showing the stale state here. IsRead is observable, so this
                    // refreshes the row; folder unread counts reconcile via the debounced,
                    // STATUS-authoritative refresh already scheduled on the sync path.
                    var isRead = ReadStateFor(existing, msg);
                    if (existing.IsRead != isRead)
                    {
                        existing.IsRead = isRead;
                        readReconciled.Add(existing); // its filter membership may have changed
                    }

                    // Flag clear (§9.3): server now reports not-flagged but we still show a flag —
                    // another client cleared it, so clear our local flag to match.
                    if (!msg.IsServerFlagged && existing.FlagId != null)
                        existing.FlagId = null;
                }
                continue;
            }
            _rawMessages.Add(msg);
            if (!MatchesFilter(msg)) continue;
            if (!MatchesDayLimit(msg)) continue;
            if (!string.IsNullOrWhiteSpace(SearchText) && !MatchesSearch(msg)) continue;
            toInsert.Add(msg);
        }

        // #423: live arrivals into an aggregate view must announce their source folder too.
        if (IsVirtualFolder(selected))
            ApplyFolderDisplayNames(toInsert);

        // Watch state is derived and these rows have never been through SetMessages, so stamp them
        // here — in every folder, for the same reason SetMessages does.
        StampWatchedFlags(toInsert);

        // One row at a time for the usual handful: Reset regenerates every row's container, including
        // the focused one, and WPF then moved focus and selection to a different message.
        var rowsChanged = ApplyArrivalsAndStateChanges(toInsert, readReconciled);

        if (toInsert.Count > 0)
        {
            // Increment account inbox counts for messages that landed in an Inbox-kind folder.
            UpdateAccountCountsAfterInsert(toInsert);

            var n = Messages.Count;
            StatusText = n == 0 ? Strings.MainVm_NoMessages : StringsHelper.Count(n, Strings.MainVm_MessageCount_One, Strings.MainVm_MessageCount_Other);
        }

        // Debounced calendar harvest: re-harvest events 2s after the last sync event
        // so we don't harvest on every folder during a multi-folder sync.
        ScheduleCalendarHarvest();

        // Only when rows changed: a group row hears about read and flag changes by itself, and a sync with
        // nothing new is the common case. Each rebuild costs a set of groups over every row.
        if (rowsChanged || ActiveSort == MessageSort.FlaggedFirst) RebuildActiveGroupView();
    }

    /// <summary>
    /// The read state a shown row takes from a fetched message already checked against the ledger. In an
    /// aggregate view that can be the copy in another folder, which knows nothing of a mark made on the shown one.
    /// </summary>
    private bool ReadStateFor(MailMessageSummary shown, MailMessageSummary fetched) =>
        MessageDeduplicator.PerFolderKeyFor(shown) == MessageDeduplicator.PerFolderKeyFor(fetched)
            ? fetched.IsRead
            : _readStates.RecordedStateOf(shown) ?? fetched.IsRead;

    // ── Read/unread reconcile (#462) ──────────────────────────────────────────────
    // Called on the UI thread by SyncService when the periodic sweep finds a cached message whose
    // read/unread state was changed by another client (e.g. read on the phone). The store is already
    // updated; here we refresh the matching visible rows and the folder unread counts. This is the live
    // update the pre-#462 full-window re-fetch used to deliver as a side effect (via OnFolderSynced/#269).
    // Deliberately separate from OnFolderSynced: no new-mail inserts, no toast, no flag reconcile.
    private void OnFolderReadStatesReconciled(IReadOnlyList<MailMessageSummary> changed)
    {
        if (_suppressFolderSyncUpdates) return;
        if (changed.Count == 0) return;
        _readStates.BringUpToDate(changed);

        // Refresh the matching visible rows when a folder is selected. Match by per-folder identity
        // (account, folder, uid) — which the changed summaries carry — so a real-folder view and an
        // aggregate view (whose rows keep their own folder identity) both find the row. The one case this
        // misses is a cross-folder Message-ID duplicate whose displayed representative was collapsed onto
        // a different folder's copy (Gmail labels): the row's indicator then refreshes on next load.
        if (SelectedFolder != null)
        {
            var newReadByKey = new Dictionary<string, bool>(changed.Count);
            foreach (var m in changed)
                newReadByKey[MessageDeduplicator.PerFolderKeyFor(m)] = m.IsRead;

            var affected = new List<MailMessageSummary>();
            foreach (var existing in _rawMessages)
                if (newReadByKey.TryGetValue(MessageDeduplicator.PerFolderKeyFor(existing), out var isRead)
                    && existing.IsRead != isRead)
                {
                    existing.IsRead = isRead;
                    affected.Add(existing);
                }

            if (affected.Count > 0)
            {
                ApplyArrivalsAndStateChanges([], affected);
                RebuildActiveGroupView();
            }
        }

        // Nudge the folder-tree unread badges. NOTE this only acts on IMAP/SMTP accounts — Graph folder
        // counts are server-sourced (GetFoldersAsync) and refresh on interaction, so a quiet Graph
        // folder's badge corrects on next folder open rather than live. The message-list row and the
        // cache are corrected above regardless. (Pre-existing: the sweep's count refresh has always been
        // IMAP-only; this is not introduced by #462.)
        var accountIds = new HashSet<Guid>();
        foreach (var m in changed) accountIds.Add(m.AccountId);
        foreach (var acctId in accountIds)
            ScheduleFolderCountRefresh(acctId);
    }

    // Called on a ThreadPool thread by the change notifier when new mail lands in an inbox.
    // Runs a targeted sync for that account's INBOX so the message appears in the list. Accounts and
    // _cachedFolders are UI-thread-owned, so resolve them on the UI thread before the background sync.
    private void OnInboxNewMailDetected(Guid accountId) => _ui.Post(() =>
    {
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null) return;

        if (!_cachedFolders.TryGetValue(accountId, out var folders)) return;
        var inbox = folders.FirstOrDefault(f =>
            f.Kind == Models.SpecialFolderKind.Inbox ||
            string.Equals(f.FullName, "INBOX", StringComparison.OrdinalIgnoreCase));
        if (inbox is null) return;

        LogService.Log($"IDLE: new mail detected for {account.AccountLabel} INBOX — syncing.");

        // New mail changes server unread counts; refresh them (debounced, STATUS-authoritative).
        ScheduleFolderCountRefresh(accountId);

        _ = Task.Run(async () =>
        {
            try
            {
                var incoming = OnlineMode
                    ? await _syncService.SyncOneFolderOnlineAsync(account, inbox, CancellationToken.None)
                    : await _syncService.SyncOneFolderAsync(account, inbox, CancellationToken.None);

                // Notify on the UI thread so the de-dupe set stays single-thread-owned.
                // Watched first — see MaybeNotifyWatchedMail; the two share a dedup set, so order
                // decides which toast a watched inbox message gets, and guarantees it gets one.
                if (incoming.Count > 0)
                    _ui.Post(() =>
                    {
                        MaybePlayMailSounds(account, incoming, isInbox: true);
                        MaybeNotifyWatchedMail(account, incoming);
                        MaybeNotifyNewMail(account, incoming);
                    });
            }
            catch (Exception ex)
            {
                LogService.Log("IDLE targeted sync", ex);
            }
        });
    });

    // Called on a ThreadPool thread by the change notifier when the Graph delta poll observes inbox
    // messages removed elsewhere (deleted or moved out by another client — Outlook web/desktop/mobile
    // or a server-side rule). The live add-only sync paths never see removals, so without this the
    // rows linger until the next startup reconcile (#366). Deletes them from the store and drops the
    // rows from any view currently showing them, reusing the same UI-removal handler as full-sync
    // reconciliation. Ids match the store because the poll and folder sync read the same backend id
    // type. Resolve UI-thread-owned state (Accounts, _cachedFolders) on the UI thread first.
    private void OnInboxMessagesRemoved(Guid accountId, IReadOnlyList<string> ids) => _ui.Post(() =>
    {
        if (ids.Count == 0) return;
        if (!_cachedFolders.TryGetValue(accountId, out var folders)) return;
        var inbox = folders.FirstOrDefault(f =>
            f.Kind == Models.SpecialFolderKind.Inbox ||
            string.Equals(f.FullName, "INBOX", StringComparison.OrdinalIgnoreCase));
        if (inbox is null) return;

        LogService.Log($"Delta: {ids.Count} inbox message(s) removed elsewhere for {accountId} — dropping from cache/view.");

        // Purge the cache so a later cache-served folder open doesn't resurrect the ghost.
        if (!OnlineMode)
            _localStore.DeleteSummariesAsync(accountId, inbox.FullName, ids)
                .LogFaults("local store: delete delta-removed summaries");

        var removed = ids
            .Select(id => new MailMessageSummary { MessageId = id, AccountId = accountId, FolderName = inbox.FullName })
            .ToList();
        OnMessagesRemoved(removed);

        // Removals change server unread counts; refresh them (debounced, STATUS-authoritative).
        ScheduleFolderCountRefresh(accountId);
    });

    // Shows a Windows toast for genuinely-new inbox mail. Runs on the UI thread (the caller posts
    // it there) so _notifiedMessageKeys is single-thread-owned. Setting is re-read live so a
    // Settings change takes effect without a restart.
    internal void MaybeNotifyNewMail(AccountModel account, IReadOnlyList<MailMessageSummary> incoming)
    {
        // #31: a shared mailbox is excluded from new-mail toasts by default — it is often a high-volume role
        // mailbox and the #456 sweep would toast for each arrival. The per-account opt-in (PR 5) adds it back
        // in; the global master switch below still governs, so a shared mailbox toasts only when both are on.
        if (account.IsShared && !account.NotifyOnNewMail) return;
        if (_notifications is not { IsSupported: true }) return;
        if (!_configService.Load().NotifyOnNewMail) return;

        // Bound session memory: the set only holds keys of messages we've already notified for, but
        // an always-on session could grow it without limit. Clearing risks at most a re-notify for a
        // message still inside the last-50 IDLE fetch window whose Date is after launch — negligible.
        if (_notifiedMessageKeys.Count > 10_000) _notifiedMessageKeys.Clear();

        var fresh = Helpers.NewMailFilter.SelectNew(incoming, _notifyThresholdUtc, _notifiedMessageKeys);

        // #270 diagnostics: the user reports an inflated count that re-notifies every ~30 min. This
        // line tells whether the SAME message re-notifies each cycle (dedup key not matching / session
        // reset) or a genuinely new one arrives — freshUids are the dedup key input, so they pin which
        // mechanism is at play. When a notification actually fires (fresh > 0) it is logged at Log
        // level so it is captured by the Settings → Advanced logging toggle (users don't launch with
        // /debug); the frequent no-op evaluations (fresh == 0, one per IDLE fire and poll cycle) stay
        // Debug-only so a normal log isn't flooded.
        var diag =
            $"NewMail notify [{account.AccountLabel}]: incoming={incoming.Count} " +
            $"unread={incoming.Count(m => !m.IsRead)} fresh={fresh.Count} " +
            $"notifiedSetSize={_notifiedMessageKeys.Count} threshold={_notifyThresholdUtc:o} " +
            $"freshUids=[{string.Join(",", fresh.Select(m => m.MessageId))}]";

        if (fresh.Count == 0)
        {
            LogService.Debug(diag);
            return;
        }

        // Suppress a big catch-up batch: after the machine wakes from sleep or a dropped connection
        // reconnects, all the mail that arrived during the gap is fetched at once and shows up as many
        // "fresh" messages in one evaluation. The startup backlog is already excluded by
        // _notifyThresholdUtc; this is its mid-session equivalent. SelectNew has already marked these
        // as notified (so they won't re-fire), and the count is logged — we just skip the toast so a
        // wake doesn't fire a "9 new messages" burst. Real-time arrivals (a handful at a time) notify
        // normally.
        if (fresh.Count > MaxNotifyBatchSize)
        {
            LogService.Log($"{diag}  — toast suppressed (batch > {MaxNotifyBatchSize}, likely wake/reconnect backlog)");
            return;
        }

        LogService.Log(diag);
        _notifications.ShowNewMail(account.AccountLabel, account.Id, fresh, silent: ToastIsSilent(fresh));
    }

    /// <summary>
    /// Toasts messages that arrived in a watched conversation, in any folder — unlike
    /// <see cref="MaybeNotifyNewMail"/>, which is deliberately inbox-only.
    /// <para><b>Must be called before</b> <see cref="MaybeNotifyNewMail"/>, and is deliberately
    /// passed only the watched subset. Both share <c>_notifiedMessageKeys</c>, and
    /// <c>NewMailFilter.SelectNew</c> <i>consumes</i> everything it is shown — handing it the full
    /// incoming list here would mark ordinary inbox mail as already-notified and silently suppress
    /// the new-mail toast entirely.</para>
    /// </summary>
    // Internal so the ordering contract above can be tested directly — it is the whole correctness
    // argument for this pair of methods and is not observable from any public surface.
    internal void MaybeNotifyWatchedMail(AccountModel account, IReadOnlyList<MailMessageSummary> incoming)
    {
        // #31: a shared mailbox is off by default here too; its per-account opt-in (PR 5) covers watched
        // conversations as well as new mail. The global watched-conversation switch below still governs.
        if (account.IsShared && !account.NotifyOnNewMail) return;
        if (_notifications is not { IsSupported: true }) return;
        if (_watchService == null) return;
        if (!_configService.Load().NotifyOnWatchedConversation) return;

        if (_notifiedMessageKeys.Count > 10_000) _notifiedMessageKeys.Clear();

        var watched = incoming.Where(IsWatchedMessage).ToList();
        if (watched.Count == 0) return;

        var fresh = Helpers.NewMailFilter.SelectNew(watched, _notifyThresholdUtc, _notifiedMessageKeys);
        if (fresh.Count == 0) return;

        // Same wake/reconnect-backlog guard as the new-mail path: SelectNew has already claimed
        // these, so they will not re-fire; only the toast is skipped.
        if (fresh.Count > MaxNotifyBatchSize)
        {
            LogService.Log($"Watched notify [{account.AccountLabel}]: {fresh.Count} fresh " +
                           $"— toast suppressed (batch > {MaxNotifyBatchSize}).");
            return;
        }

        LogService.Log($"Watched notify [{account.AccountLabel}]: {fresh.Count} fresh in watched conversations.");
        _notifications.ShowWatchedMail(account.AccountLabel, account.Id, fresh, silent: ToastIsSilent(fresh));
    }

    /// <summary>
    /// Whether a toast for this mail should leave out the Windows sound: because sounds are on or muted,
    /// or because a rule has already played one for it, which would otherwise make two.
    /// </summary>
    private bool ToastIsSilent(IReadOnlyList<MailMessageSummary> mail) =>
        _sounds is not null && (_sounds.SilencesToasts
            || mail.Any(m => _sounds.WasSoundedByRule(SoundCatalog.MessageKey(m.AccountId, m.MessageId))));

    /// <summary>
    /// Plays the sound for mail that has just arrived (#912). Separate from the toast path on purpose:
    /// that one stops early when toasts are off, its key set is consumed in a tested order, and sharing
    /// it would lose toasts under some combinations of settings. So this has its own set, and the same
    /// rules for what counts: new since launch, the shared-mailbox opt-in, and no sound for a catch-up
    /// backlog. As with toasts, the Inbox gets the new-mail sound and other folders only speak up for a
    /// watched conversation. Keys are consumed even with sounds off, so turning them on doesn't set off
    /// a sound for mail that came in earlier.
    /// </summary>
    internal void MaybePlayMailSounds(AccountModel account, IReadOnlyList<MailMessageSummary> incoming, bool isInbox)
    {
        if (_sounds is null) return;
        if (account.IsShared && !account.NotifyOnNewMail) return;
        if (_soundedMessageKeys.Count > 10_000) _soundedMessageKeys.Clear();

        IReadOnlyList<MailMessageSummary> candidates = isInbox || _watchService is null
            ? (isInbox ? incoming : [])
            : incoming.Where(IsWatchedMessage).ToList();
        var fresh = Helpers.NewMailFilter.SelectNew(candidates, _notifyThresholdUtc, _soundedMessageKeys);

        // Mail a rule has sounded for has had its sound, however long the sync took to get here.
        fresh = fresh.Where(m => !_sounds.WasSoundedByRule(SoundCatalog.MessageKey(m.AccountId, m.MessageId))).ToList();
        if (fresh.Count == 0) return;

        // One sound for the batch, the more specific when it can be heard. The backlog limit is applied
        // to each set on its own, as the two toast paths apply it, so a wake-up's worth of ordinary mail
        // doesn't swallow the reply someone is watching for.
        var watched = _watchService is null ? 0 : fresh.Count(IsWatchedMessage);
        if (watched is > 0 and <= MaxNotifyBatchSize && _sounds.IsAudible(SoundEvent.WatchedMail))
        {
            _sounds.Play(SoundEvent.WatchedMail);
            return;
        }

        // A watched message whose own sound is off is still new mail, as long as it's in the Inbox.
        if (isInbox && fresh.Count <= MaxNotifyBatchSize)
            _sounds.Play(SoundEvent.NewMail);
    }

    // CA1859: the parameter type is fixed by the MessagesRemoved event delegate
    // (Action<IReadOnlyList<MailMessageSummary>>) this handler is bound to in the ctor — narrowing it
    // to List<> would break that method-group subscription. The analyzer only flags it because
    // OnInboxMessagesRemoved (#366 delta path) also calls it directly with a List; that call site can't
    // dictate the delegate-bound signature.
#pragma warning disable CA1859
    private void OnMessagesRemoved(IReadOnlyList<MailMessageSummary> removed)
    {
        // Build a key→item map once so each removed key is an O(1) lookup
        // instead of a Messages.FirstOrDefault scan per item.
        var byKey = new Dictionary<(string, Guid, string), MailMessageSummary>(Messages.Count);
        foreach (var e in Messages)
            byKey[(e.MessageId, e.AccountId, e.FolderName)] = e;

        // Build a key set for fast _rawMessages removal.
        var removedKeys = new HashSet<(string, Guid, string)>(removed.Count);
        foreach (var msg in removed)
            removedKeys.Add((msg.MessageId, msg.AccountId, msg.FolderName));

        // Capture which messages are still in _rawMessages before removal so we only
        // decrement inbox counts for messages we're actually removing here.  Messages
        // removed by DeleteMessagesAsync have already been cleaned from _rawMessages
        // (and their counts decremented), so they won't appear in this set.
        var rawKeys = new HashSet<(string, Guid, string)>(
            _rawMessages.Select(m => (m.MessageId, m.AccountId, m.FolderName)));
        var actuallyRemovedFromRaw = removed
            .Where(m => rawKeys.Contains((m.MessageId, m.AccountId, m.FolderName)))
            .ToList();

        _rawMessages.RemoveAll(m => removedKeys.Contains((m.MessageId, m.AccountId, m.FolderName)));

        // Update account inbox counts for the messages we actually removed from _rawMessages.
        UpdateAccountCountsAfterRemoval(actuallyRemovedFromRaw);

        var leaving = new List<MailMessageSummary>(removed.Count);
        foreach (var msg in removed)
        {
            var key = (msg.MessageId, msg.AccountId, msg.FolderName);
            if (byKey.Remove(key, out var existing)) leaving.Add(existing);
        }

        LandBeforeBackgroundRemoval(leaving, closeOpenMessage: true);
        foreach (var row in leaving) Messages.Remove(row);
        CloseTabsAfterBackgroundRemoval(removed);

        if (removed.Count > 0)
            StatusText = StringsHelper.Format(Strings.MainVm_MessagesCountNoPeriod, Messages.Count);

        RebuildActiveGroupView();
    }
#pragma warning restore CA1859

    private int _lastRulesMatchCount;
    private DateTime _lastRulesRunTime;

    private void OnRulesApplied(int matchCount)
    {
        _lastRulesMatchCount = matchCount;
        _lastRulesRunTime = DateTime.Now;
        UpdateRulesStatusText();
    }

    /// <summary>What the status bar's rule summary says in a shared mailbox's folders (#678).</summary>
    internal static string SharedMailboxRulesStatus => Strings.MainVm_SharedMailboxRulesStatus;

    public void UpdateRulesStatusText()
    {
        // The count below covers every account, so in a shared mailbox's folder it would read as if those
        // rules ran there. Say where that mailbox's rules are instead (#678).
        if (RulesAccountContext is Guid context && ResolveAccountById(context) is { IsShared: true })
        {
            RulesStatusText = SharedMailboxRulesStatus;
            return;
        }

        List<MailRule> all;
        try { all = _ruleService.LoadRules(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not "No active client-side rules": none are running, but not because there are none (#700).
            RulesStatusText = Strings.MainVm_RulesCantBeRead;
            return;
        }

        // A rule saved against a shared mailbox is kept but does not run (#678), so it is not "active".
        var rules = all
            .Where(r => r.AccountId is not Guid id || ResolveAccountById(id) is not { IsShared: true })
            .ToList();
        int active = rules.Count(r => r.IsEnabled);
        int disabled = rules.Count(r => !r.IsEnabled);

        if (active == 0)
        {
            RulesStatusText = Strings.MainVm_NoActiveRules;
            return;
        }

        RulesStatusText = RulesSummaryText(active, disabled, _lastRulesMatchCount,
            _lastRulesRunTime == default ? null : RegionalDates.ShortTime(_lastRulesRunTime));
    }

    /// <summary>
    /// The status bar's rules summary when some rules are active. <paramref name="lastRun"/> is the
    /// time the rules last ran, or null when they have not run yet.
    /// </summary>
    internal static string RulesSummaryText(int active, int disabled, int matched, string? lastRun) =>
        (matched > 0, lastRun == null) switch
        {
            (true, true)  => StringsHelper.Format(Strings.MainVm_RulesStatusMatchedNotRun, active, disabled, matched),
            (true, false) => StringsHelper.Format(Strings.MainVm_RulesStatusMatched, active, disabled, matched, lastRun),
            (false, true) => StringsHelper.Format(Strings.MainVm_RulesStatusNotRun, active, disabled),
            _             => StringsHelper.Format(Strings.MainVm_RulesStatus, active, disabled, lastRun),
        };

    // Stores raw messages and applies all active filters.
    private void SetMessages(IEnumerable<MailMessageSummary> messages)
    {
        var list = messages as List<MailMessageSummary> ?? messages.ToList();
        _readStates.BringUpToDate(list);
        // Aggregate/virtual views union multiple folders, so one physical message can arrive as
        // several per-folder copies (notably Gmail: INBOX + All Mail + labels). Collapse them to one
        // representative here (issue #220). Single real-folder views show their own contents as-is.
        // Note: _cachedFolders is restored from the local store before the first cached load since
        // #516, so ResolveFolderKind usually has real kinds even at launch and the preferred Inbox
        // representative is picked correctly straight away. On a profile that has never persisted a
        // folder list (first run, fresh --profileDir, rebuilt mail.db) it is still empty, ranking is
        // neutral (date/name tie-break), and the representative settles on the first fetch — collapse
        // is correct either way.
        var isReload = IsReloadOfShownFolder();
        string? stampedFor = null;
        var isVirtual = IsVirtualFolder(SelectedFolder);
        if (isVirtual)
            list = MessageDeduplicator.CollapseForAggregate(list, ResolveFolderKind);
        if (isReload)
            list = AdoptShownRows(list, isVirtual);
        if (isVirtual)
        {
            ApplyFolderDisplayNames(list);
            stampedFor = SelectedFolder!.FullName;
        }
        _rawMessages = list;
        _rawMessagesStampedForView = stampedFor;
        // Watch state is derived, not persisted, so it has to be stamped onto every freshly
        // materialized row — in every folder, not just the watched one. The row's spoken "watched"
        // field is meant to be readable wherever the message appears.
        StampWatchedFlags(_rawMessages);
        if (!_showPreview)
            foreach (var m in _rawMessages) m.Preview = string.Empty;
        else
            foreach (var m in _rawMessages) m.Preview = TruncatePreview(m.Preview, _previewLines);
        // The index's last answer was about the messages that were here before; drop it so it is not applied
        // to these, and ask again once the list shows them (#717).
        // A reload keeps it until the new one arrives: the rows are largely the same, and without it every
        // row matched only on its body would count as leaving and take the user's place with it.
        if (!isReload && !string.IsNullOrWhiteSpace(SearchText)) _searchMatcher = null;
        if (isReload) ApplyReloadedMessages();
        else ApplyFiltersAndSearch();
        _messagesShownFor = SelectedFolder is { } shown ? (shown.AccountId, shown.FullName) : null;
        RefreshSearchIndexForNewMessages(isReload);
    }

    // ── Keeping the user's place across a reload ─────────────────────────────────
    //
    // A reload of the open folder is not the user going anywhere. Reconnecting, the end of the startup
    // sync, a rule run and F5 all land here, and they used to replace every row with a new object:
    // the selection had nothing left to point at, and focus went to the top of the list.

    /// <summary>The most rows a change may touch and still be made one row at a time. Past this, one
    /// replacement reads better than a structure-changed event per row.</summary>
    private const int MaxInPlaceListEdits = 10;

    /// <summary>The folder whose messages the list holds. Navigation clears it, so only a reload of
    /// the same folder, with nobody having asked to go there, keeps the user's place.</summary>
    private (Guid AccountId, string FullName)? _messagesShownFor;

    /// <summary>Whether focus, in the active window, is on the message list. A background removal may
    /// only move focus when it is, or in the message being closed: otherwise the user is somewhere else
    /// and stays there.</summary>
    public event Func<bool>? MessageListHasFocusQuery;

    /// <summary>Whether focus, in the active window, is in the reading pane.</summary>
    public event Func<bool>? ReadingPaneHasFocusQuery;

    /// <summary>Whether focus is in a pane beside the messages: the folder tree, the account list, the tab strip or
    /// the status bar.</summary>
    public event Func<bool>? SidePaneHasFocusQuery;

    /// <summary>An empty list has no place to keep, and the rows arriving in it have to replace it:
    /// the replacement is what moves focus into a folder that had nothing cached.</summary>
    private bool IsReloadOfShownFolder() =>
        Messages.Count > 0
        && SelectedFolder is { } folder
        && _messagesShownFor is { } shown
        && shown.AccountId == folder.AccountId
        && string.Equals(shown.FullName, folder.FullName, StringComparison.Ordinal);

    private void ClearMessagesUnlessReloading()
    {
        if (!IsReloadOfShownFolder()) Messages.Clear();
    }

    /// <summary>
    /// Swaps each freshly loaded message for the row already showing it, brought up to date. The row
    /// instance is what the selection, the row's container and any open tab are holding on to.
    /// </summary>
    private List<MailMessageSummary> AdoptShownRows(List<MailMessageSummary> fresh, bool isVirtual)
    {
        Func<MailMessageSummary, string> keyOf = isVirtual
            ? MessageDeduplicator.CollapseKeyFor
            : MessageDeduplicator.PerFolderKeyFor;

        var existing = new Dictionary<string, MailMessageSummary>(_rawMessages.Count);
        // The list first: All Mail's and the saved views' server pass adds new rows to it alone, and a
        // row on screen beats a hidden twin.
        foreach (var row in Messages) existing.TryAdd(keyOf(row), row);
        foreach (var row in _rawMessages) existing.TryAdd(keyOf(row), row);

        var adopted = new List<MailMessageSummary>(fresh.Count);
        foreach (var msg in fresh)
        {
            // Removed once used: two fresh rows with one key must not become one row shown twice.
            if (existing.Remove(keyOf(msg), out var row))
            {
                // Trimmed first, or every kept row would announce a long preview and then the short one.
                msg.Preview = _showPreview ? TruncatePreview(msg.Preview, _previewLines) : string.Empty;
                row.CopyLoadedStateFrom(msg);
                adopted.Add(row);
            }
            else
            {
                adopted.Add(msg);
            }
        }
        return adopted;
    }

    private void ApplyReloadedMessages()
    {
        var target = ComputeVisibleMessages();
        if (ListMerge.CanApplyInPlace(Messages, target, MaxInPlaceListEdits))
        {
            var staying = new HashSet<MailMessageSummary>(target);
            LandBeforeBackgroundRemoval(Messages.Where(m => !staying.Contains(m)).ToList());
            ListMerge.ApplyInPlace(Messages, target);
            // Regardless of whether a row moved: a kept row's new subject can regroup it, and the rebuild
            // changes nothing on screen if the groups come out the same.
            RebuildActiveGroupView();
        }
        else
        {
            ReplaceMessagesKeepingPosition(new BatchObservableCollection<MailMessageSummary>(target));
        }
        ReportVisibleCount();
    }

    /// <summary>
    /// Makes a change to the visible rows without moving the user: one row at a time when it is small,
    /// so the focused row's container survives, and one replacement when it is not.
    /// </summary>
    /// <param name="leaving">The shown rows the change removes.</param>
    /// <param name="edits">How many rows it inserts or removes.</param>
    /// <param name="edit">The change, written against whichever list it is given.</param>
    private void EditMessageList(
        IReadOnlyList<MailMessageSummary> leaving, int edits, Action<IList<MailMessageSummary>> edit)
    {
        if (edits == 0) return;
        LandBeforeBackgroundRemoval(leaving);
        if (edits <= MaxInPlaceListEdits)
        {
            edit(Messages);
            return;
        }
        var next = new BatchObservableCollection<MailMessageSummary>(Messages);
        edit(next);
        ReplaceMessagesKeepingPosition(next);
    }

    /// <summary>The row a replacement of <see cref="Messages"/> is keeping the user on, readable while
    /// that replacement is being announced. The View needs it because WPF, once the new rows are laid
    /// out, selects whichever row sits at the old focused index, overriding the selection made here.</summary>
    internal MailMessageSummary? RowKeptByReplacement { get; private set; }

    /// <summary>True while <see cref="Messages"/> is being replaced with nobody having asked to go
    /// anywhere. Unlike a navigation, that does not bring focus into the list from somewhere else.</summary>
    internal bool IsReplacingInBackground { get; private set; }

    private void ReplaceMessagesKeepingPosition(BatchObservableCollection<MailMessageSummary> next)
    {
        var previous = SelectedMessage;
        var previousIndex = previous == null ? -1 : Messages.IndexOf(previous);
        // With a message open, its neighbour is never the answer: see LandBeforeBackgroundRemoval.
        var keep = previous == null || next.Count == 0 ? null
            : next.Contains(previous) ? previous
            : IsMessageOpen ? null
            : next[Math.Clamp(previousIndex, 0, next.Count - 1)];

        RowKeptByReplacement = keep;
        IsReplacingInBackground = true;
        Messages = next;   // the ListView's two-way SelectedItem binding clears SelectedMessage here
        IsReplacingInBackground = false;
        RowKeptByReplacement = null;

        if (previous != null) SelectedMessage = keep;
    }

    /// <summary>
    /// A row the user did not touch is about to leave, and it may be the selected one. Selection moves
    /// to its neighbour first, and focus goes with it if focus was on the list (#667 explains why the
    /// focus move has to come before the removal). Focus anywhere else stays where it is.
    /// </summary>
    /// <param name="closeOpenMessage">The message is gone from the server, so an open copy closes.
    /// False when it has only left this view, say by being read in the Unread filter.</param>
    private void LandBeforeBackgroundRemoval(IReadOnlyList<MailMessageSummary> leaving, bool closeOpenMessage = false)
    {
        if (leaving.Count == 0 || SelectedMessage is not { } selected || !leaving.Contains(selected)) return;

        // The reading pane is still showing this message. Selecting its neighbour would point Delete and
        // Archive at a message the user cannot see, so nothing is selected until the pane closes.
        // Asked first: closing the pane is what takes focus out of the message, and leaves it on an
        // empty page if nothing moves it.
        var focusOnList = MessageListHasFocusQuery?.Invoke() == true;
        if (IsMessageOpen && !closeOpenMessage)
        {
            SelectedMessage = null;
            // F6 back to the list with the message still open: the focused row is the one going. With
            // nothing selected the view puts focus on the list itself (#670).
            if (focusOnList && ViewMode == ViewMode.Messages) MessageListFocusNowRequested?.Invoke();
            return;
        }

        var focusIsHere = focusOnList || (IsMessageOpen && ReadingPaneHasFocusQuery?.Invoke() == true);
        if (closeOpenMessage && IsMessageOpen)
        {
            MessageDetail = null;
            IsMessageOpen = false;
        }

        SelectedMessage = FindSurvivorOf(leaving);
        // With no survivor this still asks: the row holding focus is about to go, and the view then
        // puts focus on the list itself (#670).
        if (focusIsHere && ViewMode == ViewMode.Messages)
            MessageListFocusNowRequested?.Invoke();
    }

    private bool ShouldShowInList(MailMessageSummary m) =>
        MatchesFilter(m) && MatchesDayLimit(m)
        && (string.IsNullOrWhiteSpace(SearchText) || MatchesSearch(m));

    /// <summary>
    /// Inserts <paramref name="arrivals"/>, and brings the list into line for <paramref name="changed"/>,
    /// messages whose read state changed: a now-read message leaves the Unread view and a now-unread
    /// one comes back to it.
    /// </summary>
    /// <returns>Whether any row joined or left the list.</returns>
    private bool ApplyArrivalsAndStateChanges(
        List<MailMessageSummary> arrivals, List<MailMessageSummary> changed)
    {
        var comingBack = changed.Where(m => ShouldShowInList(m) && !Messages.Contains(m)).ToList();
        var leaving    = changed.Where(m => !ShouldShowInList(m) && Messages.Contains(m)).ToList();

        EditMessageList(leaving, arrivals.Count + comingBack.Count + leaving.Count, list =>
        {
            foreach (var m in leaving) list.Remove(m);
            foreach (var m in arrivals) InsertMessageSorted(m, list);
            foreach (var m in comingBack) InsertMessageSorted(m, list);
        });
        return arrivals.Count + comingBack.Count + leaving.Count > 0;
    }

    /// <summary>
    /// Resolves a message's source folder to its <see cref="SpecialFolderKind"/> from the cached
    /// folder list, so the deduplicator can rank representative copies (e.g. prefer the Inbox copy
    /// over a Gmail All Mail copy). Returns <see cref="SpecialFolderKind.None"/> for ordinary
    /// folders/labels or when the folder is not in the cache.
    /// </summary>
    private SpecialFolderKind ResolveFolderKind(MailMessageSummary msg)
    {
        if (_cachedFolders.TryGetValue(msg.AccountId, out var folders))
            foreach (var f in folders)
                if (string.Equals(f.FullName, msg.FolderName, StringComparison.OrdinalIgnoreCase))
                    return f.Kind;
        return SpecialFolderKind.None;
    }

    /// <summary>
    /// #423: stamps each row's source location so the accessible name can announce it in aggregate/
    /// virtual views. Account-qualified as "&lt;account&gt; -- &lt;folder&gt;" (e.g. "icanbrew -- Inbox")
    /// ONLY when the current VIEW spans more than one account — decided by
    /// <see cref="AggregateSpansMultipleAccounts"/> from the view identity (per-account All Mail vs
    /// global aggregate vs the saved view's folder set), NOT from the visible rows, so a global All Mail
    /// dominated by one account's mail still qualifies. A single-account view (per-account All Mail, a
    /// single-account saved view) announces the folder alone ("Inbox") to avoid repeating the account.
    /// <see cref="MailMessageSummary.FolderName"/> is a raw backend id (a Graph folder id, or an IMAP
    /// path), mapped through the cached folder list to the display name. On a lookup miss the existing
    /// value is left untouched (empty for fresh rows, or a caller-supplied plain-name fallback) — never
    /// a raw id. Only called for virtual views; single-folder views leave
    /// <see cref="MailMessageSummary.FolderDisplayName"/> empty (folder implied).
    /// </summary>
    private void ApplyFolderDisplayNames(List<MailMessageSummary> list)
    {
        if (list.Count == 0) return;

        // Precompute lookups once so this is O(messages), not O(messages × folders) (Kelly's review):
        // account id → label, and (account, folder full-name) → folder display name.
        var accountLabels = new Dictionary<Guid, string>();
        foreach (var a in Accounts) accountLabels[a.Id] = a.AccountLabel;
        StampFolderDisplayNames(list, AggregateSpansMultipleAccounts(), accountLabels, ShownFolderNames(_cachedFolders));
    }

    /// <summary>
    /// (account, folder full-name) → the folder's name as shown, in the UI language: the Inbox
    /// QuickMail names reads "Postvak IN" in Dutch (#1313). Display text for row locations and their
    /// speech, never stored.
    /// </summary>
    internal static Dictionary<(Guid, string), string> ShownFolderNames(IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders)
    {
        var folderNames = new Dictionary<(Guid, string), string>();
        foreach (var kvp in cachedFolders)
            foreach (var f in kvp.Value)
                folderNames[(kvp.Key, f.FullName)] = f.ShownName;
        return folderNames;
    }

    /// <summary>
    /// #451: re-labels the rows already on screen in an aggregate/virtual view after the folder list
    /// changes. A row stamped while <see cref="_cachedFolders"/> did not know its folder is correctly
    /// left blank (never a raw id), and before #451 nothing labelled it once the folders arrived, so
    /// the source folder stayed silent until the user navigated away and back. That happens when the
    /// message cache has rows but the persisted folder list does not cover them: the first launch
    /// after upgrading from a version before #516 (0.8.38 or earlier), which persisted no folder
    /// list, or a folder save that failed or was cut off. A folder renamed on the server (a Graph
    /// folder keeps its id and gets a new display name) is relabelled the same way.
    /// <para>Runs on the UI thread: its one caller, <see cref="RebuildFolderListFromCache"/>, replaces
    /// the bound <see cref="Folders"/> collection. O(rows) with the same precomputed lookups as a load,
    /// and only on a folder-list rebuild, never per message; a row whose label is unchanged raises no
    /// PropertyChanged, so an already-labelled list costs no UI work.</para>
    /// <para>Does not re-run <see cref="MessageDeduplicator.CollapseForAggregate"/>: a Gmail message
    /// whose representative was picked before folder kinds were known may keep its "[Gmail]/All Mail"
    /// label until the view is reloaded. That predates #451.</para>
    /// </summary>
    private void RestampDisplayedFolderLabels()
    {
        // Only the aggregate these rows were stamped for: a single real folder's rows carry no label,
        // and rows left over from the previous view mid-navigation (or under the calendar) are not
        // the current view's to label.
        if (_rawMessagesStampedForView == null) return;
        if (!string.Equals(SelectedFolder?.FullName, _rawMessagesStampedForView, StringComparison.Ordinal)) return;

        // _rawMessages and Messages, by reference: the phase-2 server fetches of All Mail, per-account
        // All Mail and saved views insert their rows straight into Messages without adding them to
        // _rawMessages, and those rows are on screen too.
        var rows = _rawMessages.Union(Messages, ReferenceEqualityComparer.Instance)
                               .Cast<MailMessageSummary>()
                               .ToList();
        ApplyFolderDisplayNames(rows);
    }

    /// <summary>
    /// Whether the current aggregate/virtual view spans more than one account — the account prefix is
    /// added only then (#423). Decided by the VIEW, not by which accounts happen to be visible: global
    /// All Mail spans every account even if one dominates the list and the others are barely present,
    /// while per-account All Mail is a single account whose name is already implied. A single-account
    /// saved view stays folder-only; a multi-account one qualifies.
    /// </summary>
    private bool AggregateSpansMultipleAccounts()
        => AggregateSpansMultipleAccounts(SelectedFolder?.FullName, SavedViews, Accounts.Count);

    /// <summary>
    /// Pure decision for the account-qualification (#423), extracted so it's directly testable — this
    /// is the piece that regressed once (a content-based version dropped the prefix when one account
    /// dominated the list). Decided by the VIEW identity, never by row content: per-account All Mail →
    /// one account (false); a saved view → the distinct accounts among its folders; global aggregates
    /// (All Mail / All Inboxes / Sent / Trash / Flagged) and contact-mail → <paramref name="accountCount"/>
    /// &gt; 1, since they span every account.
    /// </summary>
    internal static bool AggregateSpansMultipleAccounts(
        string? viewFullName, IEnumerable<SavedView> savedViews, int accountCount)
    {
        if (viewFullName == null) return false;

        // Per-account All Mail → the single account is already implied by the view itself.
        if (TryGetAccountIdFromSentinel(viewFullName, out _)) return false;

        // Saved view → count the distinct accounts among its folders.
        if (TryGetViewIdFromSentinel(viewFullName, out var viewId) ||
            TryGetViewAllIdFromSentinel(viewFullName, out viewId))
        {
            var sv = savedViews.FirstOrDefault(v => v.Id == viewId);
            if (sv != null)
                return sv.Folders.Select(f => f.AccountId).Distinct().Count() > 1;
        }

        return accountCount > 1;
    }

    /// <summary>
    /// Pure stamping logic for <see cref="ApplyFolderDisplayNames"/>, extracted so the format and its
    /// fallbacks are directly testable (#423). Sets each row's
    /// <see cref="MailMessageSummary.FolderDisplayName"/> to the folder alone ("Inbox"), or account-
    /// qualified "&lt;account&gt; -- &lt;folder&gt;" when <paramref name="qualifyAccount"/> is set.
    /// </summary>
    /// <param name="list">The batch to stamp.</param>
    /// <param name="qualifyAccount">True to prefix "&lt;account&gt; -- " (view spans &gt;1 account).</param>
    /// <param name="accountLabels">account id → display label.</param>
    /// <param name="folderNames">(account, folder full-name) → folder display name; case-sensitive
    /// (Ordinal): FolderName is captured from the same folder.FullName (a Graph id / IMAP path).</param>
    internal static void StampFolderDisplayNames(
        List<MailMessageSummary> list,
        bool qualifyAccount,
        IReadOnlyDictionary<Guid, string> accountLabels,
        IReadOnlyDictionary<(Guid, string), string> folderNames)
    {
        if (list.Count == 0) return;

        foreach (var m in list)
        {
            // Folder must be known — never announce a raw backend id. On a miss leave whatever's there
            // (empty for fresh rows, or a caller's plain-name fallback), don't clobber it to empty.
            if (!folderNames.TryGetValue((m.AccountId, m.FolderName), out var folder)
                || string.IsNullOrEmpty(folder))
                continue;

            m.FolderDisplayName = qualifyAccount
                && accountLabels.TryGetValue(m.AccountId, out var label) && !string.IsNullOrEmpty(label)
                ? StringsHelper.Format(Strings.MainVm_FolderInAccount, label, folder)
                : folder;
        }
    }

    // Re-applies the status filter and search text to _rawMessages.
    // Called by SetMessages() and OnSearchTextChanged(); OnMessagesChanged()
    // automatically triggers group rebuilds when Messages is replaced.
    private void ApplyFiltersAndSearch()
    {
        Messages = new BatchObservableCollection<MailMessageSummary>(ComputeVisibleMessages());
        ReportVisibleCount();
    }

    private List<MailMessageSummary> ComputeVisibleMessages()
    {
        IEnumerable<MailMessageSummary> result = _rawMessages;
        if (ActiveFilter != MessageFilter.All)
            result = result.Where(MatchesFilter);
        if (ActiveFilter == MessageFilter.Flagged && _activeFlagFilterId != null)
            result = result.Where(m => m.FlagId == _activeFlagFilterId);
        if (ActiveDayLimit.HasValue)
            result = result.Where(MatchesDayLimit);
        if (!string.IsNullOrWhiteSpace(SearchText))
            result = result.Where(MatchesSearch);
        result = ActiveSort switch
        {
            MessageSort.DateAscending   => result.OrderBy(m => m.Date),
            MessageSort.AlphaAscending  => result.OrderBy(m => m.Subject, StringComparer.OrdinalIgnoreCase),
            MessageSort.AlphaDescending => result.OrderByDescending(m => m.Subject, StringComparer.OrdinalIgnoreCase),
            MessageSort.FlaggedFirst    => result.OrderBy(m => m.IsFlagged ? 0 : 1).ThenByDescending(m => m.Date),
            _                           => result.OrderByDescending(m => m.Date),
        };
        return result.ToList();
    }

    private void ReportVisibleCount()
    {
        // Keep the status bar count in sync with whatever is currently visible.
        // Folder-load methods set a more descriptive status text immediately after
        // calling SetMessages, so this value is overwritten during loads and only
        // "sticks" for user-triggered changes (filter, search, sort).
        // The calendar empties the message list as it opens, so the count here would be "No messages",
        // spoken over every calendar, empty or not. A mail count means nothing there: clear it, silently.
        // The calendar says what it holds itself, and its list shows "No appointments" when empty.
        if (IsCalendarView)
        {
            SetStatusSilently(string.Empty);
            return;
        }

        var n = Messages.Count;
        var count = n == 0 ? Strings.MainVm_NoMessages : StringsHelper.Count(n, Strings.MainVm_MessageCount_One, Strings.MainVm_MessageCount_Other);

        // While a search filters the list, its own "N messages found" is what says the count, so the
        // status bar takes it without speaking it a second time.
        if (!IsSearchFiltering)
        {
            StatusText = count;
        }
        else
        {
            SetStatusSilently(count);
            SearchAnnouncement = n == 0
                ? Strings.MainVm_NoMessagesFound
                : StringsHelper.Count(n, Strings.MainVm_MessagesFound_One, Strings.MainVm_MessagesFound_Other);
        }
    }

    private bool MatchesFilter(MailMessageSummary msg) => ActiveFilter switch
    {
        MessageFilter.Unread          => !msg.IsRead && !msg.IsReplied && !msg.IsForwarded,
        MessageFilter.Read            => msg.IsRead,
        MessageFilter.WithAttachments => msg.HasAttachments,
        MessageFilter.Replied         => msg.IsReplied,
        MessageFilter.Forwarded       => msg.IsForwarded,
        MessageFilter.ToMe            => !msg.IsMailingList && Accounts.Any(a => msg.To.Contains(a.Username, StringComparison.OrdinalIgnoreCase)),
        MessageFilter.Flagged         => msg.IsFlagged,
        MessageFilter.Watched         => IsWatchedMessage(msg),
        _                             => true,
    };

    // Returns true when no day limit is active, so callers can chain this with
    // MatchesFilter without an explicit ActiveDayLimit.HasValue guard at every site.
    private bool MatchesDayLimit(MailMessageSummary msg)
        => !ActiveDayLimit.HasValue || msg.Date >= DateTimeOffset.Now.AddDays(-ActiveDayLimit.Value);

    // Populates FlagName and FlagColorHex on messages that have a FlagId set but no
    // display name — which is the case for every cache load, since ReadSummariesAsync
    // only reads flag_id. Skips gracefully when _flagService is not wired up.
    private async Task ResolveFlagNamesAsync(IList<MailMessageSummary> messages)
    {
        if (_flagService == null) return;
        var flagged = messages.Where(m => m.FlagId != null).ToList();
        if (flagged.Count == 0) return;
        var defs = await _flagService.LoadFlagDefinitionsAsync();
        var lookup = new Dictionary<Guid, FlagDefinition>(defs.Count);
        foreach (var d in defs) lookup[d.Id] = d;
        foreach (var m in flagged)
        {
            if (m.FlagId != null && Guid.TryParse(m.FlagId, out var fid) && lookup.TryGetValue(fid, out var def))
            {
                m.FlagName     = def.Name;
                m.FlagColorHex = def.ColorHex;
            }
        }
    }

    // Binary-insert into the descending-by-date Messages collection.
    private void InsertMessageSorted(MailMessageSummary msg) => InsertMessageSorted(msg, Messages);

    private void InsertMessageSorted(MailMessageSummary msg, IList<MailMessageSummary> list)
    {
        if (!_showPreview) msg.Preview = string.Empty;
        else msg.Preview = TruncatePreview(msg.Preview, _previewLines);
        int lo = 0, hi = list.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (list[mid].Date >= msg.Date) lo = mid + 1;
            else hi = mid;
        }
        list.Insert(lo, msg);
    }

    // Copies server-fresh mutable state onto an existing message already in the list.
    // Observable properties fire PropertyChanged automatically so the UI updates in place
    // without removing and re-inserting the row (which would lose selection/focus).
    private void ReconcileMessageState(MailMessageSummary existing, MailMessageSummary fresh)
    {
        existing.IsRead         = ReadStateFor(existing, fresh);
        existing.IsReplied      = fresh.IsReplied;
        existing.IsForwarded    = fresh.IsForwarded;
        existing.HasAttachments = fresh.HasAttachments;
        existing.FlagId         = fresh.FlagId;
        existing.FlagName       = fresh.FlagName;
        existing.FlagColorHex   = fresh.FlagColorHex;
        existing.IsServerFlagged = fresh.IsServerFlagged;
    }

    /// <summary>
    /// Removes messages that vanished from the server within the fetched range (deleted in another
    /// client). Scoped per folder to the returned date range so messages older than the fetch window
    /// — simply not returned — are not wrongly dropped. Call after an aggregate/virtual merge.
    /// </summary>
    private void RemoveVanishedMessages(IReadOnlyList<MailMessageSummary> newMessages)
    {
        // Key by global message identity, not per-folder UID: in a deduped aggregate view the shown
        // row is one representative copy, but a sibling copy in another folder keeps the message
        // present. Removing on the per-folder key alone would drop the representative when only its
        // home-folder copy vanished (e.g. a Gmail message archived out of INBOX while its All Mail
        // copy remains) — a message that merely moved, not deleted (issue #220). CollapseKeyFor
        // falls back to the per-folder key for messages with no Message-ID, preserving old behavior.
        //
        // Only folders whose listing can prove a deletion are scoped (#1113 review). A POP3 fetch
        // returns its window plus whatever it just collected, whatever that message's Date header
        // says, so one resent or delayed message dated last year would otherwise widen the "fetched
        // range" back to then and drop every shown row in between that the window did not return.
        //
        // Nor can an IMAP fetch, except in online mode: with a cache it asks only for what is newer (#1385). The
        // answer is new mail, whatever its date, or the folder's last message when there is none. Mail deleted
        // elsewhere leaves when its folder is next checked against the server's full id list. Microsoft 365 has
        // no "newer than": each fetch lists the newest messages again, so there it does count.
        var fetchedKeys = new HashSet<string>(StringComparer.Ordinal);
        var minDateByFolder = new Dictionary<(Guid, string), DateTimeOffset>();
        var authoritative = new Dictionary<Guid, bool>();
        foreach (var m in newMessages)
        {
            fetchedKeys.Add(MessageDeduplicator.CollapseKeyFor(m));
            if (!authoritative.TryGetValue(m.AccountId, out var proves))
                authoritative[m.AccountId] = proves = _imap.ListingIsAuthoritativeForDeletions(m.AccountId)
                    && (OnlineMode || ResolveAccountById(m.AccountId)?.BackendKind == BackendKind.MicrosoftGraph);
            if (!proves) continue;
            var fk = (m.AccountId, m.FolderName);
            if (!minDateByFolder.TryGetValue(fk, out var min) || m.Date < min)
                minDateByFolder[fk] = m.Date;
        }

        var vanished = Messages.Where(m =>
            minDateByFolder.TryGetValue((m.AccountId, m.FolderName), out var min) &&
            m.Date >= min &&
            !fetchedKeys.Contains(MessageDeduplicator.CollapseKeyFor(m))).ToList();
        if (vanished.Count == 0) return;

        // Mirror RemoveFromActiveViewAsync: remove from the backing _rawMessages too (else they
        // reappear when ApplyFiltersAndSearch rebuilds Messages), decrement account unread counts,
        // and clear the reading pane if the open message was one of the removed ones. Messages in the
        // visible list are always present in _rawMessages, so they are safe to count for removal.
        var vanishedKeys = new HashSet<(string, Guid, string)>(
            vanished.Select(m => (m.MessageId, m.AccountId, m.FolderName)));
        _rawMessages.RemoveAll(m => vanishedKeys.Contains((m.MessageId, m.AccountId, m.FolderName)));

        LandBeforeBackgroundRemoval(vanished, closeOpenMessage: true);
        foreach (var m in vanished)
            Messages.Remove(m);
        CloseTabsAfterBackgroundRemoval(vanished);

        UpdateAccountCountsAfterRemoval(vanished);
    }

    // ── Account / folder selection ───────────────────────────────────────────────

    /// <summary>
    /// Connects every configured account in sequence, populates the cache, then
    /// rebuilds the unified folder list.  Called from StartBackgroundSyncAsync.
    /// </summary>
    public async Task ConnectAllAccountsAsync()
    {
        if (Accounts.Count == 0) return;

        StatusText = Accounts.Count == 1
            ? StringsHelper.Format(Strings.MainVm_ConnectingTo, Accounts[0].DisplayName)
            : StringsHelper.Format(Strings.MainVm_ConnectingToAccounts, Accounts.Count);
        SetConnectionPhase(ConnectionPhase.Connecting);
        IsBusy = true;

        // Group by incoming host: accounts sharing a server connect sequentially to stay under the
        // per-IP connection limit shared hosting enforces (same rationale as SyncService); accounts
        // on different hosts still connect in parallel.
        //
        // IncomingHost, not ImapHost — a POP3 account's IMAP host is empty, so grouping on it put
        // every POP3 account in one bucket regardless of its real server, and failed to serialize a
        // POP3 account against an IMAP account on the same host. Serializing matters more for POP3
        // than for IMAP: RFC 1939 gives a session an exclusive lock on the maildrop.
        // Each id joins the in-flight set for its connect (#1137), so Send and Receive pressed during
        // startup does not open a second login to the same POP3 maildrop, and each result is applied
        // and its claim released as that connect finishes.
        // #31: a Graph-parent shared mailbox connects in PR 2 — it borrows the parent's token
        // (OAuthService resolver) and reads /users/{SharedAddress}. An IMAP-parent shared mailbox
        // stays deferred to PR 3 (XOAUTH2 user=), so it is still skipped here.
        await Task.WhenAll(
            Accounts.Where(a => !a.IsShared || a.BackendKind == BackendKind.MicrosoftGraph).ToList()
                .GroupBy(a => a.IncomingHost, StringComparer.OrdinalIgnoreCase)
                .Select(async hostGroup =>
                {
                    // One account's failure never stops the accounts after it: the shared body logs
                    // and swallows, and WithConnectClaimAsync releases each claim whatever happens.
                    foreach (var account in hostGroup)
                        await WithConnectClaimAsync(account.Id,
                            claim => ConnectAndApplyClaimedAsync(claim, maxAttempts: 3, "initial-connect", rebuildTree: false));
                }));

        IsBusy = false;
        // Rebuilt whatever the merge says, once per launch: the tree drawn from the list restored at
        // launch (#516) predates the connect, and other parts of the tree (calendars, favorites) are
        // settled by now too. The merge keeps the models the restored tree holds, so this rebuild
        // cannot cut the cache off from it.
        RebuildFolderListFromCache();
        // Count connections, not cache entries: since #516 _cachedFolders is pre-filled from the
        // local store at launch, so its size would report accounts that never connected.
        // Known offline: keep the cached-count text InitialLoadAsync set; "No accounts could be
        // connected" would only restate what the status label already says (#637).
        if (_connectedAccountIds.Count > 0)
            StatusText = StringsHelper.Format(Strings.MainVm_AccountsConnected, _connectedAccountIds.Count, Accounts.Count);
        else if (!IsKnownOffline)
            StatusText = Strings.MainVm_NoAccountsConnected;
        SetConnectionPhase(ConnectionPhase.Idle);
    }

    /// <summary>
    /// Decrements TotalUnread on the relevant accounts for each unread message
    /// in <paramref name="removed"/>. Covers all folders.
    /// Must be called on the UI thread.
    /// </summary>
    private void UpdateAccountCountsAfterRemoval(IEnumerable<MailMessageSummary> removed)
    {
        var decrements = new Dictionary<Guid, int>();
        foreach (var msg in removed)
        {
            if (msg.IsRead) continue;
            decrements[msg.AccountId] = decrements.GetValueOrDefault(msg.AccountId) + 1;
        }

        foreach (var (id, unread) in decrements)
        {
            var account = Accounts.FirstOrDefault(a => a.Id == id);
            if (account != null)
                account.TotalUnread = Math.Max(0, account.TotalUnread - unread);
        }
    }

    /// <summary>
    /// Increments TotalUnread on the relevant accounts for each unread message
    /// in <paramref name="inserted"/>. Covers all folders.
    /// Must be called on the UI thread.
    /// </summary>
    private void UpdateAccountCountsAfterInsert(IEnumerable<MailMessageSummary> inserted)
    {
        var increments = new Dictionary<Guid, int>();
        foreach (var msg in inserted)
        {
            if (msg.IsRead) continue;
            increments[msg.AccountId] = increments.GetValueOrDefault(msg.AccountId) + 1;
        }

        foreach (var (id, unread) in increments)
        {
            var account = Accounts.FirstOrDefault(a => a.Id == id);
            // A disconnected row shows no count, and keeps 0 until it connects (MarkAccountConnected).
            if (account is { IsConnected: true })
                account.TotalUnread += unread;
        }
    }

    // maxAttempts: startup and the automatic reconnects retry with backoff (up to three attempts),
    // which suits a server still coming up. A reconnect the user asked for (#615) makes one attempt
    // and reports straight away rather than leaving them waiting minutes on "Reconnecting…".
    private async Task<(Guid Id, List<MailFolderModel>? Folders)> ConnectOneAccountAsync(AccountModel account, int maxAttempts = 3)
    {
        // Only this attempt's own error may decide whether it was a refused sign-in.
        _lastConnectError.TryRemove(account.Id, out _);
        string? password = null;
        if (account.AuthType == Models.AuthType.Password)
        {
            password = _credentials.GetPassword(account.Id);
            if (string.IsNullOrEmpty(password))
            {
                // Nothing was tried, so this says nothing about the network (#637).
                _lastConnectFailure[account.Id] = ConnectFailureKind.NotAttempted;
                return (account.Id, null);
            }
        }
        var isOAuth = account.AuthType is Models.AuthType.OAuth2Microsoft or Models.AuthType.OAuth2Google;

        // No network at all: three timed attempts would only turn "Offline" into three minutes of
        // "Connecting…" (#637). The reconnect runs when Windows reports the network back. A
        // loopback server (a local bridge or proxy) needs no network, so it is always tried.
        var loopback = IsLoopbackHost(account.IncomingHost);
        if (!loopback && _connectivity is { IsNetworkAvailable: false })
        {
            LogService.Log($"ConnectAll/{account.AccountLabel}: no network — not attempting.");
            _lastConnectFailure[account.Id] = ConnectFailureKind.Transport;
            return (account.Id, null);
        }

        // Startup retry: up to 3 attempts with backoff (30s, 45s, 60s timeouts).
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (attempt > 1 && !loopback && _connectivity is { IsNetworkAvailable: false })
            {
                LogService.Log($"ConnectAll/{account.AccountLabel}: network went away — giving up until it returns.");
                _lastConnectFailure[account.Id] = ConnectFailureKind.Transport;
                return (account.Id, null);
            }
            try
            {
                // Timeouts increase per attempt: 30s, 45s, 60s
                int connectTimeout = attempt switch { 1 => 30, 2 => 45, _ => 60 };
                using var connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(connectTimeout));

                // Background connect must never open an interactive sign-in window: under this short
                // per-attempt timeout it would be torn down while the user is mid-sign-in (#206). For
                // OAuth accounts, obtain a token SILENTLY *first* — only reach ConnectAsync (whose own
                // GetAccessTokenAsync would otherwise fall back to interactive) once a silent token is
                // in hand, so the connect can never need a prompt. Doing this inside the loop means a
                // transient silent-check failure retries with backoff like any other, while a genuine
                // "interactive required" short-circuits immediately (caught below). If no silent token
                // is available the account is left disconnected; the user starts an (unbounded)
                // sign-in explicitly by activating it.
                if (isOAuth)
                    await _oauthService.EnsureSilentTokenAsync(account, connectCts.Token);

                await _imap.ConnectAsync(account, password, connectCts.Token);
                using var folderCts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                var folderList = await _imap.GetFoldersAsync(account.Id, folderCts.Token);
                return (account.Id, folderList);
            }
            catch (InteractiveSignInRequiredException)
            {
                // No usable cached token: the account needs an interactive sign-in, which must not run
                // here. Leave it disconnected (not retried — the state won't change on its own); the
                // user starts sign-in by activating the account.
                LogService.Log($"ConnectAll/{account.AccountLabel}: interactive sign-in required — leaving disconnected until the user signs in.");
                _lastConnectFailure[account.Id] = ConnectFailureKind.NotAttempted;
                return (account.Id, null);
            }
            catch (MaildropBusyException ex)
            {
                // QuickMail's own POP3 session held the maildrop for the whole connect timeout (#1137).
                // The server was never asked: not unreachable, not refused. The next check tries again.
                LogService.Log($"ConnectAll/{account.AccountLabel}: {ex.Message}");
                _lastConnectFailure[account.Id] = ConnectFailureKind.MaildropBusy;
                return (account.Id, null);
            }
            catch (OperationCanceledException) when (attempt < maxAttempts)
            {
                // Per-attempt timeout — retry with jittered backoff
                var delaySeconds = JitteredBackoffSeconds(attempt == 1 ? 15 : 30);
                LogService.Log($"ConnectAll/{account.AccountLabel}: attempt {attempt} timed out — retrying in {delaySeconds:F0}s");
                try { await Task.Delay(TimeSpan.FromSeconds(delaySeconds), CancellationToken.None); }
                catch { /* best effort */ }
                continue;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                // Transient error — retry with jittered backoff
                var delaySeconds = JitteredBackoffSeconds(attempt == 1 ? 15 : 30);
                LogService.Log($"ConnectAll/{account.AccountLabel}: attempt {attempt} failed ({ex.Message}) — retrying in {delaySeconds:F0}s");
                try { await Task.Delay(TimeSpan.FromSeconds(delaySeconds), CancellationToken.None); }
                catch { /* best effort */ }
                continue;
            }
            catch (OperationCanceledException)
            {
                // Outer CTS cancelled — exit immediately
                LogService.Log($"ConnectAll/{account.AccountLabel}: cancelled by user");
                _lastConnectFailure[account.Id] = ConnectFailureKind.Transport;
                return (account.Id, null);
            }
            catch (Exception ex)
            {
                // Final attempt failed. Remember what kind of failure it was: a server that refused
                // (bad credentials, a rejected login) is reachable, and must not make the app say
                // "Offline" and stop opening folders (#637).
                LogService.Log($"ConnectAll/{account.AccountLabel}: final attempt failed", ex);
                _lastConnectFailure[account.Id] = ClassifyConnectFailure(ex);
                _lastConnectError[account.Id] = ex;
                return (account.Id, null);
            }
        }

        _lastConnectFailure[account.Id] = ConnectFailureKind.Transport;
        return (account.Id, null);
    }

    // ±30% jitter so multiple accounts retrying after a shared outage (e.g. a server that
    // dropped every connection at once) don't reconnect in lockstep and re-trip the limit.
    private static double JitteredBackoffSeconds(int baseSeconds) =>
        baseSeconds * (0.7 + Random.Shared.NextDouble() * 0.6);

    private void RebuildFolderListFromCache()
    {
        var saved = SelectedFolder;
        var items = new List<MailFolderModel>
        {
            AllMailFolder, AllInboxesFolder, AllDraftsFolder, AllSentFolder,
            // All Flagged was missing here (and from the folder picker) while every other
            // aggregate was present. ApplyViewAsync resolves a saved view's VirtualFolderKey
            // against this list, so a view saved over All Flagged fell through to a fabricated
            // folder instead of the live singleton.
            AllArchiveFolder, AllTrashFolder, AllFlaggedFolder, AllWatchedFolder
        };
        if (ShowOutboxFolder) items.Add(OutboxFolder);

        foreach (var account in Accounts)
        {
            if (!_cachedFolders.TryGetValue(account.Id, out var folders)) continue;

            items.Add(new MailFolderModel
            {
                IsHeader    = true,
                DisplayName = account.AccountLabel,
                FullName    = $"\u0000Header:{account.Id}",
                AccountId   = account.Id
            });
            items.AddRange(folders);
        }

        Folders = new ObservableCollection<MailFolderModel>(items);

        if (saved != null && !saved.IsHeader)
        {
            var restored = items.FirstOrDefault(f =>
                f.FullName == saved.FullName && f.AccountId == saved.AccountId);
            if (restored != null && ReferenceEquals(restored, saved)
                && _cachedFolders.TryGetValue(saved.AccountId, out var accountFolders) && accountFolders.Contains(saved))
                RaiseSelectedFolderRefreshed();
            else if (restored != null)
                SelectedFolder = restored;
        }

        BuildFolderTree();

        // Folder names the displayed aggregate rows could not be labelled with may be known now (#451).
        RestampDisplayedFolderLabels();

        // The Outbox count is a local read, so it is right from the first tree the user sees (#637).
        RefreshOutboxCountAsync().LogFaults("Outbox count");
    }

    /// <summary>
    /// What assigning <see cref="SelectedFolder"/> raises, for the open folder when a rebuild keeps its
    /// model. <see cref="SetCachedFolders"/> merges a listing into the cached models, so the open
    /// folder's object survives a rename or a change of kind under the same id (Microsoft 365, POP3,
    /// Rename Folder), and assigning it again raises nothing: the window title and the "Current
    /// folder" heading kept the old name. Before the merge every rebuild handed SelectedFolder a new
    /// object and the setter raised all of this, so raising it here changes nothing for the View: it
    /// sees the same folder (MainWindow compares folders by account and name), as it always did.
    /// </summary>
    private void RaiseSelectedFolderRefreshed()
    {
        OnPropertyChanged(nameof(SelectedFolder));
        // [NotifyPropertyChangedFor] runs only from the generated setter.
        OnPropertyChanged(nameof(HasSelectedFolder));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(IsCalendarView));
        OnPropertyChanged(nameof(IsContactMailView));
        OnPropertyChanged(nameof(IsSearchResultsView));
        OnPropertyChanged(nameof(SearchResultsQuery));
        // The View Mode menu and the rules summary depend on the folder's kind and account.
        OnSelectedFolderChanged(SelectedFolder);
    }

    private void BuildFolderTree()
    {
        // Capture the expansion state of every current node so the rebuild (which creates fresh
        // node objects) doesn't undo what the user did. Both directions are remembered, not just
        // the expanded ones: an account header is built expanded, so remembering only expansions
        // silently re-opened every account the user had collapsed on the next folder refresh —
        // which made Collapse All Folders (#590) look like it had not worked.
        var expansion = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (FolderTree != null)
            foreach (var n in FlattenAllNodes(FolderTree))
            {
                // A favorite (#1056) or a saved view's copy of a folder shares the folder's key but has
                // no children, so its state says nothing; it must not overwrite the real folder's.
                var key = NodeKey(n);
                if (n.Children.Count > 0 || !expansion.ContainsKey(key))
                    expansion[key] = n.IsExpanded;
            }

        // Each top-level item is built on its own and then laid out in the user's order (#1058).
        var sections = new Dictionary<string, FolderTreeNode>(StringComparer.Ordinal);

        // "Calendar" — top-level virtual folder that opens the event list.
        // Shown only when a calendar service is wired (skipped in tests / online-only builds).
        if (CalendarVm != null)
        {
            var calNode = new FolderTreeNode
            {
                Folder = CalendarFolder,
                Label  = CalendarFolder.DisplayName,
                IsCalendarNode = true,
                SectionKey = FolderTreeOrder.Calendar,
            };
            calNode.Children.Add(new FolderTreeNode
            {
                Folder = new MailFolderModel { FullName = CalendarSourcePrefix + "all", DisplayName = Strings.MainVm_AllCalendars },
                Label  = Strings.MainVm_AllCalendars,
                IsCalendarNode = true,
            });
            calNode.Children.Add(new FolderTreeNode
            {
                Folder = new MailFolderModel { FullName = CalendarSourcePrefix + "local", DisplayName = Strings.MainVm_LocalCalendar },
                Label  = Strings.MainVm_LocalCalendar,
                IsCalendarNode = true,
            });
            // Only accounts the user opted into calendar sync for (#282) get a source node.
            foreach (var acct in Accounts.Where(a => a.SyncCalendar))
            {
                var acctNode = new FolderTreeNode
                {
                    Folder = new MailFolderModel
                    {
                        FullName    = CalendarSourcePrefix + acct.Id.ToString("D"),
                        DisplayName = acct.AccountLabel,
                    },
                    Label = acct.AccountLabel,
                    IsCalendarNode = true,
                };

                // A grandchild per discovered calendar so the user can view Home vs. Work vs. Family.
                // With 0 or 1 calendars the account node alone suffices (no redundant single child).
                var acctCalendars = _calendarSources.Where(s => s.AccountId == acct.Id).ToList();
                if (acctCalendars.Count > 1)
                    foreach (var cal in acctCalendars)
                        acctNode.Children.Add(new FolderTreeNode
                        {
                            Folder = new MailFolderModel
                            {
                                FullName    = CalendarSourcePrefix + acct.Id.ToString("D") + "|" + Uri.EscapeDataString(cal.CalendarId),
                                DisplayName = cal.CalendarName,
                            },
                            Label = cal.CalendarName,
                            IsCalendarNode = true,
                        });

                calNode.Children.Add(acctNode);
            }
            sections[FolderTreeOrder.Calendar] = calNode;
        }

        // "Favorites" (#1056) — shown only while at least one favorite's folder is loaded.
        if (BuildFavoritesGroup() is { } favorites)
            sections[FolderTreeOrder.Favorites] = favorites;

        // "Views" group — shown only when the user has saved at least one view.
        if (SavedViews.Count > 0)
        {
            var viewsGroup = new FolderTreeNode
            {
                IsHeader   = true,
                Label      = ViewsLabel,
                IsExpanded = true,
                SectionKey = FolderTreeOrder.Views,
            };
            foreach (var view in SavedViews)
            {
                var viewFolder = new MailFolderModel
                {
                    FullName    = $"{ViewPrefix}{view.Id}",
                    DisplayName = view.Name,
                };
                var viewNode = new FolderTreeNode { Folder = viewFolder, Label = view.Name };

                if (view.Folders.Count > 1)
                {
                    // Multi-folder: add "All" child, then each constituent folder.
                    var allFolder = new MailFolderModel
                    {
                        FullName    = $"{ViewAllPrefix}{view.Id}",
                        DisplayName = StringsHelper.Format(Strings.MainVm_ViewAll, view.Name),
                    };
                    viewNode.Children.Add(new FolderTreeNode
                    {
                        Folder = allFolder,
                        Label  = allFolder.DisplayName,
                    });
                    foreach (var vf in view.Folders)
                    {
                        var real = Folders.FirstOrDefault(f =>
                            !f.IsHeader &&
                            f.AccountId == vf.AccountId &&
                            string.Equals(f.FullName, vf.FolderFullName, StringComparison.OrdinalIgnoreCase));
                        if (real != null)
                            viewNode.Children.Add(new FolderTreeNode { Folder = real, Label = real.ShownName });
                    }
                }
                viewsGroup.Children.Add(viewNode);
            }
            sections[FolderTreeOrder.Views] = viewsGroup;
        }

        // "All Mail" is a top-level group header with 7 virtual sub-folder children.
        var allMailGroup = new FolderTreeNode
        {
            IsHeader   = true,
            Label      = AllMailLabel,
            IsExpanded = true,
            SectionKey = FolderTreeOrder.AllMail,
        };
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllMailFolder,    Label = AllMailFolder.DisplayName });
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllInboxesFolder, Label = AllInboxesFolder.DisplayName });
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllDraftsFolder,  Label = AllDraftsFolder.DisplayName });
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllSentFolder,    Label = AllSentFolder.DisplayName });
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllArchiveFolder, Label = AllArchiveFolder.DisplayName });
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllTrashFolder,   Label = AllTrashFolder.DisplayName });
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllFlaggedFolder, Label = AllFlaggedFolder.DisplayName });
        allMailGroup.Children.Add(new FolderTreeNode { Folder = AllWatchedFolder, Label = AllWatchedFolder.DisplayName });
        if (ShowOutboxFolder)
            allMailGroup.Children.Add(new FolderTreeNode { Folder = OutboxFolder, Label = OutboxFolder.DisplayName });
        sections[FolderTreeOrder.AllMail] = allMailGroup;

        var accountRootsInOrder = new List<FolderTreeNode>();
        foreach (var account in Accounts)
        {
            if (_cachedFolders.TryGetValue(account.Id, out var folders) && folders.Count > 0)
            {
                var accountRoots = FolderTreeBuilder.Build(folders, account, account.HiddenFolders);

                // Inject a per-account "All Mail" virtual folder as the first child
                // of the account header node so users can see all mail for that account.
                if (accountRoots.Count > 0)
                {
                    var accountMailFolder = CreateAccountMailVirtualFolder(account);
                    accountRoots[0].Children.Insert(0, new FolderTreeNode
                    {
                        Folder = accountMailFolder,
                        Label  = accountMailFolder.DisplayName,
                    });
                }

                // Build wraps everything under the one account node it returns.
                accountRootsInOrder.Add(accountRoots[0]);
            }
            else
            {
                // Placeholder node for accounts that have not yet loaded folders. A shared mailbox (#31)
                // stays here through PR 1 (no backend access yet) — a navigable top-level node with no
                // children — so it must carry the account id + shared flag for the node key and name.
                accountRootsInOrder.Add(new FolderTreeNode
                {
                    IsHeader = true,
                    Label    = account.AccountLabel,
                    Folder   = null,
                    AccountId       = account.Id,
                    IsSharedAccount = account.IsShared,
                });
            }
        }

        // Lay the top level out in the user's order (#1058): each section where its key is, and the
        // accounts, in accounts.json order, where the account placeholders are. A section that is not
        // showing keeps its place for when it comes back.
        var roots = new List<FolderTreeNode>();
        var nextAccount = 0;
        foreach (var token in CurrentFolderTreeOrder())
        {
            if (token == FolderTreeOrder.Account)
            {
                if (nextAccount < accountRootsInOrder.Count) roots.Add(accountRootsInOrder[nextAccount++]);
            }
            else if (sections.TryGetValue(token, out var section))
                roots.Add(section);
        }

        // Restore the state captured above. A node the tree has not seen before keeps the default
        // it was built with (header groups expanded, folders collapsed).
        foreach (var n in FlattenAllNodes(roots))
            if (expansion.TryGetValue(NodeKey(n), out var wasExpanded))
                n.IsExpanded = wasExpanded;

        // Merge into the live tree rather than replacing it (#719). Swapping in a new collection
        // threw away every TreeViewItem, including the one holding keyboard focus, so a folder
        // refresh during a background sync — an account connecting, a calendar pull — dropped focus
        // out of the item the user was arrowing through and the tree landed it somewhere else. Only
        // the first build, into an empty tree, assigns: it has nothing to keep, and its change
        // notification is what lets the window select the open folder at startup. After that
        // FolderTree never raises again, so anything that has to follow a refresh listens for
        // SelectedFolder, which RebuildFolderListFromCache raises on every one: by assigning a different
        // object, or, when the merge kept the open folder's model, by RaiseSelectedFolderRefreshed.
        if (FolderTree == null || FolderTree.Count == 0)
            FolderTree = new ObservableCollection<FolderTreeNode>(roots);
        else
            MergeFolderNodes(FolderTree, roots);
        // New node objects start unmarked; restore the default calendar's marker on the rebuild.
        MarkDefaultCalendarNodes();
    }

    /// <summary>
    /// Makes <paramref name="live"/> match <paramref name="fresh"/> while keeping every live node
    /// that has a counterpart in it, so the tree's containers for those nodes — and keyboard focus
    /// on one of them — survive (#719). A kept node takes on its counterpart's refreshed folder and
    /// label and has its children merged the same way; a node with no counterpart is inserted, and
    /// a live node with none is removed. Expansion is left alone on kept nodes: the fresh ones were
    /// built carrying the live state anyway, and the live node is the one the user may have changed.
    /// </summary>
    internal static void MergeFolderNodes(ObservableCollection<FolderTreeNode> live, IReadOnlyList<FolderTreeNode> fresh)
    {
        // Keys computed once per sibling list: this runs on the UI thread on every folder refresh,
        // and an account can hold hundreds of sibling folders.
        var freshKeys = fresh.Select(MergeKey).ToList();
        var liveKeys  = live.Select(MergeKey).ToList();

        // Removals first, so a folder that went away is a Remove and not a Move of every sibling
        // after it: a moved item's container is regenerated, which is the very focus loss this
        // merge exists to avoid.
        var wanted = new HashSet<string>(freshKeys, StringComparer.Ordinal);
        for (var j = live.Count - 1; j >= 0; j--)
            if (!wanted.Contains(liveKeys[j]))
            {
                live.RemoveAt(j);
                liveKeys.RemoveAt(j);
            }

        for (var i = 0; i < fresh.Count; i++)
        {
            var want = fresh[i];

            // Searched from i on: everything before i is already settled, and a sibling list
            // can in principle hold two nodes with one key (two same-named path segments).
            var at = liveKeys.IndexOf(freshKeys[i], i);

            if (at < 0)
            {
                live.Insert(i, want);
                liveKeys.Insert(i, freshKeys[i]);
                continue;
            }

            if (at != i)
            {
                live.Move(at, i);
                liveKeys.RemoveAt(at);
                liveKeys.Insert(i, freshKeys[i]);
            }
            var kept = live[i];
            kept.UpdateFrom(want);
            MergeFolderNodes(kept.Children, want.Children);
        }

        // Only a second node with a key already matched can be left over.
        while (live.Count > fresh.Count)
            live.RemoveAt(live.Count - 1);
    }

    // Same place in the tree, and the same kind of node: the XAML styles headers and calendar nodes
    // differently, and those flags cannot change on a kept node, so a change there means a new node.
    private static string MergeKey(FolderTreeNode n) =>
        $"{(n.IsHeader ? 'h' : '-')}{(n.IsCalendarNode ? 'c' : '-')}|{n.AccountId}|{NodeKey(n)}";

    internal static string NodeKey(FolderTreeNode n) =>
        n.Folder != null ? $"F:{n.Folder.AccountId}:{n.Folder.FullName}"
        : n.AccountId is { } id ? $"H:{id}:{n.Label}"   // #31: disambiguate same-named account/shared headers
        : $"H:{n.Label}";

    private static IEnumerable<FolderTreeNode> FlattenAllNodes(IEnumerable<FolderTreeNode> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var c in FlattenAllNodes(n.Children))
                yield return c;
        }
    }

    // ── View-mode grouping ────────────────────────────────────────────────────────

    partial void OnActiveFilterChanged(MessageFilter value)
    {
        OnPropertyChanged(nameof(IsFilterAll));
        OnPropertyChanged(nameof(IsFilterUnread));
        OnPropertyChanged(nameof(IsFilterRead));
        OnPropertyChanged(nameof(IsFilterWithAttachments));
        OnPropertyChanged(nameof(IsFilterReplied));
        OnPropertyChanged(nameof(IsFilterForwarded));
        OnPropertyChanged(nameof(IsFilterToMe));
        OnPropertyChanged(nameof(IsFilterActive));
        OnPropertyChanged(nameof(IsFilterFlagged));
        OnPropertyChanged(nameof(IsFilterWatched));
        OnPropertyChanged(nameof(IsFilterAllFlagged));
        OnPropertyChanged(nameof(FilterLabel));
        OnPropertyChanged(nameof(WindowTitle));

        // Before the early return below: _suppressFilterRebuild suppresses the *rebuild*, not the
        // record of what the user chose. Putting this after the return would silently drop
        // per-folder writes on every path that batches its changes.
        NoteListStateChanged(ListField.Filter);

        if (_suppressFilterRebuild) return;

        // Always rebuild Messages from _rawMessages; OnMessagesChanged then triggers
        // RebuildActiveGroupView automatically for Conversations/From/To view modes.
        ApplyFiltersAndSearch();
    }

    /// <summary>Day limit has no global-default form, so it records against the folder only.</summary>
    partial void OnActiveDayLimitChanged(int? value) => NoteListStateChanged(ListField.DayLimit);

    partial void OnActiveSortChanged(MessageSort value)
    {
        OnPropertyChanged(nameof(IsSortDateDesc));
        OnPropertyChanged(nameof(IsSortDateAsc));
        OnPropertyChanged(nameof(IsSortAlphaAsc));
        OnPropertyChanged(nameof(IsSortAlphaDesc));
        OnPropertyChanged(nameof(IsSortCountDesc));
        OnPropertyChanged(nameof(IsSortCountAsc));
        OnPropertyChanged(nameof(IsSortFlaggedFirst));
        OnPropertyChanged(nameof(SortLabel));

        // Sort only — never ViewMode. See NoteListStateChanged.
        if (!_applyingListState) PersistGlobalSort(value);
        NoteListStateChanged(ListField.Sort);

        // Honour _suppressFilterRebuild like OnActiveFilterChanged does. SelectFolderAsync now
        // sets the sort while navigating, and rebuilding here would sort and re-announce the
        // PREVIOUS folder's messages under the new folder's name — exactly what the flag exists
        // to prevent. The fetch that follows rebuilds with the right data.
        if (_suppressFilterRebuild) return;

        if (ViewMode == ViewMode.Messages)
            ApplyFiltersAndSearch();
        else
            RebuildActiveGroupView();
    }

    partial void OnViewModeChanged(ViewMode value)
    {
        OnPropertyChanged(nameof(IsMessagesView));
        OnPropertyChanged(nameof(IsConversationsView));
        OnPropertyChanged(nameof(IsFromView));
        OnPropertyChanged(nameof(IsToView));
        OnPropertyChanged(nameof(ViewModeLabel));
        OnPropertyChanged(nameof(IsCountSortAvailable));
        RefreshViewModeOptionChecks();

        // The stale collections are always cleared; only the rebuilds are suppressed. Leaving
        // the previous folder's groups in place while navigating is what would be read out.
        var oldConversations = Conversations;
        var oldSenderGroups = SenderGroups;
        var oldToGroups = ToGroups;
        Conversations = value == ViewMode.Conversations ? Conversations : [];
        SenderGroups  = value == ViewMode.From          ? SenderGroups  : [];
        ToGroups      = value == ViewMode.To            ? ToGroups      : [];
        if (!ReferenceEquals(oldConversations, Conversations)) foreach (var g in oldConversations) g.ReleaseMessages();
        if (!ReferenceEquals(oldSenderGroups, SenderGroups)) foreach (var g in oldSenderGroups) g.ReleaseMessages();
        if (!ReferenceEquals(oldToGroups, ToGroups)) foreach (var g in oldToGroups) g.ReleaseMessages();

        if (!_suppressFilterRebuild)
        {
            if (value == ViewMode.Conversations) ScheduleConversationRebuild();
            if (value == ViewMode.From)          ScheduleSenderGroupRebuild();
            if (value == ViewMode.To)            ScheduleToGroupRebuild();
        }

        // ViewMode only — never Sort. See NoteListStateChanged.
        if (!_applyingListState) PersistGlobalViewMode(value);
        NoteListStateChanged(ListField.Mode);

        // Not while navigating: SelectFolderAsync is about to start its own fetch, and this one
        // would race it. Reachable now that a folder can be remembered in To mode.
        if (!_suppressFilterRebuild &&
            value == ViewMode.To && SelectedFolder?.FullName == AllMailFolder.FullName && Messages.Any(m => string.IsNullOrWhiteSpace(m.To)))
            _ = RefreshAsync();
    }

    /// <summary>Called by MVVM Toolkit whenever the Messages property is replaced.</summary>
    partial void OnMessagesChanged(BatchObservableCollection<MailMessageSummary> value)
    {
        RebuildActiveGroupView();
    }

    /// <summary>
    /// Triggers a rebuild of whichever grouped view is currently active (Conversations,
    /// From, or To). Does nothing in flat Messages mode.  All sites that mutate the
    /// underlying Messages collection should call this rather than open-coding the
    /// three-branch switch — that pattern had grown to a dozen copies and at least one
    /// had drifted (missing the To branch, so moving messages didn't refresh the To view).
    /// </summary>
    private void RebuildActiveGroupView()
    {
        switch (ViewMode)
        {
            case ViewMode.Conversations: ScheduleConversationRebuild(); break;
            case ViewMode.From:          ScheduleSenderGroupRebuild();  break;
            case ViewMode.To:            ScheduleToGroupRebuild();      break;
        }
    }

    /// <summary>
    /// Rebuilds Conversations on a background thread to avoid blocking the UI.
    /// Uses a version stamp so that rapid successive calls only apply the latest result.
    /// Must be called from the UI thread (takes a snapshot before handing off).
    /// </summary>
    private void ScheduleConversationRebuild()
    {
        var version  = Interlocked.Increment(ref _conversationRebuildVersion);
        var snapshot = Messages.ToList();
        var sort     = ActiveSort;
        Task.Run(() =>
        {
            var built = ConversationBuilder.Build(snapshot);
            IEnumerable<ConversationGroup> ordered = sort switch
            {
                MessageSort.DateAscending   => built.OrderBy(g => g.Messages.Count > 0 ? g.Messages[0].Date : DateTimeOffset.MinValue),
                MessageSort.AlphaAscending  => built.OrderBy(g => g.NormalizedSubject, StringComparer.OrdinalIgnoreCase),
                MessageSort.AlphaDescending => built.OrderByDescending(g => g.NormalizedSubject, StringComparer.OrdinalIgnoreCase),
                MessageSort.CountDescending => built.OrderByDescending(g => g.Count),
                MessageSort.CountAscending  => built.OrderBy(g => g.Count),
                MessageSort.FlaggedFirst    => built.OrderBy(g => g.HasFlagged ? 0 : 1).ThenByDescending(g => g.Messages.Count > 0 ? g.Messages[0].Date : DateTimeOffset.MinValue),
                _                           => built.OrderByDescending(g => g.Messages.Count > 0 ? g.Messages[0].Date : DateTimeOffset.MinValue),
            };
            var groups = ordered.ToList();
            _ui.Post(() =>
            {
                if (version != _conversationRebuildVersion
                    || ListMerge.SameGroups(Conversations, groups, g => g.NormalizedSubject, g => g.Messages))
                {
                    foreach (var g in groups) g.ReleaseMessages();
                }
                else
                {
                    var expanded = Conversations
                        .Where(g => g.IsExpanded).Select(g => g.NormalizedSubject)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var g in groups)
                        if (expanded.Contains(g.NormalizedSubject))
                            g.IsExpanded = true;
                    var replaced = Conversations;
                    Conversations = new ObservableCollection<ConversationGroup>(groups);
                    foreach (var g in replaced) g.ReleaseMessages();
                }
            });
        }).LogFaults("conversation rebuild");
    }

    private void ScheduleSenderGroupRebuild()
    {
        var version  = Interlocked.Increment(ref _senderGroupRebuildVersion);
        var snapshot = Messages.ToList();
        var sort     = ActiveSort;
        Task.Run(() =>
        {
            var built = SenderGroupBuilder.Build(snapshot);
            IEnumerable<SenderGroup> ordered = sort switch
            {
                MessageSort.DateAscending   => built.OrderBy(g => g.Messages.Count > 0 ? g.Messages[0].Date : DateTimeOffset.MinValue),
                MessageSort.AlphaDescending => built.OrderByDescending(g => g.SenderKey, StringComparer.OrdinalIgnoreCase),
                MessageSort.CountDescending => built.OrderByDescending(g => g.Count),
                MessageSort.CountAscending  => built.OrderBy(g => g.Count),
                MessageSort.FlaggedFirst    => built.OrderBy(g => g.HasFlagged ? 0 : 1).ThenBy(g => g.SenderKey, StringComparer.OrdinalIgnoreCase),
                _                           => built.OrderBy(g => g.SenderKey, StringComparer.OrdinalIgnoreCase),
            };
            var groups = ordered.ToList();
            _ui.Post(() =>
            {
                if (version != _senderGroupRebuildVersion
                    || ListMerge.SameGroups(SenderGroups, groups, g => g.SenderKey, g => g.Messages))
                {
                    foreach (var g in groups) g.ReleaseMessages();
                }
                else
                {
                    var expanded = SenderGroups
                        .Where(g => g.IsExpanded).Select(g => g.SenderKey)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var g in groups)
                        if (expanded.Contains(g.SenderKey))
                            g.IsExpanded = true;
                    var replaced = SenderGroups;
                    SenderGroups = new ObservableCollection<SenderGroup>(groups);
                    foreach (var g in replaced) g.ReleaseMessages();
                }
            });
        }).LogFaults("sender group rebuild");
    }

    private void ScheduleToGroupRebuild()
    {
        var version  = Interlocked.Increment(ref _toGroupRebuildVersion);
        var snapshot = Messages.ToList();
        var sort     = ActiveSort;
        Task.Run(() =>
        {
            var built = SenderGroupBuilder.BuildByTo(snapshot);
            IEnumerable<SenderGroup> ordered = sort switch
            {
                MessageSort.DateAscending   => built.OrderBy(g => g.Messages.Count > 0 ? g.Messages[0].Date : DateTimeOffset.MinValue),
                MessageSort.AlphaDescending => built.OrderByDescending(g => g.SenderKey, StringComparer.OrdinalIgnoreCase),
                MessageSort.CountDescending => built.OrderByDescending(g => g.Count),
                MessageSort.CountAscending  => built.OrderBy(g => g.Count),
                MessageSort.FlaggedFirst    => built.OrderBy(g => g.HasFlagged ? 0 : 1).ThenBy(g => g.SenderKey, StringComparer.OrdinalIgnoreCase),
                _                           => built.OrderBy(g => g.SenderKey, StringComparer.OrdinalIgnoreCase),
            };
            var groups = ordered.ToList();
            _ui.Post(() =>
            {
                if (version != _toGroupRebuildVersion
                    || ListMerge.SameGroups(ToGroups, groups, g => g.SenderKey, g => g.Messages))
                {
                    foreach (var g in groups) g.ReleaseMessages();
                }
                else
                {
                    var expanded = ToGroups
                        .Where(g => g.IsExpanded).Select(g => g.SenderKey)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var g in groups)
                        if (expanded.Contains(g.SenderKey))
                            g.IsExpanded = true;
                    var replaced = ToGroups;
                    ToGroups = new ObservableCollection<SenderGroup>(groups);
                    foreach (var g in replaced) g.ReleaseMessages();
                }
            });
        }).LogFaults("to-recipient group rebuild");
    }

    [RelayCommand]
    private async Task SelectAccountAsync(AccountModel? account)
    {
        if (account == null) return;
        SelectedAccount = account;
        // One connect per account at a time, across every path (#1137). The claim is released in the
        // finally whatever happens; if the account's settings changed meanwhile, that release connects
        // it again with the new ones, whether this connect succeeded or failed.
        var claim = TryClaimConnect(account.Id);
        if (claim == null)
        {
            if (ConnectInFlight(account.Id))
                SetStatusEvenIfUnchanged(StringsHelper.Format(Strings.MainVm_AlreadyConnecting, account.AccountLabel), AnnouncementCategory.Status);
            return;
        }
        account = claim.Account;   // the account as the list holds it now
        StatusText = StringsHelper.Format(Strings.MainVm_ConnectingTo, account.AccountLabel);
        IsBusy = true;
        try
        {
            // Only Password accounts need a stored secret. OAuth/Graph accounts authenticate via
            // the token cache (no password by design), so don't gate them on GetPassword — doing so
            // reported "No password stored" and never attempted the OAuth reconnect.
            var password = account.AuthType == AuthType.Password ? _credentials.GetPassword(account.Id) : null;
            if (account.AuthType == AuthType.Password && string.IsNullOrEmpty(password))
            {
                StatusText = StringsHelper.Format(Strings.MainVm_NoPasswordStored, account.AccountLabel);
                return;
            }
            _connectCts?.Cancel();
            ReplaceCts(ref _connectCts, out var ct);
            await _imap.ConnectAsync(account, password, ct);
            var folderList = await _imap.GetFoldersAsync(account.Id, ct);
            // Removed while connecting: neither show nor cache it.
            if (!Accounts.Any(a => a.Id == account.Id)) return;
            // Its settings changed while connecting: this connect used the old ones.
            if (!ClaimIsCurrent(claim))
            {
                StatusText = StringsHelper.Format(Strings.MainVm_SettingsChangedWhileConnecting, account.AccountLabel);
                return;
            }
            var treeChanged = SetCachedFolders(account.Id, folderList);
            // ConnectAsync opened a real session (a POP3 one too), so this is a connect's result.
            ApplyConnectResult(account.Id, folderList, "select-account");
            if (treeChanged) RebuildFolderListFromCache();
            // Start this account's new-mail watcher and refresh the status labels — a manual
            // sign-in/activation previously connected the account but never began polling it.
            WireUpWatchers();
            StatusText = StringsHelper.Format(Strings.MainVm_ConnectedTo, account.AccountLabel);
        }
        catch (OperationCanceledException)
        {
            StatusText = Strings.MainVm_ConnectionCancelled;
        }
        catch (Exception ex)
        {
            SetStatusAndAnnounce(StringsHelper.Format(Strings.MainVm_ConnectionFailed, ex.Message), AnnouncementCategory.Status);
            LogService.Log("SelectAccount", ex);
        }
        finally
        {
            IsBusy = false;
            ReleaseConnectClaim(claim);
        }
    }

    [RelayCommand]
    private async Task SelectFolderAsync(MailFolderModel? folder)
    {
        if (folder == null || folder.IsHeader) return;

        // Going to a folder, even the one already open, starts at its top. Only a reload keeps a place.
        _messagesShownFor = null;

        // Intercept view sentinels BEFORE resetting filter/search — views set their own state.
        if (TryGetViewIdFromSentinel(folder.FullName, out var viewId))
        {
            await ApplyViewByIdAsync(viewId, allFolders: false);
            return;
        }
        if (TryGetViewAllIdFromSentinel(folder.FullName, out var viewAllId))
        {
            await ApplyViewByIdAsync(viewAllId, allFolders: true);
            return;
        }

        // Intercept the calendar virtual folder — it shows the event list, not messages.
        if (IsCalendarFolderName(folder.FullName))
        {
            await SelectCalendarAsync(folder);
            return;
        }

        _suppressFilterRebuild = true;
        SearchText          = string.Empty;
        IsSearchActive      = false;
        ActiveView          = null;
        SelectedFolder      = folder;
        MessageDetail       = null;
        IsMessageOpen       = false;
        // ActiveView and SelectedFolder are set first: the resolver reads both.
        ApplyListState(ResolveListState(folder));
        _suppressFilterRebuild = false;

        if (IsVirtualFolder(folder))
            await FetchVirtualAsync(folder);
        else
        {
            if (folder.AccountId != Guid.Empty)
                SelectedAccount = Accounts.FirstOrDefault(a => a.Id == folder.AccountId) ?? SelectedAccount;
            await FetchFolderAsync();
        }
    }

    /// <summary>
    /// Activates the calendar view: clears message-list state, loads calendar events,
    /// and requests focus to the event list. Called when the user selects the
    /// Calendar virtual folder from the folder tree.
    /// </summary>
    private async Task SelectCalendarAsync(MailFolderModel? folder = null)
    {
        if (CalendarVm == null) return;
        CalendarVm.SourceFilter = folder == null ? null : CalendarFilterFor(folder.FullName);

        _suppressFilterRebuild = true;
        SearchText          = string.Empty;
        IsSearchActive      = false;
        ActiveView          = null;
        SelectedFolder      = folder ?? CalendarFolder;
        MessageDetail       = null;
        IsMessageOpen       = false;
        // The calendar shows appointments, not mail. Let go of the message that was selected, so no
        // mail command (Delete above all, which shares its key with Delete Appointment) can act on an
        // email the user can no longer see (#1014). Done here rather than left to whatever the message
        // list's two-way SelectedItem binding does when the list empties, which is a View detail.
        SelectedMessage     = null;
        // The calendar replaces the message list, so there is no folder presentation to resolve —
        // reset to the plain default. Returning to a mail folder resolves normally.
        ApplyListState(ListState.Default);
        _suppressFilterRebuild = false;

        // Clear the message list so stale messages are not announced while the
        // calendar list is visible.
        SetMessages([]);

        await CalendarVm.LoadAsync();
        CalendarPaneFocusRequested?.Invoke();

        // LoadAsync reads the local store and nothing else, so an appointment added on the server
        // side — in Gmail, in Outlook, on a phone — was not here until the 15-minute timer came
        // round or the user pressed F5. That is issue #519 exactly: "add an event to your Gmail
        // calendar... it will not be there. Press F5... now it will show up."
        //
        // Deliberately not awaited: the calendar opens on the cache immediately, at the speed it
        // always did, and the pull folds anything new in when it lands. RunGraphCalendarSyncAsync
        // swallows its own failures, so nothing here can surface an error or break the open.
        //
        // Its continuations stay on the UI thread without an explicit _ui.Post hop, unlike the
        // timer pass which needs one: this path is only ever reached through SelectFolderCommand,
        // dispatched from the View, so the WPF SynchronizationContext is already in place when the
        // awaits resume — which matters because the pull calls BuildFolderTree().
        _ = SyncCalendarOnOpenAsync();
    }

    /// <summary>
    /// The server pull that opening the calendar starts. Throttled, because opening the calendar is
    /// something a user does repeatedly; quiet, because the view has just announced itself.
    /// </summary>
    private async Task SyncCalendarOnOpenAsync()
    {
        if (_graphCalendarSync == null || _calendarService == null || OnlineMode) return;
        if (DateTime.UtcNow - _lastCalendarPullUtc < CalendarOpenSyncThrottle) return;

        await RunGraphCalendarSyncAsync(CalendarSyncFollowUp.RefreshAndAnnounceIfChanged);
    }

    [RelayCommand]
    private async Task SetSyncDaysAsync(string daysParam)
    {
        if (!int.TryParse(daysParam, out var days)) return;
        _syncDays = days;

        var cfg = _configService.Load();
        cfg.SyncDays = days;
        _configService.Save(cfg);

        OnPropertyChanged(nameof(IsSyncDays7));
        OnPropertyChanged(nameof(IsSyncDays30));
        OnPropertyChanged(nameof(IsSyncDays180));
        OnPropertyChanged(nameof(IsSyncDays365));
        OnPropertyChanged(nameof(IsSyncDaysAll));
        OnPropertyChanged(nameof(SyncRangeLabel));

        if (IsVirtualFolder(SelectedFolder))
            await FetchVirtualAsync(SelectedFolder!);
        else if (SelectedFolder != null && SelectedFolder.AccountId != Guid.Empty)
            await FetchFolderAsync();
    }

    private async Task FetchFolderAsync()
    {
        if (SelectedFolder == null) return;
        var accountId = SelectedFolder.AccountId;
        if (accountId == Guid.Empty) return;
        var folder = SelectedFolder;
        var loadVersion = Interlocked.Increment(ref _folderLoadVersion);
        IsBusy = true;
        try
        {
            ReplaceCts(ref _folderCts, out var ct);

            // The cache's job is to show something while the server is asked. On a reload the rows are
            // already showing, and the cache can be behind them: mail just fetched may not be written
            // yet, and taking those rows away for a moment would lose the user's place on one of them.
            if (!OnlineMode && (IsKnownOffline || !IsReloadOfShownFolder()))
            {
                var cached = await _localStore.LoadFolderSummariesAsync(accountId, folder.FullName);
                if (!IsCurrentFolderLoad(loadVersion, folder))
                    return;

                await ResolveFlagNamesAsync(cached);
                SetMessages(cached);

                // Known offline: the cache is the answer, and a server refresh would only turn
                // "Loading…" into a raw socket error twenty seconds later (#637). The reconnect path
                // refreshes the folder when something answers again.
                if (IsKnownOffline)
                {
                    StatusText = cached.Count > 0
                        ? CachedCountText(cached.Count)
                        : StringsHelper.Format(Strings.MainVm_OfflineNoCachedIn, folder.ShownName);
                    if (cached.Count > 0 && IsConversationsView)
                        ScheduleConversationRebuild();
                    IsBusy = false;
                    return;
                }

                StatusText = cached.Count > 0
                    ? StringsHelper.Count(cached.Count, Strings.MainVm_CachedCheckingForNewCounted_One, Strings.MainVm_CachedCheckingForNewCounted_Other)
                    : StringsHelper.Format(Strings.MainVm_LoadingName, folder.ShownName);
                if (cached.Count > 0)
                {
                    if (IsConversationsView)
                        ScheduleConversationRebuild();
                    StartPrefetchTopOfFolder();
                }
            }

            _ = RefreshFolderFromServerAsync(accountId, folder, loadVersion, ct);

            // Reconcile-on-open (#366): RefreshFolderFromServerAsync replaces the *displayed* list with
            // server truth, but only upserts the store — it never deletes rows for messages removed
            // elsewhere, so those ghosts persist in the cache and resurface in aggregate views (All
            // Mail) and on the next cache-load. Purge them with a full-id reconcile against the server.
            // Cached mode only (online keeps no store, and its UI is already server-truth). Fire-and-
            // forget on the same load token so navigating away cancels it; idempotent and cheap.
            if (!OnlineMode)
            {
                var account = Accounts.FirstOrDefault(a => a.Id == accountId);
                if (account != null)
                    _syncService.ReconcileFolderAsync(account, folder, ct)
                        .LogFaults("reconcile on folder open");
            }
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
            {
                StatusText = Strings.MainVm_MessageListLoadCancelled;
                IsBusy = false;
            }
        }
        catch (Exception ex)
        {
            if (loadVersion == _folderLoadVersion)
            {
                StatusText = StringsHelper.Format(Strings.MainVm_FailedToLoadMessages, ex.Message);
                IsBusy = false;
            }
            LogService.Log("SelectFolder", ex);
        }
    }

    /// <summary>
    /// How long a folder listing may take before the user is told the server is slow (#637). A bound
    /// on the wait, not a connectivity verdict: a large folder on a thin link can legitimately take
    /// this long, so a timeout here never marks the account unreachable.
    /// </summary>
    private static readonly TimeSpan FolderRefreshTimeout = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Caches messages a view fetched from the server, then has the sync settle client rules for them (#712). Opening a
    /// folder, All Mail, All Inboxes and saved views all fetch from the server and can cache mail before any sync has seen
    /// it; the store holds that mail as waiting for rules, so asking for a pass now means a message a rule moves is in the
    /// list only briefly, not until the next background check. The pass runs rules on arriving mail only, not on older mail
    /// a wider window brought in. Callers never reach this in online mode, which keeps no store.
    /// </summary>
    private void CacheAndSettleRules(List<MailMessageSummary> messages, string writeContext = "local store: upsert summaries")
    {
        if (messages.Count == 0) return;

        // Accounts and _cachedFolders are UI-thread-owned, so resolve the folders here, before leaving the UI thread.
        var targets = new List<(AccountModel Account, MailFolderModel Folder)>();
        foreach (var (accountId, folderName) in messages.Select(m => (m.AccountId, m.FolderName)).Distinct())
        {
            var account = Accounts.FirstOrDefault(a => a.Id == accountId);
            var folder = _cachedFolders.TryGetValue(accountId, out var folders)
                ? folders.FirstOrDefault(f => string.Equals(f.FullName, folderName, StringComparison.Ordinal))
                : null;
            if (account is not null && folder is not null)
                targets.Add((account, folder));
        }

        // Rows from an account whose folders live in the store (POP3, #1113) were just read from it, and anything collected
        // on the way was stored as it arrived. Writing them back changes nothing and, now that such a folder lists every
        // row it holds, would rewrite the whole folder on the UI thread on every open. The rules pass still runs.
        var storeBacked = messages.Select(m => m.AccountId).Distinct().Where(_imap.FoldersLiveInLocalStore).ToHashSet();
        var toWrite = storeBacked.Count == 0 ? messages : messages.Where(m => !storeBacked.Contains(m.AccountId)).ToList();

        // The write starts here, on the caller's thread, as the plain write this replaced did. The store runs it through
        // before returning, so a delete or a mark-read made straight afterwards still lands after it, not under it. Only the
        // rules pass, which reads the store, runs rules and writes back, moves off the UI thread.
        var cached = toWrite.Count > 0 ? _localStore.UpsertSummariesAsync(toWrite) : Task.CompletedTask;
        cached.LogFaults(writeContext);
        Task.Run(() => SettleRulesAfterCachingAsync(cached, targets)).LogFaults("client-side rules: settle mail a view cached");
    }

    internal async Task SettleRulesAfterCachingAsync(Task cached, List<(AccountModel Account, MailFolderModel Folder)> targets)
    {
        try
        {
            await cached;
        }
        catch (Exception)
        {
            // Logged where the write was made. With nothing cached, nothing waits to be settled.
            return;
        }

        foreach (var (account, folder) in targets)
        {
            // One folder's failure mustn't keep the others waiting: its mail stays waiting for the next sync to settle.
            try
            {
                await _syncService.ApplyPendingRulesAsync(account, folder, CancellationToken.None);
            }
            catch (Exception ex)
            {
                LogService.Log($"Client-side rules on mail just cached for {account.AccountLabel}/{folder.DisplayName} did not run; the next sync will try", ex);
            }
        }
    }

    /// <summary>
    /// Fetches what one folder lists — the fetch whose result <em>replaces</em> the rows shown, as
    /// opening a folder, an aggregate view, or All Mail's repair pass does. Within the Sync Range when
    /// one is set, except for an account whose folders live in the local store (POP3, #1113): there it
    /// asks for everything at every range, uncapped, and always through
    /// <see cref="IMailService.GetMessagesSinceDateAsync"/>, because on a POP3 Inbox that call is also
    /// what collects new mail. Incremental fetches that only add rows keep the window; they never hide
    /// anything already shown.
    /// </summary>
    private Task<List<MailMessageSummary>> FetchFolderListAsync(Guid accountId, string folderFullName, CancellationToken ct)
    {
        if (_imap.FoldersLiveInLocalStore(accountId))
            return _imap.GetMessagesSinceDateAsync(
                accountId, folderFullName, DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc), ct);

        return _syncDays > 0
            ? _imap.GetMessagesSinceDateAsync(accountId, folderFullName, DateTime.UtcNow.AddDays(-_syncDays), ct)
            : _imap.GetMessageSummariesAsync(accountId, folderFullName, 50000, ct);
    }

    /// <summary>The status after a folder loads from the server: "1 message loaded.", "12 messages loaded."</summary>
    internal static string LoadedCountText(int n) => n switch
    {
        0 => Strings.MainVm_NoMessages,
        _ => StringsHelper.Count(n, Strings.MainVm_MessagesLoaded_One, Strings.MainVm_MessagesLoaded_Other),
    };

    private async Task RefreshFolderFromServerAsync(
        Guid accountId, MailFolderModel folder, int version, CancellationToken ct)
    {
        // Bounded: a black-holed network otherwise leaves "Loading {folder}…" on screen until
        // MailKit's own two-minute timeout, or forever when the account never connected (#637).
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(FolderRefreshTimeout);
        var token = timeoutCts.Token;
        try
        {
            var list = await FetchFolderListAsync(accountId, folder.FullName, token);
            NoteFetchReachable(accountId, folder.FullName, "folder-loaded");
            if (!IsCurrentFolderLoad(version, folder))
                return;

            SetMessages(list);
            StatusText = LoadedCountText(list.Count);
            if (!OnlineMode)
                CacheAndSettleRules(list);

            if (IsConversationsView)
                ScheduleConversationRebuild();
            StartPrefetchTopOfFolder();
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            if (version == _folderLoadVersion)
                StatusText = Strings.MainVm_MessageListLoadCancelled;
            LogService.Debug($"RefreshFolderFromServer: cancelled ({ex.Message})");
        }
        catch (OperationCanceledException)
        {
            // The bound above fired: slow, not necessarily gone. Say so and leave the verdict to a
            // real transport failure, or the next attempt.
            if (version == _folderLoadVersion)
                StatusText = !OnlineMode && Messages.Count > 0
                    ? StringsHelper.Count(Messages.Count, Strings.MainVm_ShowingCachedSlow_One, Strings.MainVm_ShowingCachedSlow_Other)
                    : StringsHelper.Format(Strings.MainVm_FolderSlow, folder.ShownName);
            LogService.Log($"RefreshFolderFromServer: {folder.DisplayName} did not answer within {FolderRefreshTimeout.TotalSeconds:F0}s");
        }
        catch (Exception ex)
        {
            NoteFetchOutcome(accountId, folder.FullName, ex, "folder-load-failed", ct);
            if (version == _folderLoadVersion)
                StatusText = OfflineOrErrorStatus(ex,
                    () => OnlineMode ? StringsHelper.Format(Strings.MainVm_OfflineCouldNotLoad, folder.ShownName)
                        : Messages.Count > 0 ? CachedCountText(Messages.Count)
                        : StringsHelper.Format(Strings.MainVm_OfflineNoCachedIn, folder.ShownName),
                    () => StringsHelper.Format(Strings.MainVm_FailedToLoadMessages, ex.Message), ct);
            LogService.Log("RefreshFolderFromServer", ex);
        }
        finally
        {
            if (version == _folderLoadVersion)
                IsBusy = false;
        }
    }

    /// <summary>Opens a message, which marks it read.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SelectMessageAsync(MailMessageSummary? summary) =>
        summary == null ? Task.CompletedTask : LoadMessageAsync(summary, tab: null);

    /// <summary>
    /// Shows a tab's message as the tab becomes active. That opens it only when it was asked for since it was
    /// last on show (<see cref="MessageTabViewModel.IsOpening"/>); switching back to a tab does not (#1416).
    /// </summary>
    public Task ShowTabMessageAsync(MessageTabViewModel tab) => LoadMessageAsync(tab.Summary, tab);

    private async Task LoadMessageAsync(MailMessageSummary summary, MessageTabViewModel? tab)
    {
        // An Outbox row has no server message behind it and no reading-pane form; Enter opens it in
        // the compose window (#637).
        if (IsOutboxRow(summary))
        {
            SelectedMessage = summary;
            MessageDetail   = null;
            IsMessageOpen   = false;
            return;
        }
        if (SelectedAccount?.Id != summary.AccountId)
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == summary.AccountId) ?? SelectedAccount;
        if (SelectedAccount == null) return;

        var opening = tab is null or { IsOpening: true };

        var loadVersion = Interlocked.Increment(ref _messageLoadVersion);
        SelectedMessage = summary;
        MessageDetail   = null;
        IsMessageOpen   = false;
        StatusText = Strings.MainVm_LoadingMessage;
        IsBusy = true;
        try
        {
            ReplaceCts(ref _messageLoadCts, out var token);

            MailMessageDetail detail;
            if (tab?.Detail is { } inTab && IsDetailOf(inTab, summary))
            {
                detail = inTab;
            }
            else if (OnlineMode)
            {
                detail = await FetchDetailAsync();
            }
            else
            {
                // Serve from cache when available; fall back to IMAP and cache the result. Two scopes,
                // per the standard fetch pattern (docs/ARCHITECTURE.md): a store failure must fall
                // through to the server, not skip it (#637).
                MailMessageDetail? cached = null;
                try
                {
                    cached = await _localStore.LoadDetailAsync(
                        summary.AccountId, summary.FolderName, summary.MessageId);
                }
                catch (Exception ex)
                {
                    LogService.Log("SelectMessage: local store unavailable — falling back to the server", ex);
                }
                if (cached != null)
                {
                    detail = cached;
                }
                else
                {
                    detail = await FetchDetailAsync();
                    NoteFetchReachable(summary.AccountId, null, "message-loaded");
                }
                // A pre-from_addr cache row carries a bare display name where the sender's address
                // belongs (issue #636); re-fetch it so the header and any reply get a real address.
                detail = await RepairMissingFromAddressAsync(detail, background: false, token);
                // Await (not fire-and-forget) so the detail is definitely in the cache
                // before the user acts on the message (e.g. accepts a calendar invite).
                // The calendar harvest reads calendar_ics from this row; if the store
                // hasn't completed, the event won't be harvestable and opening it from
                // the calendar list will fail with "message not found".
                try { await _localStore.UpsertDetailAsync(detail); }
                catch (Exception ex) { LogService.Log("SelectMessage: cache write failed", ex); }
            }

            // Fetching the body marks the message read on an IMAP server, so a tab being returned to uses
            // the fetch that doesn't.
            Task<MailMessageDetail> FetchDetailAsync() => opening
                ? _imap.GetMessageDetailAsync(summary.AccountId, summary.FolderName, summary.MessageId, token)
                : _imap.PrefetchMessageDetailAsync(summary.AccountId, summary.FolderName, summary.MessageId, token);

            if (loadVersion != _messageLoadVersion || SelectedMessage != summary)
                return;

            OpenMessage   = summary;
            MessageDetail = detail;
            // Window mode shows messages in standalone windows; never open the reading pane there.
            IsMessageOpen = MessageOpenMode != MessageOpenMode.Window;
            if (tab != null)
            {
                tab.Detail = detail;   // which makes the tab loaded
                tab.IsOpening = false;
            }
            if (opening) MarkOpened(summary);
            summary.HasAttachments = detail.Attachments.Count > 0;
            if (!OnlineMode)
            {
                // Extract preview and persist if not already set.
                if (string.IsNullOrEmpty(summary.Preview))
                {
                    var lines   = _configService.Load().GetPreviewLines(summary.AccountId);
                    var preview = ExtractPreview(detail.PlainTextBody, detail.HtmlBody, lines);
                    if (!string.IsNullOrEmpty(preview))
                    {
                        summary.Preview = preview;
                        _localStore.UpdatePreviewAsync(summary.AccountId, summary.FolderName, summary.MessageId, preview)
                            .LogFaults("local store: update preview");
                    }
                }
            }

            StatusText = Strings.MainVm_MessageLoaded;

            if (!OnlineMode)
                StartPrefetchAroundOpen(summary);
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _messageLoadVersion)
                StatusText = Strings.MainVm_MessageLoadCancelled;
        }
        catch (Exception ex)
        {
            NoteFetchOutcome(summary.AccountId, null, ex, "message-load-failed");
            if (loadVersion == _messageLoadVersion)
                StatusText = OfflineOrErrorStatus(ex,
                    () => Strings.MainVm_MessageNotOffline,
                    () => StringsHelper.Format(Strings.MainVm_FailedToLoadMessage, ex.Message), CancellationToken.None);
            LogService.Log("SelectMessage", ex);
        }
        finally
        {
            if (loadVersion == _messageLoadVersion)
                IsBusy = false;
        }
    }

    // ── Prefetch ─────────────────────────────────────────────────────────────────
    // Eagerly cache message bodies for nearby/top messages so subsequent opens are
    // instant. Uses background IMAP leases (cannot starve foreground opens) and does
    // not set the Seen flag on the server.

    private void StartPrefetchAroundOpen(MailMessageSummary current)
    {
        var snapshot = Messages.ToList();
        var idx = snapshot.IndexOf(current);
        if (idx < 0) return;

        var targets = new List<MailMessageSummary>(PrefetchRadiusAroundOpen * 2);
        for (var offset = 1; offset <= PrefetchRadiusAroundOpen; offset++)
        {
            if (idx + offset < snapshot.Count) targets.Add(snapshot[idx + offset]);
            if (idx - offset >= 0)             targets.Add(snapshot[idx - offset]);
        }
        if (targets.Count == 0) return;

        SchedulePrefetch(targets, "around-open");
    }

    private void StartPrefetchTopOfFolder()
    {
        if (OnlineMode) return;
        var snapshot = Messages.Take(PrefetchTopOnFolderLoad).ToList();
        if (snapshot.Count == 0) return;
        SchedulePrefetch(snapshot, "folder-top");
    }

    private void SchedulePrefetch(List<MailMessageSummary> targets, string reason)
    {
        ReplaceCts(ref _prefetchCts, out var ct);

        _ = Task.Run(() => RunPrefetchAsync(targets, reason, ct));
    }

    private async Task RunPrefetchAsync(List<MailMessageSummary> targets, string reason, CancellationToken ct)
    {
        LogService.Debug($"Prefetch start reason={reason} count={targets.Count}");
        var tasks = targets.Select(s => PrefetchOneAsync(s, ct)).ToList();
        try { await Task.WhenAll(tasks); }
        catch { /* per-message errors logged inside */ }
        LogService.Debug($"Prefetch end reason={reason} cancelled={ct.IsCancellationRequested}");
    }

    private async Task PrefetchOneAsync(MailMessageSummary summary, CancellationToken ct)
    {
        if (OnlineMode || ct.IsCancellationRequested) return;
        try
        {
            var cached = await _localStore.LoadDetailAsync(
                summary.AccountId, summary.FolderName, summary.MessageId);
            if (ct.IsCancellationRequested) return;
            if (cached != null)
            {
                // Cached, but possibly a pre-from_addr row whose From is a bare display name
                // (issue #636). Repairing it here means the reading pane and a reply get a real
                // address without the user waiting for a fetch at open time.
                await RepairMissingFromAddressAsync(cached, background: true, ct);
                return;
            }

            var detail = await _imap.PrefetchMessageDetailAsync(
                summary.AccountId, summary.FolderName, summary.MessageId, ct);
            if (ct.IsCancellationRequested) return;
            await _localStore.UpsertDetailAsync(detail);
            LogService.Debug($"Prefetched msgId={summary.MessageId} folder={summary.FolderName}");
        }
        catch (OperationCanceledException) { /* expected on switch */ }
        catch (AccountNotConnectedException)
        {
            // Prefetch raced startup or a disconnect; the next prefetch trigger
            // (folder load, message open) will retry once the account is up.
            LogService.Debug($"Prefetch skipped msgId={summary.MessageId} (account not connected)");
        }
        catch (Exception ex) { LogService.Log($"Prefetch msgId={summary.MessageId}", ex); }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        // Delegate to the calendar's own refresh while it's the active view, so every entry
        // point (View menu, toolbar button, Command Palette, F5) agrees — none of those bind
        // through CommandRegistry, so an isAvailable guard alone can't disambiguate them.
        if (IsCalendarView)
        {
            // Pull the latest Graph calendar slice first so F5 reflects the server, then let the
            // calendar's own refresh reload from the store and announce the updated count.
            await RunGraphCalendarSyncAsync(CalendarSyncFollowUp.CallerHandlesIt);
            if (CalendarVm != null)
                await CalendarVm.RefreshCommand.ExecuteAsync(null);
            return;
        }

        // Pick up folders created/removed on the server since the last full sync. Only rebuilds the
        // tree when the folder set actually changed, so an ordinary refresh doesn't disturb focus.
        await RefreshAllFolderListsAsync();

        // A refresh of a saved view fetches and stops there. Applying the view again would close the open
        // message and clear the search box, and a reconnect arrives here with nobody having asked for that.
        if (IsVirtualFolder(SelectedFolder))
            await FetchVirtualAsync(SelectedFolder!);
        else if (SelectedFolder != null && SelectedFolder.AccountId != Guid.Empty)
            await FetchFolderAsync();
        else if (ActiveView != null)
            await ApplyViewAsync(ActiveView);
    }

    /// <summary>
    /// Re-fetches every account's folder list and rebuilds the tree only if its shape changed on the
    /// server, so a manual refresh surfaces server-side folder changes. An account whose server
    /// answered is marked connected whether or not anything changed (#1137); a POP3 account's list
    /// comes from the local store and proves nothing about its server, so its state is left alone.
    /// </summary>
    private async Task RefreshAllFolderListsAsync()
    {
        // Fetch every account's folder list concurrently — they're independent, and a single slow or
        // timed-out account shouldn't serialise the whole refresh (mirrors FetchAllMailAsync).
        // Ids, not the AccountModel objects: Manage Accounts can replace every object during the
        // await, and the owner resolves each id in the list as it is then.
        var fetches = Accounts.ToList().Select(async account =>
        {
            var id = account.Id;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                return (id, folders: (List<MailFolderModel>?)await _imap.GetFoldersAsync(id, cts.Token));
            }
            catch (OperationCanceledException) { return (id, folders: (List<MailFolderModel>?)null); }
            catch (Exception ex) { LogService.Log($"RefreshFolderList {account.AccountLabel}", ex); return (id, folders: (List<MailFolderModel>?)null); }
        });
        var results = await Task.WhenAll(fetches);

        // Apply results on the continuation (UI thread): merge into the cache and rebuild only if the
        // tree's shape changed, so an ordinary refresh doesn't disturb focus. New counts reach the
        // tree through the merge either way (SetCachedFolders).
        var changed = false;
        foreach (var (id, folders) in results)
        {
            // A failed listing changes nothing: the account keeps the state it had. A removed account
            // is neither cached (that would write its folders back to disk) nor reported.
            if (folders == null || !Accounts.Any(a => a.Id == id)) continue;

            if (SetCachedFolders(id, folders)) changed = true;
            // A successful GetFoldersAsync from a server means this account IS connected — the client
            // pool connects lazily on demand. Since #516 the folder cache is restored from disk at
            // launch, so an account that was down and has come back returns a folder set identical to
            // the cached one; deciding this only on a change of shape left it "disconnected" (#1137).
            ApplyFolderListing(id, folders, "refresh-folder-lists");
        }
        if (changed) RebuildFolderListFromCache();
    }

    /// <summary>
    /// Deactivates the current saved view and restores whatever the folder would show on its own.
    /// Every field the view set is restored, not a subset — that asymmetry was issue #520.
    /// </summary>
    [RelayCommand]
    private async Task ClearViewAsync()
    {
        // A multi-folder view leaves SelectedFolder on a \0View:{id} sentinel whose message set
        // *is* the view, so restoring presentation alone would change only the window title.
        // Go home instead, which is also what the menu item has always claimed to do.
        if (SelectedFolder != null && IsViewSentinel(SelectedFolder.FullName))
        {
            await SelectFolderAsync(AllMailFolder);
            return;
        }

        ActiveView = null;
        ApplyListState(ResolveListState(SelectedFolder));

        if (IsVirtualFolder(SelectedFolder))
            await FetchVirtualAsync(SelectedFolder!);
        else if (SelectedFolder != null && SelectedFolder.AccountId != Guid.Empty)
            await FetchFolderAsync();
        else
            ApplyFiltersAndSearch();
    }

    /// <summary>
    /// Forgets this folder's remembered presentation so it goes back to the global default.
    /// The escape hatch for per-folder memory (#520) — a customised folder is otherwise pinned.
    /// </summary>
    [RelayCommand]
    private void ResetFolderView()
    {
        var folder = SelectedFolder;
        if (folder == null || folder.IsHeader || string.IsNullOrEmpty(folder.FullName)) return;

        // Nothing is ever stored for the calendar or for a view's sentinel folder, so there is
        // nothing to reset — and confirming a reset that could not have happened is worse than
        // staying quiet. The menu item is bound to a command, not to IsAvailable, so this is the
        // gate that actually runs.
        if (IsCalendarFolderName(folder.FullName) || IsViewSentinel(folder.FullName)) return;

        _folderViewState?.Forget(folder.AccountId, folder.FullName);

        ActiveView = null;
        ApplyListState(_defaultListState);
        ApplyFiltersAndSearch();

        // No control reflects the deletion of stored state, so this is the only confirmation.
        Announce(Strings.MainVm_FolderViewReset, AnnouncementCategory.Result);
    }

    private async Task FetchAllMailAsync()
    {
        var loadVersion = Interlocked.Increment(ref _folderLoadVersion);
        ClearMessagesUnlessReloading();
        StatusText = Strings.MainVm_LoadingAllMail;
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        try
        {
            List<MailMessageSummary> cached;
            if (!OnlineMode)
            {
                // ── Phase 1: show cache immediately (same data as InitialLoadAsync) ──
                // This keeps the view consistent regardless of how many times the user
                // navigates to All Mail.  The IMAP fetch in Phase 2 adds truly new messages.
                cached = ExcludeSharedMail(await _localStore.LoadAllSummariesAsync()); // #31: All Mail excludes shared
                if (!IsCurrentFolderLoad(loadVersion, AllMailFolder))
                    return;

                await ResolveFlagNamesAsync(cached);
                SetMessages(cached);
                StatusText = cached.Count > 0
                    ? StringsHelper.Format(Strings.MainVm_MessagesCheckingForNew, cached.Count)
                    : Strings.MainVm_CheckingForNew;
                IsBusy = false;
            }
            else
            {
                cached = [];
            }

            // ── Phase 2: IMAP fetch ────────────────────────────────────────────────
            ct.ThrowIfCancellationRequested();
            IsBusy = true;
            var needsRecipientRepair = !OnlineMode && ViewMode == ViewMode.To &&
                (cached.Any(m => string.IsNullOrWhiteSpace(m.To))
                    || await _localStore.HasSummariesMissingRecipientsAsync());
            var perAccountTasks = Accounts
                // Connected, not merely cached: this phase issues live IMAP fetches, and since #516
                // the folder cache is populated before any account connects.
                .Where(a => _connectedAccountIds.Contains(a.Id) && !a.IsShared)   // #31: shared excluded from All Mail
                .Select(account => (OnlineMode || needsRecipientRepair)
                    ? FetchAccountAllFoldersAsync(account, ct)
                    : FetchAccountNewMessagesAsync(account, ct));

            var accountResults = await Task.WhenAll(perAccountTasks);
            var newMessages = accountResults.SelectMany(r => r).ToList();
            if (!IsCurrentFolderLoad(loadVersion, AllMailFolder))
                return;

            // #423: All Mail's incremental adds go through InsertMessageSorted (not SetMessages), so
            // stamp the source folder here too — otherwise newly-fetched rows announce no folder.
            ApplyFolderDisplayNames(newMessages);
            // Same reason, same rows: these bypass SetMessages, so the derived watch flag has to be
            // stamped here too or the newest rows speak no watch state while the cached ones do.
            StampWatchedFlags(newMessages);
            _readStates.BringUpToDate(newMessages);

            if (needsRecipientRepair)
            {
                if (!IsCurrentFolderLoad(loadVersion, AllMailFolder))
                    return;

                var repaired = newMessages
                    .GroupBy(m => (m.AccountId, m.FolderName, m.MessageId))
                    .Select(g => g.OrderByDescending(m => m.Date).First())
                    .OrderByDescending(m => m.Date)
                    .ToList();

                SetMessages(repaired);
                if (!OnlineMode)
                    CacheAndSettleRules(repaired, "local store: upsert repaired summaries");

                var totalCount = Messages.Count;
                StatusText = totalCount == 0
                    ? Strings.MainVm_NoMessagesAcrossAccounts
                    : StringsHelper.Format(Strings.MainVm_MessagesAcrossAccounts, totalCount);

                RebuildActiveGroupView();
                return;
            }

            if (OnlineMode)
            {
                // In online mode the list is fresh from IMAP — set directly rather than
                // merging with (empty) cache so the sorted order is correct.
                var sorted = newMessages.OrderByDescending(m => m.Date).ToList();
                SetMessages(sorted);
                var onlineCount = Messages.Count;
                StatusText = onlineCount == 0
                    ? Strings.MainVm_NoMessagesAcrossAccounts
                    : StringsHelper.Format(Strings.MainVm_MessagesAcrossAccounts, onlineCount);
                RebuildActiveGroupView();
                return;
            }

            // All Mail unions every folder, so key by global message identity — a message's INBOX
            // and Gmail All Mail/label copies collapse to the one already shown (issue #220).
            var existingById = Messages
                .ToDictionary(MessageDeduplicator.CollapseKeyFor, StringComparer.Ordinal);

            foreach (var msg in newMessages.OrderByDescending(m => m.Date))
            {
                if (!IsCurrentFolderLoad(loadVersion, AllMailFolder))
                    return;

                var key = MessageDeduplicator.CollapseKeyFor(msg);
                if (existingById.TryGetValue(key, out var prior))
                {
                    ReconcileMessageState(prior, msg);
                    continue;
                }

                if (!MatchesFilter(msg) || !MatchesDayLimit(msg))
                    continue;

                InsertMessageSorted(msg);
                existingById[key] = msg;
            }

            RemoveVanishedMessages(newMessages);

            if (!IsCurrentFolderLoad(loadVersion, AllMailFolder))
                return;

            if (newMessages.Count > 0)
                CacheAndSettleRules(newMessages);

            var count = Messages.Count;
            StatusText = count == 0
                ? Strings.MainVm_NoMessagesAcrossAccounts
                : StringsHelper.Format(Strings.MainVm_MessagesAcrossAccounts, count);

            RebuildActiveGroupView();

            StartPrefetchTopOfFolder();
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = Strings.MainVm_AllMailLoadCancelled;
        }
        catch (Exception ex)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = StringsHelper.Format(Strings.MainVm_FailedToLoadAllMail, ex.Message);
            LogService.Log("FetchAllMail", ex);
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    private async Task<List<MailMessageSummary>> FetchAccountAllFoldersAsync(
        AccountModel account, CancellationToken ct)
    {
        var result = new List<MailMessageSummary>();
        if (!_cachedFolders.TryGetValue(account.Id, out var folders)) return result;

        foreach (var folder in folders)
        {
            if (folder.ExcludeFromAllMail) continue;
            ct.ThrowIfCancellationRequested();
            try
            {
                result.AddRange(await FetchFolderListAsync(account.Id, folder.FullName, ct));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                LogService.Log($"AllMail fetch {account.AccountLabel}/{folder.FullName}", ex);
            }
        }
        return result;
    }

    /// <summary>
    /// Fetches only messages newer than what is already stored locally for each
    /// non-excluded folder belonging to <paramref name="account"/>.  Used by the
    /// Phase 2 incremental update in <see cref="FetchAllMailAsync"/>.
    /// </summary>
    private async Task<List<MailMessageSummary>> FetchAccountNewMessagesAsync(
        AccountModel account, CancellationToken ct)
    {
        var result = new List<MailMessageSummary>();
        if (!_cachedFolders.TryGetValue(account.Id, out var folders)) return result;

        foreach (var folder in folders)
        {
            if (folder.ExcludeFromAllMail) continue;
            ct.ThrowIfCancellationRequested();
            try
            {
                var maxKey = await _localStore.GetMaxMessageKeyAsync(account.Id, folder.FullName);
                List<MailMessageSummary> msgs;
                if (maxKey == "0" && _syncDays > 0)
                {
                    // Fresh start with a date filter: use SEARCH SINCE rather than last-500 fallback.
                    msgs = await _imap.GetMessagesSinceDateAsync(account.Id, folder.FullName, DateTime.UtcNow.AddDays(-_syncDays), ct);
                }
                else
                {
                    // Incremental sync: key-based is correct (fetch everything newer than last seen).
                    var initialCount = _configService.Load().InitialSyncCount;
                    msgs = await _imap.GetMessagesSinceAsync(account.Id, folder.FullName, maxKey, initialCount, ct);
                }
                result.AddRange(msgs);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                LogService.Log($"AllMail new-msg fetch {account.AccountLabel}/{folder.FullName}", ex);
            }
        }
        return result;
    }


    private Task FetchVirtualAsync(MailFolderModel folder)
    {
        if (folder.FullName == AllMailFolder.FullName)    return FetchAllMailAsync();
        if (IsFolderScopedAggregate(folder.FullName))     return FetchVirtualFolderAsync(folder.FullName);
        if (folder.FullName == AllFlaggedFolder.FullName) return FetchAllFlaggedAsync();
        if (folder.FullName == AllWatchedFolder.FullName) return FetchWatchedAsync();
        if (folder.FullName == OutboxFolder.FullName)     return FetchOutboxAsync();
        if (TryGetAccountIdFromSentinel(folder.FullName, out var accountId)) return FetchAccountAllMailAsync(accountId);
        if (TryGetContactMailFromSentinel(folder.FullName, out var contactAddress, out var contactDirection))
            return FetchContactMailAsync(contactAddress, contactDirection);
        if (TryGetSearchResultsFromSentinel(folder.FullName, out var searchQuery, out var searchAccounts))
            return FetchSearchResultsAsync(searchQuery, searchAccounts);

        // Saved-view sentinels — re-fetch without resetting mode/filter/sort
        if (TryGetViewIdFromSentinel(folder.FullName, out var viewId) ||
            TryGetViewAllIdFromSentinel(folder.FullName, out viewId))
        {
            var view = SavedViews.FirstOrDefault(v => v.Id == viewId);
            if (view != null) return FetchViewFoldersAsync(view);
            return SelectFolderAsync(AllMailFolder);   // the view was deleted while it was open
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// True when this message belongs to a conversation the user is watching. The watch set is the
    /// single source of truth — there is deliberately no persisted per-message watch state to
    /// disagree with it. A null service means the feature is not wired up (tests), so nothing is
    /// watched.
    /// </summary>
    private bool IsWatchedMessage(MailMessageSummary msg) =>
        _watchService?.IsWatched(msg.Subject) == true;

    /// <summary>
    /// Stamps <see cref="MailMessageSummary.IsWatched"/> from the watch set. Called after every load
    /// into the watched folder and after every toggle. IsWatched is observable, so re-stamping
    /// refreshes the affected rows in place without rebuilding the list and losing focus.
    /// </summary>
    private void StampWatchedFlags(IEnumerable<MailMessageSummary> messages)
    {
        if (_watchService == null) return;
        foreach (var m in messages)
            m.IsWatched = _watchService.IsWatched(m.Subject);
    }

    /// <summary>
    /// Loads the Watched Conversations virtual folder: every cached message across all accounts and
    /// folders whose conversation is watched. Structurally the same predicate-aggregate shape as
    /// <see cref="FetchAllFlaggedAsync"/> and <see cref="FetchContactMailAsync"/> — see the spec's
    /// §5.3 for why the three are deliberately not yet unified.
    /// </summary>
    private async Task FetchWatchedAsync()
    {
        var loadVersion = Interlocked.Increment(ref _folderLoadVersion);
        var expectedFolder = SelectedFolder;
        ClearMessagesUnlessReloading();
        StatusText = Strings.MainVm_LoadingWatched;
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        try
        {
            List<MailMessageSummary> all;
            if (OnlineMode)
            {
                // In --online mode there is no cache to search, so sweep every non-excluded folder
                // across all accounts and match client-side — same shape as All Flagged.
                all = new List<MailMessageSummary>();
                foreach (var account in Accounts)
                {
                    if (account.IsShared) continue;   // #31: shared excluded from All Watched
                    if (!_cachedFolders.TryGetValue(account.Id, out var folders)) continue;
                    foreach (var folder in folders)
                    {
                        if (folder.ExcludeFromAllMail) continue;
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var msgs = _syncDays > 0
                                ? await _imap.GetMessagesSinceDateAsync(
                                    account.Id, folder.FullName, DateTime.UtcNow.AddDays(-_syncDays), ct)
                                : await _imap.GetMessageSummariesAsync(account.Id, folder.FullName, 50000, ct);
                            all.AddRange(msgs.Where(IsWatchedMessage));
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            LogService.Log($"FetchWatched online {account.DisplayName}/{folder.DisplayName}", ex);
                        }
                    }
                }
            }
            else
            {
                all = ExcludeSharedMail(await _localStore.LoadAllSummariesAsync()); // #31: aggregate excludes shared
            }
            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            var watched = all.Where(IsWatchedMessage).ToList();
            await ResolveFlagNamesAsync(watched);
            SetMessages(watched.OrderByDescending(m => m.Date).ToList());
            var n = Messages.Count;
            StatusText = n == 0
                ? Strings.MainVm_NoWatched
                : StringsHelper.Count(n, Strings.MainVm_WatchedMessages_One, Strings.MainVm_WatchedMessages_Other);
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = Strings.MainVm_WatchedLoadCancelled;
        }
        catch (Exception ex)
        {
            LogService.Log("FetchWatched failed", ex);
            StatusText = Strings.MainVm_CouldNotLoadWatched;
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    private async Task FetchAllFlaggedAsync()
    {
        var loadVersion = Interlocked.Increment(ref _folderLoadVersion);
        var expectedFolder = SelectedFolder;
        ClearMessagesUnlessReloading();
        StatusText = Strings.MainVm_LoadingFlagged;
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        try
        {
            List<MailMessageSummary> all;
            if (OnlineMode)
            {
                // In --online mode, fetch from every non-excluded folder across all accounts
                // and filter to flagged messages client-side.
                all = new List<MailMessageSummary>();
                foreach (var account in Accounts)
                {
                    if (account.IsShared) continue;   // #31: shared excluded from All Flagged
                    if (!_cachedFolders.TryGetValue(account.Id, out var folders)) continue;
                    foreach (var folder in folders)
                    {
                        if (folder.ExcludeFromAllMail) continue;
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var msgs = _syncDays > 0
                                ? await _imap.GetMessagesSinceDateAsync(
                                    account.Id, folder.FullName, DateTime.UtcNow.AddDays(-_syncDays), ct)
                                : await _imap.GetMessageSummariesAsync(account.Id, folder.FullName, 50000, ct);
                            all.AddRange(msgs.Where(m => m.IsFlagged));
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            LogService.Log($"FetchAllFlagged online {account.DisplayName}/{folder.DisplayName}", ex);
                        }
                    }
                }
            }
            else
            {
                all = ExcludeSharedMail(await _localStore.LoadAllSummariesAsync()); // #31: aggregate excludes shared
            }
            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            await ResolveFlagNamesAsync(all);
            var flagged = all.Where(m => m.IsFlagged).ToList();
            SetMessages(flagged.OrderByDescending(m => m.Date).ToList());
            var n = Messages.Count;
            StatusText = n == 0 ? Strings.MainVm_NoFlagged : StringsHelper.Count(n, Strings.MainVm_FlaggedMessages_One, Strings.MainVm_FlaggedMessages_Other);
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = Strings.MainVm_FlaggedLoadCancelled;
        }
        catch (Exception ex)
        {
            LogService.Log("FetchAllFlagged failed", ex);
            StatusText = Strings.MainVm_CouldNotLoadFlagged;
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    /// <summary>
    /// Opens the "mail from / to this contact" results view for an address (issue #370): every
    /// message in the local cache whose From (or To) header mentions it, across all accounts and
    /// folders. Called from the address book; also the entry point for any future caller.
    /// Reuses <see cref="SelectFolderAsync"/> so filter/search/view state is reset exactly the
    /// same way navigating to any other folder resets it.
    /// </summary>
    public Task ShowContactMailAsync(string address, ContactMailDirection direction, string? label = null)
    {
        if (string.IsNullOrWhiteSpace(address)) return Task.CompletedTask;
        // Remember where to go back to when the results are closed. Searching again from
        // inside a results view keeps the original folder as the destination, so one Escape
        // always lands back in real mail rather than in the previous search.
        if (!IsContactMailView) _contactMailReturnFolder = SelectedFolder;
        return SelectFolderAsync(
            CreateContactMailVirtualFolder(address.Trim(), direction, label));
    }

    /// <summary>True while the message list is showing contact-mail results (issue #370).</summary>
    public bool IsContactMailView =>
        SelectedFolder != null && TryGetContactMailFromSentinel(SelectedFolder.FullName, out _, out _);

    // The folder the user was in when the contact-mail search started; null when the search
    // began before any folder was open (a fresh profile), in which case closing goes to All Mail.
    private MailFolderModel? _contactMailReturnFolder;

    /// <summary>
    /// Closes the contact-mail results and returns to the folder the search started from
    /// (All Mail if there wasn't one), re-fetching it exactly as selecting it would.
    /// </summary>
    [RelayCommand]
    public async Task CloseContactMailAsync()
    {
        if (!IsContactMailView) return;
        var back = _contactMailReturnFolder ?? AllMailFolder;
        _contactMailReturnFolder = null;
        await SelectFolderAsync(back);
    }

    private async Task FetchContactMailAsync(string address, ContactMailDirection direction)
    {
        var loadVersion    = Interlocked.Increment(ref _folderLoadVersion);
        var expectedFolder = SelectedFolder;
        var isFrom         = direction == ContactMailDirection.From;
        ClearMessagesUnlessReloading();
        StatusText = StringsHelper.Format(isFrom ? Strings.MainVm_SearchingMailFrom : Strings.MainVm_SearchingMailTo, address);
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        try
        {
            List<MailMessageSummary> all;
            if (OnlineMode)
            {
                // In --online mode there is no cache to search, so sweep every non-excluded
                // folder across all accounts and match client-side — same shape as All Flagged.
                all = new List<MailMessageSummary>();
                foreach (var account in Accounts)
                {
                    if (account.IsShared) continue;   // #31: shared excluded from contact-mail results
                    if (!_cachedFolders.TryGetValue(account.Id, out var folders)) continue;
                    foreach (var folder in folders)
                    {
                        if (folder.ExcludeFromAllMail) continue;
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var msgs = _syncDays > 0
                                ? await _imap.GetMessagesSinceDateAsync(
                                    account.Id, folder.FullName, DateTime.UtcNow.AddDays(-_syncDays), ct)
                                : await _imap.GetMessageSummariesAsync(account.Id, folder.FullName, 50000, ct);
                            all.AddRange(msgs.Where(m => MatchesContactAddress(m, address, direction)));
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            LogService.Log($"FetchContactMail online {account.DisplayName}/{folder.DisplayName}", ex);
                        }
                    }
                }
            }
            else
            {
                all = ExcludeSharedMail(await _localStore.LoadAllSummariesAsync()); // #31: aggregate excludes shared
            }
            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            var matches = all.Where(m => MatchesContactAddress(m, address, direction)).ToList();
            await ResolveFlagNamesAsync(matches);
            SetMessages(matches.OrderByDescending(m => m.Date).ToList());
            var n = Messages.Count;
            StatusText = n == 0
                ? StringsHelper.Format(isFrom ? Strings.MainVm_NoMessagesFrom : Strings.MainVm_NoMessagesTo, address)
                : isFrom
                    ? StringsHelper.Count(n, Strings.MainVm_MessagesFrom_One, Strings.MainVm_MessagesFrom_Other, address)
                    : StringsHelper.Count(n, Strings.MainVm_MessagesTo_One, Strings.MainVm_MessagesTo_Other, address);
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = Strings.MainVm_ContactSearchCancelled;
        }
        catch (Exception ex)
        {
            LogService.Log("FetchContactMail failed", ex);
            StatusText = StringsHelper.Format(isFrom ? Strings.MainVm_CouldNotSearchFrom : Strings.MainVm_CouldNotSearchTo, address);
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    /// <summary>The subject whose conversation the watch toggle acts on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWatchTargetWatched))]
    [NotifyPropertyChangedFor(nameof(HasWatchTarget))]
    private string? _watchTargetSubject;

    // Pure read of the current target. Kept separate from RefreshWatchTarget so availability can be
    // polled without mutating state.
    private string? ResolveWatchTarget() => CurrentMessageTarget().WatchSubject;

    private static bool HasWatchableSubject(string? subject) =>
        ConversationBuilder.NormalizeSubject(subject ?? string.Empty).Length > 0;

    /// <summary>Recomputes <see cref="WatchTargetSubject"/>.</summary>
    public void RefreshWatchTarget() => WatchTargetSubject = ResolveWatchTarget();

    /// <summary>True when there is something for the watch toggle to act on.</summary>
    public bool HasWatchTarget => _watchService != null && HasWatchableSubject(WatchTargetSubject);

    /// <summary>
    /// Supplied by the View: what a message command acts on now. Only the View knows whether the user is
    /// reading or in the list, and what is selected there: selecting a group header does not update
    /// <see cref="SelectedMessage"/> (see <c>GroupedMessageTreeController.OnSelectedItemChanged</c>), so a
    /// command that read that acted on the wrong message (#566, #1469). Null, in any host without the
    /// window, means the selected message.
    /// </summary>
    internal Func<MessageTarget>? MessageTargetResolver { get; set; }

    /// <summary>
    /// What a message command acts on. Every one asks here, once, as it starts: after a dialog or an await
    /// the user may be somewhere else.
    /// </summary>
    internal MessageTarget CurrentMessageTarget() =>
        MessageTargetResolver?.Invoke()
        ?? MessageTargetFor(reading: false, selectedGroup: null,
                            () => SelectedMessage is { } selected ? [selected] : [], folderTreeFocused: false);

    /// <summary>
    /// True when a message command has something to act on: the message being read, a selected message or a
    /// selected group header. The availability gate for all of them, so the hotkey, the menu bar and the
    /// Command Palette agree on what is possible (issue #566).
    /// </summary>
    public bool CanActOnSelection() => CurrentMessageTarget().Messages.Count > 0;

    /// <summary>
    /// Backs the Message menu's dimming — a property, because the menu binds to it. Recomputed as
    /// the menu opens (<see cref="RefreshMessageTarget"/>), because a header selection changes it
    /// without changing <see cref="SelectedMessage"/>.
    /// </summary>
    [ObservableProperty]
    private bool _hasMessageTarget;

    /// <summary>
    /// Backs the dimming of the Message menu's Mark as Unread, which acts on the message being read even when
    /// nothing is selected in the list (#1416). Recomputed as the menu opens.
    /// </summary>
    [ObservableProperty]
    private bool _hasMarkUnreadTarget;

    /// <summary>As <see cref="HasMarkUnreadTarget"/>, for Mark as Read, which from the folder tree can also mark
    /// the whole folder.</summary>
    [ObservableProperty]
    private bool _hasMarkReadTarget;

    private void RefreshReadStateTargets(MessageTarget target)
    {
        HasMarkUnreadTarget = target.Messages.Count > 0;
        HasMarkReadTarget   = target.ForMarkAsRead(LoadedMessages).Count > 0;
    }

    /// <summary>Recomputes what the menus dim: <see cref="HasMessageTarget"/> and the two marks'.</summary>
    public void RefreshMessageTarget()
    {
        var target = CurrentMessageTarget();
        HasMessageTarget = target.Messages.Count > 0;
        RefreshReadStateTargets(target);
        // A header selection changes the target without changing SelectedMessage, and with it the
        // account a new rule would be for (#678).
        CreateRuleFromMessageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Create Rule from Message is unavailable on a message in a shared mailbox (#678): QuickMail does not
    /// manage a shared mailbox's rules, which belong in Outlook. Judged on the message the command would
    /// use.
    /// </summary>
    public bool CanCreateRuleFromMessage()
    {
        var target = CurrentMessageTarget().One;
        return target is not null && ResolveAccountById(target.AccountId) is not { IsShared: true };
    }

    /// <summary>
    /// Ctrl+Shift+T and the command palette. On a shared mailbox's message the command declines (#678), and a
    /// command that declines to act has to say so: the palette lists it on every message, and the key is
    /// kept here rather than falling through to Focus Tab Strip. Shown on the status bar, announced as a
    /// result. With nothing selected, which only the palette can reach, it says to select a message.
    /// (<c>RelayCommand.Execute</c> does not check CanExecute, so this does.)
    /// </summary>
    public void CreateRuleFromMessageOrSayWhy()
    {
        if (CreateRuleFromMessageCommand.CanExecute(null))
        {
            CreateRuleFromMessageCommand.Execute(null);
            return;
        }
        // Declined for one of two reasons. With nothing selected only the palette gets here, as it runs a
        // command without consulting IsAvailable.
        var target = CurrentMessageTarget().One;
        SetStatusEvenIfUnchanged(
            target is not null && ResolveAccountById(target.AccountId) is { IsShared: true } shared
                ? StringsHelper.Format(Strings.MainVm_SharedMailboxRules, shared.AccountLabel)
                : Strings.MainVm_SelectMessageForRule,
            AnnouncementCategory.Result);
    }

    /// <summary>
    /// <see cref="SetStatus"/>, but said again when that text is already showing. The window announces a
    /// change of <see cref="StatusText"/>, and assigning the text it already holds raises none, so pressing
    /// the same key twice would be silent the second time.
    /// </summary>
    private void SetStatusEvenIfUnchanged(string text, AnnouncementCategory category)
    {
        if (StatusText != text)
        {
            SetStatus(text, category);
            return;
        }
        StatusAnnouncementCategory = category;
        OnPropertyChanged(nameof(StatusText));
        StatusAnnouncementCategory = AnnouncementCategory.Status;
    }

    /// <summary>
    /// The message Reply, Reply All, Forward, Edit as New Message and Create Rule answer: the one being
    /// read, the selected one, or the newest of a selected group: one reply to the latest word in the
    /// thread, not one per message. The group's is selected too, as the group context menus do. The
    /// message being read is not: the list's selection is the user's place there.
    /// </summary>
    private MailMessageSummary? MessageToAnswer()
    {
        var target = CurrentMessageTarget();
        if (target.Group != null) SelectedMessage = target.One;
        return target.One;
    }

    private async Task<MailMessageDetail?> DetailToAnswerAsync() =>
        MessageToAnswer() is { } message ? await EnsureDetailAsync(message) : null;

    /// <summary>
    /// Opens the Watched Conversations folder and selects the newest message of one conversation.
    /// Called by the manager's "go to conversation". Selecting the folder rather than filtering
    /// keeps every other view control (mode, sort, fields) behaving exactly as it does when the
    /// user navigates there themselves.
    /// </summary>
    public async Task ShowWatchedConversationAsync(string normalizedSubject)
    {
        await SelectFolderCommand.ExecuteAsync(AllWatchedFolder);

        var key = ConversationBuilder.NormalizeSubject(normalizedSubject ?? string.Empty);
        if (key.Length == 0) return;

        // Messages is already date-descending, so the first match is the newest.
        var target = Messages.FirstOrDefault(m =>
            string.Equals(ConversationBuilder.NormalizeSubject(m.Subject), key,
                          StringComparison.OrdinalIgnoreCase));
        if (target == null) return;

        SelectedMessage = target;
        MessageListFocusRequested?.Invoke();
    }

    /// <summary>True when the current watch target's conversation is watched — drives the menu check.</summary>
    public bool IsWatchTargetWatched =>
        WatchTargetSubject != null && _watchService?.IsWatched(WatchTargetSubject) == true;

    /// <summary>
    /// Watches or unwatches <see cref="WatchTargetSubject"/>'s whole conversation (Ctrl+Shift+W).
    /// One command does both directions so there is no separate unwatch action to discover.
    /// </summary>
    public void ToggleWatchConversation()
    {
        RefreshWatchTarget();
        ToggleWatchConversationFor(WatchTargetSubject);
    }

    /// <summary>
    /// Watches or unwatches a named conversation. The entry point for callers that already know
    /// the subject and must not go through the View's resolver — a separate message window, and
    /// the Watched Conversations manager.
    /// </summary>
    public void ToggleWatchConversationFor(string? subject)
    {
        // Keep the menu's check state pointed at what was just acted on, so a toggle from a
        // message window does not leave the main window's menu describing a different thread.
        WatchTargetSubject = subject;
        // Every path below ends by re-raising IsWatchTargetWatched, including the early returns:
        // the menu item is IsCheckable, so WPF has already flipped its own check state by the time
        // this runs, and a path that returns without notifying would leave it reporting a lie.
        try
        {
            if (_watchService == null || subject == null) return;

            if (_watchService.IsWatched(subject))
            {
                var label = DescribeConversation(subject);
                _watchService.Unwatch(subject);
                RefreshWatchState(subject);
                Announce(StringsHelper.Format(Strings.MainVm_StoppedWatching, label), AnnouncementCategory.Result);
                return;
            }

            if (!_watchService.Watch(subject))
            {
                // The only way Watch fails for a conversation that is not already watched: the
                // subject normalizes to empty. An empty key would match every blank-subject message
                // in every account, so it is refused rather than silently stored. The menu item dims
                // here (HasWatchTarget); the key, the palette and a message window's key reach this
                // line and are told why, once, as a result.
                SetStatusAndAnnounce(Strings.MainVm_CannotWatchNoSubject);
                return;
            }

            RefreshWatchState(subject);
            Announce(StringsHelper.Format(Strings.MainVm_WatchingConversation, DescribeConversation(subject)),
                     AnnouncementCategory.Result);
        }
        finally
        {
            OnPropertyChanged(nameof(IsWatchTargetWatched));
        }
    }

    // The spoken name of a conversation: its normalized subject, which is what the watch actually
    // covers (so "Re: Budget" and "Budget" announce identically, as one conversation).
    private static string DescribeConversation(string subject)
    {
        var normalized = ConversationBuilder.NormalizeSubject(subject);
        return normalized.Length > 0 ? normalized : Strings.MainVm_NoSubject;
    }

    /// <summary>
    /// Re-syncs everything derived from the watch list for one conversation, after something other
    /// than this VM changed it (today: the Watched Conversations manager, which is modeless and so
    /// can prune while the watched folder is visible behind it).
    /// </summary>
    public void RefreshWatchStateFor(string subject) => RefreshWatchState(subject);

    /// <summary>
    /// Re-stamps <see cref="MailMessageSummary.IsWatched"/> after a watch toggle, and — when the
    /// Watched Conversations folder is open — drops the rows that just stopped qualifying, since
    /// this folder's membership is exactly the watch predicate.
    /// </summary>
    private void RefreshWatchState(string subject)
    {
        OnPropertyChanged(nameof(IsWatchTargetWatched));

        var key = ConversationBuilder.NormalizeSubject(subject);
        if (key.Length == 0) return;

        bool SameConversation(MailMessageSummary m) =>
            string.Equals(ConversationBuilder.NormalizeSubject(m.Subject), key,
                          StringComparison.OrdinalIgnoreCase);

        StampWatchedFlags(_rawMessages.Where(SameConversation));
        StampWatchedFlags(Messages.Where(SameConversation));

        if (SelectedFolder?.FullName != AllWatchedFolder.FullName)
        {
            // The Watched filter is the same predicate applied to an ordinary folder, so a toggle
            // changes what qualifies there too. Without this the list keeps showing messages it
            // claims to have filtered out, until something else happens to re-apply.
            if (ActiveFilter == MessageFilter.Watched)
                ApplyFiltersAndSearch();
            return;
        }
        if (_watchService?.IsWatched(subject) == true) return;

        // Unwatched while viewing the watched folder: the whole conversation leaves, not just the
        // focused row. Focus moves to the row that follows the removed block so the user is not
        // stranded at the top of the list.
        var leaving = Messages.Where(SameConversation).ToList();
        if (leaving.Count == 0) return;

        var firstIndex = Messages.IndexOf(leaving[0]);

        // The open message may be one of the rows leaving. Clear the reading pane before removing
        // them, exactly as delete, archive, RemoveVanishedMessages and OnMessagesRemoved all do —
        // otherwise the pane keeps rendering a message that is no longer in the list, and every
        // command gated on IsMessageOpen stays live against it.
        var keep = SelectionToKeep(leaving);
        var leavingTheMessage = keep != null && IsReadingHere();
        if (keep != null || leaving.Any(m => ReferenceEquals(m, SelectedMessage)) || SelectedMessage == null)
        {
            MessageDetail = null;
            IsMessageOpen = false;
        }

        // Land focus on the surviving row before the conversation's rows leave, as delete does, so the row
        // holding keyboard focus is never the one removed (#670; see LandFocusBeforeRemoval). Only when the
        // selection is among them, or there is none: unwatching from the manager can remove a conversation the
        // user is not on, and their place in the list should stay where it is. Unwatching from a message window
        // usually does count as leaving, since the list's selection stays on the message the window came from.
        var selectionLeaving = SelectedMessage == null || leaving.Contains(SelectedMessage);
        var landed = selectionLeaving || leavingTheMessage ? LandFocusBeforeRemoval(leaving, parkOnEmptyList: true, keep) : null;

        _rawMessages.RemoveAll(SameConversation);
        foreach (var m in leaving)
            Messages.Remove(m);

        // Note: deliberately no UpdateAccountCountsAfterRemoval here. Unlike the delete/archive/
        // vanish paths, these messages still exist and are still unread wherever they live — only
        // this view's membership changed.
        RebuildActiveGroupView();

        if (Messages.Count == 0)
        {
            SelectedMessage = null;
            StatusText = Strings.MainVm_NoWatched;
            return;
        }

        var n = Messages.Count;
        var watchedCount = StringsHelper.Count(n, Strings.MainVm_WatchedMessages_One, Strings.MainVm_WatchedMessages_Other);
        if (landed != null)
            SetStatusSilently(watchedCount);   // the row just landed on is being read; don't talk over it (#667)
        else
            StatusText = watchedCount;

        if (ViewMode == ViewMode.Messages)
        {
            // Only when LandFocusBeforeRemoval could not land. When it did, focus is on that row already,
            // and asking again would queue a second focus move that reads the row out twice (see there).
            if (selectionLeaving && (landed == null || !Messages.Contains(landed)))
            {
                SelectedMessage = Messages[Math.Min(firstIndex, Messages.Count - 1)];
                MessageListFocusRequested?.Invoke();
            }
            else if (leavingTheMessage && landed == null)
            {
                MessageListFocusRequested?.Invoke();
            }
        }
        else if (selectionLeaving)
        {
            // In the group trees, focus is the tree's business after RebuildActiveGroupView replaces
            // its items. Clearing SelectedMessage keeps HasSelectedMessage false so the global
            // per-message hotkeys don't act on a row the user never selected. (Same rationale as
            // archive and delete.) Only when it is among the rows leaving: unwatching another
            // conversation from the manager leaves the user's selection, and their shortcuts, alone.
            SelectedMessage = null;
        }
    }

    public async Task ToggleSingleFlagAsync(MailMessageSummary message)
    {
        if (_flagService == null) return;
        try
        {
            ReplaceCts(ref _flagActionCts, out var ct);
            bool wasFlagged = message.IsFlagged;
            var def = await _flagService.ToggleDefaultFlagAsync(message, ct);
            // Update in-memory model (we're on the UI thread from the command handler).
            message.FlagId       = wasFlagged ? null : def?.Id.ToString();
            message.FlagName     = def?.Name;
            message.FlagColorHex = def?.ColorHex;
            if (_announceFlagStatus)
            {
                var text = wasFlagged ? Strings.MainVm_Unflagged : $"{message.FlagName ?? Strings.MainVm_Flagged}";
                Announce(text, AnnouncementCategory.Result);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Log("ToggleSingleFlag failed", ex); }
    }

    public async Task ToggleGroupFlagAsync(IReadOnlyList<MailMessageSummary> messages)
    {
        if (_flagService == null || messages.Count == 0) return;
        try
        {
            ReplaceCts(ref _flagActionCts, out var ct);
            bool anyFlagged = messages.Any(m => m.IsFlagged);
            var kFlag = await _flagService.GetKDefaultFlagAsync();
            string? targetFlagId = anyFlagged ? null : kFlag.Id.ToString();
            foreach (var msg in messages)
            {
                var def = await _flagService.SetMessageFlagAsync(msg, targetFlagId, ct: ct);
                msg.FlagId       = targetFlagId;
                msg.FlagName     = def?.Name;
                msg.FlagColorHex = def?.ColorHex;
            }
            if (_announceFlagStatus)
            {
                var text = anyFlagged
                    ? StringsHelper.Count(messages.Count, Strings.MainVm_UnflaggedMessages_One, Strings.MainVm_UnflaggedMessages_Other)
                    : StringsHelper.Count(messages.Count, Strings.MainVm_FlaggedCount_One, Strings.MainVm_FlaggedCount_Other);
                Announce(text, AnnouncementCategory.Result);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Log("ToggleGroupFlag failed", ex); }
    }

    public async Task SetMessageFlagAsync(MailMessageSummary message, string? flagId)
    {
        if (_flagService == null) return;
        try
        {
            ReplaceCts(ref _flagActionCts, out var ct);
            var def = await _flagService.SetMessageFlagAsync(message, flagId, ct: ct);
            message.FlagId       = flagId;
            message.FlagName     = def?.Name;
            message.FlagColorHex = def?.ColorHex;
            if (_announceFlagStatus)
            {
                var text = flagId == null ? Strings.MainVm_Unflagged : (message.FlagName ?? Strings.MainVm_Flagged);
                Announce(text, AnnouncementCategory.Result);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Log("SetMessageFlag failed", ex); }
    }

    public async Task SetGroupFlagAsync(IReadOnlyList<MailMessageSummary> messages, string? flagId)
    {
        if (_flagService == null || messages.Count == 0) return;
        try
        {
            ReplaceCts(ref _flagActionCts, out var ct);
            FlagDefinition? def = null;
            foreach (var msg in messages)
            {
                def = await _flagService.SetMessageFlagAsync(msg, flagId, ct: ct);
                msg.FlagId       = flagId;
                msg.FlagName     = def?.Name;
                msg.FlagColorHex = def?.ColorHex;
            }
            if (_announceFlagStatus)
            {
                var text = flagId == null
                    ? StringsHelper.Count(messages.Count, Strings.MainVm_UnflaggedMessages_One, Strings.MainVm_UnflaggedMessages_Other)
                    : StringsHelper.Count(messages.Count, Strings.MainVm_FlaggedCountAs_One, Strings.MainVm_FlaggedCountAs_Other, def?.Name ?? Strings.MainVm_Flagged);
                Announce(text, AnnouncementCategory.Result);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Log("SetGroupFlag failed", ex); }
    }

    /// <summary>
    /// Holds back the refresh that a flag definition save triggers, until
    /// <see cref="ResumeFlagDefinitionRefresh"/>. The Flag Manager is modal and saves on every
    /// change, including every arrow press in its color group (issue #1080); refreshing
    /// <see cref="FlagDefinitions"/> rebuilds the main window's flag menus, and rebuilding the
    /// parent's menus inside a modal dialog's message loop is the re-entrancy CLAUDE.md's Modal
    /// Dialog Rules forbid.
    /// </summary>
    public void DeferFlagDefinitionRefresh() => _flagRefreshDeferred = true;

    /// <summary>Ends <see cref="DeferFlagDefinitionRefresh"/>, refreshing once if any save happened
    /// in between. Call it after the dialog's <c>ShowDialog()</c> has returned.</summary>
    public Task ResumeFlagDefinitionRefresh()
    {
        _flagRefreshDeferred = false;
        if (!_flagRefreshPending) return Task.CompletedTask;
        _flagRefreshPending = false;
        return OnFlagDefinitionsChangedAsync();
    }

    private async Task OnFlagDefinitionsChangedAsync()
    {
        try
        {
            if (_flagService == null) return;
            var defs = await _flagService.LoadFlagDefinitionsAsync();

            FlagDefinitions.Clear();
            foreach (var d in defs.OrderBy(d => d.SortOrder))
                FlagDefinitions.Add(d);
            RegisterFlagFilterCommands();

            var lookup = new Dictionary<Guid, FlagDefinition>(defs.Count);
            foreach (var d in defs) lookup[d.Id] = d;
            foreach (var msg in _rawMessages)
            {
                if (msg.FlagId != null && Guid.TryParse(msg.FlagId, out var fid))
                {
                    if (lookup.TryGetValue(fid, out var def))
                    {
                        msg.FlagName     = def.Name;
                        msg.FlagColorHex = def.ColorHex;
                    }
                    else
                    {
                        // Flag was deleted — clear all flag state so the message
                        // no longer appears flagged or stuck in the Flagged filter.
                        msg.FlagId       = null;
                        msg.FlagName     = null;
                        msg.FlagColorHex = null;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Log("OnFlagDefinitionsChanged", ex);
        }
    }

    /// <summary>
    /// Loads all cached messages for a single account (Phase 1), then incrementally
    /// fetches new messages from every non-excluded IMAP folder (Phase 2).
    /// Mirrors <see cref="FetchAllMailAsync"/> but scoped to one account.
    /// </summary>
    private async Task FetchAccountAllMailAsync(Guid accountId)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account == null) return;

        var expectedFolder = SelectedFolder;
        var loadVersion = Interlocked.Increment(ref _folderLoadVersion);
        ClearMessagesUnlessReloading();
        StatusText = StringsHelper.Format(Strings.MainVm_LoadingName, account.AccountLabel);
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        try
        {
            if (!OnlineMode)
            {
                // ── Phase 1: show cache immediately ──────────────────────────────────
                var cached = await _localStore.LoadAllSummariesAsync(accountId);
                if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

                await ResolveFlagNamesAsync(cached);
                SetMessages(cached);
                StatusText = cached.Count > 0
                    ? StringsHelper.Format(Strings.MainVm_MessagesCheckingForNew, cached.Count)
                    : Strings.MainVm_CheckingForNew;
                IsBusy = false;
            }

            // ── Phase 2: IMAP fetch ────────────────────────────────────────────────
            ct.ThrowIfCancellationRequested();
            IsBusy = true;
            var newMessages = OnlineMode
                ? await FetchAccountAllFoldersAsync(account, ct)
                : await FetchAccountNewMessagesAsync(account, ct);
            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            // #423: per-account All Mail's incremental adds go through InsertMessageSorted (not
            // SetMessages), so stamp the source folder here too — otherwise the newest rows (at the
            // top) announce no folder while the cached rows below them do. Mirrors FetchAllMailAsync.
            // The OnlineMode branch below is already covered — it flows through SetMessages.
            ApplyFolderDisplayNames(newMessages);
            // Same reason, same rows: these bypass SetMessages, so the derived watch flag has to be
            // stamped here too or the newest rows speak no watch state while the cached ones do.
            StampWatchedFlags(newMessages);
            _readStates.BringUpToDate(newMessages);

            if (OnlineMode)
            {
                var sorted = newMessages.OrderByDescending(m => m.Date).ToList();
                SetMessages(sorted);
                var onlineCount = Messages.Count;
                StatusText = onlineCount == 0
                    ? StringsHelper.Format(Strings.MainVm_NoMessagesIn, account.AccountLabel)
                    : StringsHelper.Format(Strings.MainVm_MessagesIn, onlineCount, account.AccountLabel);
                RebuildActiveGroupView();
                return;
            }

            // Per-account All Mail unions the account's folders, so key by global message identity
            // to collapse Gmail's per-folder duplicate copies against what is shown (issue #220).
            var existingById = Messages
                .ToDictionary(MessageDeduplicator.CollapseKeyFor, StringComparer.Ordinal);

            foreach (var msg in newMessages.OrderByDescending(m => m.Date))
            {
                if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

                var key = MessageDeduplicator.CollapseKeyFor(msg);
                if (existingById.TryGetValue(key, out var prior))
                {
                    ReconcileMessageState(prior, msg);
                    continue;
                }

                if (!MatchesFilter(msg) || !MatchesDayLimit(msg))
                    continue;

                InsertMessageSorted(msg);
                existingById[key] = msg;
            }

            RemoveVanishedMessages(newMessages);

            if (!IsCurrentFolderLoad(loadVersion, expectedFolder)) return;

            if (newMessages.Count > 0)
                CacheAndSettleRules(newMessages);

            var count = Messages.Count;
            StatusText = count == 0
                ? StringsHelper.Format(Strings.MainVm_NoMessagesIn, account.AccountLabel)
                : StringsHelper.Format(Strings.MainVm_MessagesIn, count, account.AccountLabel);

            RebuildActiveGroupView();
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = StringsHelper.Format(Strings.MainVm_LoadCancelledName, account.AccountLabel);
        }
        catch (Exception ex)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = StringsHelper.Format(Strings.MainVm_FailedToLoadName, account.AccountLabel, ex.Message);
            LogService.Log("FetchAccountAllMail", ex);
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    /// <summary>
    /// The folder-scoped aggregates: virtual folders whose contents are the union of a specific set
    /// of real folders on every account. All Mail (union of everything non-excluded), All Flagged
    /// (a message-level predicate) and the saved-view / contact-mail sentinels are deliberately not
    /// in this family — they resolve their sources differently.
    /// </summary>
    private static bool IsFolderScopedAggregate(string? fullName) =>
        fullName != null &&
        (string.Equals(fullName, AllInboxesFolder.FullName, StringComparison.Ordinal) ||
         string.Equals(fullName, AllDraftsFolder.FullName,  StringComparison.Ordinal) ||
         string.Equals(fullName, AllSentFolder.FullName,    StringComparison.Ordinal) ||
         string.Equals(fullName, AllTrashFolder.FullName,   StringComparison.Ordinal) ||
         string.Equals(fullName, AllArchiveFolder.FullName, StringComparison.Ordinal));

    /// <summary>True if the given account id belongs to a shared mailbox (#31) — used to keep shared
    /// mail out of the global aggregates (All Mail / All Flagged / All Watched / contact-mail) while it
    /// still gets swept.</summary>
    internal bool IsSharedAccountId(Guid accountId) =>
        Accounts.FirstOrDefault(a => a.Id == accountId)?.IsShared == true;

    /// <summary>
    /// Drops shared-mailbox messages (#31) from a cross-account aggregate read from cache. The global
    /// aggregates never include shared mail; this is the cache-read counterpart to the
    /// <see cref="IsSharedAccountId"/> filter the live-arrival path applies in <c>OnFolderSynced</c>, so
    /// the fetch and the live filter can never disagree (the invariant <see cref="FolderScopedAggregateSources"/>
    /// documents). Fast-paths the common no-shared-accounts case so All Mail loads pay nothing for it.
    /// </summary>
    private List<MailMessageSummary> ExcludeSharedMail(IEnumerable<MailMessageSummary> summaries)
    {
        var sharedIds = Accounts.Where(a => a.IsShared).Select(a => a.Id).ToHashSet();
        return sharedIds.Count == 0
            ? summaries as List<MailMessageSummary> ?? summaries.ToList()
            : summaries.Where(m => !sharedIds.Contains(m.AccountId)).ToList();
    }

    /// <summary>
    /// The real (account, folder) pairs a folder-scoped aggregate spans. All Inboxes / Drafts / Sent
    /// / Trash match on <see cref="SpecialFolderKind"/>; All Archive resolves each account's archive
    /// destination through <see cref="ResolveArchiveFolder"/> so a per-account override is honored
    /// and the aggregate always shows exactly where Move to Archive puts mail. Accounts whose folder
    /// list has not been cached yet, and accounts with no archive destination, contribute nothing.
    /// Both the fetch and the live-arrival filter read this, so they can never disagree.
    ///
    /// <para><paramref name="connectedOnly"/> exists because the two callers want different sets
    /// since #516. A LIVE fetch must skip accounts that never connected: the client pool connects
    /// lazily, so including one turns opening All Inboxes into a blocking wait on its connect
    /// timeout before anything renders — the same hazard the periodic sweep already guards against.
    /// A CACHE read wants every account whose folders we know, which is exactly what the restored
    /// cache gives us and why the startup load can render All Inboxes offline at all.</para>
    /// </summary>
    internal IEnumerable<(AccountModel Account, MailFolderModel Folder)> FolderScopedAggregateSources(
        string fullName, bool connectedOnly = false)
    {
        var isArchive = string.Equals(fullName, AllArchiveFolder.FullName, StringComparison.Ordinal);
        var kind = string.Equals(fullName, AllInboxesFolder.FullName, StringComparison.Ordinal) ? SpecialFolderKind.Inbox
                 : string.Equals(fullName, AllDraftsFolder.FullName,  StringComparison.Ordinal) ? SpecialFolderKind.Drafts
                 : string.Equals(fullName, AllSentFolder.FullName,    StringComparison.Ordinal) ? SpecialFolderKind.Sent
                 : string.Equals(fullName, AllTrashFolder.FullName,   StringComparison.Ordinal) ? SpecialFolderKind.Trash
                 : SpecialFolderKind.None;
        if (!isArchive && kind == SpecialFolderKind.None) yield break;

        foreach (var account in Accounts)
        {
            if (account.IsShared) continue;   // #31: shared mailboxes are excluded from All-* aggregates (still swept)
            if (connectedOnly && !_connectedAccountIds.Contains(account.Id)) continue;
            if (!_cachedFolders.TryGetValue(account.Id, out var folders)) continue;

            if (isArchive)
            {
                var dest = ResolveArchiveFolder(account.Id);
                if (dest != null) yield return (account, dest);
                continue;
            }

            foreach (var folder in folders)
                if (folder.Kind == kind)
                    yield return (account, folder);
        }
    }

    /// <summary>
    /// Canonical display name for a folder-scoped aggregate sentinel. Throws rather than falling
    /// back to a default so that a sixth aggregate added to <see cref="IsFolderScopedAggregate"/>
    /// and forgotten here fails loudly instead of silently inheriting another folder's name in its
    /// status text, its loading text, and its log tag.
    /// </summary>
    private static string FolderScopedAggregateDisplayName(string fullName) =>
        string.Equals(fullName, AllInboxesFolder.FullName, StringComparison.Ordinal) ? AllInboxesFolder.DisplayName
        : string.Equals(fullName, AllDraftsFolder.FullName,  StringComparison.Ordinal) ? AllDraftsFolder.DisplayName
        : string.Equals(fullName, AllSentFolder.FullName,    StringComparison.Ordinal) ? AllSentFolder.DisplayName
        : string.Equals(fullName, AllTrashFolder.FullName,   StringComparison.Ordinal) ? AllTrashFolder.DisplayName
        : string.Equals(fullName, AllArchiveFolder.FullName, StringComparison.Ordinal) ? AllArchiveFolder.DisplayName
        : throw new ArgumentOutOfRangeException(
            nameof(fullName), "Not a folder-scoped aggregate sentinel.");

    private async Task FetchVirtualFolderAsync(string fullName)
    {
        var displayName = FolderScopedAggregateDisplayName(fullName);
        var expectedFolder = SelectedFolder;
        var loadVersion = Interlocked.Increment(ref _folderLoadVersion);
        ClearMessagesUnlessReloading();
        StatusText = StringsHelper.Format(Strings.MainVm_LoadingName, displayName);
        IsBusy = true;

        _folderCts?.Cancel();
        ReplaceCts(ref _folderCts, out var ct);

        var all = new List<MailMessageSummary>();

        try
        {
            // connectedOnly: this is the live-fetch path. An account that never connected would
            // otherwise be handed to GetMessageSummariesAsync, and the lazy client pool would sit on
            // its connect timeout inside Task.WhenAll before the view could render.
            var perAccountTasks = FolderScopedAggregateSources(fullName, connectedOnly: true)
                .GroupBy(s => s.Account)
                .Select(g => FetchAccountFoldersAsync(g.Key, g.Select(s => s.Folder).ToList(), ct));

            var accountResults = await Task.WhenAll(perAccountTasks);
            foreach (var batch in accountResults)
                all.AddRange(batch);

            if (!IsCurrentFolderLoad(loadVersion, expectedFolder))
                return;

            await ResolveFlagNamesAsync(all);
            var sorted = all.OrderByDescending(m => m.Date).ToList();
            SetMessages(sorted);
            StatusText = sorted.Count == 0
                ? StringsHelper.Format(Strings.MainVm_NoMessagesIn, displayName)
                : StringsHelper.Count(sorted.Count, Strings.MainVm_MessagesInCounted_One, Strings.MainVm_MessagesInCounted_Other, displayName);
            if (!OnlineMode)
                CacheAndSettleRules(sorted);
        }
        catch (OperationCanceledException)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = StringsHelper.Format(Strings.MainVm_LoadCancelledName, displayName);
        }
        catch (Exception ex)
        {
            if (loadVersion == _folderLoadVersion)
                StatusText = StringsHelper.Format(Strings.MainVm_FailedToLoadName, displayName, ex.Message);
            // Tagged from the sentinel, not the display name, so the log reads the same in every language.
            LogService.Log($"Fetch{fullName.TrimStart('\0')}", ex);
        }
        finally
        {
            if (loadVersion == _folderLoadVersion)
                IsBusy = false;
        }
    }

    private bool IsCurrentFolderLoad(int loadVersion, MailFolderModel? expectedFolder) =>
        loadVersion == _folderLoadVersion &&
        FoldersMatch(SelectedFolder, expectedFolder);

    private static bool FoldersMatch(MailFolderModel? left, MailFolderModel? right) =>
        left != null &&
        right != null &&
        left.AccountId == right.AccountId &&
        string.Equals(left.FullName, right.FullName, StringComparison.OrdinalIgnoreCase);

    private async Task<List<MailMessageSummary>> FetchAccountFoldersAsync(
        AccountModel account, List<MailFolderModel> folders, CancellationToken ct)
    {
        var result = new List<MailMessageSummary>();

        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                result.AddRange(await FetchFolderListAsync(account.Id, folder.FullName, ct));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                LogService.Log($"VirtualFolder fetch {account.AccountLabel}/{folder.FullName}", ex);
            }
        }
        return result;
    }

    // ── Delete / Trash ───────────────────────────────────────────────────────────

    /// <summary>The status line after <paramref name="count"/> messages are marked read.</summary>
    internal static string MarkedReadText(int count) =>
        StringsHelper.Count(count, Strings.MainVm_MarkedRead_One, Strings.MainVm_MarkedRead_Other);

    /// <summary>The status line after <paramref name="count"/> messages are marked unread.</summary>
    internal static string MarkedUnreadText(int count) =>
        StringsHelper.Count(count, Strings.MainVm_MarkedUnread_One, Strings.MainVm_MarkedUnread_Other);

    /// <param name="messages">What the command acts on.</param>
    /// <param name="report">Speaks the outcome where focus is: in the message body, or from the window the
    /// command was used in. Null uses the ordinary announcement.</param>
    public Task MarkMessagesReadAsync(IReadOnlyList<MailMessageSummary> messages, Action<string>? report = null)
    {
        SetReadState(messages, isRead: true, report);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Mark as Unread (#1416), the reverse of <see cref="MarkMessagesReadAsync"/>. A message that is open
    /// stays open and unread: only opening it again marks it read.
    /// </summary>
    /// <inheritdoc cref="MarkMessagesReadAsync"/>
    public Task MarkMessagesUnreadAsync(IReadOnlyList<MailMessageSummary> messages, Action<string>? report = null)
    {
        SetReadState(messages, isRead: false, report);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Marks messages here, in the store and on the server, and says the outcome once, a refusal included.
    /// The list's own row decides whether a message needs marking: a window or tab can hold an older copy,
    /// from before the list was reloaded. Every copy is brought into line. Outbox rows and opened email
    /// files are on no server, so they are left alone.
    /// </summary>
    private void SetReadState(IReadOnlyList<MailMessageSummary> messages, bool isRead, Action<string>? report)
    {
        var state = isRead ? "read" : "unread"; // for the log, which stays English
        var targets = messages.Where(m => !IsOutboxRow(m) && !OpenedMessageService.IsOpenedMessage(m)).ToList();
        if (targets.Count == 0)
        {
            Say(messages.Count == 0 ? Strings.MainVm_NoMessageSelected
                : messages.Any(m => IsOutboxRow(m))
                    ? (isRead ? Strings.MainVm_OutboxCannotBeMarkedRead : Strings.MainVm_OutboxCannotBeMarkedUnread)
                : Strings.MainWindow_MessageNotInAnyAccount);
            return;
        }

        var (rows, changing) = ApplyReadState(targets, isRead);
        if (changing.Count == 0)
        {
            Say(targets.Count == 1
                ? (isRead ? Strings.MainVm_MessageAlreadyRead : Strings.MainVm_MessageAlreadyUnread)
                : (isRead ? Strings.MainVm_MessagesAlreadyRead : Strings.MainVm_MessagesAlreadyUnread));
            return;
        }

        // The server first: that records the mark, before anything else can apply an older state (#1416).
        SendReadStateAsync(changing, isRead).LogFaults($"mark {state}");
        _localStore.UpdateIsReadBatchAsync(
                changing.Select(m => (m.AccountId, m.FolderName, m.MessageId)), isRead)
            .LogFaults("local store: update is-read batch");
        if (!isRead) ReturnUnreadRowsToTheList(rows);

        Say(isRead ? MarkedReadText(changing.Count) : MarkedUnreadText(changing.Count));

        void Say(string text)
        {
            if (report is null)
            {
                SetStatusAndAnnounce(text);
                return;
            }
            SetStatusSilently(text);
            report(text);
        }
    }

    /// <summary>Sets the state on the messages and on every row in the list that is one of them.</summary>
    /// <returns>Those rows, and the messages the server has to be told about: one for each whose row did not have
    /// the state, or whose last mark of it never reached the server.</returns>
    private (List<MailMessageSummary> Rows, List<MailMessageSummary> Changing) ApplyReadState(
        IReadOnlyList<MailMessageSummary> targets, bool isRead)
    {
        var asked = targets.Select(MessageDeduplicator.PerFolderKeyFor).ToHashSet(StringComparer.Ordinal);
        // Messages as well: a server pass of All Mail or a saved view adds its rows to that alone.
        var rows = _rawMessages.Union(Messages, ReferenceEqualityComparer.Instance).Cast<MailMessageSummary>()
            .Where(m => asked.Contains(MessageDeduplicator.PerFolderKeyFor(m))).ToList();

        var changing = rows.Concat(targets)
            .DistinctBy(MessageDeduplicator.PerFolderKeyFor)
            .Where(m => m.IsRead != isRead
                        || (_marksNotSent.TryGetValue(MessageDeduplicator.PerFolderKeyFor(m), out var failed) && failed == isRead))
            .ToList();
        foreach (var m in rows.Concat(targets))
            m.IsRead = isRead;
        return (rows, changing);
    }

    /// <summary>Marks a message read because it has just been opened, here or in its own window. Says nothing.</summary>
    internal void MarkOpened(MailMessageSummary summary)
    {
        if (IsOutboxRow(summary) || OpenedMessageService.IsOpenedMessage(summary)) return;

        // Mark read on the server explicitly rather than relying on the body fetch's \Seen side effect. In
        // cached mode the detail is usually served from the local store — prefetched messages are cached
        // without \Seen (PrefetchMessageDetailAsync uses markRead: false) — so GetMessageDetailAsync, the only
        // thing that flags the server, never runs and the message stays unread in other clients (issue #225).
        // AddFlags(\Seen) is idempotent, so re-flagging on the cache-miss path, and in online mode, is harmless.
        // It also records the mark, so a list fetched before this message was opened doesn't show it unread
        // again (#1416), and refreshes the folder unread counts (issue #227 follow-up).
        var (_, changing) = ApplyReadState([summary], isRead: true);
        if (changing.Count > 0) SendReadStateAsync(changing, isRead: true).LogFaults("mark read on open");
        if (!OnlineMode)
            _localStore.UpdateIsReadAsync(summary.AccountId, summary.FolderName, summary.MessageId, true)
                .LogFaults("local store: update is-read");
    }

    /// <summary>Marks the server never got, by message, and the state each was for. The message shows that state
    /// here until a sync brings back the server's, so without this, asking again would find nothing to do.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _marksNotSent = new(StringComparer.Ordinal);

    /// <summary>
    /// The one rule for what a message command acts on (#1416, #1469). While reading it is the open message
    /// and only that, whatever is selected in the list behind it and wherever its row has gone; it never
    /// falls back to the selection. Otherwise it is what is selected.
    /// </summary>
    /// <param name="reading">The user is in the reading pane, or was when they opened the menu, toolbar or
    /// palette. A message tab covers the list, so there it is the open message without this.</param>
    internal MessageTarget MessageTargetFor(
        bool reading, (object Header, IReadOnlyList<MailMessageSummary> Messages)? selectedGroup,
        Func<IReadOnlyList<MailMessageSummary>> selectedMessages, bool folderTreeFocused)
    {
        // The calendar hides the mail selection, and a command must not act on what can't be seen (#1014).
        if (IsCalendarView && !IsMessageOpen)
            return new MessageTarget([], FolderTreeFocused: false)
                { HiddenByCalendar = selectedGroup != null || selectedMessages().Count > 0 };

        if (IsMessageOpen && (reading || !IsMessageListAreaVisible))
            // Its row now, if it has one: a background reload replaces rows, and a delete takes them out by reference.
            return new MessageTarget(OpenMessage is { } open ? CurrentRowsFor([open]) : [], FolderTreeFocused: false, IsOpenMessage: true);
        if (selectedGroup is { } group)
            return new MessageTarget(group.Messages, folderTreeFocused) { Group = group.Header };
        var selected = selectedMessages();
        return new MessageTarget(selected, folderTreeFocused)
            { One = SelectedMessage is { } current && selected.Contains(current) ? current : null };
    }

    /// <summary>True while the user is in the open message: focus is there, or it covers the list and focus is not
    /// in a pane beside it.</summary>
    private bool IsReadingHere() =>
        IsMessageOpen && (ReadingPaneHasFocusQuery?.Invoke() == true
                          || (!IsMessageListAreaVisible && SidePaneHasFocusQuery?.Invoke() != true));

    /// <summary>
    /// The list's selection, when the open message is among those leaving and the selection is another
    /// message that isn't (#1469): it stays, rather than moving to a neighbor of a row the user was not on.
    /// Null otherwise, and in the grouped views, whose trees keep their own place when they are rebuilt.
    /// </summary>
    private MailMessageSummary? SelectionToKeep(IReadOnlyList<MailMessageSummary> leaving)
    {
        if (ViewMode != ViewMode.Messages || !IsOpenMessageAmong(leaving)) return null;
        return SelectedMessage is { } selected && !leaving.Any(m => IsSameMessage(m, selected)) && Messages.Contains(selected)
            ? selected : null;
    }

    private bool IsOpenMessageAmong(IReadOnlyList<MailMessageSummary> messages) =>
        IsMessageOpen && OpenMessage is { } open && messages.Any(m => IsSameMessage(m, open));

    private static bool IsSameMessage(MailMessageSummary a, MailMessageSummary b) =>
        MessageClipboard.KeyOf(a) == MessageClipboard.KeyOf(b);

    /// <summary>
    /// Sends the marks, one request for each folder, and then refreshes the folders' unread counts: asked for
    /// sooner, the server would give the old ones. Debounced and server-authoritative, so Gmail's cross-label
    /// \Seen propagation is reflected in every folder (issue #227).
    /// </summary>
    private Task SendReadStateAsync(List<MailMessageSummary> messages, bool isRead) =>
        Task.WhenAll(messages.GroupBy(m => m.AccountId).Select(async account =>
        {
            await Task.WhenAll(account.GroupBy(m => m.FolderName).Select(async folder =>
            {
                var ids = folder.Select(m => m.MessageId).ToList();
                IReadOnlyList<string> notSent = [];
                try
                {
                    await (!isRead ? _imap.MarkUnreadBatchAsync(account.Key, folder.Key, ids)
                        : ids.Count == 1 ? _imap.MarkReadAsync(account.Key, folder.Key, ids[0])
                        : _imap.MarkReadBatchAsync(account.Key, folder.Key, ids));
                }
                catch (Exception ex)
                {
                    notSent = ex is MarksNotSentException some ? some.MessageIds : ids;
                    LogService.Log($"mark {(isRead ? "read" : "unread")} ({folder.Key}, {notSent.Count} of {ids.Count} messages)", ex);
                }
                foreach (var m in folder)
                {
                    if (notSent.Contains(m.MessageId)) _marksNotSent[MessageDeduplicator.PerFolderKeyFor(m)] = isRead;
                    else _marksNotSent.TryRemove(MessageDeduplicator.PerFolderKeyFor(m), out _);
                }
            }));
            ScheduleFolderCountRefresh(account.Key);
        }));

    /// <summary>
    /// The Unread filter drops a row once its message is read. Marked unread, it comes back if the view shows
    /// it now. Nothing is taken out, as with Mark as Read.
    /// </summary>
    private void ReturnUnreadRowsToTheList(List<MailMessageSummary> rows)
    {
        var shown = new HashSet<MailMessageSummary>(Messages, ReferenceEqualityComparer.Instance);
        var comingBack = rows.Where(m => !shown.Contains(m) && ShouldShowInList(m)).ToList();
        if (comingBack.Count > 0 && ApplyArrivalsAndStateChanges([], comingBack))
            RebuildActiveGroupView();
    }

    /// <summary>The row to land on when these leave: the first after them that stays, or else the last before them.</summary>
    private MailMessageSummary? FindSurvivorOf(IReadOnlyList<MailMessageSummary> leaving)
    {
        var doomed = new HashSet<MailMessageSummary>(leaving);

        var first = int.MaxValue;
        foreach (var m in leaving)
        {
            var i = Messages.IndexOf(m);
            if (i >= 0 && i < first) first = i;
        }
        if (first == int.MaxValue) return null;

        for (var i = first + 1; i < Messages.Count; i++)
            if (!doomed.Contains(Messages[i])) return Messages[i];
        for (var i = first - 1; i >= 0; i--)
            if (!doomed.Contains(Messages[i])) return Messages[i];
        return null;
    }

    /// <summary>
    /// Moves selection and keyboard focus onto the row that will survive <paramref name="leaving"/>,
    /// <em>before</em> those rows are taken out of <see cref="Messages"/>. Returns the row it landed
    /// on, or null when there was nowhere to land (a group view, or every row is leaving).
    ///
    /// <para>Removing the row that owns keyboard focus leaves focus sitting on a container whose
    /// item is gone. WPF exposes a row through an <c>ItemAutomationPeer</c> that throws
    /// <c>ElementNotAvailableException</c> from <c>IsEnabledCore()</c> once its container has gone,
    /// and UI Automation turns a throwing provider into the property's default — <c>false</c> for
    /// <c>IsEnabled</c>. A screen reader reading that peer therefore finds a disabled element and
    /// says so, and the user hears "unavailable" before the next message (issue #667). Nothing in
    /// QuickMail was ever disabled.</para>
    ///
    /// <para>Landing first is what fixes it, and only landing first: deferring the focus move,
    /// making it synchronous, or turning virtualization off were each measured against a screen
    /// reader and each still spoke. The focus move must therefore be synchronous, which is why
    /// this raises <see cref="MessageListFocusNowRequested"/> rather than
    /// <see cref="MessageListFocusRequested"/>.</para>
    ///
    /// <para>The landing row is the first survivor after the block being removed, falling back to
    /// the last survivor before it — the same row the caller's post-removal index arithmetic picks,
    /// so what the user lands on does not change.</para>
    /// </summary>
    /// <param name="parkOnEmptyList">When every row is leaving, clear the selection and ask for focus on the list
    /// itself, before the rows go (#670, move and unwatch). Delete leaves it false.</param>
    /// <param name="keep">From <see cref="SelectionToKeep"/>: land here rather than on a neighbor.</param>
    private MailMessageSummary? LandFocusBeforeRemoval(IReadOnlyList<MailMessageSummary> leaving, bool parkOnEmptyList = false,
        MailMessageSummary? keep = null)
    {
        // The group trees own their own focus after RebuildActiveGroupView replaces their items;
        // this is the flat list's business only.
        if (ViewMode != ViewMode.Messages) return null;

        if (keep == null && !leaving.Any(Messages.Contains)) return null;   // none of them are in the flat list

        var landing = keep ?? FindSurvivorOf(leaving);
        if (landing == null)
        {
            // The whole list is leaving, so there is no survivor to land on. Move and unwatch put focus on the list
            // itself (#670): otherwise it stays on a row that is about to go, or inside a message the reading pane
            // has just cleared, which left a screen reader user in a blank page with no way back but Alt+Tab.
            // Delete does not ask, by the choice DeletingEveryRowAsksForNoFocusMoveAtAll pins.
            if (parkOnEmptyList)
            {
                SelectedMessage = null;
                MessageListFocusNowRequested?.Invoke();
            }
            return null;
        }

        SelectedMessage = landing;

        // Null unless focus genuinely reached the row. A non-null return is the caller's licence to
        // skip the queued MessageListFocusRequested afterwards, and skipping it is the point: that
        // request lands on a later dispatcher pass, by which time the removal may have regenerated
        // the container, and focusing a fresh container raises a second focus event that reads the
        // row out again. The sequence measured as silent does not re-focus after the removal.
        return MessageListFocusNowRequested?.Invoke() == true ? landing : null;
    }

    /// <summary>
    /// True, after clearing it, when the mail selection is one the user cannot see because the
    /// calendar is the view and no message is open (#1014). Delete and Archive are reachable from the
    /// Message menu, the toolbar and the Command Palette, none of which consult the window's focus
    /// gate, and the selection can come back while the calendar shows: returning to the list tab from
    /// a message tab, or opening an invitation's source message and closing it. A message window
    /// deletes through <see cref="DeleteMessagesAsync"/> directly and is not affected.
    /// </summary>
    private bool MailSelectionHiddenByCalendar(MessageTarget target)
    {
        if (!target.HiddenByCalendar) return false;
        SelectedMessage = null;
        SetStatus(Strings.MainVm_NoMessageSelected, AnnouncementCategory.Result);
        return true;
    }

    [RelayCommand]
    private async Task DeleteMessageAsync()
    {
        var target = CurrentMessageTarget();
        if (MailSelectionHiddenByCalendar(target)) return;
        // A selected group header deletes the whole group, as the group trees' own Delete key and
        // the group context menus already do (issue #566).
        await DeleteMessagesAsync(target.Messages);
    }

    /// <summary>
    /// Deletes messages: to Trash, or for good when they are already in Trash, which is asked first.
    /// Returns false when nothing was done because the user answered No to that question (#1282), or
    /// there was nothing to delete; true otherwise.
    /// </summary>
    /// <param name="toDelete">The messages.</param>
    /// <param name="beforeRemoval">
    /// Runs once the delete is going ahead, before any row leaves the list. The group trees register
    /// where focus lands after the rebuild here, so a No leaves no landing behind to fire on a later
    /// rebuild. The question and this callback both run before the first await, so a caller that has
    /// to decide at once (a message window closing itself) can read the outcome from them.
    /// </param>
    public async Task<bool> DeleteMessagesAsync(IReadOnlyList<MailMessageSummary> toDelete, Action? beforeRemoval = null)
    {
        if (toDelete.Count == 0) return false;

        // Outbox rows have no server copy and no Trash to recover from; the Outbox code path asks
        // first and removes from the queue (#637). A list shows one folder, so the selection is all
        // Outbox or none of it.
        if (toDelete.All(m => m.FolderName == OutboxFolder.FullName))
            return await RemoveOutboxItemsAsync(toDelete, beforeRemoval);

        // Messages already in Trash are deleted for good, so ask first, as Outlook does (#1282). Asked
        // before anything leaves the list, so No leaves the selection and focus where they were. A
        // selection that is only partly in Trash (search results across folders) is not deleted at
        // all on No: half a delete is harder to follow than none. Which folders are Trash is decided
        // once, here, and the delete below follows it, so the answer covers exactly what is deleted
        // for good even if the folder lists change while the delete runs.
        var inTrash = toDelete
            .Where(m => CachedFolder(m.AccountId, m.FolderName)?.Kind == SpecialFolderKind.Trash)
            .Select(m => (m.AccountId, m.FolderName))
            .ToHashSet();
        if (inTrash.Count > 0
            && !ConfirmDeleteFromTrash(toDelete.Count(m => inTrash.Contains((m.AccountId, m.FolderName))), toDelete.Count))
            return false;
        beforeRemoval?.Invoke();

        var minIdx = toDelete.Min(m => Messages.IndexOf(m));
        // Delete/archive progress + outcome go through the MessageAction category (issue #317) so users
        // can silence this frequent chatter — it can interrupt the screen reader reading the next message.
        // Deleting a single message is silent: see the outcome status at the end of the try block.
        SetStatus(StringsHelper.Count(toDelete.Count, Strings.MainVm_Deleting_One, Strings.MainVm_Deleting_Other),
            toDelete.Count == 1 ? AnnouncementCategory.Silent : AnnouncementCategory.MessageAction);
        IsBusy        = true;
        var keep = SelectionToKeep(toDelete);
        var pageCloses = IsMessageOpen;
        var focusList = pageCloses && IsReadingHere() && (LeavesTheListAsItIs(toDelete) || LeavesNoRow(toDelete));
        MessageDetail = null;
        IsMessageOpen = false;
        CloseTabsOf(toDelete, pageCloses);

        // ── Step 1: Remove from UI immediately (before IMAP call) ─────────────
        // Matches the "mark as deleted" pattern used by clients like Outlook:
        // messages vanish instantly, focus lands correctly, and the IMAP
        // move-to-trash runs afterwards. If it fails the messages will reappear
        // on the next background sync.
        //
        // Focus lands on the surviving row FIRST, so that none of the rows about to be removed is
        // the one holding keyboard focus — see LandFocusBeforeRemoval (issue #667).
        var landed = LandFocusBeforeRemoval(toDelete, keep: keep);

        int removed = 0;
        foreach (var msg in toDelete)
        {
            if (Messages.Remove(msg)) removed++;
        }

        // Remove from _rawMessages so OnMessagesRemoved (fired by background sync) won't
        // double-count these messages when updating inbox totals.
        var toDeleteKeys = new HashSet<(string, Guid, string)>(
            toDelete.Select(m => (m.MessageId, m.AccountId, m.FolderName)));
        _rawMessages.RemoveAll(m => toDeleteKeys.Contains((m.MessageId, m.AccountId, m.FolderName)));

        // Immediately update account inbox counts for messages deleted from Inbox-kind folders.
        UpdateAccountCountsAfterRemoval(toDelete);

        RebuildActiveGroupView();

        if (ViewMode == ViewMode.Messages && Messages.Count > 0)
        {
            // In flat Messages view: advance selection to the next item so the
            // global Delete hotkey (HasSelectedMessage guard) stays coherent.
            //
            // Only when LandFocusBeforeRemoval did not already do it. When it did, focus is on that
            // row now and asking again would queue a second focus move — see the comment there.
            if (landed == null || !Messages.Contains(landed))
            {
                var landIdx = Math.Max(0, Math.Min(minIdx, Messages.Count - 1));
                SelectedMessage = keep ?? Messages[landIdx];
                MessageListFocusRequested?.Invoke();
            }
        }
        else
        {
            // In From/To/Conversations views focus is managed by LandOnSenderGroupAfterRebuild /
            // LandOnToGroupAfterRebuild / LandOnConversationAfterRebuild.  Clearing SelectedMessage
            // here is essential:
            // leaving it set makes HasSelectedMessage=true, which causes the global Delete
            // hotkey in OnWindowKeyDown to steal the next keypress and delete just that one
            // message instead of the whole selected group.
            SelectedMessage = null;
        }

        if (focusList) MessagePanelFocusRequested?.Invoke(false);

        // ── Step 2: IMAP delete + local store cleanup ────────────────────────────
        var batches = BatchesOf(toDelete);
        var affectedFolders = new List<(Guid AccountId, MailFolderModel Folder)>();
        // Messages left alone because their account has no Trash and the user chose not to delete
        // them permanently (#999). They are still on the server and in the cache, so they go back.
        var kept = new List<MailMessageSummary>();
        var permanentAnswers = new Dictionary<Guid, bool>();   // one question per account per delete
        var shownWhenDeleted = _messagesShownFor;
        var keptRestored = false;
        try
        {
            // Own token per delete — a second Delete keystroke no longer cancels this one's in-flight
            // IMAP work (which surfaced as "Delete may not have completed"). Deletes run concurrently;
            // the connection pool handles it. Cancels only at app shutdown. (#311)
            using var actionCts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
            var ct = actionCts.Token;

            foreach (var (key, group, uids) in batches)
            {
                // Messages already in Trash must be permanently deleted (expunge);
                // moving them to trash again is a no-op on most servers. Exactly the folders the
                // user agreed to above (inTrash), not a fresh lookup.
                var sourceFolder = CachedFolder(key.AccountId, key.FolderName);
                if (sourceFolder != null)
                    affectedFolders.Add((key.AccountId, sourceFolder));

                if (inTrash.Contains(key))
                    await _imap.PermanentlyDeleteBatchAsync(
                        key.AccountId, key.FolderName, uids, ct);
                else
                {
                    try
                    {
                        await _imap.MoveToTrashBatchAsync(
                            key.AccountId, key.FolderName, uids, ct);
                    }
                    catch (TrashFolderNotFoundException)
                    {
                        // Nothing has been done to them on the server. Deleting them anyway cannot be
                        // undone, so it is the user's call (#999).
                        if (!permanentAnswers.TryGetValue(key.AccountId, out var permanently))
                        {
                            permanently = ConfirmPermanentDeleteWithoutTrash(
                                key.AccountId, toDelete.Count(m => m.AccountId == key.AccountId));
                            permanentAnswers[key.AccountId] = permanently;
                        }
                        if (!permanently)
                        {
                            kept.AddRange(group);
                            continue;
                        }
                        await _imap.PermanentlyDeleteBatchAsync(
                            key.AccountId, key.FolderName, uids, ct);
                    }
                }

                if (!OnlineMode)
                    await _localStore.DeleteSummariesAsync(key.AccountId, key.FolderName, uids);
            }

            // Now the server deletes have landed, refresh folder unread counts — but only if an
            // unread message actually left a folder (deleting a read message changes no count).
            // Scheduled here, not before the await, so the debounced STATUS sweep can't read a
            // pre-delete count and clobber the optimistic decrement (#227 follow-up).
            var gone = kept.Count == 0 ? toDelete : toDelete.Except(kept).ToList();
            if (gone.Any(m => !m.IsRead))
                foreach (var acctId in gone.Select(m => m.AccountId).Distinct())
                    ScheduleFolderCountRefresh(acctId);

            if (kept.Count > 0)
            {
                RestoreKeptRows(kept, shownWhenDeleted);
                keptRestored = true;
                ReportKeptForNoTrash(kept, gone.Count);
                return true;
            }

            _sounds?.Play(SoundEvent.MessageDeleted);
            var count = toDelete.Count;
            if (Messages.Count == 0)
                // The list is empty, so there is no next row being read and nothing to interrupt —
                // and "the folder is empty now" is a state the user cannot see any other way.
                SetStatus(StringsHelper.Count(count, Strings.MainVm_DeletedFolderEmpty_One, Strings.MainVm_DeletedFolderEmpty_Other),
                    AnnouncementCategory.MessageAction);
            else if (count == 1)
                // Self-evident: the row is gone and the next one has just been read. Saying so as
                // well only interrupts that reading. Status bar only (issue #667).
                SetStatusSilently(StringsHelper.Count(1, Strings.MainVm_Deleted_One, Strings.MainVm_Deleted_Other));
            else
                // The count is information the user cannot get by looking at what is left.
                SetStatus(StringsHelper.Count(count, Strings.MainVm_Deleted_One, Strings.MainVm_Deleted_Other), AnnouncementCategory.MessageAction);
        }
        catch (OperationCanceledException)
        {
            SetStatus(Strings.MainVm_DeleteCancelled, AnnouncementCategory.MessageAction);
        }
        catch (Exception ex)
        {
            // Honest uncertainty message — the delete may have partially or fully succeeded. Kept as a
            // Result (not MessageAction) so the failure is still heard even if delete/archive chatter is off.
            SetStatus(Strings.MainVm_DeleteMayNotHaveCompleted, AnnouncementCategory.Result);
            _sounds?.Play(SoundEvent.ActionFailed);
            LogService.Log("DeleteMessages", ex);

            // Schedule targeted sync of affected folders to reconcile the UI with server state.
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                foreach (var (accountId, folder) in affectedFolders)
                {
                    if (_bgSyncCts?.Token.IsCancellationRequested ?? true) break;
                    try
                    {
                        if (OnlineMode)
                            await _syncService.SyncOneFolderOnlineAsync(
                                Accounts.FirstOrDefault(a => a.Id == accountId) ?? Accounts.First(),
                                folder,
                                CancellationToken.None);
                        else
                            await _syncService.SyncOneFolderAsync(
                                Accounts.FirstOrDefault(a => a.Id == accountId) ?? Accounts.First(),
                                folder,
                                CancellationToken.None);
                    }
                    catch (Exception syncEx) { LogService.Log($"Delete reconciliation sync failed", syncEx); }
                }
            });
        }
        finally
        {
            // A later group failing must not take the kept rows with it: they are still on the server.
            if (kept.Count > 0 && !keptRestored) RestoreKeptRows(kept, shownWhenDeleted);
            IsBusy = false;
        }
        return true;
    }

    /// <summary>
    /// Asks before deleting <paramref name="inTrash"/> of <paramref name="total"/> messages that are
    /// already in Trash, which deletes them for good (#1282). True when the user chose Yes. The counterpart of
    /// <see cref="ConfirmPermanentDeleteWithoutTrash"/>, through the same owned box with No the default.
    /// Asked every time, as Outlook does when deleting from Deleted Items: Settings' "Confirm before
    /// emptying trash" is about Empty Trash and does not turn this off. With nobody to ask (no View
    /// wired, as in tests) the answer is no: deleting for good is never the default.
    /// </summary>
    private bool ConfirmDeleteFromTrash(int inTrash, int total)
    {
        // One at a time, like Delete Folder's and Empty Trash's questions (#1211). This one is asked at
        // once, with no server round trip first, and its box is owned by the window the user is in;
        // the guard covers a Delete that reaches the app from another window while it is open.
        if (_trashDeleteQuestion) return false;
        _trashDeleteQuestion = true;
        try
        {
            return DestructiveConfirmationRequested?.Invoke(TrashDeleteQuestion(inTrash, total), TrashDeleteTitle) == true;
        }
        finally { _trashDeleteQuestion = false; }
    }

    // True while the Delete-from-Trash question is open.
    private bool _trashDeleteQuestion;

    /// <summary>The title of the Delete-from-Trash question.</summary>
    internal static string TrashDeleteTitle => Strings.MainVm_TrashDeleteTitle;

    /// <summary>
    /// The Delete-from-Trash question, for <paramref name="inTrash"/> messages in Trash out of the
    /// <paramref name="total"/> being deleted. When only some are in Trash (search results across
    /// folders), it says how many go for good and that the rest go to Trash: the all-Trash wording
    /// there read as if all of them would be lost, or only one when one was in Trash.
    /// </summary>
    internal static string TrashDeleteQuestion(int inTrash, int total)
    {
        if (inTrash >= total)
            return StringsHelper.Count(inTrash, Strings.MainVm_TrashDeleteAll_One, Strings.MainVm_TrashDeleteAll_Other);

        // "Moved to Trash" is what Delete does with the others. Two edge cases it does not cover: an
        // account with no Trash folder asks its own question about them afterwards (#999), and a Trash
        // folder whose folder list is not cached yet is not counted as Trash here, nor deleted for good.
        var others = total - inTrash;
        var rest = StringsHelper.Count(others, Strings.MainVm_TrashDeleteRest_One, Strings.MainVm_TrashDeleteRest_Other);
        return StringsHelper.Count(inTrash, Strings.MainVm_TrashDeleteSome_One, Strings.MainVm_TrashDeleteSome_Other, total, rest);
    }

    /// <summary>
    /// The cached folder an account knows by this name, or null when the folders are not cached. An
    /// exact match first, then one that differs only in case (as Delete has always matched): a server
    /// with both "Trash" and "trash" gets the one named.
    /// </summary>
    private MailFolderModel? CachedFolder(Guid accountId, string folderName) =>
        _cachedFolders.TryGetValue(accountId, out var folders)
            ? folders.FirstOrDefault(f => string.Equals(f.FullName, folderName, StringComparison.Ordinal))
              ?? folders.FirstOrDefault(f => string.Equals(f.FullName, folderName, StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>
    /// Asks whether to delete messages permanently because their account has no Trash folder (#999).
    /// With nobody to ask (no View wired, as in tests) the answer is no: deleting for good is never
    /// the default.
    /// </summary>
    private bool ConfirmPermanentDeleteWithoutTrash(Guid accountId, int count)
    {
        // The paragraph break stays in code: a line break inside a resource value does not survive the
        // pseudo-language build, and the two paragraphs are whole sentences on their own.
        var prompt = StringsHelper.Format(Strings.MainVm_NoTrashCannotRecover, NoTrashAccountName(accountId))
                   + "\n\n" + StringsHelper.Count(count, Strings.MainVm_DeletePermanently_One, Strings.MainVm_DeletePermanently_Other);
        return DestructiveConfirmationRequested?.Invoke(prompt, Strings.MainVm_DeletePermanentlyTitle) == true;
    }

    /// <summary>
    /// Set by the View to ask a Yes/No question whose Yes cannot be undone, with No as the default
    /// button: the question can arrive a server round trip after the key press, while the user is
    /// already reading the next message, and a reflexive Enter must not destroy mail (#999).
    /// Parameters: message, title. Returns true when the user chooses Yes.
    /// </summary>
    public Func<string, string, bool>? DestructiveConfirmationRequested { get; set; }

    private string NoTrashAccountName(Guid accountId) =>
        Accounts.FirstOrDefault(a => a.Id == accountId)?.AccountLabel is { Length: > 0 } label
            ? label
            : Strings.MainVm_ThisAccount;

    /// <summary>
    /// Puts back rows Delete took out of the list before the server said there was no Trash and the
    /// user chose to keep them (#999). They never left the server or the cache, so only the list and
    /// the unread counts need undoing. If the user has gone to another folder meanwhile, the list is
    /// that folder's now; the rows are left for the cache to show when they come back.
    /// </summary>
    private void RestoreKeptRows(List<MailMessageSummary> kept, (Guid AccountId, string FullName)? shownWhenDeleted)
    {
        UpdateAccountCountsAfterInsert(kept);
        // The same folder by name, not by object: a folder-list refresh replaces the models.
        if (shownWhenDeleted == null || _messagesShownFor != shownWhenDeleted) return;

        static (string, Guid, string) Key(MailMessageSummary m) => (m.MessageId, m.AccountId, m.FolderName);
        var present = new HashSet<(string, Guid, string)>(_rawMessages.Select(Key));
        _rawMessages.AddRange(kept.Where(m => present.Add(Key(m))));
        // Not ApplyFiltersAndSearch: its "N messages" status would be spoken over the outcome.
        Messages = new BatchObservableCollection<MailMessageSummary>(ComputeVisibleMessages());

        // Back on the first of them, where the user was when they pressed Delete. By key: if the user
        // went away and came back meanwhile, the list holds fresh objects for the same messages.
        var firstKey = Key(kept[0]);
        if (ViewMode == ViewMode.Messages && Messages.FirstOrDefault(m => Key(m) == firstKey) is { } first)
        {
            SelectedMessage = first;
            MessageListFocusRequested?.Invoke();
        }
    }

    /// <summary>
    /// The outcome when some or all of a delete was declined for want of a Trash folder (#999). All of
    /// it declined is the status bar only: the user has just answered No, and the rows are back in
    /// front of them. A partial delete is said, since what went and what stayed cannot be seen.
    /// </summary>
    private void ReportKeptForNoTrash(List<MailMessageSummary> kept, int deleted)
    {
        if (deleted == 0)
        {
            SetStatusSilently(kept.Count == 1 ? Strings.MainVm_MessageNotDeleted : Strings.MainVm_MessagesNotDeleted);
            return;
        }

        _sounds?.Play(SoundEvent.MessageDeleted);
        var names = kept.Select(m => m.AccountId).Distinct().Select(NoTrashAccountName).ToList();
        SetStatus(KeptForNoTrashText(deleted, kept.Count, names), AnnouncementCategory.Result);
    }

    /// <summary>
    /// What a delete says when <paramref name="kept"/> messages stayed because the accounts named in
    /// <paramref name="accounts"/> have no Trash folder and the user chose not to delete them for good.
    /// </summary>
    internal static string KeptForNoTrashText(int deleted, int kept, IReadOnlyList<string> accounts)
    {
        var keptText = accounts.Count == 1
            ? StringsHelper.Count(kept, Strings.MainVm_KeptNoTrash_One, Strings.MainVm_KeptNoTrash_Other, accounts[0])
            : StringsHelper.Count(kept, Strings.MainVm_KeptNoTrashAccounts_One, Strings.MainVm_KeptNoTrashAccounts_Other, string.Join(", ", accounts));
        return StringsHelper.Format(Strings.MainVm_TwoSentences,
            StringsHelper.Count(deleted, Strings.MainVm_Deleted_One, Strings.MainVm_Deleted_Other), keptText);
    }

    // ── Archive (issue #318) ──────────────────────────────────────────────────────

    [RelayCommand]
    private async Task ArchiveMessageAsync()
    {
        var target = CurrentMessageTarget();
        if (MailSelectionHiddenByCalendar(target) || target.One is not { } first) return;
        // A list shows one folder, so it is all Outbox or none of it.
        if (IsOutboxRow(first)) { SetStatus(OutboxRowHint, AnnouncementCategory.Result); return; }
        await ArchiveMessagesAsync(target.Messages);
    }

    /// <summary>
    /// Resolves the Archive destination folder for an account (issue #318): an explicit per-account
    /// override (<see cref="AccountModel.ArchiveFolderFullName"/>) wins, otherwise the folder the
    /// server flags as <see cref="SpecialFolderKind.Archive"/>. Returns null when neither exists —
    /// the caller then guides the user to pick one rather than silently doing nothing.
    /// </summary>
    internal MailFolderModel? ResolveArchiveFolder(Guid accountId)
    {
        if (!_cachedFolders.TryGetValue(accountId, out var folders)) return null;

        var overrideName = Accounts.FirstOrDefault(a => a.Id == accountId)?.ArchiveFolderFullName;
        if (!string.IsNullOrEmpty(overrideName))
        {
            var match = folders.FirstOrDefault(f =>
                f.FullName.Equals(overrideName, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
            // The override points at a folder that no longer exists — fall through to auto-detect.
        }

        // The account's own Archive before one that only shares the name ("Clients/Archive"), so
        // Archive files into the folder Delete Folder and Rename refuse as standard (#1281).
        return folders.FirstOrDefault(f => f.Kind == SpecialFolderKind.Archive && f.IsOwnStandard != false)
            ?? folders.FirstOrDefault(f => f.Kind == SpecialFolderKind.Archive);
    }

    /// <summary>True when the given account currently has a resolvable Archive folder.</summary>
    public bool HasArchiveFolder(Guid accountId) => ResolveArchiveFolder(accountId) != null;

    internal static string NoArchiveFolderText => Strings.MainVm_NoArchiveFolder;

    internal static string AlreadyArchivedText => Strings.MainVm_AlreadyArchived;

    /// <summary>
    /// Why Move to Archive in a message window would do nothing for <paramref name="message"/>, or null
    /// when it can be archived (#1010). The window closes after archiving, as it does after Delete, so it
    /// asks first: closing it for a move that never happens would lose the user's place for nothing.
    /// </summary>
    internal string? ArchiveRefusalFor(MailMessageSummary message)
    {
        if (IsOutboxRow(message)) return OutboxRowHint;   // as the main window's Archive says
        if (ResolveArchiveFolder(message.AccountId) is not { } dest) return NoArchiveFolderText;
        return dest.FullName.Equals(message.FolderName, StringComparison.OrdinalIgnoreCase) ? AlreadyArchivedText : null;
    }

    /// <summary>
    /// Sets (or clears, when <paramref name="fullName"/> is null/empty) the per-account Archive folder
    /// and persists it to accounts.json. Invoked from the folder tree's Set / Use-automatic Archive
    /// commands. There is deliberately no global archive folder — this is per account.
    /// </summary>
    /// <returns>
    /// The reload of the All Archive list when that aggregate is on screen, so a caller (or a test)
    /// can await it; an already-completed task otherwise.
    /// </returns>
    public Task SetArchiveFolderAsync(Guid accountId, string? fullName)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account == null) return Task.CompletedTask;
        account.ArchiveFolderFullName = string.IsNullOrEmpty(fullName) ? null : fullName;
        _accountService.SaveAccounts([.. Accounts]);

        // All Archive is the one aggregate whose membership a user action can change. Its list was
        // resolved against the old destination, while OnFolderSynced starts filtering on the new
        // one immediately — so without this reload a later sync would append the new archive's
        // messages alongside the old archive's, showing both at once. Reachable via the folder
        // tree's context menu, which acts on the right-clicked node rather than on the selection
        // and so leaves All Archive selected.
        return string.Equals(SelectedFolder?.FullName, AllArchiveFolder.FullName, StringComparison.Ordinal)
            ? FetchVirtualAsync(SelectedFolder!)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Moves the given messages to each account's Archive folder (issue #318). Mirrors the optimistic
    /// UI of <see cref="DeleteMessagesAsync"/> — messages vanish immediately, focus lands on the next
    /// item — but the server operation is a move (like <see cref="MoveSelectedMessagesToFolderAsync"/>),
    /// so folder counts are reconciled via <see cref="ScheduleFolderCountRefresh"/> and the account
    /// unread total is left untouched (archived mail still belongs to the account). Messages are
    /// grouped by (account, source folder) so a single call on a From/To/conversation group archives
    /// the whole group across every account it spans. Messages already in their Archive folder are
    /// skipped; messages whose account has no Archive folder are left in place and surface guidance.
    /// </summary>
    public async Task ArchiveMessagesAsync(IReadOnlyList<MailMessageSummary> toArchive)
    {
        if (toArchive.Count == 0) return;

        // Build the per-group plan up front so we only touch messages we can actually archive.
        var plan = new List<((Guid AccountId, string FolderName) Key, List<MailMessageSummary> Group, List<string> Ids, MailFolderModel Dest)>();
        bool anyMissingArchive = false;
        foreach (var (key, group, ids) in BatchesOf(toArchive))
        {
            var dest = ResolveArchiveFolder(key.AccountId);
            if (dest == null) { anyMissingArchive = true; continue; }
            // Already in the archive folder → nothing to do.
            if (dest.FullName.Equals(key.FolderName, StringComparison.OrdinalIgnoreCase)) continue;
            plan.Add((key, group, ids, dest));
        }

        if (plan.Count == 0)
        {
            if (anyMissingArchive)
                // Setup guidance stays a Result (not MessageAction): if archive silently did nothing,
                // the user must hear why even if delete/archive chatter is turned off.
                SetStatus(NoArchiveFolderText, AnnouncementCategory.Result);
            return;
        }

        var actionable = plan.SelectMany(p => p.Group).ToList();
        var minIdx = actionable.Min(m => Messages.IndexOf(m));
        SetStatus(StringsHelper.Count(actionable.Count, Strings.MainVm_Archiving_One, Strings.MainVm_Archiving_Other),
            actionable.Count == 1 ? AnnouncementCategory.Silent : AnnouncementCategory.MessageAction);
        IsBusy        = true;
        var keep = SelectionToKeep(actionable);
        var pageCloses = IsMessageOpen;
        var focusList = pageCloses && IsReadingHere() && (LeavesTheListAsItIs(actionable) || LeavesNoRow(actionable));
        MessageDetail = null;
        IsMessageOpen = false;
        CloseTabsOf(actionable, pageCloses);

        // ── Step 1: Remove from UI immediately (same optimistic pattern as delete) ──
        // Focus lands on the surviving row before anything leaves the list, for the reason set out
        // in LandFocusBeforeRemoval (issue #667).
        var landed = LandFocusBeforeRemoval(actionable, keep: keep);

        foreach (var msg in actionable)
            Messages.Remove(msg);

        // Drop from _rawMessages too so a filter/search re-apply before the next sync can't
        // resurrect an archived message (delete does the same).
        var actionableKeys = new HashSet<(string, Guid, string)>(
            actionable.Select(m => (m.MessageId, m.AccountId, m.FolderName)));
        _rawMessages.RemoveAll(m => actionableKeys.Contains((m.MessageId, m.AccountId, m.FolderName)));

        RebuildActiveGroupView();

        if (ViewMode == ViewMode.Messages && Messages.Count > 0)
        {
            // Fallback for when LandFocusBeforeRemoval could not land, exactly as in delete —
            // including not re-asking for focus when it did land.
            if (landed == null || !Messages.Contains(landed))
            {
                var landIdx = Math.Max(0, Math.Min(minIdx, Messages.Count - 1));
                SelectedMessage = keep ?? Messages[landIdx];
                MessageListFocusRequested?.Invoke();
            }
        }
        else
        {
            // From/To/Conversations focus is handled by the caller's LandOn*AfterRebuild. Clearing
            // SelectedMessage keeps HasSelectedMessage=false so the global Archive/Delete hotkeys
            // don't steal the next keypress and act on a single message. (Same rationale as delete.)
            SelectedMessage = null;
        }

        if (focusList) MessagePanelFocusRequested?.Invoke(false);

        // ── Step 2: IMAP move + local store cleanup ──
        var affectedFolders = new List<(Guid AccountId, MailFolderModel Folder)>();
        try
        {
            // Own token per archive (same rationale as delete/move) — a follow-up action no longer
            // cancels this archive's in-flight IMAP work. Cancels only at app shutdown. (#311)
            using var actionCts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
            var ct = actionCts.Token;

            foreach (var (key, _, uids, dest) in plan)
            {
                if (_cachedFolders.TryGetValue(key.AccountId, out var acctFolders))
                {
                    var sourceFolder = acctFolders.FirstOrDefault(f =>
                        f.FullName.Equals(key.FolderName, StringComparison.OrdinalIgnoreCase));
                    if (sourceFolder != null)
                        affectedFolders.Add((key.AccountId, sourceFolder));
                }

                await _imap.MoveMessagesAsync(
                    key.AccountId, key.FolderName, uids, dest.FullName, ct);

                if (!OnlineMode)
                    await _localStore.DeleteSummariesAsync(key.AccountId, key.FolderName, uids);
            }

            // Archiving an unread message changes the source and destination folder counts; refresh
            // after the move lands (only when an unread message actually moved). The account unread
            // total is unchanged — the message is still in the account, just a different folder.
            if (actionable.Any(m => !m.IsRead))
                foreach (var acctId in actionable.Select(m => m.AccountId).Distinct())
                    ScheduleFolderCountRefresh(acctId);

            _sounds?.Play(SoundEvent.MessageArchived);
            var count = actionable.Count;
            if (count == 1 && Messages.Count > 0)
                // Self-evident, same as a single delete (issue #667): the row has gone and the next
                // one has just been read. Status bar only.
                SetStatusSilently(StringsHelper.Count(1, Strings.MainVm_Archived_One, Strings.MainVm_Archived_Other));
            else
                SetStatus(StringsHelper.Count(count, Strings.MainVm_Archived_One, Strings.MainVm_Archived_Other),
                    AnnouncementCategory.MessageAction);
        }
        catch (OperationCanceledException)
        {
            SetStatus(Strings.MainVm_ArchiveCancelled, AnnouncementCategory.MessageAction);
        }
        catch (Exception ex)
        {
            // Kept as a Result (not MessageAction) so the failure is heard even if archive chatter is off.
            SetStatus(Strings.MainVm_ArchiveMayNotHaveCompleted, AnnouncementCategory.Result);
            _sounds?.Play(SoundEvent.ActionFailed);
            LogService.Log("ArchiveMessages", ex);

            // Reconcile the affected source folders with server state after a short delay.
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                foreach (var (accountId, folder) in affectedFolders)
                {
                    if (_bgSyncCts?.Token.IsCancellationRequested ?? true) break;
                    try
                    {
                        if (OnlineMode)
                            await _syncService.SyncOneFolderOnlineAsync(
                                Accounts.FirstOrDefault(a => a.Id == accountId) ?? Accounts.First(),
                                folder, CancellationToken.None);
                        else
                            await _syncService.SyncOneFolderAsync(
                                Accounts.FirstOrDefault(a => a.Id == accountId) ?? Accounts.First(),
                                folder, CancellationToken.None);
                    }
                    catch (Exception syncEx) { LogService.Log("Archive reconciliation sync failed", syncEx); }
                }
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ── Compose / accounts ───────────────────────────────────────────────────────

    public event Action<ComposeModel>? ComposeRequested;

    /// <summary>
    /// Raised before the compose window opens when forwarding a message that has attachments.
    /// The subscriber shows a selection dialog and returns the chosen subset, or null to cancel.
    /// When null (no subscriber), all attachments are included.
    /// </summary>
    public event Func<IReadOnlyList<AttachmentModel>, Task<IReadOnlyList<AttachmentModel>?>>? SelectAttachmentsForForwardRequested;
    public event Action? ManageAccountsRequested;
    public event Action? MessageListFocusRequested;

    /// <summary>
    /// Asks the View to put keyboard focus on the selected message row <em>synchronously</em>,
    /// before this method returns — unlike <see cref="MessageListFocusRequested"/>, which queues
    /// the focus move and lands it on a later dispatcher pass.
    ///
    /// <para>Raised only by <see cref="LandFocusBeforeRemoval"/>, and only for that purpose: the
    /// focused row must stop being a row that is about to be removed, and "later" is too late for
    /// that. See <see cref="LandFocusBeforeRemoval"/> for why (issue #667).</para>
    ///
    /// <para>Returns whether focus actually reached the row, so the caller knows whether it still
    /// needs the queued request as a fallback — and, just as importantly, knows when it must not
    /// ask again. (One subscriber, so the multicast return value is that subscriber's.)</para>
    /// </summary>
    public event Func<bool>? MessageListFocusNowRequested;
    public event EventHandler<(string Text, AnnouncementCategory Category)>? AnnouncementRequested;

    /// <summary>
    /// As <see cref="AnnouncementRequested"/>, but the View raises it without asking to interrupt
    /// speech. Used where the screen reader is likely to be reading something the person needs, such
    /// as the row an arrow key just reached (#923). A separate event
    /// rather than a flag on the first, which a great many tests and windows already take as it is.
    /// </summary>
    public event EventHandler<(string Text, AnnouncementCategory Category)>? QueuedAnnouncementRequested;

    public event EventHandler? RulesManagerRequested;
    public event EventHandler<MailRule>? CreateRuleFromMessageRequested;
    public event EventHandler? TutorialRequested;
    public event EventHandler? SoundTutorialRequested;
    public event EventHandler? AboutRequested;
    public event EventHandler? ReportBugRequested;

    /// <summary>Raised when the user asks to grant organization admin consent (#607). The View opens the
    /// AdminConsentWindow in response — the VM never opens windows.</summary>
    public event EventHandler? AdminConsentRequested;

    /// <summary>Raised when the user asks for the Connection Diagnostics window.</summary>
    public event EventHandler? ConnectionDiagnosticsRequested;

    /// <summary>
    /// Whether connection diagnostics are switched on. Drives the visibility of the Help menu item;
    /// the matching command is registered and unregistered alongside it so the command palette and
    /// the menu never disagree about whether the feature exists.
    /// </summary>
    [ObservableProperty]
    private bool _isConnectionDiagnosticsEnabled;

    /// <summary>
    /// Applies the ConnectionDiagnostics setting to the journal, the command registry and the menu.
    /// Called at startup and again whenever settings are saved, so the toggle takes effect without
    /// a restart — someone switching this on is troubleshooting a live problem.
    /// </summary>
    internal void ApplyConnectionDiagnosticsSetting(bool enabled)
    {
        IsConnectionDiagnosticsEnabled = enabled;
        ConnectionJournal.Enabled = enabled;

        if (enabled)
        {
            _commandRegistry.Register(new CommandDefinition(
                id: "help.connectionDiagnostics", category: Strings.Commands_CategoryHelp, title: Strings.MainVm_CmdConnectionDiagnostics,
                execute: () => ConnectionDiagnosticsRequested?.Invoke(this, EventArgs.Empty)));
        }
        else
        {
            _commandRegistry.Unregister("help.connectionDiagnostics");
        }
    }

    // One-time first-run offer to add a desktop shortcut (installed copies only). The View
    // shows the actual dialog and reports the answer back via ApplyDesktopShortcutChoice.
    public event EventHandler? DesktopShortcutOfferRequested;

    /// <summary>
    /// Raised when a Properties dialog should be shown. The View subscribes and
    /// shows a PropertiesWindow for it, through SafeModal.
    /// </summary>
    public event Action<PropertiesViewModel>? PropertiesRequested;

    /// <summary>
    /// Raises the desktop shortcut offer when it applies: running from a Velopack install,
    /// never asked before, and no shortcut already present. Called once per launch by the
    /// View after the main window has loaded.
    /// </summary>
    public void MaybeOfferDesktopShortcut()
    {
        if (!Helpers.VelopackRuntime.IsInstalled) return;
        var cfg = _configService.Load();
        if (cfg.DesktopShortcutPrompted) return;
        if (Helpers.DesktopShortcut.Exists())
        {
            cfg.DesktopShortcutPrompted = true;
            _configService.Save(cfg);
            return;
        }
        DesktopShortcutOfferRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Records the user's answer to the desktop shortcut offer and applies it.
    /// The offer is never repeated regardless of the answer; the choice stays editable
    /// in Settings → General.</summary>
    public void ApplyDesktopShortcutChoice(bool create)
    {
        if (create)
        {
            bool created;
            try
            {
                created = Helpers.DesktopShortcut.Create();
            }
            catch (Exception ex)
            {
                created = false;
                LogService.Debug($"Desktop shortcut: {ex.Message}");
            }
            // Create() can decline silently (no WScript.Shell class, unknown process path) —
            // only report what actually happened, and point at the retry path on failure.
            Announce(created
                ? Strings.MainVm_DesktopShortcutAdded
                : Strings.MainVm_DesktopShortcutFailed);
        }
        var cfg = _configService.Load();
        cfg.DesktopShortcutPrompted = true;
        _configService.Save(cfg);
    }

    /// <summary>
    /// A key press in the message list met its top or bottom (issue #923), where the selection
    /// doesn't move and so nothing else says so. Plays the "Reached the end of a list" sound when it
    /// can start at once; otherwise says "Top of list" or "Bottom of list". That covers sounds off or
    /// muted, a scheme with no sound for it (any scheme of the person's own made before this event
    /// existed), and another sound still playing or waiting. Never both: the sound is the cue when
    /// there is one. Said as a result, like "No unread messages below", and raised without asking to
    /// interrupt, so as not to cut off the screen reader reading the row a held arrow key has just reached.
    /// </summary>
    public void SignalListEdge(ListEdge edge)
    {
        if (edge == ListEdge.None) return;
        if (_sounds?.TryPlayNow(SoundEvent.ListEnd) == true) return;
        QueuedAnnouncementRequested?.Invoke(this,
            (edge == ListEdge.Top ? Strings.MainVm_TopOfList : Strings.MainVm_BottomOfList, AnnouncementCategory.Result));
    }

    private void Announce(string text, AnnouncementCategory category = AnnouncementCategory.Result)
    {
        if (!string.IsNullOrEmpty(text))
            AnnouncementRequested?.Invoke(this, (text, category));
    }

    // Pane indices from MainWindow.GetFocusedPaneIndex():
    //   0 = Toolbar, 1 = Account list, 2 = Folder tree,
    //   3 = Message list / conversation trees, 4 = Reading pane, 5 = Status bar
    // focusedFolder overrides SelectedFolder for pane 2: the folder tree's TreeView
    // updates its internal SelectedItem on arrow-key navigation but has no
    // SelectedItemChanged handler, so SelectedFolder lags until Enter commits it.
    // focusedMessage overrides what a message command would act on, which is what panes 3 and 4 show.
    public async Task ShowPropertiesAsync(int paneIndex, MailFolderModel? focusedFolder = null, MailMessageSummary? focusedMessage = null)
    {
        // pane 0 means toolbar or unknown focus (e.g. command palette has focus, or WPF
        // moved focus to the menu bar when Alt was pressed). Fall back to whichever
        // context item is most specifically selected so the command still does something
        // useful from the command palette or via Alt+Enter with menu-bar focus.
        focusedMessage ??= CurrentMessageTarget().One;
        if (paneIndex == 0)
        {
            if (focusedMessage != null)          paneIndex = 3;
            else if (SelectedFolder != null)     paneIndex = 2;
            else if (SelectedAccount != null)    paneIndex = 1;
            else return;
        }

        if ((paneIndex == 3 || paneIndex == 4) && focusedMessage is { } msg)
        {
            // Load detail if not already open (detail may already be in MessageDetail
            // when the reading pane is open for this message).
            var detail = LoadedDetailFor(msg) ?? await LoadDetailForPropertiesAsync(msg);

            var accountName = Accounts.FirstOrDefault(a => a.Id == msg.AccountId)?.AccountLabel
                              ?? Strings.MainVm_UnknownAccount;
            var (title, sections) = MessagePropertiesBuilder.Build(msg, detail, accountName);
            // Fetched only when the user asks for Full headers, so Properties opens without waiting
            // on the server. An Outbox row has not been sent and has no server copy to ask.
            Func<CancellationToken, Task<MessageHeaders>>? headersLoader = IsOutboxRow(msg)
                ? null
                : ct => _imap.GetRawHeadersAsync(msg.AccountId, msg.FolderName, msg.MessageId, ct);
            PropertiesRequested?.Invoke(new PropertiesViewModel(title, sections, rawHeadersLoader: headersLoader));
        }
        else if (paneIndex == 2 && (focusedFolder ?? SelectedFolder) is { } folder)
        {
            var accountName = Accounts.FirstOrDefault(a => a.Id == folder.AccountId)?.AccountLabel
                              ?? Strings.MainVm_UnknownAccount;
            var (title, sections) = FolderPropertiesBuilder.Build(folder, accountName);
            PropertiesRequested?.Invoke(new PropertiesViewModel(title, sections));
        }
        else if (paneIndex == 1 && SelectedAccount is { } acct)
        {
            var lastSync = _syncService.LastSyncedUtc(acct.Id);

            // Fetch cache statistics if not in --online mode.
            int cacheCount = 0;
            DateTimeOffset? oldestCached = null;
            string? syncWindow = null;

            if (!OnlineMode)
            {
                try
                {
                    cacheCount = await _localStore.CountSummariesAsync(acct.Id);
                    oldestCached = await _localStore.GetOldestMessageDateAsync(acct.Id);

                    var syncDays = _configService.Load().SyncDays;
                    syncWindow = syncDays == 0 ? Strings.MainVm_SyncWindowAll : StringsHelper.Format(Strings.MainVm_SyncWindowDays, syncDays);
                }
                catch (Exception ex)
                {
                    // On database errors, skip sync section.
                    LogService.Log("ShowProperties: cache stats failed", ex);
                }
            }

            var (title, sections) = AccountPropertiesBuilder.Build(acct, lastSync, cacheCount, oldestCached, syncWindow);
            PropertiesRequested?.Invoke(new PropertiesViewModel(title, sections));
        }
        // No-op for toolbar, status bar, or when nothing is selected.
    }

    [RelayCommand]
    private async Task Reply()
    {
        var detail = await DetailToAnswerAsync();
        if (detail == null) return;
        ReplyToMessage(detail, all: false);
    }

    /// <summary>
    /// Replies to <paramref name="detail"/>, or to everyone on it. Called directly for a message that is
    /// not in the list, such as an opened .eml file (#939).
    /// </summary>
    public void ReplyToMessage(MailMessageDetail detail, bool all)
    {
        var accountId = SendingAccountFor(detail);
        if (!all)
        {
            ComposeRequested?.Invoke(ComposeViewModel.CreateReply(detail, accountId));
            return;
        }
        var ownAddress = Accounts.FirstOrDefault(a => a.Id == accountId)?.Username ?? string.Empty;
        ComposeRequested?.Invoke(ComposeViewModel.CreateReplyAll(detail, accountId, ownAddress));
    }

    /// <summary>
    /// Reply or Reply All from a message window: to the window's own message, <paramref name="summary"/>.
    /// <paramref name="detail"/> is used if it is that message's; otherwise the detail is fetched now. A
    /// window keeps showing the previous message's detail until Next or Previous has loaded the new one,
    /// and for good if that load fails, so a detail that is not the summary's is the wrong message.
    /// <para>Neither <see cref="SelectedMessage"/> nor <see cref="MessageDetail"/> is touched. The window
    /// used to write its message into both and run <see cref="ReplyCommand"/>, which left that message in
    /// <see cref="MessageDetail"/> for every later message window to open showing (#1016), and let a
    /// conversation header selected in the list retarget the reply to the conversation's newest message
    /// rather than the one the window was on.</para>
    /// </summary>
    public async Task ReplyFromWindowAsync(MailMessageSummary? summary, MailMessageDetail? detail, bool all)
    {
        if (await WindowMessageDetailAsync(summary, detail) is { } target) ReplyToMessage(target, all);
    }

    /// <summary>Forward from a message window, on the same terms as <see cref="ReplyFromWindowAsync"/>.</summary>
    public async Task ForwardFromWindowAsync(MailMessageSummary? summary, MailMessageDetail? detail,
        Func<IReadOnlyList<AttachmentModel>, Task<IReadOnlyList<AttachmentModel>?>>? selectAttachments = null)
    {
        if (await WindowMessageDetailAsync(summary, detail) is { } target) await ForwardMessageAsync(target, selectAttachments);
    }

    private async Task<MailMessageDetail?> WindowMessageDetailAsync(MailMessageSummary? summary, MailMessageDetail? detail)
    {
        if (summary == null) return detail;
        if (detail != null && IsDetailOf(detail, summary)) return detail;
        return await EnsureDetailAsync(summary);
    }

    /// <summary>True when <paramref name="detail"/> is <paramref name="summary"/>'s message: same account,
    /// folder and id.</summary>
    internal static bool IsDetailOf(MailMessageDetail detail, MailMessageSummary summary) =>
        detail.MessageId  == summary.MessageId
        && detail.AccountId  == summary.AccountId
        && detail.FolderName == summary.FolderName;

    /// <summary>
    /// The account a reply or forward is sent from: the message's own, or for a message not in any
    /// account (an opened .eml file, #939) the default account, as a new message would use.
    /// </summary>
    private Guid SendingAccountFor(MailMessageSummary message)
    {
        if (!OpenedMessageService.IsOpenedMessage(message)) return message.AccountId;
        var account = Accounts.FirstOrDefault(a => a.IsDefault) ?? SelectedAccount ?? Accounts.FirstOrDefault();
        return account?.Id ?? message.AccountId;
    }

    [RelayCommand]
    private async Task ReplyAll()
    {
        var detail = await DetailToAnswerAsync();
        if (detail == null) return;
        ReplyToMessage(detail, all: true);
    }

    [RelayCommand]
    private async Task Forward()
    {
        var detail = await DetailToAnswerAsync();
        if (detail == null) return;
        await ForwardMessageAsync(detail);
    }

    /// <summary>
    /// Forwards <paramref name="detail"/>, asking which attachments to include. Called directly for a
    /// message that is not in the list, such as an opened .eml file (#939), whose window must not
    /// change the list's selection to reach it. <paramref name="selectAttachments"/> asks on behalf of the
    /// window Forward was pressed in; without it, <see cref="SelectAttachmentsForForwardRequested"/> asks.
    /// </summary>
    public async Task ForwardMessageAsync(MailMessageDetail detail,
        Func<IReadOnlyList<AttachmentModel>, Task<IReadOnlyList<AttachmentModel>?>>? selectAttachments = null)
    {
        var model = ComposeViewModel.CreateForward(detail, SendingAccountFor(detail));

        if (detail.Attachments.Count > 0)
        {
            // Ask the user which attachments to include (if anyone is listening).
            IReadOnlyList<AttachmentModel> selected;
            if ((selectAttachments ?? SelectAttachmentsForForwardRequested) is { } ask)
            {
                var result = await ask(detail.Attachments);
                if (result == null) return; // user cancelled
                selected = result;
            }
            else
            {
                // No subscriber (e.g. in tests): include all, matching the old behaviour.
                selected = detail.Attachments;
            }

            if (selected.Count > 0)
            {
                IsBusy = true;
                try
                {
                    int total = selected.Count;
                    int downloaded = 0;
                    int failed = 0;
                    int offlineFailures = 0;
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    for (int i = 0; i < selected.Count; i++)
                    {
                        var att = selected[i];
                        SetStatusAndAnnounce(DownloadingAttachmentText(i + 1, total), AnnouncementCategory.Status);
                        if (!att.IsLoaded && att.PartSpecifier != null)
                        {
                            try
                            {
                                att.Content = await _imap.DownloadAttachmentAsync(
                                    detail.AccountId, detail.FolderName, detail.MessageId,
                                    att.PartSpecifier, cts.Token);
                                downloaded++;
                            }
                            catch (OperationCanceledException)
                            {
                                failed += selected.Count - (i + 1);
                                break;
                            }
                            catch (Exception ex)
                            {
                                LogService.Log($"Forward: failed to download '{att.FileName}'", ex);
                                failed++;
                                if (ConnectionFailure.IsConnectionFailure(ex, CancellationToken.None))
                                    offlineFailures++;
                                else
                                    NoteFetchReachable(detail.AccountId, null, "attachment-download-refused");
                            }
                        }
                        else if (att.IsLoaded)
                        {
                            downloaded++;
                        }
                        else
                        {
                            LogService.Log($"Forward: '{att.FileName}' has no PartSpecifier and no content.");
                            failed++;
                        }
                    }

                    if (failed > 0)
                    {
                        if (offlineFailures > 0)
                            NoteFetchUnreachable(detail.AccountId, null, "attachment-download-failed");
                        // Result, not Status: the outcome of the user's Forward, as Edit as New reports it (#1151).
                        SetStatusAndAnnounce(offlineFailures == failed
                            ? StringsHelper.Count(total, Strings.MainVm_AttachmentsIncludedOffline_One, Strings.MainVm_AttachmentsIncludedOffline_Other, downloaded)
                            : AttachmentsIncludedText(downloaded, total, failed));
                    }
                    else
                    {
                        SetStatusAndAnnounce(StringsHelper.Count(downloaded, Strings.MainVm_AttachmentsReady_One, Strings.MainVm_AttachmentsReady_Other),
                            AnnouncementCategory.Status);
                    }

                    model.Attachments = selected.Where(a => a.IsLoaded).ToList();
                }
                finally
                {
                    IsBusy = false;
                    StatusText = string.Empty;
                }
            }
        }

        ComposeRequested?.Invoke(model);
    }

    /// <summary>
    /// Opens a new message for a <c>mailto:</c> link in <paramref name="source"/>: activated, or chosen
    /// from the link menu (issue #671). Handing the link to the OS instead would open whichever mail
    /// client is registered, which for most people is not this one, and would pass on every field the
    /// sender wrote into it. Only the address and a subject are carried
    /// (<see cref="Helpers.MailtoLink"/>): the subject is shown in the compose window, where the user
    /// sees it before anything is sent. The body, cc, bcc and the rest come from message content,
    /// which does not get to write the user's mail.
    /// <para>
    /// It is sent from the account <paramref name="source"/> came to, chosen as for a reply
    /// (<see cref="SendingAccountFor"/>, which also covers an opened .eml file). An unsubscribe link
    /// answered from another of the user's addresses is ignored by the list, and the main window's
    /// selected account is not that message's when a message window is open on another account
    /// (#1196 review). Only with no message at all does the selected account send.
    /// </para>
    /// </summary>
    /// <returns>Whether a compose window was asked for, so a link that opens nothing says so.</returns>
    public bool ComposeFromLink(Helpers.MailtoRequest request, MailMessageSummary? source)
    {
        ArgumentNullException.ThrowIfNull(request);
        // No message, no account to send from: the link says it could not open rather than send from
        // some other account (#1196 review).
        if (source is null || string.IsNullOrWhiteSpace(request.Address) || ComposeRequested is not { } compose) return false;

        compose(new ComposeModel
        {
            Kind      = ComposeKind.NewMessage,
            AccountId = SendingAccountFor(source),
            To        = request.Address,
            Subject   = request.Subject ?? string.Empty,
        });
        return true;
    }

    /// <summary>Cached detail for the Properties dialog, repaired first so the From row shows a real
    /// address rather than the display name the summary carries (issue #636).</summary>
    private async Task<MailMessageDetail?> LoadDetailForPropertiesAsync(MailMessageSummary msg)
    {
        var detail = await _localStore.LoadDetailAsync(msg.AccountId, msg.FolderName, msg.MessageId);
        if (detail == null) return null;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        return await RepairMissingFromAddressAsync(detail, background: false, cts.Token);
    }

    /// <summary>Fills the sender's address back into a cache-served detail that has only a display
    /// name (issue #636). See <see cref="DetailFromAddressRepair"/>.</summary>
    private Task<MailMessageDetail> RepairMissingFromAddressAsync(
        MailMessageDetail detail, bool background, CancellationToken ct) =>
        DetailFromAddressRepair.RepairAsync(detail, _localStore, _imap, background, ct);

    /// <summary>
    /// <see cref="MessageDetail"/>, but only if it is <paramref name="summary"/>'s own detail.
    /// <para>
    /// <see cref="MessageDetail"/> is not always the selected message. In Window mode nothing loads it
    /// on selection; a message window writes its own message into it before Reply, Reply All, Forward
    /// and the attachment commands, and it then stays there while the user moves on in the list.
    /// Checking <see cref="SelectedMessage"/> against the summary instead, as opening a message window
    /// once did, therefore matched every message the user went on to open, and each one opened showing
    /// the message they had replied to, until QuickMail was restarted (#1016).
    /// </para>
    /// </summary>
    public MailMessageDetail? LoadedDetailFor(MailMessageSummary summary) =>
        MessageDetail is { } detail && IsDetailOf(detail, summary) ? detail : null;

    // Returns MessageDetail if already loaded for the message, otherwise fetches it (cache then IMAP) so compose can always proceed.
    // Deliberately bypasses SelectMessageCommand to avoid concurrent-execution
    // guards on that command and to avoid opening the reading pane as a side-effect.
    private async Task<MailMessageDetail?> EnsureDetailAsync(MailMessageSummary summary)
    {
        if (IsOutboxRow(summary))
        {
            SetStatus(OutboxRowHint, AnnouncementCategory.Result);
            return null;
        }

        // Fast path: detail already loaded for this exact message.
        if (LoadedDetailFor(summary) is { } loaded)
            return loaded;

        // Ensure the correct account is active (important in All-Mail view).
        if (SelectedAccount?.Id != summary.AccountId)
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == summary.AccountId) ?? SelectedAccount;
        if (SelectedAccount == null) return null;

        // Load from local cache first, fall back to IMAP — in two scopes, so a store failure
        // (--online mode) falls through to the server instead of skipping it (#637).
        MailMessageDetail? detail = null;
        try
        {
            detail = await _localStore.LoadDetailAsync(
                summary.AccountId, summary.FolderName, summary.MessageId);
        }
        catch (Exception ex)
        {
            LogService.Log("EnsureDetail: local store unavailable — falling back to the server", ex);
        }

        try
        {
            if (detail == null)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    detail = await _imap.GetMessageDetailAsync(
                        summary.AccountId, summary.FolderName, summary.MessageId, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    // A bound on the wait, not a verdict on the network: a large message on a thin link.
                    StatusText = Strings.MainVm_MessageTooSlow;
                    return null;
                }
                catch (Exception ex)
                {
                    NoteFetchOutcome(summary.AccountId, null, ex, "message-load-failed");
                    // Callers (Reply, Forward…) do nothing on null, so the user has to hear why here.
                    StatusText = OfflineOrErrorStatus(ex,
                        () => Strings.MainVm_MessageNotOffline,
                        () => StringsHelper.Format(Strings.MainVm_FailedToLoadMessage, ex.Message), CancellationToken.None);
                    LogService.Log("EnsureDetail", ex);
                    return null;
                }
                NoteFetchReachable(summary.AccountId, null, "message-loaded");
                _localStore.UpsertDetailAsync(detail).LogFaults("local store: upsert detail");
            }
            else
            {
                using var repairCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                detail = await RepairMissingFromAddressAsync(detail, background: false, repairCts.Token);
            }

            return detail;
        }
        catch (Exception ex)
        {
            LogService.Log("EnsureDetail", ex);
            return null;
        }
    }

    [RelayCommand]
    private void NewMessage() => NewMessageFrom(SelectedAccount?.Id);

    /// <summary>
    /// Starts a blank message from the account the main window would choose with that account's folder
    /// selected: the default account, else <paramref name="contextAccountId"/>, else the selected
    /// account, else the first. Ctrl+N in a message window or a new message window passes its own
    /// message's account (#1350); an opened .eml file's reserved id matches no account and falls through.
    /// </summary>
    public void NewMessageFrom(Guid? contextAccountId)
    {
        var account = NewMessageAccount(Accounts, contextAccountId, SelectedAccount);
        if (account == null) return;
        ComposeRequested?.Invoke(new ComposeModel { AccountId = account.Id });
    }

    /// <summary>
    /// A compose window removed a draft copy from the server (#1349): the auto-saved copy of a
    /// message the user discarded, or an older draft a newer copy replaced. Its cached row goes too,
    /// so a later look at Drafts from the cache does not show it. A row on screen leaves at the next
    /// refresh of the folder, as any message deleted elsewhere does.
    /// </summary>
    public async Task ForgetRemovedDraftAsync(Guid accountId, string folderName, string messageId)
    {
        if (OnlineMode) return;
        await _localStore.DeleteSummariesAsync(accountId, folderName, [messageId]);
    }

    /// <summary>The account a new message is sent from; see <see cref="NewMessageFrom"/>.</summary>
    internal static AccountModel? NewMessageAccount(IEnumerable<AccountModel> accounts, Guid? contextAccountId,
        AccountModel? selectedAccount)
    {
        var list = accounts as IList<AccountModel> ?? accounts.ToList();
        return list.FirstOrDefault(a => a.IsDefault)
               ?? (contextAccountId is { } id ? list.FirstOrDefault(a => a.Id == id) : null)
               ?? selectedAccount
               ?? list.FirstOrDefault();
    }

    [RelayCommand]
    private void OpenRulesManager()
    {
        RulesManagerRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanCreateRuleFromMessage))]
    private void CreateRuleFromMessage()
    {
        // On a group header the rule comes from its newest message, the same one Reply answers.
        if (MessageToAnswer() is not { } source) return;

        CreateRuleFromMessageRequested?.Invoke(this, RuleTemplateFor(source));
    }

    /// <summary>
    /// Create Rule from Message for a message the main window's selection is not on: the one open in a
    /// message window, which has its own Prev/Next. The same template as the command, and the same refusal
    /// on a shared mailbox's message (#678). The refusal is announced synchronously, so the caller can point
    /// it at its own window; the status bar gets it silently, since the status bar's own announcement is
    /// debounced onto the main window, which is not where the user is. Returns null when there is no rule to start.
    /// </summary>
    public MailRule? RuleTemplateForOpenMessage(MailMessageSummary? message)
    {
        if (message is null) return null;
        if (ResolveAccountById(message.AccountId) is { IsShared: true } shared)
        {
            var why = StringsHelper.Format(Strings.MainVm_SharedMailboxRules, shared.AccountLabel);
            SetStatusSilently(why);
            Announce(why, AnnouncementCategory.Result);
            return null;
        }
        return RuleTemplateFor(message);
    }

    /// <summary>The account the Rules Manager opens on from a message window: the message's own, unless shared.</summary>
    public Guid? RulesAccountContextFor(MailMessageSummary? message) =>
        message is not null && ResolveAccountById(message.AccountId) is not { IsShared: true }
            ? message.AccountId
            : RulesAccountContext;

    /// <summary>The template for <paramref name="source"/>, leaving its own mailbox's addresses out of Sent to.</summary>
    private MailRule RuleTemplateFor(MailMessageSummary source)
        => RuleTemplateFrom(source,
            ResolveAccountById(source.AccountId) is { } account ? ComposeViewModel.OwnAddresses([account]) : null);

    internal static MailRule RuleTemplateFrom(MailMessageSummary source, IReadOnlyCollection<string>? ownAddresses = null)
    {
        // The subject comes across so it is there to switch on, but the condition starts OFF (#665):
        // "Rule for <sender>" that also has to match one exact subject line matches, in practice, the
        // single thread it was made from. The editor shows it in a cleared checkbox, one keystroke
        // from being part of the rule, rather than silently ANDing it with the sender.
        //
        // The sender goes in BOTH sender conditions, with one switched on:
        // - From addresses gets the sender's address, switched ON, wherever the row has one (#803). The display
        //   name alone matches every sender using that name, a phisher calling themselves "PayPal" included, and
        //   since #801 a Microsoft row's From is the name alone. From addresses, not Sender contains, because it
        //   is the condition for addresses: it maps to an Exchange server rule's sender addresses, and a From
        //   header naming several mailboxes, rare as that is, lists them all there in plain sight rather than
        //   choosing for the user.
        // - Sender contains gets the display name (the address, for a sender with none), switched OFF: the name is
        //   the sender's own text and changes with their mail program, so requiring it too would quietly stop the
        //   rule matching their mail. Switching it on is one keystroke, for a rule that wants both.
        // - With no address yet (a row cached before FromEmail and not yet backfilled), Sender contains holds the
        //   name and is the condition switched on, as this proposed before.
        // The rule is written in the shape the editor saves that combination in (see
        // ServerRuleEditorViewModel.ToClientRule), so it reads back like any saved rule and means the same thing
        // if it is ever run as it stands. The rule's name keeps the display name, which is how the user knows
        // the sender, or the address for a sender with no name. With no sender at all it is left empty, as for
        // New Rule, so the editor asks for a name rather than saving "Rule for " (review of #858).
        var addresses = (source.FromEmail ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var sender = string.IsNullOrWhiteSpace(source.From) ? addresses.FirstOrDefault() : source.From.Trim();

        var rule = new MailRule
        {
            Name = sender is null ? string.Empty : StringsHelper.Format(Strings.MainVm_RuleFor, sender),
            SenderContains = sender,
            UseSenderCondition = addresses.Count == 0 && sender is not null,
            SubjectContains = string.IsNullOrWhiteSpace(source.Subject) ? null : source.Subject,
            UseSubjectCondition = false,
            AccountId = source.AccountId,
        };
        if (addresses.Count > 0)
        {
            rule.UseFromCondition = true;
            rule.FromContains = addresses[0];
            rule.FromAddresses = addresses;
        }
        else
        {
            // Sender contains is the live condition, so the old field mirrors it, as a saved rule's does.
            rule.UseFromCondition = sender is not null;
            rule.FromContains = sender;
        }

        // Who the message was sent to, To and Cc, in Sent to — switched OFF, as the subject is: the rule is still
        // "Rule for <sender>" until the user turns it on, and since any one of the addresses is enough, a list
        // holding everyone the message went to is one to trim before it is turned on, not after (#1065 follow-up).
        // The mailbox's own address is left out (review of #1067): nearly every message in it is sent there, so a
        // list holding it, turned on untrimmed, would match almost all the mail. Another account's address stays,
        // since mail forwarded from that account is a reason to want it. Addresses alone, as the editor saves them.
        var exclude = new HashSet<string>(ownAddresses ?? [], StringComparer.OrdinalIgnoreCase);
        var recipients = RecipientAddresses(source.To)
            .Concat(RecipientAddresses(source.Cc))
            .Where(a => !exclude.Contains(a))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        rule.UseToCondition = false;
        rule.ToContains = recipients.FirstOrDefault();
        rule.SentToAddresses = recipients.Count > 1 ? recipients : null;
        return rule;
    }

    /// <summary>
    /// The real addresses on a To or Cc line. An IMAP or POP3 row's line is a header MimeKit wrote, so it parses
    /// exactly, groups included. A Graph row's names are not quoted, so "Ford, Kelly &lt;k@x&gt;" does not parse as
    /// one recipient; the editor's own splitter reads it instead. Either way only an entry that is a valid address on
    /// its own is kept: the piece of a name before a comma, a group's label, or a run swallowed by an unclosed quote
    /// is not a recipient and would only put text in the box that the user never typed.
    /// </summary>
    private static List<string> RecipientAddresses(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return [];
        var candidates = MimeKit.InternetAddressList.TryParse(line, out var list)
            ? list.Mailboxes.Select(m => m.Address)
            : RuleRecipient.ParseList(line).Select(r => r.Address);
        return candidates
            .Select(a => a?.Trim() ?? string.Empty)
            // A bare address and nothing else: TryNormalize also accepts "Name <addr>" and hands back the address,
            // which here would mean a swallowed run of text had been taken for one recipient.
            .Where(a => EmailAddressValidator.TryNormalize(a, out var bare)
                        && string.Equals(bare, a, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>True when the currently selected folder is a Drafts folder.</summary>
    public bool IsSelectedFolderDrafts =>
        SelectedFolder != null &&
        (SelectedFolder.Kind == SpecialFolderKind.Drafts ||
         string.Equals(SelectedFolder.FullName, AllDraftsFolder.FullName, StringComparison.Ordinal));

    /// <summary>
    /// The pictures sent inside <paramref name="detail"/>, for the reading pane (#729). Fetched
    /// through the account's mail service and cached; a failure leaves them out.
    /// </summary>
    public Task<IReadOnlyDictionary<string, AttachmentModel>> LoadEmbeddedPicturesAsync(MailMessageDetail detail) =>
        EmbeddedPictureLoader.LoadAsync(_imap, detail);

    /// <summary>
    /// The pictures a draft, or a message being edited as new (#1151), shows: its HTML's &lt;img&gt;
    /// tags, and for a Markdown draft the images in its Markdown source, which is what its text part holds.
    /// </summary>
    private static HashSet<string> DraftPictureIds(MailMessageDetail detail)
    {
        var ids = Helpers.InlineImages.ReferencedContentIds(detail.HtmlBody);
        if (detail.DraftComposeMode == ComposeMode.Markdown)
            ids.UnionWith(Helpers.InlineImages.ReferencedInMarkdown(detail.PlainTextBody));
        return ids;
    }

    /// <summary>
    /// Whether opening <paramref name="target"/> in a window means compose, since it is a draft or in the Outbox.
    /// It goes by the message's own folder: opened in compose, any other message would be taken for the server
    /// copy of a draft, which saving or sending it removes (#1469). The folder that is open can't say, with a
    /// message in a tab, or while its list still shows the last folder's rows. A draft listed anywhere but a
    /// Drafts folder, All Mail say, opens to read.
    /// </summary>
    internal bool ReopensInCompose(MessageTarget target) =>
        target.One is { } message
        && (IsOutboxRow(message) || (IsDraft(message) && (target.IsOpenMessage || IsSelectedFolderDrafts)));

    /// <summary>True when <paramref name="message"/> is in a Drafts folder. The open folder counts for its own rows
    /// even if the folder list isn't known yet.</summary>
    private bool IsDraft(MailMessageSummary message) =>
        CachedFolder(message.AccountId, message.FolderName)?.Kind == SpecialFolderKind.Drafts
        || (SelectedFolder is { Kind: SpecialFolderKind.Drafts } open && open.AccountId == message.AccountId
            && string.Equals(open.FullName, message.FolderName, StringComparison.Ordinal));

    /// <summary>Opens a draft, or an Outbox item, in compose.</summary>
    internal Task ReopenInComposeAsync(MailMessageSummary message) =>
        IsOutboxRow(message) ? OpenOutboxItemCommand.ExecuteAsync(message) : OpenDraftCommand.ExecuteAsync(message);

    /// <summary>Opens <paramref name="summary"/>, a draft, in compose. Refuses any other message, since compose
    /// deletes the message it was opened from.</summary>
    [RelayCommand]
    private async Task OpenDraftAsync(MailMessageSummary? summary)
    {
        if (summary == null || SelectedAccount == null) return;
        if (!IsDraft(summary))
        {
            SetStatus(Strings.MainVm_MessageNotADraft, AnnouncementCategory.Result);
            return;
        }

        IsBusy = true;
        StatusText = Strings.MainVm_OpeningDraft;
        try
        {
            ReplaceCts(ref _messageLoadCts, out var ct);

            // Always fetch drafts from IMAP — skip the local cache so the compose-mode
            // header and the latest autosaved body are read directly from the server.
            var detail = await _imap.GetMessageDetailAsync(
                summary.AccountId, summary.FolderName, summary.MessageId, ct);

            var model = ComposeFromMessage(detail, ComposeKind.EditDraft, summary.AccountId);
            model.DraftMessageId  = summary.MessageId;
            model.DraftFolderName = summary.FolderName;

            // Eagerly hydrate attachment bytes so ComposeWindow can re-send them. A draft keeps an
            // attachment that would not download, as it always has, rather than dropping it unasked.
            await LoadAttachmentsAsync(detail, "OpenDraft", ct);
            model.Attachments = detail.Attachments;
            model.InlineImages = await FetchComposedPicturesAsync(detail, ct);

            StatusText = string.Empty;
            ComposeRequested?.Invoke(model);
        }
        catch (OperationCanceledException)
        {
            StatusText = Strings.MainVm_DraftLoadCancelled;
        }
        catch (Exception ex)
        {
            StatusText = StringsHelper.Format(Strings.MainVm_FailedToOpenDraft, ex.Message);
            LogService.Log("OpenDraft", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ── Edit as New Message, and .eml files marked X-Unsent (#1151) ───────────

    /// <summary>
    /// The compose model for a message's own content: its recipients, subject and body, in the format it
    /// was written in. The one conversion behind reopening a draft and Edit as New Message; attachments
    /// and pictures are added by the caller, since only it knows whether it may wait for them.
    /// <para>A draft opens in the mode QuickMail saved it in. Any other message opens in the mode QuickMail
    /// wrote it in, if it did, otherwise in HTML when it has an HTML body and in plain text when not.</para>
    /// </summary>
    internal static ComposeModel ComposeFromMessage(MailMessageDetail detail, ComposeKind kind, Guid accountId)
    {
        var mode = kind == ComposeKind.EditDraft || detail.DraftComposeMode != ComposeMode.PlainText
            ? detail.DraftComposeMode
            : string.IsNullOrWhiteSpace(detail.HtmlBody) ? ComposeMode.PlainText : ComposeMode.Html;
        return new ComposeModel
        {
            Kind      = kind,
            AccountId = accountId,
            To        = detail.To,
            Cc        = detail.Cc,
            Bcc       = detail.Bcc,
            // The backends store a message with no subject as "(no subject)"; that is a label, not a
            // subject, and sent on it would become one.
            Subject   = SubjectText.IsNone(detail.Subject) ? string.Empty : detail.Subject,
            Body      = detail.PlainTextBody,
            Mode      = mode,
            HtmlBody  = mode == ComposeMode.Html ? detail.HtmlBody : null,
        };
    }

    /// <summary>
    /// Downloads every attachment of <paramref name="detail"/> not already loaded, through the mail
    /// service its account is routed to (an opened .eml file's included). Returns how many could not
    /// be downloaded; each failure is logged. Cancellation is not a failure: it is thrown.
    /// </summary>
    private async Task<int> LoadAttachmentsAsync(MailMessageDetail detail, string logContext, CancellationToken ct)
    {
        var failed = 0;
        foreach (var att in detail.Attachments)
        {
            if (att.IsLoaded) continue;
            if (att.PartSpecifier == null) { failed++; continue; }
            try
            {
                att.Content = await _imap.DownloadAttachmentAsync(
                    detail.AccountId, detail.FolderName, detail.MessageId, att.PartSpecifier, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                LogService.Log($"{logContext}: failed to download attachment '{att.FileName}'", ex);
                failed++;
            }
        }
        return failed;
    }

    /// <summary>
    /// The pictures in <paramref name="detail"/>'s body (#729), which are not attachments and which the
    /// detail does not list: read the ones its body refers to out of the stored message.
    /// </summary>
    private Task<List<AttachmentModel>> FetchComposedPicturesAsync(MailMessageDetail detail, CancellationToken ct) =>
        Helpers.InlineImages.FetchAsync(_imap, detail.AccountId, detail.FolderName, detail.MessageId,
            DraftPictureIds(detail), ct: ct);

    /// <summary>
    /// The account whose address is the message's From, if there is one (#1151): a message the user wrote
    /// goes out again from the account that wrote it. Null when none matches, which is the usual case for
    /// a file handed over by another program, since such files usually have no From at all.
    /// </summary>
    internal static AccountModel? AccountMatchingFrom(string? from, IReadOnlyList<AccountModel> accounts)
    {
        foreach (var address in RecipientAddresses(from))
        {
            var match = accounts.FirstOrDefault(a =>
                ComposeViewModel.OwnAddresses([a]).Contains(address));
            if (match != null) return match;
        }
        return null;
    }

    /// <summary>
    /// The account a message started from <paramref name="message"/> goes out from: the account whose
    /// address is its From, otherwise the account a forward of it would use, which is the message's own
    /// account, or for an opened .eml file (in no account) the default one. Outlook does the same.
    /// </summary>
    private Guid EditAsNewAccountFor(MailMessageSummary message) =>
        AccountMatchingFrom(message.From, Accounts)?.Id ?? SendingAccountFor(message);

    /// <summary>
    /// Edit as New Message (#1151), on the message Forward acts on.
    /// </summary>
    [RelayCommand]
    private async Task EditAsNewMessage()
    {
        if (MessageToAnswer() is not { } summary) return;
        if (await DetailForEditAsNewAsync(summary, shown: null) is { } detail)
            await EditAsNewMessageAsync(detail);
    }

    /// <summary>Edit as New Message from a message window, on the same terms as <see cref="ForwardFromWindowAsync"/>.</summary>
    public async Task EditAsNewFromWindowAsync(MailMessageSummary? summary, MailMessageDetail? detail)
    {
        var target = summary == null ? detail : await DetailForEditAsNewAsync(summary, detail);
        if (target != null) await EditAsNewMessageAsync(target);
    }

    /// <summary>
    /// True for a folder whose messages can carry Bcc recipients and are worth reading fresh from the server
    /// for Edit as New Message: Sent, Drafts and a server's Outbox. The local cache keeps no Bcc, and a
    /// draft's cached body can be older than its last save. Received mail never shows the reader its Bcc, so
    /// the cache serves there. (QuickMail's own Outbox rows are not server messages; they are refused.)
    /// </summary>
    internal static bool ReadsFreshForEditAsNew(MailFolderModel? folder) =>
        folder?.Kind is SpecialFolderKind.Sent or SpecialFolderKind.Drafts or SpecialFolderKind.Outbox;

    /// <summary>
    /// The detail Edit as New Message copies. For a message in Sent or Drafts it is read from the server, as
    /// reopening a draft does, so its Bcc and latest body come with it; if the server cannot be reached the
    /// copy on this computer is used instead. Anything else is the shown detail, or the cached one, or the
    /// server's, as for Forward. Outbox rows are refused with the usual hint.
    /// </summary>
    private async Task<MailMessageDetail?> DetailForEditAsNewAsync(MailMessageSummary summary, MailMessageDetail? shown)
    {
        var folder = _cachedFolders.TryGetValue(summary.AccountId, out var folders)
            ? folders.FirstOrDefault(f => string.Equals(f.FullName, summary.FolderName, StringComparison.Ordinal))
            : null;
        if (!IsOutboxRow(summary) && !OpenedMessageService.IsOpenedMessage(summary) && ReadsFreshForEditAsNew(folder))
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                return await _imap.GetMessageDetailAsync(summary.AccountId, summary.FolderName, summary.MessageId, cts.Token);
            }
            catch (Exception ex)
            {
                LogService.Log("EditAsNew: could not read the message from the server; using the copy on this computer", ex);
            }
        }
        return shown != null && IsDetailOf(shown, summary) ? shown : await EnsureDetailAsync(summary);
    }

    /// <summary>
    /// Opens a compose window holding a copy of <paramref name="detail"/>: the same recipients, subject,
    /// body, pictures and attachments, as a new message (#1151). Not a draft of anything: the original is
    /// left where it is, and Save Draft files a new draft, as for any new message. Nothing is sent; the
    /// user presses Send. Called directly for a message that is not in the list, such as an opened .eml file.
    /// </summary>
    public async Task EditAsNewMessageAsync(MailMessageDetail detail)
    {
        var model = ComposeFromMessage(detail, ComposeKind.EditAsNew, EditAsNewAccountFor(detail));

        // Each part has its own time limit, and running out of time opens the message with what did
        // arrive and says what is missing, as Forward does, rather than opening nothing.
        IsBusy = true;
        var problems = new List<string>();
        try
        {
            int failed;
            using (var attachmentsCts = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            {
                try { failed = await LoadAttachmentsAsync(detail, "EditAsNew", attachmentsCts.Token); }
                catch (OperationCanceledException) { failed = detail.Attachments.Count(a => !a.IsLoaded); }
            }
            // Copies, so the compose window's attachments are its own and not the shown message's.
            model.Attachments = detail.Attachments.Where(a => a.IsLoaded).Select(CopyOf).ToList();
            if (failed > 0)
            {
                var total = detail.Attachments.Count;
                problems.Add(AttachmentsIncludedText(total - failed, total, failed));
            }

            using var picturesCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { model.InlineImages = await FetchComposedPicturesAsync(detail, picturesCts.Token); }
            catch (OperationCanceledException)
            {
                LogService.Log("EditAsNew: the message's pictures took too long to download; opening without them");
                problems.Add(Strings.MainVm_PicturesNotDownloaded);
            }
        }
        finally
        {
            IsBusy = false;
        }

        if (problems.Count > 0)
            SetStatus(string.Join(" ", problems), AnnouncementCategory.Result);
        ComposeRequested?.Invoke(model);
    }

    /// <summary>"Downloading 2 of 3 attachments…" — said by Forward while it downloads attachment <paramref name="position"/>.</summary>
    internal static string DownloadingAttachmentText(int position, int total) =>
        StringsHelper.Count(total, Strings.MainVm_DownloadingAttachment_One, Strings.MainVm_DownloadingAttachment_Other, position);

    /// <summary>"2 of 3 attachments included (1 could not be downloaded)." — said by Forward and Edit as New.</summary>
    private static string AttachmentsIncludedText(int included, int total, int failed) =>
        StringsHelper.Count(total, Strings.MainVm_AttachmentsIncluded_One, Strings.MainVm_AttachmentsIncluded_Other, included, failed);

    private static AttachmentModel CopyOf(AttachmentModel a) => new()
    {
        FileName    = a.FileName,
        ContentType = a.ContentType,
        FileSize    = a.FileSize,
        Content     = a.Content,
        ContentId   = a.ContentId,
    };

    /// <summary>
    /// For the Empty Trash question: which folder will be emptied, for each account whose Trash sits
    /// inside another folder, such as "Clients/Trash" on a server that marks no Trash folder (#1211).
    /// Empty when every Trash is at the top level, so the usual question is unchanged. A lookup that
    /// fails or is slow adds nothing rather than holding up the question. Empty Trash itself uses
    /// TrashLookupsAsync and NestedTrashNote, as it needs the lookups too; this is their composition.
    /// </summary>
    internal async Task<string> NestedTrashNoteAsync(IReadOnlyList<AccountModel> accounts) =>
        NestedTrashNote(await TrashLookupsAsync(accounts));

    /// <summary>
    /// Each account's Trash, looked up afresh for the Empty Trash question: which accounts have none
    /// (left out of the question, #1289) and which keep it inside another folder (named). A lookup that
    /// fails or is slow gives null for that account rather than holding up the question.
    /// </summary>
    internal async Task<List<(AccountModel Account, TrashLookup? Lookup)>> TrashLookupsAsync(IReadOnlyList<AccountModel> accounts)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var lookups = accounts.Select(async a =>
        {
            try { return (Account: a, Lookup: (TrashLookup?)await _imap.FindTrashFolderAsync(a.Id, cts.Token)); }
            catch (Exception ex)
            {
                LogService.Debug($"EmptyTrash: Trash lookup for the question failed for {a.Id}: {ex.Message}");
                return (Account: a, Lookup: (TrashLookup?)null);
            }
        }).ToList();
        return [.. await Task.WhenAll(lookups)];
    }

    /// <summary>
    /// <see cref="TrashLookupsAsync"/> with each Trash's count as the server has it now, for the Empty
    /// Trash question (#1325): one connection and one folder list per account for both. A lookup that
    /// fails or is slow gives null for both; a count that fails gives null for the count alone, and
    /// the question falls back to the cached count for it, rather than being held up.
    /// </summary>
    internal async Task<List<(AccountModel Account, TrashLookup? Lookup, int? Count)>> TrashLookupsAndCountsAsync(
        IReadOnlyList<AccountModel> accounts)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var surveys = accounts.Select(async a =>
        {
            try
            {
                var (lookup, count) = await _imap.FindTrashFolderAndCountAsync(a.Id, cts.Token);
                return (Account: a, Lookup: (TrashLookup?)lookup, Count: count);
            }
            catch (Exception ex)
            {
                LogService.Debug($"EmptyTrash: Trash lookup for the question failed for {a.Id}: {ex.Message}");
                return (Account: a, Lookup: (TrashLookup?)null, Count: (int?)null);
            }
        }).ToList();
        return [.. await Task.WhenAll(surveys)];
    }

    /// <summary>
    /// What Empty Trash says, in place of its question, when every Trash it names is empty on its
    /// server: the accounts counted as the question counts them ("both accounts", "all 3 accounts").
    /// </summary>
    internal static string TrashAlreadyEmptyText(IReadOnlyList<string> accounts) => accounts.Count switch
    {
        1 => StringsHelper.Format(Strings.MainVm_TrashAlreadyEmptyOne, accounts[0]),
        2 => Strings.MainVm_TrashAlreadyEmptyBoth,
        _ => StringsHelper.Format(Strings.MainVm_TrashAlreadyEmptyAll, accounts.Count),
    };

    // A count from the cache or the rows on screen: 0 there means not known, not empty.
    private static int? NonZeroOrUnknown(int n) => n > 0 ? n : null;

    private static string NestedTrashNote(IReadOnlyList<(AccountModel Account, TrashLookup? Lookup)> lookups)
    {
        var withTrash = lookups.Where(r => r.Lookup?.AccountHasNoTrash != true).ToList();
        var nested = withTrash.Where(r => r.Lookup?.Folder is { IsNested: true }).ToList();
        if (nested.Count == 0) return string.Empty;
        if (withTrash.Count == 1)
            return "\n\n" + StringsHelper.Format(Strings.MainVm_TrashFolderIs, nested[0].Lookup!.Folder!.FullName);
        return "\n\n" + string.Join("\n", nested.Select(r => StringsHelper.Format(Strings.MainVm_TrashFolderForIs, r.Account.AccountLabel, r.Lookup!.Folder!.FullName)));
    }

    /// <summary>
    /// The Empty Trash question's first part: whose Trash will be emptied, and how many messages in
    /// each. Every account is named, so emptying from All Inboxes says it empties every account's
    /// Trash. A null count is one not known (no server answer, and a cache that counts at connection
    /// time), so it reads as "all messages" rather than claiming a number. A count of 0 is the server
    /// saying that Trash is empty (#1325).
    /// </summary>
    internal static string EmptyTrashQuestion(IReadOnlyList<(string Account, int? Count)> accounts)
    {
        if (accounts.Count == 1)
        {
            var (name, count) = accounts[0];
            return count > 0
                ? StringsHelper.Count(count.Value, Strings.MainVm_EmptyTrashOne_One, Strings.MainVm_EmptyTrashOne_Other, name)
                : StringsHelper.Format(Strings.MainVm_EmptyTrashOneAll, name);
        }
        var which = accounts.Count == 2
            ? Strings.MainVm_EmptyTrashBoth
            : StringsHelper.Format(Strings.MainVm_EmptyTrashAllAccounts, accounts.Count);
        return which + "\n\n"
            + string.Join("\n", accounts.Select(a => a.Count switch
            {
                > 0 => StringsHelper.Count(a.Count.Value, Strings.MainVm_EmptyTrashLine_One, Strings.MainVm_EmptyTrashLine_Other, a.Account),
                0 => StringsHelper.Format(Strings.MainVm_EmptyTrashLineNone, a.Account),
                _ => StringsHelper.Format(Strings.MainVm_EmptyTrashLineAll, a.Account),
            }));
    }

    /// <summary>
    /// Set by the View: whether the command now running was asked for from the folder tree, by a key
    /// or by a menu, the toolbar or the command palette entered from it, and the tree's selection.
    /// Empty Trash then acts on that selection rather than the open folder (#1278).
    /// </summary>
    public Func<(bool InTree, FolderTreeNode? Selected)>? FolderTreePlaceRequested { get; set; }

    /// <summary>Set by the View: whether focus is in the folder tree now, and so must be left there.</summary>
    public Func<bool>? FolderTreeHoldsFocusRequested { get; set; }

    [RelayCommand]
    private async Task EmptyTrashAsync()
    {
        // One question at a time: it can come a server round trip after the key (the Trash lookup in
        // TrashLookupsAsync), and a second press meanwhile would ask a second one over it (#1211).
        // Released once the question is answered, so the shortcut can start another empty while one
        // runs; the menu item and toolbar button stay unavailable while the command runs, as before.
        // Each request holds its own token, so one finishing later never releases a newer one's question.
        if (_emptyTrashQuestion != null) return;
        var mine = new object();
        _emptyTrashQuestion = mine;
        try { await EmptyTrashOnceAsync(); }
        finally { if (ReferenceEquals(_emptyTrashQuestion, mine)) _emptyTrashQuestion = null; }
    }

    // Set while an Empty Trash request is looking up Trash or asking; null otherwise.
    private object? _emptyTrashQuestion;

    internal static string EmptyTrashNoScope => Strings.MainVm_EmptyTrashNoScope;

    internal static string EmptyTrashWhileSearching => Strings.MainVm_EmptyTrashWhileSearching;

    /// <summary>
    /// Whose Trash Empty Trash empties from <paramref name="folder"/> (#1289), or null when that can't
    /// be told and nothing is emptied.
    /// <list type="bullet">
    /// <item>A folder or view of one account (its own folders, its "All Mail", a saved view whose
    /// folders are all in it) empties that account only, as the Rules Manager decides which account
    /// a view is (<see cref="AccountContextForRules"/>).</item>
    /// <item>A saved view over several accounts empties those accounts, leaving out shared mailboxes.</item>
    /// <item>All Inboxes, All Trash and the other All folders empty every account they show, which
    /// leaves out shared mailboxes, as those folders do.</item>
    /// <item>Search results, a contact's mail, the Outbox and the Calendar give null.</item>
    /// <item>With nothing selected, the selected account, else the first of the user's own.</item>
    /// </list>
    /// </summary>
    internal static IReadOnlyList<Guid>? EmptyTrashScope(
        MailFolderModel? folder, Guid? selectedAccountId, IEnumerable<SavedView> savedViews, IEnumerable<AccountModel> accounts)
    {
        var own = accounts.Where(a => !a.IsShared).Select(a => a.Id).ToList();
        if (folder is null)
            return selectedAccountId is { } sel ? [sel] : own.Take(1).ToList();

        if (TryGetViewIdFromSentinel(folder.FullName, out var viewId) ||
            TryGetViewAllIdFromSentinel(folder.FullName, out viewId))
        {
            var inView = savedViews.FirstOrDefault(v => v.Id == viewId)?.Folders
                .Select(f => f.AccountId).Distinct().ToList();
            if (inView is not { Count: > 0 }) return null;
            // A view of one mailbox's folders is that mailbox's own, shared or not. Over several, a
            // shared mailbox's Trash is left alone, as the All folders leave it: it is emptied only
            // from one of its own folders.
            if (inView.Count == 1) return inView;
            var shared = accounts.Where(a => a.IsShared).Select(a => a.Id).ToHashSet();
            var mine = inView.Where(id => !shared.Contains(id)).ToList();
            return mine.Count > 0 ? mine : null;
        }

        if (TryGetSearchResultsFromSentinel(folder.FullName, out _, out _) ||
            TryGetContactMailFromSentinel(folder.FullName, out _, out _) ||
            string.Equals(folder.FullName, OutboxFolder.FullName, StringComparison.Ordinal) ||
            IsCalendarFolderName(folder.FullName))
            return null;

        if (TryGetAccountIdFromSentinel(folder.FullName, out var ownAccount)) return [ownAccount];
        if (folder.AccountId != Guid.Empty) return [folder.AccountId];

        // All Inboxes, All Mail, All Trash and the rest: every account they show.
        if (IsVirtualFolder(folder)) return own;
        return selectedAccountId is { } id ? [id] : own.Take(1).ToList();
    }

    /// <summary>
    /// Whose Trash Empty Trash empties from an item in the folder tree (#1278): a folder, a view or an
    /// All folder as when it is open (<see cref="EmptyTrashScope"/>), an account that account, and a
    /// path level that is not itself a folder the account it is in. Null for a section heading and
    /// anything in the calendar: neither is an account's mail, and falling back to the open folder
    /// would empty an account the user is not on.
    /// </summary>
    internal static IReadOnlyList<Guid>? EmptyTrashScopeForNode(
        FolderTreeNode node, IEnumerable<SavedView> savedViews, IEnumerable<AccountModel> accounts)
    {
        if (node.SectionKey is not null || node.IsCalendarNode) return null;
        if (node.Folder is { } folder) return EmptyTrashScope(folder, null, savedViews, accounts);
        if (node.AccountId is { } account) return [account];

        var inside = FlattenFolderNodes(node.Children)
            .Select(n => n.Folder?.AccountId ?? Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        return inside.Count == 1 ? inside : null;
    }

    private static IEnumerable<FolderTreeNode> FlattenFolderNodes(IEnumerable<FolderTreeNode> nodes) =>
        nodes.SelectMany(n => FlattenFolderNodes(n.Children).Prepend(n));

    /// <summary>Ends the question with no folder open, in place of the sentence that says Settings turns it off.</summary>
    internal static string EmptyTrashAsksWithNoFolder => Strings.MainVm_EmptyTrashAsksWithNoFolder;

    /// <summary>The same, when the folder tree would empty other accounts than the open folder would.</summary>
    internal static string EmptyTrashAsksForAnotherAccount => Strings.MainVm_EmptyTrashAsksForAnotherAccount;

    /// <summary>
    /// Why Empty Trash asks whatever Settings says, or null when Settings decides: with more than one
    /// account, no folder is open to say which is meant, or the folder tree's selection would empty not
    /// exactly the accounts the open folder would.
    /// </summary>
    private string? WhyEmptyTrashAlwaysAsks(bool inTree, IEnumerable<AccountModel> accountsToEmpty)
    {
        if (Accounts.Count < 2) return null;
        if (SelectedFolder is null) return EmptyTrashAsksWithNoFolder;
        if (!inTree) return null;
        var open = EmptyTrashScope(SelectedFolder, null, SavedViews, Accounts);
        return open is not null
            && Accounts.Select(a => a.Id).Where(open.Contains).ToHashSet().SetEquals(accountsToEmpty.Select(a => a.Id))
            ? null : EmptyTrashAsksForAnotherAccount;
    }

    private async Task EmptyTrashOnceAsync()
    {
        // Read once, before anything is waited for: this is where the user was when they asked.
        var (inTree, treeNode) = FolderTreePlaceRequested?.Invoke() ?? default;
        // Search results never empty anything, whatever the search covered: a search within All Inboxes
        // shows a few messages, and emptying every account's Trash from them was a surprise (#1289).
        var searching = IsSearchFiltering;
        var scope = searching ? null
            // In the tree with nothing selected there is no account to act on. Never the open folder's:
            // that is not where the user is.
            : inTree ? (treeNode is null ? null : EmptyTrashScopeForNode(treeNode, SavedViews, Accounts))
            : EmptyTrashScope(SelectedFolder, SelectedAccount?.Id, SavedViews, Accounts);
        var accountsToEmpty = scope is null ? [] : Accounts.Where(a => scope.Contains(a.Id)).ToList();
        // A scope whose accounts are all gone (a saved view of a removed account) is refused the same way.
        if (accountsToEmpty.Count == 0)
        {
            // Search results, a contact's mail, the Outbox: none of them is an account's mail or all
            // of it, so which Trash is meant can't be told. Said in a box, as Delete Folder's refusals
            // are; this request already holds the one-at-a-time guard.
            // A search names its own way out: the folder is already open, so "open a folder" would
            // leave them nowhere to go.
            var why = searching ? EmptyTrashWhileSearching : EmptyTrashNoScope;
            if (InformationRequested is { } show)
            {
                SetStatusSilently(why);
                show(why, Strings.MainVm_EmptyTrashTitle);
            }
            else
            {
                SetStatusAndAnnounce(why);
            }
            return;
        }

        var alwaysAsks = WhyEmptyTrashAlwaysAsks(inTree, accountsToEmpty);

        // The folder on show when the key was pressed: the server's answer, the question and the
        // emptying can each take a moment, and another folder can be open after any of them.
        var questionAsked = SelectedFolder;
        // Whether the list on show is this account's Trash. The folder tree can empty another account's
        // Trash than the open one (#1278), and then the rows on show say nothing about it.
        bool ShowsTrashOf(AccountModel a) =>
            SelectedFolder?.FullName == questionAsked?.FullName && SelectedFolder?.AccountId == questionAsked?.AccountId
            && (questionAsked?.FullName == AllTrashFolder.FullName
                || (questionAsked?.Kind == SpecialFolderKind.Trash && questionAsked.AccountId == a.Id));
        // Accounts the question left out because their lookup found no Trash. They are never emptied
        // after it: the emptying looks again, and a Trash made meanwhile would go without being named.
        var leftOut = new HashSet<Guid>();
        // The folder the question was about, for each account whose folder is known. Only that folder is
        // emptied: a Trash known only by its name could be another folder by then.
        var askedAbout = new Dictionary<Guid, string>();
        var asked = false;

        // Two accounts with one name are told apart by their address, even when only one is listed.
        var labels = Accounts.GroupBy(a => a.AccountLabel, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string NameOf(AccountModel a) =>
            labels.Contains(a.AccountLabel) && a.AccountLabel != a.Username
                ? StringsHelper.Format(Strings.MainVm_AccountWithAddress, a.AccountLabel, a.Username) : a.AccountLabel;
        // The result names whose Trash it was whenever there is another account it could have been.
        Func<AccountModel, string>? nameInResult = Accounts.Count > 1 ? NameOf : null;

        // Confirmation dialog (if enabled in settings). Always asked when no folder is open, or the folder
        // tree is on another account than the open folder: nothing else says whose mail would go, and focus
        // can end up in the tree without the user having gone there (#1473). With no one to ask, that is a No.
        if (alwaysAsks is not null || (_configService.Load().ConfirmEmptyTrash && DestructiveConfirmationRequested != null))
        {
            // The server's count first (below). Failing that: when the user is already viewing a trash
            // folder, _rawMessages contains exactly what is displayed — use that count. Otherwise the
            // cached MessageCount from each account's trash folder model. Counted per
            // account, so the question can name every account it empties: from a combined folder such
            // as All Inboxes that is all of them, and the question used to say only "your trash".
            // An account with no Trash folder has nothing to empty, so it isn't listed: "NoTrash: all
            // messages" read as if all its mail would go. The result still says it has no Trash folder.
            // The count is asked of the server at the same time as the lookup (#1325): the cached count
            // is from the last sync, so right after a permanent delete in Trash it still counted the
            // deleted messages ("Work: 8 messages" with 7 left). Where the server can't answer in time,
            // the cached count stands in, as before.
            var surveys = await TrashLookupsAndCountsAsync(accountsToEmpty);
            var lookups = surveys.Select(r => (r.Account, r.Lookup)).ToList();
            var serverCounts = surveys.Where(r => r.Count is not null).ToDictionary(r => r.Account.Id, r => r.Count!.Value);
            var listed = lookups.Where(r => r.Lookup?.AccountHasNoTrash != true).Select(r => r.Account).ToList();
            leftOut.UnionWith(lookups.Where(r => r.Lookup?.AccountHasNoTrash == true).Select(r => r.Account.Id));
            foreach (var (account, lookup) in lookups)
                if (lookup?.Folder is { } folder) askedAbout[account.Id] = folder.FullName;
            var perAccount = listed
                .Select(a => (Account: NameOf(a),
                    Count: serverCounts.TryGetValue(a.Id, out var onServer)
                    ? onServer
                    : NonZeroOrUnknown(ShowsTrashOf(a)
                    ? _rawMessages.Count(m => m.AccountId == a.Id)
                    : _cachedFolders.TryGetValue(a.Id, out var folders)
                        ? folders.Where(f => f.Kind == SpecialFolderKind.Trash).Sum(f => f.MessageCount)
                        : 0)))
                .ToList();
            // Every Trash the question would name is empty on its server: there is nothing to ask about,
            // and "all messages" would say there was mail to lose (#1325). Said once as a result, not in
            // a box: nothing was lost or blocked, and there is nothing to decide.
            if (perAccount.Count > 0 && perAccount.All(p => p.Count == 0))
            {
                var empty = TrashAlreadyEmptyText(perAccount.Select(p => p.Account).ToList());
                // Rows still on show from the Trash the server counted are ones it no longer has (deleted
                // for good elsewhere, or before a sync): take them out, as emptying would have. Only from
                // that folder: an account can have other folders that look like Trash ("Deleted Items"
                // beside a tagged "Trash"), which the count says nothing about.
                var shown = listed.Where(ShowsTrashOf).ToList();
                if (shown.Count > 0)
                {
                    var countedFolder = surveys
                        .Where(r => r.Lookup?.Folder is not null)
                        .ToDictionary(r => r.Account.Id, r => r.Lookup!.Folder!.FullName);
                    RemoveEmptiedTrashFromList(shown, countedFolder);
                }
                // A result, said once: nothing was lost and there is nothing to decide.
                SetStatusAndAnnounce(empty);
                return;
            }
            // Owned, with No the default: the question can come a server round trip after the key
            // press, and what it confirms cannot be undone (#999). With no account that has a Trash
            // the request is blocked: that is said in a box, as the no-scope refusal above is (a box
            // only for work that was lost or blocked, or a decision; see CLAUDE.md).
            if (perAccount.Count == 0)
            {
                var none = DescribeEmptyTrash(accountsToEmpty, [], accountsToEmpty, [], 0, false, nameInResult);
                if (InformationRequested is { } tell)
                {
                    SetStatusSilently(none);
                    tell(none, Strings.MainVm_EmptyTrashTitle);
                }
                else
                {
                    SetStatusAndAnnounce(none);
                }
                return;
            }
            var confirmed = DestructiveConfirmationRequested?.Invoke(
                    EmptyTrashQuestion(perAccount) + NestedTrashNote(lookups) + "\n\n"
                        + (alwaysAsks ?? Strings.MainVm_EmptyTrashTurnOff),
                    Strings.MainVm_EmptyTrashTitle) == true;
            if (!confirmed) return;
            asked = true;
        }

        // The guard covers the lookup and the question only, as Delete Folder's does. Only this
        // request can hold it at this point.
        _emptyTrashQuestion = null;

        LogService.Log($"EmptyTrash: fromTree={inTree} folder='{SelectedFolder?.FullName}' accounts={accountsToEmpty.Count}");

        StatusText = Strings.MainVm_EmptyingTrash;
        IsBusy = true;
        var failures = new List<(AccountModel Account, string Reason)>();
        var noTrashFolder = new List<AccountModel>();
        var removedMail = new List<AccountModel>();
        var totalDeleted = 0;
        var confirmedByCheck = false;
        var refused = false;
        try
        {
            // Every account gets its turn, with its own time limit, and is judged on its own: one that
            // can't be reached doesn't stop the others, and one that worked can't stand in for one that didn't.
            foreach (var account in accountsToEmpty)
            {
                if (leftOut.Contains(account.Id))
                {
                    noTrashFolder.Add(account);
                    continue;
                }
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                try
                {
                    if (asked && !askedAbout.ContainsKey(account.Id))
                    {
                        // The lookup for the question had no answer, so the question named no folder.
                        // One inside another folder, "Clients/Trash", would have been named.
                        var lookup = await _imap.FindTrashFolderAsync(account.Id, cts.Token);
                        if (lookup.AccountHasNoTrash) throw new TrashFolderNotFoundException();
                        if (lookup.Folder is { IsNested: true }) throw new TrashFolderChangedException();
                        // Still no answer: emptying would look a third time and tell nobody what it found.
                        if (lookup.Folder is null && !lookup.IsFixed)
                            throw new TrashFolderChangedException(Strings.MainVm_EmptyTrashReasonTrashUnknown);
                        if (lookup.Folder is { } found) askedAbout[account.Id] = found.FullName;
                    }
                    var deleted = askedAbout.TryGetValue(account.Id, out var folder)
                        ? await _imap.EmptyTrashFolderAsync(account.Id, folder, cts.Token)
                        : await _imap.EmptyTrashAsync(account.Id, cts.Token);
                    totalDeleted += deleted;
                    if (deleted > 0) removedMail.Add(account);
                }
                catch (TrashFolderNotFoundException)
                {
                    noTrashFolder.Add(account);
                }
                catch (TrashFolderChangedException ex)
                {
                    // Nothing was tried, so an empty Trash now would not mean this worked.
                    refused = true;
                    LogService.Log($"EmptyTrash refused for {account.Id}: {ex.Message}");
                    failures.Add((account, EmptyTrashFailureReason(ex)));
                }
                catch (Exception ex)
                {
                    LogService.Log($"EmptyTrash failed for {account.Id}", ex);
                    if (await TrashConfirmedEmptyAsync(account))
                    {
                        confirmedByCheck = true;   // The connection dropped on the reply: it did work.
                        removedMail.Add(account);
                    }
                    else
                    {
                        failures.Add((account, EmptyTrashFailureReason(ex)));
                    }
                }
            }
            LogService.Log($"EmptyTrash: deleted {totalDeleted} messages, {failures.Count} accounts failed");
        }
        finally
        {
            IsBusy = false;
        }

        // Neither a failed account nor one with no trash folder has had anything emptied, so what's
        // listed for them, and the count remembered for them, are still true.
        var emptied = accountsToEmpty
            .Where(a => failures.All(f => f.Account.Id != a.Id) && !noTrashFolder.Contains(a))
            .ToList();

        // Zero out the cached trash MessageCount for each emptied account so that if the user runs Empty
        // Trash again in this session, the question doesn't repeat the count recorded at connection
        // time; a 0 reads as "all messages", since the count is then not known.
        foreach (var account in emptied)
        {
            if (_cachedFolders.TryGetValue(account.Id, out var folders))
            {
                foreach (var f in folders.Where(f => f.Kind == SpecialFolderKind.Trash))
                    f.MessageCount = 0;
            }
        }

        // Only update the message list if the user is still looking at the trash they started from.
        // If they're in their inbox, All Mail, etc., those messages are completely unaffected, and
        // that includes having moved there while it asked or ran: leave the view and focus exactly as they are.
        var emptiedOnShow = emptied.Where(ShowsTrashOf).ToList();
        if (emptiedOnShow.Count > 0) RemoveEmptiedTrashFromList(emptiedOnShow);
        // An account can have several folders that look like Trash, and only one was emptied. Where it isn't known
        // which, only an account with just the one is certain.
        CloseTabsAfterBackgroundRemoval(OpenTabs.OfType<MessageTabViewModel>().Select(t => t.Summary)
            .Where(m => emptied.Any(a => a.Id == m.AccountId)
                        && (askedAbout.TryGetValue(m.AccountId, out var folder) ? folder == m.FolderName
                            : IsTrashFolder(m.AccountId, m.FolderName)
                              && _cachedFolders[m.AccountId].Count(f => f.Kind == SpecialFolderKind.Trash) == 1)).ToList());

        var result = DescribeEmptyTrash(accountsToEmpty, failures, noTrashFolder, removedMail, totalDeleted, confirmedByCheck, nameInResult);
        // A refusal after the user said Yes is said in a box, as the refusals before the question are.
        var box = refused ? InformationRequested : null;
        if (box is null) SetStatusAndAnnounce(result);
        else SetStatusSilently(result);
        if (failures.Count > 0)
            _sounds?.Play(SoundEvent.ActionFailed);
        else if (removedMail.Count > 0)
            _sounds?.Play(SoundEvent.TrashEmptied);   // A trash with nothing in it wasn't emptied by this.
        box?.Invoke(result, Strings.MainVm_EmptyTrashTitle);
    }

    /// <summary>Takes the emptied accounts' messages out of the list on show, which is a trash view.</summary>
    private void RemoveEmptiedTrashFromList(List<AccountModel> emptied, Dictionary<Guid, string>? onlyFromFolder = null)
    {
        var gone = emptied.Select(a => a.Id).ToHashSet();
        // With onlyFromFolder, an account's rows go only from the folder named for it, and not at all
        // when none is named.
        bool IsGone(MailMessageSummary? m) => m is not null && gone.Contains(m.AccountId)
            && (onlyFromFolder is null
                || (onlyFromFolder.TryGetValue(m.AccountId, out var folder) && folder == m.FolderName));

        // What's open and what's selected can differ, since arrowing doesn't change what's open, so
        // what's open decides. An account that wasn't emptied still has its messages.
        if (MessageDetail is { } open ? IsGone(open) : IsGone(SelectedMessage))
        {
            MessageDetail = null;
            IsMessageOpen = false;
        }

        // Land first, as delete and move do: see LandFocusBeforeRemoval (#667, #670). Only when the
        // selection is among the rows leaving, or there is none: otherwise the user's place stays where it is.
        var leaving = Messages.Where(IsGone).ToList();
        var selectionLeaving = leaving.Count > 0 && (SelectedMessage is null || IsGone(SelectedMessage));
        // In the folder tree, the selection moves on but focus stays where the user is (#1278).
        var inTree = FolderTreeHoldsFocusRequested?.Invoke() == true;
        if (selectionLeaving && inTree && ViewMode == ViewMode.Messages) SelectedMessage = FindSurvivorOf(leaving);
        var landed = selectionLeaving && !inTree ? LandFocusBeforeRemoval(leaving, parkOnEmptyList: true) : null;

        if (leaving.Count == Messages.Count)
        {
            Messages.Clear();
        }
        else
        {
            // One at a time, as delete does, since a batch raises a Reset, which regenerates the
            // focused row's container.
            foreach (var m in leaving)
                Messages.Remove(m);
        }

        // Clear _rawMessages alongside Messages so ApplyFiltersAndSearch cannot
        // restore the just-deleted messages if the user changes sort/filter/search
        // while still in the trash view.  (In online mode the background sync skips
        // trash folders, so _rawMessages is never cleaned up automatically.)
        _rawMessages.RemoveAll(IsGone);

        if (IsGone(SelectedMessage))
        {
            // In the group views, clearing it keeps the per-message hotkeys off a row nobody chose. See delete.
            SelectedMessage = ViewMode == ViewMode.Messages ? Messages.FirstOrDefault() : null;
        }

        RebuildActiveGroupView();

        if (ViewMode == ViewMode.Messages && selectionLeaving && !inTree && landed == null && Messages.Count > 0)
            MessageListFocusRequested?.Invoke();
    }

    /// <summary>
    /// After an Empty Trash that reported failure, whether this account's trash is known to be empty,
    /// as it is when the connection dropped on the server's reply. False whenever that can't be
    /// established: being unable to check says nothing about the mail.
    /// </summary>
    private async Task<bool> TrashConfirmedEmptyAsync(AccountModel account)
    {
        try
        {
            using var verifyCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await _imap.CountTrashMessagesAsync(account.Id, verifyCts.Token) == 0;
        }
        catch (Exception ex)
        {
            LogService.Log($"EmptyTrash: could not check {account.Id}", ex);
            return false;
        }
    }

    private static string EmptyTrashTimedOut => Strings.MainVm_EmptyTrashReasonTimedOut;

    /// <summary>Why an account's trash wasn't emptied, in words fit to read out. The log has the detail.</summary>
    private static string EmptyTrashFailureReason(Exception ex)
    {
        if (ex is OperationCanceledException) return EmptyTrashTimedOut;
        return ConnectionFailure.IsConnectionFailure(ex) ? Strings.MainVm_EmptyTrashReasonUnreachable : ex.Message.TrimEnd('.');
    }

    /// <param name="name">How the result names an account; null with only one, which needs no name.</param>
    private static string DescribeEmptyTrash(
        List<AccountModel> accounts, List<(AccountModel Account, string Reason)> failures, List<AccountModel> noTrashFolder,
        List<AccountModel> removedMail, int totalDeleted, bool confirmedByCheck, Func<AccountModel, string>? name)
    {
        // The accounts, named for the result, or null when it names none.
        string? Names(IEnumerable<AccountModel> these) => name is null ? null : string.Join(", ", these.Select(name));
        // Without names, the sentence that names none; with them, the one that does ({0} is the names).
        string Say(string plain, string named, IEnumerable<AccountModel> these) =>
            Names(these) is { } names ? StringsHelper.Format(named, names) : plain;

        if (noTrashFolder.Count == accounts.Count)
            return Say(Strings.MainVm_NoTrashFolderFound, Strings.MainVm_NoTrashFolderFoundFor, noTrashFolder);

        // Its messages stay listed, so it needs saying whatever happened to the other accounts.
        var noFolder = noTrashFolder.Count > 0
            ? " " + Say(Strings.MainVm_NoTrashFolderFound, Strings.MainVm_NoTrashFolderFoundFor, noTrashFolder)
            : string.Empty;

        if (failures.Count > 0)
        {
            if (accounts.Count == 1)
            {
                return failures[0].Reason == EmptyTrashTimedOut
                    ? Say(Strings.MainVm_EmptyTrashTimedOut, Strings.MainVm_EmptyTrashTimedOutFor, accounts)
                    : Names(accounts) is { } names
                        ? StringsHelper.Format(Strings.MainVm_EmptyTrashFailedFor, names, failures[0].Reason)
                        : StringsHelper.Format(Strings.MainVm_EmptyTrashFailed, failures[0].Reason);
            }

            // Saying what did work matters: it can't be undone, and its messages have left the list.
            var worked = removedMail.Count > 0
                ? Say(Strings.MainVm_EmptiedTrash, Strings.MainVm_EmptiedTrashFor, removedMail) + " "
                : string.Empty;
            return worked + string.Join(" ", failures.Select(f => StringsHelper.Format(Strings.MainVm_CouldNotEmpty,
                name?.Invoke(f.Account) ?? f.Account.AccountLabel, f.Reason))) + noFolder;
        }

        // A dropped reply leaves the count unknown, so that case can't say how many.
        if (confirmedByCheck)
            return Say(Strings.MainVm_TrashEmptied, Strings.MainVm_TrashEmptiedFor, accounts.Except(noTrashFolder)) + noFolder;
        if (totalDeleted > 0)
            return (Names(removedMail) is { } deletedFor
                ? StringsHelper.Count(totalDeleted, Strings.MainVm_DeletedFromTrashFor_One, Strings.MainVm_DeletedFromTrashFor_Other, deletedFor)
                : StringsHelper.Count(totalDeleted, Strings.MainVm_DeletedFromTrash_One, Strings.MainVm_DeletedFromTrash_Other)) + noFolder;
        return Say(Strings.MainVm_TrashAlreadyEmpty, Strings.MainVm_TrashAlreadyEmptyFor, accounts.Except(noTrashFolder)) + noFolder;
    }

    [RelayCommand]
    private void ManageAccounts() => ManageAccountsRequested?.Invoke();

    /// <summary>Raised when the user chooses Exit. The View performs the actual shutdown so it can
    /// first flag the close as an explicit exit (bypassing close-to-tray). Keeping the shutdown in
    /// the View also honours the MVVM rule that VMs do not touch <c>Application</c>.</summary>
    public event Action? ExitRequested;

    /// <summary>Raised on the UI thread once the startup connect pass has completed. Lets a deferred
    /// notification activation (cold start) open its message once the account is reachable.</summary>
    public event Action? StartupConnectCompleted;

    /// <summary>True when the account has connected this session, i.e. a message detail fetch by id
    /// can succeed. Used to decide whether to open a toast's message now or defer it. Deliberately
    /// not "are its folders cached" — since #516 folders are restored from SQLite before any
    /// connect, so that question is true offline and the fetch would fail.</summary>
    public bool IsAccountReady(Guid accountId) => _connectedAccountIds.Contains(accountId);

    [RelayCommand]
    private void Exit() => ExitRequested?.Invoke();

    // ── Account context menu commands ─────────────────────────────────────────

    public event Action<AccountModel>? OpenAccountSettingsRequested;

    /// <summary>
    /// Set by the View to show a Yes/No confirmation dialog.
    /// Parameters: message, title. Returns true when the user confirms.
    /// </summary>
    public Func<string, string, bool>? ConfirmationRequested { get; set; }

    /// <summary>
    /// Set by the View to show a Save File dialog (CLAUDE.md MVVM rules: Win32 dialogs
    /// are View-layer). Parameter: suggested filename. Returns the chosen full path,
    /// or null when cancelled or unwired (headless/tests).
    /// </summary>
    public Func<string, string?>? SaveFilePathRequested { get; set; }

    /// <summary>
    /// Set by the View to show a folder picker. Parameter: dialog title.
    /// Returns the chosen folder path, or null when cancelled or unwired.
    /// </summary>
    public Func<string, string?>? SaveFolderPathRequested { get; set; }

    [RelayCommand]
    private async Task DeleteAccountAsync(AccountModel? account)
    {
        if (account == null) return;

        // #31: a parent's shared mailboxes have no independent existence — remove them with it, naming
        // them in the confirmation, exactly as the Account Manager does (AccountManagerViewModel uses the
        // same AccountModel.SharedChildrenOf helper). Without this, deleting a parent here left orphaned
        // shared accounts whose ParentAccountId points at nothing — unconnectable and unrepairable.
        var sharedChildren = AccountModel.SharedChildrenOf(account, Accounts);
        var prompt = sharedChildren.Count == 0
            ? StringsHelper.Format(Strings.MainVm_RemoveAccountQuestion, account.AccountLabel)
            : StringsHelper.Count(sharedChildren.Count, Strings.MainVm_RemoveAccountWithShared_One, Strings.MainVm_RemoveAccountWithShared_Other,
                account.AccountLabel, string.Join(", ", sharedChildren.Select(c => c.AccountLabel)));
        // Fail closed: an unwired or declined confirmation removes nothing.
        if (ConfirmationRequested?.Invoke(prompt, Strings.MainVm_RemoveAccountTitle) != true) return;

        var removed = new List<AccountModel> { account };
        removed.AddRange(sharedChildren);
        // While the accounts are still in the list, so their placeholders can be found (#1058).
        DropAccountsFromFolderTreeOrder(removed);

        foreach (var a in removed)
        {
            _credentials.DeletePassword(a.Id);
            Accounts.Remove(a);
            _cachedFolders.Remove(a.Id);
            ForgetAccountConnection(a.Id);
        }
        // DeleteAccountDataAsync drops the account's persisted folders too, so a removed account
        // does not come back in the folder tree on the next launch (#516).
        _accountService.SaveAccounts([.. Accounts]);
        RebuildFolderListFromCache();

        if (SelectedAccount != null && removed.Any(a => a.Id == SelectedAccount.Id))
        {
            SelectedAccount  = Accounts.FirstOrDefault();
            FallBackToAllMail();
            Messages.Clear();
        }

        var config = _configService.Load();
        var configChanged = false;
        foreach (var a in removed) configChanged |= config.Accounts.Remove(a.Id);
        if (configChanged) _configService.Save(config);

        StatusText = StringsHelper.Format(Strings.MainVm_AccountRemovedCleaning, account.AccountLabel);

        foreach (var a in removed)
        {
            try   { await _localStore.DeleteAccountDataAsync(a.Id); }
            catch (Exception ex) { LogService.Log($"DeleteAccount: failed to purge mail.db for {a.AccountLabel} — {ex.Message}"); }

            // A shared child inherits the parent's AuthType, so it enters this block too; SignOutAsync
            // matches the MSAL cache by Username (the shared address, never the parent's), so it resolves
            // to no account and is a harmless no-op — the parent's token is not touched by the child.
            if (a.AuthType is AuthType.OAuth2Microsoft or AuthType.OAuth2Google)
            {
                try   { await _oauthService.SignOutAsync(a); }
                catch (Exception ex) { LogService.Log($"DeleteAccount: failed OAuth sign-out for {a.AccountLabel} — {ex.Message}"); }
            }
        }

        StatusText = sharedChildren.Count == 0
            ? StringsHelper.Format(Strings.MainVm_AccountRemoved, account.AccountLabel)
            : StringsHelper.Count(sharedChildren.Count, Strings.MainVm_AccountRemovedWithShared_One, Strings.MainVm_AccountRemovedWithShared_Other, account.AccountLabel);
        SetConnectionPhase(ConnectionPhase.Idle);
    }

    [RelayCommand]
    private void OpenAccountSettings(AccountModel? account)
    {
        if (account != null)
            OpenAccountSettingsRequested?.Invoke(account);
    }

    // ── Folder context menu commands ──────────────────────────────────────────

    /// <summary>
    /// Refreshes the folder list for one account from the server.
    /// Called after any folder CRUD operation.
    /// </summary>
    /// <param name="alwaysRebuild">Rebuild the tree even when the listing did not change its shape:
    /// for a caller that has changed another input of the tree itself (hidden or favorite folders),
    /// and so cannot rely on the server's listing having caught up.</param>
    public async Task RefreshFolderListAsync(Guid accountId, bool alwaysRebuild = false)
    {
        try
        {
            using var cts   = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var folderList  = await _imap.GetFoldersAsync(accountId, cts.Token);
            if (!Accounts.Any(a => a.Id == accountId)) return;   // removed meanwhile
            var treeChanged = SetCachedFolders(accountId, folderList);
            ApplyFolderListing(accountId, folderList, "folder-refresh");
            if (treeChanged || alwaysRebuild) RebuildFolderListFromCache();
        }
        catch (Exception ex)
        {
            LogService.Log("RefreshFolderList", ex);
            StatusText = StringsHelper.Format(Strings.MainVm_FailedToRefreshFolders, ex.Message);
        }
    }

    /// <summary>
    /// Schedules a debounced, server-authoritative refresh of the account's folder unread counts
    /// (issue #227). Called after events that change unread state — mark-read, new mail, sync. A
    /// pending refresh for the same account is cancelled and rescheduled, so a burst of mark-reads
    /// costs one STATUS sweep. Unlike <see cref="RefreshFolderListAsync"/> this updates counts in
    /// place and does not rebuild the tree, so folder-tree keyboard focus is preserved.
    /// </summary>
    private void ScheduleFolderCountRefresh(Guid accountId)
    {
        if (accountId == Guid.Empty) return;
        // Every backend reports per-folder unread counts through the router's GetFoldersAsync: IMAP
        // STATUS, Graph unreadItemCount, and for POP3 a count of the local store (#794 — with folders
        // of its own, a POP3 account's badges froze after every move, and the badge is part of the
        // folder's accessible name, so a screen reader spoke the stale number). #491 was the same
        // freeze for Graph, excluded on a claim that did not hold. Guarding null avoids a doomed fetch.
        if (!Accounts.Any(a => a.Id == accountId)) return;

        if (_folderCountCts.TryGetValue(accountId, out var old))
        {
            try { old.Cancel(); old.Dispose(); } catch { }
        }
        var cts = new CancellationTokenSource();
        _folderCountCts[accountId] = cts;
        _ = RefreshFolderCountsDebouncedAsync(accountId, cts.Token);
    }

    private async Task RefreshFolderCountsDebouncedAsync(Guid accountId, CancellationToken ct)
    {
        try
        {
            await Task.Delay(FolderCountRefreshDelay, ct);
            // Throttle: keep at least FolderCountMinInterval between sweeps for this account. It spares a
            // server STATUS sweeps; an account whose folders live in the local store (POP3) is counted by
            // one local query, so it is not held back, and a count read right after collecting mail
            // lands a second later rather than up to seven.
            if (!_imap.FoldersLiveInLocalStore(accountId)
                && _lastFolderCountSweep.TryGetValue(accountId, out var last))
            {
                var wait = FolderCountMinInterval - (DateTimeOffset.UtcNow - last);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            }
        }
        catch (OperationCanceledException) { return; }

        try
        {
            var fresh = await _imap.GetFoldersAsync(accountId, ct);
            _lastFolderCountSweep[accountId] = DateTimeOffset.UtcNow;
            if (ct.IsCancellationRequested) return;
            _ui.Post(() => ApplyFolderCounts(accountId, fresh));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* superseded or shutting down — fine */ }
        catch (Exception ex) when (ConnectionFailure.IsConnectionFailure(ex, ct))
        {
            // A sweep that lands mid-connect or mid-reconnect: expected, and the next sweep after the account
            // is back puts the counts right. Not an error, so it does not bury real ones in the log (#278).
            LogService.Debug(
                $"RefreshFolderCounts {accountId} skipped (connection failure): {LogService.FormatException(ex)}");
        }
        catch (Exception ex)
        {
            LogService.Log($"RefreshFolderCounts {accountId}", ex);
        }
    }

    /// <summary>
    /// Applies freshly-queried unread counts onto the existing cached folder models and notifies
    /// the corresponding tree nodes in place (no tree rebuild). Runs on the UI thread.
    /// </summary>
    private void ApplyFolderCounts(Guid accountId, List<MailFolderModel> fresh)
    {
        if (!_cachedFolders.TryGetValue(accountId, out var cached)) return;

        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in fresh) byName[f.FullName] = f.UnreadCount;

        foreach (var c in cached)
            if (byName.TryGetValue(c.FullName, out var unread))
                c.UnreadCount = unread;

        RefreshFolderCountDisplays(accountId);
    }

    /// <summary>
    /// Brings what shows an account's folder counts up to date with its cached models: the account's
    /// unread total and every tree node for its folders, in place. Runs on the UI thread.
    /// </summary>
    private void RefreshFolderCountDisplays(Guid accountId)
    {
        if (!_cachedFolders.TryGetValue(accountId, out var cached)) return;

        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        // A disconnected row shows no count and keeps 0 (MarkAccountDisconnected zeroes it on the
        // change); MarkAccountConnected recounts from the cache when it comes back.
        if (account is { IsConnected: true })
            account.TotalUnread = cached.Where(f => !f.SuppressUnreadCount).Sum(f => f.UnreadCount);

        // Refresh the count display on the existing nodes for this account — no rebuild, so the
        // user's place in the folder tree is undisturbed.
        if (FolderTree != null)
            foreach (var n in FlattenAllNodes(FolderTree))
                if (n.Folder is { } mf && mf.AccountId == accountId)
                    n.NotifyUnreadChanged();
    }

    /// <summary>
    /// Removes a folder and its descendants from the cached folder list so the tree reflects a
    /// delete immediately, without waiting on an eventually-consistent server re-fetch. Graph models
    /// children by <see cref="MailFolderModel.ParentId"/>; IMAP encodes them in the separator path.
    /// </summary>
    private void RemoveFolderFromCacheOptimistically(Guid accountId, MailFolderModel deleted)
    {
        if (!_cachedFolders.TryGetValue(accountId, out var folders)) return;

        // Graph: collect the whole subtree transitively by ParentId.
        var removeIds = new HashSet<string>(StringComparer.Ordinal) { deleted.FullName };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var f in folders)
                if (f.ParentId != null && removeIds.Contains(f.ParentId) && removeIds.Add(f.FullName))
                    grew = true;
        }

        // IMAP: children live under "Parent/Child" or "Parent.Child", so also drop by path prefix.
        bool ShouldRemove(MailFolderModel f) =>
            removeIds.Contains(f.FullName) ||
            f.FullName.StartsWith(deleted.FullName + "/", StringComparison.OrdinalIgnoreCase) ||
            f.FullName.StartsWith(deleted.FullName + ".", StringComparison.OrdinalIgnoreCase);

        SetCachedFolders(accountId, folders.Where(f => !ShouldRemove(f)).ToList());

        // Keep the flat Folders collection in sync — it backs saved-view resolution, the folder
        // picker, and the next tree rebuild, so a stale entry there would resolve a deleted folder.
        for (int i = Folders.Count - 1; i >= 0; i--)
            if (Folders[i].AccountId == accountId && !Folders[i].IsHeader && ShouldRemove(Folders[i]))
                Folders.RemoveAt(i);

        // The account's unread badge was re-summed from the pruned list by SetCachedFolders
        // (RefreshFolderCountDisplays). This used to go through the account-status update as well,
        // which reported the account connected and its server reachable on the strength of a list
        // the app had just edited itself (#1137).
    }

    /// <summary>
    /// Removes a node from the live <see cref="FolderTree"/> in place (without a full rebuild), so the
    /// rest of the tree keeps its expansion state. Returns true if the node was found and removed.
    /// </summary>
    private bool RemoveNodeFromTree(FolderTreeNode target) => RemoveNodeFromChildren(FolderTree, target);

    private static bool RemoveNodeFromChildren(ObservableCollection<FolderTreeNode> siblings, FolderTreeNode target)
    {
        for (int i = 0; i < siblings.Count; i++)
        {
            if (ReferenceEquals(siblings[i], target)) { siblings.RemoveAt(i); return true; }
            if (RemoveNodeFromChildren(siblings[i].Children, target)) return true;
        }
        return false;
    }

    /// <summary>
    /// Why <paramref name="folder"/> cannot be moved or deleted (<paramref name="action"/>), or null
    /// when it can. Asked by the folder tree before it opens a confirmation or picker, so the user
    /// hears the reason instead of confirming something that can only fail. Each action has its own
    /// whole sentence, so a translation is free to word it.
    ///
    /// <para>Here rather than in <c>MainWindow</c>: which folders can be managed is a state decision,
    /// and code-behind is not where those live (see the MVVM rules). An account this ViewModel has
    /// never heard of is allowed through — a guard is not the place to invent a refusal, and the
    /// backend still answers for itself.</para>
    /// </summary>
    public string? FolderCrudRefusal(MailFolderModel folder, FolderCrudAction action)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == folder.AccountId);
        if (account is null || !account.HasFixedSpecialFolders || folder.Kind == SpecialFolderKind.None)
            return null;

        return StringsHelper.Format(
            action == FolderCrudAction.Move ? Strings.MainVm_Pop3BuiltInCannotMove : Strings.MainVm_Pop3BuiltInCannotDelete,
            folder.ShownName);
    }

    /// <summary>What <see cref="FolderCrudRefusal(MailFolderModel, FolderCrudAction)"/> is asked about.</summary>
    public enum FolderCrudAction { Move, Delete }

    /// <summary>Creates a new folder under the given parent and refreshes the tree.</summary>
    public async Task CreateFolderAndRefreshAsync(Guid accountId, string? parentFolderName, string name)
    {
        StatusText = StringsHelper.Format(Strings.MainVm_CreatingFolder, name);
        IsBusy     = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _imap.CreateFolderAsync(accountId, parentFolderName, name, cts.Token);
            await RefreshFolderListAsync(accountId);
            StatusText = StringsHelper.Format(Strings.MainVm_FolderCreated, name);
        }
        catch (Exception ex)
        {
            StatusText = StringsHelper.Format(Strings.MainVm_FailedToCreateFolder, ex.Message);
            LogService.Log("CreateFolder", ex);
        }
        finally { IsBusy = false; }
    }

    // Set by CreateFolderReturningFoldersAsync (the folder-picker path) because that runs while the
    // modal picker's message loop is active — rebuilding the main-window folder tree then is the
    // documented re-entrancy crash (see CLAUDE.md "re-query the folder tree ... while the dialog's
    // loop is still active"). The rebuild is deferred to CommitPendingFolderTreeRebuild(), called
    // once the picker has closed.
    private bool _folderTreeRebuildPending;

    /// <summary>
    /// Creates a folder for the folder picker (move/copy-message flow) and returns the owning
    /// account's refreshed folder list so the picker — which holds a filtered copy of
    /// <see cref="CachedFolders"/> — can rebuild its own tree in place and select the new folder.
    /// Refreshes only the cache (not the main-window folder tree); that rebuild is deferred to
    /// <see cref="CommitPendingFolderTreeRebuild"/> because this runs inside the picker's modal
    /// loop.
    /// <para>On failure the exception is rethrown after the status text is set, because the picker
    /// is modal over this window and has to say the reason itself — "There is already a folder named
    /// 'Lists' there" is the user's to act on, and a bare "could not create" leaves them guessing
    /// (#794).</para>
    /// </summary>
    public async Task<IReadOnlyList<MailFolderModel>?> CreateFolderReturningFoldersAsync(
        Guid accountId, string? parentFolderName, string name)
    {
        StatusText = StringsHelper.Format(Strings.MainVm_CreatingFolder, name);
        IsBusy     = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await _imap.CreateFolderAsync(accountId, parentFolderName, name, cts.Token);
        }
        catch (Exception ex)
        {
            LogService.Log("CreateFolder", ex);
            // A timeout's own message is "A task was canceled", which tells a listener nothing.
            var reason = ex is OperationCanceledException ? Strings.MainVm_ServerDidNotAnswer : ex.Message;
            StatusText = StringsHelper.Format(Strings.MainVm_FailedToCreateFolder, reason);
            IsBusy     = false;
            throw new InvalidOperationException(reason, ex);
        }

        // Created. A refresh failing now must not be reported as the creation failing — the folder
        // exists, and a retry would only be told so. Hand back what is cached; the tree rebuild after
        // the picker closes picks the new folder up once the list can be read.
        try
        {
            var folderList = await _imap.GetFoldersAsync(accountId, cts.Token);
            // Until the picker closes the tree keeps its old shape, but its models are the cache's
            // (the merge), so counts that change meanwhile still reach it.
            // A picker closed while the server was answering has already committed, so it rebuilds
            // now; the View says which, as for Rename Folder.
            if (SetCachedFolders(accountId, folderList))
            {
                if (IsModalDialogOpen?.Invoke() ?? true) _folderTreeRebuildPending = true;
                else RebuildFolderListFromCache();
            }
            ApplyFolderListing(accountId, folderList, "folder-created");
            StatusText = StringsHelper.Format(Strings.MainVm_FolderCreated, name);
            // The cache's merged list, so the picker works on the models the tree and cache share.
            return _cachedFolders[accountId];
        }
        catch (Exception ex)
        {
            LogService.Log("CreateFolder: refresh after create", ex);
            _folderTreeRebuildPending = true;
            StatusText = StringsHelper.Format(Strings.MainVm_FolderCreatedNoRefresh, name);
            return _cachedFolders.TryGetValue(accountId, out var cached) ? cached : [];
        }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Rebuilds the main-window folder tree from cache if a folder was created or renamed via the
    /// picker while a modal was open. Safe to call unconditionally; a no-op when nothing is pending. Callers must
    /// invoke this only after the modal picker has closed (its message loop is dead).
    /// </summary>
    public void CommitPendingFolderTreeRebuild()
    {
        if (!_folderTreeRebuildPending) return;
        _folderTreeRebuildPending = false;
        RebuildFolderListFromCache();
        // A folder renamed inside the picker (#1083): the windows that follow renames hear of it now.
        FlushPendingFolderRenames();
    }

    /// <summary>
    /// Whether <paramref name="folder"/> already sits directly under <paramref name="destination"/>.
    ///
    /// <para>Worth checking because the picker now opens pre-selected on exactly that parent, so
    /// Enter is one keystroke away, and the outcome is not harmless: IMAP's <c>RENAME</c> to the
    /// same parent and name fails with a server error, and Graph's folder <c>/copy</c> succeeds —
    /// Graph allows duplicate display names — leaving a second copy of the folder and all its mail
    /// beside the original.</para>
    /// </summary>
    internal static bool IsAlreadyUnder(MailFolderModel folder, MailFolderModel destination)
    {
        if (folder.AccountId != destination.AccountId) return false;

        // Graph references the parent by id, and its ids are case-sensitive.
        if (folder.ParentId != null)
            return string.Equals(folder.ParentId, destination.FullName, StringComparison.Ordinal);

        // IMAP encodes the hierarchy in the separator-delimited FullName, so the destination is the
        // parent when the folder's path is the destination's plus exactly one more segment. Both
        // separators MailKit reports are accepted, the same pair FolderTreeBuilder detects between.
        var full = folder.FullName;
        var dest = destination.FullName;
        if (dest.Length == 0 || full.Length <= dest.Length + 1) return false;
        if (!full.StartsWith(dest, StringComparison.OrdinalIgnoreCase)) return false;
        if (full[dest.Length] is not ('/' or '.')) return false;

        return full.IndexOfAny(['/', '.'], dest.Length + 1) < 0;
    }

    /// <summary>
    /// Whether <paramref name="folder"/> is at the top level of its account — directly under the
    /// account in the folder tree, beside Inbox. Decided by building the tree the user sees from
    /// <paramref name="accountFolders"/>, so it agrees with it whichever way the account nests its
    /// folders: by path for IMAP, by parent id (with a top-level parent that is not in the list) for
    /// Microsoft 365 and POP3.
    /// </summary>
    internal static bool IsAtTopLevel(MailFolderModel folder, IEnumerable<MailFolderModel> accountFolders) =>
        FolderTreeBuilder.Build(accountFolders).Any(n =>
            n.Folder is { } f &&
            f.AccountId == folder.AccountId &&
            string.Equals(f.FullName, folder.FullName, StringComparison.Ordinal));

    /// <summary>
    /// What to say instead of moving or copying when <paramref name="node"/>'s folder is already
    /// where it would go; null when it is not. A null <paramref name="destination"/> is the top level
    /// of the folder's account (#954). Moving there again is not harmless — IMAP refuses a rename to
    /// the same name, and a Microsoft 365 copy beside the original makes a duplicate — so it is
    /// reported as a no-op, the same as picking the folder's own parent.
    /// </summary>
    private string? AlreadyThereMessage(FolderTreeNode node, MailFolderModel folder, MailFolderModel? destination)
    {
        if (destination != null)
            return IsAlreadyUnder(folder, destination)
                ? StringsHelper.Format(Strings.MainVm_FolderAlreadyIn, node.Label, destination.ShownName)
                : null;

        if (!_cachedFolders.TryGetValue(folder.AccountId, out var accountFolders) ||
            !IsAtTopLevel(folder, accountFolders))
            return null;

        return Accounts.FirstOrDefault(a => a.Id == folder.AccountId) is { } account
            ? StringsHelper.Format(Strings.MainVm_FolderAlreadyTopLevelOf, node.Label, account.AccountLabel)
            : StringsHelper.Format(Strings.MainVm_FolderAlreadyTopLevel, node.Label);
    }

    /// <summary>
    /// Moves a folder under <paramref name="destination"/>, or to the top level of its account when
    /// <paramref name="destination"/> is null (#954), and refreshes the tree.
    /// </summary>
    public async Task MoveFolderToAsync(FolderTreeNode node, MailFolderModel? destination)
    {
        if (node.Folder == null) return;
        if (AlreadyThereMessage(node, node.Folder, destination) is { } already)
        {
            SetStatusAndAnnounce(already);
            return;
        }
        StatusText = StringsHelper.Format(Strings.MainVm_MovingFolder, node.Label);
        IsBusy     = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _imap.MoveFolderAsync(
                node.Folder.AccountId,
                node.Folder.FullName,
                destination?.FullName,
                cts.Token);
            // Hidden folders inside it now have other names; drop the old ones before the refresh
            // builds the tree, so they cannot hide a folder created at the old path later (#963).
            ForgetHiddenFolders(node.Folder.AccountId, node.Folder.FullName);
            // Favorites the same way (#1056): a favorite does not follow its folder through a move.
            ForgetFavoriteFolders(node.Folder.AccountId, node.Folder.FullName);
            await RefreshFolderListAsync(node.Folder.AccountId, alwaysRebuild: true);
            StatusText = destination == null
                ? StringsHelper.Format(Strings.MainVm_FolderMovedTopLevel, node.Label)
                : StringsHelper.Format(Strings.MainVm_FolderMoved, node.Label);
        }
        catch (Exception ex)
        {
            StatusText = StringsHelper.Format(Strings.MainVm_FailedToMoveFolder, ex.Message);
            LogService.Log("MoveFolder", ex);
        }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Copies a folder (and all its messages) under <paramref name="destination"/>, or to the top
    /// level of its account when <paramref name="destination"/> is null (#954), and refreshes the tree.
    /// </summary>
    public async Task CopyFolderToAsync(FolderTreeNode node, MailFolderModel? destination)
    {
        if (node.Folder == null) return;
        if (AlreadyThereMessage(node, node.Folder, destination) is { } already)
        {
            SetStatusAndAnnounce(already);
            return;
        }
        StatusText = StringsHelper.Format(Strings.MainVm_CopyingFolder, node.Label);
        IsBusy     = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            await _imap.CopyFolderAsync(
                node.Folder.AccountId,
                node.Folder.FullName,
                destination?.FullName,
                cts.Token);
            await RefreshFolderListAsync(node.Folder.AccountId);
            StatusText = destination == null
                ? StringsHelper.Format(Strings.MainVm_FolderCopiedTopLevel, node.Label)
                : StringsHelper.Format(Strings.MainVm_FolderCopied, node.Label);
        }
        catch (Exception ex)
        {
            StatusText = StringsHelper.Format(Strings.MainVm_FailedToCopyFolder, ex.Message);
            LogService.Log("CopyFolder", ex);
        }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Deletes the folder after asking, its messages going to Trash, or on an account with no Trash
    /// deleted with it once the user agrees to that (#1263), and refreshes the tree. Returns true if the
    /// deletion happened, false if it was declined, refused or failed.
    /// </summary>
    public async Task<bool> DeleteFolderAsync(FolderTreeNode node)
    {
        // Never hand the backend a view, an aggregate or a heading: a saved view has no account, and
        // its empty id came back from the server as "Account 00000000-… is not connected" (#1102).
        // Asked first, so a heading or a path segment is refused in words rather than ignored.
        if (DeleteFolderRefusal(node) is { } refusal)
        {
            RefuseFolderDelete(refusal);
            return false;
        }
        // Never true once the refusal above has passed (it refuses every heading and every item with
        // no folder); kept so the compiler knows node.Folder is set from here on.
        if (node.Folder == null || node.IsHeader) return false;

        // No server lets the Inbox be deleted (#1274), and the backend would only find that out after
        // moving every message in it to Trash. Refused before the question, like Trash, every time,
        // and ahead of the one-at-a-time guard below, so it is refused even while another Delete
        // Folder is asking (said then, rather than shown: see RefuseFolderDelete).
        if (IsInboxFolder(node.Folder) && IsStandardFolder(node.Folder))
        {
            RefuseFolderDelete(StringsHelper.Format(Strings.MainVm_InboxCannotBeDeleted, node.Label));
            return false;
        }

        // The account's own Sent, Drafts, Junk, Archive and the rest: the standard folders Rename
        // refuses too (#1281). Saving drafts and filing sent copies rely on them. Refused before the
        // lookup and the question, like the Inbox. A folder the tree shows as Trash goes on to the
        // lookup, which says it is this account's Trash, or refuses it as a standard folder if it is
        // another of the account's own.
        if (IsStandardFolder(node.Folder) && node.Folder.Kind != SpecialFolderKind.Trash)
        {
            RefuseFolderDelete(StandardFolderCannotBeDeleted(node.Label));
            return false;
        }

        // One at a time. The Trash lookup below is a server round trip before the question, and a
        // second Delete pressed meanwhile would otherwise ask a second question over the first (#1211).
        // Released once the question is answered, so the delete itself blocks nothing. Each request
        // holds its own token, so one finishing later never releases a newer request's question.
        if (_folderDeleteQuestion != null) return false;
        var mine = new object();
        _folderDeleteQuestion = mine;
        try { return await DeleteFolderAfterRefusalsAsync(node); }
        finally { if (ReferenceEquals(_folderDeleteQuestion, mine)) _folderDeleteQuestion = null; }
    }

    // Set while a Delete Folder request is looking up Trash or asking; null otherwise.
    private object? _folderDeleteQuestion;

    /// <summary>The title of Delete Folder's questions and of the box that refuses it.</summary>
    internal static string DeleteFolderTitle => Strings.MainVm_DeleteFolderTitle;

    /// <summary>
    /// Set by the View to show a message in an owned box with an OK button. Parameters: message,
    /// title. Delete Folder's refusals come this way, so a screen reader reads them as the box opens,
    /// as for any Windows message box, rather than as an announcement the speech for focus coming
    /// back can cut off, and whatever the user's announcement settings are.
    /// </summary>
    public Action<string, string>? InformationRequested { get; set; }

    /// <summary>
    /// Says why Delete Folder can't delete what it was given (a heading, a view, Trash, the Inbox and
    /// the rest): in an OK box titled Delete Folder, and in the status bar without speaking it, which
    /// the box already does. With no View to show the box (tests, say), the status bar says it as a
    /// Result instead, so the refusal is never silent.
    /// <para>The box takes part in Delete Folder's one-at-a-time guard (#1211), so one box never
    /// opens over another. While another Delete Folder request is looking up Trash or asking, the
    /// refusal is said as a Result rather than shown: its question would otherwise open inside this
    /// box's message loop, on top of it. While the box is open, the guard is held, so a request that
    /// gets to its question meanwhile asks nothing, as it does while another question is open.</para>
    /// </summary>
    public void RefuseFolderDelete(string refusal) => RefuseFolderDelete(refusal, holdsQuestion: false);

    /// <param name="refusal">What to say.</param>
    /// <param name="holdsQuestion">True when the caller already holds the guard: Delete Folder's own
    /// Trash refusal, between its lookup and its question.</param>
    private void RefuseFolderDelete(string refusal, bool holdsQuestion)
    {
        if (InformationRequested is not { } show || (!holdsQuestion && _folderDeleteQuestion != null))
        {
            SetStatusAndAnnounce(refusal);
            return;
        }
        SetStatusSilently(refusal);
        if (holdsQuestion)
        {
            show(refusal, DeleteFolderTitle);
            return;
        }
        var mine = new object();
        _folderDeleteQuestion = mine;
        try { show(refusal, DeleteFolderTitle); }
        finally { if (ReferenceEquals(_folderDeleteQuestion, mine)) _folderDeleteQuestion = null; }
    }

    /// <summary>Delete Folder's refusal of a standard folder other than Inbox and Trash (#1281).</summary>
    internal static string StandardFolderCannotBeDeleted(string label) =>
        StringsHelper.Format(Strings.MainVm_StandardFolderCannotBeDeleted, label);

    /// <summary>
    /// The Delete Folder question. An account whose folders were listed and hold no Trash has its
    /// folder's mail deleted for good, and is told so (#1263); otherwise the mail goes to Trash. A
    /// lookup that failed keeps the Trash wording: the backend deletes mail for good only when told
    /// the user agreed, and otherwise refuses, which asks this question again with the no-Trash wording.
    /// </summary>
    internal static string DeleteFolderQuestion(string label, TrashLookup trash) => trash.AccountHasNoTrash
        ? StringsHelper.Format(Strings.MainVm_DeleteFolderNoTrashQuestion, label)
        : StringsHelper.Format(Strings.MainVm_DeleteFolderQuestion, label);

    private async Task<bool> DeleteFolderAfterRefusalsAsync(FolderTreeNode node)
    {
        if (node.Folder == null) return false;

        // Its mail goes to Trash, so Trash itself can't be deleted. Said before the question rather
        // than as a failure after it (#1211), in the refusal box, every time. A lookup that fails
        // keeps the Trash wording: the backend refuses Trash itself too, stops if it can't tell where
        // Trash is, and refuses to delete mail for good without agreement, which asks again below
        // with the no-Trash wording (#1263). The refusal is outside the try, so nothing the box does
        // is taken for a failed lookup that goes on to ask.
        var trash = TrashLookup.Unknown;
        try
        {
            using var lookupCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            trash = await _imap.FindTrashFolderAsync(node.Folder.AccountId, lookupCts.Token);
        }
        catch (Exception ex) { LogService.Log("DeleteFolder: Trash lookup before asking failed", ex); }
        if (trash.Folder is { } t && string.Equals(t.FullName, node.Folder.FullName, StringComparison.Ordinal))
        {
            RefuseFolderDelete(StringsHelper.Format(Strings.MainVm_TrashCannotBeDeleted, node.Label), holdsQuestion: true);
            return false;
        }
        // Another folder the account has as Trash (a second one the server tags, say), or its Trash
        // when the lookup failed, is still a standard folder (#1281). A folder that only shares the
        // name, such as a stray "Deleted Messages", is the user's, and is asked about as any other.
        if (IsStandardFolder(node.Folder))
        {
            RefuseFolderDelete(StandardFolderCannotBeDeleted(node.Label), holdsQuestion: true);
            return false;
        }

        // Owned, with No the default: the question comes a server round trip after the key press (#999).
        var confirmed = DestructiveConfirmationRequested?.Invoke(
            DeleteFolderQuestion(node.Label, trash),
            DeleteFolderTitle) == true;
        // The guard covers the lookup and the questions only; once answered, another folder can be
        // deleted while this one still is, as before. This request holds it here (DeleteFolderAsync
        // took it), so releasing it releases no one else's.
        _folderDeleteQuestion = null;
        if (!confirmed) return false;
        // Mail is deleted for good only when the question said so. If the backend then finds no Trash
        // after all (the lookup above failed, or Trash went in the meantime), it changes nothing and
        // says so, and the user is asked again with the no-Trash wording.
        var deleteMailIfNoTrash = trash.AccountHasNoTrash;

        StatusText = StringsHelper.Format(Strings.MainVm_DeletingFolder, node.Label);
        IsBusy     = true;
        try
        {
            while (true)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    await _imap.DeleteFolderAsync(node.Folder.AccountId, node.Folder.FullName, deleteMailIfNoTrash, cts.Token);
                    break;
                }
                catch (TrashFolderNotFoundException) when (!deleteMailIfNoTrash)
                {
                    IsBusy = false;
                    // Asked under the guard again, with a token of its own, so it never opens over
                    // another request's question (#1211). If one is being asked or looked up for,
                    // nothing is deleted rather than ask over it.
                    var permanent = false;
                    if (_folderDeleteQuestion == null)
                    {
                        var again = new object();
                        _folderDeleteQuestion = again;
                        try
                        {
                            permanent = DestructiveConfirmationRequested?.Invoke(
                                DeleteFolderQuestion(node.Label, TrashLookup.None), DeleteFolderTitle) == true;
                        }
                        finally { if (ReferenceEquals(_folderDeleteQuestion, again)) _folderDeleteQuestion = null; }
                    }
                    if (!permanent)
                    {
                        SetStatusSilently(StringsHelper.Format(Strings.MainVm_FolderNotDeleted, node.Label));
                        return false;
                    }
                    deleteMailIfNoTrash = true;
                    StatusText = StringsHelper.Format(Strings.MainVm_DeletingFolder, node.Label);
                    IsBusy     = true;
                }
            }

            // If the deleted folder was selected, fall back to All Mail
            if (SelectedFolder?.FullName == node.Folder.FullName)
            {
                FallBackToAllMail();
                await FetchAllMailAsync();
            }

            // Remove the folder immediately rather than via a server re-fetch — Graph is eventually
            // consistent and can still return the just-deleted folder for a brief window. Drop it
            // from the flat cache (so a later full rebuild stays correct) and splice the node out of
            // the live tree in place, which preserves every other folder's expansion state and lets
            // the View land focus on the neighbour (a full rebuild would collapse and reset focus).
            RemoveFolderFromCacheOptimistically(node.Folder.AccountId, node.Folder);
            RemoveNodeFromTree(node);
            ForgetHiddenFolders(node.Folder.AccountId, node.Folder.FullName);
            // The splice above takes out only the node deleted from, so when the folder was a
            // favorite (#1056) its other copy — in Favorites, or under its account — goes in a rebuild,
            // which the cache, already without the folder, makes correct.
            // The same goes for a folder deleted from its copy under a saved view (#1102): the copy
            // under its account is still in the tree until a rebuild.
            var forgotFavorite = ForgetFavoriteFolders(node.Folder.AccountId, node.Folder.FullName);
            var deleted = node.Folder;
            if (forgotFavorite ||
                (FolderTree != null && FlattenAllNodes(FolderTree).Any(n =>
                    n.Folder is { } f && f.AccountId == deleted.AccountId &&
                    string.Equals(f.FullName, deleted.FullName, StringComparison.Ordinal))))
                BuildFolderTree();
            // The folder's mail went to Trash, when the account has one, whose badge — part of its
            // spoken name — would otherwise keep the old count until the next full folder fetch (#794).
            ScheduleFolderCountRefresh(node.Folder.AccountId);
            StatusText = StringsHelper.Format(Strings.MainVm_FolderDeleted, node.Label);
            return true;
        }
        catch (StandardFolderRefusedException)
        {
            // The server's folder list says this is one of the account's own standard folders,
            // though the one the tree was built from did not (it changed since, #1281). Nothing was
            // moved. Said in the refusal box like the rest, and marked, so asking again is refused
            // before the question.
            IsBusy = false;
            node.Folder.IsOwnStandard = true;
            RefuseFolderDelete(StandardFolderCannotBeDeleted(node.Label));
            return false;
        }
        catch (Exception ex)
        {
            StatusText = StringsHelper.Format(Strings.MainVm_FailedToDeleteFolder, ex.Message);
            LogService.Log("DeleteFolder", ex);
            return false;
        }
        finally { IsBusy = false; }
    }

    // ── Message move / copy ───────────────────────────────────────────────────

    /// <summary>
    /// Whether every one of these messages already lives in <paramref name="destination"/>.
    ///
    /// <para>Neither backend refuses this. A same-folder copy duplicates every message where it
    /// already is, and a same-folder IMAP <c>UID MOVE</c> re-creates them under new UIDs while the
    /// code below deletes the old ids from the local store and the list — so the messages disappear
    /// from view until that folder next syncs. Both are worth a keystroke of protection now that the
    /// picker opens pre-selected on the folder the messages came from: activating "Copy to Folder…"
    /// with Enter and a repeated keypress would otherwise be enough.</para>
    /// </summary>
    private static bool AlreadyIn(IReadOnlyList<MailMessageSummary> messages, MailFolderModel destination) =>
        messages.All(m => m.AccountId == destination.AccountId &&
                          string.Equals(m.FolderName, destination.FullName, StringComparison.Ordinal));

    // ── Last message destination (#515) ───────────────────────────────────────
    //
    // Filing is repetitive: a run of messages usually goes to the same place, and reopening the
    // picker on the folder they came out of meant walking the tree to that place again every time.
    // The destination of the last successful move (and, separately, copy) is remembered per account
    // and becomes where the picker opens.

    /// <summary>
    /// Records where messages were just filed, so the next picker opens there. Called only after
    /// the server operation succeeded — a move that failed is not somewhere the user filed
    /// anything, and offering it next time would be a lie about what happened.
    /// </summary>
    private void RememberMessageDestination(MailFolderModel destination, bool copy)
    {
        // Never a virtual folder: those are not legal destinations, so one cannot get here.
        // Guarded anyway, because writing a sentinel into config.ini is the shape of bug #520's
        // saved-view corruption, and the entry point is where that is cheap to prevent. Not a
        // hand-rolled NUL test: the per-account "All Mail", saved-view and contact-mail sentinels
        // carry a REAL AccountId, so a check for Guid.Empty passes every one of them through.
        if (destination.AccountId == Guid.Empty ||
            string.IsNullOrEmpty(destination.FullName) ||
            IsVirtualFolder(destination))
            return;

        var cfg = _configService.Load();
        if (!cfg.Accounts.TryGetValue(destination.AccountId, out var ovr))
            cfg.Accounts[destination.AccountId] = ovr = new AccountOverrideConfig();

        var current = copy ? ovr.LastCopyFolder : ovr.LastMoveFolder;
        var lastChanged = !string.Equals(current, destination.FullName, StringComparison.Ordinal);
        if (lastChanged)
        {
            if (copy) ovr.LastCopyFolder = destination.FullName;
            else      ovr.LastMoveFolder = destination.FullName;
        }

        // The recent folders the Move and Copy submenus offer: one list for both. Not kept while the
        // submenus are off, so turning them on starts from what is filed after, not from before.
        // Filing to the folder already at the top of the merged list changes nothing anyone sees, so it
        // is not rewritten either.
        var recentChanged = cfg.RecentFolderCount > 0 &&
                            !RecentFolderList.IsNewest(cfg, destination.AccountId, destination.FullName);
        if (recentChanged)
            RecentFolderList.Record(ovr.RecentFolders, destination.FullName, RecentFolderList.NextUse(cfg, DateTime.UtcNow));

        if (!lastChanged && !recentChanged)
            return;   // already what we would write; do not rewrite the file on every move

        // The write is the convenience, not the operation. This runs inside the move's try block,
        // where an escaping IO exception — an antivirus holding the temp file across the rename, a
        // full disk, a read-only profile — would be caught as "Failed to move" for a move the
        // server completed and the list has already dropped, and would skip the focus return that
        // follows it. Remembering where the user filed must never be able to misreport the filing.
        try
        {
            _configService.Save(cfg);
        }
        catch (Exception ex)
        {
            LogService.Log("RememberMessageDestination: saving the last destination", ex);
        }
    }

    /// <summary>
    /// Where a Move/Copy to Folder picker should open for <paramref name="messages"/>: the folder
    /// this account last filed to, when it is still there. Null means nothing is remembered that
    /// still resolves, and the caller falls back to the folder the messages came from (#490).
    /// </summary>
    /// <param name="copy">Ask for the copy destination rather than the move one.</param>
    public MailFolderModel? LastDestinationFor(IReadOnlyList<MailMessageSummary> messages, bool copy)
    {
        // One account only. Destinations are account-scoped — the backends move by folder name over
        // the source account's connection — so with a selection spanning accounts there is no one
        // remembered folder that is right for all of it.
        var accountIds = messages.Select(m => m.AccountId).Distinct().Take(2).ToList();
        if (accountIds.Count != 1) return null;

        var accountId = accountIds[0];
        var cfg = _configService.Load();
        if (!cfg.Accounts.TryGetValue(accountId, out var ovr)) return null;

        var remembered = copy ? ovr.LastCopyFolder : ovr.LastMoveFolder;
        if (string.IsNullOrEmpty(remembered)) return null;

        // Resolved against the folders that actually exist now. A folder the user has since
        // deleted, renamed, or moved simply is not found, and the picker opens where it used to.
        return _cachedFolders.TryGetValue(accountId, out var folders)
            ? folders.FirstOrDefault(f => string.Equals(f.FullName, remembered, StringComparison.Ordinal))
            : null;
    }

    /// <summary>
    /// Moves the given messages to a destination folder and removes them from the current view.
    /// Messages from the destination's own account move with the server's MOVE; messages from another
    /// account are copied across and their originals put in their own account's Trash (#929). If the
    /// move stops partway, the messages that did move still leave the list, and the user is told how
    /// many went.
    /// </summary>
    public async Task<bool> MoveSelectedMessagesToFolderAsync(
        IReadOnlyList<MailMessageSummary> messages, MailFolderModel destination, bool moveFocus = true,
        List<MailMessageSummary>? movedOut = null)
    {
        if (messages.Count == 0) return false;

        if (AlreadyIn(messages, destination))
        {
            SetStatusAndAnnounce(StringsHelper.Count(messages.Count, Strings.MainVm_AlreadyIn_One, Strings.MainVm_AlreadyIn_Other, destination.ShownName));
            return false;
        }
        if (!CanTakeMessagesInto(messages, destination, move: true)) return false;

        // A single move is silent, as a single delete is (#667): it would talk over the message being read.
        SetStatus(StringsHelper.Count(messages.Count, Strings.MainVm_MovingMessages_One, Strings.MainVm_MovingMessages_Other),
            messages.Count == 1 ? AnnouncementCategory.Silent : AnnouncementCategory.MessageAction);
        IsBusy = true;
        // The caller's list when it wants to know which went even if the move stopped partway (a paste,
        // which then keeps only the rest on the clipboard).
        var moved = movedOut ?? new List<MailMessageSummary>(messages.Count);
        var notRemoved = new List<MailMessageSummary>();
        try
        {
            // Own token per move (same rationale as delete) — a follow-up action no longer cancels
            // this move's in-flight IMAP work. Cancels only at app shutdown. (#311)
            using var actionCts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
            await TransferAsync(messages, destination, move: true, moved, notRemoved, actionCts.Token);
            RefreshDestinationCounts(messages, destination);
            RemoveFiledRows(moved, moveFocus, () =>
            {
                RememberMessageDestination(destination, copy: false);
                _sounds?.Play(SoundEvent.MessageMoved);
                var text = StringsHelper.Count(moved.Count, Strings.MainVm_MovedTo_One, Strings.MainVm_MovedTo_Other, DestinationLabel(messages, destination));
                if (Messages.Count == 0)
                    // As delete says it: no next row is being read, so there is nothing to interrupt, and "empty"
                    // is a state the user cannot otherwise get from a list that shows nothing.
                    SetStatus(StringsHelper.Format(Strings.MainVm_TwoSentences, text, Strings.MainVm_FolderNowEmpty), AnnouncementCategory.MessageAction);
                else if (moved.Count == 1 && moveFocus)
                    // Self-evident, as a single delete is (#667): the row has gone and the next one has just
                    // been read, and the destination was the user's own choice a moment ago. Status bar only.
                    // Not so from the folder tree (a paste, #929): the user is on a folder, not the list, and
                    // would hear nothing at all.
                    SetStatusSilently(text);
                else
                    SetStatus(text, AnnouncementCategory.MessageAction);
            });
            return true;
        }
        catch (OperationCanceledException) when (moved.Count == 0)
        {
            SetStatus(Strings.MainVm_MoveCancelled, AnnouncementCategory.MessageAction);
        }
        catch (Exception ex)
        {
            LogService.Log("MoveMessages", ex);
            _sounds?.Play(SoundEvent.ActionFailed);
            // A Result, not MessageAction, as a failed delete is, so the failure is heard even with message-
            // action announcements turned off.
            if (moved.Count > 0 || notRemoved.Count > 0) RefreshDestinationCounts(messages, destination);
            if (moved.Count == 0 && notRemoved.Count == 0)
            {
                SetStatus(StringsHelper.Format(Strings.MainVm_FailedToMove, ex.Message), AnnouncementCategory.Result);
            }
            else
            {
                // Those that went have gone from the server's view of this folder; leaving their rows would
                // show messages that are no longer here.
                var where = DestinationLabel(messages, destination);
                var rest = ex is OriginalsNotRemovedException
                    ? StringsHelper.Count(notRemoved.Count, Strings.MainVm_OriginalsNotRemoved_One, Strings.MainVm_OriginalsNotRemoved_Other, ex.Message)
                    : StringsHelper.Format(Strings.MainVm_RestNotMoved, ex.Message);
                RemoveFiledRows(moved, moveFocus, () => SetStatus(
                    StringsHelper.Format(Strings.MainVm_TwoSentences,
                        StringsHelper.Format(Strings.MainVm_MovedSome, moved.Count, messages.Count, where), rest),
                    AnnouncementCategory.Result));
            }
        }
        finally
        {
            IsBusy = false;
            // Copied across already, so not to be pasted again: a second paste would make a second copy.
            movedOut?.AddRange(notRemoved);
        }
        return false;
    }

    /// <summary>
    /// Copies the given messages to a destination folder without removing them from the current view.
    /// Within one account this is the server's COPY; from another account each original is copied
    /// across (#929).
    /// </summary>
    public async Task<bool> CopySelectedMessagesToFolderAsync(IReadOnlyList<MailMessageSummary> messages, MailFolderModel destination)
    {
        if (messages.Count == 0) return false;

        if (AlreadyIn(messages, destination))
        {
            SetStatusAndAnnounce(StringsHelper.Count(messages.Count, Strings.MainVm_AlreadyIn_One, Strings.MainVm_AlreadyIn_Other, destination.ShownName));
            return false;
        }
        if (!CanTakeMessagesInto(messages, destination, move: false)) return false;

        StatusText = StringsHelper.Count(messages.Count, Strings.MainVm_CopyingMessages_One, Strings.MainVm_CopyingMessages_Other);
        IsBusy     = true;
        var copied = new List<MailMessageSummary>(messages.Count);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
            // A deadline only for the server's own COPY: copying across accounts downloads every message,
            // and a fixed minute would cut a large selection off partway.
            if (messages.All(m => m.AccountId == destination.AccountId))
                cts.CancelAfter(TimeSpan.FromSeconds(60));
            await TransferAsync(messages, destination, move: false, copied, [], cts.Token);
            RefreshDestinationCounts(messages, destination);

            RememberMessageDestination(destination, copy: true);

            SetStatusAndAnnounce(StringsHelper.Count(messages.Count, Strings.MainVm_CopiedTo_One, Strings.MainVm_CopiedTo_Other, DestinationLabel(messages, destination)));
            return true;
        }
        catch (Exception ex)
        {
            LogService.Log("CopyMessages", ex);
            _sounds?.Play(SoundEvent.ActionFailed);
            // A Result, as a failed move is, so the failure is heard: setting the status text alone
            // spoke it only to someone with background status announcements on.
            SetStatus(copied.Count == 0
                ? StringsHelper.Format(Strings.MainVm_FailedToCopy, ex.Message)
                : StringsHelper.Format(Strings.MainVm_CopiedSome, copied.Count, messages.Count, DestinationLabel(messages, destination), ex.Message),
                AnnouncementCategory.Result);
        }
        finally { IsBusy = false; }
        return false;
    }

    /// <summary>
    /// The destination's unread count changes when unread messages arrive in it. Within one account the
    /// source refresh (RemoveFiledRows) covers it; another account needs its own.
    /// </summary>
    private void RefreshDestinationCounts(IReadOnlyList<MailMessageSummary> messages, MailFolderModel destination)
    {
        if (messages.Any(m => !m.IsRead) && messages.Any(m => m.AccountId != destination.AccountId))
            ScheduleFolderCountRefresh(destination.AccountId);
    }
    /// <summary>
    /// False, having said why, when some of the messages come from another account and the
    /// destination's account cannot take messages from elsewhere (Microsoft 365 for now: Graph files a
    /// message created from its original as a draft).
    /// </summary>
    private bool CanTakeMessagesInto(IReadOnlyList<MailMessageSummary> messages, MailFolderModel destination, bool move)
    {
        if (messages.All(m => m.AccountId == destination.AccountId) || _imap.CanAppendMessages(destination.AccountId))
            return true;
        SetStatus(StringsHelper.Format(move ? Strings.MainVm_CannotMoveFromOtherAccount : Strings.MainVm_CannotCopyFromOtherAccount,
                  DestinationLabel(messages, destination)), AnnouncementCategory.Result);
        _sounds?.Play(SoundEvent.ActionFailed);
        return false;
    }

    /// <summary>Whether the folder picker may offer this account's folders to messages from another account.</summary>
    public bool CanTakeMessagesFromOtherAccounts(Guid accountId) => _imap.CanAppendMessages(accountId);

    /// <summary>
    /// The destination as the user should hear it: the folder name, and the account too when it is not
    /// where the messages came from, since "moved to Inbox" says nothing about which Inbox.
    /// </summary>
    private string DestinationLabel(IReadOnlyList<MailMessageSummary> messages, MailFolderModel destination)
    {
        if (messages.All(m => m.AccountId == destination.AccountId)) return destination.ShownName;
        var account = Accounts.FirstOrDefault(a => a.Id == destination.AccountId);
        return account == null ? destination.ShownName : StringsHelper.Format(Strings.MainVm_FolderInAccountName, destination.ShownName, account.AccountLabel);
    }

    /// <summary>
    /// The messages by account and folder, with their ids as they are now. Called before the first wait of a
    /// delete, archive or move: a reload meanwhile can turn a row into another folder's copy of its message
    /// (<see cref="MailMessageSummary.CopyLoadedStateFrom"/>), and that copy's id in this folder is some other message.
    /// </summary>
    private static List<((Guid AccountId, string FolderName) Key, List<MailMessageSummary> Messages, List<string> Ids)> BatchesOf(
        IEnumerable<MailMessageSummary> messages) =>
        messages.GroupBy(m => (m.AccountId, m.FolderName))
            .Select(g => (g.Key, g.ToList(), g.Select(m => m.MessageId).ToList())).ToList();

    /// <summary>
    /// Moves or copies the messages into <paramref name="destination"/>, adding each one to
    /// <paramref name="done"/> as it lands, so a caller that catches a failure knows exactly which went.
    /// Messages already in the destination's account use the server's own MOVE or COPY, one request per
    /// source folder. Messages from another account go one at a time: the original is downloaded, added
    /// to the destination, and — for a move — only then put in its own account's Trash, so a failure at
    /// any step never loses a message (at worst it is in both places).
    /// </summary>
    private async Task TransferAsync(IReadOnlyList<MailMessageSummary> messages, MailFolderModel destination,
                                     bool move, List<MailMessageSummary> done, List<MailMessageSummary> notRemoved,
                                     CancellationToken ct)
    {
        var acrossAccounts = messages.Count(m => m.AccountId != destination.AccountId);
        var progress = move ? Strings.MainVm_MovingProgress : Strings.MainVm_CopyingProgress;
        var position = 0;

        foreach (var (key, group, ids) in BatchesOf(messages))
        {
            if (key.AccountId == destination.AccountId)
            {
                if (move)
                {
                    await _imap.MoveMessagesAsync(key.AccountId, key.FolderName, ids, destination.FullName, ct);
                    if (!OnlineMode)
                        await _localStore.DeleteSummariesAsync(key.AccountId, key.FolderName, ids);
                }
                else
                {
                    await _imap.CopyMessagesAsync(key.AccountId, key.FolderName, ids, destination.FullName, ct);
                }
                done.AddRange(group);
                position += ids.Count;
                continue;
            }

            // Copied across one at a time; for a move, the originals of those that landed are then removed
            // together, in one request for the folder, even when a later copy failed.
            var landed = new List<MailMessageSummary>();
            var landedIds = new List<string>();
            Exception? failure = null;
            try
            {
                foreach (var (message, id) in group.Zip(ids))
                {
                    ct.ThrowIfCancellationRequested();
                    position++;
                    if (acrossAccounts > 1)
                        SetStatus(StringsHelper.Format(progress, position, messages.Count), AnnouncementCategory.Status);

                    using (var original = new MemoryStream())
                    {
                        await _imap.CopyOriginalMessageToAsync(key.AccountId, key.FolderName, id, original, ct);
                        if (original.Length == 0)
                            throw new MessageOriginalUnavailableException(Strings.MainVm_ServerReturnedEmpty);
                        original.Position = 0;
                        await _imap.AppendMessageAsync(destination.AccountId, destination.FullName, original,
                                                       message.IsRead, message.IsFlagged, message.Date, ct);
                    }
                    if (move) { landed.Add(message); landedIds.Add(id); }
                    else done.Add(message);
                }
            }
            catch (Exception ex) { failure = ex; }

            if (move && landed.Count > 0)
            {
                try
                {
                    // Already in Trash: it cannot go to Trash again (an IMAP MOVE onto itself), and the copy
                    // that has just landed is what the user meant to keep, so the original is deleted.
                    if (IsTrashFolder(key.AccountId, key.FolderName))
                        await _imap.PermanentlyDeleteBatchAsync(key.AccountId, key.FolderName, landedIds, ct);
                    else
                        await _imap.MoveToTrashBatchAsync(key.AccountId, key.FolderName, landedIds, ct);
                    if (!OnlineMode)
                        await _localStore.DeleteSummariesAsync(key.AccountId, key.FolderName, landedIds);
                    done.AddRange(landed);
                }
                catch (Exception ex)
                {
                    // Copied but still where it was: in both places, never lost. Reported, and kept apart
                    // from the failures so a paste does not copy it across a second time.
                    notRemoved.AddRange(landed);
                    failure ??= new OriginalsNotRemovedException(ex);
                }
            }

            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>Messages were copied to the other account, but their originals could not be removed.</summary>
    private sealed class OriginalsNotRemovedException(Exception inner) : Exception(inner.Message, inner);

    // The same lookup Delete uses to decide a message is in Trash (#1282), so the two never disagree.
    private bool IsTrashFolder(Guid accountId, string folderName) =>
        CachedFolder(accountId, folderName)?.Kind == SpecialFolderKind.Trash;
    /// <summary>
    /// After messages have moved away: takes their rows out of the list, landing focus first as delete
    /// does (#670), and refreshes the folder counts. <paramref name="reportOutcome"/> runs after the rows
    /// have gone and before any queued focus move, which is where the outcome is spoken.
    /// </summary>
    private void RemoveFiledRows(List<MailMessageSummary> leaving, bool moveFocus, Action reportOutcome)
    {
        if (leaving.Count == 0) { reportOutcome(); return; }

        // Moving an unread message changes both the source and destination folder counts; refresh
        // after the server move lands (only when an unread message actually moved) (#227 follow-up).
        if (leaving.Any(m => !m.IsRead))
            foreach (var acctId in leaving.Select(m => m.AccountId).Distinct())
                ScheduleFolderCountRefresh(acctId);

        // The open message may be one of those leaving: clear the reading pane first, as delete, archive
        // and unwatch do, or it keeps showing a message that is no longer in the list.
        var selectionLeaving = SelectedMessage != null && leaving.Contains(SelectedMessage);
        // It can go without the selection, which then stays, or with nothing selected. Focus follows only if
        // the user is still in it.
        var openLeaving = IsOpenMessageAmong(leaving);
        var keep = SelectionToKeep(leaving);
        var leavingTheMessage = openLeaving && !selectionLeaving && IsReadingHere();
        // In a tab the user was in the message, not on its row, so they have moved on once they are in another pane.
        var besideTheMessage = openLeaving && !IsMessageListAreaVisible && SidePaneHasFocusQuery?.Invoke() == true;
        var pageCloses = IsMessageOpen && (selectionLeaving || openLeaving);
        // An empty list has no row to land on. One this empties is given focus below, before its rows go.
        var focusList = pageCloses && moveFocus && IsReadingHere() && (LeavesTheListAsItIs(leaving) || Messages.Count == 0);
        if (selectionLeaving || openLeaving)
        {
            MessageDetail = null;
            IsMessageOpen = false;
        }
        CloseTabsOf(leaving, pageCloses);
        var landFocus = (selectionLeaving || leavingTheMessage) && moveFocus && !besideTheMessage;

        // Land focus on the surviving row before the moved rows leave, as delete does (#670): removing the
        // row that holds keyboard focus is what a screen reader describes as "unavailable". Only when the
        // selection is among them: this runs after the server move, and the user may have moved on.
        // With moveFocus false (a paste from the folder tree, #929), or the user in another pane, focus stays
        // where they are, and only the selection moves off the rows that are leaving.
        var landed = landFocus ? LandFocusBeforeRemoval(leaving, parkOnEmptyList: true, keep) : null;
        if (selectionLeaving && !landFocus && ViewMode == ViewMode.Messages)
            SelectedMessage = FindSurvivorOf(leaving);
        foreach (var msg in leaving)
            Messages.Remove(msg);

        // Was missing the To-view branch before §2.1; helper covers all three.
        RebuildActiveGroupView();

        reportOutcome();

        if (ViewMode == ViewMode.Messages)
        {
            // Only when the user was on a moved row or in a moved message, and LandFocusBeforeRemoval could
            // not land (a second focus move reads the row out twice). Otherwise the user has moved on while
            // the server move ran, and focus stays where they put it.
            if (landFocus && Messages.Count > 0 && (landed == null || !Messages.Contains(landed)))
                MessageListFocusRequested?.Invoke();
        }
        else if (selectionLeaving)
        {
            // Conversations/From/To: LandOnX in the view handles focus after the rebuild. Clear the moved
            // selection, as delete, archive and unwatch do, so the per-message hotkeys don't act on a
            // message that has gone.
            SelectedMessage = null;
        }
        if (focusList && !besideTheMessage) MessagePanelFocusRequested?.Invoke(true);
    }
    // ── Copy, cut and paste messages (#929) ──────────────────────────────────

    /// <summary>The messages waiting to be pasted. See <see cref="ViewModels.MessageClipboard"/>.</summary>
    public MessageClipboard MessageClipboard { get; } = new();

    // ── Opening .eml files and attached emails (#939) ─────────────────────────

    // Holds messages that are in no mailbox. Null where nothing can be opened (tests that do not
    // exercise it); the router sends its account id to it in the app.
    private readonly OpenedMessageService? _openedMessages;

    /// <summary>Raised with a message to show in its own window: an opened .eml file or attached email.</summary>
    public event Action<MailMessageDetail>? OpenedMessageRequested;

    /// <summary>The service holding opened messages, for the window to let go of one when it closes.</summary>
    public OpenedMessageService? OpenedMessages => _openedMessages;

    /// <summary>
    /// Raised once for each email file asked for from outside QuickMail (the command line, Open with, a
    /// second launch) that could not be opened. The View says why in an error box, once the main window
    /// has come forward. Not raised for an attached email, which falls back to its Windows program.
    /// </summary>
    public event Action<EmailFileOpenFailure>? EmailFileOpenFailed;

    /// <summary>
    /// Opens a .eml file from disk (#939): what QuickMail does when started with one, from Explorer's
    /// Open with. A file that is missing or not an email is said so, rather than ignored.
    /// </summary>
    /// <returns>True when a window was asked for; false when the file could not be opened, which has been said.</returns>
    public async Task<bool> OpenEmailFileAsync(string path)
    {
        byte[] bytes;
        try { bytes = await File.ReadAllBytesAsync(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            LogService.Log("OpenEmailFile", ex);
            ReportEmailFileFailure(path, EmailFileOpenFailure.ReasonFor(ex));
            return false;
        }
        try { return await OpenEmailAsync(bytes, path, reportFailure: true, editIfUnsent: true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Anything else that goes wrong past the read: the user still hears that it did not open.
            LogService.Log("OpenEmailFile", ex);
            ReportEmailFileFailure(path, EmailFileOpenFailure.UnexpectedReason);
            return false;
        }
    }

    // The error box is read by screen readers as it opens, so the status bar keeps the line without
    // speaking it: an announcement as well would say it twice, or talk over the box.
    private void ReportEmailFileFailure(string path, string reason)
    {
        var failure = new EmailFileOpenFailure(path, reason);
        SetStatusSilently(StringsHelper.Format(Strings.MainVm_CouldNotOpenFile, failure.FileName, reason));
        EmailFileOpenFailed?.Invoke(failure);
    }

    /// <summary>
    /// Shows an email held only as bytes, an attached email or a file's contents, in its own window.
    /// Returns false when the bytes are not an email, having said why if <paramref name="reportFailure"/>.
    /// </summary>
    /// <param name="name">The attachment's name, or the path of a file opened from disk.</param>
    /// <param name="reportFailure">
    /// True for a file opened from disk: a failure raises <see cref="EmailFileOpenFailed"/>. False for an
    /// attachment merely labelled as an email, which the caller hands to its Windows program instead.
    /// </param>
    /// <param name="editIfUnsent">
    /// True for a file opened from disk (the command line, Open with, a second launch): one marked
    /// <c>X-Unsent: 1</c>, written by a program on this PC for the user to address and send, then opens in
    /// a compose window as a new message instead (#1151). Nothing is sent, and the file is only read.
    /// False for an email attached to received mail, which opens to read whatever it says: a stranger must
    /// not be able to hand the user a ready-addressed message, its From set to the user's own address,
    /// that a press of Send would send. Edit as New Message from its window is there if it is wanted.
    /// </param>
    public async Task<bool> OpenEmailAsync(byte[] original, string name, bool reportFailure = false, bool editIfUnsent = false)
    {
        if (_openedMessages == null) return false;
        MailMessageDetail detail;
        bool unsent;
        try { detail = _openedMessages.Open(original, out unsent); }
        catch (FormatException ex)
        {
            // Not said for an attachment merely labelled as an email: the caller hands it to its Windows
            // program instead, and a failure box for something that then opens would say the opposite.
            // No failure sound for a file either: the error box makes Windows' own.
            if (reportFailure) ReportEmailFileFailure(name, ex.Message);
            return false;
        }
        if (unsent && editIfUnsent)
        {
            // Held only while its attachments and pictures are read out: the compose window gets copies,
            // and no message window will show it.
            try { await EditAsNewMessageAsync(detail); }
            finally { _openedMessages.Close(detail.MessageId); }
            return true;
        }
        try { OpenedMessageRequested?.Invoke(detail); }
        catch
        {
            // No window shows it, so nothing else will let go of it.
            _openedMessages.Close(detail.MessageId);
            throw;
        }
        return true;
    }

    /// <summary>
    /// An attachment that is an email in its own right: a forwarded message, or a .eml file someone sent.
    /// Opened inside QuickMail rather than handed to Windows, which may have nothing else to open it with.
    /// </summary>
    internal static bool IsAttachedEmail(AttachmentModel attachment) =>
        string.Equals(attachment.ContentType, "message/rfc822", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetExtension(attachment.FileName), ".eml", StringComparison.OrdinalIgnoreCase);

    // The Windows clipboard and the folder its files are written to. Null in tests that do not
    // exercise them: copy and paste then work inside QuickMail alone, never touching the machine's
    // real clipboard (see IClipboardService for why that matters).
    private readonly IClipboardService? _clipboard;
    private readonly ClipboardStaging? _clipboardStaging;

    /// <summary>The token of the current copy, as put on the Windows clipboard.</summary>
    private string? _messageClipboardToken;

    /// <summary>
    /// Bumped by every copy, cut, attachment copy and paste. Work started under an older value has been
    /// overtaken and must not report: a newer copy deletes the older one's files as it starts.
    /// </summary>
    private int _clipboardGeneration;

    /// <summary>True while a paste runs, so a held or repeated Ctrl+V cannot start a second one.</summary>
    private bool _pasteInProgress;

    /// <summary>Cancels a copy's download of originals when a newer copy replaces it.</summary>
    private CancellationTokenSource? _messageStagingCts;

    /// <summary>
    /// Above this many messages, a copy goes on the clipboard for pasting into folders only, without
    /// .eml files: Select All and Ctrl+C in a large folder would otherwise download every message in it.
    /// </summary>
    internal const int MaxMessagesCopiedAsFiles = 100;

    /// <summary>
    /// Copies messages: a later paste into a folder copies them there. They also go on the Windows
    /// clipboard as .eml files, so they paste into Explorer (saving them) or into a message being
    /// written (attaching them), as Outlook does.
    /// </summary>
    public Task CopyMessagesToClipboardAsync(IReadOnlyList<MailMessageSummary> messages)
        => PutMessagesOnClipboardAsync(messages, cut: false);

    /// <summary>
    /// Cuts messages: nothing moves yet. They move when pasted into a folder, as files do in
    /// Explorer, so a cut that is never pasted leaves everything where it was. Like a copy, they go on
    /// the Windows clipboard as .eml files; pasting those elsewhere never removes anything.
    /// </summary>
    public Task CutMessagesToClipboardAsync(IReadOnlyList<MailMessageSummary> messages)
        => PutMessagesOnClipboardAsync(messages, cut: true);

    private async Task PutMessagesOnClipboardAsync(IReadOnlyList<MailMessageSummary> messages, bool cut)
    {
        if (messages.Count == 0)
        {
            // Reached from the Message menu with nothing selected; the keys are not available then.
            SetStatus(cut ? Strings.MainVm_SelectToCutFirst : Strings.MainVm_SelectToCopyFirst, AnnouncementCategory.Result);
            return;
        }

        if (cut) MessageClipboard.Cut(messages);
        else     MessageClipboard.Copy(messages);

        // Spoken: nothing on screen changes, so this is the only sign the copy happened.
        var done = cut
            ? StringsHelper.Count(messages.Count, Strings.MainVm_MessagesCut_One, Strings.MainVm_MessagesCut_Other)
            : StringsHelper.Count(messages.Count, Strings.MainVm_MessagesCopied_One, Strings.MainVm_MessagesCopied_Other);

        CancelMessageStaging();

        if (_clipboard == null)
        {
            SetStatus(done, AnnouncementCategory.Result);
            return;
        }

        // The marker goes on at once, so a paste a moment later works while the originals are still
        // downloading, and a copy of anything else afterwards is seen to have replaced this one.
        var token = Guid.NewGuid().ToString("N");
        var generation = ++_clipboardGeneration;
        if (!_clipboard.SetMarker(token))
        {
            MessageClipboard.Clear();
            _messageClipboardToken = null;
            SetStatus(cut
                    ? StringsHelper.Count(messages.Count, Strings.MainVm_CouldNotCut_One, Strings.MainVm_CouldNotCut_Other)
                    : StringsHelper.Count(messages.Count, Strings.MainVm_CouldNotCopy_One, Strings.MainVm_CouldNotCopy_Other),
                AnnouncementCategory.Result);
            return;
        }
        _messageClipboardToken = token;

        if (_clipboardStaging == null)
        {
            SetStatus(done, AnnouncementCategory.Result);
            return;
        }
        if (messages.Count > MaxMessagesCopiedAsFiles)
        {
            SetStatus(StringsHelper.Format(Strings.MainVm_TwoSentences, done, Strings.MainVm_TooManyForFiles), AnnouncementCategory.Result);
            return;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
        _messageStagingCts = cts;
        if (messages.Count > 1)
            SetStatus(StringsHelper.Format(cut ? Strings.MainVm_CuttingCount : Strings.MainVm_CopyingCount, messages.Count), AnnouncementCategory.Status);
        try
        {
            var paths = await _clipboardStaging.StageMessagesAsync(_imap, messages.ToList(), cts.Token);
            // Left alone if the user has copied something else while the originals downloaded:
            // writing the files now would throw away what they copied since.
            if (cts.IsCancellationRequested || generation != _clipboardGeneration || _clipboard.GetMarker() != token) return;
            _clipboard.SetFiles(paths, token);
            SetStatus(done, AnnouncementCategory.Result);
        }
        catch (OperationCanceledException) { /* replaced by a newer copy, or shutting down */ }
        catch (Exception) when (generation != _clipboardGeneration)
        {
            // Replaced by a newer copy or a paste meanwhile (which may have deleted these files, or moved
            // the messages): what went wrong here is no longer anything the user is waiting for.
        }
        catch (Exception ex)
        {
            // The copy still pastes into folders; only the files for other programs are missing.
            LogService.Log("CopyMessages/Stage", ex);
            var reason = ex is MessageOriginalUnavailableException ? ex.Message : Strings.MainVm_OriginalNotDownloaded;
            SetStatus(StringsHelper.Format(Strings.MainVm_TwoSentences, done, StringsHelper.Format(Strings.MainVm_NotAsFiles, reason)), AnnouncementCategory.Result);
        }
        finally
        {
            if (ReferenceEquals(_messageStagingCts, cts)) _messageStagingCts = null;
            cts.Dispose();
        }
    }

    // ── Copy attachments (#929) ──────────────────────────────────────────────

    [RelayCommand]
    private Task CopyAttachment(AttachmentModel? attachment) =>
        attachment == null ? Task.CompletedTask : CopyAttachmentsToClipboardAsync(MessageDetail, [attachment]);

    [RelayCommand]
    private Task CopyAllAttachments() =>
        // The open message's only: MessageDetail with nothing open is no message the user is looking at (#1016).
        IsMessageOpen && MessageDetail is { } open
            ? CopyAttachmentsToClipboardAsync(open, open.Attachments.ToList())
            : Task.CompletedTask;

    /// <summary>
    /// Puts attachments on the Windows clipboard as files, downloading any not yet fetched, so they
    /// paste into Explorer, the desktop, or a message being written. <paramref name="report"/> speaks
    /// the outcome somewhere other than the main window (a message window): a notification raised on
    /// the main window is not heard while the user is in another one.
    /// </summary>
    public async Task CopyAttachmentsToClipboardAsync(
        MailMessageDetail? detail, IReadOnlyList<AttachmentModel> attachments, Action<string>? report = null)
    {
        void Say(string text)
        {
            if (report == null) { SetStatus(text, AnnouncementCategory.Result); return; }
            SetStatusSilently(text);
            report(text);
        }

        if (detail == null) return;
        if (attachments.Count == 0) { Say(Strings.MainVm_NoAttachments); return; }
        if (_clipboard == null || _clipboardStaging == null) return;

        var count = attachments.Count;
        var firstName = attachments[0].FileName;
        // Overtakes any copy still writing its files: the new set replaces them on the clipboard.
        CancelMessageStaging();
        var generation = ++_clipboardGeneration;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
        cts.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            if (attachments.Any(a => !a.IsLoaded))
                SetStatus(StringsHelper.Count(count, Strings.MainVm_DownloadingAttachments_One, Strings.MainVm_DownloadingAttachments_Other, firstName), AnnouncementCategory.Status);
            foreach (var att in attachments.Where(a => !a.IsLoaded))
            {
                if (att.PartSpecifier == null)
                    throw new InvalidOperationException(StringsHelper.Format(Strings.MainVm_CannotBeDownloaded, att.FileName));
                att.Content = await _imap.DownloadAttachmentAsync(
                    detail.AccountId, detail.FolderName, detail.MessageId, att.PartSpecifier, cts.Token);
            }

            if (generation != _clipboardGeneration) return;
            var paths = await _clipboardStaging.StageFilesAsync(
                attachments.Select(a => (a.FileName, a.Content!)).ToList(), cts.Token);
            if (generation != _clipboardGeneration) return;

            // The clipboard now holds attachments, not messages: a copy of messages made earlier is
            // replaced, as anything copied in another program replaces it.
            CancelMessageStaging();
            MessageClipboard.Clear();
            _messageClipboardToken = null;
            if (!_clipboard.SetFiles(paths, Guid.NewGuid().ToString("N")))
            {
                Say(StringsHelper.Count(count, Strings.MainVm_CouldNotCopyAttachmentsClipboard_One, Strings.MainVm_CouldNotCopyAttachmentsClipboard_Other, firstName));
                return;
            }
            Say(StringsHelper.Count(count, Strings.MainVm_AttachmentsCopied_One, Strings.MainVm_AttachmentsCopied_Other, firstName));
        }
        catch (OperationCanceledException) when (_messageActionShutdownCts.IsCancellationRequested) { }
        catch (Exception) when (generation != _clipboardGeneration)
        {
            // Overtaken by a newer copy, which deleted this one's files as it started.
        }
        catch (Exception ex)
        {
            NoteFetchOutcome(detail.AccountId, null, ex, "attachment-download-failed");
            LogService.Log("CopyAttachments", ex);
            Say(OfflineOrErrorStatus(ex,
                () => Strings.MainVm_AttachmentsNotOffline,
                () => StringsHelper.Count(count, Strings.MainVm_CouldNotCopyAttachments_One, Strings.MainVm_CouldNotCopyAttachments_Other, firstName, ex.Message), CancellationToken.None));
        }
    }

    private void CancelMessageStaging()
    {
        _messageStagingCts?.Cancel();
        _messageStagingCts?.Dispose();
        _messageStagingCts = null;
    }
    /// <summary>
    /// Forgets the copied messages if the Windows clipboard no longer holds them: the user has copied
    /// something else since, and pasting then must not resurrect messages they moved on from.
    /// </summary>
    private void ForgetCopyIfReplaced()
    {
        if (_clipboard == null || MessageClipboard.IsEmpty) return;
        if (_clipboard.GetMarker() != _messageClipboardToken)
            MessageClipboard.Clear();
    }
    /// <summary>
    /// Pastes the copied or cut messages into <paramref name="destination"/>: a copy runs Copy to
    /// Folder, a cut runs Move to Folder and is then cleared, so a second paste does not try to move
    /// messages that have already gone. A copy stays and can be pasted again elsewhere.
    /// <paramref name="moveFocus"/> is false for a paste into the folder tree: focus stays on the folder the
    /// user pasted into rather than jumping back to the message list.
    /// </summary>
    public async Task PasteMessagesAsync(MailFolderModel? destination, bool moveFocus = true)
    {
        // A held or doubled Ctrl+V: the first paste is still downloading and adding messages one at a
        // time, and the cut is cleared only when it finishes, so a second would copy them all again.
        if (_pasteInProgress) return;
        _pasteInProgress = true;
        try { await PasteMessagesCoreAsync(destination, moveFocus); }
        finally { _pasteInProgress = false; }
    }

    private async Task PasteMessagesCoreAsync(MailFolderModel? destination, bool moveFocus)
    {        ForgetCopyIfReplaced();
        var clip = MessageClipboard;
        var plan = clip.Plan(destination, IsVirtualFolder);
        switch (plan)
        {
            case MessagePasteKind.Nothing:
                SetStatus(Strings.MainVm_NothingToPaste, AnnouncementCategory.Result);
                return;
            case MessagePasteKind.NoDestination:
                // All Inboxes, a saved view, a header in the folder tree: none of them is one folder
                // the messages could go into.
                SetStatus(Strings.MainVm_ChooseFolderToPaste, AnnouncementCategory.Result);
                return;
            case MessagePasteKind.SameFolder:
                SetStatus(StringsHelper.Count(clip.Messages.Count, Strings.MainVm_AlreadyIn_One, Strings.MainVm_AlreadyIn_Other, destination!.ShownName),
                    AnnouncementCategory.Result);
                return;
        }

        var target = destination!;
        // Messages already in the destination are left alone: moving a message into its own folder,
        // or copying it there, would only make a duplicate.
        var toPaste = CurrentRowsFor(clip.Messages.Where(m =>
            m.AccountId != target.AccountId ||
            !string.Equals(m.FolderName, target.FullName, StringComparison.Ordinal)));

        if (plan == MessagePasteKind.Move)
        {
            // The cut's .eml files may still be downloading; the messages are about to move, and a download
            // racing the move would fail and report a failure nobody caused.
            CancelMessageStaging();
            _clipboardGeneration++;            var moved = new List<MailMessageSummary>();
            var ok = await MoveSelectedMessagesToFolderAsync(toPaste, target, moveFocus, moved);
            clip.Remove(moved);
            if (!ok) return;
            clip.Clear();
        }
        else if (!await CopySelectedMessagesToFolderAsync(toPaste, target))
        {
            return;
        }

        // Pasted into the folder on screen: fetch it now, or the messages the user just put there would
        // not appear until the next sync and the paste would look as if it had done nothing.
        if (SelectedFolder is { } shown && shown.AccountId == target.AccountId &&
            string.Equals(shown.FullName, target.FullName, StringComparison.Ordinal))
            await PickUpPastedMessagesAsync(target);
    }

    /// <summary>
    /// Syncs the folder messages were just pasted into; <see cref="OnFolderSynced"/> merges them into the
    /// list. A failure is only logged: the paste itself succeeded and said so, and the next sync picks the
    /// messages up anyway.
    /// </summary>
    private async Task PickUpPastedMessagesAsync(MailFolderModel folder)
    {
        var account = Accounts.FirstOrDefault(a => a.Id == folder.AccountId);
        if (account == null) return;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
            cts.CancelAfter(TimeSpan.FromSeconds(60));
            if (OnlineMode)
                await _syncService.SyncOneFolderOnlineAsync(account, folder, cts.Token);
            else
                await _syncService.SyncOneFolderAsync(account, folder, cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Log("PasteMessages/PickUp", ex); }
    }

    /// <summary>
    /// The rows on screen for these messages, where they are still in the list. The list replaces
    /// its rows with fresh objects when it reloads in the background (#925), and a move removes the
    /// rows it filed by reference, so handing it the copied objects would leave the moved messages
    /// showing. A message no longer in the list (another folder is shown now) is passed as copied.
    /// </summary>
    private List<MailMessageSummary> CurrentRowsFor(IEnumerable<MailMessageSummary> messages)
    {
        var onScreen = new Dictionary<(Guid, string, string), MailMessageSummary>();
        foreach (var row in Messages)
            onScreen.TryAdd(MessageClipboard.KeyOf(row), row);

        return messages
            .Select(m => onScreen.TryGetValue(MessageClipboard.KeyOf(m), out var row) ? row : m)
            .ToList();
    }

    // ── Conversation context menu commands ────────────────────────────────────

#pragma warning disable CA1822 // [RelayCommand] target must be an instance method for the MVVM Toolkit source generator
    [RelayCommand]
    private void ExpandConversation(ConversationGroup? group)
    {
        if (group != null) group.IsExpanded = true;
    }

    [RelayCommand]
    private void CollapseConversation(ConversationGroup? group)
    {
        if (group != null) group.IsExpanded = false;
    }
#pragma warning restore CA1822

    [RelayCommand]
    private void ExpandAllConversations()
    {
        foreach (var g in Conversations) g.IsExpanded = true;
    }

    [RelayCommand]
    private void CollapseAllConversations()
    {
        foreach (var g in Conversations) g.IsExpanded = false;
    }

    [RelayCommand]
    private async Task ReplyConversationAsync(ConversationGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0]; // newest first
        var detail = await EnsureDetailAsync(group.Messages[0]);
        if (detail == null) return;
        ComposeRequested?.Invoke(ComposeViewModel.CreateReply(detail, detail.AccountId));
    }

    [RelayCommand]
    private async Task ReplyAllConversationAsync(ConversationGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        var detail = await EnsureDetailAsync(group.Messages[0]);
        if (detail == null) return;
        var ownAddress = Accounts.FirstOrDefault(a => a.Id == detail.AccountId)?.Username ?? string.Empty;
        ComposeRequested?.Invoke(ComposeViewModel.CreateReplyAll(detail, detail.AccountId, ownAddress));
    }

    [RelayCommand]
    private async Task ForwardConversationAsync(ConversationGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        if (await EnsureDetailAsync(group.Messages[0]) is { } detail) await ForwardMessageAsync(detail);
    }

    [RelayCommand]
    private async Task DeleteConversationAsync(ConversationGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        await DeleteMessagesAsync(group.Messages);
    }

    [RelayCommand]
    private async Task ArchiveConversationAsync(ConversationGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        await ArchiveMessagesAsync(group.Messages);
    }

    // ── ToGroup commands ──────────────────────────────────────────────────────

    [RelayCommand]
    private async Task DeleteToGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        await DeleteMessagesAsync(group.Messages);
    }

    [RelayCommand]
    private async Task ArchiveToGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        await ArchiveMessagesAsync(group.Messages);
    }

#pragma warning disable CA1822 // [RelayCommand] target must be an instance method for the MVVM Toolkit source generator
    [RelayCommand]
    private void ExpandToGroup(SenderGroup? group)
    {
        if (group != null) group.IsExpanded = true;
    }

    [RelayCommand]
    private void CollapseToGroup(SenderGroup? group)
    {
        if (group != null) group.IsExpanded = false;
    }
#pragma warning restore CA1822

    [RelayCommand]
    private void ExpandAllToGroups()
    {
        foreach (var g in ToGroups) g.IsExpanded = true;
    }

    [RelayCommand]
    private void CollapseAllToGroups()
    {
        foreach (var g in ToGroups) g.IsExpanded = false;
    }

    [RelayCommand]
    private async Task ReplyToGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        var detail = await EnsureDetailAsync(group.Messages[0]);
        if (detail == null) return;
        ComposeRequested?.Invoke(ComposeViewModel.CreateReply(detail, detail.AccountId));
    }

    [RelayCommand]
    private async Task ReplyAllToGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        var detail = await EnsureDetailAsync(group.Messages[0]);
        if (detail == null) return;
        var ownAddress = Accounts.FirstOrDefault(a => a.Id == detail.AccountId)?.Username ?? string.Empty;
        ComposeRequested?.Invoke(ComposeViewModel.CreateReplyAll(detail, detail.AccountId, ownAddress));
    }

    [RelayCommand]
    private async Task ForwardToGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        if (await EnsureDetailAsync(group.Messages[0]) is { } detail) await ForwardMessageAsync(detail);
    }

    // ── SenderGroup context menu commands ─────────────────────────────────────

#pragma warning disable CA1822 // [RelayCommand] target must be an instance method for the MVVM Toolkit source generator
    [RelayCommand]
    private void ExpandSenderGroup(SenderGroup? group)
    {
        if (group != null) group.IsExpanded = true;
    }

    [RelayCommand]
    private void CollapseSenderGroup(SenderGroup? group)
    {
        if (group != null) group.IsExpanded = false;
    }
#pragma warning restore CA1822

    [RelayCommand]
    private void ExpandAllSenderGroups()
    {
        foreach (var g in SenderGroups) g.IsExpanded = true;
    }

    [RelayCommand]
    private void CollapseAllSenderGroups()
    {
        foreach (var g in SenderGroups) g.IsExpanded = false;
    }

    [RelayCommand]
    private async Task ReplySenderGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        var detail = await EnsureDetailAsync(group.Messages[0]);
        if (detail == null) return;
        ComposeRequested?.Invoke(ComposeViewModel.CreateReply(detail, detail.AccountId));
    }

    [RelayCommand]
    private async Task ReplyAllSenderGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        var detail = await EnsureDetailAsync(group.Messages[0]);
        if (detail == null) return;
        var ownAddress = Accounts.FirstOrDefault(a => a.Id == detail.AccountId)?.Username ?? string.Empty;
        ComposeRequested?.Invoke(ComposeViewModel.CreateReplyAll(detail, detail.AccountId, ownAddress));
    }

    [RelayCommand]
    private async Task ForwardSenderGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        SelectedMessage = group.Messages[0];
        if (await EnsureDetailAsync(group.Messages[0]) is { } detail) await ForwardMessageAsync(detail);
    }

    [RelayCommand]
    private async Task DeleteSenderGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        await DeleteMessagesAsync(group.Messages);
    }

    [RelayCommand]
    private async Task ArchiveSenderGroupAsync(SenderGroup? group)
    {
        if (group == null || group.Messages.Count == 0) return;
        await ArchiveMessagesAsync(group.Messages);
    }

    // ── View mode menu ────────────────────────────────────────────────────────

    /// <summary>
    /// The entries the "View Mode" menu shows right now — the four mail groupings, or the four
    /// calendar slices while the calendar is open. Never both: the menu used to declare all
    /// eight and collapse the inapplicable four, and a collapsed MenuItem still counts in its
    /// parent's automation peer, so a screen reader announced "1 of 8" over a four-item menu
    /// (issue #663). Rebuilding the collection is what keeps the announced count honest.
    /// </summary>
    public ObservableCollection<ViewModeOption> ViewModeOptions { get; } = [];

    private static ViewModeOption[] BuildViewModeOptions(bool calendar) => calendar
        ? [
            new ViewModeOption("Agenda", Strings.MainVm_ModeAgenda, Strings.MainVm_ModeAgendaHeader, isCalendarMode: true),
            new ViewModeOption("Day",    Strings.MainVm_ModeDay,    Strings.MainVm_ModeDayHeader,    isCalendarMode: true),
            new ViewModeOption("Week",   Strings.MainVm_ModeWeek,   Strings.MainVm_ModeWeekHeader,   isCalendarMode: true),
            new ViewModeOption("Month",  Strings.MainVm_ModeMonth,  Strings.MainVm_ModeMonthHeader,  isCalendarMode: true),
          ]
        : [
            new ViewModeOption("Messages",      Strings.MainVm_ModeMessages,      Strings.MainVm_ModeMessagesHeader,      isCalendarMode: false),
            new ViewModeOption("Conversations", Strings.MainVm_ModeConversations, Strings.MainVm_ModeConversationsHeader, isCalendarMode: false),
            // "From"/"To" everywhere: it is what the toolbar button label, the folder-tree
            // headings and the user guide already call these two. The View menu used to say
            // "By Sender"/"By Recipient" — the odd one out, and now that both menus draw from
            // this one list it could no longer differ from the button it drops from.
            new ViewModeOption("From",          Strings.MainVm_ModeFrom,          Strings.MainVm_ModeFromHeader,          isCalendarMode: false),
            new ViewModeOption("To",            Strings.MainVm_ModeTo,            Strings.MainVm_ModeToHeader,            isCalendarMode: false),
          ];

    /// <summary>
    /// Swaps the menu between the mail and calendar sets when the active folder changes, and
    /// refreshes which entry is checked. The collection is replaced in place only when the set
    /// actually changes, so arrowing through an open menu does not regenerate its containers.
    /// </summary>
    private void RebuildViewModeOptions()
    {
        // Folder selection is a hot path, so the common case — the set is already right —
        // costs one comparison and builds nothing.
        var calendar = IsCalendarView;
        if (ViewModeOptions.Count == 0 || ViewModeOptions[0].IsCalendarMode != calendar)
        {
            ViewModeOptions.Clear();
            foreach (var option in BuildViewModeOptions(calendar)) ViewModeOptions.Add(option);
        }
        RefreshViewModeOptionChecks();
    }

    private void OnCalendarVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CalendarViewModel.ViewMode)) RefreshViewModeOptionChecks();
    }

    /// <summary>Pushes the current mode onto the menu's check marks.</summary>
    private void RefreshViewModeOptionChecks()
    {
        var current = IsCalendarView
            ? (CalendarVm?.ViewMode.ToString() ?? nameof(CalendarViewMode.Agenda))
            : ViewMode.ToString();

        foreach (var option in ViewModeOptions)
        {
            var selected = string.Equals(option.Id, current, StringComparison.Ordinal);
            if (option.IsSelected != selected) option.IsSelected = selected;
            else option.RefreshIsSelected();
        }
    }

    /// <summary>
    /// Activation of a View Mode menu entry. Calendar entries go through the calendar's own
    /// commands, which also re-filter, re-announce the period, and move focus to the control
    /// the new slice shows — setting <c>CalendarVm.ViewMode</c> directly would skip all three.
    /// </summary>
    [RelayCommand]
    private void SelectViewMode(ViewModeOption? option)
    {
        if (option == null) return;

        if (option.IsCalendarMode)
        {
            if (CalendarVm == null) return;
            switch (option.Id)
            {
                case nameof(CalendarViewMode.Agenda): CalendarVm.ShowAgendaCommand.Execute(null); break;
                case nameof(CalendarViewMode.Day):    CalendarVm.ShowDayCommand.Execute(null);    break;
                case nameof(CalendarViewMode.Week):   CalendarVm.ShowWeekCommand.Execute(null);   break;
                case nameof(CalendarViewMode.Month):  CalendarVm.ShowMonthCommand.Execute(null);  break;
            }
        }
        else
        {
            ViewMode = ConfigModel.ParseViewMode(option.Id);
        }

        RefreshViewModeOptionChecks();
    }

    // ── List density command (#421, View menu) ────────────────────────────────

    /// <summary>Current message-list density ("comfortable"/"compact"); drives
    /// the View menu check marks. The token publish itself lives in ThemeService.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListDensityComfortable))]
    [NotifyPropertyChangedFor(nameof(IsListDensityCompact))]
    private string _listDensity = "comfortable";

    public bool IsListDensityComfortable => ListDensity == "comfortable";
    public bool IsListDensityCompact => ListDensity == "compact";

    /// <summary>
    /// Same setting the Settings dialog persists — the View menu adjusts it in
    /// place. Density is padding-only, so ThemeService re-publishes without
    /// raising ThemeChanged; the result announcement here is the only speech.
    /// </summary>
    [RelayCommand]
    private void SetListDensity(string? density)
    {
        var normalized = string.Equals(density, "compact", StringComparison.OrdinalIgnoreCase) ? "compact" : "comfortable";
        if (normalized == ListDensity) return;
        ListDensity = normalized;

        var cfg = _configService.Load();
        cfg.AppearanceListDensity = normalized;
        _configService.Save(cfg);
        _themeService?.ApplyAppearance(cfg);

        Announce(normalized == "compact" ? Strings.MainVm_CompactDensity : Strings.MainVm_ComfortableDensity);
    }

    // ── Search command ────────────────────────────────────────────────────────

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText     = string.Empty;
        IsSearchActive = false;
    }

    // ── Filter command ────────────────────────────────────────────────────────

    private void SetActiveFlagFilterId(string? id)
    {
        var changed = !string.Equals(_activeFlagFilterId, id, StringComparison.Ordinal);
        _activeFlagFilterId = id;
        OnPropertyChanged(nameof(ActiveFlagFilterId));
        OnPropertyChanged(nameof(IsFilterAllFlagged));

        // Not an [ObservableProperty], so there is no generated handler to hook — note it here.
        // Guarded on an actual change so the no-op calls that clear an already-null id (every
        // SetFilterAsync, for one) do not detach an active view or write to disk.
        if (changed) NoteListStateChanged(ListField.Filter);
    }

    [RelayCommand]
    private Task SetFilterAsync(string? filter)
    {
        ActiveFilter = ConfigModel.ParseFilter(filter);
        // Clear any named-flag sub-filter from a previously applied saved view
        // so the user sees all flagged messages, not just one specific flag.
        SetActiveFlagFilterId(null);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task SetFlagFilterAsync(string flagId)
    {
        ActiveFilter = MessageFilter.Flagged;
        SetActiveFlagFilterId(flagId);
        ApplyFiltersAndSearch();
        return Task.CompletedTask;
    }

    /// <summary>
    /// One command per flag, as View → Filter → Flagged lists them, so each reaches the Command Palette
    /// and can be given a key (#1010), like every other filter. Re-registered whenever the flags change:
    /// a renamed flag gets its new title, and a deleted one goes. Ids are the flag's id, which a rename
    /// keeps, so a key the user assigned stays with the flag.
    /// </summary>
    internal void RegisterFlagFilterCommands()
    {
        var stale = _commandRegistry.GetAll()
            .Where(c => c.Id.StartsWith(FlagFilterCommandPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id)
            .ToList();
        foreach (var id in stale)
            _commandRegistry.Unregister(id);

        foreach (var flag in FlagDefinitions)
        {
            var flagId = flag.Id.ToString();
            var commandId = $"view.filterFlag.{flagId}";
            _commandRegistry.Register(new CommandDefinition(
                id: commandId,
                category: Strings.Commands_CategoryView,
                title: StringsHelper.Format(Strings.MainVm_CmdShowFlaggedName, flag.Name),
                execute: () => SetFlagFilterCommand.Execute(flagId)));
        }
    }

    internal const string FlagFilterCommandPrefix = "view.filterFlag.";

    // ── Sort command ──────────────────────────────────────────────────────────

    [RelayCommand]
    private void SetSort(string? sort)
    {
        ActiveSort = ConfigModel.ParseSort(sort);
    }

#pragma warning disable CA1822 // [RelayCommand] target must be an instance method for the MVVM Toolkit source generator
    [RelayCommand]
    private void ViewUserGuide()
    {
        // All ShellExecute launches go through the allow-list. See ExternalUriPolicy.
        Helpers.ExternalUriPolicy.TryOpenExternal("https://kellylford.github.io/QuickMail/");
    }
#pragma warning restore CA1822

    // ── Attachment commands ─────────────────────────────────────────────────────

    [RelayCommand]
    private Task SaveAttachmentAsync(AttachmentModel? attachment) =>
        attachment == null || MessageDetail == null ? Task.CompletedTask : SaveAttachmentOfAsync(MessageDetail, attachment);

    /// <summary>Saves one attachment of <paramref name="detail"/>. Called directly by a window showing a message that is not the reading pane's, such as an opened .eml file (#939).</summary>
    public async Task SaveAttachmentOfAsync(MailMessageDetail detail, AttachmentModel attachment)
    {
        var att = attachment;
        if (!att.IsLoaded)
        {
            if (att.PartSpecifier == null) return;
            IsBusy = true;
            StatusText = StringsHelper.Format(Strings.MainVm_DownloadingFile, att.FileName);
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                att.Content = await _imap.DownloadAttachmentAsync(
                    detail.AccountId, detail.FolderName,
                    detail.MessageId, att.PartSpecifier, cts.Token);
            }
            catch (Exception ex)
            {
                NoteFetchOutcome(detail.AccountId, null, ex, "attachment-download-failed");
                StatusText = OfflineOrErrorStatus(ex,
                    () => Strings.MainVm_AttachmentsNotOffline,
                    () => StringsHelper.Format(Strings.MainVm_DownloadFailed, ex.Message), CancellationToken.None);
                IsBusy = false;
                return;
            }
            IsBusy = false;
        }

        // Sanitized: a crafted server-supplied name with path separators or invalid
        // characters must not reach the dialog (or steer the write outside the chosen folder).
        var savePath = SaveFilePathRequested?.Invoke(AttachmentSafety.SanitizeFileName(att.FileName));
        if (savePath == null) return;
        await File.WriteAllBytesAsync(savePath, att.Content!);
        StatusText = StringsHelper.Format(Strings.MainVm_SavedFile, att.FileName);
    }

    [RelayCommand]
    private Task SaveAllAttachmentsAsync() =>
        MessageDetail == null ? Task.CompletedTask : SaveAllAttachmentsOfAsync(MessageDetail);

    /// <summary>Saves every attachment of <paramref name="detail"/> into one folder the user picks.</summary>
    public async Task SaveAllAttachmentsOfAsync(MailMessageDetail detail)
    {
        if (detail.Attachments.Count == 0) return;

        var folder = SaveFolderPathRequested?.Invoke(Strings.MainVm_ChooseSaveFolder);
        if (folder == null) return;

        // One message somebody is looking at, in the reading pane or a window: it keeps what it downloaded.
        await WriteAttachmentsAsync([detail], folder, keepContent: true);
    }

    /// <summary>
    /// Save All Attachments from the message list (#931): every attachment of the given messages,
    /// into one folder the user picks, without opening any of them. The window resolves what is
    /// selected — a multi-selection, a group header's messages — as it does for Save As.
    /// Each message is read from the cache, else fetched without marking it read: saving a
    /// message's attachments is not reading it. The folder is asked for only once there is
    /// something to save, so a message with none says so rather than opening a dialog for nothing.
    /// </summary>
    public async Task SaveAttachmentsOfMessagesAsync(IReadOnlyList<MailMessageSummary> messages)
    {
        var targets = messages.Where(m => !IsOutboxRow(m)).ToList();
        if (targets.Count == 0)
        {
            if (messages.Count > 0)
                SetStatusEvenIfUnchanged(Strings.MainVm_OutboxNoAttachments,
                    AnnouncementCategory.Result);
            return;
        }

        // Each message on its own: one that cannot be read (another account offline, a POP3 message
        // no longer stored) must not stop the others, and its own account is the one noted.
        var withAttachments = new List<MailMessageDetail>();
        var unreadable = 0;
        Exception? firstFailure = null;
        IsBusy = true;
        if (targets.Count > 1)
            SetStatus(StringsHelper.Format(Strings.MainVm_CheckingForAttachments, targets.Count), AnnouncementCategory.Status);
        try
        {
            foreach (var message in targets)
            {
                try
                {
                    var detail = await LoadDetailForAttachmentsAsync(message, _messageActionShutdownCts.Token);
                    if (detail.Attachments.Count > 0) withAttachments.Add(detail);
                }
                catch (OperationCanceledException) when (_messageActionShutdownCts.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    unreadable++;
                    firstFailure ??= ex;
                    NoteFetchOutcome(message.AccountId, null, ex, "attachment-download-failed");
                    LogService.Log($"SaveAttachmentsOfMessages: could not read a message ({ex.GetType().Name})", ex);
                }
            }
        }
        finally { IsBusy = false; }

        if (withAttachments.Count == 0)
        {
            string text;
            if (unreadable == 0)
                text = targets.Count == 1 ? Strings.MainVm_NoAttachments
                                          : Strings.MainVm_NoneHaveAttachments;
            else if (unreadable == targets.Count)
                text = OfflineOrErrorStatus(firstFailure!,
                    () => Strings.MainVm_AttachmentsNotOffline,
                    () => targets.Count == 1 ? Strings.MainVm_CouldNotReadMessage
                                             : Strings.MainVm_CouldNotReadMessages,
                    CancellationToken.None);
            else
                text = StringsHelper.Format(Strings.MainVm_TwoSentences, Strings.MainVm_NoneReadableHaveAttachments, Unreadable(unreadable));
            SetStatusEvenIfUnchanged(text, AnnouncementCategory.Result);
            return;
        }

        var folder = SaveFolderPathRequested?.Invoke(Strings.MainVm_ChooseSaveFolder);
        if (folder == null) return;

        await WriteAttachmentsAsync(withAttachments, folder, unreadable);
    }

    private static string Unreadable(int count) =>
        StringsHelper.Count(count, Strings.MainVm_CouldNotBeRead_One, Strings.MainVm_CouldNotBeRead_Other);

    /// <summary>
    /// The message with its attachment list: the open message when it is this one (its attachments
    /// may already be downloaded), else the cached copy, else the server's — fetched on the prefetch
    /// path, which does not mark it read. The store and the server are separate scopes, so a store
    /// failure (--online mode) still reaches the server (#637).
    /// </summary>
    private async Task<MailMessageDetail> LoadDetailForAttachmentsAsync(MailMessageSummary message, CancellationToken ct)
    {
        if (message is MailMessageDetail given) return given;
        if (IsOpenMessage(message)) return MessageDetail!;

        MailMessageDetail? detail = null;
        try { detail = await _localStore.LoadDetailAsync(message.AccountId, message.FolderName, message.MessageId); }
        catch (Exception ex) { LogService.Log("SaveAttachmentsOfMessages: local store unavailable — asking the server", ex); }
        if (detail != null) return detail;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(60));
        return await _imap.PrefetchMessageDetailAsync(message.AccountId, message.FolderName, message.MessageId, cts.Token);
    }

    private bool IsOpenMessage(MailMessageSummary message) => LoadedDetailFor(message) != null;

    /// <summary>
    /// Downloads what is not yet loaded and writes every attachment of <paramref name="details"/>
    /// into <paramref name="folder"/>. Names are sanitized (a crafted server-supplied name must not
    /// write outside the folder) and made unique, so two attachments called "image001.png", or a
    /// file already in the folder, are not overwritten. A download that fails is the server's
    /// problem and is noted against that message's account; a write that fails is the disk's, and
    /// is not. Either way the rest are still saved, and the outcome says what was and was not.
    /// </summary>
    /// <param name="keepContent">Keep every message's downloaded bytes, for a message somebody is looking at
    /// that is not <see cref="MessageDetail"/>: a message window's, whose attachment list uses them (#1016).</param>
    private async Task WriteAttachmentsAsync(List<MailMessageDetail> details, string folder, int unreadable = 0,
                                             bool keepContent = false)
    {
        IsBusy = true;
        SetStatus(Strings.MainVm_SavingAttachments, AnnouncementCategory.Status);
        var saved = 0;
        var notDownloaded = 0;
        var notWritten = 0;
        Exception? downloadFailure = null;
        string? writeFailure = null;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var detail in details)
            {
                // The open message keeps what it downloaded (its attachment list uses it); any other
                // message's bytes are dropped once written, so a large selection is not all held at once.
                var keep = keepContent || ReferenceEquals(detail, MessageDetail);
                foreach (var att in detail.Attachments)
                {
                    if (!att.IsLoaded)
                    {
                        if (att.PartSpecifier == null) { notDownloaded++; continue; }
                        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_messageActionShutdownCts.Token);
                        cts.CancelAfter(TimeSpan.FromSeconds(120));
                        try
                        {
                            att.Content = await _imap.DownloadAttachmentAsync(
                                detail.AccountId, detail.FolderName, detail.MessageId, att.PartSpecifier, cts.Token);
                        }
                        catch (OperationCanceledException) when (_messageActionShutdownCts.IsCancellationRequested) { return; }
                        catch (Exception ex)
                        {
                            notDownloaded++;
                            downloadFailure ??= ex;
                            NoteFetchOutcome(detail.AccountId, null, ex, "attachment-download-failed");
                            LogService.Log("SaveAllAttachments: download", ex);
                            continue;
                        }
                    }

                    try
                    {
                        await File.WriteAllBytesAsync(AttachmentSafety.UniquePath(folder, att.FileName, taken), att.Content!);
                        saved++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                    {
                        notWritten++;
                        writeFailure ??= ex.Message;
                        LogService.Log("SaveAllAttachments: write", ex);
                    }
                    finally
                    {
                        if (!keep) att.Content = null;
                    }
                }
            }
        }
        finally { IsBusy = false; }

        if (saved == 0 && notWritten == 0 && notDownloaded > 0 && downloadFailure is not null
            && ConnectionFailure.IsConnectionFailure(downloadFailure, CancellationToken.None))
        {
            SetStatusEvenIfUnchanged(Strings.MainVm_AttachmentsNotOffline, AnnouncementCategory.Result);
            return;
        }

        var parts = new List<string> { StringsHelper.Count(saved, Strings.MainVm_SavedAttachments_One, Strings.MainVm_SavedAttachments_Other) };
        if (notDownloaded > 0)
            parts.Add(StringsHelper.Count(notDownloaded, Strings.MainVm_NotDownloaded_One, Strings.MainVm_NotDownloaded_Other));
        if (notWritten > 0)
            parts.Add(StringsHelper.Count(notWritten, Strings.MainVm_NotSaved_One, Strings.MainVm_NotSaved_Other, writeFailure));
        if (unreadable > 0) parts.Add(Unreadable(unreadable));
        SetStatusEvenIfUnchanged(string.Join(" ", parts), AnnouncementCategory.Result);
    }

    [RelayCommand]
    private Task OpenAttachmentAsync(AttachmentModel? attachment) =>
        attachment == null || MessageDetail == null ? Task.CompletedTask : OpenAttachmentOfAsync(MessageDetail, attachment);

    /// <summary>Opens one attachment of <paramref name="detail"/>: an attached email in QuickMail's own window (#939), anything else with its Windows program. Called directly by a window showing another message.</summary>
    public async Task OpenAttachmentOfAsync(MailMessageDetail detail, AttachmentModel attachment)
    {
        var att = attachment;
        if (!att.IsLoaded)
        {
            if (att.PartSpecifier == null) return;
            IsBusy = true;
            StatusText = StringsHelper.Format(Strings.MainVm_DownloadingFile, att.FileName);
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                att.Content = await _imap.DownloadAttachmentAsync(
                    detail.AccountId, detail.FolderName,
                    detail.MessageId, att.PartSpecifier, cts.Token);
            }
            catch (Exception ex)
            {
                NoteFetchOutcome(detail.AccountId, null, ex, "attachment-download-failed");
                StatusText = OfflineOrErrorStatus(ex,
                    () => Strings.MainVm_AttachmentsNotOffline,
                    () => StringsHelper.Format(Strings.MainVm_DownloadFailed, ex.Message), CancellationToken.None);
                IsBusy = false;
                return;
            }
            IsBusy = false;
        }

        // An attached email opens in QuickMail's own window (#939). Falls through to Windows only when
        // the bytes turn out not to be an email after all, where the file's own program is the best bet.
        if (IsAttachedEmail(att) && _openedMessages != null && att.Content is { Length: > 0 } && await OpenEmailAsync(att.Content, att.FileName, reportFailure: false))
            return;

        // Sanitized so a crafted server-supplied name (e.g. "../../Startup/evil.exe")
        // can't escape the temp folder.
        var safeFileName = AttachmentSafety.SanitizeFileName(att.FileName);

        if (AttachmentSafety.IsDangerousExtension(safeFileName))
        {
            if (ConfirmationRequested?.Invoke(
                StringsHelper.Format(Strings.MainVm_ExecutableWarning, safeFileName),
                Strings.MainVm_SecurityWarningTitle) != true) return;
        }

        // Per-attachment subfolder so two messages with the same attachment name
        // (invoice.pdf, invoice.pdf) don't overwrite each other in %TEMP%\QuickMail.
        var tempDir = Path.Combine(Path.GetTempPath(), "QuickMail", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var tempPath = Path.Combine(tempDir, safeFileName);
        await File.WriteAllBytesAsync(tempPath, att.Content!);
        Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
    }

    /// <summary>
    /// The accounts that need a (re)connect: those the backend doesn't have registered, OR whose
    /// folders aren't cached in the VM. Checking the backend (not just cached folders) is what
    /// re-registers an account dropped by a mid-session re-consent without an app restart (#219).
    /// Pure/static so the reconnect condition is unit-testable independent of the async connect loop.
    /// </summary>
    internal static List<AccountModel> AccountsNeedingConnect(
        IEnumerable<AccountModel> accounts,
        Func<Guid, bool> isBackendConnected,
        Func<Guid, bool> hasCachedFolders)
        // #31: a shared mailbox has no credentials of its own — it reads through its parent's token. A
        // Graph-parent shared mailbox connects from PR 2 (the resolver borrows the parent's token); an
        // IMAP-parent shared mailbox stays deferred to PR 3, so it is excluded here and remains a
        // navigable, empty top-level node until then.
        => accounts.Where(a => (!a.IsShared || a.BackendKind == BackendKind.MicrosoftGraph)
                               && (!isBackendConnected(a.Id) || !hasCachedFolders(a.Id))).ToList();

    public void RefreshAccountList()
    {
        var before = Accounts.ToList();
        LoadAccountList();
        // An account removed in Manage Accounts leaves its place in the folder tree order, so the
        // accounts after it keep theirs (#1058).
        DropRemovedAccountsFromFolderTreeOrder(before);

        // Rebuild the folder tree from what's already cached so per-account changes that don't need a
        // reconnect are reflected immediately — notably a calendar-sync opt-in/out (#282), which
        // adds or removes that account's Calendar node (BuildFolderTree filters on SyncCalendar).
        // The reconnect loop below rebuilds again for any account that actually needs connecting.
        RebuildFolderListFromCache();

        // A newly added / re-opted-in account's calendars are discovered by the calendar sync pass,
        // which otherwise only runs every 15 minutes. Kick it now so its calendar node and any
        // per-calendar sub-nodes appear promptly rather than after the next pass or a restart (#282).
        TriggerCalendarSyncSoon();

        // Reconnect any account that isn't truly connected in its backend, OR whose folders aren't
        // cached in the VM (e.g. a newly added account). Checking the backend (_imap.IsConnected) —
        // not just _cachedFolders — is what catches an account that was re-consented / re-authed
        // mid-session: its VM state can look present while GraphMailService/ImapMailService dropped
        // it, so folder ops fail "…is not connected" until an app restart (#219). Reconnecting it
        // here fixes that without a restart. _cachedFolders is UI-thread-owned: read it on the UI
        // thread and marshal every write back through _ui so the background loop never touches it.
        // The VM-side predicate asks "has this account connected this session", which _cachedFolders
        // stopped answering in #516 — it is restored from SQLite at launch, so a never-connected
        // account would look present here and never be reconnected.
        ReconnectOfflineAccountsAsync("account-list-refresh").LogFaults("reconnect after account-list refresh");
    }

    /// <summary>
    /// Connects every account that is not truly connected, off the UI thread, then rewires the
    /// watchers. Shared by the account-list refresh, the network-returned handler and the offline
    /// retry loop (#637). Returns how many accounts connected.
    /// </summary>
    private async Task<int> ReconnectOfflineAccountsAsync(string source)
    {
        // _cachedFolders and _connectedAccountIds are UI-thread-owned: snapshot the work list on the
        // UI thread and marshal every write back through _ui so the background loop never touches them.
        // The VM-side predicate asks "has this account connected this session AND is it not known to
        // be offline": _cachedFolders stopped answering the first half in #516 (restored from SQLite at
        // launch), and the connectivity service answers the second so a dropped account reconnects.
        // An account with a connect already in flight — Reconnect (#615), Send and Receive, the
        // periodic check — is left to it: two connects for one account race, whichever finishes last
        // decides what the account list shows, and two logins to one POP3 maildrop are refused. Each
        // connect here is owned from claim to release by WithConnectClaimAsync (#1137), so a result
        // overtaken by a settings change is not applied and one account's failure never stops the rest.
        bool StillNeedsConnect(Guid id) => _connectedAccountIds.Contains(id) && (_connectivity?.IsAccountOnline(id) ?? true);
        List<Guid> candidates = [];
        _ui.Invoke(() => candidates = AccountsNeedingConnect(Accounts, _imap.IsConnected, StillNeedsConnect)
            .Select(a => a.Id).ToList());
        if (candidates.Count == 0) return 0;

        var connected = 0;
        await Task.Run(async () =>
        {
            foreach (var id in candidates)
            {
                var (_, ok) = await WithConnectClaimAsync(id, async claim =>
                {
                    // Another path may have connected it since the list was taken.
                    var needed = true;
                    _ui.Invoke(() => needed = AccountsNeedingConnect([claim.Account], _imap.IsConnected, StillNeedsConnect).Count > 0);
                    return needed && await ConnectAndApplyClaimedAsync(claim, maxAttempts: 3, source, rebuildTree: true).ConfigureAwait(false);
                }).ConfigureAwait(false);
                if (ok) connected++;
            }

            // Start the delta-poll/IDLE watcher for any newly-connected account and refresh the status
            // labels — previously a runtime-added account connected but was never polled for new mail.
            // WireUpWatchers also (re)subscribes the reachability handler against the fresh, live
            // account list, which is what the old inline block here did for issue #126.
            _ui.Invoke(WireUpWatchers);
        });
        return connected;
    }

    // ── Preview extraction ────────────────────────────────────────────────────────

    private static string TruncatePreview(string preview, int lines)
    {
        var limit = lines * 100;
        return preview.Length <= limit ? preview : preview[..limit].TrimEnd();
    }

    internal static string ExtractPreview(string plainText, string htmlText, int maxLines)
    {
        if (maxLines <= 0) return string.Empty;
        // As the backends build it, so a preview filled in by opening the message reads the same (#1430).
        var source = !string.IsNullOrWhiteSpace(plainText) ? plainText : Helpers.HtmlPreview.ToText(htmlText);
        return Helpers.HtmlPreview.FirstLines(source, maxLines);
    }

    // ── Calendar invite commands ─────────────────────────────────────────────────

    /// <summary>True when the open message contains a calendar invite that can be responded to.</summary>
    public bool HasCalendarInvite => IsMessageOpen
        && MessageDetail?.CalendarInvite != null
        && !string.Equals(MessageDetail.CalendarInvite.Method, "CANCEL", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds an accessible HTML event card for display in the WebView2 reading pane.
    /// The card is prepended to the message body HTML by the View.
    /// </summary>
    /// <summary>
    /// Raised to update the open invite card's in-document <c>aria-live</c> status region (issue #329).
    /// Host-window announcements are unreliable while focus is inside the reading-pane WebView2, so a
    /// reading-pane RSVP's sending / success / failure feedback is delivered here, inside the document
    /// the screen reader is already reading. The View injects the text via <c>ExecuteScriptAsync</c>.
    /// </summary>
    public event Action<string>? OpenInviteCardStatus;

    /// <summary>The ICS PARTSTAT for a user's answer; the confirmation's words are chosen by it.</summary>
    private static string PartStatFor(InviteResponse response) => response switch
    {
        InviteResponse.Accept    => "ACCEPTED",
        InviteResponse.Tentative => "TENTATIVE",
        InviteResponse.Decline   => "DECLINED",
        // No catch-all default: an unmapped value must not silently decline someone's meeting.
        _ => throw new ArgumentOutOfRangeException(nameof(response)),
    };

    [RelayCommand]
    private async Task AcceptInvite() => await RespondToInviteAsync(MessageDetail, InviteResponse.Accept);

    [RelayCommand]
    private async Task DeclineInvite() => await RespondToInviteAsync(MessageDetail, InviteResponse.Decline);

    [RelayCommand]
    private async Task TentativeInvite() => await RespondToInviteAsync(MessageDetail, InviteResponse.Tentative);

    /// <summary>
    /// Responds to the invite shown in a standalone <c>MessageWindow</c>. That window renders its own
    /// copy of the event card in its own WebView2, so the reply is driven by the message IT has open
    /// (<paramref name="detail"/>) rather than <see cref="MessageDetail"/> — in Window mode the
    /// reading pane is not showing this message, and may be showing a different one. Both feedback
    /// channels are redirected to that window for the same reason: <paramref name="cardStatus"/>
    /// writes into its card instead of the reading pane's, and <paramref name="hostAnnounce"/> raises
    /// the announcement on its automation peer instead of the main window's.
    /// </summary>
    public Task RespondToOpenInviteAsync(MailMessageDetail detail, InviteResponse response,
        Action<string> cardStatus, Action<string> hostAnnounce) =>
        RespondToInviteAsync(detail, response, cardStatus, hostAnnounce);

    /// <summary>
    /// The one RSVP path for an invite the user has open, wherever it is open. The optional sinks
    /// redirect the two feedback channels to a window other than the main one; with both null the
    /// reading pane's card and the main window's announcements are used.
    /// </summary>
    private async Task RespondToInviteAsync(MailMessageDetail? detail, InviteResponse response,
        Action<string>? cardStatus = null, Action<string>? hostAnnounce = null)
    {
        void Card(string text)
        {
            if (cardStatus != null) cardStatus(text);
            else OpenInviteCardStatus?.Invoke(text);
        }
        void Host(string text)
        {
            if (hostAnnounce != null) hostAnnounce(text);
            else Announce(text, AnnouncementCategory.Result);
        }

        var invite = detail?.CalendarInvite;
        if (invite == null)
        {
            // The card is shown but the invite data isn't available (e.g. a cache-served reopen before
            // reconstruction). Say so instead of returning silently (#329). The card is what's focused,
            // so route it through the card's live region as well as the host announce.
            var msg = Strings.MainVm_InviteNotReady;
            Card(msg);
            Host(msg);
            return;
        }

        // An invite opened from a .eml file (#939) is answered from the default account, as a reply is.
        var accountId = SendingAccountFor(detail!);
        var account = Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account == null)
        {
            // Through the card as well: focus is inside the WebView2 at this point, which is the very
            // case a host announcement is dropped for — without this the button press does nothing
            // the user can perceive.
            var msg = Strings.MainVm_InviteAccountUnavailable;
            Card(msg);
            Host(msg);
            return;
        }

        await SendIcsReplyForAsync(invite, account, PartStatFor(response),
            detail!.MessageId, detail!.FolderName, cardStatus, hostAnnounce);
    }

    /// <summary>
    /// Responds to a pending meeting invitation directly from the calendar list (Accept / Tentative /
    /// Decline) without opening the source email. Loads the invite from its source message (local
    /// cache first, IMAP fallback) and routes the reply through the account that RECEIVED the invite
    /// (<paramref name="evt"/>.AccountId) \u2014 never a default account (see issue #296).
    /// </summary>
    /// <param name="partStat">ACCEPTED, TENTATIVE or DECLINED; anything else throws before a reply is sent.</param>
    public async Task RespondToCalendarInviteAsync(CalendarEvent evt, string partStat)
    {
        // As PartStatFor: an answer QuickMail has no words for must not go out to the organizer.
        if (partStat is not ("ACCEPTED" or "TENTATIVE" or "DECLINED"))
            throw new ArgumentOutOfRangeException(nameof(partStat), partStat, "Not a reply QuickMail sends.");
        if (evt == null) return;

        if (string.IsNullOrEmpty(evt.SourceMessageId))
        {
            Announce(Strings.MainVm_InviteOriginalGone,
                     AnnouncementCategory.Result);
            return;
        }

        // Route strictly through the account that received the invite (#296 wrong-account routing).
        var account = Accounts.FirstOrDefault(a => a.Id == evt.AccountId);
        if (account == null)
        {
            Announce(Strings.MainVm_InviteAccountNotFound, AnnouncementCategory.Result);
            return;
        }

        MailMessageDetail? detail;
        try
        {
            detail = await _localStore.LoadDetailAsync(evt.AccountId, evt.SourceFolder, evt.SourceMessageId)
                     ?? await _imap.GetMessageDetailAsync(evt.AccountId, evt.SourceFolder, evt.SourceMessageId);
        }
        catch (Exception ex)
        {
            LogService.Log("RespondToCalendarInvite: load source", ex);
            Announce(Strings.MainVm_InviteOriginalNotOpened,
                     AnnouncementCategory.Result);
            return;
        }

        var invite = detail?.CalendarInvite;
        if (invite == null)
        {
            Announce(Strings.MainVm_InviteOriginalGone,
                     AnnouncementCategory.Result);
            return;
        }

        await SendIcsReplyForAsync(invite, account, partStat,
            evt.SourceMessageId, evt.SourceFolder);
    }

    /// <summary>
    /// Core ICS reply logic shared by the reading-pane RSVP buttons and the calendar-list response
    /// menu. Generates the REPLY, sends it from <paramref name="account"/> (the account that RECEIVED
    /// the invite \u2014 never a default), announces the outcome, and updates the calendar row's
    /// response status so the calendar reflects the reply immediately.
    /// </summary>
    private async Task SendIcsReplyForAsync(IcsModel invite, AccountModel account, string partStat,
        string sourceMessageId, string sourceFolder,
        Action<string>? cardStatus = null, Action<string>? hostAnnounce = null)
    {
        // Announcements follow the card: a reply driven from a standalone window must be announced on
        // that window's peer, not the main window's. Passing the sink per call rather than flipping a
        // shared "announce here instead" field keeps it correct across the await — a send takes
        // seconds, and unrelated announcements (sync status, a move result) must not be dragged along.
        void HostAnnounce(string text)
        {
            if (hostAnnounce != null) hostAnnounce(text);
            else Announce(text, AnnouncementCategory.Result);
        }

        // Feedback for a reading-pane RSVP goes through the card's in-document live region (#329), but
        // only while the reading pane still shows THIS invite \u2014 if the user navigated away during the
        // send, or this reply came from the calendar list, we must not write into a different card.
        // A caller-supplied sink (the standalone MessageWindow) owns a different document, so it wins
        // outright: that window's card is the one the user is reading, and the reading pane behind it
        // is not showing this message at all.
        void CardStatus(string text)
        {
            if (cardStatus != null)
            {
                cardStatus(text);
                return;
            }
            if (MessageDetail?.CalendarInvite is { } open &&
                string.Equals(open.Uid, invite.Uid, StringComparison.Ordinal))
                OpenInviteCardStatus?.Invoke(text);
        }

        CardStatus(Strings.MainVm_SendingReply);

        try
        {
            var attendeeName = account.SenderDisplayName;
            var attendeeEmail = account.Username;
            var icsContent = invite.GenerateReply(attendeeEmail, attendeeName, partStat);

            var password = _credentials.GetPassword(account.Id);
            await _smtp.SendIcsReplyAsync(icsContent, account, password, invite.Organizer ?? "");

            var eventTitle = invite.Summary ?? Strings.MainVm_CalendarEventFallback;
            HostAnnounce(InviteResponseSentText(partStat, eventTitle));

            // Say what actually happened. The event is upserted to the calendar for every response
            // (the block below runs regardless of partStat, so the calendar reflects the reply), but
            // the decline MESSAGE omits the calendar line — telling someone who declined "it's on your
            // calendar" would read oddly. This is the reliable, in-document confirmation the reporter
            // was missing (#329).
            CardStatus(InviteResponseCardText(partStat));

            // Update the calendar event's response status so the calendar pane reflects the reply.
            if (_calendarService != null && !string.IsNullOrEmpty(invite.Uid))
            {
                var status = partStat switch
                {
                    "ACCEPTED"  => CalendarResponseStatus.Accepted,
                    "DECLINED"  => CalendarResponseStatus.Declined,
                    "TENTATIVE" => CalendarResponseStatus.Tentative,
                    _           => CalendarResponseStatus.Pending,
                };

                // Upsert the event directly from the invite data so it appears in the
                // calendar immediately, even if the harvest hasn't run yet. The upsert
                // preserves any existing response_status (ON CONFLICT does not touch it),
                // so we set the status explicitly afterwards.
                var evt = new CalendarEvent
                {
                    Uid              = invite.Uid,
                    AccountId        = account.Id,
                    Summary          = invite.Summary ?? string.Empty,
                    Description      = invite.Description ?? string.Empty,
                    Location         = invite.Location ?? string.Empty,
                    Organizer        = invite.Organizer ?? string.Empty,
                    OrganizerName    = invite.OrganizerName ?? string.Empty,
                    StartTimeTicks   = invite.StartTime?.ToUniversalTime().Ticks,
                    EndTimeTicks     = invite.EndTime?.ToUniversalTime().Ticks,
                    Sequence         = invite.Sequence,
                    Method           = invite.Method,
                    SourceMessageId  = sourceMessageId,
                    SourceFolder     = sourceFolder,
                    ResponseStatus   = status,
                };
                await _calendarService.UpsertEventAsync(evt);
                // SetResponseStatusAsync updates the persisted row + in-memory list.
                // Needed because the upsert's ON CONFLICT clause does not overwrite
                // response_status (by design — harvest must not clobber user replies).
                await _calendarService.SetResponseStatusAsync(invite.Uid, account.Id, status);
                CalendarVm?.ApplyFiltersFromExternalUpdate();
            }
        }
        catch (Exception ex)
        {
            LogService.Log($"SendIcsReply ({partStat})", ex);
            HostAnnounce(StringsHelper.Format(Strings.MainVm_ResponseFailed, ex.Message));
            // A failed send would otherwise be silent in the reading pane too (host announce dropped),
            // and the buttons remain so the user can retry.
            CardStatus(Strings.MainVm_ReplyFailedCard);
        }
    }

    /// <summary>
    /// What is said once a reply to an invitation is sent, by ICS PARTSTAT: one of the three QuickMail
    /// sends (see <see cref="PartStatFor"/>), so any other value is a bug.
    /// </summary>
    internal static string InviteResponseSentText(string partStat, string eventTitle) => partStat switch
    {
        "ACCEPTED"  => StringsHelper.Format(Strings.MainVm_ResponseSentAccepted, eventTitle),
        "TENTATIVE" => StringsHelper.Format(Strings.MainVm_ResponseSentTentative, eventTitle),
        "DECLINED"  => StringsHelper.Format(Strings.MainVm_ResponseSentDeclined, eventTitle),
        _           => throw new ArgumentOutOfRangeException(nameof(partStat), partStat, "Not a reply QuickMail sends."),
    };

    /// <summary>The invitation card's confirmation once a reply is sent, by ICS PARTSTAT.</summary>
    internal static string InviteResponseCardText(string partStat) => partStat switch
    {
        "ACCEPTED"  => Strings.MainVm_YouAccepted,
        "TENTATIVE" => Strings.MainVm_YouTentativelyAccepted,
        "DECLINED"  => Strings.MainVm_YouDeclined,
        _           => throw new ArgumentOutOfRangeException(nameof(partStat), partStat, "Not a reply QuickMail sends."),
    };

    // ── Calendar folder activation ───────────────────────────────────────────────

    /// <summary>
    /// Raised when the calendar list should receive focus (View concern).
    /// The View subscribes and moves focus to the calendar event list.
    /// </summary>
    public event Action? CalendarPaneFocusRequested;

    /// <summary>
    /// Opens the calendar by selecting the Calendar virtual folder, exactly as if
    /// the user had pressed Enter on it in the folder tree. Bound to Ctrl+Shift+C.
    /// </summary>
    [RelayCommand]
    private async Task OpenCalendarAsync()
    {
        if (CalendarVm == null) return;
        await SelectFolderCommand.ExecuteAsync(CalendarFolder);
    }

    /// <summary>
    /// Opens the source invite message for a calendar event. Constructs a minimal
    /// <see cref="MailMessageSummary"/> stub and routes through <see cref="SelectMessageCommand"/>
    /// so the user's MessageOpenMode (ReadingPane/Tab/Window) is honored and SelectedAccount is
    /// resolved by the existing SelectMessageAsync logic (no duplicate account lookup needed here).
    /// Called by the View in response to <see cref="CalendarViewModel.OpenSourceMessageRequested"/>.
    /// </summary>
    internal void OpenCalendarSourceMessage(Guid accountId, string folder, string messageId)
    {
        LogService.Debug($"[CALENDAR] OpenCalendarSourceMessage accountId={accountId} folder={folder} messageId={messageId}");

        var summary = new MailMessageSummary
        {
            MessageId   = messageId,
            AccountId   = accountId,
            FolderName  = folder,
            Subject     = Strings.MainVm_CalendarInvitation, // fallback; replaced when detail loads
        };
        SelectMessageCommand.Execute(summary);
    }

    /// <summary>
    /// Schedules a debounced calendar harvest 2 seconds after the last FolderSynced event.
    /// Runs on the UI thread via Dispatcher so the CalendarService refresh is safe.
    /// </summary>
    private void ScheduleCalendarHarvest()
    {
        if (_calendarService == null || CalendarVm == null || OnlineMode) return;

        // Reset the timer — if a previous harvest was pending, it gets pushed back 2s.
        _calendarHarvestTimer ??= new System.Threading.Timer(_ =>
        {
            _ui.Post(async () =>
            {
                if (_calendarService == null || CalendarVm == null) return;
                await _calendarService.RefreshAsync();
                // Only re-apply filters if the calendar view is active (no UI churn otherwise).
                if (IsCalendarView)
                    CalendarVm.ApplyFiltersFromExternalUpdate();
            });
        }, null, Timeout.Infinite, Timeout.Infinite);

        _calendarHarvestTimer.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
    }

    // ── Graph calendar sync (read-down v1) ────────────────────────────────────────

    /// <summary>
    /// Starts the periodic Graph calendar pull: an immediate first pass (called after the startup
    /// mail sync completes, so OAuth tokens are warm and the token acquisition is silent), then
    /// every 15 minutes. Idempotent — a repeat call just restarts the schedule.
    /// </summary>
    private void StartGraphCalendarSyncTimer()
    {
        if (_graphCalendarSync == null || _calendarService == null || OnlineMode) return;

        _graphCalendarSyncTimer ??= new System.Threading.Timer(
            _ => _ui.Post(() => _ = RunGraphCalendarSyncAsync()), null, Timeout.Infinite, Timeout.Infinite);
        _graphCalendarSyncTimer.Change(TimeSpan.Zero, GraphCalendarSyncInterval);
    }

    /// <summary>
    /// Nudges the calendar sync timer to fire immediately (then resume its normal 15-minute
    /// cadence). Called when the account list changes so a newly added — or newly calendar-opted-in
    /// (#282) — account's calendars, and their per-calendar sub-nodes, appear right away instead of
    /// only after the next timer pass or an app restart. No-op if the timer isn't running yet
    /// (no calendar service, online mode, or startup hasn't reached StartGraphCalendarSyncTimer).
    /// </summary>
    private void TriggerCalendarSyncSoon()
        => _graphCalendarSyncTimer?.Change(TimeSpan.Zero, GraphCalendarSyncInterval);

    /// <summary>
    /// One Graph calendar sync pass: pulls every Graph account's primary calendar into the local
    /// store (replace-slice), then reloads the in-memory calendar. Announces the result (Status
    /// category) only while the calendar view is active, so background passes stay silent.
    /// Runs on the UI thread; overlapping passes (timer vs. F5) are skipped, not queued.
    /// </summary>
    /// <summary>
    /// Reloads the distinct per-account calendar sources from the local store into
    /// <see cref="_calendarSources"/> (best-effort; leaves the prior list on failure). Callers rebuild
    /// the folder tree afterward. No-op without a calendar service or in online mode.
    /// </summary>
    private async Task ReloadCalendarSourcesAsync()
    {
        if (_calendarService == null || OnlineMode) { _calendarSources = []; return; }
        try { _calendarSources = await _localStore.LoadCalendarSourcesAsync(); }
        catch (Exception ex) { LogService.Log("LoadCalendarSources", ex); }
    }

    private async Task RunGraphCalendarSyncAsync(
        CalendarSyncFollowUp followUp = CalendarSyncFollowUp.RefreshAndAnnounce)
    {
        if (_graphCalendarSync == null || _calendarService == null || OnlineMode) return;
        if (_graphCalendarSyncRunning) return;
        _graphCalendarSyncRunning = true;
        try
        {
            ReplaceCts(ref _graphCalSyncCts, out var ct);
            var result = await _graphCalendarSync.SyncAllAsync(ct);
            _lastCalendarPullUtc = DateTime.UtcNow;
            // Refresh the per-calendar source list and rebuild the tree so newly discovered calendars
            // appear as their own nodes (and vanished ones drop off).
            await ReloadCalendarSourcesAsync();
            BuildFolderTree();
            // Nothing eligible (no Graph accounts) or nothing pulled — leave the calendar alone.
            if (result.AccountsSynced == 0) return;
            if (followUp == CalendarSyncFollowUp.CallerHandlesIt) return;

            await _calendarService.RefreshAsync(ct);
            if (IsCalendarView)
            {
                var before = CalendarVm?.VisibleEvents.Count ?? 0;
                CalendarVm?.ApplyFiltersFromExternalUpdate();
                var after = CalendarVm?.VisibleEvents.Count ?? 0;

                if (followUp == CalendarSyncFollowUp.RefreshAndAnnounce)
                {
                    var n = result.EventsFetched;
                    Announce(StringsHelper.Count(n, Strings.MainVm_CalendarSyncComplete_One, Strings.MainVm_CalendarSyncComplete_Other),
                             AnnouncementCategory.Status);
                }
                else if (after != before)
                {
                    // Opening the calendar: only when the list the user was just given a count for
                    // has actually changed under them.
                    Announce(StringsHelper.Count(after, Strings.MainVm_CalendarUpdated_One, Strings.MainVm_CalendarUpdated_Other),
                             AnnouncementCategory.Status);
                }
            }
        }
        catch (OperationCanceledException) { /* shutdown or superseded pass — normal */ }
        catch (Exception ex)
        {
            // Best-effort background work: log, never surface a modal or break the caller.
            LogService.Log("GraphCalendarSync (background pass)", ex);
        }
        finally
        {
            _graphCalendarSyncRunning = false;
        }
    }

    // ── Calendar reminders ────────────────────────────────────────────────────────

    private System.Threading.Timer? _reminderTimer;
    private readonly HashSet<(string Uid, DateTime Start)> _firedReminders = [];
    internal bool RemindersEnabled;          // pushed from config at startup and ApplySettings
    internal int ReminderLeadMinutes = 10;

    /// <summary>Starts the once-a-minute reminder check (no-op without a calendar service).</summary>
    private void StartReminderTimer()
    {
        if (_calendarService == null || OnlineMode) return;
        _reminderTimer = new System.Threading.Timer(
            _ => _ui.Post(CheckReminders), null,
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60));
    }

    /// <summary>
    /// Fires one reminder per appointment occurrence whose start falls within the lead window.
    /// Recurring series are expanded over the window; each (uid, start) fires at most once per run
    /// of the app. Reminders are opt-in (CalendarReminders, default off).
    /// </summary>
    internal void CheckReminders()
    {
        if (!RemindersEnabled || _calendarService == null) return;

        var now = DateTime.Now;
        var windowEnd = now.AddMinutes(ReminderLeadMinutes);

        foreach (var e in _calendarService.Events)
        {
            if (!e.StartTime.HasValue) continue;
            if (e.ResponseStatus is CalendarResponseStatus.Declined or CalendarResponseStatus.Cancelled) continue;

            var rule = e.IsRecurring ? RecurrenceRule.Parse(e.RecurrenceRule) : null;
            IEnumerable<DateTime> starts;
            if (rule != null)
            {
                var excluded = new HashSet<DateTime>(e.GetExDates());
                starts = Helpers.RecurrenceExpander
                    .Expand(e.StartTime.Value, rule, now, windowEnd)
                    .Where(s => !excluded.Contains(s));
            }
            else
            {
                starts = e.StartTime.Value > now && e.StartTime.Value <= windowEnd
                    ? [e.StartTime.Value] : [];
            }

            foreach (var start in starts)
            {
                if (!_firedReminders.Add((e.Uid, start))) continue;
                var minutes = Math.Max(1, (int)Math.Round((start - now).TotalMinutes));
                var (title, body, spoken) = ReminderTexts(e.Summary, e.Location, minutes, start);
                _notifications?.ShowInfo(title, body, silent: _sounds?.SilencesToasts == true);
                _sounds?.Play(SoundEvent.CalendarReminder);
                Announce(spoken, AnnouncementCategory.Result);
            }
        }

        // Keep the fired set from growing without bound across long sessions.
        if (_firedReminders.Count > 500)
            _firedReminders.RemoveWhere(f => f.Start < now.AddDays(-1));
    }

    // Releases landing page — used when no specific update is known so the always-present
    // "No updates available" Help entry still takes users somewhere useful.
    private const string ReleasesPageUrl = UpdateCheckService.ReleasesPageUrl;

    // The published user guide splits on top-level headings, one page per "## " section, with a
    // pandoc-generated id on every heading beneath it. "Moving to the ARM version on a Snapdragon
    // PC" is a "### " under "Installing and Updating QuickMail", hence page + fragment rather than
    // a page of its own. Both halves are asserted against docs/USER-GUIDE.md by NativeArmNoticeTests.
    /// <summary>
    /// A reminder's notification title and text, and what is said, for an appointment
    /// <paramref name="minutes"/> minutes away that starts at <paramref name="start"/>.
    /// </summary>
    internal static (string Title, string Body, string Spoken) ReminderTexts(
        string? summary, string? location, int minutes, DateTime start)
    {
        var title = string.IsNullOrWhiteSpace(summary) ? Strings.MainVm_Appointment : summary;
        var body = string.IsNullOrWhiteSpace(location)
            ? StringsHelper.Count(minutes, Strings.MainVm_ReminderBody_One, Strings.MainVm_ReminderBody_Other, start)
            : StringsHelper.Count(minutes, Strings.MainVm_ReminderBodyAt_One, Strings.MainVm_ReminderBodyAt_Other, start, location);
        return (title, body, StringsHelper.Count(minutes, Strings.MainVm_Reminder_One, Strings.MainVm_Reminder_Other, title, start));
    }

    internal const string ArmSwitchGuideAnchor = "moving-to-the-arm-version-on-a-snapdragon-pc";
    internal const string ArmSwitchGuideUrl =
        $"https://kellylford.github.io/QuickMail/installing-and-updating-quickmail.html#{ArmSwitchGuideAnchor}";

    // Version string of a found update (e.g. "0.8.1"); empty when up to date. Feeds the
    // update dialog for self-updating (installed) copies.
    private string _updateVersion = string.Empty;

    /// <summary>
    /// Raised for self-updating (installed) copies when the Help update entry is activated:
    /// the View shows the QuickMail Update dialog (restart now / what's new / dismiss).
    /// Portable copies never raise this — they open the release page instead, because
    /// updating them really is a manual download.
    /// </summary>
    public event EventHandler<(string Version, string WhatsNewUrl)>? UpdateDialogRequested;

    /// <summary>
    /// Raised on the first launch after an update was applied: the View shows the
    /// "QuickMail Update Installed" dialog. Gated by the ShowUpdateInstalledAlerts setting.
    /// </summary>
    public event EventHandler<(string Version, string WhatsNewUrl)>? UpdateInstalledDialogRequested;

    /// <summary>
    /// Detects that an update was applied since the previous run (recorded LastRunVersion
    /// differs from the running version) and raises the update-installed notice. Both the
    /// recording and the notice are installed-copies-only: a portable or dev run on the same
    /// profile must neither trigger a phantom notice on the next installed launch nor leave
    /// a record that suppresses/creates one. Called once per launch by the View after the
    /// main window has loaded; <paramref name="dialogAllowed"/> is false on the no-account
    /// startup path, where the version is stamped but no dialog may stack on onboarding.
    /// </summary>
    public void MaybeShowUpdateInstalledNotice(bool dialogAllowed = true)
    {
        // Version hops outside a Velopack install are dev/portable swaps, not updates —
        // don't record them either, or an installed↔portable alternation on the shared
        // default profile announces updates that never happened.
        if (!Helpers.VelopackRuntime.IsInstalled) return;

        var cfg = _configService.Load();
        if (cfg.LastRunVersion == CurrentVersion) return;

        var previous = cfg.LastRunVersion;
        cfg.LastRunVersion = CurrentVersion;
        _configService.Save(cfg);

        if (!dialogAllowed) return;
        // No previous record: first run ever (or first run of a version that tracks this) —
        // nothing was "installed" from the user's point of view.
        if (string.IsNullOrEmpty(previous)) return;
        // Only a forward move is an update; a downgrade (rollback install) must not be
        // announced as one. Unparseable records fail closed (no dialog).
        if (!Version.TryParse(previous, out var prev) ||
            !Version.TryParse(CurrentVersion, out var current) ||
            current <= prev)
            return;
        if (!cfg.ShowUpdateInstalledAlerts) return;

        UpdateInstalledDialogRequested?.Invoke(this,
            (CurrentVersion, UpdateCheckService.ReleaseTagUrl(CurrentVersion)));
    }

    /// <summary>
    /// On an ARM64 device running the x64 build, mentions once per version that a native ARM
    /// build exists. Called at the same startup moment as the update-installed notice.
    ///
    /// Deliberately an announcement and a Help menu entry rather than a dialog: nothing here
    /// is urgent, and a modal at launch would interrupt the first thing a screen reader user
    /// hears. Category is Result, not Status, for the same reason the update-available notice
    /// is — a one-time discovery outcome, which users who silence background progress chatter
    /// must still hear. The Help entry stays visible afterwards, so this never repeats to
    /// remain findable.
    /// </summary>
    public void MaybeAnnounceNativeArmAvailable()
    {
        if (!IsNativeArmAvailable) return;

        var cfg = _configService.Load();
        if (cfg.NativeArmNoticeVersion == CurrentVersion) return;

        cfg.NativeArmNoticeVersion = CurrentVersion;
        _configService.Save(cfg);

        // States the benefit and the action, and does not imply the running build is broken —
        // it works, it is simply emulated.
        //
        // The uninstall-first instruction is load-bearing, not politeness. Both architectures
        // pack from one packId, so their installers share an MSI UpgradeCode but get a fresh
        // random ProductCode per pack, and the Upgrade row's VersionMax is exclusive. Installing
        // the ARM build over an x64 build *of the same version* therefore matches neither the
        // upgrade nor the downgrade row: Windows Installer registers it as a second, unrelated
        // product beside the first, and Velopack — seeing that version already staged — leaves
        // the existing x64 binary in current\. The user is still emulated, and because
        // NativeArmNoticeVersion was stamped above, this notice never says so again. Uninstalling
        // first is what keeps the switch from failing silently.
        Announce(Strings.MainVm_ArmAvailable, AnnouncementCategory.Result);
    }

    /// <summary>
    /// Opens the user guide's ARM section rather than the releases page. Switching is a manual
    /// uninstall and reinstall — no update path crosses architectures — and doing it in the wrong
    /// order fails silently, so the instruction has to travel with the download link.
    ///
    /// The releases page carried that warning only while v0.8.37 was newest; every release after
    /// it puts notes with no ARM section on top, and this entry would then hand an ARM user the
    /// installer with nothing telling them to uninstall first (#477). The guide section is
    /// versionless, holds the numbered steps and the recovery, and links on to the releases page
    /// for the download itself. <see cref="ArmSwitchGuideAnchor"/> is pinned to the real heading
    /// by <c>NativeArmNoticeTests</c>, since a reworded heading would break the anchor silently.
    /// </summary>
#pragma warning disable CA1822 // [RelayCommand] target must be an instance method for the MVVM Toolkit source generator
    [RelayCommand]
    private void OpenArmDownloadPage() =>
        Helpers.ExternalUriPolicy.TryOpenExternal(ArmSwitchGuideUrl);
#pragma warning restore CA1822

    [RelayCommand]
    private void OpenUpdatePage()
    {
        if (_updateCheckService?.SelfUpdatePending == true && !string.IsNullOrEmpty(_updateVersion))
        {
            // Installed copy: the update is already downloading/downloaded — sending the user
            // to the release page would wrongly suggest a manual download is needed.
            UpdateDialogRequested?.Invoke(this, (_updateVersion, UpdateReleaseUrl));
            return;
        }

        // The specific release when one was found; otherwise the general releases page.
        // UpdateReleaseUrl comes from the GitHub API response, so route it through the
        // external-URI allow-list like any other externally sourced link.
        var url = string.IsNullOrEmpty(UpdateReleaseUrl) ? ReleasesPageUrl : UpdateReleaseUrl;
        Helpers.ExternalUriPolicy.TryOpenExternal(url);
    }

    /// <summary>
    /// Applies the downloaded update and restarts QuickMail. On success the process exits
    /// inside this call. On failure the user hears an accurate outcome and the app keeps
    /// running; a cancellation (the update dialog was dismissed) is silent. The token lets
    /// the dialog retract a restart that is waiting on a slow download.
    /// </summary>
    public async Task RestartToUpdateAsync(CancellationToken cancellationToken)
    {
        if (_updateCheckService is null) return;
        var ok = await _updateCheckService.RestartToUpdateAsync(cancellationToken);
        if (!ok && !cancellationToken.IsCancellationRequested)
            // No promise of a next-start install: when the download failed, nothing is
            // staged — the next launch re-checks and tries the download again.
            Announce(Strings.MainVm_UpdateNotApplied, AnnouncementCategory.Result);
    }

    // Startup check: silent when already up to date (announcing "no updates" on every launch
    // would be chatter). Only a found update is announced; the menu entry reflects the result either way.
    public async Task CheckForUpdateInBackgroundAsync()
    {
        if (_updateCheckService is null) return;
        try
        {
            // Scoped token gives the caller an explicit cancellation bound. The service also
            // cancels its own internal token on Dispose (app exit), so either path stops the request.
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var info = await _updateCheckService.CheckForUpdateAsync(cts.Token);
            if (info is not null)
            {
                _updateVersion      = info.Version;
                UpdateAvailableText = StringsHelper.Format(Strings.MainVm_UpdateAvailable, info.Version);
                UpdateReleaseUrl    = info.HtmlUrl;
                // Result, not Status: a one-time discovery outcome. Users who silence background
                // Status chatter (the main reason that setting exists) must still hear this.
                Announce(StringsHelper.Format(Strings.MainVm_UpdateAvailableSpoken, info.Version), AnnouncementCategory.Result);
            }
            else
            {
                _updateVersion      = string.Empty;
                UpdateAvailableText = NoUpdateText;
                UpdateReleaseUrl    = string.Empty;
            }
        }
        catch (Exception ex)
        {
            LogService.Debug($"CheckForUpdate: {ex.Message}");
        }
    }
}

