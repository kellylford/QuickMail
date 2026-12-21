// ListRowFocus waits for a row the list has not made yet (#1354, #1365 review). The wait has to end:
// one pass of the list making its rows, while focus is still where it was, and no longer than
// RowWait. A wait with no end pulled focus back to an old row whenever the list next made rows.
//
// A collapsed list makes no rows, so these tests hold the list collapsed, ask for a row, and then
// show the list, which is when it makes them.

using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Helpers;
using Xunit;

namespace QuickMail.Tests;

[Collection("WpfTests")]
public class ListRowFocusTests
{
    private sealed class Fixture : IDisposable
    {
        public Window Window { get; }
        public TextBox First { get; } = new() { Name = "First" };
        public TextBox Second { get; } = new() { Name = "Second" };
        public ListBox List { get; } = new() { Visibility = Visibility.Collapsed, Height = 200 };

        public Fixture()
        {
            foreach (var s in new[] { "alpha", "bravo", "charlie" }) List.Items.Add(s);
            var panel = new StackPanel();
            panel.Children.Add(First);
            panel.Children.Add(Second);
            panel.Children.Add(List);
            Window = new Window
            {
                Content = panel, Width = 300, Height = 300,
                WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            };
            Window.Show();
            Window.Activate();
            Assert.True(PumpUntil(() => Window.IsActive), "setup: the test window never became active.");
            Assert.True(First.Focus(), "setup: the first text box would not take focus.");
            Drain();
        }

        public void Dispose() => Window.Close();
    }

    [StaFact]
    public void ARowNotYetMadeGetsFocusWhenTheListMakesIt()
    {
        using var f = new Fixture();
        ListRowFocus.FocusRow(f.List, (object)"bravo");
        Drain();
        Assert.True(f.First.IsKeyboardFocused, "focus moved before the list had the row.");

        f.List.Visibility = Visibility.Visible;

        Assert.True(PumpUntil(() => Keyboard.FocusedElement is ListBoxItem { Content: "bravo" }),
                    "the row did not get focus once the list made it; focus is on " + Keyboard.FocusedElement);
    }

    [StaFact]
    public void FocusMovedElsewhereIsNotPulledBackWhenTheListMakesItsRowsLater()
    {
        using var f = new Fixture();
        ListRowFocus.FocusRow(f.List, (object)"bravo");
        Drain();
        Assert.True(f.Second.Focus(), "setup: the second text box would not take focus.");

        f.List.Visibility = Visibility.Visible;
        f.List.UpdateLayout();
        PumpFor(TimeSpan.FromMilliseconds(300));

        Assert.True(f.Second.IsKeyboardFocused,
                    "the wait pulled focus back to the row; focus is on " + Keyboard.FocusedElement);
    }

    [StaFact]
    public void TheWaitEndsAfterRowWait()
    {
        using var f = new Fixture();
        ListRowFocus.FocusRow(f.List, (object)"bravo");
        PumpFor(ListRowFocus.RowWait + TimeSpan.FromMilliseconds(500));
        Assert.True(f.First.IsKeyboardFocused, "setup: focus moved while the list was collapsed.");

        f.List.Visibility = Visibility.Visible;
        f.List.UpdateLayout();
        PumpFor(TimeSpan.FromMilliseconds(300));

        Assert.True(f.First.IsKeyboardFocused,
                    "focus went to the row after the wait should have ended; focus is on " + Keyboard.FocusedElement);
    }

    [StaFact]
    public void TheWaitCoversOnePassOnly()
    {
        // Focus stays on First throughout, so only the one-pass limit can stop the second pass.
        using var f = new Fixture();
        for (var i = 0; i < 200; i++) f.List.Items.Add("row " + i);
        ListRowFocus.FocusRow(f.List, (object)"row 150");
        Drain();

        // The first pass: the list is shown at its top, which makes its first rows but not row 150.
        f.List.Visibility = Visibility.Visible;
        f.List.UpdateLayout();
        PumpFor(TimeSpan.FromMilliseconds(300));
        Assert.Null(f.List.ItemContainerGenerator.ContainerFromItem("row 150"));
        Assert.True(f.List.ItemContainerGenerator.ContainerFromItem("row 0") is ListBoxItem,
                    "setup: the first pass made no rows.");
        Assert.True(f.First.IsKeyboardFocused,
                    "a pass without the row moved focus; it is on " + Keyboard.FocusedElement);

        // A second pass, well within RowWait and with focus still where it was, makes row 150.
        f.List.ScrollIntoView("row 150");
        f.List.UpdateLayout();
        PumpFor(TimeSpan.FromMilliseconds(300));
        Assert.True(f.List.ItemContainerGenerator.ContainerFromItem("row 150") is ListBoxItem,
                    "setup: the second pass did not make row 150.");

        Assert.True(f.First.IsKeyboardFocused,
                    "the second pass moved focus to the row; focus is on " + Keyboard.FocusedElement);
    }

    [StaFact]
    public void AnItemThatLeavesTheListDuringTheWaitPutsFocusOnTheList()
    {
        // A reload replaced the item while its row was awaited. The pass that follows cannot make it,
        // and focus goes to the list, as when the item is already gone at the call, not left behind.
        using var f = new Fixture();
        ListRowFocus.FocusRow(f.List, (object)"bravo");
        Drain();
        f.List.Items.Remove("bravo");

        f.List.Visibility = Visibility.Visible;
        f.List.UpdateLayout();

        Assert.True(PumpUntil(() => f.List.IsKeyboardFocusWithin, 1000),
                    "focus did not go to the list once its item had gone; focus is on " + Keyboard.FocusedElement);
    }

    [StaFact]
    public void ARowAskedForBehindAModalDialogIsNotFocusedLaterByTheList()
    {
        // The row has no container yet, so the call waits; a modal dialog is up when it is made. After
        // the dialog has gone, the list making its rows moves nothing: focus is not where it was when
        // the row was asked for.
        using var f = new Fixture();
        var dialog = new Window
        {
            Width = 200, Height = 100, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Owner = f.Window, Content = new TextBox(),
        };
        dialog.ContentRendered += (_, _) => dialog.Dispatcher.InvokeAsync(() =>
        {
            Assert.Null(f.List.ItemContainerGenerator.ContainerFromItem("charlie"));
            ListRowFocus.FocusRow(f.List, (object)"charlie");
            dialog.Close();
        }, DispatcherPriority.Background);
        dialog.ShowDialog();
        PumpFor(TimeSpan.FromMilliseconds(300));
        var afterDialog = Keyboard.FocusedElement;

        f.List.Visibility = Visibility.Visible;
        f.List.UpdateLayout();
        PumpFor(TimeSpan.FromMilliseconds(300));
        Assert.True(f.List.ItemContainerGenerator.ContainerFromItem("charlie") is ListBoxItem,
                    "setup: the list did not make the row.");

        Assert.Same(afterDialog, Keyboard.FocusedElement);
    }

    private static void PumpFor(TimeSpan span)
    {
        var until = DateTime.UtcNow + span;
        while (DateTime.UtcNow < until) { Drain(); Thread.Sleep(10); }
    }

    private static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return false;
            Drain();
            Thread.Sleep(10);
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
