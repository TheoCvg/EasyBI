using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyBI.Tests;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Renderers;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.WPF;
using OxyPlot.Wpf;

namespace EasyBI.Wpf.Tests;

/// <summary>The cards of the Format tab, and what they change on the visual.</summary>
public class FormatPaneTests
{
    private sealed record Sale(string Region, string Channel, double Amount, double Cost);

    private static readonly Sale[] Sales = [new("North", "Web", 12000, 4000), new("South", "Shop", 14000, 5000), new("East", "Web", 7000, 2000)];

    private static DesignerContext Designer(IVisualRenderer? renderer = null, IEnumerable<Sale>? sales = null)
    {
        var context = EasyBIContext.Create().AddModel(SemanticModel.For(sales ?? Sales, "sales")
            .Column(s => s.Region, "Region").Column(s => s.Channel, "Channel").Column(s => s.Amount, "Amount").Column(s => s.Cost, "Cost"));
        if (renderer is not null) context.UseRenderer(renderer);
        var designer = new DesignerContext(context);
        designer.Load(new VisualDefinition { Model = "sales", Title = "Sales", Axis = [new("Region")], Values = [new("Amount")] });
        return designer;
    }

    private static DesignerPropertySection Card(DesignerContext designer, string key) => designer.Properties.Single(s => s.Key == key);

    [Fact]
    public void A_setting_changes_the_look_of_the_visual_and_is_undone()
    {
        var designer = Designer();
        Card(designer, DesignerPropertySections.Title)["Subtitle"]!.Value = "In euros";
        Card(designer, DesignerPropertySections.YAxis)["ShowAxis"]!.Value = false;

        Assert.Equal("In euros", designer.Visual!.Format!.Title!.Subtitle);
        Assert.True(designer.Visual.Format.YAxis!.IsHidden);

        designer.Undo();
        Assert.Null(designer.Visual!.Format!.YAxis);
        Assert.Equal(true, Card(designer, DesignerPropertySections.YAxis)["ShowAxis"]!.Value);
        designer.Undo();
        Assert.Null(designer.Visual!.Format);
    }

    [Fact]
    public void A_card_gives_its_settings_their_default_values_back_in_one_change()
    {
        var designer = Designer();
        var axis = Card(designer, DesignerPropertySections.YAxis);
        Assert.False(axis.CanReset);
        axis["Minimum"]!.Value = 10d;
        axis["AxisTitle"]!.Value = "Euros";
        Assert.True(axis.CanReset);

        axis.ResetCommand.Execute(null);
        Assert.Null(designer.Visual!.Format);
        Assert.False(axis.CanReset);

        designer.Undo();
        Assert.Equal((10d, "Euros"), (designer.Visual!.Format!.YAxis!.Minimum, designer.Visual.Format.YAxis.Title));
    }

    [Fact]
    public void Resetting_the_title_keeps_its_texts()
    {
        var designer = Designer();
        var title = Card(designer, DesignerPropertySections.Title);
        title["Subtitle"]!.Value = "In euros";
        title["TitleSize"]!.Value = 30d;

        title.ResetCommand.Execute(null);

        Assert.Equal("Sales", designer.Visual!.Title);
        Assert.Equal(new TitleFormat { Subtitle = "In euros" }, designer.Visual.Format!.Title);
    }

    [Fact]
    public void Resetting_the_visual_removes_its_top_in_one_change()
    {
        var designer = Designer();
        designer.Top = 5;

        Card(designer, DesignerPropertySections.Visual).ResetCommand.Execute(null);
        Assert.Null(designer.Visual!.Top);
        designer.Undo();
        Assert.Equal(5, designer.Visual!.Top);
    }

