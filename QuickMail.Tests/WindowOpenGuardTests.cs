using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A compose window that threw while it was built or shown did nothing and said nothing: the open runs
/// inside <c>Dispatcher.InvokeAsync</c> (#181), which keeps the exception in a task nobody observes, so
/// the only trace was a finalizer's "UnobservedTask" log line much later (#1123).
/// <see cref="WindowOpenGuard"/> is what <c>MainWindow.OpenComposeWindow</c> and the other deferred opens
/// now go through; these tests make the build and the show throw and check the three things the user
/// depends on: the failure is reported, it is logged, and no window is left in
/// <c>Application.Current.Windows</c> to block shutdown (#252).
///
/// <para>Each test runs on the test Application's own thread, the only one that can read
/// <c>Application.Windows</c>, so the leftover check is a real one. No window is shown. The class is in
/// <c>WpfTests</c> all the same, since it builds windows on the shared Application's thread.</para>
/// </summary>
[Collection("WpfTests")]
public class WindowOpenGuardTests
{
    /// <summary>A window whose own constructor fails after Window's has listed it with the Application.</summary>
    private sealed class ThrowingWindow : Window
    {
        public ThrowingWindow(string message) => throw new InvalidOperationException(message);
    }

    private sealed class Recorder
    {
        public readonly List<Exception> Reported = [];
        public readonly List<(string Context, Exception Error)> Logged = [];
        public void Report(Exception ex) => Reported.Add(ex);
        public void Log(string context, Exception ex) => Logged.Add((context, ex));
    }

    private static void OnApplicationThread(Action test)
    {
        WpfTestHost.EnsureApplication();
        Application.Current.Dispatcher.Invoke(test);
    }

    private static Window[] ApplicationWindows() => Application.Current.Windows.OfType<Window>().ToArray();

    [StaFact]
    public void AConstructorThatThrows_IsReportedLoggedAndLeavesNoWindow()
    {
        OnApplicationThread(() =>
        {
            var marker = $"compose build failed {Guid.NewGuid():N}";
            var before = ApplicationWindows();
            var rec = new Recorder();

            var result = WindowOpenGuard.Open<Window>("message window",
                build: () => new ThrowingWindow(marker),
                show: w => w.Show(),
                reportFailure: rec.Report,
                log: rec.Log);

            Assert.Null(result);
            var reported = Assert.Single(rec.Reported);
            Assert.Equal(marker, reported.Message);
            var logged = Assert.Single(rec.Logged);
            Assert.Contains("message window", logged.Context, StringComparison.Ordinal);
            Assert.Same(reported, logged.Error);

            // The window that threw was never handed back, but Window's constructor had already listed it.
            Assert.DoesNotContain(ApplicationWindows(), w => w is ThrowingWindow);
            Assert.Equal(before.Length, ApplicationWindows().Length);
        });
    }

    [StaFact]
    public void AShowThatThrows_IsReportedLoggedAndClosesTheWindow()
    {
        OnApplicationThread(() =>
        {
            var marker = $"compose show failed {Guid.NewGuid():N}";
            var rec = new Recorder();
            Window? built = null;
            var closed = false;

            var result = WindowOpenGuard.Open("message window",
                build: () =>
                {
                    built = new Window();
                    built.Closed += (_, _) => closed = true;
                    return built;
                },
                show: _ => throw new InvalidOperationException(marker),
                reportFailure: rec.Report,
                log: rec.Log);

            Assert.Null(result);
            Assert.Equal(marker, Assert.Single(rec.Reported).Message);
            Assert.Equal(marker, Assert.Single(rec.Logged).Error.Message);
            Assert.NotNull(built);
            // Closed fired, so anything the caller wired to it (removal from its open-window list) ran.
            Assert.True(closed, "The half-built window was not closed.");
            Assert.DoesNotContain(built, ApplicationWindows());
        });
    }

