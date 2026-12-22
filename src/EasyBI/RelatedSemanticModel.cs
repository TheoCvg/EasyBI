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

    /// <summary>The catalog of the model.</summary>
    public override TimeCatalog Time
    {
        get => model.Time;
        set => model.Time = value;
    }

    /// <summary>The catalog of the model.</summary>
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

    /// <summary>The model and those related to it.</summary>
    internal IEnumerable<ISemanticModel> Sources => Others().Prepend(model);

    /// <summary>The same relations over other models, made from these.</summary>
    internal RelatedSemanticModel With(Func<ISemanticModel, ISemanticModel> change)
    {
        // Asked for each field of a visual
        var changed = new System.Runtime.CompilerServices.ConditionalWeakTable<ISemanticModel, ISemanticModel>();
        return new((QuerySemanticModel)change(model), relations, name => models(name) is { } other ? changed.GetValue(other, m => change(m)) : null);
    }

    /// <summary>The name that a visual gives to a field of another model than its own.</summary>
    public static string NameOf(string model, string field) => $"{model}.{field}";

    /// <summary>The name that a visual of a model gives to a field, a measure or a hierarchy of <paramref name="model"/>.</summary>
    internal static string NameIn(string visualModel, string model, string name) => visualModel == model ? name : NameOf(model, name);

    /// <summary>
    /// The model of a name that a formula of <paramref name="model"/> reads, and its name there: the field of another one has that model in front
    /// (<c>budgets.Amount</c>), unless <paramref name="isOwn"/> knows it as it is.
    /// </summary>
    internal static (string Model, string Name) Locate(string model, string name, IEnumerable<string> models, Func<string, bool> isOwn) =>
        name.Contains('.') && !isOwn(name)
        && models.Where(m => m != model && name.StartsWith(NameOf(m, ""), StringComparison.Ordinal)).OrderByDescending(m => m.Length).FirstOrDefault() is { } owner
            ? (owner, name.Substring(owner.Length + 1))
            : (model, name);

    /// <summary>The names that <paramref name="name"/>, read by a formula of <paramref name="model"/>, may have in a visual: without the fields of the models, it may be the one of another one of them.</summary>
    internal static IEnumerable<string> NamesIn(string visualModel, string model, string name, IEnumerable<string> models) =>
        models.Where(m => m != model && name.StartsWith(NameOf(m, ""), StringComparison.Ordinal)).Select(m => NameIn(visualModel, m, name.Substring(m.Length + 1)))
            .Prepend(NameIn(visualModel, model, name));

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
            OtherCaptions = others.ToDictionary(o => o.Name, o => o.Caption),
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
        if (request.Columns.Count > 0)
            return With(m => ColumnContext.Extend(m, () => request.Columns)).GetDataAsync(request with { Columns = [] }, cancellationToken);
        if (UsedBy(request.Visual).All(m => m == Own) && MixedIn(request.Measures.Select(m => m with { Name = NameIn(Own, m.Model, m.Name) }).ToArray()) is null) return model.GetDataAsync(request, cancellationToken);
        CheckKeys(request.Visual);
        return base.GetDataAsync(request, cancellationToken);
    }

    /// <summary>
    /// The results name a column by its field: the year of the dates of the sales (<c>Date</c> by year) and the column Year of a model
    /// called Date are both <c>Date.Year</c>, and one would be shown for the other.
    /// </summary>
    private void CheckKeys(VisualDefinition visual)
    {
        var columns = visual.Axis.Append(visual.Legend).OfType<FieldRef>().Select(f => (f.Key, f.Field))
            .Concat(visual.Measures.Concat(visual.Tooltip?.Values ?? []).Select(m => (m.Key, Field: m.Measure)));
        if (columns.GroupBy(c => c.Key).FirstOrDefault(g => g.Select(c => c.Field).Distinct().Count() > 1) is not { } same) return;
        var captions = same.Select(c => c.Field).Distinct().Select(f => Metadata.Fields.FirstOrDefault(m => m.Name == f)?.Caption ?? f).ToArray();
        throw new VisualQueryException(Strings.Format(Strings.RelatedSameKey, captions[0], captions[1], same.Key));
    }

    public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Columns.Count > 0)
            return With(m => ColumnContext.Extend(m, () => request.Columns)).GetDistinctValuesAsync(request with { Columns = [] }, cancellationToken);
        var (owner, field) = Split(request.Field);
        return owner == Own
            ? model.GetDistinctValuesAsync(request, cancellationToken)
            : models(owner)!.GetDistinctValuesAsync(request with { Field = field }, cancellationToken);
    }

    public override Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default) =>
        UsesOthers(query) ? ExecuteAsync(query, null, cancellationToken) : model.ExecuteAsync(query, cancellationToken);

    internal override Task<ResultSet> ExecuteAsync(AnalyticQuery query, IReadOnlyList<LocalFilters> filters, CancellationToken cancellationToken) =>
        UsesOthers(query) ? ExecuteAsync(query, Given(filters), cancellationToken) : model.ExecuteAsync(query, filters, cancellationToken);

    private static Dictionary<string, IReadOnlyList<FilterSpec>> Given(IReadOnlyList<LocalFilters> filters) => filters.ToDictionary(f => f.Model, f => f.Filters ?? []);

    /// <summary>Runs a query with fields of several models. The filters that each of them gets may be <paramref name="given"/>.</summary>
    private async Task<ResultSet> ExecuteAsync(AnalyticQuery query, IReadOnlyDictionary<string, IReadOnlyList<FilterSpec>>? given, CancellationToken cancellationToken)
    {
        var metadata = Metadata;
        var onGroups = (query.Filters ?? []).Where(f => NumericFilters.IsOnGroups(f, metadata, query.Calculations)).ToArray();
        var filters = (query.Filters ?? []).Except(onGroups).ToArray();
        if (query.GroupBy.All(g => IsOwn(g.Field)) && query.Measures.All(m => IsOwn(m.Measure)) && onGroups.All(f => IsOwn(f.Field)) && !UsesMixed(query))
        {
            // Filtered only: its source still sorts and limits the groups
            var own = given?[Own] ?? await FiltersForAsync(Own, filters, cancellationToken).ConfigureAwait(false);
            return await model.ExecuteAsync(query with { Filters = [.. own, .. onGroups] }, cancellationToken).ConfigureAwait(false);
        }

        // What the filters on the groups compare goes with the values, then leaves
        var compared = onGroups.Select(f => new MeasureRef(f.Field, f.Aggregation)).ToArray();
        MeasureRef[] measures = [.. query.Measures.Concat(compared).DistinctBy(m => m.Key)];
        var groups = query.GroupBy.Count;
        var parts = await RunAsync(query with { Measures = measures, Filters = filters }, given, inParts: false, cancellationToken).ConfigureAwait(false);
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
                // A value that nothing combined may be something else than a number: the last date of a sale
                cells.Add(value == Whole && row[offset] is { } whole && TypeMapping.ToDataType(whole.GetType()) != DataType.Number ? whole
                    : value!.Read([.. row.Skip(offset).Take(value.PartCount)]));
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
        UsesOthers(query) ? RunAsync(query, null, inParts: true, cancellationToken) : model.ExecutePartsAsync(query, cancellationToken);

    internal override Task<MeasureParts> ExecutePartsAsync(AnalyticQuery query, IReadOnlyList<LocalFilters> filters, CancellationToken cancellationToken) =>
        UsesOthers(query) ? RunAsync(query, Given(filters), inParts: true, cancellationToken) : model.ExecutePartsAsync(query, filters, cancellationToken);

    internal override IReadOnlyCollection<string> ModelsOf(MeasureRef measure, AnalyticQuery query)
    {
        query = query with { Measures = [measure] };
        if (MixedIn(query.Calculations) is { } mixed) query = mixed.Separate(query).Query;
        return query.Measures.Select(m => Split(m.Measure).Model).ToHashSet();
    }

    /// <summary>
    /// The filters that each model gets through the relations, then with their dates moved: the sales of the customers of 2024, compared
    /// with the year before, are those of the same customers, and the days of a calendar are dates of the sales.
    /// </summary>
    internal override async Task<IReadOnlyList<LocalFilters>> FiltersAsync(AnalyticQuery query, DateMove move, CancellationToken cancellationToken)
    {
        if (!UsesOthers(query)) return await model.FiltersAsync(query, move, cancellationToken).ConfigureAwait(false);
        // Each model that a measure reads has its own
        if (MixedIn(query.Calculations) is { } mixed) query = mixed.Separate(query).Query;
        var metadata = Metadata;
        var filters = query.Filters ?? [];
        var axis = TimeCalculations.DateField(metadata, query.GroupBy);
        var result = new List<LocalFilters>();
        foreach (var name in query.Measures.Select(m => Split(m.Measure).Model).Distinct())
        {
            var local = Queryable(name).Metadata;
            var dates = query.GroupBy.Where(g => g.Set is null && TimeCalculations.IsDate(metadata, g.Field)).Select(g => (g.Field, Place: Place(name, g))).ToArray();
            // Dates of the groups that the model only has through another (the day its customers signed up): they move there, with the
            // groups. Once they are customers, it is too late
            var far = dates.Where(d => d.Place?.Through is not null).ToDictionary(d => d.Field, d => d.Place!.Column.Field);
            var near = dates.FirstOrDefault(d => d.Field == axis && !far.ContainsKey(d.Field)).Place?.Column.Field;
            // The dates of the axis move as the user wrote them, whichever model has them: once they are the days of a calendar, nothing
            // tells them from the days worked
            var common = CommonDate();
            var early = filters.SelectMany(FieldsOf).Distinct().Where(f => far.ContainsKey(f) || IsAxis(f)).ToHashSet();
            var calendar = new HashSet<string>();
            foreach (var own in filters.SelectMany(FieldsOf).Distinct().Where(f => !early.Contains(f)).GroupBy(f => Split(f).Model))
                // With several rows for a day (the plans of each country), it is no calendar: its conditions are not those of the day
                if (IsOfCalendar(own.Key) && await relations.IsKeyAsync(Source(own.Key), DayOf(name, common!, own.Key), cancellationToken).ConfigureAwait(false))
                    calendar.UnionWith(own);
            // Asked for once: the rows of a matrix repeat their conditions
            var known = new Dictionary<string, IReadOnlyList<FilterSpec>>();
            var after = await MoveAsync(filters, []).ConfigureAwait(false);
            FilterSpec[] kept = common is not null && TimeCalculations.DaysKept(after, common, move.Today) is { } list ? [list] : [];
            result.Add(new(name, after,
                [.. kept, .. filters.Where(f => FieldsOf(f).All(early.Contains)).Select(MoveEarly), .. after.Where(f => TimeCalculations.FiltersDates(local, f))]));

            // Each condition apart: a filter on the year 2025 of the calendar and one on its months, moved to 2024, have no day in common
            async Task<IReadOnlyList<FilterSpec>> MoveAsync(IReadOnlyList<FilterSpec> conditions, IReadOnlyList<FilterSpec> joint)
            {
                var (added, others) = (new List<FilterSpec>(), joint.ToList());
                var mixed = new List<FilterSpec>();
                foreach (var filter in conditions)
                {
                    var fields = FieldsOf(filter).ToArray();
                    if (fields.Length > 0 && fields.All(early.Contains)) added.AddRange(await OnceAsync([MoveEarly(filter)], f => f).ConfigureAwait(false));
                    else if (fields.Length > 0 && fields.All(calendar.Contains))
                    {
                        var owner = Split(fields[0]).Model;
                        var days = await DaysAsync(name, common!, owner, cancellationToken).ConfigureAwait(false);
                        added.AddRange(await OnceAsync([filter], f => TimeCalculations.MoveDays(f, common!, days, move, local), isOwn: owner == name).ConfigureAwait(false));
                    }
                    else if (filter.Operator == FilterOperator.AnyOf && fields.Any(f => early.Contains(f) || calendar.Contains(f))) mixed.Add(filter);
                    else others.Add(filter);
                }
                if (others.Count > 0)
                    added.AddRange(await OnceAsync(others, f => move.Apply(f, local, null, null)).ConfigureAwait(false));
                foreach (var filter in mixed)
                {
                    // With several sales for a customer, the conditions must be those of the same one
                    var shared = relations.Relations.Any(r => r.BothWays) ? others : [];
                    var groups = new List<IReadOnlyList<FilterSpec>>();
                    bool IsMoved(FilterSpec condition) => FieldsOf(condition).Any(f => early.Contains(f) || calendar.Contains(f));
                    // The rows of a matrix: the columns of the other models are read at once, not for each of them
                    var read = shared.Count > 0 || filter.Alternatives!.Count <= ManyAlternatives ? null
                        : await LookedUpAsync(name, FilterSpec.AnyOf([.. filter.Alternatives.Select(g => (IReadOnlyList<FilterSpec>)[.. g.Where(f => !IsMoved(f))])]), cancellationToken).ConfigureAwait(false);
                    for (var i = 0; i < filter.Alternatives!.Count; i++)
                    {
                        var group = filter.Alternatives[i];
                        groups.Add(read is null
                            ? await MoveAsync(group, shared).ConfigureAwait(false)
                            : [.. await MoveAsync([.. group.Where(IsMoved)], []).ConfigureAwait(false), .. read.Alternatives![i].Select(f => move.Apply(f, local, null, null))]);
                    }
                    added.Add(FilterSpec.AnyOf(groups));
                }
                return added;
            }

            async Task<IReadOnlyList<FilterSpec>> OnceAsync(IReadOnlyList<FilterSpec> conditions, Func<FilterSpec, FilterSpec> moved, bool isOwn = false)
            {
                var key = System.Text.Json.JsonSerializer.Serialize(conditions, ReportSerializer.Options);
                if (!known.TryGetValue(key, out var found))
                {
                    var local = await FiltersForAsync(name, conditions, cancellationToken).ConfigureAwait(false);
                    // The calendar itself: the days of its year 2025, which move where the year would not
                    if (isOwn) local = [new(common!, FilterOperator.In, [.. (await relations.ValuesAsync(Queryable(name), common!, local, cancellationToken).ConfigureAwait(false)).Select(InvariantValue.Format)])];
                    known[key] = found = [.. local.Select(moved)];
                }
                return found;
            }

            FilterSpec MoveEarly(FilterSpec filter) => early.Aggregate(filter, (moved, field) =>
                move.Apply(moved, metadata, other => other == field, field == axis || IsAxis(field) ? field : null));

            // The date that the model has in common with the calendar of the axis: the axis itself, or the day when the axis is another date of
            // the calendar (the first day of the month). For the calendar, its own days
            string? CommonDate()
            {
                var links = relations.Into(name, [name]).Where(l => l.IsOne).ToList();
                if (near is not null && links.Any(l => l.Field == near)) return near;
                var days = axis is not null && far.ContainsKey(axis)
                    ? links.Where(l => l.Other == Split(axis).Model).Select(l => l.Field)
                    : relations.Relations.Where(r => r.To == name).Select(r => r.ToField);
                return days.FirstOrDefault(f => TimeCalculations.IsDate(local, f));
            }

            // Whether the other columns of a model (year, days worked) tell more of the dates in common
            bool IsOfCalendar(string owner) => common is not null && (owner == name
                ? relations.Relations.Any(r => r.To == name && r.ToField == common)
                : relations.Into(name, [name]).Any(l => l.IsOne && l.Field == common && l.Other == owner) && !relations.IsAmbiguous(owner, name));

            // Whether a field has the dates of the axis: the column in common of the calendar, when the axis is the date of the sales
            bool IsAxis(string field) => near is not null && TimeCalculations.IsDate(metadata, field)
                && Place(name, new FieldRef(field)) is { Through: null } place && place.Column.Field == near && !IsAmbiguous(name, new FieldRef(field));
        }
        return result;
    }

    // The days of a calendar that a model has its dates in common with, the model itself maybe
    private async Task<IReadOnlyList<DateTime>> DaysAsync(string name, string field, string calendar, CancellationToken cancellationToken)
    {
        var days = await relations.ValuesAsync(Source(calendar), DayOf(name, field, calendar), [], cancellationToken).ConfigureAwait(false);
        return [.. days.Select(TimeCalculations.DateOf).OfType<DateTime>().Distinct().OrderBy(d => d)];
    }

    private string DayOf(string name, string field, string calendar) =>
        calendar == name ? field : relations.Into(name, [name]).First(l => l.IsOne && l.Field == field && l.Other == calendar).OtherField;

    // Asked for its keys, a model does not have to run queries
    private ISemanticModel Source(string name) => name == Own ? model : models(name)!;

    // --- The results of the models put together

    /// <summary>The groups of a query with the parts of its measures; those of one that mixes models are the parts of each value it reads.</summary>
    private async Task<MeasureParts> RunAsync(AnalyticQuery query, IReadOnlyDictionary<string, IReadOnlyList<FilterSpec>>? given, bool inParts,
        CancellationToken cancellationToken)
    {
        if (MixedIn(query.Calculations) is not { } mixed) return await RunEachAsync(query, given, inParts, cancellationToken).ConfigureAwait(false);
        var (separate, mixes) = mixed.Separate(query);
        var parts = await RunEachAsync(separate, given, inParts, cancellationToken).ConfigureAwait(false);
        var measures = mixes.Select(mix => mix.Values.Any(i => parts.Measures[i] is null) ? null
            : mix.Formula is { } formula ? AccumulatedValue.Of([.. mix.Values.Select(i => parts.Measures[i]!)], MeasureFormula.OverValues(formula)) : parts.Measures[mix.Values[0]]).ToArray();
        if (measures.Contains(null)) return new([], measures);
        // Where the parts of each value start
        var groups = query.GroupBy.Count;
        var starts = parts.Measures.Select((_, i) => groups + parts.Measures.Take(i).Sum(m => m!.PartCount)).ToArray();
        int[] cells = [.. Enumerable.Range(0, groups), .. mixes.SelectMany(m => m.Values).SelectMany(i => Enumerable.Range(starts[i], parts.Measures[i]!.PartCount))];
        return new([.. parts.Rows.Select(row => cells.Select(c => row[c]).ToArray())], measures);
    }

    /// <summary>
    /// The groups of a query with the parts of its measures, each from its model. Unless the caller combines the groups further
    /// (<paramref name="inParts"/>), a model that has every column of the groups gives its values as they are: a distinct count too.
    /// </summary>
    private async Task<MeasureParts> RunEachAsync(AnalyticQuery query, IReadOnlyDictionary<string, IReadOnlyList<FilterSpec>>? given, bool inParts,
        CancellationToken cancellationToken)
    {
        var owners = query.Measures.Select(m => Split(m.Measure).Model).ToArray();
        var asked = owners.Distinct().ToList();
        // Without a measure, the rows of the first model that has the groups: every customer, with or without sales
        if (asked.Count == 0)
            asked.Add(query.GroupBy.Select(g => Split(g.Field).Model).Append(Own).Distinct().FirstOrDefault(m => query.GroupBy.All(g => Place(m, g) is not null && !IsAmbiguous(m, g))) ?? Own);

        var results = new Dictionary<string, MeasureParts>();
        foreach (var name in asked)
        {
            var filters = given?[name] ?? await FiltersForAsync(name, query.Filters ?? [], cancellationToken).ConfigureAwait(false);
            var read = await RunAsync(name, query, filters, inParts, cancellationToken).ConfigureAwait(false);
            // The same day at two places (a DateTimeOffset) makes two groups of the model, and one here: put together, as several customers are
            if (read.Rows.Select(row => KeyOf(row.Take(query.GroupBy.Count))).Distinct().Count() < read.Rows.Count)
                read = await RunAsync(name, query, filters, inParts: true, cancellationToken).ConfigureAwait(false);
            results[name] = read;
        }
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
    private async Task<MeasureParts> RunAsync(string name, AnalyticQuery query, IReadOnlyList<FilterSpec> filters, bool inParts, CancellationToken cancellationToken)
    {
        var source = Queryable(name);
        var places = new List<Location>();
        foreach (var group in query.GroupBy)
        {
            var place = IsAmbiguous(name, group) ? null : Place(name, group);
            if (place is null)
                throw new VisualQueryException(Strings.Format(IsAmbiguous(name, group) ? Strings.RelatedAmbiguous : Strings.RelatedNotGrouped,
                    source.Metadata.Caption, ResultColumns.Group(Metadata, query.Calculations, group).Caption));
            places.Add(await SettleAsync(name, place, cancellationToken).ConfigureAwait(false));
        }
        // The columns themselves, or the ones leading to them
        var columns = places.Select(p => p.Column).DistinctBy(c => c.Key).ToArray();
        var keys = places.SelectMany(p => new[] { p.Column, p.Direct }).OfType<FieldRef>().Select(c => c.Key).ToHashSet();
        var local = query.Measures.Where(m => Split(m.Measure).Model == name).Select(m => Apart(m with { Measure = Split(m.Measure).Field })).ToArray();
        var calculations = (query.Calculations ?? []).Where(c => c.Model == name).Select(c => name == Own ? c : c with { Name = Split(c.Name).Field }).ToArray();
        var asked = new AnalyticQuery(columns, local, filters, Calculations: calculations.Length > 0 ? calculations : null);

        if (!inParts && places.All(p => p.Through is null || p.Direct is { Set: null })) return await WholeAsync().ConfigureAwait(false);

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

        // The column in common may also be the one a value is computed from: its aggregation tells it apart
        MeasureRef Apart(MeasureRef measure) =>
            keys.Contains(measure.Key) ? measure with { Aggregation = source.Metadata.GetField(measure.Measure).ValueAggregation } : measure;

        // The source gives the value of each group. The rows without a related one make a group of their own, whatever their values in the
        // column in common: asked apart
        async Task<MeasureParts> WholeAsync()
        {
            // Each related model has its own: a day that is in the calendar may not be a holiday
            var strays = places.Where(p => p.Direct is not null).GroupBy(p => (p.Column.Field, p.Through!.Model))
                .Select(g => (g.Key, g.Key.Field, Values: (string?[])[.. g.First().Strays, null])).ToArray();
            var rows = new List<object?[]>();
            for (var blanks = 0; blanks < 1 << strays.Length; blanks++)
            {
                bool IsBlank(int stray) => (blanks >> stray & 1) == 1;
                FieldRef? ColumnOf(Location place) => place.Direct is null ? place.Column : IsBlank(Array.FindIndex(strays, s => s.Key == (place.Column.Field, place.Through!.Model))) ? null : place.Direct;
                var groups = places.Select(ColumnOf).OfType<FieldRef>()
                    .Concat(strays.Select((s, i) => (s.Field, s.Values, Index: i)).Where(s => IsBlank(s.Index)).Select(s => new FieldRef(s.Field) { Set = $"blank{s.Index}", SetMembers = s.Values })).DistinctBy(c => c.Key).ToArray();
                var values = await source.ExecuteAsync(asked with
                {
                    GroupBy = groups,
                    Filters = [.. filters, .. strays.Select((s, i) => new FilterSpec(s.Field, IsBlank(i) ? FilterOperator.In : FilterOperator.NotIn, s.Values))],
                }, cancellationToken).ConfigureAwait(false);
                var indexes = places.Select(p => ColumnOf(p) is { } column ? values.IndexOf(column.Key) : -1).Concat(local.Select(m => values.IndexOf(m.Key))).ToArray();
                rows.AddRange(values.Rows.Select(row => indexes.Select(i => i < 0 ? null : row[i]).ToArray()));
            }
            return new(rows, [.. local.Select(_ => Whole)]);
        }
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
        /// <summary>The model on the one side, and its column, that has the values of <see cref="Column"/>; null when none is.</summary>
        public (string Model, string Key)? Known { get; init; }

        /// <summary>The column that gives the values itself, but for the <see cref="Strays"/>, which are with the blank ones.</summary>
        public FieldRef? Direct { get; init; }

        /// <summary>The values of the column without a related row.</summary>
        public IReadOnlyList<string?> Strays { get; init; } = [];

        public int Length => Through is null ? 0 : 1 + Through.Place.Length;
    }

    /// <summary>A model with one row for each value of its column <paramref name="Key"/>, and where the column looked for is there.</summary>
    private sealed record Step(string Model, string Key, Location Place);

    /// <summary>Whether the values of a model can be shown by a column: it has one for each of its rows, there or through others.</summary>
    internal bool HasPlace(string model, FieldRef group) => Place(model, group) is not null;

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
            if (links.FirstOrDefault(l => l.Other == owner && l.OtherField == field) is { Field: { } common } link)
                return new(group with { Field = common }, null, blank) { Known = link.IsOne ? (owner, field) : null };
            return links.Where(l => l.IsOne && models(l.Other) is not null)
                .Select(l => Find(l.Other, [.. path, l.Other]) is { } place ? new Location(new FieldRef(l.Field), new Step(l.Other, l.OtherField, place), blank) : null)
                .OfType<Location>().OrderBy(l => l.Length).FirstOrDefault();
        }
    }

    private bool IsAmbiguous(string name, FieldRef group) => Split(group.Field).Model is var owner && owner != name && relations.IsAmbiguous(owner, name);

    // More of them are too many for a condition
    private const int MaxStrays = 1000;

    /// <summary>
    /// Where the column is once the values without a related row are known: when there are some, they are looked up, to be blank as they
    /// are for the filters.
    /// </summary>
    private async Task<Location> SettleAsync(string name, Location place, CancellationToken cancellationToken)
    {
        if (place.Through is { } step)
            return place with { Through = step with { Place = await SettleAsync(step.Model, step.Place, cancellationToken).ConfigureAwait(false) } };
        if (place.Known is not { } known) return place;
        var strays = await relations.StraysAsync(Source(name), place.Column.Field, Source(known.Model), known.Key, cancellationToken).ConfigureAwait(false);
        return strays.Count == 0 ? place : LookedUp(place) with { Direct = strays.Count <= MaxStrays ? place.Column : null, Strays = strays };

        ISemanticModel Source(string modelName) => modelName == Own ? model : models(modelName)!;
    }

    private static Location LookedUp(Location place) =>
        new(new FieldRef(place.Column.Field), new Step(place.Known!.Value.Model, place.Known.Value.Key, new(place.Column with { Field = place.Known.Value.Key }, null, null)), place.Blank);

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
                readers[i] = row => lookup.TryGetValue(KeyOf(row[column]), out var found) ? found.Values[position] : place.Blank;
        }
        return readers;
    }

    /// <summary>
    /// For each value of the column in common, the columns looked for in the model on the one side: the country of each customer, or
    /// the continent of that country.
    /// </summary>
    private async Task<Dictionary<string, (object Key, object?[] Values)>> LookupAsync(IReadOnlyList<Step> steps, CancellationToken cancellationToken)
    {
        var (source, key) = (Queryable(steps[0].Model), steps[0].Key);
        var columns = steps.Select(s => s.Place.Column).Prepend(new FieldRef(key)).DistinctBy(c => c.Key).ToArray();
        var result = await source.ExecuteAsync(new(columns, []), cancellationToken).ConfigureAwait(false);
        var read = await ReadersAsync([.. steps.Select(s => s.Place)], [.. result.Columns.Select(c => c.Key)], cancellationToken).ConfigureAwait(false);

        var lookup = new Dictionary<string, (object Key, object?[] Values)>();
        var keyIndex = result.IndexOf(key);
        // A missing value is not a value in common
        foreach (var row in result.Rows.Where(r => r[keyIndex] is not null))
        {
            var (text, found) = (KeyOf(row[keyIndex]), read.Select(r => r(row)).ToArray());
            // Which of the two would the sales be of?
            if (lookup.TryGetValue(text, out var known) && KeyOf(known.Values) != KeyOf(found))
                throw new VisualQueryException(Strings.Format(Strings.RelatedNotUnique, source.Metadata.Caption, source.Metadata.GetField(key).Caption, ValueFormatter.Display(row[keyIndex])));
            lookup[text] = (row[keyIndex]!, found);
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
    /// <param name="source">Where the models are, with the measures of the report: the filters of every model that those of the visual read count.</param>
    /// <param name="variables">The variables of the report, which the filters may use.</param>
    /// <param name="cancellationToken">Stops waiting for the values.</param>
    public async Task<VisualDefinition> FilterAsync(VisualDefinition visual, Func<string, IEnumerable<FilterSpec>> filters, SetSource source,
        VariableContext? variables = null, CancellationToken cancellationToken = default)
    {
        var used = UsedBy(visual, source.Measures);
        var added = new List<FilterSpec>();
        // A total to date starts before the days kept, but keeps the other conditions of a calendar: they stay as they are too
        var isToDate = visual.Measures.Concat(visual.Tooltip?.Values ?? []).Any(m => m.Time?.Accumulation is not null);
        if (used.All(m => m == Own) && !isToDate)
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
        .. visual.Filters.Select(f => f.By).OfType<MeasureRef>().Select(m => Split(m.Measure).Model),
    ];

    // With the models that its measures read, in their formulas: their filters count for it too
    private HashSet<string> UsedBy(VisualDefinition visual, IEnumerable<CalculatedMeasure> measures)
    {
        var used = UsedBy(visual);
        string[] names = [.. visual.Measures.Concat(visual.Tooltip?.Values ?? []).Select(m => m.Measure).Concat(visual.Filters.Select(f => f.Field)).Concat(visual.Filters.Select(f => f.By?.Measure).OfType<string>())];
        CalculatedMeasure[] needed = [.. MeasureContext.Needed(Own, names, measures, Metadata).Select(m => m with { Name = NameIn(Own, m.Model, m.Name) })];
        if (MixedIn(needed) is not { } mixed) return used;
        var values = mixed.Separate(new([], [.. names.Where(mixed.IsMixed).Distinct().Select(n => new MeasureRef(n))])).Query.Measures;
        used.UnionWith(values.Select(v => Split(v.Measure).Model));
        return used;
    }

    /// <summary>The filters of the query for one of the models: those on its own columns, and those that reach it through the relations.</summary>
    private async Task<IReadOnlyList<FilterSpec>> FiltersForAsync(string name, IReadOnlyList<FilterSpec> filters, CancellationToken cancellationToken)
    {
        var local = new List<FilterSpec>();
        var simple = filters.Where(f => OwnersOf(f).Distinct().Count() <= 1).Select(f => (Model: OwnersOf(f).FirstOrDefault() ?? name, Filter: Localize(f))).ToArray();
        // (Region = North and Country = France) or...: each condition on its own
        var mixed = filters.Where(f => OwnersOf(f).Distinct().Count() > 1).ToArray();
        for (var i = 0; i < mixed.Length; i++)
        {
            if (mixed[i].Alternatives!.Count > ManyAlternatives && await LookedUpAsync(name, mixed[i], cancellationToken).ConfigureAwait(false) is { } found)
            {
                local.Add(found);
                continue;
            }
            // With several sales for a customer, the conditions must be those of the same one: the bike was bought in 2025
            var joint = relations.Relations.Any(r => r.BothWays) ? filters.Where(f => OwnersOf(f).Any(o => o != name)).Except(mixed.Take(i + 1)).ToArray() : [];
            var groups = new List<IReadOnlyList<FilterSpec>>();
            foreach (var group in mixed[i].Alternatives!)
                groups.Add(await FiltersForAsync(name, [.. joint, .. group], cancellationToken).ConfigureAwait(false));
            local.Add(FilterSpec.AnyOf(groups));
        }
        local.AddRange(simple.Where(f => f.Model == name).Select(f => f.Filter));
        if (simple.Any(f => f.Model != name))
            local.AddRange(await relations.FiltersAsync(name, m => simple.Where(f => f.Model == m).Select(f => f.Filter), new SetSource(models), null, cancellationToken).ConfigureAwait(false));
        return local;
    }

    // The rows of a matrix, rather than elements picked one by one: the models are not asked for each of them
    private const int ManyAlternatives = 8;

    /// <summary>
    /// A filter with many alternatives over several models, for one of them: the columns of the others are read once, with one row for each
    /// value in common, rather than filtered for each alternative. Null when a condition cannot be read that way.
    /// </summary>
    private async Task<FilterSpec?> LookedUpAsync(string name, FilterSpec filter, CancellationToken cancellationToken)
    {
        var columns = new Dictionary<(string Field, DateGrain Grain), (string Field, (string? Key, object? Value)[] Rows, ILookup<string, string?> ByValue)>();
        var alternatives = new List<IReadOnlyList<FilterSpec>>();
        foreach (var group in filter.Alternatives!)
        {
            var local = new List<FilterSpec>();
            foreach (var condition in group)
            {
                if (condition.Operator is not (FilterOperator.In or FilterOperator.NotIn) || condition.Aggregation is not null) return null;
                var owner = Split(condition.Field).Model;
                if (owner == name) local.Add(Localize(condition));
                else if (relations.Reaches(owner, name))
                {
                    var column = new FieldRef(condition.Field, condition.Grain);
                    if (!columns.TryGetValue((column.Field, column.Grain), out var read))
                    {
                        if (IsAmbiguous(name, column) || Place(name, column) is not { } place || (place.Through is null && place.Known is null)) return null;
                        place = await SettleAsync(name, place.Through is null ? LookedUp(place) : place, cancellationToken).ConfigureAwait(false);
                        var rows = (await LookupAsync([place.Through!], cancellationToken).ConfigureAwait(false)).Values.Select(r => (Key: InvariantValue.Format(r.Key), Value: r.Values[0])).ToArray();
                        columns[(column.Field, column.Grain)] = read = (place.Column.Field, rows, rows.ToLookup(r => KeyOf(r.Value), r => r.Key));
                    }
                    local.Add(Keys(condition, read));
                }
            }
            alternatives.Add(local);
        }
        return FilterSpec.AnyOf(alternatives);

        static FilterSpec Keys(FilterSpec condition, (string Field, (string? Key, object? Value)[] Rows, ILookup<string, string?> ByValue) column)
        {
            var type = column.Rows.Select(r => r.Value).FirstOrDefault(v => v is not null)?.GetType();
            // As the values of the column are written
            var values = condition.Values.Select(v => v is null || type is null || type == typeof(DatePeriod) ? v ?? Missing
                : InvariantValue.TryParse(v, type, out var value) ? KeyOf(value) : null).OfType<string>().ToHashSet();
            var isIn = condition.Operator == FilterOperator.In;
            // The rows without a related one are blank
            if (values.Contains(Missing) == isIn)
                return new(column.Field, FilterOperator.NotIn, [.. column.Rows.Where(r => values.Contains(KeyOf(r.Value)) != isIn).Select(r => r.Key)]);
            return new(column.Field, FilterOperator.In, isIn ? [.. values.SelectMany(v => column.ByValue[v])] : [.. column.Rows.Where(r => !values.Contains(KeyOf(r.Value))).Select(r => r.Key)]);
        }
    }

    private static IEnumerable<string> FieldsOf(FilterSpec filter) =>
        filter.Operator == FilterOperator.AnyOf ? (filter.Alternatives ?? []).SelectMany(g => g).SelectMany(FieldsOf) : [filter.Field];

    private IEnumerable<string> OwnersOf(FilterSpec filter) =>
        filter.Operator == FilterOperator.AnyOf ? (filter.Alternatives ?? []).SelectMany(g => g).SelectMany(OwnersOf) : [Split(filter.Field).Model];

    private FilterSpec Localize(FilterSpec filter) =>
        filter.Operator == FilterOperator.AnyOf
            ? filter with { Alternatives = filter.Alternatives?.Select(g => (IReadOnlyList<FilterSpec>)[.. g.Select(Localize)]).ToArray() }
            : filter with { Field = Split(filter.Field).Field };

    // --- Names and values

    private bool IsOwn(string field) => Split(field).Model == Own;

    private bool UsesOthers(AnalyticQuery query) =>
        query.GroupBy.Any(g => !IsOwn(g.Field)) || query.Measures.Any(m => !IsOwn(m.Measure)) || (query.Filters ?? []).SelectMany(OwnersOf).Any(m => m != Own) || UsesMixed(query);

    // The measures that read several models; null when none does
    private MixedMeasures? MixedIn(IReadOnlyList<CalculatedMeasure>? calculations) => MixedMeasures.Of(Own, calculations, () => Sources.Select(s => s.Metadata));

    private bool UsesMixed(AnalyticQuery query) =>
        MixedIn(query.Calculations) is { } mixed && query.Measures.Select(m => m.Measure).Concat((query.Filters ?? []).Select(f => f.Field)).Any(mixed.IsMixed);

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

    private static string KeyOf(IEnumerable<object?> values) => string.Join("\u001f", values.Select(InvariantValue.KeyOf));

    private static string KeyOf(object? value) => InvariantValue.KeyOf(value);

    private static readonly string Missing = InvariantValue.KeyOf(null);

    // The values of a column of the result have the type of the first one: they are compared to be sorted
    private static object? Like(object? value, ref Type? type)
    {
        if (value is null) return null;
        type ??= value.GetType();
        return value.GetType() == type || !InvariantValue.TryParse(InvariantValue.Format(value), type, out var converted) ? value : converted;
    }
}
