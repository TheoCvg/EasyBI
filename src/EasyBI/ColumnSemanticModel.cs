using System.Text.Json;

namespace EasyBI;

/// <summary>The metadata of a model with the columns of a report, made again when one of the two changes.</summary>
internal sealed class ColumnMetadata(ISemanticModel model, Func<IReadOnlyList<ReportColumn>> columns)
{
    private Tuple<ModelMetadata, IReadOnlyList<ReportColumn>, ModelMetadata>? _known;

    public ModelMetadata Value
    {
        get
        {
            var (metadata, added) = (model.Metadata, columns());
            if (_known is { } known && ReferenceEquals(known.Item1, metadata) && ReferenceEquals(known.Item2, added)) return known.Item3;
            var value = ColumnContext.Apply(metadata, added);
            _known = Tuple.Create(metadata, added, value);
            return value;
        }
    }
}

/// <summary>A model that runs queries, with the columns of a report: its queries carry their definitions (<see cref="AnalyticQuery.Columns"/>).</summary>
internal sealed class ColumnSemanticModel(QuerySemanticModel model, Func<IReadOnlyList<ReportColumn>> columns, Func<SetSource?>? source = null) : QuerySemanticModel
{
    private readonly ColumnMetadata _metadata = new(model, columns);

    public override ModelMetadata Metadata => _metadata.Value;

    public override TimeCatalog Time
    {
        get => model.Time;
        set => model.Time = value;
    }

    public override AggregationCatalog Aggregations
    {
        get => model.Aggregations;
        set => model.Aggregations = value;
    }

    public override ShowAsCatalog ShowAs
    {
        get => model.ShowAs;
        set => model.ShowAs = value;
    }

    /// <summary>The model without the columns of a report: the same one for every request of a server.</summary>
    public static ISemanticModel SourceOf(ISemanticModel model) => model switch
    {
        ColumnSemanticModel extended => extended.Source,
        ColumnDataModel extended => extended.Source,
        _ => model,
    };

    private readonly Func<IReadOnlyList<ReportColumn>> _columns = columns;
    private readonly Func<SetSource?>? _source = source;

    private QuerySemanticModel Source => model;

    private IReadOnlyList<ReportColumn> Own => [.. _columns().Where(c => c.Model == model.Metadata.Name)];

    private async Task<AnalyticQuery> WithAsync(AnalyticQuery query, CancellationToken cancellationToken)
    {
        var used = ColumnContext.UsedBy(model.Metadata.Name, query, Own);
        return query with { Columns = used.Count > 0 ? await ResolveAsync(used, cancellationToken).ConfigureAwait(false) : null };
    }

    private Task<IReadOnlyList<ReportColumn>> ResolveAsync(IReadOnlyList<ReportColumn> used, CancellationToken cancellationToken) =>
        RelatedColumns.ResolveAsync(used, _source?.Invoke(), _columns(), cancellationToken);

    public override async Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default) =>
        await model.ExecuteAsync(await WithAsync(query, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    internal override async Task<MeasureParts> ExecutePartsAsync(AnalyticQuery query, CancellationToken cancellationToken) =>
        await model.ExecutePartsAsync(await WithAsync(query, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    public override async Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
    {
        var used = await ResolveAsync(ColumnContext.Needed(model.Metadata.Name, [request.Field], _columns()), cancellationToken).ConfigureAwait(false);
        return await model.GetDistinctValuesAsync(request with { Columns = used }, cancellationToken).ConfigureAwait(false);
    }

    // The model may answer for the whole visual
    public override async Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
    {
        var used = await ResolveAsync(ColumnContext.UsedBy(request.Visual, request.Measures, _columns()), cancellationToken).ConfigureAwait(false);
        return await model.GetDataAsync(request with { Columns = used }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The columns of a model that has those of a report, with what those of a related model come from there, to tell its answers from those given
    /// with other ones.
    /// </summary>
    public static string KeyOf(ISemanticModel model) => model switch
    {
        ColumnSemanticModel extended => KeyOf(extended.Own, extended._columns(), extended._source),
        ColumnDataModel extended => KeyOf(extended.Columns, extended.Columns, extended.Related),
        RelatedSemanticModel related => string.Concat(related.Sources.Select(KeyOf)),
        _ => "",
    };

    private static string KeyOf(IReadOnlyList<ReportColumn> own, IReadOnlyList<ReportColumn> all, Func<SetSource?>? source)
    {
        var known = JsonSerializer.Serialize(own, ReportSerializer.Options);
        if (own.All(c => c.From is null) || source?.Invoke() is not { } related) return known;
        var (columns, measures) = RelatedColumns.Behind(own, all, related.Measures, m => related.Model(m)?.Metadata);
        return known + JsonSerializer.Serialize(new { columns, measures }, ReportSerializer.Options);
    }
}

/// <summary>A model that answers for a whole visual (a server...), with the columns of a report: its requests carry their definitions.</summary>
internal sealed class ColumnDataModel(ISemanticModel model, Func<IReadOnlyList<ReportColumn>> columns, Func<SetSource?>? source = null) : ISemanticModel
{
    private readonly ColumnMetadata _metadata = new(model, columns);

    public ModelMetadata Metadata => _metadata.Value;

    public ISemanticModel Source => model;

    public IReadOnlyList<ReportColumn> Columns => columns();

    public Func<SetSource?>? Related => source;

    public async Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
    {
        var used = await ResolveAsync(ColumnContext.UsedBy(request.Visual, request.Measures, columns()), cancellationToken).ConfigureAwait(false);
        return await model.GetDataAsync(request with { Columns = used }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
    {
        var used = await ResolveAsync(ColumnContext.Needed(model.Metadata.Name, [request.Field], columns()), cancellationToken).ConfigureAwait(false);
        return await model.GetDistinctValuesAsync(request with { Columns = used }, cancellationToken).ConfigureAwait(false);
    }

    private Task<IReadOnlyList<ReportColumn>> ResolveAsync(IReadOnlyList<ReportColumn> used, CancellationToken cancellationToken) =>
        RelatedColumns.ResolveAsync(used, source?.Invoke(), columns(), cancellationToken);
}
