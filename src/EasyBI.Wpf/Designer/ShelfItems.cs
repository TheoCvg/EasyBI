using System.Globalization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>The shelves of the designer, from top to bottom.</summary>
public enum Shelf { Axis, Legend, X, Values, Size, Tooltip, Filters }

/// <summary>A field dropped on the Axis, Legend, X, Values, Size or Tooltip shelf.</summary>
public sealed class ShelfItem : ObservableObject
{
    public static IReadOnlyList<Option<DateGrain>> GrainOptions { get; } =
        Compat.GetValues<DateGrain>().Select(g => new Option<DateGrain>(g, () => DateGrains.Caption(g))).ToArray();

    /// <summary>Chart types a measure can take in a cartesian chart; null follows the visual's type.</summary>
    public static IReadOnlyList<Option<VisualType?>> SeriesTypeOptions { get; } =
    [
        new(null, () => Strings.SeriesMarkDefault),
        .. new[] { VisualType.Bar, VisualType.StackedBar, VisualType.Line, VisualType.Area, VisualType.Scatter }
            .Select(type => new Option<VisualType?>(type, VisualTypeCatalog.Default.Get(type).Caption.ToString)),
    ];

    /// <summary>The units an offset in time counts in.</summary>
    public static IReadOnlyList<Option<TimeUnit>> TimeUnitOptions { get; } =
    [
        new(TimeUnit.Day, () => Strings.TimeUnitDay),
        new(TimeUnit.Week, () => Strings.TimeUnitWeek),
        new(TimeUnit.Month, () => Strings.TimeUnitMonth),
        new(TimeUnit.Quarter, () => Strings.TimeUnitQuarter),
        new(TimeUnit.Year, () => Strings.TimeUnitYear),
    ];

    /// <summary>Which way a change of a measure is good.</summary>
    public static IReadOnlyList<Option<Favorable>> FavorableOptions { get; } =
    [
        new(EasyBI.Favorable.Higher, () => Strings.FavorableHigher),
        new(EasyBI.Favorable.Lower, () => Strings.FavorableLower),
    ];

    /// <summary>How the visual can be sorted on a field: not at all, ascending or descending.</summary>
    public static IReadOnlyList<SortOption> SortOptions { get; } =
    [
        new(null, "⇅", () => Strings.SortNone),
        new(ListSortDirection.Ascending, "↑", () => Strings.SortAscending),
        new(ListSortDirection.Descending, "↓", () => Strings.SortDescending),
    ];

    private readonly Action _changed;
    private ValueFormatSettings? _format;
    private bool _isSelected;
    private ListSortDirection? _sortDirection;
    private DateGrain _grain;
    private IReadOnlyDictionary<string, string>? _labels;
    private ValueLabelsSettings? _valueLabels;
    private MeasureTime? _time;
    private Favorable? _favorable;
    private Aggregation _aggregation;
    private VisualType? _seriesType;
    private bool _secondaryAxis;
    private bool _showSeriesOptions;
    private bool _showSeriesType;
    private string? _set;
    private string? _hierarchy;
    private string? _visualCaption;
    private string? _showAs;
    private bool _isRenaming;
    private string _draft = "";

