namespace EasyBI.Tests;

/// <summary>Scatter charts: a measure on X, one on Y, one for the size, a point per value of the detail and the legend.</summary>
public class ScatterTests
{
    private sealed record Sale(string Product, string Channel, decimal Amount, decimal Cost, int Quantity);

    private static readonly Sale[] Sales =
    [
        new("A", "Web", 100m, 40m, 4),
        new("B", "Web", 200m, 150m, 1),
        new("C", "Shop", 50m, 10m, 16),
        new("C", "Shop", 50m, 10m, 0),
    ];

    private static QueryableSemanticModel<Sale> Model() =>
        SemanticModel.For(Sales, "sales")
            .Column(s => s.Product, "Product")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Revenue", format: "N0")
            .Column(s => s.Cost, "Cost", format: "N2")
            .Column(s => s.Quantity, "Units");

    private static readonly VisualDefinition Scatter = new()
    {
        Model = "sales",
        Type = VisualType.Scatter,
        Axis = [new("Product")],
        X = new("Amount"),
        Values = [new("Cost")],
        Size = new("Quantity"),
    };

    private static VisualDescription Describe(VisualDefinition visual, VisualTypeCatalog? types = null) =>
        VisualPipeline.DescribeAsync(Model(), visual, types: types).GetAwaiter().GetResult();

    [Fact]
    public void A_point_per_detail_stands_where_its_two_measures_say()
    {
        var chart = Describe(Scatter);

        Assert.Equal((AxisKind.Number, "Revenue", "N0"), (chart.X!.Kind, chart.X.Caption, chart.X.Format));
        Assert.Equal((AxisKind.Number, "N2"), (chart.Y[0].Kind, chart.Y[0].Format));
        Assert.Equal((0d, 16d, "Units"), (chart.Size!.Minimum, chart.Size.Maximum, chart.Size.Caption));
        Assert.Equal(["A", "B", "C"], chart.X.Categories);
        Assert.Equal([(100d, 40d, 4d), (200d, 150d, 1d), (100d, 20d, 16d)],
            Assert.Single(chart.Series).Points.Select(p => (p.X!.Value, p.Value!.Value, p.Size!.Value)));
    }

    [Fact]
    public void A_legend_colors_the_points_and_a_click_selects_one()
    {
        var chart = Describe(Scatter with { Legend = new("Channel") });

        var shop = chart.Series.ToList().FindIndex(s => s.Name == "Shop");
        var c = chart.X!.Categories.ToList().IndexOf("C");
        Assert.Equal([null, null, 20d], chart.Series[shop].Points.Select(p => p.Value));
        var element = SelectionFilters.Element(chart, new CategorySelection(c, shop))!;
        Assert.Equal([("Product", "C"), ("Channel", "Shop")], element.Fields.Select((f, i) => (f.Field, element.Keys[i]!)));
    }

    [Fact]
    public void Without_a_measure_on_X_the_points_stand_on_the_categories()
    {
        var chart = Describe(Scatter with { X = null, Size = null });

        Assert.Equal((AxisKind.Category, "Product"), (chart.X!.Kind, chart.X.Caption));
        Assert.Null(chart.Size);
        Assert.All(chart.Series[0].Points, p => Assert.Null(p.X));
    }

    [Fact]
    public void A_point_without_a_place_on_X_is_missing()
    {
        var chart = VisualPipeline.Describe(Scatter with { Size = null }, new VisualData(new ResultSet(
            [new("Product", "Product", ResultRole.Dimension, DataType.Text), new("Cost", "Cost", ResultRole.Measure, DataType.Number), new("Amount", "Revenue", ResultRole.Measure, DataType.Number)],
            [["A", 1d, null], ["B", 2d, double.NaN], ["C", 3d, 30d]])));

        Assert.Equal([null, null, 3d], chart.Series[0].Points.Select(p => p.Value));
    }

    [Fact]
    public void Tooltips_tell_the_detail_and_the_three_measures()
    {
        var tooltip = Tooltips.Build(Describe(Scatter), BiTheme.Default, 0, [0])!;

        Assert.Equal("A", tooltip.Title);
        Assert.Equal([("Cost", "40.00"), ("Revenue", "100"), ("Units", "4")], tooltip.Items.Select(i => (i.Label, i.Value)));
    }

    [Fact]
    public void The_area_of_a_point_follows_its_size()
    {
        var chart = Describe(Scatter);
        double Size(double? value) => ChartFitting.PointSize(chart.Size, value);

        Assert.Equal(ChartFitting.MaxPointSize, Size(16));
        Assert.Equal(ChartFitting.MaxPointSize / 2, Size(4)); // a quarter of the area
        Assert.Equal(ChartFitting.MinPointSize, Size(0));
        Assert.Equal(ChartFitting.MinPointSize, Size(null));
        Assert.Equal(ChartFitting.DefaultPointSize, ChartFitting.PointSize(null, 5));
    }

