using System.Linq.Expressions;
using System.Text.Json;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// Asks the related models for the columns computed from them (<see cref="ReportColumn.From"/>): the query of a visual then carries their
/// values, one for each key, and the model uses them like any column. They ignore the filters of the page: a customer keeps its revenue,
/// whatever the year shown.
/// </summary>
internal static class RelatedColumns
{
    /// <summary>The same columns, with the values of those computed from a related model; as they are without a <paramref name="source"/>.</summary>
    public static async Task<IReadOnlyList<ReportColumn>> ResolveAsync(IReadOnlyList<ReportColumn> columns, SetSource? source, IReadOnlyList<ReportColumn> all, CancellationToken cancellationToken)
    {
        if (source is null || columns.All(c => c.From is null || c.Values is not null)) return columns;
        var resolved = new List<ReportColumn>();
        foreach (var column in columns)
            resolved.Add(column is { From: { } from, Values: null } ? column with { Values = await ValuesAsync(column, from, source, all, cancellationToken).ConfigureAwait(false) } : column);
        return resolved;
    }

    /// <summary>Why a column cannot be computed from its related model, for the end user; null when it can. It may not be in the report yet.</summary>
    public static string? ProblemOf(ReportColumn column, SetSource source, IReadOnlyList<ReportColumn> all)
    {
        if (column.From is not { } from) return null;
        var related = source.Model(from.Model);
        string Problem(string text) => Strings.Format(text, column.Caption, related?.Metadata.Caption ?? from.Model, from.Field);
        if (related is null || source.Relations?.SideOf(column.Model, from.Model) is not { } side) return Problem(Strings.RelatedColumnNoRelation);
        if (related is not QuerySemanticModel || source.Model(column.Model) is not QuerySemanticModel) return Strings.Format(Strings.RelatedNotQueryable, related.Metadata.Caption);
        // Its own columns, without those that the related model has from others
        var metadata = RelatedSemanticModel.PartOf(related.Metadata, from.Model);
        var field = MeasureContext.FieldOf(metadata, source.Measures.Where(m => m.Model == from.Model), from.Field);
        if (field is null) return Problem(Strings.RelatedColumnNoField);
        if (side == RelationSide.One && (field.Kind == FieldKind.Measure || from.Aggregation is not null)) return Problem(Strings.RelatedColumnOneValue);
        if (side == RelationSide.One ? from.Type != field.DataType : from.Type != DataType.Number) return Problem(Strings.RelatedColumnNoField);
        var (columns, measures) = Behind([column], [.. all.Where(c => (c.Model, c.Name) != (column.Model, column.Name)), column], source.Measures, m => source.Model(m)?.Metadata);
        // The variables follow the filters of the page, which the column ignores
        if (measures.Any(m => MeasureFormula.Variables(m.Formula).Count > 0)) return Problem(Strings.RelatedColumnVariable);
        return columns.Any(c => (c.Model, c.Name) == (column.Model, column.Name)) ? Problem(Strings.RelatedColumnLoop) : null;
    }

    /// <summary>The columns and the measures of the report that <paramref name="columns"/> are computed from, in every model, through each other.</summary>
    public static (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<CalculatedMeasure> Measures) Behind(IEnumerable<ReportColumn> columns, IReadOnlyList<ReportColumn> all,
        IEnumerable<CalculatedMeasure> measures, Func<string, ModelMetadata?>? metadata)
    {
        var known = measures.ToArray();
        var (found, used) = (new HashSet<ReportColumn>(), new HashSet<CalculatedMeasure>());
        var pending = new Queue<ReportColumn>(columns);
        while (pending.Count > 0)
        {
            var column = pending.Dequeue();
            if (column.From is not { } from) Read(column.Model, ColumnContext.SourcesOf(column));
            else
            {
                Read(from.Model, [from.Field]);
                var model = metadata?.Invoke(from.Model);
                foreach (var measure in MeasureContext.Needed(from.Model, [from.Field], known.Where(m => m.Model == from.Model), model))
                    if (used.Add(measure)) Read(from.Model, MeasureFormula.References(measure.Formula));
            }
        }
        return ([.. all.Where(found.Contains)], [.. known.Where(used.Contains)]);

        void Read(string model, IEnumerable<string> names)
        {
            foreach (var column in all.Where(c => c.Model == model && names.Contains(c.Name)))
                if (found.Add(column)) pending.Enqueue(column);
        }
    }

