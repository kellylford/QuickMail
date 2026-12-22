// The calendar's Agenda / Day / Week / Month radio buttons, through real RadioButtons and real bindings
// (no window). The buttons bind IsChecked two-way to CalendarViewModel's IsAgendaView, IsDayView,
// IsWeekView and IsMonthView. Checking one must change the view, WPF clearing the others must not, and a
// view chosen another way (the A, D, W and M keys, Go To Date, Enter on a month day) must move the check.

using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Data;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

[Collection("WpfTests")]
public class CalendarViewRadioBindingTests
{
    private static (CalendarViewModel vm, Dictionary<string, RadioButton> radios) Build()
    {
        var vm = new CalendarViewModel(new StubCalendarService { StoredEvents = [] },
            onlineMode: false, showDeclinedEvents: false, showFieldLabels: false);
        var panel = new StackPanel { DataContext = vm };
        var radios = new Dictionary<string, RadioButton>();
        foreach (var flag in new[] { nameof(vm.IsAgendaView), nameof(vm.IsDayView), nameof(vm.IsWeekView), nameof(vm.IsMonthView) })
        {
            var rb = new RadioButton { GroupName = "CalendarView" };
            rb.SetBinding(RadioButton.IsCheckedProperty, new Binding(flag) { Mode = BindingMode.TwoWay });
            panel.Children.Add(rb);
            radios[flag] = rb;
        }
        DoEvents();
        return (vm, radios);
    }

    // Pump the dispatcher so the bindings have attached before the first assertion.
    private static void DoEvents()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new System.Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    [StaFact]
    public void CheckingAButtonChoosesItsViewAndClearsTheOthers()
    {
        var (vm, radios) = Build();
        Assert.True(radios[nameof(vm.IsAgendaView)].IsChecked);

        radios[nameof(vm.IsWeekView)].IsChecked = true;

        Assert.Equal(CalendarViewMode.Week, vm.ViewMode);
        Assert.False(radios[nameof(vm.IsAgendaView)].IsChecked);
        Assert.False(radios[nameof(vm.IsDayView)].IsChecked);
        Assert.False(radios[nameof(vm.IsMonthView)].IsChecked);

        radios[nameof(vm.IsMonthView)].IsChecked = true;
        Assert.Equal(CalendarViewMode.Month, vm.ViewMode);
        Assert.False(radios[nameof(vm.IsWeekView)].IsChecked);
    }

    [StaFact]
    public async Task AViewChosenByKeyMovesTheCheck()
    {
        var (vm, radios) = Build();
        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.ShowDayCommand.Execute(null);
        Assert.True(radios[nameof(vm.IsDayView)].IsChecked);
        Assert.False(radios[nameof(vm.IsAgendaView)].IsChecked);

        vm.ShowMonthCommand.Execute(null);
        Assert.True(radios[nameof(vm.IsMonthView)].IsChecked);
        Assert.False(radios[nameof(vm.IsDayView)].IsChecked);

        // Go To Date from Agenda switches to Day.
        vm.ShowAgendaCommand.Execute(null);
        vm.GoToDate(System.DateTime.Today.AddDays(3));
        Assert.True(radios[nameof(vm.IsDayView)].IsChecked);
        Assert.False(radios[nameof(vm.IsAgendaView)].IsChecked);
    }
}
