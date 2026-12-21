using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Dashboard.Behaviors;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.DragAndDrop;
using EasyBI.Wpf.Editor;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Tests;

/// <summary>The editor of a report: visuals are selected on the page and changed in place by the panes.</summary>
public class ReportEditorTests
{
    private sealed record Sale(string Region, string Channel, decimal Amount);

    private sealed record Budget(string Region, decimal Amount);

    private static EasyBIContext Context() => EasyBIContext.Create()
        .AddModel(SemanticModel.For(new[] { new Sale("Nord", "Web", 1m) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Amount"))
        .AddModel(SemanticModel.For(new[] { new Budget("Nord", 1m) }, "budgets")
            .Column(b => b.Region, "Region")
            .Column(b => b.Amount, "Amount"));

    private static readonly VisualDefinition Sales = new() { Id = "sales", Model = "sales", Title = "Sales", Axis = [new("Region")], Values = [new("Amount")] };

    private static readonly VisualDefinition Note = new() { Id = "note", Type = VisualType.Text, Text = new TextContent { Text = "Note" } };

    private static ReportDefinition Report(params VisualDefinition[] visuals) => new() { Pages = [new() { Id = "overview", Visuals = visuals }] };

    // Behaviors are attached when the page loads: here, the history alone
    private static (ReportEditor Editor, UndoRedoBehavior History) Editor(ReportDefinition report)
    {
        var editor = new ReportEditor { Context = Context(), FilterContext = new FilterContext() };
        editor.Dashboard.UseDefaultBehaviors = false;
        var history = new UndoRedoBehavior();
        Interaction.GetBehaviors(editor.Dashboard).Add(history);
        editor.Report = report;
        return (editor, history);
    }

    private static DashboardItem Item(ReportEditor editor, string id) => editor.Dashboard.Items.Single(i => i.Visual?.Id == id);

    private static FieldDescriptor Field(DesignerContext state, string name) => state.Fields.First(f => f.Name == name);

    private static IReadOnlyList<VisualDefinition> Saved(ReportEditor editor) => editor.Report!.Pages[0].Visuals;

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static void PumpUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < until)
        {
            Pump();
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void A_visual_selected_on_the_page_is_changed_in_place_by_the_panes() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Report(Sales, Note));
        var state = editor.State!;
        Assert.False(state.HasVisual);

        editor.Dashboard.Select(Item(editor, "sales"));
        Assert.True(state.HasVisual);
        Assert.Equal(("Sales", "Region"), (state.Title, state.Axis.Single().Field.Name));

        state.Title = "Revenue";
        state.Drop(Field(state, "Channel"), Shelf.Legend);

        Assert.Equal(("Revenue", "Channel"), (Item(editor, "sales").Visual!.Title, Item(editor, "sales").Visual!.Legend!.Field));
        Assert.Equal(["Revenue", ""], Saved(editor).Select(v => v.Title));
    });

