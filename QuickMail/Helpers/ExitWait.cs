using System;
using System.Threading.Tasks;

namespace QuickMail.Helpers;

/// <summary>
/// Waits, with a limit, for work an exit has to let finish, and says so only when the wait is long
/// enough to notice (#1349): a quick exit stays silent.
/// </summary>
internal static class ExitWait
{
    /// <summary>How long a wait goes before it is announced.</summary>
    public static readonly TimeSpan NoticeAfter = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Waits for <paramref name="work"/> for up to <paramref name="limit"/>. Calls
    /// <paramref name="notice"/> once, on the calling context, if the work is still running after
    /// <paramref name="noticeAfter"/>. True when the work finished in time. Never throws for the
    /// work's own failure; the caller's clean-up logs its own.
    /// </summary>
    public static async Task<bool> WaitAsync(Task work, TimeSpan noticeAfter, TimeSpan limit, Action notice)
    {
        if (limit <= TimeSpan.Zero) return work.IsCompleted;
        var deadline = DateTime.UtcNow + limit;
        if (noticeAfter < limit)
        {
            var first = await Task.WhenAny(work, Task.Delay(noticeAfter));
            if (first != work) notice();
        }
        var left = deadline - DateTime.UtcNow;
        if (!work.IsCompleted && left > TimeSpan.Zero)
            await Task.WhenAny(work, Task.Delay(left));
        return work.IsCompleted;
    }
}
