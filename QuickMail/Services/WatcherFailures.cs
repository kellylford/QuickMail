using System;

namespace QuickMail.Services;

/// <summary>
/// Which of a new-mail watcher's failures are reported as "unreachable", and with what cause. One per
/// watcher, used only from its loop.
/// <para>The first failure is always reported. For a live connection that is the dropped socket, which says
/// nothing about why the server cannot be reached, so it is passed on without a cause and cannot replace a
/// reason already known. A certificate that could not be checked (#1503) is refused only on a retry, so the
/// first attempt that fails that way is reported too.</para>
/// </summary>
internal sealed class WatcherFailures
{
    private bool _certificateReported;

    /// <summary>The watcher is connected; the next failure starts a new outage.</summary>
    public void Connected() => _certificateReported = false;

    /// <param name="attempt">How many times in a row the watcher has failed, this one included.</param>
    /// <param name="cause">What to report as the reason; null when <paramref name="ex"/> does not give one.</param>
    /// <returns>Whether to report the account unreachable.</returns>
    public bool ShouldReport(int attempt, Exception ex, out Exception? cause)
    {
        var isCertificate = CertificateRevocation.IsCause(ex);
        cause = isCertificate ? ex : null;
        var report = attempt == 1 || (isCertificate && !_certificateReported);
        _certificateReported |= isCertificate;
        return report;
    }
}
