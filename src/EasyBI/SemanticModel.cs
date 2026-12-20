using System.Globalization;
using System.Linq.Expressions;
using System.Resources;

namespace EasyBI;

/// <summary>
/// Creates semantic models over the rows of a class: every property holding a value (text, number, date, boolean, enum) is a
/// column users can analyze, until the model hides it.
/// </summary>
public static class SemanticModel
{
    /// <summary>
    /// Creates a model over a shared IQueryable source. Except for LINQ to objects, queries run
    /// one after another: an EF Core DbContext does not support concurrent operations.
    /// </summary>
    public static QueryableSemanticModel<T> For<T>(IQueryable<T> source, string name, string? caption = null) =>
        new(() => new SourceLease<T>(source, null), serialize: source is not EnumerableQuery, inMemory: source is EnumerableQuery, name, caption ?? name);

    public static QueryableSemanticModel<T> For<T>(IEnumerable<T> source, string name, string? caption = null) =>
        For(source.AsQueryable(), name, caption);

    /// <summary>
    /// Creates a model that opens a dedicated context for each query (typically
    /// <c>IDbContextFactory.CreateDbContext</c>): the visuals of a dashboard run in parallel.
    /// </summary>
    public static QueryableSemanticModel<T> For<TContext, T>(
        Func<TContext> createContext,
        Func<TContext, IQueryable<T>> query,
        string name,
        string? caption = null)
        where TContext : IDisposable =>
        new(() =>
        {
            var context = createContext();
            return new SourceLease<T>(query(context), context);
        }, serialize: false, inMemory: false, name, caption ?? name);
}

/// <summary>Source lent for the duration of a query, with the context to dispose afterwards.</summary>
internal readonly record struct SourceLease<T>(IQueryable<T> Source, IDisposable? Owner) : IDisposable
{
    public void Dispose() => Owner?.Dispose();
}

/// <summary>
/// Semantic model over the rows of <typeparamref name="T"/>. Its columns are discovered from the class;
/// <see cref="Column{TValue}"/> names and formats them, <see cref="Hide"/> removes them, and the measures are declared. All are
/// expressions, which the engine then composes into GroupBy/Select.
/// </summary>
public sealed class QueryableSemanticModel<T> : QuerySemanticModel
{
    private readonly Func<SourceLease<T>> _acquire;
    private readonly SemaphoreSlim? _gate;
    private readonly string _name;
    private readonly string _caption;
    private readonly bool _inMemory;
    // What the code declares, in its order, then the columns found in the class that it does not mention
    private readonly List<FieldDescriptor> _declared = [];
    private readonly List<FieldDescriptor> _discovered = [];
    private readonly Dictionary<string, LambdaExpression> _selectors = [];
    private readonly List<HierarchyDescriptor> _hierarchies = [];
    // The names given to properties, by their path
    private readonly Dictionary<string, string> _names = [];
    private ResourceManager? _resources;
    private LocalizedMetadata? _metadata;

    internal QueryableSemanticModel(Func<SourceLease<T>> acquire, bool serialize, bool inMemory, string name, string caption)
    {
        _acquire = acquire;
        _gate = serialize ? new SemaphoreSlim(1, 1) : null;
        _name = name;
        _caption = caption;
        _inMemory = inMemory;
        foreach (var (column, selector) in ColumnDiscovery.Find(typeof(T), inMemory))
        {
            _discovered.Add(Describe(column, column, column, selector.ReturnType, null, null, Favorable.Higher));
            _selectors[column] = selector;
        }
    }

    private IEnumerable<FieldDescriptor> Fields => _declared.Concat(_discovered);

    /// <summary>Metadata in the current EasyBI language (captions are translated when <see cref="Localize"/> was called).</summary>
    public override ModelMetadata Metadata
    {
        get
        {
            var culture = EasyBILocalization.UICulture;
            if (_metadata is { } cached && (_resources is null || cached.Culture.Equals(culture)))
                return cached.Metadata;
            var metadata = new ModelMetadata(
                _name,
                Translate(_caption, culture),
                Fields.Select(f => f with { Caption = Translate(f.Caption, culture) }).ToArray())
            {
                Hierarchies = [.. _hierarchies.Select(h => h with { Caption = Translate(h.Caption, culture) })],
            };
            _metadata = new LocalizedMetadata(culture, metadata);
            return metadata;
        }
    }

    /// <summary>
    /// Translates the model's captions: every caption, given in code or the name of a discovered column, becomes a key looked up
    /// in <paramref name="resources"/> for the current EasyBI language; a missing key falls back to the caption itself.
    /// </summary>
    public QueryableSemanticModel<T> Localize(ResourceManager resources)
    {
        _resources = resources;
        _metadata = null;
        return this;
    }

