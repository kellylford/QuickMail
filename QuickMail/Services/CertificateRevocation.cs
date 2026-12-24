using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using MailKit.Security;

namespace QuickMail.Services;

/// <summary>
/// The server's certificate is good in every way that could be checked, but whether it has been
/// revoked could not be (#1503). The connection was refused, as it is for any other certificate
/// problem; <see cref="Exception.Message"/> is the short reason, for the many places that show whatever
/// an exception says, and the inner exception is MailKit's own, for the log.
/// </summary>
/// <remarks>
/// Derived from MailKit's exception so that everything that decides by type (is this offline, is it
/// worth a retry) treats it exactly as before.
/// </remarks>
public sealed class RevocationNotCheckedException(Exception innerException)
    : SslHandshakeException(CertificateRevocation.ShortSentence, innerException);

/// <summary>
/// Makes MailKit connections, and explains the one certificate failure whose usual cause is on the
/// user's own computer or network rather than at the server (#1503). IMAP, POP3 and SMTP all connect
/// through <see cref="ConnectAsync"/>, and every place that words a failure takes the text from here.
/// </summary>
public static class CertificateRevocation
{
    /// <summary>
    /// The full text, with what to try. For what the user asked to connect, test, send or reconnect, and
    /// once per outage in the "Offline" announcement: it is spoken, and too long to hear every time.
    /// </summary>
    public const string Explanation =
        "QuickMail did not connect because it could not check whether the server's certificate has been revoked. " +
        "Antivirus mail scanning or a network that blocks the check may be the cause. " +
        "Try turning off mail scanning in your antivirus program, or try another network.";

    /// <summary>The reason everywhere else, to go inside a sentence.</summary>
    public const string ShortReason = "could not check the server's certificate";

    /// <summary><see cref="ShortReason"/> as a sentence.</summary>
    public const string ShortSentence = $"QuickMail {ShortReason}.";

    private const X509ChainStatusFlags NotChecked =
        X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation;

    /// <summary>
    /// Connects <paramref name="client"/>, validating the certificate as MailKit does by default: any
    /// problem at all refuses it, unless the account accepts invalid certificates.
    /// </summary>
    /// <remarks>
    /// MailKit's exception carries the reasons only as text, which Windows localizes, so the chain's
    /// status is read here, in the validation callback, while the chain still exists.
    /// </remarks>
    /// <exception cref="RevocationNotCheckedException">Revocation could not be checked, and nothing else was wrong.</exception>
    internal static async Task ConnectAsync(
        MailKit.IMailService client, string host, int port, SecureSocketOptions security, bool acceptInvalidCertificate,
        CancellationToken ct)
    {
        var onlyRevocation = false;
#pragma warning disable CA5359 // accepts any certificate only when the user turned that on for this server
        client.ServerCertificateValidationCallback = acceptInvalidCertificate
            ? (_, _, _, _) => true
            : (_, _, chain, errors) =>
            {
                onlyRevocation = IsOnlyProblem(errors, chain);
                return errors == SslPolicyErrors.None;
            };
#pragma warning restore CA5359

        try
        {
            await client.ConnectAsync(host, port, security, ct);
        }
        catch (SslHandshakeException ex) when (onlyRevocation)
        {
            throw new RevocationNotCheckedException(ex);
        }
    }

    private static bool IsOnlyProblem(SslPolicyErrors errors, X509Chain? chain) =>
        chain != null && IsOnlyProblem(errors,
            chain.ChainStatus.Concat(chain.ChainElements.SelectMany(e => e.ChainElementStatus)).Select(s => s.Status));

    /// <summary>
    /// True when revocation that could not be checked is the certificate's only problem, across the
    /// whole chain. A certificate that is revoked, expired, untrusted or for another name is not.
    /// </summary>
    internal static bool IsOnlyProblem(SslPolicyErrors errors, IEnumerable<X509ChainStatusFlags> chainStatus)
    {
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors) return false;
        var all = chainStatus.Aggregate(X509ChainStatusFlags.NoError, (sum, status) => sum | status);
        return all != X509ChainStatusFlags.NoError && (all & ~NotChecked) == X509ChainStatusFlags.NoError;
    }

    /// <summary>Whether <paramref name="ex"/>, or anything it wraps, is this failure.</summary>
    public static bool IsCause(Exception? ex) =>
        ex != null && ConnectionFailure.Flatten(ex).Any(e => e is RevocationNotCheckedException);

    /// <summary>What to say about <paramref name="ex"/> where the full text belongs: its own message, or the explanation.</summary>
    public static string Message(Exception ex) => IsCause(ex) ? Explanation : ex.Message;

    /// <summary><paramref name="text"/>, followed by the full explanation when <paramref name="isCause"/>.</summary>
    public static string Explain(string text, bool isCause) => isCause ? Append(text, Explanation) : text;

    /// <summary>
    /// <paramref name="text"/>, followed by the short reason when <paramref name="isCause"/>. For messages
    /// that otherwise say only that something is not available offline.
    /// </summary>
    public static string AddReason(string text, bool isCause) => isCause ? Append(text, ShortSentence) : text;

    /// <inheritdoc cref="AddReason(string, bool)"/>
    public static string AddReason(string text, Exception? ex) => AddReason(text, IsCause(ex));

    private static string Append(string text, string sentence) => $"{text}{(text.EndsWith('.') ? "" : ".")} {sentence}";
}
