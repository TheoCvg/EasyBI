using System.Globalization;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// A model with the fields of those related to it: a visual of the sales shows them by the country of their customer, next to the
/// budget of that country. A field of another model has its name in front (<c>customers.Country</c>, <see cref="NameOf"/>).
/// Each model runs its own query, grouped by the columns it has in common with the others, and the results are put together here.
/// What cannot be computed so (a distinct count over groups put together) is refused: <see cref="VisualQueryException"/>.
/// </summary>
/// <param name="model">The model the visual is of.</param>
/// <param name="relations">The relations between the models.</param>
/// <param name="models">The models by their name, without the fields of the others; null for one that is not there.</param>
public sealed class RelatedSemanticModel(QuerySemanticModel model, RelationContext relations, Func<string, ISemanticModel?> models) : QuerySemanticModel
{
    private Tuple<ModelMetadata[], ModelMetadata>? _metadata;

    /// <summary>The model, without the fields of the others.</summary>
    public QuerySemanticModel Model => model;

    private string Own => model.Metadata.Name;

    /// <summary>The name that a visual gives to a field of another model than its own.</summary>
    public static string NameOf(string model, string field) => $"{model}.{field}";

    /// <summary>The name that a visual of a model gives to a field, a measure or a hierarchy of <paramref name="model"/>.</summary>
    internal static string NameIn(string visualModel, string model, string name) => visualModel == model ? name : NameOf(model, name);

    /// <summary>The other models whose fields <paramref name="metadata"/> has.</summary>
    internal static IReadOnlyList<string> OthersIn(ModelMetadata? metadata) =>
        metadata is null ? [] : [.. metadata.Fields.Select(f => f.Model).OfType<string>().Distinct()];

    /// <summary>What <paramref name="metadata"/> has of one of its models, under the names of that model.</summary>
    internal static ModelMetadata PartOf(ModelMetadata metadata, string model)
    {
        if (OthersIn(metadata).Count == 0) return metadata.Name == model ? metadata : new(model, model, []);
        var prefix = model == metadata.Name ? "" : NameOf(model, "");
        var fields = metadata.Fields.Where(f => (f.Model ?? metadata.Name) == model).ToArray();
        return new(model, model == metadata.Name ? metadata.Caption : model, [.. fields.Select(f => f with { Name = f.Name.Substring(prefix.Length), Model = null })])
        {
            Hierarchies = [.. metadata.Hierarchies.Where(h => fields.Any(f => f.Name == h.Levels[0].Field)).Select(h =>
                new HierarchyDescriptor(h.Name.Substring(prefix.Length), h.Caption, [.. h.Levels.Select(l => l with { Field = l.Field.Substring(prefix.Length) })]))],
        };
    }

    /// <summary>The fields of the model, then those of the models related to it, directly or through others.</summary>
    public override ModelMetadata Metadata
    {
        get
        {
            ModelMetadata[] sources = [model.Metadata, .. Others().Select(m => m.Metadata)];
            // The same as long as those of the models are: it is read for each field of a visual
            if (_metadata is { } known && known.Item1.Length == sources.Length && known.Item1.Zip(sources, ReferenceEquals).All(same => same)) return known.Item2;
            var metadata = Combine(sources[0], sources.Skip(1).ToArray());
            _metadata = Tuple.Create(sources, metadata);
            return metadata;
        }
    }

    private static ModelMetadata Combine(ModelMetadata own, IReadOnlyList<ModelMetadata> others)
    {
        if (others.Count == 0) return own;
        // "Amount (Budget)", next to the amount of the sales
        var shared = own.Fields.Concat(others.SelectMany(o => o.Fields)).GroupBy(f => f.Caption).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return own with
        {
            Fields =
            [
                .. own.Fields,
                .. others.SelectMany(o => o.Fields.Select(f => f with
                {
                    Name = NameOf(o.Name, f.Name),
                    Caption = shared.Contains(f.Caption) ? $"{f.Caption} ({o.Caption})" : f.Caption,
                    Model = o.Name,
                })).Where(f => own.Fields.All(mine => mine.Name != f.Name)),
            ],
            Hierarchies =
            [
                .. own.Hierarchies,
                .. others.SelectMany(o => o.Hierarchies.Select(h =>
                    new HierarchyDescriptor(NameOf(o.Name, h.Name), h.Caption, [.. h.Levels.Select(l => l with { Field = NameOf(o.Name, l.Field) })]))),
            ],
        };
    }

