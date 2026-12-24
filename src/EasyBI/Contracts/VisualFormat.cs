using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// The look of a visual (the Format tab of the editor): its title, its frame and, for a chart, its axes, its data labels and its
/// colors. Everything is optional: what is null is the report theme's (<see cref="ReportTheme"/>), else EasyBI's look. A color is one of the theme's (<see cref="ThemeColors"/>), which
/// follows light and dark themes, or <c>#RRGGBB</c>. The look of the values themselves is the measure's
/// (<see cref="MeasureRef.Format"/>).
/// </summary>
public sealed record VisualFormat
{
    /// <summary>How the title looks.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TitleFormat? Title { get; init; }

    /// <summary>The background, the border and the corners of the visual.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FrameFormat? Frame { get; init; }

    /// <summary>The horizontal axis of a chart.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AxisFormat? XAxis { get; init; }

    /// <summary>The value axis of a chart, on the left.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AxisFormat? YAxis { get; init; }

    /// <summary>The second value axis of a chart, on the right.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AxisFormat? SecondaryAxis { get; init; }

    /// <summary>The values written on a chart; null for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DataLabelFormat? DataLabels { get; init; }

    /// <summary>The colors chosen for values of the legend, categories or measures; the others take those of the palette.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DataColor>? Colors { get; init; }

    /// <summary>The format without the parts that say nothing; null when none is left.</summary>
    public VisualFormat? Simplified()
    {
        var format = new VisualFormat
        {
            Title = Title == new TitleFormat() ? null : Title,
            Frame = Frame == new FrameFormat() ? null : Frame,
            XAxis = XAxis == new AxisFormat() ? null : XAxis,
            YAxis = YAxis == new AxisFormat() ? null : YAxis,
            SecondaryAxis = SecondaryAxis == new AxisFormat() ? null : SecondaryAxis,
            DataLabels = DataLabels == new DataLabelFormat() ? null : DataLabels,
            Colors = Colors is { Count: 0 } ? null : Colors,
        };
        return format == new VisualFormat() ? null : format;
    }

    /// <summary>This format completed by another one: each setting it leaves out is taken there.</summary>
    public VisualFormat Over(VisualFormat? defaults)
    {
        if (defaults is null) return this;
        return new VisualFormat
        {
            Title = Merge(Title, defaults.Title, (own, other) => new()
            {
                Subtitle = own.Subtitle ?? other.Subtitle,
                FontSize = own.FontSize ?? other.FontSize,
                Alignment = own.Alignment ?? other.Alignment,
                Color = own.Color ?? other.Color,
            }),
            Frame = Merge(Frame, defaults.Frame, (own, other) => new()
            {
                Background = own.Background ?? other.Background,
                BorderColor = own.BorderColor ?? other.BorderColor,
                BorderWidth = own.BorderWidth ?? other.BorderWidth,
                CornerRadius = own.CornerRadius ?? other.CornerRadius,
            }),
            XAxis = Merge(XAxis, defaults.XAxis, Axis),
            YAxis = Merge(YAxis, defaults.YAxis, Axis),
            SecondaryAxis = Merge(SecondaryAxis, defaults.SecondaryAxis, Axis),
            DataLabels = Merge(DataLabels, defaults.DataLabels, (own, other) => new()
            {
                IsShown = own.IsShown ?? other.IsShown,
                Position = own.Position ?? other.Position,
                NumberFormat = own.NumberFormat ?? other.NumberFormat,
            }),
            // The color of a value chosen here covers those given to it there, for one measure or for all
            Colors = Merge(Colors, defaults.Colors, (own, other) =>
                [.. own, .. other.Where(c => c is not null && !own.Any(o => o?.Field == c.Field && o.Value == c.Value && (o.Measure is null || o.Measure == c.Measure)))]),
        };

        static T? Merge<T>(T? own, T? other, Func<T, T, T> merge) where T : class => own is null ? other : other is null ? own : merge(own, other);

        static AxisFormat Axis(AxisFormat own, AxisFormat other) => new()
        {
            IsHidden = own.IsHidden ?? other.IsHidden,
            HideTitle = own.HideTitle ?? other.HideTitle,
            Title = own.Title ?? other.Title,
            Minimum = own.Minimum ?? other.Minimum,
            Maximum = own.Maximum ?? other.Maximum,
            NumberFormat = own.NumberFormat ?? other.NumberFormat,
            ShowGridLines = own.ShowGridLines ?? other.ShowGridLines,
        };
    }
}

