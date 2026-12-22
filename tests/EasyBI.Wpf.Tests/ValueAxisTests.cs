using EasyBI.Tests;
using EasyBI.Wpf.Renderers;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.WPF;
using OxyPlot.Wpf;

namespace EasyBI.Wpf.Tests;

/// <summary>Bars are compared by their length: whatever the library, their axis starts at zero.</summary>
public class ValueAxisTests
{
    // This year in bars, last year as a line, both far from zero
    private static VisualDescription ThisYearAndLast() => Charts.Describe(
        new VisualDefinition { Type = VisualType.Bar, Axis = [new("Month")], Values = [new("This year"), new("Last year") { SeriesType = VisualType.Line }] },
        Charts.Keys("Jan", "Feb", "Mar"), new([12_000, 14_000, 13_000]), new([11_000, 12_500, 12_000]));

    [Fact]
    public void LiveCharts2_starts_an_axis_of_bars_and_a_line_at_zero() => Sta.Run(() =>
    {
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(ThisYearAndLast());

        Assert.Equal(0, ((Axis)view.YAxes.First()).MinLimit);
    });

    [Fact]
    public void OxyPlot_starts_an_axis_of_bars_and_a_line_at_zero() => Sta.Run(() =>
    {
        var view = (PlotView)new OxyPlotRenderer().Draw(ThisYearAndLast());

        var axis = view.Model.Axes.OfType<global::OxyPlot.Axes.LinearAxis>().Single(a => a.Key != null && a.Position == global::OxyPlot.Axes.AxisPosition.Left);
        Assert.Equal(0, axis.Minimum);
    });

    [Fact]
    public void OxyPlot_puts_the_bars_of_both_axes_side_by_side() => Sta.Run(() =>
    {
        var chart = Charts.Describe(
            new VisualDefinition { Type = VisualType.Bar, Axis = [new("Month")], Values = [new("Share") { SecondaryAxis = true }, new("Revenue")] },
            Charts.Keys("Jan", "Feb"), new([0.4, 0.6]), new([4_000, 6_000]));
        var view = (PlotView)new OxyPlotRenderer().Draw(chart);

        var bars = view.Model.Series.Cast<global::OxyPlot.Series.RectangleBarSeries>().ToArray();
        Assert.Equal(2, bars.Select(b => b.YAxisKey).Distinct().Count());
        Assert.All(new[] { 0, 1 }, month =>
        {
            Assert.Equal(bars[0].Items[month].X1, bars[1].Items[month].X0, precision: 6);
            Assert.Equal(month, bars[0].Items[month].X1, precision: 6); // around their category
        });
    });
}