    public ShelfItem(FieldDescriptor field, Shelf shelf, Action changed)
    {
        Field = field;
        Shelf = shelf;
        _changed = changed;
        _grain = HasGrain ? DateGrain.Month : DateGrain.None;
        _aggregation = DefaultAggregation;
        SortCommand = new RelayCommand<ListSortDirection?>(direction => SortDirection = direction);
        SelectCommand = new RelayCommand<object?>(_ => Selecting?.Invoke(this));
        CommitRenameCommand = new RelayCommand(() => EndRename(true), () => IsRenaming);
        CancelRenameCommand = new RelayCommand(() => EndRename(false), () => IsRenaming);
        // The badges sum the settings up: they follow them, and the language
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(Badges) or nameof(IsSelected))) OnPropertyChanged(nameof(Badges));
        };
        PropertyChangedEventManager.AddHandler(LocalizedStrings.EasyBI, (_, _) => OnPropertyChanged(nameof(Badges)), string.Empty);
    }

    /// <summary>Selects the chip in its designer (a click on it), whose properties panel then shows its settings.</summary>
    public ICommand SelectCommand { get; }

    internal Action<object>? Selecting { get; set; }

    /// <summary>The menu of the field as it is now (see <see cref="DesignerContext.FieldMenu"/>); empty outside of a designer.</summary>
    public IReadOnlyList<FieldMenuItem> Menu => MenuBuilding?.Invoke(this) ?? [];

    internal Func<ShelfItem, IReadOnlyList<FieldMenuItem>>? MenuBuilding { get; set; }

    /// <summary>
    /// Short marks of the chip's settings, shown on it (the settings themselves are in the properties panel):
    /// aggregation, granularity, time calculation, chart type, secondary axis, sort.
    /// </summary>
    public IReadOnlyList<string> Badges
    {
        get
        {
            var badges = new List<string>();
            if (HasAggregation) badges.Add(Aggregations.Describe(Aggregation)?.Badge?.ToString() ?? Aggregations.Caption(Aggregation));
            if (IsExplored) badges.Add(Strings.HierarchyBadge);
            if (HasGrain) badges.Add(DateGrains.Caption(Grain));
            if (IsValue && Time is { } time) badges.Add(TimeCatalog.Badge(time));
            if (IsValue && _showAs is { } showAs) badges.Add(ShowAsCatalog.Describe(showAs)?.Badge?.ToString() ?? ShowAsCatalog.Caption(showAs));
            if (ShowSeriesType && SeriesType is not null) badges.Add(SeriesTypeOption.Label);
            if (ShowSeriesOptions && SecondaryAxis) badges.Add(Strings.SecondaryAxis);
            if (CanSort && SortDirection is not null) badges.Add(SortOption.Symbol);
            if (Set is not null) badges.Add("{ }");
            return badges;
        }
    }

    public FieldDescriptor Field { get; }

    public Shelf Shelf { get; }

    /// <summary>
    /// The name the visual shows: the one it gives the field (<see cref="VisualCaption"/>), else the field's, the one of the
    /// hierarchy it opens, or the name of the set grouping it.
    /// </summary>
    public string Caption => _visualCaption ?? OwnCaption;

    private string OwnCaption => Set ?? Hierarchies.FirstOrDefault(h => h.Name == Hierarchy)?.Caption ?? Field.Caption;

    /// <summary>
    /// The name this visual gives the field (<see cref="FieldRef.Caption"/>, <see cref="MeasureRef.Caption"/>); null for its own. A blank
    /// name, or its own, gives it back its own.
    /// </summary>
    public string? VisualCaption
    {
        get => _visualCaption;
        set
        {
            value = value?.Trim();
            if (string.IsNullOrEmpty(value) || value == OwnCaption) value = null;
            if (!SetProperty(ref _visualCaption, value)) return;
            OnPropertyChanged(nameof(Caption));
            _changed();
        }
    }

    /// <summary>Whether the name of the field is being typed in place, in <see cref="Draft"/> ("Rename for this visual").</summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        set
        {
            if (value && !_isRenaming) Draft = Caption;
            SetProperty(ref _isRenaming, value);
        }
    }

    /// <summary>The name being typed.</summary>
    public string Draft
    {
        get => _draft;
        set => SetProperty(ref _draft, value);
    }

    /// <summary>Gives the field the name typed (Enter, or the keyboard leaving the box).</summary>
    public ICommand CommitRenameCommand { get; }

    /// <summary>Leaves the name as it was (Escape).</summary>
    public ICommand CancelRenameCommand { get; }

    /// <summary>Ends renaming: with <paramref name="commit"/>, the field takes the name typed.</summary>
    public void EndRename(bool commit)
    {
        if (!_isRenaming) return;
        IsRenaming = false;
        if (commit) VisualCaption = Draft;
    }

    /// <summary>Starts from the name a visual gives the field, without changing the visual.</summary>
    internal void LoadCaption(string? caption) => _visualCaption = string.IsNullOrWhiteSpace(caption) ? null : caption;

    /// <summary>The visual groups by the field (Axis or Legend shelf); on the other shelves, it is a value.</summary>
    public bool IsGroup => Shelf is Shelf.Axis or Shelf.Legend;

    public bool HasGrain => IsGroup && Field.DataType == DataType.Date;

    /// <summary>True while the chip is the designer's <see cref="DesignerContext.SelectedItem"/>.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>The visual can be sorted on its axis and on the measures it draws.</summary>
    public bool CanSort => Shelf is Shelf.Axis or Shelf.Values or Shelf.X or Shelf.Size;

    /// <summary>The sort of the visual on this field, or null; the designer keeps at most one sorted field.</summary>
    public ListSortDirection? SortDirection
    {
        get => _sortDirection;
        set
        {
            if (!SetProperty(ref _sortDirection, value)) return;
            OnPropertyChanged(nameof(SortOption));
            _changed();
        }
    }

    /// <summary>Sorts on this field in the direction given as parameter (none to remove the sort).</summary>
    public ICommand SortCommand { get; }

    /// <summary>The option of <see cref="SortDirection"/>, with its symbol (a combo box cannot select a null value).</summary>
    public SortOption SortOption
    {
        get => SortOptions.First(o => o.Value == _sortDirection);
        set => SortDirection = value?.Value;
    }

    /// <summary>The column of this field in the query result: what a sort on it refers to.</summary>
    public string Key => IsGroup ? ToFieldRef().Key : ToMeasureRef().Key;

    /// <summary>A value the visual draws (Values, X or Size shelf): it can be seen through time.</summary>
    public bool IsValue => Shelf is Shelf.Values or Shelf.X or Shelf.Size;

    /// <summary>How the measure is seen through time; null for its plain value. The Time… properties edit its parts.</summary>
    public MeasureTime? Time
    {
        get => _time;
        set
        {
            if (!SetProperty(ref _time, value)) return;
            OnPropertyChanged(nameof(TimeAccumulation));
            OnPropertyChanged(nameof(TimePeriod));
            OnPropertyChanged(nameof(TimeCount));
            OnPropertyChanged(nameof(TimeUnit));
            OnPropertyChanged(nameof(TimeShow));
            OnPropertyChanged(nameof(HasTimeOffset));
            _changed();
        }
    }

    /// <summary>The catalog the time calculations come from: the designer's context's.</summary>
    internal TimeCatalog TimeCatalog
    {
        get => _timeCatalog;
        set
        {
            _timeCatalog = value;
            // An entry of the report renamed: the badge shows its new name
            OnPropertyChanged(nameof(Badges));
            OnPropertyChanged(nameof(HasTimeOffset));
        }
    }

    private TimeCatalog _timeCatalog = TimeCatalog.Default;

    /// <summary>The id of the accumulation; null for none.</summary>
    public string? TimeAccumulation
    {
        get => _time?.Accumulation;
        set => Time = WithTime(t => t with { Accumulation = value });
    }

    /// <summary>The id of the period the measure is compared with; null for none.</summary>
    public string? TimePeriod
    {
        get => _time?.Period;
        set => Time = WithTime(t => t with { Period = value });
    }

    /// <summary>How many units back, for a period that takes an offset (<see cref="HasTimeOffset"/>).</summary>
    public int TimeCount
    {
        get => _time?.Count ?? 1;
        set => Time = WithTime(t => t with { Count = Math.Max(1, value) });
    }

    public TimeUnit TimeUnit
    {
        get => _time?.Unit ?? TimeUnit.Year;
        set => Time = WithTime(t => t with { Unit = value });
    }

    /// <summary>The id of what the comparison shows.</summary>
    public string TimeShow
    {
        get => _time?.Show ?? TimeIds.Value;
        set => Time = WithTime(t => t with { Show = value });
    }

    /// <summary>True when the compared period takes an offset: the designer asks for <see cref="TimeCount"/> and <see cref="TimeUnit"/>.</summary>
    public bool HasTimeOffset => _time?.Period is { } period && TimeCatalog.Period(period)?.HasOffset == true;

    // The calculation with a part changed; null when it no longer does anything
    private MeasureTime? WithTime(Func<MeasureTime, MeasureTime> change)
    {
        var time = change(_time ?? new MeasureTime());
        return time is { Accumulation: null, Period: null } ? null : time;
    }

    /// <summary>Which way a change of the measure is good; null for the model's (<see cref="FieldDescriptor.Favorable"/>).</summary>
    public Favorable? Favorable
    {
        get => _favorable;
        set { if (SetProperty(ref _favorable, value == Field.Favorable ? null : value)) _changed(); }
    }

    /// <summary>A column used as a value: the user chooses how it is aggregated. A measure has its own computation.</summary>
    public bool HasAggregation => !IsGroup && Field.Kind == FieldKind.Column;

    // What a value is without saying it: a column with no aggregation of its own is counted
    private Aggregation DefaultAggregation => Field.DefaultAggregation ?? Aggregation.Count;

    /// <summary>The aggregations of the catalog that apply to the field, and the visual's own when the catalog does not have it.</summary>
    public IReadOnlyList<Option<Aggregation>> AggregationOptions
    {
        get
        {
            var offered = Aggregations.For(Field.DataType).Select(d => new Aggregation(d.Id)).ToList();
            if (!offered.Contains(_aggregation)) offered.Add(_aggregation);
            return [.. offered.Select(a => new Option<Aggregation>(a, () => Aggregations.Caption(a)))];
        }
    }

    /// <summary>
    /// The id of how the value is shown against a total (<see cref="MeasureRef.ShowAs"/>, an entry of the context's <see cref="EasyBI.ShowAsCatalog"/>);
    /// null for the value itself.
    /// </summary>
    public string? ShowAs
    {
        get => _showAs;
        set { if (SetProperty(ref _showAs, value)) _changed(); }
    }

    /// <summary>None, then the entries of the catalog, and the visual's own when the catalog does not have it.</summary>
    public IReadOnlyList<Option<string?>> ShowAsOptions
    {
        get
        {
            var ids = ShowAsCatalog.Definitions.Select(d => d.Id).ToList();
            if (_showAs is { } own && !ids.Contains(own)) ids.Add(own);
            return [new(null, () => Strings.ShowAsNone), .. ids.Select(id => new Option<string?>(id, () => ShowAsCatalog.Caption(id)))];
        }
    }

    /// <summary>The catalog of the ways of showing a value: the designer's context's.</summary>
    internal ShowAsCatalog ShowAsCatalog
    {
        get => _showAsCatalog;
        set
        {
            _showAsCatalog = value;
            OnPropertyChanged(nameof(Badges));
        }
    }

    private ShowAsCatalog _showAsCatalog = ShowAsCatalog.Default;

    /// <summary>The catalog the aggregations come from: the designer's context's.</summary>
    internal AggregationCatalog Aggregations
    {
        get => _aggregations;
        set
        {
            if (ReferenceEquals(_aggregations, value)) return;
            _aggregations = value;
            OnPropertyChanged(nameof(Badges));
        }
    }

    private AggregationCatalog _aggregations = AggregationCatalog.Default;

    public DateGrain Grain
    {
        get => _grain;
        set
        {
            if (!SetProperty(ref _grain, value)) return;
            // Not a level of the hierarchy: the date alone
            if (Hierarchies.FirstOrDefault(h => h.Name == _hierarchy) is { } hierarchy && !IsLevelOf(hierarchy)) LoadHierarchy(null);
            _changed();
        }
    }

    /// <summary>
    /// The name of the hierarchy the end user explores from this field (Axis shelf), which is the first level shown; null for the
    /// field alone (see <see cref="FieldRef.Hierarchy"/>).
    /// </summary>
    public string? Hierarchy
    {
        get => _hierarchy;
        set
        {
            if (_hierarchy == value) return;
            // Opens on this field's level, or on its first one in the hierarchy
            if (Hierarchies.FirstOrDefault(h => h.Name == value) is { } hierarchy && !IsLevelOf(hierarchy)
                && hierarchy.Levels.FirstOrDefault(l => l.Field == Field.Name) is { } level)
                SetProperty(ref _grain, level.Grain, nameof(Grain));
            LoadHierarchy(value);
            _changed();
        }
    }

    /// <summary>None, then the hierarchies with this field among their levels, and the visual's own when the model does not have it.</summary>
    public IReadOnlyList<Option<string?>> HierarchyOptions
    {
        get
        {
            var options = Hierarchies.Where(h => h.Levels.Any(l => l.Field == Field.Name)).Select(h => (h.Name, h.Caption)).ToList();
            if (_hierarchy is { } own && options.All(o => o.Name != own)) options.Add((own, ReportHierarchy?.Invoke(own)?.Caption ?? own));
            return [new(null, () => Strings.HierarchyNone), .. options.Select(o => new Option<string?>(o.Name, () => o.Caption))];
        }
    }

    /// <summary>Whether the field opens a hierarchy that is there: one it names may have been deleted.</summary>
    internal bool IsExplored => Hierarchies.Any(h => h.Name == _hierarchy && IsLevelOf(h));

    /// <summary>Whether the field can open a hierarchy: a column of the axis which is one of its levels.</summary>
    public bool HasHierarchies => Shelf == Shelf.Axis && Set is null && HierarchyOptions.Count > 1;

    /// <summary>The hierarchies of the model.</summary>
    internal IReadOnlyList<HierarchyDescriptor> Hierarchies
    {
        get => _hierarchies;
        set
        {
            var wasExplored = IsExplored;
            _hierarchies = value;
            // Deleted from the report, or no longer with this level: the field alone
            if (wasExplored && !IsExplored) Hierarchy = null;
            OnPropertyChanged(nameof(Caption));
        }
    }

    private IReadOnlyList<HierarchyDescriptor> _hierarchies = [];

    /// <summary>A hierarchy of the report by its name, even one that does not fit the model: the user reads its caption.</summary>
    internal Func<string, ReportHierarchy?>? ReportHierarchy { get; init; }

    /// <summary>Starts from a hierarchy, without changing the visual.</summary>
    internal void LoadHierarchy(string? name)
    {
        if (SetProperty(ref _hierarchy, name, nameof(Hierarchy))) OnPropertyChanged(nameof(Caption));
    }

    private bool IsLevelOf(HierarchyDescriptor hierarchy) => hierarchy.Levels.Any(l => l.Field == Field.Name && l.Grain == _grain);

    public Aggregation Aggregation
    {
        get => _aggregation;
        set { if (SetProperty(ref _aggregation, value)) _changed(); }
    }

    /// <summary>Chart type of this measure (Values shelf, cartesian chart); null follows the visual's type.</summary>
    public VisualType? SeriesType
    {
        get => _seriesType;
        set
        {
            if (!SetProperty(ref _seriesType, value)) return;
            OnPropertyChanged(nameof(SeriesTypeOption));
            _changed();
        }
    }

    /// <summary><see cref="SeriesType"/> as a list option (a combo box cannot select a null value).</summary>
    public Option<VisualType?> SeriesTypeOption
    {
        get => SeriesTypeOptions.First(o => o.Value == _seriesType);
        set => SeriesType = value?.Value;
    }

    /// <summary>Draws this measure against the second value axis.</summary>
    public bool SecondaryAxis
    {
        get => _secondaryAxis;
        set { if (SetProperty(ref _secondaryAxis, value)) _changed(); }
    }

    /// <summary>True while the chart type of this measure can be chosen: not for the points of a scatter chart with a measure on X.</summary>
    public bool ShowSeriesType
    {
        get => _showSeriesType;
        internal set => SetProperty(ref _showSeriesType, value);
    }

    /// <summary>True while the axis of this measure can be chosen (a measure of a cartesian chart).</summary>
    public bool ShowSeriesOptions
    {
        get => _showSeriesOptions;
        internal set => SetProperty(ref _showSeriesOptions, value);
    }

    public FieldRef ToFieldRef() => new(Field.Name, Grain) { Labels = _labels, Set = _set, Hierarchy = _hierarchy, Caption = _visualCaption };

    /// <summary>
    /// A set of the report grouping the values of this dimension in two, the set's and the others (see
    /// <see cref="FieldRef.Set"/>): the chip of a set dropped on Axis or Legend. Null for the values themselves.
    /// </summary>
    public string? Set
    {
        get => _set;
        set
        {
            if (!SetProperty(ref _set, value)) return;
            OnPropertyChanged(nameof(Caption));
            _changed();
        }
    }

    /// <summary>
    /// The texts the visual shows instead of some values of this dimension (keyed by the value's invariant text).
    /// Not for dates: their periods are shown by their grain.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Labels
    {
        get => _labels;
        set
        {
            _labels = value is { Count: > 0 } ? value : null;
            OnPropertyChanged();
        }
    }

    /// <summary>Whether the visual can show other texts for the values of this field: it groups by them, and they are not dates.</summary>
    public bool HasValueLabels => IsGroup && Field.DataType != DataType.Date;

    /// <summary>The editor of <see cref="Labels"/> (the field's values, loaded once from the model).</summary>
    internal ValueLabelsSettings ValueLabels(ISemanticModel model) => _valueLabels ??= new ValueLabelsSettings(this, model);

    /// <summary>Shows <paramref name="text"/> instead of <paramref name="value"/>; a blank text shows the value again.</summary>
    public void SetLabel(object? value, string? text)
    {
        Labels = ToFieldRef().WithLabel(value, text).Labels;
        _changed();
    }

    /// <summary>The format of this measure's values (Values shelf), edited in the properties panel.</summary>
    public ValueFormatSettings Format => _format ??= new ValueFormatSettings(null, _changed);

    /// <summary>Starts from a saved format (when a visual is loaded).</summary>
    internal void LoadFormat(ValueFormat? format) => _format = new ValueFormatSettings(format, _changed);

    /// <summary>Starts from an aggregation, without changing the visual.</summary>
    internal void LoadAggregation(Aggregation aggregation) => _aggregation = aggregation;

    /// <param name="isAlsoGrouped">
    /// Whether the visual also groups by the column: the aggregation then tells one from the other, even when the report computes
    /// the value from a formula.
    /// </param>
    public MeasureRef ToMeasureRef(bool isAlsoGrouped = false) =>
        new(Field.Name, isAlsoGrouped || HasAggregation && Aggregation != DefaultAggregation ? Aggregation : null)
    {
        SeriesType = SeriesType,
        SecondaryAxis = SecondaryAxis,
        Time = Time,
        Favorable = Favorable,
        Caption = _visualCaption,
        // A tooltip keeps the one of its report, which the editor does not offer
        ShowAs = IsValue || Shelf == Shelf.Tooltip ? _showAs : null,
        Format = _format?.ToFormat(),
    };
}

