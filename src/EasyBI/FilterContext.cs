using EasyBI.Resources;

namespace EasyBI;

/// <summary>An element picked in a visual: the value of each dimension that identifies it (a bar: its category and series).</summary>
public sealed record SelectedElement(IReadOnlyList<FieldRef> Fields, IReadOnlyList<object?> Values)
{
    /// <summary>Invariant form of each value, as the filters hold it.</summary>
    public IReadOnlyList<string?> Keys { get; } = [.. Values.Select(InvariantValue.Format)];

    /// <summary>Equality filters on each dimension.</summary>
    public IReadOnlyList<FilterSpec> Filters => [.. Fields.Select((f, i) => f.Matching([Keys[i]]))];

    /// <summary>True when both designate the same element (same dimensions, same values).</summary>
    public bool SameAs(SelectedElement other) => Fields.SequenceEqual(other.Fields) && Keys.SequenceEqual(other.Keys);

    /// <summary>
    /// What restricts the data around elements: the ones gone into to reach them, from the widest, without what a later one or each
    /// of <paramref name="then"/> already says (a quarter says its year). Null for nothing.
    /// </summary>
    internal static SelectedElement? Scope(IReadOnlyList<SelectedElement> path, IReadOnlyList<SelectedElement> then)
    {
        var all = path.SelectMany(e => e.Fields.Select((f, i) => (Field: f, Value: e.Values[i]))).ToList();
        var kept = all.Where((p, i) => !all.Skip(i + 1).Any(l => Says(l.Field, p.Field))
            && !(then.Count > 0 && then.All(e => e.Fields.Any(f => Says(f, p.Field))))).ToList();
        return kept.Count == 0 ? null : new([.. kept.Select(p => p.Field)], [.. kept.Select(p => p.Value)]);

        static bool Says(FieldRef finer, FieldRef wider) =>
            finer.Field == wider.Field && finer.Set is null && (finer.Grain == DateGrain.None || finer.Grain >= wider.Grain && wider.Grain != DateGrain.None);
    }

    internal string Describe(ModelMetadata metadata) =>
        string.Join(", ", Fields.Select((f, i) => $"{Caption(metadata, f)} = {f.Display(Values[i])}"));

    internal static string Caption(ModelMetadata metadata, FieldRef field) =>
        DateGrains.Caption(metadata.Fields.FirstOrDefault(f => f.Name == field.Field)?.Caption ?? field.Field, field.Grain);
}

/// <summary>
/// Selection made in a visual, which filters the other visuals of the same model: one or several
/// <see cref="Elements"/> (Ctrl+click), a row being kept when it belongs to any of them.
/// </summary>
public sealed record CrossFilter(string SourceVisualId, string Model, IReadOnlyList<SelectedElement> Elements)
{
    /// <summary>What the user had gone into when they picked the elements (a city of the North, not its namesake elsewhere); null for nothing.</summary>
    public SelectedElement? Within { get; init; }

    /// <summary>The other models whose fields the elements may have (<see cref="RelatedSemanticModel"/>): these fields filter the visuals of their own model.</summary>
    public IReadOnlyList<string> Related { get; init; } = [];

    /// <summary>
    /// Filters added to the other visuals: equality filters for one element, a list of values when the elements only
    /// differ on one dimension, otherwise one <see cref="FilterOperator.AnyOf"/> filter.
    /// </summary>
    public IReadOnlyList<FilterSpec> Filters => [.. Within?.Filters ?? [], .. ElementFilters];

