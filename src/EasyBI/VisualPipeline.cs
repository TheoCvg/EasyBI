using System.Globalization;
using System.Text.RegularExpressions;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>Chains: visual definition → query → data → description, ready to draw.</summary>
public static class VisualPipeline
{
    private static readonly HashSet<VisualType> Cartesian =
        new HashSet<VisualType> { VisualType.Bar, VisualType.StackedBar, VisualType.Line, VisualType.Area, VisualType.Scatter };

    /// <summary>True for the types that show their own content (text, image, variable) instead of querying a model.</summary>
    public static bool IsContent(this VisualType type) => type == VisualType.Text || type == VisualType.Image || type == VisualType.Variable;

    /// <summary>True for the types drawn on category and value axes, which can be mixed in one chart.</summary>
    public static bool IsCartesian(this VisualType type) => Cartesian.Contains(type);

    /// <summary>True for the types drawn as slices of a circle (one category per slice): a pie and a donut.</summary>
    public static bool IsCircular(this VisualType type) => type == VisualType.Pie || type == VisualType.Donut;

    /// <summary>
    /// The chart type of a measure's series: its own type in a cartesian chart, otherwise the visual's. Points placed by a
    /// measure (<see cref="VisualDefinition.X"/>) have no order to draw a line or bars along: they stay points.
    /// </summary>
    public static VisualType SeriesType(this VisualDefinition visual, MeasureRef measure) =>
        visual.Type.IsCartesian() && visual.X is null && measure.SeriesType is { } type && type.IsCartesian() ? type : visual.Type;

    /// <summary>Every type a renderer must support to draw the visual: its own and those of its measures.</summary>
    public static IReadOnlyCollection<VisualType> TypesOf(VisualDefinition visual) =>
        visual.Values.Select(visual.SeriesType).Append(visual.Type).ToHashSet();

    /// <summary>
    /// The query of a visual; those of the end user's calculated <c>measures</c> it shows go with it, with those they use
    /// (and, with the model's <c>metadata</c>, those its formula measures use). The visual <paramref name="types"/> tell
    /// whether it has tooltips, whose measures are queried with it (EasyBI's types when null).
    /// </summary>
    public static AnalyticQuery ToQuery(this VisualDefinition visual, IEnumerable<CalculatedMeasure>? measures = null, ModelMetadata? metadata = null,
        VisualTypeCatalog? types = null) =>
        visual.ToQuery(measures, metadata, Tooltips.Has(visual.Type, types));

    /// <summary>The query of a visual, with the measures of its tooltips when it <paramref name="hasTooltips"/>.</summary>
    public static AnalyticQuery ToQuery(this VisualDefinition visual, IEnumerable<CalculatedMeasure>? measures, ModelMetadata? metadata, bool hasTooltips)
    {
        // The levels are asked for, not the hierarchy they come from; the names the visual gives them are only shown
        FieldRef[] groupBy = [.. visual.Axis.Append(visual.Legend).OfType<FieldRef>().Select(g => g is { Hierarchy: null, Caption: null } ? g : g with { Hierarchy = null, Caption = null })];
        // A chart's tooltips may show other measures: they are queried with it, not drawn
        IEnumerable<MeasureRef> tooltip = hasTooltips ? visual.Tooltip?.Values ?? [] : [];
        var used = measures is null ? [] : UsedMeasures(visual, measures, metadata, hasTooltips)
            // Those of the related models are named as their fields are
            .Select(m => m with { Name = RelatedSemanticModel.NameIn(visual.Model, m.Model, m.Name) }).ToArray();
        return new AnalyticQuery(
            groupBy,
            // Chart types, axes and formats only change the drawing: changing them must not query again
            visual.Measures.Concat(tooltip)
                .Select(v => v with { SeriesType = null, SecondaryAxis = false, Format = null, Caption = null })
                .DistinctBy(v => v.Key)
                .ToArray(),
            visual.Filters,
            visual.Sort is null ? null : [visual.Sort],
            visual.Top,
            used.Length > 0 ? used : null);
    }