    private static async Task<ColumnValues> ValuesAsync(ReportColumn column, RelatedValue from, SetSource source, IReadOnlyList<ReportColumn> all, CancellationToken cancellationToken)
    {
        if (ProblemOf(column, source, all) is { } problem) throw new VisualQueryException(problem);
        var relations = source.Relations!;
        var (key, isOne) = relations.KeyOf(column.Model, from.Model)!.Value;
        // One value for each row: read with the key it has here. Several: added up by the model that has them, for each key
        var name = isOne ? column.Model : from.Model;
        var asked = source.Model(name) as RelatedSemanticModel ?? new RelatedSemanticModel((QuerySemanticModel)source.Model(name)!, relations, source.Model);
        var (_, measures) = Behind([column], all, source.Measures, m => source.Model(m)?.Metadata);
        var query = isOne
            ? new AnalyticQuery([new(key), new(RelatedSemanticModel.NameOf(from.Model, from.Field))], [])
            : new AnalyticQuery([new(RelatedSemanticModel.NameOf(column.Model, key))], [new(from.Field, from.Aggregation)], Calculations: measures.Count > 0 ? [.. measures] : null);

        var identity = JsonSerializer.Serialize(new { column.Model, from, key, measures, DateTime.Today, Columns = all }, ReportSerializer.Options);
        var found = await relations.OnceAsync(asked.Model, identity, async () =>
        {
            var rows = (await asked.ExecuteAsync(query).ConfigureAwait(false)).Rows.Where(r => r[0] is not null && r[1] is not null).ToArray();
            return [new ColumnValues(key, [.. rows.Select(r => InvariantValue.Format(r[0])!)], [.. rows.Select(r => Written(r[1]!))])];
        }, cancellationToken).ConfigureAwait(false);
        return (ColumnValues)found[0];
    }

    // The day where it was, whatever the time zone of the machine
    private static string Written(object value) => InvariantValue.Format(value is DateTimeOffset date ? date.DateTime : value)!;
}

/// <summary>
/// The values of a column computed from a related model, or of one made from it, by the key of each row. In memory, they are looked up. A
/// database gets the keys of each value, so it only takes a few different values; what filters them becomes a filter on the keys.
/// </summary>
internal sealed class ColumnLookup
{
    /// <summary>More different values are too many conditions for a query.</summary>
    public const int MaxValues = 200;

    private readonly Dictionary<object, object?> _values;

    private ColumnLookup(string key, Type type, Dictionary<object, object?> values, object? blank) => (Key, Type, _values, Blank) = (key, type, values, blank);

    /// <summary>The column of the keys.</summary>
    public string Key { get; }

    /// <summary>The type of the values, which may be missing.</summary>
    public Type Type { get; }

    /// <summary>The value of the rows whose key is not there: missing, unless the column is made from it ("Others").</summary>
    public object? Blank { get; }

    public IEnumerable<KeyValuePair<object, object?>> Values => _values;

    public static ColumnLookup Read(ColumnValues values, DataType dataType, Type keyType)
    {
        var type = dataType switch { DataType.Number => typeof(double?), DataType.Date => typeof(DateTime?), DataType.Boolean => typeof(bool?), _ => typeof(string) };
        var found = new Dictionary<object, object?>();
        for (var i = 0; i < Math.Min(values.Keys.Count, values.Values.Count); i++)
            // A key that the column cannot hold is the one of no row
            if (InvariantValue.TryParse(values.Keys[i], keyType, out var key) && key is not null && InvariantValue.TryParse(values.Values[i], type, out var value)) found[key] = value;
        return new(values.Key, type, found, null);
    }

    /// <summary>The value of a key, for the queries in memory.</summary>
    public TValue? Find<TValue>(object? key) => (TValue?)(key is not null && _values.TryGetValue(key, out var value) ? value : Blank);

    /// <summary>A column computed from others that have the same keys.</summary>
    /// <param name="sources">The columns by their name.</param>
    /// <param name="build">Its value, from those of the others, as it is computed in memory.</param>
    public static ColumnLookup Make(IReadOnlyDictionary<string, ColumnLookup> sources, Func<Func<string, LambdaExpression>, LambdaExpression> build)
    {
        var names = sources.Keys.ToList();
        var row = Expression.Parameter(typeof(object?[]), "row");
        var body = build(name => Expression.Lambda(Expression.Convert(
            Expression.ArrayIndex(row, Expression.Constant(names.IndexOf(name))), sources[name].Type), row));
        var compute = Expression.Lambda<Func<object?[], object?>>(
            Expression.Convert(Expression.Invoke(body, row), typeof(object)), row).Compile();
        object? Of(object? key) => compute([.. names.Select(n => sources[n].Find<object>(key))]);
        var type = body.ReturnType.IsValueType && Nullable.GetUnderlyingType(body.ReturnType) is null ? typeof(Nullable<>).MakeGenericType(body.ReturnType) : body.ReturnType;
        return new(sources[names[0]].Key, type, sources.Values.SelectMany(s => s._values.Keys).Distinct().ToDictionary(k => k, Of), Of(null));
    }
}
