using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace EasyBI.Wpf.Editor;

/// <summary>Shows a pane of an editor unless the application left it out (<see cref="PaneState.Absent"/>).</summary>
public sealed class PaneVisibilityConverter : IValueConverter
{
    public static PaneVisibilityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PaneState.Absent ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

internal static class PaneStates
{
    /// <summary>
    /// Opens or folds the panes as the application says, when it says otherwise than before: what the user did with the others, or the application
    /// with the properties of the editor, stays.
    /// </summary>
    public static void Apply(DependencyObject editor, EditorPanes before, EditorPanes after, DependencyProperty filters, DependencyProperty visualizations, DependencyProperty data)
    {
        Set(filters, before.Filters, after.Filters);
        Set(visualizations, before.Visualizations, after.Visualizations);
        Set(data, before.Data, after.Data);

        void Set(DependencyProperty isOpen, PaneState old, PaneState state)
        {
            if (state != old && state != PaneState.Absent) editor.SetCurrentValue(isOpen, state == PaneState.Open);
        }
    }
}
