using System;
using System.Collections.Generic;
using System.Linq;
using S = QuickMail.Resources.Strings;

namespace QuickMail.Models;

/// <summary>The kind of list row a spoken field layout applies to.</summary>
public enum RowKind
{
    /// <summary>An individual message row (flat list and the level-2 nodes of all three trees).</summary>
    Message,

    /// <summary>A conversation group header in the Conversations tree.</summary>
    Conversation,

    /// <summary>A sender group header in the From tree and the To tree.</summary>
    SenderGroup,
}

/// <summary>
/// How a state (boolean) field speaks. A field that should never speak is simply
/// disabled in the layout — there is deliberately no <c>Never</c> member here.
/// </summary>
public enum SpeakMode
{
    /// <summary>Speak the "true" word only when the state is true; stay silent otherwise.</summary>
    WhenTrue,

    /// <summary>Speak the "true" word or the "false" word, whichever applies.</summary>
    Always,
}

/// <summary>How a field's bound value is turned into spoken text.</summary>
public enum RowFieldFormat
{
    /// <summary>A string. Skipped entirely when null or whitespace.</summary>
    Text,

    /// <summary>A bool. Governed by <see cref="SpeakMode"/> and the true/false words.</summary>
    State,

    /// <summary>An int message count, spoken as "1 message" / "3 messages".</summary>
    Count,

    /// <summary>An int unread count, spoken as "2 unread". Silent at zero (#800).</summary>
    UnreadCount,

    /// <summary>An <see cref="UnreadTally"/>, spoken as "2 of 5 unread". Silent at zero (#800).</summary>
    UnreadOfTotal,
}

/// <summary>
/// One field that may appear in a row's spoken string.
/// </summary>
/// <remarks>
/// The words are looked up in the UI language each time they are read (#1313), never kept as
/// text: the catalog is built once, possibly before the language is applied, and
/// <c>rowlayout.json</c> stores only ids and the user's own words.
/// </remarks>
/// <param name="Id">Stable identifier persisted in <c>rowlayout.json</c>. Never rename one of these.</param>
/// <param name="Name">The label shown in the Message List Fields chooser (<see cref="DisplayName"/>).</param>
/// <param name="Label">
/// The prefix spoken when "Speak field labels" is on (<see cref="SpokenLabel"/>). Applies to
/// <see cref="RowFieldFormat.Text"/> fields only — state and count fields already say what they
/// are ("unread", "3 messages"), so labelling them produces "Unread: unread".
/// </param>
/// <param name="BindingPath">Property path on the row's item, bound positionally by RowSpeech.</param>
/// <param name="Format">How the bound value becomes text.</param>
/// <param name="True">State fields: the word spoken when the state is true (<see cref="TrueWord"/>).</param>
/// <param name="False">
/// State fields under <see cref="SpeakMode.Always"/>: the word spoken when the state is false
/// (<see cref="FalseWord"/>). Null means the field stays silent when false even in Always mode.
/// </param>
public sealed record RowFieldDef(
    string Id,
    Func<string> Name,
    Func<string> Label,
    string BindingPath,
    RowFieldFormat Format,
    Func<string>? True = null,
    Func<string>? False = null)
{
    /// <summary>True when this field has a <see cref="SpeakMode"/> the user can choose.</summary>
    public bool IsState => Format == RowFieldFormat.State;

    /// <summary>The field's name in the Message List Fields chooser, in the UI language.</summary>
    public string DisplayName => Name();

    /// <summary>The label said before a text field's value while labels are on, in the UI language.</summary>
    public string SpokenLabel => Label();

    /// <summary>A state field's word for true, in the UI language; null for other fields.</summary>
    public string? TrueWord => True?.Invoke();

    /// <summary>A state field's word for false, in the UI language; null when it has none.</summary>
    public string? FalseWord => False?.Invoke();
}

