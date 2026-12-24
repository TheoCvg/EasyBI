using System.ComponentModel;
using System.Windows;
using EasyBI.Sample.Reports;
using EasyBI.Sample.Views;

namespace EasyBI.Sample;

/// <summary>An entry of the menu of the demo.</summary>
public sealed class DemoPage : INotifyPropertyChanged
{
    private readonly LocalizedText _title;
    private readonly LocalizedText _description;
    private readonly LocalizedText _group;

    private DemoPage(string id, LocalizedText group, LocalizedText title, LocalizedText description, Func<SampleSession, FrameworkElement> view)
    {
        (Id, _group, _title, _description, CreateView) = (id, group, title, description, view);
        App.Texts.PropertyChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; }

    /// <summary>The report it shows in the report editor; null for a view of its own.</summary>
    public DemoReport? Report { get; private init; }

    public string Title => _title.ToString();

    public string Description => _description.ToString();

    public string Group => _group.ToString();

    public Func<SampleSession, FrameworkElement> CreateView { get; }

    /// <summary>What a screen reader says of it.</summary>
    public override string ToString() => Title;

    public static IReadOnlyList<DemoPage> CreateAll() =>
    [
        .. DemoReports.All.Select(r => new DemoPage(r.Id, App.Localized("Menu_Reports"), r.Title, r.Description, s => new ReportView(s.NewScreen())) { Report = r }),
        Of("dashboard", "Menu_Controls", s => new DashboardScreen(s.NewScreen())),
        Of("visual", "Menu_Controls", s => new VisualEditorScreen { DataContext = s.NewScreen() }),
        Of("screen", "Menu_Controls", s => new OwnScreen(s.NewScreen())),
        Of("custom", "Menu_Controls", s => new CustomEditorScreen(s.NewScreen())),
        Of("panes", "Menu_Controls", s => new PanesScreen(s.NewScreen())),
        Of("reading", "Menu_Controls", s => new ReadingScreen(s.NewScreen(canEdit: false))),
        Of("exchanges", "Menu_Backend", s => new ExchangesScreen { DataContext = s }),
    ];

    private static DemoPage Of(string id, string group, Func<SampleSession, FrameworkElement> view) =>
        new(id, App.Localized(group), App.Localized($"Screen_{id}"), App.Localized($"Screen_{id}_About"), view);
}
