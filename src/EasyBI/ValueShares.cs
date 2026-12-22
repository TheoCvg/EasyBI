using EasyBI.Resources;
using System.Text.Json;

namespace EasyBI;

/// <summary>
/// Values shown against a total (<see cref="MeasureRef.ShowAs"/>). A result grouped by some fields finds its total grouped by fewer:
/// none for the grand total, those of the axis for the total of a row, the others (the legend) for the total of a column. Each total is
/// one more query, inside the model, of everything the filters on rows keep: the Top and the filters on measures choose what is shown,
/// not what it is a share of.
/// </summary>
internal static class ValueShares
{
    /// <summary>
    /// Runs a query whose values may be shown against a total, on <c>today</c> with the entries of <c>time</c>. The fields of <c>axis</c> are
    /// the rows, the other fields the query groups by the columns. The totals are filtered with <c>totalFilters</c>, or else with the
    /// filters of the query that bear on rows.
    /// </summary>
    public static async Task<ResultSet> ExecuteAsync(QuerySemanticModel model, AnalyticQuery query, IReadOnlyList<FieldRef> axis, DateOnly today,
        TimeCatalog time, CancellationToken cancellationToken, IReadOnlyList<FilterSpec>? totalFilters = null, Dictionary<string, ResultSet>? ran = null)
    {
        var shown = query.Measures.Where(m => m.ShowAs is not null).ToArray();
        if (shown.Length == 0) return await model.ExecuteWithTimeAsync(query, today, time, cancellationToken).ConfigureAwait(false);

        var definitions = new Dictionary<string, ShowAsDefinition>();
        foreach (var measure in shown)
        {
            definitions[measure.ShowAs!] = model.ShowAs.Describe(measure.ShowAs!)
                ?? throw new VisualQueryException(Strings.Format(Strings.ShowAsUnknown, CaptionOf(model, query, measure), measure.ShowAs!));
        }

        // The values themselves first; a sort on a share is applied once the shares exist
        var shareKeys = shown.Select(m => m.Key).ToHashSet();
        var sortsOnShare = query.Sort?.Any(s => shareKeys.Contains(s.Key)) == true;
        var plainQuery = query with
        {
            Measures = query.Measures.Select(Plain).DistinctBy(m => m.Key).ToArray(),
            Sort = sortsOnShare ? null : query.Sort,
            Top = sortsOnShare ? null : query.Top,
        };
        var values = await model.ExecuteWithTimeAsync(plainQuery, today, time, cancellationToken).ConfigureAwait(false);

        var totalQuery = plainQuery with
        {
            Measures = shown.Select(Plain).DistinctBy(m => m.Key).ToArray(),
            Filters = totalFilters ?? query.Filters?.Where(f => !NumericFilters.IsOnGroups(f, model.Metadata, query.Calculations)).ToArray(),
            Sort = null,
            Top = null,
        };
        var axisKeys = axis.Select(a => a.Key).ToHashSet();
        IReadOnlyList<FieldRef> FieldsOf(ShowAsTotal total) => total switch
        {
            ShowAsTotal.Grand => [],
            ShowAsTotal.Row => [.. query.GroupBy.Where(g => axisKeys.Contains(g.Key))],
            _ => [.. query.GroupBy.Where(g => !axisKeys.Contains(g.Key))],
        };
        // The same total may serve several values, and several queries (the levels of a matrix)
        ran ??= [];
        var totals = new Dictionary<ShowAsTotal, Total>();
        foreach (var kind in definitions.Values.Select(d => d.Total).Distinct())
        {
            var fields = FieldsOf(kind);
            var grouped = totalQuery with { GroupBy = fields };
            var key = JsonSerializer.Serialize(grouped, ReportSerializer.Options);
            if (!ran.TryGetValue(key, out var result))
                ran[key] = result = await model.ExecuteWithTimeAsync(grouped, today, time, cancellationToken).ConfigureAwait(false);
            totals[kind] = new Total(fields, result);
        }

        var combined = Combine(query, values, definitions, totals, model.ShowAs);
        return sortsOnShare ? TimeCalculations.SortAndLimit(combined, query.Sort!, query.Top) : combined;
    }

    // The name the user knows the value by
    private static string CaptionOf(QuerySemanticModel model, AnalyticQuery query, MeasureRef measure) =>
        query.Calculations?.FirstOrDefault(c => c.Name == measure.Measure)?.Caption is { Length: > 0 } own ? own
            : model.Metadata.Fields.FirstOrDefault(f => f.Name == measure.Measure)?.Caption ?? measure.Measure;

    private static MeasureRef Plain(MeasureRef measure) => measure.ShowAs is null ? measure : measure with { ShowAs = null };

    // The columns of the query in its order: the groups, then each value, itself or against its total
    private static ResultSet Combine(AnalyticQuery query, ResultSet result, Dictionary<string, ShowAsDefinition> definitions,
        Dictionary<ShowAsTotal, Total> totals, ShowAsCatalog catalog)
    {
        var columns = new List<ResultColumn>();
        var values = new List<Func<object?[], object?>>();
        foreach (var group in query.GroupBy)
        {
            var index = result.IndexOf(group.Key);
            columns.Add(result.Columns[index]);
            values.Add(row => row[index]);
        }
        foreach (var measure in query.Measures.DistinctBy(m => m.Key))
        {
            var plain = result.IndexOf(Plain(measure).Key);
            var column = result.Columns[plain];
            if (measure.ShowAs is not { } id)
            {
                columns.Add(column);
                values.Add(row => row[plain]);
                continue;
            }
            var definition = definitions[id];
            var total = totals[definition.Total];
            var totalIndex = total.Result.IndexOf(Plain(measure).Key);
            var groups = total.Fields.Select(f => result.IndexOf(f.Key)).ToArray();
            var compute = definition.Compute ?? ((value, all) => all == 0 ? null : value / all);
            columns.Add(new ResultColumn(measure.Key, Strings.Format(Strings.ShowAsColumnCaption, column.Caption, catalog.Caption(id)), ResultRole.Measure, DataType.Number,
                definition.Format ?? column.Format) { Change = column.Change });
            values.Add(row =>
                TimeCalculations.Number(row[plain]) is { } value
                && total.Find(groups.Select(i => row[i])) is { } totalRow && TimeCalculations.Number(totalRow[totalIndex]) is { } all
                    ? compute(value, all)
                    : null);
        }
        return new ResultSet(columns, [.. result.Rows.Select(row => values.Select(v => v(row)).ToArray())]);
    }

    // A total and its rows, found by the values of the fields it is grouped by
    private sealed class Total(IReadOnlyList<FieldRef> fields, ResultSet result)
    {
        private readonly Dictionary<string, object?[]> _rows = result.Rows
            .GroupBy(row => KeyOf(fields.Select(f => row[result.IndexOf(f.Key)])))
            .ToDictionary(g => g.Key, g => g.First());

        public IReadOnlyList<FieldRef> Fields { get; } = fields;

        public ResultSet Result { get; } = result;

        public object?[]? Find(IEnumerable<object?> values) => _rows.TryGetValue(KeyOf(values), out var row) ? row : null;

        // As the matrix tells its members apart: 1 and 1.0 are the same group
        private static string KeyOf(IEnumerable<object?> values) => string.Join("\u001f", values.Select(InvariantValue.GroupKeyOf));
    }
}
