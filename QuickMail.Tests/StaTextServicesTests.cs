using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// #1560: text services that WPF leaves on as a window's thread ends are turned off by
/// <see cref="StaTextServices"/>. The windows are on a thread of their own, because what is tested is that thread's end.
/// </summary>
[Collection("WpfTests")]
public class StaTextServicesTests
{
    /// <summary>
    /// The collection that sometimes comes just before a shutdown, made to come then. If this finds 0, WPF has
    /// stopped leaving text services on (https://github.com/dotnet/wpf/issues/11785), and StaTextServices can go.
    /// </summary>
    [Fact]
    public void TextServicesLeftOnByACollectedTextBoxAreTurnedOff()
    {
        var (first, second) = EndAWindowThread(collectFirst: true);
        Assert.Equal(1, first);
        Assert.Equal(0, second);
    }

    [Fact]
    public void NothingIsLeftOnWhenNoTextBoxWasCollected()
    {
        var (first, _) = EndAWindowThread(collectFirst: false);
        Assert.Equal(0, first);
    }

    /// <summary>Returns what turning text services off found on the thread, the first time and again.</summary>
    private static (int First, int Second) EndAWindowThread(bool collectFirst)
    {
        WpfTestHost.EnsureApplication();
        var found = (First: -1, Second: -1);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            TestThreadLog.HelperThreadStarting("window with text boxes");
            try
            {
                for (var i = 0; i < 3; i++) ShowAndClose();
                if (collectFirst)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
            catch (Exception ex) { failure = ex; }
            finally { found = (StaTextServices.TurnOff(), StaTextServices.TurnOff()); }
        })
        {
            IsBackground = true,
            Name = "window with text boxes",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "the windows' thread did not end.");
        Assert.Null(failure);
        return found;
    }

    /// <summary>On its own, so that nothing on the caller's stack keeps the text box from being collected.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ShowAndClose()
    {
        var window = new Window { Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false, Content = new TextBox() };
        window.Show();
        // WPF registers the text store after the first layout.
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.Close();
    }
}
