using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// Makes a column of the report from another one: its values gathered in groups, or its numbers cut in bins. Nothing changes in the
/// report until <see cref="Save"/>. Shown by a <see cref="ColumnWindow"/>.
/// </summary>
public sealed class ColumnEditor : ObservableObject
{
    private readonly EasyBIContext _context;
    // With the columns of the report, which another one may be made from
    private readonly ISemanticModel _model;
    private ReportColumn _edited;
    private Option<FieldDescriptor>? _source;
    private string _caption;
    private bool _isBins;
    private string _width = "";
    private bool _hasOthers;
    private string _others;
    private string _search = "";
    private ColumnGroup? _selectedGroup;
    private IReadOnlyList<GroupedValue> _values = [];
    private bool _isLoading;
    private bool _isTruncated;
    private CancellationTokenSource? _loading;

    /// <summary>A new column made from <paramref name="source"/>.</summary>
    public ColumnEditor(EasyBIContext context, ISemanticModel model, FieldDescriptor source)
        : this(context, model, new ReportColumn { Name = ColumnContext.NewName(), Model = model.Metadata.Name, Field = source.Name }, isNew: true)
    {
    }

    /// <param name="context">The context of the open report.</param>
    /// <param name="model">The model of the column.</param>
    /// <param name="column">The column to change.</param>
    public ColumnEditor(EasyBIContext context, ISemanticModel model, ReportColumn column)
        : this(context, model, column, isNew: false)
    {
    }

    private ColumnEditor(EasyBIContext context, ISemanticModel model, ReportColumn column, bool isNew)
    {
        _context = context;
        _edited = column;
        _model = context.Columns.Apply(model);
        IsNew = isNew;
        // A name that its model took since is replaced when it is saved
        var metadata = model.Metadata with { Fields = [.. model.Metadata.Fields.Where(f => f.Name != column.Name)] };
        // What it can be made from: not itself, nor a column made from it
        Sources =
        [
            .. context.FieldsOf(model)
                .Where(f => f.Kind == FieldKind.Column && f.Name != column.Name
                    && ColumnContext.IsUsable(column with { Field = f.Name, Bins = null, Groups = new() { Groups = [new("", [])] } }, metadata, context.Columns.Columns))
                .Select(f => new Option<FieldDescriptor>(f, () => f.Caption)),
        ];
        _source = Sources.FirstOrDefault(s => s.Value.Name == column.Field);
        _isBins = column.Bins is not null || (isNew && CanBin);
        _others = column.Groups?.Others ?? Strings.ColumnOthers;
        _hasOthers = column.Groups?.Others is not null;
        if (column.Bins is { } bins) _width = bins.Width.ToString(EasyBILocalization.FormatCulture);
        // A name made from the column follows it
        _caption = isNew || column.Caption == DefaultCaption ? "" : column.Caption;
        AddGroupCommand = new RelayCommand(AddGroup, () => IsGroups);
        RemoveGroupCommand = new RelayCommand<ColumnGroup?>(RemoveGroup, group => group is not null);
        foreach (var group in column.Groups?.Groups ?? []) Groups.Add(Followed(new(group.Name, group.Values)));
        if (Groups.Count == 0) AddGroup();
        else SelectedGroup = Groups[0];
        LoadTask = LoadAsync();
        SuggestionTask = SuggestWidthAsync();
    }

    /// <summary>The name that the visuals of the report reference.</summary>
    public string Name => _edited.Name;

    /// <summary>The name of its model.</summary>
    public string Model => _edited.Model;

    public bool IsNew { get; }

    /// <summary>The columns it can be made from.</summary>
    public IReadOnlyList<Option<FieldDescriptor>> Sources { get; }

