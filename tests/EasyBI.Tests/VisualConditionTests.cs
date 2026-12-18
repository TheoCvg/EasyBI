namespace EasyBI.Tests;

[Collection(CultureCollection.Name)]
public class VisualConditionTests
{
    private static readonly VisualDefinition Bars = new()
    {
        Model = "sales", Type = VisualType.Bar, Axis = [new("Region")], Legend = new("Channel"), Values = [new("Amount")],
    };

    [Fact]
    public void An_empty_condition_matches_every_visual() => Assert.True(new VisualCondition().Matches(Bars));

    [Fact]
    public void A_condition_matches_the_types_it_lists()
    {
        Assert.True(VisualCondition.Cartesian.Matches(Bars));
        Assert.False(VisualCondition.Cartesian.Matches(Bars with { Type = VisualType.Pie }));
        Assert.True(VisualCondition.OfType(VisualType.Pie, new("test.treemap")).Matches(Bars with { Type = new("test.treemap") }));
    }

    [Fact]
    public void A_condition_counts_the_fields()
    {
        Assert.True(new VisualCondition { Axis = FieldCount.Exactly(1), Legend = FieldCount.AtLeast(1), Values = FieldCount.AtMost(1) }.Matches(Bars));
        Assert.False(new VisualCondition { Axis = FieldCount.None }.Matches(Bars));
        Assert.False(new VisualCondition { Legend = FieldCount.None }.Matches(Bars));
        Assert.False(new VisualCondition { Values = FieldCount.AtLeast(2) }.Matches(Bars));
        Assert.True(new VisualCondition { Fields = FieldCount.Exactly(3) }.Matches(Bars));
    }

    [Fact]
    public void A_condition_limits_the_top_of_the_visuals_that_have_one()
    {
        var condition = new VisualCondition { MaxTop = 50 };

        Assert.True(condition.Matches(Bars));
        Assert.True(condition.Matches(Bars with { Top = 50 }));
        Assert.False(condition.Matches(Bars with { Top = 51 }));
    }

    [Fact]
    public void A_condition_requires_a_content()
    {
        var image = new VisualCondition { Content = VisualContent.Image };
        var variable = new VisualCondition { Content = VisualContent.Variable };

        Assert.False(image.Matches(Bars));
        Assert.True(image.Matches(new() { Image = new ImageContent { Data = "AQID" } }));
        Assert.False(variable.Matches(new() { Variable = "" }));
        Assert.True(variable.Matches(new() { Variable = "Rate" }));
    }

    [Fact]
    public void The_first_broken_rule_of_a_type_gives_its_message_before_its_code()
    {
        var type = new VisualType("test.treemap");
        var catalog = new VisualTypeCatalog().Add(new(type, "Treemap")
        {
            Rules = [new(new() { MaxTop = 50 }, new("Too many rectangles", ("fr", "Trop de rectangles")))],
            Validate = v => v.Title == "" ? "Name the treemap" : null,
        });
        var visual = Bars with { Type = type, Title = "", Top = 60 };

        Assert.Equal("Too many rectangles", VisualValidator.Validate(visual, catalog));
        using (TestCulture.Use("fr-FR")) Assert.Equal("Trop de rectangles", VisualValidator.Validate(visual, catalog));
        Assert.Equal("Name the treemap", VisualValidator.Validate(visual with { Top = 10 }, catalog));
        Assert.Null(VisualValidator.Validate(visual with { Top = 10, Title = "Sales" }, catalog));
    }

    [Fact]
    public void The_visual_types_travel_as_json_with_their_texts_rules_and_options()
    {
        var treemap = new VisualTypeDefinition(new("test.treemap"), new("Treemap", ("fr", "Carte proportionnelle")))
        {
            Axis = new() { MinFields = 1, MaxFields = 2, Caption = "Groups" },
            Options =
            [
                RendererOption.Toggle("labels", "Labels", true, VisualCondition.Cartesian),
                RendererOption.Number("size", "Size", 8, maximum: 20),
                RendererOption.Choice("style", "Style", [new("flat", "Flat"), new("smooth", "Smooth")]),
            ],
            Validate = _ => "Stays in the application",
        };
        var catalog = new VisualTypeCatalog().Add(treemap);

        var json = DataSerializer.Serialize(catalog.Definitions);
        var read = DataSerializer.DeserializeVisualTypes(json);

        Assert.Equal(json, DataSerializer.Serialize(read)); // nothing lost on the way
        Assert.Equal(catalog.Definitions.Select(d => d.Type), read.Select(d => d.Type));
        Assert.Equal("Barres", read[0].Caption.Translations["fr"]);

        var received = read[^1];
        Assert.Equal((treemap.Caption, treemap.Axis, treemap.Legend), (received.Caption, received.Axis, received.Legend));
        Assert.Equal([true, 8d, "flat"], received.Options.Select(o => o.Default));
        Assert.True(received.Options[0].AppliesTo!.Matches(Bars));
        Assert.False(received.Options[0].AppliesTo!.Matches(Bars with { Type = VisualType.Pie }));
        Assert.Null(received.Validate);
        Assert.DoesNotContain("validate", json, StringComparison.OrdinalIgnoreCase);
    }

