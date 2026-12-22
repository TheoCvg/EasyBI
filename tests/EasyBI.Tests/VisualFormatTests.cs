namespace EasyBI.Tests;

/// <summary>The look of a visual (the Format tab): applied to its description, whatever the connector.</summary>
public class VisualFormatTests
{
    private static VisualDefinition Bars(VisualFormat format, VisualType? type = null) =>
        new() { Type = type ?? VisualType.Bar, Axis = [new("Region")], Values = [new("Amount")], Format = format };

    private static VisualDescription Describe(VisualDefinition visual, params string[] regions) =>
        Charts.Describe(visual, Charts.Keys(regions), new Charts.Measure([.. regions.Select((_, i) => (double?)(1000 * (i + 1)))], Format: "N0"));

    [Fact]
    public void A_color_follows_its_category_wherever_it_stands()
    {
        var visual = Bars(new() { Colors = [new("Region", "#D64550") { Value = "North" }] });

        Assert.Equal([(ColorRef?)"#D64550", null], Describe(visual, "North", "South").Series[0].Points.Select(p => p.Color));
        Assert.Equal([null, (ColorRef?)"#D64550"], Describe(visual, "South", "North").Series[0].Points.Select(p => p.Color));
    }

    [Fact]
    public void The_color_of_a_conditional_format_wins_over_the_one_of_the_category()
    {
        var visual = Bars(new() { Colors = [new("Region", "#D64550") { Value = "North" }] }) with
        {
            Values = [new("Amount") { Format = new() { Rules = [new() { Operator = FilterOperator.GreaterThan, Value = 500, Color = ThemeColors.Success }] } }],
        };

        Assert.Equal((ColorRef?)ThemeColors.Success, Describe(visual, "North").Series[0].Points[0].Color);
    }

    [Fact]
    public void A_series_takes_the_color_of_its_legend_value_or_of_its_measure()
    {
        var byLegend = new VisualDefinition
        {
            Axis = [new("Region")], Legend = new("Channel"), Values = [new("Amount")],
            Format = new() { Colors = [new("Channel", "#00AA00") { Value = "Web" }] },
        };
        var split = Charts.Describe(byLegend, [["North", "Shop"], ["North", "Web"]], new Charts.Measure([1, 2]));
        Assert.Equal([("Shop", null), ("Web", (ColorRef?)"#00AA00")], split.Series.Select(s => (s.Name, s.Color)));

        var byMeasure = new VisualDefinition { Axis = [new("Region")], Values = [new("Amount"), new("Cost")], Format = new() { Colors = [new("Cost", ThemeColors.Series(4))] } };
        Assert.Equal([null, (ColorRef?)"series4"], Charts.Describe(byMeasure, Charts.Keys("North"), new([1]), new([2])).Series.Select(s => s.Color));
    }

    [Fact]
    public void A_palette_color_is_the_theme_s()
    {
        var theme = BiTheme.Default;

        Assert.Equal(theme.ColorAt(2), theme.Resolve(ThemeColors.Series(3)));
    }

    [Fact]
    public void An_axis_takes_its_title_its_bounds_and_its_number_format()
    {
        var chart = Describe(Bars(new() { XAxis = new() { HideTitle = true, ShowGridLines = true }, YAxis = new() { Title = "Euros", Minimum = -500, Maximum = 5000, NumberFormat = "#,##0,K", ShowGridLines = false } }), "North", "South");

        Assert.Equal((null, true, false), (chart.X!.Caption, chart.X.HasGridLines, chart.X.IsHidden));
        var y = chart.Y[0];
        Assert.Equal(("Euros", -500d, 5000d, "#,##0,K", false), (y.Caption, y.Minimum, y.Maximum, y.Format, y.HasGridLines));
    }

    [Fact]
    public void Bounds_that_contradict_each_other_are_ignored()
    {
        var plain = Describe(Bars(new()), "North").Y[0];
        var axis = Describe(Bars(new() { YAxis = new() { Minimum = 10, Maximum = 5 } }), "North").Y[0];

        Assert.Equal((plain.Minimum, plain.Maximum), (axis.Minimum, axis.Maximum));
        // The maximum asked is under the zero bars start at: the axis lets it go
        var below = Describe(Bars(new() { YAxis = new() { Maximum = -5 } }), "North").Y[0];
        Assert.Equal((null, -5d), (below.Minimum, below.Maximum));
    }

