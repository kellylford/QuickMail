using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuickMail.Models;
using QuickMail.Resources;

namespace QuickMail.Services;

/// <summary>
/// Why an account in a settings file is left out, or added beside one already here. Stored by number
/// in import-result.json (<see cref="ImportReportLine.Counts"/>): never renumber these, only add.
/// </summary>
public enum ImportAccountReason
{
    None = 0,
    /// <summary>A shared mailbox whose account is not being imported.</summary>
    ParentNotImported = 1,
    /// <summary>Matches more than one account on this computer.</summary>
    Ambiguous = 2,
    /// <summary>Added, though this computer has the same address as another kind of account.</summary>
    OtherKind = 3,
}

/// <summary>
/// What a line of the Settings Imported report says. Stored by name in import-result.json, so a name
/// must never change; a name this build does not know is read as <see cref="Unknown"/>.
/// </summary>
public enum ImportReportKind
{
    /// <summary>A kind this build does not know, from a newer one. Never written; the line is skipped.</summary>
    Unknown = -1,
    Category,
    Accounts,
    AccountNotImported,
    Preferences,
    Sounds,
    RulesTurnedOff,
    ViewFoldersRemoved,
    AddressBook,
    Calendar,
    CalendarFailedKept,
    CalendarFailed,
    BackupIn,
    CouldNotComplete,
    CouldNotReadCurrent,
    CouldNotCopyCurrent,
    FailedRestored,
    FailedNotRestored,
    NotASettingsFile,
    Damaged,
    MadeByNewer,
    CouldNotOpen,
}

/// <summary>
/// One line of the import report, kept as what happened (a kind, its counts and names) rather than as
/// words (#1313). The import runs at startup before the UI language is applied, and may itself change
/// that language, so the report is worded only when the Settings Imported window reads it.
/// </summary>
public sealed class ImportReportLine
{
    [JsonConverter(typeof(LenientEnumConverter<ImportReportKind>))]
    public ImportReportKind Kind { get; set; }

    /// <summary>For <see cref="ImportReportKind.Category"/>: which kind of setting.</summary>
    [JsonConverter(typeof(LenientEnumConverter<SettingsCategory>))]
    public SettingsCategory Category { get; set; }

    /// <summary>
    /// False for a line this build cannot word: a kind, or a category, from a newer build. Such a line
    /// is left out of the report; the rest of it, and the accounts to sign in, still show.
    /// </summary>
    [JsonIgnore]
    public bool IsKnown => Kind != ImportReportKind.Unknown && Enum.IsDefined(Kind)
                           && (Kind != ImportReportKind.Category || Enum.IsDefined(Category));

    public List<int> Counts { get; set; } = [];

    /// <summary>Names and other text that are data: an account, a folder, a reason from Windows.</summary>
    public List<string> Names { get; set; } = [];

    public static ImportReportLine Of(ImportReportKind kind, params string[] names) => new() { Kind = kind, Names = [.. names] };

    public static ImportReportLine Of(ImportReportKind kind, int[] counts, params string[] names) =>
        new() { Kind = kind, Counts = [.. counts], Names = [.. names] };

    private int C(int i) => i < Counts.Count ? Counts[i] : 0;
    private string N(int i) => i < Names.Count ? Names[i] : string.Empty;

    // Names from index i on, as one list in the UI language.
    private string List(int from = 0) =>
        string.Join(Strings.SettingsImportedVm_ListSeparator, Names.Count > from ? Names.GetRange(from, Names.Count - from) : []);