    // The measures of the report that a visual uses, with those they use
    private static IEnumerable<CalculatedMeasure> UsedMeasures(VisualDefinition visual, IEnumerable<CalculatedMeasure> measures, ModelMetadata? metadata, bool hasTooltips)
    {
        // Shown, in a tooltip, grouped by (a column may be renamed) or filtered on
        var names = visual.Measures.Concat(hasTooltips ? visual.Tooltip?.Values ?? [] : []).Select(v => v.Measure)
            .Concat(visual.Axis.Append(visual.Legend).OfType<FieldRef>().Select(g => g.Field))
            .Concat(visual.Filters.Where(f => f.Operator.IsComparison()).Select(f => f.Field));
        return MeasureContext.Needed(visual.Model, names, measures, metadata);
    }

    /// <summary>
    /// What <paramref name="visual"/> asks its model for: the end user's calculated <c>measures</c> it uses, whether its
    /// type has tooltips (EasyBI's <paramref name="types"/> when null), the periods and presentations of comparisons of
    /// the report its measures use (from <paramref name="comparisons"/>), today's date and EasyBI's cultures.
    /// </summary>
    public static VisualDataRequest ToDataRequest(this VisualDefinition visual, ModelMetadata? metadata = null,
        IEnumerable<CalculatedMeasure>? measures = null, VisualTypeCatalog? types = null, ComparisonContext? comparisons = null)
    {
        var hasTooltips = Tooltips.Has(visual.Type, types);
        var (periods, outputs) = comparisons?.UsedBy(visual) ?? ([], []);
        return new(visual)
        {
            Measures = measures is null ? [] : UsedMeasures(visual, measures, metadata, hasTooltips).ToArray(),
            ComparisonPeriods = periods,
            ComparisonOutputs = outputs,
            HasTooltips = hasTooltips,
            UICulture = EasyBILocalization.UICulture.Name,
            FormatCulture = EasyBILocalization.FormatCulture.Name,
        };
    }

    /// <summary>
    /// Asks the model for a visual's data and describes it, with the end user's calculated <c>measures</c> it may show and the
    /// <paramref name="comparisons"/> of the report.
    /// </summary>
    public static async Task<VisualDescription> DescribeAsync(
        ISemanticModel model,
        VisualDefinition visual,
        IEnumerable<CalculatedMeasure>? measures = null,
        VisualTypeCatalog? types = null,
        ComparisonContext? comparisons = null,
        CancellationToken cancellationToken = default)
    {
        var data = await model.GetDataAsync(visual.ToDataRequest(model.Metadata, measures, types, comparisons), cancellationToken).ConfigureAwait(false);
        return Describe(visual, data);
    }

    /// <summary>
    /// The visual ready to draw, from its data, wherever they come from (none for a text or an image). When only display
    /// settings changed (title, chart types, axes, formats...), describe it again with the same data: the source is not
    /// queried again.
    /// </summary>
    public static VisualDescription Describe(VisualDefinition visual, VisualData? data = null) =>
        VisualDescriber.Describe(visual, data ?? new VisualData(new ResultSet([], [])));
}

/// <summary>Display texts of values, in the language and formats of <see cref="EasyBILocalization"/>.</summary>
public static class ValueFormatter
{
    public static string Display(object? value) => value switch
    {
        null => Strings.Blank,
        DateTime d => d.ToString("d", EasyBILocalization.FormatCulture),
        DateTimeOffset d => d.ToString("d", EasyBILocalization.FormatCulture),
        DateOnly d => d.ToString("d", EasyBILocalization.FormatCulture),
        DatePeriod { Grain: DateGrain.Quarter } p => Strings.Format(Strings.QuarterLabel, p.Key / 10, p.Key % 10),
        bool b => b ? Strings.Yes : Strings.No,
        IFormattable f => f.ToString(null, EasyBILocalization.FormatCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>A number in a .NET format; in the default one when the format, typed by the end user, cannot be read.</summary>
    public static string Format(double value, string? format)
    {
        try
        {
            return value.ToString(string.IsNullOrEmpty(format) ? DefaultFormat : format, EasyBILocalization.FormatCulture);
        }
        catch (FormatException)
        {
            return value.ToString(DefaultFormat, EasyBILocalization.FormatCulture);
        }
    }

    private const string DefaultFormat = "#,##0.##";

    /// <summary>Whether a .NET format shows a number as a percentage ("P1", "0.0 %"), a % that is only text left aside.</summary>
    internal static bool IsPercentage(string? format) =>
        format is not null && (Regex.IsMatch(format, @"^[Pp]\d*$") || Regex.Replace(format, @"\\.|'[^']*'|""[^""]*""", "").Contains('%'));
}
