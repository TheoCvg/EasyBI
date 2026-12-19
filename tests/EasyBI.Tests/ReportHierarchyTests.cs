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
        context.Remove("hierarchy_1");
        context.Remove("hierarchy_1");
        Assert.Empty(context.Hierarchies);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void A_report_saves_its_hierarchies_and_checks_them()
    {
        var report = new ReportDefinition { Visuals = [ByPlace()], Hierarchies = [Places] };
        var read = ReportSerializer.Deserialize(ReportSerializer.Serialize(report));

        Assert.Equal((Places.Name, Places.Caption, Places.Model), (read.Hierarchies[0].Name, read.Hierarchies[0].Caption, read.Hierarchies[0].Model));
        Assert.Equal(Places.Levels, read.Hierarchies[0].Levels);
        Assert.DoesNotContain("hierarchies", ReportSerializer.Serialize(report with { Hierarchies = [] }));

        Assert.Empty(ReportValidator.Validate(read, [Model().Metadata]));
        Assert.Contains("unknown hierarchy", Assert.Single(ReportValidator.Validate(report with { Hierarchies = [] }, [Model().Metadata])));
        string Problem(ReportHierarchy hierarchy) => Assert.Single(ReportValidator.Validate(new() { Hierarchies = [hierarchy] }, [Model().Metadata]));
        Assert.Equal("Hierarchy “Places”: a hierarchy needs at least two levels.", Problem(Places with { Levels = [new("Region")] }));
        Assert.Contains("'Gone'", Problem(Places with { Levels = [new("Region"), new("Gone")] }));
        Assert.Contains("'other'", Problem(Places with { Model = "other" }));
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
    public void A_visual_opening_on_a_level_that_left_its_hierarchy_shows_it_alone()
    {
        var metadata = HierarchyContext.Apply(Model().Metadata, [Places with { Levels = [new("City"), new("Date", DateGrain.Year)] }]);
        var visual = ByPlace() with { Sort = new("Region") };

        Assert.Null(Drilling.StateOf(visual, metadata));
        Assert.Equal(visual, Drilling.Apply(visual, null));
    }
}