    private const string Pie = "A pie or a donut needs one category and a single value.";
    private const string Waterfall = "A waterfall needs an axis and a single value, without legend.";
    private const string Kpi = "A KPI only shows values: remove the fields of the other wells.";
    private const string Gauge = "A gauge shows a single value, without axis or legend.";

    [Theory]
    [InlineData("Pie", 1, 0, 1, null)]
    [InlineData("Pie", 0, 0, 1, Pie)]
    [InlineData("Donut", 2, 0, 1, Pie)]
    [InlineData("Donut", 1, 1, 1, Pie)]
    [InlineData("Donut", 1, 0, 2, Pie)]
    [InlineData("Waterfall", 3, 0, 1, null)]
    [InlineData("Waterfall", 0, 0, 1, Waterfall)]
    [InlineData("Waterfall", 1, 1, 1, Waterfall)]
    [InlineData("Waterfall", 1, 0, 2, Waterfall)]
    [InlineData("Kpi", 0, 0, 3, null)]
    [InlineData("Kpi", 1, 0, 1, Kpi)]
    [InlineData("Kpi", 0, 1, 1, Kpi)]
    [InlineData("Gauge", 0, 0, 1, null)]
    [InlineData("Gauge", 1, 0, 1, Gauge)]
    [InlineData("Gauge", 0, 0, 2, Gauge)]
    [InlineData("Table", 1, 0, 0, null)]
    [InlineData("Table", 0, 0, 1, null)]
    [InlineData("Table", 0, 0, 0, "Drop fields to build the table.")]
    [InlineData("Image", 0, 0, 0, "Choose an image to show.")]
    [InlineData("Variable", 0, 0, 0, "Choose the variable to show")]
    public void The_types_of_easybi_check_their_fields(string type, int axis, int legend, int values, string? expected)
    {
        var visual = new VisualDefinition
        {
            Type = new(type),
            Axis = [.. Enumerable.Range(0, axis).Select(i => new FieldRef($"D{i}"))],
            Legend = legend == 0 ? null : new("Legend"),
            Values = [.. Enumerable.Range(0, values).Select(i => new MeasureRef($"M{i}"))],
        };

        Assert.Equal(expected, VisualValidator.Validate(visual));
    }

    [Fact]
    public void A_catalog_is_made_of_the_types_a_server_sends()
    {
        var sent = new VisualTypeCatalog().Definitions.Where(d => d.Type != VisualType.Pie).ToList();

        var catalog = VisualTypeCatalog.From(DataSerializer.DeserializeVisualTypes(DataSerializer.Serialize(sent)));

        Assert.False(catalog.Contains(VisualType.Pie));
        Assert.Null(catalog.Hide(VisualType.Bar).Get(VisualType.Bar).Group); // it can change
        Assert.Throws<ArgumentException>(() => VisualTypeCatalog.From([sent[0], sent[0]]));
    }

    [Fact]
    public void A_missing_text_reads_as_the_id_it_names()
    {
        var type = Assert.Single(DataSerializer.DeserializeVisualTypes(
            """[{ "type": "a.b", "options": [{ "key": "style", "kind": "Choice", "choices": [{ "value": "flat" }] }] }]"""));

        Assert.Equal(("a.b", "style", "flat"), (type.Caption.Default, type.Options[0].Label.Default, type.Options[0].Choices[0].Label.Default));
        Assert.Equal((3, 1), (type.Axis.MaxFields, type.Values.MinFields)); // the defaults of a definition
    }

    [Theory]
    [InlineData("""[{ "caption": "No id" }]""")]
    [InlineData("""[null]""")]
    [InlineData("""[{ "type": "a.b", "rules": [{ "message": "No condition" }] }]""")]
    [InlineData("""[{ "type": "a.b", "rules": [{ "requires": { "maxTop": 5 } }] }]""")]
    [InlineData("""[{ "type": "a.b", "options": [{ "kind": "Toggle", "label": "No key" }] }]""")]
    public void An_incomplete_visual_type_is_refused(string json) =>
        Assert.Throws<System.Text.Json.JsonException>(() => DataSerializer.DeserializeVisualTypes(json));
}