    /// <summary>
    /// What the selection filters in the visuals of <paramref name="model"/>. The elements of a visual of the sales by country of their
    /// customer filter the customers; several of them, each with a product and a country, filter the sales as they are and the customers on these countries.
    /// </summary>
    internal IEnumerable<FilterSpec> FiltersOn(string model)
    {
        if (Related.Count == 0) return model == Model ? Filters : [];
        return Filters.Select(filter =>
        {
            var owners = OwnersOf(filter).Distinct().ToArray();
            if (owners.Length <= 1) return (owners.FirstOrDefault() ?? Model) == model ? Local(filter) : null;
            if (model == Model) return filter;
            var groups = filter.Alternatives!.Select(g => (IReadOnlyList<FilterSpec>)[.. g.Where(f => OwnersOf(f).All(o => o == model)).Select(Local)]).ToArray();
            return groups.All(g => g.Count > 0) ? FilterSpec.AnyOf(groups) : null;
        }).OfType<FilterSpec>();

        IEnumerable<string> OwnersOf(FilterSpec filter) =>
            filter.Operator == FilterOperator.AnyOf ? (filter.Alternatives ?? []).SelectMany(g => g).SelectMany(OwnersOf) : [OwnerOf(filter.Field)];

        string OwnerOf(string field) =>
            Related.Where(m => field.StartsWith(RelatedSemanticModel.NameOf(m, ""), StringComparison.Ordinal)).OrderByDescending(m => m.Length).FirstOrDefault() ?? Model;

        FilterSpec Local(FilterSpec filter) => filter.Operator == FilterOperator.AnyOf
            ? filter with { Alternatives = filter.Alternatives?.Select(g => (IReadOnlyList<FilterSpec>)[.. g.Select(Local)]).ToArray() }
            : OwnerOf(filter.Field) is var owner && owner == Model ? filter : filter with { Field = filter.Field.Substring(owner.Length + 1) };
    }

    private IReadOnlyList<FilterSpec> ElementFilters
    {
        get
        {
            if (Elements.Count == 1) return Elements[0].Filters;
            if (VaryingField() is { } varying)
                return [.. Elements[0].Fields.Select((f, i) => f.Matching(i == varying ? [.. Elements.Select(e => e.Keys[i]).Distinct()] : [Elements[0].Keys[i]]))];
            return [FilterSpec.AnyOf([.. Elements.Select(e => e.Filters)])];
        }
    }

    /// <summary>Readable summary in the current language: "Region = North, Channel = Web", "Region = North or South".</summary>
    public string Describe(ModelMetadata metadata) =>
        Within is null ? DescribeElements(metadata) : $"{Within.Describe(metadata)}, {DescribeElements(metadata)}";

    private string DescribeElements(ModelMetadata metadata)
    {
        if (Elements.Count == 1) return Elements[0].Describe(metadata);
        var or = $" {Strings.SelectionOr} ";
        if (VaryingField() is { } varying)
            return string.Join(", ", Elements[0].Fields.Select((f, i) => $"{SelectedElement.Caption(metadata, f)} = " + (i == varying
                ? string.Join(or, Elements.Select(e => f.Display(e.Values[i])).Distinct())
                : f.Display(Elements[0].Values[i]))));
        return string.Join(or, Elements.Select(e => $"({e.Describe(metadata)})"));
    }

    /// <summary>The only dimension on which the elements differ, when they all have the same dimensions.</summary>
    private int? VaryingField()
    {
        var first = Elements[0];
        if (Elements.Any(e => !e.Fields.SequenceEqual(first.Fields))) return null;
        var varying = Enumerable.Range(0, first.Fields.Count)
            .Where(i => Elements.Any(e => e.Keys[i] != first.Keys[i]))
            .ToList();
        return varying.Count == 1 ? varying[0] : null;
    }
}

/// <summary>
/// Filtering state of a dashboard: global filters (slicers, saved with the report)
/// and cross-filtering (transient selections made by clicking in visuals, at most one per visual). Filters can be
/// imposed for a while (<see cref="Impose"/>), such as those of the report the user came from: they apply and show
/// like the others, but are not saved (<see cref="SavedFilters"/>). While the report is read (<see cref="StartReading"/>), what
/// the user changes is not saved either.
/// </summary>
public sealed class FilterContext
{
    // The filters of the report and of the page as they were opened, while the report is read
    private IReadOnlyList<ReportFilter>? _opened;
    private IReadOnlyList<ReportFilter> _openedPage = [];

    // The filters of the pages the reader changed, kept while they go from page to page
    private readonly Dictionary<string, IReadOnlyList<ReportFilter>> _readPages = [];

    private readonly List<ReportFilter> _filters = [];
    private readonly List<CrossFilter> _selections = [];

