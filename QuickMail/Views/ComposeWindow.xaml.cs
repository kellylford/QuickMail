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
using QuickMail.Services;
using QuickMail.ViewModels;

using TheIdeaPlace.Editor;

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

    // Last block type announced while navigating in HTML mode (e.g. "Heading 2", "Normal text").
    // Used to suppress repeat announcements when the caret stays on the same paragraph type.
    private string? _lastAnnouncedBlockType;

    // Suppress formatting-while-navigating announcements during mode switches and programmatic loads.
    // The hosted HTML editor is told too: while this is up it neither reports where the caret is
    // nor moves its record of where it last was, as this window did when it kept that record.
    private bool _suppressFormattingAnnouncementValue;
    private bool _suppressFormattingAnnouncement
    {
        get => _suppressFormattingAnnouncementValue;
        set
        {
            _suppressFormattingAnnouncementValue = value;
            if (_editorControl is { } control) control.ReportsLocation = !value;
        }
    }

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
            if (e.PropertyName == nameof(vm.StatusText) && !string.IsNullOrEmpty(vm.StatusText))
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
        // YesNo alone ignores Escape in a native message box, which left a keyboard user with a
        // question that Escape would not dismiss. With Cancel, Escape is "no".
        vm.ConfirmationRequested = (message, title) =>
            MessageBox.Show(this, message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning)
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
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Add Attachments" };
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
        foreach (var (box, field) in new[] { (ToBox, "To"), (CcBox, "Cc"), (BccBox, "Bcc") })
        {
            _suggestions.Attach(new TokenizedAddressEntry(box, field));
            box.IsKeyboardFocusWithinChanged += AddressBox_IsKeyboardFocusWithinChanged;
            box.AddToContactsRequested       =  AddChipToContacts;
        }

        // Commit any typing left in address boxes before the VM's Send check runs.
        SendButton.Click += (_, _) => CommitAllAddressInputs();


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
                // Forward, and a message started from another (#1151): body caret goes to 0 so
                // tabbing to body lands at the top, not the end of the seeded content. HTML caret
                // is already at ContentStart after LoadHtmlIntoEditorRequested fires during
                // ApplyDefaultComposeMode.
                if (_vm.ComposeKind is ComposeKind.Forward or ComposeKind.EditAsNew
                    && _vm.CurrentMode != ComposeMode.Html)
                    PlainBody.CaretIndex = 0;
                ToBox.FocusInput();
            }
            else
            {
                FocusActiveEditor();
                if (_vm.CurrentMode != ComposeMode.Html)
                    PlainBody.CaretIndex = 0;
            }
        };
        // The plain body: the WPF editor, or the hosted WinUI one (#1099). After the commands are
        // registered, since the hosted editor reports its shortcut from the registry.
        InitializePlainBody(configService.Load());
        RichBodyBox.SelectionChanged += RichBodyBox_SelectionChanged;
        RichBodyBox.PreviewKeyDown += RichBodyBox_PreviewKeyDown;
        DataObject.AddPastingHandler(RichBodyBox, RichBodyBox_Pasting);
        CommandManager.AddPreviewExecutedHandler(RichBodyBox, RichBodyBox_PreviewExecuted);
        DataObject.AddCopyingHandler(RichBodyBox, RichBodyBox_Copying);
        Closing += OnWindowClosing;
        ConfirmSaveOnClose = () =>
        {
            var r = MessageBox.Show(this,
                "Do you want to save this message as a draft before closing?",
                "Save Draft?",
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
            _autoSaveTimer.Tick += (_, _) =>
            {
                FlushNewEditorBody();
                _ = _vm.AutoSaveAsync();
            };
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

    // ── Autocomplete ─────────────────────────────────────────────────────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource src)
            src.AddHook(SuppressMenuActivationHook);
        CheckNewEditorCanBeHosted();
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
                        : $"{chips.Count} addresses";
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
            $"{account.AccountLabel} used as From address",
            category: AnnouncementCategory.Result);
    }

    // ── Address helpers ───────────────────────────────────────────────────────

    private void CommitAllAddressInputs()
    {
        FlushNewEditorBody();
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
            _vm.SetStatusOutcome($"{email} is already in your address book.");
        }
        else
        {
            await _contactService.UpsertContactAsync(new Models.ContactModel
            {
                DisplayName = displayName,
                EmailAddress = email
            });
            var label = string.IsNullOrWhiteSpace(displayName) ? email : $"{displayName} ({email})";
            _vm.SetStatusOutcome($"Added {label} to address book.");
        }
    }

    // ── Ctrl+K: Check Addresses ───────────────────────────────────────────────

    private async void CheckAddresses()
    {
        int total = ToBox.GetChips().Count + CcBox.GetChips().Count + BccBox.GetChips().Count;
        if (total == 0)
        {
            AccessibilityHelper.Announce(this, "No addresses to check.", category: AnnouncementCategory.Result);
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

        string summary;
        if (invalid > 0)
            summary = $"{total} address{(total == 1 ? "" : "es")} checked. {invalid} unrecognized.";
        else if (resolved > 0)
            summary = $"{total} address{(total == 1 ? "" : "es")} checked. {resolved} resolved from contacts.";
        else
            summary = $"{total} address{(total == 1 ? "" : "es")} checked. All valid.";

        _vm.SetStatusOutcome(summary);
    }

    private static bool IsValidEmailAddress(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) return false;
        try { return new MailAddress(email).Host.Contains('.'); }
        catch { return false; }
    }

    protected override void OnClosed(EventArgs e)
    {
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

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        FlushNewEditorBody();
        _vm.CancelAutoSave();
        _previewWindow?.Close();
        CloseSpellCheckDialogSilently();

        // If the message was sent, or nothing was edited, let the window close freely.
        if (_vm.IsSent || !_vm.IsDirty)
            return;

        // Prevent the window from closing until the user decides.
        e.Cancel = true;

        // ConfirmSaveOnClose is null in headless/test contexts — discard without asking.
        var confirm = ConfirmSaveOnClose;
        var decision = confirm != null ? await confirm() : false;

        if (decision == null)
            return; // cancelled — keep window open

        if (decision == false)
        {
            Closing -= OnWindowClosing;
            e.Cancel = false;
            return;
        }

        // decision == true: save the draft first
        await _vm.SaveDraftCommand.ExecuteAsync(null);
        // Only when neither the server nor the local Outbox took the draft does the window stay open
        // (--online mode, or SQLite itself is broken). Deciding this by string-matching "failed" in
        // the status text missed "No Drafts folder found" and discarded the message (#637).
        if (_vm.LastSaveOutcome is not (DraftSaveOutcome.SavedToServer or DraftSaveOutcome.SavedLocally))
            return;

        Closing -= OnWindowClosing;
        Close();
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
            AccessibilityHelper.Announce(this, "No attachments.",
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
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        NoteEditingActivity();
        // Any key may be a command that reads the body (send, save, close).
        FlushNewEditorBody();

        if (HandleWindowKey(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape) return; // transient UI is closing itself

        if (e.SystemKey == Key.U && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            SubjectBox.Focus();
            SubjectBox.SelectAll();
            e.Handled = true;
            _suppressNextMenuActivation = true;
            LogService.Debug("[AltMenu] Alt+U handled; arming suppress");
        }
        else if (e.SystemKey == Key.M && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            FromCombo.Focus();
            FromCombo.IsDropDownOpen = true;
            e.Handled = true;
            _suppressNextMenuActivation = true;
            LogService.Debug("[AltMenu] Alt+M handled; arming suppress");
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
        if (RunComposeCommand(key, Keyboard.Modifiers)) e.Handled = true;
    }

    /// <summary>
    /// The window's own keys that are not registry commands: Ctrl+Shift+P, Ctrl+Enter, Ctrl+V of
    /// files or a picture, and Escape. True when the key was dealt with. Shared by WPF's key
    /// event and by the hosted editor's key routing, which never raises a WPF key event.
    /// </summary>
    private bool HandleWindowKey(Key key, ModifierKeys modifiers)
    {
        // Ctrl+Shift+P: open the command palette
        if (key == Key.P && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            OpenCommandPalette();
            return true;
        }

        // Ctrl+Enter: send the message (secondary shortcut alongside Alt+S)
        if (key == Key.Return && modifiers == ModifierKeys.Control)
        {
            CommitAllAddressInputs();
            if (_vm.SendCommand.CanExecute(null))
                _vm.SendCommand.Execute(null);
            return true;
        }

        // Ctrl+V: if the clipboard contains files, paste them as attachments
        if (key == Key.V && modifiers == ModifierKeys.Control && Clipboard.ContainsFileDropList())
        {
            var files = Clipboard.GetFileDropList().Cast<string>().Where(f => f != null).ToList();
            // Pasted into the body of a rich message, pictures go in the body (#729); anything
            // else, and every file pasted anywhere else, is attached as before.
            PasteFiles(files, AnyBodyHasFocus);
            return true;
        }

        // Ctrl+V with a picture alone on the clipboard, in the body: describe it and put it in.
        if (key == Key.V && modifiers == ModifierKeys.Control && TryPastePicture())
            return true;

        if (key == Key.Escape)
        {
            // Transient UI consumes Escape itself: an open menu (focus sits on a
            // MenuItem) or an open combo dropdown must close without closing the
            // whole compose window. This runs ahead of them, so step aside instead
            // of cancelling.
            if (Keyboard.FocusedElement is MenuItem
                || FromCombo.IsDropDownOpen
                || ModeSelector.IsDropDownOpen
                || ParagraphStyleCombo.IsDropDownOpen
                || AutoCompletePopup.IsOpen
                || _newEditor?.IsMenuOpen == true
                || _newRich?.IsMenuOpen == true
                || _previewWindow != null)
            {
                _previewWindow?.Close();
                return false;
            }
            _vm.CancelCommand.Execute(null);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Files pasted with Ctrl+V. Not awaited by the key that started it, so a file that cannot be
    /// read (open in another program) is caught and said here, not lost in silence.
    /// </summary>
    private async void PasteFiles(System.Collections.Generic.List<string> files, bool intoBody)
    {
        try
        {
            if (intoBody) await TakeFilesIntoBodyAsync(files);
            else await AttachFilesAsync(files);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogService.Log("Compose: pasting files", ex);
            AccessibilityHelper.Announce(this, "A pasted file could not be read, so it was not attached.",
                category: AnnouncementCategory.Result);
        }
    }

    /// <summary>Runs the compose command bound to a key, if there is one and it is available.</summary>
    private bool RunComposeCommand(Key key, ModifierKeys modifiers)
    {
        var cmd = _registry.FindByGesture(key, modifiers);
        if (cmd == null || !(cmd.IsAvailable?.Invoke() ?? true)) return false;
        LogService.Debug($"[AltMenu] registry cmd '{cmd.Id}' (modifiers={modifiers}) handled; arming suppress={((modifiers & ModifierKeys.Alt) != 0)}");
        cmd.Execute();
        if ((modifiers & ModifierKeys.Alt) != 0)
            _suppressNextMenuActivation = true;
        return true;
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
        if (UsesWpfRich)
        {
            AnnounceSpellingAtRichPosition();
            return;
        }

        var text = PlainBody.Text;
        if (string.IsNullOrEmpty(text)) return;

        int caret = PlainBody.CaretIndex;
        int checkIndex = (caret > 0 && caret == text.Length) ? caret - 1 : caret;
        if (checkIndex < 0 || checkIndex >= text.Length)
        {
            ClearSpellingContext();
            return;
        }

        var errorSuggestions = PlainBody.GetSpellingSuggestions(checkIndex);
        if (errorSuggestions == null)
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
        int errorStart = PlainBody.GetSpellingErrorStart(checkIndex);
        if (SpellScan.IsInAddress(text, errorStart >= 0 ? errorStart : checkIndex))
        {
            ClearSpellingContext();
            return;
        }

        if (wordStart == _lastAnnouncedSpellingIndex) return;
        _lastAnnouncedSpellingIndex = wordStart;

        var word = text.Substring(wordStart, wordEnd - wordStart);
        var suggestions = errorSuggestions.Take(3).ToList();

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
        if (!cfg.AnnounceSpellingSuggestions || suggestions.Count == 0)
            return $"Misspelling: {word}.";
        if (cfg.SpellingSuggestionsVerbosity == "justSuggestions")
            return $"Misspelling: {word}. {string.Join(", ", suggestions)}.";
        var numbered = string.Join(", ", suggestions.Select((s, i) => $"{i + 1}: {s}"));
        return $"Misspelling: {word}. {numbered}.";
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
        NoteBodyKeyForSpelling(e.Key, e.KeyboardDevice.Modifiers);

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

        if (e.Key == Key.Tab
            && (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift)
            && HandleBodyTab(Keyboard.Modifiers == ModifierKeys.Shift))
        {
            e.Handled = true;
            return;
        }

        // Spelling keys (F7 dialog, Ctrl+F7 / Ctrl+Shift+F7 inline) dispatch
        // through the command registry in Window_PreviewKeyDown — no hardcoded
        // branch here, so user rebinds always win.
    }

    /// <summary>Whether this key is typing, for the spelling announcements that follow the caret.</summary>
    private void NoteBodyKeyForSpelling(Key key, ModifierKeys modifiers)
    {
        _caretMovedByTyping = IsTypingKey(key, modifiers);
        if (_caretMovedByTyping && _configService.Load().AnnounceSpellingWhileTyping)
            ResetSpellingTypingTimer();
        else if (!_caretMovedByTyping)
            _spellingTypingTimer?.Stop();
    }

    /// <summary>
    /// Tab and Shift+Tab in the Plain Text and Markdown body. Returns false to leave the key to
    /// the editor. The hosted editor (#1099) calls this from inside WinUI, where Tab arrives before
    /// WPF ever sees it; the WPF text box reaches it through <see cref="BodyBox_PreviewKeyDown"/>.
    /// </summary>
    private bool HandleBodyTab(bool shift)
    {
        // The hosted HTML editor does Tab itself: a list item's level, a tab character, or
        // Shift+Tab back to the field before the body. What it says about the level arrives
        // through OnEditorSaid.
        if (_vm.CurrentMode == ComposeMode.Html && NewRich != null) return false;

        // On a list line in Markdown mode: indent or dedent.
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = shift
                ? MarkdownEditing.DedentListItem(PlainBody.Text, PlainBody.CaretIndex)
                : MarkdownEditing.IndentListItem(PlainBody.Text, PlainBody.CaretIndex);
            if (edit.HasValue)
            {
                ApplyMarkdownEdit(edit.Value);
                return true;
            }
        }

        // Shift+Tab when not consumed by list dedent above: move focus back to the
        // previous header field. AcceptsTab=True blocks WPF's natural tab-navigation
        // for Shift+Tab just as it does for forward Tab.
        if (shift)
        {
            PlainBodyElement.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
            return true;
        }

        // The WPF text box takes Tab as a tab character itself (AcceptsTab). The hosted editor
        // would move focus on, so the character is put in for it.
        if (UsesNewEditor)
        {
            PlainBody.SelectedText = ((char)9).ToString();
            PlainBody.Select(PlainBody.SelectionStart + 1, 0);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Inserts a block of text (a template) at the caret of the editor in use, on lines of its
    /// own and as one undo step. It used to be appended to the end of a plain body, glued to the
    /// last line (#888), and spliced into the middle of an HTML line (#889). The caret ends
    /// after the inserted text.
    /// </summary>
    internal void InsertTextAtCaret(string text)
    {
        if (_vm.CurrentMode == ComposeMode.Html && NewRich is { } rich)
        {
            NewRichInsertText(rich, text);
            return;
        }
        if (_vm.CurrentMode != ComposeMode.Html)
        {
            int caret = PlainBody.SelectionStart;
            // Decide the line breaks from the text as it will be once the selection is replaced.
            var remaining = PlainBody.Text.Remove(caret, PlainBody.SelectionLength);
            var (insert, caretAfter) = TextInsertion.LinesAt(remaining, caret, text);
            PlainBody.SelectedText = insert;
            PlainBody.Select(caret + caretAfter, 0);
            PlainBody.Focus();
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
        var text = PlainBody.Text;
        int start = _currentSpellingWordStart, end = _currentSpellingWordEnd;
        bool stillThere = start >= 0 && end > start && end <= text.Length
                          && text.AsSpan(start, end - start).SequenceEqual(_currentSpellingWord);
        if (!stillThere)
        {
            const string nothingReplaced = "Nothing replaced, the text has changed. ";
            ClearSpellingContext();
            AnnounceSpellingAtCurrentPosition(nothingReplaced);
            if (_currentSpellingWordStart < 0)
                AccessibilityHelper.Announce(this, nothingReplaced + "No misspelling at the cursor.",
                    category: AnnouncementCategory.Result);
            return;
        }

        // Saved and restored, not lowered outright, so an F7 session's suppression survives.
        var wasSuppressed = _suppressSpellingAnnouncement;
        _suppressSpellingAnnouncement = true;
        try
        {
            PlainBody.Select(start, end - start);
            PlainBody.SelectedText = replacement;
            PlainBody.Select(start + replacement.Length, 0);
        }
        finally { _suppressSpellingAnnouncement = wasSuppressed; }

        PlainBody.Focus();
        AccessibilityHelper.Announce(this, $"Replaced with {replacement}.",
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

                AccessibilityHelper.Announce(this, $"Replaced with {replacement}.",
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
            AnnounceFormatting(depth == 0 ? "Quote off" : BlockLabels.WithQuote("Normal text", depth));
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
        _registry.Register(new CommandDefinition(
            id: "compose.send", category: "Compose", title: "Send Message",
            execute: () => { CommitAllAddressInputs(); _vm.SendCommand.Execute(null); },
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "compose.saveDraft", category: "Compose", title: "Save Draft",
            execute: () => _vm.SaveDraftCommand.Execute(null),
            defaultKey: Key.S, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "compose.addAttachments", category: "Compose", title: "Add Attachments…",
            execute: () => _vm.AddAttachmentsCommand.Execute(null),
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.focusAttachments", category: "Compose", title: "Focus Attachment List",
            execute: FocusAttachmentList,
            defaultKey: Key.A, defaultModifiers: ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "compose.insertTemplate", category: "Compose", title: "Insert Template…",
            execute: () => _vm.InsertTemplateCommand.Execute(null)));

        _registry.Register(new CommandDefinition(
            id: "compose.saveAsTemplate", category: "Compose", title: "Save as Template",
            execute: () => _vm.SaveAsTemplateCommand.Execute(null)));

        _registry.Register(new CommandDefinition(
            id: "compose.cancel", category: "Compose", title: "Cancel / Close",
            execute: () => _vm.CancelCommand.Execute(null),
            defaultKey: Key.Escape, defaultModifiers: ModifierKeys.None));

        _registry.Register(new CommandDefinition(
            id: "compose.focusBody", category: "Compose", title: "Focus Message Body",
            execute: FocusActiveEditor,
            defaultKey: Key.Y, defaultModifiers: ModifierKeys.Alt));

        _registry.Register(new CommandDefinition(
            id: "compose.checkAddresses", category: "Compose", title: "Check Addresses",
            execute: CheckAddresses,
            defaultKey: Key.K, defaultModifiers: ModifierKeys.Control,
            // Ctrl+K is Outlook's key for both: Insert Link in the message body (#729), Check
            // Addresses everywhere else. FindByGesture picks whichever is available.
            isAvailable: () => !IsInRichBody()));

        // F7 is the full Check Spelling dialog (classic word-processor binding);
        // inline navigation moved to Ctrl+F7 / Ctrl+Shift+F7. User overrides in
        // hotkeys.json take precedence over these defaults as always.
        _registry.Register(new CommandDefinition(
            id: "compose.checkSpelling", category: "Compose", title: "Check Spelling…",
            execute: CheckSpelling,
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.None,
            isAvailable: () => _vm.IsSpellNavAvailable));

        _registry.Register(new CommandDefinition(
            id: "compose.nextMisspelling", category: "Compose", title: "Next Misspelling",
            execute: () => NavigateSpellingError(forward: true),
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "compose.prevMisspelling", category: "Compose", title: "Previous Misspelling",
            execute: () => NavigateSpellingError(forward: false),
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleSpellingAnnouncements", category: "Compose",
            title: "Toggle Spelling Announcements",
            execute: ToggleSpellingAnnouncements));

        _registry.Register(new CommandDefinition(
            id: "compose.repeatSpelling", category: "Compose",
            title: "Repeat Spelling Announcement",
            execute: RepeatSpellingAnnouncement,
            defaultKey: Key.F7, defaultModifiers: ModifierKeys.Alt));

        RegisterRichComposeCommands();

        _registry.Register(new CommandDefinition(
            id: "compose.openAddressBook", category: "Compose", title: "Address Book",
            execute: OpenAddressBook,
            defaultKey: Key.B, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.announceAutoSave", category: "Compose", title: "Announce Last Auto-Save",
            execute: () => AccessibilityHelper.Announce(this,
                string.IsNullOrEmpty(_vm.AutoSaveText) ? "Not auto-saved yet." : _vm.AutoSaveText + ".",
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
                "Spell checking is off for this message. Press Ctrl+F7 to check spelling.",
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
        var state = cfg.AnnounceSpellingWhileNavigating ? "on" : "off";
        AccessibilityHelper.Announce(this, $"Spelling announcements while navigating {state}.",
            interrupt: true, category: AnnouncementCategory.Result, force: true);
    }

    private void OpenCommandPalette()
    {
        // WPF's record of the focused element is not to be trusted while a hosted editor has
        // focus; ask Windows first.
        bool bodyHadFocus = FocusedHost != null;
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        var palette = new CommandPaletteWindow(_registry) { Owner = this };
        palette.ShowDialog();
        // A command run from the palette may have moved focus on purpose (Alt+U's, a dialog).
        if (FocusedHost != null || (Keyboard.FocusedElement != null && !ReferenceEquals(Keyboard.FocusedElement, previousFocus)
                                    && Keyboard.FocusedElement is not Window))
            return;
        if (bodyHadFocus || previousFocus == null) FocusActiveEditor();
        else previousFocus.Focus();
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
        if (UsesWpfRich)
        {
            var quoteStart = SpellScan.QuoteBoundaryPointer(RichBodyBox.Document);
            bodySource = new RichTextBoxSpellSource(RichBodyBox, "body", quoteStart);
        }
        else
        {
            var quoteIdx = _vm.CurrentMode == ComposeMode.Html
                ? SpellScan.RichQuoteBoundaryIndex(PlainBody.Text)
                : SpellScan.QuoteBoundaryIndex(PlainBody.Text);
            bodySource = new TextBoxSpellSource(PlainBody, "body", quoteIdx >= 0 ? quoteIdx : null);
        }
        var sources = new List<ISpellCheckSource>
        {
            bodySource,
            new TextBoxSpellSource(SubjectBox, "subject"),
        };
        var vm = new SpellCheckDialogViewModel(sources, _customDictionary);
        // A hosted editor with focus is given focus back by name: WPF's record may be empty or stale.
        bool bodyHadFocus = FocusedHost != null;
        var previousFocus = Keyboard.FocusedElement as IInputElement;
        void RestoreFocus()
        {
            if (bodyHadFocus) FocusActiveEditor();
            else previousFocus?.Focus();
        }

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
                FinishSpellCheckSession(vm, RestoreFocus);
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
                    if (vm.LastPresentedSourceName == "subject")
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
            MessageBox.Show(this, vm.CompletionText, "Spelling",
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
        if (UsesWpfRich)
        {
            NavigateSpellingErrorInRichBox(forward);
            return;
        }

        var text = PlainBody.Text;
        if (string.IsNullOrEmpty(text)) return;

        // TextBox.CaretIndex is the selection's START, so after Ctrl+F7 has selected a misspelling,
        // searching forward from it found the same word again. Forward starts after the selection;
        // backward from its start. With no selection both are the caret, which keeps a misspelling
        // the caret sits inside as the one found.
        int from = forward ? PlainBody.SelectionStart + PlainBody.SelectionLength : PlainBody.SelectionStart;
        int foundIndex = SpellScan.FindReportableErrorIndex(PlainBody, from, forward);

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
                PlainBody.SelectionStart = wordStart;
                PlainBody.SelectionLength = wordEnd - wordStart;
                PlainBody.Focus();
            }
            finally { _suppressSpellingAnnouncement = wasSuppressed; }

            var word = text.Substring(wordStart, wordEnd - wordStart);
            var suggestions = PlainBody.GetSpellingSuggestions(foundIndex)
                ?.Take(3).ToList() ?? new List<string>();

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
            AccessibilityHelper.Announce(this, "No misspellings found.",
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
            AccessibilityHelper.Announce(this, "No misspellings found.", category: AnnouncementCategory.Result);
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
        _vm.RichBodyProvider = () => NewRich is { } rich
            ? SnapshotNewRich(rich)
            : RichTextDocumentConverter.Snapshot(RichBodyBox.Document);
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
            if (EnsureNewRich() && NewRich is { } rich)
            {
                LoadHtmlIntoNewRich(rich, html);
                return;
            }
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
        if (_newRich != null) return; // the hosted editor takes its colors from the theme directly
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
        if (_vm.CurrentMode == ComposeMode.Html && _newRich == null)
            RichBodyBox.Focus();
        else if (PlainBody is WinUiEditorHost hosted)
            hosted.FocusWhenReady();
        else
            PlainBody.Focus();
    }

    /// <summary>Reacts to a mode change: swaps editors, toolbar, fonts, and announces.</summary>
    private void ApplyComposeMode()
    {
        var mode = _vm.CurrentMode;
        var bodyHadFocus = _bodyHadFocusAtModeSwitch ?? AnyBodyHasFocus;
        // Saved and put back, not lowered outright: this can run inside a span that holds
        // announcements back for longer (a spelling session).
        bool wasSuppressingFormatting = _suppressFormattingAnnouncement;
        _suppressFormattingAnnouncement = true;
        _lastAnnouncedBlockType = null;

        // HTML mode is the hosted rich editor's when the new editor is in use (#1099), and
        // RichBodyBox's otherwise.
        if (mode == ComposeMode.Html) EnsureNewRich();
        FormattingToolbarTray.Visibility = mode == ComposeMode.Html ? Visibility.Visible : Visibility.Collapsed;
        if (_editorControl is { } control)
        {
            if (mode == ComposeMode.Html && _newRich == null)
            {
                // HTML has fallen back to the older rich editor, and the control is about to be
                // hidden: its editor gives up Windows' focus first. A hidden window must never
                // be left holding the keyboard.
                control.PlainEditor.ReleaseFocus();
            }
            else
            {
                // The control shows the editor for the format and hides the other, which gives up
                // Windows' focus first. This window loads the content itself, and gives the
                // keyboard to the body below, once the layout has been done.
                control.Show(mode switch
                {
                    ComposeMode.Html => EditorFormat.Formatted,
                    ComposeMode.Markdown => EditorFormat.Markdown,
                    _ => EditorFormat.PlainText,
                }, carryText: false, keepKeyboard: false);
            }
        }
        SyncEditorVisibility();
        SetPlainBodyFont(mode == ComposeMode.Markdown ? new FontFamily("Consolas") : new FontFamily("Segoe UI"));

        SyncModeSelector();
        SyncParagraphStyleCombo();
        // An editor made or shown a moment ago cannot take focus until it has been laid out,
        // and what the user types next must not go to the editor that was just hidden.
        if (UsesNewEditor) BodyEditorGrid.UpdateLayout();
        if (bodyHadFocus)
            FocusActiveEditor();

        var name = mode switch
        {
            ComposeMode.Markdown => "Markdown",
            ComposeMode.Html     => "HTML",
            _                    => "Plain Text",
        };
        AccessibilityHelper.Announce(this, $"Switched to {name} mode.", category: AnnouncementCategory.Result);
        // The hosted editor reports the caret after this method has returned, when the flag
        // below no longer holds it back: without this it said "Normal text" after every switch.
        if (mode == ComposeMode.Html && NewRich is { } hosted)
            _lastAnnouncedBlockType = BlockLabel(hosted.BlockAtCaretWithTablePosition());
        _suppressFormattingAnnouncement = wasSuppressingFormatting;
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

    private void MenuModePlain_Click(object sender, RoutedEventArgs e)    => SwitchMode(ComposeMode.PlainText);
    private void MenuModeMarkdown_Click(object sender, RoutedEventArgs e) => SwitchMode(ComposeMode.Markdown);
    private void MenuModeHtml_Click(object sender, RoutedEventArgs e)     => SwitchMode(ComposeMode.Html);

    // Whether the body had focus when a format switch was asked for. Read by ApplyComposeMode,
    // which runs after the "formatting will be lost" question: by then that dialog has taken
    // focus and given it back somewhere else, so asking then got the wrong answer about half
    // the time and left focus in the editor that had just been hidden.
    private bool? _bodyHadFocusAtModeSwitch;

    /// <summary>Changes the format. False when the user said no to losing formatting.</summary>
    private bool SwitchMode(ComposeMode mode)
    {
        _bodyHadFocusAtModeSwitch = AnyBodyHasFocus;
        try { return _vm.SetMode(mode); }
        finally { _bodyHadFocusAtModeSwitch = null; }
    }

    /// <summary>
    /// WPF skips disabled menu items during arrow navigation, so when every
    /// Format item is grayed (Plain Text mode) an opened Format menu would be
    /// silent dead air. Announce why the items are unavailable instead.
    /// </summary>
    private void FormatMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (_vm.CurrentMode == ComposeMode.PlainText)
            AccessibilityHelper.Announce(this,
                "Formatting commands require Markdown or HTML mode.",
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
        if (!SwitchMode(requested))
            SyncModeSelector();   // user declined the confirmation — revert the selector
    }

    /// <summary>
    /// True when the caret is in the body of a Markdown or HTML message: where Ctrl+K inserts a link
    /// (elsewhere it is Check Addresses, #729, as in Outlook) and Alt+Enter opens Image Properties.
    /// </summary>
    private bool IsInRichBody() => _vm.CurrentMode != ComposeMode.PlainText && AnyBodyHasFocus;

    private void RegisterRichComposeCommands()
    {
        // Formatting works in both rich modes: HTML applies real formatting,
        // Markdown inserts the equivalent syntax.
        bool InRichMode() => _vm.CurrentMode != ComposeMode.PlainText;

        _registry.Register(new CommandDefinition(
            id: "compose.setModePlain", category: "Compose", title: "Switch to Plain Text Mode",
            execute: () => SwitchMode(ComposeMode.PlainText),
            defaultKey: Key.D1, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.setModeMarkdown", category: "Compose", title: "Switch to Markdown Mode",
            execute: () => SwitchMode(ComposeMode.Markdown),
            defaultKey: Key.D2, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.setModeHtml", category: "Compose", title: "Switch to HTML Mode",
            execute: () => SwitchMode(ComposeMode.Html),
            defaultKey: Key.D3, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleBold", category: "Compose", title: "Bold",
            execute: ToggleBold,
            defaultKey: Key.B, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleItalic", category: "Compose", title: "Italic",
            execute: ToggleItalic,
            defaultKey: Key.I, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleUnderline", category: "Compose", title: "Underline",
            execute: ToggleUnderline,
            defaultKey: Key.U, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.toggleStrikethrough", category: "Compose", title: "Strikethrough",
            execute: ToggleStrikethrough,
            defaultKey: Key.X, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.normalText", category: "Compose", title: "Normal Text",
            execute: SetNormalText,
            defaultKey: Key.D0, defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt,
            isAvailable: InRichMode));

        Key[] headingKeys = [Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6];
        for (int level = 1; level <= 6; level++)
        {
            int headingLevel = level;
            _registry.Register(new CommandDefinition(
                id: $"compose.heading{level}", category: "Compose", title: $"Heading {level}",
                execute: () => ApplyHeading(headingLevel),
                defaultKey: headingKeys[level - 1], defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt,
                isAvailable: InRichMode));
        }

        // Ctrl+Shift+9 is Gmail's key for Quote.
        _registry.Register(new CommandDefinition(
            id: "compose.quote", category: "Compose", title: "Quote",
            execute: ToggleQuote,
            defaultKey: Key.D9, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.bulletList", category: "Compose", title: "Bullet List",
            execute: () => ToggleList(ordered: false),
            defaultKey: Key.L, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.numberedList", category: "Compose", title: "Numbered List",
            execute: () => ToggleList(ordered: true),
            defaultKey: Key.N, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.insertLink", category: "Compose", title: "Insert Link…",
            execute: InsertLink,
            defaultKey: Key.L, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        // Ctrl+K inserts a link from the message body, as in Outlook (#729); outside the body
        // the same key is Check Addresses. Ctrl+L above keeps working everywhere.
        _registry.Register(new CommandDefinition(
            id: "compose.insertLinkFromBody", category: "Compose", title: "Insert Link from the Message Body",
            execute: InsertLink,
            defaultKey: Key.K, defaultModifiers: ModifierKeys.Control,
            isAvailable: IsInRichBody));

        _registry.Register(new CommandDefinition(
            id: "compose.insertImage", category: "Compose", title: "Insert Image…",
            execute: InsertImage,
            defaultKey: Key.I, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift));

        _registry.Register(new CommandDefinition(
            id: "compose.imageProperties", category: "Compose", title: "Image Properties…",
            execute: ShowImageProperties,
            defaultKey: Key.Return, defaultModifiers: ModifierKeys.Alt,
            // From the body only: elsewhere the body's caret is out of sight, and a picture there
            // is not what the user is on.
            isAvailable: IsInRichBody));

        _registry.Register(new CommandDefinition(
            id: "compose.clearFormatting", category: "Compose", title: "Clear Formatting",
            execute: ClearFormatting,
            defaultKey: Key.Space, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.queryFormatting", category: "Compose", title: "Announce Formatting State",
            execute: AnnounceFormattingState,
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control,
            isAvailable: InRichMode));

        _registry.Register(new CommandDefinition(
            id: "compose.showFormatting", category: "Compose", title: "Show Formatting…",
            execute: ShowFormatting,
            defaultKey: Key.T, defaultModifiers: ModifierKeys.Control | ModifierKeys.Shift,
            isAvailable: InRichMode));

        // Moving by heading is the new editor's own (#1124): it knows where the headings are,
        // in a formatted message and in Markdown. The keys are the editor's defaults. With the
        // previous editors, and in Plain Text, the commands are not offered; chosen from the
        // Edit menu there, they say why nothing happened.
        bool EditorMovesByHeading() =>
            _editorControl != null && _vm.CurrentMode != ComposeMode.PlainText && !UsesWpfRich;

        _registry.Register(new CommandDefinition(
            id: "compose.nextHeading", category: "Compose", title: "Next Heading",
            execute: NextHeading,
            defaultKey: Key.H, defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt,
            isAvailable: EditorMovesByHeading));

        _registry.Register(new CommandDefinition(
            id: "compose.previousHeading", category: "Compose", title: "Previous Heading",
            execute: PreviousHeading,
            defaultKey: Key.H, defaultModifiers: ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift,
            isAvailable: EditorMovesByHeading));

        _registry.Register(new CommandDefinition(
            id: "compose.openPreview", category: "Compose", title: "Open Preview",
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
            PlainBody.Select(edit.ReplaceStart, edit.ReplaceLength);
            PlainBody.SelectedText = edit.Replacement;
            PlainBody.Select(edit.SelectionStart, edit.SelectionLength);
        }
        finally { _suppressSpellingAnnouncement = wasSuppressed; }
        if (!PlainBody.IsKeyboardFocusWithin)
            PlainBody.Focus();
    }

    /// <summary>
    /// Runs a format command through the new editor, when it is the editor for the format in use:
    /// Markdown, or HTML when the new formatted editor could be created. The editor does the
    /// work, in Markdown or in formatted text; what it reports comes back through OnEditorSaid
    /// and is announced there as this window has always announced it, and OnEditorEdited marks
    /// the message edited. False when the older editors have the format, and their own code
    /// below does the command.
    /// </summary>
    private bool RunEditorCommand(string id)
    {
        if (_editorControl is not { } control) return false;
        var mode = _vm.CurrentMode;
        if (mode == ComposeMode.PlainText) return false;
        if (mode == ComposeMode.Html && _newRich == null) return false;

        // As ApplyMarkdownEdit does: a Markdown edit moves the selection about, and that is not
        // the user moving to a misspelling. Saved and restored, so an F7 session's own
        // suppression survives.
        var wasSuppressed = _suppressSpellingAnnouncement;
        if (mode == ComposeMode.Markdown) _suppressSpellingAnnouncement = true;
        try { control.Run(id); }
        finally { _suppressSpellingAnnouncement = wasSuppressed; }
        return true;
    }

    private void NextHeading() => GoToHeading("edit.nextHeading", "Next Heading");

    private void PreviousHeading() => GoToHeading("edit.previousHeading", "Previous Heading");

    /// <summary>
    /// Next Heading and Previous Heading, which the new editor carries out: the caret goes to
    /// the heading's line, and what the editor then reports comes back through OnEditorSaid as
    /// for any move of the caret (the kind of paragraph, when the user has asked to hear
    /// formatting while navigating; a hint when there is no heading that way, or in Plain
    /// Text). The previous editors have no such command, and say so.
    /// </summary>
    private void GoToHeading(string editorCommand, string title)
    {
        if (_editorControl is { } control && !UsesWpfRich)
        {
            control.Run(editorCommand);
            return;
        }
        AccessibilityHelper.Announce(this, $"{title} is for the new message editor.", category: AnnouncementCategory.Hint);
    }

    private void MenuNextHeading_Click(object sender, RoutedEventArgs e) => NextHeading();

    private void MenuPreviousHeading_Click(object sender, RoutedEventArgs e) => PreviousHeading();

    private void ToggleMarkdownInline(string marker, string name)
    {
        var edit = MarkdownEditing.ToggleInline(
            PlainBody.Text, PlainBody.SelectionStart, PlainBody.SelectionLength, marker);
        ApplyMarkdownEdit(edit);
        AnnounceFormatting($"{name} {(edit.TurnedOn ? "on" : "off")}");
    }

    private void ToggleBold()
    {
        if (RunEditorCommand("format.bold")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown) { ToggleMarkdownInline("**", "Bold"); return; }
        EnsureRichEditorFocused();
        EditingCommands.ToggleBold.Execute(null, RichBodyBox);
        var on = Equals(RichBodyBox.Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold);
        AnnounceFormatting(on ? "Bold on" : "Bold off");
    }

    private void ToggleItalic()
    {
        if (RunEditorCommand("format.italic")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown) { ToggleMarkdownInline("*", "Italic"); return; }
        EnsureRichEditorFocused();
        EditingCommands.ToggleItalic.Execute(null, RichBodyBox);
        var on = Equals(RichBodyBox.Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic);
        AnnounceFormatting(on ? "Italic on" : "Italic off");
    }

    private void ToggleUnderline()
    {
        if (RunEditorCommand("format.underline")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            // Markdown has no underline and the pipeline blocks raw HTML.
            AnnounceFormatting("Underline is not available in Markdown. Use HTML mode for underline.");
            return;
        }
        EnsureRichEditorFocused();
        EditingCommands.ToggleUnderline.Execute(null, RichBodyBox);
        var on = SelectionHasDecoration(TextDecorationLocation.Underline);
        AnnounceFormatting(on ? "Underline on" : "Underline off");
    }

    private void ToggleStrikethrough()
    {
        if (RunEditorCommand("format.strikethrough")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown) { ToggleMarkdownInline("~~", "Strikethrough"); return; }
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
        AnnounceFormatting(has ? "Strikethrough off" : "Strikethrough on");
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
        if (RunEditorCommand($"format.heading{level}")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ToggleHeading(PlainBody.Text, PlainBody.CaretIndex, level);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting(edit.TurnedOn ? $"Heading {level}" : "Normal text");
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
        AnnounceFormatting(turnOff ? "Normal text" : $"Heading {level}");
    }

    /// <summary>
    /// Makes the selected paragraphs plain paragraphs: no heading, no code block,
    /// and out of any quote. Lists and character formatting are left alone.
    /// </summary>
    internal void SetNormalText()
    {
        if (RunEditorCommand("format.normal")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            ApplyMarkdownEdit(MarkdownEditing.SetNormalText(
                PlainBody.Text, PlainBody.SelectionStart, PlainBody.SelectionLength));
            AnnounceFormatting("Normal text");
            return;
        }

        if (NewRich != null) EnsureNewRichFocused(); else EnsureRichEditorFocused();
        ApplyParagraphStyle(ComposeParagraphStyle.Normal);
        AnnounceFormatting("Normal text");
    }

    /// <summary>
    /// Puts the selected paragraphs in a quote, or — when they are all in one
    /// already — takes them out of one level of it.
    /// </summary>
    internal void ToggleQuote()
    {
        if (RunEditorCommand("format.quote")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ToggleQuote(PlainBody.Text, PlainBody.SelectionStart, PlainBody.SelectionLength);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting(edit.TurnedOn ? "Quote on" : "Quote off");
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
            AnnounceFormatting("Quote cannot be changed here");
            return;
        }

        var depth = RichTextDocumentConverter.QuoteDepth(first);
        AnnounceFormatting(depth == 0 ? "Quote off"
            : !turnOff && depth == 1 ? "Quote on"
            : !turnOff ? $"Quote on, level {depth}"
            : $"Quote, level {depth}");
    }

    /// <summary>
    /// Sets one style on the selected paragraphs — the Paragraph style box and
    /// menu path. Unlike the heading keys this never toggles: choosing Heading 2
    /// on a Heading 2 leaves it one. Says nothing; the caller decides.
    /// </summary>
    private void ApplyParagraphStyle(ComposeParagraphStyle style)
    {
        if (NewRich is { } rich) { NewRichApplyParagraphStyle(rich, style); return; }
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
        if (para is null)
            label = "Normal text";
        else if (RichTextBlockEditing.HeadingLevel(para) is > 0 and var level)
            label = $"Heading {level}";
        else if (RichTextDocumentConverter.IsPreTag(para.Tag as string))
            label = "Code block";
        else if (para.Parent is ListItem item)
        {
            var kind = item.Parent is System.Windows.Documents.List { MarkerStyle: System.Windows.TextMarkerStyle.Decimal }
                ? "Numbered list item" : "Bullet list item";
            var depth = ListDepthOf(para);
            label = depth > 1 ? $"{kind}, level {depth}" : kind;
        }
        else
            label = "Normal text";
        return BlockLabels.WithQuote(label, RichTextDocumentConverter.QuoteDepth(para));
    }

    /// <summary>Shows the caret paragraph's style in the Paragraph style box, without applying anything.</summary>
    private void SyncParagraphStyleCombo()
    {
        if (_vm.CurrentMode != ComposeMode.Html) return;
        var style = NewRich is { } rich
            ? StyleOf(rich.BlockAtCaret())
            : RichTextBlockEditing.StyleOf(RichBodyBox.Selection.Start.Paragraph);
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
        bool differs = NewRich is { } rich
            ? rich.SelectedBlocks().Any(b => StyleOf(b) != chosen)
            : GetSelectedParagraphs().Any(p => RichTextBlockEditing.StyleOf(p) != chosen);
        if (differs)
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
            current = (NewRich is { } rich
                ? StyleOf(rich.BlockAtCaret())
                : RichTextBlockEditing.StyleOf(RichBodyBox.Selection.Start.Paragraph)) is { } style ? (int)style : -1;
        else if (_vm.CurrentMode == ComposeMode.Markdown)
            current = MarkdownStyleAtCaret();
        foreach (var item in ParagraphStyleMenu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag is string tag && int.Parse(tag, System.Globalization.CultureInfo.InvariantCulture) == current;
    }

    private int MarkdownStyleAtCaret()
    {
        var block = MarkdownEditing.DescribeFormattingParts(PlainBody.Text, PlainBody.CaretIndex)[0];
        if (block.StartsWith("Heading ", StringComparison.Ordinal) && block.Length > 8 && char.IsDigit(block[8]))
            return block[8] - '0';
        if (block.StartsWith("Quote", StringComparison.Ordinal)) return (int)ComposeParagraphStyle.Quote;
        return block == "Normal text" ? 0 : -1;
    }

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
        if (RunEditorCommand(ordered ? "format.numberedList" : "format.bulletList")) return;
        var name = ordered ? "Numbered list" : "Bullet list";
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ToggleListPrefix(
                PlainBody.Text, PlainBody.SelectionStart, PlainBody.SelectionLength, ordered);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting($"{name} {(edit.TurnedOn ? "on" : "off")}");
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
        AnnounceFormatting($"{name} {(inList ? "on" : "off")}");
    }

    private void InsertLink()
    {
        if (RunEditorCommand("insert.link")) return;
        var inMarkdown = _vm.CurrentMode == ComposeMode.Markdown;
        var selectionText = inMarkdown
            ? PlainBody.SelectedText.Trim()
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
                PlainBody.Text, PlainBody.SelectionStart, PlainBody.SelectionLength,
                dialog.DisplayText, dialog.Url);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting("Link inserted");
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
        AnnounceFormatting("Link inserted");
    }

    internal void ClearFormatting()
    {
        if (RunEditorCommand("format.clear")) return;
        if (_vm.CurrentMode == ComposeMode.Markdown)
        {
            var edit = MarkdownEditing.ClearFormatting(
                PlainBody.Text, PlainBody.SelectionStart, PlainBody.SelectionLength);
            ApplyMarkdownEdit(edit);
            AnnounceFormatting("Formatting cleared");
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
        AnnounceFormatting("Formatting cleared");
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
            return MarkdownEditing.DescribeFormattingParts(PlainBody.Text, PlainBody.CaretIndex);
        if (NewRich is { } rich) return NewRichFormattingParts(rich);

        var selection = RichBodyBox.Selection;

        string StateOf(object value, object onValue) =>
            value == DependencyProperty.UnsetValue ? "mixed" : Equals(value, onValue) ? "on" : "off";

        var bold   = StateOf(selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold);
        var italic = StateOf(selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic);
        var underline = SelectionHasDecoration(TextDecorationLocation.Underline) ? "on" : "off";
        var strike    = SelectionHasDecoration(TextDecorationLocation.Strikethrough) ? "on" : "off";

        var paragraph = selection.Start.Paragraph;
        var block = BlockTypeLabel(paragraph);

        List<string> parts =
        [
            block,
            $"Bold {bold}",
            $"Italic {italic}",
            $"Underline {underline}",
            $"Strikethrough {strike}",
        ];

        var font = selection.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily;
        if (RichTextDocumentConverter.IsCodeFont(font) && !RichTextDocumentConverter.IsPreTag(paragraph?.Tag as string))
            parts.Add("Code on");

        if (ImageAtCaret()?.Tag is ComposeImage picture)
            parts.Add(picture.Alt is { Length: > 0 } alt ? $"Image, {alt}" : picture.AccessibleName);

        if (LinkAt(selection.Start) is { } link)
        {
            var address = link.Tag as string ?? link.NavigateUri?.ToString();
            parts.Add(string.IsNullOrEmpty(address) ? "Link" : $"Link, {address}");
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
