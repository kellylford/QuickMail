using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Who has the foreground when an email file is opened from File Explorer: its own window, kept there
/// through the main window's start, and not the main window.
/// </summary>
public class StartupFocusPolicyTests
{
    [Fact]
    public void PlainStart_TakesFocusAndShowsActivated()
    {
        Assert.False(StartupFocusPolicy.DefersStartupFocus(quietSignInStart: false, opensEmailFile: false));
        Assert.True(StartupFocusPolicy.ShowsMainWindowActivated(quietSignInStart: false, opensEmailFile: false));
    }

    [Fact]
    public void StartToOpenAFile_HoldsBackFocusAndIsShownWithoutActivation()
    {
        // The main window's focus on its message list after the first load, and its startup dialogs,
        // pulled the user out of the file's compose window.
        Assert.True(StartupFocusPolicy.DefersStartupFocus(quietSignInStart: false, opensEmailFile: true));
        Assert.False(StartupFocusPolicy.ShowsMainWindowActivated(quietSignInStart: false, opensEmailFile: true));
    }

    [Fact]
    public void QuietStartAtSignIn_IsUnchanged()
    {
        Assert.True(StartupFocusPolicy.DefersStartupFocus(quietSignInStart: true, opensEmailFile: false));
        Assert.False(StartupFocusPolicy.ShowsMainWindowActivated(quietSignInStart: true, opensEmailFile: false));
        Assert.True(StartupFocusPolicy.EarlyActivationCounts(quietSignInStart: true));
    }

    [Fact]
    public void StartToOpenAFile_AnActivationBeforeTheFilesWindow_IsNotTheUsers()
    {
        Assert.False(StartupFocusPolicy.EarlyActivationCounts(quietSignInStart: false));
    }

    [Fact]
    public void SecondLaunchWithNoFile_BringsTheMainWindowForward()
    {
        Assert.True(StartupFocusPolicy.RestoresMainWindow(filesRequested: 0, anyWindowOpened: false));
        Assert.True(StartupFocusPolicy.RestoresMainWindow(filesRequested: 0, anyWindowOpened: true));
    }

    [Fact]
    public void SecondLaunchWithAFile_LeavesTheMainWindowWhereItIs()
    {
        Assert.False(StartupFocusPolicy.RestoresMainWindow(filesRequested: 1, anyWindowOpened: true));
    }

    [Fact]
    public void SecondLaunchWithAFileThatDidNotOpen_BringsTheMainWindowForwardToSayWhy()
    {
        Assert.True(StartupFocusPolicy.RestoresMainWindow(filesRequested: 1, anyWindowOpened: false));
    }

    [Fact]
    public void StartToOpenAFile_ThroughTheGate_WorkWaitsForTheUsersFirstActivation()
    {
        // MainWindow's wiring for a file start: an early activation does not count, so the focus and
        // startup dialogs held at load wait for the user to come to the main window.
        var gate = new QuietStartGate();
        if (StartupFocusPolicy.EarlyActivationCounts(quietSignInStart: false)) gate.Activated();

        var ran = 0;
        Assert.Null(gate.LoadCompleted(() => ran++));
        var work = gate.Activated();   // the user closes the file's window, or Alt+Tabs to the main one
        Assert.NotNull(work);
        work!();
        Assert.Equal(1, ran);
        Assert.Null(gate.Activated());   // once only
    }
}
