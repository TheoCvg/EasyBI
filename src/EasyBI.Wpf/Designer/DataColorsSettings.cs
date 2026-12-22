using System.Collections.ObjectModel;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// The colors of a chart, in the Format tab: one for each value of its legend, else for its measures and, when a single one is shown by
/// a single dimension, for each category. A color goes with its value, wherever the sort and the filters put it. The first values are
/// listed; the others are picked one at a time (a dimension can have many).
/// </summary>
public sealed class DataColorsSettings : ObservableObject
{
    /// <summary>The values listed without asking.</summary>
    internal const int ListedValues = 30;

    private const int MaxValues = 1000;

    private readonly DesignerContext _designer;
    private readonly VisualDefinition _visual;
    private readonly FieldRef? _field;
    private readonly ObservableCollection<DataColorItem> _items = [];
    private Task? _loading;
    private bool _isLoading;

    internal DataColorsSettings(DesignerContext designer, VisualDefinition visual)
    {
        _designer = designer;
        _visual = visual;
        _field = visual.Legend ?? (DataColor.ColorsCategories(visual) ? visual.Axis[0] : null);
        // The series of a chart without legend are its measures; a pie has slices only
        if (visual.Legend is null && !visual.Type.IsCircular())
            foreach (var measure in visual.Values) _items.Add(new(designer, measure.Key, null, null, () => CaptionOf(measure)));
    }

    /// <summary>The colors listed. The values of a dimension are read once this is, with the card folded they are not.</summary>
    public ObservableCollection<DataColorItem> Items
    {
        get
        {
            _loading ??= LoadAsync();
            return _items;
        }
    }

    /// <summary>Completes once the values are listed.</summary>
    public Task Loaded => _loading ??= LoadAsync();

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>The values that are not listed yet.</summary>
    public ObservableCollection<ValueOption> OtherValues { get; } = [];

    public bool HasOtherValues => OtherValues.Count > 0;

    /// <summary>A value picked among the others: it is listed.</summary>
    public ValueOption? NewValue
    {
        get => null;
        set
        {
            if (value is null) return;
            Add(value);
            OtherValues.Remove(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasOtherValues));
        }
    }

    /// <summary>Whether these are the colors of a visual: it shows the same fields.</summary>
    internal bool Suits(VisualDefinition visual) =>
        visual.Model == _visual.Model && visual.Type.IsCircular() == _visual.Type.IsCircular()
        && Equals(visual.Legend, _visual.Legend) && visual.Axis.SequenceEqual(_visual.Axis)
        && visual.Values.Select(v => (v.Key, v.Caption)).SequenceEqual(_visual.Values.Select(v => (v.Key, v.Caption)));

    /// <summary>Shows the colors the visual has now (an undo, a reset).</summary>
    internal void Sync()
    {
        foreach (var item in _items) item.Sync();
        // A value that was among the others may have a color now
        if (_field is not { } field) return;
        foreach (var value in OtherValues.Where(v => IsColored(field, v)).ToList())
        {
            Add(value);
            OtherValues.Remove(value);
        }
        OnPropertyChanged(nameof(HasOtherValues));
    }

    private async Task LoadAsync()
    {
        if (_field is not { } field) return;
        IsLoading = true;
        IReadOnlyList<ValueOption> values;
        try
        {
            values = await ValuesAsync(field);
        }
        catch (Exception)
        {
            // The visual itself says what is wrong with the data: here, the measures keep their colors
            values = [];
        }
        foreach (var (value, index) in values.Select((value, index) => (value, index)))
        {
            if (index < ListedValues || IsColored(field, value)) Add(value);
            else OtherValues.Add(value);
        }
        OnPropertyChanged(nameof(HasOtherValues));
        IsLoading = false;
    }

    // Read like the rows of a table: grouped by period, set or column of the report as the visual does
    private async Task<IReadOnlyList<ValueOption>> ValuesAsync(FieldRef field)
    {
        var context = _designer.Context;
        var model = context.WithRelated(context.GetModel(_visual.Model));
        var table = await context.Variables.ResolveAsync(new VisualDefinition
        {
            Type = VisualType.Table,
            Model = _visual.Model,
            Axis = [field with { Hierarchy = null }],
            Sort = new(field.Key),
            Top = MaxValues,
        }, context.SetSource(null));
        var data = await model.GetDataAsync(table.ToDataRequest(model.Metadata, context.Measures.Measures, context.VisualTypes, context.Comparisons));
        return [.. data.Result.Rows.Select(row => new ValueOption(row[0], table.Axis[0].Display(row[0])))];
    }

    private bool IsColored(FieldRef field, ValueOption value) =>
        _designer.Format.Colors?.Any(c => c.Field == field.Key && c.Value == TextOf(value.Value)) == true;

    private void Add(ValueOption value)
    {
        var text = TextOf(value.Value);
        // A legend splits each measure
        if (_visual.Legend is not null && _visual.Values.Count > 1)
            foreach (var measure in _visual.Values) _items.Add(new(_designer, _field!.Key, text, measure.Key, () => $"{value.Label} · {CaptionOf(measure)}"));
        else _items.Add(new(_designer, _field!.Key, text, null, () => value.Label));
    }

    private static string TextOf(object? value) => InvariantValue.Format(value) ?? "";

    private string CaptionOf(MeasureRef measure) =>
        measure.Caption ?? _designer.Values.FirstOrDefault(v => v.Field.Name == measure.Measure)?.Caption ?? measure.Measure;
}

/// <summary>The color of a value of a dimension or of a measure (<see cref="DataColor"/>).</summary>
public sealed class DataColorItem : ObservableObject
{
    private readonly DesignerContext _designer;
    private readonly string _field;
    private readonly string? _value;
    private readonly string? _measure;
    private readonly Func<string> _label;

    internal DataColorItem(DesignerContext designer, string field, string? value, string? measure, Func<string> label)
    {
        (_designer, _field, _value, _measure, _label) = (designer, field, value, measure, label);
        Color = Choice();
    }

    public string Label => _label();

    /// <summary>The color, or none for the palette's.</summary>
    public ColorChoice Color { get; private set; }

    private string? Current => _designer.ColorOf(_field, _value, _measure);

    private ColorChoice Choice()
    {
        ColorChoice? choice = null;
        return choice = new ColorChoice(Current, () => _designer.SetColor(_field, _value, _measure, choice!.Value), none: () => Strings.ColorAutomatic, theme: _designer.ColorTheme);
    }

    internal void Sync()
    {
        if (Color.Value == Current) return;
        Color = Choice();
        OnPropertyChanged(nameof(Color));
    }
}