    // The filters an imposed one replaced (null: none), by model and field, until the user changes it
    private readonly Dictionary<(string Model, string Field), ReportFilter?> _replaced = [];

    /// <summary>Raised whenever a global filter or the selection changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The filters of the report, for all its pages (<see cref="ReportDefinition.Filters"/>).</summary>
    public IReadOnlyList<ReportFilter> Filters => _filters;

    /// <summary>The filters of the page shown, added to those of the report (<see cref="ReportPage.Filters"/>).</summary>
    public IReadOnlyList<ReportFilter> PageFilters { get; private set; } = [];

    /// <summary>The page whose filters apply (<see cref="ReportPage.Id"/>); null without one.</summary>
    public string? PageId { get; private set; }

    /// <summary>
    /// Raised when a filter of the page is changed (<see cref="SetPageFilter(ReportFilter)"/>, <see cref="RemovePageFilter"/>), not when another page is
    /// shown: whoever shows the page saves them in it, as a dashboard does.
    /// </summary>
    public event EventHandler? PageFiltersEdited;

    /// <summary>Applies the filters of a page, in place of those of the previous one; null for none.</summary>
    public void LoadPage(ReportPage? page)
    {
        var filters = page?.Filters ?? [];
        if (IsReading)
        {
            _openedPage = [.. filters];
            if (page is not null && _readPages.TryGetValue(page.Id, out var read)) filters = read;
        }
        if (page?.Id == PageId && filters.SequenceEqual(PageFilters)) return;
        PageId = page?.Id;
        PageFilters = [.. filters];
        OnChanged();
    }

    /// <summary>Adds or replaces the filter of the page on this field; one without values is removed, as with <see cref="SetFilter(string, FilterSpec)"/>.</summary>
    public void SetPageFilter(string model, FilterSpec filter)
    {
        if (IsRemoval(filter)) RemovePageFilter(model, filter.Field);
        else SetPageFilter((Find(PageFilters, model, filter.Field) ?? new ReportFilter(model, filter)) with { Filter = filter });
    }

    /// <summary>
    /// Adds or replaces the filter of the page on this field, whether readers see it and change it included. An empty one
    /// (<see cref="ReportFilter.Empty"/>) stays, to be filled in.
    /// </summary>
    public void SetPageFilter(ReportFilter set)
    {
        var (model, filter) = (set.Model, set.Filter);
        if (!set.IsEmpty && IsRemoval(filter))
        {
            RemovePageFilter(model, filter.Field);
            return;
        }
        if (IsRefused(_openedPage, model, filter.Field)) return;
        var index = PageFilters.ToList().FindIndex(f => f.Model == model && f.Filter.Field == filter.Field);
        if (index >= 0 && Same(PageFilters[index], set)) return;
        EditPage(index < 0 ? [.. PageFilters, set] : [.. PageFilters.Select((f, i) => i == index ? set : f)]);
    }

    public void RemovePageFilter(string model, string field)
    {
        if (IsRefused(_openedPage, model, field)) return;
        ReportFilter[] kept = [.. PageFilters.Where(f => f.Model != model || f.Filter.Field != field)];
        if (kept.Length < PageFilters.Count) EditPage(kept);
    }

    private void EditPage(ReportFilter[] filters)
    {
        PageFilters = filters;
        if (IsReading && PageId is { } page)
        {
            if (Same(filters, _openedPage)) _readPages.Remove(page);
            else _readPages[page] = filters;
        }
        PageFiltersEdited?.Invoke(this, EventArgs.Empty);
        OnChanged();
    }

    /// <summary>The filters of the report and of the page shown on a model, without the selections.</summary>
    public IReadOnlyList<FilterSpec> FiltersOn(string model) => [.. _filters.Concat(PageFilters).Where(f => f.Model == model && !f.IsEmpty).Select(f => f.Filter)];

    /// <summary>
    /// Selections made in visuals, one per source visual (Ctrl+click in another visual adds one). A visual is filtered
    /// by the selections of the others: a row must belong to each of them.
    /// </summary>
    public IReadOnlyList<CrossFilter> Selections => _selections;

