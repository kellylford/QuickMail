using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The focus ring of a check box or radio button is drawn at the control's own top and bottom edges, so the
/// text needs room inside them, and rows that touch must not be covered by each other's ring (#1597).
/// </summary>
[Collection("WpfTests")]
public class CheckBoxFocusRingTests
{
    /// <summary>How thick the ring and its halo are together, at the ordinary setting.</summary>
    private const double Ring = 4;

    [StaTheory]
    [InlineData(typeof(CheckBox), true, 12)]
    [InlineData(typeof(CheckBox), false, 12)]
    [InlineData(typeof(CheckBox), false, 24)]
    [InlineData(typeof(RadioButton), true, 12)]
    public void TheRingStaysOffTheText(System.Type type, bool themed, double fontSize)
    {
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var control = (ToggleButton)System.Activator.CreateInstance(type)!;
        control.Content = "Typing";
        control.FontSize = fontSize;
        var panel = new StackPanel { Children = { control } };
        if (!themed)
        {
            // A Windows contrast theme takes ThemedControls out, and leaves this.
            panel.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new("pack://application:,,,/QuickMail;component/Styles/AccessibleStyles.xaml") });
        }
        var window = new Window { Content = panel, Width = 300, Height = 200, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();

            var text = Assert.IsAssignableFrom<FrameworkElement>(FindText(control));
            var top = text.TranslatePoint(new Point(0, 0), control).Y;
            Assert.True(top >= Ring - 0.5, $"{top} above the text");
            var below = control.ActualHeight - top - text.ActualHeight;
            Assert.True(below >= Ring - 0.5, $"{below} below the text");

            var ring = (FrameworkElement)((ControlTemplate)((Setter)Assert.Single(control.FocusVisualStyle.Setters)).Value).LoadContent();
            Assert.Equal(0, ring.Margin.Top);
            Assert.Equal(0, ring.Margin.Bottom);
        }
        finally { window.Close(); }
    }

    private static DependencyObject? FindText(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock or AccessText) return child;
            if (FindText(child) is { } found) return found;
        }
        return null;
    }
}
