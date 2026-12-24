
namespace EasyBI;

/// <summary>A pasted visual (with its new id) and the id of the visual it was copied from.</summary>
public sealed record PastedVisual(string CopiedId, VisualDefinition Visual);

/// <summary>
/// Copies visuals from one report to another (copy and paste, possibly between dashboards). The copied content is a
/// report in the <see cref="ReportDefinition.CurrentSchema"/> format holding the visuals and the calculated measures,
/// variables, hierarchies, periods of comparison and presentations they use, so that the target gets everything the visuals need.
/// </summary>
public static class VisualTransfer
{
    /// <summary>Name of the clipboard format holding copied visuals (see <see cref="Copy"/>).</summary>
    public const string ClipboardFormat = "EasyBI.Visuals";

    /// <summary>
    /// The visuals and the calculated measures they use, with those these use (see <see cref="MeasureContext.UsedBy"/>),
    /// the <paramref name="variables"/> the visuals and these measures use, with the measures these use, and the <paramref name="comparisons"/> the
    /// visuals use, the <paramref name="hierarchies"/> of their axes and the <paramref name="columns"/> of the report that all of them read, as report JSON.
    /// </summary>
    public static string Copy(IEnumerable<VisualDefinition> visuals, MeasureContext measures, Func<string, ModelMetadata?>? metadata = null,
        VariableContext? variables = null, ComparisonContext? comparisons = null, HierarchyContext? hierarchies = null, ColumnContext? columns = null)
    {
        var copied = visuals.Select(v => hierarchies?.Clean(v, metadata?.Invoke(v.Model)) ?? v).ToArray();
        var (used, usedVariables) = Reach(copied.SelectMany(VariableReferences.UsedBy), copied.SelectMany(v => measures.UsedBy(v, metadata?.Invoke(v.Model))),
            name => variables?.Find(name), measures, metadata);
        // What the columns computed from a related model need there: its measures, with the variables they name
        ReportHierarchy[] usedHierarchies = hierarchies is null ? [] : [.. copied.SelectMany(hierarchies.UsedBy).Distinct()];
        IReadOnlyList<ReportColumn> usedColumns = columns is null ? [] : ColumnsOf(copied, used, usedVariables, usedHierarchies, columns.Columns);
        if (usedColumns.Any(c => c.From is not null))
        {
            var behind = columns!.Behind(usedColumns, measures, metadata);
            used.UnionWith(behind.Measures);
            usedColumns = [.. columns.Columns.Where(c => usedColumns.Contains(c) || behind.Columns.Contains(c))];
        }
        var times = comparisons is null ? [] : copied.Select(comparisons.UsedBy).ToArray();
        return ReportSerializer.Serialize(new ReportDefinition
        {
            Pages = [new() { Visuals = copied }],
            Measures = [.. used],
            Variables = [.. usedVariables],
            Columns = usedColumns,
            Hierarchies = usedHierarchies,
            ComparisonPeriods = times.SelectMany(t => t.Periods).Distinct().ToArray(),
            ComparisonOutputs = times.SelectMany(t => t.Outputs).Distinct().ToArray(),
        });
    }

    // The columns of the report that these read
    private static IReadOnlyList<ReportColumn> ColumnsOf(IEnumerable<VisualDefinition> visuals, IEnumerable<CalculatedMeasure> measures, IEnumerable<ReportVariable> variables,
        IEnumerable<ReportHierarchy> hierarchies, IReadOnlyList<ReportColumn> columns)
    {
        if (columns.Count == 0) return [];
        var used = visuals.SelectMany(v => ColumnContext.UsedBy(v, null, columns))
            .Concat(measures.SelectMany(m => ColumnContext.Needed(m.Model, MeasureFormula.References(m.Formula), columns)))
            .Concat(variables.SelectMany(v => ColumnContext.Needed(v.Model, MeasureFormula.References(v.Formula), columns)))
            .Concat(hierarchies.SelectMany(h => ColumnContext.Needed(h.Model, h.Levels.Select(l => l.Field), columns))).ToHashSet();
        return [.. columns.Where(used.Contains)];
    }

