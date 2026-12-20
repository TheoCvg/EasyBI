using System.Text.Json;

namespace EasyBI.Tests;

/// <summary>What the report format (<c>easybi/v2</c>) writes, and what it refuses to read.</summary>
public class ReportFormatTests
{
    private static string Compact(ReportDefinition report) => JsonSerializer.Serialize(JsonDocument.Parse(ReportSerializer.Serialize(report)));

    [Fact]
    public void A_report_only_writes_what_it_uses()
    {
        Assert.Equal("""{"schema":"easybi/v2","pages":[]}""", Compact(new ReportDefinition()));

        var visual = new VisualDefinition { Id = "v", Model = "sales", Axis = [new("Region")], Values = [new("Amount")], Sort = new("Amount") };

        Assert.Equal(
            """{"schema":"easybi/v2","pages":[{"id":"p","visuals":[{"id":"v","model":"sales","type":"Bar","axis":[{"field":"Region"}],"values":[{"measure":"Amount"}],"sort":{"key":"Amount"}}]}]}""",
            Compact(new ReportDefinition { Pages = [new() { Id = "p", Visuals = [visual] }] }));
    }

    [Fact]
    public void A_page_keeps_its_filters_and_its_layout()
    {
        var page = new ReportPage
        {
            Title = "Overview",
            Visuals = [new() { Id = "t", Type = VisualType.Text }, new() { Id = "i", Type = VisualType.Image }],
            Filters = [new("sales", new("Region", FilterOperator.In, ["North"]))],
            Layout = new()
            {
                Bands =
                [
                    new() { Items = [LayoutNode.Row(new() { VisualId = "t", ColumnSpan = 8, RowSpan = 1 }, LayoutNode.Item())] },
                    new() { Mode = BandMode.Wrap, Items = [new() { VisualId = "i", Width = 420 }] },
                ],
            },
        };
        var json = ReportSerializer.Serialize(new ReportDefinition { Pages = [page, new() { Title = "Details", Visuals = [new() { Id = "d" }] }] });
        var back = ReportSerializer.Deserialize(json);

        Assert.Equal([(page.Id, "Overview"), (back.Pages[1].Id, "Details")], back.Pages.Select(p => (p.Id, p.Title)));
        Assert.Equal(["t", "i", "d"], back.Visuals.Select(v => v.Id));
        Assert.Equal("Region", Assert.Single(back.Pages[0].Filters).Filter.Field);
        Assert.Null(back.Pages[1].Layout);
        var line = back.Pages[0].Layout!.Bands[0].Items[0];
        Assert.Equal((SplitDirection.Row, "t", 8, 1), (line.Split!.Value, line.Children[0].VisualId, line.Children[0].ColumnSpan, line.Children[0].RowSpan));
        Assert.Equal((BandMode.Wrap, 420d), (back.Pages[0].Layout!.Bands[1].Mode, back.Pages[0].Layout!.Bands[1].Items[0].Width));
        // Neither the ids of operations nor what is greedy
        Assert.DoesNotContain(page.Layout.Bands[0].Id, json);
        Assert.DoesNotContain("\"children\": []", json);
    }

    [Fact]
    public void The_filters_of_a_page_are_checked_with_its_name()
    {
        var model = new ModelMetadata("sales", "Sales", [new("Region", "Region", FieldKind.Column, DataType.Text)]);
        ReportPage Page(string source, string field) => new() { Title = "Overview", Filters = [new(source, new(field, FilterOperator.In, ["North"]))] };

        Assert.Empty(ReportValidator.Validate(new() { Pages = [Page("sales", "Region")] }, [model]));
        Assert.Contains("“Overview”", Assert.Single(ReportValidator.Validate(new() { Pages = [Page("sales", "Country")] }, [model])));
        Assert.Contains("“Overview”", Assert.Single(ReportValidator.Validate(new() { Pages = [Page("stock", "Region")] }, [model])));
        Assert.Contains("“Page 2”", Assert.Single(ReportValidator.Validate(new() { Pages = [new(), Page("stock", "Region") with { Title = "" }] }, [model])));
    }

    [Fact]
    public void Two_pages_with_the_same_id_are_a_problem()
    {
        var page = new ReportPage { Title = "Overview" };

        Assert.Contains("“Copy”", Assert.Single(ReportValidator.Validate(new() { Pages = [page, page with { Title = "Copy" }, new()] }, [])));
    }