    [Fact]
    public void A_search_shows_the_matching_settings_and_gives_the_cards_their_folding_back()
    {
        var designer = Designer();
        var axis = Card(designer, DesignerPropertySections.YAxis);
        Assert.False(axis.IsExpanded);

        designer.FormatSearch = "minimum";
        Assert.Equal([DesignerPropertySections.YAxis], designer.Properties.Where(s => s.IsShown).Select(s => s.Key));
        Assert.True(axis.IsExpanded);
        Assert.Equal(["Minimum"], axis.Properties.Where(p => p is { IsFound: true, IsAvailable: true }).Select(p => p.Key));

        // The name of a card finds all of it, also once another field rebuilt the cards
        designer.FormatSearch = "value axis";
        designer.SelectedItem = designer.Values[0];
        axis = Card(designer, DesignerPropertySections.YAxis);
        Assert.True(axis.IsExpanded);
        Assert.All(axis.Properties, p => Assert.True(p.IsFound));

        designer.FormatSearch = "nothing like this";
        Assert.False(designer.HasFormatResults);

        designer.FormatSearch = "";
        Assert.False(axis.IsExpanded);
        Assert.True(designer.HasFormatResults);
    }

    [Fact]
    public void What_the_renderer_does_not_draw_is_greyed()
    {
        var axis = Card(Designer(new FakeRenderer("plain", VisualType.Bar)), DesignerPropertySections.YAxis);
        Assert.False(axis["GridLines"]!.IsEnabled);
        Assert.NotNull(axis["GridLines"]!.Hint);

        Assert.True(Card(Designer(new LiveCharts2Renderer()), DesignerPropertySections.YAxis)["GridLines"]!.IsEnabled);
    }

    [Fact]
    public void The_cards_are_those_of_the_type()
    {
        var designer = Designer();
        designer.SelectedType = VisualType.Pie;
        string[] pie = [.. designer.Properties.Select(s => s.Key)];
        Assert.DoesNotContain(DesignerPropertySections.YAxis, pie);
        Assert.Contains(DesignerPropertySections.Colors, pie);

        designer.SelectedType = VisualType.Table;
        Assert.DoesNotContain(DesignerPropertySections.DataLabels, designer.Properties.Select(s => s.Key));
        Assert.Contains(DesignerPropertySections.Frame, designer.Properties.Select(s => s.Key));
    }

    [Fact]
    public void A_number_format_is_a_preset_or_a_code()
    {
        var designer = Designer();
        var axis = Card(designer, DesignerPropertySections.YAxis);
        axis["NumberFormat"]!.Value = "#,##0";
        Assert.False(axis["NumberFormatCode"]!.IsAvailable);

        // The preset is the text to start from
        axis["NumberFormat"]!.Value = "custom";
        Assert.True(axis["NumberFormatCode"]!.IsAvailable);
        Assert.Equal("#,##0", axis["NumberFormatCode"]!.Value);
        axis["NumberFormatCode"]!.Value = "0.000";
        Assert.Equal("0.000", designer.Visual!.Format!.YAxis!.NumberFormat);
        Assert.Equal("custom", axis["NumberFormat"]!.Value);

        axis["NumberFormat"]!.Value = null;
        Assert.Null(designer.Visual!.Format);
        Assert.False(axis["NumberFormatCode"]!.IsAvailable);
    }

    [Fact]
    public async Task The_colors_are_those_of_the_series_and_categories_of_the_visual()
    {
        var designer = Designer();
        DataColorsSettings Colors() => (DataColorsSettings)Card(designer, DesignerPropertySections.Colors).Properties[0].Value!;
        var colors = Colors();
        await colors.Loaded;
        Assert.Equal(["Amount", "East", "North", "South"], colors.Items.Select(i => i.Label));

        var north = colors.Items[2].Color;
        north.Selected = north.Options.Single(o => o.Value == ThemeColors.Series(3));
        Assert.Equal([new DataColor("Region", "series3") { Value = "North" }], designer.Visual!.Format!.Colors!);
        Assert.Same(colors, Colors()); // the list stays while the fields do

        designer.Undo();
        Assert.Null(colors.Items[2].Color.Value);

        designer.Drop(designer.Fields.Single(f => f.Name == "Channel"), Shelf.Legend);
        await Colors().Loaded;
        Assert.Equal(["Shop", "Web"], Colors().Items.Select(i => i.Label));
    }

