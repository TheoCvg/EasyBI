using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// A visual ready to draw: everything a connector reads, whatever its charting library. It is data only and travels as
/// JSON (<see cref="DataSerializer"/>): the engine describes (<see cref="VisualPipeline.Describe"/>), a client draws.
/// <para>
/// A chart has its axes (<see cref="X"/>, <see cref="Y"/>) and its <see cref="Series"/>; a KPI its <see cref="Values"/>; a
/// gauge, a table, a matrix, a text and an image their own part. A type EasyBI does not know is described as a chart,
/// with the result of its query as a <see cref="Table"/>.
/// </para>
/// </summary>
public sealed record VisualDescription(VisualType Type)
{
    /// <summary>The <see cref="VisualDefinition.Id"/> of the visual.</summary>
    public string Id { get; init; } = "";

    public string Title { get; init; } = "";

    /// <summary>How the title looks, and the line under it; null for the default look.</summary>
    public TitleFormat? TitleFormat { get; init; }

    /// <summary>What the visual is drawn on; null for the page's own look. The host draws it, not the connector.</summary>
    public FrameFormat? Frame { get; init; }

    /// <summary>The model of its data: a selection made in the visual filters the visuals of the same model.</summary>
    public string Model { get; init; } = "";

    /// <summary>The dimensions identifying a category, a row of a table or of a matrix.</summary>
    public IReadOnlyList<FieldRef> Fields { get; init; } = [];

    /// <summary>The dimension identifying a series, or a column of a matrix; null without a legend.</summary>
    public FieldRef? LegendField { get; init; }

    /// <summary>The horizontal axis of a chart (the slices of a pie); null for a visual that is no chart.</summary>
    public AxisDescription? X { get; init; }

    /// <summary>The value axes of a chart: the left one, then the right one when a series uses it.</summary>
    public IReadOnlyList<AxisDescription> Y { get; init; } = [];

    /// <summary>
    /// What the size of the points stands for (<see cref="PointDescription.Size"/>), up to its
    /// <see cref="AxisDescription.Maximum"/>; null when they all have the same. <see cref="ChartFitting.PointSize"/> turns
    /// it into pixels.
    /// </summary>
    public AxisDescription? Size { get; init; }

    /// <summary>The series of a chart, in the order of the palette (<see cref="BiTheme.ColorOf(SeriesDescription, int)"/>).</summary>
    public IReadOnlyList<SeriesDescription> Series { get; init; } = [];

    /// <summary>The legend of a chart; null for a visual that is no chart.</summary>
    public LegendDescription? Legend { get; init; }

    /// <summary>Zones of the value axes to shade.</summary>
    public IReadOnlyList<ChartBand> Bands { get; init; } = [];

    /// <summary>Stacks of bars to frame.</summary>
    public IReadOnlyList<StackOutline> Outlines { get; init; } = [];

    /// <summary>What the tooltips of a chart show (<see cref="Tooltips.Build"/>); null for a visual without tooltips.</summary>
    public TooltipDescription? Tooltip { get; init; }

    /// <summary>The values of a <see cref="VisualType.Kpi"/>.</summary>
    public IReadOnlyList<ValueDescription> Values { get; init; } = [];

    public GaugeDescription? Gauge { get; init; }

    public TableDescription? Table { get; init; }

    public MatrixDescription? Matrix { get; init; }

    public TextContent? Text { get; init; }

    public ImageContent? Image { get; init; }

    /// <summary>
    /// The settings of the visual's type and of each connector (<see cref="VisualDefinition.Extensions"/>): read them with
    /// <c>GetRendererOption</c> and <c>GetTypeOption</c>.
    /// </summary>
    [JsonConverter(typeof(ExtensionsJsonConverter))]
    public IReadOnlyDictionary<string, string>? Options { get; init; }
}

/// <summary>
/// What an axis places: categories side by side, or numbers or dates along a scale. On a horizontal scale, each point
/// tells where it stands (<see cref="PointDescription.X"/>).
/// </summary>
public enum AxisKind { Category, Number, Date }

/// <summary>An axis of a chart.</summary>
public sealed record AxisDescription(AxisKind Kind)
{
    /// <summary>The title of the axis; null for none.</summary>
    public string? Caption { get; init; }

    /// <summary>True for an axis without labels.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsHidden { get; init; }

    /// <summary>Whether the axis draws grid lines across the plot, hidden or not.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasGridLines { get; init; }

    /// <summary>The .NET format of its numbers; null for the default one.</summary>
    public string? Format { get; init; }

