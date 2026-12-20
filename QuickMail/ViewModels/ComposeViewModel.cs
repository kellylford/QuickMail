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
                ComposeKind.Reply        => "Reply",
                ComposeKind.ReplyAll     => "Reply All",
                ComposeKind.Forward      => "Forward",
                ComposeKind.EditDraft    => "Draft",
                ComposeKind.NewDraft     => "Draft",
                ComposeKind.EditTemplate => "Edit Template",
                _                        => "New Message",
            };
            var lead = string.IsNullOrWhiteSpace(Subject) ? kindLabel : Subject.Trim();
            var mode = CurrentMode switch
            {
                ComposeMode.Markdown => "Markdown",
                ComposeMode.Html     => "HTML",
                _                    => "Plain Text",
            };
            return $"{lead} - {mode} - QuickMail";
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

    /// <summary>True in HTML mode — some formatting (underline) is HTML-only.</summary>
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

    // Drafts come in two kinds (#1349). The user's draft is the one they keep: the draft this window
    // was opened from, or the copy written by their last explicit Save Draft. The auto-saved copy is
    // what auto-save wrote since then. Auto-save never replaces or removes the user's draft; it writes
    // and replaces only its own copy. An explicit save replaces both with one draft. No at "Save Draft?"
    // removes the auto-saved copy alone, so the user's draft is left exactly as it was.

    /// <summary>The user's draft on the server: opened from Drafts, or the last explicit save.</summary>
    private string? _draftMessageId;
    private string? _draftFolderName;
    /// <summary>The copy auto-save wrote on the server since the user's draft, or null.</summary>
    private string? _autoDraftMessageId;
    private Guid _autoDraftAccountId;
    private string? _autoDraftFolderName;
    /// <summary>The local Outbox row this compose owns (#637): the one it was opened from, or the one
    /// its last offline save went into. Every later save or send replaces that row.</summary>
    private string? _outboxId;
    /// <summary>
    /// True when the Outbox row is the user's: this window was opened from it, or an explicit Save
    /// Draft went into it. A row only auto-save wrote is removed by No at "Save Draft?" (#1349).
    /// </summary>
    private bool _outboxRowIsUsers;
    /// <summary>The edit the Outbox row holds, so an auto-saved copy can tell whether it is newer.</summary>
    private int _outboxRowVersion;
    /// <summary>The server copy the Outbox row replaces when it uploads, as it was written.</summary>
    private string? _outboxRowReplaces;
    /// <summary>The edit the newest server copy holds; -1 when it is the draft the window opened.</summary>
    private int _serverCopyVersion = -1;
    /// <summary>
    /// Older server copies an Outbox row this window was opened from still had to settle (#1349): see
    /// <see cref="ComposeModel.SupersededDraftIds"/>. An explicit save removes them; a send trashes them.
    /// </summary>
    private readonly List<string> _carriedDraftIds = [];
    /// <summary>What the window's close decided about the auto-saved copy; an auto-save landing late follows it.</summary>
    private AutoCopyFate _autoCopyFate = AutoCopyFate.Undecided;

    private enum AutoCopyFate { Undecided, Kept, Discarded }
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
        ResolveInitialMode(ComposeKind, _seededMode, _seededHtmlBody != null, _outboxId != null,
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
    partial void OnBodyChanged(string value)    => MarkEdited();

    public void Seed(ComposeModel model)
    {
        _inReplyToMessageId = model.InReplyToMessageId;
        _draftMessageId     = model.DraftMessageId;
        _draftFolderName    = model.DraftFolderName;
        _outboxId           = model.OutboxId;
        _outboxRowIsUsers   = model.OutboxId != null;
        _outboxRowReplaces  = NullIfEmpty(model.DraftMessageId);
        _carriedDraftIds.Clear();
        _carriedDraftIds.AddRange(model.SupersededDraftIds.Where(id => !string.IsNullOrEmpty(id)));
        _inlineImages.Clear();
        foreach (var image in model.InlineImages.Where(i => i.IsLoaded && !string.IsNullOrEmpty(i.ContentId)))
            _inlineImages[image.ContentId!] = image;
        _sourceMessage = model.SourceMessageId is { } sourceId && model.SourceAccountId is { } sourceAccount
            ? (sourceAccount, model.SourceFolderName ?? string.Empty, sourceId)
            : null;
        // Reopened from the Outbox: the row is ours until this window closes (#637).
        if (_outboxId != null) _outbox?.Hold(_outboxId);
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
        // The row holds the message as it was just loaded.
        _outboxRowVersion = _editVersion;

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
            SetStatusOutcome("Please select a sender account.");
            return;
        }

        if (CurrentMessageBytes() > 25_000_000)
        {
            LastSaveOutcome = DraftSaveOutcome.Failed;
            SetStatusOutcome("Total attachment size exceeds 25 MB. Please remove some attachments.");
            return;
        }

        IsBusy = true;
        SetProgress("Saving draft…");
        try
        {
            await SaveDraftCoreAsync(account, "manual");
            await ForgetLocalCopyAsync();
            LastSaveOutcome = DraftSaveOutcome.SavedToServer;
            SetStatusOutcome("Draft saved.");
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
                SetStatusOutcome("Draft saved on this computer. It will upload when you're online.");
            }
            else
            {
                LastSaveOutcome = DraftSaveOutcome.Failed;
                SetStatusOutcome(ex is DraftFolderMissingException
                    ? "No Drafts folder found on this account."
                    : $"Save draft failed: {ex.Message}");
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
        try
        {
            var version = _editVersion;
            var compose = BuildComposeModel(account.Id);
            _outboxId = await _outbox.EnqueueDraftAsync(compose, account.Id, _outboxId);
            // Ours while this window is open: a drain must not upload or send it from under the edit.
            _outbox.Hold(_outboxId);
            // An explicit save makes the row the user's; auto-save writing into it does not undo that.
            if (!auto) _outboxRowIsUsers = true;
            _outboxRowVersion  = version;
            _outboxRowReplaces = NullIfEmpty(compose.DraftMessageId);
            // No at "Save Draft?" came while this row was being written (#1349).
            if (auto && !_outboxRowIsUsers && _autoCopyFate == AutoCopyFate.Discarded)
            {
                await ForgetLocalCopyAsync();
                return true;
            }
            if (_editVersion == version) _isDirty = false;
            // An abandoned server save that finished during the enqueue has been adopted as the
            // draft on the server (#781). This row replaces the id it was built with, not that one,
            // so it would upload a second copy beside it; staying unsaved has the next save replace
            // the late copy and drop the row.
            if (!string.Equals(compose.DraftMessageId, ServerCopyId, StringComparison.Ordinal))
                _isDirty = true;
            LogService.Log(auto ? "AutoSave: kept the draft on this computer" : "SaveDraft: kept the draft on this computer");
            return true;
        }
        catch (Exception ex)
        {
            LogService.Log("SaveDraft: keeping the draft locally failed", ex);
            return false;
        }
    }

    /// <summary>
    /// The server draft a save replaces (#1349). Auto-save replaces only its own earlier copy. An
    /// explicit save replaces that copy if there is one (and then removes the user's older draft
    /// itself), else the user's draft.
    /// </summary>
    private string? ReplaceTargetFor(bool auto) =>
        auto ? NullIfEmpty(_autoDraftMessageId) : ServerCopyId;

    /// <summary>
    /// The newest copy of this message on the server: the auto-saved copy if there is one, else the
    /// user's draft. What an explicit save, a local Outbox row, or a queued send replaces.
    /// </summary>
    private string? ServerCopyId => NullIfEmpty(_autoDraftMessageId) ?? _draftMessageId;

    /// <summary>
    /// The server copies older than <see cref="ServerCopyId"/> that replacing it would leave behind
    /// (#1349): the user's draft when an auto-saved copy was written beside it, and any an Outbox row
    /// carried in. An explicit save removes them; a send trashes them; an Outbox row carries them.
    /// </summary>
    private List<string> OlderCopies()
    {
        var newest = ServerCopyId;
        var ids = new List<string>(_carriedDraftIds);
        if (NullIfEmpty(_autoDraftMessageId) != null && NullIfEmpty(_draftMessageId) is { } users)
            ids.Add(users);
        return ids.Where(id => !string.Equals(id, newest, StringComparison.Ordinal))
                  .Distinct(StringComparer.Ordinal)
                  .ToList();
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>The server now holds this message, so the local Outbox row is redundant. Best effort.</summary>
    private async Task ForgetLocalCopyAsync()
    {
        if (_outboxId == null || _outbox == null) return;
        var id = _outboxId;
        _outboxId = null;
        _outboxRowIsUsers = false;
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
        try
        {
            _outboxId = await _outbox.EnqueueSendAsync(compose, account.Id, _outboxId);
        }
        catch (Exception ex)
        {
            LogService.Log("Send: queueing the message in the Outbox failed", ex);
            return false;
        }
        _isSent = true;
        _isDirty = false;
        RememberRecipients(compose);
        SetStatusOutcome(queuedMessage ?? "Message queued. It will be sent when you're online.");
        _sounds?.Play(SoundEvent.MessageQueued);
        CloseRequested?.Invoke();
        return true;
    }

    /// <summary>What the user is told when a message from a disconnected shared mailbox is queued (#614).</summary>
    internal static string SharedMailboxQueuedMessage(AccountModel account)
        => $"Message queued. It will be sent when {account.AccountLabel} is connected again.";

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

    /// <summary>What one upload produced: the server's id for the draft, and the edit it captured.</summary>
    /// <summary>
    /// What one upload produced: the server's id for the draft, the edit it captured, whether
    /// auto-save wrote it, and the account and folder it went to.
    /// </summary>
    private readonly record struct DraftUpload(string MessageId, int EditVersion, bool IsAuto, Guid AccountId, string Folder);

    /// <summary>
    /// Records a finished upload as the user's draft or as the auto-saved copy (#1349). An auto-save
    /// that lands after the user said No to keeping the message is removed instead.
    /// </summary>
    private void AdoptUpload(DraftUpload upload)
    {
        if (upload.IsAuto)
        {
            if (_autoCopyFate == AutoCopyFate.Discarded)
            {
                LogService.Log("AutoSave: a copy landed after the message was discarded; removing it");
                TrackCloseWork(DeleteAutoCopyAsync(upload.AccountId, upload.Folder, upload.MessageId));
                return;
            }
            // Landed after a clean close: it can still be older than what the window left behind,
            // a newer server copy or a row on this computer, and is then only a duplicate.
            if (_autoCopyFate == AutoCopyFate.Kept
                && (upload.EditVersion < _serverCopyVersion || (_outboxId != null && upload.EditVersion < _outboxRowVersion)))
            {
                LogService.Log("AutoSave: an older copy landed after the window closed; removing it");
                TrackCloseWork(RemoveDraftCopyAsync(upload.AccountId, upload.Folder, upload.MessageId,
                    "an older auto-saved copy that landed after the window closed"));
                return;
            }
            _autoDraftMessageId  = upload.MessageId;
            _autoDraftAccountId  = upload.AccountId;
            _autoDraftFolderName = upload.Folder;
            _serverCopyVersion   = upload.EditVersion;
            if (_autoCopyFate == AutoCopyFate.Kept)
                KeepAutoSavedCopy();
        }
        else
        {
            _draftMessageId     = upload.MessageId;
            _autoDraftMessageId = null;
            _serverCopyVersion  = upload.EditVersion;
            // The upload removed them (UploadDraftAsync).
            _carriedDraftIds.Clear();
        }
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
                AbandonedDraftSave = WatchAbandonedSaveAsync(upload, account.Id, serial, tag, sw, timeoutCts, linked);
                TrackCloseWork(AbandonedDraftSave);
                if (externalCt.IsCancellationRequested)
                {
                    LogService.Log($"{tag}: abandoned after {sw.ElapsedMilliseconds} ms because the window is closing");
                    throw new OperationCanceledException(externalCt);
                }
                LogService.Log($"{tag}: no answer {sw.ElapsedMilliseconds} ms after it started, though its "
                    + $"{DraftSaveTimeout.TotalSeconds:0}-second timeout had fired; abandoned so later saves can run");
                throw new TimeoutException(
                    $"Saving the draft did not finish within {(DraftSaveTimeout + DraftSaveAbandonGrace).TotalSeconds:0} seconds.");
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
            AdoptUpload(result);
            // Anything typed while the save ran is not in it: stay dirty so the next tick saves it.
            if (_editVersion == result.EditVersion) _isDirty = false;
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
    /// Finds the Drafts folder if it is not known yet and appends the draft. Changes no state but
    /// the folder name, so a save abandoned mid-flight cannot overwrite what a newer save recorded.
    /// Auto-save replaces only its own earlier copy (#1349). An explicit save replaces that copy, or
    /// the user's draft when there is none; with both on the server it then removes the user's
    /// older draft too, so one draft is left.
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
        var compose = BuildComposeModel(account.Id);
        var replace = ReplaceTargetFor(auto);
        var superseded = auto ? new List<string>() : OlderCopies();
        var messageId = await _imap.AppendDraftAsync(account.Id, compose, replace, ct);
        // After the append, as AppendDraftAsync itself does: a failure here leaves a duplicate, never no draft.
        foreach (var older in superseded.Where(id => id != messageId))
            await RemoveDraftCopyAsync(account.Id, folder, older, "an older draft an explicit save replaced");
        return new DraftUpload(messageId, version, auto, account.Id, folder);
    }

    /// <summary>
    /// Removes one draft copy from the server for good, as replacing a draft does, and from the
    /// local cache. Best effort, never throws, and bounded so a dead connection cannot hold a close.
    /// </summary>
    private async Task RemoveDraftCopyAsync(Guid accountId, string folder, string messageId, string what)
    {
        try
        {
            using var cts = new CancellationTokenSource(DraftRemoveTimeout);
            await _imap.PermanentlyDeleteBatchAsync(accountId, folder, [messageId], cts.Token);
            LogService.Log($"Compose: removed {what}");
        }
        catch (Exception ex)
        {
            LogService.Log($"Compose: removing {what} failed", ex);
            return;
        }
        try
        {
            if (ForgetCachedDraftAction is { } forget) await forget(accountId, folder, messageId);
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

    private Task DeleteAutoCopyAsync(Guid accountId, string folder, string messageId) =>
        string.IsNullOrEmpty(messageId)
            ? Task.CompletedTask
            : RemoveDraftCopyAsync(accountId, folder, messageId, "the auto-saved copy of a discarded message");

    /// <summary>
    /// Completes when the clean-up a close started has finished (#1349): removing a discarded
    /// auto-saved copy or the older draft a kept one replaced, and an auto-save still running at the
    /// close, including one that was abandoned and lands later. Each read waits for everything
    /// started so far and for whatever that work starts in turn. Never faults; each step logs its
    /// own failure. File, Exit waits on it, with a limit, before the app shuts down.
    /// </summary>
    public Task PendingCloseWork => WaitForCloseWorkAsync();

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
    /// do. That is the auto-saved copy on the server, and an Outbox row on this computer that only
    /// auto-save wrote. The user's own draft (the one this window was opened from, or their last
    /// explicit Save Draft) is never touched, so a draft opened from Drafts is left as it was before
    /// the window opened. An auto-save still on its way is removed when it lands. Returns at once;
    /// <see cref="PendingCloseWork"/> completes when the removal has finished.
    /// </summary>
    public void DiscardAutoSavedCopy()
    {
        _autoCopyFate = AutoCopyFate.Discarded;
        _autoSaveCts.Cancel();
        if (NullIfEmpty(_autoDraftMessageId) is { } id && _autoDraftFolderName is { } folder)
            TrackCloseWork(DeleteAutoCopyAsync(_autoDraftAccountId, folder, id));
        _autoDraftMessageId = null;
        if (_outboxId != null && !_outboxRowIsUsers)
            TrackCloseWork(ForgetLocalCopyAsync());
    }

    /// <summary>
    /// The window closed with nothing unsaved, so no question was asked (#1349). What auto-save wrote
    /// is the message as the user left it, so it becomes their draft: the older draft it was written
    /// beside is removed, as an explicit save would have replaced it. Without this, closing a draft
    /// right after an auto-save left two copies in Drafts.
    /// </summary>
    public void KeepAutoSavedCopy()
    {
        _autoCopyFate = AutoCopyFate.Kept;
        if (NullIfEmpty(_autoDraftMessageId) is not { } autoId || _autoDraftFolderName is not { } folder) return;

        // A row on this computer holding a later edit is the message as the user left it. It
        // replaces the copy it was written over when it uploads, and carries the older ones; a copy
        // it does not know about would be left beside it, so that one goes.
        if (_outboxId != null && _outboxRowVersion > _serverCopyVersion)
        {
            if (!string.Equals(_outboxRowReplaces, autoId, StringComparison.Ordinal))
                TrackCloseWork(RemoveDraftCopyAsync(_autoDraftAccountId, folder, autoId,
                    "an auto-saved copy older than the draft kept on this computer"));
            _autoDraftMessageId = null;
            return;
        }

        var older = OlderCopies();
        _draftMessageId = autoId;
        _autoDraftMessageId = null;
        _carriedDraftIds.Clear();
        foreach (var id in older)
            TrackCloseWork(RemoveDraftCopyAsync(_autoDraftAccountId, folder, id,
                "an older draft an auto-saved copy replaced"));
        // The server copy is at least as new as any row on this computer, which would otherwise
        // upload as a second draft beside it.
        if (_outboxId != null)
            TrackCloseWork(ForgetLocalCopyAsync());
    }

    /// <summary>
    /// Waits out a save that was abandoned (#781) and decides what its late result means:
    /// <list type="bullet">
    /// <item>The message has been sent since: the late copy is a draft of a sent message, so it is
    /// moved to Trash, best effort.</item>
    /// <item>A newer save has started: that save's state wins, and the late copy is only logged. It
    /// may be left on the server as a duplicate.</item>
    /// <item>Otherwise the late copy is the draft on the server, and becomes the one the next save
    /// replaces. If the draft was kept on this computer meanwhile, that Outbox row would upload a
    /// second copy later (it replaces the older id), so it is dropped when the server copy is
    /// current, and the compose is marked unsaved when it is not, so the next save replaces the late
    /// copy and drops the row.</item>
    /// </list>
    /// </summary>
    private async Task WatchAbandonedSaveAsync(Task<DraftUpload> upload, Guid accountId, int serial, string tag,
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

            var finished = $"{tag}: finished {sw.ElapsedMilliseconds} ms after it started, after it was abandoned";
            if (_isSent)
            {
                LogService.Log($"{finished}; the message has been sent since, so draft {late.MessageId} is being removed");
                await RemoveLateDraftAsync(accountId, late.MessageId, tag);
            }
            else if (late.IsAuto && _autoCopyFate == AutoCopyFate.Discarded)
            {
                // The user said No to keeping the message while this auto-save hung (#1349).
                LogService.Log($"{finished}; the message has been discarded since");
                AdoptUpload(late);
            }
            else if (late.IsAuto && _autoCopyFate == AutoCopyFate.Kept)
            {
                // The window closed with nothing unsaved while this auto-save hung (#1349): it
                // becomes the draft if it is the newest copy, and is removed if it is not.
                LogService.Log($"{finished}; the window has closed since");
                AdoptUpload(late);
            }
            else if (serial != _draftSaveSerial)
            {
                LogService.Log($"{finished}; a newer save had started, so draft {late.MessageId} may be left on the server as a duplicate");
            }
            else
            {
                AdoptUpload(late);
                if (_outboxId == null)
                {
                    LogService.Log($"{finished}; no newer save had started, so the next save replaces this copy");
                }
                else if (late.IsAuto && _outboxRowIsUsers)
                {
                    // The row is the user's own draft (#1349): an auto-saved copy does not replace it.
                    LogService.Log($"{finished}; the user's own copy on this computer is kept beside it");
                }
                else if (late.EditVersion == _editVersion)
                {
                    LogService.Log($"{finished}; it is current, so the copy kept on this computer is no longer needed");
                    await ForgetLocalCopyAsync();
                }
                else
                {
                    _isDirty = true;
                    LogService.Log($"{finished}; edits made since are only on this computer, so the next save replaces this copy");
                }
            }
        }
        finally
        {
            linked.Dispose();
            timeoutCts.Dispose();
        }
    }

    /// <summary>Moves a draft that landed after the message was sent to Trash. Best effort.</summary>
    private async Task RemoveLateDraftAsync(Guid accountId, string messageId, string tag)
    {
        if (string.IsNullOrEmpty(messageId) || _draftFolderName == null)
        {
            LogService.Log($"{tag}: the late draft has no id the server reported, so it cannot be removed");
            return;
        }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await _imap.MoveToTrashAsync(accountId, _draftFolderName, messageId, cts.Token);
        }
        catch (Exception ex)
        {
            LogService.Log($"{tag}: removing the late draft of a sent message failed", ex);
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
        if (!_autoSaveCts.IsCancellationRequested || _autoCopyFate != AutoCopyFate.Undecided) return;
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
        if (_outboxId != null) _outbox?.Release(_outboxId);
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
            AutoSaveText = "Auto-save failed";
            if (!_autoSaveFailureAnnounced)
            {
                _autoSaveFailureAnnounced = true;
                AutoSaveFailed?.Invoke("Auto-save failed. Your draft is not saved to the server.");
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
            await SaveDraftCoreAsync(account, "auto", autoSaveCts.Token);
            // A row only auto-save wrote is superseded by this copy. The user's own row is not (#1349):
            // No at "Save Draft?" must still find it as it was.
            if (!_outboxRowIsUsers) await ForgetLocalCopyAsync();
            AutoSaveText = $"Auto-saved {DateTime.Now:t}";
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
            if (_autoCopyFate == AutoCopyFate.Undecided && !autoSaveCts.IsCancellationRequested
                && ShouldKeepLocally(ex) && await TryKeepDraftLocallyAsync(account, auto: true))
            {
                AutoSaveText = $"Kept on this computer {DateTime.Now:t}";
                if (!_localAutoSaveNoticed)
                {
                    _localAutoSaveNoticed = true;
                    AutoSaveNotice?.Invoke("Auto-save is keeping your draft on this computer until you're online.");
                }
                return;
            }
            AutoSaveText = "Auto-save failed";
            if (!_autoSaveFailureAnnounced)
            {
                _autoSaveFailureAnnounced = true;
                AutoSaveFailed?.Invoke("Auto-save failed. Your draft is not saved to the server.");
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
            SetStatusOutcome("Still saving the draft. Try sending again in a moment.");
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
            SetStatusOutcome("Please enter at least one recipient.");
            return;
        }

        var account = SenderAccount;
        if (account == null)
        {
            SetStatusOutcome("Please select a sender account.");
            return;
        }

        if (CurrentMessageBytes() > 25_000_000)
        {
            SetStatusOutcome("Total attachment size exceeds 25 MB. Please remove some attachments.");
            return;
        }

        // The From header is built from this address, so an account whose "email address" is not one
        // — a login name typed into the field before it was validated at save time — produces
        // MAIL FROM:<name>, which the server rejects with a message about the recipient or the
        // sender that explains nothing. Say what is actually wrong, and where to fix it. (#396)
        if (!EmailAddressValidator.IsValid(account.Username))
        {
            SetStatusOutcome($"\"{account.Username}\" is not a valid email address, so this message has no " +
                       "valid sender. Fix the email address for this account in Manage Accounts.");
            return;
        }

        var password = _credentials.GetPassword(account.Id);
        if (string.IsNullOrEmpty(password) && account.AuthType == Models.AuthType.Password)
        {
            SetStatusOutcome("No password stored for this account.");
            return;
        }

        // Deliberately busy before the modal prompt so auto-save cannot start in its nested loop.
        IsBusy = true;
        try
        {
            if ((ConfirmBeforeSendProvider?.Invoke() ?? ConfirmBeforeSend) && SendConfirmationRequested?.Invoke(
                    "Send this message now? If the account is offline, it will be queued to send when connected.",
                    "Confirm Send") != true)
                return;

            SetProgress("Sending…");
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
                && await QueueSendAsync(compose, account))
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
                SetStatusOutcome("Send timed out after 30 seconds. Try again.");
                _sounds?.Play(SoundEvent.SendFailed);
                return;
            }
            catch (Exception ex) when (ConnectionFailure.IsConnectionFailure(ex, CancellationToken.None))
            {
                // The server never answered. A rejection (bad address, refused login) is not
                // caught here and still fails in the window, where the user can fix it.
                if (await QueueSendAsync(compose, account))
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
            RememberRecipients(compose);
            SetStatusOutcome("Message sent.");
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

            // Delete the draft from the server (if one was saved): the user's draft and any copy
            // auto-save wrote beside it (#1349).
            foreach (var draftId in new[] { _draftMessageId, _autoDraftMessageId }.Concat(_carriedDraftIds).Distinct(StringComparer.Ordinal))
            {
                if (string.IsNullOrEmpty(draftId) || _draftFolderName == null) continue;
                try
                {
                    using var delCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await _imap.MoveToTrashAsync(account.Id, _draftFolderName, draftId, delCts.Token);
                }
                catch (Exception ex)
                {
                    LogService.Log("SendAsync: failed to delete draft after send", ex);
                }
            }

            CloseRequested?.Invoke();
        }
        catch (Exception ex)
        {
            SetStatusOutcome($"Send failed: {ex.Message}");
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
    public string ModeDisplay => "Mode: " + CurrentMode switch
    {
        ComposeMode.Markdown => "Markdown",
        ComposeMode.Html     => "HTML",
        _                    => "Plain Text",
    };

    /// <summary>
    /// Set by the View. Returns the rich editor's current content serialized as
    /// HTML, Markdown, and plain text. Null until the View wires it.
    /// </summary>
    public Func<RichBodySnapshot>? RichBodyProvider { get; set; }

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
                ? "Formatting will be lost when switching to Plain Text. Continue?"
                : $"Formatting will be lost when switching to Plain Text, and {pictures} " +
                  $"{(pictures == 1 ? "picture" : "pictures")} will be removed from the message. Continue?";
            var confirmed = ConfirmationRequested?.Invoke(message, "Switch to Plain Text") ?? true;
            if (!confirmed) return false;
        }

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
                LoadHtmlIntoEditorRequested?.Invoke(IsUntouchedNewMessageBody
                    ? _markdown.PlainTextToHtml(Body)
                    : _markdown.ToHtml(Body));
                break;

            case (ComposeMode.Markdown, ComposeMode.PlainText):
                if (!IsUntouchedNewMessageBody)
                    Body = _markdown.ToPlainText(Body);
                break;

            case (ComposeMode.Html, ComposeMode.Markdown):
                var mdSnap = RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty;
                if (mdSnap.IsEmpty && RichBodyProvider != null)
                    LogService.Debug("SetMode Html→Markdown: provider returned empty snapshot");
                Body = mdSnap.Markdown;
                break;

            case (ComposeMode.Html, ComposeMode.PlainText):
                var ptSnap = RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty;
                if (ptSnap.IsEmpty && RichBodyProvider != null)
                    LogService.Debug("SetMode Html→PlainText: provider returned empty snapshot");
                Body = ptSnap.PlainText;
                break;
        }

        CurrentMode = newMode;
        return true;
    }

    /// <summary>
    /// True while a new message's body is still the text it opened with: empty lines, "-- " and the
    /// signature (#1173). That text was written as plain text, so leaving Markdown keeps it as it is.
    /// Through Markdown its leading empty lines would be dropped and the caret would land on the
    /// "--" line, so typing would run into the signature again.
    /// </summary>
    private bool IsUntouchedNewMessageBody =>
        ComposeKind == ComposeKind.NewMessage && _draftMessageId == null && _autoDraftMessageId == null && _outboxId == null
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
    // always lost, and so is underline, which has no Markdown form; either always asks.
    private bool HtmlHasFormattingWorthConfirming(RichBodySnapshot snap)
    {
        if (snap.IsEmpty) return false;
        if (PicturesReferencedBy(snap.Html).Count > 0) return true;
        if (snap.Html.Contains("<u>", StringComparison.OrdinalIgnoreCase)) return true;
        // Empty lines don't count, nor quote lines with nothing in them (">", "> >"). Plain text
        // keeps each line and each empty line as it is (#1130); Markdown must put a blank line
        // between paragraphs, written ">" inside a quote, and cannot hold an empty one, so
        // the two differ there even when no formatting would be lost.
        static string Norm(string s) => string.Join("\n",
            s.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd())
             .Where(l => l.Any(c => c != '>' && !char.IsWhiteSpace(c))));
        return Norm(snap.Markdown) != Norm(snap.PlainText);
    }

    /// <summary>Renders the current Markdown body as a full HTML document for the preview pane.</summary>
    public string RenderPreviewHtml() => _markdown.WrapDocument(_markdown.ToHtml(Body), Subject);

    /// <summary>Returns the rendered HTML body fragment for the preview window, without any wrapper or styles.</summary>
    public string GetBodyHtml() => CurrentMode switch
    {
        ComposeMode.Markdown => _markdown.ToHtml(Body),
        // As it is sent: each line one line high (#1130).
        ComposeMode.Html     => Helpers.RichTextDocumentConverter.ToMailHtml((RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty).Html),
        _                    => string.Empty,
    };

    /// <summary>Called by the View when the rich editor content changes (RichTextBox has no Body binding).</summary>
    public void MarkBodyDirty() => MarkEdited();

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

        // The editor inserts at the caret, as one undo step, on lines of its own (#888, #889).
        // Unwired (tests), plain text falls back to appending.
        if (InsertTextIntoEditorRequested != null)
            InsertTextIntoEditorRequested(body);
        else if (CurrentMode != ComposeMode.Html)
            Body += body;
        SetStatusOutcome($"Template '{template.Title}' inserted.");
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
            SetStatusOutcome("Nothing to save — body is empty.");
            return;
        }

        var template = new MessageTemplate
        {
            Title = Subject.Trim().Length > 0 ? Subject.Trim() : "Untitled",
            Subject = Subject,
            Body = templateBody
        };

        await _templateService.AddAsync(template);
        SetStatusOutcome($"Template saved as '{template.Title}'.");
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
                ? $"{totalBytes / 1_048_576.0:F1} MB"
                : $"{totalBytes / 1_024.0:F0} KB";
            return $"{count} file{(count == 1 ? "" : "s")}, {totalDisplay} of 25 MB limit";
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
                $"'{safeFileName}' is an executable file type. Opening it could be dangerous. Continue?",
                "Security Warning") ?? false;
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
                htmlBody = _markdown.WrapDocument(
                    Helpers.InlineImages.RestoreUndescribed(_markdown.ToHtml(Body)), Subject);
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

        return new ComposeModel
        {
            // Kind and the Outbox row travel with the model so a queued reply reopens as a reply.
            Kind                = ComposeKind,
            OutboxId            = _outboxId,
            AccountId           = accountId,
            To                  = To,
            Cc                  = Cc,
            Bcc                 = Bcc,
            Subject             = Subject,
            Body                = body,
            Mode                = CurrentMode,
            HtmlBody            = htmlBody,
            InReplyToMessageId  = _inReplyToMessageId,
            // The newest server copy (#1349): what an Outbox row or a queued send replaces or trashes.
            DraftMessageId      = ServerCopyId,
            SupersededDraftIds  = OlderCopies(),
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
        ComposeMode.Html => PicturesReferencedBy((RichBodyProvider?.Invoke() ?? RichBodySnapshot.Empty).Html),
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
        SetStatusOutcome("This message is now over 10 MB. Some mail servers refuse messages that large.");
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
