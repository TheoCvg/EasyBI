using System.Globalization;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// Filters keeping the first or the last values of a column by a measure (the ten products that sell most): how to build them, and
/// what a source runs in their place.
/// </summary>
public static class TopFilters
{
    /// <summary>Whether a filter keeps the first or the last values of its column (<see cref="FilterSpec.By"/>).</summary>
    public static bool IsRanking(this FilterOperator @operator) => @operator is FilterOperator.Top or FilterOperator.Bottom;

    /// <summary>The <paramref name="count"/> values of a column with the highest <paramref name="by"/>.</summary>
    public static FilterSpec Top(string field, int count, MeasureRef by, DateGrain grain = DateGrain.None) => Ranking(FilterOperator.Top, field, count, by, grain);

    /// <summary>The <paramref name="count"/> values of a column with the lowest <paramref name="by"/>.</summary>
    public static FilterSpec Bottom(string field, int count, MeasureRef by, DateGrain grain = DateGrain.None) => Ranking(FilterOperator.Bottom, field, count, by, grain);

    private static FilterSpec Ranking(FilterOperator @operator, string field, int count, MeasureRef by, DateGrain grain) =>
        new(field, @operator, [count.ToString(CultureInfo.InvariantCulture)], grain) { By = by };

    /// <summary>How many values a ranking keeps; null when it cannot be read.</summary>
    public static int? Count(FilterSpec filter) =>
        double.TryParse(filter.Values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var count) && count >= 0 && count <= int.MaxValue ? (int)count : null;

    /// <summary>
    /// The visual with its rankings replaced by the values they keep, each found by a query of its own. They are ranked among the rows that
    /// the other filters keep, but for the other rankings and the filters on the visual's groups, which only make sense in it.
    /// </summary>
    internal static async Task<VisualDefinition> ResolveAsync(QuerySemanticModel model, VisualDefinition visual, IReadOnlyList<CalculatedMeasure> measures,
        DateOnly today, CancellationToken cancellationToken)
    {
        if (!visual.Filters.Any(f => f.Operator.IsRanking())) return visual;
        var calculations = visual.ToQuery(measures, model.Metadata, hasTooltips: false).Calculations;
        // Relative periods end on the day of the request, as in the query of the visual
        var rows = PeriodFilters.OnDay([.. visual.Filters.Where(f => !f.Operator.IsRanking() && !NumericFilters.IsOnGroups(f, model.Metadata, calculations))], today)!;
        var filters = new List<FilterSpec>();
        foreach (var filter in visual.Filters)
            filters.Add(filter.Operator.IsRanking() ? await KeptAsync(model, filter, rows, calculations, cancellationToken).ConfigureAwait(false) : filter);
        return visual with { Filters = filters };
    }

    private static async Task<FilterSpec> KeptAsync(QuerySemanticModel model, FilterSpec filter, IReadOnlyList<FilterSpec> rows,
        IReadOnlyList<CalculatedMeasure>? calculations, CancellationToken cancellationToken)
    {
        if (filter.By is not { } by || Count(filter) is not { } count)
            throw new InvalidOperationException(Strings.Format(Strings.TopFilterIncomplete, filter.Field));
        IReadOnlyList<string?> kept = [];
        if (count > 0)
        {
            var field = new FieldRef(filter.Field, filter.Grain);
            var measure = new MeasureRef(by.Measure, by.Aggregation);
            // A column ranked by itself: grouped by and aggregated, it has to say how
            if (measure.Key == field.Key) measure = measure with { Aggregation = model.Metadata.GetField(by.Measure).ValueAggregation };
            // The values of a tie come in their order, for the same ones to be kept each time
            var query = new AnalyticQuery([field], [measure], rows, [new(measure.Key, Descending: filter.Operator == FilterOperator.Top), new(field.Key)], count, calculations);
            var result = await model.ExecuteAsync(query, cancellationToken).ConfigureAwait(false);
            kept = [.. result.Rows.Select(row => InvariantValue.Format(row[0]))];
        }
        return new(filter.Field, FilterOperator.In, kept, filter.Grain);
    }
}
