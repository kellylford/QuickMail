using System;
using System.Collections.Generic;

using TheIdeaPlace.Editor;

namespace QuickMail.Models;

/// <summary>Global application configuration plus optional per-account overrides.</summary>
public class ConfigModel
{
    // ── Global settings ──────────────────────────────────────────────────────────

    /// <summary>Number of body-preview lines shown in the message list. 0 = disabled.</summary>
    public int PreviewLines { get; set; } = 3;

    /// <summary>
    /// Read messages as plain text: render each message from its original text/plain part
    /// (falling back to text extracted from the HTML when the sender sent no plain-text part)
    /// instead of the HTML body. Sticky preference; applies to the reading pane, message tabs,
    /// and the standalone message window. Default off (issue #34).
    /// </summary>
    public bool ReadAsPlainText { get; set; } = false;

    /// <summary>
    /// Show pictures that travel inside a message (<c>cid:</c> parts) in the reading pane, message
    /// tabs and message windows. They contact no server, so there is no tracking or privacy cost;
    /// on by default. Pictures a message links to on the web are a separate matter; see
    /// <see cref="LoadWebPictures"/>. Off shows each picture's alt text instead, as before.
    /// </summary>
    public bool ShowEmbeddedPictures { get; set; } = true;

    /// <summary>
    /// Load the pictures a message links to on the web for every message, rather than only when the
    /// user asks for them with Load Pictures (#508). Off by default: fetching a picture tells its
    /// server that the message was opened, when, and from which IP address — which is what a
    /// tracking pixel is for. QuickMail fetches them itself, without cookies, from public
    /// addresses only.
    /// </summary>
    public bool LoadWebPictures { get; set; }

    /// <summary>
    /// How to display the message list.
    /// Values: "messages" (flat list), "conversations" (grouped by subject), "from" (grouped by sender).
    /// </summary>
    public string ViewMode { get; set; } = "messages";

    /// <summary>
    /// How to sort the message list or groups.
    /// Values: "dateDesc", "dateAsc", "alphaAsc", "alphaDesc", "countDesc", "countAsc".
    /// </summary>
    public string Sort { get; set; } = "dateDesc";

    /// <summary>
    /// When true (the default) each folder remembers the message-list presentation it was last
    /// given, and opens that way next time. When false the presentation is a single app-wide
    /// setting, as it was before issue #520.
    /// </summary>
    public bool RememberViewPerFolder { get; set; } = true;

    /// <summary>
    /// How many days of mail to sync. 0 = sync all mail (no date filter).
    /// Supported values: 7, 30, 180, 365, or 0 (all).
    /// </summary>
    public int SyncDays { get; set; } = 30;

    // ── Startup (#516) ───────────────────────────────────────────────────────────
    // Which folder QuickMail opens in, and how much it syncs getting there. Replaces the old
    // "mark a saved view as the default" route, which took four steps and a permanent saved-view
    // artifact to express one preference.

    /// <summary>
    /// Where QuickMail opens. Empty (the default) means All Mail — the behaviour before this
    /// setting existed. Three other forms:
    /// <list type="bullet">
    /// <item>A virtual-folder key with no NUL prefix, e.g. <c>"AllInboxes"</c>. An INI file cannot
    /// carry a NUL, so the sentinel prefix is stripped on write and restored on read — the same
    /// convention <see cref="SavedView.VirtualFolderKey"/> already uses.</item>
    /// <item>A real folder's <c>FullName</c>, paired with <see cref="StartupFolderAccount"/>.</item>
    /// <item><c>"view:{guid}"</c> — only ever written by the one-time migration off
    /// <c>SavedView.IsDefault</c>, for a multi-folder default view that no single folder can
    /// express. No picker offers this form.</item>
    /// </list>
    /// An unresolvable value falls back to All Mail; it is never an error.
    /// </summary>
    public string StartupFolder { get; set; } = string.Empty;

    /// <summary>
    /// Owning account for <see cref="StartupFolder"/> when it names a real folder. Empty means
    /// <see cref="StartupFolder"/> is a virtual-folder key or a view reference, which belong to no
    /// single account.
    /// </summary>
    public string StartupFolderAccount { get; set; } = string.Empty;

    /// <summary>
    /// Display text for the configured startup folder, shown in Settings. Stored rather than
    /// derived because for Microsoft Graph accounts <c>FullName</c> is an opaque server id, so
    /// there is nothing human-readable to fall back on when the folder list is not loaded yet.
    /// </summary>
    public string StartupFolderLabel { get; set; } = string.Empty;

