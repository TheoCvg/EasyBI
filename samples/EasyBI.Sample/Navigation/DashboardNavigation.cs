using System.ComponentModel;
using EasyBI.Wpf;
using EasyBI.Wpf.Dashboard;

namespace EasyBI.Sample.Navigation;

/// <summary>
/// Navigation from report to report in a <see cref="DashboardView"/>: the menu of the visuals offers the
/// <see cref="Links"/> that apply (<see cref="Commands"/>), which open the target report on the data the user points at. The
/// filters and values it receives are imposed (shown and applied, not saved with it); going back restores the report
/// left as it was. It only uses EasyBI's public API: commands (<see cref="EasyBIContext.CommandPicked"/>),
/// what the user points at (<see cref="InteractionContext"/>) and imposed values (<see cref="FilterContext.Impose"/>,
/// <see cref="VariableContext.Impose"/>).
/// Dispose it when the dashboard goes away: it listens to the dashboard and to its context, which usually lives as
/// long as the application.
/// </summary>
public sealed class DashboardNavigation : IDisposable
{
    private static readonly DependencyPropertyDescriptor ContextDescriptor =
        DependencyPropertyDescriptor.FromProperty(DashboardView.ContextProperty, typeof(DashboardView));

    private readonly DashboardView _dashboard;
    private readonly FilterContext _filters;
    private readonly Func<string, ReportDefinition?> _load;
    private readonly EventHandler _contextChanged;
    private EasyBIContext? _context;

    /// <param name="dashboard">
    /// The dashboard showing the reports. Its <see cref="DashboardView.Context"/> may come later (a binding): the
    /// navigation follows it.
    /// </param>
    /// <param name="filters">The filters of the dashboard's page, which the reports' filters are loaded into.</param>
    /// <param name="load">Gives the report of an id, as saved (null when there is none).</param>
    public DashboardNavigation(DashboardView dashboard, FilterContext filters, Func<string, ReportDefinition?> load)
    {
        _dashboard = dashboard;
        _filters = filters;
        _load = load;
        _contextChanged = (_, _) => Watch(dashboard.Context);
        Watch(dashboard.Context);
        ContextDescriptor.AddValueChanged(dashboard, _contextChanged);
    }

    /// <summary>Stops listening to the dashboard and to its context: the commands of the links do nothing any more.</summary>
    public void Dispose()
    {
        ContextDescriptor.RemoveValueChanged(_dashboard, _contextChanged);
        Watch(null);
    }

    // The commands are picked in the dashboard's current context
    private void Watch(EasyBIContext? context)
    {
        if (_context == context) return;
        if (_context is not null) _context.CommandPicked -= OnCommandPicked;
        _context = context;
        if (_context is not null) _context.CommandPicked += OnCommandPicked;
    }

    /// <summary>The links offered in the menu of the visuals.</summary>
    public IList<ReportLink> Links { get; } = [];

    /// <summary>The commands offering the links, to give to the context (<see cref="EditorConfiguration.Commands"/>).</summary>
    public IEnumerable<EditorCommand> Commands => Links.Select(l => l.Command);

    /// <summary>The path the user followed.</summary>
    public NavigationHistory History { get; } = new();

    /// <summary>Raised once a report is shown, after a link was followed or going back.</summary>
    public event EventHandler? Navigated;

    /// <summary>Shows a report as the start of a new path. Returns false when the loader does not know it.</summary>
    public bool Start(string reportId) => _load(reportId) is { } report && Start(reportId, report);

    /// <summary>Shows <paramref name="report"/> (a report opened from a file...) as the start of a new path.</summary>
    public bool Start(string reportId, ReportDefinition report)
    {
        Show(report, NavigationArguments.None);
        History.Start(new NavigationEntry(reportId, Caption(reportId, report), NavigationArguments.None));
        Navigated?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Opens the target of <paramref name="link"/> on what <paramref name="interaction"/> points at, remembering the
    /// current report as the user leaves it. Returns false when the loader does not know the target.
    /// </summary>
    public bool Follow(ReportLink link, InteractionContext interaction)
    {
        if (_load(link.Target) is not { } report) return false;
        // Without the target's model, the source's tells the dimensions from the measures, whose filters stay behind
        var models = _dashboard.Context?.Models ?? [];
        var metadata = (models.FirstOrDefault(m => m.Metadata.Name == (link.TargetModel ?? interaction.Visual.Model))
            ?? models.FirstOrDefault(m => m.Metadata.Name == interaction.Visual.Model))?.Metadata;
        var arguments = link.ArgumentsFor(interaction, metadata);
        var left = Capture();
        Show(report, arguments);
        History.Push(new NavigationEntry(link.Target, Caption(link.Target, report), arguments), left);
        Navigated?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Goes back to the report at <paramref name="index"/> of the path, as the user left it.</summary>
    public bool GoBack(int index)
    {
        if (History.GoBack(index) is not { State: LeftReport left }) return false;
        Show(left.Report, left.Imposed, left.PageId);
        Navigated?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Goes back to the previous report, as the user left it.</summary>
    public bool GoBack() => GoBack(History.Path.Count - 2);

    // The report as the user leaves it: what is saved (with the values the user changed, imposed or not), and the
    // values still imposed, to impose again going back
    private LeftReport Capture()
    {
        var report = _dashboard.Capture();
        var received = History.Current?.Arguments ?? NavigationArguments.None;
        var variables = _dashboard.Context?.Variables;
        var imposed = new NavigationArguments(
            [.. received.Filters.Where(f => _filters.IsImposed(f.Model, f.Filter.Field))],
            received.Parameters.Where(p => variables?.IsImposed(p.Key) == true).ToDictionary(p => p.Key, p => p.Value));
        return new LeftReport(report with { Filters = _filters.SavedFilters }, _dashboard.PageId, imposed);
    }

    private sealed record LeftReport(ReportDefinition Report, string? PageId, NavigationArguments Imposed);

    // What the breadcrumb shows: the report's title, or its id when it has none of its own
    private static string Caption(string reportId, ReportDefinition report) =>
        string.IsNullOrWhiteSpace(report.Title) ? reportId : report.Title;

    private void Show(ReportDefinition report, NavigationArguments arguments, string? pageId = null)
    {
        _filters.Load(report.Filters);
        _dashboard.Load(report);
        // Its first page, or the one the user left
        _dashboard.PageId = pageId ?? report.Pages.FirstOrDefault()?.Id;
        if (arguments.Filters.Count > 0) _filters.Impose(arguments.Filters);
        // Without a context yet, the dashboard keeps the report's variables until it gets one: nothing to impose on
        if (arguments.Parameters.Count > 0) _dashboard.Context?.Variables.Impose(arguments.Parameters);
    }

    // Whatever the visual its menu was opened on, one of the report editor included: the dashboard shows the target. With several dashboards
    // on one context, check that e.Source is in this one
    private void OnCommandPicked(object? sender, CommandPickedEventArgs e)
    {
        if (e.Command.Interaction is { } interaction && Links.FirstOrDefault(l => l.Command.Id == e.Command.Id) is { } link) Follow(link, interaction);
    }
}
