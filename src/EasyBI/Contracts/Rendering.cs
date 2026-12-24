using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// Colors and font shared by all renderers. Colors are hexadecimal #RRGGBB or #AARRGGBB strings: the series palette, and the colors of
/// the chart's text, axes, grid lines and background. A null color lets the renderer use its own default.
/// </summary>
public sealed record BiTheme(IReadOnlyList<string> Palette)
{
    /// <summary>Text of legends, titles and tooltips.</summary>
    public string? Foreground { get; init; }

    /// <summary>Axis labels and other secondary text.</summary>
    public string? MutedForeground { get; init; }

    /// <summary>Grid lines and axis lines.</summary>
    public string? GridLine { get; init; }

    /// <summary>What the chart is drawn on (tooltips, slice borders).</summary>
    public string? Background { get; init; }

    /// <summary>The theme's colors for good, warning and bad values (conditional formats); null keeps EasyBI's.</summary>
    public string? Success { get; init; }

    public string? Warning { get; init; }

    public string? Error { get; init; }

    /// <summary>The font of the texts, or several separated by commas (the first one installed is used); null for the renderer's own.</summary>
    public string? FontFamily { get; init; }

    /// <summary>The size of plain texts; null for <see cref="ReportTheme.DefaultFontSize"/>. <see cref="Sized"/> gives that of the others.</summary>
    public double? FontSize { get; init; }

    /// <summary>How much larger than usual the texts are.</summary>
    [JsonIgnore]
    public double FontScale => (FontSize ?? ReportTheme.DefaultFontSize) / ReportTheme.DefaultFontSize;

    /// <summary>The size in this theme of a text that is <paramref name="size"/> with plain texts at <see cref="ReportTheme.DefaultFontSize"/>.</summary>
    public double Sized(double size) => size * FontScale;

    /// <summary>
    /// The color a format names: a theme color (<see cref="ThemeColors"/>) or <c>#RRGGBB</c> as is; null for no color.
    /// </summary>
    public string? Resolve(string? color) => color switch
    {
        null or "" => null,
        ThemeColors.Accent => ColorAt(0),
        ThemeColors.Success => Success ?? "#2BA37B",
        ThemeColors.Warning => Warning ?? "#D97706",
        ThemeColors.Error => Error ?? "#D64550",
        ThemeColors.Muted => MutedForeground ?? "#6B7280",
        _ => ThemeColors.SeriesIndex(color) is { } index ? ColorAt(index) : color,
    };

    /// <summary>The color of a series, by its place in the chart: the one chosen for it, else the palette's.</summary>
    public string ColorOf(SeriesDescription series, int index) => ColorOf(series.Color) ?? ColorAt(index);

    /// <summary>A color that reads on a background, as <c>#RRGGBB</c> or <c>#AARRGGBB</c>: white on a dark one, almost black on a light one.</summary>
    public static string TextOn(string background)
    {
        var rgb = Convert.ToInt32(background.Substring(background.Length - 6), 16);
        var brightness = (0.299 * (rgb >> 16 & 0xFF)) + (0.587 * (rgb >> 8 & 0xFF)) + (0.114 * (rgb & 0xFF));
        return brightness > 160 ? "#1F2937" : "#FFFFFF";
    }

    /// <summary>A color of a description in this theme, as #RRGGBB; null for no color.</summary>
    public string? ColorOf(ColorRef? color) => color is null ? null
        : color.Toward is null ? Resolve(color.Color)
        : ValueStyler.Mix(Resolve(color.Color), Resolve(color.Toward), color.Ratio);

    /// <summary>
    /// A color of a description used as a background: the theme's colors are made for text, they are softened with
    /// <see cref="Background"/> so that a value stays readable on them; a custom color is taken as is.
    /// </summary>
    public string? FillOf(ColorRef? color) => color is null ? null
        : color.Toward is null ? Fill(color.Color)
        : ValueStyler.Mix(Fill(color.Color), Fill(color.Toward), color.Ratio);

    private string? Fill(string color) =>
        color.Length == 0 || color.StartsWith('#') ? Resolve(color) : ValueStyler.Mix(Background ?? "#FFFFFF", Resolve(color), ValueStyler.FillStrength);

    public static BiTheme Default { get; } = new([
        "#2E6BE6", "#E8833A", "#2BA37B", "#D64550", "#8A5CD6",
        "#C9A227", "#3AA6C9", "#8C6D52", "#D46BAE", "#6B7A8F"]);

