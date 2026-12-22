using System.Runtime.CompilerServices;

namespace EasyBI;

/// <summary>
/// The columns the end user made in the open report (<see cref="ReportColumn"/>), shared by the field lists, the designers and the
/// visuals: adding, changing or removing one raises <see cref="Changed"/>. Saved with the report
/// (<see cref="ReportDefinition.Columns"/>). <see cref="Apply(ISemanticModel)"/> gives a model that has them with its own.
/// </summary>
public sealed class ColumnContext
{
    // Replaced rather than changed: visuals read it from the threads of their queries
    private IReadOnlyList<ReportColumn> _columns = [];
    // The same model each time, for what remembers the answers of a model
    private readonly ConditionalWeakTable<ISemanticModel, ISemanticModel> _models = new();

    public event EventHandler? Changed;

    /// <summary>
    /// Where the columns computed from a related model (<see cref="ReportColumn.From"/>) find their values: the models, their relations and
    /// the calculated measures of the report. Null when there is none. An <c>EasyBIContext</c> gives its own.
    /// </summary>
    public Func<SetSource>? Source { get; set; }

    public IReadOnlyList<ReportColumn> Columns => _columns;

    /// <summary>A new name for a column of the report, which no model uses.</summary>
    public static string NewName() => "column_" + Guid.NewGuid().ToString("N").Substring(0, 12);

    /// <summary>
    /// A model with the columns of the report after its own: it follows them as they change. The query of a visual carries their
    /// definitions (<see cref="VisualDataRequest.Columns"/>), so the model may be on a server.
    /// </summary>
    public ISemanticModel Apply(ISemanticModel model)
    {
        var extended = _models.GetValue(model, m => Extend(m, () => _columns, () => Source?.Invoke()));
        // One that already has them stays as it is
        if (!ReferenceEquals(extended, model)) _models.GetValue(extended, m => m);
        return extended;
    }

    /// <summary>The metadata of a model with the columns of the report (see <see cref="Apply(ModelMetadata, IEnumerable{ReportColumn})"/>).</summary>
    public ModelMetadata Apply(ModelMetadata metadata) => Apply(metadata, _columns);

    /// <summary>
    /// The metadata of a model with those of <paramref name="columns"/> made from its columns, each after the one it is made from, those computed by
    /// a formula or from a related model after all the columns. Those that cannot be computed are left out (see <see cref="IsUsable"/>).
    /// </summary>
    public static ModelMetadata Apply(ModelMetadata metadata, IEnumerable<ReportColumn> columns)
    {
        var pending = columns.ToList();
        if (pending.Count == 0) return metadata;
        var fields = metadata.Fields.ToList();
        // One may be made from another, in any order; those made from each other never find theirs
        for (var found = true; found;)
        {
            found = false;
            foreach (var column in pending.ToArray())
            {
                var name = NameIn(metadata.Name, column, column.Name);
                if (fields.Any(f => f.Name == name) || TypeOf(column, RelatedSemanticModel.PartOf(metadata with { Fields = fields }, column.Model)) is not { } type) continue;
                var source = NameIn(metadata.Name, column, column.Field);
                var index = column.Formula is null && column.From is null
                    ? fields.FindIndex(f => f.Name == source)
                    : fields.FindLastIndex(f => f.Kind == FieldKind.Column && (f.Model ?? metadata.Name) == column.Model);
                // Numbers computed are added up, like those of the model; the bound of a bin is a name
                var made = new FieldDescriptor(name, column.Caption.Length > 0 ? column.Caption : column.Name, FieldKind.Column, type,
                    (column.Formula ?? column.From?.Field) is not null && type == DataType.Number ? Aggregation.Sum : null, column.Format)
                {
                    Model = fields[index].Model,
                };
                fields.Insert(index + 1, made);
                pending.Remove(column);
                found = true;
            }
        }
        return fields.Count == metadata.Fields.Count ? metadata : metadata with { Fields = fields };
    }

