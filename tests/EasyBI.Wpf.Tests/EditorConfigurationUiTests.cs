using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Dashboard.Behaviors;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Editor;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Tests;

/// <summary>The controls following the configuration of the application (<see cref="EasyBIContext.Editor"/>) and the locks of the visuals.</summary>
public class EditorConfigurationUiTests
{
    private sealed record Sale(string Region, string Channel, decimal Amount, decimal Cost);

    private static EasyBIContext Context(EditorConfiguration? editor = null) => new EasyBIContext { Editor = editor ?? new() }
        .AddModel(SemanticModel.For(new[] { new Sale("North", "Web", 1m, 1m), new Sale("South", "Shop", 2m, 1m) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Amount")
            .Column(s => s.Cost, "Cost"));

    private static VisualDefinition Sales(string id, bool isLocked = false) =>
        new() { Id = id, Model = "sales", Title = id, Axis = [new("Region")], Values = [new("Amount")], IsLocked = isLocked };

    private static ReportDefinition Report(params VisualDefinition[] visuals) => new() { Pages = [new() { Id = "one", Visuals = visuals }, new() { Id = "two" }] };

    private static ReportDefinition FreeReport(params VisualDefinition[] visuals) => new()
    {
        Pages =
        [
            new()
            {
                Id = "one", Visuals = visuals,
                Layout = new() { Free = new() { Items = [.. visuals.Select((v, i) => new FreeItem { VisualId = v.Id, X = i * 320, Y = 0, Width = 300, Height = 200 })] } },
            },
        ],
    };

    private static void Shown(Action<ReportEditor> test, ReportDefinition report, EasyBIContext? context = null) => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var editor = new ReportEditor { Context = context ?? Context(), Report = report };
        InWindow(editor, () => test(editor));
    });

    private static void InWindow(FrameworkElement content, Action test)
    {
        var window = new Window { Content = content, Width = 1300, Height = 650, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            Settle();
            test();
        }
        finally
        {
            window.Close();
        }
    }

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

    private static T[] Visible<T>(DependencyObject root) where T : UIElement => [.. Descendants(root).OfType<T>().Where(e => e.IsVisible)];

    private static T Behavior<T>(ReportEditor editor) where T : Behavior => Interaction.GetBehaviors(editor.Dashboard).OfType<T>().Single();

    private static ModelField Field(EasyBIContext context, string name) => new(context.Models[0], context.GetField(context.Models[0], name));

    // --- Panes ---

    [Fact]
    public void Panes_start_open_folded_or_absent_and_the_user_opens_a_folded_one() => Shown(editor =>
    {
        Assert.Empty(Visible<DataPane>(editor));
        Assert.Single(Visible<VisualizationsPane>(editor));
        Assert.False(Visible<FiltersPane>(editor).Single().IsOpen);

        editor.IsFiltersPaneOpen = true;
        Settle();

        Assert.True(Visible<FiltersPane>(editor).Single().IsOpen);
    }, Report(Sales("a")), Context(new() { Panes = new() { Filters = PaneState.Collapsed, Data = PaneState.Absent } }));

    [Fact]
    public void An_absent_filters_pane_is_absent_for_readers_too() => Shown(editor =>
    {
        editor.IsReading = true;
        Settle();
        Assert.Empty(Visible<DesignerPane>(editor));
    }, Report(Sales("a")), Context(new() { Panes = new() { Filters = PaneState.Absent } }));

    [Fact]
    public void Another_configuration_applies_while_the_editor_shows_and_leaves_the_other_panes() => Shown(editor =>
    {
        editor.IsDataPaneOpen = false;
        editor.Context!.Editor = new() { Panes = new() { Filters = PaneState.Collapsed } };
        Settle();
        Assert.False(editor.IsFiltersPaneOpen);
        Assert.False(editor.IsDataPaneOpen);

        editor.Context.Editor = new();
        Settle();
        Assert.True(editor.IsFiltersPaneOpen);
        Assert.False(editor.IsDataPaneOpen);
    }, Report(Sales("a")));

