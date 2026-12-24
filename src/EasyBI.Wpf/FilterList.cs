using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.DragAndDrop;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf;

/// <summary>What the filters of a <see cref="FilterList"/> apply to.</summary>
public enum FilterLevel
{
    /// <summary>All the pages of the report (<see cref="FilterContext.Filters"/>).</summary>
    Report,

    /// <summary>The page shown (<see cref="FilterContext.PageFilters"/>).</summary>
    Page,
}

/// <summary>
/// The filters of a <see cref="FilterContext"/> at one level, as a list that the user edits: what a <see cref="FilterBar"/> and a
/// <see cref="Editor.FiltersPane"/> show. Columns are added from a menu (<see cref="OpenAddMenu"/>) or dropped on it from a
/// <see cref="FieldList"/>.
/// </summary>
public sealed class FilterList : ObservableObject, IDropHandler
{
    private readonly ObservableCollection<Slicer> _slicers = [];
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private EasyBIContext? _context;
    private FilterContext? _filterContext;
    private string? _pageId;
    // The columns of the report that the slicers were made with
    private IReadOnlyList<ReportColumn>? _columns;
    private IReadOnlyList<CalculatedMeasure>? _measures;

    public FilterList(FilterLevel level)
    {
        Level = level;
        Slicers = new ReadOnlyObservableCollection<Slicer>(_slicers);
        AddCommand = new RelayCommand<UIElement>(OpenAddMenu);
        RemoveCommand = new RelayCommand<Slicer>(Remove);
        ClearFilterCommand = new RelayCommand<FilterItem>(filter => filter.Clear());
        PropertyChangedEventManager.AddHandler(LocalizedStrings.EasyBI, OnLanguageChanged, string.Empty);
    }

    public FilterLevel Level { get; }

