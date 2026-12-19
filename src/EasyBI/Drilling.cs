using System.Globalization;

namespace EasyBI;

/// <summary>What a visual shows of the hierarchy of its axis, and where the end user can go from there.</summary>
/// <param name="Hierarchy">The hierarchy.</param>
/// <param name="First">The index of the first level shown.</param>
/// <param name="Count">The number of levels shown, from <paramref name="First"/>.</param>
/// <param name="Path">How the end user came there.</param>
public sealed record DrillState(HierarchyDescriptor Hierarchy, int First, int Count, DrillPath Path)
{
    /// <summary>The place of the hierarchy among the fields of the axis.</summary>
    internal int AxisIndex { get; init; }

    internal ModelMetadata? Metadata { get; init; }

    /// <summary>The columns shown.</summary>
    public IReadOnlyList<FieldRef> Levels => [.. Hierarchy.Levels.Skip(First).Take(Count)];

    /// <summary>Whether there is a level below, to go to or into.</summary>
    public bool CanGoDown => First + Count < Hierarchy.Levels.Count;

    /// <summary>Whether the axis has room for one level more.</summary>
    public bool CanExpand { get; init; }

    public bool CanGoUp => Path.Steps.Count > 0;

    /// <summary>The elements gone into, from the widest.</summary>
    public IReadOnlyList<SelectedElement> Elements => [.. Path.Steps.Select(s => s.Element).OfType<SelectedElement>()];

    /// <summary>What the user went into, as they read it in the current language: "North › Lille", "2024 Q1". Empty on the first level.</summary>
    public string Description => SelectedElement.Scope(Elements, []) is { } scope
        ? string.Join(" › ", scope.Fields.Select((f, i) => f.Display(scope.Values[i])))
        : "";
}

/// <summary>
/// Goes down and up the hierarchy of a visual. Only the axis is explored, by its first field that references a hierarchy
/// (<see cref="FieldRef.Hierarchy"/>); its other fields stay. Pure functions: an application keeps the
/// <see cref="DrillPath"/> and queries the visual <see cref="Apply"/> gives.
/// </summary>
public static class Drilling
{
    /// <summary>The automatic levels of a column of dates.</summary>
    private static readonly DateGrain[] DateLevels = [DateGrain.Year, DateGrain.Quarter, DateGrain.Month, DateGrain.Day];

    /// <summary>The hierarchies of a model: those it declares, then the one of each other column of dates.</summary>
    public static IReadOnlyList<HierarchyDescriptor> HierarchiesOf(ModelMetadata metadata) =>
    [
        .. metadata.Hierarchies,
        .. metadata.Columns
            .Where(f => f.DataType == DataType.Date && metadata.Hierarchies.All(h => h.Name != f.Name))
            .Select(f => new HierarchyDescriptor(f.Name, f.Caption, [.. DateLevels.Select(g => new FieldRef(f.Name, g))])),
    ];

    /// <summary>A hierarchy of a model by its name; null when there is none.</summary>
    public static HierarchyDescriptor? Find(ModelMetadata metadata, string name) => HierarchiesOf(metadata).FirstOrDefault(h => h.Name == name);

    /// <summary>
    /// The hierarchy that a column of dates brings where the user puts it: the one under its name, when it starts with that date.
    /// Null for another column.
    /// </summary>
    public static HierarchyDescriptor? OfDate(ModelMetadata metadata, string field) =>
        metadata.Fields.Any(f => f.Name == field && f.DataType == DataType.Date) && Find(metadata, field) is { } hierarchy && hierarchy.Levels[0].Field == field
            ? hierarchy
            : null;

    /// <summary>The hierarchy that a field of an axis opens; null when it names none, or one that is not there or that it is not a level of.</summary>
    public static HierarchyDescriptor? HierarchyOf(ModelMetadata metadata, FieldRef field) =>
        field is { Hierarchy: { } name, Set: null } && Find(metadata, name) is { } hierarchy && hierarchy.Levels.Any(l => l.Key == field.Key) ? hierarchy : null;

    /// <summary>A reference to a hierarchy, opening on its first level.</summary>
    public static FieldRef Reference(HierarchyDescriptor hierarchy) => hierarchy.Levels[0] with { Hierarchy = hierarchy.Name };

