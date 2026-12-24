using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Text.Json;
using System.Windows.Input;
using EasyBI.Wpf.DragAndDrop;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

public sealed class VisualTypeOption : Option<VisualType>
{
    private bool _isAvailable = true;
    private string? _unavailableReason;
    private bool _isSelected;

    public VisualTypeOption(VisualType type, VisualTypeGroup group, Func<string> label) : base(type, label)
    {
        Group = group;
        ChooseCommand = new RelayCommand<object?>(_ => { if (IsAvailable) Choosing?.Invoke(Type); });
    }

    public VisualType Type => Value;

    public VisualTypeGroup Group { get; }

    /// <summary>False when no renderer draws this type, or a rule of the designer refuses it: it is shown greyed.</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        set => SetProperty(ref _isAvailable, value);
    }

    /// <summary>Why the type cannot be chosen (no renderer, a rule's message); null when it can.</summary>
    public string? UnavailableReason
    {
        get => _unavailableReason;
        set => SetProperty(ref _unavailableReason, value);
    }

    /// <summary>True for the type of the visual being designed.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Makes the visual of this type (when it is available) and closes the gallery.</summary>
    public ICommand ChooseCommand { get; }

    internal Action<VisualType>? Choosing { get; set; }
}

/// <summary>A group of the visual type gallery.</summary>
public sealed class VisualTypeOptionGroup(VisualTypeGroup group, IReadOnlyList<VisualTypeOption> options) : Option<VisualTypeGroup>(group, () => Caption(group))
{
    public IReadOnlyList<VisualTypeOption> Options { get; } = options;

    private static string Caption(VisualTypeGroup group) => group switch
    {
        VisualTypeGroup.Comparison => Strings.MarkGroupComparison,
        VisualTypeGroup.Trend => Strings.MarkGroupTrend,
        VisualTypeGroup.Composition => Strings.MarkGroupComposition,
        _ => Strings.MarkGroupIndicators,
    };
}

/// <summary>
/// Designer state. Every shelf change rebuilds a <see cref="VisualDefinition"/>,
/// the only object passed to the preview (and saved). As the shelves' <see cref="IDropHandler"/>, it accepts fields
/// from the field lists and chips moved within or between shelves.
/// </summary>
public sealed partial class DesignerContext : ObservableObject, IDropHandler
{
    private ISemanticModel? _selectedModel;
    private string _title = "";
    private VisualType _selectedType = VisualType.Bar;
    private VisualDefinition? _visual;
    private string _visualId = NewId();
    private bool _suspended;
    private bool _hasVisual = true;

    private int? _top;
    private string? _topVariable;
    private GaugeSettings? _gauge;
    private TooltipSettings _tooltip = new();
    private ChartLegend _legendPosition;
    private AxisScale _axisScale;
    private string? _sortSummary;
    private object? _selectedItem;
    private bool _isTypeGalleryOpen;
    private object? _draggedItem;
    private string? _refusal;

    // History of the visual (undo/redo): the states before and after the current one, recorded at each change
    private readonly List<VisualDefinition> _undo = [];
    private readonly List<VisualDefinition> _redo = [];
    private VisualDefinition? _current;
    private string? _currentJson;
    private int _historyHold;
    private PropertiesShape? _propertiesShape;
    private readonly Dictionary<string, bool> _expandedSections = [];

    // Visual settings the designer does not edit (yet): kept as-is when editing
    private IReadOnlyDictionary<string, string>? _extensions;
    private bool _isLocked;
    private bool _isLoaded; // it was given, rather than started here
    private IReadOnlyList<FilterSpec> _hiddenFilters = [];

    public DesignerContext(EasyBIContext context)
    {
        Context = context;
        OfferTypes();
        _selectedType = NewType;
        SyncSelectedType();
        Models = context.Models.Select(m => new Option<ISemanticModel>(m, () => m.Metadata.Caption)).ToArray();
        AddFilterCommand = new RelayCommand<UIElement>(OpenFilterMenu, _ => !_isLocked);
        ClearFilterCommand = new RelayCommand<FilterItem>(filter => filter.Clear());
        RemoveCommand = new RelayCommand<object>(Remove, item => item is not null && RemoveRefusal(item) is null);
        SelectCommand = new RelayCommand<object?>(item => SelectedItem = item);
        UndoCommand = new RelayCommand(Undo, () => CanUndo);
        RedoCommand = new RelayCommand(Redo, () => CanRedo);
        AddFieldCommand = new RelayCommand<object?>(item => { if (item is FieldDescriptor or ModelField or ModelHierarchy) Add(item); });
        // Weak: a designer (a dialog's) may be shorter-lived than the shared context
        WeakEventManager<EasyBIContext, EventArgs>.AddHandler(context, nameof(EasyBIContext.Changed), OnContextChanged);
        WeakEventManager<EasyBIContext, EventArgs>.AddHandler(context, nameof(EasyBIContext.EditorChanged), OnEditorChanged);
        WeakEventManager<MeasureContext, EventArgs>.AddHandler(context.Measures, nameof(MeasureContext.Changed), OnMeasuresChanged);
        WeakEventManager<ComparisonContext, EventArgs>.AddHandler(context.Comparisons, nameof(ComparisonContext.Changed), OnComparisonsChanged);
        WeakEventManager<HierarchyContext, EventArgs>.AddHandler(context.Hierarchies, nameof(HierarchyContext.Changed), OnHierarchiesChanged);
        WeakEventManager<ColumnContext, EventArgs>.AddHandler(context.Columns, nameof(ColumnContext.Changed), OnColumnsChanged);
        PropertyChangedEventManager.AddHandler(LocalizedStrings.EasyBI, OnLanguageChanged, string.Empty);
        foreach (var chips in new[] { Axis, Legend, X, Values, Size, TooltipValues }) chips.CollectionChanged += OnChipsChanged;
        AxisWell = new ShelfWell(this, Shelf.Axis, Axis);
        LegendWell = new ShelfWell(this, Shelf.Legend, Legend);
        XWell = new ShelfWell(this, Shelf.X, X);
        ValuesWell = new ShelfWell(this, Shelf.Values, Values);
        SizeWell = new ShelfWell(this, Shelf.Size, Size);
        TooltipWell = new ShelfWell(this, Shelf.Tooltip, TooltipValues);
        FiltersWell = new ShelfWell(this, Shelf.Filters, Filters);
        Filters.CollectionChanged += (_, e) =>
        {
            foreach (var filter in e.NewItems?.OfType<FilterItem>() ?? []) filter.Selecting = item => SelectedItem = item;
        };
        Rules.CollectionChanged += (_, _) => RefreshAvailability();
        RefreshAvailability();
        SelectedModel = context.Models.FirstOrDefault();
    }

    // The types of the gallery: those the application offers (EasyBIContext.Editor)
    private void OfferTypes()
    {
        TypeOptions = [.. Context.Editor.Offered(Context.VisualTypes).Select(OptionOf)];
        TypeGroups = TypeOptions.GroupBy(o => o.Group).Select(g => new VisualTypeOptionGroup(g.Key, g.ToArray())).ToArray();
        foreach (var option in TypeOptions) option.Choosing = type =>
        {
            SelectedType = type;
            IsTypeGalleryOpen = false;
            // Picking the type it already has says nothing to a visual, but may start a new one
            if (SelectedType == type) TypeChosen?.Invoke(this, EventArgs.Empty);
        };
    }

    private static VisualTypeOption OptionOf(VisualTypeDefinition definition) =>
        new(definition.Type, definition.Group ?? VisualTypeGroup.Comparison, definition.Caption.ToString);

    /// <summary>The type of a new visual: bars, unless they are not offered.</summary>
    internal VisualType NewType => TypeOptions.Any(o => o.Type == VisualType.Bar) ? VisualType.Bar : TypeOptions.FirstOrDefault()?.Type ?? VisualType.Bar;

    private void OnEditorChanged(object? sender, EventArgs e)
    {
        OfferTypes();
        OnPropertyChanged(nameof(TypeOptions));
        OnPropertyChanged(nameof(TypeGroups));
        // A visual not made yet has no type to keep; one that exists stays as it is, even empty
        var isNew = !_isLoaded && (KeepsHistory || !HasVisual);
        if (isNew && !HasFields && Title.Length == 0 && !Context.Editor.VisualTypes.Includes(_selectedType)) Start(NewType);
        else SyncSelectedType();
        RefreshAvailability();
    }

    private void OnContextChanged(object? sender, EventArgs e)
    {
        RefreshAvailability();
        RefreshRendererOptions(); // another renderer may draw the visual
        SyncProperties();
    }

    public EasyBIContext Context { get; }

    /// <summary>
    /// The rules every change of the visual must pass, whatever the action of the end user (a type picked, a field
    /// dropped, a property edited...): each returns null to accept the change, or the message telling why it is refused.
    /// The first refusal wins: the visual stays as it was and <see cref="Refusal"/> shows the message. What a rule
    /// would refuse is shown unavailable beforehand (the types of the gallery, the wells while a field is dragged, the
    /// remove buttons). Those of the application's configuration (<see cref="EasyBIContext.Editor"/>) come before them. A rule is called to try changes: it must be quick and have no side effect.
    /// <see cref="Load"/>, <see cref="Clear"/>, <see cref="Undo"/> and <see cref="Redo"/> do not go through the rules.
    /// </summary>
    public ObservableCollection<Func<VisualChange, string?>> Rules { get; } = [];

    /// <summary>
    /// Whether there is a visual to change (the default). False while none is selected on the page of a <see cref="Editor.ReportEditor"/>: the panes
    /// then only offer to start a new one, with a type or a field.
    /// </summary>
    public bool HasVisual
    {
        get => _hasVisual;
        set => SetProperty(ref _hasVisual, value);
    }

    /// <summary>Raised once a change of the visual is complete, unlike the changes of <see cref="Visual"/>, which loading one goes through.</summary>
    internal event EventHandler? Edited;

    /// <summary>Raised when the user picks a type, even the current one.</summary>
    internal event EventHandler? TypeChosen;

    /// <summary>Whether changes can be undone here; false when whoever shows the visual has its own history (a page).</summary>
    internal bool KeepsHistory { get; set; } = true;

