using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

/// <summary>A sound someone can choose. A screen reader reads the item from <see cref="ToString"/>.</summary>
public sealed record SoundChoice(string Stored, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Builds the lists of sounds to choose from, for Settings and the rule editor alike.</summary>
public static class SoundChoiceList
{
    /// <summary>What the rule editor calls a rule's default sound, which is the scheme's "A rule matched".</summary>
    public static string DefaultRuleSoundLabel => Strings.SettingsVm_DefaultRuleSound;

    /// <summary>Every built-in sound, playing in whatever pack the scheme in use has.</summary>
    public static SoundChoice[] BuiltIn() =>
    [
        .. SoundCatalog.BuiltInSounds.Order(StringComparer.Ordinal)
            .Select(name => new SoundChoice(SoundRef.BuiltIn(name).ToStored(), SoundCatalog.BuiltInLabel(name))),
    ];

    /// <summary>Every built-in sound in every pack, grouped by pack: "Arrived (Glass)", for a scheme of the person's own (#932).</summary>
    public static SoundChoice[] BuiltInEveryPack() =>
    [
        .. SoundCatalog.Packs.SelectMany(pack => SoundCatalog.BuiltInSounds.Order(StringComparer.Ordinal)
            .Select(name => SoundRef.BuiltIn(name, pack.Id))
            .Select(sound => new SoundChoice(sound.ToStored(), sound.DisplayName))),
    ];

    /// <summary>
    /// The rule editor's built-in sounds. The rule sound comes first as the default, since a rule set to
    /// it plays whatever the scheme in use has for "A rule matched" (#932).
    /// </summary>
    public static SoundChoice[] ForRules() =>
    [
        new(SoundRef.BuiltIn(SoundCatalog.DefaultRuleSound).ToStored(), DefaultRuleSoundLabel),
        .. BuiltIn().Where(c => c.Stored != SoundRef.BuiltIn(SoundCatalog.DefaultRuleSound).ToStored()),
    ];

    /// <summary>The entry for a sound not in the list because its file has gone. Stays listed, so it isn't silently changed.</summary>
    public static SoundChoice Missing(SoundRef sound) => new(sound.ToStored(), StringsHelper.Format(Strings.SettingsVm_SoundMissing, sound.Name));
}

/// <summary>A volume setting in the list. A screen reader reads the item from <see cref="ToString"/>.</summary>
public sealed record SoundVolumeOption(int Percent)
{
    public string Label => StringsHelper.Format(Strings.SettingsVm_VolumePercent, Percent);

    public override string ToString() => Label;
}

/// <summary>One event in the Sounds tab's list, with the sound chosen for it.</summary>
public sealed partial class SoundEventRow(SoundEventInfo info, SoundChoice choice) : ObservableObject
{
    public SoundEventInfo Info { get; } = info;

    public string Label => Info.Label;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private SoundChoice _choice = choice;

    /// <summary>What the row says: the event and its sound, so arrowing the list reads what's set.</summary>
    public string AccessibleName => StringsHelper.Format(Strings.SettingsVm_SoundRow, Label, Choice.Label);

    public override string ToString() => AccessibleName;
}

public partial class SettingsViewModel
{
    private ISoundService? _sounds;
    private bool _previewedSound;

    // Sound schemes (#932). The schemes as config.ini had them; the scheme shown when Settings opened,
    // which differs from config's id when that id is one this build doesn't have; and, for every
    // scheme shown since, each event's stored sound as edited. Edits to a scheme someone switches away
    // from stay here until Save or Cancel, so switching back and forth loses nothing.
    private Dictionary<string, SoundScheme> _storedSchemes = [];
    private string _schemeShownAtLoad = SoundCatalog.DefaultPack;
    private string? _shownSchemeId;
    private readonly Dictionary<string, Dictionary<string, string>> _schemeValues = new(StringComparer.OrdinalIgnoreCase);

    // Each scheme's sound files are in a folder of its own (#948). A scheme made here (new, copied or
    // imported) has its folder from the start, so Cancel deletes the folders of those; Save deletes
    // the folders of the schemes deleted here. Until then, Cancel can still bring a deleted scheme back.
    private readonly HashSet<string> _schemesMadeHere = new(StringComparer.OrdinalIgnoreCase);
    private bool _soundSchemesSaved;

    // Schemes whose sounds were replaced here (#955): a built-in scheme reset, or a scheme updated
    // from the gallery. On Save, the files in their folders that the saved scheme no longer names are
    // deleted. Cancel leaves them, since the scheme then still names them.
    private readonly HashSet<string> _schemesReplacedHere = new(StringComparer.OrdinalIgnoreCase);

    // The files a gallery update brought into the folder of a scheme already here (#955), by scheme.
    // Only names that weren't in the folder before, so Cancel deleting them leaves the folder exactly
    // as it was. (If the saved scheme names a file it had lost and the update brought one of that
    // name, the saved scheme is back to missing it, as it was before.)
    private readonly Dictionary<string, HashSet<string>> _filesAddedByUpdate = new(StringComparer.OrdinalIgnoreCase);

    // Schemes updated from the gallery keeping the person's changes (#971), and the files in each
    // scheme's folder that the update may have left unused: the old version's, and the ones the
    // update brought. On Save, those the saved scheme doesn't name are deleted; a file of the
    // person's own is never among them, used or not.
    private readonly Dictionary<string, HashSet<string>> _galleryFilesToTidy = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private bool _playEventSounds;
    [ObservableProperty] private bool _muteSounds;

    /// <summary>Settings → Sounds, "Check for updates to sound schemes from the gallery" (#971).</summary>
    [ObservableProperty] private bool _checkSoundSchemeUpdates;
    [ObservableProperty] private SoundVolumeOption? _selectedSoundVolume;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUserSchemeSelected))]
    private SoundScheme? _selectedSoundScheme;

    [ObservableProperty] private SoundEventRow? _selectedSoundEvent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveSoundFile))]
    private SoundChoice? _selectedSoundChoice;

    /// <summary>Why the last chosen file was refused, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSoundFileMessage))]
    private string _soundFileMessage = string.Empty;

    /// <summary>What the last import or export of a scheme did, or why it couldn't.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSoundSchemeMessage))]
    private string _soundSchemeMessage = string.Empty;

    public bool HasSoundFileMessage => SoundFileMessage.Length > 0;

    public bool HasSoundSchemeMessage => SoundSchemeMessage.Length > 0;

    public ObservableCollection<SoundVolumeOption> SoundVolumeOptions { get; } = [];

    /// <summary>The built-in schemes, then the person's own by name.</summary>
    public ObservableCollection<SoundScheme> SoundSchemes { get; } = [];

    public ObservableCollection<SoundEventRow> SoundEventRows { get; } = [];
    public ObservableCollection<SoundChoice> SoundChoices { get; } = [];

    /// <summary>Rename and Delete apply only to a scheme of the person's own.</summary>
    public bool IsUserSchemeSelected => SelectedSoundScheme is { IsBuiltIn: false };

    /// <summary>Reset applies to a built-in scheme that differs from how it ships.</summary>
    public bool CanResetScheme =>
        SelectedSoundScheme is { IsBuiltIn: true }
        && SoundEventRows.Any(r => r.Choice.Stored != SoundCatalog.Shipped(r.Info).ToStored());

    /// <summary>How many events in the scheme shown make a sound, such as "4 of 15 events have a sound".</summary>
    public string SchemeSoundCount
    {
        get
        {
            var withSound = SoundEventRows.Count(r => r.Choice.Stored != SoundRef.None.ToStored());
            return StringsHelper.Count(withSound, Strings.SettingsVm_SchemeSoundCount_One, Strings.SettingsVm_SchemeSoundCount_Other, SoundEventRows.Count);
        }
    }

    /// <summary>Remove file applies to a custom sound whose file is in the scheme's folder.</summary>
    public bool CanRemoveSoundFile =>
        _sounds is not null && _shownSchemeId is not null && SelectedSoundChoice is { } choice
        && SoundRef.TryParse(choice.Stored, out var sound) && sound.Kind == SoundRefKind.Custom
        && _sounds.CustomSoundPath(_shownSchemeId, sound.Name) is not null;

    /// <summary>Set by the View: asks for a sound file and returns its path, or null if cancelled.</summary>
    public Func<string?>? PickSoundFileRequested { get; set; }

    /// <summary>Set by the View: asks where to save a scheme, given a suggested file name. Null if cancelled.</summary>
    public Func<string, string?>? PickSchemeExportPathRequested { get; set; }

    /// <summary>Set by the View: asks for a scheme file to import. Null if cancelled.</summary>
    public Func<string?>? PickSchemeImportPathRequested { get; set; }

    /// <summary>Set by the View: asks a yes-or-no question and returns true for Yes.</summary>
    public Func<string, string, bool>? ConfirmRequested { get; set; }

    /// <summary>
    /// Set by the View: asks whether to apply a gallery update, saying what it will change, and
    /// returns the choice (#971). Null, or no answer, leaves the copy as it is.
    /// </summary>
    public Func<SoundSchemeUpdateQuestion, SoundSchemeUpdateChoice>? UpdateChoiceRequested { get; set; }

    /// <summary>Set by the owner: the sound scheme gallery (#937), or null where there is none, which hides Browse schemes.</summary>
    public ISoundGalleryService? SoundGallery
    {
        get => _soundGallery;
        set
        {
            if (SetProperty(ref _soundGallery, value)) OnPropertyChanged(nameof(HasSoundGallery));
        }
    }

    private ISoundGalleryService? _soundGallery;

    /// <summary>Whether Browse schemes is offered: only where there is a gallery.</summary>
    public bool HasSoundGallery => _soundGallery is not null;

    /// <summary>The outcome of a sound action that no control reports; the View announces it as a Result.</summary>
    public event Action<string>? SoundResultAnnounced;

    private void LoadSoundSettings(ConfigModel cfg, ISoundService? sounds)
    {
        _sounds = sounds;
        PlayEventSounds = cfg.PlayEventSounds;
        MuteSounds = cfg.MuteSounds;
        CheckSoundSchemeUpdates = cfg.CheckSoundSchemeUpdates;

        for (var percent = 10; percent <= 100; percent += 10)
            SoundVolumeOptions.Add(new SoundVolumeOption(percent));
        if (SoundVolumeOptions.All(o => o.Percent != cfg.SoundVolume))
            InsertVolumeInOrder(cfg.SoundVolume);   // A value set by hand in config.ini, so saving doesn't change it.
        SelectedSoundVolume = SoundVolumeOptions.First(o => o.Percent == cfg.SoundVolume);

        _storedSchemes = cfg.SoundSchemes;
        foreach (var pack in SoundCatalog.Packs)
            SoundSchemes.Add(cfg.FindSoundScheme(pack.Id)!);
        foreach (var own in cfg.SoundSchemes.Values.Where(s => SoundCatalog.IsUserSchemeId(s.Id)))
            InsertUserScheme(own);

        // A scheme this build doesn't have, from a newer one or a hand edit, plays and shows as Glass.
        var shown = SoundSchemes.FirstOrDefault(s => s.Id.Equals(cfg.SoundSchemeId, StringComparison.OrdinalIgnoreCase))
            ?? SoundSchemes.First(s => s.Id == SoundCatalog.DefaultPack);
        _schemeShownAtLoad = shown.Id;
        SelectedSoundScheme = shown;

        // Folders written down as unsaved that no scheme owns, left by QuickMail stopping with a new
        // scheme unsaved, or a settings file bringing sounds without the schemes that use them (#955).
        // Nothing has been made here yet, so what config.ini has is everything in use.
        sounds?.RemoveUnusedSchemeFolders([.. cfg.SoundSchemes.Keys]);
    }

    private void InsertVolumeInOrder(int percent)
    {
        var index = SoundVolumeOptions.TakeWhile(o => o.Percent < percent).Count();
        SoundVolumeOptions.Insert(index, new SoundVolumeOption(percent));
    }

    /// <summary>Adds a scheme of the person's own after the built-in ones, in order of name.</summary>
    private void InsertUserScheme(SoundScheme scheme)
    {
        var index = SoundSchemes.TakeWhile(s => s.IsBuiltIn
            || string.Compare(s.Name, scheme.Name, StringComparison.OrdinalIgnoreCase) <= 0).Count();
        SoundSchemes.Insert(index, scheme);
    }

    partial void OnSelectedSoundSchemeChanged(SoundScheme? value)
    {
        // Null while the combo box is rebuilt, or an item renamed; that isn't a choice of scheme.
        if (value is null || value.Id == _shownSchemeId) return;
        CaptureSchemeRows();
        ShowScheme(value);
    }

    /// <summary>Keeps the edits to the scheme showing, so they survive switching to another.</summary>
    private void CaptureSchemeRows()
    {
        if (_shownSchemeId is null || SoundEventRows.Count == 0) return;
        _schemeValues[_shownSchemeId] = SoundEventRows.ToDictionary(r => r.Info.ConfigKey, r => r.Choice.Stored, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The stored sound of every event in a scheme, as edited if it has been shown.</summary>
    private Dictionary<string, string> SchemeValues(SoundScheme scheme)
    {
        if (scheme.Id == _shownSchemeId) CaptureSchemeRows();
        if (_schemeValues.TryGetValue(scheme.Id, out var edited)) return edited;
        return SoundCatalog.Events.ToDictionary(i => i.ConfigKey, i => SoundCatalog.Resolve(i.Event, scheme).ToStored(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Fills the event list, and the sounds to choose from, for a scheme.</summary>
    private void ShowScheme(SoundScheme scheme)
    {
        var values = SchemeValues(scheme);
        var eventIndex = SelectedSoundEvent is { } current ? SoundEventRows.IndexOf(current) : 0;
        _shownSchemeId = scheme.Id;
        SoundSchemeMessage = string.Empty;   // about the scheme that was showing

        // A scheme of the person's own has no pack, so it offers every built-in sound in every pack.
        SoundChoices.Clear();
        SoundChoices.Add(new SoundChoice(SoundRef.None.ToStored(), Strings.SettingsVm_SoundNone));
        foreach (var choice in scheme.IsBuiltIn ? SoundChoiceList.BuiltIn() : SoundChoiceList.BuiltInEveryPack())
            SoundChoices.Add(choice);
        foreach (var file in _sounds?.CustomSoundFiles(scheme.Id) ?? [])   // its own files only (#948)
            SoundChoices.Add(new SoundChoice(SoundRef.Custom(file).ToStored(), file));

        foreach (var row in SoundEventRows) row.PropertyChanged -= OnSoundEventRowChanged;
        SoundEventRows.Clear();
        foreach (var info in SoundCatalog.Events)
        {
            var stored = values.TryGetValue(info.ConfigKey, out var v) && SoundRef.TryParse(v, out var sound) ? sound : SoundRef.None;
            var row = new SoundEventRow(info, ChoiceFor(stored));
            row.PropertyChanged += OnSoundEventRowChanged;
            SoundEventRows.Add(row);
        }
        SelectedSoundEvent = SoundEventRows[Math.Clamp(eventIndex, 0, SoundEventRows.Count - 1)];
        SelectedSoundChoice = SelectedSoundEvent.Choice;   // the same row index may already have been selected
        OnSchemeRowsChanged();
    }

    private void OnSoundEventRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SoundEventRow.Choice)) OnSchemeRowsChanged();
    }

    private void OnSchemeRowsChanged()
    {
        OnPropertyChanged(nameof(CanResetScheme));
        OnPropertyChanged(nameof(SchemeSoundCount));
        OnPropertyChanged(nameof(CanRemoveSoundFile));
    }

    /// <summary>The list's entry for a sound. One not listed, such as a custom file that has gone, is added, so it isn't silently changed.</summary>
    private SoundChoice ChoiceFor(SoundRef sound)
    {
        var stored = sound.ToStored();
        var found = SoundChoices.FirstOrDefault(c => c.Stored == stored);
        if (found is not null) return found;
        var added = sound.Kind == SoundRefKind.Custom ? SoundChoiceList.Missing(sound) : new SoundChoice(stored, sound.DisplayName);
        SoundChoices.Add(added);
        return added;
    }

    private void SaveSoundSettings(ConfigModel cfg)
    {
        cfg.PlayEventSounds = PlayEventSounds;
        cfg.MuteSounds = MuteSounds;
        cfg.CheckSoundSchemeUpdates = CheckSoundSchemeUpdates;
        if (SelectedSoundVolume is not null) cfg.SoundVolume = SelectedSoundVolume.Percent;
        // Only if changed: a scheme this build doesn't have shows as Glass, and saving on another tab
        // shouldn't erase it, any more than an unknown section below.
        if (SelectedSoundScheme is not null && SelectedSoundScheme.Id != _schemeShownAtLoad) cfg.SoundSchemeId = SelectedSoundScheme.Id;

        // A new dictionary rather than changing the one in use: the sound worker reads it from another thread.
        var schemes = new Dictionary<string, SoundScheme>(StringComparer.OrdinalIgnoreCase);

        // A section no scheme here owns came from a newer QuickMail; saving on any tab shouldn't erase it.
        foreach (var (id, stored) in _storedSchemes)
        {
            if (!SoundCatalog.IsBuiltInSchemeId(id) && !SoundCatalog.IsUserSchemeId(id)) schemes[id] = stored;
        }

        foreach (var scheme in SoundSchemes)
        {
            _storedSchemes.TryGetValue(scheme.Id, out var original);
            if (scheme.Id != _shownSchemeId && !_schemeValues.ContainsKey(scheme.Id))
            {
                // Never shown, so unchanged, apart from perhaps its name.
                if (original is not null) schemes[scheme.Id] = original.With(name: scheme.Name);
                continue;
            }

            var values = SchemeValues(scheme);
            var events = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // An entry no event owns came from a newer QuickMail, and stays.
            foreach (var (key, value) in original?.Events ?? [])
            {
                if (SoundCatalog.Events.All(i => !i.ConfigKey.Equals(key, StringComparison.OrdinalIgnoreCase))) events[key] = value;
            }
            foreach (var info in SoundCatalog.Events)
            {
                var value = values.TryGetValue(info.ConfigKey, out var v) ? v : SoundRef.None.ToStored();
                // A built-in scheme records only what differs from how it ships; one of the person's own, everything.
                if (!scheme.IsBuiltIn || value != SoundCatalog.Shipped(info).ToStored()) events[info.ConfigKey] = value;
            }
            if (scheme.IsBuiltIn && events.Count == 0) continue;
            schemes[scheme.Id] = new SoundScheme(scheme.Id, scheme.Name, scheme.IsBuiltIn, scheme.Pack, events,
                scheme.Author, scheme.License, scheme.Description, scheme.GalleryOrigin, scheme.GalleryBaseline);
        }
        cfg.SoundSchemes = schemes;
    }

    partial void OnSelectedSoundEventChanged(SoundEventRow? value)
    {
        if (value is not null) SelectedSoundChoice = value.Choice;
        SoundFileMessage = string.Empty;
    }

    partial void OnSelectedSoundChoiceChanged(SoundChoice? value)
    {
        // Null while the combo box is rebuilt; that isn't anyone choosing no sound, which is the "None" entry.
        if (value is not null && SelectedSoundEvent is not null) SelectedSoundEvent.Choice = value;
    }

    // ── Making, renaming and deleting schemes (#932) ─────────────────────────────

    /// <summary>Why a name can't be used for a scheme, or null if it can.</summary>
    /// <param name="name">The name typed.</param>
    /// <param name="renaming">The scheme being renamed, which may keep its own name; null for a new one.</param>
    public string? SchemeNameProblem(string? name, SoundScheme? renaming = null)
    {
        var text = (name ?? string.Empty).Trim();
        if (text.Length == 0) return Strings.SettingsVm_SchemeNameEmpty;
        if (text.Any(char.IsControl)) return Strings.SettingsVm_SchemeNameMultiline;
        if (text.Length > SoundCatalog.MaxSchemeNameLength)
            return StringsHelper.Format(Strings.SettingsVm_SchemeNameTooLong, SoundCatalog.MaxSchemeNameLength);
        if (SoundSchemes.Any(s => s != renaming && s.Name.Equals(text, StringComparison.OrdinalIgnoreCase)))
            return StringsHelper.Format(Strings.SettingsVm_SchemeNameTaken, text);
        return null;
    }

    /// <summary>
    /// Makes a scheme of the person's own and shows it. A new one starts with every event at None; a
    /// copy starts from the sounds of the scheme showing, each built-in sound pinned to the pack it
    /// played in there, so the copy sounds the same.
    /// </summary>
    /// <param name="name">The name typed.</param>
    /// <param name="copyFromId">The scheme to copy, or null for a new, silent one. Given by id, since the
    /// name dialog is modeless and the scheme showing may have changed by the time it's answered.</param>
    /// <returns>False if the name can't be used, or the scheme to copy has gone; <see cref="SchemeNameProblem"/> says why.</returns>
    public bool CreateScheme(string name, string? copyFromId = null)
    {
        if (SchemeNameProblem(name) is not null) return false;
        SoundScheme? source = null;
        if (copyFromId is not null && (source = SoundSchemes.FirstOrDefault(s => s.Id == copyFromId)) is null) return false;
        // A copy of someone else's scheme keeps their credit, but not where it came from in the
        // gallery: the gallery's updates are for the copy it added.
        var scheme = new SoundScheme(SoundCatalog.NewUserSchemeId(), name.Trim(), isBuiltIn: false,
            author: source?.Author, license: source?.License, description: source?.Description);
        _schemesMadeHere.Add(scheme.Id);
        _sounds?.NoteUnsavedSchemeFolders([scheme.Id]);   // before its folder has anything in it (#955)
        // A copy has copies of the files too (#948), so the two can then be changed or deleted apart.
        var filesCopied = source is null || _sounds is null || _sounds.TryCopySchemeSounds(source.Id, scheme.Id);
        _schemeValues[scheme.Id] = source is not null
            ? SoundSchemeFile.Portable(source.With(events: SchemeValues(source)))
            : SoundCatalog.Events.ToDictionary(i => i.ConfigKey, _ => SoundRef.None.ToStored(), StringComparer.OrdinalIgnoreCase);
        InsertUserScheme(scheme);
        SelectedSoundScheme = scheme;
        if (!filesCopied)
            ReportScheme(StringsHelper.Format(Strings.SettingsVm_SchemeFilesNotCopied, source!.Name));
        return true;
    }

    /// <summary>Renames a scheme of the person's own, and shows it.</summary>
    /// <param name="schemeId">The scheme, by id: the name dialog is modeless, so the one showing may have changed.</param>
    /// <param name="name">The new name.</param>
    /// <returns>False if the name can't be used, or the scheme isn't one that can be renamed.</returns>
    public bool RenameScheme(string schemeId, string name)
    {
        if (SoundSchemes.FirstOrDefault(s => s.Id == schemeId) is not { IsBuiltIn: false } scheme
            || SchemeNameProblem(name, scheme) is not null) return false;
        if (scheme.Id != _shownSchemeId) SelectedSoundScheme = scheme;   // keeps the edits of the one showing
        CaptureSchemeRows();
        var renamed = scheme.With(name: name.Trim());
        // Same id, so OnSelectedSoundSchemeChanged leaves the rows alone; re-placed so the list stays in order.
        SoundSchemes.Remove(scheme);
        InsertUserScheme(renamed);
        SelectedSoundScheme = renamed;
        return true;
    }

    /// <summary>Why a rename can't happen: the name, or the scheme having gone or being built in.</summary>
    public string SchemeRenameProblem(string schemeId, string name) =>
        SoundSchemes.FirstOrDefault(s => s.Id == schemeId) is { IsBuiltIn: false } scheme
            ? SchemeNameProblem(name, scheme) ?? Strings.SettingsVm_SchemeRenameFailed
            : Strings.SettingsVm_SchemeGone;

    /// <summary>
    /// Deletes the scheme showing, after asking. Its folder of sound files goes too, on Save (#948): no
    /// other scheme or rule uses the files in it, and Cancel brings the scheme back with its files.
    /// </summary>
    /// <returns>True if it was deleted, so the View can put focus on Sound scheme.</returns>
    public bool DeleteSelectedScheme()
    {
        if (SelectedSoundScheme is not { IsBuiltIn: false } scheme) return false;
        if (ConfirmRequested?.Invoke(StringsHelper.Format(Strings.SettingsVm_DeleteSchemeQuestion, scheme.Name), Strings.SettingsVm_DeleteSchemeTitle) != true) return false;
        _schemeValues.Remove(scheme.Id);
        _shownSchemeId = null;   // nothing to keep from the rows of a scheme that's gone
        SoundSchemes.Remove(scheme);
        SelectedSoundScheme = SoundSchemes.First(s => s.Id == SoundCatalog.DefaultPack);
        return true;
    }

    [RelayCommand]
    private void ResetScheme() => TryResetScheme();

    /// <summary>Puts the built-in scheme showing back to how it ships, after asking.</summary>
    /// <returns>True if it was reset, so the View can move focus off the button it has just disabled.</returns>
    public bool TryResetScheme()
    {
        if (!CanResetScheme || SelectedSoundScheme is not { } scheme) return false;
        // Said only when there are any: on Save, the files the scheme then doesn't use are deleted (#955).
        var question = ResetSchemeQuestion(scheme.Name, _sounds?.CustomSoundFiles(scheme.Id).Count > 0);
        if (ConfirmRequested?.Invoke(question, Strings.SettingsVm_ResetSchemeTitle) != true) return false;
        foreach (var row in SoundEventRows)
            row.Choice = ChoiceFor(SoundCatalog.Shipped(row.Info));
        if (SelectedSoundEvent is not null) SelectedSoundChoice = SelectedSoundEvent.Choice;
        _schemesReplacedHere.Add(scheme.Id);   // its files it no longer names go on Save (#955)
        return true;
    }

    // ── Sharing a scheme (#932) ─────────────────────────────────────────────────

    [RelayCommand]
    private void ExportScheme()
    {
        if (_sounds is null || SelectedSoundScheme is not { } scheme) return;
        // The file, and the name suggested for it, carry a built-in scheme's English name: the file is
        // read on other computers, in other languages.
        var nameInFile = scheme.NameInFiles;
        var safeName = string.Concat(nameInFile.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (PickSchemeExportPathRequested?.Invoke(safeName + SoundSchemeFile.FileExtension) is not { } path) return;
        try
        {
            var leftOut = SoundSchemeFile.Export(path, nameInFile, SoundSchemeFile.Portable(scheme.With(events: SchemeValues(scheme))), _sounds,
                scheme.Id, scheme.Author, scheme.License, scheme.Description);
            ReportScheme(ExportMessage(scheme.Name, Path.GetFileName(path), leftOut));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Log("Exporting a sound scheme failed", ex);
            ReportScheme(StringsHelper.Format(Strings.SettingsVm_SchemeExportFailed, ex.Message));
        }
    }

    [RelayCommand]
    private void ImportScheme() => TryImportScheme();

    /// <summary>Asks for a scheme file and adds the scheme in it.</summary>
    /// <returns>True if a scheme was added, so the View can put focus in its event list.</returns>
    public bool TryImportScheme() =>
        _sounds is not null && PickSchemeImportPathRequested?.Invoke() is { } path && ImportSchemeFrom(path);

    /// <summary>
    /// Where each gallery scheme already here came from: its gallery id to the SHA-256 of the file it
    /// was added from, including schemes added since Settings opened. The gallery uses it to mark a
    /// scheme "Added" or offer its update.
    /// </summary>
    public IReadOnlyDictionary<string, string> GalleryOrigins()
    {
        var origins = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var scheme in SoundSchemes)
            if (scheme.GalleryOrigin is { } origin) origins.TryAdd(origin.Id, origin.Sha256);
        return origins;
    }

    /// <summary>
    /// Adds the scheme in a .qmsounds file as a scheme of the person's own, and shows it: from a file
    /// they chose, or one the gallery fetched and checked (#937). Says what happened either way.
    /// From the gallery, it remembers where the scheme came from and the gallery version's sounds, and
    /// if that scheme is already here, updates the copy keeping the person's changes, after saying what
    /// will change (#971).
    /// </summary>
    /// <param name="fromGallery">The gallery's listing for the file, or null for a file the person chose.</param>
    /// <returns>True if a scheme was added or updated, so the View can put focus in its event list.</returns>
    public bool ImportSchemeFrom(string path, SoundGalleryEntry? fromGallery = null)
    {
        if (_sounds is null) return false;
        var replacing = fromGallery is null ? null
            : SoundSchemes.FirstOrDefault(s => !s.IsBuiltIn && s.GalleryOrigin?.Id == fromGallery.Id);
        if (replacing is not null) return UpdateFromGallery(replacing, path, fromGallery!);

        // The scheme's id is chosen first, so its sounds go straight into its own folder (#948).
        var schemeId = SoundCatalog.NewUserSchemeId();
        // A new scheme's folder is written down before anything lands in it, so it goes even if
        // QuickMail stops before Save or Cancel (#955).
        _sounds.NoteUnsavedSchemeFolders([schemeId]);
        SoundSchemeImport imported;
        try
        {
            imported = SoundSchemeFile.Import(path, _sounds, schemeId, fromGallery: fromGallery is not null);
        }
        catch (SoundSchemeFileException ex)
        {
            LogService.Log("Importing a sound scheme failed", ex);
            // Any sounds that landed before it failed belong to a scheme that was never made.
            if (_sounds.TryDeleteSchemeSounds(schemeId)) _sounds.ForgetUnsavedSchemeFolders([schemeId]);
            ReportScheme(ex.Message);
            return false;
        }

        var origin = fromGallery is null ? null : new SoundGalleryOrigin(fromGallery.Id, fromGallery.Sha256);
        var values = AllEvents(imported);

        // Numbered rather than refused: the name is the file's, not one the person typed.
        var name = imported.Name;
        for (var n = 2; SchemeNameProblem(name) is not null; n++)
        {
            var suffix = $" {n}";
            var stem = imported.Name.Length + suffix.Length > SoundCatalog.MaxSchemeNameLength
                ? SoundSchemeFile.Cut(imported.Name, SoundCatalog.MaxSchemeNameLength - suffix.Length)
                : imported.Name;
            name = stem + suffix;
        }

        // From the gallery, the version's own sounds are kept with it, so a later update can tell the
        // events the person changes from the ones they leave alone (#971).
        var scheme = new SoundScheme(schemeId, name, isBuiltIn: false, events: values,
            author: imported.Author, license: imported.License, description: imported.Description, galleryOrigin: origin,
            galleryBaseline: origin is null ? null : values);
        _schemesMadeHere.Add(scheme.Id);
        _schemeValues[scheme.Id] = values;
        InsertUserScheme(scheme);
        SelectedSoundScheme = scheme;
        ReportScheme(ImportMessage(updated: false, name, imported.SoundsAdded, imported.SoundsDropped));
        return true;
    }

    /// <summary>Every event's stored sound in an imported scheme; one it doesn't list has none.</summary>
    private static Dictionary<string, string> AllEvents(SoundSchemeImport imported) =>
        SoundCatalog.Events.ToDictionary(
            i => i.ConfigKey,
            i => imported.Events.TryGetValue(i.ConfigKey, out var v) ? v : SoundRef.None.ToStored(),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Updates the copy of a gallery scheme already here to the gallery's newer version (#971). The
    /// new version's sounds go into the scheme's folder first, so what will change can be worked out
    /// exactly, under the names its files land as; then the person is told what will change and
    /// chooses. Nothing changes in config.ini until Save, and Cancel takes out the files it brought.
    /// With the gallery version's sounds recorded, an event they left alone takes the new version's
    /// sound and one they changed keeps theirs; without, only missing events are added, unless they
    /// choose to replace everything.
    /// </summary>
    private bool UpdateFromGallery(SoundScheme replacing, string path, SoundGalleryEntry fromGallery)
    {
        var schemeId = replacing.Id;
        // The update goes into a folder that's already in use, so what it adds is noted, to be taken
        // out again if it fails, is turned down, or Settings is cancelled (#955). What was there is
        // never touched.
        var before = new HashSet<string>(_sounds!.CustomSoundFiles(schemeId), StringComparer.OrdinalIgnoreCase);
        SoundSchemeImport imported;
        try
        {
            imported = SoundSchemeFile.Import(path, _sounds, schemeId, fromGallery: true);
        }
        catch (SoundSchemeFileException ex)
        {
            LogService.Log("Importing a sound scheme update failed", ex);
            RemoveFiles(schemeId, AddedSince(schemeId, before));
            ReportScheme(ex.Message);
            return false;
        }

        var added = AddedSince(schemeId, before);
        var incoming = AllEvents(imported);
        var baseline = replacing.GalleryBaseline;
        var copy = SoundSchemeUpdate.CopyEvents(SchemeValues(replacing), replacing.Events.Keys, baseline);
        var plan = SoundSchemeUpdate.Plan(baseline, copy, incoming,
            baseline is null ? SoundSchemeUpdateMode.AddMissingOnly : SoundSchemeUpdateMode.KeepChanges);
        var replaceAll = SoundSchemeUpdate.Plan(baseline, copy, incoming, SoundSchemeUpdateMode.ReplaceEverything);

        // The files this way of updating may leave unused: the old version's and the new ones, never
        // a file of the person's own (#971). Replacing everything leaves any unused file, as a reset does.
        var inFolder = _sounds.CustomSoundFiles(schemeId);
        var tidyCandidates = new HashSet<string>(added, StringComparer.OrdinalIgnoreCase);
        if (baseline is not null) tidyCandidates.UnionWith(SoundSchemeUpdate.CustomFiles(baseline.Values));
        var question = SoundSchemeUpdate.Question(replacing.Name, plan,
            SoundSchemeUpdate.FilesToDelete(tidyCandidates, inFolder, plan.Events).Count,
            SoundSchemeUpdate.FilesToDelete(inFolder, inFolder, replaceAll.Events).Count);

        var choice = UpdateChoiceRequested?.Invoke(question) ?? SoundSchemeUpdateChoice.Cancel;
        if (choice == SoundSchemeUpdateChoice.ReplaceEverything && !question.OffersReplaceEverything)
            choice = SoundSchemeUpdateChoice.Cancel;   // not something that was offered
        if (choice == SoundSchemeUpdateChoice.Cancel)
        {
            RemoveFiles(schemeId, added);
            return false;
        }

        NoteFilesAddedByUpdate(schemeId, added);
        if (choice == SoundSchemeUpdateChoice.ReplaceEverything)
        {
            plan = replaceAll;
            // The old version's files it no longer names go on Save, as for a reset (#955).
            _schemesReplacedHere.Add(schemeId);
        }
        else
        {
            if (!_galleryFilesToTidy.TryGetValue(schemeId, out var noted))
                _galleryFilesToTidy[schemeId] = noted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            noted.UnionWith(tidyCandidates);
        }

        // Same id and name, so it stays where it is in the list and in config.ini. Its credit and where
        // it came from are the new version's. So are the sounds recorded for the next update, except after
        // adding only what was missing: the copy's other sounds may be the person's or the old version's,
        // so recording the new version would pass them off as unchanged ones, and the next update would
        // replace them. Untracked, the next update offers the same choice again.
        var events = new Dictionary<string, string>(plan.Events, StringComparer.OrdinalIgnoreCase);
        var updated = new SoundScheme(replacing.Id, replacing.Name, isBuiltIn: false, events: events,
            author: imported.Author, license: imported.License, description: imported.Description,
            galleryOrigin: new SoundGalleryOrigin(fromGallery.Id, fromGallery.Sha256),
            galleryBaseline: plan.Mode == SoundSchemeUpdateMode.AddMissingOnly ? null : incoming);
        _schemeValues[updated.Id] = events;
        if (_shownSchemeId == updated.Id) _shownSchemeId = null;   // so the rows are filled again from the new values
        SoundSchemes[SoundSchemes.IndexOf(replacing)] = updated;
        SelectedSoundScheme = updated;
        ReportScheme(ImportMessage(updated: true, updated.Name, imported.SoundsAdded, imported.SoundsDropped));
        return true;
    }

    /// <summary>
    /// What adding or updating a scheme from a file says: what was done, how many of its sound files
    /// came with it, how many events lost a sound that couldn't be used, and to save. Whole sentences,
    /// joined by a space.
    /// </summary>
    internal static string ImportMessage(bool updated, string name, int soundsAdded, int soundsDropped)
    {
        var done = (updated, soundsAdded > 0) switch
        {
            (false, false) => StringsHelper.Format(Strings.SettingsVm_SchemeAdded, name),
            (false, true)  => StringsHelper.Count(soundsAdded, Strings.SettingsVm_SchemeAddedWithFiles_One, Strings.SettingsVm_SchemeAddedWithFiles_Other, name),
            (true, false)  => StringsHelper.Format(Strings.SettingsVm_SchemeUpdated, name),
            (true, true)   => StringsHelper.Count(soundsAdded, Strings.SettingsVm_SchemeUpdatedWithFiles_One, Strings.SettingsVm_SchemeUpdatedWithFiles_Other, name),
        };
        var sentences = new List<string> { done };
        if (soundsDropped > 0)
            sentences.Add(StringsHelper.Count(soundsDropped, Strings.SettingsVm_SchemeImportDropped_One, Strings.SettingsVm_SchemeImportDropped_Other));
        sentences.Add(Strings.SettingsVm_SaveToKeep);
        return string.Join(" ", sentences);
    }

    /// <summary>What saving a scheme to a file says; <paramref name="leftOut"/> events whose sound couldn't go in.</summary>
    internal static string ExportMessage(string schemeName, string fileName, int leftOut)
    {
        var message = StringsHelper.Format(Strings.SettingsVm_SchemeExported, schemeName, fileName);
        // An MP3 goes in converted to WAV; only a file that has gone, or won't convert within a scheme
        // file's limits, stays behind.
        return leftOut > 0
            ? message + " " + StringsHelper.Count(leftOut, Strings.SettingsVm_SchemeExportLeftOut_One, Strings.SettingsVm_SchemeExportLeftOut_Other)
            : message;
    }

    /// <summary>The question Reset asks, with the sentence about added sound files only when it has any.</summary>
    internal static string ResetSchemeQuestion(string schemeName, bool hasAddedFiles)
    {
        var question = StringsHelper.Format(Strings.SettingsVm_ResetSchemeQuestion, schemeName);
        return hasAddedFiles ? question + " " + Strings.SettingsVm_ResetSchemeAddedFiles : question;
    }

    /// <summary>The question Remove file asks: the file, the scheme, how many events use it, and that it goes now.</summary>
    internal static string RemoveSoundFileQuestion(string fileName, string schemeName, int uses) =>
        string.Join(" ",
            StringsHelper.Format(Strings.SettingsVm_RemoveSoundFileQuestion, fileName, schemeName),
            uses == 0
                ? Strings.SettingsVm_RemoveSoundFileUnused
                : StringsHelper.Count(uses, Strings.SettingsVm_RemoveSoundFileInUse_One, Strings.SettingsVm_RemoveSoundFileInUse_Other),
            Strings.SettingsVm_RemoveSoundFileDeletedNow);

    private void ReportScheme(string message)
    {
        SoundSchemeMessage = message;
        SoundResultAnnounced?.Invoke(message);
    }

    // ── Sounds for one event ──────────────────────────────────────────────────────

    [RelayCommand]
    private void PreviewSound()
    {
        // At the volume and in the scheme showing, which may not be saved yet: that's how someone tries them out.
        if (SelectedSoundChoice is null) return;
        _previewedSound = true;
        _sounds?.Preview(SelectedSoundChoice.Stored, SelectedSoundVolume?.Percent, SelectedSoundScheme?.Pack ?? SoundCatalog.DefaultPack,
            _shownSchemeId ?? SoundCatalog.DefaultPack, SelectedSoundEvent?.Info.BuiltInSound);
    }

    /// <summary>Ends a preview when Settings closes, so it doesn't play on over speech afterward.</summary>
    public void StopSounds()
    {
        // Without a preview, a sound for new mail just starting isn't this dialog's to stop.
        if (_previewedSound) _sounds?.StopAll();
    }

    [RelayCommand]
    private void ChooseSoundFile() => TryChooseSoundFile();

    /// <summary>
    /// Asks for a sound file and gives it to the event showing. The copy goes in the scheme's own
    /// folder, a built-in scheme's included (#948).
    /// </summary>
    /// <returns>True if one was chosen and accepted, so the View can put focus where its name is read.</returns>
    public bool TryChooseSoundFile()
    {
        if (_sounds is null || _shownSchemeId is not { } schemeId || PickSoundFileRequested?.Invoke() is not { } path) return false;

        if (!_sounds.TryAddCustomSound(schemeId, path, out var fileName, out var error))
        {
            SoundFileMessage = error;
            SoundResultAnnounced?.Invoke(error);
            return false;
        }

        SoundFileMessage = string.Empty;
        var sound = SoundRef.Custom(fileName);
        var stored = sound.ToStored();
        var choice = new SoundChoice(stored, fileName);
        var existing = SoundChoices.FirstOrDefault(c => c.Stored == stored);
        if (existing is null)
        {
            SoundChoices.Add(choice);
        }
        else if (existing == choice)
        {
            choice = existing;
        }
        else
        {
            // It was listed as missing, and choosing the file again has just repaired it.
            SoundChoices[SoundChoices.IndexOf(existing)] = choice;
            foreach (var row in SoundEventRows.Where(r => r.Choice == existing))
                row.Choice = choice;
        }
        SelectedSoundChoice = choice;
        return true;
    }

    /// <summary>
    /// How many events of the scheme showing name a custom sound file. Only its own events can: the
    /// file is in its folder, which no other scheme or rule plays from (#948).
    /// </summary>
    internal int SoundFileUses(string fileName)
    {
        if (_shownSchemeId is null || SoundSchemes.FirstOrDefault(s => s.Id == _shownSchemeId) is not { } scheme) return 0;
        var stored = SoundRef.Custom(fileName).ToStored();
        return SchemeValues(scheme).Values.Count(value =>
            SoundRef.TryParse(value, out var s) && s.ToStored().Equals(stored, StringComparison.OrdinalIgnoreCase));
    }

    [RelayCommand]
    private void RemoveSoundFile() => TryRemoveSoundFile();

    /// <summary>
    /// Deletes the custom sound file showing from the scheme's folder, after asking, and says how many
    /// of its events still use it. Those stay, listed as missing, and play their fallback, as for any
    /// file that has gone.
    /// </summary>
    /// <returns>True if it was removed, so the View can move focus off the button it has just disabled.</returns>
    public bool TryRemoveSoundFile()
    {
        if (!CanRemoveSoundFile || _sounds is null || _shownSchemeId is not { } schemeId || SelectedSoundChoice is not { } choice
            || !SoundRef.TryParse(choice.Stored, out var sound)) return false;

        var uses = SoundFileUses(sound.Name);
        var schemeName = SelectedSoundScheme?.Name ?? string.Empty;
        var question = RemoveSoundFileQuestion(sound.Name, schemeName, uses);
        if (ConfirmRequested?.Invoke(question, Strings.SettingsVm_RemoveSoundFileTitle) != true) return false;

        if (!_sounds.TryRemoveCustomSound(schemeId, sound.Name, out var refusal))
        {
            SoundFileMessage = refusal;
            SoundResultAnnounced?.Invoke(refusal);
            return false;
        }

        SoundFileMessage = string.Empty;
        var missing = SoundChoiceList.Missing(sound);
        SoundChoices[SoundChoices.IndexOf(choice)] = missing;
        foreach (var row in SoundEventRows.Where(r => r.Choice == choice))
            row.Choice = missing;
        if (SelectedSoundEvent is not null) SelectedSoundChoice = SelectedSoundEvent.Choice;
        OnPropertyChanged(nameof(CanRemoveSoundFile));
        return true;
    }

    // ── Each scheme's folder of sound files (#948) ───────────────────────────────

    /// <summary>
    /// Called once the settings are saved, with what was saved, now that nothing can bring back what
    /// they no longer have: deletes the folder of every scheme of the person's own that is no longer
    /// in the list, the files a reset built-in scheme no longer names (#955), and any folder no
    /// scheme owns (#955).
    /// </summary>
    private void TidySchemeFoldersAfterSave(ConfigModel saved)
    {
        _soundSchemesSaved = true;
        if (_sounds is null) return;
        var gone = _storedSchemes.Keys.Where(SoundCatalog.IsUserSchemeId).Concat(_schemesMadeHere)
            .Where(id => SoundSchemes.All(s => !s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var notDeleted = gone.Where(id => !_sounds.TryDeleteSchemeSounds(id)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var id in _schemesReplacedHere)
        {
            HashSet<string> used;
            if (saved.SoundSchemes.TryGetValue(id, out var scheme)) used = CustomFilesNamed(scheme.Events.Values);
            else if (SoundCatalog.IsBuiltInSchemeId(id)) used = [];   // as it ships: no files of its own
            else continue;   // deleted since, so its whole folder has gone (or stays, if that failed)
            RemoveFiles(id, _sounds.CustomSoundFiles(id).Where(file => !used.Contains(file)).ToList());
        }

        // A gallery update that kept the person's changes (#971): of the old version's files and the
        // ones it brought, those the saved scheme doesn't name. Files of their own stay, used or not.
        foreach (var (id, candidates) in _galleryFilesToTidy)
        {
            if (_schemesReplacedHere.Contains(id) || !saved.SoundSchemes.TryGetValue(id, out var scheme)) continue;
            RemoveFiles(id, SoundSchemeUpdate.FilesToDelete(candidates, _sounds.CustomSoundFiles(id), scheme.Events));
        }

        // Every scheme made here is now saved or deleted, so it isn't waiting any more. Then
        // any folder still written down as unsaved, such as one left by QuickMail stopping, goes,
        // unless a scheme owns it; every scheme in the list was saved just now, and is named too.
        // One whose folder wouldn't delete stays written down, to be removed next time.
        _sounds.ForgetUnsavedSchemeFolders(_schemesMadeHere.Where(id => !notDeleted.Contains(id)));
        _sounds.RemoveUnusedSchemeFolders([.. SoundSchemes.Select(s => s.Id), .. saved.SoundSchemes.Keys]);
    }

    /// <summary>
    /// Called by the View when Settings closes. Without Save, the schemes made here were never kept,
    /// so their folders, and the sound files copied into them, are deleted, as are the files a gallery
    /// update brought into a scheme that was already here (#955).
    /// </summary>
    public void DiscardUnsavedSchemeSounds()
    {
        if (_soundSchemesSaved || _sounds is null) return;
        // A folder that wouldn't delete stays written down, to be removed next time.
        var deleted = _schemesMadeHere.Where(_sounds.TryDeleteSchemeSounds).ToList();
        _sounds.ForgetUnsavedSchemeFolders(deleted);
        _schemesMadeHere.Clear();
        foreach (var (id, files) in _filesAddedByUpdate) RemoveFiles(id, files);
        _filesAddedByUpdate.Clear();
    }

    /// <summary>The file names of the custom sounds among some stored sounds.</summary>
    private static HashSet<string> CustomFilesNamed(IEnumerable<string> storedSounds)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in storedSounds)
        {
            if (SoundRef.TryParse(value, out var sound) && sound.Kind == SoundRefKind.Custom) names.Add(sound.Name);
        }
        return names;
    }

    /// <summary>The files in a scheme's folder now that weren't in <paramref name="before"/>.</summary>
    private List<string> AddedSince(string schemeId, HashSet<string> before) =>
        _sounds is null ? [] : [.. _sounds.CustomSoundFiles(schemeId).Where(file => !before.Contains(file))];

    private void NoteFilesAddedByUpdate(string schemeId, IEnumerable<string> files)
    {
        if (!_filesAddedByUpdate.TryGetValue(schemeId, out var noted))
            _filesAddedByUpdate[schemeId] = noted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        noted.UnionWith(files);
    }

    /// <summary>Deletes some files from a scheme's folder. One that won't go is logged and left.</summary>
    private void RemoveFiles(string schemeId, IReadOnlyCollection<string> files)
    {
        if (_sounds is null || files.Count == 0) return;
        var failed = files.Count(file => !_sounds.TryRemoveCustomSound(schemeId, file, out _));
        LogService.Log($"Sound files: removed {files.Count - failed} from a scheme's folder that it no longer uses"
            + (failed > 0 ? $"; {failed} could not be removed." : "."));
    }
}
