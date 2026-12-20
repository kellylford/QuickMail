using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>One row-kind choice in the chooser's row-type list.</summary>
public sealed record RowKindOption(RowKind Kind, string Name)
{
    /// <summary>
    /// Screen readers read a Selector item's accessible name from ToString(), not from
    /// DisplayMemberPath — without this the list announces the record's synthesized text.
    /// </summary>
    public override string ToString() => Name;
}

/// <summary>One choice in the field separator list (#802).</summary>
public sealed record SeparatorOption(RowFieldSeparator Value, string Name)
{
    /// <summary>A screen reader reads a Selector item's name from ToString(), as for RowKindOption.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// One field in the chooser. A thin observable wrapper over <see cref="RowFieldSetting"/> that
/// carries the catalog's display text and reports every change back to the owning view model,
/// which saves immediately.
/// </summary>
public sealed partial class RowFieldRow : ObservableObject
{
    private readonly Action _onChanged;

    public RowFieldRow(RowFieldDef def, RowFieldSetting setting, Action onChanged)
    {
        Id          = def.Id;
        DisplayName = FieldName(def);
        IsState     = def.IsState;
        HasFalseWord = def.FalseWord is not null;
        IsText      = def.Format == RowFieldFormat.Text;
        DefaultWord = RowFieldWords.DefaultWord(def);
        DefaultFalseWord = def.FalseWord ?? string.Empty;
        _enabled    = setting.Enabled;
        _speakMode  = setting.SpeakMode;
        _wordOverride      = setting.Word;
        _falseWordOverride = setting.FalseWord;
        _onChanged  = onChanged;
    }

    // ── spoken words (#807) ───────────────────────────────────────────────────

    private string? _wordOverride;
    private string? _falseWordOverride;

    /// <summary>True for a text field, whose word is its label (spoken only with labels on).</summary>
    public bool IsText { get; }

    /// <summary>The shipped word: what <see cref="Word"/> shows until the user changes it.</summary>
    public string DefaultWord { get; }

    /// <summary>The shipped false word, for a state field that has one.</summary>
    public string DefaultFalseWord { get; }

    /// <summary>
    /// The word this field says, as the Spoken as box shows it: the user's if they chose one,
    /// otherwise the shipped one. Typing the shipped word stores nothing, so a later change to the
    /// shipped wording still reaches the user.
    /// </summary>
    public string Word
    {
        get => _wordOverride ?? DefaultWord;
        set
        {
            var next = RowFieldWords.Override(value, DefaultWord);
            if (next == _wordOverride) return;
            _wordOverride = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCustomWord));
            _onChanged();
        }
    }

    /// <summary>The word said when a state is false under Always speak.</summary>
    public string FalseWord
    {
        get => _falseWordOverride ?? DefaultFalseWord;
        set
        {
            var next = RowFieldWords.Override(value, DefaultFalseWord);
            if (next == _falseWordOverride) return;
            _falseWordOverride = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCustomWord));
            _onChanged();
        }
    }

    /// <summary>True when either word differs from the shipped one, so Default word has work to do.</summary>
    public bool HasCustomWord => _wordOverride is not null || _falseWordOverride is not null;

    /// <summary>Puts the shipped words back.</summary>
    public void RestoreDefaultWords()
    {
        if (!HasCustomWord) return;
        _wordOverride = null;
        _falseWordOverride = null;
        OnPropertyChanged(nameof(Word));
        OnPropertyChanged(nameof(FalseWord));
        OnPropertyChanged(nameof(HasCustomWord));
        _onChanged();
    }

    public string Id { get; }
    public string DisplayName { get; }

    /// <summary>True when this field offers a <see cref="SpeakMode"/> choice.</summary>
    public bool IsState { get; }

    /// <summary>
    /// True when "Always speak" has a word to say in the false case. Attachments, for example,
    /// has no "no attachments" wording, so Always would be indistinguishable from Only when true.
    /// </summary>
    public bool HasFalseWord { get; }

    [ObservableProperty]
    private bool _enabled;

    [ObservableProperty]
    private SpeakMode _speakMode;

    partial void OnEnabledChanged(bool value) => _onChanged();
    partial void OnSpeakModeChanged(SpeakMode value) => _onChanged();

    public RowFieldSetting ToSetting() => new()
    {
        Id = Id, Enabled = Enabled, SpeakMode = SpeakMode,
        Word = _wordOverride, FalseWord = _falseWordOverride,
    };

    /// <summary>Accessible name for the list row. Checked state is reported by the checkbox itself.</summary>
    public override string ToString() => DisplayName;

    /// <summary>
    /// The field's name in the UI language, looked up by its stable id (#1313). The catalog's
    /// English <see cref="RowFieldDef.DisplayName"/> is only the fallback for an id added without
    /// a string; rowlayout.json stores ids, never names.
    /// </summary>
    internal static string FieldName(RowFieldDef def) => def.Id switch
    {
        "flag"          => Strings.RowFieldsVm_FieldFlag,
        "status"        => Strings.RowFieldsVm_FieldStatus,
        "attachments"   => Strings.RowFieldsVm_FieldAttachments,
        "from"          => Strings.RowFieldsVm_FieldFrom,
        "subject"       => Strings.RowFieldsVm_FieldSubject,
        "preview"       => Strings.RowFieldsVm_FieldPreview,
        "date"          => Strings.RowFieldsVm_FieldDate,
        "unread"        => Strings.RowFieldsVm_FieldUnread,
        "replied"       => Strings.RowFieldsVm_FieldReplied,
        "forwarded"     => Strings.RowFieldsVm_FieldForwarded,
        "to"            => Strings.RowFieldsVm_FieldTo,
        "folder"        => Strings.RowFieldsVm_FieldFolder,
        "mailinglist"   => Strings.RowFieldsVm_FieldMailingList,
        "watched"       => Strings.RowFieldsVm_FieldWatched,
        "count"         => Strings.RowFieldsVm_FieldCount,
        "sender"        => Strings.RowFieldsVm_FieldSender,
        "hasunread"     => Strings.RowFieldsVm_FieldHasUnread,
        "unreadcount"   => Strings.RowFieldsVm_FieldUnreadCount,
        "unreadoftotal" => Strings.RowFieldsVm_FieldUnreadOfTotal,
        "newestsubject" => Strings.RowFieldsVm_FieldNewestSubject,
        _               => def.DisplayName,
    };
}