    /// <summary>The selection made in a visual, if any.</summary>
    public CrossFilter? SelectionOf(string visualId) => _selections.FirstOrDefault(s => s.SourceVisualId == visualId);

    /// <summary>
    /// The filters to save with the report: <see cref="Filters"/> with those imposed (<see cref="Impose"/>) replaced by
    /// what they replaced. An imposed filter the user changed since is the user's, and saved. While the report is read, those it was opened with.
    /// </summary>
    public IReadOnlyList<ReportFilter> SavedFilters => _opened ?? WithoutImposed;

    private IReadOnlyList<ReportFilter> WithoutImposed =>
        [.. _filters.Select(f => _replaced.TryGetValue((f.Model, f.Filter.Field), out var replaced) ? replaced : f).OfType<ReportFilter>()];

    /// <summary>True when the filter on this field is imposed (<see cref="Impose"/>) and the user did not change it.</summary>
    public bool IsImposed(string model, string field) => _replaced.ContainsKey((model, field));

    /// <summary>
    /// Imposes filters, in place of those on the same fields, without them being saved (<see cref="SavedFilters"/>):
    /// the filters of the report the user came from, a parameter of the application... Changing or removing one makes
    /// it the user's. <see cref="Load"/> and <see cref="ClearImposed"/> forget them.
    /// </summary>
    public void Impose(IEnumerable<ReportFilter> filters)
    {
        if (PutImposed(filters)) OnChanged();
    }

    private bool PutImposed(IEnumerable<ReportFilter> filters)
    {
        var changed = false;
        foreach (var filter in filters)
        {
            var key = (filter.Model, filter.Filter.Field);
            var index = _filters.FindIndex(f => f.Model == filter.Model && f.Filter.Field == filter.Filter.Field);
            if (!_replaced.ContainsKey(key)) _replaced[key] = index >= 0 ? _filters[index] : null;
            if (index >= 0) _filters[index] = filter;
            else _filters.Add(filter);
            changed = true;
        }
        return changed;
    }

    /// <summary>Puts back the filters the imposed ones replaced.</summary>
    public void ClearImposed()
    {
        if (_replaced.Count == 0) return;
        var saved = WithoutImposed;
        _replaced.Clear();
        _filters.Clear();
        _filters.AddRange(saved);
        OnChanged();
    }

    /// <summary>
    /// Adds or replaces the global filter on this field. A filter without values is removed, except "one of no value"
    /// (<see cref="FilterOperator.In"/>), which keeps no row: every value unchecked.
    /// </summary>
    public void SetFilter(string model, FilterSpec filter)
    {
        if (IsRemoval(filter))
        {
            RemoveFilter(model, filter.Field);
            return;
        }
        var known = _replaced.TryGetValue((model, filter.Field), out var replaced) && replaced is not null ? replaced : Find(_filters, model, filter.Field);
        SetFilter((known ?? new ReportFilter(model, filter)) with { Filter = filter });
    }

    /// <summary>
    /// Adds or replaces the global filter on this field, whether readers see it and change it included. An empty one
    /// (<see cref="ReportFilter.Empty"/>) stays, to be filled in.
    /// </summary>
    public void SetFilter(ReportFilter set)
    {
        var (model, filter) = (set.Model, set.Filter);
        if (IsRefused(_opened, model, filter.Field)) return;
        _replaced.Remove((model, filter.Field));
        var index = _filters.FindIndex(f => f.Model == model && f.Filter.Field == filter.Field);
        if (!set.IsEmpty && IsRemoval(filter))
        {
            if (index >= 0) RemoveFilter(model, filter.Field);
            return;
        }
        if (index >= 0 && Same(_filters[index], set)) return;
        if (index >= 0) _filters[index] = set;
        else _filters.Add(set);
        OnChanged();
    }

    public void RemoveFilter(string model, string field)
    {
        if (IsRefused(_opened, model, field)) return;
        // Removed by the user: what it replaced stays removed
        _replaced.Remove((model, field));
        if (_filters.RemoveAll(f => f.Model == model && f.Filter.Field == field) > 0)
            OnChanged();
    }

