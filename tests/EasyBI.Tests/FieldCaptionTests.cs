namespace EasyBI.Tests;

/// <summary>A field renamed for one visual (<see cref="FieldRef.Caption"/>, <see cref="MeasureRef.Caption"/>): shown, never queried.</summary>
public class FieldCaptionTests
{
    private sealed record Sale(string Region, string Channel, decimal Amount);

    private static readonly Sale[] Sales = [new("North", "Web", 100m), new("North", "Shop", 200m), new("South", "Web", 50m)];

    private static QueryableSemanticModel<Sale> Model() =>
        SemanticModel.For(Sales, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Amount");

    private static readonly VisualDefinition Renamed = new()
    {
        Id = "renamed",
        Model = "sales",
        Type = VisualType.Bar,
        Axis = [new("Region") { Caption = "Zone" }],
        Legend = new("Channel") { Caption = "Sold on" },
        Values = [new("Amount") { Caption = "Revenue" }],
    };

    [Fact]
    public async Task A_chart_shows_the_names_the_visual_gives_its_fields()
    {
        var chart = await VisualPipeline.DescribeAsync(Model(), Renamed with { Legend = null });

        Assert.Equal("Zone", chart.X!.Caption);
        Assert.Equal(["Revenue"], chart.Series.Select(s => s.Name));
    }

    [Fact]
    public async Task A_table_and_a_matrix_show_the_names_the_visual_gives_its_fields()
    {
        var table = await VisualPipeline.DescribeAsync(Model(), Renamed with { Type = VisualType.Table });
        var matrix = (await VisualPipeline.DescribeAsync(Model(), Renamed with { Type = VisualType.Matrix })).Matrix!.Data;

        Assert.Equal(["Zone", "Sold on", "Revenue"], table.Table!.Data.Columns.Select(c => c.Caption));
        Assert.Equal(["Zone"], matrix.RowCaptions);
        Assert.Equal(("Sold on", "Revenue"), (matrix.ColumnCaption, matrix.Measures[0].Caption));
    }

    [Fact]
    public async Task A_value_also_in_the_tooltip_keeps_the_name_of_the_one_drawn()
    {
        var visual = Renamed with { Legend = null, Values = [new("Amount")], Tooltip = new() { Values = [new("Amount") { Caption = "Sold" }] } };
        var chart = await VisualPipeline.DescribeAsync(Model(), visual);

        Assert.Equal(["Amount"], chart.Series.Select(s => s.Name));
    }

    [Fact]
    public async Task A_name_given_to_a_value_compared_over_time_replaces_its_whole_name()
    {
        var visual = Renamed with { Legend = null, Values = [new("Amount") { Caption = "Growth", Time = new() { Period = TimeIds.LastYear, Show = TimeIds.PercentChange } }] };
        var chart = await VisualPipeline.DescribeAsync(Model(), visual);

        Assert.Equal(["Growth"], chart.Series.Select(s => s.Name));
    }

    [Fact]
    public void A_name_given_to_a_field_does_not_change_the_query_nor_the_field()
    {
        var plain = Renamed with { Axis = [new("Region")], Legend = new("Channel"), Values = [new("Amount")] };

        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(plain.ToQuery()), System.Text.Json.JsonSerializer.Serialize(Renamed.ToQuery()));
        Assert.Equal(new FieldRef("Region"), Renamed.Axis[0]);
    }

    [Fact]
    public void A_name_given_to_a_field_is_saved_with_the_report_and_left_out_without_one()
    {
        var report = new ReportDefinition { Pages = [new() { Visuals = [Renamed] }] };

        var json = ReportSerializer.Serialize(report);
        var visual = ReportSerializer.Deserialize(json).Pages[0].Visuals[0];

        Assert.Equal(("Zone", "Sold on", "Revenue"), (visual.Axis[0].Caption, visual.Legend!.Caption, visual.Values[0].Caption));
        Assert.DoesNotContain("caption", ReportSerializer.Serialize(report with { Pages = [new() { Visuals = [Renamed with { Axis = [new("Region")], Legend = null, Values = [new("Amount")] }] }] }), StringComparison.OrdinalIgnoreCase);
    }
}
