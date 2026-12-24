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
/// problem; <see cref="Exception.Message"/> is the explanation the user gets, and the inner exception
/// is MailKit's own, for the log.
/// </summary>
/// <remarks>
/// Derived from MailKit's exception so that everything that decides by type (is this offline, is it
/// worth a retry) treats it exactly as before.
/// </remarks>
public sealed class RevocationNotCheckedException(Exception innerException)
    : SslHandshakeException(CertificateRevocation.Explanation, innerException);

/// <summary>
/// Makes MailKit connections, and explains the one certificate failure whose usual cause is on the
/// user's own computer or network rather than at the server (#1503). IMAP, POP3 and SMTP all connect
/// through <see cref="ConnectAsync"/>, and every place that words a failure takes the text from here.
/// </summary>
public static class CertificateRevocation
{
    /// <summary>What the user is told. Spoken, so kept short.</summary>
    public const string Explanation =
        "QuickMail did not connect because it could not check whether the server's certificate has been revoked. " +
        "Antivirus mail scanning or a network that blocks the check may be the cause. " +
        "Try turning off mail scanning in your antivirus program, or try another network.";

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

    /// <summary>
    /// <paramref name="text"/> followed by the explanation when <paramref name="ex"/> is this failure,
    /// and unchanged otherwise. For messages that say only that the server could not be reached.
    /// </summary>
    public static string Explain(string text, Exception? ex) => Explain(text, IsCause(ex));

    /// <inheritdoc cref="Explain(string, Exception?)"/>
    public static string Explain(string text, bool isCause) =>
        !isCause ? text : $"{text}{(text.EndsWith('.') ? "" : ".")} {Explanation}";
}
