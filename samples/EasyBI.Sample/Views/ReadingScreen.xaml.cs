using System.Windows.Controls;

namespace EasyBI.Sample.Views;

/// <summary>A report for its readers: pages, filters and selections, and nothing to change it.</summary>
public partial class ReadingScreen : UserControl
{
    private readonly SampleScreen _screen;
    private int _requests;

    public ReadingScreen(SampleScreen screen)
    {
        _screen = screen;
        DataContext = screen;
        InitializeComponent();
        screen.PropertyChanged += (_, _) => Load();
        screen.Session.LanguageChanged += (_, _) => Load();
        Load();
    }

    private async void Load()
    {
        var request = ++_requests;
        try
        {
            var report = await _screen.Session.Backend.GetReportAsync("filters", EasyBILocalization.UICulture);
            if (request == _requests && report is not null) Editor.Report = report with { };
        }
        catch (Exception e)
        {
            if (request == _requests) _screen.Session.Status = e.Message;
        }
    }
}
