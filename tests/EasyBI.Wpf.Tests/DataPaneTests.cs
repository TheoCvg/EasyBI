using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.DragAndDrop;
using EasyBI.Wpf.Editor;

namespace EasyBI.Wpf.Tests;

/// <summary>The Data pane: the models and their fields in a tree, those of the visual being changed checked.</summary>
public class DataPaneTests
{
    private sealed record Sale(string Region, string City, DateTime Date, decimal Amount);

    private sealed record Budget(string Region, decimal Planned);

    private static EasyBIContext Context() => EasyBIContext.Create()
        .AddModel(SemanticModel.For(new[] { new Sale("Nord", "Lille", new(2026, 1, 1), 1m), new Sale("Sud", "Nice", new(2026, 1, 2), 1m) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.City, "City")
            .Column(s => s.Date, "Date")
            .Column(s => s.Amount, "Amount")
            .Hierarchy("Geography", "Geography", s => s.Region, s => s.City))
        .AddModel(SemanticModel.For(new[] { new Budget("Nord", 1m) }, "budgets")
            .Column(b => b.Region, "Region")
            .Column(b => b.Planned, "Planned"));

    private static ModelField Field(DesignerContext state, int model, string name) =>
        new(state.Context.Models[model], state.Context.Models[model].Metadata.GetField(name));

    private static ModelHierarchy Geography(DesignerContext state) => new(state.Context.Models[0], state.Context.Models[0].Metadata.Hierarchies.Single(h => h.Name == "Geography"));

    private static void Layout(UIElement element)
    {
        element.Hosted().Measure(new Size(300, 900));
        element.Arrange(new Rect(0, 0, 300, 900));
        element.UpdateLayout();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static FieldList List(DataPane pane)
    {
        Layout(pane);
        return Descendants(pane).OfType<FieldList>().Single();
    }

    private static CheckBox Box(DataPane pane, string caption) =>
        Descendants(pane).OfType<CheckBox>().Single(b => b.IsVisibleInTree() && b.DataContext is ModelField { Caption: var c } && c == caption);

    private static void Click(CheckBox box) => ((IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();

    [Fact]
    public void The_data_pane_shows_every_model_with_its_fields_that_of_the_visual_unfolded() => Sta.Run(() =>
    {
        var state = new DesignerContext(Context());
        var list = List(new DataPane { State = state });

        Assert.Equal(["sales", "budgets"], list.Groups.Select(g => g.Caption));
        Assert.Equal([true, false], list.Groups.Select(g => g.IsOpen));
        Assert.Equal(["Region", "City", "Date", "Amount", "Geography"],
            list.Groups[0].Items.Select(i => i is ModelField f ? f.Caption : ((ModelHierarchy)i).Caption));

        // Another visual unfolds its model, the others stay as the user left them
        state.Load(new VisualDefinition { Model = "budgets", Values = [new("Planned")] });
        Assert.Equal([true, true], list.Groups.Select(g => g.IsOpen));
    });

    [Fact]
    public void A_search_unfolds_the_models_that_have_a_match_and_hides_the_others() => Sta.Run(() =>
    {
        var list = new FieldList { Context = Context(), IsTree = true };

        list.Search = "plan";
        Assert.Equal(("budgets", true), (list.Groups.Single().Caption, list.Groups.Single().IsOpen));

        list.Search = "";
        Assert.Equal([true, false], list.Groups.Select(g => g.IsOpen));
    });

    [Fact]
    public void Checking_a_field_adds_it_to_the_visual_and_unchecking_it_removes_it_from_its_wells() => Sta.Run(() =>
    {
        var state = new DesignerContext(Context());
        state.Load(new VisualDefinition { Model = "sales", Axis = [new("Region")], Values = [new("Amount")], Filters = [new("Region", FilterOperator.In, ["Nord"])] });
        var pane = new DataPane { State = state };
        Layout(pane);
        Assert.Equal((true, false, true), (Box(pane, "Region").IsChecked, Box(pane, "City").IsChecked, Box(pane, "Amount").IsChecked));

        Click(Box(pane, "City"));
        Assert.Equal(["Region", "City"], state.Visual!.Axis.Select(a => a.Field));
        Assert.True(Box(pane, "City").IsChecked);

        state.Drop(Field(state, 0, "Amount"), Shelf.Tooltip);
        Click(Box(pane, "Amount"));
        Assert.Empty(state.Visual.Values);
        Assert.Null(state.Visual.Tooltip);
        Click(Box(pane, "Region"));
        Assert.Equal(["City"], state.Visual.Axis.Select(a => a.Field));
        Assert.Single(state.Visual.Filters);

        // Each click is one change; the boxes follow the history
        state.Undo();
        Assert.True(Box(pane, "Region").IsChecked);
        state.Undo();
        Assert.True(Box(pane, "Amount").IsChecked);
    });

    [Fact]
    public void A_refused_change_leaves_the_box_as_it_was_and_tells_why() => Sta.Run(() =>
    {
        var state = new DesignerContext(Context());
        state.Load(new VisualDefinition { Model = "sales", Axis = [new("Region")], Values = [new("Amount")] });
        state.Rules.Add(change => change.After.Values.Count == 0 ? "A value is needed" : null);
        var pane = new DataPane { State = state };
        Layout(pane);

        Click(Box(pane, "Amount"));
        Assert.Equal((true, "A value is needed"), (Box(pane, "Amount").IsChecked, state.Refusal));

        state.Toggle(Field(state, 1, "Planned"));
        Assert.Equal("Planned belongs to the model “budgets”, not related to the one of this visual", state.Refusal);
        Assert.Equal("sales", state.Visual!.Model);
    });

    [Fact]
    public void The_first_field_of_a_visual_gives_it_its_model_as_one_change() => Sta.Run(() =>
    {
        var state = new DesignerContext(Context()) { Title = "Plan" };
        var planned = Field(state, 1, "Planned");
        Assert.True(state.CanDrop(planned, Shelf.Values));
        Assert.Equal(DragDropEffects.Copy, ((IDropHandler)state).DragOver(new DropInfo { Item = planned, Key = Shelf.Values }));
        // Asking changes nothing
        Assert.Same(state.Context.Models[0], state.SelectedModel);

        state.Toggle(planned);
        Assert.Equal(("budgets", "Planned", "Plan"), (state.Visual!.Model, state.Visual.Values.Single().Measure, state.Visual.Title));

        state.Undo();
        Assert.Equal(("sales", 0), (state.Visual.Model, state.Visual.Values.Count));

        // The rest of the history is still there
        state.Redo();
        Assert.Equal(("budgets", "Planned"), (state.Visual.Model, state.Visual.Values.Single().Measure));
        state.Undo();
        state.Undo();
        Assert.Equal("", state.Title);
    });

    [Fact]
    public void Fields_that_did_not_change_keep_their_place_when_the_list_is_refreshed() => Sta.Run(() =>
    {
        var context = Context();
        context.Columns.Set(new() { Name = "col_1", Caption = "Double", Model = "sales", Formula = "[Amount] * 2" });
        context.Hierarchies.Set(new() { Name = "places", Caption = "Places", Model = "sales", Levels = [new("Region"), new("City")] });
        var list = new FieldList { Context = context, IsTree = true };
        var items = list.Groups[0].Items;
        Assert.Contains(items, i => i is ModelHierarchy { IsReportHierarchy: true });

        context.Measures.Set(new() { Name = "calc_1", Caption = "Highest", Model = "budgets", Formula = "MAX([Planned])" });

        Assert.Same(items, list.Groups[0].Items);
        Assert.Contains(list.Groups[1].Items, i => i is ModelField { Caption: "Highest" });
    });

    [Fact]
    public void A_rule_can_keep_a_visual_without_fields_on_its_model() => Sta.Run(() =>
    {
        var state = new DesignerContext(Context());
        state.Rules.Add(change => change.After.Model != change.Before.Model ? "Sales only" : null);

        state.Toggle(Field(state, 1, "Planned"));

        Assert.Equal(("sales", "Sales only"), (state.Visual!.Model, state.Refusal));
        Assert.Same(state.Context.Models[0], state.SelectedModel);
    });

    [Fact]
    public void A_hierarchy_is_checked_rather_than_its_level_but_a_date_explored_from_its_years_is() => Sta.Run(() =>
    {
        var state = new DesignerContext(Context());

        state.Toggle(Geography(state));
        Assert.Equal((true, false), (state.IsUsed(Geography(state)), state.IsUsed(Field(state, 0, "Region"))));
        state.Toggle(Field(state, 0, "Region"));
        Assert.Equal("Region is already in Axis, as a level of Geography", state.Refusal);
        state.Toggle(Geography(state));
        Assert.Empty(state.Axis);

        state.Toggle(Field(state, 0, "Date"));
        Assert.True(state.Axis.Single().IsExplored);
        Assert.True(state.IsUsed(Field(state, 0, "Date")));
    });

    [Fact]
    public void The_menu_of_a_model_adds_to_it() => Sta.Run(() =>
    {
        var list = new FieldList { Context = Context(), IsTree = true };
        Layout(list);

        Assert.True(FieldList.AddMeasureCommand.CanExecute(list.Groups[1].Model, list));
        // No model is related to it
        Assert.False(FieldList.AddRelatedColumnCommand.CanExecute(list.Groups[1].Model, list));
    });

    [Fact]
    public void A_field_list_without_a_visual_has_no_boxes() => Sta.Run(() =>
    {
        var list = new FieldList { Context = Context() };
        Layout(list);

        Assert.All(Descendants(list).OfType<CheckBox>(), b => Assert.Equal(Visibility.Collapsed, b.Visibility));
    });
}

internal static class VisualTreeVisibility
{
    /// <summary>Whether nothing above an element hides it (<see cref="UIElement.IsVisible"/> is false without a window).</summary>
    public static bool IsVisibleInTree(this DependencyObject element)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }
}
