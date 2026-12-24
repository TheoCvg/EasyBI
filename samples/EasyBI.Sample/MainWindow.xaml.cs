using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using EasyBI.Wpf.Renderers;
using EasyBI.Sample.Sales;
using EasyBI.Wpf;
using EasyBI.Wpf.Dashboard;
using EasyBI.Sample.Navigation;
using Microsoft.Win32;

namespace EasyBI.Sample;

public partial class MainWindow : Window
{
    private readonly ISemanticModel _memorySales;
    private readonly SwitchableModel _sales;
    private RemoteModel? _remoteSales;

    public MainWindow()
    {
        // The demo switches between data sources and times the queries; an application would add its model directly
        _memorySales = SalesData.CreateModel(SalesData.Generate());
        _sales = new SwitchableModel(_memorySales);
        _sales.RunningChanged += (_, running) => Dispatcher.BeginInvoke(() =>
        {
            if (running > 0) QueryStatus.Text = string.Format(EasyBILocalization.FormatCulture, Text("QueriesRunning"), running);
        });
        _sales.BatchCompleted += (_, batch) => Dispatcher.BeginInvoke(() =>
            QueryStatus.Text = string.Format(EasyBILocalization.FormatCulture, Text("LastRefresh"),
                batch.Queries, batch.Duration.TotalMilliseconds, batch.Slowest.TotalMilliseconds));

        // --- A model is all the WPF developer has to write; the renderers are here to switch libraries and draw the ranking ---
        Context = EasyBIContext.Create()
            .AddModel(_sales)
            .UseRenderer(new LiveCharts2Renderer())
            .UseRenderer(new OxyPlotRenderer())
            // A visual type of the application, with the renderer drawing it
            .UseRenderer(new RankingRenderer());
        // A theme of the application, offered for the reports after EasyBI's
        Context.ReportThemes = new ReportThemeCatalog().Add(new ReportTheme
        {
            Id = "sample.magazine",
            Name = new LocalizedText("Magazine", ("fr", "Magazine")),
            Colors = new() { Palette = ["#8C2F39", "#2F6690", "#C98B2B", "#4F7942", "#6B4E90"], PageBackground = "#F3EDE4", VisualBackground = "#FFFDF9", Text = "#2B2118" },
            Dark = new() { Palette = ["#D1606C", "#5B9BD0", "#C98B2B", "#6FA25F", "#9A7CC4"], PageBackground = "#17130F", VisualBackground = "#241E18", Text = "#F3EDE4" },
            Font = new() { Family = "Georgia", Size = 13 },
            Visuals = new() { Title = new() { Alignment = TextAlign.Center }, Frame = new() { CornerRadius = 0 } },
            Types = new Dictionary<string, VisualFormat> { ["Kpi"] = new() { Frame = new() { BorderColor = ThemeColors.Accent, BorderWidth = 2 } } },
        });

        // A visual whose query or renderer throws shows a short message, Retry and the details: log the failure, and
        // say what happened in the user's words when the application knows
        Context.VisualFailed += (_, e) =>
        {
            System.Diagnostics.Trace.TraceError($"Visual '{e.Visual.Title}' failed ({e.Stage}): {e.Exception}");
            if (e.Exception is TimeoutException) e.Message = Text("SalesDatabaseNotAnswering");
            else if (e.Exception is System.Net.Http.HttpRequestException) e.Message = Text("SalesServerNotAnswering");
        };

        InitializeComponent();
        // Navigation from dashboard to dashboard (Navigation folder, built on the public API): commands in the menu of a visual open
        // another report on the data the user points at
        // (created before DataContext is set: the window does not tell when its properties change)
        Navigation = new DashboardNavigation(Dashboard, Filters, LoadReport);
        Navigation.Links.Add(new ReportLink("details", App.Localized("LinkSalesDetails")) { Model = "sales" });
        Navigation.Links.Add(new ReportLink("products", App.Localized("LinkProducts")) { Model = "sales" });
        // Followed from the editor, a link opens in the dashboard
        Navigation.Navigated += (_, _) => Tabs.SelectedIndex = 0;
        Navigation.Start("overview");
        // What the editors show and allow, commands included, is described as data: the picker goes from a configuration to another
        _configurations = EditorConfigurations.All([.. Navigation.Commands, .. EditorConfigurations.Inspect]);
        ConfigurationPicker.SelectedIndex = 0;
        Context.CommandPicked += (_, e) =>
        {
            if (e.Command.Id == "sample.inspect") MessageBox.Show(this, DataSerializer.Serialize(e.Command), Text("CommandInspect"));
        };
        DataContext = this;
        // The charting libraries to choose from: not the renderer of the ranking alone
        RendererPicker.ItemsSource = Context.Renderers.Where(r => r.Capabilities.Types.Contains(VisualType.Bar)).ToArray();
        RendererPicker.SelectedItem = Context.ActiveRenderer;
        LanguagePicker.ItemsSource = App.Languages;
        LanguagePicker.SelectedItem = App.Languages.FirstOrDefault(l => l.Equals(EasyBILocalization.Culture));
        Editor.Report = DefaultDashboard();
    }

