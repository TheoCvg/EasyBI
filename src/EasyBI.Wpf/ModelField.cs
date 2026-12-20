using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf;

/// <summary>
/// A field of a semantic model: what a <see cref="FieldList"/> drags (to a designer shelf, to a dashboard...).
/// <paramref name="Measure"/> is the report's definition of a measure: one of its calculated measures, or its
/// redefinition of a measure of the model.
/// </summary>
public sealed record ModelField(ISemanticModel Model, FieldDescriptor Field, CalculatedMeasure? Measure = null)
{
    public string Caption => Field.Caption;

    /// <summary>The caption of its model, when it is listed with the fields of another one (<see cref="FieldList.ShowRelated"/>).</summary>
    public string? Origin { get; init; }

    /// <summary>The definition of a column that the end user made in the report (groups, bins, a formula, a value of a related model); null for a column of the model.</summary>
    public ReportColumn? Column { get; init; }

    /// <summary>Made in the report: the user can change and delete it.</summary>
    public bool IsReportColumn => Column is not null;

    /// <summary>A column of the report computed by a formula on each row.</summary>
    public bool IsCalculatedColumn => Column?.Formula is not null;

    /// <summary>A column of the report taken from a related model.</summary>
    public bool IsRelatedColumn => Column?.From is not null;

    /// <summary>A column of the report that its model cannot compute (it was made from a column that left it): the user can change or delete it.</summary>
    public bool IsBroken { get; init; }

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Hint => IsBroken ? Problem ?? Strings.Format(Strings.ColumnBroken, Caption) : null;

    /// <summary>Why it cannot be computed, when it is known.</summary>
    internal string? Problem { get; init; }

    /// <summary>Whether the user can make another column from it: groups of its values, or bins.</summary>
    public bool CanGroup => Field is { Kind: FieldKind.Column, DataType: not DataType.Date } && !IsBroken;

    public bool IsMeasure => Field.Kind == FieldKind.Measure;

    /// <summary>Whether the field is a value unless a visual groups by it (Σ): a measure, or a column with an aggregation.</summary>
    public bool IsAggregated => Field.IsAggregated;

    /// <summary>Whether the user can edit what it computes: any value, the model's ones being redefined in the report. A column of the report has its own editor.</summary>
    public bool IsEditable => IsAggregated && !IsReportColumn;

    /// <summary>A calculated measure created in the report (ƒx), which the user can delete.</summary>
    public bool IsReportMeasure => Measure is not null && !IsDeclared;

    /// <summary>A value of the model that the report redefines, which the user can restore.</summary>
    public bool IsRedefined => Measure is not null && IsDeclared;

    /// <summary>What the editor starts from: the report's definition, or the model's field as declared.</summary>
    public CalculatedMeasure? Definition =>
        Measure ?? (IsEditable ? MeasureContext.Definition(Model.Metadata.GetField(Field.Name), Model.Metadata.Name) : null);

    private bool IsDeclared => Model.Metadata.Fields.Any(f => f.Name == Field.Name);
}

/// <summary>
/// A hierarchy of a semantic model in a <see cref="FieldList"/>: dropped on the axis of a visual, it opens on its first level
/// and the user goes down from there (see <see cref="Drilling"/>). <paramref name="Definition"/> is the one of the report, when
/// the end user built it.
/// </summary>
public sealed record ModelHierarchy(ISemanticModel Model, HierarchyDescriptor Hierarchy, ReportHierarchy? Definition = null)
{
    /// <summary>Built in the report: the user can change and delete it.</summary>
    public bool IsReportHierarchy => Definition is not null;

    /// <summary>The caption of its model, when it is listed with the fields of another one (<see cref="FieldList.ShowRelated"/>).</summary>
    public string? Origin { get; init; }

    public string Caption => Hierarchy.Caption;

    /// <summary>It does not fit its model (a column that left it): no visual can explore it, but the user can change or delete it.</summary>
    public bool IsBroken { get; init; }

    /// <summary>Its model with the columns of the report, which may be levels.</summary>
    internal ModelMetadata? Metadata { get; init; }

    /// <summary>Its levels, from the widest: "Region › City".</summary>
    public string Summary => string.Join(" › ", Hierarchy.Levels.Select(l => DateGrains.Caption((Metadata ?? Model.Metadata).Fields.FirstOrDefault(f => f.Name == l.Field)?.Caption ?? l.Field, l.Grain)));

    /// <summary>Its <see cref="Summary"/>, and what is wrong with it.</summary>
    public string Hint => IsBroken ? Strings.Format(Strings.HierarchyBroken, Summary) : Summary;
}

/// <summary>
/// A variable of the report in a <see cref="FieldList"/>, with a <paramref name="Summary"/> of what it holds: what a
/// field list drags for a set of values, which the designer takes like a column to group by.
/// </summary>
public sealed record VariableItem(ReportVariable Variable, string Summary)
{
    public string Caption => Variable.Name;