/// <summary>
/// The single source of truth for every field that can appear in a list row's spoken string.
/// Nothing else in the app may define a row field: the chooser UI, the binding superset installed
/// by <c>Views.RowSpeech</c>, and <c>Helpers.RowSpeechBuilder</c> all read from here.
/// </summary>
public static class RowFieldCatalog
{
    // ── Message rows ─────────────────────────────────────────────────────────
    //
    // Canonical order below is the BINDING order (the order RowSpeech adds bindings to the
    // MultiBinding and therefore the order values arrive in the converter). It is NOT the
    // default spoken order — see DefaultLayout. Append new fields at the END of this list.

    private static readonly RowFieldDef[] MessageFields =
    [
        new("flag",        () => S.RowFieldsVm_FieldFlag,        () => S.RowField_LabelFlag,        "FlagLabel",       RowFieldFormat.Text),
        // One word for four states, by priority: replied > forwarded > unread > read. Off by
        // default since #558 — it cannot say "unread but not read" (it is Text, so it has no
        // SpeakMode), and its priority chain hides unread on a replied or forwarded message.
        // The three fields below say the same things separately and each carry a SpeakMode.
        new("status",      () => S.RowFieldsVm_FieldStatus,      () => S.RowField_LabelStatus,      "ReadStatusLabel", RowFieldFormat.Text),
        new("attachments", () => S.RowFieldsVm_FieldAttachments, () => S.RowField_LabelAttachments, "HasAttachments",  RowFieldFormat.State,
            () => S.RowField_WordAttachments),
        new("from",        () => S.RowFieldsVm_FieldFrom,        () => S.RowField_LabelFrom,        "From",            RowFieldFormat.Text),
        new("subject",     () => S.RowFieldsVm_FieldSubject,     () => S.RowField_LabelSubject,     "SubjectDisplay",  RowFieldFormat.Text),
        new("preview",     () => S.RowFieldsVm_FieldPreview,     () => S.RowField_LabelPreview,     "Preview",         RowFieldFormat.Text),
        new("date",        () => S.RowFieldsVm_FieldDate,        () => S.RowField_LabelDate,        "DateDisplay",     RowFieldFormat.Text),
        new("unread",      () => S.RowFieldsVm_FieldUnread,      () => S.RowField_LabelReadState,   "IsUnread",        RowFieldFormat.State,
            () => S.RowField_WordUnread, () => S.RowField_WordRead),
        new("replied",     () => S.RowFieldsVm_FieldReplied,     () => S.RowField_LabelReplied,     "IsReplied",       RowFieldFormat.State,
            () => S.RowField_WordReplied, () => S.RowField_WordNotReplied),
        new("forwarded",   () => S.RowFieldsVm_FieldForwarded,   () => S.RowField_LabelForwarded,   "IsForwarded",     RowFieldFormat.State,
            () => S.RowField_WordForwarded, () => S.RowField_WordNotForwarded),
        new("to",          () => S.RowFieldsVm_FieldTo,          () => S.RowField_LabelTo,          "To",              RowFieldFormat.Text),
        // Source location for aggregate views (#423). Already account-qualified when the aggregate
        // spans accounts, and stamped empty in single-folder views — so it self-skips there.
        new("folder",      () => S.RowFieldsVm_FieldFolder,      () => S.RowField_LabelFolder,      "FolderDisplayName", RowFieldFormat.Text),
        new("mailinglist", () => S.RowFieldsVm_FieldMailingList, () => S.RowField_LabelMailingList, "IsMailingList",   RowFieldFormat.State,
            () => S.RowField_WordMailingList),
        // Watched-conversation membership. Ships disabled (absent from MessageDefaultOrder), so an
        // existing user's spoken row text is unchanged until they enable it in the fields chooser.
        new("watched",     () => S.RowFieldsVm_FieldWatched,     () => S.RowField_LabelWatched,     "IsWatched",       RowFieldFormat.State,
            () => S.RowField_WordWatched),
    ];

    // ── Conversation group headers ───────────────────────────────────────────

