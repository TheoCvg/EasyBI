namespace EasyBI.Tests;

/// <summary>Describes visuals from values written in a test, through the engine like those of a model.</summary>
internal static class Charts
{
    /// <summary>The values of a measure, one per row.</summary>
    public sealed record Measure(double?[] Values, string? Caption = null, string? Format = null, Favorable? Change = null);

    /// <param name="keys">The value of each axis field (then of the legend) for each row.</param>
    /// <param name="measures">The values of each measure of the visual, in order.</param>
    public static VisualDescription Describe(VisualDefinition visual, object?[][] keys, params Measure[] measures)
    {
        var dimensions = visual.Axis.Concat(visual.Legend is { } legend ? [legend] : []);
        var result = new ResultSet(
            [
                .. dimensions.Select(d => new ResultColumn(d.Key, d.Field, ResultRole.Dimension, DataType.Text)),
                .. measures.Select((m, i) => new ResultColumn(visual.Values[i].Key, m.Caption ?? visual.Values[i].Measure, ResultRole.Measure, DataType.Number, m.Format) { Change = m.Change }),
            ],
            [.. keys.Select((key, row) => (object?[])[.. key, .. measures.Select(m => (object?)m.Values[row])])]);
        return VisualPipeline.Describe(visual, new VisualData(result));
    }

    /// <summary>A chart by region, with a measure per series.</summary>
    public static VisualDescription Of(VisualType type, string[] categories, params (string Name, double?[] Values)[] series) => Describe(
        new VisualDefinition { Type = type, Axis = [new("Region")], Values = [.. series.Select(s => new MeasureRef(s.Name))] },
        Keys(categories),
        [.. series.Select(s => new Measure(s.Values))]);

    /// <summary>The rows of an axis with a single field.</summary>
    public static object?[][] Keys(params string[] categories) => [.. categories.Select(c => new object?[] { c })];
}
