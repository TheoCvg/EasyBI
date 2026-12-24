
namespace EasyBI.Sample.Navigation;

/// <summary>
/// A link from the visuals of a report to another report, offered in their menu (<see cref="Command"/>): the target report opens
/// on the data the user points at. Fields and parameters go by their name; <see cref="Fields"/> and
/// <see cref="Parameters"/> map those named otherwise in the target.
/// </summary>
/// <param name="Target">The id of the report to open, which the application's loader knows.</param>
/// <param name="Caption">What the menu shows.</param>
public sealed record ReportLink(string Target, LocalizedText Caption)
{
    /// <summary>What tells the link from the others: to give when two links open the same report.</summary>
    public string Id { get; init; } = Target;

    /// <summary>The model whose visuals offer the link; null for any.</summary>
    public string? Model { get; init; }

    /// <summary>True to offer the link only on an element (a bar, a row), not on the visual as a whole.</summary>
    public bool RequiresElement { get; init; }

    /// <summary>The model of the target's filters; null for the visual's.</summary>
    public string? TargetModel { get; init; }

    /// <summary>Fields of the source named otherwise in the target: source name → target name.</summary>
    public IReadOnlyDictionary<string, string> Fields { get; init; } = new Dictionary<string, string>();

    /// <summary>Parameters of the source named otherwise in the target: source name → target name.</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    /// <summary>The command offering the link in the menu of the visuals (<see cref="EditorConfiguration.Commands"/>).</summary>
    public EditorCommand Command => new("navigation." + Id, Caption)
    {
        Model = Model,
        Place = RequiresElement ? CommandPlace.Element : CommandPlace.Visual,
    };

    /// <summary>
    /// What the target receives from <paramref name="interaction"/>: the filters selecting the data the user points at
    /// (those of the visual, of its page and of the selections in other visuals, and those of the element), on the
    /// dimensions the target's model has (<paramref name="target"/>; all when null), and the values of the parameters.
    /// The target gets one filter per field: filters it could not tell apart by their field (several on one field,
    /// selections over several fields) come as a single <see cref="FilterOperator.AnyOf"/> requiring all of them.
    /// </summary>
    public NavigationArguments ArgumentsFor(InteractionContext interaction, ModelMetadata? target = null)
    {
        var model = TargetModel ?? interaction.Visual.Model;
        var element = interaction.ElementFilters.Select(f => Map(f, target)).OfType<FilterSpec>().ToArray();
        // The element is among the data the visual shows: its value on a field replaces the filters on that field
        var restricting = interaction.Filters.Select(f => Map(f, target)).OfType<FilterSpec>()
            .Where(f => f.Operator == FilterOperator.AnyOf || element.All(e => e.Field != f.Field));
        var filters = Combine([.. restricting, .. element]).Select(f => new ReportFilter(model, f)).ToArray();
        var parameters = new Dictionary<string, string?>();
        // Two parameters renamed alike: the last one wins
        foreach (var parameter in interaction.Parameters)
            parameters[Parameters.TryGetValue(parameter.Key, out var name) ? name : parameter.Key] = parameter.Value;
        return new NavigationArguments(filters, parameters);
    }

    // One filter per field, as a filter bar holds them (a filter replaces the one on its field, and every AnyOf is on
    // no field): the others are ANDed into a single AnyOf, with one alternative per combination of theirs
    private static IReadOnlyList<FilterSpec> Combine(IReadOnlyList<FilterSpec> filters)
    {
        bool Alone(FilterSpec f) =>
            f.Operator != FilterOperator.AnyOf && filters.Count(o => o.Operator != FilterOperator.AnyOf && o.Field == f.Field) == 1;
        var others = filters.Where(f => !Alone(f)).ToArray();
        if (others.Length == 0) return filters;
        IReadOnlyList<IReadOnlyList<FilterSpec>> groups = [[]];
        foreach (var filter in others)
        {
            IReadOnlyList<IReadOnlyList<FilterSpec>> alternatives = filter.Operator == FilterOperator.AnyOf ? filter.Alternatives ?? [] : [[filter]];
            groups = [.. groups.SelectMany(g => alternatives.Select(a => (IReadOnlyList<FilterSpec>)[.. g, .. a]))];
        }
        return [.. filters.Where(Alone), FilterSpec.AnyOf(groups)];
    }

    // The filter on the target's field; null when the target has no such column (a filter on a measure stays behind)
    private FilterSpec? Map(FilterSpec filter, ModelMetadata? target)
    {
        if (filter.Operator == FilterOperator.AnyOf)
        {
            var groups = new List<IReadOnlyList<FilterSpec>>();
            foreach (var group in filter.Alternatives ?? [])
            {
                var mapped = group.Select(f => Map(f, target)).ToArray();
                if (mapped.Any(f => f is null)) return null;
                groups.Add([.. mapped.OfType<FilterSpec>()]);
            }
            return FilterSpec.AnyOf(groups);
        }
        // The groups of one visual mean nothing to another report
        if (filter.Aggregation is not null) return null;
        var field = Fields.TryGetValue(filter.Field, out var renamed) ? renamed : filter.Field;
        if (target is not null && target.Fields.FirstOrDefault(f => f.Name == field) is not { Kind: FieldKind.Column }) return null;
        return filter with { Field = field };
    }
}

/// <summary>What a report receives when it is opened from another one: filters and values of parameters to impose.</summary>
public sealed record NavigationArguments(IReadOnlyList<ReportFilter> Filters, IReadOnlyDictionary<string, string?> Parameters)
{
    public static NavigationArguments None { get; } = new([], new Dictionary<string, string?>());
}
