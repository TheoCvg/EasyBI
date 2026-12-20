namespace EasyBI.Tests;

/// <summary>The hierarchies that the end user builds, saved in the report.</summary>
public class ReportHierarchyTests
{
    private sealed record Sale(DateTime Date, string Region, string City, decimal Amount);

    private static QueryableSemanticModel<Sale> Model(string name = "sales") =>
        SemanticModel.For(new Sale[] { new(new(2024, 1, 5), "North", "Lille", 20m) }, name).Hierarchy("Declared", "Declared", s => s.City, s => s.Region);

    private static readonly ReportHierarchy Places = new() { Name = "hierarchy_1", Caption = "Places", Model = "sales", Levels = [new("Region"), new("City")] };

    private static VisualDefinition ByPlace(string hierarchy = "hierarchy_1") => new()
    {
        Title = "Sales", Model = "sales", Type = VisualType.Bar, Axis = [new("Region") { Hierarchy = hierarchy }], Values = [new("Amount")],
    };

    [Fact]
    public void A_hierarchy_of_the_report_comes_after_those_of_its_model()
    {
        var context = new HierarchyContext();
        var changes = 0;
        context.Changed += (_, _) => changes++;
        context.Set(Places);
        var metadata = context.Apply(Model().Metadata);

        Assert.Equal(["Declared", "hierarchy_1"], metadata.Hierarchies.Select(h => h.Name));
        Assert.Equal(["Region", "City"], Drilling.Find(metadata, "hierarchy_1")!.Levels.Select(l => l.Key));
        Assert.Same(Places, Assert.Single(context.UsedBy(ByPlace())));
        Assert.Empty(context.UsedBy(ByPlace("Declared")));

        // Not another model's, nor one that cannot be explored, nor in place of the model's
        Assert.Empty(HierarchyContext.Apply(Model("other").Metadata with { Hierarchies = [] }, [Places]).Hierarchies);
        Assert.Single(HierarchyContext.Apply(Model().Metadata, [Places with { Levels = [new("Region")] }]).Hierarchies);
        Assert.Single(HierarchyContext.Apply(Model().Metadata, [Places with { Levels = [new("Region"), new("Gone")] }]).Hierarchies);
        Assert.Single(HierarchyContext.Apply(Model().Metadata, [Places with { Name = "Declared" }, Places with { Name = "Date" }]).Hierarchies);

        context.Set(Places with { Caption = "Where" });
        context.Remove("other", "hierarchy_1");
        context.Remove("sales", "hierarchy_1");
        context.Remove("sales", "hierarchy_1");
        Assert.Empty(context.Hierarchies);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void A_report_saves_its_hierarchies_and_checks_them()
    {
        var report = new ReportDefinition { Pages = [new() { Visuals = [ByPlace()] }], Hierarchies = [Places] };
        var read = ReportSerializer.Deserialize(ReportSerializer.Serialize(report));

        Assert.Equal((Places.Name, Places.Caption, Places.Model), (read.Hierarchies[0].Name, read.Hierarchies[0].Caption, read.Hierarchies[0].Model));
        Assert.Equal(Places.Levels, read.Hierarchies[0].Levels);
        Assert.DoesNotContain("hierarchies", ReportSerializer.Serialize(report with { Hierarchies = [] }));

        Assert.Empty(ReportValidator.Validate(read, [Model().Metadata]));
        Assert.Contains("unknown hierarchy", Assert.Single(ReportValidator.Validate(report with { Hierarchies = [] }, [Model().Metadata])));
        string Problem(ReportHierarchy hierarchy) => Assert.Single(ReportValidator.Validate(new() { Hierarchies = [hierarchy] }, [Model().Metadata]));
        Assert.Equal("Hierarchy “Places”: a hierarchy needs at least two levels, each of them once.", Problem(Places with { Levels = [new("Region")] }));
        Assert.Contains("'Gone'", Problem(Places with { Levels = [new("Region"), new("Gone")] }));
        Assert.Contains("'other'", Problem(Places with { Model = "other" }));
        Assert.Contains("each of them once", Problem(Places with { Levels = [new("Region"), new("City"), new("Region")] }));
        Assert.Contains("'Date' is already used", Problem(Places with { Name = "Date" }));
        Assert.Contains("'hierarchy_1' is already used", Assert.Single(ReportValidator.Validate(new() { Hierarchies = [Places, Places with { Caption = "Again" }] }, [Model().Metadata])));
    }

    [Fact]
    public void A_copied_visual_takes_the_hierarchies_of_its_axis()
    {
        var source = new HierarchyContext();
        source.Load([Places, Places with { Name = "hierarchy_2" }]);
        var json = VisualTransfer.Copy([ByPlace()], new(), hierarchies: source);
        var target = new HierarchyContext();

        VisualTransfer.Paste(json, new(), _ => false, hierarchies: target);
        Assert.Empty(target.Hierarchies);

        var pasted = Assert.Single(VisualTransfer.Paste(json, new(), _ => true, hierarchies: target));
        Assert.Equal("hierarchy_1", pasted.Visual.Axis[0].Hierarchy);
        Assert.Equal("hierarchy_1", Assert.Single(target.Hierarchies).Name);

        // The one the target has is the same, as it changed it
        target.Set(Places with { Caption = "Mine" });
        VisualTransfer.Paste(json, new(), _ => true, hierarchies: target);
        Assert.Equal("Mine", Assert.Single(target.Hierarchies).Caption);
    }

    [Fact]
    public void Two_models_may_use_the_same_name()
    {
        var context = new HierarchyContext();
        context.Set(Places);
        context.Set(Places with { Model = "budget", Caption = "Budget" });
        Assert.Equal("Places", context.Find("sales", Places.Name)!.Caption);

        context.Remove("sales", Places.Name);
        Assert.Equal("budget", Assert.Single(context.Hierarchies).Model);
        Assert.Empty(ReportValidator.Validate(new() { Hierarchies = [Places, Places with { Model = "budget" }] }, [Model().Metadata, Model("budget").Metadata]));
    }

    [Fact]
    public void A_visual_forgets_the_hierarchies_that_the_user_deleted()
    {
        var context = new HierarchyContext();
        context.Set(Places);
        var visual = ByPlace();
        Assert.Same(visual, context.Clean(visual, Model().Metadata));

        // Another level to open on
        context.Set(Places with { Levels = [new("City"), new("Date", DateGrain.Year)] });
        Assert.Equal([new FieldRef("Region")], context.Clean(visual, Model().Metadata).Axis);
        context.Set(Places);
        context.Remove("sales", Places.Name);
        Assert.Equal([new FieldRef("Region")], context.Clean(visual, Model().Metadata).Axis);
        Assert.DoesNotContain("hierarchy_1", VisualTransfer.Copy([visual], new(), hierarchies: context));

        // One that was never there is not theirs: the validator tells the developer
        Assert.Equal("Other", context.Clean(ByPlace("Other"), Model().Metadata).Axis[0].Hierarchy);
        context.Load([]);
        Assert.Same(visual, context.Clean(visual, Model().Metadata));
    }

    [Theory]
    [InlineData("Declared", "City", DateGrain.None)]
    [InlineData("Date", "Date", DateGrain.Year)]
    public void A_visual_keeps_the_hierarchy_of_its_model_when_the_report_has_one_of_the_same_name(string name, string field, DateGrain grain)
    {
        var visual = ByPlace() with { Axis = [new(field, grain) { Hierarchy = name }] };
        var context = new HierarchyContext();
        context.Set(Places with { Name = name, Levels = [new("Region"), new("Amount")] });

        Assert.Same(visual, context.Clean(visual, Model().Metadata));
        var target = new HierarchyContext();
        var json = VisualTransfer.Copy([visual], new(), _ => Model().Metadata, hierarchies: context);
        Assert.Equal(visual.Axis, Assert.Single(VisualTransfer.Paste(json, new(), _ => true, _ => Model().Metadata, hierarchies: target)).Visual.Axis);
        Assert.Empty(target.Hierarchies);

        context.Remove("sales", name);
        Assert.Same(visual, context.Clean(visual, Model().Metadata));
    }

    [Fact]
    public void A_hierarchy_that_the_model_cannot_explore_is_not_pasted()
    {
        var source = new HierarchyContext();
        source.Set(Places with { Levels = [new("Region"), new("Gone")] });
        var target = new HierarchyContext();

        var pasted = VisualTransfer.Paste(VisualTransfer.Copy([ByPlace()], new(), hierarchies: source), new(), _ => true, _ => Model().Metadata, hierarchies: target);

        Assert.Empty(target.Hierarchies);
        Assert.Equal([new FieldRef("Region")], Assert.Single(pasted).Visual.Axis);
    }

    [Fact]
    public void A_field_whose_hierarchy_is_gone_does_not_hide_the_next_one()
    {
        var visual = ByPlace() with { Axis = [new("Region") { Hierarchy = "gone" }, new("City") { Hierarchy = "Declared" }] };

        Assert.Equal("Declared", Drilling.StateOf(visual, Model().Metadata)!.Hierarchy.Name);
    }

    [Fact]
    public void A_visual_opening_on_a_level_that_left_its_hierarchy_shows_it_alone()
    {
        var metadata = HierarchyContext.Apply(Model().Metadata, [Places with { Levels = [new("City"), new("Date", DateGrain.Year)] }]);
        var visual = ByPlace() with { Sort = new("Region") };

        Assert.Null(Drilling.StateOf(visual, metadata));
        Assert.Equal(visual, Drilling.Apply(visual, null));
    }
}
