using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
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

    // ---- Focus in the message body (#1175) ----

    /// <summary>
    /// Stands in for a window with a message body: "Body" plays the WebView2 host and "Date" the field
    /// focus is parked on, as in MessageWindow. Restoring counts, and focuses the body again.
    /// </summary>
    private sealed class BodyWindow : Window, QuickMail.Views.IParksMessageBodyFocus
    {
        public System.Windows.Controls.TextBox Body { get; } = new() { Name = "Body" };
        public System.Windows.Controls.TextBox Date { get; } = new() { Name = "Date" };
        public System.Windows.Controls.TextBox Other { get; } = new() { Name = "Other" };
        public int Restores { get; private set; }

        public BodyWindow()
        {
            Title = "Message window"; Width = 200; Height = 160; ShowInTaskbar = false;
            var panel = new System.Windows.Controls.StackPanel();
            panel.Children.Add(Date);
            panel.Children.Add(Other);
            panel.Children.Add(Body);
            Content = panel;
        }

        public Action? MoveFocusOutOfMessageBody()
        {
            if (!Body.IsKeyboardFocusWithin) return null;
            Date.Focus();
            return () => { Restores++; Body.Focus(); };
        }
    }

    /// <summary>The opener, shown and active with focus in its body.</summary>
    private static BodyWindow NewOpenerInBody()
    {
        var w = new BodyWindow();
        w.Show();
        w.Activate();
        DoEvents();
        w.Body.Focus();
        DoEvents();
        Assert.True(w.Body.IsKeyboardFocused);
        return w;
    }

    /// <summary>A compose window attached before it is shown, as MainWindow does.</summary>
    private static Window OpenComposeFrom(Window opener, Window main)
    {
        var compose = new Window { Title = "Reply", Width = 200, Height = 120, ShowInTaskbar = false };
        ReturnToOpener.Attach(compose, opener, main);
        compose.Show();
        compose.Activate();
        DoEvents();
        Assert.True(compose.IsActive);
        return compose;
    }

    [StaFact]
    public void ClosingAReplyOpenedFromTheBodyPutsFocusBackIntoTheBody()
    {
        var main = NewWindow("Main");
        var opener = NewOpenerInBody();
        var other = NewWindow("Notepad");
        try
        {
            var compose = OpenComposeFrom(opener, main);
            Assert.True(opener.Date.IsFocused || ReferenceEquals(FocusManager.GetFocusedElement(opener), opener.Date));
            TripAway(other, compose);

            compose.Close();
            DoEvents();
            DoEvents();

            Assert.True(opener.IsActive);
            Assert.Equal(1, opener.Restores);
            Assert.True(opener.Body.IsKeyboardFocused);
        }
        finally { CloseAll(other, opener, main); }
    }

    [StaFact]
    public void SwitchingBackToTheOpenerWhileTheReplyIsOpenPutsFocusBackIntoTheBody()
    {
        var main = NewWindow("Main");
        var opener = NewOpenerInBody();
        Window? compose = null;
        try
        {
            compose = OpenComposeFrom(opener, main);

            opener.Activate();
            DoEvents();
            DoEvents();
            Assert.Equal(1, opener.Restores);
            Assert.True(opener.Body.IsKeyboardFocused);

            // Once only: closing the reply later restores nothing more.
            compose.Activate();
            DoEvents();
            compose.Close();
            DoEvents();
            DoEvents();
            Assert.Equal(1, opener.Restores);
        }
        finally { CloseAll(opener, main); }
    }

    [StaFact]
    public void AMoveTheUserMadeInTheOpenerStands()
    {
        var main = NewWindow("Main");
        var opener = NewOpenerInBody();
        try
        {
            var compose = OpenComposeFrom(opener, main);
            // Focus in the opener moved while the reply was open (say a list reload moved it): it is no
            // longer where it was parked, so coming back leaves it there.
            FocusManager.SetFocusedElement(opener, opener.Other);

            compose.Close();
            DoEvents();
            DoEvents();

            Assert.True(opener.IsActive);
            Assert.Equal(0, opener.Restores);
            Assert.True(opener.Other.IsKeyboardFocused);
        }
        finally { CloseAll(opener, main); }
    }

    [StaFact]
    public void FocusOutsideTheBodyIsNotMoved()
    {
        var main = NewWindow("Main");
        var opener = NewOpenerInBody();
        try
        {
            opener.Other.Focus();
            DoEvents();
            var compose = OpenComposeFrom(opener, main);
            compose.Close();
            DoEvents();
            DoEvents();

            Assert.Equal(0, opener.Restores);
            Assert.True(opener.Other.IsKeyboardFocused);
        }
        finally { CloseAll(opener, main); }
    }

    [StaFact]
    public void AnOpenerThatIsNotActiveIsNotParked()
    {
        var main = NewWindow("Main");
        var opener = NewOpenerInBody();
        try
        {
            main.Activate();
            DoEvents();
            Assert.False(opener.IsActive);

            var compose = OpenComposeFrom(opener, main);
            compose.Close();
            DoEvents();

            Assert.Equal(0, opener.Restores);
            Assert.Same(opener.Body, FocusManager.GetFocusedElement(opener));
        }
        finally { CloseAll(opener, main); }
    }
}
