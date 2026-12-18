using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>The sections of the designer's gallery of visual types, by what a visual shows.</summary>
public enum VisualTypeGroup { Comparison, Trend, Composition, IndicatorsAndTables }

/// <summary>
/// What a format is edited for: the cells of a table or a matrix, the value of a KPI, or the points of a chart. The
/// designer's format editor only shows what applies; what it hides is kept, for a change of the visual's type.
/// </summary>
public enum FormatTarget { Grid, Kpi, Chart }

/// <summary>
/// What a visual type takes in one of its wells (axis, legend, values, X or size): whether it uses it, how many fields, and the
/// name the designer gives it.
/// </summary>
public sealed record VisualWell
{
    /// <summary>A well the type does not use: the designer refuses fields on it.</summary>
    public static VisualWell Unused { get; } = new() { IsUsed = false };

    public bool IsUsed { get; init; } = true;

    /// <summary>The fields the type needs to be drawn.</summary>
    public int MinFields { get; init; }

    /// <summary>The fields the type takes at most; null without limit.</summary>
    public int? MaxFields { get; init; }

    /// <summary>The name of the well for the type; null for its usual name (Axis, Legend, Values, X, Size).</summary>
    public LocalizedText? Caption { get; init; }
}

/// <summary>
/// Everything EasyBI needs to know about a <see cref="VisualType"/> besides drawing it (a renderer's job): its name, the
/// fields it takes, its settings and its rules. The icon the designer shows for it is a WPF resource (EasyBI.Wpf's
/// <c>VisualTypeIcons</c>). It is plain data, which travels as JSON (<see cref="DataSerializer"/>), except
/// <see cref="Validate"/>.
/// </summary>
public sealed record VisualTypeDefinition(VisualType Type, LocalizedText Caption)
{
    /// <summary>The section of the designer's gallery offering the type; null when the gallery does not offer it.</summary>
    public VisualTypeGroup? Group { get; init; }

    /// <summary>The categories: up to three dimensions by default.</summary>
    public VisualWell Axis { get; init; } = new() { MaxFields = 3 };

    /// <summary>The dimension splitting the values into series.</summary>
    public VisualWell Legend { get; init; } = new() { MaxFields = 1 };

    /// <summary>The measures: at least one by default.</summary>
    public VisualWell Values { get; init; } = new() { MinFields = 1 };

    /// <summary>The measure placing the points horizontally (<see cref="VisualDefinition.X"/>): unused by default, one at most.</summary>
    public VisualWell X { get; init; } = VisualWell.Unused;

    /// <summary>The measure giving the size of the points (<see cref="VisualDefinition.Size"/>): unused by default, one at most.</summary>
    public VisualWell Size { get; init; } = VisualWell.Unused;

    /// <summary>True when the type shows tooltips, which the end user can enrich with other measures.</summary>
    public bool HasTooltips { get; init; }

    /// <summary>What the format of the type's values is edited for.</summary>
    public FormatTarget Format { get; init; } = FormatTarget.Chart;

    /// <summary>
    /// Settings of the type, offered by the designer whatever the renderer drawing it, and saved in
    /// <see cref="VisualDefinition.Extensions"/> under the type's id (<c>GetTypeOption</c> reads them).
    /// </summary>
    public IReadOnlyList<RendererOption> Options { get; init; } = [];

    /// <summary>
    /// The rules of the type. The first one the visual breaks gives the message for the end user. They are checked before
    /// the number of fields of each well, so that their messages, more precise, come first.
    /// </summary>
    public IReadOnlyList<VisualRule> Rules { get; init; } = [];

    /// <summary>
    /// A rule the <see cref="Rules"/> cannot describe, in code: a message for the end user, or null when the visual can be
    /// drawn. It is checked after them, only in the application that declares the type: it does not travel with the
    /// definition.
    /// </summary>
    [JsonIgnore]
    public Func<VisualDefinition, string?>? Validate { get; init; }
}
