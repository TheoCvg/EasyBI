using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Tests;

/// <summary>Exploring a hierarchy in a visual, and putting one on the axis in the designer and on a dashboard.</summary>
public class HierarchyUiTests
{
    private sealed record Sale(DateTime Date, string Region, string City, decimal Amount);

    private static readonly Sale[] Sales =
    [
        new(new(2023, 2, 1), "North", "Lille", 10m),
        new(new(2024, 1, 5), "North", "Lille", 20m),
        new(new(2024, 2, 5), "North", "Amiens", 35m),
        new(new(2024, 5, 5), "South", "Nice", 40m),
    ];

    private static QueryableSemanticModel<Sale> Model() => SemanticModel.For(Sales, "sales").Hierarchy("Geography", "Geo", s => s.Region, s => s.City);

    private static readonly VisualDefinition ByPlace = new()
    {
        Id = "places", Title = "Sales", Model = "sales", Type = VisualType.Bar, Axis = [new("Region") { Hierarchy = "Geo" }], Values = [new("Amount")],
    };

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    // Shows the view, away from the screen, once its first level is drawn
    private static void Shown(Action<VisualView, RecordingRenderer, FilterContext> test) => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var renderer = new RecordingRenderer();
        var context = EasyBIContext.Create().AddModel(Model()).UseRenderer(renderer);
        var filters = new FilterContext();
        var view = new VisualView { Context = context, Definition = ByPlace, FilterContext = filters };
        var window = new Window { Content = view, Width = 300, Height = 200, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            WaitFor(renderer, "North", "South");
            test(view, renderer, filters);
        }
        finally
        {
            window.Close();
        }
    });

    // Waits for the chart of these categories
    private static void WaitFor(RecordingRenderer renderer, params string[] categories)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!Categories().SequenceEqual(categories) && DateTime.UtcNow < deadline)
        {
            Pump();
            Thread.Sleep(5);
        }
        Assert.Equal(categories, Categories());

        IEnumerable<string> Categories() => renderer.Visual?.X?.Categories ?? [];
    }

    private static IEnumerable<ButtonBase> Buttons(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().SelectMany(c => c is ButtonBase button ? [button] : Buttons(c));

    private static ButtonBase Button(VisualView view, string name) => Buttons(view).Single(b => AutomationProperties.GetName(b) == name);

    private static void Click(ButtonBase button)
    {
        if (button is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    [Fact]
    public void Clicking_an_element_goes_into_it_once_the_user_asked_for_it() => Shown((view, renderer, filters) =>
    {
        renderer.Host!.Select(new CategorySelection(renderer.Category("North")));
        Assert.Equal("North", Assert.Single(filters.Selections).Elements[0].Values[0]);

        Click(Button(view, "Click an element to see its detail"));
        renderer.Host!.Select(new CategorySelection(renderer.Category("North")));

        WaitFor(renderer, "Amiens", "Lille");
        Assert.Equal("North", view.Drill!.Description);
        // What was picked is no longer shown
        Assert.Empty(filters.Selections);
        Assert.Equal((true, false, false), (Button(view, "Go back up").IsEnabled, Button(view, "Show the next level").IsEnabled, Button(view, "Add the next level").IsEnabled));

        Click(Button(view, "Go back up"));
        WaitFor(renderer, "North", "South");
        Assert.Null(view.DrillPath);
    });

    [Fact]
    public void An_element_picked_in_a_detail_filters_the_others_on_what_was_gone_into() => Shown((view, renderer, filters) =>
    {
        view.DrillPath = Drilling.Into(view.Drill!, new([new("Region")], ["North"]));
        WaitFor(renderer, "Amiens", "Lille");

        renderer.Host!.Select(new CategorySelection(renderer.Category("Lille")));

        Assert.Equal(["Region: North", "City: Lille"], filters.FiltersFor(new() { Model = "sales" }).Select(f => $"{f.Field}: {f.Values.Single()}"));
        var interaction = view.InteractionFor(new CategorySelection(renderer.Category("Lille")))!;
        Assert.Equal(["Region", "City"], interaction.DataFilters.Select(f => f.Field));
        Assert.Equal(view.DrillPath, interaction.Drill);
        Assert.Equal(ByPlace, interaction.Visual);
    });

    [Fact]
    public void The_buttons_show_the_next_level_for_every_element() => Shown((view, renderer, _) =>
    {
        Click(Button(view, "Show the next level"));
        WaitFor(renderer, "Amiens", "Lille", "Nice");
        Click(Button(view, "Go back up"));
        WaitFor(renderer, "North", "South");
        Click(Button(view, "Add the next level"));
        WaitFor(renderer, "North / Amiens", "North / Lille", "South / Nice");
    });

    [Fact]
    public void The_menu_of_a_visual_explores_its_hierarchy_before_the_entries_of_the_application() => Shown((view, renderer, _) =>
    {
        List<string> Entries(DataSelection? selection)
        {
            var menu = view.Context!.MenuFor(view, view.InteractionFor(selection)!);
            return [.. menu!.Items.OfType<MenuItem>().Select(i => i.Header as string ?? ((TextBlock)i.Header).Text)];
        }
        view.Context!.VisualMenuOpening += (_, e) => e.Menu.Items.Add(new MenuItem { Header = "Entry" });

        Assert.Equal(["Go into North", "Show the next level", "Add the next level", "Entry"], Entries(new CategorySelection(renderer.Category("North"))));
        Assert.Equal(["Show the next level", "Add the next level", "Entry"], Entries(null));

        var into = view.Context.MenuFor(view, view.InteractionFor(new CategorySelection(renderer.Category("North")))!)!;
        ((MenuItem)into.Items[0]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        WaitFor(renderer, "Amiens", "Lille");
        Assert.Equal(["Go back up", "Entry"], Entries(new CategorySelection(0)));
    });

    [Fact]
    public void A_change_of_the_visual_keeps_the_level_but_another_hierarchy_opens_on_its_first() => Shown((view, renderer, _) =>
    {
        view.DrillPath = Drilling.Next(view.Drill!);
        WaitFor(renderer, "Amiens", "Lille", "Nice");

        view.Definition = ByPlace with { Title = "Other", Sort = new("Amount", Descending: true) };
        WaitFor(renderer, "Nice", "Amiens", "Lille");

        view.Definition = ByPlace with { Axis = [new("Date", DateGrain.Year) { Hierarchy = "Date" }] };
        WaitFor(renderer, "2023", "2024");
        Assert.False(view.Drill!.CanGoUp);
        Assert.Equal("places", view.DrillPath!.VisualId);
    });

    private sealed class Page
    {
        public VisualDefinition? Visual { get; set; }

        public DrillPath? Path { get; set; }
    }

    [Fact]
    public void Showing_another_visual_leaves_the_paths_that_the_application_keeps() => Shown((view, renderer, _) =>
    {
        var next = Drilling.Next(view.Drill!);
        var first = new Page { Visual = ByPlace, Path = next };
        var second = new Page { Visual = ByPlace with { Id = "other" }, Path = next with { VisualId = "other" } };
        foreach (var isPathFirst in new[] { false, true })
        {
            BindingOperations.ClearAllBindings(view);
            void Bind(DependencyProperty property, string path) => BindingOperations.SetBinding(view, property, new Binding(path));
            view.DataContext = first;
            if (isPathFirst) Bind(VisualView.DrillPathProperty, nameof(Page.Path));
            Bind(VisualView.DefinitionProperty, nameof(Page.Visual));
            if (!isPathFirst) Bind(VisualView.DrillPathProperty, nameof(Page.Path));
            WaitFor(renderer, "Amiens", "Lille", "Nice");

            view.DataContext = second;
            Pump();
            Assert.True(view.Drill!.CanGoUp);
            view.DataContext = null;
            Pump();
            view.DataContext = first;
            Pump();
            Assert.True(view.Drill!.CanGoUp);

            Assert.Equal((next, "other"), (first.Path, second.Path?.VisualId));
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Showing_another_visual_leaves_what_was_picked_in_a_detail(bool isPathFirst) => Shown((view, renderer, filters) =>
    {
        view.DrillPath = Drilling.Into(view.Drill!, new([new("Region")], ["North"]));
        WaitFor(renderer, "Amiens", "Lille");
        renderer.Host!.Select(new CategorySelection(renderer.Category("Lille")));
        var path = view.DrillPath;

        void Show(VisualDefinition visual, DrillPath? drill)
        {
            if (isPathFirst) view.DrillPath = drill;
            view.Definition = visual;
            view.DrillPath = drill;
        }
        Show(ByPlace with { Id = "other" }, null);
        // Filtered by what was picked
        WaitFor(renderer, "North");
        Show(ByPlace, path);
        WaitFor(renderer, "Amiens", "Lille");
        Assert.Equal("places", Assert.Single(filters.Selections).SourceVisualId);

        // Back up in the same visual: no longer shown
        view.DrillPath = null;
        WaitFor(renderer, "North", "South");
        Assert.Empty(filters.Selections);
    });

    [Fact]
    public void A_menu_opened_while_a_level_loads_is_about_what_the_screen_shows() => Shown((view, renderer, _) =>
    {
        view.DrillPath = Drilling.Into(view.Drill!, new([new("Region")], ["North"]));

        // Not drawn yet
        var interaction = view.InteractionFor(new CategorySelection(renderer.Category("South")))!;
        Assert.Equal("South", interaction.Element!.Values[0]);
        Assert.Null(interaction.Drill);

        WaitFor(renderer, "Amiens", "Lille");
        Assert.Equal(view.DrillPath, view.InteractionFor(null)!.Drill);
    });

    [Fact]
    public void A_value_of_a_column_that_becomes_the_level_shown_is_still_drawn_and_found() => Shown((view, renderer, _) =>
    {
        view.Definition = ByPlace with { Values = [new("City")] };
        view.DrillPath = Drilling.Next(view.Drill!);
        WaitFor(renderer, "Amiens", "Lille", "Nice");

        Assert.Equal("City", view.InteractionFor(new CategorySelection(0, 0))!.Measure!.Measure);
    });

    [Fact]
    public void A_visual_without_a_hierarchy_has_no_button() => Shown((view, renderer, _) =>
    {
        view.Definition = ByPlace with { Axis = [new("City")] };
        WaitFor(renderer, "Amiens", "Lille", "Nice");

        Assert.Empty(Buttons(view));
    });

    // --- Designer ---

    private static DesignerContext Designer() => new(EasyBIContext.Create().AddModel(Model()));

    private static FieldDescriptor Field(DesignerContext designer, string name) => designer.Fields.First(f => f.Name == name);

    private static ModelHierarchy Geo(DesignerContext designer) => new(designer.SelectedModel!, designer.SelectedModel!.Metadata.Hierarchies[0]);

    [Fact]
    public void A_date_dropped_on_the_axis_brings_its_levels_and_can_go_back_to_one()
    {
        var designer = Designer();
        designer.Drop(Field(designer, "Date"), Shelf.Axis);

        Assert.Equal([new FieldRef("Date", DateGrain.Year) { Hierarchy = "Date" }], designer.Visual!.Axis);
        Assert.Equal(["levels", "Year"], designer.Axis[0].Badges);
        Assert.Equal([null, "Date"], designer.Axis[0].HierarchyOptions.Select(o => o.Value));

        // Another level to open on, then this level only
        designer.Axis[0].Grain = DateGrain.Month;
        Assert.Equal([new FieldRef("Date", DateGrain.Month) { Hierarchy = "Date" }], designer.Visual.Axis);
        designer.Axis[0].Hierarchy = null;
        Assert.Equal([new FieldRef("Date", DateGrain.Month)], designer.Visual.Axis);
        // The instants are no level
        designer.Axis[0].Hierarchy = "Date";
        designer.Axis[0].Grain = DateGrain.None;
        Assert.Equal([new FieldRef("Date")], designer.Visual.Axis);
        designer.Axis[0].Hierarchy = "Date";
        Assert.Equal([new FieldRef("Date", DateGrain.Year) { Hierarchy = "Date" }], designer.Visual.Axis);
    }

    [Fact]
    public void A_date_is_a_single_level_in_the_legend_and_next_to_another_hierarchy()
    {
        var designer = Designer();
        designer.Drop(Field(designer, "Date"), Shelf.Legend);
        Assert.Equal(new FieldRef("Date", DateGrain.Month), designer.Visual!.Legend);
        Assert.False(designer.Legend[0].HasHierarchies);

        designer.Drop(Geo(designer), Shelf.Axis);
        designer.Drop(Field(designer, "Date"), Shelf.Axis);
        Assert.Equal([new FieldRef("Region") { Hierarchy = "Geo" }, new FieldRef("Date", DateGrain.Month)], designer.Visual.Axis);

        designer.Drop(designer.Axis[0], Shelf.Legend);
        Assert.Equal(new FieldRef("Region"), designer.Visual.Legend);
    }

    [Fact]
    public void A_hierarchy_goes_on_the_axis_once()
    {
        var designer = Designer();
        Assert.False(designer.CanDrop(Geo(designer), Shelf.Values));
        Assert.Equal("Geography is a hierarchy: it goes in Axis", designer.RefusalReason(Geo(designer), Shelf.Legend));
        Assert.StartsWith("Geography belongs to the model", designer.RefusalReason(Geo(designer) with { Model = Model() }, Shelf.Axis));

        designer.AddFieldCommand.Execute(Geo(designer));

        Assert.Equal("Geography", Assert.Single(designer.Axis).Caption);
        Assert.Equal("Axis already has a hierarchy", designer.RefusalReason(Geo(designer), Shelf.Axis));
        designer.Axis[0].Hierarchy = null;
        Assert.Equal("Region is already in Axis", designer.RefusalReason(Geo(designer), Shelf.Axis));
    }

    [Theory]
    [InlineData("Geo")]
    [InlineData("Unknown")]
    public void The_designer_keeps_the_hierarchy_of_a_visual_it_opens(string hierarchy)
    {
        var visual = ByPlace with { Axis = [new("Region") { Hierarchy = hierarchy }] };
        var designer = Designer();

        designer.Load(visual);

        Assert.Equal(visual.Axis, designer.Visual!.Axis);
        Assert.Contains(designer.Axis[0].HierarchyOptions, o => o.Value == hierarchy);
    }

    // --- Field list and dashboard ---

    [Fact]
    public void The_field_list_shows_the_hierarchies_that_the_model_declares() => Sta.Run(() =>
    {
        var list = new FieldList { Context = EasyBIContext.Create().AddModel(Model()) };

        var hierarchy = Assert.Single(list.Hierarchies);
        Assert.Equal(("Geography", "Region › City", false), (hierarchy.Caption, hierarchy.Summary, hierarchy.IsReportHierarchy));
        Assert.False(FieldList.EditHierarchyCommand.CanExecute(hierarchy, list));

        // Those of the report too, which the user can change
        list.Context!.Hierarchies.Set(Cities);
        Assert.Equal(["Geography", "Cities"], list.Hierarchies.Select(h => h.Caption));
        Assert.Same(Cities, list.Hierarchies[1].Definition);
        Assert.True(FieldList.DeleteHierarchyCommand.CanExecute(list.Hierarchies[1], list));

        list.Search = "cit";
        Assert.Equal("Cities", Assert.Single(list.Hierarchies).Caption);
    });

    // --- Hierarchies of the report ---

    private static readonly ReportHierarchy Cities = new() { Name = "hierarchy_1", Caption = "Cities", Model = "sales", Levels = [new("City"), new("Date", DateGrain.Year)] };

    [Fact]
    public void The_user_builds_a_hierarchy_from_the_columns_of_the_model()
    {
        var context = EasyBIContext.Create().AddModel(Model());
        var editor = new HierarchyEditor(context, context.Models[0]);
        Option<FieldRef> Column(string key) => editor.AvailableColumns.Single(c => c.Value.Key == key);
        Assert.Equal((true, false, null), (editor.IsNew, editor.CanSave, editor.Save()));

        editor.AddCommand.Execute(Column("Date.Month"));
        editor.AddCommand.Execute(Column("City"));
        editor.AddCommand.Execute(Column("Region"));
        Assert.DoesNotContain(editor.AvailableColumns, c => c.Value.Key == "City");
        Assert.False(editor.MoveUpCommand.CanExecute(editor.Levels[0]));
        editor.MoveUpCommand.Execute(editor.Levels[2]);
        editor.RemoveCommand.Execute(editor.Levels[0]);

        Assert.Equal("Region › City", editor.DefaultCaption);
        Assert.Empty(context.Hierarchies.Hierarchies);
        var saved = editor.Save()!;
        Assert.Equal(("Region › City", "sales"), (saved.Caption, saved.Model));
        Assert.Equal([new("Region"), new FieldRef("City")], Assert.Single(context.Hierarchies.Hierarchies).Levels);

        var again = new HierarchyEditor(context, context.Models[0], saved) { Caption = " Places " };
        again.MoveDownCommand.Execute(again.Levels[0]);
        again.Save();
        Assert.Equal((saved.Name, "Places"), (context.Hierarchies.Hierarchies.Single().Name, context.Hierarchies.Hierarchies[0].Caption));
        Assert.Equal("City", context.Hierarchies.Hierarchies[0].Levels[0].Field);
    }

    [Fact]
    public void The_window_of_a_hierarchy_shows_its_levels() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create().AddModel(Model());
        var window = new HierarchyWindow(new HierarchyEditor(context, context.Models[0], Cities)) { Left = -10000, Top = -10000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        Pump();
        try
        {
            Assert.Equal("Edit the hierarchy", window.Title);
            Assert.Equal(["City", "Date (Year)"], Descendants<ListBox>(window).Single(l => l is not null).Items.OfType<Option<FieldRef>>().Select(o => o.Label));
            Assert.True(Buttons(window).OfType<Button>().Single(b => b.IsDefault).IsEnabled);
        }
        finally
        {
            window.Close();
        }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().SelectMany(c => c is T found ? [found] : Descendants<T>(c));

    [Fact]
    public void A_visual_follows_the_changes_of_a_hierarchy_of_the_report() => Shown((view, renderer, _) =>
    {
        view.Context!.Hierarchies.Set(Cities);
        view.Definition = ByPlace with { Axis = [new("City") { Hierarchy = Cities.Name }] };
        WaitFor(renderer, "Amiens", "Lille", "Nice");
        view.DrillPath = Drilling.Next(view.Drill!);
        WaitFor(renderer, "2023", "2024");

        view.Context.Hierarchies.Set(Cities with { Levels = [new("City"), new("Region")] });
        WaitFor(renderer, "North", "South");

        view.Context.Hierarchies.Remove(Cities.Model, Cities.Name);
        WaitFor(renderer, "Amiens", "Lille", "Nice");
        Assert.Empty(Buttons(view));
    });

    [Fact]
    public void The_designer_follows_the_hierarchies_of_the_report()
    {
        var designer = Designer();
        designer.Context.Hierarchies.Set(Cities);
        designer.Drop(Field(designer, "City"), Shelf.Axis);
        designer.SelectedItem = designer.Axis[0];
        DesignerProperty Hierarchy() => designer.Properties.SelectMany(s => s.Properties).Single(p => p.Key == "Hierarchy");
        Assert.Equal(["This level only", "Geography", "Cities"], Hierarchy().Choices!.Select(c => c.Label));

        designer.Axis[0].Hierarchy = Cities.Name;
        designer.Context.Hierarchies.Set(Cities with { Caption = "Towns" });
        Assert.Equal("Towns", designer.Axis[0].Caption);
        Assert.Contains("Towns", Hierarchy().Choices!.Select(c => c.Label));

        // Deleted, or without this level: the column alone
        designer.Context.Hierarchies.Remove(Cities.Model, Cities.Name);
        Assert.Equal([new FieldRef("City")], designer.Visual!.Axis);
        designer.Context.Hierarchies.Set(Cities);
        designer.Axis[0].Hierarchy = Cities.Name;
        designer.Context.Hierarchies.Set(Cities with { Levels = [new("Region"), new("Date", DateGrain.Year)] });
        Assert.Equal([new FieldRef("City")], designer.Visual.Axis);
    }

    [Fact]
    public void A_visual_takes_another_hierarchy_once_its_own_is_deleted() => Sta.Run(() =>
    {
        var visual = ByPlace with { Axis = [new("City") { Hierarchy = Cities.Name }] };
        var context = EasyBIContext.Create().AddModel(Model());
        var view = new Dashboard.DashboardView { Context = context };
        view.Load(new() { Report = new() { Visuals = [visual], Hierarchies = [Cities] } });
        var geo = new ModelHierarchy(context.Models[0], context.Models[0].Metadata.Hierarchies[0]);
        Assert.Null(FieldVisuals.AddHierarchy(context.Clean(visual), geo.Model, geo.Hierarchy));

        context.Hierarchies.Remove(Cities.Model, Cities.Name);

        Assert.Equal([new FieldRef("City"), new("Region") { Hierarchy = "Geo" }], FieldVisuals.AddHierarchy(context.Clean(visual), geo.Model, geo.Hierarchy)!.Axis);
        var saved = view.Capture().Report;
        Assert.Equal([new FieldRef("City")], Assert.Single(saved.Visuals).Axis);
        Assert.Empty(context.Validate(saved));

        // The designer too, opened on the visual as it was
        var designer = new DesignerContext(context);
        designer.Load(visual);
        Assert.Null(designer.Axis[0].Hierarchy);
        Assert.Null(designer.RefusalReason(geo, Shelf.Axis));
    });

    [Fact]
    public void A_hierarchy_that_no_longer_fits_its_model_can_be_repaired() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create().AddModel(Model());
        context.Hierarchies.Set(Cities with { Levels = [new("Region"), new("Gone")] });
        var list = new FieldList { Context = context };

        var broken = list.Hierarchies.Single(h => h.IsReportHierarchy);
        Assert.Equal((true, "Region › Gone"), (broken.IsBroken, broken.Summary));
        Assert.True(FieldList.EditHierarchyCommand.CanExecute(broken, list) && FieldList.DeleteHierarchyCommand.CanExecute(broken, list));
        var designer = new DesignerContext(context);
        Assert.False(designer.CanDrop(broken, Shelf.Axis));
        Assert.Equal("Region › Gone: this hierarchy does not fit its model. Edit it to repair it.", designer.RefusalReason(broken, Shelf.Axis));

        // A visual that names it takes another one, on a dashboard as in the designer, which shows it under its caption
        var visual = ByPlace with { Axis = [new("Region") { Hierarchy = Cities.Name }] };
        var (model, date) = (context.Models[0], Drilling.Find(context.Models[0].Metadata, "Date")!);
        Assert.Null(FieldVisuals.AddHierarchy(visual, model, date));
        Assert.NotNull(FieldVisuals.AddHierarchy(visual, model, date, metadata: context.MetadataOf(model)));
        designer.Load(visual);
        Assert.Equal(visual.Axis, designer.Visual!.Axis);
        Assert.Equal(Cities.Caption, designer.Axis[0].HierarchyOptions.Single(o => o.Value == Cities.Name).Label);
        Assert.DoesNotContain("levels", designer.Axis[0].Badges);

        var editor = new HierarchyEditor(context, context.Models[0], broken.Definition);
        editor.RemoveCommand.Execute(editor.Levels[1]);
        editor.AddCommand.Execute(editor.AvailableColumns.Single(c => c.Value.Key == "City"));
        editor.Save();
        Assert.False(list.Hierarchies.Single(h => h.IsReportHierarchy).IsBroken);
    });

    [Fact]
    public void A_hierarchy_whose_name_the_model_took_gets_another_one()
    {
        var context = EasyBIContext.Create().AddModel(Model());
        context.Hierarchies.Set(Cities with { Name = "Geo" });
        Assert.False(HierarchyContext.IsUsable(context.Hierarchies.Hierarchies[0], context.Models[0].Metadata));

        new HierarchyEditor(context, context.Models[0], context.Hierarchies.Hierarchies[0]).Save();

        Assert.True(HierarchyContext.IsUsable(Assert.Single(context.Hierarchies.Hierarchies), context.Models[0].Metadata));
    }

    [Fact]
    public void A_name_made_from_the_levels_follows_them()
    {
        var context = EasyBIContext.Create().AddModel(Model());
        context.Hierarchies.Set(Cities with { Caption = "City › Date (Year)" });
        var editor = new HierarchyEditor(context, context.Models[0], context.Hierarchies.Hierarchies[0]);

        Assert.Equal("", editor.Caption);
        editor.RemoveCommand.Execute(editor.Levels[1]);
        editor.AddCommand.Execute(editor.AvailableColumns.Single(c => c.Value.Key == "Region"));
        Assert.Equal("City › Region", editor.Save()!.Caption);
    }

    [Fact]
    public void What_was_picked_in_a_detail_goes_with_its_hierarchy() => Shown((view, renderer, filters) =>
    {
        view.Context!.Hierarchies.Set(Cities);
        view.Definition = ByPlace with { Axis = [new("City") { Hierarchy = Cities.Name }] };
        WaitFor(renderer, "Amiens", "Lille", "Nice");
        view.DrillPath = Drilling.Into(view.Drill!, new([new("City")], ["Lille"]));
        WaitFor(renderer, "2023", "2024");
        renderer.Host!.Select(new CategorySelection(0));
        Assert.Single(filters.Selections);

        view.Context.Hierarchies.Remove(Cities.Model, Cities.Name);
        WaitFor(renderer, "Amiens", "Lille", "Nice");
        Assert.Empty(filters.Selections);
    });

    [Fact]
    public void A_dashboard_opens_and_saves_the_hierarchies_of_its_report() => Sta.Run(() =>
    {
        var document = new Dashboard.DashboardDocument { Report = new() { Hierarchies = [Cities] } };
        var view = new Dashboard.DashboardView();
        view.Load(document);
        Assert.Equal([Cities], view.Capture().Report.Hierarchies);

        view.Context = EasyBIContext.Create().AddModel(Model());
        Assert.Equal([Cities], view.Context.Hierarchies.Hierarchies);
        view.Context.Hierarchies.Remove(Cities.Model, Cities.Name);
        Assert.Empty(view.Capture().Report.Hierarchies);
        view.Load(document);
        Assert.Equal([Cities], view.Context.Hierarchies.Hierarchies);
    });

    [Fact]
    public void A_hierarchy_named_like_a_column_is_listed_unless_the_column_brings_it() => Sta.Run(() =>
    {
        IEnumerable<string> Listed(QueryableSemanticModel<Sale> model) => new FieldList { Context = EasyBIContext.Create().AddModel(model) }.Hierarchies.Select(h => h.Caption);
        var months = new FieldRef("Date", DateGrain.Month);

        Assert.Equal(["Places"], Listed(SemanticModel.For(Sales, "sales").Hierarchy("Places", "Region", s => s.Region, s => s.City)));
        Assert.Equal(["Regions"], Listed(SemanticModel.For(Sales, "sales").Hierarchy("Regions", "Date", new FieldRef("Region"), months)));
        Assert.Empty(Listed(SemanticModel.For(Sales, "sales").Hierarchy("Calendar", "Date", new FieldRef("Date", DateGrain.Year), months)));

        // The date does not bring the hierarchy that starts with another column
        var model = SemanticModel.For(Sales, "sales").Hierarchy("Regions", "Date", new FieldRef("Region"), months);
        Assert.Equal([months], FieldVisuals.Create(model, model.Metadata.GetField("Date")).Axis);
    });

    [Fact]
    public void Only_one_field_of_the_axis_is_given_a_hierarchy()
    {
        var designer = Designer();
        designer.Drop(Geo(designer), Shelf.Axis);
        designer.Drop(Field(designer, "Date"), Shelf.Axis);

        bool Offers(ShelfItem chip)
        {
            designer.SelectedItem = chip;
            return designer.Properties[0].Properties.Any(p => p.Key == "Hierarchy" && p.IsAvailable);
        }
        Assert.True(Offers(designer.Axis[0]));
        Assert.False(Offers(designer.Axis[1]));

        // A report with two: either can be taken off
        designer.Load(ByPlace with { Axis = [ByPlace.Axis[0], new("Date", DateGrain.Year) { Hierarchy = "Date" }] });
        Assert.True(Offers(designer.Axis[0]) && Offers(designer.Axis[1]));
    }

    [Fact]
    public void A_hierarchy_makes_a_visual_or_joins_one()
    {
        var model = Model();
        var geo = model.Metadata.Hierarchies[0];
        var reference = new FieldRef("Region") { Hierarchy = "Geo" };

        var created = FieldVisuals.Create(model, geo);
        Assert.Equal((VisualType.Bar, "Amount by Geography"), (created.Type, created.Title));
        Assert.Equal([reference], created.Axis);

        var kpi = FieldVisuals.Create(model, model.Metadata.GetField("Amount"));
        Assert.Equal([reference], FieldVisuals.AddHierarchy(kpi, model, geo)!.Axis);
        // On the axis even when the legend is free, and once
        var both = FieldVisuals.AddHierarchy(ByPlace with { Axis = [new("Date", DateGrain.Year)] }, model, geo)!;
        Assert.Equal([new FieldRef("Date", DateGrain.Year), reference], both.Axis);
        Assert.Null(both.Legend);
        Assert.Null(FieldVisuals.AddHierarchy(both, model, geo));
        Assert.Null(FieldVisuals.AddHierarchy(ByPlace with { Axis = [new("Region")] }, model, geo));
        Assert.Null(FieldVisuals.AddHierarchy(ByPlace with { Type = VisualType.Pie, Axis = [new("City")] }, model, geo));

        // A date is a single level in the legend
        Assert.Equal(new FieldRef("Date", DateGrain.Month), FieldVisuals.AddField(ByPlace, model, model.Metadata.GetField("Date"))!.Legend);
    }
}
