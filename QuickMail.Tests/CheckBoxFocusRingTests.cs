using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.Theming;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The focus ring of a check box or radio button is drawn at the control's own top and bottom edges, so the
/// text needs room inside them, and rows that touch must not be covered by each other's ring (#1597).
/// </summary>
[Collection("WpfTests")]
public class CheckBoxFocusRingTests
{
    [StaTheory]
    [InlineData(typeof(CheckBox), true, 1, false)]
    [InlineData(typeof(CheckBox), true, 1, true)]
    [InlineData(typeof(CheckBox), false, 1, false)]
    [InlineData(typeof(CheckBox), false, 1, true)]
    [InlineData(typeof(CheckBox), false, 2, false)]
    [InlineData(typeof(RadioButton), true, 1, false)]
    [InlineData(typeof(RadioButton), true, 1, true)]
    public void TheRingStaysOffTheText(System.Type type, bool themed, double textScale, bool thick)
    {
        // For its tokens only. The folder doesn't exist, so there are no themes but QuickMail's own.
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.Guid.NewGuid().ToString());
        using var theme = new ThemeService(new ThemeStore(new ProfileContext(folder)))
        { HighContrastProbe = () => false, OsLightModeProbe = () => true, EnableThemedControls = false };
        theme.Initialize(new ConfigModel { AppearanceThemeId = "parchment", AppearanceTextScale = textScale, AppearanceThickFocus = thick });
        var tokens = theme.BuildTokenDictionary(theme.ResolvedTheme);
        var halo = (double)tokens[ThemeKeys.FocusHaloThickness];

        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var control = (ToggleButton)System.Activator.CreateInstance(type)!;
        control.Content = "Typing";
        control.FontSize = (double)tokens[ThemeKeys.FontSizeBase];
        var panel = new StackPanel { Children = { control } };
        if (!themed)
        {
            // A Windows contrast theme takes ThemedControls out, and leaves this.
            panel.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new("pack://application:,,,/QuickMail;component/Styles/AccessibleStyles.xaml") });
        }
        panel.Resources.MergedDictionaries.Add(tokens);
        var window = new Window { Content = panel, Width = 300, Height = 200, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();

            var text = Assert.IsAssignableFrom<FrameworkElement>(FindText(control));
            var top = text.TranslatePoint(new Point(0, 0), control).Y;
            Assert.True(top >= halo - 0.5, $"{top} above the text");
            var below = control.ActualHeight - top - text.ActualHeight;
            Assert.True(below >= halo - 0.5, $"{below} below the text");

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