    /// <summary>The models whose columns can filter.</summary>
    public EasyBIContext? Context
    {
        get => _context;
        set
        {
            if (_context == value) return;
            // Weak: the list may be shorter-lived than the context
            if (_context is { } old)
            {
                WeakEventManager<ColumnContext, EventArgs>.RemoveHandler(old.Columns, nameof(ColumnContext.Changed), OnFieldsChanged);
                WeakEventManager<MeasureContext, EventArgs>.RemoveHandler(old.Measures, nameof(MeasureContext.Changed), OnFieldsChanged);
            }
            _context = value;
            if (value is not null)
            {
                WeakEventManager<ColumnContext, EventArgs>.AddHandler(value.Columns, nameof(ColumnContext.Changed), OnFieldsChanged);
                WeakEventManager<MeasureContext, EventArgs>.AddHandler(value.Measures, nameof(MeasureContext.Changed), OnFieldsChanged);
                (_columns, _measures) = (value.Columns.Columns, value.Measures.Measures);
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAdd));
            Sync();
        }
    }

    /// <summary>Where the filters are.</summary>
    public FilterContext? FilterContext
    {
        get => _filterContext;
        set
        {
            if (_filterContext == value) return;
            if (_filterContext is { } old) WeakEventManager<FilterContext, EventArgs>.RemoveHandler(old, nameof(FilterContext.Changed), OnFiltersUpdated);
            _filterContext = value;
            if (value is not null) WeakEventManager<FilterContext, EventArgs>.AddHandler(value, nameof(FilterContext.Changed), OnFiltersUpdated);
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAdd));
            Sync();
        }
    }

    /// <summary>The filters shown, an empty one included until it is removed or another page shows.</summary>
    public ReadOnlyObservableCollection<Slicer> Slicers { get; }

    /// <summary>Whether filters can be added: there are models and a <see cref="FilterContext"/>, and the report is not just read.</summary>
    public bool CanAdd => _context is not null && _filterContext is { IsReading: false };

    /// <summary>
    /// Whether the report is read (<see cref="FilterContext.IsReading"/>): the filters are those of the report, less the hidden ones, and the user only
    /// changes what those that are not locked keep.
    /// </summary>
    public bool IsReading
    {
        get => _isReading;
        private set
        {
            if (!SetProperty(ref _isReading, value)) return;
            OnPropertyChanged(nameof(CanAdd));
        }
    }

    private bool _isReading;

    /// <summary>Whether the list is for readers whatever the context says: locked filters do not change, hidden ones do not show.</summary>
    internal bool IsForReaders { get; init; }

    private bool ObeysAccess => IsForReaders || _filterContext?.IsReading == true;

    private IReadOnlyList<ReportFilter> Opened =>
        _filterContext is not { } filters ? [] : Level == FilterLevel.Page ? filters.OpenedPageFilters : filters.OpenedFilters;

    // What the report says of a filter, which an imposed one or that of the reader does not
    private (bool IsLocked, bool IsHidden) AccessOf(ReportFilter filter)
    {
        var opened = Opened.FirstOrDefault(f => IsOn(f, filter));
        return (filter.IsLocked || opened?.IsLocked == true, filter.IsHidden || opened?.IsHidden == true);
    }

    private static bool IsOn(ReportFilter a, ReportFilter b) => a.Model == b.Model && a.Filter.Field == b.Filter.Field;

    // The filters to show, as they are now: those of the report first, one the reader cleared included, to fill in again
    private List<ReportFilter> Shown()
    {
        var current = Filters;
        var all = _filterContext?.IsReading == true
            ? Opened.Select(o => current.FirstOrDefault(f => IsOn(f, o)) ?? ReportFilter.Empty(o.Model, o.Filter.Field))
                .Concat(current.Where(f => !Opened.Any(o => IsOn(f, o))))
            : current;
        return
        [
            .. all.Select(f => AccessOf(f) is var (isLocked, isHidden) ? f with { IsLocked = isLocked, IsHidden = isHidden } : f)
                .Where(f => !(ObeysAccess && f.IsHidden)),
        ];
    }

    /// <summary>Opens the menu of the columns to filter on, under an element (the parameter); see <see cref="OpenAddMenu"/>.</summary>
    public ICommand AddCommand { get; }

    /// <summary>Removes a filter (the parameter, a <see cref="Slicer"/>).</summary>
    public ICommand RemoveCommand { get; }

    /// <summary>Clears a filter (the parameter, the <see cref="Slicer.Filter"/>), which stays in the list.</summary>
    public ICommand ClearFilterCommand { get; }

    private IReadOnlyList<ReportFilter> Filters => _filterContext is not { } filters ? [] : Level == FilterLevel.Page ? filters.PageFilters : filters.Filters;

    private void Set(ReportFilter filter)
    {
        if (Level == FilterLevel.Page) _filterContext?.SetPageFilter(filter);
        else _filterContext?.SetFilter(filter);
    }

    private void Unset(string model, string field)
    {
        if (Level == FilterLevel.Page) _filterContext?.RemovePageFilter(model, field);
        else _filterContext?.RemoveFilter(model, field);
    }

    /// <summary>Adds a filter on a column, empty until the user fills it in; does nothing when it cannot be added or already is.</summary>
    /// <param name="model">The name of the model.</param>
    /// <param name="field">The name of the column, which may be one of the report.</param>
    public Slicer? Add(string model, string field)
    {
        if (!CanAdd || Find(model) is not { } found || ColumnOf(found, field) is not { } column || Has(model, field)) return null;
        var slicer = Create(found, column, null, DefaultOperator(column));
        slicer.Filter.IsExpanded = true;
        _slicers.Add(slicer);
        // In the report from now on: another page, or a reader, does not make it go away
        Set(slicer.Saved);
        return slicer;
    }

    /// <summary>Removes a filter; does nothing when the report is just read, or the filter locked for who uses the list.</summary>
    public void Remove(Slicer slicer)
    {
        if (CanRemove(slicer)) Discard(slicer);
    }

    internal bool CanRemove(Slicer slicer) => _filterContext?.IsReading != true && slicer.IsEditable;

    private void Discard(Slicer slicer)
    {
        _slicers.Remove(slicer);
        Unset(slicer.Model, slicer.Filter.Field.Name);
    }

    /// <summary>Opens the menu of the columns to filter on, by model when there are several.</summary>
    public void OpenAddMenu(UIElement target)
    {
        if (_context is not { } context) return;
        var menu = new ContextMenu { PlacementTarget = target };
        foreach (var model in context.Models.Select(context.Columns.Apply))
        {
            var parent = context.Models.Count > 1 ? new MenuItem { Header = model.Metadata.Caption } : null;
            foreach (var field in model.Metadata.Columns.Where(f => !Has(model.Metadata.Name, f.Name)))
            {
                var item = new MenuItem { Header = field.Caption };
                item.Click += (_, _) => Add(model.Metadata.Name, field.Name);
                if (parent is not null) parent.Items.Add(item);
                else menu.Items.Add(item);
            }
            if (parent is { HasItems: true }) menu.Items.Add(parent);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = Strings.NoColumnAvailable, IsEnabled = false });
        menu.IsOpen = true;
    }

    DragDropEffects IDropHandler.DragOver(DropInfo drop) =>
        CanAdd && drop.Item is ModelField { IsBroken: false, IsMeasure: false } field && IsColumn(field) && !Has(field.Model.Metadata.Name, field.Field.Name)
            ? DragDropEffects.Copy
            : DragDropEffects.None;

    void IDropHandler.Drop(DropInfo drop)
    {
        if (drop.Item is ModelField field) Add(field.Model.Metadata.Name, field.Field.Name);
    }

    string? IDropHandler.RefusalReason(DropInfo drop) => drop.Item switch
    {
        ModelField { IsBroken: true } broken => broken.Hint,
        ModelField { IsMeasure: true } measure => Strings.Format(Strings.DropMeasureFiltersVisual, measure.Caption),
        ModelField field when Has(field.Model.Metadata.Name, field.Field.Name) => Strings.Format(Strings.DropAlreadyThere, field.Caption, Caption),
        _ => null,
    };

    private string Caption => Level == FilterLevel.Page ? Strings.FiltersOnPage : Strings.FiltersOnAllPages;

    // One that is not shown (hidden from readers) is there too: another one would replace it
    private bool Has(string model, string field) =>
        _slicers.Any(s => s.Model == model && s.Filter.Field.Name == field) || Filters.Concat(Opened).Any(f => f.Model == model && f.Filter.Field == field);

    private bool IsColumn(ModelField field) => Find(field.Model.Metadata.Name) is { } model && ColumnOf(model, field.Field.Name) is not null;

    private static FieldDescriptor? ColumnOf(ISemanticModel model, string field) => model.Metadata.Columns.FirstOrDefault(f => f.Name == field);

    // A model of the context, with the columns of the report
    private ISemanticModel? Find(string name) =>
        _context is { } context && context.Models.FirstOrDefault(m => m.Metadata.Name == name) is { } model ? context.Columns.Apply(model) : null;

    private void OnFieldsChanged(object? sender, EventArgs e) => _dispatcher.InvokeAsync(FollowFields);

    // A column of the report has other values, or is gone: its filter goes with it, which nobody could remove any more. One taken from a related
    // model also has other values when the measure it comes from changes
    private void FollowFields()
    {
        if (_context is not { } context) return;
        var (known, columns, measures) = (_columns ?? [], context.Columns.Columns, context.Measures.Measures);
        var (areOthers, areCalculated) = (!ReferenceEquals(_columns, columns), !ReferenceEquals(_measures, measures));
        (_columns, _measures) = (columns, measures);
        if (!areOthers && !areCalculated) return;
        foreach (var slicer in _slicers.ToArray())
        {
            var name = slicer.Filter.Field.Name;
            if (known.Concat(columns).FirstOrDefault(c => c.Model == slicer.Model && c.Name == name) is not { } column || Find(slicer.Model) is not { } model) continue;
            if (areOthers || context.Columns.Behind([column], context.Measures, m => context.FindModel(m)?.Metadata).Measures.Count > 0) Follow(slicer, model);
        }
    }

    private void Follow(Slicer slicer, ISemanticModel model)
    {
        var name = slicer.Filter.Field.Name;
        // In its place, an empty one too, with the filter as it is now: the slicer only knows the operator it was made with
        var filter = Filters.FirstOrDefault(f => f.Model == slicer.Model && f.Filter.Field == name)?.Filter;
        if (model.Metadata.Fields.FirstOrDefault(f => f.Name == name) is not { } field) Discard(slicer);
        else if (filter is { Values.Count: 0, Operator: FilterOperator.NotIn }) Replace(slicer, Create(model, field, null, DefaultOperator(field), access: slicer));
        else if (filter?.Fits(field.DataType) == true)
            Replace(slicer, Create(model, field, filter.Values, filter.Operator, filter.Grain, slicer));
        else
        {
            // Its formula gives something else: a range of numbers says nothing of texts, and every visual would fail
            Replace(slicer, Create(model, field, null, DefaultOperator(field), access: slicer));
            if (filter is not null) Set(ReportFilter.Empty(slicer.Model, name) with { IsLocked = slicer.IsLocked, IsHidden = slicer.IsHidden });
        }
    }

    private void Replace(Slicer slicer, Slicer other)
    {
        other.Filter.IsExpanded = slicer.Filter.IsExpanded;
        _slicers[_slicers.IndexOf(slicer)] = other;
    }

    private void OnFiltersUpdated(object? sender, EventArgs e) => _dispatcher.InvokeAsync(Sync);

    // Slicer captions and value labels are built once: rebuild them in the new language
    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => _dispatcher.InvokeAsync(() =>
    {
        _slicers.Clear();
        Sync();
    });

    /// <summary>
    /// Brings the list in line with the <see cref="FilterContext"/>. Slicers are only rebuilt when
    /// the filters changed elsewhere (a report was opened).
    /// </summary>
    private void Sync()
    {
        if (_filterContext is not { } filters || _context is null)
        {
            _slicers.Clear();
            return;
        }
        var isOtherPage = Level == FilterLevel.Page && _pageId != filters.PageId;
        _pageId = filters.PageId;

        var isOtherMode = IsReading != filters.IsReading;
        IsReading = filters.IsReading;

        var expected = Shown();
        if (!isOtherPage && !isOtherMode && _slicers.Count == expected.Count
            && _slicers.Zip(expected, (slicer, filter) => Same(slicer.Saved, filter)).All(same => same)) return;

        var expanded = isOtherPage || isOtherMode ? [] : _slicers.Where(s => s.Filter.IsExpanded).Select(s => (s.Model, s.Filter.Field.Name)).ToList();
        _slicers.Clear();
        foreach (var filter in expected)
        {
            if (Find(filter.Model) is not { } model || model.Metadata.Fields.FirstOrDefault(f => f.Name == filter.Filter.Field) is not { } field) continue;
            var slicer = filter.IsEmpty
                ? Create(model, field, null, DefaultOperator(field))
                : Create(model, field, filter.Filter.Values, filter.Filter.Operator, filter.Filter.Grain);
            slicer.SetAccess(filter.IsLocked, filter.IsHidden, isEditable: !ObeysAccess || !filter.IsLocked);
            slicer.Filter.IsExpanded = slicer.IsEditable && expanded.Contains((slicer.Model, slicer.Filter.Field.Name));
            _slicers.Add(slicer);
        }
    }

    private Slicer Create(ISemanticModel model, FieldDescriptor field, IEnumerable<string?>? values, FilterOperator @operator, DateGrain grain = DateGrain.None,
        Slicer? access = null)
    {
        Slicer? slicer = null;
        var caption = _context!.Models.Count > 1 ? $"{model.Metadata.Caption} › {field.Caption}" : field.Caption;
        slicer = new Slicer(model.Metadata.Name, caption,
            new FilterItem(field, model, () => Apply(slicer!), values, @operator, grain)
            {
                FiltersOthers = _context.Relations.Relations.Any(r => r.To == model.Metadata.Name),
            });
        if (access is not null) slicer.SetAccess(access.IsLocked, access.IsHidden, access.IsEditable);
        slicer.AccessChanged = Apply;
        return slicer;
    }

    private void Apply(Slicer slicer)
    {
        // Replaced while its values were loading
        if (!_slicers.Contains(slicer)) return;
        if (!slicer.IsEditable)
        {
            // Refused, however it was changed: shows what applies again
            _slicers.Clear();
            Sync();
            return;
        }
        Set(slicer.Saved);
    }

    // Amounts are many and all different: a range says more than their list
    private static FilterOperator DefaultOperator(FieldDescriptor field) =>
        field is { IsAggregated: true, DataType: DataType.Number } ? FilterOperator.Range : FilterOperator.In;

    private static bool Same(ReportFilter a, ReportFilter b) =>
        a.Model == b.Model && a.Filter.Field == b.Filter.Field && a.Filter.Operator == b.Filter.Operator
        && a.Filter.Grain == b.Filter.Grain && a.IsLocked == b.IsLocked && a.IsHidden == b.IsHidden
        // The order of a list of values says nothing, the one of a minimum and a maximum does
        && (a.Filter.Operator is FilterOperator.In or FilterOperator.NotIn
            ? new HashSet<string?>(a.Filter.Values).SetEquals(b.Filter.Values)
            : a.Filter.Values.SequenceEqual(b.Filter.Values));
}

