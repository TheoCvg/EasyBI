using System.Text.Json;

namespace EasyBI.Tests;

/// <summary>The description of a visual: complete for a connector, and the same once it traveled as JSON.</summary>
public class VisualDescriptionTests
{
    private sealed record Sale(DateTime Date, string Region, string Channel, bool Online, decimal Amount);

    private static readonly Sale[] Sales =
    [
        new(new(2024, 1, 10), "North", "Web", true, 100m),
        new(new(2024, 2, 10), "North", "Shop", false, 200m),
        new(new(2024, 2, 20), "South", "Web", true, 50m),
    ];

    private static QueryableSemanticModel<Sale> Model() =>
        SemanticModel.For(Sales, "sales")
            .Dimension(s => s.Date, "Date")
            .Dimension(s => s.Region, "Region")
            .Dimension(s => s.Channel, "Channel")
            .Dimension(s => s.Online, "Online")
            .Measure(s => s.Amount, "Revenue", format: "N0");

    private static readonly ValueFormat Format = new()
    {
        Rules = [new FormatRule { Operator = FilterOperator.GreaterThan, Value = 150, Color = ThemeColors.Success, ShowOnChart = true }],
        Scale = new ColorScale { Minimum = ThemeColors.Error, Maximum = "#FFFFFF" },
    };

    private static readonly VisualDefinition ByRegion = new()
    {
        Id = "regions",
        Title = "Revenue by region",
        Model = "sales",
        Type = VisualType.Bar,
        Axis = [new("Region")],
        Values = [new("Amount") { Format = Format }],
    };

    private static Task<VisualDescription> DescribeAsync(VisualDefinition visual) => VisualPipeline.DescribeAsync(Model(), visual);

    private static VisualDescription Traveled(VisualDescription visual) => DataSerializer.DeserializeDescription(DataSerializer.Serialize(visual));

    public static TheoryData<string, VisualDefinition> Visuals => new()
    {
        { "bars", ByRegion },
        { "stacked bars by month and region with a line", ByRegion with
        {
            Type = VisualType.StackedBar,
            Axis = [new("Date", DateGrain.Month), new("Region")],
            Legend = new("Online"),
            Values = [new("Amount") { Format = Format }, new("Amount", Aggregation.Average) { SeriesType = VisualType.Line, SecondaryAxis = true }],
            Tooltip = new() { ShowPercent = true, Template = "{category}", Values = [new("Amount", Aggregation.Max)] },
        } },
        { "a line by day", ByRegion with { Type = VisualType.Line, Axis = [new("Date")] } },
        { "bars along a scale of months", ByRegion with { Axis = [new("Date", DateGrain.Month)], AxisScale = AxisScale.Continuous } },
        { "a scatter", ByRegion with { Type = VisualType.Scatter, X = new("Amount", Aggregation.Average), Size = new("Amount", Aggregation.Max), Legend = new("Channel") } },
        { "a donut", ByRegion with { Type = VisualType.Donut, LegendPosition = ChartLegend.Left } },
        { "a waterfall", ByRegion with { Type = VisualType.Waterfall } },
        { "a KPI", ByRegion with { Type = VisualType.Kpi, Axis = [] } },
        { "a gauge", ByRegion with { Type = VisualType.Gauge, Axis = [], Gauge = new() { Maximum = 500, Target = 400 } } },
        { "a table", ByRegion with { Type = VisualType.Table, Axis = [new("Region"), new("Date", DateGrain.Quarter)] } },
        { "a matrix", ByRegion with { Type = VisualType.Matrix, Legend = new("Channel") } },
        { "a type of the application", ByRegion with { Type = new VisualType("test.ranking"), Extensions = new Dictionary<string, string> { ["test.ranking"] = "{}" } } },
        { "a text", new VisualDefinition { Type = VisualType.Text, Text = new TextContent { Text = "Hello" } } },
        { "an image", new VisualDefinition { Type = VisualType.Image, Image = new ImageContent { Data = "AQID" } } },
    };

    [Theory]
    [MemberData(nameof(Visuals))]
    public async Task A_description_is_the_same_once_it_traveled_as_json(string name, VisualDefinition visual)
    {
        var description = visual.Type.IsContent() ? VisualPipeline.Describe(visual) : await DescribeAsync(visual);

        var json = DataSerializer.Serialize(description);

        Assert.True(json == DataSerializer.Serialize(DataSerializer.DeserializeDescription(json)), name);
        Assert.Equal((visual.Type, visual.Id, visual.Title), (Traveled(description).Type, Traveled(description).Id, Traveled(description).Title));
    }