    /// <summary>
    /// Says how a column reads: its caption, its format, how it is added up. A property of the class is a column without it; a
    /// path through other objects (<c>s => s.Product.Category</c>) or an expression (<c>s => s.Price * s.Quantity</c>) becomes
    /// one. The columns declared come first, in the order of the code.
    /// </summary>
    /// <param name="selector">The property, or the expression computing the value from a row.</param>
    /// <param name="caption">What users read; the name of the property by default.</param>
    /// <param name="aggregation">
    /// How its values are combined: numbers are summed by default, <see cref="Aggregation.None"/> for those users group by (a
    /// year, an age) and for identifiers.
    /// </param>
    /// <param name="format">.NET format of its numbers once aggregated ("N0"); a column grouped by shows its values as they are.</param>
    /// <param name="name">
    /// Its name in reports, the path of the property by default (<c>Product.Category</c>). An expression needs one, and so does
    /// the same property declared a second time, to be both added up and grouped by.
    /// </param>
    /// <param name="favorable">Which way a change is good: up, or down for a cost.</param>
    /// <exception cref="InvalidOperationException">The name is already declared, or a formula declared before reads the column.</exception>
    public QueryableSemanticModel<T> Column<TValue>(
        Expression<Func<T, TValue>> selector,
        string? caption = null,
        Aggregation? aggregation = null,
        string? format = null,
        string? name = null,
        Favorable favorable = Favorable.Higher)
    {
        var path = PathOf(selector);
        name ??= path ?? throw new ArgumentException("Cannot infer the field name: specify the 'name' parameter.", nameof(selector));
        var property = path?.Substring(path.LastIndexOf('.') + 1) ?? name;
        if (path is not null && path != name && !_names.ContainsKey(path)) _names[path] = name;
        // Declared under another name, the property is not a second column under its own
        return Add(Describe(name, caption ?? property, property, typeof(TValue), aggregation, format, favorable), path is null ? selector : ColumnDiscovery.Optional(selector, _inMemory), replaces: path);
    }

    /// <summary>
    /// Declares a hierarchy, from the widest column to the finest (region, city, shop): users go down it level by level on the
    /// axis of a visual. Dates have one by year, quarter, month and day without declaring it.
    /// </summary>
    /// <param name="caption">What users read.</param>
    /// <param name="name">Its name in reports.</param>
    /// <param name="levels">At least two columns of the model, declared or discovered.</param>
    /// <exception cref="ArgumentException">A level is not a column of the model, or is there twice.</exception>
    public QueryableSemanticModel<T> Hierarchy(string caption, string name, params Expression<Func<T, object?>>[] levels) =>
        Hierarchy(caption, name, [.. levels.Select(level =>
        {
            var path = ColumnOf(level) ?? throw new ArgumentException($"'{level}' is not a property.", nameof(levels));
            return new FieldRef(Fields.All(f => f.Name != path) && _names.TryGetValue(path, out var column) ? column : path);
        })]);

    /// <summary>
    /// Declares a hierarchy whose levels are given by the names of the columns, with a granularity for dates (year, then month).
    /// Under the name of a column of dates, it replaces the one the column has by itself.
    /// </summary>
    /// <inheritdoc cref="Hierarchy(string, string, Expression{Func{T, object}}[])"/>
    public QueryableSemanticModel<T> Hierarchy(string caption, string name, params FieldRef[] levels)
    {
        if (_hierarchies.Any(h => h.Name == name)) throw new InvalidOperationException($"Hierarchy '{name}' is already declared.");
        if (levels.Length < 2) throw new ArgumentException($"The hierarchy '{name}' needs at least two levels.", nameof(levels));
        foreach (var level in levels)
        {
            if (Fields.FirstOrDefault(f => f.Name == level.Field) is not { Kind: FieldKind.Column } column)
                throw new ArgumentException($"'{level.Field}' is not a column of '{_name}'.", nameof(levels));
            if (level.Grain != DateGrain.None && column.DataType != DataType.Date)
                throw new ArgumentException($"'{level.Field}' is not a date.", nameof(levels));
        }
        if (levels.Select(l => l.Key).Distinct().Count() < levels.Length) throw new ArgumentException($"The hierarchy '{name}' has a level twice.", nameof(levels));
        _hierarchies.Add(new HierarchyDescriptor(name, caption, levels));
        _metadata = null;
        return this;
    }

    /// <summary>
    /// Removes discovered columns from the model: users do not see them, and no report nor request can read them. The
    /// expressions of the model itself still can.
    /// </summary>
    /// <exception cref="ArgumentException">The model has discovered no such column, or declares it.</exception>
    /// <exception cref="InvalidOperationException">A formula declared before reads the column.</exception>
    public QueryableSemanticModel<T> Hide(params Expression<Func<T, object?>>[] columns)
    {
        foreach (var column in columns)
        {
            var path = ColumnOf(column);
            if (path is null || _discovered.All(f => f.Name != path))
                throw new ArgumentException($"'{path ?? column.ToString()}' is not a discovered column of '{_name}'.", nameof(columns));
            RemoveDiscovered(path);
        }
        return this;
    }

