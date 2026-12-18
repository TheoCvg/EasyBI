
namespace EasyBI.Tests;

/// <summary>The steps of a waterfall and its rules.</summary>
public class WaterfallTests
{
    [Fact]
    public void Each_step_starts_where_the_running_total_stands_and_the_last_one_shows_the_total()
    {
        var waterfall = Charts.Of(VisualType.Waterfall, ["Jan", "Feb", "Mar"], ("Profit", [100, -30, null]));

        var steps = waterfall.Series[0].Points;

        Assert.Equal(
            [
                (0, 100, false),
                (100, 70, false),
                (70, 70, false), // missing: flat
                (0, 70, true),
            ],
            steps.Select(s => (s.Start!.Value, s.End, s.IsTotal)));
        Assert.Equal(["Jan", "Feb", "Mar", "Total"], waterfall.X!.Categories);
        Assert.Equal([100, -30, null, 70], steps.Select(s => s.Value));
        Assert.Equal(3, waterfall.X.CategoryValues.Count); // the total is no category
        Assert.Equal(ChartLegend.Hidden, waterfall.Legend!.Position);
    }

    [Fact]
    public void A_waterfall_needs_an_axis_and_a_single_value_without_legend()
    {
        var waterfall = new VisualDefinition { Type = VisualType.Waterfall, Axis = [new("Month")], Values = [new("Profit")] };

        Assert.Null(VisualValidator.Validate(waterfall));
        Assert.NotNull(VisualValidator.Validate(waterfall with { Axis = [] }));
        Assert.NotNull(VisualValidator.Validate(waterfall with { Legend = new("Region") }));
        Assert.NotNull(VisualValidator.Validate(waterfall with { Values = [new("Profit"), new("Cost")] }));
    }
}
