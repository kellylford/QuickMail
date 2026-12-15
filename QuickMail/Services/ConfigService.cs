using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.Services;

/// <summary>
/// Reads and writes the QuickMail configuration file.
///
/// File format — simple INI with comments placed on the line AFTER each setting:
///
///   [global]
///   PreviewLines = 3
///   # Number of body-preview lines shown in the message list. Set to 0 to disable.
///
///   [account:xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx]
///   PreviewLines = 2
///   # Override preview lines for this account only.
///
/// Rules: lines starting with # or ; are comments and are ignored during parsing.
/// Blank lines are ignored. Section headers are [section-name].
/// Settings are key = value pairs.
/// </summary>
public class ConfigService : IConfigService
{
    private readonly string _dataFolder;
    private readonly string _configFile;
    private readonly string _hotkeysFile;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private ConfigModel? _cached;

    public ConfigService(ProfileContext profile)
    {
        _dataFolder   = profile.ProfileDir;
        _configFile   = Path.Combine(profile.ProfileDir, "config.ini");
        _hotkeysFile  = Path.Combine(profile.ProfileDir, "hotkeys.json");
    }

    public ConfigModel Load()
    {
        if (_cached != null) return _cached;

        if (!File.Exists(_configFile))
        {
            _cached = new ConfigModel();
            Save(_cached);          // write defaults on first run
            return _cached;
        }

        try
        {
            _cached = ParseFile(File.ReadAllLines(_configFile));
        }
        catch
        {
            _cached = new ConfigModel();
        }

        // Load custom hotkeys from separate JSON file
        if (File.Exists(_hotkeysFile))
        {
            try
            {
                var hotkeys = JsonSerializer.Deserialize<List<HotkeyBinding>>(File.ReadAllText(_hotkeysFile));
                if (hotkeys != null)
                    _cached.CustomHotkeys = ValidateAndMigrateHotkeys(hotkeys);
            }
            catch { /* malformed hotkeys.json — ignore and use defaults */ }
        }

        return _cached;
    }

    public void Save(ConfigModel config)
    {
        _cached = config;
        Directory.CreateDirectory(_dataFolder);
        Helpers.AtomicFile.WriteAllText(_configFile, BuildFileText(config), Encoding.UTF8);

        // Save custom hotkeys to separate JSON file (only write when non-empty)
        if (config.CustomHotkeys.Count > 0)
            Helpers.AtomicFile.WriteAllText(_hotkeysFile, JsonSerializer.Serialize(config.CustomHotkeys, JsonOptions), Encoding.UTF8);
        else if (File.Exists(_hotkeysFile))
            File.Delete(_hotkeysFile);

        Views.AccessibilityHelper.Configure(config);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────

    private static bool ParseBool(string v) =>
        v.Equals("on",   StringComparison.OrdinalIgnoreCase)
        || v.Equals("true", StringComparison.OrdinalIgnoreCase)
        || v == "1";

    /// <summary>One <c>RecentFolder</c> value: the time it was used, in UTC, then '|' and the folder.</summary>
    internal static string FormatRecentFolder(RecentFolderUse recent) =>
        $"{recent.UsedUtc.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture)}|{recent.FullName}";

    /// <summary>The reverse of <see cref="FormatRecentFolder"/>; null for a value that is not one.</summary>
    internal static RecentFolderUse? ParseRecentFolder(string value)
    {
        var bar = value.IndexOf('|');
        if (bar <= 0 || bar == value.Length - 1) return null;
        if (!DateTime.TryParse(value[..bar], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var used))
            return null;
        return new RecentFolderUse(value[(bar + 1)..], DateTime.SpecifyKind(used, DateTimeKind.Utc));
    }

    // ── Hotkey helpers ────────────────────────────────────────────────────────────

    private static List<HotkeyBinding> ValidateAndMigrateHotkeys(List<HotkeyBinding> raw)
    {
        var result = new List<HotkeyBinding>(raw.Count);
        var seen   = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var h in raw)
        {
            // Skip entries with no command id or duplicate command ids
            if (string.IsNullOrWhiteSpace(h.CommandId) || !seen.Add(h.CommandId))
                continue;

            // Migrate old integer format: if Gesture is absent but Key int is set, convert it
            if (string.IsNullOrEmpty(h.Gesture) && h.Key != 0)
                h.Gesture = GestureHelper.MigrateFromLegacyIntegers(h.Key, h.Modifiers) ?? string.Empty;

            // Skip entries whose gesture string can't be parsed into a valid key combination.
            // An explicit "no key" override is kept: it is how a default key given away stays gone (#1044).
            if (!h.IsNoKey && !GestureHelper.TryParse(h.Gesture, out _, out _))
                continue;

            result.Add(h);
        }

        return result;
    }

    // ── Parser ────────────────────────────────────────────────────────────────────

