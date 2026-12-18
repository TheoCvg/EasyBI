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
}