    [Fact]
    public void Data_labels_are_the_values_in_the_format_asked_or_the_measure_s()
    {
        Assert.Equal("1K", Describe(Bars(new() { DataLabels = new() { IsShown = true, NumberFormat = "#,##0,K" } }), "North").Series[0].Points[0].Label);
        Assert.Equal("1,000", Describe(Bars(new() { DataLabels = new() { IsShown = true } }), "North").Series[0].Points[0].Label);

        var none = Describe(Bars(new() { DataLabels = new() { NumberFormat = "N2" } }), "North").Series[0];
        Assert.Equal((null, null), (none.LabelPosition, none.Points[0].Label));
    }

    [Fact]
    public void A_format_that_cannot_be_read_does_not_fail_the_visual()
    {
        var chart = Describe(Bars(new() { DataLabels = new() { IsShown = true, NumberFormat = "Q" }, YAxis = new() { NumberFormat = "Q" } }), "North");

        Assert.Equal(("1,000", "N0"), (chart.Series[0].Points[0].Label, chart.Y[0].Format));
    }

    [Theory]
    [InlineData("Bar", DataLabelPosition.Auto, DataLabelPosition.OutsideEnd)]
    [InlineData("Bar", DataLabelPosition.InsideBase, DataLabelPosition.InsideBase)]
    [InlineData("StackedBar", DataLabelPosition.Auto, DataLabelPosition.Center)]
    [InlineData("StackedBar", DataLabelPosition.OutsideEnd, DataLabelPosition.InsideEnd)]
    [InlineData("Pie", DataLabelPosition.Auto, DataLabelPosition.Center)]
    [InlineData("Waterfall", DataLabelPosition.Center, DataLabelPosition.OutsideEnd)]
    public void A_label_stands_where_its_chart_has_room(string type, DataLabelPosition asked, DataLabelPosition drawn)
    {
        var chart = Describe(Bars(new() { DataLabels = new() { IsShown = true, Position = asked } }, new VisualType(type)), "North", "South");

        Assert.All(chart.Series, s => Assert.Equal(drawn, s.LabelPosition));
    }

    [Fact]
    public void Labels_are_thinned_out_where_they_would_cover_each_other()
    {
        var regions = Enumerable.Range(0, 60).Select(i => $"R{i}").ToArray();
        var chart = Describe(Bars(new() { DataLabels = new() { IsShown = true, NumberFormat = "#,##0.00" } }), regions);

        Assert.True(ChartFitting.Cartesian(chart, 400, 300).DataLabelStep > 1);
        Assert.Equal(1, ChartFitting.Cartesian(Describe(Bars(new() { DataLabels = new() { IsShown = true } }), "North", "South"), 400, 300).DataLabelStep);
    }

    [Fact]
    public void A_report_only_writes_the_format_it_uses()
    {
        var plain = ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Id = "p", Visuals = [Bars(null!)] }] });
        Assert.DoesNotContain("\"format\"", plain);

        var format = new VisualFormat
        {
            Title = new() { Subtitle = "In euros", Alignment = TextAlign.Center },
            YAxis = new() { IsHidden = true },
            Colors = [new("Region", "#D64550") { Value = "" }],
        };
        var json = ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Id = "p", Visuals = [Bars(format)] }] });
        Assert.DoesNotContain("\"frame\"", json);
        var read = ReportSerializer.Deserialize(json).Pages[0].Visuals[0].Format!;
        Assert.Equal(format with { Colors = null }, read with { Colors = null });
        Assert.Equal(format.Colors, read.Colors);
    }

    [Fact]
    public void A_subtitle_may_write_braces()
    {
        var model = SemanticModel.For(new[] { new { Region = "North", Amount = 1m } }, "sales");
        var visual = Bars(new() { Title = new() { Subtitle = "set {a}" } }) with { Model = "sales" };

        Assert.Empty(ReportValidator.Validate(new ReportDefinition { Pages = [new() { Visuals = [visual] }] }, [model.Metadata]));
    }

    [Fact]
    public void A_format_that_says_nothing_is_none()
    {
        Assert.Null(new VisualFormat { Title = new(), XAxis = new(), Colors = [] }.Simplified());
        Assert.Equal(new VisualFormat { Frame = new() { CornerRadius = 0 } }, new VisualFormat { YAxis = new(), Frame = new() { CornerRadius = 0 } }.Simplified());
    }
}
