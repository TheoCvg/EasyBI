using System.Globalization;
using EasyBI.Sample.Data;

namespace EasyBI.Sample.Reports;

/// <summary>A report of the demo: a subject, with one of EasyBI's features on each page.</summary>
/// <param name="Id">What the backend knows it by.</param>
public sealed record DemoReport(string Id, LocalizedText Title, LocalizedText Description);

/// <summary>
/// The reports of the demo, written in C#: they are data, which the backend gives as an application would give those of its users. Their titles and
/// texts are content: written once, in the language they are asked in.
/// </summary>
public static partial class DemoReports
{
    /// <summary>Those of the menu.</summary>
    public static IReadOnlyList<DemoReport> All { get; } =
    [
        Of("overview"), Of("types"), Of("charts"), Of("calculations"), Of("model"), Of("filters"), Of("look"), Of("layout"),
    ];

    /// <summary>Those that the menu of a visual opens, on the data pointed at (Navigation folder).</summary>
    public static IReadOnlyList<string> Linked { get; } = ["details", "products"];

    private static DemoReport Of(string id) => new(id, App.Localized($"Report_{id}"), App.Localized($"Report_{id}_About"));

    public static ReportDefinition? Create(string id, CultureInfo culture)
    {
        var texts = new Texts(culture);
        return id switch
        {
            "overview" => Overview(texts),
            "types" => Types(texts),
            "charts" => Charts(texts),
            "calculations" => Calculations(texts),
            "model" => Model(texts),
            "filters" => Filters(texts),
            "look" => Look(texts),
            "layout" => Layout(texts),
            "details" => Details(texts),
            "products" => Products(texts),
            _ => null,
        };
    }

    /// <summary>The texts of the reports, in a language.</summary>
    private sealed class Texts(CultureInfo culture)
    {
        public string this[string key] => App.TextResources.GetString(key, culture) ?? throw new KeyNotFoundException($"The demo has no text '{key}'.");
    }

    // --- What the pages are made of ---

    private static readonly FieldRef Month = new("Date", DateGrain.Month);
    private static readonly FieldRef Quarter = new("Date", DateGrain.Quarter);
    private static readonly FieldRef Year = new("Date", DateGrain.Year);
    private static readonly FieldRef Product = new("Product.Name");
    private static readonly FieldRef Category = new("Product.Category");
    private static readonly SortSpec ByRevenue = new("Amount", Descending: true);

    // The sales of the demo end in 2025
    private static readonly FilterSpec In2025 = PeriodFilters.Between("Date", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

    private static VisualDefinition Visual(string id, string title, VisualType type, IReadOnlyList<FieldRef> axis, params MeasureRef[] values) =>
        new() { Id = id, Title = title, Model = "sales", Type = type, Axis = axis, Values = values };

    private static VisualDefinition Text(string id, string text, double size = 14, bool isBold = false) =>
        new() { Id = id, Type = VisualType.Text, Text = new TextContent { Text = text, FontSize = size, IsBold = isBold } };

    // A page of a demo, which says what it shows
    private static ReportPage Page(Texts texts, string key, params VisualDefinition[][] lines) =>
        Page(key, texts[$"Page_{key}"], Text(key + "-about", texts[$"Page_{key}_About"]), lines);

    // A text, then lines of visuals that share the width
    private static ReportPage Page(string id, string title, VisualDefinition heading, VisualDefinition[][] lines) => new()
    {
        Id = id,
        Title = title,
        Visuals = [heading, .. lines.SelectMany(l => l)],
        Layout = new PageLayout
        {
            Bands = [new BandLayout { Items = [new LayoutNode { VisualId = heading.Id, RowSpan = 1 }, .. lines.Select(l => LayoutNode.Row([.. l.Select(v => LayoutNode.Item(v.Id))]))] }],
        },
    };
}