    // Those related to the model, whichever way, the closest first
    private IEnumerable<ISemanticModel> Others()
    {
        var found = new List<string> { Own };
        for (var i = 0; i < found.Count; i++)
        {
            var name = found[i];
            foreach (var next in relations.Relations.Where(r => r.Model == name || r.To == name).Select(r => r.Model == name ? r.To : r.Model))
            {
                if (found.Contains(next) || models(next) is not { } other) continue;
                found.Add(next);
                yield return other;
            }
        }
    }

    /// <summary>The data of the visual. One that only has fields of the model is the model's business.</summary>
    public override Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
    {
        if (UsedBy(request.Visual).All(m => m == Own)) return model.GetDataAsync(request, cancellationToken);
        (Time, Aggregations) = (model.Time, model.Aggregations);
        return base.GetDataAsync(request, cancellationToken);
    }

    public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
    {
        var (owner, field) = Split(request.Field);
        return owner == Own
            ? model.GetDistinctValuesAsync(request, cancellationToken)
            : models(owner)!.GetDistinctValuesAsync(request with { Field = field }, cancellationToken);
    }

    public override async Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default)
    {
        if (!UsesOthers(query)) return await model.ExecuteAsync(query, cancellationToken).ConfigureAwait(false);
        var metadata = Metadata;
        var onGroups = (query.Filters ?? []).Where(f => NumericFilters.IsOnGroups(f, metadata, query.Calculations)).ToArray();
        var filters = (query.Filters ?? []).Except(onGroups).ToArray();
        if (query.GroupBy.All(g => IsOwn(g.Field)) && query.Measures.All(m => IsOwn(m.Measure)) && onGroups.All(f => IsOwn(f.Field)))
        {
            // Filtered only: its source still sorts and limits the groups
            var own = await FiltersForAsync(Own, filters, cancellationToken).ConfigureAwait(false);
            return await model.ExecuteAsync(query with { Filters = [.. own, .. onGroups] }, cancellationToken).ConfigureAwait(false);
        }

        // What the filters on the groups compare goes with the values, then leaves
        var compared = onGroups.Select(f => new MeasureRef(f.Field, f.Aggregation)).ToArray();
        MeasureRef[] measures = [.. query.Measures.Concat(compared).DistinctBy(m => m.Key)];
        var groups = query.GroupBy.Count;
        var parts = await RunAsync(query with { Measures = measures, Filters = filters }, inParts: false, cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < measures.Length; i++)
        {
            if (parts.Measures[i] is null)
                throw new VisualQueryException(Strings.Format(Strings.RelatedNotCombinable, ResultColumns.Measure(metadata, Aggregations, query.Calculations, query.GroupBy, measures[i]).Caption));
        }

        var rows = parts.Rows.Select(row =>
        {
            var cells = row.Take(groups).ToList();
            var offset = groups;
            foreach (var value in parts.Measures)
            {
                cells.Add(value!.Read([.. row.Skip(offset).Take(value.PartCount)]));
                offset += value.PartCount;
            }
            return cells.ToArray();
        });
        for (var i = 0; i < onGroups.Length; i++)
        {
            var (filter, index) = (onGroups[i], groups + Array.FindIndex(measures, m => m.Key == compared[i].Key));
            rows = rows.Where(r => NumericFilters.Matches(filter, TimeCalculations.Number(r[index])));
        }
        var count = groups + query.Measures.Count;
        var result = new ResultSet(
            [
                .. query.GroupBy.Select(g => ResultColumns.Group(metadata, query.Calculations, g)),
                .. query.Measures.Select(m => ResultColumns.Measure(metadata, Aggregations, query.Calculations, query.GroupBy, m)),
            ],
            [.. rows.Select(r => r.Take(count).ToArray())]);
        // The values of a set come before the others
        var sort = query.Sort is { Count: > 0 } ? query.Sort : query.GroupBy.Select(g => new SortSpec(g.Key, Descending: g.Set is not null)).ToArray();
        return TimeCalculations.SortAndLimit(result, sort, query.Top);
    }

    internal override Task<MeasureParts> ExecutePartsAsync(AnalyticQuery query, CancellationToken cancellationToken) =>
        UsesOthers(query) ? RunAsync(query, inParts: true, cancellationToken) : model.ExecutePartsAsync(query, cancellationToken);

    // --- The results of the models put together

    /// <summary>
    /// The groups of a query with the parts of its measures, each from its model. Unless the caller combines the groups further
    /// (<paramref name="inParts"/>), a model that has every column of the groups gives its values as they are: a distinct count too.
    /// </summary>
    private async Task<MeasureParts> RunAsync(AnalyticQuery query, bool inParts, CancellationToken cancellationToken)
    {
        var owners = query.Measures.Select(m => Split(m.Measure).Model).ToArray();
        var asked = owners.Distinct().ToList();
        // Without a measure, the rows of the first model that has the groups: its own if possible
        if (asked.Count == 0)
            asked.Add(query.GroupBy.Select(g => Split(g.Field).Model).Prepend(Own).Distinct().FirstOrDefault(m => query.GroupBy.All(g => Place(m, g) is not null)) ?? Own);

        var results = new Dictionary<string, MeasureParts>();
        foreach (var name in asked) results[name] = await RunAsync(name, query, inParts, cancellationToken).ConfigureAwait(false);
        // Each model has its measures in the order of the query
        var measures = owners.Select((owner, i) => results[owner].Measures[owners.Take(i).Count(o => o == owner)]).ToArray();
        // Refused by the caller, with the name of the measure
        if (measures.Contains(null)) return new([], measures);

        var groups = query.GroupBy.Count;
        var width = groups + measures.Sum(m => m!.PartCount);
        var rows = new Dictionary<string, object?[]>();
        var types = new Type?[groups];
        foreach (var name in asked)
        {
            foreach (var row in results[name].Rows)
            {
                var key = KeyOf(row.Take(groups));
                if (!rows.TryGetValue(key, out var cells))
                {
                    rows[key] = cells = new object?[width];
                    for (var i = 0; i < groups; i++) cells[i] = Like(row[i], ref types[i]);
                }
                var (from, to) = (groups, groups);
                for (var i = 0; i < owners.Length; i++)
                {
                    var parts = measures[i]!.PartCount;
                    if (owners[i] == name)
                    {
                        Array.Copy(row, from, cells, to, parts);
                        from += parts;
                    }
                    to += parts;
                }
            }
        }
        return new([.. rows.Values], measures);
    }

    /// <summary>The groups of the query as one of the models sees them, with the measures that are its own.</summary>
    private async Task<MeasureParts> RunAsync(string name, AnalyticQuery query, bool inParts, CancellationToken cancellationToken)
    {
        var source = Queryable(name);
        var local = query.Measures.Where(m => Split(m.Measure).Model == name).Select(m => m with { Measure = Split(m.Measure).Field }).ToArray();
        var places = query.GroupBy.Select(g => Place(name, g) ?? throw new VisualQueryException(Strings.Format(Strings.RelatedNotGrouped,
            source.Metadata.Caption, ResultColumns.Group(Metadata, query.Calculations, g).Caption))).ToArray();
        // The columns themselves, or the ones leading to them
        var columns = places.Select(p => p.Column).DistinctBy(c => c.Key).ToArray();
        var filters = await FiltersForAsync(name, query.Filters ?? [], cancellationToken).ConfigureAwait(false);
        var calculations = (query.Calculations ?? []).Where(c => c.Model == name).Select(c => name == Own ? c : c with { Name = Split(c.Name).Field }).ToArray();
        var asked = new AnalyticQuery(columns, local, filters, Calculations: calculations.Length > 0 ? calculations : null);

        if (places.All(p => p.Through is null) && !inParts)
        {
            var values = await source.ExecuteAsync(asked, cancellationToken).ConfigureAwait(false);
            var indexes = places.Select(p => values.IndexOf(p.Column.Key)).Concat(local.Select(m => values.IndexOf(m.Key))).ToArray();
            return new([.. values.Rows.Select(row => indexes.Select(i => row[i]).ToArray())], [.. local.Select(_ => Whole)]);
        }

        var parts = local.Length > 0
            ? await source.ExecutePartsAsync(asked, cancellationToken).ConfigureAwait(false)
            : new((await source.ExecuteAsync(asked, cancellationToken).ConfigureAwait(false)).Rows, []);
        if (parts.Measures.Contains(null)) return parts;

        // The sales of each customer, added up by country
        var read = await ReadersAsync(places, columns.Select(c => c.Key).ToList(), cancellationToken).ConfigureAwait(false);
        var combined = new Dictionary<string, (object?[] Group, object?[][]? Parts)>();
        foreach (var row in parts.Rows)
        {
            var group = read.Select(r => r(row)).ToArray();
            var key = KeyOf(group);
            var known = combined.TryGetValue(key, out var before) ? before : (Group: group, Parts: null);
            var offset = columns.Length;
            known.Parts = [.. parts.Measures.Select((value, i) =>
            {
                var added = value!.Add(known.Parts?[i], row.Skip(offset).Take(value.PartCount));
                offset += value.PartCount;
                return added;
            })];
            combined[key] = known;
        }
        return new([.. combined.Values.Select(c => (object?[])[.. c.Group, .. c.Parts!.SelectMany(p => p)])], parts.Measures);
    }

    // A value that is not combined further
    private static readonly AccumulatedValue Whole = new([PartKind.Sum], parts => TimeCalculations.Number(parts[0]));

    // --- Where a column is for a model

    /// <summary>
    /// The column of a model that gives the values of one of another: the one they have in common, or the one to look them up with
    /// in the model <paramref name="Through"/> leads to. <paramref name="Blank"/> is the value without a related row.
    /// </summary>
    private sealed record Location(FieldRef Column, Step? Through, object? Blank)
    {
        public int Length => Through is null ? 0 : 1 + Through.Place.Length;
    }

    /// <summary>A model with one row for each value of its column <paramref name="Key"/>, and where the column looked for is there.</summary>
    private sealed record Step(string Model, string Key, Location Place);

    private Location? Place(string from, FieldRef group)
    {
        var (owner, field) = Split(group.Field);
        // Without the related row, it is out of the set, unless the set has the missing values
        object? blank = group.Set is null ? null : group.SetMembers?.Contains(null) == true;
        return Find(from, [from]);

        Location? Find(string name, IReadOnlyList<string> path)
        {
            if (name == owner) return new(group with { Field = field }, null, null);
            var links = relations.Into(name, path).ToArray();
            // The column in common has the same values here
            if (links.FirstOrDefault(l => l.Other == owner && l.OtherField == field) is { Field: { } common }) return new(group with { Field = common }, null, null);
            return links.Where(l => l.IsOne && models(l.Other) is not null)
                .Select(l => Find(l.Other, [.. path, l.Other]) is { } place ? new Location(new FieldRef(l.Field), new Step(l.Other, l.OtherField, place), blank) : null)
                .OfType<Location>().OrderBy(l => l.Length).FirstOrDefault();
        }
    }

    /// <summary>Reads the columns looked for in the rows of a model, whose columns have the <paramref name="keys"/>.</summary>
    private async Task<Func<object?[], object?>[]> ReadersAsync(IReadOnlyList<Location> places, List<string> keys, CancellationToken cancellationToken)
    {
        var readers = new Func<object?[], object?>[places.Count];
        var indexed = places.Select((place, i) => (Place: place, Index: i)).ToArray();
        foreach (var (place, i) in indexed.Where(p => p.Place.Through is null))
        {
            var column = keys.IndexOf(place.Column.Key);
            readers[i] = row => row[column];
        }
        // One query for each model, whatever the number of its columns
        foreach (var through in indexed.Where(p => p.Place.Through is not null).GroupBy(p => (p.Place.Column.Key, p.Place.Through!.Model)))
        {
            var column = keys.IndexOf(through.Key.Key);
            var lookup = await LookupAsync([.. through.Select(p => p.Place.Through!)], cancellationToken).ConfigureAwait(false);
            foreach (var ((place, i), position) in through.Select((p, position) => (p, position)))
                readers[i] = row => lookup.TryGetValue(KeyOf(row[column]), out var found) ? found[position] : place.Blank;
        }
        return readers;
    }

    /// <summary>
    /// For each value of the column in common, the columns looked for in the model on the one side: the country of each customer, or
    /// the continent of that country.
    /// </summary>
    private async Task<Dictionary<string, object?[]>> LookupAsync(IReadOnlyList<Step> steps, CancellationToken cancellationToken)
    {
        var (source, key) = (Queryable(steps[0].Model), steps[0].Key);
        var columns = steps.Select(s => s.Place.Column).Prepend(new FieldRef(key)).DistinctBy(c => c.Key).ToArray();
        var result = await source.ExecuteAsync(new(columns, []), cancellationToken).ConfigureAwait(false);
        var read = await ReadersAsync([.. steps.Select(s => s.Place)], [.. result.Columns.Select(c => c.Key)], cancellationToken).ConfigureAwait(false);

        var lookup = new Dictionary<string, object?[]>();
        var keyIndex = result.IndexOf(key);
        // A missing value is not a value in common
        foreach (var row in result.Rows.Where(r => r[keyIndex] is not null))
        {
            var (text, found) = (KeyOf(row[keyIndex]), read.Select(r => r(row)).ToArray());
            // Which of the two would the sales be of?
            if (lookup.TryGetValue(text, out var known) && KeyOf(known) != KeyOf(found))
                throw new VisualQueryException(Strings.Format(Strings.RelatedNotUnique, source.Metadata.Caption, source.Metadata.GetField(key).Caption, ValueFormatter.Display(row[keyIndex])));
            lookup[text] = found;
        }
        return lookup;
    }

    // --- Filters

    /// <summary>
    /// The visual with the filters of the related models. One with fields of several models gets them as they are: each model
    /// follows those that reach it. Another one gets those that reach its model (see <see cref="RelationContext"/>).
    /// </summary>
    /// <param name="visual">The visual, with the filters of its own model.</param>
    /// <param name="filters">The filters of each model by its name: those of the page, the selections of the other visuals.</param>
    /// <param name="source">Where the models are.</param>
    /// <param name="variables">The variables of the report, which the filters may use.</param>
    /// <param name="cancellationToken">Stops waiting for the values.</param>
    public async Task<VisualDefinition> FilterAsync(VisualDefinition visual, Func<string, IEnumerable<FilterSpec>> filters, SetSource source,
        VariableContext? variables = null, CancellationToken cancellationToken = default)
    {
        var used = UsedBy(visual);
        var added = new List<FilterSpec>();
        if (used.All(m => m == Own))
            added.AddRange(await relations.FiltersAsync(Own, filters, source, variables, cancellationToken).ConfigureAwait(false));
        else
        {
            // Read now, on the thread of the caller: the user may change them in the meantime
            source = source with { Measures = [.. source.Measures] };
            var others = Others().Select(m => m.Metadata).Where(m => used.Any(u => u == m.Name || relations.Reaches(m.Name, u)))
                .Select(m => (Metadata: m, Filters: filters(m.Name).ToArray())).ToArray();
            foreach (var (metadata, own) in others)
            {
                var measures = source.Measures.Where(m => m.Model == metadata.Name).ToArray();
                // A filter on a value is one on the groups of each visual: it keeps no row
                foreach (var filter in own.Where(f => !NumericFilters.IsOnGroups(f, metadata, measures)))
                {
                    if (variables is null) added.Add(Seen(filter, metadata));
                    else if (variables.CanFilter(filter, source))
                        added.Add(Seen(await variables.ResolveValuesAsync(filter, source, cancellationToken).ConfigureAwait(false), metadata));
                }
            }
        }
        return added.Count == 0 ? visual : visual with { Filters = [.. visual.Filters, .. added] };
    }

    // A filter of another model, with the names that the fields have here
    private FilterSpec Seen(FilterSpec filter, ModelMetadata from)
    {
        if (filter.Operator == FilterOperator.AnyOf)
            return filter with { Alternatives = filter.Alternatives?.Select(g => (IReadOnlyList<FilterSpec>)[.. g.Select(f => Seen(f, from))]).ToArray() };
        // A selection made in a visual of that model may have fields of others, of this one too
        var prefix = NameOf(Own, "");
        if (from.Fields.All(f => f.Name != filter.Field))
            return filter.Field.StartsWith(prefix, StringComparison.Ordinal) ? filter with { Field = filter.Field.Substring(prefix.Length) } : filter;
        return filter with { Field = NameOf(from.Name, filter.Field) };
    }

    private HashSet<string> UsedBy(VisualDefinition visual) =>
    [
        .. visual.Axis.Append(visual.Legend).OfType<FieldRef>().Select(f => f.Field)
            .Concat(visual.Measures.Concat(visual.Tooltip?.Values ?? []).Select(m => m.Measure)).Select(f => Split(f).Model),
        .. visual.Filters.SelectMany(OwnersOf),
    ];

    /// <summary>The filters of the query for one of the models: those on its own columns, and those that reach it through the relations.</summary>
    private async Task<IReadOnlyList<FilterSpec>> FiltersForAsync(string name, IReadOnlyList<FilterSpec> filters, CancellationToken cancellationToken)
    {
        var local = new List<FilterSpec>();
        var simple = new List<(string Model, FilterSpec Filter)>();
        foreach (var filter in filters)
        {
            var owners = OwnersOf(filter).Distinct().ToArray();
            if (owners.Length <= 1)
            {
                simple.Add((owners.FirstOrDefault() ?? name, Localize(filter)));
                continue;
            }
            // (Region = North and Country = France) or...: each condition on its own
            var groups = new List<IReadOnlyList<FilterSpec>>();
            foreach (var group in filter.Alternatives!)
                groups.Add(await FiltersForAsync(name, group, cancellationToken).ConfigureAwait(false));
            local.Add(FilterSpec.AnyOf(groups));
        }
        local.AddRange(simple.Where(f => f.Model == name).Select(f => f.Filter));
        if (simple.Any(f => f.Model != name))
            local.AddRange(await relations.FiltersAsync(name, m => simple.Where(f => f.Model == m).Select(f => f.Filter), new SetSource(models), null, cancellationToken).ConfigureAwait(false));
        return local;
    }

    private IEnumerable<string> OwnersOf(FilterSpec filter) =>
        filter.Operator == FilterOperator.AnyOf ? (filter.Alternatives ?? []).SelectMany(g => g).SelectMany(OwnersOf) : [Split(filter.Field).Model];

    private FilterSpec Localize(FilterSpec filter) =>
        filter.Operator == FilterOperator.AnyOf
            ? filter with { Alternatives = filter.Alternatives?.Select(g => (IReadOnlyList<FilterSpec>)[.. g.Select(Localize)]).ToArray() }
            : filter with { Field = Split(filter.Field).Field };

    // --- Names and values

    private bool IsOwn(string field) => Split(field).Model == Own;

    private bool UsesOthers(AnalyticQuery query) =>
        query.GroupBy.Any(g => !IsOwn(g.Field)) || query.Measures.Any(m => !IsOwn(m.Measure)) || (query.Filters ?? []).SelectMany(OwnersOf).Any(m => m != Own);

    /// <summary>The model of a field and its name there. A field that the model has itself is its own, whatever its name.</summary>
    private (string Model, string Field) Split(string name)
    {
        if (!name.Contains('.') || model.Metadata.Fields.Any(f => f.Name == name)) return (Own, name);
        var owner = Others().Select(m => m.Metadata.Name).Where(m => name.StartsWith(m + ".", StringComparison.Ordinal)).OrderByDescending(m => m.Length).FirstOrDefault();
        return owner is null ? (Own, name) : (owner, name.Substring(owner.Length + 1));
    }

    private QuerySemanticModel Queryable(string name)
    {
        if (name == Own) return model;
        var related = models(name) ?? throw new KeyNotFoundException($"Unknown model '{name}'.");
        return related as QuerySemanticModel ?? throw new VisualQueryException(Strings.Format(Strings.RelatedNotQueryable, related.Metadata.Caption));
    }

    private static string KeyOf(IEnumerable<object?> values) => string.Join("\u001f", values.Select(KeyOf));

    // The same value has the same key in columns of different types: 1 and 1.0, a date and the same one at midnight
    private static string KeyOf(object? value)
    {
        return value switch
        {
            null => "\u0000",
            decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
            double or float when Convert.ToDouble(value) is var number && number == Math.Truncate(number) && Math.Abs(number) < 1e15 =>
                ((long)number).ToString(CultureInfo.InvariantCulture),
            DateTime date => Day(date),
            DateTimeOffset date => Day(date.DateTime),
            _ => InvariantValue.Format(value)!,
        };

        static string Day(DateTime date) =>
            date.ToString(date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture);
    }

    // The values of a column of the result have the type of the first one: they are compared to be sorted
    private static object? Like(object? value, ref Type? type)
    {
        if (value is null) return null;
        type ??= value.GetType();
        return value.GetType() == type || !InvariantValue.TryParse(InvariantValue.Format(value), type, out var converted) ? value : converted;
    }
}