/// <summary>A filter of the report or of a page: a field of a model and its checked values.</summary>
public sealed class Slicer(string model, string caption, FilterItem filter) : ObservableObject
{
    private bool _isLocked;
    private bool _isHidden;

    /// <summary>Readers see the filter without changing it (<see cref="ReportFilter.IsLocked"/>).</summary>
    public bool IsLocked
    {
        get => _isLocked;
        set { if (IsEditable && SetProperty(ref _isLocked, value)) AccessChanged?.Invoke(this); }
    }

    /// <summary>Readers do not see the filter (<see cref="ReportFilter.IsHidden"/>).</summary>
    public bool IsHidden
    {
        get => _isHidden;
        set { if (IsEditable && SetProperty(ref _isHidden, value)) AccessChanged?.Invoke(this); }
    }

    /// <summary>Whether whoever uses the list can change what the filter keeps: false for a reader and a locked filter.</summary>
    public bool IsEditable { get; private set; } = true;

    internal Action<Slicer>? AccessChanged { get; set; }

    internal void SetAccess(bool isLocked, bool isHidden, bool isEditable) => (_isLocked, _isHidden, IsEditable) = (isLocked, isHidden, isEditable);

    public string Model { get; } = model;

    public string Caption { get; } = caption;

    public FilterItem Filter { get; } = filter;

    /// <summary>What the filter keeps; null while it keeps everything.</summary>
    public ReportFilter? ToReportFilter() => Filter.ToFilterSpec() is null ? null : Saved;

    /// <summary>The filter as the report has it, <see cref="ReportFilter.Empty"/> while it keeps everything.</summary>
    internal ReportFilter Saved =>
        (Filter.ToFilterSpec() is { } spec ? new ReportFilter(Model, spec) : ReportFilter.Empty(Model, Filter.Field.Name)) with { IsLocked = IsLocked, IsHidden = IsHidden };
}