/// <summary>
/// Backs the Message List Fields window: which fields each kind of list row speaks, in what order,
/// and whether field labels are spoken. Every mutation saves immediately (there is no OK/Cancel),
/// which is also what pushes the change out to rows that are already on screen.
/// </summary>
public sealed partial class RowFieldsViewModel : ObservableObject
{
    private readonly IRowLayoutService _rowLayoutService;
    private readonly IConfigService _configService;

    /// <summary>
    /// The row the user had selected when the window opened, so the preview shows what THAT message
    /// would say. A synthetic sample is flagged, has an attachment and a source folder — none of
    /// which most real rows have — so previewing one made the window look inconsistent with what
    /// the list actually said.
    /// </summary>
    private readonly object? _sampleRow;

    private RowLayouts _layouts;
    private bool _suppressSave;

    /// <summary>Raised when the view should speak something. The View owns the announcement call.</summary>
    public event Action<string, AnnouncementCategory>? AnnouncementRequested;

    /// <param name="sampleRow">
    /// The currently selected message (or group) to preview. Null falls back to a synthetic sample.
    /// </param>
    public RowFieldsViewModel(IRowLayoutService rowLayoutService, IConfigService configService,
        object? sampleRow = null)
    {
        _rowLayoutService = rowLayoutService;
        _configService    = configService;
        _sampleRow        = sampleRow;

        _layouts = _rowLayoutService.Load();

        var separator = RowFieldSeparator.Period;
        try
        {
            var cfg = _configService.Load();
            _showFieldLabels = cfg.MessageListShowFieldLabels;
            separator        = cfg.MessageListFieldSeparator;
        }
        catch { _showFieldLabels = false; }
        _selectedSeparator = Separators.FirstOrDefault(s => s.Value == separator) ?? Separators[0];

        _selectedRowKind = RowKinds[0];
        LoadFieldsForSelectedKind();
    }

    // ── row type ──────────────────────────────────────────────────────────────

    public IReadOnlyList<RowKindOption> RowKinds { get; } =
    [
        new(RowKind.Message,      Strings.RowFieldsVm_KindMessages),
        new(RowKind.Conversation, Strings.RowFieldsVm_KindConversations),
        new(RowKind.SenderGroup,  Strings.RowFieldsVm_KindSenderGroups),
    ];

    [ObservableProperty]
    private RowKindOption _selectedRowKind;

