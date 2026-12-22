using System.Globalization;

namespace EasyBI;

/// <summary>
/// A data source that runs <see cref="AnalyticQuery"/>s: EasyBI composes a visual's data from them (the comparisons
/// with a year earlier, the year-to-date totals, the levels of a matrix). Derive from it to plug a source that answers
/// queries (SQL, a REST API...); <see cref="QueryableSemanticModel{T}"/> runs them over an <c>IQueryable</c>.
/// </summary>
public abstract class QuerySemanticModel : ISemanticModel
{
    public abstract ModelMetadata Metadata { get; }

    /// <summary>
    /// The periods, presentations and accumulations the measures of a visual are computed with (<see cref="MeasureTime"/>):
    /// <see cref="TimeCatalog.Default"/> unless the application gives the model its own.
    /// </summary>
    public virtual TimeCatalog Time { get; set; } = TimeCatalog.Default;

    /// <summary>
    /// How the values of a column can be combined (<see cref="MeasureRef.Aggregation"/>): <see cref="AggregationCatalog.Default"/>
    /// unless the application gives the model its own.
    /// </summary>
    public virtual AggregationCatalog Aggregations { get; set; } = AggregationCatalog.Default;

    /// <summary>
    /// How a value can be shown against a total (<see cref="MeasureRef.ShowAs"/>): <see cref="ShowAsCatalog.Default"/> unless the
    /// application gives the model its own.
    /// </summary>
    public virtual ShowAsCatalog ShowAs { get; set; } = ShowAsCatalog.Default;

    /// <summary>Runs a query: its filters, groups, aggregates, sort and Top, and the calculated measures it defines.</summary>
    public abstract Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// The measures of a query in parts that combine over several of its groups, for totals over time. A model that runs its
    /// own queries gives those of its aggregated columns and of the measures it declares with an aggregation: what its calculated
    /// measures are computed from is not known here.
    /// </summary>
    internal virtual async Task<MeasureParts> ExecutePartsAsync(AnalyticQuery query, CancellationToken cancellationToken)
    {
        var parts = query.Measures.Select(m => PartsOf(m, query)).ToArray();
        // Refused by the caller, with the name of the measure
        if (parts.Any(p => p.Value is null)) return new MeasureParts([], [.. parts.Select(p => p.Value)]);
        var result = await ExecuteAsync(query with { Measures = [.. parts.SelectMany(p => p.Refs).DistinctBy(r => r.Key)], Sort = null, Top = null }, cancellationToken).ConfigureAwait(false);
        var groups = query.GroupBy.Count;
        var columns = parts.SelectMany(p => p.Refs).Select(r => result.IndexOf(r.Key)).ToArray();
        // A source may give a whole number in a row and a decimal one in the next
        return new MeasureParts([.. result.Rows.Select(row => row.Take(groups).Concat(columns.Select(c => (object?)TimeCalculations.Number(row[c]))).ToArray())], [.. parts.Select(p => p.Value)]);
    }

    private (MeasureRef[] Refs, AccumulatedValue? Value) PartsOf(MeasureRef measure, AnalyticQuery query)
    {
        var field = ColumnContext.Apply(Metadata, query.Columns ?? []).Fields.FirstOrDefault(f => f.Name == measure.Measure);
        var isFormula = query.Calculations?.Any(c => c.Name == measure.Measure && !MeasureFormula.IsOnly(c.Formula, c.Name)) == true;
        if (field is null || field.IsCalculated || isFormula) return ([], null);
        // A measure that says nothing of its computation may be a rate
        if (field.Kind == FieldKind.Measure && field.DefaultAggregation is null && measure.Aggregation is null) return ([], null);
        var aggregation = measure.Aggregation ?? field.ValueAggregation;
        // Replaced by the application, it no longer has the meaning known here
        if (Aggregations.Find(aggregation)?.Compute is not null) return ([], null);
        if (aggregation == Aggregation.Average)
        {
            if (field.Kind == FieldKind.Measure) return ([], null);
            return ([new(field.Name, Aggregation.Sum), new(field.Name, Aggregation.Count)], new([PartKind.Sum, PartKind.Sum],
                parts => TimeCalculations.Number(parts[1]) is { } count && count != 0 ? TimeCalculations.Number(parts[0]) / count : null));
        }
        PartKind? kind = aggregation == Aggregation.Sum || aggregation == Aggregation.Count ? PartKind.Sum
            : aggregation == Aggregation.Min ? PartKind.Min
            : aggregation == Aggregation.Max ? PartKind.Max
            : null;
        return kind is { } known ? ([measure], new([known], parts => TimeCalculations.Number(parts[0]))) : ([], null);
    }

