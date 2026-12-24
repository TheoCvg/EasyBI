using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using EasyBI.Sample.Backend;
using EasyBI.Sample.Views;
using EasyBI.Wpf;

namespace EasyBI.Sample;

/// <summary>The menu of the demos and what applies to all of them: where the data is, the charting library, the look and the language.</summary>
public partial class MainWindow : Window
{
    private readonly IReadOnlyList<DemoPage> _pages = DemoPage.CreateAll();
    private readonly Dictionary<string, FrameworkElement> _views = [];
    private bool _isSettingPickers;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        LanguagePicker.ItemsSource = App.Languages;
        LanguagePicker.SelectedItem = App.Languages.FirstOrDefault(l => l.Equals(EasyBILocalization.Culture));
        var pages = new ListCollectionView((System.Collections.IList)_pages);
        pages.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DemoPage.Group)));
        Menu.ItemsSource = pages;
        // The titles of the groups are texts too
        App.Texts.PropertyChanged += (_, _) => pages.Refresh();
        Session.CommandPicked += OnCommandPicked;
        Menu.SelectedIndex = 0;
        if (Program.Server is not null) Loaded += (_, _) => ModePicker.SelectedIndex = 1;
    }

    public SampleSession Session { get; } = new();

    // The server started for the demo stops with it
    protected override async void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        await Session.Backend.DisposeAsync();
    }

    private async void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Menu.SelectedItem is not DemoPage page) return;
        // The reports share an editor
        var key = page.Report is null ? page.Id : nameof(ReportView);
        if (!_views.TryGetValue(key, out var view)) _views[key] = view = page.CreateView(Session);
        if (Page.Content != view) Page.Content = view;
        if (view is ReportView reports && page.Report is { } report) await reports.ShowAsync(report.Id);
    }

    // --- Local, or client-server ---

    private async void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _isSettingPickers) return;
        var isRemote = ModePicker.SelectedIndex == 1;
        await RunAsync(isRemote ? App.Texts["ServerStarting"] : "", () => isRemote ? Session.UseServerAsync(Program.Server) : Session.UseLocalAsync());
    }

    private async void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _isSettingPickers || SourcePicker.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var source = Enum.Parse<SalesSource>(tag);
        await RunAsync(source is SalesSource.Database1M or SalesSource.Database5M ? App.Texts["PreparingDatabase"] : "", () => Session.UseSalesAsync(source));
    }

    private async void OnAddSales(object sender, RoutedEventArgs e) => await RunAsync("", () => Session.AddSalesAsync(2000));

    // The pickers wait for each other: two changes at once would not know which one wins
    private async Task RunAsync(string status, Func<Task> action)
    {
        ModePicker.IsEnabled = SourcePicker.IsEnabled = AddSalesButton.IsEnabled = false;
        Session.Status = status;
        try
        {
            await action();
            if (Session.Status == status) Session.Status = "";
        }
        catch (Exception e)
        {
            Session.Status = "";
            MessageBox.Show(this, e.Message, App.Texts["DataSourceUnavailable"], MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        // Where things are, whether it went well or not
        SetPicker(ModePicker, Session.IsRemote ? 1 : 0);
        SetPicker(SourcePicker, (int)Session.Backend.Sales);
        ModePicker.IsEnabled = SourcePicker.IsEnabled = true;
        AddSalesButton.IsEnabled = Session.Backend.Sales == SalesSource.Memory;
    }

    private void SetPicker(ComboBox picker, int index)
    {
        _isSettingPickers = true;
        picker.SelectedIndex = index;
        _isSettingPickers = false;
    }

    // --- The commands of the application, described in the configuration of the editor (EditorConfigurations) ---

    private void OnCommandPicked(object? sender, CommandPickedEventArgs e)
    {
        if (e.Command.Id == EditorConfigurations.Inspect)
            MessageBox.Show(this, DataSerializer.Serialize(e.Command), App.Texts["CommandInspect"]);
        // A link followed from a report opens in the dashboard, whose navigation knows the way back
        else if (e.Command.Interaction is { } interaction && Page.Content is not DashboardScreen
            && EditorConfigurations.Links.FirstOrDefault(l => l.Command.Id == e.Command.Id) is { } link)
        {
            Menu.SelectedItem = _pages.First(p => p.Id == "dashboard");
            ((DashboardScreen)_views["dashboard"]).Follow(link, interaction);
        }
    }

    // --- The look and the language ---

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && LibraryPicker.SelectedItem is ComboBoxItem { Tag: string library } && ThemePicker.SelectedItem is ComboBoxItem { Tag: string mode })
            App.SetTheme(Enum.Parse<ThemeLibrary>(library), Enum.Parse<EasyBIThemeMode>(mode));
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguagePicker.SelectedItem is CultureInfo culture) App.SetLanguage(culture);
    }
}