    /// <summary>Replaces all global filters (when a report is opened) and clears the selection.</summary>
    public void Load(IEnumerable<ReportFilter> filters)
    {
        _replaced.Clear();
        _filters.Clear();
        _filters.AddRange(filters);
        _selections.Clear();
        if (IsReading)
        {
            _opened = [.. _filters];
            _readPages.Clear();
            PageFilters = _openedPage;
        }
        OnChanged();
    }

    // --- Reading the report ---

    /// <summary>
    /// The report is read rather than edited (<see cref="StartReading"/>): what the user changes in its filters is not saved, and those locked or
    /// hidden (<see cref="ReportFilter.IsLocked"/>, <see cref="ReportFilter.IsHidden"/>) do not change, whoever asks.
    /// </summary>
    public bool IsReading => _opened is not null;

    /// <summary>The filters of the report without what the reader changed; <see cref="SavedFilters"/>.</summary>
    public IReadOnlyList<ReportFilter> OpenedFilters => SavedFilters;

    /// <summary>The filters of the page shown without what the reader changed; <see cref="PageFilters"/> when the report is not being read.</summary>
    public IReadOnlyList<ReportFilter> OpenedPageFilters => IsReading ? _openedPage : PageFilters;

    /// <summary>Whether the reader changed a filter or selected elements: <see cref="Reset"/> would do something.</summary>
    public bool CanReset => IsReading && (_selections.Count > 0 || _readPages.Count > 0 || !Same(WithoutImposed, _opened!));

    /// <summary>From now on, the filters are those of a reader, starting from the current ones.</summary>
    public void StartReading()
    {
        if (IsReading) return;
        (_opened, _openedPage) = (WithoutImposed, [.. PageFilters]);
        OnChanged();
    }

    /// <summary>The report is edited again, with its own filters: those of the reader are forgotten.</summary>
    public void StopReading()
    {
        if (!IsReading) return;
        PutBack();
        (_opened, _openedPage) = (null, []);
        OnChanged();
    }

    /// <summary>Puts back the filters of every page as they were opened and clears the selections. Those imposed (<see cref="Impose"/>) stay.</summary>
    public void Reset()
    {
        if (!CanReset) return;
        PutBack();
        OnChanged();
    }

    private void PutBack()
    {
        var imposed = _filters.Where(f => _replaced.ContainsKey((f.Model, f.Filter.Field))).ToArray();
        _replaced.Clear();
        _filters.Clear();
        _filters.AddRange(_opened!);
        _selections.Clear();
        _readPages.Clear();
        PageFilters = _openedPage;
        PutImposed(imposed);
    }

    private bool IsRefused(IReadOnlyList<ReportFilter>? opened, string model, string field) =>
        IsReading && Find(opened ?? [], model, field) is { IsLocked: true } or { IsHidden: true };

    private static ReportFilter? Find(IEnumerable<ReportFilter> filters, string model, string field) =>
        filters.FirstOrDefault(f => f.Model == model && f.Filter.Field == field);

    private static bool Same(ReportFilter a, ReportFilter b) => a.IsLocked == b.IsLocked && a.IsHidden == b.IsHidden && SameFilter(a.Filter, b.Filter);

    // In any order: a filter cleared then filled in again goes last
    private static bool Same(IReadOnlyList<ReportFilter> a, IReadOnlyList<ReportFilter> b) =>
        a.Count == b.Count && a.All(f => Find(b, f.Model, f.Filter.Field) is { } other && Same(f, other));

