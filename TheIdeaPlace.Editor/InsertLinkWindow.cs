using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace TheIdeaPlace.Editor;

/// <summary>
/// The editor's own Insert Link dialog, used when the app has not supplied one
/// (<see cref="EditorControl.LinkDialog"/>): an address, the text to show for it, OK and Cancel.
/// OK is available once the address is one a link can have.
///
/// <para>Built in code, with nothing of its own to announce: each field has a label that names it
/// and gives it an access key, Enter is OK, Escape is Cancel, and the Tab order is the order on
/// screen. It is modal, opened over the window the editor is in.</para>
/// </summary>
internal sealed class InsertLinkWindow : Window
{
    private readonly TextBox _url = new() { MinWidth = 280, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBox _text = new() { Margin = new Thickness(0, 4, 0, 4) };
    private readonly Button _ok = new() { Content = "OK", IsDefault = true, IsEnabled = false, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };

    private EditorLink? _result;

    private InsertLinkWindow(string displayText)
    {
        Title = "Insert Link";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var urlLabel = new Label { Content = "_URL:", Target = _url, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
        var textLabel = new Label { Content = "_Display text:", Target = _text, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
        // A Label's Target gives the field its access key; its name comes from LabeledBy.
        AutomationProperties.SetLabeledBy(_url, urlLabel);
        AutomationProperties.SetLabeledBy(_text, textLabel);
        AutomationProperties.SetAutomationId(_url, "LinkUrlBox");
        AutomationProperties.SetAutomationId(_text, "LinkTextBox");
        AutomationProperties.SetAutomationId(_ok, "LinkOkButton");

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        AutomationProperties.SetAutomationId(cancel, "LinkCancelButton");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);

        var grid = new Grid { Margin = new Thickness(12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int row = 0; row < 3; row++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Place(grid, urlLabel, 0, 0);
        Place(grid, _url, 0, 1);
        Place(grid, textLabel, 1, 0);
        Place(grid, _text, 1, 1);
        Place(grid, buttons, 2, 0);
        Grid.SetColumnSpan(buttons, 2);
        Content = grid;

        // The order on screen: address, text, OK, Cancel.
        KeyboardNavigation.SetTabIndex(_url, 0);
        KeyboardNavigation.SetTabIndex(_text, 1);
        KeyboardNavigation.SetTabIndex(_ok, 2);
        KeyboardNavigation.SetTabIndex(cancel, 3);

        _text.Text = displayText;
        _url.TextChanged += (_, _) => _ok.IsEnabled = EditorLinks.TryNormalize(_url.Text, out _);
        _ok.Click += (_, _) =>
        {
            if (!EditorLinks.TryNormalize(_url.Text, out var url)) return;
            _result = new EditorLink(string.IsNullOrWhiteSpace(_text.Text) ? url : _text.Text.Trim(), url);
            DialogResult = true;
        };
        // Asked for when the window has been shown: at Loaded WPF then gives focus to the first
        // control anyway, which is this one, but the order is not relied on.
        ContentRendered += (_, _) => _url.Focus();
    }

    private static void Place(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    /// <summary>
    /// Asks for a link, over <paramref name="owner"/>. The text to show starts as
    /// <paramref name="displayText"/> (the selection). Null when the dialog was cancelled.
    /// </summary>
    public static EditorLink? Ask(Window? owner, string displayText)
    {
        var window = new InsertLinkWindow(displayText);
        if (owner != null) window.Owner = owner;
        return window.ShowDialog() == true ? window._result : null;
    }
}
