// Regression tests for #978: in a message opened in its own window, Ctrl+C copied nothing.
// The window's Copy Attachment command owns Ctrl+C and is available only while the attachment
// list has focus, and the key handler swallowed a key whenever any command owned it, so the copy
// never reached the header fields or the message body.

using System;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

public class MessageWindowCopyGestureTests
{
    private static CommandRegistry RegistryOf(MessageWindow win) =>
        (CommandRegistry)typeof(MessageWindow)
            .GetField("_localRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(win)!;

    [StaFact]
    public void CtrlC_outside_the_attachment_list_is_left_for_the_text_to_copy()
    {
        var win = new MessageWindow(new MessageWindowViewModel(), new StubImapMailService(), new StubLocalStoreService());
        try
        {
            var command = RegistryOf(win).FindByGesture(Key.C, ModifierKeys.Control);
            Assert.NotNull(command);
            Assert.Equal("message.copyAttachment", command.Id);
            Assert.False(command.IsAvailable!.Invoke());   // the attachment list does not have focus

            Assert.False(MessageWindow.DispatchRegistryGesture(command, Key.C, ModifierKeys.Control));
        }
        finally
        {
            win.Close();   // constructed windows join Application.Current.Windows (#252)
        }
    }

    [StaFact]
    public void An_unavailable_command_on_another_key_is_still_swallowed()
    {
        // Alt+Left on the first message must not fall through to the page.
        var ran = 0;
        var command = new CommandDefinition(id: "test.prev", category: "View", title: "Previous",
            execute: () => ran++, isAvailable: () => false);

        Assert.True(MessageWindow.DispatchRegistryGesture(command, Key.Left, ModifierKeys.Alt));
        Assert.Equal(0, ran);
    }

    [StaFact]
    public void An_available_command_runs_and_is_handled()
    {
        var ran = 0;
        var command = new CommandDefinition(id: "test.copy", category: "Mail", title: "Copy",
            execute: () => ran++, isAvailable: () => true);

        Assert.True(MessageWindow.DispatchRegistryGesture(command, Key.C, ModifierKeys.Control));
        Assert.Equal(1, ran);
    }

    [StaFact]
    public void An_unavailable_command_on_a_text_gesture_does_not_run()
    {
        var ran = 0;
        var command = new CommandDefinition(id: "test.copy", category: "Mail", title: "Copy",
            execute: () => ran++, isAvailable: () => false);

        Assert.False(MessageWindow.DispatchRegistryGesture(command, Key.Insert, ModifierKeys.Control));
        Assert.Equal(0, ran);
    }

    [StaFact]
    public void A_key_from_the_message_body_is_handed_to_the_relay_not_run_inside_the_callback()
    {
        // Forward's attachment dialog opened inside WebView2's AcceleratorKeyPressed callback and the
        // keyboard locked up: the command must not run until the caller has returned.
        var ran = 0;
        Action? relayed = null;
        var command = new CommandDefinition(id: "test.forward", category: "Mail", title: "Forward",
            execute: () => ran++, isAvailable: () => true);

        Assert.True(MessageWindow.DispatchRegistryGesture(command, Key.F, ModifierKeys.Control, a => relayed = a));
        Assert.Equal(0, ran);
        Assert.NotNull(relayed);
        relayed();
        Assert.Equal(1, ran);
    }

    [StaFact]
    public void The_key_handler_relays_a_key_raised_by_the_body_and_runs_any_other_at_once()
    {
        var win = new MessageWindow(new MessageWindowViewModel(), new StubImapMailService(), new StubLocalStoreService());
        using var source = new HwndSource(0, 0, 0, 0, 0, "relay test", IntPtr.Zero);
        try
        {
            var ran = 0;
            RegistryOf(win).Register(new CommandDefinition(id: "test.relay", category: "Mail", title: "Relay",
                execute: () => ran++, defaultKey: Key.F9, defaultModifiers: ModifierKeys.None));
            bool Raise(string element)
            {
                var target = win.FindName(element) as UIElement;
                Assert.NotNull(target);
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.F9)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                target.RaiseEvent(e);
                return e.Handled;
            }

            Assert.True(Raise("MessageBody"));
            Assert.Equal(0, ran);   // queued, not run inside the callback

            Assert.True(Raise("SubjectField"));
            Assert.Equal(1, ran);

            // With a window handle the queued command runs on a later turn; without one it is dropped.
            new WindowInteropHelper(win).EnsureHandle();
            Assert.True(Raise("MessageBody"));
            Assert.Equal(1, ran);
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Assert.True(ran >= 2, "A command relayed from the body never ran.");
        }
        finally
        {
            win.Close();
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr hWnd, bool enable);

    [StaFact]
    public void A_relayed_command_runs_only_in_a_window_that_is_open_and_enabled()
    {
        var win = new Window();
        Assert.False(BodyKeyRelay.CanRun(win));   // no handle yet
        var handle = new WindowInteropHelper(win).EnsureHandle();
        Assert.True(BodyKeyRelay.CanRun(win));
        EnableWindow(handle, false);              // what a modal dialog does to its owner
        Assert.False(BodyKeyRelay.CanRun(win));
        EnableWindow(handle, true);
        win.Close();
        Assert.False(BodyKeyRelay.CanRun(win));
    }

    [StaFact]
    public void An_unavailable_command_from_the_message_body_is_not_relayed()
    {
        var relayed = 0;
        var command = new CommandDefinition(id: "test.copy", category: "Mail", title: "Copy",
            execute: () => { }, isAvailable: () => false);

        Assert.False(MessageWindow.DispatchRegistryGesture(command, Key.C, ModifierKeys.Control, _ => relayed++));
        Assert.Equal(0, relayed);
    }
}