/// <summary>A sort direction: its <see cref="Symbol"/> stands for it on a chip.</summary>
public sealed class SortOption(ListSortDirection? direction, string symbol, Func<string> label) : Option<ListSortDirection?>(direction, label)
{
    public string Symbol { get; } = symbol;
}

/// <summary>
/// A filter on a column, or on a value of the visual's groups. Most columns list their values to check, as in Excel: every value checked does not
/// filter, unchecking one leaves it out, and "(Select all)" checks or unchecks every value shown. The filter is the
/// shorter list: "one of" the checked values (In) or "all except" the others (NotIn). A column of dates filters on a
/// period instead: between two dates, or relative to today (the current, last or previous months...). A measure, or a column
/// with an <see cref="AggregationOption"/>, keeps the groups of the visual whose value compares with numbers.
/// </summary>
public sealed class FilterItem : ObservableObject
{
    private readonly Action _changed;
    private readonly ISemanticModel _model;
    private bool _isSelected;
    private bool _isExpanded;
    private ICommand? _selectCommand;
    private HashSet<string?>? _pendingSelection;
    private bool _isLoading;
    private bool _valuesRequested;
    private Option<Aggregation?>? _aggregation;
    private readonly AggregationCatalog _aggregations;
    private readonly Aggregation? _loadedAggregation;
    private Option<FilterOperator?> _periodKind;
    private DateTime? _from;
    private DateTime? _to;
    private int _count = 12;
    private Option<DateGrain> _unit;
    private string _search = "";
    private IReadOnlyList<FilterValue>? _visibleValues;
    private bool _addToFilter;
    // Checking several values at once changes the filter once
    private bool _toggling;
    private bool _isTruncated;
    // Whether the values not listed (beyond a truncated list) are kept by the filter
    private bool _othersChecked = true;
    // An "all except" filter that says nothing of the missing values keeps them until the user changes it
    private bool _keepsMissing;
    // Values found by a search are announced once
    private bool _merging;
    private CancellationTokenSource? _searching;
    private Option<FilterOperator?> _condition;
    private string _number = "";
    private string _secondNumber = "";
    private bool _excludeSet;
    private Option<FilterOperator?>? _kind;
    private int _rankCount = 10;
    private Option<MeasureRef>? _rankBy;
    private bool _isFound = true;
    // Clearing changes several settings, and the filter once
    private bool _clearing;