    /// <param name="into">Parse on top of this model rather than the defaults: a key the file lacks keeps
    /// its value there (a settings import from an older QuickMail, #507).</param>
    internal static ConfigModel ParseFile(string[] lines, ConfigModel? into = null)
    {
        var config       = into ?? new ConfigModel();
        string? section  = null;
        Guid    acctGuid = Guid.Empty;
        // Sounds (#932): [sounds.<id>] sections, and what 0.8.67/0.8.68 wrote, migrated after the loop.
        string? soundSchemeId   = null;
        string? legacySoundPack = null;
        string? soundSection    = null;
        var legacySounds   = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var schemeSections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        // Folder tree order (#1058), and the setting it replaced, migrated after the loop.
        var  sawFolderTreeOrder  = false;
        bool? legacyCalendarAtEnd = null;

        foreach (var raw in lines)
        {
            var line = raw.Trim();

            // Comments and blank lines
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                continue;

            // Section headers
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var header = line[1..^1].Trim().ToLowerInvariant();
                if (header == "global")
                {
                    section  = "global";
                    acctGuid = Guid.Empty;
                }
                else if (header == "windowing")
                {
                    section  = "windowing";
                    acctGuid = Guid.Empty;
                }
                else if (header.StartsWith("account:", StringComparison.Ordinal) &&
                         Guid.TryParse(header["account:".Length..], out var g))
                {
                    section  = "account";
                    acctGuid = g;
                    if (!config.Accounts.ContainsKey(acctGuid))
                        config.Accounts[acctGuid] = new AccountOverrideConfig();
                }
                else if (header == "features")
                {
                    section  = "features";
                    acctGuid = Guid.Empty;
                }
                else if (header == "sounds")
                {
                    section  = "sounds";
                    acctGuid = Guid.Empty;
                }
                else if (header.StartsWith("sounds.", StringComparison.Ordinal) && header.Length > "sounds.".Length)
                {
                    section      = "soundscheme";
                    acctGuid     = Guid.Empty;
                    soundSection = header["sounds.".Length..];
                    if (!schemeSections.ContainsKey(soundSection))
                        schemeSections[soundSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }
                else if (header == "google")
                {
                    section  = "google";
                    acctGuid = Guid.Empty;
                }
                else
                {
                    section = null;
                }
                continue;
            }

            // Key = Value
            var eq = line.IndexOf('=');
            if (eq < 0) continue;

            var rawKey = line[..eq].Trim();
            var key    = rawKey.ToLowerInvariant();
            var value  = line[(eq + 1)..].Trim();

            if (section == "global")
            {
                switch (key)
                {
                    case "previewlines":
                        if (int.TryParse(value, out var pl)) config.PreviewLines = Math.Max(0, pl);
                        break;
                    case "readasplaintext":
                        config.ReadAsPlainText = ParseBool(value);
                        break;
                    case "showembeddedpictures":
                        config.ShowEmbeddedPictures = ParseBool(value);
                        break;
                    case "loadwebpictures":
                        config.LoadWebPictures = ParseBool(value);
                        break;
                    case "viewmode":
                        config.ViewMode = value.ToLowerInvariant() switch
                        {
                            "conversations" => "conversations",
                            "from"          => "from",
                            "to"            => "to",
                            _               => "messages",
                        };
                        break;
                    case "sort":
                        // ConfigModel.ParseSort normalises anything unrecognised to dateDesc.
                        config.Sort = ConfigModel.ToConfigString(ConfigModel.ParseSort(value));
                        break;
                    case "rememberviewperfolder":
                        config.RememberViewPerFolder = ParseBool(value);
                        break;
                    case "syncdays":
                        if (int.TryParse(value, out var sd)) config.SyncDays = Math.Max(0, sd);
                        break;
                    // ── Startup (#516) ──
                    // Values are round-tripped verbatim: a folder name is whatever the server calls
                    // it (for Graph, an opaque id), so there is nothing to validate here. An
                    // unresolvable startup folder is handled at launch by falling back to All Mail.
                    case "startupfolder":        config.StartupFolder        = value; break;
                    case "startupfolderaccount": config.StartupFolderAccount = value; break;
                    case "startupfolderlabel":   config.StartupFolderLabel   = value; break;
                    case "startupsyncscope":
                        config.StartupSyncScope = ConfigModel.ParseStartupSyncScope(value);
                        break;
                    case "maximapconnectionsperaccount":
                        if (int.TryParse(value, out var maxConn))
                            config.MaxImapConnectionsPerAccount = Math.Clamp(maxConn, 1, 15);
                        break;
                    case "initialsynccount":
                        if (int.TryParse(value, out var isc)) config.InitialSyncCount = Math.Max(0, isc);
                        break;
                    case "autodiscoveronline": config.AutoDiscoverOnline = ParseBool(value); break;
                    case "graphpollseconds":
                        if (int.TryParse(value, out var gps)) config.GraphPollSeconds = Math.Clamp(gps, 30, 600);
                        break;
                    case "mailsyncpollminutes":
                        // 0 disables the fallback poll; any other value is clamped to 1–120.
                        if (int.TryParse(value, out var msp))
                            config.MailSyncPollMinutes = msp <= 0 ? 0 : Math.Clamp(msp, 1, 120);
                        break;
                    case "offlinebodydays":
                        if (int.TryParse(value, out var obd)) config.OfflineBodyDays = obd < 0 ? ConfigModel.OfflineBodyDaysAll : obd;
                        break;
                    case "offlinebodyallfolders":
                        config.OfflineBodyAllFolders = ParseBool(value);
                        break;
                    case "appearancethemeid":
                        if (!string.IsNullOrWhiteSpace(value)) config.AppearanceThemeId = value;
                        break;
                    case "appearancetextscale":
                        if (double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var scale))
                            config.AppearanceTextScale = Math.Clamp(scale, 1.0, 2.0);
                        break;
                    case "appearancefontfamily":
                        config.AppearanceFontFamily = value;
                        break;
                    case "appearanceunderlinelinks":   config.AppearanceUnderlineLinks   = ParseBool(value); break;
                    case "appearancethickfocus":       config.AppearanceThickFocus       = ParseBool(value); break;
                    case "appearancelistdensity":
                        config.AppearanceListDensity = string.Equals(value, "compact", StringComparison.OrdinalIgnoreCase) ? "compact" : "comfortable";
                        break;
                    case "appearanceforcemessagetheme": config.AppearanceForceMessageTheme = ParseBool(value); break;
                    case "customannouncements":  config.CustomAnnouncements = ParseBool(value); break;
                    case "announcehints":        config.AnnounceHints        = ParseBool(value); break;
                    case "announcestatus":       config.AnnounceStatus       = ParseBool(value); break;
                    case "announceresults":      config.AnnounceResults      = ParseBool(value); break;
                    case "announcemessageactions": config.AnnounceMessageActions = ParseBool(value); break;
                    case "announcespellingwhiletyping":      config.AnnounceSpellingWhileTyping      = ParseBool(value); break;
                    case "announcespellingwhilenavigating": config.AnnounceSpellingWhileNavigating = ParseBool(value); break;
                    case "announcespellingsuggestions":     config.AnnounceSpellingSuggestions     = ParseBool(value); break;
                    case "messagelistshowfieldlabels":      config.MessageListShowFieldLabels      = ParseBool(value); break;
                    case "messagelistfieldseparator":       config.MessageListFieldSeparator       = RowFieldSeparators.FromConfigValue(value); break;
                    case "contactlistshowfieldlabels":      config.ContactListShowFieldLabels      = ParseBool(value); break;
                    case "calendarlistshowfieldlabels":     config.CalendarListShowFieldLabels     = ParseBool(value); break;
                    case "rulelistshowfieldlabels":         config.RuleListShowFieldLabels         = ParseBool(value); break;
                    case "calendarreminders":               config.CalendarReminders               = ParseBool(value); break;
                    case "calendarreminderminutes":
                        if (int.TryParse(value, out var remMin) && remMin >= 1 && remMin <= 1440)
                            config.CalendarReminderMinutes = remMin;
                        break;
                    case "spellingsuggestionsverbosity":
                        config.SpellingSuggestionsVerbosity = string.Equals(value, "justSuggestions", StringComparison.OrdinalIgnoreCase)
                            ? "justSuggestions" : "numbersWithSuggestions";
                        break;
                    case "announceformattingwhilenavigating": config.AnnounceFormattingWhileNavigating = ParseBool(value); break;
                    case "confirmemptytrash":    config.ConfirmEmptyTrash    = ParseBool(value); break;
                    case "recentfoldercount":
                        if (int.TryParse(value, out var rfc))
                            config.RecentFolderCount = Math.Clamp(rfc, 0, ConfigModel.RecentFolderLimit);
                        break;
                    case "savemessageformat":    config.SaveMessageFormat    = MessageSaveFormats.ToConfigValue(MessageSaveFormats.FromConfigValue(value)); break;
                    case "savemessagefolder":    config.SaveMessageFolder    = value; break;
                    case "lastsaveasfolder":     config.LastSaveAsFolder     = value; break;
                    case "notifyonnewmail":      config.NotifyOnNewMail      = ParseBool(value); break;
                case "notifyonwatchedconversation": config.NotifyOnWatchedConversation = ParseBool(value); break;
                    case "playeventsounds":      config.PlayEventSounds      = ParseBool(value); break;
                    case "mutesounds":           config.MuteSounds           = ParseBool(value); break;
                    case "soundvolume":
                        if (int.TryParse(value, out var soundVolume) && soundVolume >= 0 && soundVolume <= 100)
                            config.SoundVolume = soundVolume;
                        break;
                    case "soundscheme":
                        if (!string.IsNullOrWhiteSpace(value)) soundSchemeId = value;
                        break;
                    case "checksoundschemeupdates": config.CheckSoundSchemeUpdates = ParseBool(value); break;
                    case "lastsoundschemeupdatecheck":
                        // Round-trip ("o") UTC; anything else is as if never checked, so the next check just happens.
                        if (DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.RoundtripKind, out var lastCheck)
                            && lastCheck.Kind == DateTimeKind.Utc)
                            config.LastSoundSchemeUpdateCheck = lastCheck;
                        break;
                    case "announcedsoundschemeupdates":
                        // "<gallery id>:<sha256>, …"; a malformed pair is dropped, so at worst it is said again.
                    {
                        var announced = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (var pair in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                        {
                            var colon = pair.IndexOf(':');
                            if (colon <= 0) continue;
                            var announcedId = pair[..colon];
                            var announcedSha = pair[(colon + 1)..];
                            if (SoundGalleryService.IsValidId(announcedId) && SoundGalleryService.IsValidSha256(announcedSha))
                                announced[announcedId] = announcedSha;
                        }
                        config.AnnouncedSoundSchemeUpdates = announced;
                        break;
                    }
                    case "soundpack":   // 0.8.67 and 0.8.68; see ApplySoundSections
                        if (!string.IsNullOrWhiteSpace(value)) legacySoundPack = value;
                        break;
                    case "closetotray":          config.CloseToTray          = ParseBool(value); break;
                    case "trayhintshown":        config.TrayHintShown        = ParseBool(value); break;
                    case "startminimizedatsignin": config.StartMinimizedAtSignIn = ParseBool(value); break;
                    case "logformat":
                        config.LogFormat = string.Equals(value, "timefirst", StringComparison.OrdinalIgnoreCase) ? "timeFirst" : "actionFirst";
                        break;
                    case "enablelogging": config.EnableLogging = ParseBool(value); break;
                    case "connectiondiagnostics": config.ConnectionDiagnostics = ParseBool(value); break;
                    case "nvdatypingfix":         config.NvdaTypingFix         = ParseBool(value); break;
                    case "allowsettingstransfer": config.AllowSettingsTransfer = ParseBool(value); break;
                    case "tutorialcompleted":    config.TutorialCompleted    = ParseBool(value); break;
                    case "desktopshortcutprompted": config.DesktopShortcutPrompted = ParseBool(value); break;
                    case "autoupdate":              config.AutoUpdate              = ParseBool(value); break;
                    case "showupdateinstalledalerts": config.ShowUpdateInstalledAlerts = ParseBool(value); break;
                    case "lastrunversion":          config.LastRunVersion          = value; break;
                    case "nativearmnoticeversion":  config.NativeArmNoticeVersion  = value; break;
                    case "defaultcomposemode":
                        config.DefaultComposeMode = value.ToLowerInvariant() switch
                        {
                            "markdown" => Models.ComposeMode.Markdown,
                            "html"     => Models.ComposeMode.Html,
                            _          => Models.ComposeMode.PlainText,
                        };
                        break;
                    case "replyinoriginalformat":
                    case "replyinhtmltohtmlmessages": // its name in 0.8.75 and 0.8.76
                        config.ReplyInOriginalFormat = ParseBool(value);
                        break;
                    case "checkspellingasyoutype":
                        config.CheckSpellingAsYouType = ParseBool(value);
                        break;
                    case "newmessageeditor":
                        config.UseNewEditor = ParseBool(value);
                        break;
                    case "confirmbeforesend":
                        config.ConfirmBeforeSend = ParseBool(value);
                        break;
                    case "rememberrecipients":
                        config.RememberRecipients = ParseBool(value);
                        break;
                    case "suggestaddresses":
                        config.SuggestAddresses = ParseBool(value);
                        break;
                    case "suggestfromaddressbook":
                        config.SuggestFromAddressBook = ParseBool(value);
                        break;
                    case "suggestpeopleemailed":
                        config.SuggestPeopleEmailed = ParseBool(value);
                        break;
                    case "autosavedrafts":
                        config.AutoSaveDrafts = ParseBool(value);
                        break;
                    case "autosaveintervalseconds":
                        if (int.TryParse(value, out var asi))
                            config.AutoSaveIntervalSeconds = Math.Clamp(asi, 30, 600);
                        break;
                    case "announceflagstatus": config.AnnounceFlagStatus = ParseBool(value); break;
                    case "defaultflagid":
                        if (Guid.TryParse(value, out _)) config.DefaultFlagId = value;
                        break;
                    case "showdeclinedevents": config.ShowDeclinedEvents = ParseBool(value); break;
                    case "defaultcalendarsource": config.DefaultCalendarSource = value; break;
                    case "calendarpaneopen":   config.CalendarPaneOpen   = ParseBool(value); break;
                    case "calendaratendoffolderlist": legacyCalendarAtEnd = ParseBool(value); break;
                    case "foldertreeorder":
                        config.FolderTreeOrder = FolderTreeOrder.Format(FolderTreeOrder.Parse(value));
                        sawFolderTreeOrder = true;
                        break;
                }
            }
            else if (section == "windowing")
            {
                switch (key)
                {
                    case "messageopenmode":
                        config.Windowing.MessageOpenMode = value.ToLowerInvariant() switch
                        {
                            "tab"    => Models.MessageOpenMode.Tab,
                            "window" => Models.MessageOpenMode.Window,
                            _        => Models.MessageOpenMode.ReadingPane,
                        };
                        break;
                    // "confirmclosetabwithunsaved" was a setting nothing read (#1010). An older file's
                    // line is ignored, like any unknown key, and is not written back.
                    case "tabsrememberacrossrestart":
                        config.Windowing.TabsRememberAcrossRestart = ParseBool(value);
                        break;
                }
            }
            else if (section == "account" && acctGuid != Guid.Empty)
            {
                var ovr = config.Accounts[acctGuid];
                switch (key)
                {
                    case "previewlines":
                        if (int.TryParse(value, out var pl)) ovr.PreviewLines = Math.Max(0, pl);
                        break;
                    // Stored as the folder's FullName. Like every value in this file it arrives
                    // already trimmed, so a folder name with a leading or trailing space will not
                    // match on the way back — the same limitation StartupFolder has. It costs
                    // nothing: an unresolvable name falls back to the folder the messages came
                    // from, exactly as if nothing had been remembered.
                    case "lastmovefolder":
                        ovr.LastMoveFolder = value;
                        break;
                    case "lastcopyfolder":
                        ovr.LastCopyFolder = value;
                        break;
                    // One line per folder, newest first: "RecentFolder = <UTC time>|<FullName>". The
                    // time leads so a folder name cannot be mistaken for it, and only the first '|'
                    // splits, so a name containing one survives. A malformed line is skipped.
                    case "recentfolder":
                        if (ParseRecentFolder(value) is { } recent &&
                            ovr.RecentFolders.Count < ConfigModel.RecentFolderLimit &&
                            !ovr.RecentFolders.Exists(r => string.Equals(r.FullName, recent.FullName, StringComparison.Ordinal)))
                            ovr.RecentFolders.Add(recent);
                        break;
                }
            }
            else if (section == "features")
            {
                // Preserve the original key case so IFeatureGate matches FeatureFlag.ToString().
                config.Features[rawKey] = value;
            }
            else if (section == "sounds")
            {
                // 0.8.67/0.8.68's one list for every style; moved into a scheme after the loop.
                legacySounds[rawKey] = value;
            }
            else if (section == "soundscheme" && soundSection is not null)
            {
                // Kept as written; SoundCatalog.Resolve validates a value when it is used.
                schemeSections[soundSection][rawKey] = value;
            }
            else if (section == "google")
            {
                switch (key)
                {
                    case "googleclientid":     config.GoogleClientId     = value; break;
                    case "googleclientsecret": config.GoogleClientSecret = value; break;
                }
            }
        }

