using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Editor;
using EasyBI.Wpf.Renderers;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.WPF;
using OxyPlot.Wpf;

namespace EasyBI.Wpf.Tests;

/// <summary>The theme of a report: what it changes on the page and in the Format tab, and how it is chosen.</summary>
public class ReportThemeUiTests
{
    private static readonly ReportTheme Brand = new()
    {
        Id = "acme.brand", Name = "Acme",
        Colors = new() { Palette = ["#AA1111", "#11AA11"], PageBackground = "#FFF8E7", VisualBackground = "#FFFDF5", Text = "#332211" },
        Dark = new() { PageBackground = "#101010", VisualBackground = "#202020", Text = "#EEEEEE" },
        Font = new() { Family = "Georgia", Size = 18 },
        Visuals = new() { Title = new() { Alignment = TextAlign.Center }, Frame = new() { CornerRadius = 2 } },
    };

    private static readonly ReportDefinition Report = new()
    {
        Pages = [new() { Id = "one", Visuals = [new() { Id = "kpi", Model = "sales", Title = "Total", Type = VisualType.Kpi, Values = [new("Amount")] }] }],
    };

    private static void Shown(Action<ReportEditor, CountingModel> test, ReportDefinition? report = null, EasyBIThemeMode mode = EasyBIThemeMode.Light, ReportThemeCatalog? themes = null) => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var model = new CountingModel("sales");
        var context = EasyBIContext.Create().AddModel(model);
        context.ReportThemes = themes ?? new ReportThemeCatalog().Add(Brand);
        var editor = new ReportEditor { Context = context, Report = report ?? Report };
        var window = new Window { Content = editor, Width = 1100, Height = 650, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Resources.MergedDictionaries.Add(new EasyBIThemeDictionary { Mode = mode });
        window.Show();
        try
        {
            Settle();
            test(editor, model);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static string? Hex(Brush? brush) => (brush as SolidColorBrush)?.Color.ToString();

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var descendant in All<T>(child)) yield return descendant;
        }
    }

    private static TextBlock Text(ReportEditor editor, string text) => All<TextBlock>(editor.Dashboard).First(t => t.Text == text);

    [Fact]
    public void The_page_and_its_visuals_take_the_theme_without_querying_again() => Shown((editor, model) =>
    {
        var queries = model.Queries;
        var pageBefore = Hex(editor.Dashboard.Background);
        Assert.Equal(15, Text(editor, "Total").FontSize);

        editor.Dashboard.SetReportTheme(Brand);
        Settle();

        Assert.Equal(queries, model.Queries);
        Assert.Equal("#FFFFF8E7", Hex(editor.Dashboard.Background));
        var title = Text(editor, "Total");
        Assert.Equal((22.5, TextAlignment.Center, "Georgia", "#FF332211"), (title.FontSize, title.TextAlignment, title.FontFamily.Source, Hex(title.Foreground)));
        Assert.Contains(All<TextBlock>(editor.Dashboard), t => t.FontSize == 60);
        var card = All<VisualFrame>(editor.Dashboard).First(f => f.Visual?.Id == "kpi");
        Assert.Equal(("#FFFFFDF5", new CornerRadius(2)), (Hex(card.Background), card.CornerRadius));

        editor.Dashboard.SetReportTheme(null);
        Settle();
        Assert.Equal((pageBefore, 15d, queries), (Hex(editor.Dashboard.Background), Text(editor, "Total").FontSize, model.Queries));
    });

    [Fact]
    public void The_panes_of_the_editor_keep_the_look_of_the_application() => Shown((editor, _) =>
    {
        // The change can be undone: that button does change
        (string, string, double, string?)[] Around() => [.. All<TextBlock>(editor).Where(t => !editor.Dashboard.IsAncestorOf(t) && t.Text != "↶").Select(t => (t.Text, t.FontFamily.Source, t.FontSize, Hex(t.Foreground)))];
        var before = Around();
        editor.Dashboard.SetReportTheme(Brand);
        Settle();
        Assert.Equal(before, Around());
    });

    [Fact]
    public void A_theme_follows_an_application_that_becomes_dark() => Shown((editor, _) =>
    {
        ((EasyBIThemeDictionary)Window.GetWindow(editor)!.Resources.MergedDictionaries[0]).Mode = EasyBIThemeMode.Dark;
        Settle();
        Assert.Equal(("#FF101010", "#FFEEEEEE"), (Hex(editor.Dashboard.Background), Hex(Text(editor, "Total").Foreground)));
        Assert.Equal("#FF202020", Hex(All<VisualFrame>(editor.Dashboard).First(f => f.Visual?.Id == "kpi").Background));
    }, Report with { Theme = Brand });

    [Fact]
    public void What_the_theme_leaves_out_follows_the_application() => Shown((editor, _) =>
    {
        var window = Window.GetWindow(editor)!;
        var view = All<VisualView>(editor.Dashboard).First();
        window.Resources[EasyBITheme.ChartPaletteKey] = new ChartPalette { Colors.Red };
        Settle();
        Assert.Equal("#FFFF0000", EasyBITheme.ChartTheme(view).Palette[0]);

        // Surfaces mixed with the application's
        var before = Hex((Brush)view.FindResource(EasyBITheme.SurfaceAltBrushKey));
        window.Resources[EasyBITheme.SurfaceBrushKey] = Brushes.Pink;
        Settle();
        Assert.Equal("#FFFFC0CB", Hex((Brush)view.FindResource(EasyBITheme.SurfaceBrushKey)));
        Assert.NotEqual(before, Hex((Brush)view.FindResource(EasyBITheme.SurfaceAltBrushKey)));
    }, Report with { Theme = new() { Colors = new() { Text = "#332211" }, Font = new() { Family = "Georgia" } } });

    [Fact]
    public void A_page_with_a_background_of_its_own_follows_an_application_that_becomes_dark() => Shown((editor, _) =>
    {
        editor.Dashboard.Background = Brushes.Transparent;
        Assert.Equal("#FFFFF8E7", Hex(editor.Dashboard.Background));
        ((EasyBIThemeDictionary)Window.GetWindow(editor)!.Resources.MergedDictionaries[0]).Mode = EasyBIThemeMode.Dark;
        Settle();
        Assert.Equal("#FF101010", Hex(editor.Dashboard.Background));
    }, Report with { Theme = Brand });

    [Fact]
    public void Changing_the_theme_is_one_change_of_the_report_that_is_undone() => Shown((editor, _) =>
    {
        editor.Dashboard.SetReportTheme(Brand);
        Assert.True(ReportTheme.AreSame(Brand, editor.Report!.Theme));

        Assert.True(ApplicationCommands.Undo.CanExecute(null, editor));
        ApplicationCommands.Undo.Execute(null, editor);
        Settle();
        Assert.Null(editor.Report!.Theme);
        Assert.Null(EasyBITheme.GetReportTheme(editor.Dashboard));

        ApplicationCommands.Redo.Execute(null, editor);
        Assert.Equal("acme.brand", editor.Report!.Theme!.Id);
    });

    [Fact]
    public void Leaving_the_choice_of_a_theme_puts_the_former_one_back() => Shown((editor, _) =>
    {
        using (editor.Dashboard.BeginEdit())
        {
            editor.Dashboard.SetReportTheme(Brand);
            Assert.NotNull(EasyBITheme.GetReportTheme(editor.Dashboard));
        }
        Assert.Null(EasyBITheme.GetReportTheme(editor.Dashboard));
        Assert.Null(editor.Report!.Theme);
        Assert.False(ApplicationCommands.Undo.CanExecute(null, editor));
    });

    [Fact]
    public void A_reader_sees_the_theme_and_does_not_change_it() => Shown((editor, _) =>
    {
        Assert.True(ReportEditor.ThemeCommand.CanExecute(null, editor));
        editor.IsReading = true;
        Settle();

        Assert.False(ReportEditor.ThemeCommand.CanExecute(null, editor));
        Assert.DoesNotContain(All<Button>(editor), b => b.Command == ReportEditor.ThemeCommand);
        editor.Dashboard.SetReportTheme(null);
        Assert.NotNull(editor.Dashboard.Report!.Theme);
        Assert.Equal("#FFFFF8E7", Hex(editor.Dashboard.Background));
    }, Report with { Theme = Brand });

    [Fact]
    public void A_report_without_a_theme_takes_the_one_set_around_it() => Shown((editor, _) =>
    {
        EasyBITheme.SetReportTheme(Window.GetWindow(editor)!, Brand);
        Assert.Equal("#FFFFF8E7", Hex(editor.Dashboard.Background));
        editor.Dashboard.SetReportTheme(new() { Colors = new() { PageBackground = "#123456" } });
        Assert.Equal("#FF123456", Hex(editor.Dashboard.Background));
        editor.Dashboard.SetReportTheme(null);
        Assert.Equal("#FFFFF8E7", Hex(editor.Dashboard.Background));
    });

    [Fact]
    public void The_format_tab_says_what_the_theme_gives_and_keeps_what_differs()
    {
        var designer = new DesignerContext(EasyBIContext.Create().AddModel(new CountingModel("sales")));
        designer.Load(new() { Model = "sales", Type = VisualType.Bar, Axis = [new("Region")], Values = [new("Amount")] });
        var edits = 0;
        designer.Edited += (_, _) => edits++;
        designer.ReportTheme = new()
        {
            Visuals = new() { Title = new() { Alignment = TextAlign.Center }, DataLabels = new() { IsShown = true, Position = DataLabelPosition.Center }, YAxis = new() { IsHidden = true, ShowGridLines = false } },
        };
        DesignerPropertySection Card(string key) => designer.Properties.Single(s => s.Key == key);

        Assert.Equal(0, edits);
        Assert.Equal((object)false, Card(DesignerPropertySections.YAxis)["ShowAxis"]!.Value);
        Assert.Equal((object)false, Card(DesignerPropertySections.YAxis)["GridLines"]!.Value);
        Assert.Equal((object)true, Card(DesignerPropertySections.DataLabels)["ShowDataLabels"]!.Value);
        Assert.True(Card(DesignerPropertySections.DataLabels)["DataLabelPosition"]!.IsAvailable);

        Card(DesignerPropertySections.DataLabels)["ShowDataLabels"]!.Value = false;
        Assert.False(designer.Visual!.Format!.DataLabels!.IsShown);
        Card(DesignerPropertySections.DataLabels)["ShowDataLabels"]!.Value = true;
        Assert.Null(designer.Visual!.Format);

        Card(DesignerPropertySections.YAxis)["ShowAxis"]!.Value = true;
        Assert.False(designer.Visual!.Format!.YAxis!.IsHidden);
        Card(DesignerPropertySections.YAxis).ResetCommand.Execute(null);
        Assert.Equal((object)false, Card(DesignerPropertySections.YAxis)["ShowAxis"]!.Value);
    }

    [Fact]
    public void Charts_are_written_in_the_font_and_the_size_of_the_theme() => Sta.Run(() =>
    {
        var theme = Brand.Over(BiTheme.Default, false);
        var visual = new VisualDescription(VisualType.Bar)
        {
            X = new(AxisKind.Category) { Caption = "Region", Categories = ["North", "South"] },
            Y = [new(AxisKind.Number) { Caption = "Amount" }],
            Series = [new("Amount", [new(1), new(2)])],
        };

        var chart = Assert.IsType<CartesianChart>(new LiveCharts2Renderer().Draw(visual, theme));
        var axis = chart.XAxes.OfType<Axis>().First();
        Assert.Equal((18, 19.5, 19.5), (axis.TextSize, axis.NameTextSize, chart.LegendTextSize));
        Assert.Equal("Georgia", ((SolidColorPaint)axis.LabelsPaint!).SKTypeface?.FamilyName);

        var plot = Assert.IsType<PlotView>(new OxyPlotRenderer().Draw(visual, theme));
        Assert.Equal(("Georgia", 18d), (plot.Model.DefaultFont, plot.Model.DefaultFontSize));
    });

    // --- The choice of a theme ---

    private static ReportThemeEditor Editor(ReportTheme? theme = null, bool isDark = false) => new(new ReportThemeCatalog().Add(Brand), theme, isDark);

    [Fact]
    public void The_themes_offered_are_the_application_s_look_and_the_catalog() => Sta.Run(() =>
    {
        var editor = Editor();
        Assert.Equal([null, ReportThemeIds.Ocean, ReportThemeIds.Forest, ReportThemeIds.Sunset, ReportThemeIds.ColorBlind, "acme.brand"], editor.Options.Select(o => o.Theme?.Id));
        Assert.Null(editor.Selected.Theme);
        var changes = 0;
        editor.Changed += (_, _) => changes++;

        editor.Selected = editor.Options[5];
        editor.Selected = editor.Options[5];
        Assert.Equal((Brand, 1), (editor.Theme, changes));

        // A saved report has the same theme in other instances
        Assert.Equal("acme.brand", Editor(ReportSerializer.DeserializeTheme(ReportSerializer.SerializeTheme(Brand))).Selected.Theme!.Id);
    });

    [Fact]
    public void A_theme_that_is_customized_becomes_the_report_s_own() => Sta.Run(() =>
    {
        var editor = Editor(Brand);
        editor.Palette[0].Text = "#0000F";
        Assert.Same(Brand, editor.Theme);
        editor.Palette[0].Text = "#0000FF";

        Assert.Equal(("", "Acme (customized)"), (editor.Theme!.Id, editor.Name));
        Assert.Equal(["#0000FF", "#11AA11"], editor.Theme.Colors!.Palette!);
        Assert.True(editor.Selected.IsOwn);
        Assert.Equal(7, editor.Options.Count);

        editor.FontFamily = "";
        editor.Settings.Single(s => s.Key == "CornerRadius").Value = 9d;
        Assert.Equal((null, 18d, 9d, TextAlign.Center), (editor.Theme.Font!.Family, editor.Theme.Font.Size, editor.Theme.Visuals!.Frame!.CornerRadius, editor.Theme.Visuals.Title!.Alignment));
        Assert.Equal("Acme (customized)", editor.Name);
        editor.Name = "Mine";
        Assert.Equal(("Mine", 7), (editor.Selected.Label, editor.Options.Count));

        // Its own theme is still there once another one is seen
        editor.Selected = editor.Options[0];
        Assert.Equal((null, 7), (editor.Theme, editor.Options.Count));
        editor.Selected = editor.Options[6];
        Assert.Equal("Mine", editor.Name);
    });

    [Fact]
    public void Colors_are_added_and_removed() => Sta.Run(() =>
    {
        var editor = Editor(Brand);
        editor.AddColorCommand.Execute(null);
        Assert.Equal(3, editor.Theme!.Colors!.Palette!.Count);
        editor.Palette[0].ClearCommand.Execute(null);
        Assert.Equal(("#11AA11", 2), (editor.Palette[0].Text, editor.Palette.Count));
        editor.Palette[0].ClearCommand.Execute(null);
        editor.Palette[0].ClearCommand.Execute(null);
        Assert.Single(editor.Theme.Colors.Palette!);

        editor.Colors.Single(c => c.Key == "Text").ClearCommand.Execute(null);
        Assert.Null(editor.Theme.Colors.Text);
    });

    [Fact]
    public void The_dark_colors_are_changed_on_their_own() => Sta.Run(() =>
    {
        var editor = Editor(Brand, isDark: true);
        Assert.True(editor.IsEditingDark);
        Assert.Equal("#EEEEEE", editor.Colors.Single(c => c.Key == "Text").Text);
        editor.Colors.Single(c => c.Key == "Text").Text = "#FFFFFF";
        Assert.Equal(("#332211", "#FFFFFF"), (editor.Theme!.Colors!.Text, editor.Theme.Dark!.Text));

        editor.HasDarkColors = false;
        Assert.Null(editor.Theme.Dark);
        Assert.False(editor.IsEditingDark);
        Assert.Equal("#332211", editor.Colors.Single(c => c.Key == "Text").Text);
        editor.HasDarkColors = true;
        Assert.Equal(("#332211", true), (editor.Theme.Dark!.Text, editor.IsEditingDark));
    });

    [Fact]
    public void Picking_a_theme_in_a_dark_application_lists_its_dark_colors() => Sta.Run(() =>
    {
        var editor = Editor(isDark: true);
        editor.Selected = editor.Options.Single(o => o.Theme == Brand);
        Assert.True(editor.IsEditingDark);
        // The one being changed stays listed
        editor.IsEditingDark = false;
        editor.Colors.Single(c => c.Key == "Text").Text = "#000000";
        Assert.False(editor.IsEditingDark);
        Assert.Equal(("#000000", "#EEEEEE"), (editor.Theme!.Colors!.Text, editor.Theme.Dark!.Text));
    });

    [Fact]
    public void A_color_being_retyped_stays_in_the_palette() => Sta.Run(() =>
    {
        var editor = Editor(Brand);
        editor.Palette[0].Text = "";
        Assert.Same(Brand, editor.Theme);
        editor.Palette[0].Text = "#123456";
        Assert.Equal(["#123456", "#11AA11"], editor.Theme!.Colors!.Palette!);
    });

    [Fact]
    public void A_theme_that_changed_in_the_catalog_is_updated_on_demand() => Sta.Run(() =>
    {
        var editor = Editor(Brand with { Colors = new() { Palette = ["#000000"] } });
        Assert.True(editor.HasUpdate);
        Assert.True(editor.Selected.IsOwn);
        editor.UpdateCommand.Execute(null);
        Assert.False(editor.HasUpdate);
        Assert.Same(Brand, editor.Theme);
        Assert.False(editor.Selected.IsOwn);
    });

    [Fact]
    public void A_theme_goes_through_a_file() => Sta.Run(() =>
    {
        var editor = Editor();
        Assert.Null(editor.Export());
        Assert.False(editor.Import("{\"schema\":\"easybi/v2\"}"));
        Assert.NotNull(editor.Error);
        Assert.Null(editor.Theme);

        var own = Brand with { Id = "", Name = "Mine" };
        Assert.True(editor.Import(ReportSerializer.SerializeTheme(own)));
        Assert.Null(editor.Error);
        Assert.True(ReportTheme.AreSame(own, editor.Theme));
        Assert.True(ReportTheme.AreSame(own, ReportSerializer.DeserializeTheme(editor.Export()!)));
    });

    [Fact]
    public void The_dialog_shows_the_themes_and_their_settings() => Sta.Run(() =>
    {
        var editor = Editor(Brand);
        var window = new ReportThemeWindow(editor) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, ShowActivated = false };
        window.Resources.MergedDictionaries.Add(new EasyBIThemeDictionary());
        window.Show();
        try
        {
            ((Expander)window.FindName("Customize")).IsExpanded = true;
            Settle();
            Assert.Equal(editor.Options.Select(o => o.Theme), All<ReportThemePreview>(window).Select(p => p.Theme));
            Assert.Contains(All<TextBox>(window), t => t.Text == "#AA1111");
            Assert.Equal(3, All<ColorEditor>(window).Count() + 1);

            editor.Selected = editor.Options[1];
            Settle();
            Assert.Contains(All<TextBox>(window), t => t.Text == editor.Palette[0].Text);
            Assert.Same(editor.Selected, ((ListBox)window.FindName("Gallery")).SelectedItem);
        }
        finally
        {
            window.Close();
        }
    });
}
