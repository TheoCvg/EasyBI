using EasyBI.Tests;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Tests;

/// <summary>The X and Size wells of a scatter chart, and the scale of the horizontal axis, in the designer.</summary>
public class ScatterDesignerTests
{
    private sealed record Sale(string Region, DateTime Date, int Age, decimal Amount, decimal Cost, int Quantity);

    private static EasyBIContext Context() => EasyBIContext.Create().AddModel(
        SemanticModel.For(new[] { new Sale("North", new(2024, 1, 1), 30, 1m, 1m, 1) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Date, "Date")
            .Column(s => s.Age, "Age", Aggregation.None)
            .Column(s => s.Amount, "Revenue")
            .Column(s => s.Cost, "Cost")
            .Column(s => s.Quantity, "Units"));

    private static DesignerContext Designer(VisualType? type = null) => new(Context()) { SelectedType = type ?? VisualType.Scatter };

    private static FieldDescriptor Field(DesignerContext designer, string name) => designer.Dimensions.Concat(designer.Measures).Single(f => f.Name == name);

    private static DesignerProperty Property(DesignerContext designer, string key) => designer.Properties.SelectMany(s => s.Properties).Single(p => p.Key == key);

    [Fact]
    public void A_scatter_has_the_wells_of_its_points()
    {
        var designer = Designer();

        Assert.Equal(["Detail", "Legend", "X axis", "Y axis", "Size"],
            new[] { designer.AxisWell, designer.LegendWell, designer.XWell, designer.ValuesWell, designer.SizeWell }.Select(w => w.Label));
        Assert.True(designer.XWell.IsVisible && designer.SizeWell.IsVisible);

        designer.SelectedType = VisualType.Bar;

        Assert.False(designer.XWell.IsVisible || designer.SizeWell.IsVisible);
        Assert.False(designer.CanDrop(Field(designer, "Amount"), Shelf.X));
    }

    [Fact]
    public void Measures_dropped_on_X_and_Size_place_the_points_and_a_new_one_replaces_the_last()
    {
        var designer = Designer();
        designer.Drop(Field(designer, "Region"), Shelf.Axis);
        designer.Drop(Field(designer, "Cost"), Shelf.Values);
        designer.Drop(Field(designer, "Quantity"), Shelf.X);
        designer.Drop(Field(designer, "Amount"), Shelf.X);
        designer.Drop(Field(designer, "Quantity"), Shelf.Size);

        var visual = designer.Visual!;
        Assert.Equal(("Amount", "Cost", "Quantity"), (visual.X!.Measure, visual.Values.Single().Measure, visual.Size!.Measure));
        Assert.Null(VisualValidator.Validate(visual));
        Assert.Equal("Only measures go in X axis", designer.RefusalReason(Field(designer, "Region"), Shelf.X));

        designer.RemoveCommand.Execute(designer.X.Single());
        Assert.Null(designer.Visual!.X);
    }

    [Fact]
    public void A_measure_moved_to_another_well_keeps_its_settings()
    {
        var designer = Designer();
        designer.Load(new VisualDefinition
        {
            Model = "sales",
            Type = VisualType.Scatter,
            Values = [new("Amount", Aggregation.Max) { SecondaryAxis = true, Time = new() { Accumulation = TimeIds.YearToDate } }, new("Cost")],
            Sort = new(new MeasureRef("Amount", Aggregation.Max) { Time = new() { Accumulation = TimeIds.YearToDate } }.Key, Descending: true),
        });
        var measure = designer.Visual!.Values[0];
        var sort = designer.Visual.Sort;

        designer.Drop(designer.Values[0], Shelf.X);

        Assert.Equal(measure, designer.Visual!.X);
        Assert.Equal(sort, designer.Visual.Sort);
        Assert.Equal("Cost", designer.Visual.Values.Single().Measure);

        designer.Drop(designer.X.Single(), Shelf.Values, 0);
        Assert.Null(designer.Visual.X);
        Assert.Equal(measure, designer.Visual.Values[0]);

        // One step of the history each
        designer.UndoCommand.Execute(null);
        designer.UndoCommand.Execute(null);
        Assert.False(designer.CanUndo);
        Assert.Equal(measure, designer.Visual.Values[0]);
    }

    [Fact]
    public void A_scatter_loaded_in_the_designer_comes_back_as_it_was()
    {
        var visual = new VisualDefinition
        {
            Model = "sales",
            Type = VisualType.Scatter,
            Axis = [new("Region")],
            X = new("Amount", Aggregation.Average),
            Values = [new("Cost")],
            Size = new("Quantity"),
            AxisScale = AxisScale.Categories,
        };
        var designer = Designer(VisualType.Bar);

        designer.Load(visual);

        Assert.Equal((visual.X, visual.Size, visual.AxisScale), (designer.Visual!.X, designer.Visual.Size, designer.Visual.AxisScale));
        Assert.False(designer.Values.Single().ShowSeriesType); // points stay points
        Assert.True(designer.Values.Single().ShowSeriesOptions);

        designer.Clear();
        Assert.Equal((null, null, AxisScale.Auto), (designer.Visual!.X, designer.Visual.Size, designer.Visual.AxisScale));
    }

    [Fact]
    public void A_measure_deleted_from_the_report_leaves_X()
    {
        var context = Context();
        context.Measures.Set(new CalculatedMeasure { Name = "ratio", Caption = "Ratio", Model = "sales", Formula = "[Cost] / [Amount]" });
        var designer = new DesignerContext(context);
        designer.Load(new VisualDefinition { Model = "sales", Type = VisualType.Scatter, X = new("ratio"), Values = [new("Cost")] });

        context.Measures.Remove("sales", "ratio");

        Assert.Null(designer.Visual!.X);
        Assert.Empty(designer.X);
        Assert.Single(designer.Values);
    }

    [Fact]
    public void The_user_chooses_the_scale_of_an_axis_of_dates_or_numbers()
    {
        var designer = Designer(VisualType.Line);
        designer.Drop(Field(designer, "Amount"), Shelf.Values);
        designer.Drop(Field(designer, "Region"), Shelf.Axis);
        Assert.False(Property(designer, "AxisScale").IsAvailable);

        foreach (var field in new[] { "Date", "Age" })
        {
            designer.RemoveCommand.Execute(designer.Axis.Single());
            designer.Drop(Field(designer, field), Shelf.Axis);
            Assert.True(Property(designer, "AxisScale").IsAvailable);
        }

        designer.AxisScale = AxisScale.Continuous;
        Assert.Equal(AxisScale.Continuous, designer.Visual!.AxisScale);

        // Kept for when the user comes back to a chart
        designer.SelectedType = VisualType.Pie;
        Assert.Equal(AxisScale.Auto, designer.Visual.AxisScale);
        designer.SelectedType = VisualType.Line;
        Assert.Equal(AxisScale.Continuous, designer.Visual.AxisScale);

        designer.UndoCommand.Execute(null);
        designer.UndoCommand.Execute(null);
        designer.UndoCommand.Execute(null);
        Assert.Equal(AxisScale.Auto, designer.AxisScale);
    }
}
