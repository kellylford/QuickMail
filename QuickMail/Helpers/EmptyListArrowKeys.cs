using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace QuickMail.Helpers;

/// <summary>
/// Keeps the plain arrow keys in a list that has no rows, as a native list box does. With nothing to
/// move to, WPF treats the key as directional navigation and moves focus to whatever control is
/// nearest, such as a toolbar button.
/// <para>
/// Set in the shared ListBox and ListView styles, so every list has it. It listens for KeyDown, not
/// PreviewKeyDown, so a view's own handler for the key still comes first.
/// </para>
/// </summary>
public static class EmptyListArrowKeys
{
    public static readonly DependencyProperty StayInListProperty = DependencyProperty.RegisterAttached(
        "StayInList", typeof(bool), typeof(EmptyListArrowKeys), new PropertyMetadata(false, OnStayInListChanged));

    public static bool GetStayInList(DependencyObject element) => (bool)element.GetValue(StayInListProperty);

    public static void SetStayInList(DependencyObject element, bool value) => element.SetValue(StayInListProperty, value);

    private static void OnStayInListChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl list) return;
        // Also turned off and on again when a theme change swaps the shared style.
        list.KeyDown -= OnKeyDown;
        if ((bool)e.NewValue) list.KeyDown += OnKeyDown;
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right
            && Keyboard.Modifiers == ModifierKeys.None
            && sender is ItemsControl { HasItems: false })
        {
            e.Handled = true;
        }
    }
}
