using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using EasyBI.Tests;
using EasyBI.Wpf.Renderers;
using LiveChartsCore.Defaults;
using LiveChartsCore.Drawing;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.WPF;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.Wpf;

namespace EasyBI.Wpf.Tests;

/// <summary>Both connectors draw along scales of dates and numbers: lines, bars, stacks, and points with a size.</summary>
public class ScaleAxisUiTests
{
    private static readonly object?[][] Months = [[Month(1)], [Month(2)], [Month(5)]];

    private static DatePeriod Month(int month) => new(DateGrain.Month, 202400 + month);

    private static double Position(int month) => DatePosition.Of(new DateTime(2024, month, 1));

    private static VisualDescription ByMonth(VisualType type, params MeasureRef[] values) => Charts.Describe(
        new VisualDefinition { Type = type, AxisScale = AxisScale.Continuous, Axis = [new("Date", DateGrain.Month)], Values = values },
        Months, [.. values.Select((_, i) => new Charts.Measure([10 + i, 20 + i, null]))]);

    // Two close points of different series, then a distant one
    private static VisualDescription Scatter(bool withSize = true)
    {
        var visual = new VisualDefinition
        {
            Type = VisualType.Scatter,
            Axis = [new("Client")],
            Legend = new("Channel"),
            X = new("Amount"),
            Values = [new("Cost")],
            Size = withSize ? new("Count") : null,
        };
        return VisualPipeline.Describe(visual, new VisualData(new ResultSet(
            [
                new("Client", "Client", ResultRole.Dimension, DataType.Text), new("Channel", "Channel", ResultRole.Dimension, DataType.Text),
                new("Cost", "Cost", ResultRole.Measure, DataType.Number), new("Amount", "Amount", ResultRole.Measure, DataType.Number), new("Count", "Count", ResultRole.Measure, DataType.Number),
            ],
            [["A", "Web", 10d, 1000d, 1d], ["B", "Shop", 11d, 1100d, 4d], ["C", "Web", 90d, 9000d, 16d]])));
    }

    private static void Shown(FrameworkElement view, Action check, double width = 600)
    {
        var window = new Window { Content = view, Width = width, Height = 400, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            check();
        }
        finally
        {
            window.Close();
        }
    }

