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
/// What the views of the demo share: the backend in use and the EasyBI context made from it. Going from local to client-server gives another
/// backend and another context; the views, bound to <see cref="Context"/>, do not know the difference.
/// </summary>
public sealed class SampleSession : INotifyPropertyChanged
{
    private const int KeptExchanges = 200;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly IReadOnlyList<IVisualRenderer> _charts = [new LiveCharts2Renderer(), new OxyPlotRenderer()];
    private EasyBIContext _context;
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
        Backend = new LocalBackend();
        _context = CreateContext(Backend);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Where the models, the reports and the catalogs come from.</summary>
    public ISampleBackend Backend { get; private set; }

    /// <summary>True when the backend is a server.</summary>
    public bool IsRemote => Backend is RemoteBackend;

    /// <summary>What every EasyBI control of the demo is bound to.</summary>
    public EasyBIContext Context
    {
        get => _context;
        private set
        {
            _context = value;
            Changed();
            Changed(nameof(IsRemote));
        }
    }

    public QueryMonitor Monitor { get; } = new();

    /// <summary>The last requests sent to the server, the most recent first.</summary>
    public ObservableCollection<Exchange> Exchanges { get; } = [];

    /// <summary>The charting libraries to choose from.</summary>
    public IReadOnlyList<IVisualRenderer> Renderers => _charts;

    public IVisualRenderer Renderer
    {
        get => _charts.FirstOrDefault(r => r == Context.ActiveRenderer) ?? _charts[0];
        set
        {
            Context.ActiveRenderer = value;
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
            Context.Editor = Backend.Catalogs.Editors[value];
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

    /// <summary>Everything in this process, in memory: no HTTP.</summary>
    public Task UseLocalAsync() => UseAsync(new LocalBackend());

    /// <summary>The data, the reports and the catalogs behind a server: a running one, or one started for the demo in its own process.</summary>
    public async Task UseServerAsync(Uri? address = null)
    {
        var process = address is null ? await ServerProcess.StartAsync() : null;
        await UseAsync(await RemoteBackend.ConnectAsync(address ?? process!.Address, process, (_, exchange) => Post(() => Add(exchange))));
    }

    /// <summary>Takes the sales elsewhere: the visuals ask again, with the same queries.</summary>
    public async Task UseSalesAsync(SalesSource source)
    {
        await Backend.UseSalesAsync(source);
        Context.RefreshData("sales");
    }

    /// <summary>Sales come in: the visuals that show them ask again.</summary>
    public async Task AddSalesAsync(int count)
    {
        await Backend.AddSalesAsync(count);
        Context.RefreshData("sales");
    }

    private async Task UseAsync(ISampleBackend backend)
    {
        var previous = Backend;
        var context = CreateContext(backend);
        context.ActiveRenderer = Renderer;
        Backend = backend;
        Exchanges.Clear();
        Context = context;
        await previous.DisposeAsync();
    }

    // --- All that EasyBI needs: the models, and what the application adds ---

    private EasyBIContext CreateContext(ISampleBackend backend)
    {
        var context = EasyBIContext.Create();
        // Wrapped to be timed: an application adds its models directly
        foreach (var model in backend.Models.Values) context.AddModel(new SwitchableModel(model, Monitor));
        foreach (var relation in ReferenceData.Relations) context.Relate(relation.Model, relation.Field, relation.To, relation.ToField, relation.BothWays);
        foreach (var renderer in _charts) context.UseRenderer(renderer);
        // It brings a visual type of the application
        context.UseRenderer(new RankingRenderer());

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
