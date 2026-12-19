using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// The ways the values of a column can be combined. EasyBI's own come first; an application adds its own (with a prefixed id,
/// such as <c>acme.range</c>), changes or removes EasyBI's. The designer offers the entries of the context's catalog, and a
/// <see cref="QuerySemanticModel"/> computes with its own: both are <see cref="Default"/> unless the application gives them
/// another one.
/// </summary>
public sealed class AggregationCatalog
{
    private static readonly IReadOnlyList<DataType> AllTypes = Compat.GetValues<DataType>();

    // Describes EasyBI's aggregations to the visuals that use one a catalog does not offer
    private static readonly AggregationCatalog BuiltIn = new();

    private readonly List<AggregationDefinition> _definitions;

    public AggregationCatalog()
        : this(
        [
            new(Aggregation.Sum.Id, Strings.Localized(nameof(Strings.AggregationSum))) { Badge = "Σ" },
            new(Aggregation.Average.Id, Strings.Localized(nameof(Strings.AggregationAverage))) { Badge = Strings.Localized(nameof(Strings.AggregationAverageBadge)) },
            new(Aggregation.Min.Id, Strings.Localized(nameof(Strings.AggregationMin))) { Badge = Strings.Localized(nameof(Strings.AggregationMinBadge)) },
            new(Aggregation.Max.Id, Strings.Localized(nameof(Strings.AggregationMax))) { Badge = Strings.Localized(nameof(Strings.AggregationMaxBadge)) },
            new(Aggregation.Count.Id, Strings.Localized(nameof(Strings.AggregationCount)))
            {
                Badge = Strings.Localized(nameof(Strings.AggregationCountBadge)),
                Format = "N0",
                DataTypes = AllTypes,
            },
            new(Aggregation.DistinctCount.Id, Strings.Localized(nameof(Strings.AggregationDistinctCount)))
            {
                Badge = Strings.Localized(nameof(Strings.AggregationDistinctCountBadge)),
                Format = "N0",
                DataTypes = AllTypes,
            },
        ])
    {
    }

    private AggregationCatalog(List<AggregationDefinition> definitions) => _definitions = definitions;

    /// <summary>The catalog of the application, used unless a context or a model is given another one: add your aggregations to it at startup.</summary>
    public static AggregationCatalog Default { get; } = new();

    /// <summary>
    /// A catalog of these entries only, such as those of a server (<see cref="DataSerializer.DeserializeAggregations"/>): the
    /// designer offers them, and the server computes them, since their code does not travel.
    /// </summary>
    /// <exception cref="ArgumentException">An id is there twice.</exception>
    public static AggregationCatalog From(IEnumerable<AggregationDefinition> definitions)
    {
        var catalog = new AggregationCatalog([]);
        foreach (var definition in definitions)
        {
            if (catalog.Find(new(definition.Id)) is not null)
                throw new ArgumentException($"The aggregation '{definition.Id}' is declared twice.", nameof(definitions));
            catalog._definitions.Add(definition);
        }
        return catalog;
    }

    public IReadOnlyList<AggregationDefinition> Definitions => _definitions;

    public AggregationDefinition? Find(Aggregation aggregation) => _definitions.Find(d => d.Id == aggregation.Id);

    /// <summary>The entry of an aggregation, or EasyBI's own when the catalog does not offer it any more.</summary>
    public AggregationDefinition? Describe(Aggregation aggregation) => Find(aggregation) ?? BuiltIn.Find(aggregation);

    /// <summary>The aggregations that apply to a column of this type.</summary>
    public IReadOnlyList<AggregationDefinition> For(DataType dataType) => [.. _definitions.Where(d => d.DataTypes.Contains(dataType))];

    /// <summary>Its name in the EasyBI language ("Sum", "Somme"...), or its id when nothing describes it.</summary>
    public string Caption(Aggregation aggregation) => Describe(aggregation)?.Caption.ToString() ?? aggregation.Id;

    /// <summary>Adds an aggregation of the application.</summary>
    /// <exception cref="ArgumentException">Its id has no prefix, or it has no code.</exception>
    /// <exception cref="InvalidOperationException">Its id is already declared: use <see cref="Replace"/>.</exception>
    public AggregationCatalog Add(AggregationDefinition definition)
    {
        var id = definition.Id;
        if (definition.Compute is null)
            throw new ArgumentException($"The aggregation '{id}' has no code to compute it: give it to its constructor.", nameof(definition));
        if (id.IndexOf('.') <= 0 || id.EndsWith(".", StringComparison.Ordinal))
            throw new ArgumentException($"The id of an aggregation declared by an application has a prefix, such as 'company.{id}': '{id}' has none.", nameof(definition));
        if (Find(new(id)) is not null)
            throw new InvalidOperationException($"The aggregation '{id}' is already declared: replace it instead.");
        _definitions.Add(definition);
        return this;
    }

    /// <summary>
    /// Changes an entry, such as EasyBI's with another caption (<c>catalog.Find(Aggregation.Sum) with { ... }</c>), in its place.
    /// Code given to one of EasyBI's computes everything aggregated that way: with <c>Count</c>, the numbers of rows too.
    /// </summary>
    /// <exception cref="InvalidOperationException">No entry has its id.</exception>
    public AggregationCatalog Replace(AggregationDefinition definition)
    {
        var index = _definitions.FindIndex(d => d.Id == definition.Id);
        if (index < 0) throw new InvalidOperationException($"The aggregation '{definition.Id}' is not declared: add it instead.");
        _definitions[index] = definition;
        return this;
    }

    /// <summary>Stops offering an aggregation. A visual that uses one of EasyBI's still shows it.</summary>
    /// <returns>False when the catalog does not have it.</returns>
    public bool Remove(Aggregation aggregation) => _definitions.RemoveAll(d => d.Id == aggregation.Id) > 0;
}
