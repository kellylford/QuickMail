using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A command's outcome is said once, in the page while focus is in the message and from the window
/// otherwise (#1416). No window is made here; <see cref="MessageBodyAnnouncerPageTests"/> runs the scripts.
/// </summary>
public class MessageBodyAnnouncerTests
{
    private const string Outcome = "Marked message as unread.";

    [Fact]
    public async Task TheMessageBodySaysItAndTheWindowDoesNot()
    {
        var (scripts, said) = await SayAsync(_ => Task.FromResult("true"));

        Assert.Equal(MessageBodyAnnouncer.SpeakScript(Outcome), Assert.Single(scripts));
        Assert.Empty(said);
    }

    /// <summary>"false" is a page with no region; "null" is what WebView2 answers when the page has gone.</summary>
    [Theory]
    [InlineData("false")]
    [InlineData("null")]
    [InlineData("")]
    public async Task APageThatDoesNotTakeItLeavesItToTheWindow(string answer)
    {
        var (scripts, said) = await SayAsync(_ => Task.FromResult(answer));

        Assert.Single(scripts);
        Assert.Equal(Outcome, Assert.Single(said));
    }

    [Fact]
    public async Task AScriptThatFailsLeavesItToTheWindow()
    {
        var (_, thrown) = await SayAsync(_ => throw new InvalidOperationException("The browser has gone."));
        var (_, faulted) = await SayAsync(_ => Task.FromException<string>(new InvalidOperationException("The browser has gone.")));

        Assert.Equal(Outcome, Assert.Single(thrown));
        Assert.Equal(Outcome, Assert.Single(faulted));
    }

    [Fact]
    public async Task WithFocusOutsideTheMessageTheWindowSaysIt()
    {
        var said = new List<string>();
        await MessageBodyAnnouncer.SayAsync(Outcome, wouldSpeak: true, runInPage: null, said.Add);
        Assert.Equal(Outcome, Assert.Single(said));
    }

    /// <summary>The window's announcement applies the settings itself, so it is what keeps quiet.</summary>
    [Fact]
    public async Task WithResultsTurnedOffNothingIsWrittenInThePage()
    {
        var (scripts, _) = await SayAsync(_ => Task.FromResult("true"), wouldSpeak: false);
        Assert.Empty(scripts);
    }

    /// <summary>The page is told the list's words as they are, whatever is in them.</summary>
    [Fact]
    public void TheWordsAreWrittenAsTheyAre()
    {
        Assert.Contains("s.textContent=\"" + Outcome + "\";", MessageBodyAnnouncer.SpeakScript(Outcome), StringComparison.Ordinal);
        Assert.DoesNotContain("a\"b", MessageBodyAnnouncer.SpeakScript("a\"b</script>"), StringComparison.Ordinal);
    }

    /// <summary>Without the region the page takes nothing, and every outcome goes back to being dropped.</summary>
    [Theory]
    [InlineData("MainWindow.xaml.cs", "MainWindow.xaml.cs")]
    [InlineData("MessageWindow.xaml.cs", "FocusDirectedWindow.Page.cs")]
    public void EachWindowMakesTheRegionItSpeaksFrom(string file, string speaks)
    {
        Assert.Contains("MessageBodyAnnouncer.RegionScript", View(file), StringComparison.Ordinal);
        Assert.Contains("MessageBodyAnnouncer.SayAsync(", View(speaks), StringComparison.Ordinal);
    }

    /// <summary>Both commands, in the main window and in a message window, go by where focus is.</summary>
    [Fact]
    public void BothCommandsAreSaidWhereFocusIs()
    {
        var source = View("MainWindow.xaml.cs");
        foreach (var call in new[]
                 {
                     ".ForMarkAsRead(_vm.LoadedMessages), SayWhereFocusIs)",
                     "MarkMessagesUnreadAsync(CurrentMessageTarget().Messages, SayWhereFocusIs)",
                     "MarkMessagesReadAsync(WindowMessage(), win.SayWhereFocusIs)",
                     "MarkMessagesUnreadAsync(WindowMessage(), win.SayWhereFocusIs)",
                 })
            Assert.Contains(call, source, StringComparison.Ordinal);
    }

    private static async Task<(List<string> Scripts, List<string> Said)> SayAsync(
        Func<string, Task<string>> page, bool wouldSpeak = true)
    {
        List<string> scripts = [], said = [];
        await MessageBodyAnnouncer.SayAsync(Outcome, wouldSpeak, script => { scripts.Add(script); return page(script); }, said.Add);
        return (scripts, said);
    }

    private static string View(string file)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var path = Path.Combine(d.FullName, "QuickMail", "Views", file);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new InvalidOperationException("Repo source tree not found.");
    }
}
