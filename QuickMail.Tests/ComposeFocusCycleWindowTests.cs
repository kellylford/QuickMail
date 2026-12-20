using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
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

    // In a narrow window some toolbar items move to the overflow popup, outside the tray's visual
    // tree. Focus there still counts as the toolbar stop.
    [StaFact]
    public void AToolbarItemInTheOverflowIsTheToolbarStop()
    {
        var window = Window(ComposeMode.Html, activated: false);
        try
        {
            window.MinWidth = 0;
            window.Width = 260;
            window.UpdateLayout();
            var toolbar = Named<ToolBar>(window, "FormattingToolbar");
            var tray = Named<ToolBarTray>(window, "FormattingToolbarTray");
            Assert.True(toolbar.HasOverflowItems, "setup: nothing went to the overflow at 260 wide");
            toolbar.IsOverflowOpen = true;
            window.UpdateLayout();
            var overflowed = toolbar.Items.OfType<Control>().FirstOrDefault(ToolBar.GetIsOverflowItem);
            Assert.NotNull(overflowed);
            Assert.False(tray.IsAncestorOf(overflowed!), "setup: the overflowed item is still under the tray");
            Assert.Equal(ComposeFocusStop.Toolbar, window.FocusStopOf(overflowed));
            toolbar.IsOverflowOpen = false;
        }
        finally { window.Close(); }
    }

    // Back to the toolbar after the Paragraph style list, by real keys as a keyboard user gets there
    // (Right from Bold to the box, Alt+Down, Down):
    // - "list F6": F6 out of the open list leaves the toolbar's focus scope remembering the list's
    //   item, in a popup that is closed now. Shift+F6 back to the toolbar lands on the box.
    // - "Enter F6": Enter applies the style and goes to the body; Shift+F6 back lands on the box.
    // - "Enter Shift+Tab": after Enter, F6 twice to From, and Shift+Tab into the toolbar lands on the box.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealKeysBackToTheToolbarAfterTheStyleListLandOnTheBox()
    {
        const ushort VK_DOWN = 0x28, VK_RIGHT = 0x27, VK_TAB = 0x09;
        // The app's own ToolBar template, as in the app. Without it the stock template's toolbar
        // forgets its Tab stop and Shift+Tab lands on Clear, its last item (measured in the VM).
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        foreach (var path in new[] { "list F6", "Enter F6", "Enter Shift+Tab" })
        {
            var window = Window(ComposeMode.Html, activated: true);
            try
            {
                TakeForeground(window, path);
                var toolbar = Named<ToolBar>(window, "FormattingToolbar");
                var combo = Named<ComboBox>(window, "ParagraphStyleCombo");
                var editor = Named<RichTextBox>(window, "RichBodyBox");
                var bold = Named<Button>(window, "BoldButton");
                Keyboard.Focus(bold);
                Assert.True(PumpUntil(() => bold.IsKeyboardFocused), $"{path}: setup: Bold never got focus");
                for (var i = 0; i < 4; i++) OsInput.PressKey(VK_RIGHT);
                Assert.True(PumpUntil(() => combo.IsKeyboardFocused), $"{path}: Right x4: focus on {Keyboard.FocusedElement}");

                OsInput.PressAltKey(VK_DOWN);
                Assert.True(PumpUntil(() => combo.IsDropDownOpen), $"{path}: Alt+Down did not open the list");
                OsInput.PressKey(VK_DOWN);
                Assert.True(PumpUntil(() => Keyboard.FocusedElement is ComboBoxItem), $"{path}: Down: focus on {Keyboard.FocusedElement}");

                if (path == "list F6")
                {
                    OsInput.PressKey(VK_F6);
                    Assert.True(PumpUntil(() => !combo.IsDropDownOpen && editor.IsKeyboardFocusWithin),
                        $"{path}: F6: focus on {Keyboard.FocusedElement}, expected the body");
                    // What this path is about: the scope remembers the list's item, not the box.
                    Assert.IsType<ComboBoxItem>(FocusManager.GetFocusedElement(toolbar));
                    OsInput.PressKey(VK_F6, shift: true);
                }
                else
                {
                    OsInput.PressKey(OsInput.VK_RETURN);
                    Assert.True(PumpUntil(() => !combo.IsDropDownOpen && editor.IsKeyboardFocusWithin),
                        $"{path}: Enter: focus on {Keyboard.FocusedElement}, expected the body");
                    if (path == "Enter F6")
                    {
                        OsInput.PressKey(VK_F6, shift: true);
                    }
                    else
                    {
                        var from = Named<ComboBox>(window, "FromCombo");
                        OsInput.PressKey(VK_F6);
                        OsInput.PressKey(VK_F6);
                        Assert.True(PumpUntil(() => from.IsKeyboardFocused), $"{path}: F6 twice: focus on {Keyboard.FocusedElement}, expected From");
                        OsInput.PressKey(VK_TAB, shift: true);
                    }
                }
                Assert.True(PumpUntil(() => combo.IsKeyboardFocused), $"{path}: focus on {Keyboard.FocusedElement}, expected the box");
            }
            finally { window.Close(); }
        }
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

    // F6 out of the open Paragraph style list is a cancel, as Escape is: the style chosen with Down
    // is put back, nothing is applied, and focus goes to the next stop rather than back into the
    // text. Shift+F6 goes to the header.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealF6OutOfTheOpenStyleListPutsTheStyleBack()
    {
        const ushort VK_DOWN = 0x28;
        foreach (var shift in new[] { false, true })
        {
            var window = Window(ComposeMode.Html, activated: true);
            try
            {
                TakeForeground(window, "style list");
                var combo = Named<ComboBox>(window, "ParagraphStyleCombo");
                var editor = Named<RichTextBox>(window, "RichBodyBox");
                var htmlBefore = RichTextDocumentConverter.ToHtml(editor.Document);
                Keyboard.Focus(combo);
                Assert.True(PumpUntil(() => combo.IsKeyboardFocused), "setup: the box never got focus");
                var start = combo.SelectedIndex;

                OsInput.PressKey(VK_DOWN);
                Assert.True(PumpUntil(() => combo.SelectedIndex == start + 1), $"Down: style index {combo.SelectedIndex}");
                OsInput.PressAltKey(VK_DOWN);
                Assert.True(PumpUntil(() => combo.IsDropDownOpen), "Alt+Down did not open the list");

                OsInput.PressKey(VK_F6, shift);
                var want = shift ? ComposeFocusStop.Header : ComposeFocusStop.Body;
                Assert.True(PumpUntil(() => !combo.IsDropDownOpen && window.CurrentFocusStop() == want),
                    $"{(shift ? "Shift+F6" : "F6")}: focus in {window.CurrentFocusStop()}, expected {want}");
                // Let anything the list's closing would do run before checking it did nothing.
                PumpUntil(() => false, 300);
                Assert.Equal(want, window.CurrentFocusStop());
                Assert.Equal(start, combo.SelectedIndex);
                Assert.Equal(htmlBefore, RichTextDocumentConverter.ToHtml(editor.Document));
            }
            finally { window.Close(); }
        }
    }

    // An open menu keeps F6: focus stays in the menu.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealF6InAnOpenMenuLeavesTheMenuAlone()
    {
        var window = Window(ComposeMode.PlainText, activated: true);
        try
        {
            TakeForeground(window, "menu");
            var body = Named<TextBox>(window, "BodyBox");
            Keyboard.Focus(body);
            Assert.True(PumpUntil(() => body.IsKeyboardFocused), "setup: the body never got focus");
            OsInput.PressAltKey(OsInput.VK_F);
            Assert.True(PumpUntil(() => Keyboard.FocusedElement is MenuItem), $"Alt+F: focus on {Keyboard.FocusedElement}");
            OsInput.PressKey(VK_F6);
            PumpUntil(() => false, 300);
            Assert.True(Keyboard.FocusedElement is MenuItem, $"F6 in the menu moved focus to {Keyboard.FocusedElement}");
            OsInput.PressKey(OsInput.VK_ESCAPE);
            OsInput.PressKey(OsInput.VK_ESCAPE);
            Assert.True(PumpUntil(() => Keyboard.FocusedElement is not MenuItem), "the menu did not close");
        }
        finally { window.Close(); }
    }

    private static void TakeForeground(Window window, string label) => InputTestWindow.TakeForeground(window, label);

    private static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000) =>
        InputTestWindow.PumpUntil(condition, timeoutMs);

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
}
