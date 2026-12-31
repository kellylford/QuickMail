using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MimeKit;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

public partial class ComposeViewModel : ObservableObject, IDisposable
{
    private readonly ISendMailService _smtp;
    private readonly IAccountService _accountService;
    private readonly ICredentialService _credentials;
    private readonly IMailService _imap;
    private readonly ITemplateService _templateService;
    private readonly IMarkdownService _markdown;
    private readonly IOutboxService? _outbox;
    private readonly IConnectivityService? _connectivity;
    // Whether an account is connected right now (#614). The accounts in SenderAccounts come from disk,
    // where IsConnected is always false, so the live answer has to come from the main window.
    private readonly Func<Guid, bool>? _isAccountConnected;

    [ObservableProperty] private string _to = string.Empty;
    [ObservableProperty] private string _cc = string.Empty;
    [ObservableProperty] private string _bcc = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string _subject = string.Empty;

    /// <summary>What kind of composition this is; drives the window title prefix.</summary>
    public ComposeKind ComposeKind { get; private set; } = ComposeKind.NewMessage;

    /// <summary>
    /// Dynamic window title: "{subject or kind} - {mode} - QuickMail".
    /// The subject leads so the taskbar and Alt+Tab identify the message; the
    /// compose mode follows so the editing format is always visible.
    /// </summary>
    public string WindowTitle
    {
        get
        {
            var kindLabel = ComposeKind switch
            {
                ComposeKind.Reply        => Strings.ComposeVm_KindReply,
                ComposeKind.ReplyAll     => Strings.ComposeVm_KindReplyAll,
                ComposeKind.Forward      => Strings.ComposeVm_KindForward,
                ComposeKind.EditDraft    => Strings.ComposeVm_KindDraft,
                ComposeKind.NewDraft     => Strings.ComposeVm_KindDraft,
                ComposeKind.EditTemplate => Strings.ComposeVm_KindEditTemplate,
                _                        => Strings.ComposeVm_KindNewMessage,
            };
            var lead = string.IsNullOrWhiteSpace(Subject) ? kindLabel : Subject.Trim();
            return StringsHelper.Format(Strings.ComposeVm_WindowTitle, lead, ModeName(CurrentMode));
        }
    }
    [ObservableProperty] private string _body = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeDisplay))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(IsHtmlMode))]
    [NotifyPropertyChangedFor(nameof(IsMarkdownMode))]
    [NotifyPropertyChangedFor(nameof(IsPreviewAvailable))]
    [NotifyPropertyChangedFor(nameof(IsFormattingAvailable))]
    [NotifyPropertyChangedFor(nameof(IsSpellNavAvailable))]
    private ComposeMode _currentMode = ComposeMode.PlainText;

    /// <summary>True in HTML mode.</summary>
    public bool IsHtmlMode => CurrentMode == ComposeMode.Html;

    /// <summary>True in Markdown mode — drives preview availability.</summary>
    public bool IsMarkdownMode => CurrentMode == ComposeMode.Markdown;

    /// <summary>True in Markdown or HTML mode — the preview window is available in both.</summary>
    public bool IsPreviewAvailable => CurrentMode == ComposeMode.Markdown || CurrentMode == ComposeMode.Html;

    /// <summary>
    /// Formatting commands work in both rich modes: HTML applies real formatting,
    /// Markdown inserts the equivalent syntax. Only Plain Text has none.
    /// </summary>
    public bool IsFormattingAvailable => CurrentMode != ComposeMode.PlainText;

#pragma warning disable CA1822 // [NotifyPropertyChangedFor] raises PropertyChanged for this property on the instance, so it must be an instance member
    public bool IsSpellNavAvailable => true;
