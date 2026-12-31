using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly IConfigService _configService;

    [ObservableProperty]
    private int _previewLines;

    /// <summary>Read messages as plain text instead of HTML (issue #34).</summary>
    [ObservableProperty]
    private bool _readAsPlainText;

    /// <summary>Show pictures sent inside a message (no server is contacted).</summary>
    [ObservableProperty]
    private bool _showEmbeddedPictures = true;

    /// <summary>Load pictures from the web in every message, not only on request (#508).</summary>
    [ObservableProperty]
    private bool _loadWebPictures;

    [ObservableProperty]
    private string _viewMode = "messages";

    /// <summary>Each folder remembers the presentation it was last given (issue #520).</summary>
    [ObservableProperty]
    private bool _rememberViewPerFolder = true;

    [ObservableProperty]
    private int _syncDays;

    [ObservableProperty]
    private int _initialSyncCount;

    [ObservableProperty]
    private int _mailSyncPollMinutes;

    /// <summary>Days of Inbox mail whose bodies sync downloads for offline reading; 0 = off (#637).</summary>
    [ObservableProperty]
    private int _offlineBodyDays;

    [ObservableProperty]
    private bool _offlineBodyAllFolders;

    [ObservableProperty]
    private bool _customAnnouncements;

    [ObservableProperty]
    private bool _announceHints;

    [ObservableProperty]
    private bool _announceStatus;

    [ObservableProperty]
    private bool _announceResults;

    [ObservableProperty]
    private bool _announceMessageActions;

    [ObservableProperty]
    private bool _announceSpellingWhileTyping;

    [ObservableProperty]
    private bool _announceSpellingWhileNavigating;

    [ObservableProperty]
    private bool _announceSpellingSuggestions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVerbosityJustSuggestions))]
    [NotifyPropertyChangedFor(nameof(IsVerbosityNumbersWithSuggestions))]
    private string _spellingSuggestionsVerbosity = "numbersWithSuggestions";

    public bool IsVerbosityJustSuggestions
    {
        get => SpellingSuggestionsVerbosity == "justSuggestions";
        set { if (value) SpellingSuggestionsVerbosity = "justSuggestions"; }
    }
    public bool IsVerbosityNumbersWithSuggestions
    {
        get => SpellingSuggestionsVerbosity == "numbersWithSuggestions";
        set { if (value) SpellingSuggestionsVerbosity = "numbersWithSuggestions"; }
    }

    [ObservableProperty]
    private bool _announceFormattingWhileNavigating;

    [ObservableProperty]
    private bool _announceFlagStatus;

    [ObservableProperty]
    private bool _contactListShowFieldLabels;

    [ObservableProperty]
    private bool _calendarListShowFieldLabels;

    [ObservableProperty]
    private bool _ruleListShowFieldLabels;

    [ObservableProperty]
    private bool _calendarReminders;

    [ObservableProperty]
    private int _calendarReminderMinutes = 10;

    [ObservableProperty]
    private bool _confirmEmptyTrash;

    // How many recent folders the Move and Copy to Folder submenus offer; 0 turns them off.
    [ObservableProperty]
    private int _recentFolderCount;

    [ObservableProperty]
    private bool _notifyOnNewMail;

    [ObservableProperty]
    private bool _notifyOnWatchedConversation;

    [ObservableProperty]
    private bool _closeToTray;

    // Desktop shortcut: the .lnk on the desktop is the source of truth, not config —
    // loaded from the filesystem and applied on save only when it differs from the file's
    // current state (re-checked at save time; the file can change outside this dialog).
    [ObservableProperty]
    private bool _desktopShortcut;

    // Start at Windows sign-in (#770): like the desktop shortcut, the source of truth is outside
    // config — the Windows Run key, which Task Manager and Settings > Apps > Startup can also
    // change. Loaded from the registry and applied on save only when it differs from what Windows
    // will do at that moment. A "disabled in Windows" entry reads as off and is left alone unless
    // the user checks the box, which is the one thing that turns it back on.
    [ObservableProperty]
    private bool _launchAtSignIn;

    [ObservableProperty]
    private bool _startMinimizedAtSignIn;

    private readonly ILaunchAtSignInService? _launchAtSignInService;

    /// <summary>False for portable copies and development builds — and when no service is wired —
    /// in which case the dialog explains instead of offering the check box.</summary>
    public bool IsLaunchAtSignInSupported => _launchAtSignInService?.IsSupported == true;

    public bool IsLaunchAtSignInUnsupported => !IsLaunchAtSignInSupported;

    /// <summary>Help text for the check box: says so when Windows' startup settings have QuickMail
    /// turned off, since that is why the box reads unchecked despite an entry in Task Manager.</summary>
    [ObservableProperty]
    private string _launchAtSignInHelp = "";

    // The box as loaded from Windows, so Save acts only on a change the user made.
    private bool _launchAtSignInAsLoaded;

    [ObservableProperty]
    private bool _autoUpdate;

    [ObservableProperty]
    private bool _showUpdateInstalledAlerts;

    /// <summary>
    /// Bound to the Advanced tab's Google sign-in checkbox, and stored as the GoogleAuth flag in the
    /// config.ini [features] section rather than as a setting of its own — it is the same switch as
    /// <c>--feature GoogleAuth</c>, and two spellings of one flag would disagree the moment a user
    /// set both. Read at startup by ConfigFeatureGate, hence the restart.
    /// </summary>
    [ObservableProperty]
    private bool _googleSignIn;

    /// <summary>
    /// Bound to the Advanced tab's POP3 checkbox, and stored as the Pop3Backend flag in the
    /// config.ini [features] section for the same reason as <see cref="GoogleSignIn"/> — it is the
    /// same switch as <c>--feature Pop3Backend</c>, and a setting of its own would be a second
    /// spelling of one flag. Read at startup by ConfigFeatureGate, hence the restart (#128).
    ///
    /// <para>Off by default. It gates only the OFFER of POP3 in Add Account: an account already
    /// using POP3 keeps working whatever this is set to, so turning it back off hides the option
    /// without stranding anyone's mail.</para>
    /// </summary>
    [ObservableProperty]
    private bool _offerPop3;

    // ── Diagnostics (debug-only, #175) ─────────────────────────────────────────────
    // Deliberately NOT [ObservableProperty] over a field: the value lives on the
    // session service, never in ConfigModel/config.ini — non-persistence is the
    // safety story. The row is collapsed entirely outside /debug.

    private readonly IScreenshotCaptureService? _screenshotCapture;

    public bool IsDebugDiagnosticsVisible => LogService.DebugMode && _screenshotCapture != null;

    /// <summary>
    /// Meta-announcement about the diagnostic mode. The View forwards it to
    /// AccessibilityHelper.Announce with force:true (like the custom-announcements
    /// toggle, it must be heard regardless of announcement preferences).
    /// </summary>
    public event System.Action<string>? DiagnosticsAnnouncementRequested;

    public bool ScreenshotCaptureEnabled
    {
        get => _screenshotCapture?.Enabled == true;
        set
        {
            if (_screenshotCapture is null || _screenshotCapture.Enabled == value) return;
            _screenshotCapture.Enabled = value;
            // Announce what actually happened, not what was requested — the
            // service refuses to enable if its folder cannot be created.
            var actual = _screenshotCapture.Enabled;
            OnPropertyChanged(nameof(ScreenshotCaptureEnabled));
            DiagnosticsAnnouncementRequested?.Invoke(
                actual != value
                    ? Strings.SettingsVm_ScreenshotCaptureFailed
                    : actual
                        ? Strings.SettingsVm_ScreenshotCaptureOn
                        : Strings.SettingsVm_ScreenshotCaptureOff);
        }
    }

    [RelayCommand]
    private void OpenScreenshotsFolder() => _screenshotCapture?.OpenFolder();

    /// <summary>Reads a [features] flag, treating anything unparseable or absent as the default.</summary>
    private static bool ReadFeature(ConfigModel cfg, FeatureFlag flag, bool fallback) =>
        cfg.Features.TryGetValue(flag.ToString(), out var raw) && bool.TryParse(raw, out var parsed)
            ? parsed
            : fallback;

    // ── Composing ──────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private bool _autoSaveDrafts;

    [ObservableProperty]
    private bool _confirmBeforeSend;

    /// <summary>Bound to a ComboBox of fixed choices; values are seconds.</summary>
    [ObservableProperty]
    private int _autoSaveIntervalSeconds;

    /// <summary>Bound to the Settings ComboBox by tag: "plain", "markdown", or "html".</summary>
    [ObservableProperty]
    private string _defaultComposeMode = "plain";

    /// <summary>Replies open in the original message's format (#1050). Bound to the Composing checkbox.</summary>
    [ObservableProperty]
    private bool _replyInOriginalFormat = true;

    /// <summary>Background spell checking in compose (#883). Bound to the Composing checkbox.</summary>
    [ObservableProperty]
    private bool _checkSpellingAsYouType = true;

    // ── Windowing ──────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadingPaneMode))]
    [NotifyPropertyChangedFor(nameof(IsTabMode))]
    [NotifyPropertyChangedFor(nameof(IsWindowMode))]
    private string _messageOpenMode = "readingPane";

    public bool IsReadingPaneMode
    {
        get => MessageOpenMode == "readingPane";
        set { if (value) MessageOpenMode = "readingPane"; }
    }
    public bool IsTabMode
    {
        get => MessageOpenMode == "tab";
        set { if (value) MessageOpenMode = "tab"; }
    }
    public bool IsWindowMode
    {
        get => MessageOpenMode == "window";
        set { if (value) MessageOpenMode = "window"; }
    }

    // ── Appearance ─────────────────────────────────────────────────────────────────

    /// <summary>Sentinel shown in the font ComboBox for "use the theme's font". Compared only within one
    /// Settings session and never saved (an empty font family is), so reading it in the UI language,
    /// which is fixed before Settings can open, is safe.</summary>
    public static string ThemeDefaultFontLabel => Strings.SettingsVm_ThemeDefaultFont;

    /// <summary>One row of the theme ComboBox — id + display name only, no UI types.</summary>
    public sealed record ThemeOption(string Id, string Name)
    {
        // A screen reader reads a data-bound Selector item's UIA Name from ToString()
        // (DisplayMemberPath="Name" only sets the visual). A record's default ToString
        // is "ThemeOption { Id = ..., Name = ... }", so without this the theme ComboBox
        // announced that punctuation-laden string. See CLAUDE.md.
        public override string ToString() => Name;
    }

    /// <summary>Selectable themes in display order. Empty when no theme service is wired (tests).</summary>
    public ObservableCollection<ThemeOption> ThemeOptions { get; } = [];

    /// <summary>Font choices: the theme-default sentinel followed by installed families.</summary>
    public ObservableCollection<string> FontOptions { get; } = [];

    /// <summary>True while Windows High Contrast supplies the colors; shows the notice in the tab.</summary>
    public bool IsHighContrastActive { get; }

    [ObservableProperty]
    private string _appearanceThemeId = "system";

    /// <summary>Bound to the text-size ComboBox by tag; values are percent (100–200).</summary>
    [ObservableProperty]
    private int _appearanceTextScalePercent = 100;

    /// <summary>The selected font option; <see cref="ThemeDefaultFontLabel"/> means no override.</summary>
    [ObservableProperty]
    private string _appearanceFontOption = ThemeDefaultFontLabel;

    [ObservableProperty]
    private bool _appearanceUnderlineLinks;

    [ObservableProperty]
    private bool _appearanceThickFocus;

    [ObservableProperty]
    private bool _appearanceForceMessageTheme;

    /// <summary>
    /// Message-list density, "comfortable" or "compact" (#421). Padding only —
    /// both modes present the identical accessibility surface, by design.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListDensityComfortable))]
    [NotifyPropertyChangedFor(nameof(IsListDensityCompact))]
    private string _appearanceListDensity = "comfortable";

    public bool IsListDensityComfortable
    {
        get => AppearanceListDensity == "comfortable";
        set { if (value) AppearanceListDensity = "comfortable"; }
    }
    public bool IsListDensityCompact
    {
        get => AppearanceListDensity == "compact";
        set { if (value) AppearanceListDensity = "compact"; }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLogFormatActionFirst))]
    [NotifyPropertyChangedFor(nameof(IsLogFormatTimeFirst))]
    private string _logFormat = "actionFirst";

    [ObservableProperty]
    private bool _enableLogging;

    /// <summary>
    /// Records connection diagnostics and adds Connection Diagnostics to the Help menu.
    /// Off by default; applied immediately on save, so a problem already in progress can be
    /// captured without restarting.
    /// </summary>
    [ObservableProperty]
    private bool _connectionDiagnostics;

    /// <summary>
    /// Sends the space bar to screen readers as a typed character in every text field, so
    /// typed-word echo works (issue #300). Off by default; applied immediately on save.
    /// </summary>
    [ObservableProperty]
    private bool _nvdaTypingFix;

    /// <summary>Offers Export Settings and Import Settings on the File menu (#507). Off by default.</summary>
    [ObservableProperty]
    private bool _allowSettingsTransfer;

    public bool IsLogFormatActionFirst
    {
        get => LogFormat == "actionFirst";
        set { if (value) LogFormat = "actionFirst"; }
    }

    public bool IsLogFormatTimeFirst
    {
        get => LogFormat == "timeFirst";
        set { if (value) LogFormat = "timeFirst"; }
    }

    // ── Startup (#516) ────────────────────────────────────────────────────────────

    /// <summary>
    /// Set by the View to show the folder picker and return the chosen folder, or null if the user
    /// cancelled. Same shape as <c>MainViewModel.SaveFolderPathRequested</c>: picking needs a window,
    /// which is the View's job, so the VM asks rather than opens.
    ///
    /// <para>Returns the picked <see cref="MailFolderModel"/> — a Models type, so no UI type crosses
    /// the boundary — and the VM converts it to storage form. The View must not do that conversion:
    /// it is the same rule <see cref="MainViewModel.SetStartupFolder"/> applies, and a second copy
    /// in code-behind is a data transformation the MVVM rules put in the VM precisely so the two
    /// cannot drift.</para>
    /// </summary>
    public Func<MailFolderModel?>? PickStartupFolderRequested { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartupFolderDisplay))]
    private string _startupFolder = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartupFolderDisplay))]
    private string _startupFolderAccount = string.Empty;

    /// <summary>Read-only text of the current choice. "All Mail" stands for "nothing configured",
    /// which is what an empty <see cref="StartupFolder"/> means and what the app does anyway.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartupFolderDisplay))]
    private string _startupFolderLabel = string.Empty;

    public string StartupFolderDisplay =>
        string.IsNullOrWhiteSpace(StartupFolder) ? Strings.MainVm_AllMail
        : StartupFolderMigration.ShownLabel(StartupFolder, StartupFolderAccount, StartupFolderLabel,
                                            FoldersOf?.Invoke(StartupFolderAccount));

    /// <summary>
    /// An account's folders as the folder tree has them, by the account id config.ini stores, or
    /// null when they aren't loaded (<see cref="MainViewModel.FoldersOf(string?)"/>). The startup
    /// folder is shown by the name the tree gives it, so a special folder reads in the UI language;
    /// without it, it keeps its stored name, but for the Inbox.
    /// </summary>
    public Func<string?, IReadOnlyList<MailFolderModel>?>? FoldersOf
    {
        get => _foldersOf;
        set { _foldersOf = value; OnPropertyChanged(nameof(StartupFolderDisplay)); }
    }
    private Func<string?, IReadOnlyList<MailFolderModel>?>? _foldersOf;

    [RelayCommand]
    private void ChooseStartupFolder()
    {
        if (PickStartupFolderRequested?.Invoke() is not { } folder) return;   // cancelled

        // Same rule as MainViewModel.SetStartupFolder, and the same allow-list: a virtual aggregate
        // is stored without its NUL sentinel prefix (an INI cannot carry one) and with no account,
        // since it spans them all. A real folder keeps its name and carries its owning account,
        // because folder names collide across accounts and the pair is what resolves at startup.
        var isVirtual = MainViewModel.AllVirtualFolders.Any(v =>
            string.Equals(v.FullName, folder.FullName, StringComparison.Ordinal));

        StartupFolder        = isVirtual ? folder.FullName[1..] : folder.FullName;
        StartupFolderAccount = isVirtual ? string.Empty : folder.AccountId.ToString();
        // A virtual folder is worded when shown (StartupFolderMigration.ShownLabel), as migration stores it.
        StartupFolderLabel   = isVirtual ? string.Empty : folder.DisplayName;
    }

    [RelayCommand]
    private void ClearStartupFolder()
    {
        StartupFolder        = string.Empty;
        StartupFolderAccount = string.Empty;
        StartupFolderLabel   = string.Empty;
    }

    // ── Language (#1313) ──────────────────────────────────────────────────────

    /// <summary>"Same as Windows", then each available language by its own name.</summary>
    public IReadOnlyList<LanguageOption> LanguageOptions { get; } = BuildLanguageOptions(UiLanguage.Available, System.Globalization.CultureInfo.CurrentUICulture);

    /// <summary>
    /// The Language group shows only once there is a language to choose besides English. Until a
    /// translation is reviewed, a box offering only "Same as Windows" and "English" would be a
    /// choice with nothing behind it.
    /// </summary>
    public bool ShowLanguageSetting => ShowsLanguageSetting(LanguageOptions);

    internal static bool ShowsLanguageSetting(IReadOnlyList<LanguageOption> options) => options.Count > 2;

    /// <summary>The chosen language tag, or <see cref="UiLanguage.FollowWindows"/>.</summary>
    [ObservableProperty]
    private string _selectedLanguage = UiLanguage.FollowWindows;

    internal static IReadOnlyList<LanguageOption> BuildLanguageOptions(IReadOnlyList<string> available, System.Globalization.CultureInfo ui) =>
        [new LanguageOption(UiLanguage.FollowWindows, Resources.Strings.Settings_LanguageFollowWindows),
         .. available.Select(tag => new LanguageOption(tag, UiLanguage.ListedName(tag, ui)))];

    // ── Saving messages (#728) ────────────────────────────────────────────────

    /// <summary>The formats Save (Ctrl+S) can write, for the Save format combo box.</summary>
    public IReadOnlyList<MessageSaveFormatOption> SaveFormatOptions { get; } =
        MessageSaveFormats.All
            .Select(f => new MessageSaveFormatOption(f, $"{MessageSaveFormats.DisplayName(f)} ({MessageSaveFormats.Extension(f)})"))
            .ToList();

    [ObservableProperty]
    private MessageSaveFormat _saveMessageFormat = MessageSaveFormat.Eml;

    /// <summary>The folder Save writes into. Empty means Documents.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveMessageFolderDisplay))]
    private string _saveMessageFolder = string.Empty;

    public string SaveMessageFolderDisplay =>
        string.IsNullOrWhiteSpace(SaveMessageFolder) ? Strings.SettingsVm_SaveFolderDocuments : SaveMessageFolder;

    /// <summary>
    /// Asks the View for a folder (the Windows folder dialog), starting at the given one. Returns the
    /// chosen path, or null when cancelled.
    /// </summary>
    public Func<string?, string?>? PickSaveFolderRequested { get; set; }

    [RelayCommand]
    private void ChooseSaveFolder()
    {
        var start = string.IsNullOrWhiteSpace(SaveMessageFolder) ? null : SaveMessageFolder;
        if (PickSaveFolderRequested?.Invoke(start) is { Length: > 0 } folder)
            SaveMessageFolder = folder;
    }

    [RelayCommand]
    private void UseDocumentsFolder() => SaveMessageFolder = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartupSyncScopeStartupFolder))]
    [NotifyPropertyChangedFor(nameof(IsStartupSyncScopeInboxes))]
    [NotifyPropertyChangedFor(nameof(IsStartupSyncScopeAll))]
    private string _startupSyncScope = ConfigModel.StartupSyncScopeStartupFolder;

    public bool IsStartupSyncScopeStartupFolder
    {
        get => StartupSyncScope == ConfigModel.StartupSyncScopeStartupFolder;
        set { if (value) StartupSyncScope = ConfigModel.StartupSyncScopeStartupFolder; }
    }

    public bool IsStartupSyncScopeInboxes
    {
        get => StartupSyncScope == ConfigModel.StartupSyncScopeInboxes;
        set { if (value) StartupSyncScope = ConfigModel.StartupSyncScopeInboxes; }
    }

    public bool IsStartupSyncScopeAll
    {
        get => StartupSyncScope == ConfigModel.StartupSyncScopeAll;
        set { if (value) StartupSyncScope = ConfigModel.StartupSyncScopeAll; }
    }

    public ObservableCollection<HotkeyRowViewModel> HotkeyRows { get; } = [];

    [ObservableProperty]
    private HotkeyRowViewModel? _selectedHotkey;

    public SettingsViewModel(
        IConfigService configService,
        ICommandRegistry registry,
        IThemeService? themeService = null,
        System.Collections.Generic.IEnumerable<string>? fontFamilies = null,
        IScreenshotCaptureService? screenshotCapture = null,
        ILaunchAtSignInService? launchAtSignIn = null,
        ISoundService? sounds = null)
    {
        _configService = configService;
        _screenshotCapture = screenshotCapture;
        _launchAtSignInService = launchAtSignIn;
        var cfg = configService.Load();
        LoadSoundSettings(cfg, sounds);

        // Appearance: themes from the service; installed fonts from the View
        // (font enumeration is a presentation concern the caller supplies).
        if (themeService != null)
        {
            foreach (var t in themeService.GetAvailableThemes())
                ThemeOptions.Add(new ThemeOption(t.Id, t.Name));
            IsHighContrastActive = themeService.IsHighContrastActive;
        }
        FontOptions.Add(ThemeDefaultFontLabel);
        if (fontFamilies != null)
            foreach (var f in fontFamilies)
                FontOptions.Add(f);

        AppearanceThemeId = cfg.AppearanceThemeId;
        AppearanceTextScalePercent = (int)System.Math.Round(cfg.AppearanceTextScale * 100);
        if (AppearanceTextScalePercent is not (100 or 110 or 125 or 150 or 175 or 200))
            AppearanceTextScalePercent = 100;
        AppearanceFontOption = string.IsNullOrWhiteSpace(cfg.AppearanceFontFamily)
            ? ThemeDefaultFontLabel
            : cfg.AppearanceFontFamily;
        if (AppearanceFontOption != ThemeDefaultFontLabel && !FontOptions.Contains(AppearanceFontOption))
            FontOptions.Add(AppearanceFontOption); // keep an uninstalled configured font selectable
        AppearanceUnderlineLinks    = cfg.AppearanceUnderlineLinks;
        AppearanceThickFocus        = cfg.AppearanceThickFocus;
        AppearanceListDensity       = cfg.AppearanceListDensity == "compact" ? "compact" : "comfortable";
        AppearanceForceMessageTheme = cfg.AppearanceForceMessageTheme;

        PreviewLines = cfg.PreviewLines;
        ReadAsPlainText = cfg.ReadAsPlainText;
        ShowEmbeddedPictures = cfg.ShowEmbeddedPictures;
        LoadWebPictures = cfg.LoadWebPictures;
        ViewMode = cfg.ViewMode;
        RememberViewPerFolder = cfg.RememberViewPerFolder;
        SyncDays = cfg.SyncDays;
        InitialSyncCount = cfg.InitialSyncCount;
        MailSyncPollMinutes = cfg.MailSyncPollMinutes;
        OfflineBodyDays = cfg.OfflineBodyDays;
        OfflineBodyAllFolders = cfg.OfflineBodyAllFolders;
        CustomAnnouncements = cfg.CustomAnnouncements;
        AnnounceHints       = cfg.AnnounceHints;
        AnnounceStatus      = cfg.AnnounceStatus;
        AnnounceResults     = cfg.AnnounceResults;
        AnnounceMessageActions = cfg.AnnounceMessageActions;
        AnnounceSpellingWhileTyping      = cfg.AnnounceSpellingWhileTyping;
        AnnounceSpellingWhileNavigating  = cfg.AnnounceSpellingWhileNavigating;
        AnnounceSpellingSuggestions      = cfg.AnnounceSpellingSuggestions;
        SpellingSuggestionsVerbosity     = cfg.SpellingSuggestionsVerbosity;
        AnnounceFormattingWhileNavigating = cfg.AnnounceFormattingWhileNavigating;
        AnnounceFlagStatus               = cfg.AnnounceFlagStatus;
        ContactListShowFieldLabels       = cfg.ContactListShowFieldLabels;
        CalendarListShowFieldLabels      = cfg.CalendarListShowFieldLabels;
        RuleListShowFieldLabels          = cfg.RuleListShowFieldLabels;
        CalendarReminders                = cfg.CalendarReminders;
        CalendarReminderMinutes          = cfg.CalendarReminderMinutes;
        ConfirmEmptyTrash                = cfg.ConfirmEmptyTrash;
        RecentFolderCount                = cfg.RecentFolderCount;
        SelectedLanguage                 = UiLanguage.Normalize(cfg.UILanguage, UiLanguage.Available);
        SaveMessageFormat                = MessageSaveFormats.FromConfigValue(cfg.SaveMessageFormat);
        SaveMessageFolder                = cfg.SaveMessageFolder;
        NotifyOnNewMail                  = cfg.NotifyOnNewMail;
        NotifyOnWatchedConversation      = cfg.NotifyOnWatchedConversation;
        CloseToTray                      = cfg.CloseToTray;
        DesktopShortcut                  = Helpers.DesktopShortcut.Exists();
        StartMinimizedAtSignIn           = cfg.StartMinimizedAtSignIn;
        RefreshLaunchAtSignIn();
        AutoUpdate                       = cfg.AutoUpdate;
        ShowUpdateInstalledAlerts        = cfg.ShowUpdateInstalledAlerts;
        GoogleSignIn                     = ReadFeature(cfg, FeatureFlag.GoogleAuth, false);
        OfferPop3                        = ReadFeature(cfg, FeatureFlag.Pop3Backend, false);
        AutoSaveDrafts                   = cfg.AutoSaveDrafts;
        ConfirmBeforeSend                = cfg.ConfirmBeforeSend;
        RememberRecipients               = cfg.RememberRecipients;
        SuggestAddresses                 = cfg.SuggestAddresses;
        SuggestFromAddressBook           = cfg.SuggestFromAddressBook;
        SuggestPeopleEmailed             = cfg.SuggestPeopleEmailed;
        AutoSaveIntervalSeconds          = cfg.AutoSaveIntervalSeconds;
        CheckSpellingAsYouType           = cfg.CheckSpellingAsYouType;
        ReplyInOriginalFormat            = cfg.ReplyInOriginalFormat;
        DefaultComposeMode = cfg.DefaultComposeMode switch
        {
            Models.ComposeMode.Markdown => "markdown",
            Models.ComposeMode.Html     => "html",
            _                           => "plain",
        };
        LogFormat                        = cfg.LogFormat;
        StartupFolder                    = cfg.StartupFolder;
        StartupFolderAccount             = cfg.StartupFolderAccount;
        StartupFolderLabel               = cfg.StartupFolderLabel;
        StartupSyncScope                 = ConfigModel.ParseStartupSyncScope(cfg.StartupSyncScope);
        EnableLogging                    = cfg.EnableLogging;
        ConnectionDiagnostics            = cfg.ConnectionDiagnostics;
        NvdaTypingFix                    = cfg.NvdaTypingFix;
        AllowSettingsTransfer            = cfg.AllowSettingsTransfer;
        MessageOpenMode = cfg.Windowing.MessageOpenMode switch
        {
            Models.MessageOpenMode.Tab    => "tab",
            Models.MessageOpenMode.Window => "window",
            _                             => "readingPane",
        };

        foreach (var cmd in registry.GetAll())
        {
            var row = new HotkeyRowViewModel(cmd);
            var customBinding = cfg.CustomHotkeys.FirstOrDefault(h => string.Equals(h.CommandId, cmd.Id, StringComparison.OrdinalIgnoreCase));
            if (customBinding?.IsNoKey == true)
            {
                row.SetNoKey();
            }
            else if (customBinding != null &&
                GestureHelper.TryParse(customBinding.Gesture, out var key, out var mods))
            {
                row.SetCustomBinding(key, mods);
            }
            HotkeyRows.Add(row);
        }
    }

    [RelayCommand]
    private void Save()
    {
        var cfg = _configService.Load();

        cfg.AppearanceThemeId = AppearanceThemeId;
        cfg.AppearanceTextScale = AppearanceTextScalePercent / 100.0;
        cfg.AppearanceFontFamily = AppearanceFontOption == ThemeDefaultFontLabel
            ? string.Empty
            : AppearanceFontOption;
        cfg.AppearanceUnderlineLinks    = AppearanceUnderlineLinks;
        cfg.AppearanceThickFocus        = AppearanceThickFocus;
        cfg.AppearanceListDensity       = AppearanceListDensity;
        cfg.AppearanceForceMessageTheme = AppearanceForceMessageTheme;

        cfg.PreviewLines = PreviewLines;
        cfg.ReadAsPlainText = ReadAsPlainText;
        cfg.ShowEmbeddedPictures = ShowEmbeddedPictures;
        cfg.LoadWebPictures = LoadWebPictures;
        cfg.ViewMode = ViewMode;
        cfg.RememberViewPerFolder = RememberViewPerFolder;
        cfg.SyncDays = SyncDays;
        cfg.InitialSyncCount = InitialSyncCount;
        cfg.MailSyncPollMinutes = MailSyncPollMinutes;
        cfg.OfflineBodyDays = OfflineBodyDays;
        cfg.OfflineBodyAllFolders = OfflineBodyAllFolders;
        cfg.CustomAnnouncements = CustomAnnouncements;
        cfg.AnnounceHints       = AnnounceHints;
        cfg.AnnounceStatus      = AnnounceStatus;
        cfg.AnnounceResults     = AnnounceResults;
        cfg.AnnounceMessageActions = AnnounceMessageActions;
        cfg.AnnounceSpellingWhileTyping      = AnnounceSpellingWhileTyping;
        cfg.AnnounceSpellingWhileNavigating  = AnnounceSpellingWhileNavigating;
        cfg.AnnounceSpellingSuggestions      = AnnounceSpellingSuggestions;
        cfg.SpellingSuggestionsVerbosity     = SpellingSuggestionsVerbosity;
        cfg.AnnounceFormattingWhileNavigating = AnnounceFormattingWhileNavigating;
        cfg.AnnounceFlagStatus               = AnnounceFlagStatus;
        cfg.ContactListShowFieldLabels       = ContactListShowFieldLabels;
        cfg.CalendarListShowFieldLabels      = CalendarListShowFieldLabels;
        cfg.RuleListShowFieldLabels          = RuleListShowFieldLabels;
        cfg.CalendarReminders                = CalendarReminders;
        cfg.CalendarReminderMinutes          = Math.Clamp(CalendarReminderMinutes, 1, 1440);
        cfg.ConfirmEmptyTrash                = ConfirmEmptyTrash;
        cfg.RecentFolderCount                = Math.Clamp(RecentFolderCount, 0, ConfigModel.RecentFolderLimit);
        cfg.UILanguage                       = UiLanguage.Normalize(SelectedLanguage, UiLanguage.Available);
        cfg.SaveMessageFormat                = MessageSaveFormats.ToConfigValue(SaveMessageFormat);
        cfg.SaveMessageFolder                = SaveMessageFolder.Trim();
        cfg.NotifyOnNewMail                  = NotifyOnNewMail;
        cfg.NotifyOnWatchedConversation      = NotifyOnWatchedConversation;
        cfg.CloseToTray                      = CloseToTray;
        cfg.StartMinimizedAtSignIn           = StartMinimizedAtSignIn;
        ApplyLaunchAtSignIn();
        cfg.AutoUpdate                       = AutoUpdate;
        cfg.ShowUpdateInstalledAlerts        = ShowUpdateInstalledAlerts;
        // Written both ways round, never removed when false: an explicit "false" in the file is how
        // a user who turns this back off stays off if the built-in default ever changes again.
        cfg.Features[FeatureFlag.GoogleAuth.ToString()] = GoogleSignIn ? "true" : "false";
        cfg.Features[FeatureFlag.Pop3Backend.ToString()] = OfferPop3 ? "true" : "false";
        if (DesktopShortcut != Helpers.DesktopShortcut.Exists())
        {
            try
            {
                if (DesktopShortcut)
                {
                    // Create() can decline silently; reflect reality in the checkbox so the
                    // user sees the setting did not take rather than a phantom success.
                    if (!Helpers.DesktopShortcut.Create())
                        DesktopShortcut = false;
                }
                else
                {
                    Helpers.DesktopShortcut.Delete();
                }
            }
            catch (Exception ex)
            {
                LogService.Debug($"Desktop shortcut: {ex.Message}");
                DesktopShortcut = Helpers.DesktopShortcut.Exists();
            }
        }
        cfg.AutoSaveDrafts                   = AutoSaveDrafts;
        cfg.ConfirmBeforeSend                = ConfirmBeforeSend;
        cfg.RememberRecipients               = RememberRecipients;
        cfg.SuggestAddresses                 = SuggestAddresses;
        cfg.SuggestFromAddressBook           = SuggestFromAddressBook;
        cfg.SuggestPeopleEmailed             = SuggestPeopleEmailed;
        cfg.AutoSaveIntervalSeconds          = AutoSaveIntervalSeconds;
        cfg.CheckSpellingAsYouType           = CheckSpellingAsYouType;
        cfg.ReplyInOriginalFormat            = ReplyInOriginalFormat;
        SaveSoundSettings(cfg);
        cfg.DefaultComposeMode = DefaultComposeMode switch
        {
            "markdown" => Models.ComposeMode.Markdown,
            "html"     => Models.ComposeMode.Html,
            _          => Models.ComposeMode.PlainText,
        };
        cfg.LogFormat                        = LogFormat;
        cfg.StartupFolder                    = StartupFolder;
        cfg.StartupFolderAccount             = StartupFolderAccount;
        cfg.StartupFolderLabel               = StartupFolderLabel;
        cfg.StartupSyncScope                 = StartupSyncScope;
        cfg.EnableLogging                    = EnableLogging;
        cfg.ConnectionDiagnostics            = ConnectionDiagnostics;
        cfg.NvdaTypingFix                    = NvdaTypingFix;
        cfg.AllowSettingsTransfer            = AllowSettingsTransfer;
        cfg.Windowing.MessageOpenMode = MessageOpenMode switch
        {
            "tab"    => Models.MessageOpenMode.Tab,
            "window" => Models.MessageOpenMode.Window,
            _        => Models.MessageOpenMode.ReadingPane,
        };

        cfg.CustomHotkeys = HotkeyRows
            .Where(r => r.HasCustomBinding)
            .Select(r => r.ToBinding())
            .ToList();

        _configService.Save(cfg);
        TidySchemeFoldersAfterSave(cfg);   // only once the schemes without them are saved (#948, #955)
    }

    [RelayCommand]
    private static void ClearHotkey(HotkeyRowViewModel? row)
    {
        row?.ClearCustomBinding();
    }

    /// <summary>
    /// The commands that already answer to <paramref name="key"/>+<paramref name="modifiers"/>, by a key
    /// the user chose or by their default (#1044), other than <paramref name="forRow"/> itself.
    /// Commands that deliberately share a default key and are told apart by focus (Delete for
    /// mail.delete and folder.delete, Alt+Up/Down for the unread jumps and the account moves) do not
    /// conflict with each other: when the key is <paramref name="forRow"/>'s own default too, a command
    /// whose default it also is stays out of the list.
    /// </summary>
    internal IReadOnlyList<HotkeyRowViewModel> FindConflicts(Key key, ModifierKeys modifiers, HotkeyRowViewModel? forRow = null)
    {
        if (key == Key.None) return [];
        var sharedDefault = forRow?.SharesDefaultByDesign(key, modifiers) == true;
        return HotkeyRows
            .Where(r => r != forRow
                     && r.MatchesBinding(key, modifiers)
                     && !(sharedDefault && r.SharesDefaultByDesign(key, modifiers)))
            .ToList();
    }

    /// <summary>
    /// The commands that hold <paramref name="row"/>'s default key now, which Restore Default would
    /// otherwise silently share it with (#1044). Empty when the default is free or the row has none.
    /// </summary>
    internal IReadOnlyList<HotkeyRowViewModel> FindRestoreConflicts(HotkeyRowViewModel row) =>
        row.HasAnyDefault ? FindConflicts(row.DefaultKey, row.DefaultModifiers, row) : [];

    /// <summary>
    /// Restore Default: gives <paramref name="row"/> back its default key, taking it from any command
    /// that holds it now, exactly as assigning it would. Returns what happened to those commands.
    /// </summary>
    internal IReadOnlyList<string> RestoreDefault(HotkeyRowViewModel row)
    {
        var changes = row.HasAnyDefault ? TakeKey(row.DefaultKey, row.DefaultModifiers, row) : [];
        row.ClearCustomBinding();
        return changes;
    }

    /// <summary>"A", "A and B", "A, B and C": how the conflict warning names the commands.</summary>
    internal static string JoinTitles(IReadOnlyList<string> titles) => titles.Count switch
    {
        0 => string.Empty,
        1 => titles[0],
        _ => StringsHelper.Format(Strings.SettingsVm_TitlesAnd, string.Join(", ", titles.Take(titles.Count - 1)), titles[^1]),
    };

    /// <summary>The first of <see cref="FindConflicts"/>, or null when the key is free.</summary>
    internal HotkeyRowViewModel? FindConflict(Key key, ModifierKeys modifiers, HotkeyRowViewModel? forRow = null)
    {
        var conflicts = FindConflicts(key, modifiers, forRow);
        return conflicts.Count > 0 ? conflicts[0] : null;
    }

    /// <summary>
    /// Gives <paramref name="row"/> the key, taking it from every command it conflicts with. A command
    /// that loses a key it was given goes back to its default when that is free; one that loses its
    /// default, or whose default is in use, is left with no key, saved as an explicit "no key"
    /// override (#1044). Clearing back to the default would hand it the very key it just lost.
    /// </summary>
    /// <returns>What happened to the commands that lost the key, for the announcement:
    /// "Address Book now has no shortcut", "Reply is back on Ctrl+R".</returns>
    internal IReadOnlyList<string> AssignShortcut(HotkeyRowViewModel row, Key key, ModifierKeys modifiers)
    {
        var changes = TakeKey(key, modifiers, row);
        row.SetCustomBinding(key, modifiers);
        return changes;
    }

    private List<string> TakeKey(Key key, ModifierKeys modifiers, HotkeyRowViewModel row)
    {
        var changes = new List<string>();
        foreach (var other in FindConflicts(key, modifiers, row))
        {
            LogService.Debug($"[Settings] Reassigning {GestureHelper.Format(key, modifiers)} from '{other.CommandId}'");
            if (!other.HasAnyDefault)
            {
                // Nothing to fall back to: clearing the override already leaves it with no key.
                other.ClearCustomBinding();
            }
            else
            {
                var d = (Key: other.DefaultKey, Mods: other.DefaultModifiers);
                var defaultIsFree = !other.HasDefault(key, modifiers)
                    && !HotkeyRows.Any(r => r != other && r != row
                                         && r.MatchesBinding(d.Key, d.Mods)
                                         // a focus-shared partner is not a conflict
                                         && !(r.SharesDefaultByDesign(d.Key, d.Mods) && other.SharesDefaultByDesign(d.Key, d.Mods)));
                if (other.HasCustomBinding && !other.IsNoKey && defaultIsFree)
                    other.ClearCustomBinding();
                else
                    other.SetNoKey();
            }
            changes.Add(string.IsNullOrEmpty(other.ActiveGesture)
                ? StringsHelper.Format(Strings.SettingsVm_ShortcutTakenAway, other.Title)
                : StringsHelper.Format(Strings.SettingsVm_ShortcutBackToDefault, other.Title, other.ActiveGesture));
        }
        return changes;
    }

    // ── HotkeyRowViewModel ─────────────────────────────────────────────────────────

    public partial class HotkeyRowViewModel : ObservableObject
    {
        private readonly CommandDefinition _command;
        private Key _customKey = Key.None;
        private ModifierKeys _customModifiers = ModifierKeys.None;

        public string CommandId => _command.Id;
        public string Category  => _command.Category;
        public string Title     => _command.Title;

        public string DefaultGesture => _command.DefaultGestureText;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ActiveGesture))]
        [NotifyPropertyChangedFor(nameof(AccessibleName))]
        private string _customGesture = string.Empty;

        /// <summary>The binding currently in effect — custom if set, nothing if the key was taken away, otherwise the default.</summary>
        public string ActiveGesture => IsNoKey ? string.Empty : HasCustomBinding ? CustomGesture : DefaultGesture;

        /// <summary>Screen-reader label: "Title, Category, shortcut" (or "no shortcut").</summary>
        public string AccessibleName
        {
            get
            {
                var gesture = string.IsNullOrEmpty(ActiveGesture) ? Strings.SettingsVm_NoShortcut : ActiveGesture;
                return $"{Title}, {Category}, {gesture}";
            }
        }

        /// <summary>
        /// True when the user has overridden the default: with a key of their own, or by taking the
        /// key away (<see cref="IsNoKey"/>). Either way it is saved, and Restore Default undoes it.
        /// </summary>
        public bool HasCustomBinding => _customKey != Key.None || _noKey;

        /// <summary>True when the command has an explicit "no key" override: not even its default works (#1044).</summary>
        public bool IsNoKey => _noKey;
        private bool _noKey;

        internal Key DefaultKey => _command.DefaultKey;
        internal ModifierKeys DefaultModifiers => _command.DefaultModifiers;
        internal bool HasAnyDefault => _command.DefaultKey != Key.None;

        public HotkeyRowViewModel(CommandDefinition command)
        {
            _command = command;
        }

        public void SetCustomBinding(Key key, ModifierKeys modifiers)
        {
            _customKey      = key;
            _customModifiers = modifiers;
            _noKey          = false;
            UpdateCustomGesture();
            RaiseBindingChanged();
        }

        /// <summary>Takes every key away from the command, its default included (#1044).</summary>
        public void SetNoKey()
        {
            _customKey      = Key.None;
            _customModifiers = ModifierKeys.None;
            _noKey          = true;
            CustomGesture   = string.Empty;
            RaiseBindingChanged();
        }

        public void ClearCustomBinding()
        {
            _customKey      = Key.None;
            _customModifiers = ModifierKeys.None;
            _noKey          = false;
            CustomGesture   = string.Empty;
            RaiseBindingChanged();
        }

        private void RaiseBindingChanged()
        {
            OnPropertyChanged(nameof(HasCustomBinding));
            OnPropertyChanged(nameof(IsNoKey));
            OnPropertyChanged(nameof(ActiveGesture));
            OnPropertyChanged(nameof(AccessibleName));
        }

        public HotkeyBinding ToBinding() => new()
        {
            CommandId = CommandId,
            Gesture   = _noKey ? HotkeyBinding.NoKeyGesture : GestureHelper.Format(_customKey, _customModifiers),
        };

        private void UpdateCustomGesture()
        {
            // Shown in the list and spoken; ToBinding writes the stored, English form.
            CustomGesture = GestureHelper.FormatForDisplay(_customKey, _customModifiers);
        }

        /// <summary>True when this key is what runs the command now: the user's key, or the default when there is no override.</summary>
        internal bool MatchesBinding(Key key, ModifierKeys modifiers)
        {
            if (key == Key.None || _noKey) return false;
            return _customKey != Key.None
                ? _customKey == key && _customModifiers == modifiers
                : HasDefault(key, modifiers);
        }

        /// <summary>True when this key is the command's default, whatever it is bound to now.</summary>
        internal bool HasDefault(Key key, ModifierKeys modifiers)
            => key != Key.None && _command.DefaultKey == key && _command.DefaultModifiers == modifiers;

        /// <summary>
        /// True when this key is a default QuickMail ships, which other built-in commands may share on
        /// purpose and be told apart by focus. Saved-view and theme commands are registered with the
        /// key from hotkeys.json as their "default", so a built-in key the user once gave one would
        /// otherwise pass as shared by design, and a real conflict would go unreported (#1044).
        /// </summary>
        internal bool SharesDefaultByDesign(Key key, ModifierKeys modifiers)
            => HasDefault(key, modifiers) && !IsRunTimeCommand;

        private bool IsRunTimeCommand =>
            CommandId.StartsWith("view.saved.", StringComparison.OrdinalIgnoreCase)
            || CommandId.StartsWith("theme.apply.", StringComparison.OrdinalIgnoreCase);
    }

    // ── Start at Windows sign-in (#770) ────────────────────────────────────────

    private LaunchAtSignInState ReadLaunchAtSignInState()
    {
        if (!IsLaunchAtSignInSupported) return LaunchAtSignInState.Off;
        try { return _launchAtSignInService!.GetState(); }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            LogService.Log("Start at sign-in: could not read the Windows startup entry.", ex);
            return LaunchAtSignInState.Off;
        }
    }

    private void RefreshLaunchAtSignIn()
    {
        var state = ReadLaunchAtSignInState();
        LaunchAtSignIn = state == LaunchAtSignInState.On;
        _launchAtSignInAsLoaded = LaunchAtSignIn;
        LaunchAtSignInHelp = state == LaunchAtSignInState.DisabledInWindows
            ? Strings.SettingsVm_LaunchAtSignInDisabledInWindows
            : "";
    }

    private void ApplyLaunchAtSignIn()
    {
        if (!IsLaunchAtSignInSupported) return;

        // Only a change the user made to the box is acted on. Saving some other setting must not
        // undo a choice made in Task Manager while this dialog was open: the box still shows the
        // state from when the dialog opened, and Windows' later "off" would be read as a request
        // to turn it back on.
        if (LaunchAtSignIn == _launchAtSignInAsLoaded) return;

        // Then reconcile against Windows now, which may already be where the user asked to be.
        var state = ReadLaunchAtSignInState();
        if (LaunchAtSignIn ? state == LaunchAtSignInState.On : state == LaunchAtSignInState.Off)
        {
            RefreshLaunchAtSignIn();
            return;
        }
        try
        {
            if (LaunchAtSignIn) _launchAtSignInService!.Enable();
            else _launchAtSignInService!.Disable();
            LogService.Log($"Start at sign-in turned {(LaunchAtSignIn ? "on" : "off")}.");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            LogService.Log("Start at sign-in: could not change the Windows startup entry.", ex);
        }
        // Show what Windows will actually do, not what was asked for.
        RefreshLaunchAtSignIn();
    }
}