    /// <summary>
    /// Whether a column can be computed in its model: it is made from a column that the model has, of texts, numbers or booleans for
    /// groups and of numbers for bins, or by a valid formula, and the model does not use its name. Another one stays in the report, for
    /// the user to repair or delete it.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="metadata">Its model, without the columns of the report.</param>
    /// <param name="others">The columns of the report, which it may be made from.</param>
    public static bool IsUsable(ReportColumn column, ModelMetadata metadata, IEnumerable<ReportColumn>? others = null) =>
        metadata.Fields.All(f => f.Name != column.Name)
        && Apply(metadata, [.. (others ?? []).Where(c => (c.Model, c.Name) != (column.Model, column.Name)), column]).Fields.Any(f => f.Name == column.Name);

    /// <summary>What a column holds, made from those of its model; null when they cannot make it.</summary>
    internal static DataType? TypeOf(ReportColumn column, ModelMetadata model)
    {
        // Whether the related model still has it is known where the models are (see ProblemOf)
        if (column.From is { } from)
            return column is { Field: "", Groups: null, Bins: null, Formula: null } && from.Model != model.Name && model.Fields.Any(f => f.Kind == FieldKind.Column)
                && (column.Values is null || model.Fields.Any(f => f.Name == column.Values.Key)) ? from.Type : null;
        if (column.Formula is { } formula)
            return column is { Field: "", Groups: null, Bins: null } ? ColumnFormula.TypeOf(formula, model) : null;
        if (model.Fields.FirstOrDefault(f => f.Name == column.Field) is not { Kind: FieldKind.Column } source) return null;
        return (column.Groups, column.Bins) switch
        {
            // A date has its periods
            ({ Groups.Count: > 0 }, null) when source.DataType != DataType.Date => DataType.Text,
            (null, { Width: > 0 }) when source.DataType == DataType.Number => DataType.Number,
            _ => null,
        };
    }

    /// <summary>
    /// The names of the columns of its model that a column is made from: one, or those its formula reads. One that comes from a related model has
    /// none.
    /// </summary>
    public static IReadOnlyList<string> SourcesOf(ReportColumn column) =>
        column.From is not null ? [] : column.Formula is { } formula ? MeasureFormula.References(formula) : [column.Field];

    /// <summary>
    /// Why a column cannot be computed from its related model (<see cref="ReportColumn.From"/>), worded for the end user: no relation, a field
    /// that left it, a loop. Null when it can, and for another column (see <see cref="IsUsable"/>).
    /// </summary>
    public string? ProblemOf(ReportColumn column) => Source?.Invoke() is { } source ? RelatedColumns.ProblemOf(column, source, _columns) : null;

    /// <summary>
    /// The columns and the measures of the report that <paramref name="columns"/> are computed from, in every model: when one of them changes, so
    /// do their values.
    /// </summary>
    public (IReadOnlyList<ReportColumn> Columns, IReadOnlyList<CalculatedMeasure> Measures) Behind(IEnumerable<ReportColumn> columns, MeasureContext measures,
        Func<string, ModelMetadata?>? metadata = null) => RelatedColumns.Behind(columns, _columns, measures.Measures, metadata);

    /// <summary>The columns of the report that a visual uses, with those they are made from.</summary>
    /// <param name="visual">The visual, with the filters of its page.</param>
    /// <param name="measures">The calculated measures it uses (<see cref="MeasureContext.UsedBy"/>), whose formulas may read columns.</param>
    public IReadOnlyList<ReportColumn> UsedBy(VisualDefinition visual, IEnumerable<CalculatedMeasure>? measures = null) => UsedBy(visual, measures, _columns);

    internal static IReadOnlyList<ReportColumn> UsedBy(VisualDefinition visual, IEnumerable<CalculatedMeasure>? measures, IReadOnlyList<ReportColumn> columns)
    {
        return UsedBy(visual.Model, visual.Axis.Append(visual.Legend).OfType<FieldRef>(), visual.Measures.Concat(visual.Tooltip?.Values ?? []), visual.Filters, measures, columns);
    }