#pragma warning restore CA1822
    [ObservableProperty] private string _statusText = string.Empty;

    /// <summary>
    /// Which announcement category the View reads the accompanying <see cref="StatusText"/> under.
    ///
    /// Status is right for background progress ("Sending…", "Saving draft…") and wrong for the
    /// outcome of a command the user just invoked. Announcing "Send failed" as Status meant anyone
    /// who had turned background-progress announcements off pressed Send, watched the button come
    /// back enabled, and was told nothing at all — the report in #396.
    ///
    /// One-shot: it returns to Status after every raise, so a message assigned through neither
    /// helper cannot inherit a latched Result and interrupt. Same contract as
    /// <see cref="MainViewModel.StatusAnnouncementCategory"/>.
    /// </summary>
    public AnnouncementCategory StatusCategory { get; private set; } = AnnouncementCategory.Status;

    /// <summary>
    /// Sets <see cref="StatusText"/> as the outcome of a user action, so it is announced as a
    /// Result and survives the background-progress preference. Public because the compose window
    /// reports a few outcomes of its own (address checks, address-book adds) and must classify
    /// them the same way rather than announcing alongside the binding.
    ///
    /// The reset is safe because StatusText's PropertyChanged fires synchronously: the View has
    /// already read the category by the time this returns.
    /// </summary>
    public void SetStatusOutcome(string text) => SetStatus(text, AnnouncementCategory.Result);

    /// <summary>Sets <see cref="StatusText"/> as background progress.</summary>
    private void SetProgress(string text) => SetStatus(text, AnnouncementCategory.Status);

    private void SetStatus(string text, AnnouncementCategory category)
    {
        StatusCategory = category;
        // Cleared first so an identical message repeats. StatusText is an [ObservableProperty] with
        // an equality check, so pressing Send twice with the same empty recipient box would raise no
        // notification the second time — the user presses the button and hears nothing, which is the
        // symptom this change exists to remove. The empty value is never announced; the View skips
        // empty status text.
        StatusText = string.Empty;
        StatusText = text;
        StatusCategory = AnnouncementCategory.Status;
    }

    [ObservableProperty] private bool _isBusy = false;
    [ObservableProperty] private ObservableCollection<AccountModel> _senderAccounts = [];
    [ObservableProperty] private AccountModel? _senderAccount;
    [ObservableProperty] private ObservableCollection<AttachmentModel> _attachments = [];

    private string? _inReplyToMessageId;

    // Every copy of the message this window is writing (#1349): drafts on the server and the
    // window's Outbox row (#637), each tagged with the edit it holds and whether it is the user's
    // own. After every change to the list (a save landing, on time or late; a close decided; a
    // send) DraftCopies.Settle decides which copies stay, and the rest are removed. So auto-save
    // never replaces or removes the user's own draft, No removes what auto-save wrote, a clean
    // close, Yes or an explicit save leaves one copy, and a send trashes them all.

    private readonly List<DraftCopy> _copies = [];
    private DraftStage _stage = DraftStage.Editing;
    /// <summary>Counts the writes this window has begun: see <see cref="DraftCopy.Sequence"/>.</summary>
    private int _writeSequence;
    /// <summary>The account's Drafts folder, once known.</summary>
    private string? _draftFolderName;
    /// <summary>True when the window was opened from an Outbox row (#637).</summary>
    private bool _openedFromOutbox;

    /// <summary>The window's Outbox row, if it has one.</summary>
    /// <summary>The window's Outbox rows: usually one, two when auto-save wrote beside the user's row.</summary>
    private List<DraftCopy> OutboxRows => [.. _copies.Where(c => c.Place == DraftPlace.Outbox)];

    /// <summary>
    /// The Outbox row a write replaces (#1349), like <see cref="ReplaceTarget"/> on the server: auto-save
    /// rewrites only a row auto-save wrote, never the user's; an explicit save or a send, the newest row.
    /// </summary>
    private DraftCopy? RowTarget(bool auto) =>
        DraftCopies.Newest(OutboxRows.Where(c => !auto || !c.IsUsers));

    /// <summary>
    /// The Outbox row being rewritten now, if any. Settling leaves it alone until the write returns:
    /// removing it then races the write on the same row and can delete what was just written.
    /// </summary>
    private string? _rowBeingWritten;

    /// <summary>The last Outbox write queued; the next one waits for it.</summary>
    private Task _rowWriteTail = Task.CompletedTask;

    /// <summary>
    /// Waits for the Outbox write before this one, so this window's writes to the Outbox run one at a
    /// time, in the order they began. Two at once (Ctrl+S during an offline auto-save) could pick the
    /// same row, finish in either order, and leave the user's save recorded as auto-save's, which No
    /// then removes. Dispose the result when the write and its bookkeeping are done.
    /// </summary>
    private async Task<IDisposable> TakeRowWriteTurnAsync()
    {
        var before = _rowWriteTail;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _rowWriteTail = done.Task;
        await before;
        return new RowWriteTurn(done);
    }

    private sealed class RowWriteTurn(TaskCompletionSource done) : IDisposable
    {
        public void Dispose() => done.TrySetResult();
    }

    /// <summary>Every copy of the message as the window knows them now. For tests.</summary>
    internal IReadOnlyList<DraftCopy> Copies => _copies;
    private bool _isDirty;

    /// <summary>Bumped on every edit, so a save clears dirty only if nothing was typed while it ran.</summary>
    private int _editVersion;

    private void MarkEdited() { _isDirty = true; _editVersion++; }
    private bool _isSent;

    /// <summary>
    /// How the last Save Draft ended. The window reads this to decide whether a close may go ahead —
    /// it used to string-match "failed" in the status text, which missed "No Drafts folder found"
    /// and discarded the message (#637).
    /// </summary>
    public DraftSaveOutcome LastSaveOutcome { get; private set; } = DraftSaveOutcome.None;

    /// <summary>
    /// Raised the first time auto-save has to keep the draft on this computer instead of the
    /// server, so the window can say so (Status category) — at most once per compose window
    /// (#901). Later local saves show only in <see cref="AutoSaveText"/>.
    /// </summary>
    public event Action<string>? AutoSaveNotice;
    private bool _localAutoSaveNoticed;
    private ComposeMode _seededMode = ComposeMode.PlainText;
    private string? _seededHtmlBody;
    // The plain body the seeded HTML stands for. Once the user has edited the plain body, the
    // seeded HTML is stale and switching to HTML converts what they wrote instead.
    private string? _seededHtmlForBody;

    public bool IsDirty => _isDirty;
    public bool IsSent  => _isSent;

    /// <summary>
    /// True when the only copies of the message are ones auto-save wrote: the user never saved it
    /// with Save Draft, and the window was not opened from Drafts or the Outbox. Closing such a
    /// message asks "Save Draft?" even when auto-save is current, as Outlook and Thunderbird do:
    /// the user never chose to keep it, so No must still be able to remove it (#1349).
    /// </summary>
    internal bool HasOnlyAutoSavedCopies =>
        !_isSent && _copies.Count > 0 && _copies.All(c => !c.IsUsers);

    /// <summary>
    /// Whether closing the window asks "Save Draft?" (#1349). It does when there are unsaved edits,
    /// an address still being typed (<paramref name="typing"/>, #1305), or when only auto-save has
    /// kept the message. A sent message, an untouched new message, and a draft the user saved or
    /// opened with nothing unsaved since close without asking.
    /// <para>While Windows is signing out or shutting down (<paramref name="sessionEnding"/>), a
    /// message with nothing unsaved is not asked about: the box would only hold up the sign-out, and
    /// the auto-saved copy stays as the draft, as it did before this rule.</para>
    /// </summary>
    internal bool ShouldAskSaveOnClose(bool typing, bool sessionEnding = false) =>
        !_isSent && (_isDirty || typing || (HasOnlyAutoSavedCopies && !sessionEnding));

    /// <summary>The compose mode stored in the draft when it was last saved; PlainText for new composes.</summary>
    public ComposeMode SeededMode => _seededMode;

    /// <summary>
    /// The editing mode this compose window should open in. Drafts and messages reopened from the
    /// Outbox restore the mode they were written in, an HTML forward opens in HTML, templates stay
    /// plain text, a reply follows the original's format when <paramref name="replyInOriginalFormat"/>
    /// is on (#1050), and everything else uses <paramref name="defaultMode"/>. Call once, before the
    /// first <see cref="SetMode"/>: the reply's quoted HTML is consumed when the editor loads it.
    /// </summary>
    public ComposeMode InitialMode(ComposeMode defaultMode, bool replyInOriginalFormat) =>
        ResolveInitialMode(ComposeKind, _seededMode, _seededHtmlBody != null, _openedFromOutbox,
            defaultMode, replyInOriginalFormat);

    /// <summary>The decision behind <see cref="InitialMode"/>, kept pure so it can be tested directly.</summary>
    /// <param name="reopenedFromOutbox">
    /// A queued message keeps its Kind (a queued reply is still a Reply) and the HTML it was
    /// written with, so without this a reply queued in Markdown would come back in HTML.
    /// </param>
    /// <param name="replyInOriginalFormat">
    /// On, a reply to a message that has HTML opens in HTML, and a reply to a plain-text message
    /// does not open in HTML: an HTML default becomes Plain Text, while a Plain Text or Markdown
    /// default is kept, since both are written as plain text. Off, replies use the default.
    /// </param>
    public static ComposeMode ResolveInitialMode(
        ComposeKind kind, ComposeMode seededMode, bool hasQuotedHtml, bool reopenedFromOutbox,
        ComposeMode defaultMode, bool replyInOriginalFormat)
    {
        // Edit as New Message (#1151) keeps the original's format, as a draft does: its body is the
        // message, and converting an HTML message to the plain-text default would lose its formatting.
        if (reopenedFromOutbox
            || kind is ComposeKind.EditDraft or ComposeKind.NewDraft or ComposeKind.EditAsNew
            || (kind == ComposeKind.Forward && seededMode == ComposeMode.Html))
            return seededMode;
        if (kind == ComposeKind.EditTemplate)
            return ComposeMode.PlainText;
        if ((kind is ComposeKind.Reply or ComposeKind.ReplyAll) && replyInOriginalFormat)
        {
            if (hasQuotedHtml)
                return ComposeMode.Html;
            if (defaultMode == ComposeMode.Html)
                return ComposeMode.PlainText;
        }
        return defaultMode;
    }

    public event Action? CloseRequested;

    /// <summary>
    /// Set by the View to show a Yes/No confirmation dialog.
    /// Parameters: message, title. Returns true when the user confirms.
    /// Mirrors the pattern on MainViewModel — see CLAUDE.md MVVM Rules.
    /// </summary>
    public Func<string, string, bool>? ConfirmationRequested { get; set; }

    /// <summary>Set by the View for the send confirmation; false includes No, Cancel, and Escape.</summary>
    public Func<string, string, bool>? SendConfirmationRequested { get; set; }

    /// <summary>Fallback for hosts without a live preference provider.</summary>
    public bool ConfirmBeforeSend { get; set; }

    /// <summary>Reads the current composing preference, including changes made while composing.</summary>
    public Func<bool>? ConfirmBeforeSendProvider { get; set; }

    /// <summary>
    /// Where the people a sent message went to are remembered, for address suggestions (#1037). Set by
    /// the View; null records nothing.
    /// </summary>
    public IRecipientHistory? RecipientHistory { get; set; }

    /// <summary>Reads Settings → Remember people I send to at send time. Null or false records nothing.</summary>
    public Func<bool>? RememberRecipientsProvider { get; set; }

    /// <summary>
    /// The finished record of who a message went to, when there is one to wait for. Tests await it; the
    /// send path does not, since remembering is never worth delaying the window's close for.
    /// </summary>
    internal Task? PendingRecipientRecord { get; private set; }

    /// <summary>
    /// Remembers every To, Cc and Bcc address of a message that has been sent or queued, when the user
    /// has asked for that. Best effort: a failure is logged and never reaches the send.
    /// </summary>
    private void RememberRecipients(ComposeModel compose)
    {
        if (RecipientHistory is not { } history || RememberRecipientsProvider?.Invoke() != true) return;
        // The accounts as they are now, and as they were when this window opened, and the one sending.
        // AccountService returns an empty list rather than throwing when accounts.json cannot be read,
        // so the read alone could quietly let the user's own address through; the other two cannot fail.
        var accounts = new List<AccountModel>();
        try { accounts.AddRange(_accountService.LoadAccounts()); }
        catch (Exception ex) { LogService.Log("Send: could not read the accounts to leave the user's own addresses out", ex); }
        accounts.AddRange(SenderAccounts);
        if (SenderAccount is { } sender) accounts.Add(sender);
        var people = WithoutOwnAddresses(RecipientsOf(compose), accounts);
        if (people.Count == 0) return;
        PendingRecipientRecord = Task.Run(async () =>
        {
            try { await history.RecordAsync(people); }
            catch (Exception ex) { LogService.Log("Send: could not remember the recipients", ex); }
        });
    }

    /// <summary>
    /// Leaves out the user's own addresses — every account's address, and a shared mailbox's own address
    /// (#1037). Nobody needs themselves suggested, and a message copied to oneself, or a reply-all that
    /// includes one's own address, would otherwise put the user in their own list.
    /// </summary>
    internal static List<(string DisplayName, string EmailAddress)> WithoutOwnAddresses(
        IEnumerable<(string DisplayName, string EmailAddress)> people, IEnumerable<AccountModel> accounts)
    {
        var own = OwnAddresses(accounts);
        return people.Where(p => !own.Contains(p.EmailAddress.Trim())).ToList();
    }

    /// <summary>
    /// The user's own addresses: each account's address, a shared mailbox's address, and a sign-in name
    /// that is itself an address (an iCloud account on a custom domain signs in with its Apple ID).
    /// </summary>
    internal static HashSet<string> OwnAddresses(IEnumerable<AccountModel> accounts)
    {
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in accounts)
        {
            if (!string.IsNullOrWhiteSpace(a.Username)) own.Add(a.Username.Trim());
            if (!string.IsNullOrWhiteSpace(a.SharedAddress)) own.Add(a.SharedAddress.Trim());
            if (EmailAddressValidator.IsValid(a.LoginUsername)) own.Add(a.LoginUsername!.Trim());
        }
        return own;
    }

    /// <summary>Every address in To, Cc and Bcc with its name, read the way the message headers are built.</summary>
    internal static List<(string DisplayName, string EmailAddress)> RecipientsOf(ComposeModel compose)
    {
        var list = new MimeKit.InternetAddressList();
        AddressInput.AddTo(list, compose.To);
        AddressInput.AddTo(list, compose.Cc);
        AddressInput.AddTo(list, compose.Bcc);
        return list.Mailboxes
            .Where(m => !string.IsNullOrWhiteSpace(m.Address))
            .GroupBy(m => m.Address, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Select(m => m.Name ?? string.Empty).FirstOrDefault(n => n.Length > 0) ?? string.Empty, g.Key))
            .ToList();
    }

    // A modal confirmation runs a nested message loop before AsyncRelayCommand marks itself
    // running. Guard that interval as well as the asynchronous send and post-send cleanup.
    private bool _sendInProgress;

    /// <summary>
    /// The IAccountService this compose window was built with. Exposed so the address book
    /// opened from here (Ctrl+Shift+B) can name accounts in its account filter — without it
    /// every synced account reads as an indistinguishable "Synced contact".
    /// </summary>
    public IAccountService AccountService => _accountService;

    /// <summary>
    /// Opens another compose window. Set by whoever opened this one; null where nothing can, and then
    /// <see cref="ComposeFromLink"/> reports that nothing opened.
    /// </summary>
    public Action<ComposeModel>? OpenComposeAction { get; set; }

    /// <summary>
    /// Starts another, blank message (Ctrl+N, #1350), given this message's sending account so the
    /// opener can choose the account it would for that account's folders. Null where nothing can.
    /// </summary>
    public Action<Guid?>? NewMessageAction { get; set; }

    [RelayCommand]
    private void NewMessage() => NewMessageAction?.Invoke(SenderAccount?.Id);

    /// <summary>
    /// Opens a new message for an email link in the Markdown preview (issue #1225), from the account
    /// this message is being sent from. It takes what the reading pane takes from the same link
    /// (<see cref="Helpers.MailtoLink"/>): the recipients and the subject, cleaned to one short line,
    /// both shown in the new message before anything is sent. The link's body, cc, bcc and the rest
    /// are content the user may not have written (a quoted reply), and are never carried.
    /// Returns false when nothing opened.
    /// </summary>
    public bool ComposeFromLink(Helpers.MailtoRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Address) || OpenComposeAction is not { } open) return false;

        open(new ComposeModel
        {
            Kind      = ComposeKind.NewMessage,
            AccountId = SenderAccount?.Id ?? Guid.Empty,
            To        = request.Address,
            Subject   = request.Subject ?? string.Empty,
        });
        return true;
    }

    private readonly ISoundService? _sounds;

    /// <summary>The window's address suggestions play their sounds through it; null for none.</summary>
    internal ISoundService? Sounds => _sounds;

    public ComposeViewModel(ISendMailService smtp, IAccountService accountService, ICredentialService credentials, IMailService imap, ITemplateService templateService, IMarkdownService? markdown = null,
        IOutboxService? outbox = null, IConnectivityService? connectivity = null, Func<Guid, bool>? isAccountConnected = null,
        ISoundService? sounds = null)
    {
        _sounds = sounds;
        _isAccountConnected = isAccountConnected;
        _smtp = smtp;
        _accountService = accountService;
        _credentials = credentials;
        _imap = imap;
        _templateService = templateService;
        _markdown = markdown ?? new MarkdownService();
        _outbox = outbox;
        _connectivity = connectivity;
        _attachments.CollectionChanged += (_, _) =>
        {
            MarkEdited();
            OnPropertyChanged(nameof(AttachmentSummaryText));
            WarnIfMessageIsLarge();
        };
    }

    // Dirty-marking partial methods — fired by the [ObservableProperty] source generator
    partial void OnToChanged(string value)      => MarkEdited();
    partial void OnCcChanged(string value)      => MarkEdited();
    partial void OnBccChanged(string value)     => MarkEdited();
    partial void OnSubjectChanged(string value) => MarkEdited();
    partial void OnBodyChanged(string value)
    {
        MarkEdited();
        // An edit in Markdown mode: the HTML kept from the last switch no longer matches (#1360).
        if (!_changingMode) _modeMemory.Forget();
    }

    /// <summary>The body the last switch between HTML and Markdown left behind (#1360).</summary>
    private readonly ComposeModeMemory _modeMemory = new();

    /// <summary>True while <see cref="SetMode"/> sets <see cref="Body"/> itself.</summary>
    private bool _changingMode;

    /// <summary>For tests: whether a body is kept from the last mode switch.</summary>
    internal bool HasKeptModeBody => _modeMemory.HasCopy;

    public void Seed(ComposeModel model)
    {
        _inReplyToMessageId = model.InReplyToMessageId;
        _draftFolderName    = model.DraftFolderName;
        _openedFromOutbox   = model.OutboxId != null;
        _stage              = DraftStage.Editing;
        _copies.Clear();
        // The server copies the window opens with are the user's own: the draft opened from Drafts,
        // or those the Outbox row it was opened from carries (#1349).
        foreach (var id in new[] { model.DraftMessageId }.Concat(model.SupersededDraftIds)
                     .Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal))
            _copies.Add(new DraftCopy(DraftPlace.Server, id!, DraftCopy.Opened, 0, IsUsers: true,
                model.AccountId, model.DraftFolderName));
        _inlineImages.Clear();
        foreach (var image in model.InlineImages.Where(i => i.IsLoaded && !string.IsNullOrEmpty(i.ContentId)))
            _inlineImages[image.ContentId!] = image;
        _sourceMessage = model.SourceMessageId is { } sourceId && model.SourceAccountId is { } sourceAccount
            ? (sourceAccount, model.SourceFolderName ?? string.Empty, sourceId)
            : null;
        // Reopened from the Outbox: the row is ours until this window closes (#637).
        if (model.OutboxId != null) _outbox?.Hold(model.OutboxId);
        ComposeKind         = model.Kind;
        OnPropertyChanged(nameof(WindowTitle));

        To      = model.To;
        Cc      = model.Cc;
        Bcc     = model.Bcc;
        Subject = model.Subject;
        Body    = model.Body;

        Attachments.Clear();
        foreach (var att in model.Attachments)
            Attachments.Add(att);

        // Remember the original mode so the View can restore it after wiring up event handlers.
        // A reply carries the original as quoted HTML too; it is used if the reply opens in
        // HTML mode (see InitialMode: on by default for replies to HTML messages, #1050), or is
        // switched to it later, so the quote keeps the original's structure.
        _seededMode    = model.Mode;
        _seededHtmlBody = model.Mode == ComposeMode.Html || model.Kind is ComposeKind.Reply or ComposeKind.ReplyAll
            ? model.HtmlBody
            : null;

        // Loading existing data (reply, forward, or re-opened draft) is not itself a dirty edit
        _isDirty = false;
        // The row holds the message as it was just loaded: newer than the server copies it carries.
        if (model.OutboxId is { } rowId)
            _copies.Add(new DraftCopy(DraftPlace.Outbox, rowId, _editVersion, 0, IsUsers: true, model.AccountId,
                Carries: [.. _copies.Where(c => c.Place == DraftPlace.Server).Select(c => c.Id)]));

        var accounts = _accountService.LoadAccounts();
        SenderAccounts = new ObservableCollection<AccountModel>(accounts);
        SenderAccount = SenderAccounts.FirstOrDefault(a => a.Id == model.AccountId)
                        ?? SenderAccounts.FirstOrDefault(a => a.IsDefault)
                        ?? SenderAccounts.FirstOrDefault();

        // Auto-append signature if this is a new compose (not a draft or Outbox re-open) and the
        // account has a signature configured. Drafts already have the signature in the body, and so
        // does a message started from an existing one (Edit as New Message, an unsent .eml file, #1151),
        // whose body is already written and is kept exactly as it was.
        if (model.DraftMessageId == null && model.OutboxId == null && model.Kind != ComposeKind.EditAsNew
            && SenderAccount != null && !string.IsNullOrWhiteSpace(SenderAccount.Signature))
        {
            var sig = SenderAccount.Signature;
            Body = AppendSignature(Body, sig);
            if (_seededHtmlBody != null)
                _seededHtmlBody += SignatureHtml(sig);
            _isDirty = false; // signature insertion is not a user edit
        }

        _seededHtmlForBody = Body;
        // Which of the original's pictures a reply or forward quotes — captured now, because the
        // seeded HTML is consumed when the editor loads it.
        _sourcePictureIds = _sourceMessage is null
            ? []
            : Helpers.InlineImages.ReferencedContentIds(_seededHtmlBody);
    }

    /// <summary>
    /// The body with the signature added below a "-- " separator line. A body with text (a reply,
    /// a forward, a template) gets the separator after an empty line. An empty body (a new
    /// message) starts with two empty lines, so the caret at the top is on a line of its own and
    /// what is typed there never runs into the signature, as in Outlook and Thunderbird (#1173).
    /// The empty line between the typing and the separator also keeps a Markdown body's first
    /// paragraph from being read as a heading underlined by "--".
    /// </summary>
    internal static string AppendSignature(string? body, string signature)
    {
        body ??= string.Empty;
        if (string.IsNullOrWhiteSpace(body))
            return "\n\n-- \n" + signature;
        if (!body.EndsWith('\n'))
            body += "\n";
        return body + "\n-- \n" + signature;
    }

    /// <summary>The plain-text signature as HTML, with the same "-- " separator line.</summary>
    private static string SignatureHtml(string signature) =>
        "<p>-- <br />"
        + WebUtility.HtmlEncode(signature.Replace("\r\n", "\n").TrimEnd('\n')).Replace("\n", "<br />")
        + "</p>";

    /// <summary>
    /// Raised as an explicit Save Draft starts (Ctrl+S, the button, the menu, the palette), so the
    /// window can make addresses still being typed into addresses first, as Send does (#1314).
    /// Auto-save doesn't raise it: that would rewrite the box under the caret while the user types.
    /// </summary>
    public event Action? CommitTypedAddressesRequested;

    [RelayCommand]
    private async Task SaveDraftAsync()
    {
        CommitTypedAddressesRequested?.Invoke();
        // Every exit sets an outcome: the window's close prompt reads it, and a stale success from
        // an earlier save would otherwise let a refused save close the window and lose the message.
        LastSaveOutcome = DraftSaveOutcome.None;
        var account = SenderAccount;
        if (account == null)
        {
            LastSaveOutcome = DraftSaveOutcome.Failed;
            SetStatusOutcome(Strings.ComposeVm_SelectSender);
            return;
        }

        if (CurrentMessageBytes() > 25_000_000)
        {
            LastSaveOutcome = DraftSaveOutcome.Failed;
            SetStatusOutcome(Strings.ComposeVm_TooLarge);
            return;
        }

        IsBusy = true;
        SetProgress(Strings.ComposeVm_SavingDraft);
        try
        {
            await SaveDraftCoreAsync(account, "manual");
            LastSaveOutcome = DraftSaveOutcome.SavedToServer;
            SetStatusOutcome(Strings.ComposeVm_DraftSaved);
        }
        catch (Exception ex)
        {
            // Server first, this computer second (#637) — but only when the server could not be
            // reached. A server that answered and refused (over quota, a rejected append) is an error
            // the user has to see, not something to queue and fail again every auto-save. The one
            // deliberate exception is "no Drafts folder": the text the user typed is worth more than
            // folder purity, so it is kept locally, fails on upload with that reason, and stays
            // reopenable instead of being discarded when the window closes.
            if (ShouldKeepLocally(ex) && await TryKeepDraftLocallyAsync(account, auto: false))
            {
                LastSaveOutcome = DraftSaveOutcome.SavedLocally;
                SetStatusOutcome(CertificateRevocation.IsCause(ex) || _connectivity?.IsRevocationNotChecked(account.Id) == true
                    ? CertificateRevocation.AddReason(Strings.ComposeVm_DraftSavedLocallyNotConnected, isCause: true)
                    : Strings.ComposeVm_DraftSavedLocally);
            }
            else
            {
                LastSaveOutcome = DraftSaveOutcome.Failed;
                SetStatusOutcome(ex is DraftFolderMissingException
                    ? Strings.ComposeVm_NoDraftsFolder
                    : StringsHelper.Format(Strings.ComposeVm_SaveDraftFailed, ex.Message));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Writes the compose into the local Outbox as a draft, replacing the row it already owns.
    /// False when there is no Outbox (<c>--online</c> mode) or the store itself failed — the caller
    /// then reports the original server failure. Own try/catch: a local-store failure must never
    /// hide the server failure it was standing in for.
    /// </summary>
    private static bool ShouldKeepLocally(Exception ex)
        => ex is DraftFolderMissingException || ConnectionFailure.IsConnectionFailure(ex, CancellationToken.None);

    private async Task<bool> TryKeepDraftLocallyAsync(AccountModel account, bool auto)
    {
        if (_outbox?.IsAvailable != true) return false;
        using var turn = await TakeRowWriteTurnAsync();
        try
        {
            var version = _editVersion;
            var sequence = ++_writeSequence;
            var compose = BuildComposeModel(account.Id);
            var target = RowTarget(auto);
            string id;
            _rowBeingWritten = target?.Id;
            try { id = await _outbox.EnqueueDraftAsync(compose, account.Id, _rowBeingWritten); }
            finally { _rowBeingWritten = null; }
            // Ours while this window is open: a drain must not upload or send it from under the edit.
            _outbox.Hold(id);
            _copies.RemoveAll(c => c.Place == DraftPlace.Outbox && (c.Id == id || c.Id == target?.Id));
            _copies.Add(new DraftCopy(DraftPlace.Outbox, id, version, sequence, IsUsers: !auto, account.Id,
                Carries: CarriedBy(compose)));
            if (_editVersion == version) _isDirty = false;
            LogService.Log(auto ? "AutoSave: kept the draft on this computer" : "SaveDraft: kept the draft on this computer");
            // The next write need not wait for the removals settling starts.
            turn.Dispose();
            // A copy that landed while the row was written is not in it; and No may have come meanwhile.
            await SettleCopiesAsync();
            return true;
        }
        catch (Exception ex)
        {
            LogService.Log("SaveDraft: keeping the draft locally failed", ex);
            return false;
        }
    }

    /// <summary>The server copies an Outbox row written from <paramref name="compose"/> settles.</summary>
    private static List<string> CarriedBy(ComposeModel compose) =>
        [.. new[] { compose.DraftMessageId }.Concat(compose.SupersededDraftIds)
            .Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).Distinct(StringComparer.Ordinal)];

    /// <summary>The server copies in <paramref name="accountId"/>'s Drafts folder.</summary>
    /// A copy whose id the server never reported is left out: nothing can replace or name it.
    private IEnumerable<DraftCopy> ServerCopiesIn(Guid accountId) =>
        _copies.Where(c => c.Place == DraftPlace.Server && !string.IsNullOrEmpty(c.Id)
                           && (c.AccountId == accountId || c.AccountId == Guid.Empty));

    /// <summary>
    /// The server copy a save replaces as it writes (#1349): for auto-save, the newest copy auto-save
    /// wrote, never one of the user's own; for an explicit save, the newest copy. Whatever else the
    /// write leaves behind, settling removes.
    /// </summary>
    private DraftCopy? ReplaceTarget(bool auto, Guid accountId) =>
        DraftCopies.Newest(ServerCopiesIn(accountId).Where(c => !auto || !c.IsUsers));

    /// <summary>Drops the window's Outbox row: the message is on the server, or has been sent.</summary>
    private async Task ForgetLocalCopyAsync()
    {
        foreach (var row in OutboxRows)
        {
            _copies.Remove(row);
            await RemoveOutboxRowAsync(row.Id);
        }
    }

    /// <summary>Removes an Outbox row this window held. Best effort; never throws.</summary>
    private async Task RemoveOutboxRowAsync(string id)
    {
        if (_outbox == null) return;
        _outbox.Release(id);
        try { await _outbox.RemoveAsync(id); }
        catch (Exception ex) { LogService.Log("Compose: removing the local Outbox copy failed", ex); }
    }

    /// <summary>
    /// Queues the message in the local Outbox to be sent when the server is reachable (#637).
    /// Supersedes any draft row this compose owns. False when there is no Outbox or it failed.
    /// </summary>
    private async Task<bool> QueueSendAsync(ComposeModel compose, AccountModel account, string? queuedMessage = null)
    {
        if (_outbox?.IsAvailable != true) return false;
        using var turn = await TakeRowWriteTurnAsync();
        string id;
        try
        {
            _rowBeingWritten = RowTarget(auto: false)?.Id;
            id = await _outbox.EnqueueSendAsync(compose, account.Id, _rowBeingWritten);
        }
        catch (Exception ex)
        {
            LogService.Log("Send: queueing the message in the Outbox failed", ex);
            return false;
        }
        finally { _rowBeingWritten = null; }
        // The queued send carries every server copy, and trashes them once it goes out (#1349). Settling
        // removes any other row.
        _copies.RemoveAll(c => c.Place == DraftPlace.Outbox && c.Id == id);
        _copies.Add(new DraftCopy(DraftPlace.Outbox, id, _editVersion, ++_writeSequence, IsUsers: true, account.Id,
            Carries: CarriedBy(compose)));
        _isSent = true;
        _stage = DraftStage.Sent;
        _ = SettleCopiesAsync();
        _isDirty = false;
        RememberRecipients(compose);
        SetStatusOutcome(queuedMessage ?? Strings.ComposeVm_Queued);
        _sounds?.Play(SoundEvent.MessageQueued);
        CloseRequested?.Invoke();
        return true;
    }

    /// <summary>What the user is told when a message from a disconnected shared mailbox is queued (#614).</summary>
    internal static string SharedMailboxQueuedMessage(AccountModel account)
        => StringsHelper.Format(Strings.ComposeVm_QueuedUntilConnected, account.AccountLabel);

    /// <summary>
    /// What the user is told when a message is queued because the server's certificate could not be
    /// checked (#1503), or null for the usual words: "when you're online" would be no help to someone
    /// who is online.
    /// </summary>
    private static string? RevocationQueuedMessage(bool isCause) =>
        isCause ? CertificateRevocation.Explain(Strings.ComposeVm_QueuedNotConnected, isCause: true) : null;

    /// <summary>How long a draft save's cancellation token runs before it fires. Settable for tests.</summary>
    internal TimeSpan DraftSaveTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How much longer than <see cref="DraftSaveTimeout"/> a save is waited for before it is
    /// abandoned outright (#781). The token is the polite way to stop a save; this is the
    /// guarantee, for when something under the save does not listen to it. Settable for tests.
    /// </summary>
    internal TimeSpan DraftSaveAbandonGrace { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Numbers each draft save, so the log can follow one and a late one knows it is late.</summary>
    private int _draftSaveSerial;

    /// <summary>
    /// The watcher of the most recently abandoned save, which settles what its late result means.
    /// Exposed so tests can wait for it; nothing in the app needs to.
    /// </summary>
    internal Task AbandonedDraftSave { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// What one upload produced: the server's id for the draft, the edit it holds, the order its write
    /// began, whether auto-save wrote it, the account and folder it went to, and the copy it replaced.
    /// </summary>
    private readonly record struct DraftUpload(string MessageId, int EditVersion, int Sequence, bool IsAuto,
        Guid AccountId, string Folder, string? Replaced);

    /// <summary>
    /// Records a finished upload, on time or late (#781), in the list of copies and settles it
    /// (#1349): the copy it replaced is gone, and it joins as the user's or auto-save's. Returns the
    /// removals settling started.
    /// </summary>
    private Task AdoptUpload(DraftUpload upload)
    {
        if (upload.Replaced is { } replaced)
            _copies.RemoveAll(c => c.Place == DraftPlace.Server && c.Id == replaced);
        if (string.IsNullOrEmpty(upload.MessageId))
            LogService.Log("SaveDraft: the server reported no id for the saved draft, so it cannot be removed later");
        // A save with no id still joins the list, so settling knows it is the newest and removes what it
        // supersedes; with no id it is never replaced or removed itself (ServerCopiesIn, RemoveServerCopyAsync).
        var id = upload.MessageId ?? string.Empty;
        _copies.RemoveAll(c => c.Place == DraftPlace.Server && c.Id == id);
        _copies.Add(new DraftCopy(DraftPlace.Server, id, upload.EditVersion,
            upload.Sequence, IsUsers: !upload.IsAuto, upload.AccountId, upload.Folder));
        return SettleCopiesAsync();
    }

    /// <summary>
    /// Uploads the current compose state as a draft, replacing any previous draft. Returns or throws
    /// within <see cref="DraftSaveTimeout"/> plus <see cref="DraftSaveAbandonGrace"/> whatever the
    /// server does: a save that never came back once held <see cref="IsBusy"/> for good and stopped
    /// every later auto-save without a word in the log (#781). A save given up on throws
    /// <see cref="TimeoutException"/>, which is a connection failure, so callers keep the draft on
    /// this computer exactly as they do when the server cannot be reached (#637).
    /// </summary>
    /// <param name="account">The sending account.</param>
    /// <param name="trigger">"manual" or "auto", for the log.</param>
    /// <param name="externalCt">Cancelled when the window closes.</param>
    private async Task SaveDraftCoreAsync(AccountModel account, string trigger, CancellationToken externalCt = default)
    {
        var serial = ++_draftSaveSerial;
        var tag = $"SaveDraft ({trigger} #{serial})";
        var sw = Stopwatch.StartNew();
        // Logged without /debug, and with nothing about the message in it: the line that tells a
        // save that never started from one that started and never finished.
        LogService.Log($"{tag}: started");

        var timeoutCts = new CancellationTokenSource(DraftSaveTimeout);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, externalCt);
        var abandoned = false;
        try
        {
            var upload = UploadDraftAsync(account, auto: trigger == "auto", linked.Token);

            // Wait for the upload or the hard deadline (or the window closing), whichever comes
            // first. Deciding from one look at the upload afterwards, rather than from which
            // exception a WaitAsync threw, leaves no window in which an upload that finished right at
            // the deadline is counted as a failure and its server id dropped.
            using (var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt))
            {
                var deadline = Task.Delay(DraftSaveTimeout + DraftSaveAbandonGrace, deadlineCts.Token);
                await Task.WhenAny(upload, deadline);
                deadlineCts.Cancel();
            }

            if (!upload.IsCompleted)
            {
                // The upload is still running and nothing will wait for it any more. Cancel it in
                // case it ever looks, and leave the token sources to the watcher: disposing them
                // under a running operation turns a clean cancellation into ObjectDisposedException.
                abandoned = true;
                try { timeoutCts.Cancel(); }
                catch (AggregateException) { /* a registered callback threw; the save is abandoned either way */ }
                AbandonedDraftSave = WatchAbandonedSaveAsync(upload, tag, sw, timeoutCts, linked);
                TrackCloseWork(AbandonedDraftSave);
                if (externalCt.IsCancellationRequested)
                {
                    LogService.Log($"{tag}: abandoned after {sw.ElapsedMilliseconds} ms because the window is closing");
                    throw new OperationCanceledException(externalCt);
                }
                LogService.Log($"{tag}: no answer {sw.ElapsedMilliseconds} ms after it started, though its "
                    + $"{DraftSaveTimeout.TotalSeconds:0}-second timeout had fired; abandoned so later saves can run");
                // Its message reaches the status line through ComposeVm_SaveDraftFailed.
                throw new TimeoutException(StringsHelper.Format(Strings.ComposeVm_DraftSaveTimedOut,
                    (DraftSaveTimeout + DraftSaveAbandonGrace).TotalSeconds));
            }

            DraftUpload result;
            try
            {
                result = await upload;
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !externalCt.IsCancellationRequested)
            {
                LogService.Log($"{tag}: timed out after {sw.ElapsedMilliseconds} ms");
                throw;
            }
            catch (Exception ex)
            {
                LogService.Log($"{tag}: failed after {sw.ElapsedMilliseconds} ms ({ex.GetType().Name})");
                throw;
            }

            LogService.Log($"{tag}: saved to the server in {sw.ElapsedMilliseconds} ms");
            var settling = AdoptUpload(result);
            // Anything typed while the save ran is not in it: stay dirty so the next tick saves it.
            if (_editVersion == result.EditVersion) _isDirty = false;
            await settling;
        }
        finally
        {
            if (!abandoned)
            {
                linked.Dispose();
                timeoutCts.Dispose();
            }
        }
    }

    /// <summary>
    /// Finds the Drafts folder if it is not known yet and appends the draft, replacing
    /// <see cref="ReplaceTarget"/>. Changes no state but the folder name and the write count, so a save
    /// abandoned mid-flight cannot overwrite what a newer save recorded; what it wrote is settled
    /// when it lands (<see cref="AdoptUpload"/>).
    /// </summary>
    private async Task<DraftUpload> UploadDraftAsync(AccountModel account, bool auto, CancellationToken ct)
    {
        _draftFolderName ??= await _imap.FindDraftsFolderNameAsync(account.Id, ct);
        if (_draftFolderName == null)
            throw new DraftFolderMissingException();
        var folder = _draftFolderName;

        // An abandoned save whose folder lookup came back late must not go on to append.
        ct.ThrowIfCancellationRequested();
        var version = _editVersion;
        var sequence = ++_writeSequence;
        var compose = BuildComposeModel(account.Id);
        var replace = ReplaceTarget(auto, account.Id)?.Id;
        var messageId = await _imap.AppendDraftAsync(account.Id, compose, replace, ct);
        return new DraftUpload(messageId, version, sequence, auto, account.Id, folder, replace);
    }

    /// <summary>
    /// Removes one server copy: for good, as replacing a draft does, or to Trash once the message has
    /// been sent; then from the local cache. Best effort, never throws, and bounded so a dead
    /// connection cannot hold a close.
    /// </summary>
    private async Task RemoveServerCopyAsync(DraftCopy copy, bool trash)
    {
        var what = $"{(copy.IsUsers ? "a draft" : "an auto-saved copy")} ({copy.Id})";
        if (string.IsNullOrEmpty(copy.Id))
        {
            LogService.Log($"Compose: cannot remove {what}: the server reported no id for it");
            return;
        }
        var folder = copy.Folder ?? _draftFolderName;
        var accountId = copy.AccountId != Guid.Empty ? copy.AccountId : SenderAccount?.Id ?? Guid.Empty;
        if (folder == null || accountId == Guid.Empty)
        {
            LogService.Log($"Compose: cannot remove {what}: its account or Drafts folder is not known");
            return;
        }
        try
        {
            using var cts = new CancellationTokenSource(DraftRemoveTimeout);
            if (trash)
                await _imap.MoveToTrashAsync(accountId, folder, copy.Id, cts.Token);
            else
                await _imap.PermanentlyDeleteBatchAsync(accountId, folder, [copy.Id], cts.Token);
            LogService.Log($"Compose: {(trash ? "moved to Trash" : "removed")} {what}");
        }
        catch (Exception ex)
        {
            LogService.Log($"Compose: removing {what} failed", ex);
            return;
        }
        try
        {
            if (ForgetCachedDraftAction is { } forget) await forget(accountId, folder, copy.Id);
        }
        catch (Exception ex)
        {
            LogService.Log($"Compose: removing {what} from the local cache failed", ex);
        }
    }

    /// <summary>How long removing a draft copy is waited for. Settable for tests.</summary>
    internal TimeSpan DraftRemoveTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Called with the account, folder and id of each draft copy this window removed from the server
    /// (#1349), so the opener can drop it from the local message cache. Null where nothing is cached;
    /// the next sync of Drafts then catches up.
    /// </summary>
    public Func<Guid, string, string, Task>? ForgetCachedDraftAction { get; set; }

    /// <summary>
    /// Runs <see cref="DraftCopies.Settle"/> over the copies at the window's stage and removes what it
    /// says goes, one at a time: server copies for good (to Trash once sent), the Outbox row from the
    /// Outbox. The copies leave the list at once. The task never faults, and exit waits for it
    /// through <see cref="PendingCloseWork"/>.
    /// </summary>
    private Task SettleCopiesAsync()
    {
        // The row being written stays in the list; the writer replaces it and settles again.
        var remove = DraftCopies.Settle(_copies, _stage).Remove
            .Where(c => !(c.Place == DraftPlace.Outbox && c.Id == _rowBeingWritten)).ToList();
        if (remove.Count == 0) return Task.CompletedTask;
        foreach (var copy in remove) _copies.Remove(copy);
        var trash = _stage == DraftStage.Sent;
        var work = RemoveAllAsync(remove, trash);
        TrackCloseWork(work);
        return work;

        async Task RemoveAllAsync(IReadOnlyList<DraftCopy> copies, bool toTrash)
        {
            // Rows first: removing one is local and quick, and exit's wait is limited. A row left
            // behind uploads at the next start, after the user said No to it.
            foreach (var copy in copies.OrderBy(c => c.Place == DraftPlace.Outbox ? 0 : 1))
            {
                if (copy.Place == DraftPlace.Outbox) await RemoveOutboxRowAsync(copy.Id);
                else await RemoveServerCopyAsync(copy, toTrash);
            }
        }
    }

    /// <summary>
    /// Completes when the clean-up a close started has finished (#1349): removing a discarded
    /// auto-saved copy or the older draft a kept one replaced, and an auto-save still running at the
    /// close, including one that was abandoned and lands later. Each read waits for everything
    /// started so far and for whatever that work starts in turn. Never faults; each step logs its
    /// own failure. File, Exit waits on it, with a limit, before the app shuts down.
    /// </summary>
    public Task PendingCloseWork => WaitForCloseWorkAsync();

    /// <summary>True once No at "Save Draft?" discarded this window's auto-saved copies.</summary>
    public bool DraftsDiscarded => _stage == DraftStage.Discarded;

    private Task _closeWork = Task.CompletedTask;
    /// <summary>The auto-save running now, or the last one.</summary>
    private Task _autoSaveRun = Task.CompletedTask;

    private void TrackCloseWork(Task work) => _closeWork = Task.WhenAll(_closeWork, work);

    private async Task WaitForCloseWorkAsync()
    {
        while (true)
        {
            var work = _closeWork;
            var save = _autoSaveRun;
            var late = AbandonedDraftSave;
            await Task.WhenAll(work, save, late).ConfigureAwait(
                ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            if (work == _closeWork && save == _autoSaveRun && late == AbandonedDraftSave) return;
        }
    }

    /// <summary>
    /// No at "Save Draft?" (#1349): removes what auto-save wrote, as Outlook, Thunderbird and Gmail
    /// do: its copies on the server, and an Outbox row on this computer that only auto-save wrote.
    /// The user's own drafts (the one this window was opened from, or their last explicit Save Draft)
    /// are never touched, so a draft opened from Drafts is left as it was before the window opened.
    /// An auto-save still on its way is removed when it lands. Returns at once;
    /// <see cref="PendingCloseWork"/> completes when the removal has finished.
    /// </summary>
    public void DiscardAutoSavedCopy()
    {
        if (_stage != DraftStage.Editing) return;
        _stage = DraftStage.Discarded;
        _autoSaveCts.Cancel();
        _ = SettleCopiesAsync();
    }

    /// <summary>
    /// The window closed keeping the message (#1349): with nothing unsaved in a draft of the user's, so
    /// no question was asked, or after Yes. The newest copy is the message as the user left it, so it stays and
    /// every older copy goes. Without this, closing a draft right after an auto-save left two copies
    /// in Drafts. An auto-save still on its way stays only if it lands as the newest copy.
    /// </summary>
    public void KeepAutoSavedCopy()
    {
        if (_stage != DraftStage.Editing) return;
        _stage = DraftStage.Kept;
        _ = SettleCopiesAsync();
    }

    /// <summary>
    /// Waits out a save that was abandoned (#781) and, when it lands, settles its copy like any other
    /// (#1349): it stays if the rule keeps it at the window's stage by then, and is removed if not. A
    /// copy landing after the message was sent goes to Trash; one older than what a newer save or
    /// the Outbox row holds is removed rather than left as a duplicate.
    /// </summary>
    private async Task WatchAbandonedSaveAsync(Task<DraftUpload> upload, string tag,
        Stopwatch sw, CancellationTokenSource timeoutCts, CancellationTokenSource linked)
    {
        try
        {
            DraftUpload late;
            try
            {
                late = await upload;
            }
            catch (Exception ex)
            {
                LogService.Log($"{tag}: abandoned save ended {sw.ElapsedMilliseconds} ms after it started ({ex.GetType().Name})");
                return;
            }

            LogService.Log($"{tag}: finished {sw.ElapsedMilliseconds} ms after it started, after it was abandoned; settling it ({_stage})");
            await AdoptUpload(late);
        }
        finally
        {
            linked.Dispose();
            timeoutCts.Dispose();
        }
    }

    private sealed class DraftFolderMissingException : Exception
    {
        public DraftFolderMissingException() { }
        public DraftFolderMissingException(string message) : base(message) { }
        public DraftFolderMissingException(string message, Exception innerException) : base(message, innerException) { }
    }

    // ── Auto-save ──────────────────────────────────────────────────────────────

    private CancellationTokenSource _autoSaveCts = new();

    /// <summary>Cancels any in-flight autosave. Called by the window on closing.</summary>
    public void CancelAutoSave() => _autoSaveCts.Cancel();

    /// <summary>
    /// Starts auto-save again after a close the user turned back from: Cancel at "Save Draft?", or a
    /// save there that failed. Closing cancelled it, and it used to stay off for the rest of the
    /// window's life.
    /// </summary>
    public void ResumeAutoSave()
    {
        if (!_autoSaveCts.IsCancellationRequested || _stage != DraftStage.Editing) return;
        var old = _autoSaveCts;
        _autoSaveCts = new CancellationTokenSource();
        old.Dispose();
    }

    public void Dispose()
    {
        _autoSaveCts.Cancel();
        _autoSaveCts.Dispose();
        _sourceImagesCts.Cancel();
        _sourceImagesCts.Dispose();
        // The window is gone; whatever row it held can be drained now (#637).
        foreach (var row in OutboxRows) _outbox?.Release(row.Id);
        GC.SuppressFinalize(this);
    }

    /// <summary>Visual status-row text, e.g. "Auto-saved 3:42 PM". Never announced on success.</summary>
    [ObservableProperty] private string _autoSaveText = string.Empty;

    /// <summary>True once a failed auto-save has been announced; reset by the next success.</summary>
    private bool _autoSaveFailureAnnounced;

    /// <summary>
    /// Raised when an auto-save fails for the first time since the last success,
    /// so the View can announce it once instead of nagging every interval.
    /// </summary>
    public event Action<string>? AutoSaveFailed;

    /// <summary>
    /// Periodic background draft save. Quiet by design: success only updates
    /// <see cref="AutoSaveText"/> (visual status), and failures are announced once.
    /// Skips templates (saving a template edit as a mail draft would be wrong),
    /// untouched composes, and composes with no content worth keeping.
    /// </summary>
    public async Task AutoSaveAsync()
    {
        // The timer discards this Task, so anything thrown outside the try below vanished without
        // a trace — and the skips were silent too. Auto-save once went 13 minutes without saving or
        // logging a word before a crash took the edits with it (#781); say why a tick did nothing.
        string? skip;
        try
        {
            skip = AutoSaveSkipReason();
        }
        catch (Exception ex)
        {
            // Treated as a failed save: logged and announced once, not every tick.
            if (_lastAutoSaveSkip != ex.Message)
            {
                _lastAutoSaveSkip = ex.Message;
                LogService.Log("AutoSaveAsync: checking whether to save failed", ex);
            }
            AutoSaveText = Strings.ComposeVm_AutoSaveFailedShort;
            if (!_autoSaveFailureAnnounced)
            {
                _autoSaveFailureAnnounced = true;
                AutoSaveFailed?.Invoke(Strings.ComposeVm_AutoSaveFailed);
            }
            return;
        }
        // Only a skip that leaves edits unsaved is worth a line, and only once per change of
        // reason — an idle window or a run of identical skips adds one line, not one per tick.
        var unsavedSkip = _isDirty ? skip : null;
        if (unsavedSkip != _lastAutoSaveSkip)
        {
            _lastAutoSaveSkip = unsavedSkip;
            if (unsavedSkip != null)
                LogService.Log($"AutoSaveAsync: not saving unsaved changes ({unsavedSkip})");
        }
        if (skip != null) return;

        var account = SenderAccount!;
        // This run's own token source: ResumeAutoSave may replace the field while it runs.
        var autoSaveCts = _autoSaveCts;
        var run = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _autoSaveRun = run.Task;
        IsBusy = true;
        try
        {
            // Settling drops a row only auto-save wrote, which this copy supersedes; never the user's (#1349).
            await SaveDraftCoreAsync(account, "auto", autoSaveCts.Token);
            AutoSaveText = StringsHelper.Format(Strings.ComposeVm_AutoSaved, DateTime.Now);
            _autoSaveFailureAnnounced = false;
            // _localAutoSaveNoticed is deliberately not reset (#901): on a connection that comes
            // and goes it was said again after every server save, in the middle of editing.
        }
        catch (OperationCanceledException) when (autoSaveCts.IsCancellationRequested)
        {
            // The window is closing; its own close-time save decides what happens to the draft.
        }
        catch (Exception ex)
        {
            LogService.Log("AutoSaveAsync: draft auto-save failed", ex);
            // A close decided while this save ran settles the draft itself (#1349): keeping it on this
            // computer now would bring back a message the user said No to.
            if (_stage == DraftStage.Editing && !autoSaveCts.IsCancellationRequested
                && ShouldKeepLocally(ex) && await TryKeepDraftLocallyAsync(account, auto: true))
            {
                AutoSaveText = StringsHelper.Format(Strings.ComposeVm_KeptLocally, DateTime.Now);
                if (!_localAutoSaveNoticed)
                {
                    _localAutoSaveNoticed = true;
                    AutoSaveNotice?.Invoke(Strings.ComposeVm_AutoSaveKeepingLocally);
                }
                return;
            }
            AutoSaveText = Strings.ComposeVm_AutoSaveFailedShort;
            if (!_autoSaveFailureAnnounced)
            {
                _autoSaveFailureAnnounced = true;
                AutoSaveFailed?.Invoke(Strings.ComposeVm_AutoSaveFailed);
            }
        }
        finally
        {
            IsBusy = false;
            run.SetResult();
        }
    }

    /// <summary>The last skip reason logged, so a run of identical skips is logged once.</summary>
    private string? _lastAutoSaveSkip;

    /// <summary>Why this tick will not save, or null when it will.</summary>
    private string? AutoSaveSkipReason()
    {
        if (_isSent) return "already sent";
        if (ComposeKind == ComposeKind.EditTemplate) return "editing a template";
        if (!_isDirty) return "no changes since the last save";
        if (IsBusy) return "another save or send is still running";
        if (SenderAccount == null) return "no sender account";
        if (!HasAutoSavableContent()) return "nothing worth keeping yet";
        return null;
    }

    /// <summary>Something worth keeping: any recipient, subject, body text, or attachment.</summary>
    private bool HasAutoSavableContent()
    {
        if (!string.IsNullOrWhiteSpace(To) || !string.IsNullOrWhiteSpace(Cc) || !string.IsNullOrWhiteSpace(Bcc))
            return true;
        if (!string.IsNullOrWhiteSpace(Subject)) return true;
        if (Attachments.Count > 0) return true;
        if (CurrentMode == ComposeMode.Html)
            return !(RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty).IsEmpty;
        return !string.IsNullOrWhiteSpace(Body);
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (_sendInProgress || _isSent) return;
        if (IsBusy)
        {
            SetStatusOutcome(Strings.ComposeVm_StillSaving);
            return;
        }
        _sendInProgress = true;
        try
        {
            await SendCoreAsync();
        }
        finally
        {
            _sendInProgress = false;
        }
    }

    private async Task SendCoreAsync()
    {
        if (string.IsNullOrWhiteSpace(To))
        {
            SetStatusOutcome(Strings.ComposeVm_EnterRecipient);
            return;
        }

        var account = SenderAccount;
        if (account == null)
        {
            SetStatusOutcome(Strings.ComposeVm_SelectSender);
            return;
        }

        if (CurrentMessageBytes() > 25_000_000)
        {
            SetStatusOutcome(Strings.ComposeVm_TooLarge);
            return;
        }

        // The From header is built from this address, so an account whose "email address" is not one
        // — a login name typed into the field before it was validated at save time — produces
        // MAIL FROM:<name>, which the server rejects with a message about the recipient or the
        // sender that explains nothing. Say what is actually wrong, and where to fix it. (#396)
        if (!EmailAddressValidator.IsValid(account.Username))
        {
            SetStatusOutcome(StringsHelper.Format(Strings.ComposeVm_InvalidSender, account.Username));
            return;
        }

        var password = _credentials.GetPassword(account.Id);
        if (string.IsNullOrEmpty(password) && account.AuthType == Models.AuthType.Password)
        {
            SetStatusOutcome(Strings.ComposeVm_NoPassword);
            return;
        }

        // Deliberately busy before the modal prompt so auto-save cannot start in its nested loop.
        IsBusy = true;
        try
        {
            if ((ConfirmBeforeSendProvider?.Invoke() ?? ConfirmBeforeSend) && SendConfirmationRequested?.Invoke(
                    Strings.ComposeVm_ConfirmSendQuestion,
                    Strings.ComposeVm_ConfirmSendTitle) != true)
                return;

            SetProgress(Strings.ComposeVm_Sending);
            var compose = BuildComposeModel(account.Id, forSending: true);

            // A shared mailbox sends through its parent's sign-in (#31), so while it is disconnected
            // the send can only fail. Queue it instead; it goes out when the mailbox reconnects (#614).
            // Checked before "known offline": a disconnected shared mailbox can also be marked offline
            // (a failed folder load counts as unreachable), and "when you're online" would then send
            // someone who is online looking for a network problem instead of a sign-in.
            if (account.IsShared && _isAccountConnected?.Invoke(account.Id) == false
                && await QueueSendAsync(compose, account, SharedMailboxQueuedMessage(account)))
                return;

            // Known offline: no point holding the window for a 30-second timeout (#637).
            if (_connectivity?.IsAccountOnline(account.Id) == false && _outbox?.IsAvailable == true
                && await QueueSendAsync(compose, account, RevocationQueuedMessage(
                    _connectivity.IsRevocationNotChecked(account.Id))))
                return;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await _smtp.SendAsync(compose, account, password, cts.Token);
            }
            catch (OperationCanceledException) when (_connectivity is { IsOnline: true })
            {
                // Thirty seconds with the app online is a slow upload, not an outage: a large
                // attachment on a thin uplink. Queuing it would say "when you're online" to someone
                // who is, and could send twice if the server had already taken the data.
                SetStatusOutcome(Strings.ComposeVm_SendTimedOut);
                _sounds?.Play(SoundEvent.SendFailed);
                return;
            }
            catch (Exception ex) when (ConnectionFailure.IsConnectionFailure(ex, CancellationToken.None))
            {
                // The server never answered. A rejection (bad address, refused login) is not
                // caught here and still fails in the window, where the user can fix it.
                if (await QueueSendAsync(compose, account, RevocationQueuedMessage(CertificateRevocation.IsCause(ex))))
                    return;
                throw;
            }
            catch (InteractiveSignInRequiredException) when (account.IsShared)
            {
                // The parent's sign-in lapsed between the check above and the send (#614).
                if (await QueueSendAsync(compose, account, SharedMailboxQueuedMessage(account)))
                    return;
                throw;
            }
            _isSent = true;
            _stage = DraftStage.Sent;
            RememberRecipients(compose);
            SetStatusOutcome(Strings.ComposeVm_MessageSent);
            _sounds?.Play(SoundEvent.MessageSent);
            await ForgetLocalCopyAsync();

            // Append to Sent folder (best-effort — fire and forget so it doesn't block the UI).
            // Providers that file their own copy of sent mail (Gmail, iCloud, Outlook.com) are
            // looked for by the Message-ID the send stamped on compose, for a few seconds, and get
            // no second copy if theirs turns up (#811). The timeout leaves room for those looks.
            _ = Task.Run(async () =>
            {
                try
                {
                    using var sentCts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                    await _imap.AppendToSentAsync(account.Id, compose, sentCts.Token);
                }
                catch (Exception ex)
                {
                    LogService.Log("SendAsync: failed to append to Sent folder", ex);
                }
            });

            // Every copy of the draft on the server goes to Trash: the user's and any auto-save
            // wrote beside it (#1349).
            await SettleCopiesAsync();

            CloseRequested?.Invoke();
        }
        catch (Exception ex)
        {
            SetStatusOutcome(StringsHelper.Format(Strings.ComposeVm_SendFailed, CertificateRevocation.Message(ex)));
            _sounds?.Play(SoundEvent.SendFailed);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke();

    // ── Compose modes ──────────────────────────────────────────────────────────

    /// <summary>Status-bar label for the active mode, e.g. "Mode: Markdown".</summary>
    public string ModeDisplay => StringsHelper.Format(Strings.ComposeVm_ModeDisplay, ModeName(CurrentMode));

    /// <summary>A mode's name, as the Compose mode box shows it.</summary>
    internal static string ModeName(ComposeMode mode) => mode switch
    {
        ComposeMode.Markdown => Strings.Compose_ModeMarkdown,
        ComposeMode.Html     => Strings.Compose_ModeHtml,
        _                    => Strings.Compose_ModePlainText,
    };

    /// <summary>
    /// Set by the View. Returns the rich editor's current content serialized as
    /// HTML, Markdown, and plain text. Null until the View wires it.
    /// </summary>
    public Func<RichBodySnapshot>? RichBodyProvider { get; set; }

    /// <summary>
    /// Set by the View. Returns only the rich editor's HTML, for callers that need nothing
    /// else, so they don't also run the Markdown and plain-text writers over a long message.
    /// Falls back to <see cref="RichBodyProvider"/> when unset.
    /// </summary>
    public Func<string>? RichHtmlProvider { get; set; }

    /// <summary>The rich editor's HTML, or null when the View has wired neither provider.</summary>
    private string? CurrentRichHtml() =>
        RichHtmlProvider?.Invoke() ?? RichBodyProvider?.Invoke().Html;

    /// <summary>
    /// Raised when content must flow into the rich editor (entering HTML mode).
    /// The View converts the HTML fragment into the editor document.
    /// </summary>
    public event Action<string>? LoadHtmlIntoEditorRequested;

    /// <summary>
    /// Raised to insert plain text (e.g. a template) at the editor's caret, in
    /// whichever editor the current mode uses.
    /// </summary>
    public event Action<string>? InsertTextIntoEditorRequested;

    /// <summary>
    /// Switches the editing mode, converting the body content. Switching from a
    /// rich mode to Plain Text asks for confirmation because formatting is lost.
    /// Returns true when the switch happened.
    /// </summary>
    public bool SetMode(ComposeMode newMode)
    {
        if (newMode == CurrentMode) return false;

        // Downgrading to plain text discards formatting — confirm first.
        // An unwired ConfirmationRequested (tests) counts as confirmed so the
        // switch is never silently impossible.
        if (newMode == ComposeMode.PlainText && HasFormattingWorthConfirming())
        {
            // Plain text cannot hold a picture; say how many will go (#729).
            var pictures = ReferencedInlineImages().Count;
            var message = pictures == 0
                ? Strings.ComposeVm_FormattingLost
                : StringsHelper.Count(pictures, Strings.ComposeVm_FormattingAndPicturesLost_One, Strings.ComposeVm_FormattingAndPicturesLost_Other);
            var confirmed = ConfirmationRequested?.Invoke(message, Strings.ComposeVm_SwitchToPlainTextTitle) ?? true;
            if (!confirmed) return false;
        }

        // Only a switch between HTML and Markdown keeps what it left (#1360); see each case below.
        if (CurrentMode == ComposeMode.PlainText || newMode == ComposeMode.PlainText)
            _modeMemory.Forget();

        _changingMode = true;
        try
        {
            SwitchBody(newMode);
        }
        finally
        {
            _changingMode = false;
        }

        CurrentMode = newMode;
        return true;
    }

    private void SwitchBody(ComposeMode newMode)
    {
        switch (CurrentMode, newMode)
        {
            case (ComposeMode.PlainText, ComposeMode.Markdown):
                break; // plain text is valid Markdown source — pass through as-is

            case (ComposeMode.PlainText, ComposeMode.Html):
                bool useSeeded = _seededHtmlBody != null && Body == _seededHtmlForBody;
                var htmlToLoad = useSeeded ? _seededHtmlBody! : _markdown.PlainTextToHtml(Body);
                _seededHtmlBody = null; // consume: only used for the initial draft, forward or reply
                try
                {
                    LoadHtmlIntoEditorRequested?.Invoke(htmlToLoad);
                }
                catch (Exception ex) when (useSeeded)
                {
                    // The original's HTML couldn't be loaded into the editor (a nested link made
                    // WPF throw before 0.8.82). A reply or forward with a plain quote beats an
                    // error box over a half-built window: fall back to the plain-text body, which
                    // already holds the quote.
                    LogService.Log("Compose: the original message's HTML could not be loaded; using its text instead", ex);
                    useSeeded = false;
                    LoadHtmlIntoEditorRequested?.Invoke(_markdown.PlainTextToHtml(Body));
                }
                // The seeded HTML of a reply or forward shows the original's pictures. They are
                // fetched when that HTML reaches the editor — at open, or later when a reply that
                // opened in Plain Text or Markdown is switched to HTML (#729).
                if (useSeeded)
                    _ = FetchSourcePicturesAsync();
                break;

            case (ComposeMode.Markdown, ComposeMode.Html):
                // Back from a switch with nothing edited: the HTML exactly as it was left.
                var leftMarkdown = Body;
                LoadHtmlIntoEditorRequested?.Invoke(_modeMemory.Restore(ComposeMode.Html, leftMarkdown)
                    ?? (IsUntouchedNewMessageBody
                        ? _markdown.PlainTextToHtml(leftMarkdown)
                        : _markdown.ToHtml(leftMarkdown)));
                // Keep the Markdown, with the HTML the editor now holds to tell whether it is edited.
                if (CurrentRichHtml() is { } loadedHtml)
                    _modeMemory.Remember(ComposeMode.Markdown, leftMarkdown, loadedHtml);
                else
                    _modeMemory.Forget();
                break;

            case (ComposeMode.Markdown, ComposeMode.PlainText):
                if (!IsUntouchedNewMessageBody)
                    Body = _markdown.ToPlainText(Body);
                break;

            case (ComposeMode.Html, ComposeMode.Markdown):
                var mdSnap = RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty;
                if (mdSnap.IsEmpty && RichBodyProvider != null)
                    LogService.Debug("SetMode Html→Markdown: provider returned empty snapshot");
                // Back from a switch with nothing edited: the Markdown exactly as it was left.
                Body = _modeMemory.Restore(ComposeMode.Markdown, mdSnap.Html) ?? mdSnap.Markdown;
                _modeMemory.Remember(ComposeMode.Html, mdSnap.Html, Body);
                break;

            case (ComposeMode.Html, ComposeMode.PlainText):
                var ptSnap = RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty;
                if (ptSnap.IsEmpty && RichBodyProvider != null)
                    LogService.Debug("SetMode Html→PlainText: provider returned empty snapshot");
                Body = ptSnap.PlainText;
                break;
        }
    }

    /// <summary>
    /// True while a new message's body is still the text it opened with: empty lines, "-- " and the
    /// signature (#1173). That text was written as plain text, so leaving Markdown keeps it as it is.
    /// Through Markdown its leading empty lines would be dropped and the caret would land on the
    /// "--" line, so typing would run into the signature again.
    /// </summary>
    private bool IsUntouchedNewMessageBody =>
        ComposeKind == ComposeKind.NewMessage && _copies.Count == 0
        && !string.IsNullOrEmpty(Body) && Body == _seededHtmlForBody;

    private bool HasFormattingWorthConfirming() => CurrentMode switch
    {
        ComposeMode.Markdown => !string.IsNullOrWhiteSpace(Body) && !IsUntouchedNewMessageBody
                                && Body != _markdown.ToPlainText(Body),
        ComposeMode.Html     => HtmlHasFormattingWorthConfirming(RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty),
        _                    => false,
    };

    // The Markdown of text with no formatting is that text, so when the two agree nothing is lost
    // going to plain text — a Plain → HTML → Plain round trip doesn't ask (#887). A picture is
    // always lost, and so is underline (written "++" in Markdown, but plain text can't show it);
    // either always asks.
    private bool HtmlHasFormattingWorthConfirming(RichBodySnapshot snap)
    {
        if (snap.IsEmpty) return false;
        if (PicturesReferencedBy(snap.Html).Count > 0) return true;
        if (snap.Html.Contains("<u>", StringComparison.OrdinalIgnoreCase)) return true;
        // Empty lines don't count, nor quote lines with nothing in them (">", "> >"). Plain text
        // keeps each line and each empty line as it is (#1130); Markdown puts a blank line between
        // paragraphs, written ">" inside a quote, and one more for each empty line, so the two
        // differ there even when no formatting would be lost.
        static string Norm(string s) => string.Join("\n",
            s.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd())
             .Where(l => l.Any(c => c != '>' && !char.IsWhiteSpace(c))));
        // Without the backslashes that keep text that looks like Markdown from being read as it (#1360).
        return Norm(Helpers.RichTextDocumentConverter.WithoutMarkdownEscapes(snap.Markdown)) != Norm(snap.PlainText);
    }

    /// <summary>Renders the current Markdown body as a full HTML document for the preview pane.</summary>
    public string RenderPreviewHtml() => _markdown.WrapDocument(_markdown.ToHtml(Body), Subject);

    /// <summary>Returns the rendered HTML body fragment for the preview window, without any wrapper or styles.</summary>
    public string GetBodyHtml() => CurrentMode switch
    {
        ComposeMode.Markdown => _markdown.ToHtml(Body),
        // As it is sent: each line one line high (#1130).
        ComposeMode.Html     => Helpers.RichTextDocumentConverter.ToMailHtml(CurrentRichHtml() ?? string.Empty),
        _                    => string.Empty,
    };

    /// <summary>Called by the View when the rich editor content changes (RichTextBox has no Body binding).</summary>
    public void MarkBodyDirty()
    {
        MarkEdited();
        // An edit in the HTML editor: the Markdown kept from the last switch no longer matches (#1360).
        _modeMemory.Forget();
    }

    /// <summary>
    /// Opens the template picker. The View subscribes to this event to show the dialog.
    /// </summary>
    public event Func<Task<MessageTemplate?>>? InsertTemplateRequested;

    [RelayCommand]
    private async Task InsertTemplateAsync()
    {
        if (InsertTemplateRequested == null) return;
        var template = await InsertTemplateRequested();
        if (template == null) return;

        var displayName = !string.IsNullOrWhiteSpace(SenderAccount?.DisplayName)
            ? SenderAccount!.DisplayName
            : !string.IsNullOrWhiteSpace(SenderAccount?.Username)
                ? SenderAccount!.Username
                : string.Empty;
        var now = DateTime.Now;

        var body = template.Body
            .Replace("{sender}", displayName, StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", now.ToString("d"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("t"), StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(template.Subject) && string.IsNullOrWhiteSpace(Subject))
            Subject = template.Subject
                .Replace("{sender}", displayName, StringComparison.OrdinalIgnoreCase)
                .Replace("{date}", now.ToString("d"), StringComparison.OrdinalIgnoreCase)
                .Replace("{time}", now.ToString("t"), StringComparison.OrdinalIgnoreCase);

        _modeMemory.Forget();
        // The editor inserts at the caret, as one undo step, on lines of its own (#888, #889).
        // Unwired (tests), plain text falls back to appending.
        if (InsertTextIntoEditorRequested != null)
            InsertTextIntoEditorRequested(body);
        else if (CurrentMode != ComposeMode.Html)
            Body += body;
        SetStatusOutcome(StringsHelper.Format(Strings.ComposeVm_TemplateInserted, template.Title));
    }

    [RelayCommand]
    private async Task SaveAsTemplateAsync()
    {
        // Templates are plain-text only — in HTML mode use the editor's text rendering.
        var templateBody = CurrentMode == ComposeMode.Html
            ? (RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty).PlainText
            : Body;
        if (string.IsNullOrWhiteSpace(templateBody))
        {
            SetStatusOutcome(Strings.ComposeVm_NothingToSave);
            return;
        }

        var template = new MessageTemplate
        {
            Title = Subject.Trim().Length > 0 ? Subject.Trim() : Strings.ComposeVm_Untitled,
            Subject = Subject,
            Body = templateBody
        };

        await _templateService.AddAsync(template);
        SetStatusOutcome(StringsHelper.Format(Strings.ComposeVm_TemplateSaved, template.Title));
    }

    /// <summary>
    /// Set by the View to show a multi-select Open File dialog (CLAUDE.md MVVM rules:
    /// Win32 dialogs are View-layer). Returns the chosen paths, or null when cancelled
    /// or unwired (headless/tests).
    /// </summary>
    public Func<string[]?>? OpenFilePathsRequested { get; set; }

    [RelayCommand]
    private async Task AddAttachmentsAsync()
    {
        var paths = OpenFilePathsRequested?.Invoke();
        if (paths == null) return;
        foreach (var path in paths)
            await AddAttachmentFromPathAsync(path);
    }

    /// <summary>
    /// Adds a file as an attachment (shared by AddAttachmentsCommand and clipboard paste).
    /// Reads asynchronously so large attachments don't freeze the window on slow disks.
    /// </summary>
    public async Task AddAttachmentFromPathAsync(string path)
    {
        if (!File.Exists(path)) return;
        var info  = new FileInfo(path);
        var bytes = await File.ReadAllBytesAsync(path);
        Attachments.Add(new AttachmentModel
        {
            FileName    = info.Name,
            ContentType = AttachmentModel.ContentTypeFromFileName(info.Name),
            FileSize    = info.Length,
            Content     = bytes,
        });
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentModel? attachment)
    {
        if (attachment != null)
            Attachments.Remove(attachment);
    }

    /// <summary>e.g. "3 files, 1.8 MB of 25 MB limit"</summary>
    public string AttachmentSummaryText
    {
        get
        {
            var count = Attachments.Count;
            if (count == 0) return string.Empty;
            var totalBytes = Attachments.Sum(a => a.FileSize);
            var totalDisplay = totalBytes >= 1_048_576
                ? StringsHelper.Format(Strings.ComposeVm_SizeMegabytes, totalBytes / 1_048_576.0)
                : StringsHelper.Format(Strings.ComposeVm_SizeKilobytes, totalBytes / 1_024.0);
            return StringsHelper.Count(count, Strings.ComposeVm_AttachmentSummary_One, Strings.ComposeVm_AttachmentSummary_Other, totalDisplay);
        }
    }

    [RelayCommand]
    private async Task OpenComposeAttachmentAsync(AttachmentModel? attachment)
    {
        if (attachment?.Content == null) return;

        // Sanitized: forwarded/replied attachments carry server-supplied names, so a
        // crafted name (path separators, absolute path) must not escape the temp folder.
        var safeFileName = AttachmentSafety.SanitizeFileName(attachment.FileName);

        if (AttachmentSafety.IsDangerousExtension(safeFileName))
        {
            // CLAUDE.md MVVM Rules: ViewModels must not call MessageBox directly.
            // If the View hasn't wired a confirmation handler, treat that as deny so
            // we never silently open something potentially dangerous.
            var confirmed = ConfirmationRequested?.Invoke(
                StringsHelper.Format(Strings.ComposeVm_ExecutableWarning, safeFileName),
                Strings.ComposeVm_SecurityWarningTitle) ?? false;
            if (!confirmed) return;
        }

        // Per-attachment subfolder so two files with the same name (invoice.pdf, invoice.pdf
        // from different messages or sessions) don't overwrite each other in %TEMP%\QuickMail.
        var tempDir = Path.Combine(Path.GetTempPath(), "QuickMail", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var tempPath = Path.Combine(tempDir, safeFileName);
        await File.WriteAllBytesAsync(tempPath, attachment.Content);
        Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
    }

    /// <summary>The text without the empty (or blank) lines at its very end.</summary>
    internal static string WithoutTrailingEmptyLines(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"(\r?\n[ \t]*)+\z", string.Empty);

    /// <param name="forSending">
    /// True for the message that is sent (or queued to send): in every mode the empty lines at the
    /// very end of the body are left off, so a final Enter is not a blank line for the recipient.
    /// A draft keeps them (#1130).
    /// </param>
    internal ComposeModel BuildComposeModel(Guid accountId, bool forSending = false)
    {
        // Resolve the body parts for the active mode. Markdown mode sends the
        // markdown source as the text/plain part (it reads naturally as text);
        // HTML mode sends the stripped plain text. An effectively empty rich body
        // falls back to text/plain only.
        var body = forSending ? WithoutTrailingEmptyLines(Body) : Body;
        string? htmlBody = null;
        switch (CurrentMode)
        {
            case ComposeMode.Markdown when !string.IsNullOrWhiteSpace(Body):
                // The trimmed body when sending: blank lines at the end are empty lines (#1360).
                htmlBody = _markdown.WrapDocument(
                    Helpers.InlineImages.RestoreUndescribed(_markdown.ToHtml(body)), Subject);
                break;

            case ComposeMode.Html:
                if (RichBodyProvider == null)
                    throw new InvalidOperationException("RichBodyProvider must be set before sending in HTML mode.");
                var snapshot = RichBodyProvider.Invoke();
                if (!snapshot.IsEmpty)
                {
                    body     = forSending ? WithoutTrailingEmptyLines(snapshot.PlainText) : snapshot.PlainText;
                    var html = forSending
                        ? Helpers.RichTextDocumentConverter.WithoutTrailingEmptyLines(snapshot.Html)
                        : snapshot.Html;
                    htmlBody = _markdown.WrapDocument(Helpers.RichTextDocumentConverter.ToMailHtml(html), Subject);
                }
                break;
        }

        // The newest server copy is what an Outbox row or a queued send replaces; it carries the
        // others, so whatever settles the row settles them too (#1349).
        var serverCopies = ServerCopiesIn(accountId).ToList();
        var newestServer = DraftCopies.Newest(serverCopies);

        return new ComposeModel
        {
            // Kind and the Outbox row travel with the model so a queued reply reopens as a reply.
            Kind                = ComposeKind,
            OutboxId            = DraftCopies.Newest(OutboxRows)?.Id,
            AccountId           = accountId,
            To                  = To,
            Cc                  = Cc,
            Bcc                 = Bcc,
            Subject             = Subject,
            Body                = body,
            Mode                = CurrentMode,
            HtmlBody            = htmlBody,
            InReplyToMessageId  = _inReplyToMessageId,
            DraftMessageId      = newestServer?.Id,
            SupersededDraftIds  = [.. serverCopies.Where(c => c != newestServer).Select(c => c.Id)],
            DraftFolderName     = _draftFolderName,
            Attachments         = Attachments.ToList(),
            // Only the pictures the body still shows: one deleted from the body is not sent.
            InlineImages        = PicturesReferencedBy(htmlBody),
        };
    }

    // ── Pictures in the body (#729) ──────────────────────────────────────────
    //
    // The bytes of every picture put into the body, keyed by Content-ID. Both rich editors refer
    // to a picture as cid:<Content-ID> (an <img> in HTML mode, ![alt](cid:…) in Markdown), so a
    // mode switch keeps them. Deleting a picture from the body leaves its bytes here — Undo can
    // bring it back — and BuildComposeModel sends only the ones still referenced.

    private readonly Dictionary<string, AttachmentModel> _inlineImages = new(StringComparer.OrdinalIgnoreCase);
    private (Guid AccountId, string FolderName, string MessageId)? _sourceMessage;
    private HashSet<string> _sourcePictureIds = [];
    private bool _sourceFetchStarted;
    private readonly CancellationTokenSource _sourceImagesCts = new();
    private bool _largeMessageWarned;

    /// <summary>
    /// Raised when pictures arrive after the window opened — a reply's or forward's quoted
    /// pictures, fetched from the original message — so the editor can draw them in place of
    /// their placeholders.
    /// </summary>
    public event Action? InlineImagesArrived;

    /// <summary>
    /// Set by the View: the Content-IDs of the pictures the editor actually shows. A reply's or
    /// forward's fetch is limited to these, so a picture hidden in the original's markup — in a
    /// comment, a style block or an attribute value — is never downloaded.
    /// </summary>
    public Func<IReadOnlySet<string>>? EditorPictureIdsProvider { get; set; }

    /// <summary>Stores a picture for the body and returns its Content-ID.</summary>
    public string AddInlineImage(byte[] bytes, string contentType, string fileName)
    {
        var contentId = Helpers.InlineImages.NewContentId();
        _inlineImages[contentId] = new AttachmentModel
        {
            FileName = string.IsNullOrWhiteSpace(fileName) ? "image" : fileName,
            ContentType = contentType,
            FileSize = bytes.LongLength,
            Content = bytes,
            ContentId = contentId,
        };
        MarkEdited();
        WarnIfMessageIsLarge();
        return contentId;
    }

    /// <summary>The bytes of a body picture by its <c>src</c> (<c>cid:…</c>) or bare Content-ID; null when unknown.</summary>
    public byte[]? GetInlineImageBytes(string srcOrContentId)
    {
        var id = srcOrContentId.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) ? srcOrContentId[4..] : srcOrContentId;
        return _inlineImages.TryGetValue(id, out var image) ? image.Content : null;
    }

    /// <summary>The stored pictures that the HTML's &lt;img&gt; tags show.</summary>
    private List<AttachmentModel> PicturesReferencedBy(string? html) =>
        PicturesWithIds(Helpers.InlineImages.ReferencedContentIds(html));

    private List<AttachmentModel> PicturesWithIds(HashSet<string> ids) =>
        _inlineImages.Values.Where(i => ids.Contains(i.ContentId!)).ToList();

    /// <summary>The pictures the body shows now, in whichever mode it is in.</summary>
    private List<AttachmentModel> ReferencedInlineImages() => CurrentMode switch
    {
        ComposeMode.Html => PicturesReferencedBy(CurrentRichHtml() ?? string.Empty),
        ComposeMode.Markdown => PicturesWithIds(Helpers.InlineImages.ReferencedInMarkdown(Body)),
        _ => [],
    };

    /// <summary>Attachments plus the pictures in the body — what the 25 MB limit and the 10 MB warning count.</summary>
    private long CurrentMessageBytes() =>
        Attachments.Sum(a => a.FileSize) + ReferencedInlineImages().Sum(i => i.FileSize);

    /// <summary>Says once, when the message first grows past 10 MB, that some servers refuse that much.</summary>
    private void WarnIfMessageIsLarge()
    {
        if (_largeMessageWarned) return;
        var total = Attachments.Sum(a => a.FileSize) + _inlineImages.Values.Sum(i => i.FileSize);
        if (total <= Helpers.ImageProcessing.LargeMessageBytes) return;
        _largeMessageWarned = true;
        SetStatusOutcome(Strings.ComposeVm_LargeMessage);
    }

    /// <summary>
    /// For a reply or forward whose quoted HTML shows pictures: fetches them from the original
    /// message and raises <see cref="InlineImagesArrived"/>. Called by the window once it is
    /// listening. A failure leaves the placeholders; the message is still sendable.
    /// </summary>
    public async Task FetchSourcePicturesAsync()
    {
        if (_sourceMessage is not { } source || _sourceFetchStarted) return;
        _sourceFetchStarted = true;
        var wanted = new HashSet<string>(_sourcePictureIds, StringComparer.OrdinalIgnoreCase);
        if (EditorPictureIdsProvider?.Invoke() is { } shown)
            wanted.IntersectWith(shown);
        wanted.RemoveWhere(_inlineImages.ContainsKey);
        if (wanted.Count == 0) return;

        List<AttachmentModel> fetched;
        try
        {
            fetched = await Helpers.InlineImages.FetchAsync(
                _imap, source.AccountId, source.FolderName, source.MessageId, wanted, ct: _sourceImagesCts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (ObjectDisposedException) { return; }

        // Only ordinary picture formats come across from a message someone else sent: anything
        // else would be handed to a Windows image decoder in this process for no benefit.
        fetched = fetched.Where(i => EmbeddedPictureLoader.IsDisplayable(i.ContentType)).ToList();
        foreach (var image in fetched)
            _inlineImages.TryAdd(image.ContentId!, image);
        if (fetched.Count > 0)
            InlineImagesArrived?.Invoke();
    }

    // ── Factory helpers ────────────────────────────────────────────────────────

    public static ComposeModel CreateReply(MailMessageDetail detail, Guid accountId)
    {
        var subject = detail.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
            ? detail.Subject
            : $"Re: {detail.Subject}";

        var attribution = $"\n\nOn {detail.Date.ToLocalTime():f}, {detail.From} wrote:\n";

        // Fall back to HTML→text conversion when the message has no plain-text part.
        // HTML-only messages otherwise reply with an empty quote — the attribution
        // line with nothing under it (issue #260).
        var plainBody = string.IsNullOrEmpty(detail.PlainTextBody) && !string.IsNullOrEmpty(detail.HtmlBody)
            ? HtmlStripper.ToPlainText(detail.HtmlBody)
            : detail.PlainTextBody;

        var quoted = string.Join("\n", System.Array.ConvertAll(
            plainBody.Split('\n'),
            line => "> " + line));

        return new ComposeModel
        {
            Kind      = ComposeKind.Reply,
            AccountId = accountId,
            To = string.IsNullOrEmpty(detail.ReplyTo) ? detail.From : detail.ReplyTo,
            Subject = subject,
            Body = attribution + quoted,
            // Used only when the reply opens in HTML mode. A plain-text original needs no
            // HTML of its own: PlainTextToHtml turns the "> " lines into a real quote.
            HtmlBody = string.IsNullOrEmpty(detail.HtmlBody) ? null : BuildReplyHtmlBlock(detail),
            InReplyToMessageId = detail.InternetMessageId,
            SourceAccountId  = detail.AccountId,
            SourceFolderName = detail.FolderName,
            SourceMessageId  = detail.MessageId,
        };
    }

    /// <summary>
    /// The HTML-mode reply body: an empty paragraph to type in, the attribution as a
    /// paragraph of its own (spell check stops at it — see SpellCheckSources), and the
    /// original's own HTML inside a blockquote, so its headings, lists, links and any
    /// earlier quotes keep their structure instead of becoming "&gt;" characters.
    /// </summary>
    private static string BuildReplyHtmlBlock(MailMessageDetail detail)
    {
        var body = StripHtmlWrappers(detail.HtmlBody);
        var date = detail.Date.ToLocalTime().ToString("f");
        // Two empty lines above the attribution, as the plain-text reply has ("\n\n"), so what the
        // user writes is not pressed against "On … wrote:" (#1130).
        return $"""
            <p></p>
            <p></p>
            <p>On {WebUtility.HtmlEncode(date)}, {WebUtility.HtmlEncode(detail.From)} wrote:</p>
            <blockquote>
            {body}
            </blockquote>
            """;
    }


    /// <param name="ownAddress">The sender's own email address; excluded from the Cc list to avoid self-addressing.</param>
    public static ComposeModel CreateReplyAll(MailMessageDetail detail, Guid accountId, string ownAddress = "")
    {
        var model = CreateReply(detail, accountId);

        // Also exclude whichever address landed in model.To (the original From or ReplyTo).
        // Otherwise mailing-list senders who were Cc'd on their own message appear on both
        // the To and Cc lines of the reply-all.
        var toAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (InternetAddressList.TryParse(model.To ?? string.Empty, out var modelToList))
        {
            foreach (var a in modelToList.OfType<MailboxAddress>())
                toAddresses.Add(a.Address);
        }
        if (!string.IsNullOrEmpty(ownAddress))
            toAddresses.Add(ownAddress);

        // Merge original To + Cc, excluding the sender's own address and the To recipient,
        // into the new Cc. Use TryParse so empty/malformed address strings return an empty
        // list rather than throwing MimeKit.ParseException.
        _ = InternetAddressList.TryParse(detail.To ?? string.Empty, out var toList);
        _ = InternetAddressList.TryParse(detail.Cc ?? string.Empty, out var ccList);
        var recipients = (toList ?? [])
            .Concat(ccList ?? [])
            .OfType<MailboxAddress>()
            .Where(a => !toAddresses.Contains(a.Address))
            .GroupBy(a => a.Address, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        model.Cc   = string.Join(", ", recipients.Select(a => a.ToString()));
        model.Kind = ComposeKind.ReplyAll;
        return model;
    }

    public static ComposeModel CreateForward(MailMessageDetail detail, Guid accountId)
    {
        var subject = detail.Subject.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase)
                   || detail.Subject.StartsWith("FW:", StringComparison.OrdinalIgnoreCase)
            ? detail.Subject
            : $"Fwd: {detail.Subject}";

        var header = $"\n\n---------- Forwarded message ----------\n"
                   + $"From: {detail.From}\n"
                   + $"Date: {detail.Date.ToLocalTime():f}\n"
                   + $"Subject: {detail.Subject}\n"
                   + $"To: {detail.To}\n\n";

        // Fall back to HTML→text conversion when the message has no plain-text part.
        var plainBody = string.IsNullOrEmpty(detail.PlainTextBody) && !string.IsNullOrEmpty(detail.HtmlBody)
            ? HtmlStripper.ToPlainText(detail.HtmlBody)
            : detail.PlainTextBody;

        var model = new ComposeModel
        {
            Kind      = ComposeKind.Forward,
            AccountId = accountId,
            Subject   = subject,
            Body      = header + plainBody,
            // So the forward can carry the original's pictures, not just their cid: references.
            SourceAccountId  = detail.AccountId,
            SourceFolderName = detail.FolderName,
            SourceMessageId  = detail.MessageId,
        };

        if (!string.IsNullOrEmpty(detail.HtmlBody))
        {
            model.HtmlBody = BuildForwardedHtmlBlock(detail);
            model.Mode     = ComposeMode.Html;
        }

        return model;
    }

    private static string BuildForwardedHtmlBlock(MailMessageDetail detail)
    {
        // Strip outer html/head/body wrappers so we don't nest them inside the blockquote.
        var body = StripHtmlWrappers(detail.HtmlBody);
        var date = detail.Date.ToLocalTime().ToString("f");
        // Two empty lines above the header, as the plain-text forward has ("\n\n") (#1130).
        return $"""
            <p>&#160;</p>
            <p>&#160;</p>
            <div>
              <p>---------- Forwarded message ----------<br />
              From: {WebUtility.HtmlEncode(detail.From)}<br />
              Date: {WebUtility.HtmlEncode(date)}<br />
              Subject: {WebUtility.HtmlEncode(detail.Subject)}<br />
              To: {WebUtility.HtmlEncode(detail.To)}</p>
            </div>
            <blockquote style="border-left: 2px solid #ccc; padding-left: 8px; margin-left: 4px;">
            {body}
            </blockquote>
            """;
    }

    private static string StripHtmlWrappers(string html)
    {
        // Remove leading <!DOCTYPE...> and <html...>...</html> wrapper if present so the
        // fragment can be embedded safely inside a blockquote without double html/body nesting.
        var s = html.Trim();

        // Strip <!DOCTYPE ...>
        if (s.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase))
        {
            var end = s.IndexOf('>');
            if (end >= 0) s = s[(end + 1)..].TrimStart();
        }

        // Extract content of <body>…</body> if present.
        var bodyStart = s.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        if (bodyStart >= 0)
        {
            // Scan past quoted attribute values to find the true end of the opening tag.
            var bodyTagEnd = IndexOfTagClose(s, bodyStart);
            if (bodyTagEnd >= 0)
            {
                var bodyClose = s.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
                s = bodyClose > bodyTagEnd
                    ? s[(bodyTagEnd + 1)..bodyClose]
                    : s[(bodyTagEnd + 1)..];
            }
        }
        else
        {
            // No <body> — try stripping the outer <html>…</html> wrapper.
            var htmlStart  = s.IndexOf("<html", StringComparison.OrdinalIgnoreCase);
            var htmlTagEnd = htmlStart >= 0 ? IndexOfTagClose(s, htmlStart) : -1;
            var htmlClose  = s.LastIndexOf("</html>", StringComparison.OrdinalIgnoreCase);
            if (htmlTagEnd >= 0 && htmlClose > htmlTagEnd)
                s = s[(htmlTagEnd + 1)..htmlClose];
            else if (htmlTagEnd >= 0)
                s = s[(htmlTagEnd + 1)..];
        }

        return s.Trim();
    }

    // Scans forward from the start of a tag and returns the index of the closing '>'
    // of that tag's opening sequence, skipping any '>' characters inside quoted attribute values.
    private static int IndexOfTagClose(string s, int tagStart)
    {
        bool inQuote = false;
        char quoteChar = '\0';
        for (int i = tagStart; i < s.Length; i++)
        {
            char c = s[i];
            if (inQuote)
            {
                if (c == quoteChar) inQuote = false;
            }
            else if (c == '"' || c == '\'')
            {
                inQuote = true;
                quoteChar = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }
        return -1;
    }
}
