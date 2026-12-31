using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QuickMail.Controls;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

[SuppressMessage("Design", "CA1001", Justification = "_suggestions is disposed in OnClosed; WPF never calls Dispose on a Window, so implementing IDisposable would be dead code.")]
public partial class ComposeWindow : Window
{
    private readonly ComposeViewModel   _vm;
    private readonly IContactService    _contactService;
    private readonly ITemplateService   _templateService;
    private readonly IConfigService     _configService;
    private readonly ICustomDictionaryService? _customDictionary;
    private readonly IThemeService? _themeService;
    private readonly CommandRegistry    _registry = new();
    // Address book suggestions for To, Cc and Bcc — shared with the appointment editor (#869).
    private AddressSuggestionController? _suggestions;
    // Suppresses the chip-list announcement on the next focus-arrived event.
    // Set before moving focus into the autocomplete popup so the return trip
    // doesn't re-announce addresses the user is actively editing.
    private bool _suppressNextFocusAnnouncement;
    private int _lastAnnouncedSpellingIndex = -1;
    private TextPointer? _richSpellingWordStart;
    private TextPointer? _richSpellingWordEnd;

    // Track the current spelling error so Alt+1/2/3 can replace it with a suggestion.
    private int _currentSpellingWordStart = -1;
    private int _currentSpellingWordEnd = -1;
    private string? _currentSpellingWord;
    private List<string>? _currentSpellingSuggestions;

    // Suppress spelling announcements during programmatic text changes (e.g. Alt+1 replacement).
    private bool _suppressSpellingAnnouncement;

    // Set when we handle an Alt+key shortcut in PreviewKeyDown. Cleared by the WndProc hook
    // after suppressing the SC_KEYMENU message that WPF's AccessKeyManager would otherwise
    // use to steal focus to the menu bar after our handler returns.
    private bool _suppressNextMenuActivation;

    // The keys of the Subject and From labels' access keys, read from the labels themselves so a
    // translation that marks another letter moves the handling with it (#1313).
    private Key? _subjectAccessKey;
    private Key? _fromAccessKey;

    // Last block type announced while navigating in HTML mode (e.g. "Heading 2", "Normal text").
    // Used to suppress repeat announcements when the caret stays on the same paragraph type.
    private string? _lastAnnouncedBlockType;

    // Suppress formatting-while-navigating announcements during mode switches and programmatic loads.
    private bool _suppressFormattingAnnouncement;

    // Set to true in PreviewKeyDown when a character-generating key is pressed (typing).
    // BodyBox_SelectionChanged skips spelling announcements while this is true; if the
    // AnnounceSpellingWhileTyping setting is on, a debounce timer fires instead after
    // the user pauses so the full word (not a partial) is what gets announced.
    private bool _caretMovedByTyping;

    // Debounce timer for spelling announcements while typing. Resets on every character
    // keystroke; fires ~500 ms after the user pauses, by which point the word is complete.
    private DispatcherTimer? _spellingTypingTimer;
    private static readonly TimeSpan SpellingTypingDelay = TimeSpan.FromMilliseconds(500);

    // True once the WPF speller has been enabled on the editors. Enabling is deferred
    // off the construction path (issue #181); EnsureSpellCheckEnabled flips this exactly
    // once, from either the deferred pre-warm or a spell-check entry point.
    private bool _spellCheckEnabled;

    // "Check spelling as I type" as it was when this window opened (#883). Read once so the
    // setting applies to messages opened afterwards, as Settings says: turning it back on must
    // not switch the speller on in a message the user opened with it off.
    private readonly bool _checkSpellingAsYouType;
    private readonly IRecipientHistory? _recipientHistory;

