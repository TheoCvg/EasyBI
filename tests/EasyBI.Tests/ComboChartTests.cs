
namespace EasyBI.Tests;

public class ComboChartTests
{
    private static readonly ResultSet Result = new(
        [
            new ResultColumn("Region", "Region", ResultRole.Dimension, DataType.Text),
            new ResultColumn("Channel", "Channel", ResultRole.Dimension, DataType.Text),
            new ResultColumn("Amount", "Revenue", ResultRole.Measure, DataType.Number, "#,##0 €"),
            new ResultColumn("Count", "Orders", ResultRole.Measure, DataType.Number),
        ],
        [
            ["North", "Web", 10m, 1],
            ["North", "Store", 20m, 2],
            ["South", "Web", 30m, 3],
        ]);

    private static VisualDefinition Chart(VisualType type, FieldRef? legend, params MeasureRef[] values) => new()
    {
        Model = "sales",
        Type = type,
        Axis = [new("Region")],
        Legend = legend,
        Values = values,
    };

    [Fact]
    public void Each_measure_draws_its_series_with_its_own_chart_type_and_axis()
    {
        var visual = Chart(VisualType.Bar, null, new MeasureRef("Amount"), new MeasureRef("Count") { SeriesType = VisualType.Line, SecondaryAxis = true });

        var chart = VisualPipeline.Describe(visual, new VisualData(Result));

        Assert.Equal([(VisualType.Bar, false), (VisualType.Line, true)], chart.Series.Select(s => (s.Type, s.SecondaryAxis)));
        // Each value axis takes the format of its first series
        Assert.Equal(["#,##0 €", null], chart.Y.Select(y => y.Format));
    }

    private static VisualDescription WithRate(string format, params MeasureRef[] values)
    {
        var result = new ResultSet(
            [
                new ResultColumn("Region", "Region", ResultRole.Dimension, DataType.Text),
                new ResultColumn("Amount", "Revenue", ResultRole.Measure, DataType.Number, "#,##0 €"),
                new ResultColumn("Rate", "Rate", ResultRole.Measure, DataType.Number, format),
            ],
            [["North", 6_000_000m, 0.4], ["South", 9_000_000m, 0.6]]);
        return VisualPipeline.Describe(Chart(VisualType.Bar, null, values), new VisualData(result));
    }

    [Theory]
    [InlineData("P1", true)]
    [InlineData("0.0 %", true)]
    [InlineData("0 '%'", false)]
    [InlineData("0 \\%", false)]
    [InlineData("N2", false)]
    public void Percentages_shown_with_other_values_go_to_the_right_axis(string format, bool isRight)
    {
        // The first value gives its format to the left axis: millions would read as percentages
        var chart = WithRate(format, new MeasureRef("Rate"), new MeasureRef("Amount"));

        Assert.Equal([isRight, false], chart.Series.Select(s => s.SecondaryAxis));
        Assert.Equal(isRight ? ["#,##0 €", format] : [format], chart.Y.Select(y => y.Format));
    }

    [Fact]
    public void Percentages_alone_keep_one_axis_and_an_axis_that_is_set_wins()
    {
        Assert.Single(WithRate("P1", new MeasureRef("Rate")).Y);

        var swapped = WithRate("P1", new MeasureRef("Rate"), new MeasureRef("Amount") { SecondaryAxis = true });
        Assert.Equal([false, true], swapped.Series.Select(s => s.SecondaryAxis));

        var together = WithRate("P1", new MeasureRef("Rate") { SecondaryAxis = true }, new MeasureRef("Amount") { SecondaryAxis = true });
        Assert.Equal([true, true], together.Series.Select(s => s.SecondaryAxis));
    }

    [Fact]
    public void The_zone_of_a_percentage_follows_it_to_the_right_axis()
    {
        var format = new ValueFormat { Rules = [new FormatRule { Operator = FilterOperator.GreaterThan, Value = 0.5, Color = ThemeColors.Success, ShowOnChart = true }] };

        Assert.True(Assert.Single(WithRate("P1", new MeasureRef("Amount"), new MeasureRef("Rate") { Format = format }).Bands).SecondaryAxis);
    }