    // LiveCharts2 measures a chart on its own time, once it is shown: until then, its points are nowhere
    private static void Measured(CartesianChart view, Action check)
    {
        // Its UpdateFinished can come from a first, empty pass: only the axes tell
        bool IsMeasured()
        {
            try
            {
                view.ScaleDataToPixels(new LvcPointD(0, 0));
                return true;
            }
            catch (IndexOutOfRangeException)
            {
                return false;
            }
        }
        Shown(view, () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (!IsMeasured() && DateTime.UtcNow < deadline)
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Thread.Sleep(5);
            }
            Assert.True(IsMeasured());
            check();
        });
    }

    [Fact]
    public void LiveCharts2_finds_the_date_under_the_pointer_when_another_series_has_none() => Sta.Run(() =>
    {
        // Close dates then a distant one: around each of them, the pointer finds its neighbours too
        var chart = Charts.Describe(
            new VisualDefinition { Type = VisualType.Line, Axis = [new("Date", DateGrain.Month)], Values = [new("Amount"), new("Cost")] },
            [[Month(1)], [Month(2)], [Month(3)], [Month(12)]], new Charts.Measure([10, null, 30, 40]), new Charts.Measure([null, 20, null, null]));
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(chart);

        Measured(view, () =>
        {
            foreach (var (s, category) in new[] { (1, 1), (0, 0), (0, 2) })
            {
                var pixels = view.ScaleDataToPixels(new LvcPointD(chart.Series[s].Points[category].X!.Value, 20));
                var found = view.GetPointsAt(pixels, view.FindingStrategy).ToArray();
                var nearest = LiveCharts2Renderer.Nearest(found, view.FindingStrategy, new Point(pixels.X, pixels.Y))!;
                Assert.Equal((view.Series.ElementAt(s), category), (nearest.Context.Series, nearest.Index));
            }
        });
    });

    [Fact]
    public void Both_connectors_label_a_dimension_of_numbers_with_round_ones() => Sta.Run(() =>
    {
        var chart = Charts.Describe(
            new VisualDefinition { Type = VisualType.Line, AxisScale = AxisScale.Continuous, Axis = [new("Year")], Values = [new("Amount")] },
            [[2021], [2022], [2024]], new Charts.Measure([1, 2, 3]));
        var liveCharts = (CartesianChart)new LiveCharts2Renderer().Draw(chart);
        var oxyPlot = (PlotView)new OxyPlotRenderer().Draw(chart);

        Shown(liveCharts, () =>
        {
            var axis = (LiveChartsCore.SkiaSharpView.Axis)Assert.Single(liveCharts.XAxes);
            Assert.Equal(["2021", "2022", "2023", "2024"], axis.CustomSeparators!.Select(axis.Labeler));
        });
        Shown(oxyPlot, () =>
        {
            var axis = oxyPlot.Model.Axes.Single(a => a.Position == AxisPosition.Bottom);
            axis.GetTickValues(out var labels, out _, out _);
            Assert.Equal(["2021", "2022", "2023", "2024"], labels.Select(axis.FormatValue));
        });
    });

    [Fact]
    public void Points_over_a_dimension_of_numbers_still_scroll() => Sta.Run(() =>
    {
        var renderer = new LiveCharts2Renderer();
        var visual = new VisualDefinition { Type = VisualType.Scatter, AxisScale = AxisScale.Continuous, Axis = [new("Age")], Values = [new("Amount")] }
            .WithRendererOption(renderer.Name, LiveCharts2Renderer.ScrollableOption, true);

        Assert.IsType<Grid>(renderer.Draw(Charts.Describe(visual, [[20], [30], [45]], new Charts.Measure([1, 2, 3]))));
    });

    [Fact]
    public void OxyPlot_finds_a_large_point_under_the_pointer_when_a_small_one_has_a_closer_center() => Sta.Run(() =>
    {
        var visual = new VisualDefinition { Type = VisualType.Scatter, Axis = [new("Client")], X = new("Amount"), Values = [new("Cost")], Size = new("Count") };
        var chart = VisualPipeline.Describe(visual, new VisualData(new ResultSet(
            [
                new("Client", "Client", ResultRole.Dimension, DataType.Text), new("Cost", "Cost", ResultRole.Measure, DataType.Number),
                new("Amount", "Amount", ResultRole.Measure, DataType.Number), new("Count", "Count", ResultRole.Measure, DataType.Number),
            ],
            [["Large", 50d, 500d, 100d], ["Small", 50d, 535d, 1d], ["Far", 90d, 1000d, 1d], ["Origin", 10d, 0d, 1d]])));
        DataSelection? selected = null;
        var view = (PlotView)new OxyPlotRenderer().Render(chart, new VisualHost(chart) { Selected = s => selected = s });

        Shown(view, () =>
        {
            var (x, y) = (view.Model.Axes.Single(a => a.Position == AxisPosition.Bottom), view.Model.Axes.Single(a => a.Position == AxisPosition.Left));
            var (large, small) = (x.Transform(500, 50, y), x.Transform(535, 50, y));
            // Inside the large one (radius 20), above the reach (12) of the small one, whose center is closer
            var pointer = new ScreenPoint(small.X - 4, small.Y - 13);
            Assert.True(pointer.DistanceTo(small) is > 12 && pointer.DistanceTo(small) < pointer.DistanceTo(large) && pointer.DistanceTo(large) < 20,
                $"{pointer.DistanceTo(small)} {pointer.DistanceTo(large)}");
            view.ActualController.HandleMouseDown(view, new OxyMouseDownEventArgs { Position = pointer, ChangedButton = OxyMouseButton.Left, ClickCount = 1 });
            Assert.Equal(new CategorySelection(0, 0), selected);
        });
    });

    [Fact]
    public void LiveCharts2_places_the_points_of_a_line_along_the_dates_with_round_labels() => Sta.Run(() =>
    {
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(ByMonth(VisualType.Line, new MeasureRef("Amount")));

        Shown(view, () =>
        {
            var line = Assert.IsType<LineSeries<ObservablePoint>>(Assert.Single(view.Series));
            Assert.Equal([Position(1), Position(2), Position(5)], line.Values!.Select(p => p.X));
            Assert.Null(line.Values!.Last().Y);
            var axis = (LiveChartsCore.SkiaSharpView.Axis)Assert.Single(view.XAxes);
            Assert.Null(axis.Labels);
            Assert.Equal(["2024-01", "2024-02", "2024-03", "2024-04", "2024-05"], axis.CustomSeparators!.Select(axis.Labeler));
        });
    });

    [Fact]
    public void LiveCharts2_shows_fewer_dates_in_a_narrow_chart() => Sta.Run(() =>
    {
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(ByMonth(VisualType.Line, new MeasureRef("Amount")));

        Shown(view, () =>
        {
            var axis = (LiveChartsCore.SkiaSharpView.Axis)Assert.Single(view.XAxes);
            Assert.Equal(["2024-01", "2024-04"], axis.CustomSeparators!.Select(axis.Labeler));
        }, width: 260);
    });

    [Fact]
    public void LiveCharts2_gives_bars_the_room_of_the_shortest_month() => Sta.Run(() =>
    {
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(ByMonth(VisualType.Bar, new("Amount"), new("Cost") { SeriesType = VisualType.StackedBar }));

        Assert.IsType<ColumnSeries<ObservablePoint>>(view.Series.First());
        Assert.IsType<StackedColumnSeries<ObservablePoint>>(view.Series.Last());
        Assert.Equal(TimeSpan.FromDays(31).TotalMilliseconds, view.XAxes.Single().UnitWidth);
    });

    [Fact]
    public void A_scrollable_chart_scrolls_along_the_dates() => Sta.Run(() =>
    {
        var renderer = new LiveCharts2Renderer();
        var visual = new VisualDefinition { Type = VisualType.Line, Axis = [new("Date", DateGrain.Day)], Values = [new("Amount")] }
            .WithRendererOption(renderer.Name, LiveCharts2Renderer.ScrollableOption, true);
        var first = new DateTime(2024, 1, 1);
        object?[][] days = [.. Enumerable.Range(0, 100).Select(i => new object?[] { first.AddDays(i) })];

        var grid = Assert.IsType<Grid>(renderer.Draw(Charts.Describe(visual, days, new Charts.Measure([.. days.Select(_ => (double?)1)]))));

        var axis = (LiveChartsCore.SkiaSharpView.Axis)grid.Children.OfType<CartesianChart>().First().XAxes.Single();
        Assert.Equal(first.AddHours(-12), DatePosition.ToDate(axis.MinLimit!.Value));
        Assert.Equal(first.AddDays(LiveCharts2Renderer.ScrollWindow).AddHours(-12), DatePosition.ToDate(axis.MaxLimit!.Value));
    });

    [Fact]
    public void LiveCharts2_draws_points_as_large_as_their_size_and_finds_the_one_under_the_pointer() => Sta.Run(() =>
    {
        var chart = Scatter();
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(chart);

        Measured(view, () =>
        {
            var series = view.Series.Cast<LiveChartsCore.SkiaSharpView.ScatterSeries<WeightedPoint>>().ToArray();
            Assert.Equal(["Web", "Shop"], series.Select(s => s.Name));
            Assert.All(series, s => Assert.Equal((10d, 40d), (s.MinGeometrySize, s.GeometrySize)));
            Assert.Equal([10d, 20d], new[] { series[0].Values!.First().Weight, series[1].Values!.ElementAt(1).Weight });

            foreach (var (s, category) in new[] { (0, 0), (1, 1), (0, 2) })
            {
                var point = chart.Series[s].Points[category];
                var pixels = view.ScaleDataToPixels(new LvcPointD(point.X!.Value, point.Value!.Value));
                var found = LiveCharts2Renderer.Nearest(view.GetPointsAt(pixels, view.FindingStrategy), view.FindingStrategy, new Point(pixels.X, pixels.Y))!;
                Assert.Equal((series[s], category), (found.Context.Series, found.Index));
            }
        });
    });

    [Fact]
    public void Points_without_a_size_all_have_the_same() => Sta.Run(() =>
    {
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(Scatter(withSize: false));

        Assert.All(view.Series.Cast<LiveChartsCore.SkiaSharpView.ScatterSeries<WeightedPoint>>(), s => Assert.Equal((12d, 12d), (s.MinGeometrySize, s.GeometrySize)));
    });

    [Fact]
    public void OxyPlot_places_the_points_of_a_line_along_the_dates_with_round_labels() => Sta.Run(() =>
    {
        var view = (PlotView)new OxyPlotRenderer().Draw(ByMonth(VisualType.Line, new MeasureRef("Amount")));

        Shown(view, () =>
        {
            var line = (OxyPlot.Series.LineSeries)Assert.Single(view.Model.Series);
            Assert.Equal([Position(1), Position(2)], line.Points.Take(2).Select(p => p.X));
            Assert.False(line.Points[2].IsDefined());
            var axis = view.Model.Axes.Single(a => a.Position == AxisPosition.Bottom);
            axis.GetTickValues(out var labels, out _, out _);
            Assert.Equal(["2024-01", "2024-02"], labels.Select(axis.FormatValue));
        });
    });

    [Fact]
    public void OxyPlot_stacks_bars_along_the_dates_and_frames_them() => Sta.Run(() =>
    {
        var format = new ValueFormat { Rules = [new FormatRule { Operator = FilterOperator.GreaterThan, Value = 35, Color = "#00AA00" }] };
        var view = (PlotView)new OxyPlotRenderer().Draw(ByMonth(VisualType.StackedBar, new("Amount") { Format = format }, new("Cost")));

        var bars = view.Model.Series.Cast<RectangleBarSeries>().Select(s => s.Items).ToArray();
        Assert.Equal([(0d, 10d), (0d, 20d), (0d, 0d)], bars[0].Select(b => (b.Y0, b.Y1)));
        Assert.Equal([(10d, 21d), (20d, 41d)], bars[1].Take(2).Select(b => (b.Y0, b.Y1)));
        Assert.Equal(Position(2), (bars[0][1].X0 + bars[0][1].X1) / 2, precision: 0);
        var frame = view.Model.Annotations.OfType<RectangleAnnotation>().Single();
        Assert.Equal((bars[0][1].X0, bars[0][1].X1, 41d), (frame.MinimumX, frame.MaximumX, frame.MaximumY));
    });

    [Fact]
    public void OxyPlot_stacks_negative_bars_below_zero_and_puts_other_bars_side_by_side() => Sta.Run(() =>
    {
        var visual = new VisualDefinition
        {
            Type = VisualType.StackedBar,
            AxisScale = AxisScale.Continuous,
            Axis = [new("Date", DateGrain.Month)],
            Values = [new("A"), new("B"), new("C"), new("D") { SeriesType = VisualType.Bar }],
        };
        var view = (PlotView)new OxyPlotRenderer().Draw(Charts.Describe(visual, [[Month(1)], [Month(2)]],
            new Charts.Measure([5, 5]), new Charts.Measure([-3, 1]), new Charts.Measure([-2, 1]), new Charts.Measure([7, 7])));

        var first = view.Model.Series.Cast<RectangleBarSeries>().Select(s => s.Items[0]).ToArray();
        Assert.Equal([(0d, 5d), (0d, -3d), (-3d, -5d), (0d, 7d)], first.Select(b => (b.Y0, b.Y1)));
        Assert.Equal(first[0].X1, first[3].X0);
    });

    [Fact]
    public void OxyPlot_selects_the_clicked_point_of_each_chart_along_a_scale() => Sta.Run(() =>
    {
        foreach (var (chart, clicks) in new[]
                 {
                     (Scatter(), new[] { (0, 0), (1, 1), (0, 2) }),
                     (ByMonth(VisualType.Line, new MeasureRef("Amount")), [(0, 0), (0, 1)]),
                     (ByMonth(VisualType.Bar, new MeasureRef("Amount")), [(0, 0), (0, 1)]),
                 })
        {
            DataSelection? selected = null;
            var view = (PlotView)new OxyPlotRenderer().Render(chart, new VisualHost(chart) { Selected = s => selected = s });
            Shown(view, () =>
            {
                var (x, y) = (view.Model.Axes.Single(a => a.Position == AxisPosition.Bottom), view.Model.Axes.Single(a => a.Position == AxisPosition.Left));
                foreach (var (s, category) in clicks)
                {
                    var point = chart.Series[s].Points[category];
                    // In the middle of a bar
                    var height = chart.Series[s].Type == VisualType.Bar ? point.Value!.Value / 2 : point.Value!.Value;
                    view.ActualController.HandleMouseDown(view, new OxyMouseDownEventArgs { Position = x.Transform(point.X!.Value, height, y), ChangedButton = OxyMouseButton.Left, ClickCount = 1 });
                    Assert.Equal(new CategorySelection(category, s), selected);
                }
            });
        }
    });

    [Fact]
    public void OxyPlot_draws_points_as_large_as_their_size() => Sta.Run(() =>
    {
        var view = (PlotView)new OxyPlotRenderer().Draw(Scatter());

        var points = view.Model.Series.Cast<OxyPlot.Series.ScatterSeries>().SelectMany(s => s.Points).ToArray();
        // OxyPlot's size is the radius of the circle
        Assert.Equal([(1000d, 10d, 5d), (9000d, 90d, 20d), (1100d, 11d, 10d)], points.Select(p => (p.X, p.Y, p.Size)));
    });
}