/// <summary>How the title of a visual looks, and the line under it.</summary>
public sealed record TitleFormat
{
    /// <summary>A line under the title, which can show variables of the report as the title does; null or empty for none.</summary>
    public string? Subtitle { get; init; }

    /// <summary>The size of the title, in device-independent pixels.</summary>
    public double? FontSize { get; init; }

    /// <summary>Where the title and its subtitle stand; on the left by default.</summary>
    public TextAlign? Alignment { get; init; }

    public string? Color { get; init; }
}

/// <summary>What a visual is drawn on.</summary>
public sealed record FrameFormat
{
    public string? Background { get; init; }

    public string? BorderColor { get; init; }

    /// <summary>The width of the border, in device-independent pixels; 0 for no border.</summary>
    public double? BorderWidth { get; init; }

    /// <summary>The rounding of the corners, in device-independent pixels.</summary>
    public double? CornerRadius { get; init; }
}

/// <summary>An axis of a chart.</summary>
public sealed record AxisFormat
{
    /// <summary>Hides the labels and the title of the axis: the plot takes their room. Its grid lines are a setting of their own.</summary>
    public bool? IsHidden { get; init; }

    /// <summary>Hides the title only.</summary>
    public bool? HideTitle { get; init; }

    /// <summary>The title of the axis; null or empty for its fields' names on the horizontal axis, and for none on a value axis.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// Where an axis of numbers starts; null leaves it to the chart. Bounds that contradict each other are ignored, as they are on
    /// an axis of categories or dates.
    /// </summary>
    public double? Minimum { get; init; }

    /// <summary>Where an axis of numbers ends; null leaves it to the chart.</summary>
    public double? Maximum { get; init; }

    /// <summary>The .NET format of the numbers of the axis (<c>#,##0,K</c>); null for the one of its values.</summary>
    public string? NumberFormat { get; init; }

    /// <summary>Whether the axis draws grid lines; null for the default: those of the left value axis only.</summary>
    public bool? ShowGridLines { get; init; }
}

/// <summary>Where the value of a bar, a point or a slice is written.</summary>
public enum DataLabelPosition
{
    /// <summary>Where it reads best: past the end of a bar, inside the bars of a stack and the slices, above a point.</summary>
    Auto,

    /// <summary>Past the end of a bar, above a point, around a pie. Inside the bars of a stack, where the next one starts.</summary>
    OutsideEnd,

    /// <summary>In the bar, at its end; under a point.</summary>
    InsideEnd,

    /// <summary>In the middle of the bar or the slice, on the point.</summary>
    Center,

    /// <summary>In the bar, where it starts; under a point.</summary>
    InsideBase,
}

/// <summary>The values written on a chart. A connector leaves out those that would cover each other.</summary>
public sealed record DataLabelFormat
{
    /// <summary>Whether the values are written; they are not unless it is true.</summary>
    public bool? IsShown { get; init; }

    /// <summary>Where they are written; <see cref="DataLabelPosition.Auto"/> by default.</summary>
    public DataLabelPosition? Position { get; init; }

    /// <summary>The .NET format of the values; null for the one of their measure.</summary>
    public string? NumberFormat { get; init; }
}

/// <summary>
/// The color of a value of a dimension (a series of the legend, a category), wherever the sort and the filters put it, or of a
/// measure.
/// </summary>
/// <param name="Field">The <see cref="FieldRef.Key"/> of the dimension, or the <see cref="MeasureRef.Key"/> of the measure.</param>
/// <param name="Color">A color of the theme (<see cref="ThemeColors"/>) or <c>#RRGGBB</c>.</param>
public sealed record DataColor(string Field, string Color)
{
    /// <summary>The value of the dimension as an invariant text, empty for a missing one; null for a measure.</summary>
    public string? Value { get; init; }

    /// <summary>
    /// With several measures split by a legend, the <see cref="MeasureRef.Key"/> of the one the color is for; null for all of them.
    /// </summary>
    public string? Measure { get; init; }

    /// <summary>
    /// Whether the categories of a visual have colors of their own: those of a single dimension whose points belong to one series,
    /// but for a waterfall, whose colors are the direction of its steps.
    /// </summary>
    public static bool ColorsCategories(VisualDefinition visual) =>
        visual is { Axis.Count: 1, Legend: null, Values.Count: 1 } && visual.Type != VisualType.Waterfall;
}
