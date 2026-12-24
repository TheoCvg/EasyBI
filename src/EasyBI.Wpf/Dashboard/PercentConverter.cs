using System.Globalization;
using System.Windows.Data;

namespace EasyBI.Wpf.Dashboard;

/// <summary>A scale as a percentage, in the format of EasyBI's values rather than of the binding. The other values only tell when the language changes.</summary>
internal sealed class PercentConverter : IMultiValueConverter
{
    public static PercentConverter Instance { get; } = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [double scale, ..] ? scale.ToString("P0", EasyBILocalization.FormatCulture) : "";

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