    /// <summary>A list of values shows a search box from this number of values on.</summary>
    public const int SearchThreshold = 8;

    /// <param name="field">The column or the measure.</param>
    /// <param name="model">The model that lists the values of the column.</param>
    /// <param name="changed">Called when the user changes the filter.</param>
    /// <param name="selection">The values of the filter, in invariant form.</param>
    /// <param name="operator">How it compares.</param>
    /// <param name="grain">The unit of a relative period.</param>
    /// <param name="set">The set of the report whose values it keeps.</param>
    /// <param name="aggregation">How a column is aggregated for each group before it is compared; null filters the rows.</param>
    /// <param name="aggregations">
    /// The aggregations offered for a column of a visual; null when the filter only applies to rows (the filters of a report).
    /// </param>
    /// <param name="rankings">
    /// The measures that can rank the values of a column of a visual, to keep the first or the last ones; null when it cannot (the filters
    /// of a report).
    /// </param>
    /// <param name="by">The measure that ranks them now.</param>
    public FilterItem(
        FieldDescriptor field,
        ISemanticModel model,
        Action changed,
        IEnumerable<string?>? selection = null,
        FilterOperator @operator = FilterOperator.In,
        DateGrain grain = DateGrain.None,
        string? set = null,
        Aggregation? aggregation = null,
        AggregationCatalog? aggregations = null,
        IReadOnlyList<Option<MeasureRef>>? rankings = null,
        MeasureRef? by = null)
    {
        Field = field;
        Operator = @operator;
        Set = set;
        _excludeSet = @operator == FilterOperator.NotIn;
        _changed = () =>
        {
            if (_clearing) return;
            OnPropertyChanged(nameof(CanClear));
            changed();
        };
        _model = model;
        Rankings = field.Kind != FieldKind.Column || set is not null ? [] : rankings ?? [];
        Kinds = field.Kind != FieldKind.Column || set is not null || rankings is null ? [] :
        [
            new(null, () => Strings.FilterKindBasic),
            new(FilterOperator.Top, () => Strings.FilterKindTop),
            new(FilterOperator.Bottom, () => Strings.FilterKindBottom),
        ];
        _kind = Kinds.FirstOrDefault(k => k.Value == (@operator.IsRanking() ? @operator : null));
        _rankBy = Rankings.FirstOrDefault(r => r.Value == by) ?? Rankings.FirstOrDefault();
        // While loading, the values are announced once at the end
        Values.CollectionChanged += (_, _) => { if (!IsLoading && !_merging) OnValuesChanged(); };
        PeriodKinds =
        [
            new(null, () => Strings.PeriodKindAny),
            new(FilterOperator.Between, () => Strings.PeriodKindBetween),
            new(FilterOperator.Current, () => Strings.PeriodKindCurrent),
            new(FilterOperator.Last, () => Strings.PeriodKindLast),
            new(FilterOperator.Previous, () => Strings.PeriodKindPrevious),
        ];
        Units = new[] { DateGrain.Day, DateGrain.Month, DateGrain.Quarter, DateGrain.Year }
            .Select(g => new Option<DateGrain>(g, () => DateGrains.Caption(g))).ToArray();
        _periodKind = PeriodKinds[0];
        _unit = Units[1];
        _aggregations = aggregations ?? AggregationCatalog.Default;
        _loadedAggregation = aggregation;
        AggregationOptions = field.Kind != FieldKind.Column || set is not null || aggregations is null ? [] : OptionsOf(aggregations, aggregation);
        _aggregation = AggregationOptions.FirstOrDefault(o => o.Value == aggregation);
        Conditions = AvailableConditions();
        _condition = Conditions.FirstOrDefault(c => c.Value == @operator) ?? Conditions.FirstOrDefault()!;
        if (IsSet)
        {
            // The set gives the values
            return;
        }
        if (@operator.IsRanking())
        {
            if (TopFilters.Count(new FilterSpec(field.Name, @operator, selection?.ToArray() ?? [])) is { } count) _rankCount = count;
        }
        else if (IsPeriod)
            LoadPeriod(new FilterSpec(field.Name, @operator, selection?.ToArray() ?? [], grain));
        else if (@operator.IsComparison())
            LoadComparison(new FilterSpec(field.Name, @operator, selection?.ToArray() ?? []));
        else
        {
            _pendingSelection = selection?.ToHashSet();
            _keepsMissing = @operator == FilterOperator.NotIn && _pendingSelection?.Contains(null) != true;
        }
        RequestValues();
    }