    /// <summary>
    /// How much to sync at launch. Values: <c>"startupFolder"</c> (default — only the folders the
    /// startup folder covers), <c>"inboxes"</c> (every account's Inbox), <c>"all"</c> (every
    /// non-excluded folder on every account, the behaviour before this setting existed).
    /// Nothing is skipped permanently under any value: the periodic sweep still visits every
    /// folder, and the IMAP IDLE / Graph delta watchers still cover every account's Inbox live,
    /// so new-mail notifications are unaffected.
    /// </summary>
    public string StartupSyncScope { get; set; } = StartupSyncScopeStartupFolder;

    public const string StartupSyncScopeStartupFolder = "startupFolder";
    public const string StartupSyncScopeInboxes       = "inboxes";
    public const string StartupSyncScopeAll           = "all";

    /// <summary>Normalizes a persisted or user-supplied scope, falling back to the default.</summary>
    public static string ParseStartupSyncScope(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "inboxes"        => StartupSyncScopeInboxes,
        "all"            => StartupSyncScopeAll,
        "startupfolder"  => StartupSyncScopeStartupFolder,   // explicit, not just the fallback
        _                => StartupSyncScopeStartupFolder,
    };

    /// <summary>Maximum simultaneous IMAP connections QuickMail may open per account.</summary>
    public int MaxImapConnectionsPerAccount { get; set; } = 6;

    /// <summary>
    /// Whether Add Account may look up server settings on the network for a domain the built-in
    /// provider table does not recognize (Mozilla's autoconfig database, then the domain's own
    /// Exchange Autodiscover endpoint). When off, only the offline provider table is consulted and
    /// an unknown domain goes straight to manual entry. The built-in table always works either way.
    /// </summary>
    public bool AutoDiscoverOnline { get; set; } = true;

    /// <summary>
    /// Number of messages to fetch on the initial sync of a folder (when no local UID exists).
    /// Default is 500. Set to 0 to fetch all messages in the folder.
    /// </summary>
    public int InitialSyncCount { get; set; } = 500;

    /// <summary>
    /// Poll interval (seconds) for the Microsoft Graph new-mail delta watcher. Default 60, clamped
    /// to 30–600. IMAP accounts use a held IDLE connection instead and ignore this setting.
    /// </summary>
    public int GraphPollSeconds { get; set; } = 60;

    /// <summary>
    /// Fallback mail-sync interval in minutes. Primary new-mail detection is IMAP IDLE (server push);
    /// this periodic inbox sync is a safety net for when a server never pushes, the held IDLE
    /// connection dies quietly, or read/flag state changed in another client (which IDLE never
    /// reports). Default 5. Set to 0 to disable and rely on IDLE alone. Clamped to 0 or 1–120.
    /// </summary>
    public int MailSyncPollMinutes { get; set; } = 5;

    /// <summary>
    /// Days of Inbox mail whose full bodies sync downloads for offline reading (#637).
    /// 0 (the default) is off: bodies are cached only as messages are opened or prefetched.
    /// Offered as 0, 7, 30, 90, 180, 365 or <see cref="OfflineBodyDaysAll"/>; never wider than
    /// <see cref="SyncDays"/> when that is set.
    /// Attachments are not included — they are fetched when opened and need a connection.
    /// </summary>
    public int OfflineBodyDays { get; set; } = 0;

    /// <summary>
    /// When true, the offline-bodies pass also downloads the text of messages in folders other than the Inbox
    /// (#717, phase 3) — every folder except Trash, Junk, Drafts and the Outbox, Sent included — so full-message
    /// search covers Sent and archived mail without opening each message first. Off by default: it can multiply
    /// what is downloaded.
    /// </summary>
    public bool OfflineBodyAllFolders { get; set; } = false;

    /// <summary>
    /// <see cref="OfflineBodyDays"/> value for every message, however old. Not 0, which is "off"
    /// here — unlike <see cref="SyncDays"/>, where 0 is "all mail".
    /// </summary>
    public const int OfflineBodyDaysAll = -1;

    /// <summary>
    /// The offline-bodies window actually used: <see cref="OfflineBodyDays"/> capped by
    /// <see cref="SyncDays"/>. 0 is off; <see cref="int.MaxValue"/> is unbounded, so a wider
    /// window always compares greater.
    /// </summary>
    public int EffectiveOfflineBodyDays
    {
        get
        {
            if (OfflineBodyDays == 0) return 0;
            var wanted = OfflineBodyDays < 0 ? int.MaxValue : OfflineBodyDays;
            return SyncDays <= 0 ? wanted : Math.Min(wanted, SyncDays);
        }
    }

    /// <summary>
    /// The oldest date inside an effective offline-bodies window of <paramref name="effectiveDays"/>
    /// (a positive <see cref="EffectiveOfflineBodyDays"/>); the unbounded window starts at the
    /// beginning of time.
    /// </summary>
    public static DateTimeOffset OfflineBodyWindowStart(int effectiveDays, DateTimeOffset now)
        => effectiveDays == int.MaxValue ? DateTimeOffset.MinValue : now.AddDays(-effectiveDays);