    /// <summary>Where the axis starts; null leaves it to the library.</summary>
    public double? Minimum { get; init; }

    /// <summary>Where the axis ends; null leaves it to the library.</summary>
    public double? Maximum { get; init; }

    /// <summary>
    /// For dates, the period each one stands for (a month: its first day), which the labels of the axis name; null for
    /// plain dates. <see cref="ChartFitting.ScaleTicks"/> gives these labels.
    /// </summary>
    public DateGrain? Grain { get; init; }

    /// <summary>
    /// The <see cref="MeasureRef.Key"/> of the measure placing the points of a scatter chart along a horizontal axis
    /// (<see cref="VisualDefinition.X"/>); null when the axis shows the visual's dimensions.
    /// </summary>
    public string? MeasureKey { get; init; }

    /// <summary>
    /// The text of each category: the n-th point of a series is the one of the n-th category, whatever the kind of the
    /// axis (it names the point of a scatter chart, the date of a line).
    /// </summary>
    public IReadOnlyList<string> Categories { get; init; } = [];

    /// <summary>
    /// The value of each dimension (<see cref="VisualDescription.Fields"/>) for each category. The total of a waterfall,
    /// the last category, has none.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<object?>> CategoryValues { get; init; } = [];

    /// <summary>
    /// With several dimensions, the categories as short labels under groups; null for a single one, or when the
    /// categories are not ordered by their outer dimensions.
    /// </summary>
    public CategoryLevels? Levels { get; init; }
}

/// <summary>A series of a chart: a point per category.</summary>
public sealed record SeriesDescription(string Name, IReadOnlyList<PointDescription> Points)
{
    /// <summary>How to draw the series: a cartesian chart mixes bars, lines, areas and points.</summary>
    public VisualType Type { get; init; } = VisualType.Bar;

    /// <summary>The color chosen for the series; null for the palette's. <see cref="BiTheme.ColorOf(SeriesDescription, int)"/> gives it.</summary>
    public ColorRef? Color { get; init; }

    /// <summary>
    /// Where the values of the points (<see cref="PointDescription.Label"/>) are written, never <see cref="DataLabelPosition.Auto"/>;
    /// null when they are not.
    /// </summary>
    public DataLabelPosition? LabelPosition { get; init; }

    /// <summary>The .NET format of its values; null for the default one.</summary>
    public string? Format { get; init; }

    /// <summary>True when the series uses the second value axis, on the right.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SecondaryAxis { get; init; }

    /// <summary>The value of <see cref="VisualDescription.LegendField"/> the series stands for (null without a legend).</summary>
    public object? LegendValue { get; init; }

    /// <summary>The <see cref="MeasureRef.Key"/> of the measure the series shows.</summary>
    public string? MeasureKey { get; init; }

    /// <summary>For the changes of a measure, which way is good (<see cref="ResultColumn.Change"/>); null for other values.</summary>
    public Favorable? Change { get; init; }
}

/// <summary>A point, a bar or a slice: its value, null when it is missing.</summary>
public sealed record PointDescription(double? Value)
{
    /// <summary>
    /// Where the point stands on a horizontal axis of numbers or dates (<see cref="AxisKind"/>); null on categories. A date
    /// is a number of milliseconds since 1970 (<see cref="DatePosition"/>).
    /// </summary>
    public double? X { get; init; }

    /// <summary>The value its size stands for (<see cref="VisualDescription.Size"/>).</summary>
    public double? Size { get; init; }

    /// <summary>Where a bar that does not stand on zero starts: the running total before a step of a waterfall.</summary>
    public double? Start { get; init; }

    /// <summary>The total of a waterfall: it stands for no category, so it cannot be selected.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsTotal { get; init; }

    /// <summary>The value as written on the chart; null without data labels.</summary>
    public string? Label { get; init; }

    /// <summary>The color a conditional format gives it, or the one chosen for its category; null for the color of its series (of its slice).</summary>
    public ColorRef? Color { get; init; }

    /// <summary>The values of the <see cref="TooltipDescription.Fields"/> for the point; null when it has none.</summary>
    public IReadOnlyList<double?>? Details { get; init; }

    /// <summary>Where the bar ends: its start (zero without one) plus its value.</summary>
    [JsonIgnore]
    public double End => (Start ?? 0) + (Value ?? 0);
}

/// <summary>The legend of a chart: where the visual wants it. <see cref="ChartFitting"/> gives its place in the actual room.</summary>
public sealed record LegendDescription(ChartLegend Position);

