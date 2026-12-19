namespace EasyBI;

/// <summary>
/// The hierarchies the end user built in the open report, shared by the field lists, the designers and the visuals: adding,
/// changing or removing one raises <see cref="Changed"/>. Saved with the report (<see cref="ReportDefinition.Hierarchies"/>).
/// </summary>
public sealed class HierarchyContext
{
    private readonly List<ReportHierarchy> _hierarchies = [];
    // Deleted since the report was opened: the visuals may still name them
    private readonly HashSet<(string Model, string Name)> _removed = [];

    public event EventHandler? Changed;

    public IReadOnlyList<ReportHierarchy> Hierarchies => _hierarchies;

    /// <summary>A new name for a hierarchy of the report, which no model uses.</summary>
    public static string NewName() => "hierarchy_" + Guid.NewGuid().ToString("N").Substring(0, 12);

    /// <summary>The metadata of a model with the hierarchies of the report after its own (see <see cref="Apply(ModelMetadata, IEnumerable{ReportHierarchy})"/>).</summary>
    public ModelMetadata Apply(ModelMetadata metadata) => Apply(metadata, _hierarchies);

    /// <summary>
    /// The metadata of a model with those of <paramref name="hierarchies"/> over it, after its own: what <see cref="Drilling"/>
    /// reads. Those that cannot be explored are left out (see <see cref="IsUsable"/>).
    /// </summary>
    public static ModelMetadata Apply(ModelMetadata metadata, IEnumerable<ReportHierarchy> hierarchies)
    {
        var added = hierarchies.Where(h => IsUsable(h, metadata)).DistinctBy(h => (h.Model, h.Name)).Select(h => Seen(h, metadata.Name)).ToArray();
        return added.Length == 0 ? metadata : metadata with { Hierarchies = [.. metadata.Hierarchies, .. added.Select(h => new HierarchyDescriptor(h.Name, h.Caption, h.Levels))] };
    }

    /// <summary>
    /// Whether a hierarchy can be explored in its model: it has at least two different levels, columns that the model has, and a
    /// name that the model does not use. Another one stays in the report, for the user to repair or delete it.
    /// </summary>
    public static bool IsUsable(ReportHierarchy hierarchy, ModelMetadata metadata)
    {
        // One of a related model, whose fields this one has
        if (hierarchy.Model != metadata.Name) metadata = RelatedSemanticModel.PartOf(metadata, hierarchy.Model);
        return hierarchy.Levels.Count > 1 && hierarchy.Levels.Select(l => l.Key).Distinct().Count() == hierarchy.Levels.Count
            && hierarchy.Levels.All(l => metadata.Fields.Any(f => f.Name == l.Field && f.Kind == FieldKind.Column && (l.Grain == DateGrain.None || f.DataType == DataType.Date)))
            && Drilling.Find(metadata, hierarchy.Name) is null;
    }

    // With the names that the visuals of a model give to it and to its levels
    private static ReportHierarchy Seen(ReportHierarchy hierarchy, string model) => hierarchy.Model == model ? hierarchy : hierarchy with
    {
        Name = RelatedSemanticModel.NameOf(hierarchy.Model, hierarchy.Name),
        Levels = [.. hierarchy.Levels.Select(l => l with { Field = RelatedSemanticModel.NameOf(hierarchy.Model, l.Field) })],
    };

    /// <summary>
    /// The visual without the references to the hierarchies that the user deleted, or whose level it opens on they took off: it
    /// shows that level alone, as it does already. Those of its model (<paramref name="metadata"/>, null when it is not known) stay,
    /// whatever the report names its own. A dashboard saves its visuals so.
    /// </summary>
    public VisualDefinition Clean(VisualDefinition visual, ModelMetadata? metadata)
    {
        return visual.Axis.Any(IsLeft) ? visual with { Axis = [.. visual.Axis.Select(a => IsLeft(a) ? a with { Hierarchy = null } : a)] } : visual;

        bool IsLeft(FieldRef field) => IsLost(visual.Model, field) && (metadata is null || Drilling.HierarchyOf(metadata, field) is null);
    }

    /// <summary>Whether a field of a visual names a hierarchy that the user deleted or that it is no longer a level of.</summary>
    private bool IsLost(string model, FieldRef field) =>
        field.Hierarchy is { } name && (Find(model, name) is { } hierarchy
            ? Seen(hierarchy, model).Levels.All(l => l.Key != field.Key)
            : _removed.Any(r => RelatedSemanticModel.NameIn(model, r.Model, r.Name) == name));

    /// <summary>
    /// A hierarchy of the report; null when there is none of this name for the model. One of a related model has the name that the
    /// visuals of <paramref name="model"/> give to it (<see cref="RelatedSemanticModel.NameOf"/>).
    /// </summary>
    public ReportHierarchy? Find(string model, string name) =>
        _hierarchies.FirstOrDefault(h => h.Model == model && h.Name == name)
        ?? _hierarchies.FirstOrDefault(h => h.Model != model && RelatedSemanticModel.NameOf(h.Model, h.Name) == name);

    /// <summary>The hierarchies of the report that the axis of <paramref name="visual"/> uses.</summary>
    public IReadOnlyList<ReportHierarchy> UsedBy(VisualDefinition visual) =>
        [.. visual.Axis.Select(a => a.Hierarchy is { } name ? Find(visual.Model, name) : null).OfType<ReportHierarchy>().Distinct()];

    /// <summary>Adds a hierarchy, or replaces the one of its model with the same name.</summary>
    public void Set(ReportHierarchy hierarchy)
    {
        var index = _hierarchies.FindIndex(h => h.Model == hierarchy.Model && h.Name == hierarchy.Name);
        if (index >= 0) _hierarchies[index] = hierarchy;
        else _hierarchies.Add(hierarchy);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes a hierarchy: the visuals using it only show the level they open on.</summary>
    public void Remove(string model, string name)
    {
        if (_hierarchies.RemoveAll(h => h.Model == model && h.Name == name) == 0) return;
        _removed.Add((model, name));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces every hierarchy (opening a report).</summary>
    public void Load(IEnumerable<ReportHierarchy> hierarchies)
    {
        _hierarchies.Clear();
        _removed.Clear();
        _hierarchies.AddRange(hierarchies);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