        ApplySoundSections(config, soundSchemeId, legacySoundPack, legacySounds, schemeSections);
        // #1058: CalendarAtEndOfFolderList (0.8.75 and earlier) migrates to FolderTreeOrder, but only
        // when this file does not also say FolderTreeOrder, which then wins. A file saying neither
        // leaves FolderTreeOrder as it was (the default, or this computer's on a settings import).
        if (!sawFolderTreeOrder && legacyCalendarAtEnd is { } atEnd)
            config.FolderTreeOrder = FolderTreeOrder.FromCalendarAtEnd(atEnd);
        return config;
    }

    /// <summary>
    /// Starts a key in a <c>[sounds.user-…]</c> section that records the gallery version's sound for an
    /// event (#971), such as <c>GallerySound.NewMail</c>. A QuickMail before 0.8.72 keeps such a key as
    /// an event it doesn't know, so it survives a downgrade; <see cref="GallerySoundSha256Key"/> is what
    /// then tells a stale record from a current one.
    /// </summary>
    internal const string GallerySoundPrefix = "GallerySound.";

    /// <summary>
    /// The SHA-256 of the gallery file the recorded sounds are from (#971). They are used only while it
    /// equals <c>GallerySha256</c>: an older QuickMail updating the scheme changes that and keeps the
    /// recorded sounds as unknown events, so after a downgrade and back they would be another version's.
    /// </summary>
    internal const string GallerySoundSha256Key = "GallerySoundSha256";

    /// <summary>
    /// Builds the sound schemes from what the file holds (#932). A file from 0.8.67 or 0.8.68 has
    /// <c>SoundPack</c> and one <c>[sounds]</c> list for every style: the pack becomes the scheme in
    /// use, and the list moves into that scheme, so nobody loses a choice on upgrade. Only the new
    /// form is ever written back.
    /// </summary>
    private static void ApplySoundSections(ConfigModel config, string? schemeId, string? legacyPack,
        Dictionary<string, string> legacySounds, Dictionary<string, Dictionary<string, string>> sections)
    {
        if (schemeId is not null) config.SoundSchemeId = schemeId;
        else if (legacyPack is not null)
        {
            var pack = legacyPack.Trim().ToLowerInvariant();
            config.SoundSchemeId = SoundCatalog.IsBuiltInSchemeId(pack) ? pack : legacyPack;
        }

        if (legacySounds.Count > 0)
        {
            // The list applied to whichever style was chosen when it was written, and under any style
            // that build didn't have it played as Glass, so it goes to Glass then.
            var target = (legacyPack ?? SoundCatalog.DefaultPack).Trim().ToLowerInvariant();
            if (!SoundCatalog.IsBuiltInSchemeId(target)) target = SoundCatalog.DefaultPack;
            if (!sections.TryGetValue(target, out var section))
                sections[target] = section = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in legacySounds)
                section.TryAdd(key, value);   // a [sounds.<id>] entry is newer, so it wins
        }

        if (sections.Count == 0) return;
        // A new dictionary rather than adding to one the sound worker may be reading (an import's baseline).
        var schemes = new Dictionary<string, SoundScheme>(config.SoundSchemes, StringComparer.OrdinalIgnoreCase);
        foreach (var (id, entries) in sections)
        {
            if (SoundCatalog.IsBuiltInSchemeId(id))
            {
                schemes[id] = new SoundScheme(id, SoundCatalog.PackLabel(id), isBuiltIn: true, pack: id, entries);
            }
            else if (SoundCatalog.IsUserSchemeId(id))
            {
                entries.Remove("Name", out var name);
                entries.Remove("Author", out var author);
                entries.Remove("License", out var license);
                entries.Remove("Description", out var description);
                entries.Remove("GalleryId", out var galleryId);
                entries.Remove("GallerySha256", out var gallerySha);
                // Where it came from in the gallery: both halves, well formed, or nothing, so a hand
                // edit can't make the gallery offer an update that isn't one.
                var origin = galleryId is not null && gallerySha is not null
                    && SoundGalleryService.IsValidId(galleryId) && SoundGalleryService.IsValidSha256(gallerySha)
                    ? new SoundGalleryOrigin(galleryId, gallerySha) : null;
                // The gallery version's sounds (#971), "GallerySound.<event> = <sound>": never events,
                // and kept only with an origin, and only if they are that origin's file's sounds. Without
                // both, the scheme is treated as never tracked, which is the safe way to update it.
                entries.Remove(GallerySoundSha256Key, out var baselineSha);
                var baselineIsCurrent = origin is not null && string.Equals(baselineSha, origin.Sha256, StringComparison.Ordinal);
                var baseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in entries.Keys.Where(k => k.StartsWith(GallerySoundPrefix, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    entries.Remove(key, out var sound);
                    if (key.Length > GallerySoundPrefix.Length) baseline[key[GallerySoundPrefix.Length..]] = sound!;
                }
                schemes[id] = new SoundScheme(id, string.IsNullOrWhiteSpace(name) ? id : name, isBuiltIn: false, events: entries,
                    author: author, license: license, description: description, galleryOrigin: origin,
                    galleryBaseline: baselineIsCurrent && baseline.Count > 0 ? baseline : null);
            }
            else
            {
                // From a newer QuickMail: kept exactly as written, never shown or played.
                schemes[id] = new SoundScheme(id, id, isBuiltIn: false, events: entries);
            }
        }
        config.SoundSchemes = schemes;
    }

    // ── Writer ────────────────────────────────────────────────────────────────────

    internal static string BuildFileText(ConfigModel config)
    {
        var sb = new StringBuilder();

        sb.AppendLine("# QuickMail Configuration File");
        sb.AppendLine("# Edit this file with any text editor while QuickMail is closed.");
        sb.AppendLine("# Settings take effect on next launch.");
        sb.AppendLine();

        // ── [global] ─────────────────────────────────────────────────────────────

        sb.AppendLine("[global]");
        sb.AppendLine();

        sb.AppendLine($"PreviewLines = {config.PreviewLines}");
        sb.AppendLine("# Number of body-preview lines shown in the message list.");
        sb.AppendLine("# Set to 0 to disable previews.");
        sb.AppendLine();

        sb.AppendLine($"ReadAsPlainText = {(config.ReadAsPlainText ? "on" : "off")}");
        sb.AppendLine("# Read messages as plain text instead of HTML.");
        sb.AppendLine("# When on, each message is rendered from its original plain-text part (or text");
        sb.AppendLine("# extracted from the HTML when there is no plain-text part). Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"ShowEmbeddedPictures = {(config.ShowEmbeddedPictures ? "on" : "off")}");
        sb.AppendLine("# Show pictures sent inside a message. They contact no server. Pictures a message");
        sb.AppendLine("# links to on the web are not affected; see LoadWebPictures. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"LoadWebPictures = {(config.LoadWebPictures ? "on" : "off")}");
        sb.AppendLine("# Load pictures from the web in every message. Off: they load only when you ask,");
        sb.AppendLine("# with Load Pictures. Loading one tells its server you opened the message.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"ViewMode = {config.ViewMode}");
        sb.AppendLine("# How to display the message list.");
        sb.AppendLine("# Values: messages (flat list), conversations (grouped by subject), from (grouped by sender).");
        sb.AppendLine();

        sb.AppendLine($"Sort = {config.Sort}");
        sb.AppendLine("# How to sort the message list or groups.");
        sb.AppendLine("# Values: dateDesc, dateAsc, alphaAsc, alphaDesc, countDesc, countAsc, flaggedFirst.");
        sb.AppendLine();

        sb.AppendLine($"RememberViewPerFolder = {(config.RememberViewPerFolder ? "on" : "off")}");
        sb.AppendLine("# Remember the view mode, filter, and sort each folder was last given, and");
        sb.AppendLine("# open that folder the same way next time. Stored in folderviews.json.");
        sb.AppendLine("# When off, the view mode and sort above apply to every folder. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"SyncDays = {config.SyncDays}");
        sb.AppendLine("# How many days of mail to sync when opening a folder.");
        sb.AppendLine("# Set to 0 to sync all mail (no date filter).");
        sb.AppendLine("# Supported values: 7, 30, 180, 365, or 0 (all).");
        sb.AppendLine();

        sb.AppendLine($"MaxImapConnectionsPerAccount = {Math.Clamp(config.MaxImapConnectionsPerAccount, 1, 15)}");
        sb.AppendLine("# Maximum simultaneous IMAP connections per account.");
        sb.AppendLine("# Background sync is limited below this value so foreground message opens keep reserved capacity.");
        sb.AppendLine("# Increase only if your provider allows it. Values: 1-15.");
        sb.AppendLine();

        sb.AppendLine($"InitialSyncCount = {config.InitialSyncCount}");
        sb.AppendLine("# Number of messages to fetch on the initial sync of a folder.");
        sb.AppendLine("# Default is 500. Set to 0 to fetch all messages in the folder.");
        sb.AppendLine();

        sb.AppendLine($"AutoDiscoverOnline = {(config.AutoDiscoverOnline ? "on" : "off")}");
        sb.AppendLine("# Let Add Account look up server settings on the network for an unrecognized domain.");
        sb.AppendLine("# Only the domain is sent to Mozilla's autoconfig database and to the DNS-over-HTTPS");
        sb.AppendLine("# resolver used to read its MX record; the full address is sent only to the domain's");
        sb.AppendLine("# own Exchange Autodiscover endpoint, as Outlook does.");
        sb.AppendLine("# When off, an unknown domain goes straight to manual entry. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"GraphPollSeconds = {Math.Clamp(config.GraphPollSeconds, 30, 600)}");
        sb.AppendLine("# Poll interval (seconds) for the Microsoft Graph new-mail watcher.");
        sb.AppendLine("# Default is 60. Values: 30-600. IMAP accounts use IDLE and ignore this.");
        sb.AppendLine();

        sb.AppendLine($"MailSyncPollMinutes = {(config.MailSyncPollMinutes <= 0 ? 0 : Math.Clamp(config.MailSyncPollMinutes, 1, 120))}");
        sb.AppendLine($"OfflineBodyDays = {(config.OfflineBodyDays < 0 ? ConfigModel.OfflineBodyDaysAll : config.OfflineBodyDays)}");
        sb.AppendLine("# Days of Inbox mail whose full text is downloaded for reading offline.");
        sb.AppendLine("# 0 (default) is off; 7, 30, 90, 180 or 365 keep that many days; -1 keeps all.");
        sb.AppendLine("# Never wider than SyncDays.");
        sb.AppendLine("# Attachments are not included.");
        sb.AppendLine($"OfflineBodyAllFolders = {config.OfflineBodyAllFolders.ToString().ToLowerInvariant()}");
        sb.AppendLine("# true: also download from folders other than the Inbox (not Trash, Junk, Drafts). Default false.");
        sb.AppendLine("# Fallback mail-sync interval (minutes) behind IMAP IDLE.");
        sb.AppendLine("# Periodically re-syncs inboxes so new mail still arrives if the server never");
        sb.AppendLine("# pushes or the IDLE connection dies, and read/flag changes from other clients");
        sb.AppendLine("# reconcile. Default 5. Set to 0 to disable and rely on IDLE alone. Values: 0 or 1-120.");
        sb.AppendLine();

        sb.AppendLine($"AppearanceThemeId = {config.AppearanceThemeId}");
        sb.AppendLine("# The active theme. \"system\" follows the Windows light/dark setting and");
        sb.AppendLine("# yields entirely to Windows High Contrast.");
        sb.AppendLine("# Built-in values: system, parchment, dark, ember, fjord, heather.");
        sb.AppendLine("# User themes (from the Theme Manager) are referenced by their id.");
        sb.AppendLine();

        sb.AppendLine($"AppearanceTextScale = {config.AppearanceTextScale.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        sb.AppendLine("# App-wide text size scale. Values: 1.0, 1.1, 1.25, 1.5, 1.75, 2.0.");
        sb.AppendLine();

        if (!string.IsNullOrEmpty(config.AppearanceFontFamily))
        {
            sb.AppendLine($"AppearanceFontFamily = {config.AppearanceFontFamily}");
            sb.AppendLine("# Font family override applied app-wide. Remove to use the theme's font.");
            sb.AppendLine();
        }

        sb.AppendLine($"AppearanceUnderlineLinks = {(config.AppearanceUnderlineLinks ? "on" : "off")}");
        sb.AppendLine("# Always underline hyperlinks in message content. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AppearanceThickFocus = {(config.AppearanceThickFocus ? "on" : "off")}");
        sb.AppendLine("# Thicker keyboard focus indicators. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AppearanceListDensity = {config.AppearanceListDensity}");
        sb.AppendLine("# Message list row spacing. Values: comfortable, compact.");
        sb.AppendLine();

        sb.AppendLine($"AppearanceForceMessageTheme = {(config.AppearanceForceMessageTheme ? "on" : "off")}");
        sb.AppendLine("# Override sender colors and fonts in message content with theme colors.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"CustomAnnouncements = {(config.CustomAnnouncements ? "on" : "off")}");
        sb.AppendLine("# Master switch for all custom screen reader announcements from QuickMail.");
        sb.AppendLine("# When off, only native control announcements (focus, selection) are spoken.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceHints = {(config.AnnounceHints ? "on" : "off")}");
        sb.AppendLine("# Announce instructional hints, e.g. how to use the search box.");
        sb.AppendLine("# Turn off once you are familiar with the interface. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"MessageListShowFieldLabels = {(config.MessageListShowFieldLabels ? "on" : "off")}");
        sb.AppendLine("# Message list: speak field labels (From/Subject/Preview) in each row's accessible");
        sb.AppendLine("# name. Off (default) speaks concise field data only. Which fields are spoken and in");
        sb.AppendLine("# what order is set in the Message List Fields window. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"MessageListFieldSeparator = {RowFieldSeparators.ToConfigValue(config.MessageListFieldSeparator)}");
        sb.AppendLine("# Message list: what goes between the fields of each row's accessible name. Only");
        sb.AppendLine("# period (default) also ends the row with a period. Punctuation inside a field is");
        sb.AppendLine("# never changed. Values: period, comma, space.");
        sb.AppendLine();

        sb.AppendLine($"ContactListShowFieldLabels = {(config.ContactListShowFieldLabels ? "on" : "off")}");
        sb.AppendLine("# Address book: speak field labels (Name/email/account) in each contact row's");
        sb.AppendLine("# accessible name. Off (default) speaks concise field data only. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"CalendarListShowFieldLabels = {(config.CalendarListShowFieldLabels ? "on" : "off")}");
        sb.AppendLine("# Calendar: speak field labels (Subject/when/status) in each event row's");
        sb.AppendLine("# accessible name. Off (default) speaks concise data only. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"RuleListShowFieldLabels = {(config.RuleListShowFieldLabels ? "on" : "off")}");
        sb.AppendLine("# Rules list: speak field labels (Rule/account) in each rule row's accessible");
        sb.AppendLine("# name. Off (default) speaks concise data only. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"CalendarReminders = {(config.CalendarReminders ? "on" : "off")}");
        sb.AppendLine("# Notify before each appointment (Windows notification + announcement).");
        sb.AppendLine("# Off by default. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"CalendarReminderMinutes = {config.CalendarReminderMinutes}");
        sb.AppendLine("# Minutes before the appointment start that the reminder fires (1-1440).");
        sb.AppendLine();

        sb.AppendLine($"AnnounceStatus = {(config.AnnounceStatus ? "on" : "off")}");
        sb.AppendLine("# Announce background loading and sync progress updates. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceResults = {(config.AnnounceResults ? "on" : "off")}");
        sb.AppendLine("# Announce action outcomes such as search result counts and copy confirmations.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceMessageActions = {(config.AnnounceMessageActions ? "on" : "off")}");
        sb.AppendLine("# Announce delete, archive and move outcomes (e.g. \"3 messages archived\"). Split from");
        sb.AppendLine("# AnnounceStatus so this frequent chatter can be silenced on its own. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceSpellingWhileTyping = {(config.AnnounceSpellingWhileTyping ? "on" : "off")}");
        sb.AppendLine("# Announce spelling errors when typing. Default off.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceSpellingWhileNavigating = {(config.AnnounceSpellingWhileNavigating ? "on" : "off")}");
        sb.AppendLine("# Announce spelling errors when the caret moves into a misspelled word during navigation.");
        sb.AppendLine("# Ctrl+F7/Ctrl+Shift+F7 always announce regardless of this setting.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceSpellingSuggestions = {(config.AnnounceSpellingSuggestions ? "on" : "off")}");
        sb.AppendLine("# Announce spelling suggestions when a misspelling is announced.");
        sb.AppendLine("# When off, only the misspelled word is spoken without suggestions.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"SpellingSuggestionsVerbosity = {config.SpellingSuggestionsVerbosity}");
        sb.AppendLine("# How suggestions are announced: numbersWithSuggestions (e.g. \"1: the, 2: then\") or justSuggestions (e.g. \"the, then\").");
        sb.AppendLine("# Values: numbersWithSuggestions, justSuggestions.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceFormattingWhileNavigating = {(config.AnnounceFormattingWhileNavigating ? "on" : "off")}");
        sb.AppendLine("# Announce block type (heading level, list item, normal text) when the caret");
        sb.AppendLine("# moves to a different paragraph in HTML compose mode. Default on.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"ConfirmEmptyTrash = {(config.ConfirmEmptyTrash ? "on" : "off")}");
        sb.AppendLine("# Show a confirmation dialog before permanently deleting all messages in trash.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"RecentFolderCount = {config.RecentFolderCount}");
        sb.AppendLine("# How many recently used folders the Move to Folder and Copy to Folder submenus");
        sb.AppendLine($"# offer, 0 to {ConfigModel.RecentFolderLimit}. 0 turns the submenus off. Default {ConfigModel.DefaultRecentFolderCount}.");
        sb.AppendLine();

        sb.AppendLine($"SaveMessageFormat = {MessageSaveFormats.ToConfigValue(MessageSaveFormats.FromConfigValue(config.SaveMessageFormat))}");
        sb.AppendLine("# The format Save (Ctrl+S) writes, and the type Save As starts on.");
        sb.AppendLine("# Values: eml (the original message), txt, html, pdf. Default eml.");
        sb.AppendLine();

        sb.AppendLine($"SaveMessageFolder = {config.SaveMessageFolder}");
        sb.AppendLine("# The folder Save (Ctrl+S) writes into. Empty means your Documents folder.");
        sb.AppendLine();

        sb.AppendLine($"LastSaveAsFolder = {config.LastSaveAsFolder}");
        sb.AppendLine("# Where Save As last saved to. Maintained by QuickMail.");
        sb.AppendLine();

        sb.AppendLine($"NotifyOnNewMail = {(config.NotifyOnNewMail ? "on" : "off")}");
        sb.AppendLine("# Show a Windows notification when new mail arrives in an inbox.");
        sb.AppendLine("# Notifications appear while QuickMail is running. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"NotifyOnWatchedConversation = {(config.NotifyOnWatchedConversation ? "on" : "off")}");
        sb.AppendLine("# Show a Windows notification when a message arrives in a conversation you are");
        sb.AppendLine("# watching (Ctrl+Shift+W). Unlike NotifyOnNewMail this applies to every folder,");
        sb.AppendLine("# not just the inbox. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"PlayEventSounds = {(config.PlayEventSounds ? "on" : "off")}");
        sb.AppendLine("# Play sounds for mail events such as a message being sent. A rule's own sound");
        sb.AppendLine("# does not depend on this. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"MuteSounds = {(config.MuteSounds ? "on" : "off")}");
        sb.AppendLine("# Silence every sound, including rule sounds. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"SoundVolume = {config.SoundVolume}");
        sb.AppendLine("# How loud QuickMail's sounds play, within what Windows is set to (0-100).");
        sb.AppendLine();

        sb.AppendLine($"SoundScheme = {config.SoundSchemeId}");
        sb.AppendLine("# The sound scheme in use. Values: glass, softbell, wood, or the id of a scheme of");
        sb.AppendLine("# your own, which has its own [sounds.user-...] section below.");
        sb.AppendLine();

        sb.AppendLine($"CheckSoundSchemeUpdates = {(config.CheckSoundSchemeUpdates ? "on" : "off")}");
        sb.AppendLine("# At most once a day, check the sound scheme gallery for updates to schemes you");
        sb.AppendLine("# added from it, and say when one is waiting. Only done when you have one.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        if (config.LastSoundSchemeUpdateCheck is { } lastSoundCheck)
        {
            sb.AppendLine($"LastSoundSchemeUpdateCheck = {lastSoundCheck.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture)}");
            sb.AppendLine("# When QuickMail last checked the gallery for sound scheme updates (UTC).");
            sb.AppendLine();
        }

        if (config.AnnouncedSoundSchemeUpdates.Count > 0)
        {
            sb.AppendLine($"AnnouncedSoundSchemeUpdates = {string.Join(", ", config.AnnouncedSoundSchemeUpdates.Select(a => $"{a.Key}:{a.Value}"))}");
            sb.AppendLine("# The gallery updates QuickMail has already told you about, so each is said once.");
            sb.AppendLine();
        }

        sb.AppendLine($"CloseToTray = {(config.CloseToTray ? "on" : "off")}");
        sb.AppendLine("# When you close the main window, keep QuickMail running in the notification");
        sb.AppendLine("# area (system tray) instead of exiting, so new-mail notifications keep arriving.");
        sb.AppendLine("# Restore it from the tray icon or a notification. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"StartMinimizedAtSignIn = {(config.StartMinimizedAtSignIn ? "on" : "off")}");
        sb.AppendLine("# When Windows starts QuickMail as you sign in, start without opening the window:");
        sb.AppendLine("# in the notification area if CloseToTray is on, otherwise minimized on the");
        sb.AppendLine("# taskbar. Whether it starts at sign-in is set in Settings > Startup, and lives");
        sb.AppendLine("# in Windows' startup apps list rather than in this file. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"TrayHintShown = {(config.TrayHintShown ? "on" : "off")}");
        sb.AppendLine("# Whether the one-time 'still running in the notification area' hint has been");
        sb.AppendLine("# shown. Maintained automatically. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"LogFormat = {config.LogFormat}");
        sb.AppendLine("# How log lines are formatted.");
        sb.AppendLine("# actionFirst: message then timestamp — easier to scan with a screen reader.");
        sb.AppendLine("# timeFirst: timestamp then message (historical format).");
        sb.AppendLine("# Values: actionFirst, timeFirst.");
        sb.AppendLine();

        sb.AppendLine($"EnableLogging = {(config.EnableLogging ? "on" : "off")}");
        sb.AppendLine("# Write log entries to quickmail.log. When off, no log file is written.");
        sb.AppendLine("# If QuickMail was launched with /debug, this setting is ignored and logging always runs.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AllowSettingsTransfer = {(config.AllowSettingsTransfer ? "on" : "off")}");
        sb.AppendLine("# Offer File > Export Settings and File > Import Settings, for moving your settings to");
        sb.AppendLine("# another computer. Default off. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"ConnectionDiagnostics = {(config.ConnectionDiagnostics ? "on" : "off")}");
        sb.AppendLine("# Record connection diagnostics to connection.log and add Connection Diagnostics");
        sb.AppendLine("# to the Help menu. Turn this on when investigating connection or account-status");
        sb.AppendLine("# problems, then reproduce the issue. Takes effect immediately. Default off.");
        sb.AppendLine("# The journal records account labels (which may be email addresses), server host");
        sb.AppendLine("# names and IP addresses. It never records passwords, tokens or message content.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"NvdaTypingFix = {(config.NvdaTypingFix ? "on" : "off")}");
        sb.AppendLine("# Make the space bar in text fields reach screen readers as a typed character, so");
        sb.AppendLine("# typed-word echo speaks each word as you type (issue #300). Takes effect immediately.");
        sb.AppendLine("# Default off. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"TutorialCompleted = {(config.TutorialCompleted ? "on" : "off")}");
        sb.AppendLine("# Whether the first-run keyboard tutorial has been completed.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"DesktopShortcutPrompted = {(config.DesktopShortcutPrompted ? "on" : "off")}");
        sb.AppendLine("# Whether the one-time desktop shortcut offer has been shown (installed copies only).");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AutoUpdate = {(config.AutoUpdate ? "on" : "off")}");
        sb.AppendLine("# Download and install updates automatically (installed copies).");
        sb.AppendLine("# When off, the Help menu still reports available updates but nothing is");
        sb.AppendLine("# downloaded or installed. Takes effect the next time QuickMail starts.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"ShowUpdateInstalledAlerts = {(config.ShowUpdateInstalledAlerts ? "on" : "off")}");
        sb.AppendLine("# Show a dialog on the first launch after an update has been installed.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"LastRunVersion = {config.LastRunVersion}");
        sb.AppendLine("# The app version recorded on the previous run. Maintained automatically;");
        sb.AppendLine("# used to detect that an update was applied.");
        sb.AppendLine();

        sb.AppendLine($"NativeArmNoticeVersion = {config.NativeArmNoticeVersion}");
        sb.AppendLine("# The version for which the \"a native ARM build is available\" notice was");
        sb.AppendLine("# announced. Maintained automatically; only used on ARM devices running the");
        sb.AppendLine("# regular build. Clear it to hear the notice again.");
        sb.AppendLine();

        sb.AppendLine($"DefaultComposeMode = {config.DefaultComposeMode switch
        {
            Models.ComposeMode.Markdown => "markdown",
            Models.ComposeMode.Html     => "html",
            _                           => "plain",
        }}");
        sb.AppendLine("# Editing mode new compose windows start in.");
        sb.AppendLine("# Drafts reopen in the mode they were saved in; templates in plain text.");
        sb.AppendLine("# Values: plain, markdown, html.");
        sb.AppendLine();

        sb.AppendLine($"ReplyInOriginalFormat = {(config.ReplyInOriginalFormat ? "on" : "off")}");
        sb.AppendLine("# Replies follow the original message's format, whatever DefaultComposeMode says.");
        sb.AppendLine("# A reply to an HTML message opens in HTML, quoting the original as a quote block");
        sb.AppendLine("# instead of lines starting \"> \". A reply to a plain-text message opens in plain");
        sb.AppendLine("# text (Markdown if that is the default). Off, replies use DefaultComposeMode.");
        sb.AppendLine("# Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"CheckSpellingAsYouType = {(config.CheckSpellingAsYouType ? "on" : "off")}");
        sb.AppendLine("# Spell-check compose text in the background as it is typed or pasted. Off, spell");
        sb.AppendLine("# checking starts only when Check Spelling (F7) or Next/Previous Misspelling");
        sb.AppendLine("# (Ctrl+F7/Ctrl+Shift+F7) is used in that message. Turn off if the compose window");
        sb.AppendLine("# stalls after pasting long text. Values: on, off. Default on.");
        sb.AppendLine();

        sb.AppendLine($"NewMessageEditor = {(config.UseNewEditor ? "on" : "off")}");
        sb.AppendLine("# Use the new message editor for the body of every message. Turn off to go back to");
        sb.AppendLine("# the previous editor. Applies to messages opened afterwards.");
        sb.AppendLine("# Values: on, off. Default on.");
        sb.AppendLine();

        sb.AppendLine($"ConfirmBeforeSend = {(config.ConfirmBeforeSend ? "on" : "off")}");
        sb.AppendLine("# Ask before sending or queuing a message.");
        sb.AppendLine();
        sb.AppendLine($"SuggestAddresses = {(config.SuggestAddresses ? "on" : "off")}");
        sb.AppendLine("# Suggest addresses as you type in To, Cc, Bcc and Invite. Off, no suggestions appear at all,");
        sb.AppendLine("# whatever the next two say. Values: on, off. Default on.");
        sb.AppendLine($"SuggestFromAddressBook = {(config.SuggestFromAddressBook ? "on" : "off")}");
        sb.AppendLine("# Suggest contacts and groups from your address book. Values: on, off. Default on.");
        sb.AppendLine($"SuggestPeopleEmailed = {(config.SuggestPeopleEmailed ? "on" : "off")}");
        sb.AppendLine("# Suggest people you have sent to (see RememberRecipients). Values: on, off. Default on.");
        sb.AppendLine($"RememberRecipients = {(config.RememberRecipients ? "on" : "off")}");
        sb.AppendLine("# Remember the people you send to, so they can be suggested. Kept apart from the address");
        sb.AppendLine("# book, on this computer only. Values: on, off. Default off.");
        sb.AppendLine();
        sb.AppendLine($"AutoSaveDrafts = {(config.AutoSaveDrafts ? "on" : "off")}");
        sb.AppendLine("# Automatically save the message as a draft while composing.");
        sb.AppendLine("# Auto-save is quiet: success shows in the compose status row without an announcement;");
        sb.AppendLine("# a failure is announced once. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"AutoSaveIntervalSeconds = {Math.Clamp(config.AutoSaveIntervalSeconds, 30, 600)}");
        sb.AppendLine("# Seconds between automatic draft saves. Values: 30-600.");
        sb.AppendLine();

        sb.AppendLine($"AnnounceFlagStatus = {(config.AnnounceFlagStatus ? "on" : "off")}");
        sb.AppendLine("# Include flag name when announcing a flagged message during navigation. Values: on, off.");
        sb.AppendLine();

        sb.AppendLine($"DefaultFlagId = {config.DefaultFlagId}");
        sb.AppendLine("# The flag applied by K (toggle default flag).");
        sb.AppendLine("# Default is the built-in flag (00000000-0000-0000-0000-000000000001).");
        sb.AppendLine();

        // ── Calendar ──────────────────────────────────────────────────────────────

        sb.AppendLine($"ShowDeclinedEvents = {(config.ShowDeclinedEvents ? "on" : "off")}");
        sb.AppendLine("# Whether declined calendar events appear in the calendar list.");
        sb.AppendLine($"CalendarPaneOpen = {(config.CalendarPaneOpen ? "on" : "off")}");
        sb.AppendLine("# Whether the calendar pane was open when the app last closed.");
        if (!string.IsNullOrEmpty(config.DefaultCalendarSource))
        {
            sb.AppendLine($"DefaultCalendarSource = {config.DefaultCalendarSource}");
            sb.AppendLine("# The calendar new appointments are created on by default. Set it from the");
            sb.AppendLine("# folder tree: select a calendar, open its context menu, and choose");
            sb.AppendLine("# \"Use as Default Calendar for New Appointments\". Remove this line to go");
            sb.AppendLine("# back to the local calendar.");
        }
        if (!string.IsNullOrWhiteSpace(config.FolderTreeOrder))
        {
            sb.AppendLine($"FolderTreeOrder = {config.FolderTreeOrder}");
            sb.AppendLine("# The order of the folder tree's top level: calendar, favorites, views and");
            sb.AppendLine("# allmail, and one \"account\" for each account, in the order of the accounts.");
            sb.AppendLine("# Arrange it in the folder tree with Alt+Up, Alt+Down, Alt+Home and Alt+End.");
            sb.AppendLine("# Remove this line to go back to the default order.");
        }
        sb.AppendLine();

        // ── Startup (#516) ───────────────────────────────────────────────────────
        // Parsed under [global], so these must stay above the [windowing] header — see the note
        // below. Written unconditionally (even when empty) so the file documents the settings and
        // shows a user where to look; empty StartupFolder means All Mail.
        sb.AppendLine($"StartupFolder = {config.StartupFolder}");
        sb.AppendLine("# The folder QuickMail opens in. Empty means All Mail.");
        sb.AppendLine("# Set it from the folder tree's context menu (\"Set as Startup Folder\") or");
        sb.AppendLine("# under File > Settings > Startup. A virtual folder is stored by name, e.g.");
        sb.AppendLine("# AllInboxes; a real folder is stored as its server name plus the account");
        sb.AppendLine("# below. A folder that no longer exists falls back to All Mail at launch.");
        sb.AppendLine();

        sb.AppendLine($"StartupFolderAccount = {config.StartupFolderAccount}");
        sb.AppendLine("# The account owning StartupFolder, when it names a real folder.");
        sb.AppendLine("# Empty when StartupFolder is a virtual folder such as AllInboxes.");
        sb.AppendLine();

        sb.AppendLine($"StartupFolderLabel = {config.StartupFolderLabel}");
        sb.AppendLine("# Display name for the startup folder, shown in Settings. Cosmetic only —");
        sb.AppendLine("# stored because Microsoft 365 folder names are opaque server ids.");
        sb.AppendLine();

        sb.AppendLine($"StartupSyncScope = {config.StartupSyncScope}");
        sb.AppendLine("# How much mail to sync at launch.");
        sb.AppendLine("# Values: startupFolder (default) syncs only the folders your startup folder");
        sb.AppendLine("#   covers; inboxes syncs every account's Inbox; all syncs every folder.");
        sb.AppendLine("# New-mail notifications are unaffected by this setting — inboxes are always");
        sb.AppendLine("# watched. Other folders are caught up by the periodic check; if");
        sb.AppendLine("# MailSyncPollMinutes is 0 (off), they are only synced when you open them.");
        sb.AppendLine();

        // ── [windowing] ──────────────────────────────────────────────────────────
        // NOTE: ShowDeclinedEvents and CalendarPaneOpen above are parsed under the [global]
        // section (see ParseFile) — they must stay above this header. They were previously
        // written after it by mistake, so both settings were silently dropped back to their
        // default (off) on the very next load, regardless of what the user configured.
        // The Startup block immediately above is [global] too, for the same reason.

        sb.AppendLine("[windowing]");
        sb.AppendLine();

        var modeStr = config.Windowing.MessageOpenMode switch
        {
            Models.MessageOpenMode.Tab    => "tab",
            Models.MessageOpenMode.Window => "window",
            _                             => "readingPane",
        };
        sb.AppendLine($"MessageOpenMode = {modeStr}");
        sb.AppendLine("# Where Enter / click on a message opens it.");
        sb.AppendLine("# Values: readingPane (default), tab, window.");
        sb.AppendLine();

        // ── [account:guid] overrides ─────────────────────────────────────────────

        foreach (var (guid, ovr) in config.Accounts)
        {
            sb.AppendLine($"[account:{guid}]");
            sb.AppendLine("# Per-account overrides. Remove this section to use global defaults.");
            sb.AppendLine();

            if (ovr.PreviewLines.HasValue)
            {
                sb.AppendLine($"PreviewLines = {ovr.PreviewLines.Value}");
                sb.AppendLine("# Override preview lines for this account. Remove to use global setting.");
                sb.AppendLine();
            }

            if (!string.IsNullOrEmpty(ovr.LastMoveFolder))
            {
                sb.AppendLine($"LastMoveFolder = {ovr.LastMoveFolder}");
                sb.AppendLine("# The folder this account's messages were last moved to. The Move to Folder");
                sb.AppendLine("# picker opens here. Remembered automatically; remove to forget it.");
                sb.AppendLine("# On Microsoft 365 accounts this is the server's folder id, not a name, so it");
                sb.AppendLine("# is not readable — it is still safe to delete the line.");
                sb.AppendLine();
            }

            if (!string.IsNullOrEmpty(ovr.LastCopyFolder))
            {
                sb.AppendLine($"LastCopyFolder = {ovr.LastCopyFolder}");
                sb.AppendLine("# The same for Copy to Folder.");
                sb.AppendLine();
            }

            if (ovr.RecentFolders.Count > 0)
            {
                foreach (var recent in ovr.RecentFolders.Take(ConfigModel.RecentFolderLimit))
                    sb.AppendLine($"RecentFolder = {FormatRecentFolder(recent)}");
                sb.AppendLine("# Folders this account's messages were recently moved or copied to, newest");
                sb.AppendLine("# first, offered on the Move to Folder and Copy to Folder submenus.");
                sb.AppendLine("# Remembered automatically; remove a line to forget that folder.");
                sb.AppendLine();
            }
        }

        // ── [google] ───────────────────────────────────────────────────────────────
        // Only written when credentials are present, so the default config stays clean.
        if (!string.IsNullOrEmpty(config.GoogleClientId) || !string.IsNullOrEmpty(config.GoogleClientSecret))
        {
            sb.AppendLine("[google]");
            sb.AppendLine("# Google OAuth credentials from Google Cloud Console.");
            sb.AppendLine("# Required to use Google OAuth (Gmail) accounts.");
            sb.AppendLine("# Never commit this file to source control.");
            sb.AppendLine();
            if (!string.IsNullOrEmpty(config.GoogleClientId))
                sb.AppendLine($"GoogleClientId = {config.GoogleClientId}");
            if (!string.IsNullOrEmpty(config.GoogleClientSecret))
                sb.AppendLine($"GoogleClientSecret = {config.GoogleClientSecret}");
            sb.AppendLine();
        }

        // ── [sounds.<scheme>] ──────────────────────────────────────────────────────
        // A built-in scheme lists only what the person changed; an event not listed plays its shipped
        // sound. A scheme of the person's own lists every event; one not listed plays nothing.
        foreach (var scheme in config.SoundSchemes.Values)
        {
            var isOwn = SoundCatalog.IsUserSchemeId(scheme.Id);
            if (scheme.Events.Count == 0 && !isOwn) continue;
            sb.AppendLine($"[sounds.{scheme.Id}]");
            if (scheme.IsBuiltIn)
            {
                sb.AppendLine($"# Changes to the {scheme.Name} sound scheme. Values: none, builtin:<name>,");
                sb.AppendLine($"# builtin:<pack>/<name>, custom:<file in the sounds\\{SoundCatalog.SchemeFolderName(scheme.Id)} folder>.");
            }
            else if (isOwn)
            {
                sb.AppendLine("# A sound scheme of your own. An event not listed plays no sound.");
                sb.AppendLine($"Name = {scheme.Name}");
                if (scheme.Author is not null) sb.AppendLine($"Author = {scheme.Author}");
                if (scheme.License is not null) sb.AppendLine($"License = {scheme.License}");
                if (scheme.Description is not null) sb.AppendLine($"Description = {scheme.Description}");
                if (scheme.GalleryOrigin is { } origin)
                {
                    sb.AppendLine("# Where it came from in the sound scheme gallery, so the gallery can offer updates.");
                    sb.AppendLine($"GalleryId = {origin.Id}");
                    sb.AppendLine($"GallerySha256 = {origin.Sha256}");
                    if (scheme.GalleryBaseline is { Count: > 0 } baseline)
                    {
                        sb.AppendLine("# The gallery version's sounds, so an update keeps the events you change.");
                        sb.AppendLine($"{GallerySoundSha256Key} = {origin.Sha256}");
                        foreach (var (eventKey, sound) in baseline)
                            sb.AppendLine($"{GallerySoundPrefix}{eventKey} = {sound}");
                    }
                }
            }
            sb.AppendLine();
            foreach (var (name, value) in scheme.Events)
                sb.AppendLine($"{name} = {value}");
            sb.AppendLine();
        }

        // ── [features] ─────────────────────────────────────────────────────────────
        // Only written when at least one flag has been set, so the default config stays clean.
        if (config.Features.Count > 0)
        {
            sb.AppendLine("[features]");
            sb.AppendLine("# Experimental feature flags. Values: true, false.");
            sb.AppendLine();
            foreach (var (name, value) in config.Features)
                sb.AppendLine($"{name} = {value}");
            sb.AppendLine();
        }

        return sb.ToString();
    }
}
