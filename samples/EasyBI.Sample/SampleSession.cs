using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using EasyBI.Sample.Backend;
using EasyBI.Sample.Data;
using EasyBI.Wpf;
using EasyBI.Wpf.Renderers;

namespace EasyBI.Sample;

/// <summary>
/// A screen of the demo and its EasyBI context. A context holds what the open report adds (its measures, columns, variables...): each screen with
/// a report of its own has its own context. The models are shared.
/// </summary>
public sealed class SampleScreen(SampleSession session, bool canEdit, EasyBIContext context) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public SampleSession Session { get; } = session;

    /// <summary>False for a screen where reports are only read.</summary>
    public bool CanEdit { get; } = canEdit;

    /// <summary>What the EasyBI controls of the screen are bound to; another one comes with another backend.</summary>
    public EasyBIContext Context
    {
        get => context;
        internal set
        {
            context = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Context)));
        }
    }
}

/// <summary>
/// What the screens of the demo share: the backend in use, the charting library and the configuration of the editors. Going from local to
/// client-server gives another backend, and another context to each <see cref="SampleScreen"/>; bound to it, the controls do not know the difference.
/// </summary>
public sealed class SampleSession : INotifyPropertyChanged
{
    private const int KeptExchanges = 200;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly IReadOnlyList<IVisualRenderer> _charts = [new LiveCharts2Renderer(), new OxyPlotRenderer()];
    private readonly List<SampleScreen> _screens = [];
    // Kept while a server is used: what was saved in it is there coming back
    private readonly LocalBackend _local = new();
    private IVisualRenderer _renderer;
    private string _status = "";
    private string _editor = "EditorEverything";