    public ComposeWindow(ComposeViewModel vm, IContactService contactService, ITemplateService templateService, IConfigService configService, ICustomDictionaryService? customDictionary = null, IThemeService? themeService = null, IRecipientHistory? recipientHistory = null)
    {
        _vm = vm;
        _contactService = contactService;
        _templateService = templateService;
        _configService = configService;
        _recipientHistory = recipientHistory;
        vm.ConfirmBeforeSendProvider = () => configService.Load().ConfirmBeforeSend;
        vm.RecipientHistory = recipientHistory;
        vm.RememberRecipientsProvider = () => configService.Load().RememberRecipients;
        _checkSpellingAsYouType = configService.Load().CheckSpellingAsYouType;
        _customDictionary = customDictionary;
        _themeService = themeService;
        InitializeComponent();
        DataContext = vm;
        WireLabelAccessKeys();

        // Spell-check is turned on in code (not via SpellCheck.IsEnabled in XAML) and
        // deferred to Background priority — see EnableSpellCheckDeferred for why (#181).
        EnableSpellCheckDeferred();

        // Keep the custom-dictionary registration fresh when words are added (WPF only
        // re-reads a lexicon on remove + re-add of its Uri). The initial registration
        // runs inside EnableSpellCheckDeferred, after the speller is enabled. Paired
        // unsubscribe is in Closed.
        if (_customDictionary != null)
        {
            _customDictionary.DictionaryChanged += RegisterCustomDictionary;
            Closed += (_, _) => _customDictionary.DictionaryChanged -= RegisterCustomDictionary;
        }

        // ── Compose command palette ──────────────────────────────────────────────
        RegisterComposeCommands();
        // After registering, so the menus and toolbar are given their shortcuts at once (#849).
        CommandShortcut.SetRegistry(this, _registry);

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.StatusText) && !string.IsNullOrEmpty(vm.StatusText)
                // A save that fails while File, Exit closes this window is reported by the box that
                // says the exit stopped, which carries the same text; announcing it too says it twice.
                && !(_closingForExit && vm.LastSaveOutcome == DraftSaveOutcome.Failed
                     && vm.StatusCategory == AnnouncementCategory.Result))
                // The VM classifies its own status text: progress as Status, the outcome of a
                // command as Result. An outcome also interrupts, because "Send failed" arriving
                // behind a queued "Sending…" is heard after the user has already moved on. (#396)
                AccessibilityHelper.Announce(this, vm.StatusText,
                    interrupt: vm.StatusCategory == AnnouncementCategory.Result,
                    category: vm.StatusCategory);
            else if (e.PropertyName == nameof(vm.CurrentMode))
                ApplyComposeMode();
        };

        WireRichCompose();

        // Wire the View confirmation callback so the VM stays out of System.Windows.
        vm.ConfirmationRequested = (message, title) =>
            MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
            == MessageBoxResult.Yes;

        // YesNo alone ignores Escape in a native message box. Cancel makes Escape leave
        // the compose intact, while No remains the initial choice for accidental key presses.
        vm.SendConfirmationRequested = (message, title) =>
            MessageBox.Show(this, message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
                MessageBoxResult.No)
            == MessageBoxResult.Yes;

        // Win32 file dialogs are View-layer (CLAUDE.md MVVM rules); the VM requests
        // paths and the View owns the dialog.
        vm.OpenFilePathsRequested = () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = Strings.Compose_AddAttachmentsTitle };
            return dlg.ShowDialog(this) == true ? dlg.FileNames : null;
        };

        // Wire the template picker so the VM stays out of System.Windows.
        vm.InsertTemplateRequested += () =>
        {
            var pickerVm = new TemplatePickerViewModel(_templateService);
            var dialog = new TemplatePickerWindow(pickerVm) { Owner = this };
            if (dialog.ShowDialog() == true)
                return Task.FromResult(dialog.SelectedTemplate);
            return Task.FromResult<MessageTemplate?>(null);
        };

        _suggestions = new AddressSuggestionController(this, _contactService, AutoCompletePopup, SuggestionList,
            _recipientHistory, () => SuggestionSources.From(_configService.Load()), _vm.Sounds);
        // The return trip from the list is not a fresh arrival in the field: don't read its chips again.
        _suggestions.EnteringSuggestions += () => _suppressNextFocusAnnouncement = true;
        foreach (var (box, field) in new[] { (ToBox, Strings.Compose_ToField), (CcBox, Strings.Compose_CcField), (BccBox, Strings.Compose_BccField) })
        {
            _suggestions.Attach(new TokenizedAddressEntry(box, field));
            box.IsKeyboardFocusWithinChanged += AddressBox_IsKeyboardFocusWithinChanged;
            box.AddToContactsRequested       =  AddChipToContacts;
        }

        // Commit any typing left in address boxes before the VM's Send check runs.
        SendButton.Click += (_, _) => CommitAllAddressInputs();
        // And before every explicit Save Draft, whichever way it was asked for (#1314).
        _vm.CommitTypedAddressesRequested += CommitAllAddressInputs;


        // Reply / Reply-All: To is already filled in, so land in the body at the top.
        // New compose / Forward: To is empty, so land in the To field.
        // Announce the sending account once the choice has settled, not on every arrow
        // press — the screen reader already reads each account name as you pass it.
        FromCombo.DropDownClosed    += (_, _) => AnnounceSenderAccount(onlyIfChanged: true);
        FromCombo.LostKeyboardFocus += (_, _) => AnnounceSenderAccount(onlyIfChanged: true);

        Loaded += (_, _) =>
        {
            // Whatever account the window opened on is already the baseline, so leaving
            // the From combo without changing anything stays silent.
            _announcedSenderAccountId = _vm.SenderAccount?.Id;
            // A reply or forward quoting pictures fetches them when its HTML reaches the editor
            // (the view model starts that); they replace their placeholders as they arrive (#729).
            _vm.InlineImagesArrived += OnInlineImagesArrived;
            Closed += (_, _) => _vm.InlineImagesArrived -= OnInlineImagesArrived;
            ApplyDefaultComposeMode();
            if (string.IsNullOrWhiteSpace(_vm.To))
            {
                // A new message, a forward, and a message started from another (#1151): body
                // caret goes to 0 so tabbing to body lands at the top, not the end of the seeded
                // content. For a new message that is the first empty line above the signature
                // (#1173). HTML caret is already at ContentStart after LoadHtmlIntoEditorRequested
                // fires during ApplyDefaultComposeMode.
                if (_vm.ComposeKind is ComposeKind.NewMessage or ComposeKind.Forward or ComposeKind.EditAsNew
                    && _vm.CurrentMode != ComposeMode.Html)
                    BodyBox.CaretIndex = 0;
                ToBox.FocusInput();
            }
            else
            {
                FocusActiveEditor();
                if (_vm.CurrentMode != ComposeMode.Html)
                    BodyBox.CaretIndex = 0;
            }
        };
        BodyBox.SelectionChanged += BodyBox_SelectionChanged;
        RichBodyBox.SelectionChanged += RichBodyBox_SelectionChanged;
        RichBodyBox.PreviewKeyDown += RichBodyBox_PreviewKeyDown;
        DataObject.AddPastingHandler(RichBodyBox, RichBodyBox_Pasting);
        CommandManager.AddPreviewExecutedHandler(RichBodyBox, RichBodyBox_PreviewExecuted);
        DataObject.AddCopyingHandler(RichBodyBox, RichBodyBox_Copying);
        Closing += OnWindowClosing;
        ShowExitStopped = text => SafeModal.MessageBox(this, text, Strings.Compose_ExitStoppedTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
        ConfirmSaveOnClose = () =>
        {
            var r = MessageBox.Show(this,
                Strings.Compose_SaveDraftQuestion,
                Strings.Compose_SaveDraftQuestionTitle,
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            return Task.FromResult<bool?>(r switch
            {
                MessageBoxResult.Yes => true,
                MessageBoxResult.No  => false,
                _                    => null,
            });
        };

        // Auto-save: quiet periodic draft saves. Success shows in the status row
        // only; a failure is announced once (Status category) by the VM event.
        vm.AutoSaveFailed += message =>
            AccessibilityHelper.Announce(this, message, category: AnnouncementCategory.Status);
        // The "kept on this computer" notice is background news: held until the user pauses, so
        // it does not cut into what the screen reader is reading mid-edit (#901).
        vm.AutoSaveNotice += QueueAutoSaveNotice;
        Closed += (_, _) =>
        {
            _autoSaveNoticeTimer?.Stop();
            _autoSaveNotice.Clear();
        };
        var cfg = _configService.Load();
        if (cfg.AutoSaveDrafts)
        {
            _autoSaveTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(Math.Clamp(cfg.AutoSaveIntervalSeconds, 30, 600)),
            };
            _autoSaveTimer.Tick += (_, _) => _ = _vm.AutoSaveAsync();
            _autoSaveTimer.Start();
            Closed += (_, _) => _autoSaveTimer.Stop();
        }
    }

    private DispatcherTimer? _autoSaveTimer;

    // #901: the auto-save notice waits for this long with no key or caret move in the window.
    private readonly QuietTimeAnnouncement _autoSaveNotice = new(TimeSpan.FromSeconds(2));
    private DispatcherTimer? _autoSaveNoticeTimer;

    /// <summary>The clock the auto-save notice's pause is measured by; tests replace it.</summary>
    internal Func<DateTime> NoticeClock { get; set; } = () => DateTime.UtcNow;

    /// <summary>Holds the auto-save notice until the user pauses, then says it (Status category).</summary>
    internal void QueueAutoSaveNotice(string message)
    {
        _autoSaveNotice.Queue(message, NoticeClock());
        if (_autoSaveNoticeTimer == null)
        {
            _autoSaveNoticeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _autoSaveNoticeTimer.Tick += (_, _) => FlushAutoSaveNoticeIfQuiet();
        }
        _autoSaveNoticeTimer.Start();
    }

    /// <summary>A key or caret move: a held notice waits for the next pause.</summary>
    private void NoteEditingActivity()
    {
        if (_autoSaveNotice.IsPending) _autoSaveNotice.NoteActivity(NoticeClock());
    }

    /// <summary>Says the held notice if the user has paused long enough; the timer's tick.</summary>
    internal void FlushAutoSaveNoticeIfQuiet()
    {
        var text = _autoSaveNotice.TakeIfQuiet(NoticeClock());
        if (text == null) return;
        _autoSaveNoticeTimer?.Stop();
        AccessibilityHelper.Announce(this, text, category: AnnouncementCategory.Status);
    }

    private MarkdownPreviewWindow? _previewWindow;

    /// <summary>
    /// Invoked when a dirty window is closing to ask whether to save the draft.
    /// Returns true = save, false = discard, null = cancel (keep open).
    /// Set to null in headless/test contexts to skip the dialog and discard.
    /// </summary>
    internal Func<Task<bool?>>? ConfirmSaveOnClose { get; set; }

    /// <summary>
    /// Tells the user an exit stopped because this message could not be saved (#1323): a message box
    /// owned by this window. Replaced in tests.
    /// </summary>
    internal Action<string> ShowExitStopped { get; set; }

    /// <summary>The text of the box <see cref="ShowExitStopped"/> shows, given why the save failed.</summary>
    internal static string ExitStoppedMessage(string? reason) =>
        string.IsNullOrWhiteSpace(reason)
            ? Strings.Compose_ExitStopped
            : Strings.Compose_ExitStopped + Environment.NewLine + Environment.NewLine + reason;

    /// <summary>True while File, Exit is closing this window (<see cref="CloseForExitAsync"/>).</summary>
    private bool _closingForExit;

    /// <summary>
    /// Set once Windows has said the session is ending (sign-out or shutdown). The app then closes
    /// every window with Cancel ignored, so a message with nothing unsaved closes without
    /// "Save Draft?" rather than holding up the sign-out (#1349). Set by the main window's
    /// SessionEnding handler; WPF shuts the app down after that event, so it is never cleared.
    /// </summary>
    internal static bool SessionEnding { get; set; }
    /// <summary>True when the Yes save asked for during that close failed.</summary>
    private bool _exitSaveFailed;

    // ── Autocomplete ─────────────────────────────────────────────────────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource src)
            src.AddHook(SuppressMenuActivationHook);
    }

    private IntPtr SuppressMenuActivationHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_KEYUP      = 0x0101;
        const int WM_SYSKEYUP   = 0x0105;
        const int WM_SYSCOMMAND = 0x0112;
        const int VK_MENU       = 0x12;   // Alt key
        const int SC_KEYMENU    = 0xF100;

        // WM_KEYUP(VK_MENU): Alt released. Eat it before DefWindowProc generates
        // WM_SYSCOMMAND/SC_KEYMENU AND before WPF's AccessKeyManager/Menu can respond
        // to the key-up event. Without this interception, both paths can activate the
        // menu bar regardless of WPF-level e.Handled flags.
        if ((msg == WM_KEYUP || msg == WM_SYSKEYUP) && wParam.ToInt32() == VK_MENU)
        {
            LogService.Debug($"[AltMenu] hook saw {(msg == WM_KEYUP ? "WM_KEYUP" : "WM_SYSKEYUP")}(VK_MENU), suppress={_suppressNextMenuActivation}");
            if (_suppressNextMenuActivation)
            {
                _suppressNextMenuActivation = false;
                handled = true;
                return IntPtr.Zero;
            }
        }

        // Belt-and-suspenders: catch SC_KEYMENU in case DefWindowProc generated it
        // via a path the above didn't intercept (e.g. WM_SYSKEYUP from Alt itself).
        if (msg == WM_SYSCOMMAND && (wParam.ToInt32() & 0xFFF0) == SC_KEYMENU)
        {
            LogService.Debug($"[AltMenu] hook saw WM_SYSCOMMAND/SC_KEYMENU wParam=0x{wParam.ToInt32():X}, suppress={_suppressNextMenuActivation}");
            if (_suppressNextMenuActivation)
            {
                _suppressNextMenuActivation = false;
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void AddressBox_IsKeyboardFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue)
        {
            // Focus arrived in this address box.  If there are already chips, announce
            // them so the user knows the field isn't empty — without this, a screen
            // reader lands on the edit cursor after all the chips and just says "Edit".
            if (!_suppressNextFocusAnnouncement)
            {
                var box = (TokenizedAddressBox)sender;
                var chips = box.GetChips();
                if (chips.Count > 0)
                {
                    var text = chips.Count <= 5
                        ? string.Join(", ", chips.Select(c => c.Label))
                        : StringsHelper.Format(Strings.Compose_AddressCount, chips.Count);
                    AccessibilityHelper.Announce(this, text, category: AnnouncementCategory.Result);
                }
            }
            _suppressNextFocusAnnouncement = false;
        }
        // Focus leaving the field closes the suggestion list: AddressSuggestionController.
    }

    /// <summary>
    /// Swallows Enter on the From combo when its dropdown is closed, and confirms the
    /// chosen account out loud instead. Arrowing through a closed combo already changes
    /// the selected account, so Enter has nothing left to select — but WPF lets an
    /// unhandled Enter travel on to any default button, which used to send the message
    /// (issue #201). The Send button is no longer IsDefault; this keeps the reported
    /// gesture inert even if a default button is reintroduced.
    /// Enter with the dropdown open is left alone so the combo can commit the highlighted
    /// item and close normally — DropDownClosed does the announcing on that path.
    /// </summary>
    private void FromCombo_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Return && Keyboard.Modifiers == ModifierKeys.None && !FromCombo.IsDropDownOpen)
        {
            e.Handled = true;
            // Enter here is an explicit "use this account", so confirm it even when the
            // account did not change — the user asked, so answer.
            AnnounceSenderAccount(onlyIfChanged: false);
        }
    }

    /// <summary>The account last announced as the From address, so a settled choice is announced once.</summary>
    private Guid? _announcedSenderAccountId;

    /// <summary>
    /// Announces the sending account as a Result — it is the outcome of an action the user
    /// just took, not background progress. Called when the choice settles: Enter on the
    /// closed combo, the dropdown closing, or focus leaving the combo. Announcing on every
    /// SelectionChanged would speak over the screen reader's own reading of each account
    /// name while arrowing through the closed combo.
    /// </summary>
    private void AnnounceSenderAccount(bool onlyIfChanged)
    {
        var account = _vm.SenderAccount;
        if (account is null) return;
        if (onlyIfChanged && account.Id == _announcedSenderAccountId) return;

        _announcedSenderAccountId = account.Id;
        AccessibilityHelper.Announce(this,
            StringsHelper.Format(Strings.Compose_FromAccountUsed, account.AccountLabel),
            category: AnnouncementCategory.Result);
    }

    // ── Address helpers ───────────────────────────────────────────────────────

    private void CommitAllAddressInputs()
    {
        foreach (var box in new[] { ToBox, CcBox, BccBox })
            box.CommitPendingInput();
    }

    private async Task AddChipToContacts(string displayName, string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var existing = await _contactService.SearchContactsAsync(email, cts.Token);
        var dup = existing.FirstOrDefault(c =>
            c.EmailAddress.Equals(email, StringComparison.OrdinalIgnoreCase));
        if (dup != null)
        {
            // SetStatusOutcome, not StatusText plus a separate Announce: assigning StatusText
            // already announces it through the binding above, so announcing again here queued the
            // same sentence twice under one activity id.
            _vm.SetStatusOutcome(StringsHelper.Format(Strings.Compose_AlreadyInAddressBook, email));
        }
        else
        {
            await _contactService.UpsertContactAsync(new Models.ContactModel
            {
                DisplayName = displayName,
                EmailAddress = email
            });
            var label = string.IsNullOrWhiteSpace(displayName) ? email : $"{displayName} ({email})";
            _vm.SetStatusOutcome(StringsHelper.Format(Strings.Compose_AddedToAddressBook, label));
        }
    }

    // ── Ctrl+K: Check Addresses ───────────────────────────────────────────────

    private async void CheckAddresses()
    {
        // Check what is typed too, as Outlook's Check Names does: text left in a box would otherwise
        // be skipped or reported as "No addresses to check."
        CommitAllAddressInputs();
        int total = ToBox.GetChips().Count + CcBox.GetChips().Count + BccBox.GetChips().Count;
        if (total == 0)
        {
            AccessibilityHelper.Announce(this, Strings.Compose_NoAddressesToCheck, category: AnnouncementCategory.Result);
            return;
        }

        int resolved = 0, invalid = 0;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        foreach (var box in new[] { ToBox, CcBox, BccBox })
        {
            var chips = box.GetChips().ToList();
            for (int i = 0; i < chips.Count; i++)
            {
                if (cts.IsCancellationRequested) break;
                var chip = chips[i];

                if (!IsValidEmailAddress(chip.EmailAddress))
                {
                    if (!chip.EmailAddress.Contains('@'))
                    {
                        // Might be a bare name — try contact lookup
                        var results = await _contactService.SearchContactsAsync(chip.EmailAddress, cts.Token);
                        if (results.Count == 1)
                        {
                            box.UpdateChip(i, results[0].DisplayName ?? string.Empty, results[0].EmailAddress, isInvalid: false);
                            resolved++;
                        }
                        else
                        {
                            box.UpdateChip(i, chip.DisplayName, chip.EmailAddress, isInvalid: true);
                            invalid++;
                        }
                    }
                    else
                    {
                        box.UpdateChip(i, chip.DisplayName, chip.EmailAddress, isInvalid: true);
                        invalid++;
                    }
                }
                else if (string.IsNullOrWhiteSpace(chip.DisplayName))
                {
                    // Valid email — try to enrich with a contact display name
                    var results = await _contactService.SearchContactsAsync(chip.EmailAddress, cts.Token);
                    var match = results.FirstOrDefault(r =>
                        r.EmailAddress.Equals(chip.EmailAddress, StringComparison.OrdinalIgnoreCase));
                    if (match != null && !string.IsNullOrEmpty(match.DisplayName))
                    {
                        box.UpdateChip(i, match.DisplayName, chip.EmailAddress, isInvalid: false);
                        resolved++;
                    }
                }
            }
        }

        _vm.SetStatusOutcome(AddressCheckSummary(total, resolved, invalid));
    }

    /// <summary>What Check Addresses reports: the count checked, then what it found.</summary>
    internal static string AddressCheckSummary(int total, int resolved, int invalid)
    {
        var finding = invalid > 0 ? StringsHelper.Format(Strings.Compose_AddressesUnrecognized, invalid)
            : resolved > 0 ? StringsHelper.Format(Strings.Compose_AddressesResolved, resolved)
            : Strings.Compose_AddressesAllValid;
        // Two sentences, so each language words each whole; the count's plural is its own.
        return StringsHelper.Count(total, Strings.Compose_AddressesChecked_One, Strings.Compose_AddressesChecked_Other)
            + " " + finding;
    }

    private static bool IsValidEmailAddress(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) return false;
        try { return new MailAddress(email).Host.Contains('.'); }
        catch { return false; }
    }

    protected override void OnClosed(EventArgs e)
    {
        _windowClosed = true;
        _vm.CommitTypedAddressesRequested -= CommitAllAddressInputs;
        // Belt-and-suspenders: OnWindowClosing already closed the Spelling
        // dialog silently, but close paths that bypass it must not leave the
        // owned dialog to fire its completion UI against this dead window.
        CloseSpellCheckDialogSilently();
        _pendingImages.Clear();
        _imageDialog?.Close();
        // Cancels a still-running address search, so it unwinds via OperationCanceledException.
        _suggestions?.Dispose();
        _vm.Dispose();
        base.OnClosed(e);
    }

    /// <summary>True while "Save Draft?" is up or the save it asked for is running.</summary>
    private bool _closeDecisionPending;
    private bool _windowClosed;

    /// <summary>Raised when a close was asked for and the window stays open: Cancel, or a save that failed.</summary>
    internal event Action? CloseAbandoned;

    /// <summary>
    /// Completes when the draft clean-up this window's close started has finished (#1349): see
    /// <see cref="ComposeViewModel.PendingCloseWork"/>. Each read waits for what is running then.
    /// </summary>
    internal Task PendingCloseWork => _vm.PendingCloseWork;

    /// <summary>True once No discarded this window's auto-saved copies, so exit's wait is removing them.</summary>
    internal bool DraftsDiscarded => _vm.DraftsDiscarded;

    /// <summary>
    /// Closes this window for File, Exit (#1323), asking "Save Draft?" as any close does, and
    /// completes once the window has closed (true) or the user kept it open (false). Exit waits on
    /// this before shutting the app down. Shutting down closes every window with its Cancel ignored,
    /// so a close-time save still running then went on to call Close on a window already closing:
    /// the "unexpected error", and then the question again.
    /// </summary>
    internal Task<bool> CloseForExitAsync()
    {
        if (_windowClosed) return Task.FromResult(true);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnClosedForExit(object? s, EventArgs e) => done.TrySetResult(true);
        void OnAbandoned() => done.TrySetResult(false);
        Closed += OnClosedForExit;
        CloseAbandoned += OnAbandoned;
        _closingForExit = true;
        _exitSaveFailed = false;
        try
        {
            // With several messages open, the question is asked over the one it is about.
            // A minimized one is restored first, so the question is not asked over nothing.
            if (IsVisible)
            {
                if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
                Activate();
            }
            Close();
        }
        catch (InvalidOperationException ex)
        {
            // Already closing on some other path; that close finishes the job.
            LogService.Log("Compose: closing for exit while already closing", ex);
        }
        // A close that neither finished nor is waiting on a question or a save kept the window open.
        if (!_windowClosed && !_closeDecisionPending) done.TrySetResult(false);
        return Unhook(done.Task);

        async Task<bool> Unhook(Task<bool> result)
        {
            try
            {
                var closed = await result;
                // After the Closing handler has returned (the result completes asynchronously), so the
                // box is not shown from inside a close. The box carries the reason the status line
                // would have announced.
                if (!closed && _exitSaveFailed && !_windowClosed)
                    ShowExitStopped(ExitStoppedMessage(_vm.StatusText));
                return closed;
            }
            finally
            {
                Closed -= OnClosedForExit;
                CloseAbandoned -= OnAbandoned;
                _closingForExit = false;
                _exitSaveFailed = false;
            }
        }
    }

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        // A second close while the question or its save is under way (shutdown closes every window,
        // the main window closes its compose windows) must not ask again: the first answer stands.
        if (_closeDecisionPending)
        {
            e.Cancel = true;
            return;
        }

        _vm.CancelAutoSave();
        _previewWindow?.Close();
        CloseSpellCheckDialogSilently();

        // An address still being typed reaches the message only when it is committed (comma,
        // semicolon, or focus leaving the box). Escape closes without focus leaving, so an address
        // typed in To and nothing else was lost without the Save Draft question (#1305). A typed
        // address counts as unsaved; it is committed only once the user chooses to save, so Cancel
        // leaves the box exactly as it was. A bare name isn't counted: a draft can't keep it.
        var typing = ToBox.HasPendingAddress || CcBox.HasPendingAddress || BccBox.HasPendingAddress;

        // If the message was sent, or nothing was edited or typed in a message the user saved or
        // opened from Drafts, let the window close freely: whatever auto-save wrote since is the
        // message as it stands, so it becomes the draft. A message only auto-save ever kept still
        // asks, since the user never chose to keep it (#1349).
        if (!_vm.ShouldAskSaveOnClose(typing, SessionEnding))
        {
            if (!_vm.IsSent) _vm.KeepAutoSavedCopy();
            return;
        }

        // Prevent the window from closing until the user decides.
        e.Cancel = true;
        _closeDecisionPending = true;
        try
        {
            // ConfirmSaveOnClose is null in headless/test contexts — discard without asking.
            // The question takes focus out of this window, which leaves an address box's typed text as
            // it is, so Cancel comes back to it as typed (#1305).
            var confirm = ConfirmSaveOnClose;
            var asking = confirm != null ? confirm() : Task.FromResult<bool?>(false);
            // The real question is a synchronous message box, so the answer is usually here before
            // this handler returns; Closing can then simply be let through.
            var inHandler = asking.IsCompleted;
            var decision = await asking;

            if (decision == null)
            {
                _closeDecisionPending = false;
                _vm.ResumeAutoSave();
                CloseAbandoned?.Invoke();
                return; // cancelled — keep window open
            }

            if (decision == false)
            {
                // No: what auto-save wrote goes too, as in Outlook (#1349). The removal runs on after
                // the window has closed; File, Exit waits for it.
                _vm.DiscardAutoSavedCopy();
                _closeDecisionPending = false;
                CloseNow(e, inHandler);
                return;
            }

            // Yes with nothing unsaved: the auto-saved copy already holds the message as it stands, so
            // it stays. Writing it again would be a needless round trip that could fail and hold the
            // window open.
            if (!_vm.IsDirty && !typing)
            {
                _vm.KeepAutoSavedCopy();
                _closeDecisionPending = false;
                CloseNow(e, inHandler);
                return;
            }

            // decision == true: save the draft first, with what was being typed in the address boxes.
            CommitAllAddressInputs();
            var saving = _vm.SaveDraftCommand.ExecuteAsync(null);
            inHandler &= saving.IsCompleted;
            await saving;
            _closeDecisionPending = false;
            // Only when neither the server nor the local Outbox took the draft does the window stay open
            // (--online mode, or SQLite itself is broken). Deciding this by string-matching "failed" in
            // the status text missed "No Drafts folder found" and discarded the message (#637).
            if (_vm.LastSaveOutcome is not (DraftSaveOutcome.SavedToServer or DraftSaveOutcome.SavedLocally))
            {
                if (_closingForExit) _exitSaveFailed = true;
                _vm.ResumeAutoSave();
                CloseAbandoned?.Invoke();
                return;
            }
            // Saved: the copy just written is the message, and a hung auto-save landing later goes (#1349).
            _vm.KeepAutoSavedCopy();
            CloseNow(e, inHandler);
        }
        catch
        {
            _closeDecisionPending = false;
            _vm.ResumeAutoSave();
            CloseAbandoned?.Invoke();
            throw;
        }
    }

    /// <summary>
    /// Lets the close go ahead once "Save Draft?" has been answered. While the Closing handler is
    /// still running (the question is a synchronous box, so No answers within it) un-cancelling is
    /// enough. After an await the handler has long returned, and the window is closed afresh, unless
    /// it closed meanwhile (the app shutting down closes windows with their Cancel ignored).
    /// </summary>
    private void CloseNow(CancelEventArgs e, bool inHandler)
    {
        Closing -= OnWindowClosing;
        if (inHandler)
        {
            e.Cancel = false;
            return;
        }
        if (_windowClosed) return;
        try { Close(); }
        catch (InvalidOperationException ex)
        {
            // Already being closed by the app shutting down: that close completes it.
            LogService.Log("Compose: the window was already closing after Save Draft?", ex);
        }
    }

    // Alt+A (compose.focusAttachments, issue #439): move focus to this draft's attachment list,
    // the same gesture that reaches the attachment list of an open message. Selects the first
    // item so the screen reader lands on an attachment rather than the empty list shell. The
    // list is collapsed when the draft has no attachments, so announce that instead of moving
    // focus to a hidden control. Ctrl+Shift+A remains "Add Attachments…".
    private void FocusAttachmentList()
    {
        if (AttachmentList.Visibility == Visibility.Visible && AttachmentList.Items.Count > 0)
            AttachmentList.Focus();
        else
            AccessibilityHelper.Announce(this, Strings.Compose_NoAttachments,
                interrupt: true, category: AnnouncementCategory.Result);
    }

    // Selecting the first item lives here rather than in FocusAttachmentList so Tab (TabIndex 6)
    // and Alt+A land in the same place — on an attachment, not on the empty list shell. Same
    // pattern as the reading pane and MessageWindow.
    private void AttachmentList_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // GotKeyboardFocus bubbles; only act when focus landed on the ListBox itself, not on a
        // child ListBoxItem that already has it.
        if (!ReferenceEquals(e.OriginalSource, AttachmentList)) return;
        if (AttachmentList.Items.Count == 0) return;

        if (AttachmentList.SelectedIndex < 0)
            AttachmentList.SelectedIndex = 0;

        var container = AttachmentList.ItemContainerGenerator
            .ContainerFromIndex(AttachmentList.SelectedIndex);
        if (container is ListBoxItem item)
            item.Focus();
    }

    // Delete key removes selected attachment from the compose list.
    private void AttachmentList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && AttachmentList.SelectedItem is AttachmentModel a)
        {
            _vm.RemoveAttachmentCommand.Execute(a);
            e.Handled = true;
        }
    }

    // Drag-and-drop: accept file drops anywhere on the compose window.
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    // Files dropped on the message body are handled by Editor_PreviewDrop (#729); a handled
    // preview event never reaches this one.
    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            await AttachFilesAsync(files.Where(f => f != null).ToList());
    }

    // Alt+U → Subject field; Alt+M → From combo; Alt+Y → Body; Ctrl+V with files → add attachments; Escape → cancel.
    // Ctrl+Shift+P → Command Palette; F7 → Check Spelling dialog; Ctrl+F7 / Ctrl+Shift+F7 → inline misspelling navigation.
    // Ctrl+Enter → Send message (secondary shortcut alongside Alt+S).
    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        NoteEditingActivity();

        // Ctrl+Shift+P: open the command palette
        if (e.Key == Key.P && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            OpenCommandPalette();
            e.Handled = true;
            return;
        }

        // F6 / Shift+F6: move between the header fields, the formatting toolbar, the body and the
        // bottom row (#1304). A focus-only navigation key, hardcoded like the main window's. Both
        // bodies are WPF text boxes, so the key reaches this preview handler from inside them and
        // needs no relay. An open menu keeps the key.
        if (e.Key == Key.F6 && Keyboard.FocusedElement is not MenuItem
            && (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift))
        {
            CycleFocusStop(forward: Keyboard.Modifiers == ModifierKeys.None);
            e.Handled = true;
            return;
        }

        // Ctrl+Enter: send the message (secondary shortcut alongside Alt+S)
        if (e.Key == Key.Return && Keyboard.Modifiers == ModifierKeys.Control)
        {
            CommitAllAddressInputs();
            if (_vm.SendCommand.CanExecute(null))
                _vm.SendCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Ctrl+V: if the clipboard contains files, paste them as attachments
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && Clipboard.ContainsFileDropList())
        {
            var files = Clipboard.GetFileDropList().Cast<string>().Where(f => f != null).ToList();
            e.Handled = true;
            // Pasted into the body of a rich message, pictures go in the body (#729); anything
            // else, and every file pasted anywhere else, is attached as before.
            if (BodyBox.IsKeyboardFocusWithin || RichBodyBox.IsKeyboardFocusWithin)
                await TakeFilesIntoBodyAsync(files);
            else
                await AttachFilesAsync(files);
            return;
        }

        // Ctrl+V with a picture alone on the clipboard, in the body: describe it and put it in.
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && TryPastePicture())
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            // Transient UI consumes Escape itself: an open menu (focus sits on a
            // MenuItem) or an open combo dropdown must close without closing the
            // whole compose window. This preview handler tunnels ahead of them,
            // so step aside instead of cancelling.
            if (Keyboard.FocusedElement is MenuItem
                || FromCombo.IsDropDownOpen
                || ModeSelector.IsDropDownOpen
                || ParagraphStyleCombo.IsDropDownOpen
                || AutoCompletePopup.IsOpen
                || _previewWindow != null)
            {
                _previewWindow?.Close();
                return;
            }
            _vm.CancelCommand.Execute(null);
            e.Handled = true;
            return;
        }
        else if (e.SystemKey == _subjectAccessKey && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            SubjectBox.Focus();
            SubjectBox.SelectAll();
            e.Handled = true;
            _suppressNextMenuActivation = true;
            LogService.Debug("[AltMenu] Subject access key handled; arming suppress");
        }
        else if (e.SystemKey == _fromAccessKey && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            FromCombo.Focus();
            FromCombo.IsDropDownOpen = true;
            e.Handled = true;
            _suppressNextMenuActivation = true;
            LogService.Debug("[AltMenu] From access key handled; arming suppress");
        }
        else if (e.SystemKey == Key.Y && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            FocusActiveEditor();
            e.Handled = true;
            _suppressNextMenuActivation = true;
            LogService.Debug("[AltMenu] Alt+Y handled; arming suppress");
        }

        // ── Registry-based compose commands ──────────────────────────────────
        if (e.Handled) return;  // already dispatched above — don't double-execute
        var key = e.Key == Key.System ? e.SystemKey
            : e.Key == Key.ImeProcessed ? e.ImeProcessedKey
            : e.Key;
        var modifiers = Keyboard.Modifiers;
        var cmd = _registry.FindByGesture(key, modifiers);
        if (cmd != null && (cmd.IsAvailable?.Invoke() ?? true))
        {
            LogService.Debug($"[AltMenu] registry cmd '{cmd.Id}' (modifiers={modifiers}) handled; arming suppress={((modifiers & ModifierKeys.Alt) != 0)}");
            cmd.Execute();
            e.Handled = true;
            if ((modifiers & ModifierKeys.Alt) != 0)
                _suppressNextMenuActivation = true;
        }
    }

    /// <summary>
    /// Takes the Subject and From access keys from their labels' text, for the Alt+letter handling
    /// in Window_PreviewKeyDown and for what a screen reader is told the key is.
    /// </summary>
    private void WireLabelAccessKeys()
    {
        var subject = SubjectLabel.Content as string;
        var from = FromLabel.Content as string;
        _subjectAccessKey = LabelAccessKey.KeyOf(subject);
        _fromAccessKey = LabelAccessKey.KeyOf(from);
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(SubjectBox, LabelAccessKey.GestureOf(subject) ?? string.Empty);
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(FromCombo, LabelAccessKey.GestureOf(from) ?? string.Empty);
    }

    // Belt-and-suspenders: if the WndProc hook above didn't eat the Alt key release
    // (e.g. the window is closing so the hook is gone), handle the WPF-level event
    // here. Note: Alt release arrives as e.Key=Key.LeftAlt (WM_KEYUP, not WM_SYSKEYUP),
    // so do NOT check Key.System — that condition never fires for the Alt key UP.
    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!_suppressNextMenuActivation) return;
        if (e.Key == Key.LeftAlt || e.Key == Key.RightAlt)
        {
            LogService.Debug($"[AltMenu] Window_PreviewKeyUp suppressing Key={e.Key}");
            _suppressNextMenuActivation = false;
            e.Handled = true;
        }
    }

    /// <summary>
    /// When the caret moves into a misspelled word during normal cursor navigation,
    /// announce it to screen readers so users hear about spelling errors without
    /// needing to press F7.
    /// </summary>
    private void BodyBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        NoteEditingActivity();
        if (_suppressSpellingAnnouncement) return;
        if (_caretMovedByTyping) return;
        if (!_configService.Load().AnnounceSpellingWhileNavigating) return;
        AnnounceSpellingAtCurrentPosition();
    }

    private void RichBodyBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        NoteEditingActivity();
        SyncParagraphStyleCombo();
        if (_suppressFormattingAnnouncement) return;
        if (_vm.CurrentMode != ComposeMode.Html) return;

        var config = _configService.Load();
        AnnounceBlockTypeIfChanged(config);

        if (!_suppressSpellingAnnouncement && !_caretMovedByTyping && config.AnnounceSpellingWhileNavigating)
            AnnounceSpellingAtCurrentPosition();
    }

    /// <summary>
    /// Says the kind of block the caret is in ("Heading 2", "Quote") when it differs
    /// from the last one said — only with the "announce formatting while navigating"
    /// setting on.
    /// </summary>
    private void AnnounceBlockTypeIfChanged(ConfigModel config)
    {
        if (!config.AnnounceFormattingWhileNavigating) return;
        var blockType = BlockTypeLabel(RichBodyBox.Selection.Start.Paragraph);
        if (blockType == _lastAnnouncedBlockType) return;
        _lastAnnouncedBlockType = blockType;
        AccessibilityHelper.Announce(this, blockType, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// Pre-warms spell-checking at Background dispatcher priority so it runs after the
    /// window has shown.
    ///
    /// Enabling <see cref="SpellCheck"/> spins up WPF's Natural-Language speller,
    /// whose COM class-object activation (<c>NLGSpellerInterop.NlGetClassObject</c>)
    /// is a synchronous, pump-waiting call on the STA UI thread. When it ran during
    /// <c>InitializeComponent()</c> — while the window's control tree was being built
    /// — it could intermittently never return and freeze the whole app (AppHangB1,
    /// issue #181), a window badly widened by x64-on-ARM64 emulation. Deferring to
    /// Background priority moves the activation off the construction path to a point
    /// where the dispatcher is already pumping normally, so it no longer blocks the
    /// window from opening.
    ///
    /// Skipped when "Check spelling as I type" is off (<see cref="ConfigModel.CheckSpellingAsYouType"/>,
    /// #883): WPF's background check of a long pasted text with many unknown words blocks
    /// the window for seconds (dotnet/wpf#6106). The spell checker is then turned on only by
    /// the commands that ask for it, through <see cref="EnsureSpellCheckEnabled"/>.
    /// </summary>
    private void EnableSpellCheckDeferred()
    {
        if (!_checkSpellingAsYouType) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            // The window may have closed before this queued op ran; nothing to enable.
            if (!IsLoaded) return;
            EnsureSpellCheckEnabled();
        }));
    }

    /// <summary>
    /// Enables spell-check on the three editors and registers the custom dictionary,
    /// exactly once. Idempotent. Called from the deferred pre-warm
    /// (<see cref="EnableSpellCheckDeferred"/>) and, as a safety net, from every
    /// spell-check entry point (F7 dialog, Next/Previous misspelling, navigation
    /// announcement) so a spell action taken in the brief window before the deferred
    /// callback fires never runs against a disabled speller — which would silently
    /// return no errors and falsely report "no misspellings" (#181 follow-up). The
    /// custom dictionary is registered after enabling, since it also touches the
    /// speller.
    /// </summary>
    private void EnsureSpellCheckEnabled()
    {
        if (_spellCheckEnabled) return;
        _spellCheckEnabled = true;
        foreach (var editor in new TextBoxBase[] { SubjectBox, BodyBox, RichBodyBox })
            SpellCheck.SetIsEnabled(editor, true);
        RegisterCustomDictionary();
    }

    /// <summary>
    /// (Re-)registers the custom dictionary lexicon on every spell-checked editor.
    /// Remove-then-add forces WPF to re-read the file, which is how a word added
    /// mid-session stops being flagged without reopening the window.
    /// </summary>
    private void RegisterCustomDictionary()
    {
        // With the speller still off ("Check spelling as I type" off, #883) there is nothing to
        // refresh; EnsureSpellCheckEnabled registers the dictionary when it turns the speller on.
        if (!_spellCheckEnabled) return;
        if (_customDictionary == null) return;
        if (!System.IO.File.Exists(_customDictionary.DictionaryPath)) return;

        var uri = new Uri(_customDictionary.DictionaryPath);
        foreach (var editor in new TextBoxBase[] { BodyBox, RichBodyBox, SubjectBox })
        {
            var dictionaries = SpellCheck.GetCustomDictionaries(editor);
            dictionaries.Remove(uri);
            dictionaries.Add(uri);
        }
    }

    private void ClearSpellingContext()
    {
        _lastAnnouncedSpellingIndex = -1;
        _richSpellingWordStart = null;
        _richSpellingWordEnd = null;
        _currentSpellingWordStart = -1;
        _currentSpellingWordEnd = -1;
        _currentSpellingWord = null;
        _currentSpellingSuggestions = null;
    }

    /// <param name="prefix">Said first, in the same announcement (plain text and Markdown only).</param>
    private void AnnounceSpellingAtCurrentPosition(string? prefix = null)
    {
        // Caret moves and typing must not turn the speller on when the user has turned
        // "Check spelling as I type" off (#883): only F7 and Ctrl+F7 / Ctrl+Shift+F7 do.
        if (!_spellCheckEnabled && !_checkSpellingAsYouType) return;
        EnsureSpellCheckEnabled();
        if (_vm.CurrentMode == ComposeMode.Html)
        {
            AnnounceSpellingAtRichPosition();
            return;
        }

        var text = BodyBox.Text;
        if (string.IsNullOrEmpty(text)) return;

        int caret = BodyBox.CaretIndex;
        int checkIndex = (caret > 0 && caret == text.Length) ? caret - 1 : caret;
        if (checkIndex < 0 || checkIndex >= text.Length)
        {
            ClearSpellingContext();
            return;
        }

        var error = BodyBox.GetSpellingError(checkIndex);
        if (error == null)
        {
            ClearSpellingContext();
            return;
        }

        int wordStart = checkIndex;
        while (wordStart > 0 && !char.IsWhiteSpace(text[wordStart - 1]))
            wordStart--;
        int wordEnd = checkIndex;
        while (wordEnd < text.Length && !char.IsWhiteSpace(text[wordEnd]))
            wordEnd++;

        // The speller checks the pieces of a web or email address as words; they are not
        // misspellings (#902), and must not leave suggestions for Alt+1/2/3 to apply either.
        int errorStart = BodyBox.GetSpellingErrorStart(checkIndex);
        if (SpellScan.IsInAddress(text, errorStart >= 0 ? errorStart : checkIndex))
        {
            ClearSpellingContext();
            return;
        }

        if (wordStart == _lastAnnouncedSpellingIndex) return;
        _lastAnnouncedSpellingIndex = wordStart;

        var word = text.Substring(wordStart, wordEnd - wordStart);
        var suggestions = error.Suggestions.Take(3).ToList();

        _currentSpellingWordStart = wordStart;
        _currentSpellingWordEnd = wordEnd;
        _currentSpellingWord = word;
        _currentSpellingSuggestions = suggestions;

        AccessibilityHelper.Announce(this, prefix + BuildSpellingAnnouncement(word, suggestions),
            category: AnnouncementCategory.Result);
    }

    private void AnnounceSpellingAtRichPosition()
    {
        var pos = RichBodyBox.CaretPosition;
        var error = RichBodyBox.GetSpellingError(pos);
        if (error == null)
        {
            // CaretPosition may be at the end of a selected word (one position past the
            // error boundary), so check one insertion position back before giving up.
            var prev = pos.GetNextInsertionPosition(LogicalDirection.Backward);
            if (prev != null) error = RichBodyBox.GetSpellingError(prev);
            if (error == null) { ClearSpellingContext(); return; }
            pos = prev!;
        }

        var wordRange = RichBodyBox.GetSpellingErrorRange(pos);
        if (wordRange == null) { ClearSpellingContext(); return; }
        // Not a misspelling: part of a web or email address (#902).
        if (SpellScan.IsInAddress(wordRange)) { ClearSpellingContext(); return; }

        if (_richSpellingWordStart != null &&
            _richSpellingWordStart.CompareTo(wordRange.Start) == 0)
            return;

        _richSpellingWordStart = wordRange.Start;
        _richSpellingWordEnd   = wordRange.End;

        var suggestions = error.Suggestions.Take(3).ToList();
        _currentSpellingSuggestions = suggestions;

        AccessibilityHelper.Announce(this, BuildSpellingAnnouncement(wordRange.Text, suggestions),
            category: AnnouncementCategory.Result);
    }

    private void ResetSpellingTypingTimer()
    {
        if (_spellingTypingTimer == null)
        {
            _spellingTypingTimer = new DispatcherTimer { Interval = SpellingTypingDelay };
            _spellingTypingTimer.Tick += (_, _) =>
            {
                _spellingTypingTimer!.Stop();
                AnnounceSpellingAtCurrentPosition();
            };
        }
        _spellingTypingTimer.Stop();
        _spellingTypingTimer.Start();
    }

    private string BuildSpellingAnnouncement(string word, List<string> suggestions)
    {
        var cfg = _configService.Load();
        return SpellingAnnouncement(word, suggestions, cfg.AnnounceSpellingSuggestions, cfg.SpellingSuggestionsVerbosity);
    }

    /// <summary>What is said at a misspelled word, with its suggestions as Settings asks.</summary>
    internal static string SpellingAnnouncement(string word, IReadOnlyList<string> suggestions, bool withSuggestions, string verbosity)
    {
        if (!withSuggestions || suggestions.Count == 0)
            return StringsHelper.Format(Strings.Compose_Misspelling, word);
        var list = verbosity == "justSuggestions"
            ? string.Join(", ", suggestions)
            : string.Join(", ", suggestions.Select((s, i) => $"{i + 1}: {s}"));
        return StringsHelper.Format(Strings.Compose_MisspellingWithSuggestions, word, list);
    }

    private static bool IsTypingKey(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != ModifierKeys.None)
            return false;

        return key switch
        {
            Key.Back or Key.Delete or Key.Return or Key.Tab or Key.Escape or Key.Space or
            Key.Left or Key.Right or Key.Up or Key.Down or
            Key.Home or Key.End or Key.PageUp or Key.PageDown or
            Key.F1  or Key.F2  or Key.F3  or Key.F4  or Key.F5  or Key.F6  or
            Key.F7  or Key.F8  or Key.F9  or Key.F10 or Key.F11 or Key.F12 or
            Key.Insert or Key.PrintScreen or Key.Pause or Key.Scroll or
            Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or
            Key.LeftAlt   or Key.RightAlt   or Key.LWin or Key.RWin or
            Key.CapsLock  or Key.NumLock    or Key.Apps or Key.Sleep => false,
            _ => true
        };
    }

    /// <summary>
    /// Typing detection for spelling announcements, Alt+1/2/3 quick replace,
    /// and Markdown list indent/dedent on Tab.
    /// </summary>
    private void BodyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        _caretMovedByTyping = IsTypingKey(e.Key, e.KeyboardDevice.Modifiers);
        if (_caretMovedByTyping && _configService.Load().AnnounceSpellingWhileTyping)
            ResetSpellingTypingTimer();
        else if (!_caretMovedByTyping)
            _spellingTypingTimer?.Stop();

        // Alt+1/2/3: replace the current misspelled word with the corresponding suggestion.
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0
            && _currentSpellingSuggestions is { Count: > 0 }
            && _currentSpellingWordStart >= 0
            && _currentSpellingWordEnd > _currentSpellingWordStart)
        {
            int suggestionIndex = e.SystemKey switch
            {
                Key.D1 => 0,
                Key.D2 => 1,
                Key.D3 => 2,
                _ => -1
            };
            if (suggestionIndex >= 0 && suggestionIndex < _currentSpellingSuggestions.Count)
            {
                ReplaceCurrentPlainMisspelling(_currentSpellingSuggestions[suggestionIndex]);
                e.Handled = true;
                // Arm Alt-menu suppression so the Alt key release that follows this
                // Alt+digit shortcut does not activate the menu bar (focus stealing).
                _suppressNextMenuActivation = true;
                return;
            }
        }

        // Tab/Shift+Tab on a list line in Markdown mode: indent or dedent.
        if (e.Key == Key.Tab && _vm.CurrentMode == ComposeMode.Markdown
            && (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift))
        {
            var isShift = Keyboard.Modifiers == ModifierKeys.Shift;
            var edit = isShift
                ? MarkdownEditing.DedentListItem(BodyBox.Text, BodyBox.CaretIndex)
                : MarkdownEditing.IndentListItem(BodyBox.Text, BodyBox.CaretIndex);
            if (edit.HasValue)
            {
                ApplyMarkdownEdit(edit.Value);
                e.Handled = true;
                return;
            }
        }

        // Shift+Tab when not consumed by list dedent above: move focus back to the
        // previous header field. AcceptsTab=True blocks WPF's natural tab-navigation
        // for Shift+Tab just as it does for forward Tab.
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            ((UIElement)sender).MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
            e.Handled = true;
            return;
        }

        // Spelling keys (F7 dialog, Ctrl+F7 / Ctrl+Shift+F7 inline) dispatch
        // through the command registry in Window_PreviewKeyDown — no hardcoded
        // branch here, so user rebinds always win.
    }

    /// <summary>
    /// Inserts a block of text (a template) at the caret of the editor in use, on lines of its
    /// own and as one undo step. It used to be appended to the end of a plain body, glued to the
    /// last line (#888), and spliced into the middle of an HTML line (#889). The caret ends
    /// after the inserted text.
    /// </summary>
    internal void InsertTextAtCaret(string text)
    {
        if (_vm.CurrentMode != ComposeMode.Html)
        {
            int caret = BodyBox.SelectionStart;
            // Decide the line breaks from the text as it will be once the selection is replaced.
            var remaining = BodyBox.Text.Remove(caret, BodyBox.SelectionLength);
            var (insert, caretAfter) = TextInsertion.LinesAt(remaining, caret, text);
            BodyBox.SelectedText = insert;
            BodyBox.Select(caret + caretAfter, 0);
            BodyBox.Focus();
            return;
        }

        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        RichBodyBox.BeginChange();
        try
        {
            if (!RichBodyBox.Selection.IsEmpty) RichBodyBox.Selection.Text = string.Empty;
            var caret = RichBodyBox.Selection.Start;
            var para = caret.Paragraph;
            if (para == null)
            {
                RichBodyBox.Selection.Text = text; // not in a paragraph: nowhere to put blocks
                return;
            }

            // The template goes in as new paragraphs of plain text beside the caret's paragraph,
            // never into it: text added to a paragraph, or split off one, takes on its heading,
            // code or bold formatting (as Enter does, see HandleRichEnter).
            var newParas = lines.Select(l => new Paragraph(new Run(l))).ToList();
            bool atStart = new TextRange(para.ContentStart, caret).Text.Length == 0;
            bool atEnd = new TextRange(caret, para.ContentEnd).Text.Length == 0;
            var siblings = para.SiblingBlocks!;
            if (atStart && atEnd)
            {
                foreach (var p in newParas) siblings.InsertBefore(para, p);
                siblings.Remove(para); // the template fills the empty line, as in plain text
            }
            else if (atStart)
            {
                foreach (var p in newParas) siblings.InsertBefore(para, p);
            }
            else if (atEnd)
            {
                Block after = para;
                foreach (var p in newParas) { siblings.InsertAfter(after, p); after = p; }
            }
            else
            {
                var rest = caret.InsertParagraphBreak().Paragraph!;
                foreach (var p in newParas) rest.SiblingBlocks!.InsertBefore(rest, p);
            }
            var end = newParas[^1].ContentEnd;
            RichBodyBox.Selection.Select(end, end);
        }
        finally
        {
            RichBodyBox.EndChange();
        }
        RichBodyBox.Focus();
    }

    /// <summary>
    /// Alt+1/2/3 in plain text and Markdown: replaces the misspelling last announced with
    /// <paramref name="replacement"/>. The stored offsets are only trusted while the word is
    /// still there — typing since the announcement shifts the text under them, and replacing
    /// at stale offsets mangled the message (#885). When it has moved, the misspelling at the
    /// caret is announced afresh instead, after saying nothing was replaced, so the next Alt+1
    /// acts on what the user just heard.
    /// The edit goes through the selection so it is one undo step (#886); assigning
    /// <c>Text</c> wiped the undo history.
    /// </summary>
    internal void ReplaceCurrentPlainMisspelling(string replacement)
    {
        var text = BodyBox.Text;
        int start = _currentSpellingWordStart, end = _currentSpellingWordEnd;
        bool stillThere = start >= 0 && end > start && end <= text.Length
                          && text.AsSpan(start, end - start).SequenceEqual(_currentSpellingWord);
        if (!stillThere)
        {
            var nothingReplaced = Strings.Compose_NothingReplaced + " ";
            ClearSpellingContext();
            AnnounceSpellingAtCurrentPosition(nothingReplaced);
            if (_currentSpellingWordStart < 0)
                AccessibilityHelper.Announce(this, nothingReplaced + Strings.Compose_NoMisspellingAtCursor,
                    category: AnnouncementCategory.Result);
            return;
        }

        // Saved and restored, not lowered outright, so an F7 session's suppression survives.
        var wasSuppressed = _suppressSpellingAnnouncement;
        _suppressSpellingAnnouncement = true;
        try
        {
            BodyBox.Select(start, end - start);
            BodyBox.SelectedText = replacement;
            BodyBox.Select(start + replacement.Length, 0);
        }
        finally { _suppressSpellingAnnouncement = wasSuppressed; }

        BodyBox.Focus();
        AccessibilityHelper.Announce(this, StringsHelper.Format(Strings.Compose_ReplacedWith, replacement),
            category: AnnouncementCategory.Result);
        ClearSpellingContext();
    }

    private void RichBodyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        _caretMovedByTyping = IsTypingKey(e.Key, e.KeyboardDevice.Modifiers);
        if (_caretMovedByTyping && _configService.Load().AnnounceSpellingWhileTyping)
            ResetSpellingTypingTimer();
        else if (!_caretMovedByTyping)
            _spellingTypingTimer?.Stop();

        // Alt+1/2/3: replace the current misspelled word with the corresponding suggestion.
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0
            && _currentSpellingSuggestions is { Count: > 0 }
            && _richSpellingWordStart != null && _richSpellingWordEnd != null)
        {
            int suggestionIndex = e.SystemKey switch
            {
                Key.D1 => 0,
                Key.D2 => 1,
                Key.D3 => 2,
                _ => -1
            };
            if (suggestionIndex >= 0 && suggestionIndex < _currentSpellingSuggestions.Count)
            {
                var replacement = _currentSpellingSuggestions[suggestionIndex];
                // Use the stored TextPointers directly — re-fetching via GetSpellingErrorRange
                // can return null when the word is selected or the caret is past its boundary.
                var wordRange = new TextRange(_richSpellingWordStart, _richSpellingWordEnd);

                _suppressFormattingAnnouncement = true;
                wordRange.Text = replacement;
                RichBodyBox.Selection.Select(wordRange.End, wordRange.End);
                _suppressFormattingAnnouncement = false;

                AccessibilityHelper.Announce(this, StringsHelper.Format(Strings.Compose_ReplacedWith, replacement),
                    category: AnnouncementCategory.Result);
                ClearSpellingContext();
                e.Handled = true;
                // Arm Alt-menu suppression so the Alt key release that follows this
                // Alt+digit shortcut does not activate the menu bar (focus stealing).
                _suppressNextMenuActivation = true;
                return;
            }
        }

        if (e.Key == Key.Return && Keyboard.Modifiers == ModifierKeys.None && RichBodyBox.Selection.IsEmpty)
        {
            if (HandleRichEnter())
            {
                e.Handled = true;
                _vm.MarkBodyDirty();
            }
            return;
        }

        if (e.Key != Key.Tab) return;
        if (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift) return;

        var para = RichBodyBox.CaretPosition.Paragraph;
        if (para?.Parent is not ListItem)
        {
            // Shift+Tab from a non-list paragraph: move focus back to the previous
            // header field. AcceptsTab=True blocks the natural WPF focus navigation
            // for both Tab and Shift+Tab, so we have to do it explicitly.
            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                ((UIElement)sender).MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
                e.Handled = true;
            }
            return;
        }

        _suppressFormattingAnnouncement = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
            EditingCommands.DecreaseIndentation.Execute(null, RichBodyBox);
        else
            EditingCommands.IncreaseIndentation.Execute(null, RichBodyBox);
        _suppressFormattingAnnouncement = false;

        e.Handled = true;
        _vm.MarkBodyDirty();

        var newPara = RichBodyBox.CaretPosition.Paragraph;
        var label = BlockTypeLabel(newPara);
        _lastAnnouncedBlockType = label;
        AccessibilityHelper.Announce(this, label, category: AnnouncementCategory.Result);
    }

    /// <summary>
    /// Enter in the rich editor where the default paragraph break is wrong. Returns
    /// true when it handled the key.
    /// <list type="bullet">
    /// <item>On an empty line directly inside a quote, Enter ends the quote: the line
    /// moves out of it (splitting the quote when it is in the middle), as in other
    /// mail editors. Anywhere else in a quote, Enter continues the quote.</item>
    /// <item>At the end of a heading, the new line is normal text, as in Word and
    /// Outlook; splitting a heading elsewhere leaves both halves headings. WPF copies
    /// the heading's size and weight to the new paragraph whether or not it copies
    /// our tag, so both halves are set explicitly rather than trusting either.</item>
    /// </list>
    /// </summary>
    internal bool HandleRichEnter()
    {
        var para = RichBodyBox.CaretPosition.Paragraph;
        if (para is null) return false;

        bool isEmpty = new TextRange(para.ContentStart, para.ContentEnd).Text.Length == 0;
        if (isEmpty && RichTextDocumentConverter.IsQuote(para.Parent as Block))
        {
            // RemoveQuote changes nothing when it cannot; then Enter is left to the editor.
            bool removed = false;
            RunBlockEdit(() => removed = RichTextBlockEditing.RemoveQuote(para, para));
            if (!removed) return false;
            var depth = RichTextDocumentConverter.QuoteDepth(para);
            AnnounceFormatting(depth == 0 ? Strings.ComposeFormat_QuoteOff : BlockLabels.WithQuote(Strings.ComposeFormat_NormalText, depth, plainParagraph: true));
            return true;
        }

        int level = RichTextBlockEditing.HeadingLevel(para);
        if (level == 0) return false;

        bool atEnd = new TextRange(RichBodyBox.CaretPosition, para.ContentEnd).Text.Length == 0;
        bool atStart = !atEnd && new TextRange(para.ContentStart, RichBodyBox.CaretPosition).Text.Length == 0;

        _suppressFormattingAnnouncement = true;
        // One change block, so a single Undo takes back the break and the style fix-up together.
        RichBodyBox.BeginChange();
        try
        {
            EditingCommands.EnterParagraphBreak.Execute(null, RichBodyBox);
            var after = RichBodyBox.CaretPosition.Paragraph;
            var before = after?.PreviousBlock as Paragraph;
            if (after != null) RichTextBlockEditing.SetHeading(after, atEnd ? 0 : level);
            if (before != null) RichTextBlockEditing.SetHeading(before, atStart ? 0 : level);
        }
        finally
        {
            RichBodyBox.EndChange();
            _suppressFormattingAnnouncement = false;
        }
        SyncParagraphStyleCombo();
        AnnounceBlockTypeIfChanged(_configService.Load());
        return true;
    }

    // ── Command Palette ──────────────────────────────────────────────────────

    private void RegisterComposeCommands()
    {
        // Ctrl+N opens another new message, as in the main window and Outlook (#1350).
        _registry.Register(new CommandDefinition(
            id: "compose.newMessage", category: Strings.Commands_CategoryCompose, title: Strings.MainVm_CmdNewMessage,
            execute: () => _vm.NewMessageCommand.Execute(null),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "compose.send", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdSend,
            execute: () => { CommitAllAddressInputs(); _vm.SendCommand.Execute(null); },
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "compose.saveDraft", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdSaveDraft,
            execute: () => _vm.SaveDraftCommand.Execute(null),
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "compose.addAttachments", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdAddAttachments,
            execute: () => _vm.AddAttachmentsCommand.Execute(null),
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.focusAttachments", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdFocusAttachments,
            execute: FocusAttachmentList,
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "compose.insertTemplate", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdInsertTemplate,
            execute: () => _vm.InsertTemplateCommand.Execute(null)));

        _registry.Register(new CommandDefinition(
            id: "compose.saveAsTemplate", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdSaveAsTemplate,
            execute: () => _vm.SaveAsTemplateCommand.Execute(null)));

        _registry.Register(new CommandDefinition(
            id: "compose.cancel", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdCancel,
            execute: () => _vm.CancelCommand.Execute(null),
            defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None));

        _registry.Register(new CommandDefinition(
            id: "compose.focusBody", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdFocusBody,
            execute: FocusActiveEditor,
            defaultKey: Key.Y, defaultModifiers: ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "compose.checkAddresses", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdCheckAddresses,
            execute: CheckAddresses,
            defaultKey: Key.K, defaultModifiers: ModifierKeys.Control,
            // Ctrl+K is Outlook's key for both: Insert Link in the message body (#729), Check
            // Addresses everywhere else. FindByGesture picks whichever is available.
            isAvailable: () => !IsInRichBody()));

        // F7 is the full Check Spelling dialog (classic word-processor binding);
        // inline navigation moved to Ctrl+F7 / Ctrl+Shift+F7. User overrides in
        // hotkeys.json take precedence over these defaults as always.
        _registry.Register(new CommandDefinition(
            id: "compose.checkSpelling", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdCheckSpelling,
            execute: CheckSpelling,
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.None,
            isAvailable: () => _vm.IsSpellNavAvailable));

        _registry.Register(new CommandDefinition(
            id: "compose.nextMisspelling", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdNextMisspelling,
            execute: () => NavigateSpellingError(forward: true),
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "compose.prevMisspelling", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdPreviousMisspelling,
            execute: () => NavigateSpellingError(forward: false),
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleSpellingAnnouncements", category: Strings.Commands_CategoryCompose,
            title: Strings.Compose_CmdToggleSpelling,
            execute: ToggleSpellingAnnouncements));

        _registry.Register(new CommandDefinition(
            id: "compose.repeatSpelling", category: Strings.Commands_CategoryCompose,
            title: Strings.Compose_CmdRepeatSpelling,
            execute: RepeatSpellingAnnouncement,
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.Alt));

        RegisterRichComposeCommands();

        _registry.Register(new CommandDefinition(
            id: "compose.openAddressBook", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdAddressBook,
            execute: OpenAddressBook,
            defaultKey: Key.B, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.announceAutoSave", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdAnnounceAutoSave,
            execute: () => AccessibilityHelper.Announce(this,
                string.IsNullOrEmpty(_vm.AutoSaveText) ? Strings.Compose_NotAutoSavedYet : _vm.AutoSaveText + ".",
                category: AnnouncementCategory.Result)));
    }

    private void OpenAddressBook()
    {
        var vm = new AddressBookViewModel(_contactService, contactSync: null, accountService: _vm.AccountService, configService: _configService,
            recipientHistory: _recipientHistory);
        vm.SetInsertActions(
            toAction:  c => ToBox.AddAddress(c.DisplayName ?? string.Empty, c.EmailAddress),
            ccAction:  c => CcBox.AddAddress(c.DisplayName ?? string.Empty, c.EmailAddress),
            bccAction: c => BccBox.AddAddress(c.DisplayName ?? string.Empty, c.EmailAddress));
        var win = new AddressBookWindow(vm) { Owner = this };
        win.ShowDialog();
    }

    /// <summary>
    /// Adds an address token to the To field. Called by <c>MainWindow</c> when
    /// the address book is opened standalone and the user picks a contact or group.
    /// </summary>
    public void AddToAddress(string name, string email)  => ToBox.AddAddress(name, email);
    public void AddCcAddress(string name, string email)  => CcBox.AddAddress(name, email);
    public void AddBccAddress(string name, string email) => BccBox.AddAddress(name, email);

    private void RepeatSpellingAnnouncement()
    {
        if (!_spellCheckEnabled && !_checkSpellingAsYouType)
        {
            // Nothing has been checked in this message yet (#883), so silence would sound
            // exactly like "this word is spelled correctly". Say why, and how to check.
            AccessibilityHelper.Announce(this,
                Strings.Compose_SpellCheckingOff,
                category: AnnouncementCategory.Result);
            return;
        }
        _lastAnnouncedSpellingIndex = -1;
        AnnounceSpellingAtCurrentPosition();
    }

    private void ToggleSpellingAnnouncements()
    {
        var cfg = _configService.Load();
        cfg.AnnounceSpellingWhileNavigating = !cfg.AnnounceSpellingWhileNavigating;
        _configService.Save(cfg);
        AccessibilityHelper.Announce(this,
            cfg.AnnounceSpellingWhileNavigating ? Strings.Compose_SpellingAnnouncementsOn : Strings.Compose_SpellingAnnouncementsOff,
            interrupt: true, category: AnnouncementCategory.Result, force: true);
    }

    private void OpenCommandPalette()
    {
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var palette = new CommandPaletteWindow(_registry) { Owner = this };
        palette.ShowDialog();
        (previousFocus ?? BodyBox).Focus();
    }

    private async void OpenPreview()
    {
        if (_previewWindow != null)
        {
            _previewWindow.Close();
            return;
        }
        var fragment = await WithPreviewPicturesAsync(_vm.GetBodyHtml());
        if (_previewWindow != null || !IsLoaded) return; // opened twice, or closed, while pictures were prepared
        _previewWindow = new MarkdownPreviewWindow(_vm.Subject, fragment,
            _themeService?.BuildMessageCss(forceOnContent: false),
            composeTo: request => _vm.ComposeFromLink(request)) { Owner = this };
        _previewWindow.Closed += (_, _) => { _previewWindow = null; FocusActiveEditor(); };
        _previewWindow.Show();
    }

    // ── Check Spelling (full dialog) ─────────────────────────────────────────

    private SpellCheckDialog? _spellCheckDialog;

    /// <summary>
    /// F7 / Tools → Check Spelling…: runs the full dialog-based spelling review.
    /// Body first (whichever editor the current mode uses), then the subject,
    /// then a completion confirmation. The dialog is modeless per the Modal
    /// Dialog Rules — it live-updates this window's editors while open.
    /// </summary>
    // True while this window's close is proceeding (or when the Spelling dialog
    // is being closed programmatically as part of it). The dialog's Closed
    // handler must not announce, show a MessageBox, or move focus on a window
    // that is tearing down.
    private bool _spellCheckDialogClosingSilently;

    private void CheckSpelling()
    {
        EnsureSpellCheckEnabled();

        // One session at a time: a second F7 returns to the open dialog.
        if (_spellCheckDialog != null)
        {
            _spellCheckDialog.Activate();
            return;
        }

        // Bound the body scan to the user's own text, stopping before the quoted/forwarded original
        // that Reply/Forward seeds below it (issue #228). Recomputed each session from the live
        // editor, so user edits above the quote don't invalidate it.
        ISpellCheckSource bodySource;
        if (_vm.CurrentMode == ComposeMode.Html)
        {
            var quoteStart = SpellScan.QuoteBoundaryPointer(RichBodyBox.Document);
            bodySource = new RichTextBoxSpellSource(RichBodyBox, SpellCheckRegion.Body, quoteStart);
        }
        else
        {
            var quoteIdx = SpellScan.QuoteBoundaryIndex(BodyBox.Text);
            bodySource = new TextBoxSpellSource(BodyBox, SpellCheckRegion.Body, quoteIdx >= 0 ? quoteIdx : null);
        }
        var sources = new List<ISpellCheckSource>
        {
            bodySource,
            new TextBoxSpellSource(SubjectBox, SpellCheckRegion.Subject),
        };
        var vm = new SpellCheckDialogViewModel(sources, _customDictionary);
        var previousFocus = Keyboard.FocusedElement as IInputElement;

        // The session drives editor selection programmatically; keep the inline
        // navigating/formatting announcements quiet until it ends. The finally
        // restores them if the scan or dialog setup throws, so a spell-engine
        // failure cannot leave announcements suppressed for the window's lifetime.
        _suppressSpellingAnnouncement = true;
        _suppressFormattingAnnouncement = true;
        var sessionStarted = false;
        try
        {
            if (!vm.MoveNext())
            {
                FinishSpellCheckSession(vm, () => previousFocus?.Focus());
                return;
            }

            var dialog = new SpellCheckDialog(vm) { Owner = this };
            _spellCheckDialog = dialog;
            dialog.Closed += (_, _) =>
            {
                _spellCheckDialog = null;
                if (_spellCheckDialogClosingSilently)
                    return;

                FinishSpellCheckSession(vm, () =>
                {
                    // The last word worked on is still selected in its editor;
                    // land focus there.
                    if (vm.LastPresentedRegion == SpellCheckRegion.Subject)
                        SubjectBox.Focus();
                    else
                        FocusActiveEditor();
                });
            };
            dialog.Show();
            sessionStarted = true;
        }
        finally
        {
            if (!sessionStarted)
            {
                _spellCheckDialog = null;
                _suppressSpellingAnnouncement = false;
                _suppressFormattingAnnouncement = false;
            }
        }
    }

    /// <summary>
    /// Common teardown for a spelling session: restore the suppressed inline
    /// announcements, clear stale inline spelling offsets, report the outcome
    /// (completed or canceled — corrections already applied are ordinary editor
    /// edits and are kept either way), then restore focus.
    /// </summary>
    private void FinishSpellCheckSession(SpellCheckDialogViewModel vm, Action restoreFocus)
    {
        _suppressSpellingAnnouncement = false;
        _suppressFormattingAnnouncement = false;
        ClearSpellingContext();

        if (vm.IsCompleted)
        {
            AccessibilityHelper.Announce(this, vm.CompletionAnnouncement,
                category: AnnouncementCategory.Result);
            MessageBox.Show(this, vm.CompletionText, Strings.Compose_SpellingTitle,
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            AccessibilityHelper.Announce(this, vm.CancelAnnouncement,
                category: AnnouncementCategory.Result);
        }

        restoreFocus();
    }

    /// <summary>
    /// Closes an open Spelling dialog without its usual completion/cancel UI.
    /// Used when the compose window itself is closing: announcing, popping a
    /// MessageBox, or moving focus on a tearing-down window is wrong (and the
    /// WPF owned-window auto-close would do exactly that via the Closed handler).
    /// </summary>
    private void CloseSpellCheckDialogSilently()
    {
        if (_spellCheckDialog == null) return;
        _spellCheckDialogClosingSilently = true;
        try { _spellCheckDialog.Close(); }
        finally { _spellCheckDialogClosingSilently = false; }
        _suppressSpellingAnnouncement = false;
        _suppressFormattingAnnouncement = false;
    }

    internal void NavigateSpellingError(bool forward)
    {
        EnsureSpellCheckEnabled();
        if (_vm.CurrentMode == ComposeMode.Html)
        {
            NavigateSpellingErrorInRichBox(forward);
            return;
        }

        var text = BodyBox.Text;
        if (string.IsNullOrEmpty(text)) return;

        // TextBox.CaretIndex is the selection's START, so after Ctrl+F7 has selected a misspelling,
        // searching forward from it found the same word again. Forward starts after the selection;
        // backward from its start. With no selection both are the caret, which keeps a misspelling
        // the caret sits inside as the one found.
        int from = forward ? BodyBox.SelectionStart + BodyBox.SelectionLength : BodyBox.SelectionStart;
        int foundIndex = SpellScan.FindReportableErrorIndex(BodyBox, from, forward);

        if (foundIndex >= 0)
        {
            var (wordStart, wordEnd) = SpellScan.ExpandWord(text, foundIndex);

            // Selecting the word moves the caret into it, which would run the navigation
            // announcement for the same misspelling just before the one below (#898).
            // _lastAnnouncedSpellingIndex is set first too, so a SelectionChanged that arrives
            // after the flag is lowered is still recognised as this word.
            _lastAnnouncedSpellingIndex = wordStart;
            var wasSuppressed = _suppressSpellingAnnouncement;
            _suppressSpellingAnnouncement = true;
            try
            {
                BodyBox.SelectionStart = wordStart;
                BodyBox.SelectionLength = wordEnd - wordStart;
                BodyBox.Focus();
            }
            finally { _suppressSpellingAnnouncement = wasSuppressed; }

            var word = text.Substring(wordStart, wordEnd - wordStart);
            var suggestions = BodyBox.GetSpellingError(foundIndex)
                ?.Suggestions.Take(3).ToList() ?? new List<string>();

            _currentSpellingWordStart = wordStart;
            _currentSpellingWordEnd = wordEnd;
            _currentSpellingWord = word;
            _currentSpellingSuggestions = suggestions;

            AccessibilityHelper.Announce(this, BuildSpellingAnnouncement(word, suggestions),
                category: AnnouncementCategory.Result);
        }
        else
        {
            ClearSpellingContext();
            AccessibilityHelper.Announce(this, Strings.Compose_NoMisspellingsFound,
                category: AnnouncementCategory.Result);
        }
    }

    private void NavigateSpellingErrorInRichBox(bool forward)
    {
        if (SpellScan.FindErrorRange(RichBodyBox, forward) is ({ } errorPos, { } wordRange))
        {
            // As in plain text (#898): the selection change must not announce this word too.
            _richSpellingWordStart = wordRange.Start;
            var wasSuppressed = _suppressSpellingAnnouncement;
            _suppressSpellingAnnouncement = true;
            try
            {
                RichBodyBox.Selection.Select(wordRange.Start, wordRange.End);
                RichBodyBox.Focus();
            }
            finally { _suppressSpellingAnnouncement = wasSuppressed; }

            var error = RichBodyBox.GetSpellingError(errorPos);
            var suggestions = error?.Suggestions.Take(3).ToList() ?? new List<string>();
            _currentSpellingSuggestions = suggestions;
            _richSpellingWordStart = wordRange.Start;
            _richSpellingWordEnd   = wordRange.End;

            AccessibilityHelper.Announce(this, BuildSpellingAnnouncement(wordRange.Text, suggestions),
                category: AnnouncementCategory.Result);
        }
        else
        {
            ClearSpellingContext();
            AccessibilityHelper.Announce(this, Strings.Compose_NoMisspellingsFound, category: AnnouncementCategory.Result);
        }
    }

    // ── Rich compose: modes, formatting, preview ─────────────────────────────
    //
    // Three editing modes share the body area. Plain Text and Markdown use
    // BodyBox (TextBox); HTML mode uses RichBodyBox — a native RichTextBox, so
    // screen readers stay in their normal edit cursor (no embedded browser, no
    // virtual cursor). Conversions run through the ViewModel; this code-behind
    // only swaps visibility, serializes the FlowDocument, and announces state.

    private bool _suppressRichTextChanged;
    private bool _syncingModeSelector;

    private void WireRichCompose()
    {
        _vm.RichBodyProvider = () => RichTextDocumentConverter.Snapshot(RichBodyBox.Document);
        _vm.RichHtmlProvider = () => RichTextDocumentConverter.ToHtml(RichBodyBox.Document);
        _vm.EditorPictureIdsProvider = EditorPictureIds;

        // The editor keeps its original FlowDocument for the window's lifetime.
        // Replacing RichTextBox.Document breaks UIA: the automation peer stays
        // bound to the first document's text container, so screen readers would
        // permanently read the stale (empty) document. All loads mutate Blocks
        // in place via LoadInto instead.
        RichBodyBox.Document.FontFamily = new FontFamily("Segoe UI");
        RichBodyBox.Document.FontSize = 13;
        RichBodyBox.Document.PagePadding = new Thickness(4);

        _vm.LoadHtmlIntoEditorRequested += html =>
        {
            // Programmatic load is not a user edit — don't mark the draft dirty.
            // finally: a stuck suppress flag would silently stop dirty-tracking
            // for the window's lifetime.
            _suppressRichTextChanged = true;
            _suppressFormattingAnnouncement = true;
            _lastAnnouncedBlockType = null;
            try
            {
                RichTextDocumentConverter.LoadInto(RichBodyBox, html, ResolveEditorImage);
                RichBodyBox.CaretPosition = RichBodyBox.Document.ContentStart;
            }
            finally
            {
                _suppressRichTextChanged = false;
                _suppressFormattingAnnouncement = false;
            }
        };

        _vm.InsertTextIntoEditorRequested += InsertTextAtCaret;

        // Compose is modeless and can stay open across a theme switch. The rich
        // editor reads theme brushes (blockquote foreground, table borders, code
        // font) once at build time, so those go stale on a switch — rebuild from
        // the document's own HTML with fresh tokens. Paired unsubscribe in Closed.
        if (_themeService != null)
        {
            _themeService.ThemeChanged += OnThemeChangedRefreshRichBody;
            Closed += (_, _) => _themeService.ThemeChanged -= OnThemeChangedRefreshRichBody;
        }

        SyncModeSelector();
    }

    /// <summary>
    /// Applies the initial editing mode after the View's event handlers are wired:
    /// the view model decides which (<see cref="ComposeViewModel.InitialMode"/>).
    /// </summary>
    private void ApplyDefaultComposeMode()
    {
        var config = _configService.Load();
        var targetMode = _vm.InitialMode(config.DefaultComposeMode, config.ReplyInOriginalFormat);

        if (targetMode == ComposeMode.PlainText) return;
        _vm.SetMode(targetMode);
    }

    /// <summary>
    /// Rebuilds the rich editor's document from its own HTML so theme-dependent
    /// brushes (blockquote foreground, table borders, code font) pick up the new
    /// theme. Runs off ThemeChanged; not a user edit, so the draft stays clean and
    /// the caret is restored by offset. Same content ⇒ identical structure, so the
    /// offset round-trips.
    /// </summary>
    private void OnThemeChangedRefreshRichBody(object? sender, EventArgs e)
    {
        if (RichBodyBox.Document.Blocks.Count == 0) return;

        var html = RichTextDocumentConverter.ToHtml(RichBodyBox.Document);
        var caretOffset = RichBodyBox.Document.ContentStart.GetOffsetToPosition(RichBodyBox.CaretPosition);

        _suppressRichTextChanged = true;
        _suppressFormattingAnnouncement = true;
        _lastAnnouncedBlockType = null;
        try
        {
            RichTextDocumentConverter.LoadInto(RichBodyBox, html, ResolveEditorImage);
        }
        finally
        {
            _suppressRichTextChanged = false;
            _suppressFormattingAnnouncement = false;
        }

        RichBodyBox.CaretPosition =
            RichBodyBox.Document.ContentStart.GetPositionAtOffset(caretOffset) ?? RichBodyBox.Document.ContentEnd;
    }

    private void RichBodyBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Before anything else, and for every change: a screen reader's query against a stale
        // automation tree ends the process (#782).
        RichTextAutomationTree.Refresh(RichBodyBox, e);
        if (e.UndoAction is UndoAction.Undo or UndoAction.Redo)
        {
            RepairPictures();
            RichTextBlockEditing.ReconcileHeadingTags(RichBodyBox.Document);
            SyncParagraphStyleCombo();
        }
        if (!_suppressRichTextChanged)
            _vm.MarkBodyDirty();
    }

    private void FocusActiveEditor()
    {
        if (_vm.CurrentMode == ComposeMode.Html)
            RichBodyBox.Focus();
        else
            BodyBox.Focus();
    }

    // ── F6 focus cycle (#1304) ───────────────────────────────────────────────

    /// <summary>
    /// Moves focus to the next F6 stop (the previous one with <paramref name="forward"/> false),
    /// skipping the formatting toolbar outside HTML mode and any stop that cannot take focus.
    /// </summary>
    internal void CycleFocusStop(bool forward)
    {
        var current = CurrentFocusStop();
        var toolbarShown = FormattingToolbarTray.IsVisible;
        var stop = current;
        // At most one try per stop: a stop with nothing focusable is passed over, not landed on.
        for (var i = 0; i < 4; i++)
        {
            var next = ComposeFocusCycle.Next(stop, forward, toolbarShown);
            if (next == current || FocusStop(next)) return;
            stop = next;
        }
    }

    /// <summary>The F6 stop holding focus, or null when focus is in none of them (a menu, say).</summary>
    internal ComposeFocusStop? CurrentFocusStop()
    {
        // Keyboard focus, which the window always has when F6 is pressed (focus in one of its popups
        // counts). The window's own record of its focused element is read only when it has none,
        // which happens in the tests that drive a window that is not active.
        var focused = (IsKeyboardFocusWithin ? Keyboard.FocusedElement : FocusManager.GetFocusedElement(this))
            as DependencyObject;
        return FocusStopOf(focused);
    }

    /// <summary>The F6 stop <paramref name="focused"/> belongs to, or null for none.</summary>
    internal ComposeFocusStop? FocusStopOf(DependencyObject? focused)
    {
        // An open drop-down's items live in a popup, outside the box's visual tree.
        if (focused is ComboBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) is { } box)
            focused = box;
        if (focused is not Visual visual) return null;

        bool In(Visual container) => ReferenceEquals(container, visual) || container.IsAncestorOf(visual);

        // The toolbar is its own focus scope, which also takes in the items moved to its overflow
        // popup when the window is narrow, outside the tray's visual tree.
        if (In(FormattingToolbarTray) || ReferenceEquals(FocusManager.GetFocusScope(focused), FormattingToolbar))
            return ComposeFocusStop.Toolbar;
        if (In(BodyBox) || In(RichBodyBox)) return ComposeFocusStop.Body;
        if (In(BottomRow)) return ComposeFocusStop.Buttons;
        // The address suggestions open in a popup, outside the form's visual tree.
        if (In(FormGrid) || In(SuggestionList)) return ComposeFocusStop.Header;
        return null;
    }

    /// <summary>Puts focus on <paramref name="stop"/>; false when nothing there could take it.</summary>
    private bool FocusStop(ComposeFocusStop stop)
    {
        // Whether Focus() moved keyboard focus is not the test: in a window that is not active it
        // moves only logical focus and returns false. A visible, enabled, focusable target is.
        var target = FocusTarget(stop);
        if (target == null) return false;
        if (ReferenceEquals(target, ToBox)) ToBox.FocusInput();
        else target.Focus();
        return true;
    }

    private UIElement? FocusTarget(ComposeFocusStop stop)
    {
        static bool Usable(UIElement e) => e.IsVisible && e.IsEnabled && e.Focusable;

        switch (stop)
        {
            case ComposeFocusStop.Header:
                // The first field in Tab order: From, or To when From can't take focus. The address
                // box itself is not focusable; FocusInput puts focus in its text field.
                return Usable(FromCombo) ? FromCombo : ToBox.IsVisible ? ToBox : null;

            case ComposeFocusStop.Toolbar:
                if (!FormattingToolbarTray.IsVisible) return null;
                // The item last used on the toolbar (the toolbar's focus scope remembers it), or its
                // first. F6 out of the open Paragraph style list leaves the scope remembering that
                // list's item, in a popup that is closed now: go back to its box. (After Enter in the
                // list the scope remembers the box itself.) Measured with real keys in
                // RealKeysBackToTheToolbarAfterTheStyleListLandOnTheBox.
                var last = FocusManager.GetFocusedElement(FormattingToolbar) as DependencyObject;
                if (last is ComboBoxItem listItem && ItemsControl.ItemsControlFromItemContainer(listItem) is ComboBox box)
                    last = box;
                if (last is UIElement remembered && Usable(remembered))
                    return remembered;
                return FormattingToolbar.Items.OfType<Control>().FirstOrDefault(Usable);

            case ComposeFocusStop.Body:
                UIElement editor = _vm.CurrentMode == ComposeMode.Html ? RichBodyBox : BodyBox;
                return editor;

            case ComposeFocusStop.Buttons:
                // The first in Tab order: Send, then the other buttons, then the Compose mode box.
                return (UIElement?)BottomButtons.Children.OfType<Button>().FirstOrDefault(Usable)
                       ?? (Usable(ModeSelector) ? ModeSelector : null);
        }
        return null;
    }

    /// <summary>Reacts to a mode change: swaps editors, toolbar, fonts, and announces.</summary>
    private void ApplyComposeMode()
    {
        var mode = _vm.CurrentMode;
        var bodyHadFocus = BodyBox.IsKeyboardFocusWithin || RichBodyBox.IsKeyboardFocusWithin;
        _suppressFormattingAnnouncement = true;
        _lastAnnouncedBlockType = null;

        FormattingToolbarTray.Visibility = mode == ComposeMode.Html ? Visibility.Visible : Visibility.Collapsed;
        RichBodyBox.Visibility           = mode == ComposeMode.Html ? Visibility.Visible : Visibility.Collapsed;
        BodyBox.Visibility               = mode == ComposeMode.Html ? Visibility.Collapsed : Visibility.Visible;
        BodyBox.FontFamily = mode == ComposeMode.Markdown ? new FontFamily("Consolas") : new FontFamily("Segoe UI");

        SyncModeSelector();
        SyncParagraphStyleCombo();
        if (bodyHadFocus)
            FocusActiveEditor();

        var switched = mode switch
        {
            ComposeMode.Markdown => Strings.Compose_SwitchedToMarkdown,
            ComposeMode.Html     => Strings.Compose_SwitchedToHtml,
            _                    => Strings.Compose_SwitchedToPlainText,
        };
        AccessibilityHelper.Announce(this, switched, category: AnnouncementCategory.Result);
        _suppressFormattingAnnouncement = false;
    }

    private void SyncModeSelector()
    {
        _syncingModeSelector = true;
        ModeSelector.SelectedIndex = _vm.CurrentMode switch
        {
            ComposeMode.Markdown => 1,
            ComposeMode.Html     => 2,
            _                    => 0,
        };
        _syncingModeSelector = false;

        // Radio-style check marks on the View menu's mode items.
        MenuModePlain.IsChecked    = _vm.CurrentMode == ComposeMode.PlainText;
        MenuModeMarkdown.IsChecked = _vm.CurrentMode == ComposeMode.Markdown;
        MenuModeHtml.IsChecked     = _vm.CurrentMode == ComposeMode.Html;
    }

    // ── Menu bar handlers (same dispatch as the equivalent shortcuts) ─────────

    private void MenuSend_Click(object sender, RoutedEventArgs e)
    {
        CommitAllAddressInputs();
        _vm.SendCommand.Execute(null);
    }

    private void MenuModePlain_Click(object sender, RoutedEventArgs e)    => _vm.SetMode(ComposeMode.PlainText);
    private void MenuModeMarkdown_Click(object sender, RoutedEventArgs e) => _vm.SetMode(ComposeMode.Markdown);
    private void MenuModeHtml_Click(object sender, RoutedEventArgs e)     => _vm.SetMode(ComposeMode.Html);

    /// <summary>
    /// WPF skips disabled menu items during arrow navigation, so when every
    /// Format item is grayed (Plain Text mode) an opened Format menu would be
    /// silent dead air. Announce why the items are unavailable instead.
    /// </summary>
    private void FormatMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (_vm.CurrentMode == ComposeMode.PlainText)
            AccessibilityHelper.Announce(this,
                Strings.Compose_FormattingNeedsRichMode,
                category: AnnouncementCategory.Hint);
    }

    private void MenuCheckSpelling_Click(object sender, RoutedEventArgs e)   => CheckSpelling();
    private void MenuNextMisspelling_Click(object sender, RoutedEventArgs e) => NavigateSpellingError(forward: true);
    private void MenuPrevMisspelling_Click(object sender, RoutedEventArgs e) => NavigateSpellingError(forward: false);
    private void MenuAnnounceFormatting_Click(object sender, RoutedEventArgs e) => AnnounceFormattingState();
    private void MenuShowFormatting_Click(object sender, RoutedEventArgs e)     => ShowFormatting();
    private void MenuAddressBook_Click(object sender, RoutedEventArgs e)     => OpenAddressBook();
    private void MenuCheckAddresses_Click(object sender, RoutedEventArgs e)  => CheckAddresses();
    private void MenuToggleSpelling_Click(object sender, RoutedEventArgs e)  => ToggleSpellingAnnouncements();
    private void MenuCommandPalette_Click(object sender, RoutedEventArgs e)  => OpenCommandPalette();
    private void MenuOpenPreview_Click(object sender, RoutedEventArgs e) => OpenPreview();

    private void ModeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingModeSelector) return;
        var requested = ModeSelector.SelectedIndex switch
        {
            1 => ComposeMode.Markdown,
            2 => ComposeMode.Html,
            _ => ComposeMode.PlainText,
        };
        if (requested == _vm.CurrentMode) return;
        if (!_vm.SetMode(requested))
            SyncModeSelector();   // user declined the confirmation — revert the selector
    }

    /// <summary>
    /// True when the caret is in the body of a Markdown or HTML message: where Ctrl+K inserts a link
    /// (elsewhere it is Check Addresses, #729, as in Outlook) and Alt+Enter opens Image Properties.
    /// </summary>
    private bool IsInRichBody() =>
        _vm.CurrentMode != ComposeMode.PlainText
        && (RichBodyBox.IsKeyboardFocusWithin || BodyBox.IsKeyboardFocusWithin);

    private void RegisterRichComposeCommands()
    {
        // Formatting works in both rich modes: HTML applies real formatting,
        // Markdown inserts the equivalent syntax.
        bool InRichMode() => _vm.CurrentMode != ComposeMode.PlainText;

        _registry.Register(new CommandDefinition(
            id: "compose.setModePlain", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdPlainText,
            execute: () => _vm.SetMode(ComposeMode.PlainText),
            defaultKey: Key.D1, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.setModeMarkdown", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdMarkdown,
            execute: () => _vm.SetMode(ComposeMode.Markdown),
            defaultKey: Key.D2, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.setModeHtml", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdHtml,
            execute: () => _vm.SetMode(ComposeMode.Html),
            defaultKey: Key.D3, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleBold", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdBold,
            execute: ToggleBold,
            defaultKey: Key.B, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleItalic", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdItalic,
            execute: ToggleItalic,
            defaultKey: Key.I, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleUnderline", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdUnderline,
            execute: ToggleUnderline,
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleStrikethrough", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdStrikethrough,
            execute: ToggleStrikethrough,
            defaultKey: Key.X, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.normalText", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdNormalText,
            execute: SetNormalText,
            defaultKey: Key.D0, defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt,
            isAvailable: InRichMode));

        Key[] headingKeys = [Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6];
        for (int level = 1; level <= 6; level++)
        {
            int headingLevel = level;
            _registry.Register(new CommandDefinition(
                id: $"compose.heading{level}", category: Strings.Commands_CategoryCompose, title: StringsHelper.Format(Strings.Compose_CmdHeading, level),
                execute: () => ApplyHeading(headingLevel),
                defaultKey: headingKeys[level - 1], defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt,
                isAvailable: InRichMode));
        }

        // Ctrl+Shift+9 is Gmail's key for Quote.
        _registry.Register(new CommandDefinition(
            id: "compose.quote", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdQuote,
            execute: ToggleQuote,
            defaultKey: Key.D9, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.bulletList", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdBulletList,
            execute: () => ToggleList(ordered: false),
            defaultKey: Key.L, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.numberedList", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdNumberedList,
            execute: () => ToggleList(ordered: true),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.insertLink", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdInsertLink,
            execute: InsertLink,
            defaultKey: Key.L, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        // Ctrl+K inserts a link from the message body, as in Outlook (#729); outside the body
        // the same key is Check Addresses. Ctrl+L above keeps working everywhere.
        _registry.Register(new CommandDefinition(
            id: "compose.insertLinkFromBody", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdInsertLinkFromBody,
            execute: InsertLink,
            defaultKey: Key.K, defaultModifiers: ModifierKeys.Control,
            isAvailable: IsInRichBody));

        _registry.Register(new CommandDefinition(
            id: "compose.insertImage", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdInsertImage,
            execute: InsertImage,
            defaultKey: Key.I, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.imageProperties", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdImageProperties,
            execute: ShowImageProperties,
            defaultKey: Key.Return, defaultModifiers: ModifierKeys.Alt,
            // From the body only: elsewhere the body's caret is out of sight, and a picture there
            // is not what the user is on.
            isAvailable: IsInRichBody));

        _registry.Register(new CommandDefinition(
            id: "compose.clearFormatting", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdClearFormatting,
            execute: ClearFormatting,
            defaultKey: Key.Space, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.queryFormatting", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdQueryFormatting,
            execute: AnnounceFormattingState,
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.showFormatting", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdShowFormatting,
            execute: ShowFormatting,
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.openPreview", category: Strings.Commands_CategoryCompose, title: Strings.Compose_CmdOpenPreview,
            execute: OpenPreview,
            defaultKey: Key.F8, defaultModifiers: ModifierKeys.None,
            isAvailable: () => _vm.IsPreviewAvailable));
    }

    // ── Formatting commands (HTML and Markdown modes) ─────────────────────────
    //
    // Every command dispatches by mode: HTML applies real formatting to the
    // RichTextBox; Markdown inserts the equivalent syntax into BodyBox through
    // MarkdownEditing (pure text operations, applied via SelectedText so each
    // toggle is one undo unit).

    /// <summary>
    /// Formatting feedback is announced deferred (ApplicationIdle) with
    /// interrupt. Menu invocations close the menu and restore focus to the
    /// editor, and the screen reader's focus speech ("Message body, edit")
    /// otherwise lands after — and silences — an immediate announcement.
    /// </summary>
    private void AnnounceFormatting(string text) =>
        Dispatcher.InvokeAsync(
            () => AccessibilityHelper.Announce(this, text, interrupt: true, category: AnnouncementCategory.Result),
            DispatcherPriority.ApplicationIdle);

    /// <summary>
    /// EditingCommands and selection formatting need the editor focused — palette
    /// and toolbar invocations arrive with focus elsewhere.
    /// </summary>
    private void EnsureRichEditorFocused()
    {
        if (!RichBodyBox.IsKeyboardFocusWithin)
            RichBodyBox.Focus();
    }

    private void ApplyMarkdownEdit(MarkdownEdit edit)
    {
        // Saved and restored, not lowered outright, so an F7 session's suppression survives.
        var wasSuppressed = _suppressSpellingAnnouncement;
        _suppressSpellingAnnouncement = true;
        try
        {
            BodyBox.Select(edit.ReplaceStart, edit.ReplaceLength);
            BodyBox.SelectedText = edit.Replacement;
            BodyBox.Select(edit.SelectionStart, edit.SelectionLength);
        }
        finally { _suppressSpellingAnnouncement = wasSuppressed; }
        if (!BodyBox.IsKeyboardFocusWithin)
            BodyBox.Focus();
    }

    private void ToggleMarkdownInline(string marker, string turnedOn, string turnedOff)
    {
        var edit = MarkdownEditing.ToggleInline(
            BodyBox.Text, BodyBox.SelectionStart, BodyBox.SelectionLength, marker);
        ApplyMarkdownEdit(edit);
        AnnounceFormatting(edit.TurnedOn ? turnedOn : turnedOff);
    }

    private void ToggleBold()
    {
        if (_vm.CurrentMode == ComposeMode.Markdown) { ToggleMarkdownInline("**", Strings.ComposeFormat_BoldOn, Strings.ComposeFormat_BoldOff); return; }
        EnsureRichEditorFocused();
        EditingCommands.ToggleBold.Execute(null, RichBodyBox);
        var on = Equals(RichBodyBox.Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold);
        AnnounceFormatting(on ? Strings.ComposeFormat_BoldOn : Strings.ComposeFormat_BoldOff);
    }

    private void ToggleItalic()
    {
        if (_vm.CurrentMode == ComposeMode.Markdown) { ToggleMarkdownInline("*", Strings.ComposeFormat_ItalicOn, Strings.ComposeFormat_ItalicOff); return; }
        EnsureRichEditorFocused();
        EditingCommands.ToggleItalic.Execute(null, RichBodyBox);
        var on = Equals(RichBodyBox.Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic);
        AnnounceFormatting(on ? Strings.ComposeFormat_ItalicOn : Strings.ComposeFormat_ItalicOff);
    }

    private void ToggleUnderline()
    {
        // Markdown writes underline as ++text++ (Markdig's Inserted extra renders <ins>).
        if (_vm.CurrentMode == ComposeMode.Markdown) { ToggleMarkdownInline("++", Strings.ComposeFormat_UnderlineOn, Strings.ComposeFormat_UnderlineOff); return; }
        EnsureRichEditorFocused();
        EditingCommands.ToggleUnderline.Execute(null, RichBodyBox);
        var on = SelectionHasDecoration(TextDecorationLocation.Underline);
        AnnounceFormatting(on ? Strings.ComposeFormat_UnderlineOn : Strings.ComposeFormat_UnderlineOff);
    }

    private void ToggleStrikethrough()
    {
        if (_vm.CurrentMode == ComposeMode.Markdown) { ToggleMarkdownInline("~~", Strings.ComposeFormat_StrikethroughOn, Strings.ComposeFormat_StrikethroughOff); return; }
        EnsureRichEditorFocused();
        var selection = RichBodyBox.Selection;
        var current = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        var has = current?.Any(d => d.Location == TextDecorationLocation.Strikethrough) ?? false;

        TextDecorationCollection updated;
        if (has)
            updated = new TextDecorationCollection(current!.Where(d => d.Location != TextDecorationLocation.Strikethrough));
        else
        {
            updated = current == null ? new TextDecorationCollection() : new TextDecorationCollection(current);
            updated.Add(TextDecorations.Strikethrough[0]);
        }
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, updated);
        AnnounceFormatting(has ? Strings.ComposeFormat_StrikethroughOff : Strings.ComposeFormat_StrikethroughOn);
    }

    private bool SelectionHasDecoration(TextDecorationLocation location)
    {
        var value = RichBodyBox.Selection.GetPropertyValue(Inline.TextDecorationsProperty);
        return value is TextDecorationCollection c && c.Any(d => d.Location == location);
    }

    /// <summary>
    /// Toggles a heading on all paragraphs touched by the current selection.
    /// Applying the same level again returns to normal text.
    /// </summary>
    internal void ApplyHeading(int level)
    {
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ToggleHeading(BodyBox.Text, BodyBox.CaretIndex, level);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting(edit.TurnedOn ? StringsHelper.Format(Strings.ComposeFormat_Heading, level) : Strings.ComposeFormat_NormalText);
            return;
        }

        EnsureRichEditorFocused();
        var paragraphs = GetSelectedParagraphs();
        if (paragraphs.Count == 0) return;

        bool turnOff = paragraphs.All(p => RichTextBlockEditing.HeadingLevel(p) == level);
        RunBlockEdit(() =>
        {
            foreach (var paragraph in paragraphs)
                RichTextBlockEditing.SetHeading(paragraph, turnOff ? 0 : level);
        });
        AnnounceFormatting(turnOff ? Strings.ComposeFormat_NormalText : StringsHelper.Format(Strings.ComposeFormat_Heading, level));
    }

    /// <summary>
    /// Makes the selected paragraphs plain paragraphs: no heading, no code block,
    /// and out of any quote. Lists and character formatting are left alone.
    /// </summary>
    internal void SetNormalText()
    {
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            ApplyMarkdownEdit(MarkdownEditing.SetNormalText(
                BodyBox.Text, BodyBox.SelectionStart, BodyBox.SelectionLength));
            AnnounceFormatting(Strings.ComposeFormat_NormalText);
            return;
        }

        EnsureRichEditorFocused();
        ApplyParagraphStyle(ComposeParagraphStyle.Normal);
        AnnounceFormatting(Strings.ComposeFormat_NormalText);
    }

    /// <summary>
    /// Puts the selected paragraphs in a quote, or — when they are all in one
    /// already — takes them out of one level of it.
    /// </summary>
    internal void ToggleQuote()
    {
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ToggleQuote(BodyBox.Text, BodyBox.SelectionStart, BodyBox.SelectionLength);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting(edit.TurnedOn ? Strings.ComposeFormat_QuoteOn : Strings.ComposeFormat_QuoteOff);
            return;
        }

        EnsureRichEditorFocused();
        var paragraphs = GetSelectedParagraphs();
        if (paragraphs.Count == 0) return;
        var first = paragraphs[0];
        var last = paragraphs[^1];

        bool turnOff = RichTextBlockEditing.CommonQuote(first, last) != null;
        bool changed = false;
        RunBlockEdit(() => changed = turnOff
            ? RichTextBlockEditing.RemoveQuote(first, last)
            : RichTextBlockEditing.AddQuote(first, last));
        if (!changed)
        {
            AnnounceFormatting(Strings.ComposeFormat_QuoteCannotChange);
            return;
        }

        var depth = RichTextDocumentConverter.QuoteDepth(first);
        AnnounceFormatting(depth == 0 ? Strings.ComposeFormat_QuoteOff
            : !turnOff && depth == 1 ? Strings.ComposeFormat_QuoteOn
            : !turnOff ? StringsHelper.Format(Strings.ComposeFormat_QuoteOnLevel, depth)
            : StringsHelper.Format(Strings.ComposeFormat_QuoteLevel, depth));
    }

    /// <summary>
    /// Sets one style on the selected paragraphs — the Paragraph style box and
    /// menu path. Unlike the heading keys this never toggles: choosing Heading 2
    /// on a Heading 2 leaves it one. Says nothing; the caller decides.
    /// </summary>
    private void ApplyParagraphStyle(ComposeParagraphStyle style)
    {
        var paragraphs = GetSelectedParagraphs();
        if (paragraphs.Count == 0) return;

        RunBlockEdit(() =>
        {
            switch (style)
            {
                case ComposeParagraphStyle.Normal:
                    foreach (var paragraph in paragraphs)
                    {
                        RichTextBlockEditing.SetHeading(paragraph, 0);
                        RichTextBlockEditing.RemoveAllQuotes(paragraph);
                    }
                    break;

                case ComposeParagraphStyle.Quote:
                    foreach (var paragraph in paragraphs)
                        RichTextBlockEditing.SetHeading(paragraph, 0);
                    if (RichTextBlockEditing.CommonQuote(paragraphs[0], paragraphs[^1]) is null)
                        RichTextBlockEditing.AddQuote(paragraphs[0], paragraphs[^1]);
                    break;

                default:
                    foreach (var paragraph in paragraphs)
                        RichTextBlockEditing.SetHeading(paragraph, (int)style);
                    break;
            }
        });
    }

    /// <summary>
    /// Runs a block-level edit as one undo step and keeps the selection on the same
    /// text. Moving blocks in and out of a quote re-parents them, which would
    /// otherwise leave the caret wherever WPF put it. The edit announces its own
    /// result, so the navigation announcement is not repeated for it.
    /// </summary>
    private void RunBlockEdit(Action edit)
    {
        var (startPara, startOffset) = Anchor(RichBodyBox.Selection.Start);
        var (endPara, endOffset) = Anchor(RichBodyBox.Selection.End);

        _suppressFormattingAnnouncement = true;
        RichBodyBox.BeginChange();
        try
        {
            edit();
        }
        finally
        {
            RichBodyBox.EndChange();
            if (startPara != null && endPara != null)
                RichBodyBox.Selection.Select(Restore(startPara, startOffset), Restore(endPara, endOffset));
            _suppressFormattingAnnouncement = false;
        }

        _lastAnnouncedBlockType = BlockTypeLabel(RichBodyBox.Selection.Start.Paragraph);
        SyncParagraphStyleCombo();
        _vm.MarkBodyDirty();

        static (Paragraph? Paragraph, int Offset) Anchor(TextPointer position)
        {
            var paragraph = position.Paragraph;
            return paragraph is null
                ? (null, 0)
                : (paragraph, Math.Max(0, paragraph.ContentStart.GetOffsetToPosition(position)));
        }

        static TextPointer Restore(Paragraph paragraph, int offset)
        {
            var position = paragraph.ContentStart.GetPositionAtOffset(offset);
            return position is null || position.CompareTo(paragraph.ContentEnd) > 0
                ? paragraph.ContentEnd
                : position;
        }
    }

    /// <summary>All paragraphs touched by the current selection — see <see cref="RichTextBlockEditing.ParagraphsInRange"/>.</summary>
    private List<Paragraph> GetSelectedParagraphs() =>
        RichTextBlockEditing.ParagraphsInRange(RichBodyBox.Document, RichBodyBox.Selection.Start, RichBodyBox.Selection.End);

    private static int ListDepthOf(Paragraph? para)
    {
        int depth = 0;
        DependencyObject? el = para?.Parent;
        while (el != null)
        {
            if (el is System.Windows.Documents.List) depth++;
            el = (el as FrameworkContentElement)?.Parent;
        }
        return depth;
    }

    internal static string BlockTypeLabel(Paragraph? para)
    {
        string label;
        var plain = false;
        if (para is null)
            (label, plain) = (Strings.ComposeFormat_NormalText, true);
        else if (RichTextBlockEditing.HeadingLevel(para) is > 0 and var level)
            label = StringsHelper.Format(Strings.ComposeFormat_Heading, level);
        else if (RichTextDocumentConverter.IsPreTag(para.Tag as string))
            label = Strings.ComposeFormat_CodeBlock;
        else if (para.Parent is ListItem item)
        {
            var kind = item.Parent is System.Windows.Documents.List { MarkerStyle: System.Windows.TextMarkerStyle.Decimal }
                ? Strings.ComposeFormat_NumberedListItem : Strings.ComposeFormat_BulletListItem;
            var depth = ListDepthOf(para);
            label = depth > 1 ? StringsHelper.Format(Strings.ComposeFormat_ListItemLevel, kind, depth) : kind;
        }
        else
            (label, plain) = (Strings.ComposeFormat_NormalText, true);
        return BlockLabels.WithQuote(label, RichTextDocumentConverter.QuoteDepth(para), plain);
    }

    /// <summary>Shows the caret paragraph's style in the Paragraph style box, without applying anything.</summary>
    private void SyncParagraphStyleCombo()
    {
        if (_vm.CurrentMode != ComposeMode.Html) return;
        var style = RichTextBlockEditing.StyleOf(RichBodyBox.Selection.Start.Paragraph);
        var index = style is null ? -1 : (int)style.Value;
        if (ParagraphStyleCombo.SelectedIndex != index)
            ParagraphStyleCombo.SelectedIndex = index;
    }

    private bool _paragraphStyleCancelled;

    // The Paragraph style box does not apply a style as its selection moves. On a
    // closed combo box every arrow key changes the selection, and the styles do not
    // undo one another — arrowing past Normal text would take a line out of a
    // reply's quote, and it would stay out. So arrowing only chooses; the choice is
    // committed by Enter or by closing the open list on it (mouse or keyboard), and
    // then the user is back in the text, as with the toolbar buttons. Escape in the
    // open list, or leaving the box, puts it back to the style at the caret.

    // The arrow rule for every toolbar item is ComposeToolbarArrow.Decide (Helpers/).
    private void FormattingToolbar_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // The toolbar item the key was sent to. An open list's items are in a popup: map one to its box.
        var focused = e.OriginalSource as DependencyObject;
        if (focused is ComboBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) is ComboBox owner)
            focused = owner;
        if (focused is not UIElement element || !ReferenceEquals(FocusManager.GetFocusScope(element), FormattingToolbar))
            return;
        var combo = element as ComboBox;

        switch (ComposeToolbarArrow.Decide(e.Key, Keyboard.Modifiers, combo != null, combo?.IsDropDownOpen == true))
        {
            case ToolbarArrowAction.MoveLeft:
            case ToolbarArrowAction.MoveRight:
                var moved = element.MoveFocus(new TraversalRequest(
                    e.Key == Key.Left ? FocusNavigationDirection.Left : FocusNavigationDirection.Right));
                // When nothing moved, a button gets the key back for WPF's own handling. The box
                // keeps it taken, so a Left or Right still can't change its style.
                e.Handled = moved || combo != null;
                return;
            case ToolbarArrowAction.Ignore:
                e.Handled = true;
                return;
        }
    }

    private void ParagraphStyleCombo_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ParagraphStyleCombo.IsDropDownOpen)
            _paragraphStyleCancelled = true;
        else if (e.Key == Key.Return && !ParagraphStyleCombo.IsDropDownOpen && Keyboard.Modifiers == ModifierKeys.None)
        {
            CommitParagraphStyleChoice(returnToText: true);
            e.Handled = true;
        }
    }

    private void ParagraphStyleCombo_DropDownClosed(object? sender, EventArgs e)
    {
        if (_paragraphStyleCancelled)
        {
            _paragraphStyleCancelled = false;
            SyncParagraphStyleCombo();
            return;
        }
        CommitParagraphStyleChoice(returnToText: false);
    }

    private void ParagraphStyleCombo_IsKeyboardFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue && !ParagraphStyleCombo.IsDropDownOpen)
            SyncParagraphStyleCombo(); // left without committing
    }

    /// <summary>
    /// Applies the box's style when any selected paragraph differs from it, and returns to the
    /// text when it did, or when the user pressed Enter. Closing the list without
    /// choosing anything new leaves focus in the box.
    /// </summary>
    internal void CommitParagraphStyleChoice(bool returnToText)
    {
        if (_vm.CurrentMode != ComposeMode.Html || ParagraphStyleCombo.SelectedIndex < 0) return;
        var chosen = (ComposeParagraphStyle)ParagraphStyleCombo.SelectedIndex;
        // Nothing is announced: the box already said the style as it was chosen.
        if (GetSelectedParagraphs().Any(p => RichTextBlockEditing.StyleOf(p) != chosen))
        {
            ApplyParagraphStyle(chosen);
            returnToText = true;
        }
        if (returnToText) FocusActiveEditor();
    }

    /// <summary>Check marks on Format → Paragraph Style show the style at the caret.</summary>
    private void ParagraphStyleMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != ParagraphStyleMenu) return;
        int current = -1;
        if (_vm.CurrentMode == ComposeMode.Html)
            current = RichTextBlockEditing.StyleOf(RichBodyBox.Selection.Start.Paragraph) is { } style ? (int)style : -1;
        else if (_vm.CurrentMode == ComposeMode.Markdown)
            current = MarkdownStyleAtCaret();
        foreach (var item in ParagraphStyleMenu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag is string tag && int.Parse(tag, System.Globalization.CultureInfo.InvariantCulture) == current;
    }

    private int MarkdownStyleAtCaret() => MarkdownEditing.ParagraphStyleAt(BodyBox.Text, BodyBox.CaretIndex);

    /// <summary>
    /// The menu dispatches to the same commands as the keys, so it toggles and
    /// announces exactly as they do.
    /// </summary>
    private void MenuParagraphStyle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        var style = (ComposeParagraphStyle)int.Parse(tag, System.Globalization.CultureInfo.InvariantCulture);
        switch (style)
        {
            case ComposeParagraphStyle.Normal: SetNormalText(); break;
            case ComposeParagraphStyle.Quote: ToggleQuote(); break;
            default: ApplyHeading((int)style); break;
        }
    }

    internal void ToggleList(bool ordered)
    {
        var (turnedOn, turnedOff) = ordered
            ? (Strings.ComposeFormat_NumberedListOn, Strings.ComposeFormat_NumberedListOff)
            : (Strings.ComposeFormat_BulletListOn, Strings.ComposeFormat_BulletListOff);
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ToggleListPrefix(
                BodyBox.Text, BodyBox.SelectionStart, BodyBox.SelectionLength, ordered);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting(edit.TurnedOn ? turnedOn : turnedOff);
            return;
        }

        EnsureRichEditorFocused();
        var command = ordered ? EditingCommands.ToggleNumbering : EditingCommands.ToggleBullets;
        RichBodyBox.BeginChange();
        try
        {
            command.Execute(null, RichBodyBox);
            // A list item is sent as plain text in an <li> (ToHtml), so a heading moved into a
            // list must not keep a heading's size or the space above it (#1130). Same undo step.
            foreach (var p in RichTextBlockEditing.ParagraphsInRange(
                         RichBodyBox.Document, RichBodyBox.Selection.Start, RichBodyBox.Selection.End))
                if (p.Parent is ListItem && RichTextBlockEditing.HeadingLevel(p) > 0)
                    RichTextBlockEditing.SetHeading(p, 0);
        }
        finally
        {
            RichBodyBox.EndChange();
        }
        var inList = RichBodyBox.CaretPosition.Paragraph?.Parent is ListItem;
        AnnounceFormatting(inList ? turnedOn : turnedOff);
    }

    private void InsertLink()
    {
        var inMarkdown = _vm.CurrentMode == ComposeMode.Markdown;
        var selectionText = inMarkdown
            ? BodyBox.SelectedText.Trim()
            : RichBodyBox.Selection.Text.Trim();
        var dialog = new InsertLinkDialog(selectionText) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            FocusActiveEditor();
            return;
        }

        if (inMarkdown)
        {
            var edit = MarkdownEditing.InsertLink(
                BodyBox.Text, BodyBox.SelectionStart, BodyBox.SelectionLength,
                dialog.DisplayText, dialog.Url);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting(Strings.ComposeFormat_LinkInserted);
            return;
        }

        var selection = RichBodyBox.Selection;
        if (!selection.IsEmpty)
            selection.Text = string.Empty;

        // WPF can't hold a Hyperlink inside a Hyperlink: with the caret inside a link, the new link
        // goes right after it instead of throwing.
        var link = new Hyperlink(new Run(dialog.DisplayText), RichTextDocumentConverter.OutsideAnyLink(RichBodyBox.CaretPosition));
        if (Uri.TryCreate(dialog.Url, UriKind.Absolute, out var uri))
            link.NavigateUri = uri;
        RichBodyBox.CaretPosition = link.ElementEnd;

        FocusActiveEditor();
        _vm.MarkBodyDirty();
        AnnounceFormatting(Strings.ComposeFormat_LinkInserted);
    }

    internal void ClearFormatting()
    {
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ClearFormatting(
                BodyBox.Text, BodyBox.SelectionStart, BodyBox.SelectionLength);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting(Strings.ComposeFormat_FormattingCleared);
            return;
        }

        EnsureRichEditorFocused();
        // ClearAllProperties resets character and paragraph formatting but not our
        // block structure — headings, code blocks and quotes are made normal text on
        // every paragraph the selection touches, not only its first and last.
        // ClearAllProperties merges runs, which would throw off RunBlockEdit's saved
        // selection offsets, so it runs first; the outer change block keeps the whole
        // command one undo step.
        var paragraphs = GetSelectedParagraphs();
        RichBodyBox.BeginChange();
        try
        {
            RichBodyBox.Selection.ClearAllProperties();
            RunBlockEdit(() =>
            {
                foreach (var paragraph in paragraphs)
                {
                    RichTextBlockEditing.SetHeading(paragraph, 0);
                    RichTextBlockEditing.RemoveAllQuotes(paragraph);
                }
            });
        }
        finally
        {
            RichBodyBox.EndChange();
        }
        AnnounceFormatting(Strings.ComposeFormat_FormattingCleared);
    }

    /// <summary>
    /// The formatting at the cursor as one fact per entry — block type first,
    /// then each inline attribute, then — only when present — inline code and the
    /// link the caret is in, with its address. Shared by the spoken announcement
    /// (Ctrl+T) and the Show Formatting list (Ctrl+Shift+T).
    /// </summary>
    internal System.Collections.Generic.List<string> GetFormattingParts()
    {
        if (_vm.CurrentMode == ComposeMode.Markdown)
            return MarkdownEditing.DescribeFormattingParts(BodyBox.Text, BodyBox.CaretIndex);

        var selection = RichBodyBox.Selection;

        // Whole phrases per state ("Bold mixed"), so a language can word each one its own way.
        string StateOf(object value, object onValue, string on, string off, string mixed) =>
            value == DependencyProperty.UnsetValue ? mixed : Equals(value, onValue) ? on : off;

        var bold   = StateOf(selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold,
            Strings.ComposeFormat_BoldOn, Strings.ComposeFormat_BoldOff, Strings.ComposeFormat_BoldMixed);
        var italic = StateOf(selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic,
            Strings.ComposeFormat_ItalicOn, Strings.ComposeFormat_ItalicOff, Strings.ComposeFormat_ItalicMixed);
        var underline = SelectionHasDecoration(TextDecorationLocation.Underline)
            ? Strings.ComposeFormat_UnderlineOn : Strings.ComposeFormat_UnderlineOff;
        var strike    = SelectionHasDecoration(TextDecorationLocation.Strikethrough)
            ? Strings.ComposeFormat_StrikethroughOn : Strings.ComposeFormat_StrikethroughOff;

        var paragraph = selection.Start.Paragraph;
        var block = BlockTypeLabel(paragraph);

        List<string> parts =
        [
            block,
            bold,
            italic,
            underline,
            strike,
        ];

        var font = selection.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily;
        if (RichTextDocumentConverter.IsCodeFont(font) && !RichTextDocumentConverter.IsPreTag(paragraph?.Tag as string))
            parts.Add(Strings.ComposeFormat_CodeOn);

        if (ImageAtCaret()?.Tag is ComposeImage picture)
            parts.Add(picture.Alt is { Length: > 0 } alt ? StringsHelper.Format(Strings.ComposeFormat_ImageWithAlt, alt) : picture.AccessibleName);

        if (LinkAt(selection.Start) is { } link)
        {
            var address = link.Tag as string ?? link.NavigateUri?.ToString();
            parts.Add(string.IsNullOrEmpty(address) ? Strings.ComposeFormat_Link : StringsHelper.Format(Strings.ComposeFormat_LinkAddress, address));
        }
        return parts;
    }

    private static Hyperlink? LinkAt(TextPointer position)
    {
        for (DependencyObject? el = position.Parent; el is TextElement te; el = te.Parent)
            if (te is Hyperlink link) return link;
        return null;
    }

    /// <summary>Announces the formatting at the cursor, e.g. "Heading 2. Bold on, Italic off, …".</summary>
    private void AnnounceFormattingState()
    {
        var parts = GetFormattingParts();
        AnnounceFormatting($"{parts[0]}. {string.Join(", ", parts.Skip(1))}.");
    }

    /// <summary>
    /// Shows the same formatting facts in a modal list the user can arrow
    /// through at their own pace. Escape or Enter closes; focus returns to
    /// the editor.
    /// </summary>
    private void ShowFormatting()
    {
        var window = new FormattingListWindow(GetFormattingParts()) { Owner = this };
        window.ShowDialog();
        FocusActiveEditor();
    }

    // ── Toolbar click handlers (mouse path for the same commands) ────────────

    private void ToolbarBold_Click(object sender, RoutedEventArgs e)          { ToggleBold(); FocusActiveEditor(); }
    private void ToolbarItalic_Click(object sender, RoutedEventArgs e)        { ToggleItalic(); FocusActiveEditor(); }
    private void ToolbarUnderline_Click(object sender, RoutedEventArgs e)     { ToggleUnderline(); FocusActiveEditor(); }
    private void ToolbarStrikethrough_Click(object sender, RoutedEventArgs e) { ToggleStrikethrough(); FocusActiveEditor(); }
    private void ToolbarBulletList_Click(object sender, RoutedEventArgs e)    { ToggleList(ordered: false); FocusActiveEditor(); }
    private void ToolbarNumberedList_Click(object sender, RoutedEventArgs e)  { ToggleList(ordered: true); FocusActiveEditor(); }
    private void ToolbarInsertLink_Click(object sender, RoutedEventArgs e)    => InsertLink();
    private void MenuInsertImage_Click(object sender, RoutedEventArgs e)      => InsertImage();
    private void MenuImageProperties_Click(object sender, RoutedEventArgs e)  => ShowImageProperties();
    private void ToolbarClearFormatting_Click(object sender, RoutedEventArgs e) { ClearFormatting(); FocusActiveEditor(); }

}
