using System.Globalization;
using System.Text.Json;

namespace EasyBI;

/// <summary>
/// The relations between the models of an application. The filters of a page and the selections made in its visuals go through
/// them: a filter on the customers becomes, for the visuals of the sales, one on the customers it keeps. The keys are asked to
/// the model the filter is on, once for the same filters until <see cref="Refresh"/>, so that each model may come from a source
/// of its own.
/// </summary>
public sealed class RelationContext
{
    // Enough for the states a user goes back to; the keys of older ones are asked again
    private const int CacheSize = 64;

    // Replaced rather than changed: visuals read it from the threads of their queries
    private IReadOnlyList<ModelRelation> _relations = [];
    private readonly Dictionary<(ISemanticModel Model, string Request), Task<IReadOnlyList<object>>> _keys = [];
    private readonly object _gate = new();

    public IReadOnlyList<ModelRelation> Relations => _relations;

    /// <summary>Adds a relation.</summary>
    /// <exception cref="ArgumentException">It relates a model to itself, or two models already related.</exception>
    public void Add(ModelRelation relation)
    {
        if (relation.Model == relation.To) throw new ArgumentException($"'{relation.Model}' cannot be related to itself.", nameof(relation));
        if (_relations.Any(r => r.Model == relation.Model && r.To == relation.To || r.Model == relation.To && r.To == relation.Model))
            throw new ArgumentException($"'{relation.Model}' and '{relation.To}' are already related.", nameof(relation));
        _relations = [.. _relations, relation];
        // Another path may lead from a model to the other
        Refresh();
    }

    /// <summary>Forgets the keys already asked for: the data of a model changed.</summary>
    public void Refresh()
    {
        lock (_gate) _keys.Clear();
    }

    /// <summary>
    /// How many rows of <paramref name="other"/> a row of <paramref name="model"/> has, directly or through others: one customer for a sale, several
    /// sales for a customer. Null when no relation says so.
    /// </summary>
    public RelationSide? SideOf(string model, string other) =>
        PathOf(model, other, [model]) is not null ? RelationSide.One : PathOf(other, model, [other]) is not null ? RelationSide.Many : null;

    /// <summary>The column of <paramref name="model"/> that its rows are known by in <paramref name="other"/>, and whether they have one row there.</summary>
    internal (string Field, bool IsOne)? KeyOf(string model, string other) =>
        PathOf(model, other, [model]) is { } up ? (up[0].Field, true) : PathOf(other, model, [other]) is { } down ? (down[down.Count - 1].ToField, false) : null;

    /// <summary>The models on the way between two related ones, themselves included.</summary>
    internal IReadOnlyList<string> Between(string model, string other) =>
        (PathOf(model, other, [model]) ?? PathOf(other, model, [other]) ?? []).SelectMany(r => new[] { r.Model, r.To }).Distinct().ToArray();

    // The relations from a model to one that has a single row for each of its own, the shortest way
    private IReadOnlyList<ModelRelation>? PathOf(string from, string to, IReadOnlyList<string> seen) =>
        _relations.Where(r => r.Model == from && !seen.Contains(r.To))
            .Select(r => r.To == to ? [r] : PathOf(r.To, to, [.. seen, r.To]) is { } next ? (IReadOnlyList<ModelRelation>)[r, .. next] : null)
            .OfType<IReadOnlyList<ModelRelation>>().OrderBy(p => p.Count).FirstOrDefault();

    /// <summary>Whether the filters of <paramref name="from"/> reach <paramref name="model"/>, directly or through others.</summary>
    public bool Reaches(string from, string model) => Reaches(from, model, [model]);

    /// <summary>
    /// Whether the filters of <paramref name="from"/> reach <paramref name="model"/> in several ways: the country of a sale may be the one
    /// of its customer or of its store.
    /// </summary>
    internal bool IsAmbiguous(string from, string model)
    {
        return Count(model, [model]) > 1;

        int Count(string name, IReadOnlyList<string> path) => Into(name, path).Sum(link => link.Other == from ? 1 : Count(link.Other, [.. path, link.Other]));
    }

    private bool Reaches(string from, string model, IReadOnlyList<string> path) =>
        Into(model, path).Any(link => link.Other == from || Reaches(from, link.Other, [.. path, link.Other]));

