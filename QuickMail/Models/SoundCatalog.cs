using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Resources;

namespace QuickMail.Models;

/// <summary>Something that happens in QuickMail that can have a sound (issue #912).</summary>
public enum SoundEvent
{
    MessageSent,
    MessageQueued,
    SendFailed,
    NewMail,
    WatchedMail,
    ActionFailed,
    ConnectionLost,
    ConnectionRestored,
    CalendarReminder,
    MessageDeleted,
    MessageArchived,
    MessageMoved,
    TrashEmptied,

    /// <summary>Up or Home at the top of the message list, or Down or End at the bottom (#923).</summary>
    ListEnd,

    /// <summary>A rule set to the default sound matched new mail (#932). Played through <c>PlayRule</c>, not <c>Play</c>.</summary>
    RuleMatched,

    /// <summary>The address suggestion list appeared below a To, Cc, Bcc or Invite field while typing.</summary>
    AddressSuggestions,

    /// <summary>An address from the suggestion list went into the field: by Tab, Enter or a click.</summary>
    AddressInserted,
}

/// <summary>Why a sound is playing, which decides what can hold it back.</summary>
public enum SoundOrigin
{
    /// <summary>Answers something the person just did, so it plays even in a presentation.</summary>
    Direct,

    /// <summary>Happened on its own, so it stays quiet during a presentation or full-screen use.</summary>
    Background,

    /// <summary>Background, and gives way to a rule sound for the same mail.</summary>
    Arrival,

    /// <summary>A rule's own sound. Background, and holds back the arrival sound that follows it.</summary>
    Rule,

    /// <summary>
    /// Answers a key press while moving around (#923), so it plays even in a presentation, as Direct
    /// does. A second press a moment later cues again rather than being dropped as a repeat. It is
    /// played with <c>ISoundService.TryPlayNow</c>, which refuses while anything is playing or
    /// waiting, so the caller can say it in words instead: late, it would answer a key press already gone.
    /// </summary>
    Navigation,
}

/// <summary>One event's place in Settings and config.ini.</summary>
/// <param name="Event">The event.</param>
/// <param name="ConfigKey">Its key in the [sounds] section of config.ini.</param>
/// <param name="BuiltInSound">The built-in sound it uses unless the person chooses another.</param>
/// <param name="Origin">Why it plays.</param>
/// <param name="ShipsSilent">
/// The built-in schemes start it at None, so it plays only once the person chooses its sound. Its
/// built-in sound is still the one offered for it, and still stands in for a custom file that's gone.
/// </param>
public sealed record SoundEventInfo(
    SoundEvent Event, string ConfigKey, string BuiltInSound, SoundOrigin Origin, bool ShipsSilent = false)
{
    /// <summary>What Settings calls it, in the UI language. Read when shown, never stored.</summary>
    public string Label => SoundCatalog.EventLabel(Event);
}

/// <summary>A tone of built-in sound: a folder of WAVs. A screen reader reads the item from <see cref="ToString"/>.</summary>
/// <param name="Id">Its folder under Sounds/BuiltIn, and the id of the built-in scheme that uses it.</param>
public sealed record SoundPack(string Id)
{
    /// <summary>What Settings calls it, in the UI language. Read when shown, never stored.</summary>
    public string Label => SoundCatalog.PackLabel(Id);

    public override string ToString() => Label;
}

/// <summary>Every sound event and every built-in sound.</summary>
public static class SoundCatalog
{
    /// <summary>The sound a new rule starts with.</summary>
    public const string DefaultRuleSound = "matched";

    /// <summary>The pack, and built-in scheme, used until someone chooses another, or if config.ini names one this build doesn't have.</summary>
    public const string DefaultPack = "glass";

    /// <summary>The id of every scheme of the person's own starts with this, then a GUID (#932).</summary>
    public const string UserSchemePrefix = "user-";

    /// <summary>The longest name a scheme of the person's own may have.</summary>
    public const int MaxSchemeNameLength = 60;

    /// <summary>Every pack has every sound, with the same melody; only the tone differs. Each is also a built-in scheme.</summary>
    public static readonly IReadOnlyList<SoundPack> Packs =
    [
        new("glass"),
        new("softbell"),
        new("wood"),
    ];