    [Fact]
    public void Legend_series_keep_the_chart_type_of_their_measure()
    {
        var visual = Chart(VisualType.Line, new("Channel"), new MeasureRef("Amount") { SeriesType = VisualType.StackedBar }, new MeasureRef("Count"));

        var chart = VisualPipeline.Describe(visual, new VisualData(Result));

        Assert.Equal(
            [("Web · Revenue", VisualType.StackedBar), ("Web · Orders", VisualType.Line), ("Store · Revenue", VisualType.StackedBar), ("Store · Orders", VisualType.Line)],
            chart.Series.Select(s => (s.Name, s.Type)));
    }

    [Fact]
    public void Chart_types_of_measures_only_apply_to_cartesian_charts()
    {
        var visual = Chart(VisualType.Kpi, null, new MeasureRef("Amount") { SeriesType = VisualType.Line, SecondaryAxis = true }) with { Axis = [] };

        Assert.Single(VisualPipeline.Describe(visual, new VisualData(Result)).Values);
        Assert.Equal(new HashSet<VisualType> { VisualType.Kpi }, VisualPipeline.TypesOf(visual));
    }

    [Fact]
    public void A_renderer_must_support_every_type_of_a_combined_chart()
    {
        var visual = Chart(VisualType.Bar, null, new MeasureRef("Amount"), new MeasureRef("Count") { SeriesType = VisualType.Area });

        Assert.Equal(new HashSet<VisualType> { VisualType.Bar, VisualType.Area }, VisualPipeline.TypesOf(visual));
    }

    [Fact]
    public void Changing_chart_types_or_axes_does_not_change_the_query()
    {
        var plain = Chart(VisualType.Bar, null, new MeasureRef("Amount"), new MeasureRef("Count"));
        var combined = Chart(VisualType.Bar, null, new MeasureRef("Amount") { SeriesType = VisualType.Scatter }, new MeasureRef("Count") { SecondaryAxis = true });

        var (a, b) = (plain.ToQuery(), combined.ToQuery());

        Assert.Equal(a.Measures, b.Measures);
        Assert.Equal(a.GroupBy, b.GroupBy);
    }

    [Fact]
    public void A_measure_of_a_chart_cannot_be_drawn_as_a_pie()
    {
        Assert.NotNull(VisualValidator.Validate(Chart(VisualType.Bar, null, new MeasureRef("Amount") { SeriesType = VisualType.Pie })));
        Assert.Null(VisualValidator.Validate(Chart(VisualType.Bar, null, new MeasureRef("Amount") { SeriesType = VisualType.Line })));
        Assert.Null(VisualValidator.Validate(Chart(VisualType.Scatter, null, new MeasureRef("Amount"))));
    }

    [Fact]
    public void Chart_types_and_axes_of_measures_round_trip_through_json()
    {
        var report = new ReportDefinition
        {
            Pages = [new() { Visuals = [Chart(VisualType.Bar, null, new MeasureRef("Amount"), new MeasureRef("Count") { SeriesType = VisualType.Line, SecondaryAxis = true })] }],
        };

        var json = ReportSerializer.Serialize(report);
        var values = ReportSerializer.Deserialize(json).Visuals[0].Values;

        Assert.Equal((null, false), (values[0].SeriesType, values[0].SecondaryAxis));
        Assert.Equal((VisualType.Line, true), (values[1].SeriesType, values[1].SecondaryAxis));
        Assert.Contains("\"seriesType\": \"Line\"", json);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "secondaryAxis")); // false is not written
    }

    [Fact]
    public void A_chart_type_change_describes_the_same_data_again()
    {
        var visual = Chart(VisualType.Bar, null, new MeasureRef("Amount"), new MeasureRef("Count"));
        var changed = visual with { Values = [new MeasureRef("Amount"), new MeasureRef("Count") { SeriesType = VisualType.Line, SecondaryAxis = true }] };

        var data = new VisualData(Result);
        var (before, after) = (VisualPipeline.Describe(visual, data), VisualPipeline.Describe(changed, data));

        Assert.Equal(before.Series.Select(s => s.Points.Select(p => p.Value)), after.Series.Select(s => s.Points.Select(p => p.Value)));
        Assert.Equal((VisualType.Line, true), (after.Series[1].Type, after.Series[1].SecondaryAxis));
    }
}
