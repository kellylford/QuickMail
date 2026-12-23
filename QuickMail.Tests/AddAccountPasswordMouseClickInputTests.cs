using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A real click below the password box while the box is only being kept (see
/// <see cref="AddAccountPasswordLookupTests"/>). The press takes focus from the box, and hiding it there
/// and then would move the clicked control out from under the pointer before the release.
/// <para>
/// Real mouse input, since WPF reports a button as down only from the real one. The class name ends the
/// way the workflow looks for, so CI fails if these did not run. The dialog has no WebView2, so it can
/// be driven from the test's own thread, unlike the main window in <see cref="MouseClickInputTests"/>.
/// </para>
/// </summary>
[Collection("WpfTests")]
public class AddAccountPasswordMouseClickInputTests
{
    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void AClickBelowTheBoxLandsAndThenTheBoxGoes() => Run((form, box) =>
    {
        RealMouse.ReleaseLeft();

        WaitFor(form, () => !form.Password.IsVisible, "the box never went after the click");
        Assert.True(box.IsChecked);
    });

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void ReleasingOutsideTheWindowHidesTheBox() => Run((form, box) =>
    {
        RealMouse.MoveTo(new Point(5, 5));
        // Not IsMouseOver, which stays true for the control that has the mouse captured.
        WaitFor(form, () => !box.IsPressed, "the check box never saw the pointer leave it");
        Assert.True(form.Password.IsVisible);
        RealMouse.ReleaseLeft();

        WaitFor(form, () => !form.Password.IsVisible, "the box never went after a release outside the window");
        Assert.False(box.IsChecked);
    });

    [StaFact(Skip = InputTests.MouseSkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void LosingTheMouseCaptureHidesTheBox() => Run((form, box) =>
    {
        Assert.Same(box, Mouse.Captured);
        Mouse.Capture(null);

        WaitFor(form, () => !form.Password.IsVisible, "the box never went after the capture was lost");
        Assert.False(box.IsChecked);
    });

    /// <summary>Presses, and does not release, on Sync contacts, with focus in a kept password box.</summary>
    private static void Run(Action<AddAccountPasswordLookupTests.Form, CheckBox> afterThePress)
    {
        Assert.SkipUnless(RealMouse.DesktopIsInteractive(),
            "the secure desktop is up (a locked session, or a UAC prompt); real input cannot reach the window.");

        var cursor = RealMouse.CursorPosition;
        var foreground = RealMouse.ForegroundWindow;
        try
        {
            using var form = new AddAccountPasswordLookupTests.Form();
            form.Window.Topmost = true;
            form.Window.Left = 100;
            form.Window.Top = 40;
            form.TabToPasswordWhileTheLookupRuns();
            form.Finish(ProviderCatalog.MicrosoftId);
            form.Password.Password = "a";
            var box = (CheckBox)form.Window.FindName("SyncContactsCheckBox");
            Assert.True(form.Password.IsVisible);
            Assert.False(box.IsChecked);

            var target = box.PointToScreen(new Point(8, box.ActualHeight / 2));
            RealMouse.MoveTo(target);
            WaitFor(form, () => box.IsMouseOver, "the pointer never reached the check box");
            Assert.Equal(new WindowInteropHelper(form.Window).Handle, RealMouse.TopLevelWindowAt(target));
            RealMouse.PressLeft();
            WaitFor(form, () => form.FocusedName == "SyncContactsCheckBox", "the press never took focus");

            // Focus has gone, so what was typed has too, but nothing has moved yet.
            Assert.True(form.Password.IsVisible);
            Assert.Equal("", form.Vm.Password);
            Assert.True(box.IsMouseOver);

            afterThePress(form, box);
        }
        finally
        {
            RealMouse.ReleaseLeft();
            RealMouse.RestoreCursor(cursor);
            RealMouse.RestoreForeground(foreground);
        }
    }

    /// <summary>SendInput only queues, so the window may not have seen the input yet.</summary>
    private static void WaitFor(AddAccountPasswordLookupTests.Form form, Func<bool> done, string otherwise)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        do
        {
            form.Settle();
            if (done()) return;
            Thread.Sleep(10);
        }
        while (DateTime.UtcNow < deadline);
        Assert.Fail(otherwise);
    }
}