    /// <summary>The line in the UI language now.</summary>
    public string ToText() => Kind switch
    {
        ImportReportKind.Category => SettingsImportText.CategoryLine(Category, Counts, done: true),
        ImportReportKind.Accounts => StringsHelper.Format(Strings.SettingsImportedVm_AccountsLine,
            SettingsImportText.Accounts(C(0)), SettingsImportText.Accounts(C(1))),
        ImportReportKind.AccountNotImported => SettingsImportText.Reason((ImportAccountReason)C(0)) is { Length: > 0 } reason
            ? StringsHelper.Format(Strings.SettingsImportedVm_AccountNotImported, N(0), reason)
            : StringsHelper.Format(Strings.SettingsImportedVm_AccountNotImportedNoReason, N(0)),
        ImportReportKind.Preferences => Strings.SettingsImportedVm_PreferencesLine,
        ImportReportKind.Sounds => C(1) > 0
            ? StringsHelper.Count(C(1), Strings.SettingsImportedVm_SoundsAddedKept_One, Strings.SettingsImportedVm_SoundsAddedKept_Other, SettingsImportText.Sounds(C(0)))
            : StringsHelper.Format(Strings.SettingsImportedVm_SoundsAdded, SettingsImportText.Sounds(C(0))),
        ImportReportKind.RulesTurnedOff => StringsHelper.Count(Names.Count,
            Strings.SettingsImportedVm_RulesTurnedOff_One, Strings.SettingsImportedVm_RulesTurnedOff_Other, List()),
        ImportReportKind.ViewFoldersRemoved => StringsHelper.Count(Names.Count,
            Strings.SettingsImportedVm_ViewFoldersRemoved_One, Strings.SettingsImportedVm_ViewFoldersRemoved_Other, List()),
        ImportReportKind.AddressBook => AddressBook(),
        ImportReportKind.Calendar => StringsHelper.Count(C(1),
            Strings.SettingsImportedVm_CalendarLine_One, Strings.SettingsImportedVm_CalendarLine_Other, SettingsImportText.Appointments(C(0))),
        ImportReportKind.CalendarFailedKept => StringsHelper.Format(Strings.SettingsImportedVm_CalendarFailedKept, N(0)),
        ImportReportKind.CalendarFailed => Strings.SettingsImportedVm_CalendarFailed,
        ImportReportKind.BackupIn => StringsHelper.Format(Strings.SettingsImportedVm_BackupIn, N(0)),
        ImportReportKind.CouldNotComplete => StringsHelper.Format(Strings.SettingsImportedVm_CouldNotComplete, N(0)),
        ImportReportKind.CouldNotReadCurrent => StringsHelper.Format(Strings.SettingsImportedVm_CouldNotReadCurrent, N(0)),
        ImportReportKind.CouldNotCopyCurrent => StringsHelper.Format(Strings.SettingsImportedVm_CouldNotCopyCurrent, N(0)),
        ImportReportKind.FailedRestored => StringsHelper.Format(Strings.SettingsImportedVm_FailedRestored, N(0), N(1)),
        // Names: the backup folder, the reason, then each file that was not put back.
        ImportReportKind.FailedNotRestored => StringsHelper.Format(Strings.SettingsImportedVm_FailedNotRestored, List(from: 2), N(0), N(1)),
        ImportReportKind.NotASettingsFile => Strings.ImportSettingsVm_NotASettingsFile,
        ImportReportKind.Damaged => StringsHelper.Format(Strings.ImportSettingsVm_Damaged, N(0)),
        ImportReportKind.MadeByNewer => N(0).Length == 0
            ? Strings.ImportSettingsVm_MadeByNewer
            : StringsHelper.Format(Strings.ImportSettingsVm_MadeByNewerVersion, N(0)),
        ImportReportKind.CouldNotOpen => StringsHelper.Format(Strings.ImportSettingsVm_CouldNotOpen, N(0)),
        _ => string.Empty,
    };

    private string AddressBook()
    {
        var line = StringsHelper.Format(Strings.SettingsImportedVm_AddressBookLine,
            SettingsImportText.Contacts(C(0)), SettingsImportText.Groups(C(1)));
        return C(2) > 0
            ? line + " " + StringsHelper.Count(C(2), Strings.SettingsImportedVm_MembersLeftOut_One, Strings.SettingsImportedVm_MembersLeftOut_Other)
            : line;
    }
}

/// <summary>
/// What a settings file holds of one kind of setting, and what is here now, counted once. The
/// preview and the report are both worded from these counts by <see cref="SettingsImportText.CategoryLine"/>.
/// </summary>
/// <param name="Counts">
/// Accounts: in the file. Rules and views: rules, views in the file, then rules, views here. Address
/// book: contacts, groups in the file, then local contacts, groups here. Templates, keyboard,
/// appearance: in the file, then here. Local Calendar: appointments in the file. Preferences: none.
/// </param>
public sealed record ImportCategoryCounts(SettingsCategory Category, IReadOnlyList<int> Counts);

/// <summary>The words of the import preview and report, from Strings.resx (#1313).</summary>
public static class SettingsImportText
{
    private static string Count(int n, string one, string other) => StringsHelper.Count(n, one, other);

