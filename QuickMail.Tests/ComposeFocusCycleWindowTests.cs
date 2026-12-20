using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// F6 and Shift+F6 in the new message window move between the header fields, the formatting
/// toolbar (HTML only), the body and the bottom row (#1304). Before this they did nothing.
/// </summary>
[Collection("WpfTests")]
public class ComposeFocusCycleWindowTests
{
    private const ushort VK_F6 = 0x75;

    private static ComposeWindow Window(ComposeMode mode, bool activated)
    {
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(),
            new StubCredentialService(), new StubImapMailService(), new StubTemplateService());
        var window = new ComposeWindow(vm, new StubContactService(), new StubTemplateService(), new StubConfigService())
        {
            ShowInTaskbar = false,
            ShowActivated = activated,
            ConfirmSaveOnClose = null,
        };
        window.Show();
        vm.Body = "text";
        if (mode != ComposeMode.PlainText) vm.SetMode(mode);
        window.UpdateLayout();
        return window;
    }

    private static T Named<T>(Window w, string name) where T : class
    {
        var element = w.FindName(name) as T;
        Assert.NotNull(element);
        return element!;
    }

    // The cycle's moves through the window's logical focus, without real input. A window that is
    // not active keeps a record of its focused element, which the cycle reads.
    [StaFact]
    public void PlainTextCycleSkipsTheToolbarAndWrapsBothWays()
    {
        var window = Window(ComposeMode.PlainText, activated: false);
        try
        {
            Named<TextBox>(window, "BodyBox").Focus();
            Assert.Equal(ComposeFocusStop.Body, window.CurrentFocusStop());

            window.CycleFocusStop(forward: true);
            Assert.Same(Named<Button>(window, "SendButton"), FocusManager.GetFocusedElement(window));

            window.CycleFocusStop(forward: true);
            Assert.Equal(ComposeFocusStop.Header, window.CurrentFocusStop());

            window.CycleFocusStop(forward: true);
            Assert.Same(Named<TextBox>(window, "BodyBox"), FocusManager.GetFocusedElement(window));

            window.CycleFocusStop(forward: false);
            Assert.Equal(ComposeFocusStop.Header, window.CurrentFocusStop());

            window.CycleFocusStop(forward: false);
            Assert.Equal(ComposeFocusStop.Buttons, window.CurrentFocusStop());
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void HtmlShiftF6FromTheBodyGoesToTheToolbar()
    {
        var window = Window(ComposeMode.Html, activated: false);
        try
        {
            var toolbar = Named<ToolBar>(window, "FormattingToolbar");
            Named<RichTextBox>(window, "RichBodyBox").Focus();
            Assert.Equal(ComposeFocusStop.Body, window.CurrentFocusStop());

            window.CycleFocusStop(forward: false);
            // A ToolBar is its own focus scope, so its focused item is read from it.
            Assert.Same(Named<Button>(window, "BoldButton"), FocusManager.GetFocusedElement(toolbar));
        }
        finally { window.Close(); }
    }

    // The bottom row's stop is the Compose mode box when every button there is disabled.
    [StaFact]
    public void TheBottomRowFallsBackToTheModeBox()
    {
        var window = Window(ComposeMode.PlainText, activated: false);
        try
        {
            foreach (var b in Named<WrapPanel>(window, "BottomButtons").Children.OfType<Button>())
            {
                // A bound command re-enables a button; take it off first.
                b.Command = null;
                b.IsEnabled = false;
            }
            Named<TextBox>(window, "BodyBox").Focus();
            window.CycleFocusStop(forward: true);
            Assert.Same(Named<ComboBox>(window, "ModeSelector"), FocusManager.GetFocusedElement(window));
        }
        finally { window.Close(); }
    }

    // Real F6 and Shift+F6 all the way around, both ways, in Plain Text and HTML. Landing in the
    // body is proved by typing there and seeing the text arrive, not by a focus report.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealF6AndShiftF6GoAroundEveryStop()
    {
        foreach (var mode in new[] { ComposeMode.PlainText, ComposeMode.Html })
        {
            var window = Window(mode, activated: true);
            try
            {
                TakeForeground(window, mode.ToString());
                var html = mode == ComposeMode.Html;
                var body = html ? (Control)Named<RichTextBox>(window, "RichBodyBox") : Named<TextBox>(window, "BodyBox");
                Keyboard.Focus(body);
                Assert.True(PumpUntil(() => body.IsKeyboardFocused), $"{mode} setup: the body never got focus");

                ComposeFocusStop?[] forward = html
                    ? [ComposeFocusStop.Buttons, ComposeFocusStop.Header, ComposeFocusStop.Toolbar, ComposeFocusStop.Body]
                    : [ComposeFocusStop.Buttons, ComposeFocusStop.Header, ComposeFocusStop.Body];
                foreach (var want in forward)
                {
                    OsInput.PressKey(VK_F6);
                    Assert.True(PumpUntil(() => window.CurrentFocusStop() == want),
                        $"{mode} F6: focus in {window.CurrentFocusStop()}, expected {want}");
                }
                Assert.True(body.IsKeyboardFocusWithin, $"{mode}: F6 around did not come back to the body");
                TypeAndSeeItArrive(window, body, mode);

                for (var i = forward.Length - 2; i >= -1; i--)
                {
                    var want = i >= 0 ? forward[i] : ComposeFocusStop.Body;
                    OsInput.PressKey(VK_F6, shift: true);
                    Assert.True(PumpUntil(() => window.CurrentFocusStop() == want),
                        $"{mode} Shift+F6: focus in {window.CurrentFocusStop()}, expected {want}");
                }
                TypeAndSeeItArrive(window, body, mode);

                // The landing spots: Send on the bottom row, From in the header, Bold on the toolbar.
                OsInput.PressKey(VK_F6);
                Assert.True(PumpUntil(() => Keyboard.FocusedElement == Named<Button>(window, "SendButton")),
                    $"{mode}: F6 from the body landed on {Keyboard.FocusedElement}");
                OsInput.PressKey(VK_F6);
                Assert.True(PumpUntil(() => Keyboard.FocusedElement == Named<ComboBox>(window, "FromCombo")),
                    $"{mode}: F6 from the bottom row landed on {Keyboard.FocusedElement}");
                if (html)
                {
                    OsInput.PressKey(VK_F6);
                    Assert.True(PumpUntil(() => Keyboard.FocusedElement == Named<Button>(window, "BoldButton")),
                        $"{mode}: F6 from the header landed on {Keyboard.FocusedElement}");
                }
            }
            finally { window.Close(); }
        }
    }

    /// <summary>
    /// The window active and in the foreground, with no menu left open by the Alt that
    /// <see cref="OsInput.TakeForeground"/> may send. IsActive alone is not enough: keys go to the
    /// foreground window.
    /// </summary>
    internal static void TakeForeground(Window window, string label)
    {
        window.Activate();
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        Assert.True(PumpUntil(() => OsInput.TakeForeground(handle) && window.IsActive),
            $"{label} setup: the window never became the foreground window");
        Drain();
        if (Keyboard.FocusedElement is MenuItem)
        {
            OsInput.PressKey(OsInput.VK_ESCAPE);
            Assert.True(PumpUntil(() => Keyboard.FocusedElement is not MenuItem), $"{label} setup: a menu stayed open");
        }
    }

    private static void TypeAndSeeItArrive(ComposeWindow window, Control body, ComposeMode mode)
    {
        string Text() => body is RichTextBox r
            ? new TextRange(r.Document.ContentStart, r.Document.ContentEnd).Text
            : ((TextBox)body).Text;
        var before = Text().Length;
        OsInput.PressKey(OsInput.VK_A);
        Assert.True(PumpUntil(() => Text().Length > before && Text().Contains('a', StringComparison.OrdinalIgnoreCase)),
            $"{mode}: a key typed after F6 did not reach the body (focus on {Keyboard.FocusedElement})");
        Assert.Equal(ComposeFocusStop.Body, window.CurrentFocusStop());
    }

    private static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return false;
            Drain();
            System.Threading.Thread.Sleep(10);
        }
        return true;
    }

    private static void Drain()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