    /// <summary>The column it is made from; null when its model no longer has it.</summary>
    public Option<FieldDescriptor>? Source
    {
        get => _source;
        set
        {
            var old = _source;
            if (!SetProperty(ref _source, value)) return;
            // The values of another column; those of one that its model no longer has may be found again in the new one
            if (old is not null)
                foreach (var group in Groups) group.Clear();
            if (!CanBin) _isBins = false;
            OnPropertyChanged(nameof(CanBin));
            OnPropertyChanged(nameof(IsBins));
            OnKindChanged();
        }
    }

    /// <summary>What users read; left empty, <see cref="DefaultCaption"/>.</summary>
    public string Caption
    {
        get => _caption;
        set { if (SetProperty(ref _caption, value)) OnChanged(); }
    }

    /// <summary>The name it takes from its column: "Age (bins)".</summary>
    public string DefaultCaption => Strings.Format(IsBins ? Strings.ColumnBinsCaption : Strings.ColumnGroupsCaption, _source?.Label ?? _edited.Field);

    /// <summary>Whether the column can be cut in bins: it holds numbers.</summary>
    public bool CanBin => _source?.Value.DataType == DataType.Number;

    /// <summary>Numbers cut in bins rather than values gathered in groups.</summary>
    public bool IsBins
    {
        get => _isBins;
        set { if (SetProperty(ref _isBins, value)) OnKindChanged(); }
    }

    public bool IsGroups
    {
        get => !IsBins;
        set => IsBins = !value;
    }

    /// <summary>The width of the bins as the user writes it.</summary>
    public string Width
    {
        get => _width;
        set { if (SetProperty(ref _width, value)) OnChanged(); }
    }

    // Without thousands: "0,5" would be 5 in English
    private decimal? WidthValue =>
        decimal.TryParse(_width, NumberStyles.Float, EasyBILocalization.FormatCulture, out var width) && width > 0 ? width : null;

    public ObservableCollection<ColumnGroup> Groups { get; } = [];

    /// <summary>The group whose values <see cref="VisibleValues"/> checks.</summary>
    public ColumnGroup? SelectedGroup
    {
        get => _selectedGroup;
        set { if (SetProperty(ref _selectedGroup, value)) RefreshValues(); }
    }

    /// <summary>Adds a group and selects it.</summary>
    public ICommand AddGroupCommand { get; }

    /// <summary>Removes the group given as the parameter: its values are in no group.</summary>
    public ICommand RemoveGroupCommand { get; }

    /// <summary>Whether the values of no group are gathered too, under <see cref="Others"/>.</summary>
    public bool HasOthers
    {
        get => _hasOthers;
        set { if (SetProperty(ref _hasOthers, value)) OnChanged(); }
    }

    public string Others
    {
        get => _others;
        set { if (SetProperty(ref _others, value)) OnChanged(); }
    }