    public static string Accounts(int n) => Count(n, Strings.ImportSettingsVm_Accounts_One, Strings.ImportSettingsVm_Accounts_Other);
    public static string Contacts(int n) => Count(n, Strings.ImportSettingsVm_Contacts_One, Strings.ImportSettingsVm_Contacts_Other);
    public static string Groups(int n) => Count(n, Strings.ImportSettingsVm_Groups_One, Strings.ImportSettingsVm_Groups_Other);
    public static string Appointments(int n) => Count(n, Strings.ImportSettingsVm_Appointments_One, Strings.ImportSettingsVm_Appointments_Other);
    public static string Sounds(int n) => Count(n, Strings.ImportSettingsVm_Sounds_One, Strings.ImportSettingsVm_Sounds_Other);

    public static string Reason(ImportAccountReason reason) => reason switch
    {
        ImportAccountReason.ParentNotImported => Strings.ImportSettingsVm_ReasonParentNotImported,
        ImportAccountReason.Ambiguous         => Strings.ImportSettingsVm_ReasonAmbiguous,
        ImportAccountReason.OtherKind         => Strings.ImportSettingsVm_ReasonOtherKind,
        _                                     => string.Empty,
    };

    /// <summary>
    /// A category's line: "Message templates: 1 template, replacing the 2 here" in the preview, or
    /// with <paramref name="done"/> "…, in place of the 2 here" in the report.
    /// </summary>
    public static string CategoryLine(SettingsCategory category, IReadOnlyList<int> counts, bool done)
    {
        int C(int i) => i < counts.Count ? counts[i] : 0;
        string ReplacingOne(string what, int here) =>
            StringsHelper.Format(done ? Strings.ImportSettingsVm_InPlaceOf : Strings.ImportSettingsVm_Replacing, what, here);
        string ReplacingTwo(string first, string second) =>
            StringsHelper.Format(done ? Strings.ImportSettingsVm_InPlaceOfTwo : Strings.ImportSettingsVm_ReplacingTwo, first, second, C(2), C(3));

        var detail = category switch
        {
            SettingsCategory.Accounts => StringsHelper.Format(Strings.ImportSettingsVm_AccountsDetail, Accounts(C(0))),
            SettingsCategory.RulesAndViews => ReplacingTwo(
                Count(C(0), Strings.ImportSettingsVm_Rules_One, Strings.ImportSettingsVm_Rules_Other),
                Count(C(1), Strings.ImportSettingsVm_SavedViews_One, Strings.ImportSettingsVm_SavedViews_Other)),
            SettingsCategory.AddressBook => StringsHelper.Format(Strings.ImportSettingsVm_AddressBookDetail,
                Contacts(C(0)), Groups(C(1)), C(2), C(3)),
            SettingsCategory.Templates => ReplacingOne(Count(C(0), Strings.ImportSettingsVm_Templates_One, Strings.ImportSettingsVm_Templates_Other), C(1)),
            SettingsCategory.Keyboard => ReplacingOne(Count(C(0), Strings.ImportSettingsVm_Shortcuts_One, Strings.ImportSettingsVm_Shortcuts_Other), C(1)),
            SettingsCategory.Appearance => ReplacingOne(Count(C(0), Strings.ImportSettingsVm_Themes_One, Strings.ImportSettingsVm_Themes_Other), C(1)),
            SettingsCategory.LocalCalendar => StringsHelper.Format(Strings.ImportSettingsVm_CalendarDetail, Appointments(C(0))),
            SettingsCategory.Preferences => Strings.ImportSettingsVm_PreferencesDetail,
            _ => Strings.ImportSettingsVm_OtherDetail,
        };
        return StringsHelper.Format(Strings.ImportSettingsVm_CategoryLine, SettingsCategoryInfo.NameOf(category), detail);
    }
}

/// <summary>
/// Writes an enum by name, and reads a name (or number) it does not know as -1 rather than failing,
/// so one line from a newer build cannot make the whole import result unreadable.
/// </summary>
internal sealed class LenientEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private static T Undefined => (T)Enum.ToObject(typeof(T), -1);

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return Enum.TryParse<T>(reader.GetString(), ignoreCase: false, out var named) && Enum.IsDefined(named) ? named : Undefined;
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var n) && Enum.IsDefined((T)Enum.ToObject(typeof(T), n)) ? (T)Enum.ToObject(typeof(T), n) : Undefined;
            default:
                reader.Skip();
                return Undefined;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
