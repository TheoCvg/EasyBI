using System.Diagnostics;

namespace EasyBI.Sample.Data;

/// <summary>Visuals queried together (a page that refreshes): how many, how long in all, the slowest one.</summary>
public sealed record QueryBatch(int Queries, TimeSpan Duration, TimeSpan Slowest);

/// <summary>Times what the visuals ask of the models of the demo.</summary>
public sealed class QueryMonitor
{
    private readonly object _lock = new();
    private readonly Stopwatch _batch = new();
    private int _running;
    private int _batchQueries;
    private TimeSpan _slowest;

    /// <summary>Raised, on any thread, when a request starts or ends, with the number of requests running.</summary>
    public event EventHandler<int>? RunningChanged;

    /// <summary>Raised, on any thread, when the last running request ends.</summary>
    public event EventHandler<QueryBatch>? BatchCompleted;

    public async Task<T> TimeAsync<T>(Func<Task<T>> request)
    {
        int running;
        lock (_lock)
        {
            if (_running == 0)
            {
                _batch.Restart();
                _batchQueries = 0;
                _slowest = TimeSpan.Zero;
            }
            running = ++_running;
        }
        RunningChanged?.Invoke(this, running);

        var watch = Stopwatch.StartNew();
        try
        {
            return await request();
        }
        finally
        {
            QueryBatch? completed = null;
            lock (_lock)
            {
                _batchQueries++;
                if (watch.Elapsed > _slowest) _slowest = watch.Elapsed;
                running = --_running;
                if (running == 0) completed = new QueryBatch(_batchQueries, _batch.Elapsed, _slowest);
            }
            RunningChanged?.Invoke(this, running);
            if (completed is not null) BatchCompleted?.Invoke(this, completed);
        }
    }
}

/// <summary>
/// A model whose source changes while the application runs: in memory, a database, a server. The sources declare the same fields under the same
/// names, so visuals keep working after a switch. An application with a single source adds its model directly.
/// </summary>
public sealed class SwitchableModel(QuerySemanticModel source, QueryMonitor? monitor = null) : QuerySemanticModel
{
    public QuerySemanticModel Source { get; set; } = source;

    public override ModelMetadata Metadata => Source.Metadata;

    public override TimeCatalog Time
    {
        get => Source.Time;
        set => Source.Time = value;
    }

    public override AggregationCatalog Aggregations
    {
        get => Source.Aggregations;
        set => Source.Aggregations = value;
    }

    public override ShowAsCatalog ShowAs
    {
        get => Source.ShowAs;
        set => Source.ShowAs = value;
    }

    // The source answers for the whole visual: in one trip when it is a server
    public override Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default) =>
        TimeAsync(() => Source.GetDataAsync(request, cancellationToken));

    // What a visual with the fields of several models asks of each one
    public override Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default) =>
        TimeAsync(() => Source.ExecuteAsync(query, cancellationToken));

    public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) =>
        Source.GetDistinctValuesAsync(request, cancellationToken);

    private Task<T> TimeAsync<T>(Func<Task<T>> request) => monitor is null ? request() : monitor.TimeAsync(request);
}