    // ── Appearance ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The active theme id. "system" follows the OS light/dark setting and yields
    /// entirely to Windows High Contrast; other values name a built-in ("parchment",
    /// "dark", "ember", "fjord", "heather") or a user theme id.
    /// </summary>
    public string AppearanceThemeId { get; set; } = "system";

    /// <summary>App-wide text scale. Discrete steps 1.0/1.1/1.25/1.5/1.75/2.0.</summary>
    public double AppearanceTextScale { get; set; } = 1.0;

    /// <summary>Font family override applied app-wide. Empty = use the theme's font.</summary>
    public string AppearanceFontFamily { get; set; } = string.Empty;

    /// <summary>Always underline hyperlinks in message content. Default off.</summary>
    public bool AppearanceUnderlineLinks { get; set; } = false;

    /// <summary>Thicker keyboard focus indicators (2px → 4px). Default off.</summary>
    public bool AppearanceThickFocus { get; set; } = false;

    /// <summary>
    /// Message-list row density: "comfortable" (default) or "compact". Affects
    /// row padding ONLY — the accessibility surface (UIA tree, announcements)
    /// is identical in both modes, by design (#421).
    /// </summary>
    public string AppearanceListDensity { get; set; } = "comfortable";

    /// <summary>Override sender HTML colors/fonts with theme colors in the reading pane. Default off.</summary>
    public bool AppearanceForceMessageTheme { get; set; } = false;

    // ── Screen reader announcement settings ──────────────────────────────────────

    /// <summary>Master switch for all custom screen reader announcements from QuickMail code.</summary>
    public bool CustomAnnouncements { get; set; } = true;

    /// <summary>Announce instructional hints (e.g. how to use the search box).</summary>
    public bool AnnounceHints { get; set; } = true;

    /// <summary>Announce background loading and sync progress.</summary>
    public bool AnnounceStatus { get; set; } = true;

    /// <summary>Announce action results (search counts, copy confirmations). Delete, archive and move have their own
    /// setting, <see cref="AnnounceMessageActions"/>.</summary>
    public bool AnnounceResults { get; set; } = true;

    /// <summary>
    /// Announce the outcome of common message commands — delete, archive (issue #317) and move (#670). Split out
    /// from <see cref="AnnounceStatus"/> so users can silence this frequent chatter (it can interrupt
    /// the screen reader reading the next message) without muting sync/loading progress. On by default.
    /// </summary>
    public bool AnnounceMessageActions { get; set; } = true;

    /// <summary>Announce spelling errors while typing (before the word is complete). Default off.</summary>
    public bool AnnounceSpellingWhileTyping { get; set; } = false;

    /// <summary>Announce spelling errors when the caret moves into a misspelled word during navigation.</summary>
    public bool AnnounceSpellingWhileNavigating { get; set; } = true;

    /// <summary>Announce spelling suggestions when a misspelling is announced.</summary>
    public bool AnnounceSpellingSuggestions { get; set; } = true;

    /// <summary>Controls how suggestions are worded: "justSuggestions" or "numbersWithSuggestions".</summary>
    public string SpellingSuggestionsVerbosity { get; set; } = "numbersWithSuggestions";

    /// <summary>Announce the block type (heading level, list item, normal text) when the caret moves to a different paragraph in HTML compose mode.</summary>
    public bool AnnounceFormattingWhileNavigating { get; set; } = true;

    /// <summary>
    /// Legacy: include the flag name before read status in each message row's accessible name.
    /// <para>Superseded by the Message List Fields chooser, where Flag is one orderable field with
    /// its own checkbox. Read exactly once — when <c>rowlayout.json</c> does not yet exist — to seed
    /// the default layout, so a user who had this off does not suddenly start hearing flags. After
    /// the first save the layout owns the choice and this key is never consulted again. Retained
    /// (not deleted) so an existing config.ini still migrates correctly.</para>
    /// </summary>
    public bool AnnounceFlagStatus { get; set; } = true;

    /// <summary>
    /// When true, message list rows speak field labels in each row's accessible name
    /// ("From: Chris Lee. Subject: Budget review."); when false (default) they speak concise field
    /// data only. Applies to all three row kinds (messages, conversation groups, sender groups).
    /// State and count fields are never labelled — "unread" and "3 messages" already say what they
    /// are. Mirrors <see cref="ContactListShowFieldLabels"/>.
    /// </summary>
    public bool MessageListShowFieldLabels { get; set; } = false;

    /// <summary>
    /// What separates the fields of a message list row's spoken name, for all three row kinds:
    /// a period (default, what rows have always said), a comma, or a space (#802). Set in the
    /// Message List Fields window.
    /// </summary>
    public RowFieldSeparator MessageListFieldSeparator { get; set; } = RowFieldSeparator.Period;