    /// <summary>
    /// Selects the element clicked in a visual, in place of every current selection; clicking the only selected element
    /// again clears it. With <paramref name="extend"/> (Ctrl+click), the element is added to the selection of its visual,
    /// or removed from it when it was already selected, and the selections of the other visuals are kept.
    /// </summary>
    /// <param name="visual">What the visual shows.</param>
    /// <param name="selection">The element clicked.</param>
    /// <param name="extend">Whether the element joins the current selections.</param>
    /// <param name="drill">Where the user is in the hierarchy of the visual: the elements gone into restrict the selection too.</param>
    /// <param name="metadata">The model of the visual, when it may have fields of related ones: they filter the visuals of their own model.</param>
    public void Select(VisualDescription visual, DataSelection selection, bool extend = false, DrillState? drill = null, ModelMetadata? metadata = null)
    {
        if (SelectionFilters.Element(visual, selection) is not { } element) return;
        SelectedElement? Within(IReadOnlyList<SelectedElement> elements) => drill is null ? null : SelectedElement.Scope(drill.Elements, elements);
        var related = RelatedSemanticModel.OthersIn(metadata ?? drill?.Metadata);
        var index = _selections.FindIndex(s => s.SourceVisualId == visual.Id);
        if (extend && index >= 0)
        {
            var current = _selections[index];
            List<SelectedElement> elements = [.. current.Elements.Where(e => !e.SameAs(element))];
            if (elements.Count == current.Elements.Count) elements.Add(element);
            if (elements.Count == 0) _selections.RemoveAt(index);
            else _selections[index] = current with { Elements = elements, Within = Within(elements) };
        }
        else if (extend)
        {
            _selections.Add(new CrossFilter(visual.Id, visual.Model, [element]) { Within = Within([element]), Related = related });
        }
        else
        {
            var same = _selections is [{ Elements: [var only] } previous] && previous.SourceVisualId == visual.Id && only.SameAs(element);
            _selections.Clear();
            if (!same) _selections.Add(new CrossFilter(visual.Id, visual.Model, [element]) { Within = Within([element]), Related = related });
        }
        OnChanged();
    }

    /// <summary>Clears every selection.</summary>
    public void ClearSelection()
    {
        if (_selections.Count == 0) return;
        _selections.Clear();
        OnChanged();
    }

    /// <summary>Clears the selection made in one visual (removed from a dashboard, or its own clear button).</summary>
    public void ClearSelection(string visualId)
    {
        if (_selections.RemoveAll(s => s.SourceVisualId == visualId) > 0)
            OnChanged();
    }

    /// <summary>
    /// Readable summary of every selection in the current language, "Region = North or South and Channel = Web";
    /// <paramref name="metadata"/> gives the metadata of a model (selections of unknown models are left out).
    /// </summary>
    public string DescribeSelections(Func<string, ModelMetadata?> metadata)
    {
        var several = _selections.Count > 1;
        return string.Join($" {Strings.SelectionAnd} ", _selections
            .Select(s => (Selection: s, Model: metadata(s.Model)))
            .Where(d => d.Model is not null)
            .Select(d => (d.Selection, Text: d.Selection.Describe(d.Model!)))
            .Select(d => several && d.Selection.Elements.Count > 1 ? $"({d.Text})" : d.Text));
    }

    /// <summary>The elements of the selection to emphasize in a visual, when it is the source of one.</summary>
    public IReadOnlyList<DataSelection>? HighlightFor(VisualDescription visual) =>
        SelectionOf(visual.Id) is { } selection ? SelectionFilters.Highlight(visual, selection) : null;

    /// <summary>
    /// Filters to add to a visual: those of the report and of the page on its model, then the selections made in the other visuals of the
    /// same model (a visual is not filtered by its own selection).
    /// </summary>
    public IReadOnlyList<FilterSpec> FiltersFor(VisualDefinition visual) => FiltersFor(visual, visual.Model);

    /// <summary>
    /// The filters of a model around a visual, which may be of another one: those of the report and of the page, then the selections made
    /// in its visuals, except in <paramref name="visual"/> itself (see <see cref="RelationContext"/>).
    /// </summary>
    public IReadOnlyList<FilterSpec> FiltersFor(VisualDefinition visual, string model)
    {
        var filters = FiltersOn(model).ToList();
        foreach (var selection in _selections.Where(s => s.SourceVisualId != visual.Id))
            filters.AddRange(selection.FiltersOn(model));
        return filters;
    }

    /// <summary>The visual as it must be executed, dashboard filters included.</summary>
    public VisualDefinition Apply(VisualDefinition visual)
    {
        var extra = FiltersFor(visual);
        return extra.Count == 0 ? visual : visual with { Filters = [.. visual.Filters, .. extra] };
    }

