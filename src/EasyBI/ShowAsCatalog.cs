using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// The ways a value can be shown against a total (<see cref="MeasureRef.ShowAs"/>). EasyBI's own come first (percentage of the grand
/// total, of the row's, of the column's); an application adds its own (with a prefixed id, such as <c>acme.index</c>), changes or
/// removes EasyBI's. The designer offers the entries of the context's catalog, and a <see cref="QuerySemanticModel"/> computes with its own:
/// both are <see cref="Default"/> unless the application gives them another one.
/// </summary>
public sealed class ShowAsCatalog
{
    // Describes EasyBI's entries to the visuals that use one a catalog does not offer
    private static readonly ShowAsCatalog BuiltIn = new();

    private readonly List<ShowAsDefinition> _definitions;

    public ShowAsCatalog()
        : this(
        [
            new(ShowAsIds.PercentOfGrandTotal, Strings.Localized(nameof(Strings.ShowAsPercentOfGrandTotal)))
                { Total = ShowAsTotal.Grand, Badge = Strings.Localized(nameof(Strings.ShowAsPercentOfGrandTotalBadge)) },
            new(ShowAsIds.PercentOfRowTotal, Strings.Localized(nameof(Strings.ShowAsPercentOfRowTotal)))
                { Total = ShowAsTotal.Row, Badge = Strings.Localized(nameof(Strings.ShowAsPercentOfRowTotalBadge)) },
            new(ShowAsIds.PercentOfColumnTotal, Strings.Localized(nameof(Strings.ShowAsPercentOfColumnTotal)))
                { Total = ShowAsTotal.Column, Badge = Strings.Localized(nameof(Strings.ShowAsPercentOfColumnTotalBadge)) },
        ])
    {
    }

    private ShowAsCatalog(List<ShowAsDefinition> definitions) => _definitions = definitions;

    /// <summary>The catalog of the application, used unless a context or a model is given another one: add your entries to it at startup.</summary>
    public static ShowAsCatalog Default { get; } = new();

    /// <summary>
    /// A catalog of these entries only, such as those of a server (<see cref="DataSerializer.DeserializeShowAs"/>): the designer offers
    /// them, and the server computes them, since their code does not travel.
    /// </summary>
    /// <exception cref="ArgumentException">An id is there twice.</exception>
    public static ShowAsCatalog From(IEnumerable<ShowAsDefinition> definitions)
    {
        var catalog = new ShowAsCatalog([]);
        foreach (var definition in definitions)
        {
            if (catalog.Find(definition.Id) is not null)
                throw new ArgumentException($"The way of showing a value '{definition.Id}' is declared twice.", nameof(definitions));
            catalog._definitions.Add(definition);
        }
        return catalog;
    }

    public IReadOnlyList<ShowAsDefinition> Definitions => _definitions;

    public ShowAsDefinition? Find(string id) => _definitions.Find(d => d.Id == id);

    /// <summary>The entry of an id, or EasyBI's own when the catalog does not offer it any more.</summary>
    public ShowAsDefinition? Describe(string id) => Find(id) ?? BuiltIn.Find(id);

    /// <summary>Its name in the EasyBI language ("% of grand total"...), or its id when nothing describes it.</summary>
    public string Caption(string id) => Describe(id)?.Caption.ToString() ?? id;

    /// <summary>Adds an entry of the application.</summary>
    /// <exception cref="ArgumentException">Its id has no prefix, or it has no code.</exception>
    /// <exception cref="InvalidOperationException">Its id is already declared: use <see cref="Replace"/>.</exception>
    public ShowAsCatalog Add(ShowAsDefinition definition)
    {
        var id = definition.Id;
        if (definition.Compute is null)
            throw new ArgumentException($"The way of showing a value '{id}' has no code to compute it: give it to its constructor.", nameof(definition));
        if (id.IndexOf('.') <= 0 || id.EndsWith(".", StringComparison.Ordinal))
            throw new ArgumentException($"The id of an entry declared by an application has a prefix, such as 'company.{id}': '{id}' has none.", nameof(definition));
        if (Find(id) is not null)
            throw new InvalidOperationException($"The way of showing a value '{id}' is already declared: replace it instead.");
        _definitions.Add(definition);
        return this;
    }

    /// <summary>Changes an entry, such as EasyBI's with another caption (<c>catalog.Find(ShowAsIds.PercentOfGrandTotal)! with { ... }</c>), in its place.</summary>
    /// <exception cref="InvalidOperationException">No entry has its id.</exception>
    public ShowAsCatalog Replace(ShowAsDefinition definition)
    {
        var index = _definitions.FindIndex(d => d.Id == definition.Id);
        if (index < 0) throw new InvalidOperationException($"The way of showing a value '{definition.Id}' is not declared: add it instead.");
        _definitions[index] = definition;
        return this;
    }

    /// <summary>Stops offering an entry. A visual that uses one of EasyBI's still shows it.</summary>
    /// <returns>False when the catalog does not have it.</returns>
    public bool Remove(string id) => _definitions.RemoveAll(d => d.Id == id) > 0;
}
