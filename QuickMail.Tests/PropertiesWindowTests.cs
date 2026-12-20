using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Properties window itself, shown and activated: where keyboard focus really is after Full headers
/// lists the headers (PR #1155 review), and that Escape and Close close it. <see cref="HeadersFocus.Decide"/>
/// is tested on its own in MessageFullHeadersTests; these prove the window carries its answer out.
/// </summary>
[Collection("WpfTests")]
public class PropertiesWindowTests
{
    private const string Headers =
        "Received: from mx.example.com by mail.example.org;\r\n\tMon, 2 Nov 2026 10:00:00 +0000\r\n" +
        "From: Alice <alice@example.com>\r\n" +
        "Subject: Hello\r\n" +
        "Message-ID: <abc@example.com>";

    /// <summary>A message's properties whose header fetch has already finished, so the command
    /// completes inside Execute and only the window's own deferred focus is left to the dispatcher.</summary>
    private static PropertiesViewModel MakeVm() =>
        new("Message Properties",
            [new PropertySection("Headers",
                [new PropertyItem("From", "alice@example.com"), new PropertyItem("Subject", "Hello")])],
            rawHeadersLoader: _ => Task.FromResult(new MessageHeaders(Headers)));

    private static T Named<T>(Window window, string name) where T : class
    {
        var element = window.FindName(name) as T;
        Assert.NotNull(element);
        return element!;
    }

