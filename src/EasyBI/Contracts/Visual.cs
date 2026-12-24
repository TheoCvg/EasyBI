using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// What a visual shows: one of EasyBI's types, or a type an application declares, identified by its <see cref="Id"/>.
/// <see cref="Text"/> and <see cref="Image"/> carry their own content (<see cref="VisualDefinition.Text"/>,
/// <see cref="VisualDefinition.Image"/>) and query no model. The cartesian types (<see cref="Bar"/>,
/// <see cref="StackedBar"/>, <see cref="Line"/>, <see cref="Area"/>, <see cref="Scatter"/>) can be mixed in one chart, one
/// per measure (<see cref="MeasureRef.SeriesType"/>). A <see cref="Matrix"/> crosses its axis (rows) with its legend
/// (columns), with totals. A <see cref="Pie"/> is a full disc, a <see cref="Donut"/> a ring with the total in its center.
/// A <see cref="Gauge"/> shows one value on an arc between a minimum and a maximum, with an optional target
/// (<see cref="VisualDefinition.Gauge"/>). A <see cref="Waterfall"/> stacks each category's value on the running total,
/// up or down, and ends with the total. A <see cref="Variable"/> shows a variable of the report
/// (<see cref="VisualDefinition.Variable"/>) and lets the end user change it.
/// </summary>
[JsonConverter(typeof(VisualTypeJsonConverter))]
public sealed record VisualType
{
    public VisualType(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("A visual type needs an identifier.", nameof(id));
        Id = id;
    }

    /// <summary>What identifies the type, in code and in the report's JSON.</summary>
    public string Id { get; }

    public static VisualType Bar { get; } = new("Bar");
    public static VisualType Line { get; } = new("Line");
    public static VisualType Pie { get; } = new("Pie");
    public static VisualType Kpi { get; } = new("Kpi");
    public static VisualType Table { get; } = new("Table");
    public static VisualType Text { get; } = new("Text");
    public static VisualType Image { get; } = new("Image");
    public static VisualType Area { get; } = new("Area");
    public static VisualType Scatter { get; } = new("Scatter");
    public static VisualType StackedBar { get; } = new("StackedBar");
    public static VisualType Matrix { get; } = new("Matrix");
    public static VisualType Donut { get; } = new("Donut");
    public static VisualType Gauge { get; } = new("Gauge");
    public static VisualType Waterfall { get; } = new("Waterfall");
    public static VisualType Variable { get; } = new("Variable");

    /// <summary>EasyBI's own types.</summary>
    public static IReadOnlyList<VisualType> BuiltIn { get; } =
        [Bar, Line, Pie, Kpi, Table, Text, Image, Area, Scatter, StackedBar, Matrix, Donut, Gauge, Waterfall, Variable];

    public bool IsBuiltIn => BuiltIn.Contains(this);

    /// <summary>The type with this id: EasyBI's own whatever the case, otherwise a declared one.</summary>
    public static VisualType Parse(string id) =>
        BuiltIn.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? new VisualType(id);

    public override string ToString() => Id;
}

/// <summary>Writes a <see cref="VisualType"/> as its id.</summary>
public sealed class VisualTypeJsonConverter : JsonConverter<VisualType>
{
    public override VisualType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && reader.GetString() is { Length: > 0 } id
            ? VisualType.Parse(id)
            : throw new JsonException("A visual type is written as a non-empty string.");

    public override void Write(Utf8JsonWriter writer, VisualType value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Id);
}

/// <summary>
/// The scale of a <see cref="VisualType.Gauge"/>: its <see cref="Minimum"/> (null: 0), its <see cref="Maximum"/> (null: a
/// round number a little above the value and the target) and a <see cref="Target"/> marked on the arc.
/// </summary>
public sealed record GaugeSettings
{
    public double? Minimum { get; init; }

    public double? Maximum { get; init; }

    public double? Target { get; init; }
}

/// <summary>How the horizontal axis of a chart places the values of its dimension.</summary>
public enum AxisScale
{
    /// <summary>Along a scale of time for lines and areas showing dates in order; otherwise as categories.</summary>
    Auto,

    /// <summary>Side by side, in the order of the visual's sort, each with its label.</summary>
    Categories,

    /// <summary>
    /// Along a scale of dates or numbers, in their order whatever the sort: the place of a missing month stays empty. An axis made of
    /// several dimensions or of texts, or holding an empty value, keeps its categories.
    /// </summary>
    Continuous,
}

