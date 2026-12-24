using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The pane of the filters, at three levels: those of the visual being changed (<see cref="DesignerPane.State"/>), those of its page and those
/// of the whole report, which it reads and changes in the inherited <see cref="FilterContext"/>. Fields are dropped on each level; a
/// filter is a card that unfolds into its editor.
/// </summary>
/// <remarks>Its <see cref="FiltersPaneSlots"/> take the <see cref="DesignerPane.State"/> as data context.</remarks>
public class FiltersPane : DesignerPane
{
    public static readonly DependencyProperty FilterContextProperty = VisualView.FilterContextProperty.AddOwner(
        typeof(FiltersPane),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, (d, e) =>
        {
            var pane = (FiltersPane)d;
            pane.PageFilters.FilterContext = pane.ReportFilters.FilterContext = (FilterContext?)e.NewValue;
            pane.FollowReading();
        }));

    private static readonly DependencyPropertyKey IsReadingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsReading), typeof(bool), typeof(FiltersPane), new PropertyMetadata(false));

    public static readonly DependencyProperty IsReadingProperty = IsReadingPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasFiltersPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasFilters), typeof(bool), typeof(FiltersPane), new PropertyMetadata(false));

    public static readonly DependencyProperty HasFiltersProperty = HasFiltersPropertyKey.DependencyProperty;

    public static readonly DependencyProperty SearchProperty = DependencyProperty.Register(
        nameof(Search), typeof(string), typeof(FiltersPane),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((FiltersPane)d).Find()));

    static FiltersPane() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FiltersPane), new FrameworkPropertyMetadata(typeof(FiltersPane)));

    public FiltersPane()
    {
        foreach (var list in new[] { PageFilters, ReportFilters })
            ((INotifyCollectionChanged)list.Slicers).CollectionChanged += (_, _) =>
            {
                Find();
                SetValue(HasFiltersPropertyKey, PageFilters.Slicers.Count + ReportFilters.Slicers.Count > 0);
            };
        foreach (var list in new[] { PageFilters, ReportFilters })
            list.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FilterList.IsReading)) FollowReading(); };
    }

    private void FollowReading() => SetValue(IsReadingPropertyKey, FilterContext?.IsReading == true);

    /// <summary>
    /// Whether the report is read (<see cref="FilterContext.IsReading"/>): the pane shows the filters of the page and of the report that readers see, and
    /// changes only what they keep.
    /// </summary>
    public bool IsReading => (bool)GetValue(IsReadingProperty);

    /// <summary>Whether the page or the report has filters to show.</summary>
    public bool HasFilters => (bool)GetValue(HasFiltersProperty);

    /// <summary>What the user searches for: only the filters whose field or values match show, at every level.</summary>
    public string Search
    {
        get => (string)GetValue(SearchProperty);
        set => SetValue(SearchProperty, value);
    }

    /// <summary>The filters of the page shown.</summary>
    public FilterList PageFilters { get; } = new(FilterLevel.Page);

    /// <summary>The filters of all the pages.</summary>
    public FilterList ReportFilters { get; } = new(FilterLevel.Report);

    public FilterContext? FilterContext
    {
        get => (FilterContext?)GetValue(FilterContextProperty);
        set => SetValue(FilterContextProperty, value);
    }

    protected override void OnStateChanged(DesignerContext? state)
    {
        PageFilters.Context = ReportFilters.Context = state?.Context;
        if (_state is not null) CollectionChangedEventManager.RemoveHandler(_state.Filters, OnFiltersChanged);
        _state = state;
        if (state is not null) CollectionChangedEventManager.AddHandler(state.Filters, OnFiltersChanged);
        Find();
    }

    // Weak: a pane may be shorter-lived than what it edits
    private void OnFiltersChanged(object? sender, NotifyCollectionChangedEventArgs e) => Find();

    private DesignerContext? _state;

    // The filters searched, with their captions: what they keep changes while the user searches (values loaded, filter edited)
    private readonly Dictionary<FilterItem, string> _searched = [];

    private void Find()
    {
        foreach (var filter in _searched.Keys) PropertyChangedEventManager.RemoveHandler(filter, OnFilterChanged, string.Empty);
        _searched.Clear();
        var filters = (_state?.Filters ?? []).Select(f => (Filter: f, f.Caption))
            .Concat(PageFilters.Slicers.Concat(ReportFilters.Slicers).Select(s => (s.Filter, s.Caption)));
        foreach (var (filter, caption) in filters)
        {
            filter.IsFound = IsFound(filter, caption);
            if (string.IsNullOrWhiteSpace(Search)) continue;
            _searched[filter] = caption;
            PropertyChangedEventManager.AddHandler(filter, OnFilterChanged, string.Empty);
        }
    }

    private void OnFilterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not FilterItem filter || !(string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(FilterItem.Summary))
            || !_searched.TryGetValue(filter, out var caption))
            return;
        // The card being edited does not vanish under the user
        filter.IsFound = IsFound(filter, caption) || filter is { IsFound: true, IsExpanded: true };
    }

    // A filter just added shows whatever is searched: the user has to fill it in
    private bool IsFound(FilterItem filter, string caption) => string.IsNullOrWhiteSpace(Search)
        || TextMatch.Matches($"{caption} {filter.Summary}", Search) || filter is { IsExpanded: true, CanClear: false };
}

/// <summary>Names of the <see cref="Slot"/>s of a <see cref="FiltersPane"/>. Their content takes the <see cref="DesignerContext"/> as data context.</summary>
public static class FiltersPaneSlots
{
    /// <summary>The filters of the visual (vertical).</summary>
    public const string VisualFilters = "FiltersPane.VisualFilters";

    /// <summary>The filters of the page (vertical).</summary>
    public const string PageFilters = "FiltersPane.PageFilters";

    /// <summary>The filters of all the pages (vertical).</summary>
    public const string ReportFilters = "FiltersPane.ReportFilters";
}