    /// <summary>
    /// When true, the address-book contact list speaks field labels in each row's accessible name
    /// ("Name … email … account …"); when false (default) it speaks concise field data only
    /// ("Kelly Ford, kelly@example.com, Local address book"), matching how the message list reads.
    /// </summary>
    public bool ContactListShowFieldLabels { get; set; } = false;

    /// <summary>
    /// When true, the calendar event list speaks field labels in each row's accessible name
    /// ("Subject … when … status …"); when false (default) it speaks concise data only, matching
    /// how the message and contact lists read. Mirrors <see cref="ContactListShowFieldLabels"/>.
    /// </summary>
    public bool CalendarListShowFieldLabels { get; set; } = false;

    /// <summary>
    /// When true, the rules list speaks field labels in each row's accessible name
    /// ("Rule … account …"); when false (default) it speaks concise data only
    /// ("Newsletters, IdeaPlace"), matching how the contact and calendar lists read.
    /// Mirrors <see cref="ContactListShowFieldLabels"/>.
    /// </summary>
    public bool RuleListShowFieldLabels { get; set; } = false;

    /// <summary>
    /// Fire a notification before each appointment. OFF by default (opt-in, per the
    /// announcement-infra convention for potentially intrusive features; full-calendar spec Q6).
    /// </summary>
    public bool CalendarReminders { get; set; } = false;

    /// <summary>Minutes before an appointment's start that the reminder fires. Default 10.</summary>
    public int CalendarReminderMinutes { get; set; } = 10;

    // ── Flagging ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// The Guid string of the named flag that the K key applies.
    /// Defaults to the built-in "Flagged" flag (FlagDefinition.BuiltInFlagId).
    /// If the stored Guid does not match any defined flag, FlagService falls back to the built-in.
    /// </summary>
    public string DefaultFlagId { get; set; } = "00000000-0000-0000-0000-000000000001";

    // ── Compose ───────────────────────────────────────────────────────────────────

    /// <summary>Editing mode new compose windows start in. Drafts reopen in the mode they were saved in; templates always reopen in plain text.</summary>
    public ComposeMode DefaultComposeMode { get; set; } = ComposeMode.PlainText;

    /// <summary>
    /// Replies follow the original message's format whatever <see cref="DefaultComposeMode"/> says.
    /// A reply to a message that has HTML opens in HTML, so the original is quoted as a real quote
    /// block rather than as lines starting "&gt; " (#1050). A reply to a plain-text message does not
    /// open in HTML: an HTML default becomes Plain Text; Plain Text and Markdown are kept. Forwards
    /// of HTML messages open in HTML regardless. On by default. Stored as
    /// <c>ReplyInOriginalFormat</c>; 0.8.75 and 0.8.76 wrote it as <c>ReplyInHtmlToHtmlMessages</c>,
    /// which is still read.
    /// </summary>
    public bool ReplyInOriginalFormat { get; set; } = true;

    /// <summary>
    /// Spell-check compose text in the background as it is typed or pasted. Off, compose windows
    /// don't turn WPF's spell checker on until Check Spelling (F7) or Next/Previous Misspelling
    /// (Ctrl+F7 / Ctrl+Shift+F7) asks for it: WPF's background check of a long pasted text with
    /// many unknown words blocks the window for seconds and screen readers misread lines meanwhile
    /// (#883, dotnet/wpf#6106). On by default.
    /// </summary>
    public bool CheckSpellingAsYouType { get; set; } = true;

    /// <summary>
    /// The new message editor (#1099): compose windows opened afterwards use the hosted WinUI
    /// editor (<c>Controls/WinUiEditorHost</c>) for the body in every mode, Plain Text, Markdown
    /// and HTML, in place of the WPF text box and rich text box. On by default. Off, QuickMail
    /// uses the WPF editors and runs no WinUI code at all; it is the way back if the new editor
    /// misbehaves.
    /// </summary>
    public bool UseNewEditor { get; set; } = true;

    /// <summary>Automatically save composes as drafts while editing.</summary>
    public bool AutoSaveDrafts { get; set; } = true;

    /// <summary>Ask before sending or queuing a message. Off preserves the existing send workflow.</summary>
    public bool ConfirmBeforeSend { get; set; }

    /// <summary>
    /// Remember the people messages are sent to, in recipients.json, apart from the address book (#1037).
    /// Off by default. Only the remembering: whether they are suggested is <see cref="SuggestPeopleEmailed"/>.
    /// </summary>
    public bool RememberRecipients { get; set; }

    /// <summary>
    /// Show address suggestions while typing in To, Cc, Bcc and an appointment's Invite field (#1037). On by
    /// default. Off, no list ever appears and Tab and Enter keep what was typed, whatever the two below say.
    /// </summary>
    public bool SuggestAddresses { get; set; } = true;