/// <summary>
/// Definition of a visual, independent of any charting library.
/// This is what the user builds in the designer and what is saved as JSON.
/// </summary>
public sealed record VisualDefinition
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Title { get; init; } = "";

    /// <summary>
    /// Name of the queried semantic model; empty for a <see cref="VisualType.Text"/>, <see cref="VisualType.Image"/> or
    /// <see cref="VisualType.Variable"/> visual.
    /// </summary>
    public string Model { get; init; } = "";

    /// <summary>
    /// Type of the visual. For a cartesian chart, it is also the type of the measures that do not set their own
    /// <see cref="MeasureRef.SeriesType"/>.
    /// </summary>
    public VisualType Type { get; init; } = VisualType.Bar;

    /// <summary>Categories (X axis of a chart, rows of a table).</summary>
    public IReadOnlyList<FieldRef> Axis { get; init; } = [];

    /// <summary>Dimension that splits the values into several series.</summary>
    public FieldRef? Legend { get; init; }

    public IReadOnlyList<MeasureRef> Values { get; init; } = [];

    /// <summary>
    /// The measure placing the points of a <see cref="VisualType.Scatter"/> horizontally, <see cref="Values"/> placing them
    /// vertically: each value of the axis and the legend is then a point. Null: the points stand on the categories.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MeasureRef? X { get; init; }

    /// <summary>The measure giving the size of the points of a <see cref="VisualType.Scatter"/>; null for points of one size.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MeasureRef? Size { get; init; }

    /// <summary>Whether the horizontal axis places categories side by side or along a scale of dates or numbers.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public AxisScale AxisScale { get; init; }

    /// <summary>Every measure the visual draws: its <see cref="Values"/>, <see cref="X"/> and <see cref="Size"/> (not those of its tooltips).</summary>
    [JsonIgnore]
    public IEnumerable<MeasureRef> Measures => Values.Concat(new[] { X, Size }.OfType<MeasureRef>());

    public IReadOnlyList<FilterSpec> Filters { get; init; } = [];

    public SortSpec? Sort { get; init; }

    public int? Top { get; init; }

    /// <summary>A number parameter of the report (<see cref="ReportVariable"/>) giving <see cref="Top"/>; null for <see cref="Top"/> itself.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TopVariable { get; init; }

    /// <summary>Content of a <see cref="VisualType.Text"/> visual.</summary>
    public TextContent? Text { get; init; }

    /// <summary>Content of a <see cref="VisualType.Image"/> visual.</summary>
    public ImageContent? Image { get; init; }

    /// <summary>The name of the report's variable a <see cref="VisualType.Variable"/> visual shows.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Variable { get; init; }

    /// <summary>Where the legend of a chart goes; <see cref="ChartLegend.Auto"/> (the default) follows the chart's size.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ChartLegend LegendPosition { get; init; }

    /// <summary>What the tooltips of a chart show; null for the defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TooltipSettings? Tooltip { get; init; }

    /// <summary>The scale and the target of a <see cref="VisualType.Gauge"/>; null for the other types or the defaults.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GaugeSettings? Gauge { get; init; }

    /// <summary>The look of the visual: title, frame, axes, data labels, colors; null for EasyBI's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VisualFormat? Format { get; init; }

    /// <summary>
    /// Whether the visual stays as it is in the editor: not changed, moved by the user or removed. Its data still filters, and is still explored.
    /// It keeps users from changing it by mistake, not who writes the report's file.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsLocked { get; init; }

    /// <summary>
    /// Settings the contract does not know, by owner: a renderer (its options, under its name), a visual type, the
    /// application. Each one is the text of a JSON object, written as an object in the report.
    /// </summary>
    [JsonConverter(typeof(ExtensionsJsonConverter))]
    public IReadOnlyDictionary<string, string>? Extensions { get; init; }
}

/// <summary>Report filter: applies to every visual querying the model <paramref name="Model"/>.</summary>
public sealed record ReportFilter(string Model, FilterSpec Filter)
{
    /// <summary>A filter on a column that keeps every row until someone fills it in: "all except" nothing.</summary>
    public static ReportFilter Empty(string model, string field) => new(model, new FilterSpec(field, FilterOperator.NotIn, []));

    /// <summary>Whether the filter keeps every row, as an <see cref="Empty"/> one: it has its place in the report, and queries go without it.</summary>
    [JsonIgnore]
    public bool IsEmpty => Filter is { Operator: FilterOperator.NotIn, Values.Count: 0 };

    /// <summary>Readers of the report see the filter but do not change it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsLocked { get; init; }

    /// <summary>
    /// Readers of the report do not see the filter, which applies. It hides nothing from who can read the report's file or its data: what a user
    /// must not know is filtered in the model, or on the server.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsHidden { get; init; }
}