    /// <summary>
    /// The folder under the profile that holds custom sounds: a rule's own files directly in it, and
    /// each scheme's in a folder of its own inside it (<see cref="SchemeFolderName"/>, #948).
    /// </summary>
    public const string CustomFolderName = "sounds";

    /// <summary>The largest custom sound accepted, whether chosen in Settings or arriving in a settings file.</summary>
    public const long MaxCustomFileBytes = 5L * 1024 * 1024;

    /// <summary>The most custom sound files a settings file can bring in. Each is a file on disk, so it needs its own limit.</summary>
    public const int MaxCustomFilesInImport = 100;

    /// <summary>The longest any sound may play.</summary>
    public static readonly TimeSpan MaxCustomSoundLength = TimeSpan.FromSeconds(30);

    public static readonly IReadOnlyList<SoundEventInfo> Events =
    [
        new(SoundEvent.MessageSent,            "MessageSent",        "sent",           SoundOrigin.Direct),
        new(SoundEvent.MessageQueued,          "MessageQueued",      "queued",         SoundOrigin.Direct),
        new(SoundEvent.SendFailed,             "SendFailed",         "failed",         SoundOrigin.Direct),
        new(SoundEvent.NewMail,                "NewMail",            "arrived",        SoundOrigin.Arrival),
        new(SoundEvent.WatchedMail,            "WatchedMail",        "attention",      SoundOrigin.Arrival),
        new(SoundEvent.ActionFailed,           "ActionFailed",       "error",          SoundOrigin.Direct),
        new(SoundEvent.ConnectionLost,         "ConnectionLost",     "disconnected",   SoundOrigin.Background),
        new(SoundEvent.ConnectionRestored,     "ConnectionRestored", "connected",      SoundOrigin.Background),
        new(SoundEvent.CalendarReminder,       "CalendarReminder",   "reminder",       SoundOrigin.Background),
        new(SoundEvent.MessageDeleted,         "MessageDeleted",     "removed",        SoundOrigin.Direct),
        new(SoundEvent.MessageArchived,        "MessageArchived",    "filed",          SoundOrigin.Direct),
        new(SoundEvent.MessageMoved,           "MessageMoved",       "moved",          SoundOrigin.Direct),
        new(SoundEvent.TrashEmptied,           "TrashEmptied",       "emptied",        SoundOrigin.Direct),
        new(SoundEvent.ListEnd,                "ListEnd",            "edge",           SoundOrigin.Navigation),
        new(SoundEvent.RuleMatched,            "RuleMatched",        DefaultRuleSound, SoundOrigin.Rule),
        // Ships silent (#1048): screen readers play their own sound when a suggestion list appears.
        new(SoundEvent.AddressSuggestions,     "AddressSuggestions", "suggest",        SoundOrigin.Navigation, ShipsSilent: true),
        new(SoundEvent.AddressInserted,        "AddressInserted",    "inserted",       SoundOrigin.Navigation),
    ];

