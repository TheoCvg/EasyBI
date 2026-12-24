using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf;
using EasyBI.Wpf.DragAndDrop;

namespace EasyBI.Sample.Views;

/// <summary>
/// Visuals in a screen of the application, without any editor: they are described in C#, filtered by the application's controls, and the table is
/// built by dropping fields. It also completes the tooltips and the menu of its visuals.
/// </summary>
public partial class OwnScreen : UserControl, INotifyPropertyChanged, IDropHandler
{
    private EasyBIContext? _context;
    private int _year = 2025;

    public OwnScreen(SampleScreen screen)
    {
        Screen = screen;
        Follow();
        Columns.Add(Fields.First(f => f.Name == "Region"));
        Columns.Add(Fields.First(f => f.Name == "Amount"));
        Columns.CollectionChanged += (_, _) => Changed(nameof(Table));
        FilterOnYear();
        InitializeComponent();
        DataContext = this;
        screen.PropertyChanged += (_, _) => Follow();
        screen.Session.LanguageChanged += (_, _) =>
        {
            // The captions of the fields follow the language
            for (var i = 0; i < Columns.Count; i++) Columns[i] = Fields.First(f => f.Name == Columns[i].Name);
            Changed(null);
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SampleScreen Screen { get; }

    public FilterContext Filters { get; } = new();

    public IReadOnlyList<int> Years { get; } = [2023, 2024, 2025];

    public int Year
    {
        get => _year;
        set
        {
            _year = value;
            FilterOnYear();
            Changed(nameof(Year));
        }
    }

    public VisualDefinition Regions => new()
    {
        Id = "own-regions", Title = App.Texts["RevenueByRegionAndChannel"], Model = "sales", Type = VisualType.StackedBar, Axis = [new("Region")], Legend = new("Channel"), Values = [new("Amount")],
    };

    public VisualDefinition Months => new()
    {
        Id = "own-months", Title = App.Texts["RevenueByMonth"], Model = "sales", Type = VisualType.Area, Axis = [new("Date", DateGrain.Month)], Values = [new("Amount")],
    };

    /// <summary>The table the user builds: a definition made again at each drop.</summary>
    public VisualDefinition Table => new()
    {
        Id = "own-table",
        Model = "sales",
        Type = VisualType.Table,
        Axis = [.. Columns.Where(c => !c.IsAggregated).Select(c => new FieldRef(c.Name))],
        Values = [.. Columns.Where(c => c.IsAggregated).Select(c => new MeasureRef(c.Name))],
    };

    /// <summary>The fields of the sales, as the model describes them.</summary>
    public IReadOnlyList<FieldDescriptor> Fields => [.. Screen.Context.GetModel("sales").Metadata.Fields.Where(f => f.DataType != DataType.Date)];

    public ObservableCollection<FieldDescriptor> Columns { get; } = [];

    private void FilterOnYear() => Filters.SetFilter("sales", PeriodFilters.Between("Date", new DateOnly(_year, 1, 1), new DateOnly(_year, 12, 31)));

    // --- The drops (IDropHandler) ---

    DragDropEffects IDropHandler.DragOver(DropInfo drop) =>
        drop.Item is FieldDescriptor field && Columns.All(c => c.Name != field.Name) ? DragDropEffects.Copy : DragDropEffects.None;

    void IDropHandler.Drop(DropInfo drop) => Columns.Insert(drop.Index, (FieldDescriptor)drop.Item!);

    string? IDropHandler.RefusalReason(DropInfo drop) => drop.Item is FieldDescriptor ? App.Texts["Own_AlreadyThere"] : null;

    private void OnRemoveColumn(object sender, RoutedEventArgs e) => Columns.Remove((FieldDescriptor)((FrameworkElement)sender).DataContext);

    // --- A report theme around visuals without a report, and what a client without WPF would draw ---

    private void OnThemeToggled(object sender, RoutedEventArgs e) =>
        EasyBITheme.SetReportTheme(this, ((CheckBox)sender).IsChecked == true ? Screen.Session.Backend.Catalogs.Themes[0] : null);

    private async void OnDescribe(object sender, RoutedEventArgs e)
    {
        try
        {
            var description = await VisualPipeline.DescribeAsync(Screen.Context.GetModel("sales"), Regions);
            TextWindow.Show(this, App.Texts["Own_Describe"], JsonSerializer.Serialize(description, new JsonSerializerOptions(DataSerializer.Options) { WriteIndented = true }));
        }
        catch (Exception problem)
        {
            Screen.Session.Status = problem.Message;
        }
    }

    // --- What the application adds to the visuals ---

    private void Follow()
    {
        if (_context is not null)
        {
            _context.TooltipOpening -= OnTooltipOpening;
            _context.VisualMenuOpening -= OnVisualMenuOpening;
        }
        _context = Screen.Context;
        _context.TooltipOpening += OnTooltipOpening;
        _context.VisualMenuOpening += OnVisualMenuOpening;
    }

    private static readonly IReadOnlyDictionary<string, string> Managers = new Dictionary<string, string>
    {
        ["Île-de-France"] = "Nadia", ["Nord"] = "Hugo", ["Est"] = "Inès", ["Sud"] = "Marc", ["Ouest"] = "Léa",
    };

    // A line more, which the visual does not know
    private static void OnTooltipOpening(object? sender, TooltipOpeningEventArgs e)
    {
        if (e.Visual.Id == "own-regions" && e.Content is { } content && Managers.TryGetValue(content.Title ?? "", out var manager))
            e.Content = content with { Items = [.. content.Items, new TooltipItem(App.Texts["Own_Manager"], manager)] };
    }

    // An entry of the menu, on the data the user points at
    private void OnVisualMenuOpening(object? sender, VisualMenuOpeningEventArgs e)
    {
        if (e.Interaction is not { Element: not null } point || !point.Visual.Id.StartsWith("own-", StringComparison.Ordinal)) return;
        var entry = new MenuItem { Header = App.Texts["Own_ShowSales"] };
        entry.Click += (_, _) => ShowSales(point.DataFilters);
        e.Menu.Items.Add(entry);
    }

    private void ShowSales(IReadOnlyList<FilterSpec> filters)
    {
        var window = new Window
        {
            Title = App.Texts["Own_ShowSales"],
            Owner = Window.GetWindow(this),
            Width = 700,
            Height = 500,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new VisualView
            {
                Context = Screen.Context,
                Margin = new Thickness(12),
                Definition = new VisualDefinition
                {
                    Model = "sales", Type = VisualType.Table, Axis = [new("Customer"), new("Product.Name")], Values = [new("Quantity"), new("Amount")], Filters = filters, Top = 200, Sort = new("Amount", Descending: true),
                },
            },
        };
        window.SetResourceReference(BackgroundProperty, EasyBITheme.BackgroundBrushKey);
        window.SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);
        window.Show();
    }

    private void Changed(string? property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