    // The measures and the variables needed from these ones on: a variable's formula uses measures and variables, a measure's too
    private static (HashSet<CalculatedMeasure> Measures, HashSet<ReportVariable> Variables) Reach(IEnumerable<string> names, IEnumerable<CalculatedMeasure> used,
        Func<string, ReportVariable?> find, MeasureContext measures, Func<string, ModelMetadata?>? metadata)
    {
        var (foundMeasures, foundVariables) = (new HashSet<CalculatedMeasure>(used), new HashSet<ReportVariable>());
        var pending = new Queue<string>(names.Concat(foundMeasures.SelectMany(m => MeasureFormula.Variables(m.Formula))));
        while (pending.Count > 0)
        {
            if (find(pending.Dequeue()) is not { } variable || !foundVariables.Add(variable)) continue;
            foreach (var name in VariableFormula.Variables(variable.Formula)) pending.Enqueue(name);
            var needed = MeasureContext.Needed(variable.Model, MeasureFormula.MeasuresOfVariable(variable.Formula), measures.Measures, metadata?.Invoke(variable.Model));
            foreach (var measure in needed.Where(foundMeasures.Add))
                foreach (var name in MeasureFormula.Variables(measure.Formula)) pending.Enqueue(name);
        }
        return (foundMeasures, foundVariables);
    }

