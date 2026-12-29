using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xunit;
using Xunit.v3;

namespace QuickMail.Tests;

/// <summary>
/// #1560: text services that WPF leaves on as a window's thread ends are turned off by
/// <see cref="StaTextServices"/>. The windows are on a thread of their own, because what is tested is that thread's end.
/// </summary>
[Collection("WpfTests")]
public class StaTextServicesTests
{
    /// <summary>The collection that sometimes comes just before a shutdown, made to come then.</summary>
    [Fact]
    public void TextServicesLeftOnByACollectedTextBoxAreTurnedOff()
    {
        var (first, second) = EndAWindowThread(keepWindows: false, ShutDown);
        Assert.True(first == 1,
            $"Text services were left on {first} times, and 1 was expected. If it is 0, either WPF has stopped leaving " +
            "them on (https://github.com/dotnet/wpf/issues/11785), and StaTextServices and its callers can go, or text " +
            "services are not on for this computer or this sign-in, and the test shows nothing here.");
        Assert.Equal(0, second);
    }

    /// <summary>
    /// The same collection, with the text boxes still in use. The windows are kept until after the shutdown, or a
    /// collection of the garbage collector's own could find them just before it.
    /// </summary>
    [Fact]
    public void NothingIsLeftOnWhenTheTextBoxesAreStillInUse()
    {
        var (first, _) = EndAWindowThread(keepWindows: true, ShutDown);
        Assert.Equal(0, first);
    }

    /// <summary>What runs after every STA test, also when the test shut its own Dispatcher down.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEndOfAnStaTestTurnsThemOff(bool testShutsDown)
    {
        var test = Assert.IsAssignableFrom<IXunitTest>(TestContext.Current.Test);
        var method = typeof(StaTextServicesTests).GetMethod(nameof(TheEndOfAnStaTestTurnsThemOff))!;
        var shutDown = false;
        var (first, _) = EndAWindowThread(keepWindows: false, () =>
        {
            if (testShutsDown) ShutDown();
            new ShutDownStaDispatcherAttribute().After(method, test);
            shutDown = Dispatcher.CurrentDispatcher.HasShutdownFinished;
        });
        Assert.True(shutDown, "the Dispatcher was not shut down.");
        Assert.Equal(0, first);
    }

    private static void ShutDown() => Dispatcher.CurrentDispatcher.InvokeShutdown();

    /// <summary>
    /// Shows windows with text boxes on a new thread, collects, and calls <paramref name="end"/>. Returns what turning
    /// text services off then found, the first time and again.
    /// </summary>
    private static (int First, int Second) EndAWindowThread(bool keepWindows, Action end)
    {
        WpfTestHost.EnsureApplication();
        var found = (First: -1, Second: -1);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            TestThreadLog.HelperThreadStarting("window with text boxes");
            try
            {
                var kept = keepWindows ? new List<Window>() : null;
                for (var i = 0; i < 3; i++) ShowAndClose(kept);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                end();
                GC.KeepAlive(kept);
            }
            catch (Exception ex) { failure = ex; }
            finally { found = (StaTextServices.TurnOff(), StaTextServices.TurnOff()); }
        })
        {
            IsBackground = true,
            Name = "window with text boxes",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "the windows' thread did not end.");
        Assert.Null(failure);
        return found;
    }

    /// <summary>On its own, so that nothing on the caller's stack keeps the text box from being collected.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ShowAndClose(List<Window>? kept)
    {
        var window = new Window { Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false, Content = new TextBox() };
        window.Show();
        // WPF registers the text store after the first layout.
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.Close();
        kept?.Add(window);
    }
}

/// <summary>
/// Every STA thread the tests start turns text services off as it ends (#1560). Nothing else notices a missing call:
/// the crash it prevents depends on when the garbage collector runs. These read the source and open no window.
/// </summary>
public class StaTextServicesCallTests
{
    private const string Call = "StaTextServices.TurnOff(";

    /// <summary>Its thread has the Application and lasts as long as the process, so it has no end to turn them off at.</summary>
    private const string LastsTheWholeRun = "WpfTestHost.cs";

    [Fact]
    public void EveryStaThreadATestStartsTurnsTextServicesOff()
    {
        var folder = Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail.Tests");
        var starts = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(path => !Regex.IsMatch(Path.GetRelativePath(folder, path), @"^(bin|obj)[\\/]"))
            .Select(path => (Name: Path.GetFileName(path), Code: Code(path)))
            .Select(file => (file.Name,
                Threads: Regex.Count(file.Code, @"SetApartmentState\(\s*(System\.Threading\.)?ApartmentState\.STA\s*\)"),
                Calls: Regex.Count(file.Code, Regex.Escape(Call))))
            .Where(file => file.Threads > 0)
            .ToList();

        // Otherwise the search found nothing, and the check below would pass for that reason.
        Assert.Contains(starts, file => file.Name == LastsTheWholeRun);
        Assert.Contains(starts, file => file.Name == "MouseClickInputTests.cs");

        var missing = starts.Where(file => file.Name != LastsTheWholeRun && file.Calls < file.Threads)
            .Select(file => $"{file.Name} starts {file.Threads} STA thread(s) and calls StaTextServices.TurnOff {file.Calls} time(s)");
        Assert.True(!missing.Any(),
            $"{string.Join("; ", missing)}. Each thread needs the call last, after its Dispatcher has shut down (.claude/rules/tests.md).");
    }

    [Fact]
    public void TheEndOfEveryStaTestTurnsTextServicesOff()
    {
        var code = Code(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail.Tests", "StaDispatcherShutdown.cs"));
        var after = code.IndexOf("public override void After(", StringComparison.Ordinal);
        Assert.True(after >= 0, "ShutDownStaDispatcherAttribute.After was not found.");
        Assert.Contains(Call, code[after..], StringComparison.Ordinal);
    }

    /// <summary>The file without its comments, so that a call commented out doesn't count.</summary>
    private static string Code(string path)
        => Regex.Replace(File.ReadAllText(path), @"/\*.*?\*/|(?<!:)//[^\r\n]*", "", RegexOptions.Singleline);
}