    /// <summary>
    /// Removes the discovered columns that the code has not mentioned so far: users only see what the model declares, and a
    /// property added to the class later stays out until it is declared.
    /// </summary>
    /// <exception cref="InvalidOperationException">A formula declared before reads one of the columns.</exception>
    public QueryableSemanticModel<T> HideOtherColumns()
    {
        foreach (var column in _discovered.ToList()) RemoveDiscovered(column.Name);
        return this;
    }

    /// <summary>
    /// Measure computed from the rows of each group, such as <c>g => g.Sum(s => s.Margin) - g.Sum(s => s.Cost)</c>. The
    /// expression runs inside the query (in SQL with EF Core), so sorting and Top apply to it; the end user cannot change
    /// its aggregation. Guard divisions (or use <see cref="Ratio{TNumerator, TDenominator}"/>): some databases fail on a
    /// division by zero.
    /// </summary>
    public QueryableSemanticModel<T> Measure<TValue>(
        Expression<Func<IEnumerable<T>, TValue>> aggregate,
        string caption,
        string name,
        string? format = null,
        Favorable favorable = Favorable.Higher) =>
        Add(new FieldDescriptor(name, caption, FieldKind.Measure, DataType.Number, Format: format, IsCalculated: true) { Favorable = favorable }, aggregate);

    /// <summary>
    /// Ratio of two sums for each group: margin rate (margin / revenue), average basket (revenue / <c>_ => 1</c>)...
    /// Summing before dividing gives the right ratio of a group, unlike averaging the rows' ratios. Empty when the
    /// denominator sums to zero.
    /// </summary>
    public QueryableSemanticModel<T> Ratio<TNumerator, TDenominator>(
        Expression<Func<T, TNumerator>> numerator,
        Expression<Func<T, TDenominator>> denominator,
        string caption,
        string name,
        string? format = null,
        Favorable favorable = Favorable.Higher)
    {
        var rows = Expression.Parameter(typeof(IEnumerable<T>), "g");
        Expression Sum(LambdaExpression selector) => Expression.Convert(
            Expression.Call(typeof(Enumerable), nameof(Enumerable.Sum), [typeof(T)], rows, TypeMapping.Summable(selector)), typeof(double?));
        var (top, bottom) = (Sum(numerator), Sum(denominator));
        var ratio = Expression.Condition(
            Expression.Equal(bottom, Expression.Constant(0d, typeof(double?))),
            Expression.Constant(null, typeof(double?)),
            Expression.Divide(top, bottom));
        return Measure(Expression.Lambda<Func<IEnumerable<T>, double?>>(ratio, rows), caption, name, format, favorable);
    }

    /// <summary>
    /// Measure computed by a formula, written as the end user writes them (<see cref="MeasureFormula"/>) with the names
    /// of the columns, and of the measures declared before it: <c>"[Margin] / [Amount]"</c>,
    /// <c>"SUM([Amount]; [Channel] = \"Web\")"</c>. It runs inside the query like a measure in C#, and the end user can read
    /// and rewrite it in the application (the rewritten formula is saved with the report).
    /// </summary>
    /// <exception cref="ArgumentException">The formula is not valid for the fields declared so far.</exception>
    public QueryableSemanticModel<T> Measure(string formula, string caption, string name, string? format = null, Favorable favorable = Favorable.Higher)
    {
        if (MeasureFormula.Validate(formula, new ModelMetadata(_name, _caption, Fields.Where(f => f.Name != name).ToArray())) is { } problem)
            throw new ArgumentException($"Invalid formula for '{name}': {problem}", nameof(formula));
        return Add(new FieldDescriptor(name, caption, FieldKind.Measure, DataType.Number, Format: format, IsCalculated: true, Formula: formula) { Favorable = favorable }, null);
    }

    /// <summary>Measure that counts rows.</summary>
    public QueryableSemanticModel<T> Count(string caption, string name = "Count") =>
        Add(new FieldDescriptor(name, caption, FieldKind.Measure, DataType.Number, Aggregation.Count, "N0"),
            (Expression<Func<T, int>>)(_ => 1));