    public string ColorAt(int index) => Palette[index % Palette.Count];
}

/// <summary>What the format of a visual (<see cref="VisualFormat"/>) asks its renderer to draw, which it may not know how to.</summary>
public enum FormatFeature
{
    /// <summary>Axes hidden, their grid lines shown or not (<see cref="AxisDescription.IsHidden"/>, <see cref="AxisDescription.HasGridLines"/>) and the titles of the value axes.</summary>
    Axes,

    /// <summary>The values written on the chart (<see cref="PointDescription.Label"/>).</summary>
    DataLabels,

    /// <summary>The colors chosen for the series (<see cref="SeriesDescription.Color"/>) and the categories.</summary>
    Colors,
}

/// <summary>What a renderer can draw. The designer uses it to disable unavailable options.</summary>
public sealed record RendererCapabilities(IReadOnlyCollection<VisualType> Types)
{
    /// <summary>
    /// Settings specific to the renderer, offered to the end user by the designer and saved in
    /// <see cref="VisualDefinition.Extensions"/> under the renderer's name.
    /// </summary>
    public IReadOnlyList<RendererOption> Options { get; init; } = [];

    /// <summary>The parts of the format of a visual the renderer draws: the designer greys the settings of the others.</summary>
    public IReadOnlyCollection<FormatFeature> Features { get; init; } = [];

    /// <summary>
    /// The visual types the renderer brings, which EasyBI does not know: registered with it (EasyBI.Wpf's
    /// <c>EasyBIContext.UseRenderer</c>). <see cref="Types"/> lists them too.
    /// </summary>
    public IReadOnlyList<VisualTypeDefinition> VisualTypes { get; init; } = [];
}

/// <summary>
/// Element of a visual the user points at (a click, a right click), as a connector designates it in the
/// <see cref="VisualDescription"/>: source of a cross-filter, of a menu. In JSON, its <c>kind</c> has to come
/// first (<c>{"kind":"category","category":2,"series":0}</c>): it is not read otherwise.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(CategorySelection), "category")]
[JsonDerivedType(typeof(RowSelection), "row")]
[JsonDerivedType(typeof(MatrixSelection), "cell")]
public abstract record DataSelection;

/// <summary>A category of a chart (<see cref="AxisDescription.Categories"/>), optionally narrowed to one series (legend).</summary>
public sealed record CategorySelection(int Category, int? Series = null) : DataSelection;

/// <summary>A row of a table (<see cref="TableDescription.Data"/>).</summary>
public sealed record RowSelection(int Row) : DataSelection;

/// <summary>
/// An element of a <see cref="MatrixData"/>: a cell (row and column), a whole row (its header or total, no column) or a
/// whole column (its total, no row).
/// </summary>
public sealed record MatrixSelection(int? Row, int? Column) : DataSelection;

/// <summary>A row or a column of a matrix: the value of each of its dimensions, and how it reads.</summary>
public sealed record MatrixMember(IReadOnlyList<object?> Values, IReadOnlyList<string> Labels);

/// <summary>A measure shown in each cell of a matrix.</summary>
public sealed record MatrixMeasure(string Key, string Caption, string? Format);

/// <summary>
/// Pre-pivoted data of a <see cref="VisualType.Matrix"/>: rows (the axis), columns (the legend, none without one) and,
/// for each measure, the value of every cell and the totals. Each total is the measure computed on all the rows it
/// covers (an average stays an average), not a sum of cells.
/// </summary>
public sealed record MatrixData(
    IReadOnlyList<string> RowCaptions,
    string? ColumnCaption,
    IReadOnlyList<MatrixMember> Rows,
    IReadOnlyList<MatrixMember> Columns,
    IReadOnlyList<MatrixMeasure> Measures)
{
    /// <summary>Values by row, column and measure: <c>Cells[row][column][measure]</c>.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<double?>>> Cells { get; init; } = [];

    /// <summary>Total of each row (all its columns): <c>RowTotals[row][measure]</c>.</summary>
    public IReadOnlyList<IReadOnlyList<double?>> RowTotals { get; init; } = [];

    /// <summary>Total of each column (all the rows): <c>ColumnTotals[column][measure]</c>.</summary>
    public IReadOnlyList<IReadOnlyList<double?>> ColumnTotals { get; init; } = [];

    /// <summary>Total of the whole matrix, by measure.</summary>
    public IReadOnlyList<double?> GrandTotals { get; init; } = [];
}
