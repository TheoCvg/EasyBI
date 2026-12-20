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
        // Every model on the way runs queries, but the one of the column when it only has its keys in the others
        foreach (var name in source.Relations.Between(column.Model, from.Model).Where(m => side == RelationSide.One || m != column.Model))
            if (source.Model(name) is var asked and not QuerySemanticModel) return Strings.Format(Strings.RelatedNotQueryable, asked?.Metadata.Caption ?? name);
        if (side == RelationSide.One ? source.Relations.IsAmbiguous(from.Model, column.Model) : source.Relations.IsAmbiguous(column.Model, from.Model)) return Problem(Strings.RelatedColumnPaths);
        // Its own columns, without those that the related model has from others
        var metadata = RelatedSemanticModel.PartOf(related.Metadata, from.Model);
        var field = MeasureContext.FieldOf(metadata, source.Measures.Where(m => m.Model == from.Model), from.Field);
        if (field is null) return Problem(Strings.RelatedColumnNoField);
        if (side == RelationSide.One && (field.Kind == FieldKind.Measure || from.Aggregation is not null)) return Problem(Strings.RelatedColumnOneValue);
        if (side == RelationSide.One ? from.Type != field.DataType : from.Type != DataType.Number) return Problem(Strings.RelatedColumnNoField);
        var (columns, measures) = Behind([column], [.. all.Where(c => (c.Model, c.Name) != (column.Model, column.Name)), column], source.Measures, m => source.Model(m)?.Metadata);
        // The measures of several models: each of them must have a value for each key. Those behind the columns it reads have keys of their own
        string[] names = [from.Model, .. RelatedSemanticModel.OthersIn(related.Metadata)];
        var read = MeasureContext.Needed(from.Model, [from.Field], source.Measures, related.Metadata);
        foreach (var name in read.SelectMany(m => MeasureFormula.References(m.Formula).Select(r => RelatedSemanticModel.Locate(m.Model, r, names,
                     n => source.Model(m.Model)?.Metadata.Fields.Any(f => f.Name == n && f.Model is null) == true).Model)).Distinct().Where(n => n != from.Model))
        {
            var other = source.Model(name);
            if (other is not QuerySemanticModel) return Strings.Format(Strings.RelatedNotQueryable, other?.Metadata.Caption ?? name);
            if (name == column.Model) continue;
            // As the query groups it: filters that reach a model both ways do not give one key to each of its rows
            var key = new FieldRef(RelatedSemanticModel.NameOf(column.Model, source.Relations.KeyOf(column.Model, from.Model)!.Value.Field));
            var asked = new RelatedSemanticModel((related as RelatedSemanticModel)?.Model ?? (QuerySemanticModel)related, source.Relations, source.Model);
            if (!asked.HasPlace(name, key)) return Strings.Format(Strings.RelatedColumnNoRelation, column.Caption, other.Metadata.Caption, from.Field);
            if (source.Relations.IsAmbiguous(column.Model, name)) return Strings.Format(Strings.RelatedColumnPaths, column.Caption, other.Metadata.Caption, from.Field);
        }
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
                foreach (var measure in MeasureContext.Needed(from.Model, [from.Field], known, model))
                    if (used.Add(measure)) Read(measure.Model, MeasureFormula.References(measure.Formula));
            }
        }
        return ([.. all.Where(found.Contains)], [.. known.Where(used.Contains)]);

        void Read(string model, IEnumerable<string> names)
        {
            foreach (var column in all.Where(c => names.Contains(RelatedSemanticModel.NameIn(model, c.Model, c.Name))))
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
            : new AnalyticQuery([new(RelatedSemanticModel.NameOf(column.Model, key))], [new(from.Field, from.Aggregation)], Calculations: measures.Count > 0 ? [.. measures.Select(m => m with { Name = RelatedSemanticModel.NameIn(from.Model, m.Model, m.Name) })] : null);

        var identity = JsonSerializer.Serialize(new { column.Model, from, key, measures, DateTime.Today, Columns = all }, ReportSerializer.Options);
        var found = await relations.OnceAsync(asked.Model, identity, async () =>
        {
            var rows = (await asked.ExecuteAsync(query).ConfigureAwait(false)).Rows.Where(r => r[0] is not null && r[1] is not null).ToArray();
            // A measure in C# may give a date
            if (rows.Any(r => TypeMapping.ToDataType(r[1]!.GetType()) != from.Type))
                throw new VisualQueryException(Strings.Format(Strings.RelatedColumnNoField, column.Caption, source.Model(from.Model)!.Metadata.Caption, from.Field));
            return [new ColumnValues(key, [.. rows.Select(r => Written(r[0]!))], [.. rows.Select(r => Written(r[1]!))])];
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

    private ColumnLookup(string key, LambdaExpression keys, Type type, Dictionary<object, object?> values, object? blank) =>
        (Key, Keys, Type, _values, Blank) = (key, keys, type, values, blank);

    /// <summary>The column of the keys.</summary>
    public string Key { get; }

    /// <summary>The key of a row: the value of that column, without its time zone for a date that has one.</summary>
    public LambdaExpression Keys { get; }

    /// <summary>The type of the values, which may be missing.</summary>
    public Type Type { get; }

    /// <summary>The value of the rows whose key is not there: missing, unless the column is made from it ("Others").</summary>
    public object? Blank { get; }

    public IEnumerable<KeyValuePair<object, object?>> Values => _values;

    public static ColumnLookup Read(ColumnValues values, DataType dataType, LambdaExpression column)
    {
        var keys = Keyed(column);
        var type = dataType switch { DataType.Number => typeof(double?), DataType.Date => typeof(DateTime?), DataType.Boolean => typeof(bool?), _ => typeof(string) };
        var found = new Dictionary<object, object?>();
        for (var i = 0; i < Math.Min(values.Keys.Count, values.Values.Count); i++)
            // A key that the column cannot hold is the one of no row
            if (InvariantValue.TryParse(values.Keys[i], keys.ReturnType, out var key) && key is not null && InvariantValue.TryParse(values.Values[i], type, out var value)) found[key] = value;
        return new(values.Key, keys, type, found, null);
    }

    // The same day at two places is one day of a calendar
    private static LambdaExpression Keyed(LambdaExpression column)
    {
        if (column.ReturnType == typeof(DateTimeOffset)) return Expression.Lambda(Expression.Property(column.Body, nameof(DateTimeOffset.DateTime)), column.Parameters);
        if (column.ReturnType != typeof(DateTimeOffset?)) return column;
        var date = Expression.Property(Expression.Property(column.Body, nameof(Nullable<DateTimeOffset>.Value)), nameof(DateTimeOffset.DateTime));
        return Expression.Lambda(Expression.Condition(Expression.Equal(column.Body, Expression.Constant(null, column.ReturnType)),
            Expression.Constant(null, typeof(DateTime?)), Expression.Convert(date, typeof(DateTime?))), column.Parameters);
    }

    /// <summary>The different values of the column for the keys that rows have, in order.</summary>
    public DistinctValues Of(IEnumerable<object?> keys, DistinctValuesRequest request)
    {
        var values = keys.Select(Find<object>).Distinct();
        if (Type == typeof(string) && request.Search?.Trim() is { Length: > 0 } search)
            values = values.Where(v => v is string text && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        var found = values.OrderBy(v => v, Comparer<object?>.Default).ToArray();
        var limit = Math.Max(0, request.Limit);
        return new([.. found.Take(limit)], found.Length > limit);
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
        return new(sources[names[0]].Key, sources[names[0]].Keys, type, sources.Values.SelectMany(s => s._values.Keys).Distinct().ToDictionary(k => k, Of), Of(null));
    }
}