    /// <summary>
    /// The visuals of copied report JSON, ready to be added to a report: they get new ids, those of a model the target
    /// does not know are left out (texts and images have none), and the calculated measures they use are added to
    /// <paramref name="measures"/>. A measure whose name the target already uses for another definition is added under
    /// a new name, which its visuals follow. A copied redefinition of a model's measure (<paramref name="metadata"/> tells
    /// which fields a model declares) is added as a calculated measure of its own unless the target redefines the measure
    /// the same way, so that pasting never changes the target's measures. The formulas of the pasted measures follow the
    /// renamed ones. A redefinition that only renames a column (<c>[Amount]</c>) is followed where the visuals leave the
    /// aggregation to the model; where they choose one, they read the target's column, as a measure has none to choose. Without
    /// <paramref name="metadata"/>, a comparison on the name of a field is taken for a filter on the rows.
    /// The copied variables the target does not have are added to <paramref name="variables"/>,
    /// their formulas following the renamed measures; where it has
    /// one of the same name, the visuals use it. The copied periods of comparison and presentations the target does not
    /// have are added to <paramref name="comparisons"/>, the hierarchies to <paramref name="hierarchies"/> and the columns to <paramref name="columns"/> (their ids are unique: one the target has is the same entry).
    /// Content that is not copied visuals gives nothing.
    /// </summary>
    public static IReadOnlyList<PastedVisual> Paste(
        string json,
        MeasureContext measures,
        Func<string, bool> hasModel,
        Func<string, ModelMetadata?>? metadata = null,
        VariableContext? variables = null,
        ComparisonContext? comparisons = null,
        HierarchyContext? hierarchies = null,
        ColumnContext? columns = null)
    {
        ReportDefinition copied;
        try
        {
            copied = ReportSerializer.Deserialize(json);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException)
        {
            return [];
        }

        var pasted = copied.Visuals.Where(v => v.Type.IsContent() || hasModel(v.Model)).ToArray();
        // A variable the target has keeps its own formula, and one it does not take has none
        var (unused, used) = Unused(copied, pasted, name => variables is null || variables.Find(name) is not null, metadata);
        // Those that only the columns of a related model come from: needed when one of these is added (see below)
        unused.Measures.UnionWith(RelatedColumns.Behind(copied.Columns, copied.Columns, copied.Measures, metadata).Measures.Except(used.Measures));
        var addedVariables = variables is null ? [] : copied.Variables.Where(v => variables.Find(v.Name) is null && !unused.Variables.Contains(v)).ToArray();
        if (comparisons is not null)
        {
            foreach (var period in copied.ComparisonPeriods.Where(p => comparisons.Periods.All(e => e.Id != p.Id)))
                comparisons.Set(period);
            foreach (var output in copied.ComparisonOutputs.Where(o => comparisons.Outputs.All(e => e.Id != o.Id)))
                comparisons.Set(output);
        }

        // Before what reads them
        var related = new List<ReportColumn>();
        if (columns is not null)
        {
            var read = ColumnsOf(pasted, copied.Measures.Where(m => !unused.Measures.Contains(m)), addedVariables, copied.Hierarchies, copied.Columns);
            var missing = copied.Columns.Where(c => hasModel(c.Model) && columns.Find(c.Model, c.Name) is null
                && (metadata?.Invoke(c.Model) is not { } own || ColumnContext.IsUsable(c, own, copied.Columns))).ToArray();
            var behind = RelatedColumns.Behind(read.Where(missing.Contains), missing, copied.Measures, metadata);
            unused.Measures.ExceptWith(behind.Measures);
            foreach (var column in missing.Where(c => read.Contains(c) || behind.Columns.Contains(c)))
            {
                columns.Set(column);
                if (column.From is not null) related.Add(column);
            }
        }

        var left = new HashSet<(string Model, string? Name)>();
        if (hierarchies is not null)
        {
            foreach (var hierarchy in copied.Hierarchies.Where(h => hasModel(h.Model) && hierarchies.Find(h.Model, h.Name) is null))
            {
                // Levels that this model does not have: the visuals show the one they open on alone. A name it has: they use its own
                if (metadata?.Invoke(hierarchy.Model) is { } target && !HierarchyContext.IsUsable(hierarchy, columns?.Apply(target) ?? target)) left.Add((hierarchy.Model, hierarchy.Name));
                else hierarchies.Set(hierarchy);
            }
        }

        // First the names, then the formulas: a pasted measure may use another one that is renamed
        var renamed = new Dictionary<(string Model, string Name), string>();
        var captions = new HashSet<(string Model, string Name)>();
        var added = new List<CalculatedMeasure>();
        foreach (var measure in copied.Measures.Where(m => hasModel(m.Model) && !unused.Measures.Contains(m)))
        {
            var existing = measures.Find(measure.Model, measure.Name) ?? measures.Measures.FirstOrDefault(m => m.Name == measure.Name);
            if (existing == measure) continue;
            var declared = metadata?.Invoke(measure.Model)?.Fields.FirstOrDefault(f => f.Name == measure.Name);
            if (existing is null && declared is null)
            {
                added.Add(measure);
                continue;
            }
            if (MeasureFormula.IsOnly(measure.Formula, measure.Name))
            {
                // Nothing to add when every visual chooses the aggregation of the column
                if (!copied.Visuals.Any(v => LeavesAggregation(v, RelatedSemanticModel.NameIn(v.Model, measure.Model, measure.Name), metadata?.Invoke(v.Model)))) continue;
                captions.Add((measure.Model, measure.Name));
            }
            var name = MeasureContext.NewName();
            renamed[(measure.Model, measure.Name)] = name;
            added.Add(measure with { Name = name, Caption = measure.Caption.Length > 0 ? measure.Caption : declared?.Caption ?? measure.Name });
        }
        foreach (var measure in added)
        {
            // Under its own name, a redefinition read the model's measure: it still does once renamed
            var own = renamed.FirstOrDefault(r => r.Key.Model == measure.Model && r.Value == measure.Name).Key.Name ?? measure.Name;
            // A new name for a column changes nothing to what the formula reads
            var formula = MeasureFormula.RenameMeasures(measure.Formula, used =>
            {
                // Maybe one of a related model
                var read = RelatedSemanticModel.Locate(measure.Model, used, copied.Measures.Select(m => m.Model).Distinct(),
                    n => copied.Measures.Any(m => (m.Model, m.Name) == (measure.Model, n)) || metadata?.Invoke(measure.Model)?.Fields.Any(f => f.Name == n && f.Model is null) == true);
                return read != (measure.Model, own) && !captions.Contains(read) && renamed.TryGetValue(read, out var name) ? RelatedSemanticModel.NameIn(measure.Model, read.Model, name) : used;
            });
            measures.Set(measure with { Formula = formula });
        }
        // The measure they come from
        foreach (var column in related)
            if (!captions.Contains((column.From!.Model, column.From.Field)) && renamed.TryGetValue((column.From.Model, column.From.Field), out var name))
                columns!.Set(column with { From = column.From with { Field = name } });
        foreach (var variable in addedVariables)
        {
            variables!.Set(variable with
            {
                Formula = MeasureFormula.RenameVariableMeasures(variable.Formula,
                    used => !captions.Contains((variable.Model, used)) && renamed.TryGetValue((variable.Model, used), out var name) ? name : used),
            });
        }

        return pasted
            .Select(v => left.Count == 0 ? v : v with { Axis = [.. v.Axis.Select(a => left.Any(l => l.Name is not null && RelatedSemanticModel.NameIn(v.Model, l.Model, l.Name) == a.Hierarchy) && Drilling.HierarchyOf(metadata!(v.Model)!, a) is null ? a with { Hierarchy = null } : a)] })
            .Select(v => new PastedVisual(v.Id, Rename(v, renamed, captions, metadata?.Invoke(v.Model)) with { Id = Guid.NewGuid().ToString("N"), IsLocked = false }))
            .ToArray();
    }