    [Fact]
    public void The_editor_of_one_visual_has_the_same_panes() => Sta.Run(() =>
    {
        var editor = new VisualEditor { Context = Context(new() { Panes = new() { Data = PaneState.Absent, Filters = PaneState.Collapsed } }), Visual = Sales("a") };
        InWindow(editor, () =>
        {
            Assert.Empty(Visible<DataPane>(editor));
            Assert.False(editor.IsFiltersPaneOpen);
        });
    });

    // --- Types ---

    [Fact]
    public void Only_the_types_offered_are_in_the_gallery_and_a_visual_of_another_type_still_shows_and_changes() => Shown(editor =>
    {
        Assert.Equal([VisualType.Line, VisualType.Table], editor.State!.TypeOptions.Select(o => o.Type));

        editor.Dashboard.Select(Item(editor, "a"));
        Assert.Equal(VisualType.Bar, editor.State.SelectedTypeOption.Type);
        editor.State.Title = "Sales";
        Assert.Equal(("Sales", VisualType.Bar), (Item(editor, "a").Visual!.Title, Item(editor, "a").Visual!.Type));

        editor.State.TypeOptions[0].ChooseCommand.Execute(null);
        Assert.Equal(VisualType.Line, Item(editor, "a").Visual!.Type);
    }, Report(Sales("a")), Context(new() { VisualTypes = new() { Only = [VisualType.Line, VisualType.Table] } }));

    [Fact]
    public void A_new_visual_takes_a_type_offered() => Shown(editor =>
    {
        var item = editor.NewVisual();
        editor.State!.AddFieldCommand.Execute(Field(editor.Context!, "Region"));
        Assert.Equal(VisualType.Line, item.Visual!.Type);
    }, Report(Sales("a")), Context(new() { VisualTypes = new() { Only = [VisualType.Line, VisualType.Table] } }));

    [Fact]
    public void The_gallery_follows_a_configuration_given_later() => Shown(editor =>
    {
        editor.Context!.Editor = new() { VisualTypes = new() { Except = [VisualType.Bar] } };
        Assert.DoesNotContain(editor.State!.TypeOptions, o => o.Type == VisualType.Bar);
        Assert.NotEqual(VisualType.Bar, editor.State.SelectedType);

        editor.Context.Editor = new();
        Assert.Contains(editor.State.TypeOptions, o => o.Type == VisualType.Bar);
    }, Report());

    [Fact]
    public void An_empty_place_only_offers_what_can_be_added() => Shown(editor =>
    {
        string[] Choices() => [.. Visible<Button>(editor.Dashboard.Items.Single()).Select(b => b.Name)];
        Assert.Equal(["AddVisual", "AddImage"], Choices());

        editor.Context!.Editor = new();
        Settle();
        Assert.Equal(["AddVisual", "AddText", "AddImage", "AddVariable"], Choices());
    }, Report(), Context(new() { VisualTypes = new() { Except = [VisualType.Text, VisualType.Variable] } }));

    [Fact]
    public void An_empty_visual_of_the_page_stays_when_its_type_is_no_longer_offered() => Shown(editor =>
    {
        editor.NewVisual();
        editor.State!.TypeOptions.Single(o => o.Type == VisualType.Scatter).ChooseCommand.Execute(null);
        var scatter = editor.Report!.Visuals.Single();

        editor.Context!.Editor = new() { VisualTypes = new() { Only = [VisualType.Bar] } };
        Assert.Equal((scatter.Id, VisualType.Scatter), (editor.State.Visual!.Id, editor.State.SelectedType));

        editor.State.Title = "Points";
        Assert.Equal((scatter.Id, VisualType.Scatter, "Points"), (editor.Report!.Visuals.Single().Id, editor.Report.Visuals.Single().Type, editor.Report.Visuals.Single().Title));
    }, Report());