    /// <summary>
    /// The events QuickMail 0.8.71 didn't have. It was the last to add gallery schemes without recording
    /// the gallery version's sounds (#971), so a scheme it added can't have chosen a sound for one of
    /// these: a None stored for one is only Settings filling the event in, and a gallery update treats
    /// the event as missing from the copy. Never grows: every later event is judged by the recorded sounds.
    /// </summary>
    public static readonly IReadOnlySet<string> EventsNewerThanUntrackedSchemes =
        new HashSet<string>(["ListEnd"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Every built-in sound name, one per event.</summary>
    public static readonly IReadOnlyList<string> BuiltInSounds = [.. Events.Select(e => e.BuiltInSound).Distinct()];

    private static readonly Dictionary<SoundEvent, SoundEventInfo> ByEvent = Events.ToDictionary(e => e.Event);

    public static SoundEventInfo Info(SoundEvent e) => ByEvent[e];

    /// <summary>What a built-in scheme plays for an event as it ships: its built-in sound, or None for one that ships silent.</summary>
    public static SoundRef Shipped(SoundEventInfo info) =>
        info.ShipsSilent ? SoundRef.None : SoundRef.BuiltIn(info.BuiltInSound);

    /// <summary>Identifies a message between the rule that sounded for it and the new-mail sound.</summary>
    public static string MessageKey(Guid accountId, string messageId) => $"{accountId:N}|{messageId}";

    /// <summary>
    /// What Settings calls a built-in sound, in the UI language: "arrived" is "Arrived". A name this
    /// build doesn't know (from a newer QuickMail's config.ini) is shown capitalized, as it always was.
    /// </summary>
    public static string BuiltInLabel(string name) => name switch
    {
        "sent"         => Strings.SoundCatalog_SoundSent,
        "queued"       => Strings.SoundCatalog_SoundQueued,
        "failed"       => Strings.SoundCatalog_SoundFailed,
        "arrived"      => Strings.SoundCatalog_SoundArrived,
        "attention"    => Strings.SoundCatalog_SoundAttention,
        "error"        => Strings.SoundCatalog_SoundError,
        "disconnected" => Strings.SoundCatalog_SoundDisconnected,
        "connected"    => Strings.SoundCatalog_SoundConnected,
        "reminder"     => Strings.SoundCatalog_SoundReminder,
        "removed"      => Strings.SoundCatalog_SoundRemoved,
        "filed"        => Strings.SoundCatalog_SoundFiled,
        "moved"        => Strings.SoundCatalog_SoundMoved,
        "emptied"      => Strings.SoundCatalog_SoundEmptied,
        "edge"         => Strings.SoundCatalog_SoundEdge,
        "matched"      => Strings.SoundCatalog_SoundMatched,
        "suggest"      => Strings.SoundCatalog_SoundSuggest,
        "inserted"     => Strings.SoundCatalog_SoundInserted,
        _ => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..],
    };

    /// <summary>What Settings calls an event, in the UI language.</summary>
    public static string EventLabel(SoundEvent e) => e switch
    {
        SoundEvent.MessageSent        => Strings.SoundCatalog_EventMessageSent,
        SoundEvent.MessageQueued      => Strings.SoundCatalog_EventMessageQueued,
        SoundEvent.SendFailed         => Strings.SoundCatalog_EventSendFailed,
        SoundEvent.NewMail            => Strings.SoundCatalog_EventNewMail,
        SoundEvent.WatchedMail        => Strings.SoundCatalog_EventWatchedMail,
        SoundEvent.ActionFailed       => Strings.SoundCatalog_EventActionFailed,
        SoundEvent.ConnectionLost     => Strings.SoundCatalog_EventConnectionLost,
        SoundEvent.ConnectionRestored => Strings.SoundCatalog_EventConnectionRestored,
        SoundEvent.CalendarReminder   => Strings.SoundCatalog_EventCalendarReminder,
        SoundEvent.MessageDeleted     => Strings.SoundCatalog_EventMessageDeleted,
        SoundEvent.MessageArchived    => Strings.SoundCatalog_EventMessageArchived,
        SoundEvent.MessageMoved       => Strings.SoundCatalog_EventMessageMoved,
        SoundEvent.TrashEmptied       => Strings.SoundCatalog_EventTrashEmptied,
        SoundEvent.ListEnd            => Strings.SoundCatalog_EventListEnd,
        SoundEvent.RuleMatched        => Strings.SoundCatalog_EventRuleMatched,
        SoundEvent.AddressSuggestions => Strings.SoundCatalog_EventAddressSuggestions,
        SoundEvent.AddressInserted    => Strings.SoundCatalog_EventAddressInserted,
        _ => e.ToString(),
    };

    /// <summary>A rule's "default sound": the unqualified built-in rule sound, which is what every rule stored before #932.</summary>
    public static bool IsDefaultRuleSound(SoundRef sound) =>
        sound.Kind == SoundRefKind.BuiltIn && sound.Pack is null && sound.Name == DefaultRuleSound;

    /// <summary>What Settings calls a pack, in the UI language, or its id if this build doesn't have it.</summary>
    public static string PackLabel(string id) =>
        PackLabelKeys.TryGetValue(id, out var key) ? Strings.ResourceManager.GetString(key, Strings.Culture) ?? id : id;

    /// <summary>
    /// A pack's name in English, or its id if this build doesn't have it: what goes into files read on
    /// other computers (an exported scheme, the comments in config.ini), whatever language is shown here.
    /// </summary>
    public static string PackEnglishLabel(string id) =>
        PackLabelKeys.TryGetValue(id, out var key)
            ? Strings.ResourceManager.GetString(key, System.Globalization.CultureInfo.InvariantCulture) ?? id
            : id;

    // Each pack's id and the Strings key of its name: the one list both names come from.
    private static readonly Dictionary<string, string> PackLabelKeys = new(StringComparer.Ordinal)
    {
        ["glass"]    = nameof(Strings.SoundCatalog_PackGlass),
        ["softbell"] = nameof(Strings.SoundCatalog_PackSoftBell),
        ["wood"]     = nameof(Strings.SoundCatalog_PackWood),
    };

    public static bool IsBuiltInSchemeId(string? id) => Packs.Any(p => p.Id == id);

    public static bool IsUserSchemeId(string? id) =>
        id is not null && id.StartsWith(UserSchemePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>A new id for a scheme of the person's own.</summary>
    public static string NewUserSchemeId() => UserSchemePrefix + Guid.NewGuid().ToString("N");

    /// <summary>The longest scheme id that gets a folder of its own; a real one is 37 characters.</summary>
    private const int MaxSchemeFolderNameLength = 64;

    /// <summary>
    /// The name of a scheme's own folder of sound files, under the sounds folder (#948): its id, in
    /// lowercase, since an id is stable through a rename and a name can hold characters a folder
    /// can't. Null for an id that can't safely be a folder name: one from a newer QuickMail, or a
    /// hand edit such as <c>user-..\x</c>. A scheme with no folder has no files of its own, so its
    /// custom sounds play as missing.
    /// </summary>
    public static string? SchemeFolderName(string? schemeId)
    {
        if (IsBuiltInSchemeId(schemeId)) return schemeId;
        if (!IsUserSchemeId(schemeId) || schemeId!.Length > MaxSchemeFolderNameLength
            || schemeId.Length == UserSchemePrefix.Length) return null;
        foreach (var c in schemeId)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '-')) return null;
        }
        return schemeId.ToLowerInvariant();
    }

    /// <summary>A built-in scheme as it ships, with nothing changed.</summary>
    public static SoundScheme BuiltInScheme(string packId) =>
        new(packId, PackLabel(packId), isBuiltIn: true, pack: packId);

    /// <summary>
    /// The scheme in use: the one config.ini names, with whatever is stored for it. An id this build
    /// doesn't know, from a newer QuickMail or a scheme since deleted, plays as Glass.
    /// </summary>
    public static SoundScheme ActiveScheme(ConfigModel config)
    {
        var id = config.SoundSchemeId;
        if (IsBuiltInSchemeId(id))
            return config.SoundSchemes.TryGetValue(id, out var stored) ? stored : BuiltInScheme(id);
        if (IsUserSchemeId(id) && config.SoundSchemes.TryGetValue(id, out var own))
            return own;
        return config.SoundSchemes.TryGetValue(DefaultPack, out var glass) ? glass : BuiltInScheme(DefaultPack);
    }

    /// <summary>
    /// What an event plays in a scheme. In a built-in scheme: the person's choice if a valid one is
    /// stored, else the event's built-in sound. In a scheme of the person's own: the stored choice,
    /// else nothing, since a new scheme starts silent. An unreadable stored value falls back the same way.
    /// </summary>
    public static SoundRef Resolve(SoundEvent e, SoundScheme scheme)
    {
        var info = Info(e);
        if (scheme.Events.TryGetValue(info.ConfigKey, out var value) && SoundRef.TryParse(value, out var chosen))
            return chosen;
        return scheme.IsBuiltIn ? Shipped(info) : SoundRef.None;
    }

    /// <summary>
    /// The pack a built-in sound plays in: its own if it names one, else the scheme's, else Glass,
    /// which is where a scheme of the person's own plays an unqualified built-in sound.
    /// </summary>
    public static string PackFor(SoundRef sound, SoundScheme? scheme) =>
        sound.Pack ?? scheme?.Pack ?? DefaultPack;
}