    // What was copied only for the visuals left out, or for variables that are not pasted
    private static ((HashSet<CalculatedMeasure> Measures, HashSet<ReportVariable> Variables) Unused, (HashSet<CalculatedMeasure> Measures, HashSet<ReportVariable> Variables) Used) Unused(
        ReportDefinition copied, IReadOnlyList<VisualDefinition> pasted, Func<string, bool> isOwned, Func<string, ModelMetadata?>? metadata)
    {
        var measures = new MeasureContext();
        measures.Load(copied.Measures);
        ReportVariable? Find(string name) => copied.Variables.FirstOrDefault(v => v.Name == name);
        (HashSet<CalculatedMeasure> Measures, HashSet<ReportVariable> Variables) Of(IEnumerable<VisualDefinition> visuals, IEnumerable<string> names, Func<string, ReportVariable?> find) =>
            Reach(visuals.SelectMany(VariableReferences.UsedBy).Concat(names), visuals.SelectMany(v => measures.UsedBy(v, metadata?.Invoke(v.Model))), find, measures, metadata);
        var unused = Of(copied.Visuals.Except(pasted), copied.Variables.Select(v => v.Name).Where(isOwned), Find);
        var used = Of(pasted, [], name => isOwned(name) ? null : Find(name));
        unused.Measures.ExceptWith(used.Measures);
        unused.Variables.ExceptWith(used.Variables);
        return (unused, used);
    }

    private static bool LeavesAggregation(VisualDefinition visual, string column, ModelMetadata? metadata) =>
        visual.Measures.Concat(visual.Tooltip?.Values ?? []).Concat(visual.Filters.Select(f => f.By).OfType<MeasureRef>()).Any(v => v.Measure == column && v.Aggregation is null)
        || metadata is not null && visual.Filters.Any(f => f.Field == column && f.Aggregation is null && NumericFilters.IsOnGroups(f, metadata));

    // captions: the measures that only rename a column, which a value with its own aggregation does not follow
    private static VisualDefinition Rename(VisualDefinition visual, IReadOnlyDictionary<(string Model, string Name), string> renamed,
        IReadOnlyCollection<(string Model, string Name)> captions, ModelMetadata? metadata)
    {
        if (renamed.Count == 0) return visual;
        // The names that the visual gives to the measures, those of the related models too
        string Seen((string Model, string Name) measure) => RelatedSemanticModel.NameIn(visual.Model, measure.Model, measure.Name);
        var names = renamed.ToDictionary(r => Seen(r.Key), r => Seen((r.Key.Model, r.Value)));
        var columns = captions.Select(Seen).ToArray();
        // Without metadata, only a generated name is surely not a field's
        var calculations = renamed.Keys.Where(k => metadata is not null || MeasureContext.IsNewName(k.Name)).Select(k => new CalculatedMeasure { Name = Seen(k), Model = k.Model }).ToArray();
        string NameOf(string measure, Aggregation? aggregation) =>
            aggregation is not null && columns.Contains(measure) ? measure : names.GetValueOrDefault(measure, measure);
        var sort = visual.Sort;
        // A sort key starts with the measure's name ("calc_x", "calc_x.Sum", "calc_x%PercentOfGrandTotal"...), unless the visual is sorted on a
        // column it groups by
        if (sort is not null && visual.Axis.Append(visual.Legend).All(g => g?.Key != sort.Key) && names.FirstOrDefault(r => (sort.Key == r.Key || sort.Key.StartsWith(r.Key + ".") || sort.Key.StartsWith(r.Key + "%"))
                && !visual.Measures.Concat(visual.Tooltip?.Values ?? []).Any(m => m.Key == sort.Key && NameOf(m.Measure, m.Aggregation) == r.Key)) is { Value: { } name } match)
            sort = sort with { Key = name + sort.Key[match.Key.Length..] };
        MeasureRef Renamed(MeasureRef measure) => measure with { Measure = NameOf(measure.Measure, measure.Aggregation) };
        // The colors name the measures by their keys
        var keys = new Dictionary<string, string>();
        foreach (var value in visual.Values) keys[value.Key] = Renamed(value).Key;
        string KeyOf(string key) => keys.GetValueOrDefault(key, key);
        return visual with
        {
            Format = visual.Format is { Colors: { } colors } format
                ? format with { Colors = colors.Select(c => c with { Field = c.Value is null ? KeyOf(c.Field) : c.Field, Measure = c.Measure is { } measure ? KeyOf(measure) : null }).ToArray() }
                : visual.Format,
            Values = visual.Values.Select(Renamed).ToArray(),
            X = visual.X is { } x ? Renamed(x) : null,
            Size = visual.Size is { } size ? Renamed(size) : null,
            Tooltip = visual.Tooltip is { } tooltip ? tooltip with { Values = tooltip.Values.Select(Renamed).ToArray() } : null,
            // A filter on the rows reads the column, not the measure of the same name
            Filters = visual.Filters.Select(f => NumericFilters.IsOnGroups(f, metadata ?? new(visual.Model, "", []), calculations)
                ? f with { Field = NameOf(f.Field, f.Aggregation) }
                : f.By is { } by ? f with { By = Renamed(by) } : f).ToArray(),
            Sort = sort,
        };
    }
}