    private static void Drain()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Pumps the dispatcher until <paramref name="done"/> holds or five seconds pass.</summary>
    private static void PumpUntil(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < deadline)
        {
            Drain();
            Thread.Sleep(10);
        }
    }

    private static string Describe(object? element) => element switch
    {
        ListViewItem { DataContext: FlatRow r } => $"the row '{r.Label}'",
        FrameworkElement { Name.Length: > 0 } fe => fe.Name,
        null => "nothing",
        _ => element.GetType().Name,
    };

    /// <summary>Shows the window modelessly and activated, and waits for Loaded to put focus in the list.</summary>
    private static (PropertiesWindow window, ListView list) Open(PropertiesViewModel vm)
    {
        var window = new PropertiesWindow(vm) { WindowStyle = WindowStyle.None, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.Activate();
            var list = Named<ListView>(window, "PropertiesList");
            PumpUntil(() => window.IsActive && list.IsKeyboardFocusWithin);
            Assert.True(window.IsActive && list.IsKeyboardFocusWithin,
                "The Properties window never became active, so no keyboard-focus assertion here can mean anything.");
            window.UpdateLayout();
            return (window, list);
        }
        catch
        {
            window.Close();
            throw;
        }
    }

    private static ListViewItem FocusRow(ListView list, FlatRow row)
    {
        list.SelectedItem = row;
        list.ScrollIntoView(row);
        list.UpdateLayout();
        var item = list.ItemContainerGenerator.ContainerFromItem(row) as ListViewItem;
        Assert.NotNull(item);
        Assert.True(item!.Focus(), "Could not put keyboard focus on the row under test.");
        Drain();
        return item;
    }

    private static bool IsFullHeadersSection(object? row) =>
        row is FlatRow { IsHeader: true } r && r.Label == PropertiesViewModel.FullHeadersSection;

    [StaFact]
    public void FullHeaders_FromTheButton_MovesFocusToTheSectionRow()
    {
        var vm = MakeVm();
        var (window, list) = Open(vm);
        try
        {
            var button = Named<Button>(window, "FullHeadersButton");
            Assert.True(button.Focus(), "Could not put keyboard focus on Full headers.");
            Drain();
            Assert.Same(button, Keyboard.FocusedElement);

            vm.ShowFullHeadersCommand.Execute(null);
            PumpUntil(() => Keyboard.FocusedElement is ListViewItem { DataContext: var r } && IsFullHeadersSection(r));

            var focused = Keyboard.FocusedElement as ListViewItem;
            Assert.True(focused is not null && IsFullHeadersSection(focused.DataContext),
                $"Focus should be on the Full headers section row; it is on {Describe(Keyboard.FocusedElement)}.");
            Assert.True(list.IsKeyboardFocusWithin);
            Assert.True(IsFullHeadersSection(list.SelectedItem));
            Assert.False(button.IsEnabled);   // listed once; the button that had focus is now disabled
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Opening_PutsFocusOnTheFirstRow_NotOnTheList()
    {
        var vm = MakeVm();
        var (window, list) = Open(vm);
        try
        {
            PumpUntil(() => Keyboard.FocusedElement is ListViewItem);
            var focused = Keyboard.FocusedElement as ListViewItem;
            Assert.True(focused is not null,
                $"Focus should be on a row of the list; it is on {Describe(Keyboard.FocusedElement)}.");
            Assert.Same(vm.Rows[0], focused!.DataContext);
            Assert.Same(focused, list.ItemContainerGenerator.ContainerFromItem(vm.Rows[0]));
            Assert.Same(vm.Rows[0], list.SelectedItem);   // Enter and Ctrl+C copy the row that has focus
        }
        finally { window.Close(); }
    }

    private static string Step(FocusNavigationDirection direction)
    {
        var from = Keyboard.FocusedElement as UIElement;
        Assert.NotNull(from);
        from!.MoveFocus(new TraversalRequest(direction));
        Drain();
        return Keyboard.FocusedElement switch
        {
            ListViewItem => "row",
            Button { Name.Length: > 0 } b => b.Name,
            Button b => b.Content?.ToString() ?? "button",
            var other => Describe(other),
        };
    }

    [StaFact]
    public void Tab_GoesOnceAroundTheWindow_WithTheListAsOneStop()
    {
        var vm = MakeVm();
        var (window, _) = Open(vm);
        try
        {
            PumpUntil(() => Keyboard.FocusedElement is ListViewItem);
            var forward = Enumerable.Range(0, 5).Select(_ => Step(FocusNavigationDirection.Next)).ToArray();
            Assert.Equal(["FullHeadersButton", "CopyRawHeadersButton", "Copy _all", "CloseButton", "row"], forward);
            Assert.Same(vm.Rows[0], (Keyboard.FocusedElement as ListViewItem)?.DataContext);

            var back = Enumerable.Range(0, 5).Select(_ => Step(FocusNavigationDirection.Previous)).ToArray();
            Assert.Equal(["CloseButton", "Copy _all", "CopyRawHeadersButton", "FullHeadersButton", "row"], back);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void FullHeaders_WhileOnAnotherButton_LeavesFocusThere_AndTabBackStillReachesARow()
    {
        var vm = MakeVm();
        var (window, _) = Open(vm);
        try
        {
            var close = Named<Button>(window, "CloseButton");
            Assert.True(close.Focus(), "Could not put keyboard focus on Close.");
            Drain();

            vm.ShowFullHeadersCommand.Execute(null);
            Assert.Contains(vm.Rows, r => IsFullHeadersSection(r));
            Drain();
            Drain();
            Assert.Same(close, Keyboard.FocusedElement);

            // Close, Copy all, Copy raw headers, then the list (Full headers is disabled now).
            var back = Enumerable.Range(0, 3).Select(_ => Step(FocusNavigationDirection.Previous)).ToArray();
            Assert.Equal(["Copy _all", "CopyRawHeadersButton", "row"], back);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void FullHeaders_StraightAfterOpening_MovesFocusToTheSectionRow()
    {
        var vm = MakeVm();
        var (window, _) = Open(vm);
        try
        {
            PumpUntil(() => Keyboard.FocusedElement is ListViewItem);
            Assert.Same(vm.Rows[0], (Keyboard.FocusedElement as ListViewItem)?.DataContext);

            vm.ShowFullHeadersCommand.Execute(null);
            PumpUntil(() => Keyboard.FocusedElement is ListViewItem { DataContext: var r } && IsFullHeadersSection(r));

            var focused = Keyboard.FocusedElement as ListViewItem;
            Assert.True(focused is not null && IsFullHeadersSection(focused.DataContext),
                $"Focus should be on the Full headers section row; it is on {Describe(Keyboard.FocusedElement)}.");
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void FullHeaders_BackOnTheFirstRowAfterMoving_LeavesFocusOnIt()
    {
        var vm = MakeVm();
        var (window, list) = Open(vm);
        try
        {
            var first = vm.Rows[0];
            FocusRow(list, vm.Rows.Single(r => r is { IsHeader: false, Label: "Subject" }));
            FocusRow(list, first);
            Assert.Same(first, (Keyboard.FocusedElement as ListViewItem)?.DataContext);

            vm.ShowFullHeadersCommand.Execute(null);
            Assert.Contains(vm.Rows, r => IsFullHeadersSection(r));
            Drain();
            PumpUntil(() => ReferenceEquals((Keyboard.FocusedElement as ListViewItem)?.DataContext, first)
                            && ReferenceEquals(Keyboard.FocusedElement, list.ItemContainerGenerator.ContainerFromItem(first)));

            var focused = Keyboard.FocusedElement as ListViewItem;
            Assert.True(focused is not null && ReferenceEquals(focused.DataContext, first),
                $"Focus should be back on the first row; it is on {Describe(Keyboard.FocusedElement)}.");
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void FullHeaders_WhileOnARow_LeavesFocusOnThatSameRow()
    {
        var vm = MakeVm();
        var (window, list) = Open(vm);
        try
        {
            var subject = vm.Rows.Single(r => r is { IsHeader: false, Label: "Subject" });
            FocusRow(list, subject);
            Assert.Same(subject, (Keyboard.FocusedElement as ListViewItem)?.DataContext);

            vm.ShowFullHeadersCommand.Execute(null);
            Assert.Contains(vm.Rows, r => IsFullHeadersSection(r));   // the section really was added
            Drain();
            PumpUntil(() => ReferenceEquals((Keyboard.FocusedElement as ListViewItem)?.DataContext, subject));

            // The section arrives as one Reset, which regenerates every row's container: focus has to
            // be put back on the new container for the same row, not left on the discarded one.
            var focused = Keyboard.FocusedElement as ListViewItem;
            Assert.True(focused is not null && ReferenceEquals(focused.DataContext, subject),
                $"Focus should be back on the Subject row; it is on {Describe(Keyboard.FocusedElement)}.");
            Assert.Same(focused, list.ItemContainerGenerator.ContainerFromItem(subject));
        }
        finally { window.Close(); }
    }

    /// <summary>
    /// Shows the window modally, as every caller does, and runs <paramref name="drive"/> inside its loop.
    /// A watchdog closes it after ten seconds and fails the test rather than hanging the run.
    /// Returns whether the window closed by itself before <paramref name="drive"/> finished.
    /// </summary>
    private static bool RunModal(PropertiesWindow window, Action drive)
    {
        window.WindowStyle = WindowStyle.None;
        window.ShowInTaskbar = false;
        var closedByItself = false;
        var driving = true;
        Exception? failure = null;
        var timedOut = false;
        window.Closed += (_, _) => { if (driving) closedByItself = true; };
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        watchdog.Tick += (_, _) =>
        {
            watchdog.Stop();
            timedOut = true;
            if (window.IsVisible) window.Close();
        };
        window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { drive(); }
            catch (Exception ex) { failure = ex; }
            finally
            {
                driving = false;
                if (window.IsVisible) window.Close();
            }
        }), DispatcherPriority.ContextIdle);
        watchdog.Start();
        window.ShowDialog();
        watchdog.Stop();
        if (timedOut) throw new Xunit.Sdk.XunitException("The Properties window was still open after 10 seconds.");
        if (failure != null) throw new Xunit.Sdk.XunitException("Inside the window: " + failure);
        return closedByItself;
    }

    [StaFact]
    public void Escape_ClosesTheWindow()
    {
        var window = new PropertiesWindow(MakeVm());
        var closed = RunModal(window, () =>
        {
            var list = Named<ListView>(window, "PropertiesList");
            list.Focus();
            PumpUntil(() => window.IsActive && list.IsKeyboardFocusWithin);
            Assert.True(window.IsActive && list.IsKeyboardFocusWithin,
                "The Properties window never became active, so the Escape below would go nowhere.");

            // Escape through WPF's input pipeline, where the access-key manager turns it into the
            // IsCancel button's press, the same as a key from the keyboard.
            var target = PresentationSource.FromVisual(window);
            Assert.NotNull(target);
            InputManager.Current.ProcessInput(
                new KeyEventArgs(Keyboard.PrimaryDevice, target!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            InputManager.Current.ProcessInput(
                new KeyEventArgs(Keyboard.PrimaryDevice, target!, 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
            PumpUntil(() => !window.IsVisible);
        });

        Assert.True(closed, "Escape did not close the Properties window.");
    }

    [StaFact]
    public void CloseButton_ClosesTheWindow()
    {
        var window = new PropertiesWindow(MakeVm());
        var closed = RunModal(window, () =>
        {
            var close = Named<Button>(window, "CloseButton");
            Assert.True(close.IsCancel);
            // The automation Invoke runs the button's real click, as a press or a screen reader's
            // default action does, IsCancel handling and all.
            var peer = new ButtonAutomationPeer(close);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            PumpUntil(() => !window.IsVisible);
        });

        Assert.True(closed, "Close did not close the Properties window.");
    }
}
