using System.Windows.Data;
using EasyBI.Wpf.Designer;

using EasyBI.Wpf.Editor;

namespace EasyBI.Wpf.Tests;

/// <summary>The control's own properties: a designer used without view-model, in XAML or in code.</summary>
public class VisualEditorTests
{
    private sealed record Sale(string Region, string Channel, decimal Amount);

    private static EasyBIContext Context() => EasyBIContext.Create().AddModel(
        SemanticModel.For(new[] { new Sale("Nord", "Web", 1m) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Amount"));

    private static readonly VisualDefinition Sales = new() { Model = "sales", Title = "Sales", Axis = [new("Region")], Values = [new("Amount")] };

    private sealed class Holder
    {
        public VisualDefinition? Visual { get; set; }
    }

    [Fact]
    public void Setting_the_visual_loads_it_and_the_changes_of_the_user_come_back_into_it() => Sta.Run(() =>
    {
        var designer = new VisualEditor { Context = Context(), Visual = Sales };
        Assert.Same(Sales, designer.Visual);
        Assert.Equal("Sales", designer.State!.Title);

        designer.State.Title = "Revenue";
        Assert.Equal("Revenue", designer.Visual!.Title);

        designer.State.Undo();
        Assert.Equal("Sales", designer.Visual!.Title);
    });

    [Fact]
    public void A_visual_set_before_the_context_is_loaded_with_it() => Sta.Run(() =>
    {
        // XAML may set the properties in any order
        var designer = new VisualEditor { Visual = Sales };
        designer.Context = Context();

        Assert.Equal(["Region"], designer.State!.Axis.Select(a => a.Field.Name));
        Assert.Same(Sales, designer.Visual);
    });

    [Fact]
    public void A_null_visual_starts_a_new_one() => Sta.Run(() =>
    {
        var designer = new VisualEditor { Context = Context(), Visual = Sales };

        designer.Visual = null;

        Assert.Empty(designer.State!.Axis);
        Assert.False(designer.State.CanUndo);
    });

    [Fact]
    public void A_bound_visual_receives_the_changes_of_the_user() => Sta.Run(() =>
    {
        var holder = new Holder { Visual = Sales };
        var designer = new VisualEditor { Context = Context() };
        designer.SetBinding(VisualEditor.VisualProperty, new Binding(nameof(Holder.Visual)) { Source = holder });
        Assert.Equal("Sales", designer.State!.Title);

        designer.State.Drop(designer.State.Fields.Single(d => d.Name == "Channel"), Shelf.Legend);

        Assert.Equal("Channel", holder.Visual!.Legend!.Field);
    });

    [Fact]
    public void The_rules_of_the_control_judge_the_changes_of_the_user() => Sta.Run(() =>
    {
        var designer = new VisualEditor { Context = Context(), Visual = Sales };
        designer.Rules.Add(change => change.Changes(v => v.Title) ? "Fixed title" : null);

        designer.State!.Title = "Revenue";

        Assert.Equal(("Fixed title", "Sales"), (designer.State.Refusal, designer.Visual!.Title));
    });
}
