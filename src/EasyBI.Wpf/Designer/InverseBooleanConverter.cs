using System.Globalization;
using System.Windows.Data;

namespace EasyBI.Wpf.Designer;

/// <summary>True for false, false for true: an element enabled while another state is off.</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public static InverseBooleanConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !(bool)value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => !(bool)value;
}
