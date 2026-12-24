using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace EasyBI;

/// <summary>
/// Report exchange format: readable JSON, independent of the renderer and of the platform. Its JSON schema is published with
/// the documentation (<c>schemas/easybi-v2.json</c>).
/// </summary>
public static class ReportSerializer
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OmitEmpty, OmitKeys } },
    };

    /// <summary>A report and its visuals only mention what they use: no empty list, no empty text.</summary>
    internal static void OmitEmpty(JsonTypeInfo type)
    {
        // Not the lists a constructor takes (the values of a filter), which would read as null
        if (type.Type != typeof(ReportDefinition) && type.Type != typeof(ReportPage) && type.Type != typeof(LayoutNode) && type.Type != typeof(VisualDefinition) && type.Type != typeof(ValueFormat)
            && type.Type != typeof(TooltipSettings) && type.Type != typeof(FieldRef) && type.Type != typeof(ReportColumn)
            && type.Type != typeof(ReportTheme) && type.Type != typeof(ReportThemeColors) && type.Type != typeof(ReportThemeFont)
            && type.Type != typeof(TitleFormat) && type.Type != typeof(AxisFormat) && type.Type != typeof(DataLabelFormat)) return;
        foreach (var property in type.Properties)
        {
            // An empty id or version is not the default one; the members of an empty set say that it is empty
            if (property.Name == "id" && type.Type != typeof(ReportTheme)) continue;
            if (property.Name is "schema" or "pages" or "visuals" or "setMembers") continue;
            if (property.PropertyType == typeof(string)) property.ShouldSerialize = (_, value) => value is not (null or "");
            else if (typeof(System.Collections.IEnumerable).IsAssignableFrom(property.PropertyType))
                property.ShouldSerialize = (_, value) => value is not (null or System.Collections.ICollection { Count: 0 });
        }
    }

    // The keys of columns are worked out from the rest: a file would repeat them, or contradict it
    private static void OmitKeys(JsonTypeInfo type)
    {
        if (type.Type != typeof(FieldRef) && type.Type != typeof(MeasureRef)) return;
        foreach (var key in type.Properties.Where(p => p.Name == "key").ToList()) type.Properties.Remove(key);
    }

    /// <summary>The version of the format of a theme in a file of its own.</summary>
    public const string ThemeSchema = "easybi-theme/v1";

    public static string Serialize(ReportDefinition report) => JsonSerializer.Serialize(report, Options);

    /// <summary>A theme as a file of its own, with its version. Its JSON schema is <c>schemas/easybi-theme.json</c>.</summary>
    public static string SerializeTheme(ReportTheme theme) => WithSchema(theme, ThemeSchema);

    // The version first
    private static string WithSchema<T>(T content, string schema)
    {
        var json = new JsonObject { ["schema"] = schema };
        var properties = JsonSerializer.SerializeToNode(content, Options)!.AsObject();
        foreach (var name in properties.Select(p => p.Key).ToArray())
        {
            var value = properties[name];
            // A node has one parent
            properties.Remove(name);
            json[name] = value;
        }
        return json.ToJsonString(Options);
    }

    /// <exception cref="JsonException">The text is not the JSON of a theme.</exception>
    /// <exception cref="NotSupportedException">The theme has another schema than <see cref="ThemeSchema"/>.</exception>
    public static ReportTheme DeserializeTheme(string json)
    {
        CheckSchema(json, ThemeSchema);
        return JsonSerializer.Deserialize<ReportTheme>(json, Options) ?? throw new JsonException("Empty theme.");
    }

    /// <summary>The version of the format of the configuration of an editor.</summary>
    public const string EditorSchema = "easybi-editor/v1";

    /// <summary>The configuration of an editor as a file of its own, with its version. Its JSON schema is <c>schemas/easybi-editor.json</c>.</summary>
    public static string SerializeEditor(EditorConfiguration editor) => WithSchema(editor, EditorSchema);

    /// <summary>Reads a configuration of an editor; what it does not say is as by default. A missing caption reads as the id of the command.</summary>
    /// <exception cref="JsonException">The text is not the JSON of a configuration, or a command has no id.</exception>
    /// <exception cref="NotSupportedException">The configuration has another schema than <see cref="EditorSchema"/>.</exception>
    public static EditorConfiguration DeserializeEditor(string json)
    {
        CheckSchema(json, EditorSchema);
        var editor = JsonSerializer.Deserialize<EditorConfiguration>(json, Options) ?? throw new JsonException("Empty configuration.");
        // A property written as null has no default value
        return editor with
        {
            Panes = editor.Panes ?? new(),
            VisualTypes = editor.VisualTypes ?? new(),
            Rules = [.. (editor.Rules ?? []).Where(r => r is not null)],
            Commands = [.. (editor.Commands ?? []).Select(c => string.IsNullOrEmpty(c?.Id)
                ? throw new JsonException("A command has an \"id\".")
                : c! with { Caption = c.Caption ?? c.Id })],
        };
    }

    /// <exception cref="JsonException">The text is not the JSON of a report.</exception>
    /// <exception cref="NotSupportedException">The report has another schema than <see cref="ReportDefinition.CurrentSchema"/>.</exception>
    public static ReportDefinition Deserialize(string json)
    {
        CheckSchema(json, ReportDefinition.CurrentSchema);
        return JsonSerializer.Deserialize<ReportDefinition>(json, Options) ?? throw new JsonException("Empty report.");
    }

    // Before reading the rest, which another version may write differently
    private static void CheckSchema(string json, string expected)
    {
        using var document = JsonDocument.Parse(json);
        var schema = document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("schema", out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (schema != expected)
            throw new NotSupportedException(schema is null ? $"No schema (expected: {expected})." : $"Unsupported schema '{schema}' (expected: {expected}).");
    }
}