    /// <summary>
    /// The filters that the related models add to <paramref name="model"/>, with the values of the variables they use. None when
    /// nothing filters the models it depends on.
    /// </summary>
    /// <param name="model">The model about to be queried.</param>
    /// <param name="filters">The filters of each model by its name: those of the page, the selections of the other visuals.</param>
    /// <param name="source">Where the models are.</param>
    /// <param name="variables">The variables of the report, which the filters may use.</param>
    /// <param name="cancellationToken">Stops waiting for the keys.</param>
    public Task<IReadOnlyList<FilterSpec>> FiltersAsync(string model, Func<string, IEnumerable<FilterSpec>> filters, SetSource source,
        VariableContext? variables = null, CancellationToken cancellationToken = default)
    {
        // Read now, on the thread of the caller: the user may change them while the keys are asked for
        var now = _relations.SelectMany(r => new[] { r.Model, r.To }).Distinct().Where(m => m != model && Reaches(m, model)).ToDictionary(m => m, m => filters(m).ToArray());
        return FiltersAsync(model, m => now[m], source with { Measures = [.. source.Measures] }, variables, [model], cancellationToken);
    }

    private async Task<IReadOnlyList<FilterSpec>> FiltersAsync(string model, Func<string, IEnumerable<FilterSpec>> filters, SetSource source,
        VariableContext? variables, IReadOnlyList<string> path, CancellationToken cancellationToken)
    {
        var added = new List<FilterSpec>();
        foreach (var (other, otherField, field, isOne) in Into(model, path))
        {
            // The application may register some of its models only
            if (source.Model(other) is not { } related) continue;
            var metadata = related.Metadata;
            var measures = source.Measures.Where(m => m.Model == other).ToArray();
            var own = new List<FilterSpec>();
            // A filter on a value is one on the groups of each visual: it keeps no row
            foreach (var filter in filters(other).Where(f => !NumericFilters.IsOnGroups(f, metadata, measures)))
            {
                if (variables is null) own.Add(filter);
                else if (variables.CanFilter(filter, source)) own.Add(await variables.ResolveValuesAsync(filter, source, cancellationToken).ConfigureAwait(false));
            }
            var passed = await FiltersAsync(other, filters, source, variables, [.. path, other], cancellationToken).ConfigureAwait(false);
            if (own.Count == 0 && passed.Count == 0) continue;
            // The customers are given: no need to ask for them
            if (passed.Count == 0 && own.All(f => GivesKeys(f, otherField, isOne)))
                added.AddRange(own.Select(f => OnField(f, field)));
            else
            {
                var kept = await KeysAsync(related, otherField, [.. own, .. passed], cancellationToken).ConfigureAwait(false);
                // A sale without a customer, or of an unknown one, has a blank country: it stays with the filters that keep the blank ones
                if (isOne && own.Concat(passed).All(KeepsBlank))
                {
                    var all = await KeysAsync(related, otherField, [], cancellationToken).ConfigureAwait(false);
                    added.Add(new FilterSpec(field, FilterOperator.NotIn, [.. all.Except(kept)]));
                }
                else added.Add(new FilterSpec(field, FilterOperator.In, kept));
            }
        }
        return added;
    }

    // Whether a filter lists the values of the column in common. Neither model has one row for each of them when the filters go to the
    // one side: their columns are the same one, its missing values included
    private static bool GivesKeys(FilterSpec filter, string field, bool isOne) => filter.Operator switch
    {
        // A year is not the days that have sales
        FilterOperator.In => filter.Field == field && filter.Grain == DateGrain.None && (!isOne || !filter.Values.Contains(null)),
        FilterOperator.AnyOf => !isOne && (filter.Alternatives ?? []).All(group => group.All(f => GivesKeys(f, field, isOne))),
        _ => false,
    };

    private static FilterSpec OnField(FilterSpec filter, string field) =>
        filter.Operator == FilterOperator.AnyOf
            ? filter with { Alternatives = filter.Alternatives?.Select(group => (IReadOnlyList<FilterSpec>)[.. group.Select(f => OnField(f, field))]).ToArray() }
            : filter with { Field = field };

    // Whether a row with no value in any column matches
    private static bool KeepsBlank(FilterSpec filter) => filter.Operator switch
    {
        FilterOperator.In => filter.Values.Contains(null),
        FilterOperator.NotIn => !filter.Values.Contains(null),
        FilterOperator.AnyOf => (filter.Alternatives ?? []).Any(group => group.All(KeepsBlank)),
        _ => false,
    };