    [Fact]
    public async Task Among_many_values_the_first_ones_and_the_colored_ones_are_listed()
    {
        var designer = Designer(sales: Enumerable.Range(0, 100).Select(i => new Sale($"R{i:00}", "Web", i, i)));
        designer.Load(designer.Visual! with { Format = new() { Colors = [new("Region", "accent") { Value = "R90" }] } });
        var colors = (DataColorsSettings)Card(designer, DesignerPropertySections.Colors).Properties[0].Value!;
        await colors.Loaded;

        Assert.Equal(1 + DataColorsSettings.ListedValues + 1, colors.Items.Count);
        Assert.Equal("accent", colors.Items.Single(i => i.Label == "R90").Color.Value);

        colors.NewValue = colors.OtherValues.Single(v => v.Label == "R50");
        Assert.Equal("R50", colors.Items.Last().Label);
        Assert.DoesNotContain(colors.OtherValues, v => v.Label == "R50");
    }

    [Fact]
    public async Task The_colors_follow_the_visual_when_the_cards_come_back()
    {
        var designer = Designer(sales: Enumerable.Range(0, 100).Select(i => new Sale($"R{i:00}", "Web", i, i)));
        DataColorsSettings Colors() => (DataColorsSettings)Card(designer, DesignerPropertySections.Colors).Properties[0].Value!;
        await Colors().Loaded;
        designer.SetColor("Amount", null, null, "error");
        designer.SetColor("Region", "R90", null, "accent"); // not listed until then
        Assert.Equal("accent", Colors().Items.Single(i => i.Label == "R90").Color.Value);

        designer.SelectedType = VisualType.Table;
        designer.Undo();

        Assert.Equal("error", Colors().Items[0].Color.Value);
    }

    [Fact]
    public void A_code_being_typed_belongs_to_its_visual_and_ends_with_a_reset()
    {
        var designer = Designer();
        var axis = Card(designer, DesignerPropertySections.YAxis);
        axis["NumberFormat"]!.Value = "custom";
        axis["NumberFormatCode"]!.Value = "0.000";
        axis.ResetCommand.Execute(null);
        Assert.Null(axis["NumberFormat"]!.Value);

        axis["NumberFormat"]!.Value = "custom";
        designer.Load(designer.Visual! with { Id = "other", Format = new() { YAxis = new() { NumberFormat = "#,##0" } } });
        axis = Card(designer, DesignerPropertySections.YAxis);
        Assert.Equal("#,##0", axis["NumberFormat"]!.Value);

        // Typing goes through a preset: the box stays
        designer.Load(designer.Visual! with { Format = new() { YAxis = new() { NumberFormat = "0.0% x" } } });
        axis = Card(designer, DesignerPropertySections.YAxis);
        axis["NumberFormatCode"]!.Value = "0.0%";
        Assert.True(axis["NumberFormatCode"]!.IsAvailable);
    }

    [Fact]
    public void A_search_without_result_finds_a_card_that_comes_with_another_type()
    {
        var designer = Designer();
        designer.FormatSearch = "target";
        Assert.False(designer.HasFormatResults);
        var notified = false;
        designer.PropertyChanged += (_, e) => notified |= e.PropertyName == nameof(DesignerContext.HasFormatResults);

        designer.SelectedType = VisualType.Gauge;

        Assert.True(notified && designer.HasFormatResults);
    }

    [Fact]
    public void A_frame_follows_the_theme_of_the_application() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create();
        context.Theme = BiTheme.Default with { Palette = ["#FF0000"] };
        var frame = new VisualFrame { Context = context, Format = new() { Background = ThemeColors.Series(1) } };
        Assert.Equal(System.Windows.Media.Colors.Red, ((SolidColorBrush)frame.Background).Color);