    [StaFact]
    public void AFailedOpen_LeavesWindowsThatWereAlreadyOpenAlone()
    {
        OnApplicationThread(() =>
        {
            var bystander = new Window();
            try
            {
                var rec = new Recorder();
                WindowOpenGuard.Open<Window>("message window",
                    build: () => new ThrowingWindow("boom"),
                    show: w => w.Show(),
                    reportFailure: rec.Report,
                    log: rec.Log);

                Assert.Single(rec.Reported);
                Assert.Contains(bystander, ApplicationWindows());
            }
            finally { bystander.Close(); }
        });
    }

    [StaFact]
    public void ARunThatThrows_IsReportedAndLogged()
    {
        OnApplicationThread(() =>
        {
            var rec = new Recorder();
            Window? built = null;

            var opened = WindowOpenGuard.Run("sound tutorial", () =>
            {
                built = new Window();
                throw new InvalidOperationException("tutorial failed");
            }, rec.Report, rec.Log);

            Assert.False(opened);
            Assert.Single(rec.Reported);
            Assert.Contains("sound tutorial", Assert.Single(rec.Logged).Context, StringComparison.Ordinal);
            Assert.DoesNotContain(built, ApplicationWindows());
        });
    }

    [StaFact]
    public void ASuccessfulOpen_ReturnsTheWindowAndReportsNothing()
    {
        OnApplicationThread(() =>
        {
            var rec = new Recorder();
            var shown = 0;

            var result = WindowOpenGuard.Open("message window",
                build: () => new Window(),
                show: _ => shown++,
                reportFailure: rec.Report,
                log: rec.Log);
            try
            {
                Assert.NotNull(result);
                Assert.Equal(1, shown);
                Assert.Empty(rec.Reported);
                Assert.Empty(rec.Logged);
                Assert.Contains(result, ApplicationWindows());
            }
            finally { result?.Close(); }
        });
    }
}

/// <summary>
/// <see cref="WindowOpenGuardTests"/> only helps if the compose opens use the guard (#1123). Neither can be
/// run without a real MainWindow, so this reads the source: each open goes through the guard and reports
/// through the message box, and the new-message, reply and forward open keeps its #181 deferral. Plain
/// text and regex, no WPF, so it is kept out of the <c>WpfTests</c> collection.
/// </summary>
public class ComposeOpenCallSiteTests
{
    [Theory]
    [InlineData("OpenComposeWindow", true)]
    [InlineData("OpenAddressBook", false)]
    public void TheComposeOpens_GoThroughTheGuard(string method, bool deferred)
    {
        var body = MethodBody("Views/MainWindow.xaml.cs", method);

        Assert.Contains("WindowOpenGuard.Open(", body, StringComparison.Ordinal);
        Assert.Contains("ReportWindowOpenFailure(", body, StringComparison.Ordinal);
        // Every ComposeWindow built here is built inside the guard's build delegate.
        Assert.Equal(
            Regex.Matches(body, @"new\s+ComposeWindow\s*\(").Count,
            Regex.Matches(body, @"build:\s*\(\)\s*=>\s*\{[^}]*?new\s+ComposeWindow\s*\(", RegexOptions.Singleline).Count);
        if (deferred)
            Assert.Contains("Dispatcher.InvokeAsync(", body, StringComparison.Ordinal);
    }

    private static string MethodBody(string relativePath, string methodName)
    {
        var path = Path.Combine(RepoRoot(), "QuickMail", relativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path), $"{path} not found.");

        var source = File.ReadAllText(path);
        var start = Regex.Match(
            source, $@"^(?<indent>[ \t]*)private\s+void\s+{Regex.Escape(methodName)}\s*\(", RegexOptions.Multiline);
        Assert.True(start.Success, $"{methodName} not found in {relativePath} — renamed or removed?");

        var end = Regex.Match(
            source[start.Index..], $@"^{start.Groups["indent"].Value}}}", RegexOptions.Multiline);
        Assert.True(end.Success, $"could not find the end of {methodName} in {relativePath}.");

        return source.Substring(start.Index, end.Index + end.Length);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        }
        throw new InvalidOperationException($"Repo source tree not found from {AppContext.BaseDirectory}.");
    }
}
