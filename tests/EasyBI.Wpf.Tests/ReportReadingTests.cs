using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Dashboard.Behaviors;
using EasyBI.Wpf.Editor;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Tests;

/// <summary>A report read rather than edited: what its readers see and can change, and what they cannot.</summary>
public class ReportReadingTests
{
    private sealed record Sale(string Region, string Channel, decimal Amount);

    private static EasyBIContext Context() => EasyBIContext.Create()
        .AddModel(SemanticModel.For(new[] { new Sale("North", "Web", 1m), new Sale("South", "Shop", 2m), new Sale("East", "Web", 3m) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Amount"));

    private static VisualDefinition Sales(string id) => new() { Id = id, Model = "sales", Title = id, Axis = [new("Region")], Values = [new("Amount")] };

    private static FilterSpec Keeps(string field, params string?[] values) => new(field, FilterOperator.In, values);

    private static readonly ReportDefinition Report = new()
    {
        Filters = [new("sales", Keeps("Region", "North"))],
        Variables = [new() { Name = "N", Formula = "5" }],
        Pages =
        [
            new() { Id = "one", Visuals = [Sales("a"), Sales("b")], Filters = [new("sales", Keeps("Channel", "Web"))] },
            new() { Id = "two", Visuals = [Sales("c")] },
        ],
    };

    private static string Json(ReportDefinition report) => ReportSerializer.Serialize(report);

    private static void Shown(Action<ReportEditor> test, ReportDefinition? report = null, EasyBIContext? context = null) => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var editor = new ReportEditor { Context = context ?? Context(), Report = report ?? Report };
        var window = new Window { Content = editor, Width = 1100, Height = 650, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            Settle();
            test(editor);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static DashboardItem Item(ReportEditor editor, string id) => editor.Dashboard.Items.Single(i => i.Visual?.Id == id);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T[] All<T>(DependencyObject root) => [.. Descendants(root).OfType<T>()];

    private static string Values(IEnumerable<ReportFilter> filters) => string.Join("; ", filters.Select(f => $"{f.Filter.Field}={string.Join(",", f.Filter.Values)}"));

    [Fact]
    public void A_reader_has_the_filters_only_and_nothing_hidden_to_bring_back() => Shown(editor =>
    {
        Assert.Equal(3, All<DesignerPane>(editor).Length);

        ReportEditor.ToggleReadingCommand.Execute(null, editor);
        Settle();
        Assert.True(editor.IsReading);
        Assert.IsType<FiltersPane>(Assert.Single(All<DesignerPane>(editor)));
        Assert.DoesNotContain(All<Button>(editor), b => b.Command == ReportEditor.NewVisualCommand || b.Command == ApplicationCommands.Undo);

        ReportEditor.ToggleReadingCommand.Execute(null, editor);
        Settle();
        Assert.False(editor.Dashboard.IsReadOnly);
        Assert.Equal(3, All<DesignerPane>(editor).Length);
    });

    [Fact]
    public void What_a_reader_does_is_not_in_the_report_and_goes_away_when_it_is_edited_again() => Shown(editor =>
    {
        var before = Json(editor.Dashboard.Report!);
        editor.IsReading = true;
        var filters = editor.FilterContext!;
        filters.SetFilter("sales", Keeps("Region", "South"));
        filters.SetPageFilter("sales", Keeps("Channel", "Shop"));
        editor.Context!.Variables.SetValue("N", "9");
        editor.PageId = "two";
        Settle();
        editor.PageId = "one";
        Settle();

        Assert.Equal("Region=South", Values(filters.Filters));
        Assert.Equal("Channel=Shop", Values(filters.PageFilters));
        Assert.Equal(before, Json(editor.Dashboard.Report!));

        editor.IsReading = false;
        Settle();
        Assert.Equal("Region=North", Values(filters.Filters));
        Assert.Equal("Channel=Web", Values(filters.PageFilters));
        Assert.Null(editor.Context.Variables.Find("N")!.Value);
        Assert.Equal(before, Json(editor.Dashboard.Report!));
        Assert.Equal(before, Json(editor.Dashboard.Capture()));

        // And changes are changes again
        filters.SetFilter("sales", Keeps("Region", "East"));
        Assert.Equal("Region=East", Values(editor.Report!.Filters));
        ApplicationCommands.Undo.Execute(null, editor.Dashboard);
        Assert.Equal(before, Json(editor.Dashboard.Report!));
    });

    [Fact]
    public void Reset_puts_back_the_filters_the_variables_and_the_selections_and_stays_in_reading() => Shown(editor =>
    {
        editor.IsReading = true;
        Assert.False(ReportEditor.ResetFiltersCommand.CanExecute(null, editor));
        editor.Context!.Variables.SetValue("N", "9");
        Assert.True(ReportEditor.ResetFiltersCommand.CanExecute(null, editor));
        editor.FilterContext!.SetFilter("sales", Keeps("Region", "South"));

        ReportEditor.ResetFiltersCommand.Execute(null, editor);

        Assert.True(editor.IsReading);
        Assert.Equal("Region=North", Values(editor.FilterContext.Filters));
        Assert.Null(editor.Context.Variables.Find("N")!.Value);
        Assert.False(ReportEditor.ResetFiltersCommand.CanExecute(null, editor));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Changes_are_refused_even_when_a_tool_brings_the_controls_back(bool isForbidden) => Shown(editor =>
    {
        editor.IsReading = true;
        var before = Json(editor.Dashboard.Report!);
        var changes = 0;
        editor.Dashboard.Changed += (_, _) => changes++;

        // As Snoop does: every property says that the report can be edited
        editor.Dashboard.IsReadOnly = false;
        Assert.True(editor.Dashboard.IsReadOnly);
        DashboardView.SetIsReadOnly(Item(editor, "a"), false);
        if (isForbidden)
        {
            editor.IsReading = false;
            editor.SetCurrentValue(ReportEditor.IsReadingProperty, false);
            ReportEditor.ToggleReadingCommand.Execute(null, editor);
            Assert.True(editor.IsReading);
        }

        // Then whatever the controls would do, without them
        var view = editor.Dashboard;
        view.Remove(Item(editor, "a"));
        view.SetVisual(Item(editor, "b"), Sales("b") with { Title = "Other" });
        view.InsertBand(0);
        view.SetLayoutKind(PageLayoutKind.Free);
        using (var edit = view.BeginEdit())
        {
            view.Remove(Item(editor, "b"));
            edit.Commit();
        }
        view.AddPage();
        view.RemovePage("two");
        view.RenamePage("one", "Other");
        view.Restore(new ReportDefinition());
        editor.State!.Title = "Other";
        editor.NewVisual();
        var added = new FiltersPane { State = editor.State, FilterContext = editor.FilterContext };
        Assert.Null(added.ReportFilters.Add("sales", "Channel"));
        added.ReportFilters.Remove(added.ReportFilters.Slicers[0]);
        Settle();

        Assert.Equal(before, Json(editor.Dashboard.Report!));
        Assert.Equal(before, Json(view.Capture()));
        Assert.Equal(["a", "b"], view.Items.Select(i => i.Visual?.Title).OrderBy(t => t));
        Assert.Equal(PageLayoutKind.Grid, view.LayoutKind);
        Assert.Equal("Region=North", Values(editor.FilterContext!.Filters));
        Assert.Equal(0, changes);
    }, context: isForbidden ? Context().ForbidEditing() : null);

    [Fact]
    public void An_application_that_forbids_editing_only_lets_reports_be_read() => Shown(editor =>
    {
        Assert.True(editor.IsReading);
        Assert.False(ReportEditor.ToggleReadingCommand.CanExecute(null, editor));
        Assert.DoesNotContain(All<Button>(editor), b => b.Command == ReportEditor.ToggleReadingCommand && b.IsVisible);
        Assert.False(TypeDescriptorSets(nameof(EasyBIContext.CanEditReports)));

        // Another report opens as usual
        editor.Report = Report with { Filters = [new("sales", Keeps("Region", "East"))], Pages = [new() { Id = "x", Visuals = [Sales("d")] }] };
        Settle();
        Assert.Equal("d", Assert.Single(editor.Dashboard.Items).Visual!.Id);
        Assert.Equal("Region=East", Values(editor.FilterContext!.Filters));
        static bool TypeDescriptorSets(string name) => !System.ComponentModel.TypeDescriptor.GetProperties(typeof(EasyBIContext))[name]!.IsReadOnly;
    }, context: Context().ForbidEditing());

    [Fact]
    public void Made_read_only_by_the_application_the_editor_reads_until_it_is_not() => Shown(editor =>
    {
        DashboardView.SetIsReadOnly(editor, true);
        Assert.True(editor.IsReading);
        Assert.False(ReportEditor.ToggleReadingCommand.CanExecute(null, editor));
        DashboardView.SetIsReadOnly(editor, false);
        Assert.False(editor.IsReading);

        editor.Dashboard.IsReadOnly = true;
        Assert.True(editor.IsReading);
        editor.Dashboard.IsReadOnly = false;
        Assert.False(editor.IsReading);
        editor.Dashboard.AddPage();
        Assert.Equal(3, editor.Report!.Pages.Count);
    });

    [Fact]
    public void A_read_only_dashboard_stays_so_in_an_application_that_forbids_editing() => Sta.Run(() =>
    {
        var view = new DashboardView { Context = Context().ForbidEditing(), Report = Report };
        var before = Json(view.Report!);
        view.IsReadOnly = false;
        Assert.True(view.IsReadOnly);
        view.Remove(view.Items.First());
        Assert.Equal(["a", "b"], view.Items.Select(i => i.Visual?.Id).OrderBy(id => id));
        Assert.Equal(before, Json(view.Report!));
    });

    [Fact]
    public void Whoever_edits_locks_and_hides_filters_and_readers_get_them_so() => Shown(editor =>
    {
        var pane = All<FiltersPane>(editor).Single();
        pane.ReportFilters.Slicers.Single().IsLocked = true;
        pane.PageFilters.Slicers.Single().IsHidden = true;
        Settle();
        Assert.True(editor.Report!.Filters[0].IsLocked);
        Assert.True(editor.Report.Pages[0].Filters[0].IsHidden);
        ApplicationCommands.Undo.Execute(null, editor.Dashboard);
        Settle();
        Assert.False(pane.PageFilters.Slicers.Single().IsHidden);
        ApplicationCommands.Redo.Execute(null, editor.Dashboard);

        editor.IsReading = true;
        Settle();
        pane = All<FiltersPane>(editor).Single();
        Assert.Empty(pane.PageFilters.Slicers);
        var region = pane.ReportFilters.Slicers.Single();
        Assert.False(region.IsEditable);

        // Changed all the same, it comes back
        PumpUntil(() => region.Filter.Values.Count == 3);
        region.Filter.Values.Single(v => Equals(v.Value, "South")).IsChecked = true;
        region.IsLocked = false;
        Settle();
        Assert.Equal("Region=North", Values(editor.FilterContext!.Filters));
        Assert.Equal("Region=North", Values(pane.ReportFilters.Slicers.Select(s => s.ToReportFilter()!)));
        Assert.True(pane.ReportFilters.Slicers.Single().IsLocked);
    });

    [Fact]
    public void A_filter_that_a_reader_clears_stays_to_be_filled_in_again() => Shown(editor =>
    {
        editor.IsReading = true;
        Settle();
        var pane = All<FiltersPane>(editor).Single();
        pane.PageFilters.Slicers.Single().Filter.Clear();
        Assert.True(Assert.Single(editor.FilterContext!.PageFilters).IsEmpty);
        editor.PageId = "two";
        Settle();
        Assert.Empty(pane.PageFilters.Slicers);
        editor.PageId = "one";
        Settle();
        var channel = pane.PageFilters.Slicers.Single();
        Assert.Null(channel.ToReportFilter());
        PumpUntil(() => channel.Filter.Values.Count == 2);
        channel.Filter.Values.Single(v => Equals(v.Value, "Web")).IsChecked = false;
        Assert.Single(editor.FilterContext.PageFilters);
        Settle();
        Assert.Same(channel, pane.PageFilters.Slicers.Single());
    });

    [Fact]
    public void A_filter_bar_obeys_the_locks_too() => Sta.Run(() =>
    {
        var filters = new FilterContext();
        filters.Load([new("sales", Keeps("Region", "North")) { IsLocked = true }, new("sales", Keeps("Channel", "Web")) { IsHidden = true }]);
        var bar = new FilterBar { Context = Context(), FilterContext = filters };
        var region = Assert.Single(bar.Slicers);
        Assert.False(region.IsEditable);
        Assert.False(FilterBar.RemoveFilterCommand.CanExecute(region, bar));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_visual_is_enlarged_over_the_page_until_Escape(bool isReading) => Shown(editor =>
    {
        editor.IsReading = isReading;
        Settle();
        var view = editor.Dashboard;
        var before = Json(editor.Dashboard.Report!);
        DashboardCommands.Enlarge.Execute(Item(editor, "b"), view);
        Settle();

        Assert.Equal("b", view.EnlargedItem!.Visual!.Id);
        var large = (VisualView)view.EnlargedVisual!;
        Assert.True(large.IsVisible && large.ActualHeight > Item(editor, "b").ActualHeight);
        Assert.False(view.Panel.IsVisible);
        // It is filtered like the others
        Assert.Same(editor.FilterContext, VisualView.GetFilterContext(large));
        if (!isReading)
        {
            editor.State!.Title = "Changed";
            Assert.Equal("Changed", large.Definition!.Title);
            ApplicationCommands.Undo.Execute(null, view);
        }

        view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Settle();
        Assert.Null(view.EnlargedItem);
        Assert.True(view.Panel.IsVisible);
        Assert.Equal(before, Json(editor.Dashboard.Report!));
    });

    [Fact]
    public void Another_page_or_the_removal_of_the_visual_shows_the_page_again() => Shown(editor =>
    {
        var view = editor.Dashboard;
        Assert.True(view.Enlarge(Item(editor, "a")));
        editor.PageId = "two";
        Assert.Null(view.EnlargedItem);
        Assert.True(view.Enlarge(Item(editor, "c")));
        view.Remove(Item(editor, "c"));
        Assert.Null(view.EnlargedItem);
        Assert.False(view.Enlarge(view.Items.First()));
    });

    private static void PumpUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < until)
        {
            Settle();
            Thread.Sleep(5);
        }
        Assert.True(done());
    }

    [Fact]
    public void What_the_application_puts_in_the_editor_follows_from_one_mode_to_the_other() => Shown(editor =>
    {
        var (filters, tool) = (new Border(), new Border());
        Slots.Add(editor, ReportEditorSlots.FiltersPane, filters);
        Slots.Add(editor, ReportEditorSlots.Toolbar, tool);
        Settle();
        for (var i = 0; i < 2; i++)
        {
            Assert.True(filters.IsVisible && tool.IsVisible);
            editor.IsReading = true;
            Settle();
            Assert.True(filters.IsVisible && !tool.IsVisible);
            editor.IsReading = false;
            Settle();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_visual_edited_elsewhere_does_not_enter_a_report_that_is_read_meanwhile(bool isForbidden) => Shown(editor =>
    {
        EditVisualRequestedEventArgs? request = null;
        editor.Dashboard.EditVisualRequested += (_, e) => request = e;
        editor.Dashboard.EditVisual(Item(editor, "a"));
        editor.PageId = "two";
        if (isForbidden) editor.Context = Context().ForbidEditing();
        else editor.IsReading = true;
        var before = Json(editor.Dashboard.Report!);
        request!.Complete(Sales("a") with { Title = "Other" });
        Assert.Equal(before, Json(editor.Dashboard.Report!));

        request = null;
        editor.Dashboard.EditVisual(Item(editor, "c"));
        Assert.Null(request);
    });

    [Fact]
    public void Editing_stays_forbidden_whatever_context_comes_next() => Shown(editor =>
    {
        var before = Json(editor.Dashboard.Report!);
        foreach (var context in new[] { null, Context() })
        {
            editor.Context = context;
            Settle();
            Assert.True(editor.IsReading && editor.Dashboard.IsReadOnly);
            Assert.Single(All<DesignerPane>(editor));
            editor.Dashboard.Remove(editor.Dashboard.Items.First());
            Assert.Equal(before, Json(editor.Dashboard.Report!));
        }
    }, context: Context().ForbidEditing());

    [Fact]
    public void Read_only_and_reading_come_and_go_in_any_order() => Shown(editor =>
    {
        void Is(bool isReading)
        {
            Settle();
            Assert.Equal((isReading, isReading, isReading), (editor.IsReading, editor.Dashboard.IsReadOnly, editor.Dashboard.IsFrozen));
            Assert.Equal(isReading ? 1 : 3, All<DesignerPane>(editor).Length);
        }
        // The user reads, then the application takes the right to edit away
        editor.IsReading = true;
        DashboardView.SetIsReadOnly(editor, true);
        ReportEditor.ToggleReadingCommand.Execute(null, editor);
        Is(true);
        editor.IsReading = false;
        Is(true);
        DashboardView.SetIsReadOnly(editor, false);
        Is(false);

        // The other way round
        DashboardView.SetIsReadOnly(editor, true);
        Is(true);
        editor.IsReading = true;
        DashboardView.SetIsReadOnly(editor, false);
        Is(true);
        Assert.True(ReportEditor.ToggleReadingCommand.CanExecute(null, editor));
        editor.IsReading = false;
        Is(false);
    });

    [Fact]
    public void What_was_changed_before_reading_is_kept() => Shown(editor =>
    {
        editor.Context!.Variables.SetValue("N", "9");
        editor.Context.Measures.Set(new CalculatedMeasure { Name = "M", Model = "sales", Formula = "1" });
        var tab = editor.Pages.Tabs[0];
        tab.IsRenaming = true;
        tab.Draft = "Summary";

        editor.IsReading = true;
        Assert.False(ReportEditor.ResetFiltersCommand.CanExecute(null, editor));
        editor.Context.Variables.SetValue("N", "12");
        editor.IsReading = false;

        var report = editor.Dashboard.Capture();
        Assert.Equal(("9", "M", "Summary"), (report.Variables[0].Value, report.Measures.Single().Name, report.Pages[0].Title));
        Assert.Equal("9", editor.Context.Variables.Find("N")!.Value);
    });

    [Fact]
    public void An_edit_open_when_reading_starts_is_put_back() => Shown(editor =>
    {
        var before = Json(editor.Dashboard.Report!);
        var edit = editor.Dashboard.BeginEdit();
        editor.Dashboard.InsertBand(0);
        editor.IsReading = true;
        edit.Commit();
        edit.Dispose();
        Settle();
        Assert.Equal(2, editor.Dashboard.Items.Count());
        editor.IsReading = false;
        Assert.Equal(before, Json(editor.Dashboard.Capture()));
    });

    [Fact]
    public void A_slider_moved_just_before_editing_again_changes_nothing() => Shown(editor =>
    {
        editor.IsReading = true;
        Settle();
        All<Slider>(editor.Dashboard).Single().Value = 12;
        editor.IsReading = false;
        All<VariableView>(editor.Dashboard).Single().CommitPending();
        Assert.Null(editor.Context!.Variables.Find("N")!.Value);
    }, Report with
    {
        Variables = [new() { Name = "N", Formula = "5 BETWEEN 1 AND 20" }],
        Pages = [new() { Id = "one", Visuals = [new() { Id = "v", Type = VisualType.Variable, Variable = "N" }] }],
    });

    [Fact]
    public void Under_an_enlarged_visual_no_command_changes_the_page() => Shown(editor =>
    {
        var view = editor.Dashboard;
        view.Enlarge(Item(editor, "a"));
        ApplicationCommands.SelectAll.Execute(null, view);
        ApplicationCommands.Delete.Execute(null, view);
        Assert.Equal(2, view.Items.Count());

        // A new visual shows
        editor.NewVisual();
        Assert.Null(view.EnlargedItem);
    });

    [Fact]
    public void After_an_enlarged_visual_the_page_loads_again() => Shown(editor =>
    {
        editor.IsReading = true;
        Settle();
        editor.Dashboard.Enlarge(Item(editor, "a"));
        Settle();
        Window.GetWindow(editor)!.Width = 900;
        Settle();
        editor.Dashboard.Shrink();
        Settle();
        Assert.All(editor.Dashboard.Items, item => Assert.True(item.IsInViewport));
    });

    [Fact]
    public void A_filter_bar_does_not_replace_a_hidden_filter_nor_change_an_imposed_one_that_is_locked() => Sta.Run(() =>
    {
        var filters = new FilterContext();
        filters.Load([new("sales", Keeps("Region", "North")) { IsLocked = true }, new("sales", Keeps("Channel", "Web")) { IsHidden = true }]);
        filters.Impose([new("sales", Keeps("Region", "South"))]);
        var list = new FilterList(FilterLevel.Report) { IsForReaders = true, Context = Context(), FilterContext = filters };

        Assert.Null(list.Add("sales", "Channel"));
        var region = Assert.Single(list.Slicers);
        Assert.False(region.IsEditable);
        list.Remove(region);
        Assert.Equal("Region=South; Channel=Web", Values(filters.Filters));
    });

    [Fact]
    public void A_dashboard_does_not_save_the_filters_of_a_reader() => Sta.Run(() =>
    {
        var filters = new FilterContext();
        var view = new DashboardView { Context = Context(), Report = Report };
        VisualView.SetFilterContext(view, filters);
        filters.StartReading();
        filters.SetPageFilter("sales", Keeps("Channel", "Shop"));
        Assert.Equal("Channel=Web", Values(view.Report!.Pages[0].Filters));
    });

    [Fact]
    public void An_editor_leaves_the_memory() => Sta.Run(() =>
    {
        static WeakReference Make() => new(new ReportEditor());
        var editor = Make();
        for (var i = 0; i < 5 && editor.IsAlive; i++)
        {
            Settle();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(editor.IsAlive);
    });

    [Fact]
    public void A_filter_not_filled_in_yet_stays_on_its_page_and_is_there_for_readers() => Shown(editor =>
    {
        FilterList Page() => All<FiltersPane>(editor).Single().PageFilters;
        editor.PageId = "two";
        Settle();
        Page().Add("sales", "Region");
        Settle();
        editor.PageId = "one";
        Settle();
        editor.PageId = "two";
        editor.IsReading = true;
        Settle();

        var filter = Assert.Single(Page().Slicers).Filter;
        Assert.Equal("Region", filter.Field.Name);
        Assert.False(filter.CanClear);
        Assert.Empty(editor.FilterContext!.FiltersOn("sales").Where(f => f.Values.Count == 0));

        editor.IsReading = false;
        Settle();
        Page().Remove(Page().Slicers.Single());
        Assert.Empty(editor.Dashboard.Report!.Pages[1].Filters);
    });
}