    // --- Through time: the filters that the rows of each measure go through, their dates moved

    /// <summary>The names of the models that a measure of the query reads.</summary>
    internal virtual IReadOnlyCollection<string> ModelsOf(MeasureRef measure, AnalyticQuery query) => [Metadata.Name];

    /// <summary>The filters on the rows that each model of the measures gets from those of the query, with their dates moved.</summary>
    internal virtual Task<IReadOnlyList<LocalFilters>> FiltersAsync(AnalyticQuery query, DateMove move, CancellationToken cancellationToken)
    {
        var axis = TimeCalculations.DateField(Metadata, query.GroupBy);
        var filters = query.Filters?.Select(f => move.Apply(f, Metadata, null, axis)).ToArray();
        return Task.FromResult<IReadOnlyList<LocalFilters>>([new(Metadata.Name, filters, [.. (filters ?? []).Where(f => TimeCalculations.FiltersDates(Metadata, f))])]);
    }

    /// <summary>Runs a query with the filters of <see cref="FiltersAsync"/> in place of its own.</summary>
    internal virtual Task<ResultSet> ExecuteAsync(AnalyticQuery query, IReadOnlyList<LocalFilters> filters, CancellationToken cancellationToken) =>
        ExecuteAsync(query with { Filters = filters[0].Filters }, cancellationToken);

    /// <summary>The parts of the measures of a query with the filters of <see cref="FiltersAsync"/> in place of its own.</summary>
    internal virtual Task<MeasureParts> ExecutePartsAsync(AnalyticQuery query, IReadOnlyList<LocalFilters> filters, CancellationToken cancellationToken) =>
        ExecutePartsAsync(query with { Filters = filters[0].Filters }, cancellationToken);

    public abstract Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs the queries of the visual, in the request's cultures and on its date of today, with the periods and
    /// presentations of comparisons of the report it brings.
    /// </summary>
    public virtual async Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
    {
        // The columns of the report are those of a model around this one
        if (request.Columns.Count > 0)
            return await new ColumnSemanticModel(this, () => request.Columns).ComputeAsync(request with { Columns = [] }, cancellationToken).ConfigureAwait(false);
        return await ComputeAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<VisualData> ComputeAsync(VisualDataRequest request, CancellationToken cancellationToken)
    {
        using var cultures = EasyBILocalization.Use(
            request.UICulture is { } ui ? CultureInfo.GetCultureInfo(ui) : EasyBILocalization.UICulture,
            request.FormatCulture is { } format ? CultureInfo.GetCultureInfo(format) : EasyBILocalization.FormatCulture);
        var today = DateOnly.FromDateTime(request.Today);
        var visual = await TopFilters.ResolveAsync(this, request.Visual, request.Measures, today, cancellationToken).ConfigureAwait(false);
        var time = Time.With(request.ComparisonPeriods, request.ComparisonOutputs);
        if (visual.Type == VisualType.Matrix)
        {
            var (cells, matrix) = await MatrixBuilder.ExecuteAsync(this, visual, request.Measures, today, time, cancellationToken).ConfigureAwait(false);
            return new VisualData(cells) { Matrix = matrix };
        }
        var query = visual.ToQuery(request.Measures, Metadata, request.HasTooltips);
        return new VisualData(await ValueShares.ExecuteAsync(this, query, visual.Axis, today, time, cancellationToken).ConfigureAwait(false));
    }
}

/// <summary>The filters on the rows of a model, with its own names; <paramref name="Dates"/> are those that bear on dates.</summary>
internal sealed record LocalFilters(string Model, IReadOnlyList<FilterSpec>? Filters, IReadOnlyList<FilterSpec> Dates);