    partial void OnSelectedRowKindChanged(RowKindOption value) => LoadFieldsForSelectedKind();

    // ── fields ────────────────────────────────────────────────────────────────

    /// <summary>The selected row kind's fields, in spoken order.</summary>
    public ObservableCollection<RowFieldRow> Fields { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(SelectedIsState))]
    [NotifyPropertyChangedFor(nameof(SelectedIsOn))]
    [NotifyPropertyChangedFor(nameof(SpeakWhenTrue))]
    [NotifyPropertyChangedFor(nameof(SpeakAlways))]
    [NotifyPropertyChangedFor(nameof(CanMoveUp))]
    [NotifyPropertyChangedFor(nameof(CanMoveDown))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyPropertyChangedFor(nameof(SelectedShowsFalseWord))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    private RowFieldRow? _selectedField;

    partial void OnSelectedFieldChanged(RowFieldRow? value)
    {
        // Recompute under the flag so the note's own change handler stays quiet, then announce
        // once here — whether or not the text differs from the field the user just left.
        _selectionChanging = true;
        try { UpdateSelectedFieldNote(); }
        finally { _selectionChanging = false; }

        AnnounceSelectedFieldNote();
    }

    public bool HasSelection    => SelectedField is not null;
    public bool SelectedIsState => SelectedField?.IsState == true;

    /// <summary>
    /// Whether the When off box belongs on screen (#807): only a state field with a false word, and
    /// only under Always speak, since Speak only when true never says it.
    /// </summary>
    public bool SelectedShowsFalseWord =>
        SelectedField is { IsState: true, HasFalseWord: true, SpeakMode: SpeakMode.Always };

    /// <summary>
    /// Puts the selected field's shipped words back (#807). Always available, and doing nothing
    /// when there is nothing to restore: a command that disabled its button on the press would
    /// throw keyboard focus off that button onto the unnamed pane around it.
    /// </summary>
    [RelayCommand]
    private void RestoreDefaultWord() => SelectedField?.RestoreDefaultWords();

    /// <summary>
    /// Speaks, as a hint, that a text field's word is its label and only heard with labels on.
    /// The view calls this when Spoken as gets focus; said only while labels are off, when the
    /// box would otherwise appear to do nothing (#807).
    /// </summary>
    public void ExplainLabelWordIfSilent()
    {
        if (SelectedField is { IsText: true } && !ShowFieldLabels)
            Announce(LabelWordHint, AnnouncementCategory.Hint);
    }

    /// <summary>The same words the window shows under the box, so what is heard matches what is read.</summary>
    internal static string LabelWordHint => Strings.RowFields_LabelWordNote;

    /// <summary>
    /// Whether the selected field is turned on. Gates the speak-mode radios: <c>RowSpeechBuilder</c>
    /// skips a disabled field before it ever looks at <see cref="SpeakMode"/>, so offering the
    /// choice for a field that is off offers a setting that cannot do anything — which is half of
    /// what #558 reported ("uncheck the field, then set speak only when true", and nothing happens).
    /// Move Up/Down already say "Not spoken" for the same reason.
    /// </summary>
    public bool SelectedIsOn => SelectedField?.Enabled == true;

    public bool CanMoveUp   => SelectedField is not null && Fields.IndexOf(SelectedField) > 0;
    public bool CanMoveDown => SelectedField is not null && Fields.IndexOf(SelectedField) < Fields.Count - 1;

    // Radio proxies for the selected state field's speak mode. Paired bool properties are the
    // repo's standard shape for a radio group bound to a non-bool source.
    public bool SpeakWhenTrue
    {
        get => SelectedField?.SpeakMode == SpeakMode.WhenTrue;
        set { if (value && SelectedField is { } f) { f.SpeakMode = SpeakMode.WhenTrue; RefreshSpeakMode(); } }
    }

    public bool SpeakAlways
    {
        get => SelectedField?.SpeakMode == SpeakMode.Always;
        set { if (value && SelectedField is { } f) { f.SpeakMode = SpeakMode.Always; RefreshSpeakMode(); } }
    }

    private void RefreshSpeakMode()
    {
        OnPropertyChanged(nameof(SpeakWhenTrue));
        OnPropertyChanged(nameof(SpeakAlways));
    }

    // ── labels ────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private bool _showFieldLabels;

    partial void OnShowFieldLabelsChanged(bool value)
    {
        if (_suppressSave) return;
        try
        {
            var cfg = _configService.Load();
            cfg.MessageListShowFieldLabels = value;
            _configService.Save(cfg);
        }
        catch { /* config unwritable — the in-session preview still reflects the choice */ }

        UpdatePreview();
        // Saving the layout is what re-speaks open rows; the labels flag rides along with it.
        SaveLayouts();
    }

    // ── separator (#802) ──────────────────────────────────────────────────────

    /// <summary>What can go between fields. Period first: it is the default and what rows always said.</summary>
    public IReadOnlyList<SeparatorOption> Separators { get; } =
    [
        new(RowFieldSeparator.Period, Strings.RowFieldsVm_SeparatorPeriod),
        new(RowFieldSeparator.Comma,  Strings.RowFieldsVm_SeparatorComma),
        new(RowFieldSeparator.Space,  Strings.RowFieldsVm_SeparatorSpace),
    ];

    [ObservableProperty]
    private SeparatorOption _selectedSeparator;

    partial void OnSelectedSeparatorChanged(SeparatorOption value)
    {
        if (value is null) return;
        try
        {
            var cfg = _configService.Load();
            cfg.MessageListFieldSeparator = value.Value;
            _configService.Save(cfg);
        }
        catch { /* config unwritable — the in-session preview still reflects the choice */ }

        UpdatePreview();
        // As for labels: saving the layout is what tells the main window to re-speak open rows.
        SaveLayouts();
    }

    // ── preview ───────────────────────────────────────────────────────────────

    /// <summary>The sample row exactly as it would be spoken with the current settings.</summary>
    [ObservableProperty]
    private string _preview = string.Empty;

    /// <summary>
    /// Guidance about the selected field, shown in the options pane and spoken as a hint when the
    /// selection lands on a field that has one. Two jobs: the overlap between "Read status
    /// (combined)" and the separate Unread/Replied/Forwarded fields, which all produce the word
    /// "unread" and so say it twice when both halves are on; and telling the user why the
    /// speak-mode radios are unavailable on a field that is turned off (#558).
    /// </summary>
    [ObservableProperty]
    private string _selectedFieldNote = string.Empty;

    /// <summary>True while a selection change is recomputing the note, so it announces once.</summary>
    private bool _selectionChanging;

    /// <summary>
    /// Speaks the note when the user toggles the selected field and that changes what the note
    /// says. The selection path announces separately, in <see cref="OnSelectedFieldChanged"/>.
    /// </summary>
    partial void OnSelectedFieldNoteChanged(string value)
    {
        if (!_selectionChanging) AnnounceSelectedFieldNote();
    }

    /// <summary>
    /// Speaks the selected field's note, if it has one. A
    /// <see cref="AnnouncementCategory.Hint"/>, which the View does not interrupt, so it follows
    /// the field name rather than talking over it. Silence is never announced — a field with no
    /// note must not produce "" as an utterance.
    ///
    /// <para>Landing on a field announces unconditionally rather than only when the text changed:
    /// two fields can carry the <em>same</em> note, since "Turn this field on…" applies to every
    /// state field that is off. Keying the announcement off value inequality meant the second of
    /// two such fields said nothing at all — arrowing from Mailing list to Watched explained the
    /// first and left the second looking like it behaved differently.</para>
    /// </summary>
    private void AnnounceSelectedFieldNote()
    {
        if (!string.IsNullOrEmpty(SelectedFieldNote))
            Announce(SelectedFieldNote, AnnouncementCategory.Hint);
    }

    // Fields that say the same thing as "status", and therefore double up with it.
    private static readonly string[] StatusParts = ["unread", "replied", "forwarded"];

    // The group-row fields that count unread messages (#800).
    private static readonly string[] UnreadCounts = ["unreadcount", "unreadoftotal"];

    private void UpdateSelectedFieldNote()
    {
        if (SelectedField is not { } field) { SelectedFieldNote = string.Empty; return; }

        bool StatusOn()  => Fields.Any(f => f.Id == "status" && f.Enabled);
        bool AnyPartOn() => Fields.Any(f => StatusParts.Contains(f.Id) && f.Enabled);
        bool IsOn(string id) => Fields.Any(f => f.Id == id && f.Enabled);
        bool AnyCountOn()    => UnreadCounts.Any(IsOn);

        SelectedFieldNote = field.Id switch
        {
            // Has unread and the two counts (#800) all say a group has unread mail, so any two of
            // them on together say it twice — the same doubling the status notes explain.
            "hasunread" when field.Enabled && AnyCountOn() => Strings.RowFieldsVm_NoteHasUnread,

            "unreadcount" or "unreadoftotal" when field.Enabled && IsOn("hasunread") =>
                Strings.RowFieldsVm_NoteCountWithHasUnread,

            "unreadcount" when field.Enabled && IsOn("unreadoftotal") => Strings.RowFieldsVm_NoteUnreadCount,

            "unreadoftotal" when field.Enabled && IsOn("unreadcount") => Strings.RowFieldsVm_NoteUnreadOfTotal,

            // Both halves on. Only worth saying when this field is itself spoken — an off field
            // cannot double anything, and its own note (below) is the more useful one.
            "status" when field.Enabled && AnyPartOn() => Strings.RowFieldsVm_NoteStatusDoubled,

            _ when StatusParts.Contains(field.Id) && field.Enabled && StatusOn() =>
                StringsHelper.Format(Strings.RowFieldsVm_NoteStatusPart, Strings.RowFieldsVm_FieldStatus),

            // Why the speak-mode radios are greyed out.
            _ when field.IsState && !field.Enabled => Strings.RowFieldsVm_NoteTurnOn,

            "status" => Strings.RowFieldsVm_NoteStatus,

            _ => string.Empty,
        };
    }

    // ── commands ──────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private void Move(int delta)
    {
        if (SelectedField is not { } field) return;
        var from = Fields.IndexOf(field);
        var to   = from + delta;
        if (to < 0 || to >= Fields.Count) return;

        // Move, not remove+insert: keeps the selection and the item's UIA container intact.
        Fields.Move(from, to);

        RefreshMoveGuards();
        SaveLayouts();
        UpdatePreview();

        // Say when the field being moved is off. Moving a field that is not spoken changes nothing
        // you can hear, and without this the move reads as though it did something.
        Announce(MovedAnnouncement(delta < 0, to + 1, Fields.Count, field.Enabled), AnnouncementCategory.Result);
    }

    /// <summary>What Move Up or Move Down says: one whole sentence for each case, so a translation can word each.</summary>
    internal static string MovedAnnouncement(bool up, int position, int count, bool spoken) => (up, spoken) switch
    {
        (true,  true)  => StringsHelper.Count(count, Strings.RowFieldsVm_MovedUp_One, Strings.RowFieldsVm_MovedUp_Other, position),
        (false, true)  => StringsHelper.Count(count, Strings.RowFieldsVm_MovedDown_One, Strings.RowFieldsVm_MovedDown_Other, position),
        (true,  false) => StringsHelper.Count(count, Strings.RowFieldsVm_MovedUpNotSpoken_One, Strings.RowFieldsVm_MovedUpNotSpoken_Other, position),
        (false, false) => StringsHelper.Count(count, Strings.RowFieldsVm_MovedDownNotSpoken_One, Strings.RowFieldsVm_MovedDownNotSpoken_Other, position),
    };

    [RelayCommand]
    private void ResetDefaults()
    {
        var kind = SelectedRowKind.Kind;
        _layouts.Set(kind, RowFieldCatalog.DefaultLayout(kind));
        LoadFieldsForSelectedKind();
        SaveLayouts();

        Announce(ResetAnnouncement(kind), AnnouncementCategory.Result);
    }

    /// <summary>A whole sentence per row type rather than the type's name dropped into one.</summary>
    internal static string ResetAnnouncement(RowKind kind) => kind switch
    {
        RowKind.Conversation => Strings.RowFieldsVm_ResetConversations,
        RowKind.SenderGroup  => Strings.RowFieldsVm_ResetSenderGroups,
        _                    => Strings.RowFieldsVm_ResetMessages,
    };

    // ── plumbing ──────────────────────────────────────────────────────────────

    private void LoadFieldsForSelectedKind()
    {
        var kind = SelectedRowKind.Kind;

        _suppressSave = true;
        try
        {
            Fields.Clear();
            foreach (var setting in _layouts.For(kind))
            {
                if (RowFieldCatalog.Find(kind, setting.Id) is not { } def) continue;
                Fields.Add(new RowFieldRow(def, setting, OnFieldChanged));
            }
        }
        finally { _suppressSave = false; }

        SelectedField = Fields.FirstOrDefault();
        RefreshMoveGuards();
        UpdatePreview();
    }

    private void OnFieldChanged()
    {
        if (_suppressSave) return;
        RefreshSpeakMode();
        // Ticking the selected field's check box is what makes the speak-mode radios available,
        // so the gate has to re-evaluate here and not only when the selection moves.
        OnPropertyChanged(nameof(SelectedIsOn));
        // Choosing Always speak brings the When off box in.
        OnPropertyChanged(nameof(SelectedShowsFalseWord));
        SaveLayouts();
        UpdatePreview();
    }

    private void RefreshMoveGuards()
    {
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private void SaveLayouts()
    {
        if (_suppressSave) return;
        _layouts.Set(SelectedRowKind.Kind, Fields.Select(f => f.ToSetting()).ToList());
        // A save can fail on a file something else holds open (antivirus, a sync client). From a
        // word box that would surface inside a binding, from a button as an unhandled exception;
        // log it instead. The next change saves the whole layout again, so nothing is stranded.
        try { _rowLayoutService.Save(_layouts); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            LogService.Log($"RowFields: saving rowlayout.json failed — {ex.Message}");
        }
    }

    private void UpdatePreview()
    {
        var kind   = SelectedRowKind.Kind;
        var layout = Fields.Select(f => f.ToSetting()).ToList();
        var text   = RowSpeechBuilder.Build(
            kind, ValuesForPreview(kind), layout, ShowFieldLabels,
            SelectedSeparator?.Value ?? RowFieldSeparator.Period);

        Preview = string.IsNullOrEmpty(text)
            ? Strings.RowFieldsVm_Silent
            : text;

        UpdateSelectedFieldNote();
    }

    /// <summary>
    /// The real selected row when it matches the row type being edited, otherwise the synthetic
    /// sample. Editing conversation-group fields while a message is selected still needs something
    /// to show, and vice versa.
    /// </summary>
    private object?[] ValuesForPreview(RowKind kind)
    {
        if (_sampleRow is not null && MatchesKind(_sampleRow, kind))
            return RowFieldCatalog.ValuesFor(kind, _sampleRow);
        return SampleValues(kind);
    }

    private static bool MatchesKind(object row, RowKind kind) => kind switch
    {
        RowKind.Message      => row is MailMessageSummary,
        RowKind.Conversation => row is ConversationGroup,
        RowKind.SenderGroup  => row is SenderGroup,
        _ => false,
    };

    /// <summary>
    /// A synthetic row for the preview when the real selection is not of this kind. Positional, in
    /// <see cref="RowFieldCatalog.For"/> order — one entry per catalog field, so appending a field
    /// to the catalog means appending one here too. <c>RowSpeechBuilder.Build</c> tolerates a short
    /// array by treating the tail as absent, which is why a missing entry showed up as a field that
    /// silently never previews rather than as a crash (<c>watched</c> did exactly that).
    /// </summary>
    internal static object?[] SampleValues(RowKind kind) => kind switch
    {
        RowKind.Message =>
        [
            Strings.RowFieldsVm_SampleFlag,     // flag
            // The status word a real row says (MailMessageSummary.ReadStatusLabel), not yet translated.
            "unread",                           // status
            true,                               // attachments
            Strings.RowFieldsVm_SampleSender,   // from
            Strings.RowFieldsVm_SampleSubject,  // subject
            Strings.RowFieldsVm_SamplePreview,  // preview
            "2:14P",                            // date
            true,                               // unread
            false,                              // replied
            false,                              // forwarded
            Strings.RowFieldsVm_SampleTo,       // to
            Strings.RowFieldsVm_SampleFolder,   // folder
            false,                              // mailing list
            false,                              // watched
        ],
        RowKind.Conversation =>
        [
            Strings.RowFieldsVm_SampleSubject, 3, Strings.RowFieldsVm_SampleSender, Strings.RowFieldsVm_SampleFlag,
            true, Strings.RowFieldsVm_SamplePreview, "2:14P", 2, new UnreadTally(2, 3),
        ],
        RowKind.SenderGroup =>
        [
            Strings.RowFieldsVm_SampleSender, 3, Strings.RowFieldsVm_SampleFlag, true,
            Strings.RowFieldsVm_SamplePreview, "2:14P", Strings.RowFieldsVm_SampleSubject, 2, new UnreadTally(2, 3),
        ],
        _ => [],
    };

    private void Announce(string text, AnnouncementCategory category) =>
        AnnouncementRequested?.Invoke(text, category);
}
