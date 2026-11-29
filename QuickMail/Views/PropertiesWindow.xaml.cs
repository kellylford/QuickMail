using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using QuickMail.Models;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Reusable read-only properties dialog. Accepts a <see cref="PropertiesViewModel"/>
/// built by one of the context builders (MessagePropertiesBuilder, FolderPropertiesBuilder,
/// etc.) and renders all property rows in a single grouped ListView. For a message it also offers
/// Full headers, listed in that same ListView once loaded, and Copy raw headers.
/// </summary>
public partial class PropertiesWindow : Window
{
    private readonly PropertiesViewModel _vm;

    public PropertiesWindow(PropertiesViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        vm.AnnouncementRequested += OnAnnouncement;
        vm.FullHeadersShown += OnFullHeadersShown;
        Closed += (_, _) =>
        {
            vm.AnnouncementRequested -= OnAnnouncement;
            vm.FullHeadersShown -= OnFullHeadersShown;
            vm.Dispose();   // cancels a header fetch still in flight
        };

        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>
    /// Escape closes. Message properties open modelessly (Show, not ShowDialog), and a modeless window
    /// has no DialogResult for IsCancel to set, so Escape has to be wired by hand.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            Close();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Moves focus to the Full headers section's header row once it has been added: the Full headers
    /// button that asked for it is disabled from then on, and focus left on a disabled button is lost.
    /// </summary>
    private void OnFullHeadersShown(FlatRow header)
    {
        PropertiesList.SelectedItem = header;
        PropertiesList.ScrollIntoView(header);
        // The container is generated on the next layout pass, so focus it after that.
        Dispatcher.BeginInvoke(() =>
        {
            if (PropertiesList.ItemContainerGenerator.ContainerFromItem(header) is ListViewItem item)
                item.Focus();
            else
                PropertiesList.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PropertiesList.Focus();
        AccessibilityHelper.Announce(this,
            "Press Enter or Ctrl+C to copy the selected row.",
            category: AnnouncementCategory.Hint);
    }

    private void PropertyList_KeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            || e.Key == Key.Return)
        {
            if (sender is not ListView lv) return;

            var selected = lv.SelectedItems.OfType<FlatRow>().ToList();

            if (selected.Count == 0) return;

            if (selected.Count == 1)
                _vm.CopyRowCommand.Execute(selected[0]);
            else
            {
                var text = string.Join(Environment.NewLine,
                    selected.Select(r => r.IsHeader ? r.Label : $"{r.Label}: {r.Value}"));
                Clipboard.SetText(text);
                AccessibilityHelper.Announce(this,
                    $"{selected.Count} rows copied",
                    category: AnnouncementCategory.Result);
            }

            e.Handled = true;
        }
    }

    private void OnAnnouncement(string text, AnnouncementCategory category) =>
        AccessibilityHelper.Announce(this, text, category: category);
}

/// <summary>
/// Returns Visibility.Collapsed when the bound value is null, Visible otherwise.
/// Used to hide the full-headers status line when there is nothing to say.
/// </summary>
public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