    private static readonly RowFieldDef[] ConversationFields =
    [
        new("subject",   () => S.RowFieldsVm_FieldSubject,   () => S.RowField_LabelSubject, "SubjectDisplay", RowFieldFormat.Text),
        new("count",     () => S.RowFieldsVm_FieldCount,     () => S.RowField_LabelCount,   "Count",          RowFieldFormat.Count),
        new("sender",    () => S.RowFieldsVm_FieldSender,    () => S.RowField_LabelFrom,    "LastSenderName", RowFieldFormat.Text),
        new("flag",      () => S.RowFieldsVm_FieldFlag,      () => S.RowField_LabelFlag,    "FlagLabel",      RowFieldFormat.Text),
        new("hasunread", () => S.RowFieldsVm_FieldHasUnread, () => S.RowField_LabelUnread,  "HasUnread",      RowFieldFormat.State,
            () => S.RowField_WordHasUnread),
        new("preview",   () => S.RowFieldsVm_FieldPreview,   () => S.RowField_LabelPreview, "Preview",        RowFieldFormat.Text),
        new("date",      () => S.RowFieldsVm_FieldDate,      () => S.RowField_LabelDate,    "DateDisplay",    RowFieldFormat.Text),
        // How many are unread, not just whether any are (#800). Off by default (absent from
        // ConversationDefaultOrder), so nobody's spoken row changes until they turn one on.
        new("unreadcount",   () => S.RowFieldsVm_FieldUnreadCount,   () => S.RowField_LabelUnread, "UnreadCount",   RowFieldFormat.UnreadCount),
        new("unreadoftotal", () => S.RowFieldsVm_FieldUnreadOfTotal, () => S.RowField_LabelUnread, "UnreadOfTotal", RowFieldFormat.UnreadOfTotal),
    ];

    // ── Sender / To group headers ────────────────────────────────────────────

    private static readonly RowFieldDef[] SenderGroupFields =
    [
        new("sender",        () => S.RowFieldsVm_FieldSender,        () => S.RowField_LabelFrom,          "SenderName",    RowFieldFormat.Text),
        new("count",         () => S.RowFieldsVm_FieldCount,         () => S.RowField_LabelCount,         "Count",         RowFieldFormat.Count),
        new("flag",          () => S.RowFieldsVm_FieldFlag,          () => S.RowField_LabelFlag,          "FlagLabel",     RowFieldFormat.Text),
        new("hasunread",     () => S.RowFieldsVm_FieldHasUnread,     () => S.RowField_LabelUnread,        "HasUnread",     RowFieldFormat.State,
            () => S.RowField_WordHasUnread),
        new("preview",       () => S.RowFieldsVm_FieldPreview,       () => S.RowField_LabelPreview,       "Preview",       RowFieldFormat.Text),
        new("date",          () => S.RowFieldsVm_FieldDate,          () => S.RowField_LabelDate,          "DateDisplay",   RowFieldFormat.Text),
        new("newestsubject", () => S.RowFieldsVm_FieldNewestSubject, () => S.RowField_LabelNewestSubject, "NewestSubjectDisplay", RowFieldFormat.Text),
        // As on conversation rows (#800), and likewise off by default.
        new("unreadcount",   () => S.RowFieldsVm_FieldUnreadCount,   () => S.RowField_LabelUnread,        "UnreadCount",   RowFieldFormat.UnreadCount),
        new("unreadoftotal", () => S.RowFieldsVm_FieldUnreadOfTotal, () => S.RowField_LabelUnread,        "UnreadOfTotal", RowFieldFormat.UnreadOfTotal),
    ];

    // ── Default spoken order, by id ──────────────────────────────────────────
    //
    // The group orders reproduce the strings the app has always spoken. The message order does
    // too for an unread message, but deliberately no longer does for a read one: #558 reported
    // that the app said "read" on every read row with no way to switch that off, because the
    // combined "status" field owned the wording and, being a Text field, has no SpeakMode.
    //
    // Decomposing it into unread/replied/forwarded — each a State field, each defaulting to
    // "speak only when true" — means an unread row still says "unread" in the same position, a
    // read row says nothing about read state, and a replied-but-unread row says both instead of
    // only "replied". Anyone who wants the old single word turns "status" back on and these off.
    //
    // Only users with no rowlayout.json see this change; Reconcile never re-enables a field a
    // saved layout already covers.