    [Fact]
    public void The_editor_of_one_visual_keeps_the_one_given_and_starts_others_with_a_type_offered() => Sta.Run(() =>
    {
        var pie = new VisualDefinition { Id = "pie", Model = "sales", Type = VisualType.Pie };
        var editor = new VisualEditor { Context = Context(), Visual = pie };

        editor.Context.Editor = new() { VisualTypes = new() { Only = [VisualType.Table] } };
        Assert.Same(pie, editor.Visual);
        Assert.Equal(VisualType.Pie, editor.State!.SelectedType);

        editor.Visual = null;
        Assert.Equal(VisualType.Table, editor.State.SelectedType);
    });

    // --- Read-only ---

    [Fact]
    public void A_read_only_configuration_opens_the_report_to_read_without_a_way_out() => Shown(editor =>
    {
        Assert.True(editor.IsReading);
        Assert.True(editor.Dashboard.IsReadOnly);
        Assert.False(ReportEditor.ToggleReadingCommand.CanExecute(null, editor));
        editor.IsReading = false;
        Assert.True(editor.IsReading);

        editor.Context!.Editor = new();
        Settle();
        Assert.False(editor.IsReading);
        Assert.False(editor.Dashboard.IsReadOnly);
    }, Report(Sales("a")), Context(new() { IsReadOnly = true }));

    [Fact]
    public void No_configuration_gives_back_what_the_application_forbade() => Shown(editor =>
    {
        editor.Context!.Editor = new() { IsReadOnly = false };
        Settle();
        Assert.True(editor.IsReading);
        Assert.True(editor.Dashboard.IsReadOnly);
    }, Report(Sales("a")), Context().ForbidEditing());

    [Fact]
    public void A_dashboard_on_its_own_is_read_only_too() => Sta.Run(() =>
    {
        var context = Context(new() { IsReadOnly = true });
        var dashboard = new DashboardView { Context = context, Report = Report(Sales("a")) };
        Assert.True(dashboard.IsReadOnly);
        context.Editor = new();
        Assert.False(dashboard.IsReadOnly);
    });

    // --- Rules ---

    [Fact]
    public void A_described_rule_refuses_in_the_panes_with_its_message_and_comes_with_those_in_code() => Shown(editor =>
    {
        editor.Rules.Add(change => change.After.Title == "No" ? "Not this title" : null);
        editor.Dashboard.Select(Item(editor, "a"));
        var state = editor.State!;

        Assert.False(state.CanDrop(Field(editor.Context!, "Cost"), Shelf.Values));
        state.AddFieldCommand.Execute(Field(editor.Context!, "Cost"));
        Assert.Single(Item(editor, "a").Visual!.Values);
        state.Title = "No";
        Assert.Equal("Not this title", state.Refusal);
        Assert.Equal("a", Item(editor, "a").Visual!.Title);
    }, Report(Sales("a")), Context(new() { Rules = [new() { MaxFields = new() { Values = 1 }, Message = "One measure" }] }));

    [Fact]
    public void A_described_rule_refuses_a_field_dropped_on_the_page() => Shown(editor =>
    {
        var item = Item(editor, "a");
        var bounds = editor.Dashboard.Panel.GetItemBounds(item);
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

        Assert.False(Behavior<FieldDropBehavior>(editor).Simulate(Field(editor.Context!, "Cost"), center));
        Assert.Single(item.Visual!.Values);

        editor.Context!.Editor = new();
        Assert.True(Behavior<FieldDropBehavior>(editor).Simulate(Field(editor.Context, "Cost"), center));
        Assert.Equal(2, item.Visual!.Values.Count);
    }, Report(Sales("a")), Context(new() { Rules = [new() { MaxFields = new() { Values = 1 } }] }));