    /// <summary>Whether the wells hold something: without it, the visual shows nothing yet.</summary>
    internal bool HasFields => ShownChips.Any() || TooltipValues.Count > 0 || Filters.Count > 0 || _hiddenFilters.Count > 0;

    /// <summary>The message of the last change a rule refused, or why the visual cannot be changed at all; null once a change is accepted.</summary>
    public string? Refusal
    {
        get => _refusal ?? EditorRules.LockRefusal(Visual);
        private set => SetProperty(ref _refusal, value);
    }

    public IReadOnlyList<Option<ISemanticModel>> Models { get; }

    /// <summary>The visual types to choose from, in their order: those the application offers (<see cref="EditorConfiguration.VisualTypes"/>).</summary>
    public IReadOnlyList<VisualTypeOption> TypeOptions { get; private set; } = [];

    /// <summary>The <see cref="TypeOptions"/> by group, as the visual type gallery shows them.</summary>
    public IReadOnlyList<VisualTypeOptionGroup> TypeGroups { get; private set; } = [];

    /// <summary>The option of the <see cref="SelectedType"/> (shown on the button opening the gallery).</summary>
    public VisualTypeOption SelectedTypeOption => TypeOptions.FirstOrDefault(o => o.Type == _selectedType) ?? OptionOf(Context.VisualTypes.Get(_selectedType));

    /// <summary>Whether the visual type gallery is open.</summary>
    public bool IsTypeGalleryOpen
    {
        get => _isTypeGalleryOpen;
        set => SetProperty(ref _isTypeGalleryOpen, value);
    }

    public ObservableCollection<ShelfItem> Axis { get; } = [];

    public ObservableCollection<ShelfItem> Legend { get; } = [];

    public ObservableCollection<ShelfItem> Values { get; } = [];

    /// <summary>The measure placing the points of a scatter chart horizontally: one at most (<see cref="VisualDefinition.X"/>).</summary>
    public ObservableCollection<ShelfItem> X { get; } = [];

    /// <summary>The measure giving the size of the points of a scatter chart: one at most (<see cref="VisualDefinition.Size"/>).</summary>
    public ObservableCollection<ShelfItem> Size { get; } = [];

    // The fields the visual shows: it can be sorted on any of them
    private IEnumerable<ShelfItem> ShownChips => [.. Axis, .. Legend, .. X, .. Values, .. Size];

    /// <summary>The measures shown in the tooltips of a chart, besides its values.</summary>
    public ObservableCollection<ShelfItem> TooltipValues { get; } = [];

    public ObservableCollection<FilterItem> Filters { get; } = [];

    /// <summary>The wells as the visual type sees them (names, use, hints, see <see cref="ShelfWell"/>).</summary>
    public ShelfWell AxisWell { get; }

    public ShelfWell LegendWell { get; }

    public ShelfWell XWell { get; }

    public ShelfWell ValuesWell { get; }

    public ShelfWell SizeWell { get; }

    public ShelfWell TooltipWell { get; }

    public ShelfWell FiltersWell { get; }

    private IEnumerable<ShelfWell> Wells => [AxisWell, LegendWell, XWell, ValuesWell, SizeWell, TooltipWell, FiltersWell];

    /// <summary>
    /// The item being dragged (a field or a chip), set by the designer's view while a drag is in progress: each well
    /// tells whether it accepts it (<see cref="ShelfWell.IsDropAllowed"/>).
    /// </summary>
    public object? DraggedItem
    {
        get => _draggedItem;
        set
        {
            if (!SetProperty(ref _draggedItem, value)) return;
            foreach (var well in Wells) well.IsDropAllowed = value is null ? null : CanDrop(value, well.Kind);
        }
    }

    /// <summary>Options of the renderer that draws the visual (<see cref="RendererCapabilities.Options"/>) that apply to it.</summary>
    public ObservableCollection<RendererOptionSetting> RendererOptions { get; } = [];

    public bool HasRendererOptions => RendererOptions.Count > 0;

    public ICommand RemoveCommand { get; }

    /// <summary>Opens the menu of the fields to filter the visual on, under an element (the parameter).</summary>
    public ICommand AddFilterCommand { get; }

    /// <summary>Clears a filter (the parameter, a <see cref="FilterItem"/>), which stays in the list.</summary>
    public ICommand ClearFilterCommand { get; }

    /// <summary>Puts the visual back as it was before the last change (Ctrl+Z).</summary>
    public ICommand UndoCommand { get; }