    // "One of" nothing keeps no row, and the current period has no value to give
    private static bool IsRemoval(FilterSpec filter) => filter.Values.Count == 0 && filter.Operator is not (FilterOperator.In or FilterOperator.Current);

    private static bool SameFilter(FilterSpec a, FilterSpec b) =>
        a.Field == b.Field && a.Operator == b.Operator && a.Grain == b.Grain && a.Values.SequenceEqual(b.Values);

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>Turns a click in a visual into the element it designates, and finds the selected elements in a visual.</summary>
public static class SelectionFilters
{
    /// <summary>Opacity of the elements left out of the highlight.</summary>
    public const double DimmedOpacity = 0.3;

    /// <returns>The matching cross-filter, or null when the element carries no dimension (KPI, total).</returns>
    public static CrossFilter? Build(VisualDescription visual, DataSelection selection) =>
        Element(visual, selection) is { } element ? new CrossFilter(visual.Id, visual.Model, [element]) : null;

    /// <returns>The clicked element, or null when it carries no dimension (KPI, total).</returns>
    public static SelectedElement? Element(VisualDescription visual, DataSelection selection)
    {
        var picked = new List<(FieldRef Field, object? Value)>();
        switch (selection)
        {
            case CategorySelection { Category: var c, Series: var s } when visual.X is { } axis && c >= 0 && c < axis.CategoryValues.Count:
                var values = axis.CategoryValues[c];
                for (var i = 0; i < visual.Fields.Count && i < values.Count; i++)
                    picked.Add((visual.Fields[i], values[i]));
                if (visual.LegendField is { } legend && s is { } series && series >= 0 && series < visual.Series.Count)
                    picked.Add((legend, visual.Series[series].LegendValue));
                break;

            case MatrixSelection { Row: var r, Column: var c } when visual.Matrix?.Data is { } matrix:
                if (r is { } matrixRow && matrixRow >= 0 && matrixRow < matrix.Rows.Count)
                    picked.AddRange(visual.Fields.Select((a, i) => (a, matrix.Rows[matrixRow].Values.ElementAtOrDefault(i))));
                if (c is { } matrixColumn && matrixColumn >= 0 && matrixColumn < matrix.Columns.Count && visual.LegendField is { } columns)
                    picked.Add((columns, matrix.Columns[matrixColumn].Values[0]));
                break;

            case RowSelection { Row: var r } when visual.Table?.Data is { } table && r >= 0 && r < table.Rows.Count:
                var row = table.Rows[r];
                foreach (var field in visual.Fields.Append(visual.LegendField).OfType<FieldRef>())
                    picked.Add((field, row[table.IndexOf(field.Key)]));
                break;
        }
        return picked.Count == 0 ? null : new SelectedElement([.. picked.Select(p => p.Field)], [.. picked.Select(p => p.Value)]);
    }

    /// <summary>
    /// Where the selected elements are in the visual's current data: rows of a table, categories (and series) of a
    /// chart. Elements no longer shown are left out.
    /// </summary>
    public static IReadOnlyList<DataSelection> Highlight(VisualDescription visual, CrossFilter selection)
    {
        var highlight = new List<DataSelection>();
        foreach (var element in selection.Elements)
        {
            if (visual.Matrix?.Data is { } matrix)
            {
                highlight.AddRange(MatrixHighlight(visual, matrix, element));
                continue;
            }
            if (visual is { X: null, Table.Data: { } table })
            {
                var columns = element.Fields.Select(f => table.IndexOf(f.Key)).ToArray();
                if (columns.Any(c => c < 0)) continue;
                for (var r = 0; r < table.Rows.Count; r++)
                    if (columns.Select((c, i) => InvariantValue.Format(table.Rows[r][c]) == element.Keys[i]).All(m => m))
                        highlight.Add(new RowSelection(r));
                continue;
            }

            // A chart's element is made of its axis values, then possibly of its legend value
            var axis = visual.Fields.Count;
            if (visual.X is null || element.Fields.Count < axis || !element.Fields.Take(axis).SequenceEqual(visual.Fields)) continue;
            var hasSeries = element.Fields.Count == axis + 1;
            if (element.Fields.Count > axis + 1 || hasSeries && element.Fields[axis] != visual.LegendField) continue;

            for (var c = 0; c < visual.X.CategoryValues.Count; c++)
            {
                var values = visual.X.CategoryValues[c];
                if (values.Count < axis || Enumerable.Range(0, axis).Any(i => InvariantValue.Format(values[i]) != element.Keys[i]))
                    continue;
                if (!hasSeries)
                    highlight.Add(new CategorySelection(c));
                else
                    for (var s = 0; s < visual.Series.Count; s++)
                        if (InvariantValue.Format(visual.Series[s].LegendValue) == element.Keys[axis])
                            highlight.Add(new CategorySelection(c, s));
            }
        }
        return highlight;
    }