    [Fact]
    public void Each_change_of_the_panes_is_a_step_of_the_history_of_the_page() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Report(Sales));
        var state = editor.State!;
        editor.Dashboard.Select(Item(editor, "sales"));
        state.Drop(Field(state, "Channel"), Shelf.Legend);
        state.SelectedItem = state.Axis[0];
        state.Axis[0].SortDirection = System.ComponentModel.ListSortDirection.Descending;

        history.Undo();
        Assert.Null(Item(editor, "sales").Visual!.Sort);
        // The panes show the visual as it is again, the same chip selected
        Assert.Same(state.Axis[0], state.SelectedItem);
        Assert.Equal("Channel", state.Legend.Single().Field.Name);

        history.Undo();
        Assert.Empty(state.Legend);
        Assert.Null(Saved(editor).Single().Legend);
        Assert.False(state.CanUndo);

        history.Redo();
        Assert.Equal("Channel", state.Legend.Single().Field.Name);
    });

    [Fact]
    public void Without_a_selected_visual_the_first_field_makes_a_new_one_selected_on_the_page() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Report(Sales));
        var state = editor.State!;
        var changes = 0;
        editor.Dashboard.Changed += (_, _) => changes++;

        // Settings alone make nothing
        state.Title = "Margins";
        Assert.Single(editor.Dashboard.Items);

        state.AddFieldCommand.Execute(Field(state, "Amount"));

        var created = Assert.Single(editor.Dashboard.SelectedItems);
        Assert.Equal((VisualType.Bar, "Amount"), (created.Visual!.Type, created.Visual.Values.Single().Measure));
        Assert.True(state.HasVisual);
        Assert.Equal(1, changes);
        Assert.Equal(2, Saved(editor).Count);

        history.Undo();
        Assert.Equal(["sales"], Saved(editor).Select(v => v.Id));
        Assert.False(state.HasVisual);
    });

    [Theory]
    [InlineData("Bar")]
    [InlineData("Line")]
    public void Picking_a_type_without_a_selected_visual_makes_one_of_that_type(string type) => Sta.Run(() =>
    {
        var (editor, _) = Editor(Report(Note));
        var state = editor.State!;
        editor.Dashboard.Select(Item(editor, "note"));
        Assert.False(state.HasVisual);

        state.TypeOptions.Single(o => o.Type == VisualType.Parse(type)).ChooseCommand.Execute(null);

        var created = Assert.Single(editor.Dashboard.SelectedItems);
        Assert.Equal(VisualType.Parse(type), created.Visual!.Type);
        Assert.Equal(VisualType.Text, Item(editor, "note").Visual!.Type);
    });

    [Fact]
    public void A_new_visual_fills_the_empty_place_of_an_empty_page() => Sta.Run(() =>
    {
        var (editor, _) = Editor(new ReportDefinition());
        var state = editor.State!;

        var place = editor.NewVisual();
        Assert.Same(place, Assert.Single(editor.Dashboard.Items));
        Assert.Same(place, Assert.Single(editor.Dashboard.SelectedItems));
        Assert.False(state.HasVisual);

        state.Drop(Field(state, "Region"), Shelf.Axis);

        Assert.Same(place, Assert.Single(editor.Dashboard.Items));
        Assert.Equal("Region", place.Visual!.Axis.Single().Field);
    });

    [Fact]
    public void Editing_a_visual_selects_it_and_opens_its_pane_instead_of_a_dialog() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Report(Sales));
        editor.IsVisualizationsPaneOpen = false;

        editor.Dashboard.EditItem(Item(editor, "sales"));

        Assert.Same(Item(editor, "sales"), Assert.Single(editor.Dashboard.SelectedItems));
        Assert.True(editor.IsVisualizationsPaneOpen);
        Assert.Equal("Sales", editor.State!.Title);
    });

    [Fact]
    public void A_visual_changed_on_the_page_shows_in_the_panes() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Report(Sales));
        editor.Dashboard.Select(Item(editor, "sales"));

        // As a field dropped on it does
        editor.Dashboard.SetVisual(Item(editor, "sales"), Sales with { Legend = new("Channel") });

        Assert.Equal("Channel", editor.State!.Legend.Single().Field.Name);
    });

    [Fact]
    public void A_visual_of_a_model_the_application_lacks_is_left_as_it_is() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Report(Sales with { Model = "gone" }));

        editor.Dashboard.Select(Item(editor, "sales"));

        Assert.False(editor.State!.HasVisual);
        Assert.Equal("gone", Saved(editor).Single().Model);
    });

    [Fact]
    public void The_rules_of_the_editor_judge_the_changes_of_the_panes() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Report(Sales));
        editor.Rules.Add(change => change.Changes(v => v.Type) ? "Fixed type" : null);
        editor.Dashboard.Select(Item(editor, "sales"));

        editor.State!.SelectedType = VisualType.Line;

        Assert.Equal(("Fixed type", VisualType.Bar), (editor.State.Refusal, Saved(editor).Single().Type));
    });

    [Fact]
    public void The_filters_of_the_page_and_of_the_report_are_saved_and_undone_with_it() => Sta.Run(() =>
    {
        var north = new FilterSpec("Region", FilterOperator.In, ["Nord"]);
        var (editor, history) = Editor(Report(Sales) with { Filters = [new("sales", north)] });
        var filters = editor.FilterContext!;
        Assert.Equal(["Region"], filters.Filters.Select(f => f.Filter.Field));

        filters.SetPageFilter("budgets", north);
        filters.RemoveFilter("sales", "Region");

        Assert.Equal("budgets", editor.Report!.Pages[0].Filters.Single().Model);
        Assert.Empty(editor.Report.Filters);

        history.Undo();
        Assert.Equal(["Region"], filters.Filters.Select(f => f.Filter.Field));
        Assert.Single(editor.Report.Filters);
        history.Undo();
        Assert.Empty(filters.PageFilters);
        Assert.Empty(editor.Report!.Pages[0].Filters);
    });

    [Fact]
    public void A_filter_list_takes_the_columns_dropped_on_it_and_says_why_it_refuses_a_measure() => Sta.Run(() =>
    {
        var context = Context();
        var filters = new FilterContext();
        var list = new FilterList(FilterLevel.Page) { Context = context, FilterContext = filters };
        IDropHandler handler = list;
        var sales = context.Models[0];
        var region = new ModelField(sales, sales.Metadata.GetField("Region"));
        var amount = new ModelField(sales, new FieldDescriptor("Total", "Total", FieldKind.Measure, DataType.Number));

        Assert.Equal(DragDropEffects.Copy, handler.DragOver(new DropInfo { Item = region }));
        handler.Drop(new DropInfo { Item = region });
        Assert.Equal("Region", list.Slicers.Single().Filter.Field.Name);
        Assert.True(list.Slicers.Single().Filter.IsExpanded);

        Assert.Equal(DragDropEffects.None, handler.DragOver(new DropInfo { Item = region }));
        Assert.Contains("Region", handler.RefusalReason(new DropInfo { Item = region }));
        Assert.Equal(DragDropEffects.None, handler.DragOver(new DropInfo { Item = amount }));
        Assert.Contains("Total", handler.RefusalReason(new DropInfo { Item = amount }));

        // Not filled in yet, it stays on its page
        filters.LoadPage(new ReportPage { Id = "other" });
        Pump();
        Assert.Empty(list.Slicers);
    });

    [Fact]
    public void A_report_list_filters_all_the_pages_and_a_page_list_the_page() => Sta.Run(() =>
    {
        var filters = new FilterContext();
        var page = new FilterList(FilterLevel.Page) { Context = Context(), FilterContext = filters };
        var report = new FilterList(FilterLevel.Report) { Context = page.Context, FilterContext = filters };

        foreach (var filter in new[] { page.Add("sales", "Region")!.Filter, report.Add("sales", "Channel")!.Filter })
        {
            PumpUntil(() => filter.Values.Count > 0);
            filter.Values[0].IsChecked = false;
        }

        Assert.Equal("Region", filters.PageFilters.Single().Filter.Field);
        Assert.Equal("Channel", filters.Filters.Single().Filter.Field);
        page.Remove(page.Slicers.Single());
        Assert.Empty(filters.PageFilters);
    });

    [Fact]
    public void The_data_pane_lists_the_model_of_the_visual_and_gives_its_own_to_a_visual_without_fields() => Sta.Run(() =>
    {
        var context = Context();
        var state = new DesignerContext(context);
        var pane = new DataPane { State = state };
        var budgets = context.Models[1];
        Assert.Same(context.Models[0], pane.SelectedModel);

        state.Title = "Budget";
        pane.SelectedModel = budgets;
        Assert.Same(budgets, state.SelectedModel);
        Assert.Equal("Budget", state.Title);

        state.Drop(Field(state, "Region"), Shelf.Axis);
        pane.SelectedModel = context.Models[0];
        Assert.Same(budgets, state.SelectedModel);
        Assert.Single(state.Axis);

        state.Load(Sales);
        Assert.Same(context.Models[0], pane.SelectedModel);
    });

    [Fact]
    public void The_tab_asked_for_shows_and_selecting_a_field_shows_its_settings() => Sta.Run(() =>
    {
        var state = new DesignerContext(Context());
        state.Load(Sales);
        var pane = new VisualizationsPane { State = state, SelectedTab = VisualizationsTab.Format };
        Layout(pane);
        Assert.Equal(VisualizationsTab.Format, pane.SelectedTab);
        Assert.Equal(1, Descendants(pane).OfType<TabControl>().Single().SelectedIndex);

        state.SelectedItem = state.Axis[0];

        Assert.Equal(VisualizationsTab.Build, pane.SelectedTab);
    });

    [Fact]
    public void Every_slot_of_the_editor_and_of_its_panes_has_a_host() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Report(Sales));
        Layout(editor);
        var hosts = Descendants(editor).OfType<SlotHost>().Select(h => h.Slot).ToList();
        // The other tab
        Descendants(editor).OfType<VisualizationsPane>().Single().SelectedTab = VisualizationsTab.Format;
        Layout(editor);
        hosts.AddRange(Descendants(editor).OfType<SlotHost>().Select(h => h.Slot));

        foreach (var type in new[] { typeof(ReportEditorSlots), typeof(VisualizationsPaneSlots), typeof(FiltersPaneSlots), typeof(DataPaneSlots) })
            Assert.All(type.GetFields().Select(f => (string)f.GetValue(null)!), name => Assert.Contains(name, hosts));
    });

    [Fact]
    public void A_folded_pane_keeps_its_title_and_opens_again() => Sta.Run(() =>
    {
        var pane = new EditorPane { Header = "Comments", Content = new TextBlock { Text = "inside" } };
        Layout(pane);
        var (opened, strip) = ((FrameworkElement)pane.Template.FindName("Opened", pane), (ToggleButton)pane.Template.FindName("Folded", pane));
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (opened.Visibility, strip.Visibility));

        pane.IsOpen = false;
        Layout(pane);
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (opened.Visibility, strip.Visibility));
        Assert.True(strip.DesiredSize.Width < 60);
        Assert.Contains(Descendants(strip).OfType<TextBlock>(), t => t.Text == "Comments");

        strip.IsChecked = true;
        Assert.True(pane.IsOpen);
    });

    [Fact]
    public void Measures_that_change_leave_the_selected_visual_of_the_page_as_it_is() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Report(Sales with { Values = [new("Amount"), new("Double")] }));
        editor.Context!.Measures.Set(new CalculatedMeasure { Name = "Double", Caption = "Double", Model = "sales", Formula = "[Amount] * 2" });
        editor.Dashboard.Select(Item(editor, "sales"));
        var changes = 0;
        editor.Dashboard.Changed += (_, _) => changes++;

        // Another report opened without the measure
        editor.Context.Measures.Load([]);

        Assert.Equal((0, false), (changes, history.CanUndo));
        Assert.Equal(2, Saved(editor).Single().Values.Count);
    });

    [Fact]
    public void Selecting_a_visual_without_fields_lists_its_model_without_changing_it() => Sta.Run(() =>
    {
        var empty = new VisualDefinition { Id = "empty", Model = "sales", Title = "To do" };
        var (editor, history) = Editor(Report(Sales, empty));
        var pane = new DataPane { State = editor.State };
        // The fields of the budgets listed while the sales visual is selected
        editor.Dashboard.Select(Item(editor, "sales"));
        pane.SelectedModel = editor.Context!.Models[1];

        editor.Dashboard.Select(Item(editor, "empty"));
        Pump();

        Assert.Same(editor.Context.Models[0], pane.SelectedModel);
        Assert.Equal("sales", Saved(editor)[1].Model);
        Assert.False(history.CanUndo);
    });

    [Fact]
    public void The_filters_of_the_report_replace_those_of_a_context_given_after_it() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Report(Sales));
        var filters = new FilterContext();
        filters.SetFilter("sales", new FilterSpec("Region", FilterOperator.In, ["Nord"]));

        editor.FilterContext = filters;
        filters.LoadPage(new ReportPage { Id = "other" });

        Assert.Empty(filters.Filters);
        Assert.Empty(editor.Report!.Filters);
        Assert.False(history.CanUndo);
    });

    [Fact]
    public void Without_filters_given_the_editor_makes_its_own_once_loaded() => Sta.Run(() =>
    {
        var north = new FilterSpec("Region", FilterOperator.In, ["Nord"]);
        var editor = new ReportEditor { Context = Context(), Report = Report(Sales) with { Filters = [new("sales", north)] } };

        editor.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

        Assert.Equal([north], editor.FilterContext!.FiltersOn("sales"));
        editor.FilterContext.RemoveFilter("sales", "Region");
        Assert.Empty(editor.Report!.Filters);
    });

    [Fact]
    public void Read_only_the_page_filters_apply_without_changing_the_report() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Report(Sales));
        editor.Dashboard.IsReadOnly = true;
        Layout(editor);

        editor.FilterContext!.SetPageFilter("sales", new FilterSpec("Region", FilterOperator.In, ["Nord"]));

        Assert.Single(editor.FilterContext.PageFilters);
        Assert.Empty(editor.Report!.Pages[0].Filters);
        Assert.False(history.CanUndo);
        // The panes hide, set on the page as on the editor
        Assert.All(Descendants(editor).OfType<DesignerPane>(), pane => Assert.False(pane.IsVisible));
    });

    [Fact]
    public void Undo_in_a_pane_undoes_the_last_change_of_the_page() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Report(Sales));
        Layout(editor);
        editor.Dashboard.Select(Item(editor, "sales"));
        editor.State!.Title = "Revenue";
        var pane = Descendants(editor).OfType<VisualizationsPane>().Single();

        Assert.True(ApplicationCommands.Undo.CanExecute(null, pane));
        ApplicationCommands.Undo.Execute(null, pane);

        Assert.Equal("Sales", Saved(editor).Single().Title);
        Assert.Equal("Sales", editor.State.Title);
    });

    private static ReportDefinition Pages() => new()
    {
        Pages = [new() { Id = "one", Title = "Overview", Visuals = [Sales] }, new() { Id = "two" }, new() { Id = "three", Title = "Products" }],
    };

    [Fact]
    public void The_tabs_follow_the_pages_and_show_the_page_clicked() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Pages());
        var tabs = editor.Pages.Tabs;
        Assert.Equal(["Overview", "Page 2", "Products"], tabs.Select(t => t.Caption));
        Assert.Equal([true, false, false], tabs.Select(t => t.IsSelected));

        editor.Pages.ShowCommand.Execute(tabs[2]);
        Assert.Equal(("three", true), (editor.PageId, tabs[2].IsSelected));

        editor.Pages.AddCommand.Execute(null);
        Assert.Equal(["Overview", "Page 2", "Products", "Page 4"], tabs.Select(t => t.Caption));
        Assert.True(tabs[3].IsSelected);
    });

    [Fact]
    public void A_tab_renamed_in_place_gives_its_title_to_the_page_unless_cancelled_or_empty() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Pages());
        var tab = editor.Pages.Tabs[1];

        editor.Pages.RenameCommand.Execute(tab);
        Assert.Equal((true, "Page 2"), (tab.IsRenaming, tab.Draft));
        tab.Draft = "  Customers ";
        tab.CommitRenameCommand.Execute(null);
        Assert.Equal(("Customers", false), (editor.Report!.Pages[1].Title, tab.IsRenaming));
        Assert.Same(tab, editor.Pages.Tabs[1]);

        tab.IsRenaming = true;
        tab.Draft = "Other";
        tab.CancelRenameCommand.Execute(null);
        tab.IsRenaming = true;
        tab.Draft = " ";
        tab.EndRename(true);
        Assert.Equal("Customers", editor.Report.Pages[1].Title);

        history.Undo();
        Assert.Equal("Page 2", tab.Caption);
    });

    [Fact]
    public void A_tab_without_a_title_left_as_it_shows_keeps_no_title() => Sta.Run(() =>
    {
        var (editor, history) = Editor(Pages());
        var tab = editor.Pages.Tabs[1];

        tab.IsRenaming = true;
        tab.EndRename(true);

        Assert.Equal(("", false), (editor.Report!.Pages[1].Title, history.CanUndo));
    });

    [Fact]
    public void A_tab_dragged_moves_its_page_and_the_last_page_cannot_be_removed() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Pages());
        IDropHandler drop = editor.Pages;
        var tabs = editor.Pages.Tabs;

        // Dropped before the third tab, after the second
        drop.Drop(new DropInfo { Item = tabs[0], Index = 2 });
        Assert.Equal(["two", "one", "three"], editor.Report!.Pages.Select(p => p.Id));
        drop.Drop(new DropInfo { Item = tabs[2], Index = 0 });
        Assert.Equal(["three", "two", "one"], editor.Report.Pages.Select(p => p.Id));
        Assert.Equal(["Products", "Page 2", "Overview"], tabs.Select(t => t.Caption));

        editor.Pages.DuplicateCommand.Execute(tabs[0]);
        Assert.Equal("Products (2)", tabs[1].Caption);
        foreach (var tab in tabs.ToArray()) editor.Pages.RemoveCommand.Execute(tab);
        Assert.Single(editor.Report.Pages);
        Assert.False(editor.Pages.RemoveCommand.CanExecute(tabs[0]));
    });

    [Fact]
    public void Read_only_the_tabs_show_the_pages_without_changing_them() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Pages());
        editor.Dashboard.IsReadOnly = true;
        var tab = editor.Pages.Tabs[1];

        Assert.False(editor.Pages.AddCommand.CanExecute(null));
        Assert.False(editor.Pages.RenameCommand.CanExecute(tab));
        Assert.False(editor.Pages.RemoveCommand.CanExecute(tab));
        Assert.Equal(DragDropEffects.None, ((IDropHandler)editor.Pages).DragOver(new DropInfo { Item = tab, Index = 0 }));
        editor.Pages.ShowCommand.Execute(tab);
        Assert.Equal("two", editor.PageId);

        tab.IsRenaming = true;
        ((IDropHandler)editor.Pages).Drop(new DropInfo { Item = tab, Index = 0 });
        Assert.False(tab.IsRenaming);
        Assert.Equal(["one", "two", "three"], editor.Report!.Pages.Select(p => p.Id));
    });

    [Fact]
    public void A_tab_being_renamed_when_the_report_turns_read_only_keeps_its_title() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Pages());
        var tab = editor.Pages.Tabs[0];
        tab.IsRenaming = true;
        tab.Draft = "Summary";

        editor.Dashboard.IsReadOnly = true;
        tab.EndRename(true);

        Assert.Equal("Overview", editor.Report!.Pages[0].Title);
    });

    [Fact]
    public void Renaming_a_tab_puts_the_keyboard_in_its_title() => Sta.Run(() =>
    {
        var (editor, _) = Editor(Pages());
        var window = new Window { Content = editor, Width = 1200, Height = 700, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000 };
        window.Show();
        try
        {
            var tab = editor.Pages.Tabs[0];
            editor.Pages.RenameCommand.Execute(tab);
            Pump();

            var box = Descendants(editor).OfType<TextBox>().Single(t => t.DataContext == tab);
            // The window is not active: the focus is the logical one
            Assert.Same(box, FocusManager.GetFocusedElement(window));
            Assert.Equal("Overview", box.SelectedText);
            box.SelectedText = "Summary";
            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, editor.Dashboard) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Assert.Equal("Summary", editor.Report!.Pages[0].Title);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_visual_edited_on_its_own_has_no_page_nor_report_to_filter() => Sta.Run(() =>
    {
        var editor = new VisualEditor { Context = Context(), Visual = Sales };
        Layout(editor);
        var pane = Descendants(editor).OfType<FiltersPane>().Single();
        SlotHost Level(string slot) => Descendants(pane).OfType<SlotHost>().Single(h => h.Slot == slot);

        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (Level(FiltersPaneSlots.PageFilters).Visibility, Level(FiltersPaneSlots.ReportFilters).Visibility));
        Assert.Equal(Visibility.Visible, Level(FiltersPaneSlots.VisualFilters).Visibility);

        pane.FilterContext = new FilterContext();
        Assert.Equal(Visibility.Visible, Level(FiltersPaneSlots.PageFilters).Visibility);
    });

    [Fact]
    public void A_visual_editor_under_the_filters_of_the_application_shows_the_filters_of_its_visual_only() => Sta.Run(() =>
    {
        var editor = new VisualEditor { Context = Context(), Visual = Sales };
        var host = new Border { Child = editor };
        VisualView.SetFilterContext(host, new FilterContext());
        Layout(host);
        var pane = Descendants(editor).OfType<FiltersPane>().Single();

        Assert.Null(pane.FilterContext);
        Assert.Equal(Visibility.Collapsed, Descendants(pane).OfType<SlotHost>().Single(h => h.Slot == FiltersPaneSlots.PageFilters).Visibility);
    });

    [Fact]
    public void The_dialog_of_a_dashboard_edits_its_visual_in_a_visual_editor() => Sta.Run(() =>
    {
        var window = new VisualEditorWindow(Context(), Sales);
        var editor = (VisualEditor)window.FindName("Editor");

        Assert.Equal("Sales", editor.State!.Title);
        editor.State.Title = "Revenue";
        Assert.Equal("Revenue", window.Edited!.Title);
        window.Close();
    });

    private static void Layout(FrameworkElement element)
    {
        element.Hosted().Measure(new Size(1400, 800));
        element.Arrange(new Rect(0, 0, 1400, 800));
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
}