    private static readonly string[] MessageDefaultOrder =
        ["flag", "unread", "replied", "forwarded", "attachments",
         "from", "subject", "preview", "date", "folder"];

    private static readonly string[] ConversationDefaultOrder =
        ["subject", "count", "sender", "flag", "hasunread", "preview", "date"];

    private static readonly string[] SenderGroupDefaultOrder =
        ["sender", "count", "flag", "hasunread", "preview", "date"];

    /// <summary>Every field offered for a row kind, in canonical (binding) order.</summary>
    public static IReadOnlyList<RowFieldDef> For(RowKind kind) => kind switch
    {
        RowKind.Message      => MessageFields,
        RowKind.Conversation => ConversationFields,
        RowKind.SenderGroup  => SenderGroupFields,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Looks up a field definition by id, or null when the id is not in the catalog.</summary>
    public static RowFieldDef? Find(RowKind kind, string id) =>
        For(kind).FirstOrDefault(f => f.Id == id);

    /// <summary>
    /// Reads a real row object's values positionally, in the same order <c>Views.RowSpeech</c> binds
    /// them — so the Message List Fields preview can show what an actual message would say rather
    /// than a synthetic sample. Reflection is fine here: this runs once per preview refresh, never
    /// per rendered row (those go through real bindings).
    /// </summary>
    public static object?[] ValuesFor(RowKind kind, object item)
    {
        var type = item.GetType();
        return For(kind)
            .Select(f => type.GetProperty(f.BindingPath)?.GetValue(item))
            .ToArray();
    }

    /// <summary>
    /// The property paths <c>Views.RowSpeech</c> binds, in canonical order. The converter
    /// receives the values positionally in exactly this order.
    /// </summary>
    public static IReadOnlyList<string> BindingPathsFor(RowKind kind) =>
        For(kind).Select(f => f.BindingPath).ToArray();

    /// <summary>
    /// The shipped default layout for a row kind: the historical spoken order enabled, every
    /// other catalog field present but disabled so it can be turned on without a migration.
    /// </summary>
    /// <param name="announceFlagStatus">
    /// One-time honouring of the legacy <c>AnnounceFlagStatus</c> setting: when false, the flag
    /// field is seeded disabled. After the first save the layout owns this and the config key is
    /// no longer consulted.
    /// </param>
    public static List<RowFieldSetting> DefaultLayout(RowKind kind, bool announceFlagStatus = true)
    {
        var order = kind switch
        {
            RowKind.Message      => MessageDefaultOrder,
            RowKind.Conversation => ConversationDefaultOrder,
            RowKind.SenderGroup  => SenderGroupDefaultOrder,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var result = new List<RowFieldSetting>();
        foreach (var id in order)
        {
            var enabled = !(id == "flag" && !announceFlagStatus);
            result.Add(new RowFieldSetting { Id = id, Enabled = enabled, SpeakMode = SpeakMode.WhenTrue });
        }

        // Everything else in the catalog, disabled, in canonical order.
        foreach (var def in For(kind))
        {
            if (order.Contains(def.Id)) continue;
            result.Add(new RowFieldSetting { Id = def.Id, Enabled = false, SpeakMode = SpeakMode.WhenTrue });
        }

        return result;
    }

    /// <summary>All three default layouts.</summary>
    public static RowLayouts DefaultLayouts(bool announceFlagStatus = true) => new()
    {
        Message      = DefaultLayout(RowKind.Message, announceFlagStatus),
        Conversation = DefaultLayout(RowKind.Conversation),
        SenderGroup  = DefaultLayout(RowKind.SenderGroup),
    };
}
