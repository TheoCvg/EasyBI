using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Tests;

/// <summary>The columns users make in a report: their editor, and where the report offers and follows them.</summary>
public class ColumnUiTests
{
    private sealed record Sale(string? Country, int Customer, decimal Amount, DateTime Date);

    private sealed record Customer(int Id, int Age);

    private static readonly Sale[] Sales =
    [
        new("France", 1, 10m, new(2024, 1, 1)), new("Belgium", 2, 120m, new(2024, 2, 1)), new("Germany", 3, 480m, new(2024, 3, 1)), new(null, 1, 55m, new(2024, 4, 1)),
    ];

    private static readonly ReportColumn Language = new()
    {
        Name = "language", Caption = "Language", Model = "sales", Field = "Country",
        Groups = new() { Groups = [new("French", ["France", "Belgium"])], Others = "Others" },
    };

    private static EasyBIContext Context(params ReportColumn[] columns)
    {
        var context = EasyBIContext.Create().AddModel(SemanticModel.For(Sales, "sales", "Sales"));
        context.Columns.Load(columns);
        return context;
    }

    private static FieldDescriptor Field(EasyBIContext context, string name) => context.GetField(context.Models[0], name);

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static void Wait(Func<bool> until)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!until() && DateTime.UtcNow < deadline)
        {
            Pump();
            Thread.Sleep(5);
        }
        Assert.True(until());
    }

    // Shows an element away from the screen
    private static void Shown(UIElement element, Action test)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new Window { Content = element, Width = 400, Height = 600, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            test();
        }
        finally
        {
            window.Close();
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i)).SelectMany(c => Descendants(c).Prepend(c));

    // --- The editor ---

    [Fact]
    public async Task The_user_gathers_the_values_of_a_column_in_groups()
    {
        var context = Context();
        var editor = new ColumnEditor(context, context.Models[0], Field(context, "Country"));
        await editor.LoadTask;
        GroupedValue Value(string key) => editor.VisibleValues.Single(v => v.Key == key);
        Assert.Equal((true, false, true, false, null), (editor.IsNew, editor.CanBin, editor.IsGroups, editor.CanSave, editor.Save()));
        Assert.Equal([null, "Belgium", "France", "Germany"], editor.VisibleValues.Select(v => v.Key));

        editor.Groups[0].Name = "French";
        Value("France").IsChecked = true;
        Value("Germany").IsChecked = true;
        editor.AddGroupCommand.Execute(null);
        Assert.Equal(("Group 2", false, "French"), (editor.SelectedGroup!.Name, Value("Germany").IsChecked, Value("Germany").Other));
        // Checked in another group, it leaves the first
        Value("Germany").IsChecked = true;
        Assert.Equal(["France"], editor.Groups[0].Keys);
        editor.Search = "bel";
        Assert.Equal("Belgium", Assert.Single(editor.VisibleValues).Key);
        editor.HasOthers = true;
        Assert.Empty(context.Columns.Columns);

        var saved = editor.Save()!;
        Assert.Equal(("Country (groups)", "sales", "Country", null), (saved.Caption, saved.Model, saved.Field, saved.Bins));
        Assert.Equal("French: France; Group 2: Germany; Others", string.Join("; ", saved.Groups!.Groups.Select(g => $"{g.Name}: {string.Join(", ", g.Values)}")) + $"; {saved.Groups.Others}");
        Assert.Same(saved, Assert.Single(context.Columns.Columns));

        // Changed, it is the same column; an empty group is no group
        var again = new ColumnEditor(context, context.Models[0], saved);
        await again.LoadTask;
        Assert.Equal((false, "", "French"), (again.IsNew, again.Caption, again.SelectedGroup!.Name));
        Assert.True(again.VisibleValues.Single(v => v.Key == "France").IsChecked);
        again.Caption = " Language ";
        again.RemoveGroupCommand.Execute(again.Groups[1]);
        again.AddGroupCommand.Execute(null);
        again.HasOthers = false;
        again.Save();
        var changed = Assert.Single(context.Columns.Columns);
        Assert.Equal((saved.Name, "Language", 1, null), (changed.Name, changed.Caption, changed.Groups!.Groups.Count, changed.Groups.Others));
    }

    [Fact]
    public async Task The_user_cuts_numbers_in_bins()
    {
        var context = Context();
        var editor = new ColumnEditor(context, context.Models[0], Field(context, "Amount"));
        await editor.SuggestionTask;

        // From 10 to 480
        Assert.Equal((true, true, "50", true), (editor.CanBin, editor.IsBins, editor.Width, editor.CanSave));
        editor.Width = "-1";
        Assert.Equal((false, "The width is a number greater than 0."), (editor.CanSave, editor.Problem));
        editor.Width = "2.5";
        Assert.Null(editor.Problem);
        // The name of another field
        editor.Caption = "country";
        Assert.Equal((false, "“country” is already the name of a field of the model."), (editor.CanSave, editor.Problem));
        editor.Caption = "";
        Assert.Equal((2.5m, "Amount (bins)", null), (editor.Save()!.Bins!.Width, context.Columns.Columns[0].Caption, context.Columns.Columns[0].Groups));

        // Numbers make groups too
        editor.IsGroups = true;
        await editor.LoadTask;
        Assert.Equal(("Amount (groups)", false, 4), (editor.DefaultCaption, editor.CanSave, editor.VisibleValues.Count));
    }

    [Theory]
    [InlineData(470, 50)]
    [InlineData(100, 10)]
    [InlineData(62, 5)]
    [InlineData(0.9, 0.1)]
    [InlineData(21_000, 2_000)]
    public void The_width_suggested_is_round(double range, double width) => Assert.Equal((decimal)width, ColumnEditor.RoundWidth(range));

    [Fact]
    public void Nothing_is_suggested_without_numbers_to_cut() => Assert.Null(ColumnEditor.RoundWidth(0));

    [Fact]
    public void A_column_is_not_made_from_itself_nor_from_one_made_from_it()
    {
        var groups = new ValueGroups { Groups = [new("A", ["French"])] };
        var context = Context(Language, new() { Name = "second", Caption = "Second", Model = "sales", Field = "language", Groups = groups });

        Assert.Equal(["Country", "Customer", "Amount"], new ColumnEditor(context, context.Models[0], Language).Sources.Select(s => s.Value.Name));
        Assert.Contains(new ColumnEditor(context, context.Models[0], context.Columns.Columns[1]).Sources, s => s.Value.Name == "language");
    }

    [Fact]
    public void The_window_of_a_column_shows_its_groups_or_its_bins() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var context = Context(Language);
        var editor = new ColumnEditor(context, context.Models[0], Language);
        var window = new ColumnWindow(editor) { Left = -10000, Top = -10000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        try
        {
            Wait(() => editor.VisibleValues.Count == 4);
            Pump();
            Assert.Equal("Edit the column", window.Title);
            var boxes = Descendants(window).OfType<CheckBox>().Where(c => c.DataContext is GroupedValue).ToArray();
            Assert.Equal([false, true, true, false], boxes.Select(b => b.IsChecked));
            boxes[3].IsChecked = true;
            Assert.Equal(["France", "Belgium", "Germany"], editor.Groups[0].Keys);
            Assert.DoesNotContain(Descendants(window).OfType<RadioButton>(), r => r.IsVisible);

            editor.Source = editor.Sources.Single(s => s.Value.Name == "Amount");
            Pump();
            Assert.Equal(2, Descendants(window).OfType<RadioButton>().Count(r => r.IsVisible));
            editor.IsBins = true;
            Pump();
            Assert.DoesNotContain(Descendants(window).OfType<ListBox>(), l => l.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    // --- Where the report offers them ---

    [Fact]
    public void The_field_list_shows_the_columns_of_the_report_after_the_one_they_are_made_from() => Sta.Run(() =>
    {
        var context = Context();
        var list = new FieldList { Context = context };
        context.Columns.Load([Language, Language with { Name = "broken", Caption = "Broken", Field = "Gone" }]);

        Assert.Equal(["Country", "Language", "Customer", "Amount", "Date", "Broken"], list.Columns.Select(f => f.Caption));
        var (language, broken) = (list.Columns[1], list.Columns[5]);
        Assert.Equal((true, false, true, null), (language.IsReportColumn, language.IsBroken, language.CanGroup, language.Hint));
        Assert.True(FieldList.EditColumnCommand.CanExecute(language, list) && FieldList.DeleteColumnCommand.CanExecute(broken, list));
        Assert.False(FieldList.EditColumnCommand.CanExecute(list.Columns[0], list) || FieldList.AddColumnCommand.CanExecute(broken, list));
        // A date has its periods
        Assert.True(FieldList.AddColumnCommand.CanExecute(list.Columns[0], list));
        Assert.False(FieldList.AddColumnCommand.CanExecute(list.Columns[4], list));

        var designer = new DesignerContext(context);
        Assert.Null(designer.RefusalReason(language, Shelf.Axis));
        Assert.Equal("Broken: this column can no longer be computed from its model. Edit it to repair it.", designer.RefusalReason(broken, Shelf.Axis));
    });

    // --- The formula of a column ---

    private static readonly ReportColumn Net = new() { Name = "net", Caption = "Net", Model = "sales", Formula = "[Amount] * 0.5" };

    [Fact]
    public async Task The_user_writes_the_formula_of_a_column()
    {
        var context = Context(Net);
        var editor = CalculatedMeasureEditor.ForColumn(context, context.Models[0]);
        Assert.Equal((true, true, false), (editor.IsColumn, editor.IsNew, editor.Save()));
        Assert.Equal([FormulaItemKind.Function, FormulaItemKind.Column], editor.Tabs.Select(t => t.Kind));
        Assert.Equal(["IF", "ISBLANK"], editor.Functions.Select(f => f.Name));
        Assert.Contains(editor.OperatorGroups[0].Items, o => o.Caption == "&");

        editor.Formula = "IF([Net] > 50; \"Large\"; SUM([Amount]))";
        Assert.Equal("Give the column a name.", editor.Error);
        editor.Caption = "net";
        Assert.Contains("already the name of a field", editor.Error);
        editor.Caption = "Size";
        Assert.Contains("SUM", editor.Error);
        Assert.Equal((24, 13), (editor.Problem!.Start, editor.Problem.Length));

        editor.Formula = "IF([Net] > 50; \"Large\"; \"Small\")";
        editor.Format = editor.FormatOptions[1];
        await editor.PreviewTask;
        Assert.Equal((null, "Large, Small"), (editor.Error, editor.Preview));
        Assert.True(editor.Save());
        var saved = context.Columns.Columns[1];
        // The format is the one of a number
        Assert.Equal(("Size", "sales", "IF([net] > 50; \"Large\"; \"Small\")", null), (saved.Caption, saved.Model, saved.Formula, saved.Format));
    }

    [Fact]
    public async Task The_formula_of_a_column_reads_neither_itself_nor_what_is_made_from_it()
    {
        var context = Context(Net, new() { Name = "twice", Caption = "Twice", Model = "sales", Formula = "[net] * 2" }, Net with { Name = "other", Caption = "Other" });
        var editor = CalculatedMeasureEditor.ForColumn(context, context.Models[0], Net);
        Assert.Equal((false, "Net", "[Amount] * 0.5"), (editor.IsNew, editor.Caption, editor.Formula));
        Assert.Equal(["[Country]", "[Customer]", "[Amount]", "[Date]", "[Other]"], editor.InsertableColumns);

        editor.Formula = "[Twice] * 2";
        Assert.Contains("Twice", editor.Error);
        editor.Formula = "[Amount] / 3";
        editor.Format = editor.FormatOptions.Single(o => o.Value == "N0");
        await editor.PreviewTask;
        Assert.Equal("3, 18, 40, 160", editor.Preview);
        Assert.True(editor.Save());
        Assert.Equal(Net with { Formula = "[Amount] / 3", Format = "N0" }, context.Columns.Columns[0]);
    }

    [Fact]
    public async Task A_column_whose_name_the_model_took_is_saved_under_another()
    {
        var taken = Net with { Name = "Customer" };
        var context = Context(taken);
        var editor = CalculatedMeasureEditor.ForColumn(context, context.Models[0], taken);
        await editor.PreviewTask;
        Assert.Equal("5, 27.5, 60, 240", editor.Preview);
        Assert.True(editor.Save());
        var saved = Assert.Single(context.Columns.Columns);
        Assert.NotEqual("Customer", saved.Name);
        Assert.Contains(context.FieldsOf(context.Models[0]), f => f.Name == saved.Name);
    }

    [Fact]
    public async Task What_is_suggested_in_the_formula_of_a_column_is_read_on_its_row()
    {
        var context = Context();
        var editor = CalculatedMeasureEditor.ForColumn(context, context.Models[0]);
        string[] Suggested(string formula)
        {
            editor.Formula = formula;
            editor.Suggest(formula.Length, all: true);
            return [.. editor.Suggestions.Select(s => s.Caption)];
        }

        Assert.Equal(["IF", "ISBLANK", "Country", "Customer", "Amount", "Date"], Suggested(""));
        Assert.Equal(["Country", "Customer", "Amount", "Date"], Suggested("ISBLANK(").OrderBy(c => c == "Country" ? 0 : c == "Customer" ? 1 : c == "Amount" ? 2 : 3));
        Assert.Contains("ISBLANK", Suggested("IF("));
        Suggested("IF([Country] = ");
        await editor.SuggestionsTask;
        Assert.Contains(editor.Suggestions, s => s.Text == "\"France\"");
    }

    [Fact]
    public void A_computed_column_is_a_value_that_visuals_and_measures_use() => Sta.Run(() =>
    {
        var context = Context(Net);
        var list = new FieldList { Context = context };
        var net = list.Columns.Single(f => f.Caption == "Net");
        Assert.Equal((true, true, true, false, null), (net.IsReportColumn, net.IsCalculatedColumn, net.IsAggregated, net.IsEditable, net.Definition));
        Assert.True(FieldList.AddCalculatedColumnCommand.CanExecute(null, list) && FieldList.EditColumnCommand.CanExecute(net, list) && FieldList.AddColumnCommand.CanExecute(net, list));
        Assert.False(FieldList.EditMeasureCommand.CanExecute(net, list));

        var model = context.Columns.Apply(context.Models[0]);
        var kpi = FieldVisuals.Create(model, net.Field);
        Assert.Equal((VisualType.Kpi, "net"), (kpi.Type, kpi.Values[0].Measure));
        // Grouped by too
        Assert.Equal(["net", "net.Sum"], FieldVisuals.AddField(kpi with { Type = VisualType.Bar, Axis = [new("net")], Values = [] }, model, net.Field)!.Measures.Select(m => m.Key).Prepend("net"));
        Assert.Null(new CalculatedMeasureEditor(context, context.Models[0]) { Caption = "Share", Formula = "[Net] / [Amount]" }.Error);
    });

    [Fact]
    public void The_window_of_a_formula_tells_that_it_is_the_one_of_a_column() => Sta.Run(() =>
    {
        var context = Context();
        var window = new CalculatedMeasureWindow(CalculatedMeasureEditor.ForColumn(context, context.Models[0]));
        Assert.Equal(("Calculated column", "Name"), (window.Title, window.CaptionLabel.Text));
        Assert.StartsWith("The formula is computed on each row", window.FormulaHint.Text);
    });

    [Fact]
    public void The_question_before_a_deletion_names_the_columns_made_from_it()
    {
        var columns = new ColumnContext();
        columns.Load([Language]);
        Assert.Equal("Delete the column “Language”? Visuals that show it will display an error.", FieldList.DeleteConfirmation(columns, Language));

        columns.Set(new() { Name = "second", Caption = "Second", Model = "sales", Field = "language", Groups = new() { Groups = [new("A", ["French"])] } });
        Assert.StartsWith("Delete the column “Language”? “Second” is made from it", FieldList.DeleteConfirmation(columns, Language));
    }

    [Fact]
    public void Formulas_and_hierarchies_read_the_columns_of_the_report() => Sta.Run(() =>
    {
        var context = Context(Language);

        var formula = new CalculatedMeasureEditor(context, context.Models[0]) { Caption = "French sales", Formula = "SUM([Amount]; [Language] = \"French\")" };
        Assert.Null(formula.Error);
        Assert.Contains("[language]", formula.Result!.Formula);

        var editor = new HierarchyEditor(context, context.Models[0]);
        foreach (var level in new[] { "language", "Country" }) editor.AddCommand.Execute(editor.AvailableColumns.Single(c => c.Value.Field == level));
        editor.Save();
        var hierarchy = new FieldList { Context = context }.Hierarchies.Single();
        Assert.Equal((false, "Language › Country"), (hierarchy.IsBroken, hierarchy.Summary));
        // It leaves with its column
        context.Columns.Remove("sales", "language");
        Assert.True(new FieldList { Context = context }.Hierarchies.Single().IsBroken);
    });

    [Fact]
    public void A_visual_follows_the_definition_of_its_columns() => Sta.Run(() =>
    {
        var renderer = new RecordingRenderer();
        var context = Context(Language).UseRenderer(renderer);
        var view = new VisualView
        {
            Context = context, FilterContext = new FilterContext(),
            Definition = new() { Model = "sales", Type = VisualType.Bar, Axis = [new("language")], Values = [new("Amount")] },
        };
        Shown(view, () =>
        {
            void Draws(params string[] categories) => Wait(() => renderer.Visual?.X?.Categories.SequenceEqual(categories) == true);
            Draws("French", "Others");
            context.Columns.Set(Language with { Groups = new() { Groups = [new("French", ["France"]), new("Dutch", ["Belgium"])], Others = "Others" } });
            Draws("Dutch", "French", "Others");

            // Through the filters of the page too
            view.FilterContext!.SetFilter("sales", new("language", FilterOperator.NotIn, ["Dutch"]));
            Draws("French", "Others");
            context.Columns.Set(Language with { Groups = new() { Groups = [new("Dutch", ["France"])], Others = "Others" } });
            Draws("Others");
        });
    });

    [Fact]
    public void The_designer_leaves_the_columns_that_were_deleted() => Sta.Run(() =>
    {
        var context = Context(Language);
        var designer = new DesignerContext(context);
        designer.Load(new() { Model = "sales", Axis = [new("language"), new("Country")], Values = [new("Amount")], Filters = [new("language", FilterOperator.In, ["French"])] });
        Assert.Equal(["Language", "Country"], designer.Axis.Select(a => a.Caption));

        context.Columns.Set(Language with { Caption = "Tongue" });
        Assert.Equal("Tongue", designer.Axis[0].Caption);
        Assert.Single(designer.Filters);

        context.Columns.Remove("sales", "language");
        Assert.Equal(["Country"], designer.Visual!.Axis.Select(a => a.Field));
        Assert.Empty(designer.Visual.Filters);
    });

    [Fact]
    public void The_designer_opens_a_visual_without_the_columns_deleted_since() => Sta.Run(() =>
    {
        var context = Context(Language);
        var visual = new VisualDefinition { Model = "sales", Axis = [new("language"), new("Country")], Legend = new("language"), Values = [new("Amount")], Filters = [new("language", FilterOperator.In, ["French"])] };
        var designer = new DesignerContext(context);
        designer.Load(visual);
        designer.Title = "Changed";
        designer.Title = "Again";

        // An earlier state had it
        context.Columns.Remove("sales", "language");
        designer.Undo();
        Assert.Equal(["Country"], designer.Axis.Select(a => a.Caption));
        designer.Title = "Still followed";
        Assert.Equal("Still followed", designer.Visual!.Title);
        Assert.True(designer.CanUndo);

        // Opened to be repaired, and one whose column left the model
        foreach (var columns in new ReportColumn[][] { [], [Language with { Field = "Gone" }] })
        {
            context.Columns.Load(columns);
            var other = new DesignerContext(context);
            other.Load(visual);
            Assert.Equal(["Country"], other.Visual!.Axis.Select(a => a.Field));
            Assert.Empty(other.Filters);
            Assert.False(other.CanUndo);

            // Confirmed as it is shown
            var window = new VisualEditorWindow(context, visual);
            Assert.Equal(["Country"], window.Edited!.Axis.Select(a => a.Field));
            window.Close();
        }
    });

    [Fact]
    public void The_filter_bar_follows_the_columns_that_changed_while_it_was_away() => Sta.Run(() =>
    {
        var context = Context(Language, Language with { Name = "other", Caption = "Other" });
        var filters = new FilterContext();
        filters.Load([new("sales", new("language", FilterOperator.In, ["French"])), new("sales", new("other", FilterOperator.In, ["French"]))]);
        var bar = new FilterBar { Context = context, FilterContext = filters };
        var host = new ContentControl { Content = bar };
        Shown(host, () =>
        {
            Wait(() => bar.Slicers.Count == 2);
            host.Content = null;
            Wait(() => !bar.IsLoaded);
            context.Columns.Remove("sales", "language");
            context.Columns.Set(Language with { Name = "other", Caption = "Tongue" });

            host.Content = bar;
            Wait(() => bar.IsLoaded && bar.Slicers.Count == 1);
            Assert.Equal("Tongue", bar.Slicers[0].Caption);
            Assert.Equal("other", Assert.Single(filters.Filters).Filter.Field);
        });
    });

    [Fact]
    public void The_filter_bar_lists_the_values_of_a_column_of_the_report_until_it_is_deleted() => Sta.Run(() =>
    {
        var context = Context(Language);
        var filters = new FilterContext();
        filters.Load([new("sales", new("language", FilterOperator.In, ["French"])), new("sales", new("Country", FilterOperator.In, ["France"]))]);
        var bar = new FilterBar { Context = context, FilterContext = filters };
        Shown(bar, () =>
        {
            string Values() => string.Join(", ", bar.Slicers[0].Filter.Values.Select(v => v.Label));
            Wait(() => bar.Slicers.Count == 2 && Values() == "French, Others");

            context.Columns.Set(Language with { Groups = Language.Groups! with { Others = "Foreign" } });
            Wait(() => Values() == "Foreign, French");

            context.Columns.Remove("sales", "language");
            Wait(() => bar.Slicers.Count == 1);
            Assert.Equal("Country", Assert.Single(filters.Filters).Filter.Field);
        });
    });

    [Theory]
    [InlineData("[Amount] * 2", FilterOperator.Range, "100", "IF([Amount] > 50; \"Large\"; \"Small\")", false)]
    [InlineData("[Amount] * 2", FilterOperator.Range, "100", "[Amount] * 3", true)]
    [InlineData("[Amount] * 2", FilterOperator.Range, "100", "[Date]", false)]
    [InlineData("[Date]", FilterOperator.Between, "2024-02-01", "[Country]", false)]
    [InlineData("[Date]", FilterOperator.Between, "2024-02-01", "IF([Amount] > 0; [Date])", true)]
    [InlineData("[Country]", FilterOperator.In, "France", "[Date]", false)]
    [InlineData("[Country]", FilterOperator.In, "France", "[Amount] * 2", false)]
    [InlineData("[Country]", FilterOperator.In, "France", "IF([Amount] > 0; [Country])", true)]
    public void A_filter_that_the_new_formula_of_a_column_does_not_fit_is_emptied(string before, FilterOperator @operator, string value, string after, bool isKept) => Sta.Run(() =>
    {
        var context = Context(Net with { Formula = before });
        var filters = new FilterContext();
        filters.Load([new("sales", new("net", @operator, [value, null]))]);
        var bar = new FilterBar { Context = context, FilterContext = filters };
        Shown(bar, () =>
        {
            Wait(() => bar.Slicers.Count == 1 && bar.Slicers[0].ToReportFilter() is not null);
            var slicer = bar.Slicers[0];
            context.Columns.Set(Net with { Formula = after });
            Wait(() => bar.Slicers.Count == 1 && bar.Slicers[0] != slicer);
            Pump();
            Assert.Equal(!isKept, Assert.Single(filters.Filters).IsEmpty);
            Assert.Equal(isKept, Assert.Single(bar.Slicers).ToReportFilter() is not null);
        });
    });

    [Theory]
    [InlineData("[Country]", false)]
    [InlineData("IF([Amount] > 0; [Date])", true)]
    public void A_filter_changed_in_the_bar_follows_the_new_formula_of_a_column(string after, bool isKept) => Sta.Run(() =>
    {
        var context = Context(Net with { Formula = "[Date]" });
        var filters = new FilterContext();
        filters.Load([new("sales", new("net", FilterOperator.Last, ["1"], DateGrain.Year))]);
        var bar = new FilterBar { Context = context, FilterContext = filters };
        Shown(bar, () =>
        {
            Wait(() => bar.Slicers.Count == 1 && bar.Slicers[0].ToReportFilter() is not null);
            var slicer = bar.Slicers[0];
            slicer.Filter.PeriodKind = slicer.Filter.PeriodKinds.Single(k => k.Value == FilterOperator.Between);
            slicer.Filter.From = new DateTime(2024, 2, 1);
            var chosen = Assert.Single(filters.Filters).Filter;
            Assert.Equal(FilterOperator.Between, chosen.Operator);

            context.Columns.Set(Net with { Formula = after });
            Wait(() => bar.Slicers.Count == 1 && bar.Slicers[0] != slicer);
            Pump();
            Assert.Equal(!isKept, Assert.Single(filters.Filters).IsEmpty);
            Assert.Equal(isKept ? FilterOperator.Between : null, Assert.Single(bar.Slicers).ToReportFilter()?.Filter.Operator);
        });
    });

    [Fact]
    public void A_computed_date_dropped_on_a_dashboard_opens_on_its_years() => Sta.Run(() =>
    {
        var context = Context(Net with { Formula = "IF([Amount] > 50; [Date])" });
        var behavior = new Dashboard.Behaviors.FieldDropBehavior();
        Microsoft.Xaml.Behaviors.Interaction.GetBehaviors(new DashboardView { Context = context }).Add(behavior);
        var dropped = behavior.CreateVisual(new FieldList { Context = context }.Columns.Single(f => f.Caption == "Net"))!;
        Assert.Equal(("net", DateGrain.Year), (dropped.Axis[0].Field, dropped.Axis[0].Grain));
        Assert.NotNull(dropped.Axis[0].Hierarchy);
    });

    [Fact]
    public void Columns_are_saved_with_the_dashboard_and_copied_with_its_visuals() => Sta.Run(() =>
    {
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Bar, Axis = [new("language")], Values = [new("Amount")] };
        var document = new ReportDefinition { Pages = [new() { Visuals = [visual] }], Columns = [Language] };
        var view = new DashboardView();
        view.Load(document);
        Assert.Equal([Language], view.Capture().Columns);

        // Given later, the context takes them
        view.Context = Context();
        Assert.Equal([Language], view.Context.Columns.Columns);
        Assert.Empty(view.Context.Validate(view.Capture()));
        // Those of the report to check count, not those of the open one
        Assert.NotEmpty(view.Context.Validate(new() { Pages = [new() { Visuals = [visual] }] }));

        view.SelectAll();
        var copied = view.CopySelected()!;
        var other = new DashboardView { Context = Context() };
        Assert.Single(other.Paste(copied));
        Assert.Equal("Language", Assert.Single(other.Context!.Columns.Columns).Caption);
    });

    // Each customer has its sales, and each sale its customer
    private static EasyBIContext Related(params ReportColumn[] columns)
    {
        var context = EasyBIContext.Create().AddModel(SemanticModel.For(Sales, "sales", "Sales"))
            .AddModel(SemanticModel.For(new Customer[] { new(1, 34), new(2, 51), new(3, 58) }, "customers", "Customers")).Relate("sales", "Customer", "customers", "Id");
        context.Columns.Load(columns);
        return context;
    }

    private static readonly ReportColumn Revenue = new() { Name = "revenue", Caption = "Revenue", Model = "customers", From = new("sales", "Amount", DataType.Number) };

    [Fact]
    public async Task The_user_takes_a_column_from_a_related_model()
    {
        var context = Related();
        context.Measures.Set(new() { Name = "calc_rate", Caption = "Rate", Model = "sales", Formula = "SUM([Amount]) * [@Rate]" });
        var editor = new RelatedColumnEditor(context, context.Models[1]);
        // Not a measure that follows the filters of the page
        Assert.Contains("Sales › Amount", editor.Sources.Select(s => s.Label));
        Assert.DoesNotContain("Sales › Rate", editor.Sources.Select(s => s.Label));
        Assert.Equal((false, false, null), (editor.CanSave, editor.HasAggregation, editor.Problem));

        editor.Source = editor.Sources.Single(s => s.Label == "Sales › Amount");
        Assert.Equal((true, "Sum", "Amount (Sales)"), (editor.HasAggregation, editor.Aggregation!.Label, editor.DefaultCaption));
        editor.Aggregation = editor.Aggregations.Single(a => a.Value == Aggregation.Count);
        Assert.Equal("Amount (Sales, Count)", editor.DefaultCaption);
        editor.Caption = "Id";
        Assert.False(editor.CanSave);
        editor.Caption = "";
        var saved = editor.Save()!;
        Assert.Equal(new RelatedValue("sales", "Amount", DataType.Number, Aggregation.Count), saved.From);
        Assert.Equal(("Amount (Sales, Count)", "N0"), (saved.Caption, saved.Format));

        // Edited again: what it was made with, and its own name
        var again = new RelatedColumnEditor(context, context.Models[1], saved);
        Assert.Equal(("Sales › Amount", "Count", "", true), (again.Source!.Label, again.Aggregation!.Label, again.Caption, again.CanSave));

        // From the other side, one customer for a sale: its columns, not its totals
        var other = new RelatedColumnEditor(context, context.Models[0]);
        other.Source = other.Sources.Single(s => s.Label == "Customers › Age");
        Assert.Equal((false, 0), (other.HasAggregation, other.Aggregations.Count));
        var age = other.Save()!;
        Assert.Null(age.From!.Aggregation);
        var ages = await context.WithRelated(context.Models[0]).GetDistinctValuesAsync(new(age.Name));
        Assert.Contains(34d, ages.Values);
        // Neither can be made from itself through the other
        Assert.DoesNotContain(new RelatedColumnEditor(context, context.Models[0], age).Sources, s => s.Value.Field.Name == saved.Name && s.Value.Model == context.Models[0]);
    }

    [Fact]
    public void The_field_list_offers_the_columns_of_related_models() => Sta.Run(() =>
    {
        var alone = new FieldList { Context = Context() };
        Shown(alone, () => Assert.False(FieldList.AddRelatedColumnCommand.CanExecute(null, alone)));

        var context = Related(Revenue, Revenue with { Name = "gone", Caption = "Gone", From = new("sales", "Gone", DataType.Number) });
        var list = new FieldList { Context = context, SelectedModel = context.Models[1] };
        Shown(list, () =>
        {
            Assert.True(FieldList.AddRelatedColumnCommand.CanExecute(null, list));
            var (revenue, gone) = (list.Columns.Single(f => f.Caption == "Revenue"), list.Columns.Single(f => f.Caption == "Gone"));
            Assert.Equal((true, true, false, true, null), (revenue.IsReportColumn, revenue.IsRelatedColumn, revenue.IsBroken, revenue.IsAggregated, revenue.Hint));
            Assert.True(gone.IsBroken);
            Assert.Contains("no longer has", gone.Hint);
            Assert.True(FieldList.EditColumnCommand.CanExecute(gone, list));
        });
        _ = new RelatedColumnWindow(new RelatedColumnEditor(context, context.Models[1], Revenue));
    });

    [Fact]
    public void The_window_of_a_related_column_shows_how_its_values_are_put_together() => Sta.Run(() =>
    {
        var context = Related();
        var editor = new RelatedColumnEditor(context, context.Models[1]);
        var window = new RelatedColumnWindow(editor) { Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        try
        {
            Pump();
            var boxes = Descendants(window).OfType<ComboBox>().ToArray();
            void Choose(string source)
            {
                boxes[0].SelectedItem = editor.Sources.Single(s => s.Label == source);
                Pump();
            }

            Choose("Sales › Amount");
            Assert.Equal("Sum", (boxes[1].SelectedItem as Option<Aggregation>)?.Label);
            boxes[1].SelectedItem = editor.Aggregations.Single(a => a.Value == Aggregation.Average);
            Pump();
            Assert.Equal(Aggregation.Average, editor.Aggregation!.Value);
            // Another field has its own ways
            Choose("Sales › Country");
            Assert.Equal((Aggregation.Count, editor.Aggregation), (editor.Aggregation!.Value, boxes[1].SelectedItem));
            Choose("Sales › Amount");
            Assert.Equal((Aggregation.Sum, editor.Aggregation), (editor.Aggregation!.Value, boxes[1].SelectedItem));
            Assert.Equal(Aggregation.Sum, editor.Save()!.From!.Aggregation);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void The_filter_bar_follows_the_measure_that_a_column_comes_from() => Sta.Run(() =>
    {
        var context = Related(Revenue with { From = new("sales", "calc_total", DataType.Number) },
            new() { Name = "size", Caption = "Size", Model = "customers", Formula = "IF([revenue] > 100; \"Large\"; \"Small\")" });
        CalculatedMeasure Total(string formula) => new() { Name = "calc_total", Caption = "Total", Model = "sales", Formula = formula };
        context.Measures.Set(Total("SUM([Amount])"));
        var filters = new FilterContext();
        filters.Load([new("customers", new("size", FilterOperator.In, ["Large"]))]);
        var bar = new FilterBar { Context = context, FilterContext = filters };
        var host = new ContentControl { Content = bar };
        Shown(host, () =>
        {
            string Values() => string.Join(", ", bar.Slicers.SelectMany(s => s.Filter.Values).Select(v => v.Label));
            Wait(() => Values() == "Large, Small");
            context.Measures.Set(Total("SUM([Amount]) + 1000"));
            Wait(() => Values() == "Large");
            Assert.Equal(["Large"], Assert.Single(filters.Filters).Filter.Values);

            // Changed while the bar is away (another tab)
            host.Content = null;
            Wait(() => !bar.IsLoaded);
            context.Measures.Set(Total("SUM([Amount])"));
            host.Content = bar;
            Wait(() => Values() == "Large, Small");
        });
    });

    [Fact]
    public async Task The_user_writes_a_measure_over_two_related_models()
    {
        var context = Related();
        context.Measures.Set(new() { Name = "calc_count", Caption = "Amount", Model = "customers", Formula = "COUNT()" });
        var editor = new CalculatedMeasureEditor(context, context.Models[0]);
        Assert.Contains("[Age]", editor.InsertableColumns);
        // A caption that the sales have too tells its model
        Assert.Contains("[Amount (Customers)]", editor.Insertable);

        editor.Caption = "Per customer";
        editor.Formula = "SUM([Amount] * [Age])";
        Assert.Contains("several models", editor.Error);
        editor.Formula = "[Amount] / [Amount (Customers)] + SUM([Age])";
        await editor.PreviewTask;
        // 665 / 3 + 143
        Assert.Equal((null, "364.67"), (editor.Error, editor.Preview));
        Assert.True(editor.Save());
        var saved = context.Measures.Measures[1];
        Assert.Equal(("sales", "[Amount] / [customers.calc_count] + SUM([customers.Age])"), (saved.Model, saved.Formula));

        // Read again with the captions
        Assert.Equal("[Amount] / [Amount (Customers)] + SUM([Age])", new CalculatedMeasureEditor(context, context.Models[0], saved).Formula);
        // A variable and a column only read their own model
        Assert.DoesNotContain("[Age]", CalculatedMeasureEditor.ForVariable(context, context.Models[0]).InsertableColumns);
        Assert.DoesNotContain("[Age]", CalculatedMeasureEditor.ForColumn(context, context.Models[0]).InsertableColumns);

        // Deleting what it reads says so
        Assert.Equal([saved], context.Measures.Using("customers", "calc_count"));
        Assert.Empty(context.Validate(new() { Measures = context.Measures.Measures }));
    }

    private sealed class Server(QuerySemanticModel model) : ISemanticModel
    {
        public ModelMetadata Metadata => model.Metadata;

        public Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default) => model.GetDataAsync(request, cancellationToken);

        public Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) => model.GetDistinctValuesAsync(request, cancellationToken);
    }

    [Fact]
    public async Task A_model_on_a_server_takes_the_totals_of_one_that_runs_queries()
    {
        var context = EasyBIContext.Create().AddModel(SemanticModel.For(Sales, "sales", "Sales"))
            .AddModel(new Server(SemanticModel.For(new Customer[] { new(1, 34), new(2, 51), new(3, 58) }, "customers", "Customers"))).Relate("sales", "Customer", "customers", "Id");
        Assert.True(RelatedColumnEditor.HasSources(context, context.Models[1]));
        var editor = new RelatedColumnEditor(context, context.Models[1]);
        editor.Source = editor.Sources.Single(s => s.Label == "Sales › Amount");
        var column = editor.Save()!;
        var visual = new VisualDefinition { Model = "customers", Type = VisualType.Bar, Axis = [new("Age")], Values = [new(column.Name)] };
        var data = await context.WithRelated(context.Models[1]).GetDataAsync(new(visual));
        Assert.Equal("65, 120, 480", string.Join(", ", data.Result.Rows.Select(r => r[1])));

        // Its own columns cannot be read from the sales
        Assert.False(RelatedColumnEditor.HasSources(context, context.Models[0]));
        Assert.Contains("Customers", context.Columns.ProblemOf(new() { Name = "age", Model = "sales", From = new("customers", "Age", DataType.Number) }));

        // It cannot be asked for the total of its own rows
        var turned = EasyBIContext.Create().AddModel(new Server(SemanticModel.For(Sales, "sales", "Sales")))
            .AddModel(SemanticModel.For(new Customer[] { new(1, 34) }, "customers", "Customers")).Relate("sales", "Customer", "customers", "Id");
        Assert.All(turned.Models, m => Assert.False(RelatedColumnEditor.HasSources(turned, m)));
        Assert.Contains("Sales", turned.Columns.ProblemOf(Revenue));
    }

    [Fact]
    public void A_visual_follows_the_measure_that_its_column_comes_from() => Sta.Run(() =>
    {
        var context = Related(Revenue with { From = new("sales", "calc_total", DataType.Number) });
        CalculatedMeasure Total(string formula) => new() { Name = "calc_total", Caption = "Total", Model = "sales", Formula = formula };
        context.Measures.Set(Total("SUM([Amount])"));
        var view = new VisualView { Context = context, Definition = new() { Model = "customers", Type = VisualType.Kpi, Values = [new("revenue")] } };
        Shown(view, () =>
        {
            bool Shows(string text) => Descendants(view).OfType<TextBlock>().Any(t => t.Text.Contains(text));
            Wait(() => Shows("665"));
            Assert.True(Shows("665"));
            context.Measures.Set(Total("SUM([Amount]) + 1"));
            // One more for each of the three customers
            Wait(() => Shows("668"));
            Assert.True(Shows("668"));
        });
    });

    [Fact]
    public async Task Visuals_show_the_columns_of_the_report_of_the_related_models()
    {
        var context = EasyBIContext.Create().AddModel(SemanticModel.For(Sales, "sales"))
            .AddModel(SemanticModel.For(new Customer[] { new(1, 34), new(2, 51), new(3, 58) }, "customers")).Relate("sales", "Customer", "customers", "Id");
        context.Columns.Load([new() { Name = "ages", Caption = "Ages", Model = "customers", Field = "Age", Bins = new(10) }]);
        var sales = context.WithRelated(context.Models[0]);
        Assert.Same(sales, context.WithRelated(sales));
        Assert.Same(context.WithRelated(context.Models[0]), sales);

        var ages = context.FieldIn(context.Models[0], new(context.Models[1], context.GetField(context.Models[1], "ages")))!;
        Assert.Equal(("customers.ages", "customers"), (ages.Name, ages.Model));
        var visual = new VisualDefinition { Model = "sales", Axis = [new(ages.Name)], Values = [new("Amount")] };
        var result = (await sales.GetDataAsync(visual.ToDataRequest(sales.Metadata))).Result;

        Assert.Equal(["30 65", "50 600"], result.Rows.Select(r => $"{r[0]} {r[1]}"));
        Assert.Empty(context.Validate(new() { Pages = [new() { Visuals = [visual] }], Columns = context.Columns.Columns }));
    }
}