    /// <summary>The columns that a query of <paramref name="model"/> uses: another one, which cannot be computed, does not make it fail.</summary>
    internal static IReadOnlyList<ReportColumn> UsedBy(string model, AnalyticQuery query, IReadOnlyList<ReportColumn> columns) =>
        UsedBy(model, query.GroupBy, query.Measures, query.Filters ?? [], query.Calculations, columns);

    private static IReadOnlyList<ReportColumn> UsedBy(string model, IEnumerable<FieldRef> groups, IEnumerable<MeasureRef> values, IEnumerable<FilterSpec> filters,
        IEnumerable<CalculatedMeasure>? measures, IReadOnlyList<ReportColumn> columns)
    {
        if (columns.Count == 0) return [];
        return Needed(model,
        [
            .. groups.Select(f => f.Field),
            .. values.Select(m => m.Measure),
            .. filters.SelectMany(FieldsOf),
            .. (measures ?? []).SelectMany(m => MeasureFormula.References(m.Formula).SelectMany(f => RelatedSemanticModel.NamesIn(model, m.Model, f, columns.Select(c => c.Model).Distinct()))),
        ], columns);
    }

    /// <summary>Those that <paramref name="names"/> are, as a visual of <paramref name="model"/> names them, with those they are made from.</summary>
    internal static IReadOnlyList<ReportColumn> Needed(string model, IEnumerable<string> names, IReadOnlyList<ReportColumn> columns)
    {
        var needed = new HashSet<ReportColumn>();
        var pending = new Queue<string>(names);
        while (pending.Count > 0)
        {
            var name = pending.Dequeue();
            // Of two with the same name, which one can be computed is the model's business
            foreach (var column in columns.Where(c => NameIn(model, c, c.Name) == name && needed.Add(c)))
                foreach (var source in SourcesOf(column)) pending.Enqueue(NameIn(model, column, source));
        }
        return [.. columns.Where(needed.Contains)];
    }

    /// <summary>The columns of the report made from a column of a model, the direct ones.</summary>
    public IReadOnlyList<ReportColumn> MadeFrom(string model, string field) => [.. _columns.Where(c => c.From is { } from ? (from.Model, from.Field) == (model, field) : c.Model == model && SourcesOf(c).Contains(field))];

    public ReportColumn? Find(string model, string name) => _columns.FirstOrDefault(c => c.Model == model && c.Name == name);

    /// <summary>Adds a column, or replaces the one of its model with the same name.</summary>
    public void Set(ReportColumn column)
    {
        _columns = Find(column.Model, column.Name) is { } known ? [.. _columns.Select(c => ReferenceEquals(c, known) ? column : c)] : [.. _columns, column];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes a column: what uses it can no longer be computed.</summary>
    public void Remove(string model, string name)
    {
        if (Find(model, name) is not { } known) return;
        _columns = [.. _columns.Where(c => !ReferenceEquals(c, known))];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces every column (opening a report).</summary>
    public void Load(IEnumerable<ReportColumn> columns)
    {
        _columns = [.. columns];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string NameIn(string visualModel, ReportColumn column, string name) => RelatedSemanticModel.NameIn(visualModel, column.Model, name);

    private static IEnumerable<string> FieldsOf(FilterSpec filter) =>
        filter.Operator == FilterOperator.AnyOf ? (filter.Alternatives ?? []).SelectMany(g => g).SelectMany(FieldsOf)
        : filter.By is { } by ? [filter.Field, by.Measure] : [filter.Field];

    /// <summary>A model with columns of a report, which may change.</summary>
    internal static ISemanticModel Extend(ISemanticModel model, Func<IReadOnlyList<ReportColumn>> columns, Func<SetSource?>? source = null) => model switch
    {
        // Each of its models has its own
        RelatedSemanticModel related => related.With(m => Extend(m, columns, source)),
        QuerySemanticModel queried => new ColumnSemanticModel(queried, columns, source),
        _ => new ColumnDataModel(model, columns, source),
    };
}