    public VariableKind Kind => VariableFormula.Definition(Variable).Kind;

    public bool IsSet => Kind == VariableKind.Set;

    /// <summary>@ for a parameter, ƒ for a computed value, { } for a set.</summary>
    public string Glyph => Kind switch { VariableKind.Set => "{ }", VariableKind.Computed => "ƒ", _ => "@" };
}

/// <summary>
/// Visuals made from fields dropped by the user: a first visual for a field, and the visual a field added to an
/// existing one gives. Pure functions, so that an application can reuse or replace them.
/// </summary>
public static class FieldVisuals
{
    /// <summary>
    /// A visual showing a field: a KPI for a measure or an aggregated column; for another column, the model's first value by
    /// that column (a line for a date, opening on its years, bars otherwise), or a table of its values when the model has none.
    /// </summary>
    public static VisualDefinition Create(ISemanticModel model, FieldDescriptor field)
    {
        var visual = new VisualDefinition { Model = model.Metadata.Name };
        if (field.IsAggregated)
            return visual with { Title = field.Caption, Type = VisualType.Kpi, Values = [new MeasureRef(field.Name)] };

        var axis = LevelsOf(model, field);
        if (model.Metadata.Fields.FirstOrDefault(f => f.IsAggregated) is not { } measure)
            return visual with { Title = field.Caption, Type = VisualType.Table, Axis = [axis] };
        return visual with
        {
            Title = Strings.Format(Strings.VisualTitleBy, measure.Caption, field.Caption),
            Type = field.DataType == DataType.Date ? VisualType.Line : VisualType.Bar,
            Axis = [axis],
            Values = [new MeasureRef(measure.Name)],
        };
    }

    /// <summary>The model's first value by a hierarchy, opening on its first level, or a table of it when the model has none.</summary>
    public static VisualDefinition Create(ISemanticModel model, HierarchyDescriptor hierarchy)
    {
        var column = model.Metadata.GetField(hierarchy.Levels[0].Field);
        return Create(model, column with { Caption = hierarchy.Caption, DefaultAggregation = null }) with { Axis = [Drilling.Reference(hierarchy)] };
    }

    /// <summary>
    /// The visual with a hierarchy added to its axis, or null when it does not take it: another model, no room, or an axis
    /// that has one already (only one is explored). Dropped on a KPI, it breaks it down. <paramref name="metadata"/> is the one of
    /// the model with the hierarchies of the report (<see cref="EasyBIContext.MetadataOf"/>): given, a hierarchy that is not there
    /// does not count.
    /// </summary>
    public static VisualDefinition? AddHierarchy(VisualDefinition visual, ISemanticModel model, HierarchyDescriptor hierarchy, VisualTypeCatalog? types = null, ModelMetadata? metadata = null)
    {
        if (visual.Type.IsContent() || visual.Model != model.Metadata.Name || IsExplored(visual, metadata)) return null;
        var definition = (types ?? VisualTypeCatalog.Default).Get(visual.Type);
        var reference = Drilling.Reference(hierarchy);
        if (visual.Axis.Any(a => a.Field == reference.Field)) return null;
        return WithAxis(visual, definition with { Legend = VisualWell.Unused }, reference) is { } grouped ? TellApart(grouped, model) : null;
    }

    /// <summary>
    /// The visual with a field added, or null when it does not take it (a text or an image, another model, a field it
    /// already shows, no room left in the wells of its type in <paramref name="types"/>, EasyBI's types when null). A
    /// measure or an aggregated column joins the values; another column goes on the axis, then in the legend, then on the axis
    /// again. One dropped on a KPI breaks it down: it becomes bars. <paramref name="metadata"/>: see <see cref="AddHierarchy"/>.
    /// </summary>
    public static VisualDefinition? AddField(VisualDefinition visual, ISemanticModel model, FieldDescriptor field, VisualTypeCatalog? types = null, ModelMetadata? metadata = null)
    {
        if (visual.Type.IsContent() || visual.Model != model.Metadata.Name) return null;
        var definition = (types ?? VisualTypeCatalog.Default).Get(visual.Type);
        if (field.IsAggregated)
        {
            if (!HasRoom(definition.Values, visual.Values.Count) || visual.Values.Any(v => v.Measure == field.Name)) return null;
            // A sort under this name meant the column it groups by: the value was not there
            return TellApart(visual with { Values = [.. visual.Values, new MeasureRef(field.Name)] }, model) with { Sort = visual.Sort };
        }

        if (visual.Axis.Any(a => a.Field == field.Name) || visual.Legend?.Field == field.Name) return null;
        // A date on the axis is explored from its years, unless another hierarchy already is; by month elsewhere
        var axis = IsExplored(visual, metadata) ? AxisOf(field) : LevelsOf(model, field);
        return WithAxis(visual, definition, axis, AxisOf(field)) is { } grouped ? TellApart(grouped, model) : null;
    }