    /// <summary>The path from report to report, and the links of the visuals' menus.</summary>
    public DashboardNavigation Navigation { get; }

    // The reports the links open, by id: an application would read them from its storage
    private static ReportDefinition? LoadReport(string id) => id switch
    {
        "overview" => DefaultDashboard(),
        "details" => DetailsDashboard(),
        "products" => ProductsDashboard(),
        _ => null,
    };

    private static string Text(string key) => App.Texts[key];

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguagePicker.SelectedItem is CultureInfo culture) App.SetLanguage(culture);
    }

    public EasyBIContext Context { get; }

    /// <summary>Global filters and cross-filtering of the dashboard.</summary>
    public FilterContext Filters { get; } = new();

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && LibraryPicker.SelectedItem is ComboBoxItem { Tag: string library } && ThemePicker.SelectedItem is ComboBoxItem { Tag: string mode })
            App.SetTheme(Enum.Parse<ThemeLibrary>(library), Enum.Parse<EasyBIThemeMode>(mode));
    }

    private async void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || SourcePicker.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        SourcePicker.IsEnabled = false;
        try
        {
            if (tag == "server")
            {
                _remoteSales ??= await RemoteModel.ConnectAsync(RemoteModel.DefaultServer, App.Languages);
                _sales.Source = _remoteSales;
            }
            else
            {
                var rows = int.Parse(tag, CultureInfo.InvariantCulture);
                if (rows > 0 && !SalesDatabase.Exists(rows))
                {
                    QueryStatus.Text = string.Format(EasyBILocalization.FormatCulture, Text("GeneratingDatabase"), rows);
                    // SQLite runs synchronously even through the async API: keep the UI responsive
                    await Task.Run(() => SalesDatabase.EnsureCreatedAsync(rows));
                }
                _sales.Source = rows switch
                {
                    0 => _memorySales,
                    < 0 => new UnavailableModel(_memorySales.Metadata),
                    _ => SalesDatabase.CreateModel(rows),
                };
            }
            // Same queries, other data: the dashboard and the designer's preview query again
            Context.RefreshData(_sales.Metadata.Name);
        }
        catch (Exception ex)
        {
            QueryStatus.Text = "";
            var message = ex is System.Net.Http.HttpRequestException
                ? string.Format(EasyBILocalization.FormatCulture, Text("ServerNotRunning"), RemoteModel.DefaultServer)
                : ex.Message;
            MessageBox.Show(this, message, Text("DataSourceUnavailable"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SourcePicker.IsEnabled = true;
        }
    }

    private readonly IReadOnlyDictionary<string, EditorConfiguration> _configurations;

    private void OnConfigurationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConfigurationPicker.SelectedItem is ComboBoxItem { Tag: string key }) Context.Editor = _configurations[key];
    }

    private void OnRendererChanged(object sender, SelectionChangedEventArgs e) =>
        Context.ActiveRenderer = (IVisualRenderer?)RendererPicker.SelectedItem;

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = Text("ReportFileFilter"), FileName = Text("DefaultFileName") };
        if (dialog.ShowDialog(this) != true) return;
        var report = Dashboard.Capture() with { Title = Text("ReportTitle"), Filters = Filters.SavedFilters };
        File.WriteAllText(dialog.FileName, ReportSerializer.Serialize(report));
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Text("OpenFileFilter") };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var report = ReportSerializer.Deserialize(File.ReadAllText(dialog.FileName));
            if (Context.Validate(report) is { Count: > 0 } problems)
            {
                MessageBox.Show(this, Text("ReportIncompleteMessage") + "\n\n• " + string.Join("\n• ", problems),
                    Text("ReportIncomplete"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            // A new path starts from the opened report
            Navigation.Start(dialog.FileName, report);
            Tabs.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text("ReportUnreadable"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static VisualDefinition Heading(string key) => new()
    {
        Type = VisualType.Text,
        Text = new TextContent { Text = Text(key), FontSize = 24, IsBold = true },
    };

    // Opened from the menu of a visual, on the data the user points at
    private static ReportDefinition DetailsDashboard() => new()
    {
        Title = Text("DetailsTitle"),
        Pages =
        [
            new()
            {
                Visuals =
                [
                    Heading("DetailsTitle"),
                    new() { Title = Text("KeyIndicators"), Model = "sales", Type = VisualType.Kpi, Values = [new("Amount"), new("Margin"), new("MarginRate"), new("Count")] },
                    new() { Title = Text("RevenueByMonth"), Model = "sales", Type = VisualType.Line, Axis = [new("Date", DateGrain.Month)], Values = [new("Amount")] },
                    new()
                    {
                        Title = Text("SalesByCustomerAndProduct"),
                        Model = "sales",
                        Type = VisualType.Table,
                        Axis = [new("Customer"), new("Product.Name")],
                        Values = [new("Amount"), new("Quantity")],
                        Sort = new("Amount", Descending: true),
                        Top = 50,
                    },
                ],
            },
        ],
    };

    private static ReportDefinition ProductsDashboard() => new()
    {
        Title = Text("ProductsTitle"),
        Pages =
        [
            new()
            {
                Visuals =
                [
                    Heading("ProductsTitle"),
                    new() { Title = Text("RevenueByProduct"), Model = "sales", Type = VisualType.Bar, Axis = [new("Product.Name")], Values = [new("Amount")], Sort = new("Amount", Descending: true) },
                    new() { Title = Text("RevenueByChannel"), Model = "sales", Type = VisualType.Pie, Axis = [new("Channel")], Values = [new("Amount")] },
                    new() { Title = Text("ProductsByRegion"), Model = "sales", Type = VisualType.Matrix, Axis = [new("Product.Category")], Legend = new("Region"), Values = [new("Amount")] },
                ],
            },
        ],
    };

    // Titles and texts are user content: they are written once, in the language active at startup
    private static ReportDefinition DefaultDashboard()
    {
        VisualDefinition title = new()
        {
            Type = VisualType.Text,
            Text = new TextContent { Text = Text("DashboardTitle"), FontSize = 24, IsBold = true },
        };
        VisualDefinition kpis = new()
        {
            Title = Text("KeyIndicators"),
            Model = "sales",
            Type = VisualType.Kpi,
            Values = [new("Amount"), new("Margin"), new("MarginRate"), new("Count")],
        };
        VisualDefinition quarters = new()
        {
            Title = Text("RevenueByQuarter"),
            Model = "sales",
            Type = VisualType.Bar,
            Axis = [new("Date", DateGrain.Quarter)],
            // A combined chart: revenue in bars, margin as a line, number of sales as points on the right axis
            Values = [new("Amount"), new("Margin") { SeriesType = VisualType.Line }, new("Count") { SeriesType = VisualType.Scatter, SecondaryAxis = true }],
        };
        VisualDefinition regions = new()
        {
            Title = Text("RevenueByRegionAndChannel"),
            Model = "sales",
            Type = VisualType.Bar,
            Axis = [new("Region")],
            Legend = new("Channel"),
            Values = [new("Amount")],
            Sort = new("Region"),
        };
        VisualDefinition categories = new()
        {
            Title = Text("RevenueByCategory"),
            Model = "sales",
            Type = VisualType.Pie,
            Axis = [new("Product.Category")],
            Values = [new("Amount")],
        };
        // A matrix: categories by year, with the total of each row and each column
        VisualDefinition matrix = new()
        {
            Title = Text("RevenueByCategoryAndYear"),
            Model = "sales",
            Type = VisualType.Matrix,
            Axis = [new("Product.Category")],
            Legend = new("Date", DateGrain.Year),
            Values = [new("Amount")],
        };
        // A visual type of the application (RankingRenderer)
        VisualDefinition topProducts = new()
        {
            Title = Text("TopProducts"),
            Model = "sales",
            Type = RankingRenderer.Ranking,
            Axis = [new("Product.Name")],
            Values = [new("Amount")],
            Top = 8,
            Sort = new("Amount", Descending: true),
        };
        VisualDefinition note = new()
        {
            Type = VisualType.Text,
            Text = new TextContent { Text = Text("DashboardNote"), FontSize = 14 },
        };
        // The demo's sales end in 2025: the last full year, and how it changed since the year before
        VisualDefinition lastYear = new()
        {
            Title = Text("LastYearComparison"),
            Model = "sales",
            Type = VisualType.Kpi,
            Values = [new("Amount"), new("Amount") { Time = MeasureTime.PercentChangeFromPreviousYear }],
            Filters = [PeriodFilters.Between("Date", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31))],
        };

        // Variables, written as formulas: a number of customers, a slider on the dashboard, and the set of the best
        // customers by revenue it gives
        ReportVariable customerCount = new() { Name = Text("CustomerCount"), Model = "sales", Formula = "10 BETWEEN 3 AND 25", Format = "N0" };
        ReportVariable topCustomers = new()
        {
            Name = Text("TopCustomersSet"),
            Model = "sales",
            Formula = $"SELECT TOP [@{customerCount.Name}] [Customer] ORDER BY [Amount] DESC",
        };
        var shownCount = "{" + customerCount.Name + "}";
        VisualDefinition countControl = new() { Type = VisualType.Variable, Variable = customerCount.Name };
        VisualDefinition customers = new()
        {
            Title = string.Format(CultureInfo.InvariantCulture, Text("TopCustomersChart"), shownCount),
            Model = "sales",
            Type = VisualType.Bar,
            Axis = [new("Customer")],
            Values = [new("Amount")],
            Sort = new("Amount", Descending: true),
            TopVariable = customerCount.Name,
        };
        // The set's customers on one side, all the others on the other
        VisualDefinition customerShare = new()
        {
            Title = string.Format(CultureInfo.InvariantCulture, Text("TopCustomersShare"), shownCount),
            Model = "sales",
            Type = VisualType.Donut,
            Axis = [new("Customer") { Set = topCustomers.Name }],
            Values = [new("Amount")],
        };
        VisualDefinition customerList = new() { Type = VisualType.Variable, Variable = topCustomers.Name };

        return new ReportDefinition
        {
            Title = Text("ReportTitle"),
            Variables = [customerCount, topCustomers],
            Pages =
            [
                new()
                {
                    Visuals = [title, kpis, quarters, regions, categories, topProducts, lastYear, matrix, note, countControl, customers, customerShare, customerList],
                    Layout = new PageLayout
                    {
                        Bands =
                        [
                            new BandLayout
                            {
                                Items =
                                [
                                    new LayoutNode { VisualId = title.Id, RowSpan = 1 },
                                    new LayoutNode { VisualId = kpis.Id, RowSpan = 2 },
                                    LayoutNode.Row(LayoutNode.Item(quarters.Id), LayoutNode.Item(regions.Id)),
                                    new LayoutNode { VisualId = matrix.Id, RowSpan = 2 },
                                ],
                            },
                            new BandLayout
                            {
                                Mode = BandMode.Scroll,
                                Items = [LayoutNode.Item(categories.Id), LayoutNode.Item(topProducts.Id), LayoutNode.Item(lastYear.Id), new LayoutNode { VisualId = note.Id, Width = 360 }],
                            },
                            new BandLayout
                            {
                                Items =
                                [
                                    LayoutNode.Row(
                                        LayoutNode.Column(new LayoutNode { VisualId = countControl.Id, RowSpan = 1 }, LayoutNode.Item(customerList.Id)) with { ColumnSpan = 3 },
                                        new LayoutNode { VisualId = customers.Id, RowSpan = 4 },
                                        LayoutNode.Item(customerShare.Id)),
                                ],
                            },
                        ],
                    },
                },
            ],
        };
    }
}