    [Fact]
    public void A_described_rule_refuses_a_visual_made_by_a_drop_on_the_page() => Shown(editor =>
    {
        var center = new Point(editor.Dashboard.Panel.ActualWidth / 2, editor.Dashboard.Panel.ActualHeight / 2);
        Assert.False(Behavior<FieldDropBehavior>(editor).Simulate(Field(editor.Context!, "Cost"), center));

        editor.Context!.Editor = new();
        Assert.True(Behavior<FieldDropBehavior>(editor).Simulate(Field(editor.Context, "Cost"), center));
    }, Report(), Context(new() { Rules = [new() { MaxFields = new() { Values = 0 } }] }));

    // --- Locked visuals ---

    [Fact]
    public void An_editor_opened_before_the_lock_neither_changes_nor_unlocks_the_visual() => Shown(editor =>
    {
        EditVisualRequestedEventArgs? request = null;
        editor.Dashboard.EditVisualRequested += (_, e) => (request, e.Handled) = (e, true);
        editor.Dashboard.EditVisual(Item(editor, "a"));
        editor.Dashboard.SetLocked([Item(editor, "a")], true);

        request!.Complete(Sales("a") with { Title = "Late" });
        Assert.Equal(("a", true), (Item(editor, "a").Visual!.Title, Item(editor, "a").IsLocked));

        editor.PageId = "two";
        Settle();
        request.Complete(Sales("a") with { Title = "Late" });
        Assert.Equal(("a", true), (editor.Report!.Visuals.Single().Title, editor.Report.Visuals.Single().IsLocked));
    }, Report(Sales("a")));

    [Fact]
    public void A_locked_visual_refuses_every_change_of_the_panes_and_says_why() => Shown(editor =>
    {
        editor.Dashboard.Select(Item(editor, "a"));
        var state = editor.State!;
        Assert.NotNull(state.Refusal);
        Assert.All(state.TypeOptions.Where(o => o.Type != VisualType.Bar), o => Assert.False(o.IsAvailable));
        Assert.False(state.CanDrop(Field(editor.Context!, "Channel"), Shelf.Filters));

        state.Title = "Changed";
        state.Values.Clear();

        Assert.Equal(ReportSerializer.Serialize(Report(Sales("a", isLocked: true))), ReportSerializer.Serialize(new() { Pages = [.. editor.Report!.Pages.Select(p => p with { Layout = null })] }));

        editor.Dashboard.SetLocked([Item(editor, "a")], false);
        Assert.Null(state.Refusal);
        state.Title = "Changed";
        Assert.Equal("Changed", Item(editor, "a").Visual!.Title);
    }, Report(Sales("a", isLocked: true)));

    [Fact]
    public void A_locked_visual_is_not_removed_cut_moved_or_taken_with_its_band_or_page() => Shown(editor =>
    {
        var (locked, dashboard) = (Item(editor, "a"), editor.Dashboard);
        dashboard.Select(locked);

        Assert.False(dashboard.Remove(locked));
        Assert.Equal(0, dashboard.RemoveSelected());
        Assert.Null(dashboard.CutSelected());
        Assert.False(dashboard.MoveSelected(ItemSide.Right));
        Assert.False(dashboard.ExtendSelected(width: true));
        Assert.False(dashboard.CanRemoveBand(0));
        dashboard.RemoveBand(0);
        dashboard.RemovePage("one");
        dashboard.SetVisual(locked, null);
        dashboard.SetVisual(locked, Sales("other"));

        Assert.Equal(["a", "b"], editor.Report!.Pages[0].Visuals.Select(v => v.Id));
        Assert.False(editor.Pages.RemoveCommand.CanExecute(editor.Pages.Tabs[0]));
        Assert.True(editor.Pages.RemoveCommand.CanExecute(editor.Pages.Tabs[1]));
        foreach (var command in new ICommand[] { ApplicationCommands.Delete, ApplicationCommands.Cut })
            Assert.False(((RoutedCommand)command).CanExecute(null, dashboard));
        Assert.True(ApplicationCommands.Copy.CanExecute(null, dashboard));
        Assert.False(DashboardCommands.RemoveItem.CanExecute(locked, dashboard));
        Assert.False(DashboardCommands.EditItem.CanExecute(locked, dashboard));
    }, Report(Sales("a", isLocked: true), Sales("b")));