    // The first choice filters the rows; an aggregation that the catalog lost stays offered
    private IReadOnlyList<Option<Aggregation?>> OptionsOf(AggregationCatalog catalog, Aggregation? used)
    {
        var offered = catalog.For(Field.DataType).Select(d => new Aggregation(d.Id)).ToList();
        if (used is not null && !offered.Contains(used)) offered.Add(used);
        return [new(null, () => Strings.FilterOnRows), .. offered.Select(a => new Option<Aggregation?>(a, () => catalog.Caption(a)))];
    }

    // A column of numbers is filtered on a list of values or compared; the value of a group is only compared
    private IReadOnlyList<Option<FilterOperator?>> AvailableConditions() => IsSet || !(IsAggregated || Field.DataType == DataType.Number) ? [] :
    [
        IsAggregated ? new(null, () => Strings.ConditionAny) : new(Operator.IsComparison() || Operator.IsRanking() ? FilterOperator.In : Operator, () => Strings.ConditionValues),
        new(FilterOperator.Range, () => Strings.ConditionRange),
        new(FilterOperator.GreaterThan, () => Strings.ConditionGreaterThan),
        new(FilterOperator.GreaterThanOrEqual, () => Strings.ConditionGreaterThanOrEqual),
        new(FilterOperator.LessThan, () => Strings.ConditionLessThan),
        new(FilterOperator.LessThanOrEqual, () => Strings.ConditionLessThanOrEqual),
    ];

    // Once, and only when they are shown: the amounts of every sale are no use to compare them
    private void RequestValues()
    {
        if (!IsValueList || _valuesRequested) return;
        _valuesRequested = true;
        IsLoading = true;
        _ = LoadAsync(_model);
    }

    public FieldDescriptor Field { get; }

    /// <summary>
    /// The set of the report whose values the filter keeps, or leaves out with <see cref="ExcludeSet"/> (a set dropped
    /// on Filters); null for a filter on the values of <see cref="Field"/>.
    /// </summary>
    public string? Set { get; }

    /// <summary>A filter on the values of a <see cref="Set"/>.</summary>
    public bool IsSet => Set is not null;

    /// <summary>Whether the filter leaves out the values of its <see cref="Set"/> rather than keeping them.</summary>
    public bool ExcludeSet
    {
        get => _excludeSet;
        set
        {
            if (!SetProperty(ref _excludeSet, value)) return;
            OnPropertyChanged(nameof(Summary));
            _changed();
        }
    }

    /// <summary>True while the filter is the designer's <see cref="DesignerContext.SelectedItem"/>.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Whether its card shows its editor in a <see cref="Editor.FiltersPane"/>: a filter just added does, for the user to fill it in.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>Selects the filter in its designer (a click on it), whose properties panel then shows its editor.</summary>
    public ICommand SelectCommand => _selectCommand ??= new RelayCommand<object?>(_ => Selecting?.Invoke(this));

    internal Action<object>? Selecting { get; set; }

    /// <summary>The operator the filter was created with; <see cref="Condition"/> tells how it filters now.</summary>
    public FilterOperator Operator { get; }

    /// <summary>The field's caption, with its aggregation when it filters groups, or the name of its <see cref="Set"/>.</summary>
    public string Caption => Set ?? (Aggregation is { } used ? $"{Field.Caption} ({_aggregations.Caption(used)})" : Field.Caption);

    /// <summary>
    /// Whether the filter keeps the first or the last values of the column by a measure; empty when it cannot. The first choice filters on
    /// values, a period or numbers.
    /// </summary>
    public IReadOnlyList<Option<FilterOperator?>> Kinds { get; }

    /// <summary>Whether the user has the choice: there are measures to rank the values.</summary>
    public bool HasKinds => Kinds.Count > 0 && Rankings.Count > 0;

    public Option<FilterOperator?>? Kind
    {
        get => _kind;
        set
        {
            if (value is null || ReferenceEquals(value, _kind)) return;
            _kind = value;
            RequestValues();
            OnPropertyChanged(string.Empty);
            _changed();
        }
    }

    /// <summary>The first or the last values by <see cref="RankBy"/> are kept.</summary>
    public bool IsRanking => Kind?.Value is not null;

    /// <summary>The measures that can rank the values.</summary>
    public IReadOnlyList<Option<MeasureRef>> Rankings { get; private set; }

    /// <summary>Offers other measures to rank the values; the one used stays chosen when it is among them.</summary>
    internal void OfferRankings(IReadOnlyList<Option<MeasureRef>> rankings)
    {
        if (Kinds.Count == 0) return;
        Rankings = rankings;
        _rankBy = rankings.FirstOrDefault(r => r.Value == _rankBy?.Value) ?? rankings.FirstOrDefault();
        OnPropertyChanged(nameof(Rankings));
        OnPropertyChanged(nameof(RankBy));
        OnPropertyChanged(nameof(HasKinds));
        OnPropertyChanged(nameof(Summary));
    }