    public SampleSession()
    {
        Monitor.RunningChanged += (_, running) => Post(() =>
        {
            if (running > 0) Status = Format("QueriesRunning", running);
        });
        Monitor.BatchCompleted += (_, batch) => Post(() =>
            Status = Format("LastRefresh", batch.Queries, batch.Duration.TotalMilliseconds, batch.Slowest.TotalMilliseconds));
        // Raised for the whole program: the screens answer on their thread
        App.Texts.PropertyChanged += (_, _) => Post(() => LanguageChanged?.Invoke(this, EventArgs.Empty));
        Backend = _local;
        _renderer = _charts[0];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised before another backend is used: the screens keep what the user has not saved.</summary>
    public event EventHandler? BackendChanging;

    /// <summary>Raised once the language has changed: the reports of the demo exist in both.</summary>
    public event EventHandler? LanguageChanged;

    /// <summary>Raised when the user picks a command of the application in a screen; the sender is the context of the screen.</summary>
    public event EventHandler<CommandPickedEventArgs>? CommandPicked;

    /// <summary>Where the models, the reports and the catalogs come from.</summary>
    public ISampleBackend Backend { get; private set; }

    /// <summary>True when the backend is a server.</summary>
    public bool IsRemote => Backend is RemoteBackend;

    public QueryMonitor Monitor { get; } = new();

    /// <summary>The last requests sent to the server, the most recent first.</summary>
    public ObservableCollection<Exchange> Exchanges { get; } = [];

    /// <summary>The charting libraries to choose from.</summary>
    public IReadOnlyList<IVisualRenderer> Renderers => _charts;

    public IVisualRenderer Renderer
    {
        get => _renderer;
        set
        {
            _renderer = value;
            foreach (var screen in _screens) screen.Context.ActiveRenderer = value;
            Changed();
        }
    }

    /// <summary>What the editors show and allow: one of <see cref="SampleCatalogs.Editors"/>, by its key.</summary>
    public string Editor
    {
        get => _editor;
        set
        {
            _editor = value;
            foreach (var screen in _screens) screen.Context.Editor = Backend.Catalogs.Editors[value];
            Changed();
        }
    }

    /// <summary>What happens to the data, for the bar of the window.</summary>
    public string Status
    {
        get => _status;
        set
        {
            _status = value;
            Changed();
        }
    }

    /// <summary>A screen with a context of its own.</summary>
    /// <param name="canEdit">False to forbid any change of a report (<see cref="EasyBIContext.ForbidEditing"/>).</param>
    public SampleScreen NewScreen(bool canEdit = true)
    {
        var screen = new SampleScreen(this, canEdit, CreateContext(Backend, canEdit));
        _screens.Add(screen);
        return screen;
    }

    /// <summary>Everything in this process, in memory: no HTTP.</summary>
    public Task UseLocalAsync() => UseAsync(_local);

    /// <summary>The data, the reports and the catalogs behind a server: a running one, or one started for the demo in its own process.</summary>
    public async Task UseServerAsync(Uri? address = null)
    {
        var process = address is null ? await ServerProcess.StartAsync() : null;
        Exchanges.Clear();
        await UseAsync(await RemoteBackend.ConnectAsync(address ?? process!.Address, process, (_, exchange) => Post(() => Add(exchange))));
    }

    /// <summary>Takes the sales elsewhere: the visuals ask again, with the same queries.</summary>
    public async Task UseSalesAsync(SalesSource source)
    {
        await Backend.UseSalesAsync(source);
        RefreshSales();
    }

    /// <summary>Sales come in: the visuals that show them ask again.</summary>
    public async Task AddSalesAsync(int count)
    {
        await Backend.AddSalesAsync(count);
        RefreshSales();
    }

    private void RefreshSales()
    {
        foreach (var screen in _screens) screen.Context.RefreshData("sales");
    }

    private async Task UseAsync(ISampleBackend backend)
    {
        BackendChanging?.Invoke(this, EventArgs.Empty);
        var previous = Backend;
        Backend = backend;
        foreach (var screen in _screens) screen.Context = CreateContext(backend, screen.CanEdit);
        Changed(nameof(IsRemote));
        if (previous != _local) await previous.DisposeAsync();
    }

    // --- All that EasyBI needs: the models, and what the application adds ---

    private EasyBIContext CreateContext(ISampleBackend backend, bool canEdit)
    {
        var context = EasyBIContext.Create();
        if (!canEdit) context.ForbidEditing();
        // Wrapped to be timed: an application adds its models directly
        foreach (var model in backend.Models.Values) context.AddModel(new SwitchableModel(model, Monitor));
        foreach (var relation in ReferenceData.Relations) context.Relate(relation.Model, relation.Field, relation.To, relation.ToField, relation.BothWays);
        foreach (var renderer in _charts) context.UseRenderer(renderer);
        // It brings a visual type of the application
        context.UseRenderer(new RankingRenderer());
        context.ActiveRenderer = _renderer;

        context.Time = backend.Catalogs.Time;
        context.Aggregations = backend.Catalogs.Aggregations;
        context.ShowAs = backend.Catalogs.ShowAs;
        context.ReportThemes = new ReportThemeCatalog();
        foreach (var theme in backend.Catalogs.Themes) context.ReportThemes.Add(theme);
        context.Editor = backend.Catalogs.Editors[_editor];

        // A visual whose query or renderer throws shows a short message, Retry and the details: log the failure, and say what happened in the
        // user's words when the application knows
        context.VisualFailed += (_, e) =>
        {
            System.Diagnostics.Trace.TraceError($"Visual '{e.Visual.Title}' failed ({e.Stage}): {e.Exception}");
            if (e.Exception is TimeoutException) e.Message = App.Texts["SalesDatabaseNotAnswering"];
            else if (e.Exception is System.Net.Http.HttpRequestException) e.Message = App.Texts["SalesServerNotAnswering"];
        };
        context.CommandPicked += (sender, e) => CommandPicked?.Invoke(sender, e);
        return context;
    }

    private void Add(Exchange exchange)
    {
        Exchanges.Insert(0, exchange);
        if (Exchanges.Count > KeptExchanges) Exchanges.RemoveAt(KeptExchanges);
    }

    private static string Format(string key, params object[] values) => string.Format(EasyBILocalization.FormatCulture, App.Texts[key], values);

    private void Post(Action action) => _dispatcher.BeginInvoke(action);

    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