    /// <summary>
    /// True when the point of a series in a category is drawn as usual: nothing is highlighted, or it is part of the
    /// highlight.
    /// </summary>
    public static bool IsEmphasized(this IReadOnlyList<DataSelection>? highlight, int category, int series) =>
        highlight is not { Count: > 0 }
        || highlight.Any(h => h is CategorySelection c && c.Category == category && (c.Series is null || c.Series == series));

    /// <summary>True when a series has at least one emphasized point, or nothing is highlighted.</summary>
    public static bool IsEmphasized(this IReadOnlyList<DataSelection>? highlight, int series) =>
        highlight is not { Count: > 0 }
        || highlight.Any(h => h is CategorySelection c && (c.Series is null || c.Series == series));

    // A matrix's element: its rows (axis values), its column (legend value), or the cells of both
    private static IEnumerable<DataSelection> MatrixHighlight(VisualDescription visual, MatrixData matrix, SelectedElement element)
    {
        var axis = visual.Fields.Count;
        var onRows = element.Fields.Count >= axis && axis > 0 && element.Fields.Take(axis).SequenceEqual(visual.Fields);
        var columnField = onRows ? axis : 0;
        var onColumn = element.Fields.Count == columnField + 1 && element.Fields[columnField] == visual.LegendField;
        if (!onRows && !onColumn || element.Fields.Count != (onRows ? axis : 0) + (onColumn ? 1 : 0)) return [];

        int?[] rows = onRows
            ? [.. Enumerable.Range(0, matrix.Rows.Count)
                .Where(r => Enumerable.Range(0, axis).All(i => InvariantValue.Format(matrix.Rows[r].Values[i]) == element.Keys[i]))
                .Select(r => (int?)r)]
            : [null];
        int?[] columns = onColumn
            ? [.. Enumerable.Range(0, matrix.Columns.Count)
                .Where(c => InvariantValue.Format(matrix.Columns[c].Values[0]) == element.Keys[columnField])
                .Select(c => (int?)c)]
            : [null];
        return rows.SelectMany(r => columns.Select(c => (DataSelection)new MatrixSelection(r, c)));
    }

    /// <summary>
    /// True when a part of a matrix is drawn as usual: a cell (row and column), a row's header or total (no column), a
    /// column's total (no row), the grand total (neither). Nothing highlighted, or the part belongs to the highlight.
    /// </summary>
    public static bool IsMatrixEmphasized(this IReadOnlyList<DataSelection>? highlight, int? row, int? column) =>
        highlight is not { Count: > 0 }
        || highlight.OfType<MatrixSelection>().Any(m => (row, column) switch
        {
            ({ } r, { } c) => (m.Row is null || m.Row == r) && (m.Column is null || m.Column == c),
            ({ } r, null) => m.Row == r,
            (null, { } c) => m.Column == c,
            _ => false,
        });

    /// <summary>True when a row of a table is drawn as usual: nothing is highlighted, or it is part of the highlight.</summary>
    public static bool IsRowEmphasized(this IReadOnlyList<DataSelection>? highlight, int row) =>
        highlight is not { Count: > 0 } || highlight.Any(h => h is RowSelection r && r.Row == row);
}
