
namespace EasyBI;

/// <summary>
/// The end user's calculated measures of the open report, shared by the field lists, the designers and the visuals:
/// adding, changing or removing one raises <see cref="Changed"/>. Saved with the report
/// (<see cref="ReportDefinition.Measures"/>). A measure named like a measure of its model redefines it (see
/// <see cref="CalculatedMeasure"/>); removing it restores the model's.
/// </summary>
public sealed class MeasureContext
{
    // Replaced rather than changed: the columns computed from a related model read it from the threads of their queries
    private IReadOnlyList<CalculatedMeasure> _measures = [];

    public event EventHandler? Changed;

    public IReadOnlyList<CalculatedMeasure> Measures => _measures;

    /// <summary>A new name, unique and distinct from any field name of a model.</summary>
    public static string NewName() => "calc_" + Guid.NewGuid().ToString("N")[..12];

    internal static bool IsNewName(string name) => name.StartsWith("calc_");

    /// <summary>The measure as a field of its model: a calculated measure, with no aggregation to choose.</summary>
    public static FieldDescriptor ToField(CalculatedMeasure measure) =>
        new(measure.Name, measure.Caption, FieldKind.Measure, DataType.Number, Format: measure.Format, IsCalculated: true);

    /// <summary>
    /// A measure or a column of a model as a report redefines it: renamed and reformatted, and a measure calculated by the
    /// report when its formula is more than the field itself. An empty caption keeps the model's.
    /// </summary>
    public static FieldDescriptor ToField(CalculatedMeasure measure, FieldDescriptor declared)
    {
        var caption = measure.Caption.Length > 0 ? measure.Caption : declared.Caption;
        // The formula has the names of its own model
        var name = declared.Model is { } model ? declared.Name.Substring(model.Length + 1) : declared.Name;
        return MeasureFormula.IsOnly(measure.Formula, name)
            ? declared with { Caption = caption, Format = measure.Format }
            : ToField(measure with { Caption = caption }) with { Model = declared.Model };
    }

    /// <summary>
    /// A measure of a model as an editable definition, named like it: its formula, or the measure itself
    /// (<c>[Amount]</c>), which keeps the model's computation.
    /// </summary>
    public static CalculatedMeasure Definition(FieldDescriptor declared, string model) => new()
    {
        Name = declared.Name,
        Caption = declared.Caption,
        Model = model,
        Formula = declared.Formula ?? "[" + declared.Name.Replace("]", "]]") + "]",
        Format = declared.Format,
    };

    public IEnumerable<CalculatedMeasure> For(string model) => _measures.Where(m => m.Model == model);

    /// <summary>The measures of a model, then those of the related ones whose fields it has, named as they are (<see cref="RelatedSemanticModel.NameOf"/>).</summary>
    public IEnumerable<CalculatedMeasure> For(ModelMetadata metadata) => For(metadata.Name)
        .Concat(RelatedSemanticModel.OthersIn(metadata).SelectMany(For, (model, m) => m with { Name = RelatedSemanticModel.NameOf(model, m.Name) }));

    /// <summary>
    /// The fields a user can pick in a model: the model's own, as the report redefines them, then the report's calculated
    /// measures.
    /// </summary>
    public IEnumerable<FieldDescriptor> FieldsOf(ModelMetadata metadata) =>
        metadata.Fields.Select(f => GetField(metadata, f.Name))
            .Concat(For(metadata).Where(m => !metadata.Fields.Any(f => f.Name == m.Name)).Select(m => GetField(metadata, m.Name)));

    /// <summary>A field of a model, as the report redefines it, or one of the report's calculated measures.</summary>
    public FieldDescriptor GetField(ModelMetadata metadata, string name) => FieldOf(metadata, For(metadata), name) ?? metadata.GetField(name);

    /// <summary>A field of a model as the report's <paramref name="measures"/> for it redefine it, or one of them; null when there is none.</summary>
    internal static FieldDescriptor? FieldOf(ModelMetadata metadata, IEnumerable<CalculatedMeasure>? measures, string name)
    {
        var declared = metadata.Fields.FirstOrDefault(f => f.Name == name);
        return (measures?.FirstOrDefault(m => m.Name == name), declared) switch
        {
            // Only what is a value can be redefined: a column users group by has no formula
            ({ } measure, { IsAggregated: true }) => ToField(measure, declared),
            ({ } measure, null) => ToField(measure) with { Model = measure.Model == metadata.Name ? null : measure.Model },
            _ => declared,
        };
    }

    public CalculatedMeasure? Find(string model, string name) => _measures.FirstOrDefault(m => m.Model == model && m.Name == name);

    /// <summary>
    /// The definitions a visual needs: the calculated measures among its values, those of its tooltips and those its filters
    /// compare, and those they use. With the model's <paramref name="metadata"/>, those its formula measures use too.
    /// </summary>
    public IReadOnlyList<CalculatedMeasure> UsedBy(VisualDefinition visual, ModelMetadata? metadata = null)
    {
        var seen = metadata is null ? For(visual.Model) : For(metadata);
        var names = visual.Measures.Concat(visual.Tooltip?.Values ?? []).Select(v => v.Measure)
            .Concat(visual.Filters.Where(f => NumericFilters.IsOnGroups(f, metadata ?? new(visual.Model, "", []), seen)).Select(f => f.Field))
            .Concat(visual.Filters.Select(f => f.By?.Measure).OfType<string>());
        return [.. Needed(visual.Model, names, _measures, metadata)];
    }

