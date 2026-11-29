// The new message editor sits in a plain child window. If Windows will not create that window,
// the failure used to be thrown from inside layout: for a message window's first editor it came
// out of Show(), the window never appeared, and Ctrl+N did nothing at all (found by forcing the
// failure in the test VM, #1099). The owner now asks WinUiEditorHost.CanHostIn first and uses the
// previous editor when the answer is no.
//
// These hold the question itself. That each owner asks it, and falls back, was checked in the VM
// with a throwaway build that forces the failure; nothing in this test process can make Windows
// refuse a child window inside a real message window.

using System;
using QuickMail.Controls;
using Xunit;

using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

public class EditorContainerCheckTests
{
    /// <summary>A handle that is no window: Windows refuses to create a child inside it.</summary>
    [Fact]
    public void SaysNo_WhenWindowsWillNotCreateAChildWindow()
        => Assert.False(WinUiEditorHost.CanHostIn(new IntPtr(0x7FFFFFF0)));

    /// <summary>
    /// Before a window has a handle there is nothing to ask about. The answer is yes, and the
    /// owner asks again once the handle exists.
    /// </summary>
    [Fact]
    public void SaysYes_WhenThereIsNoWindowHandleYet()
        => Assert.True(WinUiEditorHost.CanHostIn(IntPtr.Zero));

    /// <summary>The desktop window is a real window, so a child can be made in it.</summary>
    [Fact]
    public void SaysYes_ForARealWindow()
        => Assert.True(WinUiEditorHost.CanHostIn(GetDesktopWindow()));

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();
}
