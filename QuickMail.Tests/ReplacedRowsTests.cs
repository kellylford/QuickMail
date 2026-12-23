// A message found in another folder gets a new row object in the old one's place (#1385). WPF drops a
// replaced row from the selection; these check, on a real ListView, that the selection comes back and that
// keyboard focus stays on the row throughout.

using System;
using System.Collections.ObjectModel;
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

[Collection("WpfTests")]
public class ReplacedRowsTests
{
    private static MailMessageSummary Row(int id) =>
        new() { MessageId = id.ToString(System.Globalization.CultureInfo.InvariantCulture), FolderName = "INBOX", Subject = $"Message {id}" };

    [StaTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void TheSelectionAndFocusCarryOver(int selectedCount)
    {
        var rows = new ObservableCollection<MailMessageSummary>(Enumerable.Range(0, 20).Select(Row));
        var list = new ListView { ItemsSource = rows, SelectionMode = SelectionMode.Extended, Height = 200 };
        var window = new Window
        {
            Content = list, Width = 300, Height = 300, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            window.Activate();
            list.UpdateLayout();
            var container = (ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(2);
            Assert.True(container.Focus(), "setup: the row would not take focus.");
            foreach (var row in rows.Skip(2).Take(selectedCount).Where(r => !list.SelectedItems.Contains(r)))
                list.SelectedItems.Add(row);
            var old = rows[2];
            var now = old.CopyAt("Archive", "70");
            var focusLeftTheList = false;
            list.IsKeyboardFocusWithinChanged += (_, _) => focusLeftTheList |= !list.IsKeyboardFocusWithin;

            var finish = ReplacedRows.Carry(list, new MessageCopyMap([(old, now)]), () => throw new InvalidOperationException("Focus left the list."));
            rows[2] = now;
            list.SelectedItem = now;
            finish();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

            Assert.False(focusLeftTheList);
            Assert.Same(container, Keyboard.FocusedElement);
            Assert.Same(now, container.Content);
            Assert.Equal(rows.Skip(2).Take(selectedCount).ToHashSet(), list.SelectedItems.Cast<MailMessageSummary>().ToHashSet());
        }
        finally { window.Close(); }
    }
}
