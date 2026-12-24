using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace EasyBI.Tests;

/// <summary>The published schemas (<c>docs/schemas</c>) describe what the serializers write.</summary>
public class JsonSchemaTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "AGENTS.md"))) folder = folder.Parent ?? throw new InvalidOperationException("Repository not found.");
        return folder.FullName;
    }

    private static JsonObject Published(string file) => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "docs", "schemas", file)))!;

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Theory]
    [InlineData("easybi-v2.json")]
    [InlineData("easybi-data.json")]
    [InlineData("easybi-theme.json")]
    [InlineData("easybi-editor.json")]
    public void The_published_schemas_are_those_of_the_contracts(string file)
    {
        var path = Path.Combine(Root, "docs", "schemas", file);
        var schema = (file switch { "easybi-v2.json" => JsonSchemaGenerator.Report(), "easybi-theme.json" => JsonSchemaGenerator.Theme(), "easybi-editor.json" => JsonSchemaGenerator.Editor(), _ => JsonSchemaGenerator.Data() }).ToJsonString(Readable).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("UPDATE_SCHEMAS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, schema);
        }

        Assert.True(File.Exists(path) && File.ReadAllText(path).ReplaceLineEndings("\n") == schema,
            $"docs/schemas/{file} is not up to date: run the tests of JsonSchemaTests with UPDATE_SCHEMAS=1, and commit it.");
    }

    /// <summary>Why a JSON does not follow a schema, from the keywords EasyBI's use; empty when it does.</summary>
    private static List<string> Errors(JsonObject document, JsonObject schema, JsonNode? json, string path = "$")
    {
        var errors = new List<string>();
        foreach (var (keyword, rule) in schema)
        {
            switch (keyword)
            {
                case "$ref":
                    errors.AddRange(Errors(document, (JsonObject)document["$defs"]![rule!.GetValue<string>()["#/$defs/".Length..]]!, json, path));
                    break;
                case "anyOf":
                    var options = ((JsonArray)rule!).Select(o => Errors(document, (JsonObject)o!, json, path)).ToList();
                    if (options.All(o => o.Count > 0)) errors.Add($"{path}: none of ({string.Join(" | ", options.Select(o => o[0]))})");
                    break;
                case "type":
                    var actual = json?.GetValueKind() ?? JsonValueKind.Null;
                    var matches = rule!.GetValue<string>() switch
                    {
                        "null" => actual == JsonValueKind.Null,
                        "string" => actual == JsonValueKind.String,
                        "boolean" => actual is JsonValueKind.True or JsonValueKind.False,
                        "number" => actual == JsonValueKind.Number,
                        "integer" => actual == JsonValueKind.Number && int.TryParse(json!.ToJsonString(), out _),
                        "array" => actual == JsonValueKind.Array,
                        "object" => actual == JsonValueKind.Object,
                        var other => throw new NotSupportedException(other),
                    };
                    if (!matches) errors.Add($"{path}: {actual} is no {rule}");
                    break;
                case "const" when !JsonNode.DeepEquals(rule, json):
                    errors.Add($"{path}: {json} is not {rule}");
                    break;
                case "enum" when !((JsonArray)rule!).Any(v => JsonNode.DeepEquals(v, json)):
                    errors.Add($"{path}: unknown value {json}");
                    break;
                case "required" when json is JsonObject o:
                    errors.AddRange(((JsonArray)rule!).Where(r => !o.ContainsKey(r!.GetValue<string>())).Select(r => $"{path}: no {r}"));
                    break;
                case "properties" when json is JsonObject o:
                    foreach (var (name, property) in (JsonObject)rule!)
                        if (o.TryGetPropertyValue(name, out var value)) errors.AddRange(Errors(document, (JsonObject)property!, value, $"{path}.{name}"));
                    // EasyBI ignores what it does not know; here, it would be a property the schema forgets
                    if (!schema.ContainsKey("additionalProperties"))
                        errors.AddRange(o.Where(p => !((JsonObject)rule).ContainsKey(p.Key)).Select(p => $"{path}: {p.Key} is not described"));
                    break;
                case "additionalProperties" when json is JsonObject o:
                    foreach (var (name, value) in o.Where(p => schema["properties"]?[p.Key] is null)) errors.AddRange(Errors(document, (JsonObject)rule!, value, $"{path}.{name}"));
                    break;
                case "items" when json is JsonArray items:
                    for (var i = 0; i < items.Count; i++) errors.AddRange(Errors(document, (JsonObject)rule!, items[i], $"{path}[{i}]"));
                    break;
            }
        }
        return errors;
    }

    private static List<string> ReportErrors(string json) => Published("easybi-v2.json") is var schema ? Errors(schema, schema, JsonNode.Parse(json)) : [];

    private static List<string> DataErrors(string contract, string json)
    {
        var schema = Published("easybi-data.json");
        return Errors(schema, (JsonObject)schema["$defs"]![contract]!, JsonNode.Parse(json));
    }

    private static readonly VisualDefinition Visual = new VisualDefinition
    {
        Title = "Revenue",
        Model = "sales",
        Type = VisualType.Bar,
        Axis = [new("Date", DateGrain.Month) { Labels = new Dictionary<string, string> { ["202401"] = "January" } }],
        Legend = new("Region") { Set = "Top" },
        Values =
        [
            new("Amount", Aggregation.Sum)
            {
                SeriesType = VisualType.Line, SecondaryAxis = true, Favorable = Favorable.Lower,
                Time = new MeasureTime { Accumulation = TimeIds.YearToDate, Period = TimeIds.Offset, Count = 2, Unit = TimeUnit.Month, Show = TimeIds.Change },
                Format = new ValueFormat
                {
                    Rules = [new FormatRule { Operator = FilterOperator.GreaterThan, Value = 10, Color = "success" }],
                    Scale = new ColorScale(),
                    Icons = new IconSet(),
                    Bar = new DataBar(),
                },
            },
        ],
        X = new("Cost"),
        Size = new("Count"),
        AxisScale = AxisScale.Continuous,
        Filters = [new("Region", FilterOperator.In, ["North", null]), TopFilters.Top("Region", 5, new("Amount", Aggregation.Sum)), FilterSpec.AnyOf([[new("Region", FilterOperator.NotIn, ["South"])]])],
        Sort = new("Amount", Descending: true),
        Top = 5,
        TopVariable = "N",
        LegendPosition = ChartLegend.Bottom,
        Tooltip = new TooltipSettings { ShowPercent = true, Values = [new("Cost")], Template = "{category}" },
        Gauge = new GaugeSettings { Minimum = 0, Target = 5 },
        Format = new VisualFormat
        {
            Title = new() { Subtitle = "In euros", FontSize = 18, Alignment = TextAlign.Center, Color = "accent" },
            Frame = new() { Background = "#FFF8E7", BorderColor = "series2", BorderWidth = 2, CornerRadius = 8 },
            XAxis = new() { HideTitle = true, ShowGridLines = true },
            YAxis = new() { Title = "Euros", Minimum = 0, Maximum = 100, NumberFormat = "#,##0,K" },
            SecondaryAxis = new() { IsHidden = true },
            DataLabels = new() { IsShown = true, Position = DataLabelPosition.InsideEnd, NumberFormat = "N0" },
            Colors = [new("Region", "#D64550") { Value = "North", Measure = "Amount" }],
        },
        Extensions = new Dictionary<string, string> { ["LiveCharts2"] = """{"scrollable":true}""", ["notes"] = "to check" },
    };

    private static readonly ReportDefinition FullReport = new()
    {
        Title = "Sales",
        Pages =
        [
            new()
            {
                Visuals =
                [
                    Visual,
                    new() { Type = new VisualType("acme.treemap") },
                    new() { Type = VisualType.Text, Text = new TextContent { Text = "Hello", IsBold = true } },
                    new() { Type = VisualType.Image, Image = new ImageContent { Data = "AQID", MediaType = "image/png" } },
                    new() { Type = VisualType.Variable, Variable = "N", IsLocked = true },
                ],
                Title = "Overview",
                Filters = [new("sales", new("Region", FilterOperator.In, ["North"]))],
                Layout = new() { Bands = [new() { Mode = BandMode.Wrap, Items = [LayoutNode.Row(new() { VisualId = "v", ColumnSpan = 8, RowSpan = 1 }, LayoutNode.Item())] }] },
            },
            new()
            {
                Layout = new() { Free = new() { Display = PageDisplay.Width, Items = [new() { VisualId = "v", X = 10, Y = 20.5, Width = 300, Height = 200 }, new()] } },
            },
        ],
        Filters = [new("sales", new("Date", FilterOperator.Last, ["12"], DateGrain.Month)) { IsLocked = true, IsHidden = true }],
        Measures = [new() { Name = "calc", Caption = "Rate", Model = "sales", Formula = "[A] / [B]", Format = "P1" }],
        Variables = [new() { Name = "N", Model = "sales", Formula = "10", Value = "12", Format = "N0" }],
        ComparisonPeriods = [new() { Id = "report.a", Caption = "Two years ago", Count = 2 }],
        ComparisonOutputs = [new() { Id = "report.b", Caption = "Index", Formula = "[Value] / [Compared]", Format = "N0", IsChange = true }],
        Theme = FullTheme,
    };

    private static ReportTheme FullTheme => new()
    {
        Id = "acme.brand",
        Name = new("Acme", ("fr", "Acmé")),
        Colors = new()
        {
            Palette = ["#112233"], Success = "#00AA00", Warning = "#AAAA00", Error = "#AA0000", Text = "#111111", MutedText = "#666666", GridLine = "#EEEEEE",
            PageBackground = "#FAFAFA", VisualBackground = "#FFFFFF",
        },
        Dark = new() { PageBackground = "#101010" },
        Font = new() { Family = "Georgia", Size = 14 },
        Visuals = Visual.Format,
        Types = new Dictionary<string, VisualFormat> { ["Kpi"] = new() { Frame = new() { BorderWidth = 0 } } },
    };

    [Fact]
    public void A_theme_using_everything_follows_its_schema()
    {
        var schema = Published("easybi-theme.json");
        Assert.Empty(Errors(schema, schema, JsonNode.Parse(ReportSerializer.SerializeTheme(FullTheme))));
        Assert.NotEmpty(Errors(schema, schema, JsonNode.Parse("""{"colors":{"palette":"#112233"}}""")));
    }

    [Fact]
    public void An_editor_configuration_using_everything_follows_its_schema()
    {
        var schema = Published("easybi-editor.json");
        Assert.Empty(Errors(schema, schema, JsonNode.Parse(ReportSerializer.SerializeEditor(new()))));
        Assert.Empty(Errors(schema, schema, JsonNode.Parse(ReportSerializer.SerializeEditor(EditorConfigurationTests.Full))));
        Assert.NotEmpty(Errors(schema, schema, JsonNode.Parse("""{"schema":"easybi-editor/v1","panes":{"data":"Hidden"}}""")));
        Assert.Empty(DataErrors(nameof(PickedCommand), DataSerializer.Serialize(new PickedCommand("export", CommandPlace.Field) { Interaction = new(Visual), Field = "Amount" })));
    }

    [Fact]
    public void A_report_using_everything_follows_its_schema()
    {
        Assert.Empty(ReportErrors(ReportSerializer.Serialize(FullReport)));
        Assert.Empty(ReportErrors(ReportSerializer.Serialize(new ReportDefinition())));
    }

    [Theory]
    [InlineData("""{"schema":"easybi/v1"}""", "easybi/v1 is not easybi/v2")]
    [InlineData("""{"visuals":[]}""", "no schema")]
    [InlineData("""{"schema":"easybi/v2","pages":[{"visuals":[{"values":[{"aggregation":"Sum"}]}]}]}""", "no measure")]
    [InlineData("""{"schema":"easybi/v2","pages":[{"visuals":[{"filters":[{"field":"a","operator":"Is","values":[]}]}]}]}""", "unknown value Is")]
    [InlineData("""{"schema":"easybi/v2","pages":[{"visuals":[{"top":"5"}]}]}""", "String is no integer")]
    [InlineData("""{"schema":"easybi/v2","pages":[{"visuals":[{"type":"Image","image":{}}]}]}""", "no data")]
    public void The_schema_tells_what_is_wrong_in_a_report(string json, string error) => Assert.Contains(error, string.Join("\n", ReportErrors(json)));

    private sealed record Sale(string? Region, DateOnly Date, double Amount, double Cost);

    private static readonly QueryableSemanticModel<Sale> Model = SemanticModel.For(new[]
        {
            new Sale("North", new(2024, 1, 5), 10, 4), new Sale("South", new(2024, 2, 5), 20, 5), new Sale(null, new(2024, 5, 5), 30, 6),
        }.AsQueryable(), "sales", "Sales")
        .Column(s => s.Region, "Region")
        .Column(s => s.Date, "Date")
        .Column(s => s.Amount, "Amount", format: "N0", favorable: Favorable.Higher)
        .Column(s => s.Cost, "Cost");

    public static TheoryData<VisualDefinition> Drawn => new()
    {
        new VisualDefinition { Type = VisualType.Line, Axis = [new("Date", DateGrain.Month)], Values = [new("Amount")], Tooltip = new() { Values = [new("Cost")] } },
        new VisualDefinition
        {
            Type = VisualType.Bar, Axis = [new("Date", DateGrain.Month), new("Region")],
            Values = [new("Amount") { Format = new() { Scale = new(), Rules = [new() { Value = 15, Color = "success", ShowOnChart = true }] } }, new("Cost") { SecondaryAxis = true }],
        },
        new VisualDefinition { Type = VisualType.StackedBar, Axis = [new("Date", DateGrain.Month)], Legend = new("Region"), Values = [new("Amount") { Format = new() { Rules = [new() { Value = 15, Color = "#00AA00" }] } }] },
        new VisualDefinition { Type = VisualType.Scatter, Axis = [new("Region")], X = new("Amount"), Values = [new("Cost")], Size = new("Amount") },
        new VisualDefinition { Type = VisualType.Waterfall, Axis = [new("Region")], Values = [new("Amount")] },
        new VisualDefinition { Type = VisualType.Pie, Axis = [new("Region")], Values = [new("Amount")] },
        new VisualDefinition
        {
            Type = VisualType.Bar, Axis = [new("Region")], Values = [new("Amount")],
            Format = new()
            {
                Title = new() { Subtitle = "In euros" }, Frame = new() { Background = "#FFF8E7" }, XAxis = new() { IsHidden = true }, YAxis = new() { ShowGridLines = false },
                DataLabels = new() { IsShown = true }, Colors = [new("Amount", "accent"), new("Region", "#D64550") { Value = "North" }],
            },
        },
        new VisualDefinition { Type = VisualType.Kpi, Values = [new("Amount") { Format = new() { Icons = new() } }, new("Cost")] },
        new VisualDefinition { Type = VisualType.Gauge, Values = [new("Amount")], Gauge = new() { Target = 50 } },
        new VisualDefinition { Type = VisualType.Table, Axis = [new("Region")], Values = [new("Amount") { Format = new() { Bar = new(), Scale = new() } }] },
        new VisualDefinition { Type = VisualType.Matrix, Axis = [new("Region")], Legend = new("Date", DateGrain.Year), Values = [new("Amount") { Format = new() { Scale = new() } }] },
        new VisualDefinition { Type = VisualType.Text, Text = new() { Text = "Hello" } },
    };

    [Theory]
    [MemberData(nameof(Drawn))]
    public async Task The_request_the_data_and_the_description_of_a_visual_follow_their_schemas(VisualDefinition visual)
    {
        visual = visual with { Model = "sales" };
        if (!visual.Type.IsContent())
        {
            var request = visual.ToDataRequest(Model.Metadata);
            Assert.Empty(DataErrors(nameof(VisualDataRequest), DataSerializer.Serialize(request)));
            Assert.Empty(DataErrors(nameof(VisualData), DataSerializer.Serialize(await Model.GetDataAsync(request))));
        }

        var description = await VisualPipeline.DescribeAsync(Model, visual);
        Assert.Empty(DataErrors(nameof(VisualDescription), DataSerializer.Serialize(description)));
        Assert.Empty(DataErrors(nameof(InteractionContext),
            DataSerializer.Serialize(InteractionContext.Create(visual, description, visual.Type.IsCartesian() ? new CategorySelection(0, 0) : null))));
    }

    [Fact]
    public async Task What_describes_a_model_and_its_visuals_follows_its_schema()
    {
        Assert.Empty(DataErrors(nameof(VisualDataRequest), DataSerializer.Serialize(Visual.ToDataRequest(Model.Metadata) with
        {
            Measures = FullReport.Measures, ComparisonPeriods = FullReport.ComparisonPeriods, ComparisonOutputs = FullReport.ComparisonOutputs,
        })));
        Assert.Empty(DataErrors(nameof(ModelMetadata), DataSerializer.Serialize(Model.Metadata)));
        Assert.Empty(DataErrors(nameof(DistinctValuesRequest), DataSerializer.Serialize(new DistinctValuesRequest("Region") { Search = "n" })));
        Assert.Empty(DataErrors(nameof(DistinctValues), DataSerializer.Serialize(await Model.GetDistinctValuesAsync(new DistinctValuesRequest("Region")))));
        Assert.Empty(DataErrors(nameof(TimeCatalog), DataSerializer.Serialize(new TimeCatalog())));
        foreach (var aggregation in new AggregationCatalog().Definitions)
            Assert.Empty(DataErrors(nameof(AggregationDefinition), JsonSerializer.Serialize(aggregation, DataSerializer.Options)));
        foreach (var type in (JsonArray)JsonNode.Parse(DataSerializer.Serialize(new VisualTypeCatalog().Definitions.ToArray()))!)
            Assert.Empty(DataErrors(nameof(VisualTypeDefinition), type!.ToJsonString()));
        // A missing caption reads as the id
        Assert.Empty(DataErrors(nameof(VisualTypeDefinition), """{"type":"acme.treemap","options":[{"key":"labels","kind":"Toggle"}]}"""));
        Assert.NotEmpty(DataErrors(nameof(VisualTypeDefinition), """{"caption":"Treemap"}"""));
        foreach (var selection in new DataSelection[] { new CategorySelection(1), new RowSelection(2), new MatrixSelection(null, 1) })
            Assert.Empty(DataErrors(nameof(InteractionContext), DataSerializer.Serialize(new InteractionContext(Visual) { Selection = selection })));
        Assert.NotEmpty(DataErrors(nameof(DataSelection), """{"kind":"other"}"""));
    }

    [Fact]
    public void The_example_of_the_documentation_follows_the_schema()
    {
        var page = File.ReadAllText(Path.Combine(Root, "docs", "reference", "report-format.md"));
        var example = Regex.Match(page, @"```json\s*(.*?)```", RegexOptions.Singleline).Groups[1].Value;

        Assert.Empty(ReportErrors(example));
        Assert.NotEmpty(ReportSerializer.Deserialize(example).Visuals);
    }
}
