using System.Collections.Concurrent;
using System.Globalization;
using EasyBI.Sample.Data;
using EasyBI.Sample.Reports;

namespace EasyBI.Sample.Backend;

/// <summary>Everything in this process: the data in memory (or in a local database), the reports saved in memory. No HTTP.</summary>
public sealed class LocalBackend : ISampleBackend
{
    private readonly SalesStore _store = new();
    private readonly QuerySemanticModel _memory;
    private readonly SwitchableModel _sales;
    private readonly ConcurrentDictionary<string, ReportDefinition> _saved = new();

    public LocalBackend()
    {
        _memory = SalesData.CreateModel(_store);
        _sales = new SwitchableModel(_memory);
        Models = new QuerySemanticModel[] { _sales, ReferenceData.CreateCustomers(), ReferenceData.CreateRegions(), ReferenceData.CreateBudgets() }
            .ToDictionary(m => m.Metadata.Name);
        foreach (var model in Models.Values) Compute(model);
    }

    public IReadOnlyDictionary<string, QuerySemanticModel> Models { get; }

    public SalesSource Sales { get; private set; }

    public SampleCatalogs Catalogs { get; } = SampleAdditions.Create();

    // A model computes with the additions of the application: the editor only offers them
    private void Compute(QuerySemanticModel model) => (model.Time, model.Aggregations, model.ShowAs) = (Catalogs.Time, Catalogs.Aggregations, Catalogs.ShowAs);

    public Task<ReportDefinition?> GetReportAsync(string id, CultureInfo culture, CancellationToken cancellationToken = default) =>
        Task.FromResult(_saved.TryGetValue(id, out var saved) ? saved : DemoReports.Create(id, culture));

    public Task SaveReportAsync(string id, ReportDefinition report, CancellationToken cancellationToken = default)
    {
        _saved[id] = report;
        return Task.CompletedTask;
    }

    public Task ResetReportAsync(string id, CancellationToken cancellationToken = default)
    {
        _saved.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public async Task UseSalesAsync(SalesSource source, CancellationToken cancellationToken = default)
    {
        var rows = source switch { SalesSource.Database1M => 1_000_000, SalesSource.Database5M => 5_000_000, _ => 0 };
        // SQLite runs synchronously even through the async API: not on the thread of the window
        if (rows > 0) await Task.Run(() => SalesDatabase.EnsureCreatedAsync(rows, cancellationToken), cancellationToken);
        QuerySemanticModel sales = source switch
        {
            SalesSource.Memory => _memory,
            SalesSource.Unavailable => new UnavailableModel(_memory),
            _ => SalesDatabase.CreateModel(rows),
        };
        Compute(sales);
        _sales.Source = sales;
        Sales = source;
    }

    public Task<int> AddSalesAsync(int count, CancellationToken cancellationToken = default) => Task.FromResult(_store.Add(count));

    public ValueTask DisposeAsync() => default;
}
