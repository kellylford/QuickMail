using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.ViewModels;

namespace QuickMail.Tests;

/// <summary>
/// The main window's part as messages leave the list, without a window: the real focus director decides, from where the
/// test says focus is. The window's own part is tested with real keys, in MessagesLeavingInputTests.
/// </summary>
internal sealed class WindowBesideTheList : IFocusSurface
{
    private readonly FocusDirector _director;

    public WindowBesideTheList(MainViewModel vm)
    {
        _director = new FocusDirector("test", this, _ => { });
        vm.MessagesLeaving += leaving =>
        {
            Told.Add(leaving);
            var selected = vm.SelectedMessage;
            var rowGoes = leaving.TakeTheUsersRow(selected, focused: null, isOnTheListItself: selected is null, vm.IsCalendarView);
            var goes = _director.LosesItsPlace(rowGoes, messageGoes: leaving.ClosesPage);
            return () =>
            {
                if (goes) Moves.Add((vm.SelectedMessage, [.. vm.Messages]));
                return !goes ? selected is not null && rowGoes ? NextRow.Selected : NextRow.NotRead
                    : Lands ? NextRow.Read : NextRow.ReadSoon;
            };
        };
    }

    /// <summary>Where focus is. In the list unless the test says otherwise.</summary>
    public Func<Pane> FocusIsIn { get; set; } = () => Pane.List;

    /// <summary>Whether a move reaches the row.</summary>
    public bool Lands { get; set; } = true;

    /// <summary>What the window was told, each time.</summary>
    public List<LeavingMessages> Told { get; } = [];

    /// <summary>The row selected each time focus moved, null for the list itself, and the rows there were then.</summary>
    public List<(MailMessageSummary? To, IReadOnlyList<MailMessageSummary> Rows)> Moves { get; } = [];

    public IEnumerable<string?> WentTo => Moves.Select(move => move.To?.MessageId);

    bool IFocusSurface.IsActive => true;
    Pane IFocusSurface.Where => FocusIsIn();
    bool IFocusSurface.IsAvailable(Pane pane) => true;
    FocusEntry IFocusSurface.Enter(Pane pane, FocusRequest request) => FocusEntry.Landed;
}
