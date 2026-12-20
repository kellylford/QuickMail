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
            window.Activate();
            Assert.True(PumpUntil(() => window.IsActive), "setup: the compose window never became active");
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

    // Ctrl+Right and Ctrl+Left on the closed box move along the toolbar like Right and Left;
    // Ctrl+Up and Ctrl+Down leave the style and focus alone (#1302). Before, all four changed the
    // style and applied it to the text.
    [StaFact(Skip = InputTests.SkipReason,
             SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
    public void RealArrowKeysWithCtrlMoveOrDoNothing()
    {
        const ushort VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;
        var window = HtmlWindow(activated: true);
        try
        {
            ComposeFocusCycleWindowTests.TakeForeground(window, "Ctrl arrows");
            var combo = Combo(window);
            var editor = window.FindName("RichBodyBox") as RichTextBox;
            Assert.NotNull(editor);
            var htmlBefore = QuickMail.Helpers.RichTextDocumentConverter.ToHtml(editor!.Document);
            var start = combo.SelectedIndex;

            void BackToBox()
            {
                Keyboard.Focus(combo);
                Assert.True(PumpUntil(() => combo.IsKeyboardFocused), "setup: the box never got focus");
            }

            BackToBox();
            OsInput.PressCtrlKey(VK_RIGHT);
            Assert.True(PumpUntil(() => Keyboard.FocusedElement == ToolbarButton(window, "Bullet list")),
                $"Ctrl+Right: focus on {Keyboard.FocusedElement}, expected Bullet list");

            BackToBox();
            OsInput.PressCtrlKey(VK_LEFT);
            Assert.True(PumpUntil(() => Keyboard.FocusedElement == ToolbarButton(window, "Strikethrough")),
                $"Ctrl+Left: focus on {Keyboard.FocusedElement}, expected Strikethrough");

            BackToBox();
            OsInput.PressCtrlKey(VK_DOWN);
            OsInput.PressCtrlKey(VK_UP);
            OsInput.PressCtrlKey(VK_DOWN);
            // Let the keys arrive before checking that nothing happened: a bare Down after them
            // shows they have been through the queue.
            OsInput.PressKey(VK_DOWN);
            Assert.True(PumpUntil(() => combo.SelectedIndex == start + 1),
                $"after Ctrl+Down, Ctrl+Up, Ctrl+Down and Down: style index {combo.SelectedIndex}, expected {start + 1}");
            Assert.True(combo.IsKeyboardFocused, $"focus left the box: on {Keyboard.FocusedElement}");
            OsInput.PressKey(VK_UP);
            Assert.True(PumpUntil(() => combo.SelectedIndex == start), $"Up: style index {combo.SelectedIndex}");
            Assert.Equal(htmlBefore, QuickMail.Helpers.RichTextDocumentConverter.ToHtml(editor.Document));
        }
        finally { window.Close(); }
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