/// <summary>
/// A page of a report: its visuals, what filters them and where they go. The measures, the columns, the variables and the hierarchies are
/// those of the report, for all its pages.
/// </summary>
public sealed record ReportPage
{
    /// <summary>Identifies the page in its report.</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>What its tab shows.</summary>
    public string Title { get; init; } = "";

    /// <summary>The visuals; their ids are unique in the report.</summary>
    public IReadOnlyList<VisualDefinition> Visuals { get; init; } = [];

    /// <summary>The filters of this page only, added to those of the report (<see cref="ReportDefinition.Filters"/>).</summary>
    public IReadOnlyList<ReportFilter> Filters { get; init; } = [];

    /// <summary>The arrangement of the visuals, in a grid or free; null places them two per line.</summary>
    public PageLayout? Layout { get; init; }
}

/// <summary>A report = a set of visuals and global filters. The schema is versioned.</summary>
public sealed record ReportDefinition
{
    public const string CurrentSchema = "easybi/v2";

    public string Schema { get; init; } = CurrentSchema;

    public string Title { get; init; } = "";

    /// <summary>The pages, in the order of their tabs.</summary>
    public IReadOnlyList<ReportPage> Pages { get; init; } = [];

    /// <summary>The visuals of every page.</summary>
    [JsonIgnore]
    public IReadOnlyList<VisualDefinition> Visuals => [.. Pages.SelectMany(p => p.Visuals)];

    /// <summary>The filters of all the pages (slicers), applied to every visual of the same model.</summary>
    public IReadOnlyList<ReportFilter> Filters { get; init; } = [];

    /// <summary>Measures the end user defined with a formula; any visual of their model can show them.</summary>
    public IReadOnlyList<CalculatedMeasure> Measures { get; init; } = [];

    /// <summary>The parameters and sets of values the visuals use, with their current values (see <see cref="ReportVariable"/>).</summary>
    public IReadOnlyList<ReportVariable> Variables { get; init; } = [];

    /// <summary>The columns the end user made from those of the models: groups, bins, formulas (see <see cref="ReportColumn"/>).</summary>
    public IReadOnlyList<ReportColumn> Columns { get; init; } = [];

    /// <summary>The hierarchies the end user built (see <see cref="ReportHierarchy"/>).</summary>
    public IReadOnlyList<ReportHierarchy> Hierarchies { get; init; } = [];

    /// <summary>The periods of comparison the end user named (see <see cref="ReportComparisonPeriod"/>).</summary>
    public IReadOnlyList<ReportComparisonPeriod> ComparisonPeriods { get; init; } = [];

    /// <summary>What comparisons show, as the end user wrote it (see <see cref="ReportComparisonOutput"/>).</summary>
    public IReadOnlyList<ReportComparisonOutput> ComparisonOutputs { get; init; } = [];

    /// <summary>The look of the report: its colors, its font and the default look of its visuals; null for the application's.</summary>
    public ReportTheme? Theme { get; init; }
}

/// <summary>
/// A measure the end user defines with a formula over the fields of a model, such as <c>[Margin] / [Amount]</c> or
/// <c>SUM([Amount]; [Region] = "North")</c>: brackets hold field names, the operators are + - * / with parentheses and
/// numbers (with a decimal point). A measure on its own is aggregated as the model declares it; aggregation functions
/// (SUM, AVERAGE, MIN, MAX, COUNT, DISTINCTCOUNT) read measures and dimensions row by row, optionally on the rows
/// matching a condition. The formula is computed for each group; a division by zero gives an empty value. Visuals
/// reference it by <see cref="Name"/>, like a field of the model. The fields of a related model have its name in front:
/// <c>[Amount] / [budgets.Amount]</c>. See <c>MeasureFormula</c>.
/// <para>
/// A measure named like a measure of its model redefines it in the report: its formula replaces the model's (where the
/// measure's own name still means the model's definition), and an empty <see cref="Caption"/> keeps the model's caption.
/// A formula that is only the measure itself, such as <c>[Amount]</c> for <c>Amount</c>, keeps the model's computation
/// and the aggregation chosen by each visual, and only changes the caption and the format.
/// </para>
/// </summary>
public sealed record CalculatedMeasure
{
    public string Name { get; init; } = "";

    public string Caption { get; init; } = "";

    public string Model { get; init; } = "";

    public string Formula { get; init; } = "";

    /// <summary>.NET format of the values ("P1", "N0"...); null for the default number format.</summary>
    public string? Format { get; init; }
}