    [Fact]
    public async Task A_chart_is_described_by_its_axes_series_and_points()
    {
        var json = JsonDocument.Parse(DataSerializer.Serialize(await DescribeAsync(ByRegion))).RootElement;

        Assert.Equal("Region", json.GetProperty("x").GetProperty("caption").GetString());
        Assert.Equal(["North", "South"], json.GetProperty("x").GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal((0, "N0"), (json.GetProperty("y")[0].GetProperty("minimum").GetDouble(), json.GetProperty("y")[0].GetProperty("format").GetString()));
        var points = json.GetProperty("series")[0].GetProperty("points");
        Assert.Equal([300d, 50d], points.EnumerateArray().Select(p => p.GetProperty("value").GetDouble()));
        Assert.Equal("success", points[0].GetProperty("color").GetString()); // a theme color keeps its name
        Assert.Equal("Auto", json.GetProperty("legend").GetProperty("position").GetString(), ignoreCase: true);
        Assert.False(json.TryGetProperty("table", out _));
    }

    [Fact]
    public async Task The_theme_gives_its_colors_to_a_description_when_it_is_drawn()
    {
        var chart = Traveled(await DescribeAsync(ByRegion));

        var color = chart.Series[0].Points[0].Color;

        Assert.Equal("#00AA00", (BiTheme.Default with { Success = "#00AA00" }).ColorOf(color));
        Assert.Equal("#005500", (BiTheme.Default with { Success = "#005500" }).ColorOf(color));
    }

    [Theory]
    [InlineData("Bar")]
    [InlineData("StackedBar")]
    [InlineData("Table")]
    public void A_scale_leaves_out_the_values_that_are_no_numbers(string type)
    {
        var scale = new ValueFormat { Scale = new ColorScale { Minimum = "#000000", Maximum = "#FFFFFF" } };
        var visual = new VisualDefinition { Type = new VisualType(type), Axis = [new("Region")], Values = [new("Rate") { Format = scale }] };

        var traveled = Traveled(Charts.Describe(visual, Charts.Keys("A", "B", "C", "D"), new Charts.Measure([1, double.NaN, 3, double.PositiveInfinity])));

        var colors = type == "Table" ? traveled.Table!.Styles!.Select(row => row[1]!.Background)
            : type == "Bar" ? traveled.Series[0].Points.Select(p => p.Color)
            : Enumerable.Range(0, 4).Select(c => traveled.Outlines.FirstOrDefault(o => o.Category == c)?.Color);
        // The infinite value takes the end of the scale, like the largest one
        Assert.Equal(["#000000", null, "#FFFFFF", "#FFFFFF"], colors.Select(BiTheme.Default.ColorOf));
    }

    [Fact]
    public void A_kpi_showing_a_measure_twice_gives_each_its_format()
    {
        var kpi = Charts.Describe(
            new VisualDefinition { Type = VisualType.Kpi, Values = [new("Amount") { Format = new() { Color = "#111111" } }, new("Amount") { Format = new() { Color = "#222222" } }] },
            [[]], new([1]), new([1]));

        Assert.Equal(["#111111", "#222222"], kpi.Values.Select(v => v.Style!.Foreground!.Color));
    }

    [Fact]
    public async Task Clicking_a_day_of_a_description_that_traveled_filters_on_it()
    {
        var chart = await DescribeAsync(ByRegion with { Type = VisualType.Line, Axis = [new("Date")] });
        var (local, remote) = (new FilterContext(), new FilterContext());

        local.Select(chart, new CategorySelection(1));
        remote.Select(Traveled(chart), new CategorySelection(1));

        Assert.Equal(Assert.Single(local.Selections[0].Filters).Values, Assert.Single(remote.Selections[0].Filters).Values);
        Assert.Equal(new CategorySelection(1), Assert.Single(remote.HighlightFor(chart)!));
    }

    [Fact]
    public async Task Clicking_a_description_that_traveled_filters_like_the_original()
    {
        var byMonth = ByRegion with { Axis = [new("Date", DateGrain.Month)], Legend = new("Online") };
        var chart = await DescribeAsync(byMonth);
        var (local, remote) = (new FilterContext(), new FilterContext());

        local.Select(chart, new CategorySelection(1, 0));
        remote.Select(Traveled(chart), new CategorySelection(1, 0));

        Assert.Equal(local.Selections[0].Describe(Model().Metadata), remote.Selections[0].Describe(Model().Metadata));
        Assert.Equal(local.Selections[0].Filters.SelectMany(f => f.Values), remote.Selections[0].Filters.SelectMany(f => f.Values));
        // ...and what one selected is highlighted in the other
        Assert.Equal(new CategorySelection(1, 0), Assert.Single(remote.HighlightFor(chart)!));
        Assert.Equal(new CategorySelection(1, 0), Assert.Single(local.HighlightFor(Traveled(chart))!));
    }

    [Fact]
    public async Task What_the_user_acted_on_travels_too()
    {
        var chart = await DescribeAsync(ByRegion);
        var variables = new VariableContext();
        variables.Load([new ReportVariable { Name = "N", Model = "sales", Formula = "10" }]);
        var context = InteractionContext.Create(ByRegion, chart, new CategorySelection(1), new FilterContext(), variables);

        var read = DataSerializer.DeserializeInteraction(DataSerializer.Serialize(context));

        Assert.Equal(["South"], read.Element!.Values);
        Assert.Equal("Amount", read.Measure!.Measure);
        Assert.Equal(context.DataFilters.Select(f => (f.Field, f.Values[0])), read.DataFilters.Select(f => (f.Field, f.Values[0])));
        Assert.Equal(context.Parameters, read.Parameters);
        Assert.Equal("regions", read.Visual.Id);
    }

    [Fact]
    public void A_selection_says_its_kind_in_json()
    {
        DataSelection[] selections = [new CategorySelection(2, 1), new RowSelection(3), new MatrixSelection(null, 4)];

        var json = JsonSerializer.Serialize(selections, DataSerializer.Options);

        Assert.Equal(selections, JsonSerializer.Deserialize<DataSelection[]>(json, DataSerializer.Options)!);
        Assert.Contains("\"kind\":\"row\"", json.Replace(" ", ""));
    }

    [Fact]
    public async Task A_type_EasyBI_does_not_know_gets_a_chart_and_the_rows_of_its_query()
    {
        var ranking = await DescribeAsync(ByRegion with { Type = new VisualType("test.ranking") });

        Assert.Equal(["North", "South"], ranking.X!.Categories);
        Assert.Equal(["North", "South"], ranking.Table!.Data.Rows.Select(r => r[0]));
    }

    [Fact]
    public async Task A_visual_that_hides_its_tooltips_describes_none()
    {
        Assert.Null((await DescribeAsync(ByRegion with { Tooltip = new() { IsHidden = true } })).Tooltip);
        Assert.NotNull((await DescribeAsync(ByRegion)).Tooltip);
    }
}