    // The models whose filters apply to a model, with the column in common in each, and whether it has one row for each value
    internal IEnumerable<(string Other, string OtherField, string Field, bool IsOne)> Into(string model, IReadOnlyList<string> path) =>
        _relations.Where(r => r.Model == model).Select(r => (r.To, r.ToField, r.Field, true))
            .Concat(_relations.Where(r => r.BothWays && r.To == model).Select(r => (r.Model, r.Field, r.ToField, false)))
            .Where(link => !path.Contains(link.Item1));

    /// <summary>
    /// The values of the column in common that have no row on the one side, as filters have them: a sale of an unknown customer is with
    /// those without a customer.
    /// </summary>
    internal async Task<IReadOnlyList<string?>> StraysAsync(ISemanticModel many, string field, ISemanticModel one, string oneField, CancellationToken cancellationToken)
    {
        var known = (await ValuesAsync(one, oneField, [], cancellationToken).ConfigureAwait(false)).Select(InvariantValue.KeyOf).ToHashSet();
        return [.. (await ValuesAsync(many, field, [], cancellationToken).ConfigureAwait(false)).Where(v => !known.Contains(InvariantValue.KeyOf(v))).Select(InvariantValue.Format)];
    }

    private async Task<IReadOnlyList<string?>> KeysAsync(ISemanticModel model, string field, IReadOnlyList<FilterSpec> filters, CancellationToken cancellationToken) =>
        [.. (await ValuesAsync(model, field, filters, cancellationToken).ConfigureAwait(false)).Select(InvariantValue.Format)];

    /// <summary>The values of a column kept by filters, but the missing one; asked once.</summary>
    internal async Task<IReadOnlyList<object>> ValuesAsync(ISemanticModel model, string field, IReadOnlyList<FilterSpec> filters, CancellationToken cancellationToken)
    {
        var axis = new FieldRef(field);
        var visual = new VisualDefinition { Id = "keys", Model = model.Metadata.Name, Type = VisualType.Table, Axis = [axis], Filters = filters, Sort = new SortSpec(axis.Key) };
        return await AskAsync(model, visual, result =>
        {
            var column = result.IndexOf(axis.Key);
            // A missing value is not a value in common
            return [.. result.Rows.Select(r => r[column]).OfType<object>()];
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether a model has one row for each value of a column, as a calendar has for each day; asked once.</summary>
    internal async Task<bool> IsKeyAsync(ISemanticModel model, string field, CancellationToken cancellationToken)
    {
        var visual = new VisualDefinition
        {
            Id = "key", Model = model.Metadata.Name, Type = VisualType.Kpi,
            Values = [new(field, Aggregation.Count), new(field, Aggregation.DistinctCount)],
        };
        var counts = await AskAsync(model, visual, result => [.. (result.Rows.FirstOrDefault() ?? []).Select(v => (object)Convert.ToDouble(v ?? 0, CultureInfo.InvariantCulture))], cancellationToken).ConfigureAwait(false);
        // Without rows, there is nothing to count
        return counts.Distinct().Count() <= 1;
    }

    private Task<IReadOnlyList<object>> AskAsync(ISemanticModel model, VisualDefinition visual, Func<ResultSet, IReadOnlyList<object>> read, CancellationToken cancellationToken) =>
        // The periods relative to today are not the same tomorrow
        OnceAsync(model, JsonSerializer.Serialize(new { visual, DateTime.Today, Columns = ColumnSemanticModel.KeyOf(model) }, ReportSerializer.Options),
            async () => read((await model.GetDataAsync(visual.ToDataRequest(model.Metadata)).ConfigureAwait(false)).Result), cancellationToken);

    /// <summary>What a model answers to a request, asked once until <see cref="Refresh"/>.</summary>
    internal async Task<IReadOnlyList<object>> OnceAsync(ISemanticModel model, string request, Func<Task<IReadOnlyList<object>>> ask, CancellationToken cancellationToken)
    {
        var key = (ColumnSemanticModel.SourceOf(model), request);
        Task<IReadOnlyList<object>> task;
        lock (_gate)
        {
            if (!_keys.TryGetValue(key, out task!) || task.IsFaulted || task.IsCanceled)
            {
                if (_keys.Count >= CacheSize) _keys.Clear();
                // Shared by every visual of the page: none of them cancels it for the others
                _keys[key] = task = ask();
            }
        }
        return await VariableContext.WithCancellation(task, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>How many rows of a related model a row has (see <see cref="RelationContext.SideOf"/>).</summary>
public enum RelationSide { One, Many }
