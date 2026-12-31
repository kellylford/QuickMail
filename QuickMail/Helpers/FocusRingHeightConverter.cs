using System;
using System.Globalization;
using System.Windows.Data;

namespace QuickMail.Helpers;

/// <summary>
/// The least height of a check box whose focus ring is drawn at its top and bottom edges without covering its
/// text (#1597), from its font size: one line, and the ring with its halo above and below.
/// </summary>
public sealed class FocusRingHeightConverter : IValueConverter
{
    public static readonly FocusRingHeightConverter Instance = new();

    /// <summary>Segoe UI's line is 1.33 times its font size.</summary>
    private const double LineHeight = 1.35;

    /// <summary>The ring and halo, 4 above and below, and 1 more because WPF's template draws the text a little high.</summary>
    private const double Room = 10;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double size ? Math.Ceiling(size * LineHeight) + Room : 0.0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