    /// <summary>Suggest contacts and groups from the address book, synced contacts included. On by default.</summary>
    public bool SuggestFromAddressBook { get; set; } = true;

    /// <summary>
    /// Suggest people remembered from sent mail (<see cref="RememberRecipients"/>). On by default; it offers
    /// nothing until remembering has been turned on.
    /// </summary>
    public bool SuggestPeopleEmailed { get; set; } = true;

    /// <summary>Seconds between automatic draft saves. Clamped to 30–600.</summary>
    public int AutoSaveIntervalSeconds { get; set; } = 120;

    // ── Advanced ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// How log lines are formatted.
    /// "actionFirst" (default): message then timestamp — easier to scan with a screen reader.
    /// "timeFirst": timestamp then message — the historical format.
    /// </summary>
    public string LogFormat { get; set; } = "actionFirst";

    /// <summary>
    /// Whether to write log entries to quickmail.log. Default off.
    /// When off and /debug is not active, Log() is a no-op.
    /// /debug always overrides this setting and forces logging on.
    /// </summary>
    public bool EnableLogging { get; set; } = false;

    /// <summary>
    /// Whether to record connection diagnostics: the connection.log journal, the per-host socket
    /// census, automatic reachability probing, and the Connection Diagnostics window in the Help
    /// menu. Default off — it is a troubleshooting tool, not something every session needs.
    ///
    /// Turning it on takes effect immediately; the journal begins recording from that moment, so a
    /// problem already in progress will be captured from the point it is switched on rather than
    /// needing a restart.
    /// </summary>
    public bool ConnectionDiagnostics { get; set; } = false;

    /// <summary>
    /// Makes the space bar in every text field reach screen readers as a typed character
    /// (issue #300). WPF inserts a space through an editing command and marks the key handled,
    /// so Windows never sends the WM_CHAR a screen reader watches to end a word, and word echo
    /// is silent until the next punctuation mark. Off by default, so only someone who turns it on
    /// gets the change: with it on, typed-character echo was reported to stop speaking "space".
    /// Takes effect immediately.
    /// </summary>
    public bool NvdaTypingFix { get; set; } = false;

    /// <summary>
    /// Whether File, Export Settings and File, Import Settings are offered (issue #507). Off by
    /// default: moving settings means writing account details and the address book to a file, or
    /// replacing this computer's settings, so it waits until the user asks for it. Stays on once
    /// turned on. Belongs to this computer: an import never changes it.
    /// </summary>
    public bool AllowSettingsTransfer { get; set; } = false;

    // ── Tutorial ──────────────────────────────────────────────────────────────────

    /// <summary>Show a confirmation dialog before emptying trash. Default on.</summary>
    public bool ConfirmEmptyTrash { get; set; } = true;

    /// <summary>
    /// How many recently used folders the Move to Folder and Copy to Folder submenus offer. 0 turns
    /// the submenus off, and Move and Copy to Folder go straight to the folder picker as before.
    /// </summary>
    public int RecentFolderCount { get; set; } = DefaultRecentFolderCount;

    /// <summary>The default for <see cref="RecentFolderCount"/>.</summary>
    public const int DefaultRecentFolderCount = 10;

    /// <summary>
    /// The most <see cref="RecentFolderCount"/> can be, and how many each account remembers whatever
    /// it is set to, so raising the setting shows folders already used rather than starting over.
    /// </summary>
    public const int RecentFolderLimit = 20;

    // ── Saving messages (#728) ────────────────────────────────────────────────────

    /// <summary>
    /// The format Save (Ctrl+S) writes without asking, and the type Save As starts on:
    /// "eml" (the original message), "txt", "html" or "pdf". See <see cref="MessageSaveFormats"/>.
    /// </summary>
    public string SaveMessageFormat { get; set; } = "eml";

    /// <summary>
    /// The folder Save (Ctrl+S) writes into without asking. Empty means the user's Documents folder,
    /// resolved at save time rather than stored, so a profile moved between machines still works.
    /// </summary>
    public string SaveMessageFolder { get; set; } = string.Empty;

    /// <summary>Where Save As last saved to, so the next Save As starts there. Not shown in Settings.</summary>
    public string LastSaveAsFolder { get; set; } = string.Empty;

    // ── Notifications ─────────────────────────────────────────────────────────────

    /// <summary>Show a Windows toast notification when new mail arrives in an inbox. Default off —
    /// the user opts in from Settings.</summary>
    public bool NotifyOnNewMail { get; set; } = false;