    [Fact]
    public void Points_placed_by_a_measure_are_never_joined_by_a_line()
    {
        var mixed = Scatter with { Values = [new("Cost") { SeriesType = VisualType.Line }] };

        Assert.Equal(VisualType.Scatter, Describe(mixed).Series[0].Type);
        Assert.Equal(VisualType.Line, Describe(mixed with { X = null }).Series[0].Type);
    }

    [Fact]
    public void Only_the_types_that_use_them_take_X_and_a_size()
    {
        Assert.Null(VisualValidator.Validate(Scatter));
        Assert.Equal("X axis is not used by this type of visual", Refused(Scatter with { Type = VisualType.Bar, Size = null }));
        Assert.Equal("Size is not used by this type of visual", Refused(Scatter with { Type = VisualType.Bar, X = null }));

        static string Refused(VisualDefinition visual) => VisualValidator.Validate(visual)!;
    }

    [Fact]
    public void A_type_of_the_application_can_take_X_and_a_size()
    {
        var bubbles = new VisualType("acme.bubbles");
        var types = new VisualTypeCatalog().Add(new(bubbles, "Bubbles") { X = new() { MinFields = 1, MaxFields = 1 }, Size = new() { MaxFields = 1 } });

        Assert.NotNull(VisualValidator.Validate(Scatter with { Type = bubbles, X = null }, types));
        Assert.Null(VisualValidator.Validate(Scatter with { Type = bubbles }, types));
        Assert.Equal((AxisKind.Number, 100d), (Describe(Scatter with { Type = bubbles }, types).X!.Kind, Describe(Scatter with { Type = bubbles }, types).Series[0].Points[0].X));
    }

    [Fact]
    public void A_report_keeps_X_and_the_size_and_writes_neither_for_other_visuals()
    {
        var json = ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Visuals = [Scatter] }] });
        var read = ReportSerializer.Deserialize(json).Visuals[0];

        Assert.Equal((Scatter.X, Scatter.Size), (read.X, read.Size));
        Assert.DoesNotContain("\"measures\": [\n        {", json.Replace("\r", "")); // computed, not saved
        var bars = ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Visuals = [Scatter with { X = null, Size = null }] }] });
        Assert.DoesNotContain("\"x\"", bars);
        Assert.DoesNotContain("\"size\"", bars);
    }

    [Fact]
    public async Task The_measures_of_X_and_the_size_are_checked_calculated_and_renamed_like_the_values()
    {
        var ratio = new CalculatedMeasure { Name = "ratio", Caption = "Ratio", Model = "sales", Formula = "[Cost] / [Amount]" };
        var visual = Scatter with { X = new("ratio"), Sort = new("ratio") };
        var measures = new MeasureContext();
        measures.Set(ratio);

        Assert.Equal([ratio], measures.UsedBy(visual));
        Assert.Equal([0.4, 0.75, 0.2], (await VisualPipeline.DescribeAsync(Model(), visual with { Sort = null }, [ratio])).Series[0].Points.Select(p => p.X));
        Assert.Empty(ReportValidator.Validate(new ReportDefinition { Pages = [new() { Visuals = [visual] }], Measures = [ratio] }, [Model().Metadata]));
        Assert.Contains(ReportValidator.Validate(new ReportDefinition { Pages = [new() { Visuals = [Scatter with { Size = new("Missing") }] }] }, [Model().Metadata]), p => p.Contains("Missing"));
        Assert.True(new VisualChange(Scatter, visual).FieldsChanged);
        Assert.True(new VisualChange(Scatter, Scatter with { Size = null }).FieldsChanged);

        // Pasted where another measure has the same name: the copied one takes a new name, on X too
        var target = new MeasureContext();
        target.Set(ratio with { Formula = "[Amount]" });
        var pasted = Assert.Single(VisualTransfer.Paste(VisualTransfer.Copy([visual with { Size = new("ratio") }], measures), target, _ => true)).Visual;
        Assert.NotEqual("ratio", pasted.X!.Measure);
        Assert.Equal("[Cost] / [Amount]", target.Find("sales", pasted.X.Measure)!.Formula);
        Assert.Equal((pasted.X.Measure, pasted.X.Measure), (pasted.Size!.Measure, pasted.Sort!.Key));
        Assert.Equal("Cost", pasted.Values[0].Measure);
    }
}
