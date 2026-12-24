using System.ComponentModel;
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
        Group();
        // The titles of the groups are texts too
        App.Texts.PropertyChanged += (_, _) => Group();
        Session.PropertyChanged += OnSessionChanged;
        Listen(Session.Context);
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

    private void Group()
    {
        var selected = Menu.SelectedItem;
        var view = new ListCollectionView((System.Collections.IList)_pages);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DemoPage.Group)));
        Menu.ItemsSource = view;
        Menu.SelectedItem = selected;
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
        Session.Status = isRemote ? App.Texts["ServerStarting"] : "";
        if (!await RunAsync(() => isRemote ? Session.UseServerAsync(Program.Server) : Session.UseLocalAsync()))
            SetPicker(ModePicker, Session.IsRemote ? 1 : 0);
        else
            SetPicker(SourcePicker, 0);
    }

    private async void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _isSettingPickers || SourcePicker.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var source = Enum.Parse<SalesSource>(tag);
        if (source is SalesSource.Database1M or SalesSource.Database5M) Session.Status = App.Texts["PreparingDatabase"];
        await RunAsync(() => Session.UseSalesAsync(source));
    }

    private async void OnAddSales(object sender, RoutedEventArgs e) => await RunAsync(() => Session.AddSalesAsync(2000));

    // The pickers wait for each other: two changes at once would not know which one wins
    private async Task<bool> RunAsync(Func<Task> action)
    {
        foreach (var control in new Control[] { ModePicker, SourcePicker, AddSalesButton }) control.IsEnabled = false;
        try
        {
            await action();
            return true;
        }
        catch (Exception e)
        {
            Session.Status = "";
            MessageBox.Show(this, e.Message, App.Texts["DataSourceUnavailable"], MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        finally
        {
            foreach (var control in new Control[] { ModePicker, SourcePicker, AddSalesButton }) control.IsEnabled = true;
        }
    }

    private void SetPicker(ComboBox picker, int index)
    {
        _isSettingPickers = true;
        picker.SelectedIndex = index;
        _isSettingPickers = false;
    }

    private EasyBIContext? _listened;

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SampleSession.Context)) Listen(Session.Context);
    }

    // --- The commands of the application, described in the configuration of the editor (EditorConfigurations) ---

    private void Listen(EasyBIContext context)
    {
        if (_listened is not null) _listened.CommandPicked -= OnCommandPicked;
        _listened = context;
        context.CommandPicked += OnCommandPicked;
    }

    private void OnCommandPicked(object? sender, CommandPickedEventArgs e)
    {
        if (e.Command.Id == EditorConfigurations.Inspect)
            MessageBox.Show(this, DataSerializer.Serialize(e.Command), App.Texts["CommandInspect"]);
        // A link followed from a report opens in the dashboard, whose navigation knows the way back
        else if (e.Command.Interaction is { } interaction && Page.Content is not DashboardScreen
            && EditorConfigurations.Links.FirstOrDefault(l => l.Command.Id == e.Command.Id) is { } link)
        {
            var page = _pages.First(p => p.Id == "dashboard");
            var isNew = !_views.ContainsKey(page.Id);
            Menu.SelectedItem = page;
            // One already open followed the link itself, as it listens to the same context
            if (isNew) ((DashboardScreen)_views[page.Id]).Follow(link, interaction);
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
