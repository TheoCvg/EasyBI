using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// The bars of a <see cref="VisualType.Waterfall"/>: each category's value (its first series) starts where the running
/// total stands, up or down, and a last bar shows the total from 0. A missing value is a flat step.
/// </summary>
internal static class Waterfall
{
    /// <returns>
    /// The chart with a last "Total" category, where its series holds the total. The categories keep their index, so a
    /// click or a highlight on them works as on any chart; the total has no <see cref="AxisDescription.CategoryValues"/>
    /// and is not selectable. A waterfall has no legend: its colors are the direction of the steps.
    /// </returns>
    public static VisualDescription Of(VisualDescription chart)
    {
        var total = 0d;
        var steps = new List<PointDescription>();
        foreach (var point in chart.Series.FirstOrDefault()?.Points ?? [])
        {
            steps.Add(point with { Start = total });
            total = steps[^1].End;
        }
        steps.Add(new PointDescription(total) { Start = 0, IsTotal = true });
        return chart with
        {
            X = chart.X! with { Categories = [.. chart.X.Categories, Strings.Total], Levels = null },
            Series = [.. chart.Series.Take(1).Select(s => s with { Points = steps })],
            Legend = new LegendDescription(ChartLegend.Hidden),
        };
    }
}