    /// <summary>Filters <see cref="VisibleValues"/>.</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (!SetProperty(ref _search, value)) return;
            OnPropertyChanged(nameof(VisibleValues));
            // The list does not have them all
            if (_isTruncated) LoadTask = LoadAsync();
        }
    }

    /// <summary>The values of the column matching <see cref="Search"/>.</summary>
    public IReadOnlyList<GroupedValue> VisibleValues => [.. _values.Where(v => TextMatch.Matches(v.Label, Search))];

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>The values being read (tests wait for it).</summary>
    internal Task LoadTask { get; private set; }

    /// <summary>The width being suggested (tests wait for it).</summary>
    internal Task SuggestionTask { get; private set; }

    /// <summary>What is wrong with what the user wrote; null when nothing is, or when something is only missing.</summary>
    public string? Problem =>
        IsTaken ? Strings.Format(Strings.ColumnCaptionTaken, SavedCaption)
        : IsBins && WidthValue is null && _width.Trim().Length > 0 ? Strings.ColumnWidthInvalid
        : null;

    private string SavedCaption => string.IsNullOrWhiteSpace(Caption) ? DefaultCaption : Caption.Trim();

    // Formulas read columns and measures by their captions
    private bool IsTaken => _context.FieldsOf(_model).Any(f => f.Name != _edited.Name && string.Equals(f.Caption, SavedCaption, StringComparison.CurrentCultureIgnoreCase));

    public bool CanSave => _source is not null && !IsTaken && (IsBins ? WidthValue is not null
        : Groups.Any(g => g.IsFilled) && Groups.All(g => !g.IsFilled || !string.IsNullOrWhiteSpace(g.Name)) && (!HasOthers || !string.IsNullOrWhiteSpace(Others)));

    /// <summary>Saves the column in the report; null when it <see cref="CanSave">cannot</see> be.</summary>
    public ReportColumn? Save()
    {
        if (!CanSave) return null;
        // A name its model took since: another one, or it could not be computed
        var isTaken = _context.Models.FirstOrDefault(m => m.Metadata.Name == _edited.Model)?.Metadata.Fields.Any(f => f.Name == _edited.Name) == true;
        var column = _edited with
        {
            Name = isTaken ? ColumnContext.NewName() : _edited.Name,
            Caption = SavedCaption,
            Field = _source!.Value.Name,
            Bins = IsBins ? new(WidthValue!.Value) : null,
            Groups = IsBins ? null : new()
            {
                Groups = [.. Groups.Where(g => g.IsFilled).Select(g => new ValueGroup(g.Name.Trim(), [.. g.Keys]))],
                Others = HasOthers ? Others.Trim() : null,
            },
        };
        if (isTaken) _context.Columns.Remove(_edited.Model, _edited.Name);
        _edited = column;
        _context.Columns.Set(column);
        return column;
    }

    private void OnKindChanged()
    {
        OnPropertyChanged(nameof(IsGroups));
        OnPropertyChanged(nameof(DefaultCaption));
        OnChanged();
        LoadTask = LoadAsync();
        SuggestionTask = SuggestWidthAsync();
    }

    private void OnChanged()
    {
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(CanSave));
    }

    private ColumnGroup Followed(ColumnGroup group)
    {
        group.PropertyChanged += (_, _) =>
        {
            RefreshValues();
            OnChanged();
        };
        return group;
    }

    private void AddGroup()
    {
        var number = Groups.Count + 1;
        while (Groups.Any(g => g.Name == Strings.Format(Strings.ColumnGroupName, number))) number++;
        var group = Followed(new(Strings.Format(Strings.ColumnGroupName, number), []));
        Groups.Add(group);
        SelectedGroup = group;
        OnChanged();
    }

    private void RemoveGroup(ColumnGroup? group)
    {
        var index = Groups.IndexOf(group!);
        if (index < 0) return;
        Groups.RemoveAt(index);
        SelectedGroup = Groups.Count == 0 ? null : Groups[Math.Min(index, Groups.Count - 1)];
        RefreshValues();
        OnChanged();
    }

    private void RefreshValues()
    {
        foreach (var value in _values) value.Show(SelectedGroup, Groups.FirstOrDefault(g => g.Has(value.Key)));
    }

    // A value is in one group: checked in another one, it leaves the first
    private void Toggle(GroupedValue value, bool isChecked)
    {
        if (SelectedGroup is null && isChecked) AddGroup();
        foreach (var group in Groups) group.Set(value.Key, isChecked && group == SelectedGroup);
        RefreshValues();
        OnChanged();
    }

    // The values of the column, when there are groups to fill
    private async Task LoadAsync()
    {
        _loading?.Cancel();
        if (IsBins || _source is not { } source) return;
        var cts = _loading = new CancellationTokenSource();
        IsLoading = true;
        try
        {
            var word = _isTruncated ? Search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).FirstOrDefault() : null;
            var found = await _model.GetDistinctValuesAsync(new DistinctValuesRequest(source.Value.Name) { Search = word }, cts.Token);
            if (cts.IsCancellationRequested) return;
            _isTruncated = found.IsTruncated || word is not null;
            Show([.. found.Values.Select(v => new GroupedValue(InvariantValue.Format(v), ValueFormatter.Display(v), Toggle))]);
        }
        catch (Exception)
        {
            // Nothing to check: the column can still be renamed, or made from another one
            if (!cts.IsCancellationRequested) Show([]);
        }
        finally
        {
            if (_loading == cts) IsLoading = false;
        }

        void Show(IReadOnlyList<GroupedValue> values)
        {
            _values = values;
            RefreshValues();
            OnPropertyChanged(nameof(VisibleValues));
        }
    }

    // About ten bins of a round width, until the user writes one
    private async Task SuggestWidthAsync()
    {
        if (!IsBins || Width.Length > 0 || _source is not { } source) return;
        try
        {
            var visual = new VisualDefinition
            {
                Model = _edited.Model, Type = VisualType.Kpi,
                Values = [new(source.Value.Name, Aggregation.Min), new(source.Value.Name, Aggregation.Max)],
            };
            var row = (await _model.GetDataAsync(visual.ToDataRequest(_model.Metadata))).Result.Rows.FirstOrDefault();
            if (Width.Length > 0 || _source != source || row?[0] is not { } least || row[1] is not { } most) return;
            if (RoundWidth(Convert.ToDouble(most, CultureInfo.InvariantCulture) - Convert.ToDouble(least, CultureInfo.InvariantCulture)) is { } width)
                Width = width.ToString(EasyBILocalization.FormatCulture);
        }
        catch (Exception)
        {
            // The user writes it
        }
    }

    /// <summary>1, 2 or 5 and zeros, close to a tenth of <paramref name="range"/>; null when there is nothing to cut.</summary>
    internal static decimal? RoundWidth(double range)
    {
        if (!(range > 1e-9) || range > 1e24) return null;
        var unit = Math.Pow(10, Math.Floor(Math.Log10(range / 10)));
        var digit = range / 10 / unit;
        return (decimal)((digit < 1.5 ? 1 : digit < 3.5 ? 2 : digit < 7.5 ? 5 : 10) * unit);
    }
}