    /// <summary>
    /// Where a visual is in the hierarchy of its axis, or null when it has none (or no longer: the field is not one of its levels). The
    /// moves of <paramref name="path"/> that no longer fit (made in another visual, or the model changed since) are left out, with those that follow.
    /// </summary>
    /// <param name="visual">The visual as the report defines it.</param>
    /// <param name="metadata">Its model.</param>
    /// <param name="path">The moves of the end user; null for none.</param>
    /// <param name="types">The visual types, which limit the fields of an axis; EasyBI's when null.</param>
    public static DrillState? StateOf(VisualDefinition visual, ModelMetadata metadata, DrillPath? path = null, VisualTypeCatalog? types = null)
    {
        if (visual.Type.IsContent()) return null;
        // The first one that leads somewhere: a field may name a hierarchy that is no longer there
        var index = visual.Axis.ToList().FindIndex(a => HierarchyOf(metadata, a) is not null);
        if (index < 0) return null;
        var hierarchy = HierarchyOf(metadata, visual.Axis[index])!;
        var well = (types ?? VisualTypeCatalog.Default).Get(visual.Type).Axis;
        if (!well.IsUsed) return null;
        // The level the report opens on
        var opened = visual.Axis[index];
        var first = hierarchy.Levels.ToList().FindIndex(l => l.Key == opened.Key);
        if (path is not null && (path.VisualId is { } id && id != visual.Id || path.From is { } start && (start.Key, start.Hierarchy) != (opened.Key, opened.Hierarchy)))
            path = null;
        var count = 1;
        var room = (well.MaxFields ?? int.MaxValue) - (visual.Axis.Count - 1);
        var steps = new List<DrillStep>();
        foreach (var step in path?.Steps ?? [])
        {
            if (first + count >= hierarchy.Levels.Count) break;
            if (step.Action == DrillAction.Expand)
            {
                if (count >= room) break;
                count++;
            }
            else
            {
                if (step.Action == DrillAction.Into
                    && !(step.Element is { } element && element.Fields.Select(f => f.Key).SequenceEqual(hierarchy.Levels.Skip(first).Take(count).Select(l => l.Key))
                        && element.Values.Count == element.Fields.Count)) break;
                first += count;
                count = 1;
            }
            steps.Add(step.Element is { } into && Read(into, metadata) is var dated && !ReferenceEquals(dated, into) ? step with { Element = dated } : step);
        }
        // The same path when there is nothing to say of it
        var read = path is { VisualId: not null, From: not null } && path.Steps.Count == steps.Count && path.Steps.Zip(steps, ReferenceEquals).All(same => same)
            ? path
            : new() { VisualId = visual.Id, From = opened with { Labels = null }, Steps = steps };
        return new DrillState(hierarchy, first, count, read)
        {
            AxisIndex = index,
            Metadata = metadata,
            CanExpand = first + count < hierarchy.Levels.Count && count < room,
        };
    }

