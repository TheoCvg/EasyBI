using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf;

/// <summary>
/// Filter bar of a dashboard: global filters (slicers) applied to every visual of the same
/// model, plus a reminder of the current selection (cross-filter) with a way to clear it.
/// It uses the inherited <see cref="FilterContext"/>, as <see cref="VisualView"/> does.
/// </summary>
/// <remarks>
/// Lookless: the default template (in <c>Themes/FilterBar.xaml</c>) shows <see cref="Slicers"/> and
/// <see cref="SelectionDescription"/>, declares the <see cref="FilterBarSlots"/> and acts through
/// <see cref="AddFilterCommand"/>, <see cref="RemoveFilterCommand"/> and <see cref="ClearSelectionCommand"/>.
/// </remarks>
public class FilterBar : Control
{
    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(EasyBIContext), typeof(FilterBar),
        new PropertyMetadata(null, (d, _) => ((FilterBar)d).OnContextChanged()));

    public static readonly DependencyProperty FilterContextProperty = VisualView.FilterContextProperty.AddOwner(
        typeof(FilterBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits,
            (d, e) => ((FilterBar)d).OnFilterContextChanged((FilterContext?)e.OldValue, (FilterContext?)e.NewValue)));

    private static readonly DependencyPropertyKey SelectionDescriptionPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(SelectionDescription), typeof(string), typeof(FilterBar), new PropertyMetadata(null));

    public static readonly DependencyProperty SelectionDescriptionProperty = SelectionDescriptionPropertyKey.DependencyProperty;

    /// <summary>Opens the menu of the dimensions to filter on, under the command source.</summary>
    public static RoutedCommand AddFilterCommand { get; } = new(nameof(AddFilterCommand), typeof(FilterBar));

    /// <summary>Removes a global filter: the parameter (or the data context of the source) is its <see cref="Slicer"/>.</summary>
    public static RoutedCommand RemoveFilterCommand { get; } = new(nameof(RemoveFilterCommand), typeof(FilterBar));

    /// <summary>Clears the current selection (cross-filter).</summary>
    public static RoutedCommand ClearSelectionCommand { get; } = new(nameof(ClearSelectionCommand), typeof(FilterBar));

    private readonly FilterList _filters = new(FilterLevel.Report) { IsForReaders = true };

    static FilterBar() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FilterBar), new FrameworkPropertyMetadata(typeof(FilterBar)));

    public FilterBar()
    {
        CommandBindings.Add(new CommandBinding(AddFilterCommand,
            (_, e) => _filters.OpenAddMenu(e.OriginalSource as UIElement ?? this),
            (_, e) => e.CanExecute = _filters.CanAdd));
        CommandBindings.Add(new CommandBinding(RemoveFilterCommand,
            (_, e) => { if (SlicerOf(e) is { } slicer) _filters.Remove(slicer); },
            (_, e) => e.CanExecute = SlicerOf(e) is { } slicer && _filters.CanRemove(slicer)));
        CommandBindings.Add(new CommandBinding(ClearSelectionCommand,
            (_, _) => FilterContext?.ClearSelection(),
            (_, e) => e.CanExecute = FilterContext?.Selections.Count > 0));
        PropertyChangedEventManager.AddHandler(LocalizedStrings.EasyBI, (_, _) => Dispatcher.InvokeAsync(Describe), string.Empty);
    }

    public EasyBIContext? Context
    {
        get => (EasyBIContext?)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public FilterContext? FilterContext
    {
        get => (FilterContext?)GetValue(FilterContextProperty);
        set => SetValue(FilterContextProperty, value);
    }

    /// <summary>The global filters shown, an empty one included until it is removed.</summary>
    public ReadOnlyObservableCollection<Slicer> Slicers => _filters.Slicers;

    /// <summary>The current selection (cross-filter) in words, or null when nothing is selected.</summary>
    public string? SelectionDescription => (string?)GetValue(SelectionDescriptionProperty);

    private void OnFilterContextChanged(FilterContext? old, FilterContext? current)
    {
        // Weak: the bar may be shorter-lived than the filters
        if (old is not null) WeakEventManager<FilterContext, EventArgs>.RemoveHandler(old, nameof(FilterContext.Changed), OnFiltersUpdated);
        if (current is not null) WeakEventManager<FilterContext, EventArgs>.AddHandler(current, nameof(FilterContext.Changed), OnFiltersUpdated);
        _filters.FilterContext = current;
        Describe();
    }

    private void OnContextChanged()
    {
        _filters.Context = Context;
        Describe();
    }

    private void OnFiltersUpdated(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Describe);

    private void Describe()
    {
        SetValue(SelectionDescriptionPropertyKey,
            FilterContext is not { Selections.Count: > 0 } filters ? null
            : filters.DescribeSelections(model => Context?.FindModel(model)?.Metadata) is { Length: > 0 } description
                ? Strings.Format(Strings.Selection, description)
                : "");
        CommandManager.InvalidateRequerySuggested();
    }

    private static Slicer? SlicerOf(RoutedEventArgs e) =>
        (e as ExecutedRoutedEventArgs)?.Parameter as Slicer
        ?? (e as CanExecuteRoutedEventArgs)?.Parameter as Slicer
        ?? (e.OriginalSource as FrameworkElement)?.DataContext as Slicer;
}