    [Fact]
    public void The_others_selected_with_a_locked_visual_go_without_it() => Shown(editor =>
    {
        editor.Dashboard.SelectAll();
        Assert.Equal(1, editor.Dashboard.RemoveSelected());
        Assert.Equal(["a"], editor.Report!.Pages[0].Visuals.Select(v => v.Id));
    }, Report(Sales("a", isLocked: true), Sales("b")));

    [Fact]
    public void A_locked_visual_keeps_its_place_on_a_free_page() => Shown(editor =>
    {
        LayoutRect Bounds(string id) => editor.Report!.Pages[0].Layout!.Free!.Items.Single(i => i.VisualId == id).Bounds;
        var (dashboard, before) = (editor.Dashboard, Bounds("a"));
        dashboard.SelectAll();

        Assert.True(dashboard.MoveSelectedBy(10, 10));
        // Far from the lines of the other: it sticks to them from further away on a small screen, where the page is scaled down
        Behavior<FreeLayoutBehavior>(editor).Simulate(Item(editor, "b"), ItemEdges.None, [new Vector(0, 400)], commit: true);
        Behavior<FreeLayoutBehavior>(editor).Simulate(Item(editor, "a"), ItemEdges.None, [new Vector(0, 100)], commit: true);
        dashboard.AlignSelected(ItemAlignment.Left);

        Assert.Equal(before, Bounds("a"));
        Assert.Equal(410, Bounds("b").Y);
    }, FreeReport(Sales("a", isLocked: true), Sales("b")));

    [Fact]
    public void Locking_is_one_change_that_undo_takes_back() => Shown(editor =>
    {
        var changes = 0;
        editor.Dashboard.Changed += (_, _) => changes++;

        DashboardCommands.ToggleLock.Execute(Item(editor, "a"), editor.Dashboard);
        Assert.True(editor.Report!.Visuals.Single().IsLocked);
        Assert.Equal(1, changes);

        ApplicationCommands.Undo.Execute(null, editor);
        Assert.False(Item(editor, "a").IsLocked);
    }, Report(Sales("a")));

    [Fact]
    public void Locks_stay_as_they_are_when_the_application_says_so() => Shown(editor =>
    {
        Assert.False(DashboardCommands.ToggleLock.CanExecute(Item(editor, "a"), editor.Dashboard));
        Assert.False(DashboardCommands.ToggleLock.CanExecute(Item(editor, "b"), editor.Dashboard));
    }, Report(Sales("a", isLocked: true), Sales("b")), Context(new() { CanChangeLocks = false }));

    [Fact]
    public void A_copy_of_a_locked_visual_is_free() => Shown(editor =>
    {
        editor.Dashboard.Select(Item(editor, "a"));
        Assert.False(editor.Dashboard.DuplicateSelected().Single().IsLocked);
        Assert.True(Item(editor, "a").IsLocked);
    }, Report(Sales("a", isLocked: true)));

    // --- Commands ---

    private static EditorConfiguration WithCommands => new()
    {
        Commands =
        [
            new("rows", "Show the rows") { Place = CommandPlace.Element },
            new("export_all", new LocalizedText("Export_all", ("fr", "Exporter"))) { Description = "To a file" },
            new("lines", "Lines only") { AppliesTo = VisualCondition.OfType(VisualType.Line) },
            new("explain", "Explain this field") { Place = CommandPlace.Field },
            new("save", "Save") { Place = CommandPlace.Toolbar, EditingOnly = true },
            new("print", "Print") { Place = CommandPlace.Toolbar, Model = "sales" },
        ],
    };