        context.Theme = BiTheme.Default with { Palette = ["#0000FF"] };
        Assert.Equal(System.Windows.Media.Colors.Blue, ((SolidColorBrush)frame.Background).Color);
    });

    private static void Shown(FrameworkElement element, Action test)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new Window { Content = element, Width = 500, Height = 350, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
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

    private static void Until(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "Not reached in time");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(10);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var below in Descendants<T>(child)) yield return below;
        }
    }

    [Fact]
    public void A_view_shows_the_title_the_subtitle_and_the_frame() => Sta.Run(() =>
    {
        var designer = Designer(new LiveCharts2Renderer());
        // A name of color is no #RRGGBB: the chart is drawn all the same
        var view = new VisualView
        {
            Context = designer.Context,
            Definition = designer.Visual! with { Format = new() { Title = new() { Subtitle = "In euros", FontSize = 22, Alignment = TextAlign.Center, Color = "#112233" }, Frame = new() { Background = "White" } } },
        };
        Shown(view, () =>
        {
            Until(() => view.Failure is not null || Descendants<CartesianChart>(view).Any());
            Assert.Null(view.Failure);
            var texts = Descendants<TextBlock>(view).ToList();
            var title = texts.Single(t => t.Text == "Sales");
            Assert.Equal((22d, TextAlignment.Center, Color.FromRgb(0x11, 0x22, 0x33)), (title.FontSize, title.TextAlignment, ((SolidColorBrush)title.Foreground).Color));
            Assert.Contains(texts, t => t.Text == "In euros");
            Assert.Equal(Colors.White, ((SolidColorBrush)Descendants<VisualFrame>(view).Single().Background).Color);

            view.ShowFrame = false;
            Assert.Empty(Descendants<VisualFrame>(view));
        });
    });

    [Fact]
    public void The_title_of_a_variable_follows_the_theme_and_leaves_its_editor_in_place() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create();
        context.Theme = BiTheme.Default with { Palette = ["#FF0000"] };
        var view = new VisualView
        {
            Context = context,
            Definition = new() { Type = VisualType.Variable, Variable = "Rate", Title = "Rate", Format = new() { Title = new() { Color = ThemeColors.Series(1) } } },
        };
        Color? TitleColor() => (Descendants<TextBlock>(view).FirstOrDefault(t => t.Text == "Rate" && t.FontSize == 15)?.Foreground as SolidColorBrush)?.Color;
        Shown(view, () =>
        {
            Until(() => TitleColor() == Colors.Red);
            var editor = Descendants<VariableView>(view).Single();

            context.Theme = BiTheme.Default with { Palette = ["#0000FF"] };

            Until(() => TitleColor() == Colors.Blue);
            Assert.Same(editor, Descendants<VariableView>(view).Single());
        });
    });

    [Fact]
    public void The_total_of_a_LiveCharts2_waterfall_is_filled() => Sta.Run(() =>
    {
        var chart = Charts.Describe(new VisualDefinition { Type = VisualType.Waterfall, Axis = [new("Region")], Values = [new("Amount")] }, Charts.Keys("North", "South"), new Charts.Measure([100, 50]));
        var view = new LiveCharts2Renderer().Draw(chart, BiTheme.Default with { Palette = ["#0000FF"] });
        Shown(view, () =>
        {
            // Once the animation is over: the bar was filled during it
            var settled = DateTime.UtcNow.AddSeconds(2);
            Until(() => DateTime.UtcNow > settled);
            Assert.True(BluePixels(view) > 2000); // its outline alone is a few hundred
        });
    });

    private static int BluePixels(FrameworkElement view)
    {
        var bitmap = new RenderTargetBitmap(500, 350, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var pixels = new byte[500 * 350 * 4];
        bitmap.CopyPixels(pixels, 500 * 4, 0);
        return Enumerable.Range(0, 500 * 350).Count(i => pixels[i * 4] > 200 && pixels[i * 4 + 1] < 60 && pixels[i * 4 + 2] < 60 && pixels[i * 4 + 3] > 200);
    }

    [Fact]
    public void Labels_do_not_turn_an_axis_over_when_its_minimum_is_above_the_values() => Sta.Run(() =>
    {
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(Formatted(new() { YAxis = new() { Minimum = 5000 }, DataLabels = new() { IsShown = true } }));

        var y = (Axis)view.YAxes.First();
        Assert.False(y.MinLimit >= y.MaxLimit);
    });

    [Theory]
    [InlineData("Pie")]
    [InlineData("Waterfall")]
    public void Both_renderers_write_the_labels_of_other_charts(string type) => Sta.Run(() =>
    {
        var chart = Charts.Describe(
            new VisualDefinition { Type = new(type), Axis = [new("Region")], Values = [new("Amount")], Format = new() { DataLabels = new() { IsShown = true, NumberFormat = "#,##0,K" } } },
            Charts.Keys("North", "South"), new Charts.Measure([1000, 2000]));

        var live = new LiveCharts2Renderer().Draw(chart);
        var series = live is PieChart pie ? pie.Series : ((CartesianChart)live).Series;
        Assert.Contains(series, s => s.DataLabelsPaint is LiveChartsCore.SkiaSharpView.Painting.SolidColorPaint);
        var model = ((PlotView)new OxyPlotRenderer().Draw(chart)).Model;
        if (type == "Waterfall") Assert.Equal(["1K", "2K", "3K"], model.Annotations.OfType<global::OxyPlot.Annotations.TextAnnotation>().Select(a => a.Text));
    });

    [Fact]
    public void A_frame_replaces_the_look_of_its_element_and_gives_it_back() => Sta.Run(() =>
    {
        var frame = new VisualFrame { Background = Brushes.Red, CornerRadius = new(3), BorderThickness = new(0) };
        frame.Format = new() { Background = "#00FF00", BorderColor = "#0000FF", CornerRadius = 12 };
        Assert.Equal(Colors.Lime, ((SolidColorBrush)frame.Background).Color);
        Assert.Equal((new CornerRadius(12), new Thickness(1)), (frame.CornerRadius, frame.BorderThickness));

        frame.Format = new() { Background = "not a color" };
        Assert.Same(Brushes.Red, frame.Background);
        frame.Format = null;
        Assert.Equal((new CornerRadius(3), new Thickness(0)), (frame.CornerRadius, frame.BorderThickness));
    });

    private static VisualDescription Formatted(VisualFormat format) => Charts.Describe(
        new VisualDefinition { Type = VisualType.Bar, Axis = [new("Region")], Values = [new("Amount")], Format = format },
        Charts.Keys("North", "South"), new Charts.Measure([1000, 2000]));

    private static readonly VisualFormat Look = new()
    {
        YAxis = new() { Minimum = 500, Maximum = 5000, ShowGridLines = false },
        XAxis = new() { IsHidden = true },
        DataLabels = new() { IsShown = true, NumberFormat = "#,##0,K" },
        Colors = [new("Amount", "#112233")],
    };

    [Fact]
    public void LiveCharts2_draws_the_axes_the_labels_and_the_colors() => Sta.Run(() =>
    {
        var view = (CartesianChart)new LiveCharts2Renderer().Draw(Formatted(Look));

        var y = (Axis)view.YAxes.First();
        Assert.Equal((500d, 5000d), (y.MinLimit, y.MaxLimit));
        Assert.Null(y.SeparatorsPaint);
        Assert.Null(((Axis)view.XAxes.First()).LabelsPaint);
        Assert.NotNull(view.Series.First().DataLabelsPaint);
        Assert.IsNotType<LiveChartsCore.SkiaSharpView.Painting.SolidColorPaint>(((CartesianChart)new LiveCharts2Renderer().Draw(Formatted(new()))).Series.First().DataLabelsPaint);
    });

    [Fact]
    public void OxyPlot_draws_the_axes_the_labels_and_the_colors() => Sta.Run(() =>
    {
        var model = ((PlotView)new OxyPlotRenderer().Draw(Formatted(Look))).Model;

        var y = model.Axes.OfType<global::OxyPlot.Axes.LinearAxis>().Single(a => a.Position == global::OxyPlot.Axes.AxisPosition.Left);
        Assert.Equal((500d, 5000d, global::OxyPlot.LineStyle.None), (y.Minimum, y.Maximum, y.MajorGridlineStyle));
        Assert.Equal(["1K", "2K"], model.Annotations.OfType<global::OxyPlot.Annotations.TextAnnotation>().Select(a => a.Text));
        Assert.Equal(global::OxyPlot.OxyColor.FromRgb(0x11, 0x22, 0x33), model.Series.Cast<global::OxyPlot.Series.BarSeries>().Single().FillColor);
    });
}