    private static bool IsExplored(VisualDefinition visual, ModelMetadata? metadata) =>
        visual.Axis.Any(a => metadata is null ? a.Hierarchy is not null : Drilling.HierarchyOf(metadata, a) is not null);

    /// <summary>A visual showing a variable: a parameter's control, a computed value or a set's values.</summary>
    public static VisualDefinition Create(ReportVariable variable) => new() { Type = VisualType.Variable, Variable = variable.Name };

    /// <summary>
    /// The visual with a set of values added, or null when it does not take it (not a set, another model, no room). On
    /// a visual showing the set's column, the set filters it on its values; otherwise the column joins the visual
    /// as a field does, grouped into the set's values and the others. <paramref name="metadata"/> is the one of the model of the visual
    /// (<see cref="EasyBIContext.WithRelated"/>): given, a set over a related model whose fields it has is taken too.
    /// </summary>
    public static VisualDefinition? AddVariable(VisualDefinition visual, ReportVariable variable, VisualTypeCatalog? types = null, ModelMetadata? metadata = null)
    {
        if (visual.Type.IsContent() || VariableFormula.Definition(variable) is not SetDefinition set) return null;
        if (visual.Model != variable.Model)
        {
            set = set with { Field = RelatedSemanticModel.NameOf(variable.Model, set.Field) };
            if (metadata?.Fields.Any(f => f.Name == set.Field && f.Model == variable.Model) != true) return null;
        }
        if (visual.Axis.Any(a => a.Field == set.Field) || visual.Legend?.Field == set.Field)
        {
            var values = new[] { "[@" + variable.Name + "]" };
            if (visual.Filters.Any(f => f.Field == set.Field && f.Values.SequenceEqual(values))) return null;
            return visual with { Filters = [.. visual.Filters, new FilterSpec(set.Field, FilterOperator.In, values)] };
        }
        return WithAxis(visual, (types ?? VisualTypeCatalog.Default).Get(visual.Type), new FieldRef(set.Field) { Set = variable.Name });
    }

    // A column both grouped by and aggregated: the aggregation of the value, written out, tells one from the other
    private static VisualDefinition TellApart(VisualDefinition visual, ISemanticModel model)
    {
        var groups = visual.Axis.Append(visual.Legend).Select(g => g?.Key).ToArray();
        var sort = visual.Sort;
        MeasureRef Named(MeasureRef value)
        {
            if (value.Aggregation is not null || !groups.Contains(value.Measure)) return value;
            var named = value with { Aggregation = model.Metadata.GetField(value.Measure).DefaultAggregation ?? Aggregation.Count };
            // Sorted on the value before its column joined the groups, the visual still is
            if (visual.Sort is { } sorted && sorted.Key == value.Key) sort = sorted with { Key = named.Key };
            return named;
        }
        return visual with
        {
            Values = [.. visual.Values.Select(Named)],
            X = visual.X is { } x ? Named(x) : null,
            Size = visual.Size is { } size ? Named(size) : null,
            Tooltip = visual.Tooltip is { } tooltip ? tooltip with { Values = [.. tooltip.Values.Select(Named)] } : null,
            Sort = sort,
        };
    }

    // On the axis, or as the legend (the same field unless another is given)
    private static VisualDefinition? WithAxis(VisualDefinition visual, VisualTypeDefinition definition, FieldRef axis, FieldRef? legend = null)
    {
        if (visual.Type == VisualType.Kpi || visual.Type == VisualType.Gauge) return visual with { Type = VisualType.Bar, Axis = [axis], Gauge = null };
        if (definition.Axis.IsUsed && visual.Axis.Count == 0) return visual with { Axis = [axis] };
        if (definition.Legend.IsUsed && visual.Legend is null) return visual with { Legend = legend ?? axis };
        return HasRoom(definition.Axis, visual.Axis.Count) ? visual with { Axis = [.. visual.Axis, axis] } : null;
    }

    private static bool HasRoom(VisualWell well, int count) => well.IsUsed && count < (well.MaxFields ?? int.MaxValue);

    // A date comes with its hierarchy: years, then quarters, months and days
    private static FieldRef LevelsOf(ISemanticModel model, FieldDescriptor field) =>
        Drilling.OfDate(model.Metadata, field.Name) is { } hierarchy ? Drilling.Reference(hierarchy) : AxisOf(field);

    // Dates are read by month unless the user picks another granularity
    private static FieldRef AxisOf(FieldDescriptor field) => new(field.Name, field.DataType == DataType.Date ? DateGrain.Month : DateGrain.None);
}
