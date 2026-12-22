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

    [Fact]
    public void OxyPlot_stacks_the_bars_of_each_axis_on_their_own() => Sta.Run(() =>
    {
        var chart = Charts.Describe(
            new VisualDefinition
            {
                Type = VisualType.StackedBar,
                Axis = [new("Month")],
                Values = [new("A"), new("B"), new("C") { SecondaryAxis = true }, new("D") { SecondaryAxis = true }],
            },
            Charts.Keys("Jan"), new([10]), new([20]), new([0.3]), new([0.5]));
        var view = (PlotView)new OxyPlotRenderer().Draw(chart);

        var bars = view.Model.Series.Cast<global::OxyPlot.Series.RectangleBarSeries>().Select(s => s.Items[0]).ToArray();
        Assert.Equal([(0d, 10d), (10d, 30d), (0d, 0.3), (0.3, 0.8)], bars.Select(b => (b.Y0, b.Y1)));
        Assert.Equal((bars[0].X0, bars[2].X0), (bars[1].X0, bars[3].X0));
        Assert.Equal(bars[0].X1, bars[2].X0, precision: 6);
    });

    [Fact]
    public void OxyPlot_gives_each_series_its_place_even_under_the_same_name() => Sta.Run(() =>
    {
        SeriesDescription Series(double value, bool isRight) => new("Other", [new(value)]) { Type = VisualType.Bar, MeasureKey = "Amount", SecondaryAxis = isRight };
        var chart = Charts.Of(VisualType.Bar, ["Jan"], ("A", [1])) with
        {
            Series = [Series(1, false), Series(2, false), Series(0.5, true)],
            Y = [new(AxisKind.Number), new(AxisKind.Number)],
        };
        var view = (PlotView)new OxyPlotRenderer().Draw(chart);

        Assert.Equal(3, view.Model.Series.Cast<global::OxyPlot.Series.RectangleBarSeries>().Select(s => s.Items[0].X0).Distinct().Count());
    });
}
