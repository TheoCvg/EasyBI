using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// Writes the settings of a visual (<see cref="VisualDefinition.Extensions"/>) as JSON objects rather than as texts holding
/// JSON: <c>{"LiveCharts2":{"scrollable":true}}</c>. A setting that is no JSON object stays a text. The text of an object is
/// read back without its spaces, its characters escaped as <see cref="JsonSerializer"/> does.
/// </summary>
public sealed class ExtensionsJsonConverter : JsonConverter<IReadOnlyDictionary<string, string>>
{
    public override IReadOnlyDictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Extensions are written as an object.");
        var extensions = new Dictionary<string, string>();
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            extensions[entry.Name] = entry.Value.ValueKind switch
            {
                JsonValueKind.String => entry.Value.GetString()!,
                // Without the spaces of the file
                JsonValueKind.Object => JsonSerializer.Serialize(entry.Value),
                _ => throw new JsonException($"The extension '{entry.Name}' is an object or a text."),
            };
        }
        return extensions;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var entry in value)
        {
            if (entry.Value is null) continue;
            writer.WritePropertyName(entry.Key);
            if (ParseObject(entry.Value) is { } settings)
                using (settings) settings.WriteTo(writer);
            else
                writer.WriteStringValue(entry.Value);
        }
        writer.WriteEndObject();
    }

    // Null for what could not be read back as an object inside a report: it stays a text
    private static JsonDocument? ParseObject(string text)
    {
        if (!text.TrimStart().StartsWith("{", StringComparison.Ordinal)) return null;
        JsonDocument? document = null;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
            JsonSerializer.Serialize(document.RootElement);
            return document;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            document?.Dispose();
            return null;
        }
    }
}
