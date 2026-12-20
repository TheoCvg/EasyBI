using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// Makes a column of the report from a related model: the revenue of each customer, the country of the customer of each sale. Nothing changes in
/// the report until <see cref="Save"/>. Shown by a <see cref="RelatedColumnWindow"/>.
/// </summary>
public sealed class RelatedColumnEditor : ObservableObject
{
    private readonly EasyBIContext _context;
    private readonly ISemanticModel _model;
    private ReportColumn _edited;
    private string _caption;
    private Option<ModelField>? _source;
    private IReadOnlyList<Option<Aggregation>> _aggregations = [];
    private Option<Aggregation>? _aggregation;

    /// <param name="context">The context of the open report.</param>
    /// <param name="model">The model that gets the column.</param>
    /// <param name="column">The column to change; null for a new one.</param>
    public RelatedColumnEditor(EasyBIContext context, ISemanticModel model, ReportColumn? column = null)
    {
        _context = context;
        _model = model;
        IsNew = column is null;
        _edited = column ?? new() { Name = ColumnContext.NewName(), Model = model.Metadata.Name };
        Sources =
        [
            .. SourcesOf(context, model, _edited.Name).Select(f => new Option<ModelField>(f, () => $"{f.Model.Metadata.Caption} › {f.Caption}")),
        ];
        _source = Sources.FirstOrDefault(s => (s.Value.Model.Metadata.Name, s.Value.Field.Name) == (_edited.From?.Model, _edited.From?.Field));
        LoadAggregations(_edited.From?.Aggregation);
        // A name made from the field follows it
        _caption = IsNew || column!.Caption == DefaultCaption ? "" : column.Caption;
    }

    /// <summary>Whether a model has a related one to take columns from.</summary>
    public static bool HasSources(EasyBIContext context, ISemanticModel model) => SourcesOf(context, model, ColumnContext.NewName()).Any();

    // The columns of a model that has one row for each, all the fields of one that has several, but those that cannot be computed
    private static IEnumerable<ModelField> SourcesOf(EasyBIContext context, ISemanticModel model, string name) =>
        from related in context.Models
        let side = context.Relations.SideOf(model.Metadata.Name, related.Metadata.Name)
        where side is not null
        from field in context.FieldsOf(related)
        where side == RelationSide.Many || field.Kind == FieldKind.Column
        let source = new RelatedValue(related.Metadata.Name, field.Name, side == RelationSide.Many ? DataType.Number : field.DataType)
        where context.Columns.ProblemOf(new() { Name = name, Model = model.Metadata.Name, From = source }) is null
        select new ModelField(related, field);

    /// <summary>The name that the visuals of the report reference.</summary>
    public string Name => _edited.Name;

    /// <summary>The name of its model.</summary>
    public string Model => _edited.Model;

    public bool IsNew { get; }

    /// <summary>The fields of the related models it can be taken from.</summary>
    public IReadOnlyList<Option<ModelField>> Sources { get; }

    /// <summary>The field it is taken from; null when its model no longer has it.</summary>
    public Option<ModelField>? Source
    {
        get => _source;
        set
        {
            if (!SetProperty(ref _source, value)) return;
            LoadAggregations(null);
            OnPropertyChanged(nameof(Aggregations));
            OnPropertyChanged(nameof(Aggregation));
            OnPropertyChanged(nameof(HasAggregation));
            OnPropertyChanged(nameof(Hint));
            OnChanged();
        }
    }

    /// <summary>Whether several rows of the related model are put together, in a way to choose.</summary>
    public bool HasAggregation => _source?.Value is { IsMeasure: false } field && SideOf(field) == RelationSide.Many;

    /// <summary>The ways to put the values of the <see cref="Source"/> together.</summary>
    public IReadOnlyList<Option<Aggregation>> Aggregations => _aggregations;

