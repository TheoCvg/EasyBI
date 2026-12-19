namespace EasyBI;

/// <summary>
/// The hierarchies the end user built in the open report, shared by the field lists, the designers and the visuals: adding,
/// changing or removing one raises <see cref="Changed"/>. Saved with the report (<see cref="ReportDefinition.Hierarchies"/>).
/// </summary>
public sealed class HierarchyContext
{
    private readonly List<ReportHierarchy> _hierarchies = [];

    public event EventHandler? Changed;

    public IReadOnlyList<ReportHierarchy> Hierarchies => _hierarchies;

    /// <summary>A new name for a hierarchy of the report, which no model uses.</summary>
    public static string NewName() => "hierarchy_" + Guid.NewGuid().ToString("N").Substring(0, 12);

    /// <summary>The metadata of a model with the hierarchies of the report after its own (see <see cref="Apply(ModelMetadata, IEnumerable{ReportHierarchy})"/>).</summary>
    public ModelMetadata Apply(ModelMetadata metadata) => Apply(metadata, _hierarchies);

    /// <summary>
    /// The metadata of a model with those of <paramref name="hierarchies"/> over it, after its own: what <see cref="Drilling"/>
    /// reads. One with a level the model does not have, or with less than two levels, is left out, and the model keeps its names.
    /// </summary>
    public static ModelMetadata Apply(ModelMetadata metadata, IEnumerable<ReportHierarchy> hierarchies)
    {
        var added = hierarchies.Where(h => h.Model == metadata.Name && h.Levels.Count > 1
            && h.Levels.All(l => metadata.Fields.Any(f => f.Name == l.Field && f.Kind == FieldKind.Column))
            && Drilling.Find(metadata, h.Name) is null).ToArray();
        return added.Length == 0 ? metadata : metadata with { Hierarchies = [.. metadata.Hierarchies, .. added.Select(h => new HierarchyDescriptor(h.Name, h.Caption, h.Levels))] };
    }

    /// <summary>The hierarchies of the report that the axis of <paramref name="visual"/> uses.</summary>
    public IReadOnlyList<ReportHierarchy> UsedBy(VisualDefinition visual) =>
        [.. _hierarchies.Where(h => h.Model == visual.Model && visual.Axis.Any(a => a.Hierarchy == h.Name))];

    /// <summary>Adds a hierarchy, or replaces the one with the same name.</summary>
    public void Set(ReportHierarchy hierarchy)
    {
        var index = _hierarchies.FindIndex(h => h.Name == hierarchy.Name);
        if (index >= 0) _hierarchies[index] = hierarchy;
        else _hierarchies.Add(hierarchy);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes a hierarchy: the visuals using it only show the level they open on.</summary>
    public void Remove(string name)
    {
        if (_hierarchies.RemoveAll(h => h.Name == name) > 0) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces every hierarchy (opening a report).</summary>
    public void Load(IEnumerable<ReportHierarchy> hierarchies)
    {
        _hierarchies.Clear();
        _hierarchies.AddRange(hierarchies);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
