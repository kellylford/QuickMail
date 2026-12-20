using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The compose window's formatting toolbar is one tab stop with the arrow keys inside it. Left and
/// Right on the closed Paragraph style box move to the previous and next toolbar item, as they do
/// from the buttons; Up and Down still choose a style. Before this, Right stopped on the box and
/// every further Right changed its value, so the buttons after it could not be reached.
/// </summary>
[Collection("WpfTests")]
public class ComposeToolbarArrowKeyTests
{
    private static ComposeWindow HtmlWindow(bool activated)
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
        vm.SetMode(ComposeMode.Html);
        window.UpdateLayout();
        return window;
    }

    private static ComboBox Combo(Window w)
    {
        var combo = w.FindName("ParagraphStyleCombo") as ComboBox;
        Assert.NotNull(combo);
        return combo!;
    }

    private static Button ToolbarButton(Window w, string name)
    {
        var toolbar = w.FindName("FormattingToolbar") as ToolBar;
        Assert.NotNull(toolbar);
        var button = toolbar!.Items.OfType<Button>()
            .FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b) == name
                                 || b.Content as string == name);
        Assert.NotNull(button);
        return button!;
    }

    private static bool RaiseKey(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target)!;
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        return preview.Handled;
    }

    // The handler's decision, without real input: on the closed box Left and Right are taken and
    // move logical focus along the toolbar, leaving the style alone; Up and Down are left to the
    // box. A ToolBar is its own focus scope, so its logical focus is read from it, not the window.
    [StaFact]
    public void ClosedBoxTakesLeftAndRightLeavesUpAndDownToTheBox()
    {
        var window = HtmlWindow(activated: false);
        try
        {
            var combo = Combo(window);
            var toolbar = window.FindName("FormattingToolbar") as ToolBar;
            Assert.NotNull(toolbar);
            var index = combo.SelectedIndex;

            combo.Focus();
            Assert.True(RaiseKey(combo, Key.Right));
            Assert.Same(ToolbarButton(window, "Bullet list"), FocusManager.GetFocusedElement(toolbar!));
            Assert.Equal(index, combo.SelectedIndex);

            combo.Focus();
            Assert.True(RaiseKey(combo, Key.Left));
            Assert.Same(ToolbarButton(window, "Strikethrough"), FocusManager.GetFocusedElement(toolbar!));
            Assert.Equal(index, combo.SelectedIndex);

            Assert.False(RaiseKey(combo, Key.Down));
            Assert.False(RaiseKey(combo, Key.Up));
        }
        finally { window.Close(); }
    }

    // Real keys through the whole toolbar, both ways, with the style still chosen by Up and Down
    // and nothing applied by arrowing past the box.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealArrowKeysReachEveryToolbarItemBothWays()
    {
        const ushort VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;
        var window = HtmlWindow(activated: true);
        try
        {
            InputTestWindow.TakeForeground(window, "arrows");
            var combo = Combo(window);
            var bold = ToolbarButton(window, "Bold");
            Keyboard.Focus(bold);
            Assert.True(PumpUntil(() => bold.IsKeyboardFocused), "setup: Bold never got focus");

            string[] order = ["Bold", "Italic", "Underline", "Strikethrough", "Paragraph style",
                              "Bullet list", "Numbered list", "Link", "Image", "Clear"];
            string Focused() => Keyboard.FocusedElement switch
            {
                ComboBox c when ReferenceEquals(c, combo) => "Paragraph style",
                Button b => System.Windows.Automation.AutomationProperties.GetName(b) is { Length: > 0 } n
                            ? n : b.Content as string ?? "?",
                var other => other?.GetType().Name ?? "null",
            };

            var start = combo.SelectedIndex;
            for (var i = 1; i < order.Length; i++)
            {
                OsInput.PressKey(VK_RIGHT);
                var want = order[i];
                Assert.True(PumpUntil(() => Focused() == want), $"Right #{i}: focus on {Focused()}, expected {want}");
            }
            // The toolbar wraps: Right from the last item goes to the first, and Left comes back.
            OsInput.PressKey(VK_RIGHT);
            Assert.True(PumpUntil(() => Focused() == "Bold"), $"Right from Clear: focus on {Focused()}, expected Bold");
            OsInput.PressKey(VK_LEFT);
            Assert.True(PumpUntil(() => Focused() == "Clear"), $"Left from Bold: focus on {Focused()}, expected Clear");
            for (var i = order.Length - 2; i >= 0; i--)
            {
                OsInput.PressKey(VK_LEFT);
                var want = order[i];
                Assert.True(PumpUntil(() => Focused() == want), $"Left back: focus on {Focused()}, expected {want}");
            }
            Assert.Equal(start, combo.SelectedIndex);

            // Up and Down on the closed box still choose a style, and focus stays on it.
            for (var i = 0; i < 4; i++) OsInput.PressKey(VK_RIGHT);
            Assert.True(PumpUntil(() => Focused() == "Paragraph style"), $"focus on {Focused()}, expected the box");
            OsInput.PressKey(VK_DOWN);
            Assert.True(PumpUntil(() => combo.SelectedIndex == start + 1), $"Down: style index {combo.SelectedIndex}");
            OsInput.PressKey(VK_UP);
            Assert.True(PumpUntil(() => combo.SelectedIndex == start), $"Up: style index {combo.SelectedIndex}");
            Assert.Equal("Paragraph style", Focused());

            // A style chosen with Down but not committed is put back when Right or Left leaves the
            // box, and nothing is applied to the text.
            var editor = window.FindName("RichBodyBox") as RichTextBox;
            Assert.NotNull(editor);
            var htmlBefore = QuickMail.Helpers.RichTextDocumentConverter.ToHtml(editor!.Document);
            foreach (var (vk, lands) in new[] { (VK_RIGHT, "Bullet list"), (VK_LEFT, "Strikethrough") })
            {
                if (Focused() != "Paragraph style")
                {
                    // Bullet list is right of the box, Strikethrough left of it.
                    OsInput.PressKey(Focused() == "Bullet list" ? VK_LEFT : VK_RIGHT);
                    Assert.True(PumpUntil(() => Focused() == "Paragraph style"), $"back to the box: focus on {Focused()}");
                }
                OsInput.PressKey(VK_DOWN);
                Assert.True(PumpUntil(() => combo.SelectedIndex == start + 1), $"Down: style index {combo.SelectedIndex}");
                OsInput.PressKey(vk);
                Assert.True(PumpUntil(() => Focused() == lands), $"leaving the box: focus on {Focused()}, expected {lands}");
                Assert.True(PumpUntil(() => combo.SelectedIndex == start), $"after leaving: style index {combo.SelectedIndex}");
                Assert.Equal(htmlBefore, QuickMail.Helpers.RichTextDocumentConverter.ToHtml(editor.Document));
            }
        }
        finally { window.Close(); }
    }

    // Left and Right with Ctrl, Shift or both move along the whole toolbar like bare Left and Right,
    // from the closed box and from the buttons either side of it. On the closed box, Up and Down
    // with Ctrl, Shift or both do nothing: the style and focus stay as they were (#1302).
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealArrowKeysWithModifiersMoveOrDoNothing()
    {
        const ushort VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;
        var window = HtmlWindow(activated: true);
        try
        {
            InputTestWindow.TakeForeground(window, "modified arrows");
            var combo = Combo(window);
            var strikethrough = ToolbarButton(window, "Strikethrough");
            var bulletList = ToolbarButton(window, "Bullet list");
            var bold = ToolbarButton(window, "Bold");
            var clear = ToolbarButton(window, "Clear");
            var editor = window.FindName("RichBodyBox") as RichTextBox;
            Assert.NotNull(editor);
            var htmlBefore = QuickMail.Helpers.RichTextDocumentConverter.ToHtml(editor!.Document);
            var start = combo.SelectedIndex;

            void FocusOn(Control c)
            {
                Keyboard.Focus(c);
                Assert.True(PumpUntil(() => c.IsKeyboardFocused), $"setup: {c} never got focus");
            }

            var modifiers = new (bool Ctrl, bool Shift, string Name)[]
                { (true, false, "Ctrl"), (false, true, "Shift"), (true, true, "Ctrl+Shift") };
            foreach (var (ctrl, shift, name) in modifiers)
            {
                // From the box to the buttons either side, and from those buttons back to the box.
                foreach (var (from, vk, lands, label) in new (Control, ushort, Control, string)[]
                {
                    (combo, VK_RIGHT, bulletList, "box Right"),
                    (combo, VK_LEFT, strikethrough, "box Left"),
                    (strikethrough, VK_RIGHT, combo, "Strikethrough Right"),
                    (bulletList, VK_LEFT, combo, "Bullet list Left"),
                    // The toolbar wraps, with a modifier too.
                    (bold, VK_LEFT, clear, "Bold Left"),
                    (clear, VK_RIGHT, bold, "Clear Right"),
                })
                {
                    FocusOn(from);
                    OsInput.PressKeyWith(vk, ctrl, shift);
                    Assert.True(PumpUntil(() => ReferenceEquals(Keyboard.FocusedElement, lands)),
                        $"{name}+{label}: focus on {Keyboard.FocusedElement}, expected {lands}");
                }

                FocusOn(combo);
                OsInput.PressKeyWith(VK_DOWN, ctrl, shift);
                OsInput.PressKeyWith(VK_UP, ctrl, shift);
                OsInput.PressKeyWith(VK_DOWN, ctrl, shift);
                // Let the keys arrive before checking that nothing happened: a bare Down after them
                // shows they have been through the queue.
                OsInput.PressKey(VK_DOWN);
                Assert.True(PumpUntil(() => combo.SelectedIndex == start + 1),
                    $"after {name}+Down, Up, Down and a bare Down: style index {combo.SelectedIndex}, expected {start + 1}");
                Assert.True(combo.IsKeyboardFocused, $"{name}: focus left the box, now on {Keyboard.FocusedElement}");
                OsInput.PressKey(VK_UP);
                Assert.True(PumpUntil(() => combo.SelectedIndex == start), $"Up: style index {combo.SelectedIndex}");
            }
            Assert.Equal(htmlBefore, QuickMail.Helpers.RichTextDocumentConverter.ToHtml(editor.Document));
        }
        finally { window.Close(); }
    }

    private static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000) =>
        InputTestWindow.PumpUntil(condition, timeoutMs);
}
