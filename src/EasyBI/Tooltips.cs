using System.Text.RegularExpressions;

namespace EasyBI;

/// <summary>
/// The tooltips of charts: their default content (<see cref="Build"/>), following the visual's
/// <see cref="TooltipSettings"/>. A connector shows the content its host gives it, with the application's changes.
/// </summary>
public static class Tooltips
{
    /// <summary>
    /// The visual types with tooltips (<see cref="VisualTypeDefinition.HasTooltips"/> in <paramref name="types"/>,
    /// EasyBI's types when null): EasyBI's charts.
    /// </summary>
    public static bool Has(VisualType type, VisualTypeCatalog? types = null) => (types ?? VisualTypeCatalog.Default).Get(type).HasTooltips;

    /// <summary>
    /// EasyBI's content for a category (a slice, a step: the last category of a waterfall is its total) and the
    /// hovered series: the category as title; each series with its value, its share of the total if asked, and its
    /// color in <paramref name="theme"/>; the visual's tooltip measures; or the template's text. Null when the visual
    /// shows no tooltips.
    /// </summary>
    public static TooltipContent? Build(VisualDescription visual, BiTheme theme, int category, IReadOnlyList<int> series)
    {
        if (visual is not { Tooltip: { } settings, X: { } axis }) return null;
        if (category < 0 || category >= axis.Categories.Count) return null;

        var items = new List<TooltipItem>();
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["category"] = axis.Categories[category] };
        var hovered = series.Where(i => i >= 0 && i < visual.Series.Count).Distinct().ToList();
        foreach (var index in hovered)
        {
            var source = visual.Series[index];
            var point = source.Points[category];
            var text = Text(point.Value, source.Format);
            // The total of a waterfall is no part of the total
            var percent = point.Value is { } part && source.Points.Where(p => !p.IsTotal).Select(p => p.Value).OfType<double>().Sum() is var total && total != 0
                ? ValueFormatter.Format(part / total, "P1")
                : "";
            fields.TryAdd("series", source.Name);
            fields.TryAdd("value", point.Value is null ? "" : text);
            fields.TryAdd("percent", percent);
            if (settings.ShowPercent && percent.Length > 0) text += $" ({percent})";
            var color = theme.ColorOf(point.Color) ?? (visual.Type.IsCircular() ? theme.ColorAt(category) : theme.ColorOf(source, index));
            items.Add(new TooltipItem(settings.HideSeries ? "" : source.Name, text, color));
        }

        // The measures of the visual and of its tooltip, for the category (and the first series' legend)
        if (visual.Series.ElementAtOrDefault(hovered.FirstOrDefault())?.Points[category].Details is { } details)
        {
            foreach (var (field, value) in settings.Fields.Zip(details, (f, v) => (f, v)))
            {
                var text = Text(value, field.Format);
                fields.TryAdd(field.Caption, text);
                if (field.Name is { } name) fields.TryAdd(name, text);
                if (field.IsShown) items.Add(new TooltipItem(field.Caption, text));
            }
        }

        var content = new TooltipContent(settings.HideCategory ? null : axis.Categories[category], items);
        return string.IsNullOrWhiteSpace(settings.Template) ? content : content with { Text = Fill(settings.Template!, fields) };
    }

    private static string Text(double? value, string? format) => value is { } number ? ValueFormatter.Format(number, format) : "—";

    /// <summary>The fields a template can use for a visual: category, series, value, percent and its measures' names.</summary>
    public static IReadOnlyList<string> Fields(VisualDefinition visual) =>
        ["category", "series", "value", "percent", .. visual.Measures.Concat(visual.Tooltip?.Values ?? []).Select(v => v.Measure).Distinct()];

    // {field} is replaced by its value; an unknown field stays as typed
    private static string Fill(string template, IReadOnlyDictionary<string, string> fields) =>
        FieldPattern.Replace(template, match => fields.TryGetValue(match.Groups[1].Value.Trim(), out var value) ? value : match.Value);

    private static readonly Regex FieldPattern = new(@"\{([^{}]+)\}", RegexOptions.Compiled);
}