    public Option<MeasureRef>? RankBy
    {
        get => _rankBy;
        set { if (value is not null && SetProperty(ref _rankBy, value)) OnConditionChanged(); }
    }

    /// <summary>How many values are kept.</summary>
    public int RankCount
    {
        get => _rankCount;
        set { if (SetProperty(ref _rankCount, Math.Max(1, value))) OnConditionChanged(); }
    }

    /// <summary>False hides its card while the user searches a <see cref="Editor.FiltersPane"/> for others.</summary>
    public bool IsFound
    {
        get => _isFound;
        internal set => SetProperty(ref _isFound, value);
    }

    /// <summary>Whether there is something to clear: the filter keeps some values only. That of a set is removed instead.</summary>
    public bool CanClear => !IsSet && ToFilterSpec() is not null;

    /// <summary>Gives the filter back its first state, which keeps everything; it stays in its list.</summary>
    public void Clear()
    {
        if (!CanClear) return;
        _clearing = true;
        try
        {
            _kind = Kinds.FirstOrDefault();
            _periodKind = PeriodKinds[0];
            (_from, _to) = (null, null);
            _condition = Conditions.FirstOrDefault()!;
            (_number, _secondNumber) = ("", "");
            // The values being loaded come checked
            _pendingSelection = null;
            (_othersChecked, _keepsMissing) = (true, false);
            Search = "";
            foreach (var value in Values) value.SetChecked(true);
            RequestValues();
        }
        finally
        {
            _clearing = false;
        }
        OnPropertyChanged(string.Empty);
        OnPropertyChanged(nameof(Condition));
        _changed();
    }

    /// <summary>A column of dates: filtered on a period rather than on a list of values.</summary>
    public bool IsPeriod => !IsSet && !IsRanking && !IsOnGroups && Field.DataType == DataType.Date;

    /// <summary>A measure or an aggregated column: the groups of the visual are kept by comparing their value with numbers.</summary>
    public bool IsOnGroups => !IsRanking && IsAggregated;

    private bool IsAggregated => Field.Kind == FieldKind.Measure || Aggregation is not null;

    public bool IsValueList => !IsSet && !IsRanking && !IsPeriod && !IsOnGroups && !IsComparison;

    /// <summary>How the column is aggregated for each group before it is compared; null when the filter keeps rows.</summary>
    public Aggregation? Aggregation => IsRanking ? null : _aggregation?.Value;

    /// <summary>For a column of a visual: filtering its rows, or its groups with an aggregation. Empty without a choice.</summary>
    public IReadOnlyList<Option<Aggregation?>> AggregationOptions { get; }

    public bool HasAggregationOptions => !IsRanking && AggregationOptions.Count > 0;

    public Option<Aggregation?>? AggregationOption
    {
        get => _aggregation;
        set
        {
            if (value is null || ReferenceEquals(value, _aggregation)) return;
            var @operator = Condition?.Value;
            _aggregation = value;
            Conditions = AvailableConditions();
            // The same comparison goes on, with the same numbers
            _condition = Conditions.FirstOrDefault(c => c.Value is { } o && o.IsComparison() && o == @operator) ?? Conditions.FirstOrDefault()!;
            RequestValues();
            OnPropertyChanged(string.Empty);
            // A list of choices that changes loses its selection: it is read again
            OnPropertyChanged(nameof(Condition));
            _changed();
        }
    }

    /// <summary>Compared with numbers (see <see cref="Condition"/>).</summary>
    public bool IsComparison => !IsRanking && Condition?.Value?.IsComparison() == true;

    /// <summary>A column of numbers or the value of a group: <see cref="Conditions"/> are offered.</summary>
    public bool HasConditions => !IsRanking && Conditions.Count > 0;

    /// <summary>How a number is filtered: on a list of values (a column), on any value (a group's), or compared.</summary>
    public IReadOnlyList<Option<FilterOperator?>> Conditions { get; private set; }

    public Option<FilterOperator?> Condition
    {
        get => _condition;
        set
        {
            if (value is null || !SetProperty(ref _condition, value)) return;
            OnPropertyChanged(nameof(IsComparison));
            OnPropertyChanged(nameof(IsValueList));
            OnPropertyChanged(nameof(ShowSecondNumber));
            RequestValues();
            OnConditionChanged();
        }
    }

    /// <summary>The number compared with, or the minimum of a range, as typed (in <see cref="EasyBILocalization.FormatCulture"/>).</summary>
    public string Number
    {
        get => _number;
        set { if (SetProperty(ref _number, value ?? "")) OnConditionChanged(); }
    }

    /// <summary>The maximum of a range, as typed.</summary>
    public string SecondNumber
    {
        get => _secondNumber;
        set { if (SetProperty(ref _secondNumber, value ?? "")) OnConditionChanged(); }
    }

    public bool ShowSecondNumber => Condition?.Value == FilterOperator.Range;

    public ObservableCollection<FilterValue> Values { get; } = [];

    /// <summary>
    /// The <see cref="Values"/> matching <see cref="Search"/>, computed once per search: the values that do not match
    /// keep their state until a value found is checked or unchecked (see <see cref="AddToFilter"/>).
    /// </summary>
    public IReadOnlyList<FilterValue> VisibleValues => _visibleValues ??= Values.Where(v => TextMatch.Matches(v.Label, _search)).ToArray();