/// <summary>What the tooltips of a chart show: the settings of the visual, and its other measures.</summary>
public sealed record TooltipDescription
{
    /// <inheritdoc cref="TooltipSettings.HideCategory"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideCategory { get; init; }

    /// <inheritdoc cref="TooltipSettings.HideSeries"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideSeries { get; init; }

    /// <inheritdoc cref="TooltipSettings.ShowPercent"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowPercent { get; init; }

    /// <inheritdoc cref="TooltipSettings.Template"/>
    public string? Template { get; init; }

    /// <summary>The measures whose values the points hold (<see cref="PointDescription.Details"/>, in the same order).</summary>
    public IReadOnlyList<TooltipField> Fields { get; init; } = [];
}

/// <summary>A measure of a tooltip. A template names it by its caption or its <see cref="Name"/>.</summary>
public sealed record TooltipField(string Caption)
{
    public string? Name { get; init; }

    public string? Format { get; init; }

    /// <summary>True for a line of the tooltip; false for a measure that only the template uses.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsShown { get; init; }
}

/// <summary>A value shown on its own, by a KPI or a gauge.</summary>
public sealed record ValueDescription(string Caption, double? Value)
{
    public string? Format { get; init; }

    /// <summary>The look its measure's format gives it; null without a format.</summary>
    public ValueStyle? Style { get; init; }

    /// <summary>For a change, which way is good; null for other values.</summary>
    public Favorable? Change { get; init; }
}

/// <summary>A gauge: its value on a scale from <see cref="Minimum"/> to <see cref="Maximum"/>, and the target marked on it.</summary>
public sealed record GaugeDescription(ValueDescription Value, double Minimum, double Maximum)
{
    public double? Target { get; init; }
}

/// <summary>The rows of a table.</summary>
public sealed record TableDescription(ResultSet Data)
{
    /// <summary>The text of each dimension, by row and column of <see cref="Data"/>; null for the measures.</summary>
    public IReadOnlyList<IReadOnlyList<string?>> Texts { get; init; } = [];

    /// <summary>The look of each value, by row and column of <see cref="Data"/>; null when no measure has a format.</summary>
    public IReadOnlyList<IReadOnlyList<ValueStyle?>>? Styles { get; init; }
}

/// <summary>The cells and totals of a matrix.</summary>
public sealed record MatrixDescription(MatrixData Data)
{
    /// <summary>The look of each cell: <c>Styles[row][column][measure]</c>; null when no measure has a format.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<ValueStyle?>>>? Styles { get; init; }
}

/// <summary>
/// A color of a description, known once the visual is drawn with a theme (<see cref="BiTheme.ColorOf(ColorRef)"/>): a theme color
/// (<see cref="ThemeColors"/>) or <c>#RRGGBB</c>, or the one at <see cref="Ratio"/> on the way <see cref="Toward"/> another
/// (a color scale). In JSON, a string, or <c>{"color":"error","toward":"success","ratio":0.4}</c>.
/// </summary>
[JsonConverter(typeof(ColorRefJsonConverter))]
public sealed record ColorRef(string Color, string? Toward = null, double Ratio = 0)
{
    [return: NotNullIfNotNull(nameof(color))]
    public static implicit operator ColorRef?(string? color) => color is null ? null : new(color);
}

/// <summary>Writes a <see cref="ColorRef"/> as a string, or an object for a color between two others.</summary>
public sealed class ColorRefJsonConverter : JsonConverter<ColorRef>
{
    public override ColorRef Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.String) return new(root.GetString()!);
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("color", out var color) || color.ValueKind != JsonValueKind.String)
            throw new JsonException("A color is written as a string, or {\"color\":...,\"toward\":...,\"ratio\":...}.");
        return new(color.GetString()!,
            root.TryGetProperty("toward", out var toward) && toward.ValueKind == JsonValueKind.String ? toward.GetString() : null,
            root.TryGetProperty("ratio", out var ratio) && ratio.ValueKind == JsonValueKind.Number ? ratio.GetDouble() : 0);
    }

    public override void Write(Utf8JsonWriter writer, ColorRef value, JsonSerializerOptions options)
    {
        if (value.Toward is null)
        {
            writer.WriteStringValue(value.Color);
            return;
        }
        writer.WriteStartObject();
        writer.WriteString("color", value.Color);
        writer.WriteString("toward", value.Toward);
        writer.WriteNumber("ratio", value.Ratio);
        writer.WriteEndObject();
    }
}
