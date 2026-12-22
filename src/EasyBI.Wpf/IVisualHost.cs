namespace EasyBI.Wpf;

/// <summary>
/// What a renderer gets from where its visual is drawn, next to the <see cref="VisualDescription"/>: the theme, the
/// selection to show, and what to call when the user acts. <see cref="VisualView"/> gives its renderers one;
/// <see cref="VisualHost"/> makes one to call a renderer without a view.
/// </summary>
public interface IVisualHost
{
    /// <summary>The colors to draw with: <see cref="BiTheme.ColorOf(ColorRef)"/> gives those the description names.</summary>
    BiTheme Theme { get; }

    /// <summary>
    /// Elements selected in this visual (cross-filtering): the renderer draws them as usual and dims the others (see
    /// <see cref="SelectionFilters"/>). A <see cref="CategorySelection"/> without a series covers every series of its
    /// category. Null when nothing is selected in this visual.
    /// </summary>
    IReadOnlyList<DataSelection>? Highlight { get; }

    /// <summary>False when a click selects nothing (designer preview, export...): no hand cursor.</summary>
    bool CanSelect { get; }

    /// <summary>Called when the user clicks an element.</summary>
    void Select(DataSelection element);

    /// <summary>False when the visual has no menu: the right button stays the library's.</summary>
    bool HasMenu { get; }

    /// <summary>
    /// Called when the user asks for the menu of an element (a right click), null for none under the pointer; the host
    /// then opens the menu of the visual for it. A renderer that does not call it lets the host open the menu of the
    /// visual as a whole.
    /// </summary>
    void OpenMenu(DataSelection? element);

    /// <summary>
    /// The content of the tooltip of a category, for the hovered series (indexes in
    /// <see cref="VisualDescription.Series"/>): EasyBI's, with the application's changes; null shows none.
    /// </summary>
    TooltipContent? TooltipFor(int category, IReadOnlyList<int> series);

    /// <summary>
    /// The pages of the legend, when the host shows a pager: a renderer whose legend has no room for all its entries
    /// shows the page of the pager (<see cref="ChartFitting.LegendEntries"/>). Null: every entry shows.
    /// </summary>
    LegendPager? LegendPager { get; }
}

/// <summary>A host made of the parts it is given, with EasyBI's tooltips.</summary>
public sealed class VisualHost(VisualDescription visual, BiTheme? theme = null) : IVisualHost
{
    public BiTheme Theme { get; } = theme ?? BiTheme.Default;

    public IReadOnlyList<DataSelection>? Highlight { get; init; }

    /// <summary>What a click does; null when the visual is not interactive.</summary>
    public Action<DataSelection>? Selected { get; init; }

    /// <summary>What a right click does; null when the visual has no menu.</summary>
    public Action<DataSelection?>? MenuAsked { get; init; }

    /// <summary>The content of the tooltips; null for EasyBI's (<see cref="Tooltips.Build"/>).</summary>
    public Func<int, IReadOnlyList<int>, TooltipContent?>? Tooltip { get; init; }

    public LegendPager? LegendPager { get; init; }

    public bool CanSelect => Selected is not null;

    public bool HasMenu => MenuAsked is not null;

    public void Select(DataSelection element) => Selected?.Invoke(element);

    public void OpenMenu(DataSelection? element) => MenuAsked?.Invoke(element);

    public TooltipContent? TooltipFor(int category, IReadOnlyList<int> series) =>
        Tooltip is { } content ? content(category, series) : Tooltips.Build(visual, Theme, category, series);
}
