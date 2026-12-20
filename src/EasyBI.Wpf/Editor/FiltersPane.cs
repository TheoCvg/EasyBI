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
        }));

    static FiltersPane() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FiltersPane), new FrameworkPropertyMetadata(typeof(FiltersPane)));

    /// <summary>The filters of the page shown.</summary>
    public FilterList PageFilters { get; } = new(FilterLevel.Page);

    /// <summary>The filters of all the pages.</summary>
    public FilterList ReportFilters { get; } = new(FilterLevel.Report);

    public FilterContext? FilterContext
    {
        get => (FilterContext?)GetValue(FilterContextProperty);
        set => SetValue(FilterContextProperty, value);
    }

    protected override void OnStateChanged(DesignerContext? state) => PageFilters.Context = ReportFilters.Context = state?.Context;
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