    [Fact]
    public void What_is_not_the_default_is_written_and_read_back()
    {
        var visual = new VisualDefinition
        {
            Axis = [new("Date", DateGrain.Month)],
            Values = [new("Amount", Aggregation.Average)],
            Filters = [new("Date", FilterOperator.Last, ["12"], DateGrain.Month)],
            Sort = new("Amount.Average", Descending: true),
        };

        var back = ReportSerializer.Deserialize(ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Visuals = [visual] }] })).Visuals[0];

        Assert.Equal(visual.Axis, back.Axis);
        Assert.Equal(visual.Values, back.Values);
        Assert.Equal(DateGrain.Month, back.Filters[0].Grain);
        Assert.Equal(visual.Sort, back.Sort);
        Assert.Empty(ReportSerializer.Deserialize("""{"schema":"easybi/v2","pages":[{"visuals":[{"type":"Bar"}]}]}""").Visuals[0].Filters);
    }

    [Fact]
    public void The_settings_of_renderers_are_objects_and_other_ones_texts()
    {
        var visual = new VisualDefinition { Id = "v", Type = VisualType.Pie, Extensions = new Dictionary<string, string> { ["notes"] = "to check", ["broken"] = "{not json" } }
            .WithRendererOption("LiveCharts2", "scrollable", true);

        var json = Compact(new ReportDefinition { Pages = [new() { Visuals = [visual] }] });
        var back = ReportSerializer.Deserialize(ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Visuals = [visual] }] })).Visuals[0];

        Assert.Contains("""{"notes":"to check","broken":"{not json","LiveCharts2":{"scrollable":true}}""", json);
        Assert.Equal(visual.Extensions, back.Extensions);
        Assert.Throws<JsonException>(() => ReportSerializer.Deserialize("""{"schema":"easybi/v2","pages":[{"visuals":[{"extensions":{"a":5}}]}]}"""));
    }

    [Fact]
    public void Unusual_settings_are_kept_or_left_out_but_never_make_a_report_unreadable()
    {
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 60)) + "1" + new string('}', 60);
        var visual = new VisualDefinition { Extensions = new Dictionary<string, string> { ["none"] = null!, ["deep"] = deep, ["half"] = """{"a":"\ud800"}""" } };

        var back = ReportSerializer.Deserialize(ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Visuals = [visual] }] })).Visuals[0];

        Assert.Equal(new Dictionary<string, string> { ["deep"] = deep, ["half"] = """{"a":"\ud800"}""" }, back.Extensions);
    }

    [Fact]
    public void Formats_tooltips_and_labels_do_not_write_their_empty_lists_but_filters_do()
    {
        var visual = new VisualDefinition
        {
            Id = "",
            Axis = [new("Region") { Labels = new Dictionary<string, string>() }],
            Values = [new("Amount") { Format = new ValueFormat { IsBold = true } }],
            Filters = [new("Region", FilterOperator.In, [])],
            Tooltip = new TooltipSettings { ShowPercent = true },
        };

        var json = Compact(new ReportDefinition { Pages = [new() { Visuals = [visual] }] });

        Assert.Contains(""""axis":[{"field":"Region"}],"values":[{"measure":"Amount","format":{"isBold":true}}],"filters":[{"field":"Region","operator":"In","values":[]}],"tooltip":{"showPercent":true}"""", json);
        // An empty id is not a new one at each opening
        Assert.Equal("", ReportSerializer.Deserialize(json).Visuals[0].Id);
    }

    [Fact]
    public void A_server_receives_the_keys_of_the_columns_it_returns()
    {
        var visual = new VisualDefinition { Axis = [new("Date", DateGrain.Quarter)], Values = [new("Amount") { Time = MeasureTime.PreviousYear }] };

        var json = DataSerializer.Serialize(visual.ToDataRequest());

        Assert.Contains("\"key\":\"Date.Quarter\"", json);
        Assert.Contains("\"key\":\"Amount.lastYear.value\"", json);
    }

    [Fact]
    public void The_settings_of_a_visual_travel_as_objects_too()
    {
        var visual = new VisualDefinition { Type = VisualType.Text, Text = new TextContent { Text = "Hello" } }.WithRendererOption("LiveCharts2", "scrollable", true);

        var json = DataSerializer.Serialize(VisualPipeline.Describe(visual));

        Assert.Contains("""{"LiveCharts2":{"scrollable":true}}""", json);
        Assert.True(DataSerializer.DeserializeDescription(json).GetRendererOption<bool>("LiveCharts2", "scrollable"));
    }

    [Theory]
    [InlineData("""{"schema":"easybi/v1","visuals":[{"values":[{"measure":"Amount","time":"PreviousYear"}]}]}""", "easybi/v1")]
    [InlineData("""{"schema":"easybi/v3","visuals":5}""", "easybi/v3")]
    [InlineData("""{"visuals":[]}""", "No schema")]
    [InlineData("""[]""", "No schema")]
    public void Another_version_is_refused_with_its_name(string json, string message) =>
        Assert.Contains(message, Assert.Throws<NotSupportedException>(() => ReportSerializer.Deserialize(json)).Message);

    [Fact]
    public void A_report_can_name_its_schema_for_an_editor() =>
        Assert.Equal("R", ReportSerializer.Deserialize("""{"$schema":"https://theocvg.github.io/EasyBI/dev/schemas/easybi-v2.json","schema":"easybi/v2","title":"R"}""").Title);
}
