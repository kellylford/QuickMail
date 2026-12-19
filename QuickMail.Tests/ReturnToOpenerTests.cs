using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Closing a new message hands activation back to QuickMail, even after the user has been to another
/// program and back (#1352: Notepad came forward and took the next key). Real windows and real
/// activation; the window called "Notepad" stands in for the other program.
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

    /// <summary>Activates the other program, then comes back to the compose window.</summary>
    private static void TripAway(Window other, Window compose)
    {
        other.Activate();
        DoEvents();
        compose.Activate();
        DoEvents();
        Assert.True(compose.IsActive);
    }

    private static void CloseAll(params Window[] windows)
    {
        foreach (var w in windows) w.Close();
    }

    [StaFact]
    public void ClosingAfterATripToAnotherProgramActivatesTheOpener()
    {
        var main = NewWindow("Main");
        var opener = NewWindow("Message window");
        var compose = NewWindow("Reply");
        var other = NewWindow("Notepad");
        try
        {
            ReturnToOpener.Attach(compose, opener, main);
            TripAway(other, compose);

            compose.Close();
            DoEvents();

            Assert.True(opener.IsActive);
            Assert.False(other.IsActive);
        }
        finally { CloseAll(other, opener, main); }
    }

    [StaFact]
    public void AnOpenerThatHasClosedHandsBackToTheMainWindow()
    {
        // Opened from the address book or a message window the user has closed since.
        var main = NewWindow("Main");
        var opener = NewWindow("Address book");
        var compose = NewWindow("New Message");
        var other = NewWindow("Notepad");
        try
        {
            ReturnToOpener.Attach(compose, opener, main);
            opener.Close();
            TripAway(other, compose);

            compose.Close();
            DoEvents();

            Assert.True(main.IsActive);
            Assert.False(other.IsActive);
        }
        finally { CloseAll(other, main); }
    }

    [StaFact]
    public void AMinimizedOpenerIsPassedOver()
    {
        var main = NewWindow("Main");
        var opener = NewWindow("Message window");
        var compose = NewWindow("Reply");
        var other = NewWindow("Notepad");
        try
        {
            ReturnToOpener.Attach(compose, opener, main);
            opener.WindowState = WindowState.Minimized;
            TripAway(other, compose);

            compose.Close();
            DoEvents();

            Assert.True(main.IsActive);
            Assert.False(opener.IsActive);
        }
        finally { CloseAll(other, opener, main); }
    }

    [StaFact]
    public void AWindowClosedWhileTheUserIsElsewhereTakesNothingFromThem()
    {
        // A send that finishes after the user has switched away closes the window in the background.
        var main = NewWindow("Main");
        var compose = NewWindow("New Message");
        var other = NewWindow("Notepad");
        try
        {
            ReturnToOpener.Attach(compose, main, main);
            other.Activate();
            DoEvents();
            Assert.False(compose.IsActive);

            compose.Close();
            DoEvents();

            Assert.True(other.IsActive);
            Assert.False(main.IsActive);
        }
        finally { CloseAll(other, main); }
    }

    [StaFact]
    public void AWindowOpenedFromAnotherProgramHandsNothingBack()
    {
        // An email file opened from File Explorer: no QuickMail window was active, so the opener is null
        // and Windows returns the user to the program they came from.
        var main = NewWindow("Main");
        var compose = NewWindow("New Message");
        var explorer = NewWindow("File Explorer");
        try
        {
            ReturnToOpener.Attach(compose, opener: null, main);
            explorer.Activate();
            DoEvents();
            compose.Activate();
            DoEvents();

            compose.Close();
            DoEvents();

            Assert.False(main.IsActive);
        }
        finally { CloseAll(explorer, main); }
    }

    [StaFact]
    public void NothingIsHandedBackWhileTheAppCloses()
    {
        var main = NewWindow("Main");
        var compose = NewWindow("New Message");
        var other = NewWindow("Notepad");
        var closing = false;
        try
        {
            ReturnToOpener.Attach(compose, main, main, () => closing);
            TripAway(other, compose);
            closing = true;

            compose.Close();
            DoEvents();

            Assert.False(main.IsActive);
        }
        finally { CloseAll(other, main); }
    }

    [StaFact]
    public void ACancelledCloseLeavesActivationAloneAndTheLaterCloseHandsBack()
    {
        // "Save Draft?": Cancel keeps the window; Yes cancels the first close, saves, then closes again.
        var main = NewWindow("Main");
        var compose = NewWindow("New Message");
        var other = NewWindow("Notepad");
        void Cancel(object? s, CancelEventArgs e) => e.Cancel = true;
        compose.Closing += Cancel;   // the window's own handler comes first, as in ComposeWindow
        try
        {
            ReturnToOpener.Attach(compose, main, main);
            TripAway(other, compose);

            compose.Close();
            DoEvents();
            Assert.True(compose.IsVisible);
            Assert.True(compose.IsActive);

            compose.Closing -= Cancel;
            compose.Close();
            DoEvents();
            Assert.True(main.IsActive);
            Assert.False(other.IsActive);
        }
        finally { compose.Closing -= Cancel; CloseAll(compose, other, main); }
    }
}
