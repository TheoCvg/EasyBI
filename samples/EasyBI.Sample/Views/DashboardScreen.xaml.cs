using System.ComponentModel;
using System.Windows.Controls;
using EasyBI.Sample.Navigation;
using EasyBI.Sample.Reports;
using EasyBI.Wpf;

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

    public DashboardScreen(SampleSession session)
    {
        Session = session;
        InitializeComponent();
        Navigation = new DashboardNavigation(Dashboard, Filters, id => _reports.GetValueOrDefault(id));
        foreach (var link in EditorConfigurations.Links) Navigation.Links.Add(link);
        DataContext = this;
        session.PropertyChanged += OnSessionChanged;
        _loading = LoadAsync();
    }

    public SampleSession Session { get; }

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

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SampleSession.Context)) _loading = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            foreach (var id in DemoReports.Linked.Prepend("overview"))
                if (await Session.Backend.GetReportAsync(id, EasyBILocalization.UICulture) is { } report) _reports[id] = report;
            Navigation.Start("overview");
        }
        catch (Exception e)
        {
            Session.Status = e.Message;
        }
    }
}