    public Option<Aggregation>? Aggregation
    {
        get => _aggregation;
        // A list shown with other choices clears its selection
        set { if ((value is not null || !HasAggregation) && SetProperty(ref _aggregation, value)) OnChanged(); }
    }

    private void LoadAggregations(Aggregation? chosen)
    {
        _aggregations = HasAggregation ? [.. _context.Aggregations.For(_source!.Value.Field.DataType).Select(d => new Option<Aggregation>(new(d.Id), () => d.Caption.ToString()))] : [];
        _aggregation = _aggregations.FirstOrDefault(a => a.Value == (chosen ?? _source!.Value.Field.DefaultAggregation ?? EasyBI.Aggregation.Count)) ?? _aggregations.FirstOrDefault();
    }

    /// <summary>What users read; left empty, <see cref="DefaultCaption"/>.</summary>
    public string Caption
    {
        get => _caption;
        set { if (SetProperty(ref _caption, value)) OnChanged(); }
    }

    /// <summary>The name it takes from its field: "Revenue (Sales)", "Revenue (Sales, Average)".</summary>
    public string DefaultCaption
    {
        get
        {
            if (_source?.Value is not { } field) return _edited.From?.Field ?? "";
            var model = field.Model.Metadata.Caption;
            return _aggregation is { } used && used.Value != field.Field.DefaultAggregation ? $"{field.Caption} ({model}, {used.Label})" : $"{field.Caption} ({model})";
        }
    }

    /// <summary>What the column will hold, in words.</summary>
    public string? Hint => _source?.Value is not { } field ? null
        : Strings.Format(SideOf(field) == RelationSide.Many ? Strings.RelatedColumnManyHint : Strings.RelatedColumnOneHint, field.Model.Metadata.Caption, _model.Metadata.Caption);

    private string SavedCaption => string.IsNullOrWhiteSpace(Caption) ? DefaultCaption : Caption.Trim();

    // Formulas read columns and measures by their captions
    private bool IsTaken => _context.FieldsOf(_model).Any(f => f.Name != _edited.Name && string.Equals(f.Caption, SavedCaption, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>What prevents the column from being saved; null when nothing does, or when there is nothing to check yet.</summary>
    public string? Problem => _source is not { } source ? null
        : IsTaken ? Strings.Format(Strings.ColumnCaptionTaken, SavedCaption)
        : _context.Columns.ProblemOf(Made(source.Value, _aggregation?.Value, SavedCaption));

    public bool CanSave => _source is not null && Problem is null;

    /// <summary>Saves the column in the report; null when it <see cref="CanSave">cannot</see> be.</summary>
    public ReportColumn? Save()
    {
        if (!CanSave) return null;
        var column = Made(_source!.Value, _aggregation?.Value, SavedCaption);
        // A name its model took since: another one, or it could not be computed
        if (_model.Metadata.Fields.Any(f => f.Name == column.Name))
        {
            _context.Columns.Remove(column.Model, column.Name);
            column = column with { Name = ColumnContext.NewName() };
        }
        _edited = column;
        _context.Columns.Set(column);
        return column;
    }

    private RelationSide? SideOf(ModelField field) => _context.Relations.SideOf(_model.Metadata.Name, field.Model.Metadata.Name);

    private ReportColumn Made(ModelField field, Aggregation? aggregation, string caption)
    {
        var isMany = SideOf(field) == RelationSide.Many;
        // A number of sales is not an amount
        var format = aggregation is null || aggregation == field.Field.DefaultAggregation ? field.Field.Format : _context.Aggregations.Describe(aggregation)?.Format ?? field.Field.Format;
        return _edited with
        {
            Caption = caption,
            Field = "",
            Groups = null,
            Bins = null,
            Formula = null,
            Format = format,
            From = new(field.Model.Metadata.Name, field.Field.Name, isMany ? DataType.Number : field.Field.DataType, isMany ? aggregation : null),
        };
    }

    private void OnChanged()
    {
        OnPropertyChanged(nameof(DefaultCaption));
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(CanSave));
    }
}
