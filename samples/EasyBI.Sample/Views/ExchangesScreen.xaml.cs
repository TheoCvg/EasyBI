using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Data;

namespace EasyBI.Sample.Views;

/// <summary>What travels between the application and its server.</summary>
public partial class ExchangesScreen : UserControl
{
    public ExchangesScreen() => InitializeComponent();
}

/// <summary>JSON laid out to be read; any other text as it is.</summary>
public sealed class IndentedJsonConverter : IValueConverter
{
    // More would freeze the text box
    private const int MaxLength = 200_000;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static IndentedJsonConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string ?? "";
        try
        {
            using var json = JsonDocument.Parse(text);
            text = JsonSerializer.Serialize(json, Options);
        }
        catch (JsonException)
        {
            // Not JSON
        }
        return text.Length > MaxLength ? text[..MaxLength] + "\n…" : text;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