    /// <summary>
    /// Show a Windows toast when a message arrives in a watched conversation (Ctrl+Shift+W).
    /// Independent of <see cref="NotifyOnNewMail"/>, and unlike it this fires in <b>any</b> folder,
    /// not just the inbox — a watched thread's next reply can land anywhere. Default off.
    /// </summary>
    public bool NotifyOnWatchedConversation { get; set; } = false;

    // ── Sounds (#912) ─────────────────────────────────────────────────────────────

    /// <summary>Play sounds for mail events such as a message being sent. Default off. A rule's own
    /// sound does not depend on this: adding one to a rule is already asking for it.</summary>
    public bool PlayEventSounds { get; set; } = false;

    /// <summary>Silences every sound, including rule sounds. Only an explicit preview still plays.</summary>
    public bool MuteSounds { get; set; } = false;

    /// <summary>How loud QuickMail's sounds play, 0-100, within whatever Windows is set to.</summary>
    public int SoundVolume { get; set; } = 80;

    /// <summary>
    /// Check the sound scheme gallery, at most once a day, for updates to schemes added from it, and
    /// say when one is waiting (#971). Default on. Only asked when a gallery scheme is here.
    /// </summary>
    public bool CheckSoundSchemeUpdates { get; set; } = true;

    /// <summary>When QuickMail last checked the gallery for updates to sound schemes, in UTC; null if never.</summary>
    public DateTime? LastSoundSchemeUpdateCheck { get; set; }