    public override Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default) =>
        RunAsync(source =>
        {
            var (metadata, selectors) = With(query.Columns);
            return QueryEngine<T>.ExecuteAsync(source, metadata, selectors, Aggregations, query, cancellationToken);
        }, cancellationToken);

    internal override Task<MeasureParts> ExecutePartsAsync(AnalyticQuery query, CancellationToken cancellationToken) =>
        RunAsync(source =>
        {
            var (metadata, selectors) = With(query.Columns);
            return QueryEngine<T>.ExecutePartsAsync(source, metadata, selectors, Aggregations, query, cancellationToken);
        }, cancellationToken);

    public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) =>
        RunAsync(source =>
        {
            var (metadata, selectors) = With(request.Columns);
            var name = metadata.GetField(request.Field).Name;
            return selectors is ColumnSelectors made && made.LookupOf(name) is { } lookup ? FromKeysAsync(lookup)
                : QueryEngine<T>.DistinctValuesAsync(source, selectors[name], request, cancellationToken);

            // There may be too many of them for the database, which gives the keys
            async Task<DistinctValues> FromKeysAsync(ColumnLookup values) => values.Of(
                (await QueryEngine<T>.DistinctValuesAsync(source, values.Keys, new(request.Field) { Limit = int.MaxValue - 1 }, cancellationToken).ConfigureAwait(false)).Values, request);
        }, cancellationToken);

    // The fields of a query: those of the model, and the columns of the report it brings
    private (ModelMetadata Metadata, IReadOnlyDictionary<string, LambdaExpression> Selectors) With(IReadOnlyList<ReportColumn>? columns)
    {
        if (columns is not { Count: > 0 }) return (Metadata, _selectors);
        var metadata = ColumnContext.Apply(Metadata, columns);
        return (metadata, ColumnExpressions.Extend(_selectors, metadata, columns, _inMemory));
    }

    private Task<TResult> RunAsync<TResult>(Func<IQueryable<T>, Task<TResult>> run, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            if (_gate is not null) await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using var lease = _acquire();
                return await run(lease.Source).ConfigureAwait(false);
            }
            finally
            {
                _gate?.Release();
            }
        }, cancellationToken);

    private static FieldDescriptor Describe(string name, string caption, string property, Type type, Aggregation? aggregation, string? format, Favorable favorable)
    {
        var dataType = TypeMapping.ToDataType(type);
        if (aggregation is null && dataType == DataType.Number && !ColumnDiscovery.IsIdentifier(property, type)) aggregation = Aggregation.Sum;
        return aggregation is null || aggregation == Aggregation.None
            ? new FieldDescriptor(name, caption, FieldKind.Column, dataType, Format: format) { Favorable = favorable }
            : new FieldDescriptor(name, caption, FieldKind.Column, dataType, aggregation, format) { Favorable = favorable };
    }

    // A formula measure has no selector: the engine builds it from its formula
    private QueryableSemanticModel<T> Add(FieldDescriptor field, LambdaExpression? selector, string? replaces = null)
    {
        if (_declared.Any(f => f.Name == field.Name))
            throw new InvalidOperationException($"Field '{field.Name}' is already declared.");
        if (replaces is not null) RemoveDiscovered(replaces, field);
        RemoveDiscovered(field.Name, field); // what the code declares wins
        _declared.Add(field);
        if (selector is not null) _selectors[field.Name] = selector;
        _metadata = null;
        return this;
    }

    private void RemoveDiscovered(string name, FieldDescriptor? replacement = null)
    {
        if (_discovered.All(f => f.Name != name)) return;
        // The formula would compute something else, or itself when it reads a measure that reads it
        if (_declared.FirstOrDefault(f => f.Formula is { } formula && MeasureFormula.References(formula).Contains(name)) is { } reader)
            throw new InvalidOperationException($"The formula of '{reader.Name}' reads the column '{name}': declare or hide the column before the formula.");
        // A column declared under the same name is still the level
        if (replacement is not { Kind: FieldKind.Column } || replacement.Name != name)
            if (_hierarchies.FirstOrDefault(h => h.Levels.Any(l => l.Field == name)) is { } hierarchy)
                throw new InvalidOperationException($"The hierarchy '{hierarchy.Name}' uses the column '{name}': declare or hide the column before the hierarchy.");
        _discovered.RemoveAll(f => f.Name == name);
        _selectors.Remove(name);
        _metadata = null;
    }

    private string Translate(string caption, CultureInfo culture) =>
        _resources?.GetString(caption, culture) ?? caption;

    private sealed record LocalizedMetadata(CultureInfo Culture, ModelMetadata Metadata);

    // The path of a column returned as an object: a number or a date is boxed
    private static string? ColumnOf(Expression<Func<T, object?>> column) =>
        PathOf(column.Body is UnaryExpression { NodeType: ExpressionType.Convert } boxed ? Expression.Lambda(boxed.Operand, column.Parameters) : column);

    // "Product.Category" for s => s.Product.Category; null for what is not a path of properties
    private static string? PathOf(LambdaExpression selector)
    {
        var parts = new Stack<string>();
        var current = selector.Body;
        while (current is MemberExpression member)
        {
            parts.Push(member.Member.Name);
            current = member.Expression;
        }
        return current is ParameterExpression && parts.Count > 0 ? string.Join(".", parts) : null;
    }
}
