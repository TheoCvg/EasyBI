
namespace EasyBI.Tests;

/// <summary>Formats of measures in charts: colors of points (rules, scales) and zones of rules shown on the chart.</summary>
public class ChartFormattingTests
{
    private static readonly BiTheme Theme = BiTheme.Default with { Success = "#00AA00", Warning = "#FFAA00", Error = "#CC0000" };

    // Two measures over three categories; Amount: 10, 50, 100; Count: 1, 2, null
    private static VisualDescription Chart(ValueFormat? amount, ValueFormat? count = null, bool secondary = false)
    {
        var visual = new VisualDefinition
        {
            Type = VisualType.Bar,
            Axis = [new("Region")],
            Values = [new("Amount") { Format = amount }, new("Count") { Format = count, SecondaryAxis = secondary }],
        };
        return Charts.Describe(visual, Charts.Keys("A", "B", "C"), new([10, 50, 100], Format: "N0"), new([1, 2, null]));
    }

    // The colors of a series' points, in the theme
    private static IEnumerable<string?> Colors(VisualDescription chart, int series) => chart.Series[series].Points.Select(p => Theme.ColorOf(p.Color));

    private static IEnumerable<(int, double, string?, bool)> Outlines(VisualDescription chart) =>
        chart.Outlines.Select(o => (o.Category, o.Top, Theme.ColorOf(o.Color), o.SecondaryAxis));

    [Fact]
    public void A_rule_colors_its_points_with_its_text_color_or_else_its_background_at_full_strength()
    {
        var format = new ValueFormat
        {
            Rules =
            [
                new FormatRule { Operator = FilterOperator.GreaterThan, Value = 80, Color = ThemeColors.Success },
                new FormatRule { Operator = FilterOperator.LessThan, Value = 20, Background = ThemeColors.Error },
                new FormatRule { Operator = FilterOperator.LessThan, Value = 60, IsBold = true }, // no color: no effect on a chart
            ],
        };

        var chart = Chart(format);

        Assert.Equal(["#CC0000", null, "#00AA00"], Colors(chart, 0));
        Assert.Equal(ThemeColors.Error, chart.Series[0].Points[0].Color!.Color); // the theme gives it when drawn
        Assert.All(Colors(chart, 1), Assert.Null); // Count has no format
    }

    [Fact]
    public void A_scale_colors_the_points_between_the_smallest_and_the_largest_of_the_measure()
    {
        var chart = Chart(null, new ValueFormat { Scale = new ColorScale { Minimum = "#000000", Maximum = "#FFFFFF" } });

        Assert.Equal(["#000000", "#FFFFFF", null], Colors(chart, 1));
    }

    [Fact]
    public void A_stack_is_judged_on_its_total_and_framed_while_its_segments_keep_their_colors()
    {
        // Two segments per category (a legend): totals 30, 70 and 150
        var format = new ValueFormat
        {
            Rules = [new FormatRule { Operator = FilterOperator.GreaterThan, Value = 60, Color = ThemeColors.Success }],
            Scale = new ColorScale { Minimum = "#000000", Maximum = "#FFFFFF" },
        };
        var visual = new VisualDefinition { Type = VisualType.StackedBar, Axis = [new("Region")], Legend = new("Channel"), Values = [new("Amount") { Format = format }] };

        var chart = Charts.Describe(visual,
            [["A", "Web"], ["B", "Web"], ["C", "Web"], ["A", "Shop"], ["B", "Shop"], ["C", "Shop"]], new Charts.Measure([10, 50, 100, 20, 20, 50]));

        // A: 30 is the smallest total (the scale's minimum); B and C: above 60, in green
        Assert.Equal(
            [(0, 30, "#000000", false), (1, 70, "#00AA00", false), (2, 150, "#00AA00", false)],
            Outlines(chart));
        Assert.All(chart.Series.SelectMany(s => s.Points), p => Assert.Null(p.Color)); // the legend's colors stay
    }