/// <summary>A group of a <see cref="ColumnEditor"/>: its name and the values it gathers.</summary>
public sealed class ColumnGroup : ObservableObject
{
    private readonly List<string?> _keys;
    private string _name;

    internal ColumnGroup(string name, IEnumerable<string?> keys) => (_name, _keys) = (name, [.. keys]);

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    /// <summary>Its values in invariant form, those that the column no longer has included.</summary>
    public IReadOnlyList<string?> Keys => _keys;

    internal bool IsFilled => _keys.Count > 0;

    internal bool Has(string? key) => _keys.Contains(key);

    internal void Clear() => _keys.Clear();

    internal void Set(string? key, bool isIn)
    {
        if (!isIn) _keys.Remove(key);
        else if (!Has(key)) _keys.Add(key);
    }
}

/// <summary>A value of the column of a <see cref="ColumnEditor"/>, checked when the selected group has it.</summary>
public sealed class GroupedValue : ObservableObject
{
    private readonly Action<GroupedValue, bool> _toggle;
    private bool _isChecked;
    private string? _other;

    internal GroupedValue(string? key, string label, Action<GroupedValue, bool> toggle) => (Key, Label, _toggle) = (key, label, toggle);

    /// <summary>The value in invariant form, null for the missing one.</summary>
    public string? Key { get; }

    public string Label { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set { if (value != _isChecked) _toggle(this, value); }
    }

    /// <summary>The name of the other group that has it; checking it here moves it.</summary>
    public string? Other
    {
        get => _other;
        private set => SetProperty(ref _other, value);
    }

    internal void Show(ColumnGroup? selected, ColumnGroup? owner)
    {
        SetProperty(ref _isChecked, owner is not null && owner == selected, nameof(IsChecked));
        Other = owner is not null && owner != selected ? owner.Name : null;
    }
}