    /// <summary>Makes again the change <see cref="UndoCommand"/> undid (Ctrl+Y).</summary>
    public ICommand RedoCommand { get; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>How many changes can be undone (100 by default).</summary>
    public int MaxHistory { get; set; } = 100;

    /// <summary>Selects a chip (the parameter; null selects the visual itself), whose settings the properties panel shows.</summary>
    public ICommand SelectCommand { get; }

    /// <summary>
    /// The selected chip (a <see cref="ShelfItem"/> or a <see cref="FilterItem"/>), or null when the
    /// visual itself is: the properties panel shows its settings (<see cref="Properties"/>).
    /// </summary>
    public object? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (value is not null && !Contains(value)) value = null;
            if (Equals(_selectedItem, value)) return;
            SetSelected(_selectedItem, false);
            _selectedItem = value;
            SetSelected(value, true);
            OnPropertyChanged();
            SyncProperties();
        }
    }

    /// <summary>The sections of the properties panel for the <see cref="SelectedItem"/> (see <see cref="PropertiesBuilding"/>).</summary>
    public ObservableCollection<DesignerPropertySection> Properties { get; } = [];

    /// <summary>
    /// Raised when the properties panel gets its sections (another selection, other renderer options), to change them:
    /// add sections of the application, add or remove properties.
    /// </summary>
    public event EventHandler<DesignerPropertiesEventArgs>? PropertiesBuilding;

    /// <summary>Adds a field (or a <see cref="ModelField"/> of the selected model) to its default shelf (see <see cref="AddToDefaultShelf"/>), a <see cref="ModelHierarchy"/> to the axis; bound to a double-click.</summary>
    public ICommand AddFieldCommand { get; }

    // The selected model with the fields of those related to it
    private ISemanticModel? Model => _selectedModel is { } model ? Context.WithRelated(model) : null;

    /// <summary>
    /// What the user can drop on the shelves: the columns and the measures of the selected model, then of those related to it, as
    /// the report redefines them.
    /// </summary>
    public IEnumerable<FieldDescriptor> Fields => Model is { } model ? Context.FieldsOf(model) : [];

    public IEnumerable<FieldDescriptor> Columns => Fields.Where(f => f.Kind == FieldKind.Column);

    public IEnumerable<FieldDescriptor> Measures => Fields.Where(f => f.Kind == FieldKind.Measure);

    public ISemanticModel? SelectedModel
    {
        get => _selectedModel;
        set
        {
            if (!SetProperty(ref _selectedModel, value)) return;
            OnPropertyChanged(nameof(Fields));
            OnPropertyChanged(nameof(Columns));
            OnPropertyChanged(nameof(Measures));
            // Without fields, the visual keeps what it is: the user only says where its fields will come from
            if (_visual is null || HasFields)
            {
                // Loading a state of the history, of another model, keeps the others
                ClearCore();
                if (_historyHold == 0) ResetHistory();
            }
            else Rebuild();
        }
    }

    public string Title
    {
        get => _title;
        set { if (SetProperty(ref _title, value)) Rebuild(); }
    }

    public VisualType SelectedType
    {
        get => _selectedType;
        set
        {
            if (!SetProperty(ref _selectedType, value)) return;
            SyncSelectedType();
            Rebuild();
        }
    }

    private ShelfWell WellOf(Shelf shelf) => shelf switch
    {
        Shelf.Axis => AxisWell,
        Shelf.Legend => LegendWell,
        Shelf.X => XWell,
        Shelf.Values => ValuesWell,
        Shelf.Size => SizeWell,
        Shelf.Tooltip => TooltipWell,
        _ => FiltersWell,
    };

    /// <summary>Shows only the first rows of the result (after sorting); null or less than 1 shows them all.</summary>
    public int? Top
    {
        get => _top;
        set { if (SetProperty(ref _top, value is > 0 ? value : null)) Rebuild(); }
    }

    /// <summary>A number variable of the report giving <see cref="Top"/>; null for <see cref="Top"/> itself.</summary>
    public string? TopVariable
    {
        get => _topVariable;
        set { if (SetProperty(ref _topVariable, value)) Rebuild(); }
    }

    /// <summary>The number variables that can give <see cref="Top"/>, after "a number".</summary>
    private IReadOnlyList<Option<string?>> TopVariableOptions() =>
    [
        new(null, () => Strings.TopFixed),
        .. Context.Variables.Values.Where(v => VariableFormula.Definition(v).DataType == DataType.Number).Select(v => new Option<string?>(v.Name, () => v.Name)),
    ];

    /// <summary>The minimum of a gauge; null: 0.</summary>
    public double? GaugeMinimum
    {
        get => _gauge?.Minimum;
        set => SetGauge((_gauge ?? new()) with { Minimum = value });
    }

    /// <summary>The maximum of a gauge; null: a round number above the value and the target.</summary>
    public double? GaugeMaximum
    {
        get => _gauge?.Maximum;
        set => SetGauge((_gauge ?? new()) with { Maximum = value });
    }

    /// <summary>The target marked on a gauge; null: none.</summary>
    public double? GaugeTarget
    {
        get => _gauge?.Target;
        set => SetGauge((_gauge ?? new()) with { Target = value });
    }

    /// <summary>Where the legend of a chart goes (cartesian charts, pies and donuts).</summary>
    public ChartLegend LegendPosition
    {
        get => _legendPosition;
        set
        {
            if (SetProperty(ref _legendPosition, value)) Rebuild();
        }
    }

    public static IReadOnlyList<Option<ChartLegend>> LegendPositionOptions { get; } =
    [
        new(ChartLegend.Auto, () => Strings.LegendAuto),
        new(ChartLegend.Right, () => Strings.LegendRight),
        new(ChartLegend.Bottom, () => Strings.LegendBottom),
        new(ChartLegend.Top, () => Strings.LegendTop),
        new(ChartLegend.Left, () => Strings.LegendLeft),
        new(ChartLegend.Hidden, () => Strings.LegendHidden),
    ];

    /// <summary>Whether the horizontal axis places categories or follows a scale of dates or numbers (see <see cref="VisualDefinition.AxisScale"/>).</summary>
    public AxisScale AxisScale
    {
        get => _axisScale;
        set
        {
            if (SetProperty(ref _axisScale, value)) Rebuild();
        }
    }

    public static IReadOnlyList<Option<AxisScale>> AxisScaleOptions { get; } =
    [
        new(AxisScale.Auto, () => Strings.AxisScaleAuto),
        new(AxisScale.Categories, () => Strings.AxisScaleCategories),
        new(AxisScale.Continuous, () => Strings.AxisScaleContinuous),
    ];

    // Only a single dimension of dates or numbers makes a scale
    private bool HasAxisScale() => SelectedType.IsCartesian() && X.Count == 0
        && Axis is [{ Set: null, Field.DataType: DataType.Date or DataType.Number }];

    /// <summary>Whether the chart shows tooltips.</summary>
    public bool ShowTooltips
    {
        get => !_tooltip.IsHidden;
        set => SetTooltip(_tooltip with { IsHidden = !value });
    }

    /// <summary>Whether tooltips show the category (their title).</summary>
    public bool TooltipShowsCategory
    {
        get => !_tooltip.HideCategory;
        set => SetTooltip(_tooltip with { HideCategory = !value });
    }

    /// <summary>Whether tooltips show the names of the series.</summary>
    public bool TooltipShowsSeries
    {
        get => !_tooltip.HideSeries;
        set => SetTooltip(_tooltip with { HideSeries = !value });
    }

    /// <summary>Whether tooltips show each value's share of its series' total.</summary>
    public bool TooltipShowsPercent
    {
        get => _tooltip.ShowPercent;
        set => SetTooltip(_tooltip with { ShowPercent = value });
    }

    /// <summary>A text replacing the tooltip's content, with fields between braces ({category}, {value}...); empty for none.</summary>
    public string TooltipTemplate
    {
        get => _tooltip.Template ?? "";
        set => SetTooltip(_tooltip with { Template = string.IsNullOrWhiteSpace(value) ? null : value });
    }

    /// <summary>The fields a tooltip text can use: the category, the hovered series and value, and the measures' captions.</summary>
    public IReadOnlyList<string> TooltipFields =>
        ["category", "series", "value", "percent", .. Values.Concat(X).Concat(Size).Concat(TooltipValues).Select(c => c.Caption).Distinct()];

    private void SetTooltip(TooltipSettings tooltip)
    {
        _tooltip = tooltip;
        OnPropertyChanged(nameof(ShowTooltips));
        OnPropertyChanged(nameof(TooltipShowsCategory));
        OnPropertyChanged(nameof(TooltipShowsSeries));
        OnPropertyChanged(nameof(TooltipShowsPercent));
        OnPropertyChanged(nameof(TooltipTemplate));
        Rebuild();
    }

    private void SetGauge(GaugeSettings gauge)
    {
        _gauge = gauge is { Minimum: null, Maximum: null, Target: null } ? null : gauge;
        OnPropertyChanged(nameof(GaugeMinimum));
        OnPropertyChanged(nameof(GaugeMaximum));
        OnPropertyChanged(nameof(GaugeTarget));
        Rebuild();
    }

    /// <summary>The active sort in words ("Amount, descending"), or null when the visual is not sorted.</summary>
    public string? SortSummary
    {
        get => _sortSummary;
        private set => SetProperty(ref _sortSummary, value);
    }

    /// <summary>The current visual, or null while no model is selected.</summary>
    public VisualDefinition? Visual
    {
        get => _visual;
        private set => SetProperty(ref _visual, value);
    }

    public bool CanDrop(FieldDescriptor field, Shelf shelf) => Accepts(field, shelf) && DropRefusal(field, shelf) is null;

    // What the wells take, before the rules
    private bool Accepts(FieldDescriptor field, Shelf shelf) => ShelfWell.IsUsedBy(shelf, SelectedType, Context.VisualTypes) && shelf switch
    {
        // Any field has a value: a column is aggregated
        Shelf.Values => Values.Count < Limit(shelf),
        // One value: a new one replaces it
        Shelf.X or Shelf.Size => true,
        Shelf.Tooltip => TooltipValues.All(t => t.Field.Name != field.Name),
        Shelf.Axis => field.Kind == FieldKind.Column && Axis.Count < Limit(shelf) && Axis.All(a => a.Field.Name != field.Name),
        Shelf.Legend => field.Kind == FieldKind.Column,
        // A measure or an aggregated column filters the visual's groups by comparing its value
        Shelf.Filters => Filters.All(f => f.Field.Name != field.Name),
        _ => false,
    };

    public void Drop(FieldDescriptor field, Shelf shelf) => Drop((object)field, shelf);

    /// <summary>
    /// Whether <paramref name="item"/> can be dropped on <paramref name="shelf"/>: a field (a <see cref="FieldDescriptor"/>,
    /// or a <see cref="ModelField"/> of the selected model, see <see cref="CanDrop(FieldDescriptor, Shelf)"/>), a chip
    /// moved within its shelf or to another one that takes its field.
    /// </summary>
    public bool CanDrop(object item, Shelf shelf) => OverModelOf(item, () => Accepts(item, shelf) && DropRefusal(item, shelf) is null);

    /// <summary>
    /// The model that <paramref name="item"/> brings to a visual without fields, when its own cannot show it; null when it stays with its own.
    /// </summary>
    private ISemanticModel? NewModelFor(object? item)
    {
        if (HasFields) return null;
        var (model, isKnown) = item switch
        {
            ModelField { IsBroken: false } field => (field.Model, Unwrap(field) is not null),
            ModelHierarchy { IsBroken: false } hierarchy => (hierarchy.Model, Unwrap(hierarchy) is not null),
            VariableItem { IsSet: true } set => (Context.Models.FirstOrDefault(m => m.Metadata.Name == set.Variable.Model), SetField(set) is not null),
            _ => (null, true),
        };
        return !isKnown && model is not null && Context.Models.Contains(model) ? model : null;
    }

    // Asks a question about an item as if the visual already had the model it brings: nothing changes
    private T OverModelOf<T>(object? item, Func<T> ask)
    {
        if (NewModelFor(item) is not { } model) return ask();
        var own = _selectedModel;
        _selectedModel = model;
        try
        {
            return ask();
        }
        finally
        {
            _selectedModel = own;
        }
    }

    private bool Accepts(object item, Shelf shelf) => ShelfWell.IsUsedBy(shelf, SelectedType, Context.VisualTypes) && Unwrap(item) switch
    {
        FieldDescriptor field => Accepts(field, shelf),
        // A chip of another designer (or already removed) is not ours to move
        ShelfItem chip when !Collection(chip.Shelf).Contains(chip) => false,
        ShelfItem chip when chip.Shelf == shelf => true,
        ShelfItem chip => (chip.Shelf, shelf) switch
        {
            (Shelf.Legend, Shelf.Axis) => Accepts(chip.Field, Shelf.Axis),
            (Shelf.Axis, Shelf.Legend) => true,
            (Shelf.X or Shelf.Size, Shelf.Values) => Accepts(chip.Field, Shelf.Values),
            (Shelf.Values or Shelf.X or Shelf.Size, Shelf.X or Shelf.Size) => true,
            // A column goes from what is grouped by to what is aggregated and back; a set only groups
            (Shelf.Axis or Shelf.Legend, Shelf.Values or Shelf.X or Shelf.Size) => chip.Set is null && Accepts(chip.Field, shelf),
            (Shelf.Values or Shelf.X or Shelf.Size, Shelf.Axis or Shelf.Legend) => Accepts(chip.Field, shelf),
            _ => false,
        },
        FilterItem filter => shelf == Shelf.Filters && Filters.Contains(filter),
        // Explored on the axis, one at a time
        HierarchyDescriptor hierarchy => shelf == Shelf.Axis && Axis.Count < Limit(shelf)
            && Axis.All(a => !a.IsExplored && a.Field.Name != hierarchy.Levels[0].Field),
        // A set: like its column, once per well
        VariableItem set => SetField(set) is not null && shelf switch
        {
            Shelf.Axis => Axis.Count < Limit(shelf) && Axis.All(a => a.Set != set.Variable.Name),
            Shelf.Legend => true,
            Shelf.Filters => Filters.All(f => f.Set != set.Variable.Name),
            _ => false,
        },
        _ => false,
    };

    /// <summary>
    /// Drops <paramref name="item"/> on <paramref name="shelf"/> before the item at <paramref name="index"/>
    /// (appended past the end). A chip moved to another shelf keeps its settings; Legend, X and Size hold one field.
    /// </summary>
    public void Drop(object item, Shelf shelf, int index = int.MaxValue)
    {
        if (_selectedModel is null || !CanDrop(item, shelf)) return;
        if (NewModelFor(item) is { } model)
        {
            // One change with the field
            _suspended = true;
            SelectedModel = model;
            _suspended = false;
        }
        item = Unwrap(item)!;
        switch (item)
        {
            case FieldDescriptor field when shelf == Shelf.Filters:
                Insert(Filters, index, new FilterItem(field, Model!, Rebuild,
                    aggregation: field.Kind == FieldKind.Column ? field.DefaultAggregation : null, aggregations: Context.Aggregations, rankings: RankingsOf(Model!)) { IsExpanded = true });
                break;
            case VariableItem set when shelf == Shelf.Filters:
                Insert(Filters, index, new FilterItem(SetField(set)!, Model!, Rebuild, set: set.Variable.Name) { IsExpanded = true });
                break;
            case VariableItem set:
                Insert(Collection(shelf), index, new ShelfItem(SetField(set)!, shelf, Rebuild) { Set = set.Variable.Name });
                break;
            case FieldDescriptor field:
                Insert(Collection(shelf), index, DroppedChip(field, shelf, Rebuild));
                break;
            case HierarchyDescriptor hierarchy:
                Insert(Collection(shelf), index, NewChip(hierarchy, Rebuild));
                break;
            case ShelfItem chip when chip.Shelf == shelf:
                Move(Collection(shelf), chip, index);
                break;
            case ShelfItem chip:
                Collection(chip.Shelf).Remove(chip);
                Insert(Collection(shelf), index, Moved(chip, shelf));
                break;
            case FilterItem filter:
                Move(Filters, filter, index);
                break;
        }
        Rebuild();
    }

    private ShelfItem NewChip(FieldDescriptor field, Shelf shelf, Action changed)
    {
        var chip = new ShelfItem(field, shelf, changed) { Hierarchies = HierarchiesOf(Model!), ReportHierarchy = ReportHierarchyOf(Model!) };
        chip.LoadAggregation(DefaultAggregationOf(Model!, field.Name));
        return chip;
    }

    // A date on the axis brings its hierarchy, unless the axis already has one to explore
    private ShelfItem DroppedChip(FieldDescriptor field, Shelf shelf, Action changed) =>
        shelf == Shelf.Axis && Axis.All(a => !a.IsExplored) && Drilling.OfDate(Context.MetadataOf(Model!), field.Name) is { } hierarchy
            ? NewChip(hierarchy, changed)
            : NewChip(field, shelf, changed);

    private ShelfItem NewChip(HierarchyDescriptor hierarchy, Action changed)
    {
        // Not a change yet: the visual changes once the chip is on its shelf
        var suspended = _suspended;
        _suspended = true;
        var chip = NewChip(ColumnOf(Model!, hierarchy.Levels[0].Field), Shelf.Axis, changed);
        chip.Grain = hierarchy.Levels[0].Grain;
        chip.LoadHierarchy(hierarchy.Name);
        _suspended = suspended;
        return chip;
    }

    private IReadOnlyList<HierarchyDescriptor> HierarchiesOf(ISemanticModel model) => Drilling.HierarchiesOf(Context.MetadataOf(model));

    private Func<string, ReportHierarchy?> ReportHierarchyOf(ISemanticModel model) => name => Context.Hierarchies.Find(model.Metadata.Name, name);

    private void OnHierarchiesChanged(object? sender, EventArgs e)
    {
        if (_selectedModel is not { } model) return;
        var hierarchies = HierarchiesOf(model);
        foreach (var chip in Axis.ToArray()) chip.Hierarchies = hierarchies;
        // The choices of the selected chip
        _propertiesShape = null;
        SyncProperties();
    }

    // The model's, even when the report computes the column from a formula: it names the value if the visual also groups by the column
    private static Aggregation DefaultAggregationOf(ISemanticModel model, string field) =>
        model.Metadata.Fields.FirstOrDefault(f => f.Name == field)?.DefaultAggregation ?? Aggregation.Count;

    // The chip of the same field on another shelf, with its settings
    private ShelfItem Moved(ShelfItem chip, Shelf shelf)
    {
        // Not a change yet: the visual changes once the chip is on its shelf
        var suspended = _suspended;
        _suspended = true;
        // Aggregated instead of grouped by, a column is the value the report makes of it
        var field = chip.IsGroup && IsValueShelf(shelf) ? Context.GetField(Model!, chip.Field.Name) : chip.Field;
        var moved = NewChip(field, shelf, Rebuild);
        moved.SortDirection = chip.SortDirection;
        // Its name for the visual goes with it
        moved.LoadCaption(chip.VisualCaption);
        // The settings of what is grouped by mean nothing to what is aggregated
        if (chip.IsGroup && moved.IsGroup)
        {
            moved.Grain = chip.Grain;
            moved.Labels = chip.Labels;
            moved.Set = chip.Set;
        }
        else if (!chip.IsGroup && !moved.IsGroup)
        {
            moved.Aggregation = chip.Aggregation;
            moved.SeriesType = chip.SeriesType;
            moved.SecondaryAxis = chip.SecondaryAxis;
            moved.Time = chip.Time;
            moved.Favorable = chip.Favorable;
            moved.ShowAs = chip.ShowAs;
            moved.LoadFormat(chip.ToMeasureRef().Format);
        }
        _suspended = suspended;
        return moved;
    }

    DragDropEffects IDropHandler.DragOver(DropInfo drop) =>
        drop.Key is Shelf shelf && drop.Item is { } item && CanDrop(item, shelf)
            ? item is ShelfItem or FilterItem ? DragDropEffects.Move : DragDropEffects.Copy
            : DragDropEffects.None;

    // The set a filter keeps or leaves out (a set dropped on Filters): "one of" or "none of" its values
    private string? SetFilter(FilterSpec filter) =>
        filter is { Operator: FilterOperator.In or FilterOperator.NotIn, Values: [var value] } && VariableReferences.NameOf(value) is { } name
        && Context.Variables.Definition(name) is SetDefinition { } set && FieldOfSet(Context.Variables.Find(name)!, set) == filter.Field
            ? name
            : null;

    // The column of a set of the selected model or of a related one, null for another variable
    private FieldDescriptor? SetField(VariableItem item) =>
        VariableFormula.Definition(item.Variable) is SetDefinition set && FieldOfSet(item.Variable, set) is var name
            ? Model?.Metadata.Fields.FirstOrDefault(f => f.Name == name && f.Kind == FieldKind.Column)
            : null;

    private string FieldOfSet(ReportVariable variable, SetDefinition set) =>
        variable.Model == _selectedModel?.Metadata.Name ? set.Field : RelatedSemanticModel.NameOf(variable.Model, set.Field);

    void IDropHandler.Drop(DropInfo drop)
    {
        if (drop.Key is Shelf shelf && drop.Item is { } item) Drop(item, shelf, drop.Index);
    }

    string? IDropHandler.RefusalReason(DropInfo drop) =>
        drop.Key is Shelf shelf && drop.Item is { } item ? RefusalReason(item, shelf) : null;

    /// <summary>
    /// Why <paramref name="item"/> cannot be dropped on <paramref name="shelf"/>, in words for the end user; null when it
    /// can, or when there is nothing useful to say (see <see cref="CanDrop(object, Shelf)"/>).
    /// </summary>
    public string? RefusalReason(object item, Shelf shelf) => OverModelOf(item, () => ReasonFor(item, shelf));

    private string? ReasonFor(object item, Shelf shelf)
    {
        if (Accepts(item, shelf)) return DropRefusal(item, shelf);
        if (!ShelfWell.IsUsedBy(shelf, SelectedType, Context.VisualTypes)) return Strings.Format(Strings.DropNotUsed, WellOf(shelf).Label);
        if (item is ModelField { IsBroken: true } gone) return gone.Hint;
        if (item is ModelField field && Unwrap(field) is null)
            return Strings.Format(Strings.DropOtherModel, field.Caption, field.Model.Metadata.Caption);
        if (item is ModelHierarchy { IsBroken: true } broken && broken.Model == _selectedModel) return broken.Hint;
        if (item is ModelHierarchy other && Unwrap(other) is null)
            return Strings.Format(Strings.DropOtherModel, other.Caption, other.Model.Metadata.Caption);
        return Unwrap(item) switch
        {
            FieldDescriptor descriptor => FieldRefusal(descriptor, shelf),
            HierarchyDescriptor hierarchy when shelf != Shelf.Axis => Strings.Format(Strings.DropHierarchyOnAxis, hierarchy.Caption, ShelfName(Shelf.Axis)),
            HierarchyDescriptor when Axis.Any(a => a.IsExplored) => Strings.Format(Strings.DropSingleHierarchy, ShelfName(shelf)),
            HierarchyDescriptor hierarchy when Axis.FirstOrDefault(a => a.Field.Name == hierarchy.Levels[0].Field) is { } level =>
                Strings.Format(Strings.DropAlreadyThere, level.Caption, ShelfName(shelf)),
            HierarchyDescriptor => WellFull(shelf),
            ShelfItem { Set: not null } set when IsValueShelf(shelf) => Strings.Format(Strings.DropSetGroups, set.Caption, ShelfName(shelf)),
            ShelfItem chip when Collection(chip.Shelf).Contains(chip) => FieldRefusal(chip.Field, shelf)
                ?? (shelf == Shelf.Filters ? Strings.Format(Strings.DropFilterFromList, chip.Caption) : null),
            FilterItem => Strings.DropFilterStays,
            VariableItem { IsSet: false } value => Strings.Format(Strings.DropVariableValue, value.Variable.Name),
            VariableItem set when set.Variable.Model != _selectedModel?.Metadata.Name && SetField(set) is null => Strings.DropSetOtherModel,
            VariableItem set when IsValueShelf(shelf) => Strings.Format(Strings.DropSetGroups, set.Caption, ShelfName(shelf)),
            VariableItem set => Strings.Format(Strings.DropAlreadyThere, set.Caption, ShelfName(shelf)),
            _ => null,
        };
    }

    private static bool IsValueShelf(Shelf shelf) => shelf is Shelf.X or Shelf.Values or Shelf.Size or Shelf.Tooltip;

    private string? FieldRefusal(FieldDescriptor field, Shelf shelf)
    {
        if (IsValueShelf(shelf))
            return shelf == Shelf.Tooltip && TooltipValues.Any(t => t.Field.Name == field.Name) ? Strings.Format(Strings.DropAlreadyThere, field.Caption, ShelfName(shelf))
                : shelf == Shelf.Values && Values.Count >= Limit(shelf) ? WellFull(shelf)
                : null;
        if (field.Kind != FieldKind.Column && shelf != Shelf.Filters) return Strings.Format(Strings.DropMeasureNotColumn, field.Caption, ShelfName(shelf));
        return shelf switch
        {
            Shelf.Axis when Axis.FirstOrDefault(a => a.Field.Name == field.Name && IsLevelOfAnother(a)) is { } level =>
                Strings.Format(Strings.DropLevelOfHierarchy, field.Caption, level.Caption, ShelfName(shelf)),
            Shelf.Axis when Axis.Any(a => a.Field.Name == field.Name) => Strings.Format(Strings.DropAlreadyThere, field.Caption, ShelfName(shelf)),
            Shelf.Axis when Axis.Count >= Limit(shelf) => WellFull(shelf),
            Shelf.Filters when Filters.Any(f => f.Field.Name == field.Name) => Strings.Format(Strings.DropAlreadyThere, field.Caption, ShelfName(shelf)),
            _ => null,
        };
    }

    // The fields the visual type takes in a well
    private int Limit(Shelf shelf) => ShelfWell.DefinitionOf(shelf, SelectedType, Context.VisualTypes)?.MaxFields ?? int.MaxValue;

    private string WellFull(Shelf shelf) => Limit(shelf) == 1
        ? Strings.Format(Strings.DropWellSingleField, ShelfName(shelf))
        : Strings.Format(Strings.DropWellFull, ShelfName(shelf), Limit(shelf));

    // The name the well shows for the visual type
    private string ShelfName(Shelf shelf) => WellOf(shelf).Label;

    /// <summary>The field of a <see cref="ModelField"/> of the selected model or of a related one, under its name there; the others are refused (null).</summary>
    private object? Unwrap(object? item) => item switch
    {
        ModelField field => _selectedModel is { } model ? Context.FieldIn(model, field) : null,
        ModelHierarchy hierarchy => _selectedModel is { } model && !hierarchy.IsBroken ? Context.HierarchyIn(model, hierarchy) : null,
        _ => item,
    };

    private ObservableCollection<ShelfItem> Collection(Shelf shelf) => shelf switch
    {
        Shelf.Axis => Axis,
        Shelf.Legend => Legend,
        Shelf.X => X,
        Shelf.Values => Values,
        Shelf.Size => Size,
        Shelf.Tooltip => TooltipValues,
        _ => throw new ArgumentOutOfRangeException(nameof(shelf)),
    };

    private void Insert(ObservableCollection<ShelfItem> items, int index, ShelfItem item)
    {
        // These shelves show one field: a new one replaces it
        if (items == Legend || items == X || items == Size) items.Clear();
        items.Insert(Compat.Clamp(index, 0, items.Count), item);
    }

    private static void Insert(ObservableCollection<FilterItem> items, int index, FilterItem item) =>
        items.Insert(Compat.Clamp(index, 0, items.Count), item);

    // The index is a position among the items before the move, the moved one included
    private static void Move<T>(ObservableCollection<T> items, T item, int index)
    {
        var from = items.IndexOf(item);
        var to = Compat.Clamp(index > from ? index - 1 : index, 0, items.Count - 1);
        if (from != to) items.Move(from, to);
    }

    /// <summary>Double-click: a measure or a column that is aggregated goes to Values, another column to Axis.</summary>
    public void AddToDefaultShelf(FieldDescriptor field) =>
        Drop(field, DefaultShelf(field));

    private static Shelf DefaultShelf(object item) =>
        item is FieldDescriptor { IsAggregated: true } or ModelField { IsAggregated: true } ? Shelf.Values : Shelf.Axis;

    // Adds a field or a hierarchy where it goes by default, or tells why it cannot be
    private void Add(object item)
    {
        var shelf = DefaultShelf(item);
        if (CanDrop(item, shelf)) Drop(item, shelf);
        else Refusal = RefusalReason(item, shelf);
    }

    /// <summary>
    /// Whether the visual shows a field (a <see cref="ModelField"/> or a <see cref="FieldDescriptor"/>) or explores a <see cref="ModelHierarchy"/>,
    /// in any well but the filters. A date explored from its years is shown; a column that is only the level of another hierarchy is not.
    /// A column grouped into the values of a set is shown too.
    /// </summary>
    public bool IsUsed(object item) => ChipsOf(item).Any();

    /// <summary>
    /// Adds a field or a hierarchy to its default well (see <see cref="AddToDefaultShelf"/>), or removes it from every well when the visual
    /// shows it, its filters staying: what the check marks of the Data pane do. One change; <see cref="Refusal"/> tells why it cannot be made.
    /// </summary>
    public void Toggle(object item)
    {
        var chips = ChipsOf(item).ToArray();
        if (chips.Length == 0)
        {
            Add(item);
            return;
        }
        foreach (var chip in chips) Collection(chip.Shelf).Remove(chip);
        Rebuild();
    }

    private IEnumerable<ShelfItem> ChipsOf(object item) => Unwrap(item) switch
    {
        FieldDescriptor field => ShownChips.Concat(TooltipValues).Where(c => c.Field.Name == field.Name && !IsLevelOfAnother(c)),
        HierarchyDescriptor hierarchy => Axis.Where(c => c.IsExplored && c.Hierarchy == hierarchy.Name),
        _ => [],
    };

    // Explores a hierarchy listed on its own, rather than the one its column of dates brings
    private bool IsLevelOfAnother(ShelfItem chip) =>
        chip.IsExplored && Model is { } model && Drilling.OfDate(Context.MetadataOf(model), chip.Field.Name)?.Name != chip.Hierarchy;

    /// <summary>Starts a new visual (a new history of changes).</summary>
    public void Clear()
    {
        ClearCore();
        _isLoaded = false;
        ResetHistory();
    }

    /// <summary>Starts a new visual of a type.</summary>
    internal void Start(VisualType type)
    {
        _selectedType = type;
        OnPropertyChanged(nameof(SelectedType));
        SyncSelectedType();
        Clear();
    }

    private void ClearCore()
    {
        _historyHold++;
        _suspended = true;
        Axis.Clear();
        Legend.Clear();
        X.Clear();
        Values.Clear();
        Size.Clear();
        TooltipValues.Clear();
        Filters.Clear();
        _title = "";
        OnPropertyChanged(nameof(Title));
        _visualId = NewId();
        _top = null;
        _topVariable = null;
        _gauge = null;
        _tooltip = new();
        _format = new();
        _typedFormats.Clear();
        OnPropertyChanged(nameof(Format));
        _legendPosition = ChartLegend.Auto;
        OnPropertyChanged(nameof(LegendPosition));
        _axisScale = AxisScale.Auto;
        OnPropertyChanged(nameof(AxisScale));
        OnPropertyChanged(nameof(Top));
        OnPropertyChanged(nameof(TopVariable));
        _extensions = null;
        _isLocked = false;
        _hiddenFilters = [];
        _suspended = false;
        Rebuild();
        _historyHold--;
    }

    /// <summary>Loads an existing visual into the designer to edit it (a new history of changes).</summary>
    public void Load(VisualDefinition visual)
    {
        LoadCore(visual);
        _isLoaded = true;
        ResetHistory();
    }

    /// <summary>Shows the visual as it is now elsewhere (an undo, a field dropped on the page): the selected chip stays selected.</summary>
    internal void Show(VisualDefinition visual)
    {
        if (visual.Id == _visualId) Restore(visual);
        else LoadCore(visual);
        _isLoaded = true;
        ResetHistory();
    }

    private void LoadCore(VisualDefinition visual)
    {
        _historyHold++;
        try
        {
            var model = Context.GetModel(visual.Model);
            SelectedModel = model;
            model = Context.WithRelated(model);
            ClearCore();
            var known = WithKnownFields(visual, model);
            HasLostFields = !ReferenceEquals(known, visual);
            Fill(known, model);
        }
        finally
        {
            _suspended = false;
            _historyHold--;
        }
    }

    /// <summary>Whether the visual loaded had fields that no longer exist: <see cref="Visual"/> is without them.</summary>
    internal bool HasLostFields { get; private set; }

    // The visual without the fields deleted since it was made, for the user to repair it; the same one when it has them all
    private VisualDefinition WithKnownFields(VisualDefinition visual, ISemanticModel model)
    {
        var fields = new HashSet<string>(Context.FieldsOf(model).Select(f => f.Name));
        bool HasField(string name) => fields.Contains(name);
        bool Exists(MeasureRef v) => HasField(v.Measure);
        // A ranking also needs the measure that ranks
        bool IsKnown(FilterSpec f) => f.Operator == FilterOperator.AnyOf || HasField(f.Field) && (f.By is not { } by || Exists(by));
        if (visual.Axis.Append(visual.Legend).OfType<FieldRef>().All(f => HasField(f.Field))
            && visual.Values.Append(visual.X).Append(visual.Size).Concat(visual.Tooltip?.Values ?? []).OfType<MeasureRef>().All(Exists)
            && visual.Filters.All(IsKnown))
            return visual;
        return visual with
        {
            Axis = visual.Axis.Where(a => HasField(a.Field)).ToArray(),
            Legend = visual.Legend is { } legend && HasField(legend.Field) ? legend : null,
            Values = visual.Values.Where(Exists).ToArray(),
            X = visual.X is { } x && Exists(x) ? x : null,
            Size = visual.Size is { } size && Exists(size) ? size : null,
            Tooltip = visual.Tooltip is { } tooltip ? tooltip with { Values = tooltip.Values.Where(Exists).ToArray() } : null,
            Filters = visual.Filters.Where(IsKnown).ToArray(),
        };
    }

    private void Fill(VisualDefinition visual, ISemanticModel model)
    {
        _suspended = true;
        _visualId = visual.Id;
        _title = visual.Title;
        _selectedType = visual.Type;
        _top = visual.Top;
        _topVariable = visual.TopVariable;
        _gauge = visual.Gauge;
        _tooltip = (visual.Tooltip ?? new()) with { Values = [] };
        _format = visual.Format ?? new();
        OnPropertyChanged(nameof(Format));
        _legendPosition = visual.LegendPosition;
        OnPropertyChanged(nameof(LegendPosition));
        _axisScale = visual.AxisScale;
        OnPropertyChanged(nameof(AxisScale));
        _extensions = visual.Extensions;
        _isLocked = visual.IsLocked;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SelectedType));
        SyncSelectedType();
        OnPropertyChanged(nameof(Top));
        OnPropertyChanged(nameof(TopVariable));
        // The keys as the visual writes them: the designer may write a value otherwise (without its default aggregation)
        var keys = new Dictionary<ShelfItem, string>();
        foreach (var (a, shelf) in visual.Axis.Select(a => (a, Shelf.Axis)).Concat(visual.Legend is { } legend ? [(legend, Shelf.Legend)] : []))
        {
            var chip = new ShelfItem(ColumnOf(model, a.Field), shelf, Rebuild) { Hierarchies = HierarchiesOf(model), ReportHierarchy = ReportHierarchyOf(model), Grain = a.Grain, Labels = a.Labels, Set = a.Set };
            // Deleted since (undo): the field alone
            chip.LoadHierarchy(Context.Clean(visual with { Axis = [a] }).Axis[0].Hierarchy);
            chip.LoadCaption(a.Caption);
            Collection(shelf).Add(chip);
            keys[chip] = a.Key;
        }
        foreach (var (v, shelf) in visual.Values.Select(v => (v, Shelf.Values))
                     .Concat(visual.X is { } x ? [(x, Shelf.X)] : []).Concat(visual.Size is { } size ? [(size, Shelf.Size)] : []))
        {
            var chip = new ShelfItem(Context.GetField(model, v.Measure), shelf, Rebuild)
            {
                Aggregation = v.Aggregation ?? DefaultAggregationOf(model, v.Measure),
                SeriesType = v.SeriesType,
                SecondaryAxis = v.SecondaryAxis,
                Time = v.Time,
                Favorable = v.Favorable,
                ShowAs = v.ShowAs,
            };
            chip.LoadFormat(v.Format);
            chip.LoadCaption(v.Caption);
            Collection(shelf).Add(chip);
            keys[chip] = v.Key;
        }
        foreach (var t in visual.Tooltip?.Values ?? [])
        {
            var chip = new ShelfItem(Context.GetField(model, t.Measure), Shelf.Tooltip, Rebuild) { Aggregation = t.Aggregation ?? DefaultAggregationOf(model, t.Measure), ShowAs = t.ShowAs };
            chip.LoadCaption(t.Caption);
            TooltipValues.Add(chip);
        }
        // A sort on a column that is not displayed is dropped, as the query could not sort on it
        if (visual.Sort is { } sort && ShownChips.FirstOrDefault(c => keys[c] == sort.Key) is { } sorted)
            sorted.SortDirection = sort.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var f in visual.Filters)
        {
            // Filters on period keys (a clicked quarter...), on several fields or on a variable's value (written in code) have
            // no shelf: they are kept without being shown
            if (SetFilter(f) is { } set)
                Filters.Add(new(ColumnOf(model, f.Field), model, Rebuild, f.Values, f.Operator, set: set));
            else if (f.Operator != FilterOperator.AnyOf && (f.Grain == DateGrain.None || f.Operator.IsPeriod())
                     && !f.Values.Any(v => VariableReferences.NameOf(v) is not null))
                Filters.Add(FilterOf(model, f));
            else
                _hiddenFilters = [.. _hiddenFilters, f];
        }
        _suspended = false;
        Rebuild();
    }

    // A column that the visual reads row by row, even when the report computes its value from a formula
    private FieldDescriptor ColumnOf(ISemanticModel model, string name) =>
        Context.GetField(model, name) is { Kind: FieldKind.Column } column ? column : model.Metadata.GetField(name);

    private FilterItem FilterOf(ISemanticModel model, FilterSpec filter)
    {
        // A measure that the report adds is not in the model
        var isOnGroups = NumericFilters.IsOnGroups(filter, model.Metadata, Context.Measures.For(model.Metadata));
        var field = isOnGroups ? Context.GetField(model, filter.Field) : ColumnOf(model, filter.Field);
        return new(field, model, Rebuild, filter.Values, filter.Operator, filter.Grain,
            aggregation: filter.Aggregation, aggregations: Context.Aggregations, rankings: RankingsOf(model, filter.By), by: filter.By);
    }

    // The filters offer the values of the visual and the measures as they are now. Unless some were redefined, a list that has them all
    // stays: it may be the one the user is choosing from.
    private void OfferRankings(ISemanticModel model, bool isRedefined)
    {
        foreach (var filter in Filters.Where(f => f.Kinds.Count > 0))
        {
            var rankings = RankingsOf(model, filter.IsRanking ? filter.RankBy?.Value : null);
            if (isRedefined
                ? !rankings.Select(r => (r.Value, r.Label)).SequenceEqual(filter.Rankings.Select(r => (r.Value, r.Label)))
                : rankings.Any(r => filter.Rankings.All(offered => offered.Value != r.Value)))
                filter.OfferRankings(rankings);
        }
    }

    // The measures that can rank the values of a column: the values of the visual first, then those of the model
    private IReadOnlyList<Option<MeasureRef>> RankingsOf(ISemanticModel model, MeasureRef? used = null)
    {
        var fields = Context.FieldsOf(model);
        string Label(MeasureRef measure)
        {
            var caption = fields.FirstOrDefault(f => f.Name == measure.Measure)?.Caption ?? measure.Measure;
            return measure.Aggregation is { } aggregation ? $"{caption} ({Context.Aggregations.Caption(aggregation)})" : caption;
        }
        var measures = Values.Select(v => v.ToMeasureRef(isAlsoGrouped: false)).Select(m => new MeasureRef(m.Measure, m.Aggregation))
            .Concat(fields.Where(f => f.IsAggregated).Select(f => new MeasureRef(f.Name)));
        if (used is not null) measures = measures.Append(used);
        return [.. measures.Distinct().Select(m => new Option<MeasureRef>(m, () => Label(m)))];
    }

    private static HashSet<string> GroupKeys(IEnumerable<ShelfItem> axis, IEnumerable<ShelfItem> legend) => [.. axis.Concat(legend).Select(g => g.Key)];

    // A value as the visual references it: with its aggregation when the visual also groups by its column
    private static MeasureRef ValueOf(ShelfItem chip, HashSet<string> groups) => chip.ToMeasureRef(isAlsoGrouped: groups.Contains(chip.Field.Name));

    private static string KeyOf(ShelfItem chip, HashSet<string> groups) => chip.IsGroup ? chip.Key : ValueOf(chip, groups).Key;

    private void Remove(object item)
    {
        switch (item)
        {
            case ShelfItem s: Collection(s.Shelf).Remove(s); break;
            case FilterItem f: Filters.Remove(f); break;
        }
        Rebuild();
    }

    private void Rebuild()
    {
        if (_suspended) return;
        // Chart types per measure only exist in cartesian charts; the settings are kept for when the user comes back
        foreach (var value in Values)
        {
            value.ShowSeriesOptions = SelectedType.IsCartesian();
            // Points placed by a measure stay points
            value.ShowSeriesType = value.ShowSeriesOptions && X.Count == 0;
        }
        var sorted = ShownChips.FirstOrDefault(c => c.SortDirection is not null);
        SortSummary = sorted is null ? null : Strings.Format(Strings.SortSummary, sorted.Caption,
            sorted.SortDirection == ListSortDirection.Descending ? Strings.SortDescending : Strings.SortAscending);
        if (Model is { } model) OfferRankings(model, isRedefined: false);
        var visual = Build(SelectedType, Lists(), Filters);
        // A change a rule refuses: the designer goes back to the visual as it was
        if (_historyHold == 0 && _current is { } current && visual is not null && RefusalOf(current, visual) is { } refusal)
        {
            Restore(current);
            Refusal = refusal;
            return;
        }
        Visual = visual;
        RefreshRendererOptions();
        SyncProperties();
        Record();
    }

    /// <summary>
    /// The visual the designer shows with these chips and this type: what <see cref="Rebuild"/> makes, and what the
    /// rules are asked about before the user makes a change.
    /// </summary>
    private VisualDefinition? Build(VisualType type, Dictionary<Shelf, List<ShelfItem>> chips, IEnumerable<FilterItem> filters)
    {
        if (_selectedModel is null) return null;
        var groups = GroupKeys(chips[Shelf.Axis], chips[Shelf.Legend]);
        // Saved only when it differs from the default; kept for when the user comes back to a chart
        var tooltip = _tooltip with { Values = [.. chips[Shelf.Tooltip].Select(t => ValueOf(t, groups))] };
        var hasTooltip = Tooltips.Has(type, Context.VisualTypes) && (tooltip.Values.Count > 0 || _tooltip is not { IsHidden: false, HideCategory: false, HideSeries: false, ShowPercent: false, Template: null });
        // The sort follows its chip: it goes with it, and its key follows the chip's aggregation or grain
        var sorted = chips.Where(c => c.Key != Shelf.Tooltip).SelectMany(c => c.Value).FirstOrDefault(c => c.SortDirection is not null);
        return new VisualDefinition
        {
            Id = _visualId,
            Title = Title,
            Model = _selectedModel.Metadata.Name,
            Type = type,
            Axis = [.. chips[Shelf.Axis].Select(a => a.ToFieldRef())],
            Legend = chips[Shelf.Legend].FirstOrDefault()?.ToFieldRef(),
            Values = [.. chips[Shelf.Values].Select(v => ValueOf(v, groups))],
            X = chips[Shelf.X].FirstOrDefault() is { } x ? ValueOf(x, groups) : null,
            Size = chips[Shelf.Size].FirstOrDefault() is { } size ? ValueOf(size, groups) : null,
            Filters = [.. filters.Select(f => f.ToFilterSpec()).OfType<FilterSpec>(), .. _hiddenFilters],
            Sort = sorted is null ? null : new SortSpec(KeyOf(sorted, groups), sorted.SortDirection == ListSortDirection.Descending),
            Top = _top,
            TopVariable = _topVariable,
            Gauge = type == VisualType.Gauge ? _gauge : null,
            Tooltip = hasTooltip ? tooltip : null,
            LegendPosition = type.IsCartesian() || type.IsCircular() ? _legendPosition : ChartLegend.Auto,
            AxisScale = type.IsCartesian() ? _axisScale : AxisScale.Auto,
            Format = _format.Simplified(),
            Extensions = _extensions,
            IsLocked = _isLocked,
        };
    }

    // --- Rules ---

    private string? RefusalOf(VisualDefinition before, VisualDefinition after)
    {
        if (!HasRules) return null;
        var change = new VisualChange(before, after);
        return Context.Editor.Refusal(change, Context.VisualTypes) ?? Rules.Select(rule => rule(change)).FirstOrDefault(refusal => refusal is not null);
    }

    // The gallery only has the types offered, but a rule may be asked about another way of changing the type
    private bool HasRules => Rules.Count > 0 || _isLocked || Context.Editor is { Rules.Count: > 0 } or { VisualTypes: not { Only: null, Except: null } };

    // What the rules would say of a visual made from the current one, before the user makes it
    private string? Try(VisualDefinition? candidate) =>
        !HasRules || Visual is not { } current || candidate is null ? null : RefusalOf(current, candidate);

    /// <summary>What the rules say of a field or a chip dropped on a well (a chip moved within its well is checked once moved).</summary>
    private string? DropRefusal(object item, Shelf shelf)
    {
        if (_isLocked) return EditorRules.LockRefusal(Visual);
        if (!HasRules || shelf == Shelf.Filters) return null;
        var lists = Lists();
        switch (Unwrap(item))
        {
            case FieldDescriptor field:
                lists[shelf].Add(DroppedChip(field, shelf, () => { }));
                break;
            case HierarchyDescriptor hierarchy:
                lists[shelf].Add(NewChip(hierarchy, () => { }));
                break;
            case VariableItem set:
                lists[shelf].Add(new ShelfItem(SetField(set)!, shelf, () => { }) { Set = set.Variable.Name });
                break;
            case ShelfItem chip when chip.Shelf != shelf:
                lists[chip.Shelf].Remove(chip);
                // It takes the place of the only field of its shelf
                if (shelf is Shelf.Legend or Shelf.X or Shelf.Size) lists[shelf].Clear();
                lists[shelf].Add(Moved(chip, shelf));
                break;
            default:
                return null;
        }
        return Try(Build(SelectedType, lists, Filters));
    }

    /// <summary>What the rules say of a chip or a filter removed.</summary>
    private string? RemoveRefusal(object item)
    {
        if (!HasRules) return null;
        var lists = Lists();
        if (item is ShelfItem chip) lists[chip.Shelf].Remove(chip);
        return Try(Build(SelectedType, lists,
            item is FilterItem filter ? Filters.Where(f => f != filter) : Filters));
    }

    private Dictionary<Shelf, List<ShelfItem>> Lists() => new()
    {
        [Shelf.Axis] = [.. Axis],
        [Shelf.Legend] = [.. Legend],
        [Shelf.X] = [.. X],
        [Shelf.Values] = [.. Values],
        [Shelf.Size] = [.. Size],
        [Shelf.Tooltip] = [.. TooltipValues],
    };

    // --- Properties panel ---

    private bool Contains(object item) => item switch
    {
        ShelfItem chip => Collection(chip.Shelf).Contains(chip),
        FilterItem filter => Filters.Contains(filter),
        _ => false,
    };

    private static void SetSelected(object? item, bool selected)
    {
        if (item is ShelfItem chip) chip.IsSelected = selected;
        else if (item is FilterItem filter) filter.IsSelected = selected;
    }

    /// <summary>
    /// Rebuilds the sections when the selection or the renderer options changed, otherwise reads the values again (so
    /// that editing a property is not interrupted by the visual it updates).
    /// </summary>
    private void SyncProperties()
    {
        // A removed chip is no longer selected
        if (_selectedItem is not null && !Contains(_selectedItem))
        {
            SelectedItem = null;
            return;
        }
        _colors?.Sync();
        // The type of the visual says which cards it has
        var shape = new PropertiesShape(_selectedItem, [.. RendererOptions], SelectedType);
        if (_propertiesShape is { } previous && Equals(previous.Selected, shape.Selected) && previous.Options.SequenceEqual(shape.Options) && FormatCardsOf(previous.Type) == FormatCardsOf(shape.Type))
        {
            _propertiesShape = shape;
            foreach (var section in Properties) section.Refresh();
            OnPropertyChanged(nameof(HasFormatResults));
            return;
        }
        _propertiesShape = shape;
        foreach (var section in Properties) _expandedSections[section.Key] = section.IsExpandedWithoutSearch;
        var sections = BuildProperties(_selectedItem);
        PropertiesBuilding?.Invoke(this, new DesignerPropertiesEventArgs(this, _selectedItem, sections));
        Properties.Clear();
        foreach (var section in sections)
        {
            if (_expandedSections.TryGetValue(section.Key, out var expanded)) section.IsExpanded = expanded;
            if (section.Scope == DesignerPropertyScope.Visual) section.Search(FormatSearch);
            Properties.Add(section);
        }
        OnPropertyChanged(nameof(HasFormatResults));
    }

    // What the sections are built from
    private sealed record PropertiesShape(object? Selected, RendererOptionSetting[] Options, VisualType Type);

    /// <summary>The built-in sections for a selection: the chip's settings first, then the visual's and the renderer's.</summary>
    private List<DesignerPropertySection> BuildProperties(object? selection)
    {
        var sections = new List<DesignerPropertySection>();
        switch (selection)
        {
            case ShelfItem chip:
                chip.Aggregations = Context.Aggregations;
                sections.Add(new DesignerPropertySection(DesignerPropertySections.Field, () => chip.Caption,
                [
                    DesignerProperty.Choice("Aggregation", () => Strings.PropertyAggregation, chip.AggregationOptions,
                        () => chip.Aggregation, v => chip.Aggregation = v, () => chip.HasAggregation),
                    DesignerProperty.Choice("ShowAs", () => Strings.PropertyShowAs, chip.ShowAsOptions,
                        () => chip.ShowAs, v => chip.ShowAs = v, () => chip.IsValue, () => Strings.ShowAsHint),
                    DesignerProperty.Choice("Hierarchy", () => Strings.PropertyHierarchy, chip.HierarchyOptions,
                        () => chip.Hierarchy, v => chip.Hierarchy = v,
                        // Only one is explored: another can only be taken off
                        () => chip.HasHierarchies && (chip.Hierarchy is not null || Axis.All(a => !a.IsExplored)), () => Strings.HierarchyHint),
                    DesignerProperty.Choice("Grain", () => Strings.PropertyGrain, ShelfItem.GrainOptions,
                        () => chip.Grain, v => chip.Grain = v, () => chip.HasGrain),
                    DesignerProperty.Choice("SeriesType", () => Strings.PropertySeriesMark, ShelfItem.SeriesTypeOptions,
                        () => chip.SeriesType, v => chip.SeriesType = v, () => chip.ShowSeriesType, () => Strings.SeriesMarkHint),
                    DesignerProperty.Toggle("SecondaryAxis", () => Strings.PropertySecondaryAxis,
                        () => chip.SecondaryAxis, v => chip.SecondaryAxis = v, () => chip.ShowSeriesOptions, () => Strings.SecondaryAxisHint),
                    DesignerProperty.Choice("Sort", () => Strings.Sort, ShelfItem.SortOptions,
                        () => chip.SortDirection, v => chip.SortDirection = v, () => chip.CanSort, () => Strings.SortHint),
                ]));
                if (chip.IsValue) sections.Add(TimeSection(chip));
                if (chip.HasValueLabels && Model is { } model)
                    sections.Add(new DesignerPropertySection(DesignerPropertySections.ValueLabels, () => Strings.PropertiesValueLabels,
                        [DesignerProperty.Custom("Labels", () => Strings.PropertiesValueLabels, chip.ValueLabels(model))]));
                if (chip is { IsValue: true, Shelf: Shelf.Values })
                {
                    chip.Format.Target = ValueFormatSettings.TargetOf(SelectedType, Context.VisualTypes);
                    sections.Add(new DesignerPropertySection(DesignerPropertySections.Formatting, () => Strings.PropertiesFormatting,
                        [DesignerProperty.Custom("Format", () => Strings.PropertiesFormatting, chip.Format)]));
                }
                break;
            case FilterItem filter:
                sections.Add(new DesignerPropertySection(DesignerPropertySections.Filter, () => filter.Caption,
                    [DesignerProperty.Custom("Editor", () => filter.Caption, filter)]) { Scope = DesignerPropertyScope.Filter });
                break;
        }
        if (selection is ShelfItem)
        {
            foreach (var section in sections) section.Scope = DesignerPropertyScope.Field;
        }
        sections.AddRange(FormatSections());
        return sections;
    }

    private static DesignerProperty OptionProperty(RendererOptionSetting option) => option.Option.Kind switch
    {
        RendererOptionKind.Toggle => DesignerProperty.Toggle(option.Option.Key, () => option.Label, () => option.IsOn, v => option.IsOn = v,
            description: () => option.Description ?? ""),
        RendererOptionKind.Choice => DesignerProperty.Choice(option.Option.Key, () => option.Label, option.Choices,
            () => option.Value as string ?? "", v => option.Value = v, description: () => option.Description ?? ""),
        RendererOptionKind.Text => DesignerProperty.Text(option.Option.Key, () => option.Label, () => option.Text, v => option.Text = v,
            description: () => option.Description ?? ""),
        _ => DesignerProperty.Number(option.Option.Key, () => option.Label, () => option.Value as double?, v => option.Value = v,
            description: () => option.Description ?? ""),
    };

    private void OnChipsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var chip in e.NewItems?.OfType<ShelfItem>() ?? [])
        {
            chip.PropertyChanged += OnChipPropertyChanged;
            chip.Selecting = item => SelectedItem = item;
            chip.MenuBuilding = FieldMenu;
            chip.TimeCatalog = Context.ReportTime;
            chip.Aggregations = Context.Aggregations;
            chip.ShowAsCatalog = Context.ShowAs;
        }
        foreach (var chip in e.OldItems?.OfType<ShelfItem>() ?? []) chip.PropertyChanged -= OnChipPropertyChanged;
    }

    // The visual has one sort: sorting on a field removes the sort on the others
    private void OnChipPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShelfItem.SortDirection) || sender is not ShelfItem { SortDirection: not null } sorted) return;
        var suspended = _suspended;
        _suspended = true;
        foreach (var chip in ShownChips.Where(c => c != sorted)) chip.SortDirection = null;
        _suspended = suspended;
    }

    /// <summary>
    /// Shows the options of the visual's type (saved under its id), then those of the renderer resolved for it (saved
    /// under its name). The option settings are kept while the same options apply, so that editing one (typing a
    /// number) is not interrupted by the visual it updates.
    /// </summary>
    private void RefreshRendererOptions()
    {
        var visual = Visual;
        var renderer = visual is null ? null : Context.ResolveRenderer(visual);
        IEnumerable<(string Owner, RendererOption Option)> declared = visual is null ? [] :
        [
            .. Context.VisualTypes.Get(visual.Type).Options.Select(o => (visual.Type.Id, o)),
            .. renderer?.Capabilities.Options.Select(o => (renderer.Name, o)) ?? [],
        ];
        var options = declared.Where(o => o.Option.AppliesTo?.Matches(visual!) ?? true).ToList();
        if (RendererOptions.Select(o => (o.Renderer, o.Option)).SequenceEqual(options))
        {
            foreach (var option in RendererOptions) option.Sync(visual!.GetRendererOption(option.Renderer, option.Option));
            return;
        }
        RendererOptions.Clear();
        foreach (var (owner, option) in options)
            RendererOptions.Add(new(owner, option, visual!.GetRendererOption(owner, option), OnRendererOptionChanged));
        OnPropertyChanged(nameof(HasRendererOptions));
    }

    /// <summary>
    /// A setting of the application saved with the visual being designed, such as a property it adds to the panel
    /// (<see cref="PropertiesBuilding"/>): its value under <paramref name="owner"/> (a name of the application's, unlike
    /// the renderers' and the visual types'), or <paramref name="default"/> when it is not set. See
    /// <see cref="RendererSettings"/>.
    /// </summary>
    public T? GetSetting<T>(string owner, string key, T? @default = default) =>
        RendererSettings.GetRendererOption(_extensions, owner, key, @default);

    /// <summary>
    /// Saves a setting of the application with the visual being designed (a bool, a string or a number; null removes it),
    /// like any change of the visual: it can be undone, and a rule can refuse it.
    /// </summary>
    public void SetSetting(string owner, string key, object? value)
    {
        _extensions = RendererSettings.WithRendererOption(_extensions, owner, key, value);
        Rebuild();
    }

    private void OnRendererOptionChanged(RendererOptionSetting option)
    {
        // The default value is not stored: the renderer's default applies, even if it changes in a later version
        var value = Equals(option.Value, option.Option.Default) ? null : option.Value;
        _extensions = RendererSettings.WithRendererOption(_extensions, option.Renderer, option.Option.Key, value);
        Rebuild();
    }

    /// <summary>
    /// The language changed: field lists and shelves are rebuilt so that the model captions
    /// and the values shown in filters follow it. The visual itself is unchanged.
    /// </summary>
    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Fields));
        OnPropertyChanged(nameof(Columns));
        OnPropertyChanged(nameof(Measures));
        if (Visual is { } visual) Reload(visual);
    }

    /// <summary>
    /// A measure or a column of the report was changed or removed, or a column renamed: the visual is loaded again, so that its
    /// shelves show the new caption, and without the fields that no longer exist.
    /// </summary>
    private void OnMeasuresChanged(object? sender, EventArgs e) => FollowFields(hasOtherValues: _ => false);

    private void OnColumnsChanged(object? sender, EventArgs e)
    {
        // Changed, the values that a filter lists are others
        FollowFields(field => Context.Columns.Columns.Any(c => c.Name == field || RelatedSemanticModel.NameOf(c.Model, c.Name) == field));
        // Levels may be columns of the report
        OnHierarchiesChanged(sender, e);
    }

    private void FollowFields(Func<string, bool> hasOtherValues)
    {
        OnPropertyChanged(nameof(Fields));
        OnPropertyChanged(nameof(Columns));
        OnPropertyChanged(nameof(Measures));
        if (Visual is not { } visual || Model is not { } model) return;
        var fields = new HashSet<string>(Context.FieldsOf(model).Select(f => f.Name));
        bool HasField(string name) => fields.Contains(name);
        // Reloaded when a field it shows changed: deleted, or defined differently (renamed, redefined, restored...)
        bool IsCurrent(FieldDescriptor field, bool isValue) =>
            HasField(field.Name) && field == (isValue ? Context.GetField(model, field.Name) : ColumnOf(model, field.Name));
        if (ShownChips.Concat(TooltipValues).All(c => IsCurrent(c.Field, !c.IsGroup))
            && Filters.All(f => IsCurrent(f.Field, f.IsOnGroups) && !hasOtherValues(f.Field.Name))
            && visual.Filters.All(f => f.By is not { } by || HasField(by.Measure)))
        {
            OfferRankings(model, isRedefined: true);
            return;
        }
        Reload(visual);
    }

    // --- Keyboard ---

    // The chips in reading order: the wells from top to bottom
    private IReadOnlyList<object> Chips => [.. ShownChips, .. TooltipValues, .. Filters];

    private IList Items(Shelf shelf) => shelf == Shelf.Filters ? Filters : Collection(shelf);

    /// <summary>Selects the next chip in reading order (the previous one when <paramref name="forward"/> is false); the first one without a selection.</summary>
    public void SelectNext(bool forward = true)
    {
        var chips = Chips;
        if (chips.Count == 0) return;
        var index = _selectedItem is null ? -1 : chips.ToList().IndexOf(_selectedItem);
        SelectedItem = index < 0 ? chips[forward ? 0 : ^1] : chips[Compat.Clamp(index + (forward ? 1 : -1), 0, chips.Count - 1)];
    }

    /// <summary>Selects a chip of the next well holding some (the previous one when <paramref name="down"/> is false), at the same place if it can.</summary>
    public void SelectAcross(bool down = true)
    {
        if (_selectedItem is null)
        {
            SelectNext(down);
            return;
        }
        var shelf = ShelfOf(_selectedItem);
        var index = Items(shelf).IndexOf(_selectedItem);
        var wells = down ? Compat.GetValues<Shelf>().Where(s => s > shelf) : Compat.GetValues<Shelf>().Where(s => s < shelf).Reverse();
        if (wells.Select(Items).FirstOrDefault(items => items.Count > 0) is { } next)
            SelectedItem = next[Math.Min(index, next.Count - 1)];
    }

    /// <summary>Moves the selected chip one place within its well (towards the end when <paramref name="forward"/> is true).</summary>
    public void MoveSelected(bool forward = true)
    {
        if (_selectedItem is not { } item) return;
        var items = Items(ShelfOf(item));
        var index = items.IndexOf(item);
        // Drop indexes count the item at its place before the move
        if (forward ? index < items.Count - 1 : index > 0) Drop(item, ShelfOf(item), forward ? index + 2 : index - 1);
        SelectedItem = item;
    }

    /// <summary>Removes the selected chip and selects the one taking its place (or the previous one).</summary>
    public void RemoveSelected()
    {
        if (_selectedItem is not { } item) return;
        var items = Items(ShelfOf(item));
        var index = items.IndexOf(item);
        Remove(item);
        SelectedItem = items.Count == 0 ? null : items[Math.Min(index, items.Count - 1)];
    }

    private static Shelf ShelfOf(object item) => item is ShelfItem chip ? chip.Shelf : Shelf.Filters;

    // --- History ---

    // A reload of the same visual (other language, renamed measure): its history goes on
    private void Reload(VisualDefinition visual)
    {
        // The filters not filled in yet are not in the visual: their chips stay, for the fields that still exist
        var unfilled = Filters.Where(f => !f.IsSet && f.ToFilterSpec() is null).ToArray();
        LoadCore(visual);
        if (Model is { } model)
        {
            foreach (var f in unfilled.Where(f => Context.FieldsOf(model).Any(field => field.Name == f.Field.Name)))
                Filters.Add(new(f.IsOnGroups ? Context.GetField(model, f.Field.Name) : ColumnOf(model, f.Field.Name), model, Rebuild,
                    aggregation: f.Aggregation, aggregations: Context.Aggregations, rankings: RankingsOf(model)));
        }
        // Not an edit of the user's: what shows the visual (a page) keeps it as it is until the user changes it
        _current = Visual;
        _currentJson = Json(Visual);
    }

    private static string? Json(VisualDefinition? visual) => visual is null ? null : JsonSerializer.Serialize(visual, ReportSerializer.Options);

    // Called after each rebuild: a visual that changed becomes a step of the history
    private void Record()
    {
        if (_historyHold > 0 || Visual is not { } visual) return;
        var json = Json(visual);
        if (json == _currentJson) return;
        if (_current is not null && KeepsHistory)
        {
            _undo.Add(_current);
            if (_undo.Count > Math.Max(1, MaxHistory)) _undo.RemoveAt(0);
        }
        _redo.Clear();
        _current = visual;
        _currentJson = json;
        Refusal = null;
        OnHistoryChanged();
        Edited?.Invoke(this, EventArgs.Empty);
    }

    private void ResetHistory()
    {
        Refusal = null;
        _undo.Clear();
        _redo.Clear();
        _current = Visual;
        _currentJson = Json(Visual);
        // The visual shown may be a locked one
        OnPropertyChanged(nameof(Refusal));
        OnHistoryChanged();
    }

    public void Undo()
    {
        if (!CanUndo || _current is null) return;
        _redo.Add(_current);
        var previous = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(previous);
    }

    public void Redo()
    {
        if (!CanRedo || _current is null) return;
        _undo.Add(_current);
        var next = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Restore(next);
    }

    // Shows a state of the history; the chip at the place of the selected one stays selected
    private void Restore(VisualDefinition visual)
    {
        (Shelf Shelf, int Index)? selection = _selectedItem switch
        {
            ShelfItem chip => (chip.Shelf, Collection(chip.Shelf).IndexOf(chip)),
            FilterItem filter => (Shelf.Filters, Filters.IndexOf(filter)),
            _ => null,
        };
        if (Context.Models.FirstOrDefault(m => m.Metadata.Name == visual.Model) is { } model) visual = WithKnownFields(visual, Context.WithRelated(model));
        LoadCore(visual);
        _current = visual;
        _currentJson = Json(visual);
        if (selection is var (shelf, index))
        {
            IList<object> items = shelf == Shelf.Filters ? Filters.Cast<object>().ToList() : Collection(shelf).Cast<object>().ToList();
            SelectedItem = index >= 0 && index < items.Count ? items[index] : null;
        }
        OnHistoryChanged();
    }

    private void OnHistoryChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        // What the rules refuse depends on the visual
        RefreshAvailability();
    }

    private void SyncSelectedType()
    {
        foreach (var option in TypeOptions) option.IsSelected = option.Type == _selectedType;
        OnPropertyChanged(nameof(SelectedTypeOption));
        // The wells take the names and the use of the new type (not built yet while the designer is constructed)
        if (AxisWell is null) return;
        foreach (var well in Wells) well.Refresh();
        // The format editors show what the new type uses
        foreach (var chip in Values) chip.Format.Target = ValueFormatSettings.TargetOf(_selectedType, Context.VisualTypes);
    }

    private void RefreshAvailability()
    {
        foreach (var option in TypeOptions)
        {
            option.UnavailableReason = Context.ResolveRenderer(option.Type) is null ? Strings.NotSupportedByRenderer
                : option.Type == _selectedType || !HasRules ? null
                : Try(Build(option.Type, Lists(), Filters));
            option.IsAvailable = option.UnavailableReason is null;
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private static string NewId() => Guid.NewGuid().ToString("N");
}
