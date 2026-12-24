using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using EasyBI.Sample.Navigation;
using EasyBI.Sample.Reports;
using EasyBI.Wpf;
using EasyBI.Wpf.Dashboard;

namespace EasyBI.Sample.Views;

/// <summary>
/// A dashboard in a screen of the application, without the report editor, and the navigation from report to report: the menu of a visual (right
/// click) opens another report on the data the user points at.
/// </summary>
public partial class DashboardScreen : UserControl
{
    // The reports the links can open, read beforehand: following a link does not wait
    private readonly Dictionary<string, ReportDefinition> _reports = [];
    private Task _loading;
    private int _requests;
    private string? _opened;

    public DashboardScreen(SampleScreen screen)
    {
        Screen = screen;
        InitializeComponent();
        Navigation = new DashboardNavigation(Dashboard, Filters, id => _reports.GetValueOrDefault(id));
        foreach (var link in EditorConfigurations.Links) Navigation.Links.Add(link);
        DataContext = this;
        screen.PropertyChanged += (_, _) => _loading = LoadAsync();
        // The texts of the reports are content: they come in the new language unless the user changed the dashboard
        screen.Session.LanguageChanged += (_, _) =>
        {
            if (Navigation.History.Path.Count <= 1 && Captured() == _opened) _loading = LoadAsync();
        };
        _loading = LoadAsync();
    }

    public SampleScreen Screen { get; }

    /// <summary>The path from report to report.</summary>
    public DashboardNavigation Navigation { get; }

    /// <summary>The filters of the bar and the selections in the visuals.</summary>
    public FilterContext Filters { get; } = new();

    /// <summary>Follows a link picked elsewhere, once the reports are there.</summary>
    public async void Follow(ReportLink link, InteractionContext interaction)
    {
        await _loading;
        Navigation.Follow(link, interaction);
    }

    private string Captured() => ReportSerializer.Serialize(Dashboard.Capture());

    private void OnItemRemoving(object? sender, ItemRemovingEventArgs e) =>
        e.Cancel = MessageBox.Show(Window.GetWindow(this)!, App.Texts["ConfirmRemove"], "EasyBI", MessageBoxButton.YesNo) != MessageBoxResult.Yes;

    private void OnShowVisual(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DashboardItem { Visual: { } visual })
            TextWindow.Show(this, visual.Title, JsonSerializer.Serialize(visual, ReportSerializer.Options));
    }

    private async Task LoadAsync()
    {
        var request = ++_requests;
        try
        {
            foreach (var id in DemoReports.Linked.Prepend("overview"))
            {
                var report = await Screen.Session.Backend.GetReportAsync(id, EasyBILocalization.UICulture);
                if (request != _requests) return;
                if (report is not null) _reports[id] = report;
            }
            Navigation.Start("overview");
            _opened = Captured();
        }
        catch (Exception e)
        {
            if (request == _requests) Screen.Session.Status = e.Message;
        }
    }
}
