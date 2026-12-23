using System;
using System.Linq;
using System.Windows.Controls;
using QuickMail.Models;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Carries a message list's selection and focus over when some of its rows are replaced by new objects for
/// the same messages (#1385). WPF drops a replaced row from the selection, and the view model knows only
/// the one selected row, so a selection of several is put back here.
/// </summary>
internal static class ReplacedRows
{
    /// <summary>Notes the list as it is. Run what it returns once the rows have been replaced and the
    /// selected one set.</summary>
    /// <param name="focusSelected">Puts focus on the selected row, if the list lost it.</param>
    public static Action Carry(ListView list, MessageCopyMap copies, Func<bool> focusSelected)
    {
        var selected = list.SelectedItems.OfType<MailMessageSummary>().ToList();
        var hadFocus = list.IsKeyboardFocusWithin;
        return () =>
        {
            if (selected.Count > 1)
            {
                var still = list.SelectedItems.OfType<MailMessageSummary>().ToHashSet();
                foreach (var row in selected.Select(copies.Follow).Where(still.Add))
                    list.SelectedItems.Add(row);
            }
            if (hadFocus && !list.IsKeyboardFocusWithin) focusSelected();
        };
    }
}