    // A date that came as JSON is a text again: it reads and filters as a date
    private static SelectedElement Read(SelectedElement element, ModelMetadata metadata)
    {
        bool IsText(int i) => element.Values[i] is string && metadata.Fields.Any(f => f.Name == element.Fields[i].Field && f.DataType == DataType.Date);
        return Enumerable.Range(0, element.Fields.Count).Any(IsText)
            ? new(element.Fields, [.. element.Values.Select((v, i) => IsText(i) ? DateOf((string)v!) : v)])
            : element;

        static object DateOf(string text) =>
            text.Length == 10 && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day
            : DateTime.TryParseExact(text, ["yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
            : text;
    }

    /// <summary>
    /// The visual as it is queried and drawn: the levels shown on its axis, the elements gone into as filters, and its sort on
    /// the hierarchy following the levels.
    /// </summary>
    public static VisualDefinition Apply(VisualDefinition visual, DrillState? state)
    {
        if (state is null) return visual;
        var reference = visual.Axis[state.AxisIndex];
        // The texts given to the values of a level stay its own
        var levels = state.Levels.Select(l => l.Key == reference.Key ? reference with { Hierarchy = null } : l).ToArray();
        var sort = visual.Sort;
        if (sort is not null && sort.Key == reference.Key)
        {
            // The finest date also orders the wider ones; the cities in order would split the regions
            var isOneColumn = levels.All(l => l.Field == levels[0].Field);
            sort = sort with { Key = (isOneColumn ? levels[^1] : levels[0]).Key };
        }
        // A value under the name of a level (the cities counted for each region) was told apart from the first one only
        if (state.Metadata is { } metadata) (visual, sort) = NameAggregations(visual, levels, sort, metadata);
        return visual with
        {
            // A column of the axis that is also a level shown is there once
            Axis = [.. Others(visual.Axis.Take(state.AxisIndex)), .. levels, .. Others(visual.Axis.Skip(state.AxisIndex + 1))],
            Filters = [.. visual.Filters, .. state.Elements.SelectMany(e => e.Filters)],
            Sort = sort,
        };

        IEnumerable<FieldRef> Others(IEnumerable<FieldRef> fields) => fields.Where(f => levels.All(l => l.Key != f.Key));
    }

    private static (VisualDefinition Visual, SortSpec? Sort) NameAggregations(VisualDefinition visual, IReadOnlyList<FieldRef> levels, SortSpec? sort, ModelMetadata metadata)
    {
        bool IsGroup(string key) => levels.Any(l => l.Key == key);
        var isSortedOnLevel = sort is not null && sort != visual.Sort || visual.Sort is null || visual.Axis.Append(visual.Legend).Any(f => f?.Key == visual.Sort.Key);
        MeasureRef Named(MeasureRef value)
        {
            if (value.Aggregation is not null || !IsGroup(value.Measure)) return value;
            var named = value with { Aggregation = metadata.Fields.FirstOrDefault(f => f.Name == value.Measure)?.DefaultAggregation ?? Aggregation.Count };
            if (!isSortedOnLevel && sort!.Key == value.Key) sort = sort with { Key = named.Key };
            return named;
        }
        if (!visual.Measures.Concat(visual.Tooltip?.Values ?? []).Any(v => v.Aggregation is null && IsGroup(v.Measure))) return (visual, sort);
        visual = visual with
        {
            Values = [.. visual.Values.Select(Named)],
            X = visual.X is { } x ? Named(x) : null,
            Size = visual.Size is { } size ? Named(size) : null,
            Tooltip = visual.Tooltip is { } tooltip ? tooltip with { Values = [.. tooltip.Values.Select(Named)] } : null,
        };
        return (visual, sort);
    }

    /// <summary>
    /// The element of a click or of a menu, reduced to the levels shown: what <see cref="Into"/> goes into. Null when there is
    /// no level below, or when the element does not designate the levels (a total, a series of the legend).
    /// </summary>
    public static SelectedElement? ElementOf(DrillState state, SelectedElement? element)
    {
        if (element is null || !state.CanGoDown) return null;
        var places = state.Levels.Select(l => element.Fields.ToList().FindIndex(f => f.Key == l.Key)).ToArray();
        return places.Any(p => p < 0) ? null : new SelectedElement([.. places.Select(p => element.Fields[p])], [.. places.Select(p => element.Values[p])]);
    }

    /// <summary>The path once gone into an element, or the same path when it cannot be.</summary>
    public static DrillPath Into(DrillState state, SelectedElement? element) =>
        ElementOf(state, element) is { } into ? With(state, new DrillStep(DrillAction.Into) { Element = into }) : state.Path;

    /// <summary>The path once at the level below for every element.</summary>
    public static DrillPath Next(DrillState state) => state.CanGoDown ? With(state, new DrillStep(DrillAction.Next)) : state.Path;

    /// <summary>The path once the level below shows next to the others.</summary>
    public static DrillPath Expand(DrillState state) => state.CanExpand ? With(state, new DrillStep(DrillAction.Expand)) : state.Path;

    /// <summary>The path without its last move.</summary>
    public static DrillPath Up(DrillState state) =>
        state.CanGoUp ? state.Path with { Steps = [.. state.Path.Steps.Take(state.Path.Steps.Count - 1)] } : state.Path;

    private static DrillPath With(DrillState state, DrillStep step) => state.Path with { Steps = [.. state.Path.Steps, step] };
}
