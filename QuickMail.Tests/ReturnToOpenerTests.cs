using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Closing a new message hands activation back to the window it was opened from, even after the user
/// has been to another program and back (found in 0.8.83 acceptance testing: Notepad came forward and
/// took the next key). Real windows and real activation; the third window stands in for the other program.
/// </summary>
[Collection("WpfTests")]
public class ReturnToOpenerTests
{
    private static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
            new DispatcherOperationCallback(_ => { frame.Continue = false; return null; }), null);
        Dispatcher.PushFrame(frame);
    }

    private static Window NewWindow(string title)
    {
        var w = new Window { Title = title, Width = 200, Height = 120, ShowInTaskbar = false };
        w.Show();
        return w;
    }

    [StaFact]
    public void ClosingAfterATripToAnotherWindowActivatesTheOpener()
    {
        var opener = NewWindow("Main");
        var compose = NewWindow("New Message");
        var other = NewWindow("Notepad");
        try
        {
            ReturnToOpener.Attach(compose, opener);
            other.Activate();
            DoEvents();
            compose.Activate();   // back from the other program
            DoEvents();
            Assert.True(compose.IsActive);

            compose.Close();
            DoEvents();

            Assert.True(opener.IsActive);
            Assert.False(other.IsActive);
        }
        finally { other.Close(); opener.Close(); }
    }

    [StaFact]
    public void AWindowClosedWhileTheUserIsElsewhereTakesNothingFromThem()
    {
        // A send that finishes after the user has switched away closes the window in the background.
        var opener = NewWindow("Main");
        var compose = NewWindow("New Message");
        var other = NewWindow("Notepad");
        try
        {
            ReturnToOpener.Attach(compose, opener);
            other.Activate();
            DoEvents();
            Assert.False(compose.IsActive);

            compose.Close();
            DoEvents();

            Assert.True(other.IsActive);
            Assert.False(opener.IsActive);
        }
        finally { other.Close(); opener.Close(); }
    }

    [StaFact]
    public void ACancelledCloseLeavesActivationAlone()
    {
        // "Save Draft?" answered Cancel: the window stays, and so does the user.
        var opener = NewWindow("Main");
        var compose = NewWindow("New Message");
        void Cancel(object? s, CancelEventArgs e) => e.Cancel = true;
        compose.Closing += Cancel;   // the window's own handler comes first, as in ComposeWindow
        try
        {
            ReturnToOpener.Attach(compose, opener);
            compose.Activate();
            DoEvents();

            compose.Close();
            DoEvents();

            Assert.True(compose.IsVisible);
            Assert.True(compose.IsActive);

            // The close that goes through still hands back.
            compose.Closing -= Cancel;
            compose.Close();
            DoEvents();
            Assert.True(opener.IsActive);
        }
        finally { compose.Closing -= Cancel; compose.Close(); opener.Close(); }
    }

    [StaFact]
    public void AnOpenerThatHasClosedIsNotActivated()
    {
        var opener = NewWindow("Message window");
        var compose = NewWindow("Reply");
        try
        {
            ReturnToOpener.Attach(compose, opener);
            opener.Close();
            compose.Activate();
            DoEvents();

            compose.Close();   // must not throw activating a closed window
            DoEvents();
            Assert.False(compose.IsVisible);
        }
        finally { compose.Close(); }
    }
}