    /// <summary>
    /// The calculated measures that a visual of <paramref name="model"/> needs for <paramref name="names"/>, which may be those of
    /// related models (<see cref="RelatedSemanticModel.NameOf"/>). Each has the name of its own model.
    /// </summary>
    internal static IEnumerable<CalculatedMeasure> Needed(string model, IEnumerable<string> names, IEnumerable<CalculatedMeasure> measures, ModelMetadata? metadata)
    {
        var all = measures.ToArray();
        string[] models = [.. all.Select(m => m.Model).Concat(RelatedSemanticModel.OthersIn(metadata)).Append(model).Distinct()];
        var fields = metadata is null ? [] : models.ToDictionary(m => m, m => RelatedSemanticModel.PartOf(metadata, m).Fields);
        CalculatedMeasure? Find((string Model, string Name) measure) => all.FirstOrDefault(m => (m.Model, m.Name) == measure);
        FieldDescriptor? Declared((string Model, string Name) measure) => fields.TryGetValue(measure.Model, out var known) ? known.FirstOrDefault(f => f.Name == measure.Name) : null;
        (string Model, string Name) Locate(string from, string name) =>
            RelatedSemanticModel.Locate(from, name, models, n => Find((from, n)) is not null || Declared((from, n)) is not null);

        var needed = new HashSet<CalculatedMeasure>();
        var visited = new HashSet<((string, string), bool)>();
        // isDeclared: the model's measure is meant (a redefinition reads it under its own name)
        void Visit((string Model, string Name) name, bool isDeclared)
        {
            if (!visited.Add((name, isDeclared))) return;
            if (!isDeclared && Find(name) is { } measure)
            {
                needed.Add(measure);
                foreach (var used in MeasureFormula.MeasuresOf(measure.Formula).Select(u => Locate(name.Model, u))) Visit(used, isDeclared: used == name);
            }
            else if (Declared(name)?.Formula is { } formula)
            {
                foreach (var used in MeasureFormula.MeasuresOf(formula)) Visit((name.Model, used), isDeclared: false);
            }
        }
        foreach (var name in names.ToArray()) Visit(Locate(model, name), isDeclared: false);
        return all.Where(needed.Contains);
    }

    /// <summary>The report's measures whose formula uses the measure <paramref name="name"/> of a model, those of the related models too.</summary>
    public IReadOnlyList<CalculatedMeasure> Using(string model, string name) =>
        _measures.Where(m => (m.Model, m.Name) != (model, name) && MeasureFormula.References(m.Formula).Contains(RelatedSemanticModel.NameIn(m.Model, model, name))).ToArray();

    /// <summary>
    /// The calculated measures among <paramref name="measures"/> (those of one model) that the measures named
    /// <paramref name="names"/> need: their own, and those their formulas use, through the formulas of the model
    /// (<paramref name="metadata"/>) too. A name read row by row (<c>MAX([Amount])</c>) is a column's, not a measure's. In the order of <paramref name="measures"/>.
    /// </summary>
    public static IReadOnlyList<CalculatedMeasure> Needed(IEnumerable<string> names, IEnumerable<CalculatedMeasure> measures, ModelMetadata? metadata = null)
    {
        var all = measures.ToArray();
        var needed = new HashSet<CalculatedMeasure>();
        var visited = new HashSet<(string, bool)>();
        // model: the model's measure is meant (a redefinition reads it under its own name)
        void Visit(string name, bool model)
        {
            if (!visited.Add((name, model))) return;
            if (!model && all.FirstOrDefault(m => m.Name == name) is { } measure)
            {
                needed.Add(measure);
                foreach (var used in MeasureFormula.MeasuresOf(measure.Formula)) Visit(used, model: used == name);
            }
            else if (metadata?.Fields.FirstOrDefault(f => f.Name == name)?.Formula is { } formula)
            {
                foreach (var used in MeasureFormula.MeasuresOf(formula)) Visit(used, model: false);
            }
        }
        foreach (var name in names) Visit(name, model: false);
        return all.Where(needed.Contains).ToArray();
    }

    /// <summary>Adds a measure, or replaces the one with the same name in the same model.</summary>
    public void Set(CalculatedMeasure measure)
    {
        _measures = Find(measure.Model, measure.Name) is { } known ? [.. _measures.Select(m => ReferenceEquals(m, known) ? measure : m)] : [.. _measures, measure];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes the measures with this name, in any model.</summary>
    public void Remove(string name) => RemoveAll(m => m.Name == name);

    /// <summary>Removes a measure of a model; for a redefinition, the model's measure is restored.</summary>
    public void Remove(string model, string name) => RemoveAll(m => m.Model == model && m.Name == name);

    private void RemoveAll(Func<CalculatedMeasure, bool> isRemoved)
    {
        if (!_measures.Any(isRemoved)) return;
        _measures = [.. _measures.Where(m => !isRemoved(m))];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces every measure (opening a report).</summary>
    public void Load(IEnumerable<CalculatedMeasure> measures)
    {
        _measures = [.. measures];
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