    /// <summary>
    /// The newer gallery versions already announced (#971): gallery id to the SHA-256 of the file last
    /// said for it, so a waiting update is said once, not every day. Replaced as a whole, never changed in place.
    /// </summary>
    public Dictionary<string, string> AnnouncedSoundSchemeUpdates { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The sound scheme in use (#932): a built-in pack's id ("glass", "softbell", "wood") or a scheme of
    /// the person's own ("user-&lt;guid&gt;"). Replaces 0.8.67's SoundPack, which is read when this is absent.
    /// An id this build doesn't have plays as Glass and is kept, as written, until someone chooses another.
    /// </summary>
    public string SoundSchemeId { get; set; } = SoundCatalog.DefaultPack;

    /// <summary>
    /// Every scheme with something stored, by id: one <c>[sounds.&lt;id&gt;]</c> section each. A built-in
    /// scheme is here only if the person changed it; every scheme of their own is here. A section this
    /// build doesn't understand is kept so that saving doesn't erase it. Replaced as a whole on save,
    /// never changed in place: the sound worker reads it from another thread.
    /// </summary>
    public Dictionary<string, SoundScheme> SoundSchemes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A scheme as stored, or a built-in one as it ships. Null for an id that is neither.</summary>
    public SoundScheme? FindSoundScheme(string id) =>
        SoundSchemes.TryGetValue(id, out var scheme) ? scheme
        : SoundCatalog.IsBuiltInSchemeId(id) ? SoundCatalog.BuiltInScheme(id) : null;

    /// <summary>
    /// When closing the main window, hide QuickMail to the notification area (system tray) instead
    /// of exiting, so new-mail watchers keep running and notifications keep arriving. Default off
    /// (existing behaviour: closing the window exits the app).
    /// </summary>
    public bool CloseToTray { get; set; } = false;

    /// <summary>Whether the one-time "still running in the notification area" hint has been shown.
    /// Maintained automatically the first time the window hides to the tray.</summary>
    public bool TrayHintShown { get; set; } = false;

    /// <summary>
    /// When Windows starts QuickMail at sign-in (issue #770), start without opening the window over
    /// whatever the user is doing: in the notification area when <see cref="CloseToTray"/> is on,
    /// otherwise minimized on the taskbar. Default on. Whether QuickMail starts at sign-in at all
    /// is not stored here — the Windows Run key is the source of truth (LaunchAtSignInService).
    /// </summary>
    public bool StartMinimizedAtSignIn { get; set; } = true;

    /// <summary>Whether the user has completed the first-run keyboard tutorial.</summary>
    public bool TutorialCompleted { get; set; } = false;

    /// <summary>Whether the one-time desktop shortcut offer has been shown (installed copies only).
    /// The shortcut itself is not stored here — the .lnk file on the desktop is the source of truth.</summary>
    public bool DesktopShortcutPrompted { get; set; } = false;

    // ── Updates ───────────────────────────────────────────────────────────────────

    /// <summary>Download and install updates automatically (installed copies). When off, the
    /// Help menu still reports available updates but nothing is downloaded or installed.
    /// Read at the startup check, so a change takes effect the next time QuickMail starts.</summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>Show the "QuickMail Update Installed" dialog on the first launch after an
    /// update has been applied.</summary>
    public bool ShowUpdateInstalledAlerts { get; set; } = true;

    /// <summary>The app version recorded on the previous run. A mismatch on an installed copy
    /// means an update was applied since; used to trigger the update-installed dialog.</summary>
    public string LastRunVersion { get; set; } = string.Empty;

    /// <summary>The app version for which the "a native ARM build is available" notice was last
    /// announced, so an x64 copy running on an ARM64 device mentions it once per version rather
    /// than at every launch (issue #18). Empty until the notice has been announced. The Help
    /// menu entry stays available regardless, so the notice never needs repeating to be found.</summary>
    public string NativeArmNoticeVersion { get; set; } = string.Empty;

    // ── Windowing (Phase 6) ───────────────────────────────────────────────────────

    /// <summary>Tab and window management preferences.</summary>
    public WindowingPreferences Windowing { get; set; } = new();

    // ── Calendar ─────────────────────────────────────────────────────────────────

    /// <summary>Whether declined calendar events appear in the calendar list. Default off.</summary>
    public bool ShowDeclinedEvents { get; set; } = false;

    /// <summary>
    /// Which calendar the appointment editor preselects for a NEW appointment (issue #497), chosen
    /// from the folder tree's calendar context menu. Stored as the calendar tree node's tail
    /// encoding so one string round-trips through <c>MainViewModel.CalendarFilterFor</c>:
    /// <c>"local"</c>, <c>"{accountGuid}"</c>, or <c>"{accountGuid}|{escapedCalendarId}"</c>.
    /// Empty (the default) means no preference — the editor opens on the local calendar as before.
    /// </summary>
    public string DefaultCalendarSource { get; set; } = string.Empty;

    /// <summary>
    /// The order of the folder tree's top level (#1058), as written in config.ini: section keys and
    /// one <c>account</c> placeholder per account, filled in accounts.json order. Empty means the
    /// default order. Read through <see cref="Models.FolderTreeOrder.Normalize"/>, which makes it whole
    /// for however many accounts there are. Replaces <c>CalendarAtEndOfFolderList</c>, which is still
    /// read once to migrate (see <c>ConfigService.ParseFile</c>) and no longer written.
    /// </summary>
    public string FolderTreeOrder { get; set; } = string.Empty;

    /// <summary>
    /// Obsolete: the calendar is now a folder in the folder tree, not a toggle pane.
    /// Retained only so older config.ini files do not break on parse.
    /// </summary>
    public bool CalendarPaneOpen { get; set; } = false;

    // ── Custom hotkey overrides ──────────────────────────────────────────────────

    /// <summary>User-defined keyboard shortcut overrides, stored in hotkeys.json.</summary>
    public List<HotkeyBinding> CustomHotkeys { get; set; } = [];

    // ── Google OAuth client credentials ──────────────────────────────────────────

    /// <summary>
    /// Google OAuth client ID from the Google Cloud Console app registration.
    /// Set in the [google] section of config.ini. Never committed to source control.
    /// </summary>
    public string GoogleClientId { get; set; } = string.Empty;

    /// <summary>
    /// Google OAuth client secret from the Google Cloud Console app registration.
    /// Set in the [google] section of config.ini. Never committed to source control.
    /// </summary>
    public string GoogleClientSecret { get; set; } = string.Empty;

    // ── Feature flags ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Raw key/value pairs from the config.ini [features] section (e.g. "GraphBackend" = "true").
    /// Resolved through <see cref="QuickMail.Services.IFeatureGate"/>; absent keys fall back to built-in defaults.
    /// </summary>
    /// Case-insensitive so a flag written by the Settings dialog updates the key already in the file
    /// rather than adding a second one beside it ("googleauth" and "GoogleAuth" are the same flag,
    /// which is how IFeatureGate reads them).
    public Dictionary<string, string> Features { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ── Per-account overrides ─────────────────────────────────────────────────────

    public Dictionary<Guid, AccountOverrideConfig> Accounts { get; set; } = [];

    // ── Helpers ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the effective PreviewLines value for the given account,
    /// applying the per-account override when present.
    /// </summary>
    public int GetPreviewLines(Guid accountId)
    {
        if (Accounts.TryGetValue(accountId, out var ovr) && ovr.PreviewLines.HasValue)
            return ovr.PreviewLines.Value;
        return PreviewLines;
    }

    // ── ViewMode / Filter / Sort serialization helpers ────────────────────────────
    //
    // These are the single mapping between the presentation enums and the strings used by
    // config.ini, views.json, and folderviews.json. Route every conversion through them:
    // the copies that used to live in MainViewModel.ApplyViewAsync, MainViewModel.SetFilterAsync
    // and ViewManagerViewModel drifted, and the drift is what made saving a view while
    // "Flagged First" was active silently store "dateDesc".

    /// <summary>Converts a config-string ViewMode to the enum (case-insensitive).</summary>
    public static Models.ViewMode ParseViewMode(string? s) => (s?.ToLowerInvariant()) switch
    {
        "conversations" => Models.ViewMode.Conversations,
        "from"          => Models.ViewMode.From,
        "to"            => Models.ViewMode.To,
        _               => Models.ViewMode.Messages,
    };

    /// <summary>Converts a ViewMode enum to its config-string representation.</summary>
    public static string ToConfigString(Models.ViewMode mode) => mode switch
    {
        Models.ViewMode.Conversations => "conversations",
        Models.ViewMode.From          => "from",
        Models.ViewMode.To            => "to",
        _                             => "messages",
    };

    /// <summary>Converts a config-string filter to the enum (case-insensitive).</summary>
    public static MessageFilter ParseFilter(string? s) => (s?.ToLowerInvariant()) switch
    {
        "unread"      => MessageFilter.Unread,
        "read"        => MessageFilter.Read,
        "attachments" => MessageFilter.WithAttachments,
        "replied"     => MessageFilter.Replied,
        "forwarded"   => MessageFilter.Forwarded,
        "tome"        => MessageFilter.ToMe,
        "flagged"     => MessageFilter.Flagged,
        "watched"     => MessageFilter.Watched,
        _             => MessageFilter.All,
    };

    /// <summary>Converts a MessageFilter enum to its config-string representation.</summary>
    public static string ToConfigString(MessageFilter filter) => filter switch
    {
        MessageFilter.Unread          => "unread",
        MessageFilter.Read            => "read",
        MessageFilter.WithAttachments => "attachments",
        MessageFilter.Replied         => "replied",
        MessageFilter.Forwarded       => "forwarded",
        MessageFilter.ToMe            => "tome",
        MessageFilter.Flagged         => "flagged",
        MessageFilter.Watched         => "watched",
        _                             => "all",
    };

    /// <summary>Converts a config-string Sort to the enum (case-insensitive).</summary>
    public static MessageSort ParseSort(string? s) => (s?.ToLowerInvariant()) switch
    {
        "dateasc"      => MessageSort.DateAscending,
        "alphaasc"     => MessageSort.AlphaAscending,
        "alphadesc"    => MessageSort.AlphaDescending,
        "countdesc"    => MessageSort.CountDescending,
        "countasc"     => MessageSort.CountAscending,
        "flaggedfirst" => MessageSort.FlaggedFirst,
        _              => MessageSort.DateDescending,
    };

    /// <summary>Converts a MessageSort enum to its config-string representation.</summary>
    public static string ToConfigString(MessageSort sort) => sort switch
    {
        MessageSort.DateAscending   => "dateAsc",
        MessageSort.AlphaAscending  => "alphaAsc",
        MessageSort.AlphaDescending => "alphaDesc",
        MessageSort.CountDescending => "countDesc",
        MessageSort.CountAscending  => "countAsc",
        MessageSort.FlaggedFirst    => "flaggedFirst",
        _                           => "dateDesc",
    };
}

/// <summary>Per-account configuration overrides. Only set fields that differ from global defaults.</summary>
public class AccountOverrideConfig
{
    /// <summary>Override the global PreviewLines for this account. Null = use global setting.</summary>
    public int? PreviewLines { get; set; }

    /// <summary>
    /// Full name of the folder this account's messages were last moved to, so the picker opens
    /// there next time (issue #515). Empty until the first move.
    ///
    /// <para>Per account because a destination is: the backends move by folder <em>name</em> over
    /// the source account's connection, so one account's remembered folder is meaningless — and
    /// with a name collision, actively wrong — for another.</para>
    /// </summary>
    public string LastMoveFolder { get; set; } = string.Empty;

    /// <summary>
    /// The same for copies, kept apart from <see cref="LastMoveFolder"/>. Copying to a reference
    /// folder and filing to an archive are different habits, and letting one set the other's
    /// starting point would make both wrong half the time.
    /// </summary>
    public string LastCopyFolder { get; set; } = string.Empty;

    /// <summary>
    /// The folders this account's messages were most recently moved or copied to, newest first, at
    /// most <see cref="ConfigModel.RecentFolderLimit"/>. The Move to Folder and Copy to Folder
    /// submenus offer them. One list for both moves and copies, as Outlook and Thunderbird keep it:
    /// the submenu is a list of places the user files to, whichever way they got there.
    ///
    /// <para>Per account for the reason <see cref="LastMoveFolder"/> is; each entry carries when it
    /// was used so lists from several accounts can be merged into one order.</para>
    /// </summary>
    public List<RecentFolderUse> RecentFolders { get; set; } = [];
}

/// <summary>A folder messages were filed to, and when (UTC).</summary>
/// <param name="FullName">The folder's FullName (a Microsoft 365 folder id on Graph accounts).</param>
public sealed record RecentFolderUse(string FullName, DateTime UsedUtc);