    [Fact]
    public void The_menu_of_a_visual_has_its_commands_which_tell_the_application_what_they_are_about() => Shown(editor =>
    {
        var context = editor.Context!;
        var picked = new List<CommandPickedEventArgs>();
        context.CommandPicked += (_, e) => picked.Add(e);
        context.VisualMenuOpening += (_, e) => e.Menu.Items.Add(new MenuItem { Header = "Code" });
        var view = Visible<VisualView>(Item(editor, "a")).Single();
        MenuItem[] Menu(InteractionContext interaction) => [.. context.MenuFor(view, interaction)!.Items.OfType<MenuItem>()];
        var interaction = view.InteractionFor(null)!;

        var whole = Menu(interaction);
        Assert.Equal(["Export_all", "Code"], whole.Select(i => i.Header is TextBlock text ? text.Text : i.Header));
        var element = Menu(interaction with { Element = new([new("Region")], ["North"]) });
        Assert.Equal(3, element.Length);

        whole[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        element[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal([("export_all", CommandPlace.Visual), ("rows", CommandPlace.Element)], picked.Select(p => (p.Command.Id, p.Command.Place)));
        Assert.Equal("a", picked[0].Command.Interaction!.Visual.Id);
        Assert.Equal("North", picked[1].Command.Interaction!.ElementFilters.Single().Values.Single());
        Assert.Same(view, picked[0].Source);
    }, Report(Sales("a")), Context(WithCommands));

    [Fact]
    public void The_menu_of_a_field_has_its_commands() => Shown(editor =>
    {
        PickedCommand? picked = null;
        editor.Context!.CommandPicked += (_, e) => picked = e.Command;
        editor.Dashboard.Select(Item(editor, "a"));

        editor.State!.FieldMenu(editor.State.Values[0]).Single(i => i.Id == "explain").Execute();

        Assert.Equal(("explain", CommandPlace.Field, "Amount", "a"), (picked!.Id, picked.Place, picked.Field, picked.Interaction!.Visual.Id));
    }, Report(Sales("a")), Context(WithCommands));

    [Fact]
    public void The_bar_has_its_commands_for_the_visual_selected_and_readers_have_those_not_for_editing() => Shown(editor =>
    {
        PickedCommand? picked = null;
        editor.Context!.CommandPicked += (_, e) => picked = e.Command;
        Assert.Equal(["Save", "Print"], editor.Commands.Select(c => c.Caption));
        Assert.Contains(Visible<Button>(editor), b => b.DataContext is CommandButton { Caption: "Save" });

        editor.Commands[0].Command.Execute(null);
        Assert.Equal("save", picked!.Id);
        Assert.Null(picked.Interaction);
        Assert.False(editor.Commands[1].Command.CanExecute(null));

        editor.Dashboard.Select(Item(editor, "a"));
        editor.Commands[1].Command.Execute(null);
        Assert.Equal(("print", "a"), (picked.Id, picked.Interaction!.Visual.Id));

        editor.IsReading = true;
        Assert.Empty(editor.Commands); // "Print" is about a visual, and readers select none

        editor.Context.Editor = new() { Commands = [new("help", "Help") { Place = CommandPlace.Toolbar }] };
        editor.Commands.Single().Command.Execute(null);
        Assert.Equal("help", picked.Id);
    }, Report(Sales("a")), Context(WithCommands));

    [Fact]
    public void A_configuration_can_be_replaced_without_keeping_the_editors_alive() => Sta.Run(() =>
    {
        var context = Context();
        var editors = Create(context);
        Settle();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        context.Editor = new() { IsReadOnly = true };
        Assert.All(editors, e => Assert.False(e.IsAlive));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference[] Create(EasyBIContext context) =>
            [new(new DashboardView { Context = context }), new(new ReportEditor { Context = context }), new(new VisualEditor { Context = context })];
    });
}
