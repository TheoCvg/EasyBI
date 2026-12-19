using System.Text.Json;

namespace EasyBI.Wpf.Dashboard;

/// <summary>
/// What a <see cref="DashboardView"/> saves: the report (the visuals and filters, in the <c>easybi/v2</c> format)
/// next to the WPF arrangement of its visuals.
/// </summary>
public sealed record DashboardDocument
{
    public const string CurrentSchema = "easybi-dashboard/v2";

    public string Schema { get; init; } = CurrentSchema;

    public ReportDefinition Report { get; init; } = new();

    /// <summary>Arrangement of the visuals; null lets the dashboard place them.</summary>
    public DashboardLayoutDefinition? Layout { get; init; }
}

/// <summary>JSON of a <see cref="DashboardDocument"/>, with the same conventions as <see cref="ReportSerializer"/>.</summary>
public static class DashboardSerializer
{
    public static string Serialize(DashboardDocument document) => JsonSerializer.Serialize(document, ReportSerializer.Options);

    /// <summary>Reads a dashboard document, or a plain report (which then gets a default layout).</summary>
    public static DashboardDocument Deserialize(string json)
    {
        ReportDefinition? report = null;
        using (var parsed = JsonDocument.Parse(json))
        {
            var schema = parsed.RootElement.ValueKind == JsonValueKind.Object && parsed.RootElement.TryGetProperty("schema", out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            // A plain report, whatever its version: it says itself whether it can be read
            if (schema?.StartsWith("easybi/", StringComparison.Ordinal) == true)
                return new DashboardDocument { Report = ReportSerializer.Deserialize(json) };
            // Before reading the rest, which another version may write differently
            if (schema != DashboardDocument.CurrentSchema)
                throw new NotSupportedException($"Unsupported schema '{schema}' (expected: {DashboardDocument.CurrentSchema}).");
            // The report keeps its own versioning
            if (parsed.RootElement.TryGetProperty("report", out var content)) report = ReportSerializer.Deserialize(content.GetRawText());
        }

        var document = JsonSerializer.Deserialize<DashboardDocument>(json, ReportSerializer.Options)
            ?? throw new JsonException("Empty dashboard.");
        return document with { Report = report ?? new() };
    }
}