    [Fact]
    public void A_stack_takes_the_color_of_any_of_its_measures_formats()
    {
        var visual = new VisualDefinition
        {
            Type = VisualType.StackedBar,
            Axis = [new("Region")],
            Values =
            [
                new("Amount"),
                new("Margin") { Format = new ValueFormat { Rules = [new FormatRule { Operator = FilterOperator.GreaterThan, Value = 100, Color = ThemeColors.Error }] } },
            ],
        };

        var chart = Charts.Describe(visual, Charts.Keys("A", "B"), new([80, 10]), new([40, 10]));

        Assert.Equal((0, 120, "#CC0000", false), Assert.Single(Outlines(chart))); // 120; 20 is not framed
    }

    [Fact]
    public void A_format_without_colors_leaves_the_chart_as_it_is()
    {
        var chart = Chart(new ValueFormat { IsBold = true, Bar = new DataBar() });

        Assert.All(Colors(chart, 0), Assert.Null);
        Assert.Empty(chart.Bands);
    }

    [Fact]
    public void Rules_shown_on_the_chart_give_zones_of_the_value_axis()
    {
        var amount = new ValueFormat
        {
            Rules =
            [
                new FormatRule { Operator = FilterOperator.GreaterThanOrEqual, Value = 1000, Color = ThemeColors.Success, ShowOnChart = true },
                new FormatRule { Operator = FilterOperator.LessThan, Value = 20, Color = ThemeColors.Error }, // not shown
            ],
        };
        var count = new ValueFormat
        {
            Rules = [new FormatRule { Operator = FilterOperator.Range, Value = 1, Maximum = 2, Background = "#123456", ShowOnChart = true }],
        };

        var bands = Chart(amount, count, secondary: true).Bands;

        Assert.Equal(2, bands.Count);
        Assert.Equal(new ChartBand(1000, null, ThemeColors.Success, false, "≥ 1,000"), bands[0]);
        Assert.Equal(new ChartBand(1, 2, "#123456", true, "between 1 and 2"), bands[1]);
    }

    [Fact]
    public void A_zone_below_a_value_is_open_at_the_bottom()
    {
        var format = new ValueFormat { Rules = [new FormatRule { Operator = FilterOperator.LessThanOrEqual, Value = 5, ShowOnChart = true }] };

        var band = Assert.Single(Chart(format).Bands);

        Assert.Equal((null, 5d, Theme.ColorAt(0)), (band.From, band.To, Theme.ColorOf(band.Color))); // no color: the accent
    }

    [Fact]
    public async Task Each_series_knows_its_measure_to_take_its_format()
    {
        var model = SemanticModel.For(new[] { ("Nord", "Web", 1m), ("Sud", "Shop", 2m) }.Select(t => new { Region = t.Item1, Channel = t.Item2, Amount = t.Item3 }), "m")
            .Column(s => s.Region, "Région")
            .Column(s => s.Channel, "Canal")
            .Column(s => s.Amount, "CA");
        var visual = new VisualDefinition { Model = "m", Axis = [new("Region")], Legend = new("Channel"), Values = [new("Amount", Aggregation.Average)] };

        var chart = await VisualPipeline.DescribeAsync(model, visual);

        Assert.All(chart.Series, s => Assert.Equal("Amount.Average", s.MeasureKey));
    }

    [Fact]
    public void Showing_a_zone_is_saved_only_when_chosen()
    {
        var shown = new FormatRule { Operator = FilterOperator.GreaterThan, Value = 1, ShowOnChart = true };
        string Json(FormatRule rule) => ReportSerializer.Serialize(new ReportDefinition
        {
            Pages = [new() { Visuals = [new VisualDefinition { Values = [new("Amount") { Format = new ValueFormat { Rules = [rule] } }] }] }],
        });

        Assert.True(ReportSerializer.Deserialize(Json(shown)).Visuals[0].Values[0].Format!.Rules[0].ShowOnChart);
        Assert.DoesNotContain("showOnChart", Json(shown with { ShowOnChart = false }));
    }
}
