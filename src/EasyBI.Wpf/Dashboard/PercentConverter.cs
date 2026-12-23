using System.Globalization;
using System.Windows.Data;

namespace EasyBI.Wpf.Dashboard;

/// <summary>A scale as a percentage, in the format of EasyBI's values rather than of the binding.</summary>
internal sealed class PercentConverter : IValueConverter
{
    public static PercentConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double scale ? scale.ToString("P0", EasyBILocalization.FormatCulture) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
