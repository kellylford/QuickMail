using System;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.Models;

/// <summary>What a queued Outbox row is waiting to do.</summary>
public enum OutboxKind
{
    /// <summary>Upload to the account's Drafts folder.</summary>
    Draft = 0,
    /// <summary>Send, then file in Sent and trash any server draft it replaces.</summary>
    Send = 1,
}

/// <summary>Where a queued Outbox row is in its life.</summary>
public enum OutboxState
{
    /// <summary>Waiting for a connection (or for its backoff to elapse).</summary>
    Pending = 0,
    /// <summary>A drain is working on it right now.</summary>
    Sending = 1,
    /// <summary>The server answered and refused; only a manual retry or a reopen-and-send moves it.</summary>
    Failed = 2,
}

/// <summary>
/// One row of the local Outbox: a message or draft written on this computer while the server could
/// not be reached (issue #637). The compose model itself lives in the store as JSON plus attachment
/// blobs; this is the listing shape, denormalised so the Outbox folder can be drawn without parsing.
/// </summary>
public sealed class OutboxItem
{
    public const string IdPrefix = "outbox-";

    public static string NewId() => IdPrefix + Guid.NewGuid().ToString("N");

    public string Id { get; set; } = string.Empty;
    public Guid AccountId { get; set; }
    public OutboxKind Kind { get; set; }
    public OutboxState State { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    /// <summary>Earliest time the next automatic attempt may run; null means eligible now.</summary>
    public DateTimeOffset? NextAttemptUtc { get; set; }
    /// <summary>Server draft this row replaces on upload, or trashes after a send. Null when none.</summary>
    public string? ReplaceDraftId { get; set; }
    public string? DraftFolderName { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public string Cc { get; set; } = string.Empty;
    public string Bcc { get; set; } = string.Empty;
    public bool HasAttachments { get; set; }

    /// <summary>
    /// The <see cref="LastError"/> a row is left with while it waits for its account to be signed in
    /// (#614), so the Outbox can say why it is waiting rather than a plain "Waiting to send".
    /// </summary>
    public const string AwaitingSignInReason = "Waiting for its account to be signed in";

    /// <summary>
    /// What the Outbox folder shows for this row's state, in the UI language. <see cref="AwaitingSignInReason"/>
    /// is stored English, a marker compared here, and worded only when shown.
    /// </summary>
    public string StateDisplay => (Kind, State) switch
    {
        (_, OutboxState.Pending) when LastError == AwaitingSignInReason => Strings.Outbox_AwaitingSignIn,
        (_, OutboxState.Failed) when LastError == AwaitingSignInReason  => StringsHelper.Format(Strings.Outbox_FailedReason, Strings.Outbox_AwaitingSignIn),
        (_, OutboxState.Failed)             => string.IsNullOrWhiteSpace(LastError) ? Strings.Outbox_Failed : StringsHelper.Format(Strings.Outbox_FailedReason, LastError),
        // Not the usual "waiting": waiting alone won't send it (#1503).
        (OutboxKind.Send, OutboxState.Pending) when LastError == CertificateRevocation.StoredReason  => Strings.Outbox_WaitingToSendCertificate,
        (OutboxKind.Draft, OutboxState.Pending) when LastError == CertificateRevocation.StoredReason => Strings.Outbox_WaitingToUploadDraftCertificate,
        (OutboxKind.Send, OutboxState.Sending)  => Strings.Outbox_Sending,
        (OutboxKind.Draft, OutboxState.Sending) => Strings.Outbox_UploadingDraft,
        (OutboxKind.Send, _)                => Strings.Outbox_WaitingToSend,
        (OutboxKind.Draft, _)               => Strings.Outbox_WaitingToUploadDraft,
        _                                   => Strings.Outbox_Waiting,
    };

    public override string ToString() => StringsHelper.Format(Strings.MainVmParts_OutboxRowSubject, StateDisplay, Subject);
}