    /// <summary>Text searched in the values (see <see cref="TextMatch"/>).</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (!SetProperty(ref _search, value ?? "")) return;
            OnPropertyChanged(nameof(IsSearching));
            OnVisibleValuesChanged();
            // The values beyond a truncated list are searched in the model
            if (IsTruncated) SearchTask = SearchModelAsync(_search);
        }
    }

    /// <summary>The values being searched in the model (tests wait for it).</summary>
    public Task SearchTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Whether the model has more values than listed (<see cref="DistinctValuesRequest.DefaultLimit"/>): a search
    /// asks the model for those containing it, and the values not listed keep the state of the filter.
    /// </summary>
    public bool IsTruncated
    {
        get => _isTruncated;
        private set => SetProperty(ref _isTruncated, value);
    }

    public bool IsSearching => _search.Trim().Length > 0;

    /// <summary>
    /// Whether every value shown is checked (true), none (false), or some (null): the "(Select all)" box, or "(Select
    /// all search results)" while searching. Setting it checks or unchecks every value shown, with one change of the
    /// filter.
    /// </summary>
    public bool? AllChecked
    {
        get
        {
            var visible = VisibleValues;
            if (visible.Count == 0) return false;
            var checkedCount = visible.Count(v => v.IsChecked);
            return checkedCount == visible.Count ? true : checkedCount == 0 ? false : null;
        }
        set
        {
            // A click on a box partly checked checks everything, as in Excel (WPF would uncheck)
            var isChecked = value == true || AllChecked is null;
            Toggle(() =>
            {
                foreach (var item in VisibleValues) item.SetChecked(isChecked);
                if (!IsSearching) _othersChecked = isChecked;
            });
        }
    }

    /// <summary>
    /// While searching, as Excel's "Add current selection to filter": when false, checking or unchecking a value found
    /// filters on the checked values found only, the others are unchecked; when true, the others keep their state.
    /// </summary>
    public bool AddToFilter
    {
        get => _addToFilter;
        set => SetProperty(ref _addToFilter, value);
    }

    /// <summary>Whether the values are many enough to need a search box (<see cref="SearchThreshold"/>).</summary>
    public bool ShowSearch => Values.Count >= SearchThreshold;

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public IReadOnlyList<Option<FilterOperator?>> PeriodKinds { get; }

    public IReadOnlyList<Option<DateGrain>> Units { get; }

    /// <summary>How the period is chosen; "any date" (null) does not filter.</summary>
    public Option<FilterOperator?> PeriodKind
    {
        get => _periodKind;
        set
        {
            if (!SetProperty(ref _periodKind, value)) return;
            OnPropertyChanged(nameof(ShowDates));
            OnPropertyChanged(nameof(ShowCount));
            OnPropertyChanged(nameof(ShowUnit));
            OnPeriodChanged();
        }
    }

    public DateTime? From
    {
        get => _from;
        set { if (SetProperty(ref _from, value)) OnPeriodChanged(); }
    }

    public DateTime? To
    {
        get => _to;
        set { if (SetProperty(ref _to, value)) OnPeriodChanged(); }
    }

    /// <summary>How many periods (last or previous ones).</summary>
    public int Count
    {
        get => _count;
        set { if (SetProperty(ref _count, Math.Max(1, value))) OnPeriodChanged(); }
    }

    public Option<DateGrain> Unit
    {
        get => _unit;
        set { if (SetProperty(ref _unit, value)) OnPeriodChanged(); }
    }

    public bool ShowDates => PeriodKind.Value == FilterOperator.Between;

    public bool ShowCount => PeriodKind.Value is FilterOperator.Last or FilterOperator.Previous;

    public bool ShowUnit => PeriodKind.Value is FilterOperator.Current or FilterOperator.Last or FilterOperator.Previous;

    public string Summary
    {
        get
        {
            if (IsSet) return Strings.Format(ExcludeSet ? Strings.FilterSetExcluded : Strings.FilterSetKept, Field.Caption);
            if (IsRanking) return RankBy is { } by ? Strings.Format(Kind!.Value == FilterOperator.Top ? Strings.FilterTopSummary : Strings.FilterBottomSummary, RankCount, by.Label) : Strings.FilterAll;
            if (IsPeriod) return ToFilterSpec() is { } period ? PeriodFilters.Describe(period) : Strings.FilterAll;
            if (IsComparison || IsOnGroups) return ToFilterSpec() is { } comparison ? NumericFilters.Describe(comparison, ComparedFormat) : Strings.FilterAll;
            if (ToFilterSpec() is not { } filter) return Strings.FilterAll;
            if (filter.Values.Count == 0) return Strings.FilterNone;
            // Captions of the loaded values, the stored texts while loading
            var labels = new Dictionary<string, string>();
            foreach (var value in Values)
                if (InvariantValue.Format(value.Value) is { } text) labels[text] = value.Label;
            // Apart from the empty text, which is another value
            var blank = Values.FirstOrDefault(v => v.Value is null)?.Label ?? "";
            // Left out for the related models: nothing to say of it here
            var said = LeavesMissing && !HasBlank ? filter.Values.Where(v => v is not null) : filter.Values;
            var listed = said.Select(v => v is null ? blank : labels.TryGetValue(v, out var label) ? label : v).ToList();
            var summary = listed.Count <= 2 ? string.Join(", ", listed) : $"{listed[0]}, {listed[1]} +{listed.Count - 2}";
            return filter.Operator == FilterOperator.NotIn ? Strings.Format(Strings.FilterExcept, summary) : summary;
        }
    }

    // A number of sales is not in the format of their amounts
    private string? ComparedFormat => Aggregation is { } used && used != Field.DefaultAggregation ? _aggregations.Describe(used)?.Format ?? Field.Format : Field.Format;

    // A column that the report computes from a formula is a measure for the user: the filter still says it is on groups
    private Aggregation? SavedAggregation => Aggregation
        ?? (IsOnGroups && _model.Metadata.Fields.FirstOrDefault(f => f.Name == Field.Name) is { Kind: FieldKind.Column } column
            ? _loadedAggregation ?? column.DefaultAggregation : null);

    /// <summary>
    /// Whether the filter also filters related models. Their rows without one of these values are blank there, which the list does
    /// not show: "all except" leaves them out, as "one of" does.
    /// </summary>
    internal bool FiltersOthers { get; init; }

    // A column of a related model also filters the rows of the visual
    private bool LeavesMissing => FiltersOthers || Field.Model is not null;

    private bool HasBlank => Values.Any(v => v.Value is null);

    public FilterSpec? ToFilterSpec()
    {
        if (Set is { } set) return new FilterSpec(Field.Name, ExcludeSet ? FilterOperator.NotIn : FilterOperator.In, [VariableReferences.Reference(set)]);
        if (IsRanking)
            return RankBy is not { } by ? null : Kind!.Value == FilterOperator.Top ? TopFilters.Top(Field.Name, RankCount, by.Value) : TopFilters.Bottom(Field.Name, RankCount, by.Value);
        if (IsPeriod)
        {
            return PeriodKind.Value switch
            {
                null => null,
                FilterOperator.Between when From is null && To is null => null,
                FilterOperator.Between => PeriodFilters.Between(Field.Name, Day(From), Day(To)),
                var relative => PeriodFilters.Relative(Field.Name, relative.Value, Unit.Value, Count),
            };
        }
        if (IsComparison)
        {
            var (first, second) = (ParseNumber(Number), ParseNumber(SecondNumber));
            return Condition.Value switch
            {
                FilterOperator.Range when first is null && second is null => null,
                FilterOperator.Range => NumericFilters.Range(Field.Name, first, second, SavedAggregation),
                var comparison => first is { } value ? NumericFilters.Compare(Field.Name, comparison!.Value, value, SavedAggregation) : null,
            };
        }
        if (IsOnGroups) return null;
        // While values are loading, keep the original filter
        if (IsLoading) return _pendingSelection is { } pending ? new FilterSpec(Field.Name, Operator, [.. pending]) : null;
        // As in Excel, every value checked does not filter; otherwise the shorter list: the values kept, or those left out
        var (kept, left) = (Values.Where(v => v.IsChecked).ToArray(), Values.Where(v => !v.IsChecked).ToArray());
        // Beyond a truncated list, the values not listed keep their state: "all except" when they are kept
        var allExcept = IsTruncated ? _othersChecked : left.Length < kept.Length;
        if (left.Length == 0 && (allExcept || !IsTruncated)) return null;
        return allExcept
            ? new FilterSpec(Field.Name, FilterOperator.NotIn,
                [.. left.Select(v => InvariantValue.Format(v.Value)), .. LeavesMissing && !_keepsMissing && !HasBlank ? new string?[] { null } : []])
            : new FilterSpec(Field.Name, FilterOperator.In, kept.Select(v => InvariantValue.Format(v.Value)).ToArray());
    }

    private static DateOnly? Day(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private static double? ParseNumber(string text) =>
        double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, EasyBILocalization.FormatCulture, out var number)
            ? number
            : null;

    private static string ShowNumber(double? number) => number?.ToString("G", EasyBILocalization.FormatCulture) ?? "";

    private void LoadComparison(FilterSpec filter)
    {
        var (first, second) = NumericFilters.Bounds(filter);
        (_number, _secondNumber) = (ShowNumber(first), ShowNumber(second));
    }

    private void OnConditionChanged()
    {
        OnPropertyChanged(nameof(Summary));
        _changed();
    }

    private void LoadPeriod(FilterSpec filter)
    {
        if (!filter.Operator.IsPeriod()) return;
        _periodKind = PeriodKinds.First(k => k.Value == filter.Operator);
        if (filter.Operator == FilterOperator.Between)
        {
            var (from, to) = PeriodFilters.Bounds(filter);
            _from = from?.ToDateTime(TimeOnly.MinValue);
            _to = to?.ToDateTime(TimeOnly.MinValue);
            return;
        }
        _count = PeriodFilters.Count(filter);
        _unit = Units.FirstOrDefault(u => u.Value == filter.Grain) ?? _unit;
    }

    private void OnPeriodChanged()
    {
        OnPropertyChanged(nameof(Summary));
        _changed();
    }

    private async Task LoadAsync(ISemanticModel model)
    {
        try
        {
            var found = await model.GetDistinctValuesAsync(new DistinctValuesRequest(Field.Name));
            IsTruncated = found.IsTruncated;
            // Without a filter, every value is checked; "one of" leaves out the others, "all except" keeps them
            _othersChecked = _pendingSelection is null || Operator == FilterOperator.NotIn;
            foreach (var value in found.Values)
                Values.Add(new FilterValue(value, ValueFormatter.Display(value), IsCheckedByFilter(value), OnValueToggled));
            // A truncated list may miss values of the filter: listed too, so that a change keeps them
            if (found.IsTruncated && _pendingSelection is { } pending)
            {
                var listed = Values.Select(v => InvariantValue.Format(v.Value)).ToHashSet();
                var type = Field.DataType switch { DataType.Number => typeof(double), DataType.Boolean => typeof(bool), _ => typeof(string) };
                // Not the missing value that "all except" leaves out for the related models
                var asked = pending.Where(t => t is not null || !LeavesMissing || Operator != FilterOperator.NotIn);
                foreach (var value in asked.Where(t => !listed.Contains(t)).Select(t => InvariantValue.Parse(t, type)))
                    Insert(new FilterValue(value, ValueFormatter.Display(value), IsCheckedByFilter(value), OnValueToggled));
            }
        }
        finally
        {
            IsLoading = false;
            _pendingSelection = null;
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(CanClear));
            OnValuesChanged();
        }
    }

    private bool IsCheckedByFilter(object? value) =>
        _pendingSelection is not { } pending || pending.Contains(InvariantValue.Format(value)) != (Operator == FilterOperator.NotIn);

    // In the order of the values, as the model gives them
    private void Insert(FilterValue item)
    {
        var index = 0;
        while (index < Values.Count && Compare(Values[index].Value, item.Value) <= 0) index++;
        Values.Insert(index, item);
    }

    private static int Compare(object? a, object? b) => (a, b) switch
    {
        (null, null) => 0,
        (null, _) => -1,
        (_, null) => 1,
        (string x, string y) => string.CompareOrdinal(x, y),
        _ when a.GetType() == b.GetType() && a is IComparable comparable => comparable.CompareTo(b),
        _ => string.CompareOrdinal(a.ToString(), b.ToString()),
    };

    // The model's values containing the longest word searched: the list keeps those matching every word
    private async Task SearchModelAsync(string search)
    {
        _searching?.Cancel();
        if (search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).FirstOrDefault() is not { } word)
            return;
        var cancellation = _searching = new CancellationTokenSource();
        try
        {
            var found = await _model.GetDistinctValuesAsync(new DistinctValuesRequest(Field.Name) { Search = word }, cancellation.Token);
            if (cancellation.IsCancellationRequested) return;
            var listed = Values.Select(v => InvariantValue.Format(v.Value)).ToHashSet();
            _merging = true;
            try
            {
                foreach (var value in found.Values.Where(v => !listed.Contains(InvariantValue.Format(v))))
                    Insert(new FilterValue(value, ValueFormatter.Display(value), _othersChecked, OnValueToggled));
            }
            finally
            {
                _merging = false;
            }
            OnValuesChanged();
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            // A newer search replaces it
        }
    }

    private void OnValuesChanged()
    {
        OnVisibleValuesChanged();
        OnPropertyChanged(nameof(ShowSearch));
    }

    private void OnVisibleValuesChanged()
    {
        _visibleValues = null;
        OnPropertyChanged(nameof(VisibleValues));
        OnPropertyChanged(nameof(AllChecked));
    }

    private void OnValueToggled()
    {
        if (_toggling) return;
        Toggle(() => { });
    }

    // Checks or unchecks values, then changes the filter once: while searching, on the values found only (AddToFilter)
    private void Toggle(Action change)
    {
        _toggling = true;
        _keepsMissing = false;
        try
        {
            change();
            if (IsSearching && !AddToFilter)
            {
                var found = VisibleValues.ToHashSet();
                foreach (var item in Values.Where(v => !found.Contains(v))) item.SetChecked(false);
                _othersChecked = false;
            }
        }
        finally
        {
            _toggling = false;
        }
        OnPropertyChanged(nameof(AllChecked));
        OnPropertyChanged(nameof(Summary));
        _changed();
    }
}

public sealed class FilterValue(object? value, string label, bool isChecked, Action toggled) : ObservableObject
{
    private bool _isChecked = isChecked;

    public object? Value { get; } = value;

    public string Label { get; } = label;

    public bool IsChecked
    {
        get => _isChecked;
        set { if (SetProperty(ref _isChecked, value)) toggled(); }
    }

    // Checked by its filter: the filter announces the change
    internal void SetChecked(bool isChecked) => SetProperty(ref _isChecked, isChecked, nameof(IsChecked));
}
