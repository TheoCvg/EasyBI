using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EasyBI.Wpf.Dashboard.Behaviors;
using EasyBI.Wpf.Renderers;
using EasyBI.Wpf.Resources;
using Microsoft.Win32;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Dashboard;

/// <summary>How <see cref="DashboardView.Select(IEnumerable{DashboardItem}, DashboardSelectionMode)"/> combines with the current selection.</summary>
public enum DashboardSelectionMode
{
    /// <summary>The items become the selection.</summary>
    Replace,

    /// <summary>The items are added to the selection.</summary>
    Add,

    /// <summary>Selected items are unselected, the others selected (Ctrl+click).</summary>
    Toggle,
}

/// <summary>
/// Dashboard that end users arrange: a <see cref="DashboardPanel"/> of <see cref="DashboardItem"/>s showing visuals,
/// texts and images. The view owns the content and the save format (<see cref="Report"/>); every interaction (the
/// "+" buttons, moving, resizing, toolbars, band menus, in-place text editing, undo/redo...) is a behavior from
/// <see cref="Behaviors"/>, attached by default and replaceable one by one.
/// </summary>
/// <remarks>
/// Hooks for applications: the <c>...Requested</c> events replace the built-in dialogs, <see cref="ItemRemoving"/>
/// can veto a removal, <see cref="Changed"/> reports every change, <see cref="DashboardCommands"/> trigger the actions
/// from custom templates, and the public methods (<see cref="AddNextTo"/>, <see cref="SetVisual"/>...) drive the view
/// from code. Set <see cref="UseDefaultBehaviors"/> to false to pick the behaviors yourself.
/// <para>
/// The view is lookless: its default template (in <c>Themes/DashboardView.xaml</c>) shows the <see cref="Panel"/> in a
/// scroll viewer, under an adorner layer where the behaviors draw, and declares the <see cref="DashboardSlots"/>. The view
/// owns the panel, so the items exist before the template is applied.
/// </para>
/// </remarks>
public partial class DashboardView : Control
{
    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(EasyBIContext), typeof(DashboardView),
        new PropertyMetadata(null, (d, e) => ((DashboardView)d).OnContextChanged((EasyBIContext?)e.OldValue, (EasyBIContext?)e.NewValue)));

    /// <summary>The report (two-way), of which the dashboard shows a page. Setting it shows another report.</summary>
    public static readonly DependencyProperty ReportProperty = DependencyProperty.Register(
        nameof(Report), typeof(ReportDefinition), typeof(DashboardView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((DashboardView)d).OnReportChanged((ReportDefinition?)e.NewValue)));

    /// <summary>
    /// The page shown, by its id (two-way); the first one when the report has no such page. Showing another page is not a change of
    /// the report: the history of changes goes on.
    /// </summary>
    public static readonly DependencyProperty PageIdProperty = DependencyProperty.Register(
        nameof(PageId), typeof(string), typeof(DashboardView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((DashboardView)d).OnPageIdChanged()));

    /// <summary>Read-only dashboard: no editing chrome, no editing command. Inherited, so item templates can use it.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.RegisterAttached(
        "IsReadOnly", typeof(bool), typeof(DashboardView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, (d, e) =>
        {
            // A read-only dashboard has no selection to act on
            if (d is DashboardView view && (bool)e.NewValue) view.UnselectAll();
            CommandManager.InvalidateRequerySuggested();
        }, (d, value) => d is DashboardView view ? view.CoerceReadOnly((bool)value) : value));

    /// <summary>
    /// True (default): only the visuals of the items in or near the visible part of the dashboard query their data (see
    /// <see cref="DashboardItem.IsInViewport"/>); the others do when they scroll into view. False loads every visual
    /// (to print or export the whole dashboard, for instance).
    /// </summary>
    public static readonly DependencyProperty LoadsVisibleItemsOnlyProperty = DependencyProperty.Register(
        nameof(LoadsVisibleItemsOnly), typeof(bool), typeof(DashboardView),
        new PropertyMetadata(true, (d, _) => ((DashboardView)d).UpdateViewport()));

    /// <summary>How far beyond the visible part items load ahead, in viewport sizes (one by default: a screen above and below).</summary>
    public static readonly DependencyProperty ViewportMarginProperty = DependencyProperty.Register(
        nameof(ViewportMargin), typeof(double), typeof(DashboardView),
        new PropertyMetadata(1d, (d, _) => ((DashboardView)d).UpdateViewport()), v => (double)v >= 0);

    public static readonly DependencyProperty UseDefaultBehaviorsProperty = DependencyProperty.Register(
        nameof(UseDefaultBehaviors), typeof(bool), typeof(DashboardView), new PropertyMetadata(true));

    private ReportDefinition _report = new();
    private ReportPage _page = new();
    // There is no report yet: the page is an empty one
    private bool _isBlank = true;
    private IReadOnlyList<CalculatedMeasure>? _pendingMeasures;
    private IReadOnlyList<ReportVariable>? _pendingVariables;
    private ReportDefinition? _pendingReport;
    private ReportDefinition _committed = new();
    // Asked for while an edit is open: shown once it ends
    private string? _nextPageId;
    private int _editDepth;
    private bool _pushing;
    private bool _behaviorsAttached;
    private readonly ObservableCollection<DashboardItem> _selected = [];
    private ScrollViewer? _viewer;
    private bool _viewportQueued;
    private bool _isLoadedOnce;
    private bool _isLoading;
    // The report is only read: it stays as it is, whatever changes what shows
    private bool _isReading;
    private bool _staysReadOnly;
    // For good, whatever context comes next
    private bool _isForbidden;
    private string? _readState;

    static DashboardView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DashboardView), new FrameworkPropertyMetadata(typeof(DashboardView)));
        // The page of a report is drawn on the background of its theme, whatever the one of the view
        BackgroundProperty.OverrideMetadata(typeof(DashboardView), new FrameworkPropertyMetadata
        {
            CoerceValueCallback = (d, value) => ((DashboardView)d).PageBackground() ?? value,
        });
    }

    public DashboardView()
    {
        SetResourceReference(BackgroundProbeProperty, EasyBITheme.BackgroundBrushKey);
        Panel = new DashboardPanel();
        SelectedItems = new ReadOnlyObservableCollection<DashboardItem>(_selected);
        // A logical child: it inherits the view's properties and resources wherever the template shows it
        AddLogicalChild(Panel);
        // Keyboard shortcuts (Ctrl+Z...) need the focus inside the view
        Focusable = true;
        FocusVisualStyle = null;
        Panel.ArrangementChanged += (_, _) =>
        {
            FollowLayoutKind();
            Commit();
        };
        Panel.Arranged += (_, _) => QueueViewportUpdate();
        BindCommands();
        Show(new ReportDefinition());
        Loaded += (_, _) => AttachDefaultBehaviors();
    }

    /// <summary>Raised after every change made through the dashboard (not after <see cref="Load"/>).</summary>
    public event EventHandler<DashboardChangedEventArgs>? Changed;

    /// <summary>Raised after <see cref="Load"/> showed another report (undo histories start over).</summary>
    public event EventHandler? ReportLoaded;

    /// <summary>Raised before another page shows, while the items of the current one are still there: to keep what is being typed in them.</summary>
    public event EventHandler? PageChanging;

    /// <summary>Raised before a visual is created or edited.</summary>
    public event EventHandler<EditVisualRequestedEventArgs>? EditVisualRequested;

    /// <summary>Raised before an image is picked.</summary>
    public event EventHandler<ImageRequestedEventArgs>? ImageRequested;

    /// <summary>Raised when a text should be edited.</summary>
    public event EventHandler<TextEditRequestedEventArgs>? TextEditRequested;

    /// <summary>Raised before an item is removed.</summary>
    public event EventHandler<ItemRemovingEventArgs>? ItemRemoving;

    /// <summary>Raised after <see cref="SelectedItems"/> changed.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Raised whenever <see cref="Report"/> follows the dashboard: a change, an undo, another page or report.</summary>
    internal event EventHandler? Updated;

    public EasyBIContext? Context
    {
        get => (EasyBIContext?)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public ReportDefinition? Report
    {
        get => (ReportDefinition?)GetValue(ReportProperty);
        set => SetValue(ReportProperty, value);
    }

    public string? PageId
    {
        get => (string?)GetValue(PageIdProperty);
        set => SetValue(PageIdProperty, value);
    }

    public bool LoadsVisibleItemsOnly
    {
        get => (bool)GetValue(LoadsVisibleItemsOnlyProperty);
        set => SetValue(LoadsVisibleItemsOnlyProperty, value);
    }

    public double ViewportMargin
    {
        get => (double)GetValue(ViewportMarginProperty);
        set => SetValue(ViewportMarginProperty, value);
    }

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public static bool GetIsReadOnly(DependencyObject element) => (bool)element.GetValue(IsReadOnlyProperty);

    public static void SetIsReadOnly(DependencyObject element, bool value) => element.SetValue(IsReadOnlyProperty, value);

    /// <summary>
    /// True (default) attaches <see cref="CreateDefaultBehaviors"/> when the view loads, except the types already in
    /// <c>Interaction.Behaviors</c>: declaring one there replaces its default.
    /// </summary>
    public bool UseDefaultBehaviors
    {
        get => (bool)GetValue(UseDefaultBehaviorsProperty);
        set => SetValue(UseDefaultBehaviorsProperty, value);
    }

    /// <summary>The panel arranging the items; the template shows it (<c>Content="{Binding Panel, RelativeSource={RelativeSource TemplatedParent}}"</c>).</summary>
    public DashboardPanel Panel { get; }

    protected override System.Collections.IEnumerator LogicalChildren => new[] { Panel }.GetEnumerator();

    /// <summary>Items in the panel.</summary>
    public IEnumerable<DashboardItem> Items => Panel.Children.OfType<DashboardItem>();

    /// <summary>
    /// The selected items, in the order they were selected (see <see cref="Select(IEnumerable{DashboardItem}, DashboardSelectionMode)"/>).
    /// <see cref="Behaviors.SelectionBehavior"/> selects them with the mouse and the keyboard; the selection commands act on them.
    /// Not to be confused with the cross-filter selection of a visual (<see cref="EasyBI.FilterContext.Selections"/>).
    /// </summary>
    public ReadOnlyObservableCollection<DashboardItem> SelectedItems { get; }

    /// <summary>Largest image the built-in picker embeds, in bytes (2 MB by default).</summary>
    public int MaxImageBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>The behaviors attached by default, in a new instance each time.</summary>
    public static IReadOnlyList<Behavior> CreateDefaultBehaviors() =>
    [
        // First: it takes the button that drags the page
        new ZoomPanBehavior(),
        new AddButtonsBehavior(),
        new FreeSpaceBehavior(),
        new FieldDropBehavior(),
        new MoveBehavior(),
        new FreeLayoutBehavior(),
        new ResizeBehavior(),
        new ItemToolbarBehavior(),
        new SelectionBehavior(),
        new KeyboardLayoutBehavior(),
        new BandMenuBehavior(),
        new BandScrollBehavior(),
        new EnlargeBehavior(),
        new TextEditBehavior(),
        new UndoRedoBehavior(),
    ];

    /// <summary>The item containing an element (or the element itself), if any.</summary>
    public static DashboardItem? ItemOf(DependencyObject? element)
    {
        while (element is not null and not DashboardItem)
            element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        return element as DashboardItem;
    }

    // --- Report ---

    /// <summary>
    /// Shows a page of a report (<see cref="PageId"/>). Visuals its layout does not place are added at the end; layout items referencing
    /// a missing visual become empty. Items showing the same visual as before are kept, so they do not query again.
    /// </summary>
    public void Load(ReportDefinition report)
    {
        // The report's columns, calculated measures, variables, comparisons and hierarchies become the context's, before its visuals query them
        if (Context is { } context)
        {
            context.Columns.Load(report.Columns);
            context.Measures.Load(report.Measures);
            context.Variables.Load(report.Variables);
            context.Comparisons.Load(report.ComparisonPeriods, report.ComparisonOutputs);
            context.Hierarchies.Load(report.Hierarchies);
        }
        else (_pendingMeasures, _pendingVariables, _pendingReport) = (report.Measures, report.Variables, report);
        // Another report than the one zoomed shows as it says
        _isLoading = true;
        if (_isLoadedOnce) Zoom = null;
        _isLoading = false;
        _framedFor = null;
        _isLoadedOnce = true;
        _isBlank = report.Pages.Count == 0;
        Show(report);
        ReportLoaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Puts the dashboard back to a previous state (undo/redo): like <see cref="Load"/>, without starting a new history.
    /// Calculated measures and variables are left as they are: undoing a move must not remove a measure created since,
    /// nor put a parameter back to an older value.
    /// </summary>
    /// <param name="report">The report as it was.</param>
    /// <param name="pageId">The page to show, such as the one the change was made on (<see cref="DashboardChangedEventArgs.PageId"/>); null for the current one.</param>
    public void Restore(ReportDefinition report, string? pageId = null)
    {
        if (IsFrozen) return;
        if (pageId is not null && pageId != _page.Id) PageChanging?.Invoke(this, EventArgs.Empty);
        Show(report, pageId ?? _page.Id);
    }

    private void Show(ReportDefinition report) => Show(report, PageId);

    private void Show(ReportDefinition report, string? pageId)
    {
        _nextPageId = null;
        Apply(report, pageId);
        _committed = Capture();
        _readState = IsFrozen ? ShownState() : null;
        PushReport();
        PruneSelection();
    }

    // Shows a report without making it the committed state: a change made this way is reported by Commit
    private void Apply(ReportDefinition report, string? pageId)
    {
        // Pages are found by their id: copied by hand in the file, one may have that of another
        if (report.Pages.Select(p => p.Id).Distinct().Count() < report.Pages.Count)
        {
            var ids = new HashSet<string>();
            report = report with { Pages = [.. report.Pages.Select(p => ids.Add(p.Id) ? p : p with { Id = Guid.NewGuid().ToString("N") })] };
        }
        var page = report.Pages.FirstOrDefault(p => p.Id == pageId) ?? report.Pages.FirstOrDefault() ?? NewPage();
        _report = report.Pages.Count > 0 ? report : report with { Pages = [page] };
        ApplyReportTheme();
        var isOther = page.Id != _page.Id;
        _page = page;
        var visuals = page.Visuals.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First());
        var layout = PageLayoutEngine.Place(page.Layout, page.Visuals.Select(v => v.Id));
        var existing = Items.Where(i => i.Visual is not null).GroupBy(i => i.Visual!.Id).ToDictionary(g => g.Key, g => g.First());

        _editDepth++;
        try
        {
            DashboardLayout.SetLayout(Panel, layout, item =>
            {
                var visual = item.VisualId is { } id ? visuals.GetValueOrDefault(id) : null;
                if (visual is not null && existing.Remove(visual.Id, out var kept))
                {
                    kept.Visual = visual;
                    return kept;
                }
                return NewItem(visual);
            });
            // Once the items are those of the page: whoever follows the filters may read the report.
            // What was selected on another page filters this one no more
            if (isOther) Filters?.ClearSelection();
            Filters?.LoadPage(page);
        }
        finally
        {
            _editDepth--;
        }
    }

    private FilterContext? Filters => VisualView.GetFilterContext(this);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // A page to read ends with its visuals
        if (e.Property == IsReadOnlyProperty)
        {
            QueueViewportUpdate();
            ReadOnlyChanged?.Invoke(this, EventArgs.Empty);
        }
        if (e.Property == EasyBITheme.ReportThemeProperty)
        {
            CoerceValue(BackgroundProperty);
            ReportThemeChanged?.Invoke(this, EventArgs.Empty);
        }
        if (e.Property == EnlargedItemProperty) EnlargedItemChanged?.Invoke(this, EventArgs.Empty);
        if (e.Property != VisualView.FilterContextProperty) return;
        // The filters may come after the report, and those left behind no longer show this page
        if (e.OldValue is FilterContext old)
        {
            WeakEventManager<FilterContext, EventArgs>.RemoveHandler(old, nameof(FilterContext.PageFiltersEdited), OnPageFiltersEdited);
            old.LoadPage(null);
        }
        if (e.NewValue is FilterContext filters)
        {
            filters.LoadPage(_page);
            // Weak: the filters may be shared by the application
            WeakEventManager<FilterContext, EventArgs>.AddHandler(filters, nameof(FilterContext.PageFiltersEdited), OnPageFiltersEdited);
        }
    }

    // The user filters the page: a change of it like another
    private void OnPageFiltersEdited(object? sender, EventArgs e)
    {
        // Two dashboards may share their filters: those of the page of the other one are not this page's
        // Read-only, the user filters what shows without changing the report
        if (sender is not FilterContext filters || filters.PageId != _page.Id || IsReadOnly || IsFrozen || filters.IsReading) return;
        _page = _page with { Filters = filters.PageFilters };
        _report = _report with { Pages = [.. _report.Pages.Select(p => p.Id == _page.Id ? p with { Filters = _page.Filters } : p)] };
        Commit();
    }

    /// <summary>Changes the filters of the whole report, as one change. They are saved only: the <see cref="EasyBI.FilterContext"/> applies them.</summary>
    internal void SetReportFilters(IReadOnlyList<ReportFilter> filters)
    {
        if (IsFrozen) return;
        _report = _report with { Filters = filters };
        Commit();
    }

    // --- Theme ---

    /// <summary>
    /// Gives the report another theme (<see cref="ReportDefinition.Theme"/>), as one change; null for the application's look. The visuals are drawn
    /// again with their data.
    /// </summary>
    public void SetReportTheme(ReportTheme? theme)
    {
        if (IsFrozen) return;
        _report = _report with { Theme = theme };
        ApplyReportTheme();
        Commit();
    }

    /// <summary>Raised when the page shows with another theme.</summary>
    internal event EventHandler? ReportThemeChanged;

    // Without a theme, the report takes the one the application set around the view, if any
    private void ApplyReportTheme()
    {
        if (_report.Theme is not { } theme) ClearValue(EasyBITheme.ReportThemeProperty);
        else if (ReadLocalValue(EasyBITheme.ReportThemeProperty) is not ReportTheme shown || !ReportTheme.AreSame(shown, theme)) EasyBITheme.SetReportTheme(this, theme);
    }

    // The page of a theme with dark colors follows an application that becomes dark
    private static readonly DependencyProperty BackgroundProbeProperty = DependencyProperty.Register(
        "BackgroundProbe", typeof(object), typeof(DashboardView), new PropertyMetadata(null, (d, _) => d.CoerceValue(BackgroundProperty)));

    private Brush? PageBackground() =>
        EasyBITheme.GetReportTheme(this)?.PageBackground(EasyBITheme.IsDark(this)) is { } color ? ThemeColor.Brush(BiTheme.Default, color) : null;

    // --- Pages ---

    /// <summary>Adds a page after the one shown and shows it, as one change.</summary>
    /// <param name="title">Its title; null for "Page n", n its position (or the next number no tab shows).</param>
    public ReportPage AddPage(string? title = null)
    {
        EndTyping();
        var report = Capture();
        var index = IndexOfPage(report, _page.Id) + 1;
        var page = NewPage() with { Title = title ?? FreeTitle(report, index, Strings.PageDefaultTitle, index + 1) };
        ChangePages(report => ReportPages.Insert(report, page, index), page.Id, _page.Id);
        return page;
    }

    /// <summary>Copies a page, its visuals, filters and layout, after it and shows the copy, as one change.</summary>
    /// <returns>The copy; null when the report has no such page.</returns>
    public ReportPage? DuplicatePage(string pageId)
    {
        EndTyping();
        var report = Capture();
        if (report.Pages.FirstOrDefault(p => p.Id == pageId) is not { } page) return null;
        var index = IndexOfPage(report, pageId) + 1;
        var title = string.IsNullOrEmpty(page.Title) ? null : page.Title.Replace("{", "{{").Replace("}", "}}");
        var copy = ReportPages.Copy(page, FreeTitle(report, index, title is null ? Strings.PageDefaultTitle : Strings.Format(Strings.PageCopyTitle, title, "{0}"), title is null ? 1 : 2));
        ChangePages(r => ReportPages.Insert(r, copy, index), copy.Id, _page.Id);
        return copy;
    }

    /// <summary>Changes the title of a page, as one change.</summary>
    public void RenamePage(string pageId, string title)
    {
        EndTyping();
        ChangePages(report => ReportPages.Rename(report, pageId, title), _page.Id, _page.Id);
    }

    /// <summary>Moves a page to <paramref name="index"/> among the others, as one change.</summary>
    public void MovePage(string pageId, int index)
    {
        EndTyping();
        ChangePages(report => ReportPages.Move(report, pageId, index), _page.Id, _page.Id);
    }

    /// <summary>Removes a page, as one change; the next one shows if it was showing. The last page of a report stays.</summary>
    public void RemovePage(string pageId)
    {
        EndTyping();
        var report = Capture();
        // The last page stays, and so does one with a locked visual
        if (!ReportPages.CanRemove(report, pageId)) return;
        var index = IndexOfPage(report, pageId);
        var shown = pageId != _page.Id ? _page.Id : report.Pages[index + 1 < report.Pages.Count ? index + 1 : index - 1].Id;
        ChangePages(r => ReportPages.Remove(r, pageId), shown, pageId);
    }

    private static int IndexOfPage(ReportDefinition report, string pageId) => report.Pages.ToList().FindIndex(p => p.Id == pageId);

    // A title no tab shows once a page is at `index`: those without one show "Page n", n their position then
    private static string FreeTitle(ReportDefinition report, int index, string format, int first)
    {
        var shown = report.Pages.Select((p, i) => string.IsNullOrEmpty(p.Title)
            ? Strings.Format(Strings.PageDefaultTitle, i < index ? i + 1 : i + 2)
            : p.Title);
        return ReportPages.FreeTitle(shown, format, first);
    }

    // A text being typed belongs to the page as it is: it becomes a change before the pages change
    private void EndTyping()
    {
        foreach (var typing in Interaction.GetBehaviors(this).OfType<TextEditBehavior>()) typing.End(commit: true);
    }

    // A change of the pages, shown on the page `shown`; undone and redone on the page `changed` (the one the user was on, for a new page)
    private void ChangePages(Func<ReportDefinition, ReportDefinition> change, string shown, string changed)
    {
        if (IsFrozen) return;
        if (_editDepth > 0) throw new InvalidOperationException("The pages of a report change outside of an edit (BeginEdit).");
        var before = Capture();
        var after = change(before);
        if (ReportSerializer.Serialize(after) == ReportSerializer.Serialize(before)) return;
        if (shown != _page.Id) PageChanging?.Invoke(this, EventArgs.Empty);
        _isBlank = false;
        Show(after, shown);
        Changed?.Invoke(this, new DashboardChangedEventArgs(before, _committed, changed) { PageIdAfter = shown });
    }

    // --- Reading ---

    /// <summary>
    /// Whether changes of the report are refused, however they are made: the controls that make them are not shown either, but a tool may show
    /// them. A report that <see cref="IsReadOnly"/> alone protects from the user can still be changed by the application.
    /// </summary>
    internal bool IsFrozen => _isReading || IsForbidden;

    private bool IsForbidden => _isForbidden || Context?.CanEditReports == false;

    /// <summary>What <see cref="IsReadOnly"/> was set to, or inherits, or what the application's configuration says, whatever keeps it true.</summary>
    internal bool AsksReadOnly { get; private set; }

    /// <summary>Raised when <see cref="IsReadOnly"/> or <see cref="AsksReadOnly"/> changes.</summary>
    internal event EventHandler? ReadOnlyChanged;

    private bool CoerceReadOnly(bool asked)
    {
        var stays = _staysReadOnly || IsForbidden;
        asked |= Context?.Editor.IsReadOnly == true;
        if (AsksReadOnly != asked)
        {
            AsksReadOnly = asked;
            // Nothing else tells it. Later: the property is being changed.
            if (stays) Dispatcher.InvokeAsync(() => ReadOnlyChanged?.Invoke(this, EventArgs.Empty));
        }
        return asked || stays;
    }

    /// <summary>Whether the report is read or edited, for its editor.</summary>
    /// <param name="isReading">Whether the report stays as it is.</param>
    /// <param name="staysReadOnly">Whether <see cref="IsReadOnly"/> stays true too, whatever it is set to.</param>
    internal void SetReading(bool isReading, bool staysReadOnly)
    {
        if (isReading && !_isReading)
        {
            EndTyping();
            // Variables and measures change without telling the page: they are changes of whoever edited. An open edit is left out.
            if (_editDepth == 0) Commit();
            else if (!IsForbidden) Show(_committed, _page.Id);
            Freeze();
        }
        (_isReading, _staysReadOnly) = (isReading, staysReadOnly);
        CoerceValue(IsReadOnlyProperty);
    }

    private void Freeze()
    {
        _report = _committed;
        _page = _report.Pages.FirstOrDefault(p => p.Id == _page.Id) ?? _page;
        _readState = ShownState();
    }

    // The visuals of the page and where they are, as they show
    private string ShownState()
    {
        var layout = DashboardLayout.GetLayout(Panel, e => (e as DashboardItem)?.Visual?.Id);
        return ReportSerializer.Serialize(new ReportDefinition
        {
            Pages = [new ReportPage { Id = "", Layout = layout, Visuals = [.. Items.Select(i => i.Visual).OfType<VisualDefinition>().OrderBy(v => v.Id, StringComparer.Ordinal)] }],
        });
    }

    /// <summary>The current report, with the page shown as it is now.</summary>
    public ReportDefinition Capture()
    {
        if (IsFrozen) return _report;
        var layout = DashboardLayout.GetLayout(Panel, e => (e as DashboardItem)?.Visual?.Id);
        // Visuals are saved in reading order
        var visuals = Enumerable.Range(0, Panel.BandCount).SelectMany(Panel.ChildrenOf)
            .OfType<DashboardItem>().Select(i => i.Visual).OfType<VisualDefinition>()
            .Select(v => Context?.Clean(v) ?? v).ToArray();
        var measures = Context?.Measures.Measures.ToArray() ?? _pendingMeasures ?? _report.Measures;
        // Values imposed for a while (the report the user came from) are not saved
        var variables = Context?.Variables.SavedVariables ?? _pendingVariables ?? _report.Variables;
        var periods = Context?.Comparisons.Periods.ToArray() ?? (_pendingReport ?? _report).ComparisonPeriods;
        var outputs = Context?.Comparisons.Outputs.ToArray() ?? (_pendingReport ?? _report).ComparisonOutputs;
        var columns = Context?.Columns.Columns.ToArray() ?? (_pendingReport ?? _report).Columns;
        var hierarchies = Context?.Hierarchies.Hierarchies.ToArray() ?? (_pendingReport ?? _report).Hierarchies;
        return _report with
        {
            Pages =
            [
                .. _report.Pages.Select(p => p.Id == _page.Id
                    ? p with { Visuals = visuals, Layout = layout }
                    : p with { Visuals = [.. p.Visuals.Select(v => Context?.Clean(v) ?? v)] }),
            ],
            Columns = columns, Measures = measures, Variables = variables, Hierarchies = hierarchies, ComparisonPeriods = periods, ComparisonOutputs = outputs,
        };
    }

    /// <summary>
    /// Groups several changes into one (one <see cref="Changed"/>, one undo step). Changes made while an edit is open,
    /// such as the live preview of a drag, are only reported when it is committed; cancelling puts the dashboard back.
    /// </summary>
    public DashboardEdit BeginEdit()
    {
        _editDepth++;
        return new DashboardEdit(this);
    }

    internal void EndEdit(bool commit)
    {
        _editDepth--;
        if (_editDepth > 0) return;
        // Its bounds waited for the end
        if (Panel.IsFree) QueueViewportUpdate();
        var next = _nextPageId;
        if (commit) Commit();
        else Show(_committed, _page.Id);
        if (next is null || next == _page.Id) return;
        PageChanging?.Invoke(this, EventArgs.Empty);
        Show(Capture(), next);
    }

    /// <summary>Reports the current state as a change if it differs from the last one.</summary>
    public void Commit()
    {
        if (_editDepth > 0) return;
        if (IsFrozen)
        {
            // Refused: the page is put back
            if (_readState != ShownState()) Show(_report, _page.Id);
            return;
        }
        var after = Capture();
        var before = _committed;
        PruneSelection();
        if (ReportSerializer.Serialize(after) == ReportSerializer.Serialize(before)) return;
        _committed = after;
        _isBlank = false;
        PushReport();
        Changed?.Invoke(this, new DashboardChangedEventArgs(before, after, _page.Id) { ContinuesPrevious = _continuesPrevious });
    }

    private void OnReportChanged(ReportDefinition? report)
    {
        if (!_pushing) Load(report ?? new ReportDefinition());
    }

    private void OnPageIdChanged()
    {
        if (_pushing) return;
        var asked = PageId;
        if (_editDepth > 0)
        {
            _nextPageId = asked;
            return;
        }
        if (asked == _page.Id) return;
        PageChanging?.Invoke(this, EventArgs.Empty);
        Show(Capture(), asked);
    }

    private void PushReport()
    {
        _pushing = true;
        try
        {
            SetCurrentValue(ReportProperty, _committed);
            // Asked for before there is a report, a page stays asked for
            if (!_isBlank || PageId is null) SetCurrentValue(PageIdProperty, _page.Id);
        }
        finally
        {
            _pushing = false;
        }
        Updated?.Invoke(this, EventArgs.Empty);
    }

    private void OnEditorChanged(object? sender, EventArgs e)
    {
        CoerceValue(IsReadOnlyProperty);
        EditorChanged?.Invoke(this, EventArgs.Empty);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Raised when what the application lets the user do changes (<see cref="EasyBIContext.Editor"/>).</summary>
    internal event EventHandler? EditorChanged;

    private void OnContextChanged(EasyBIContext? old, EasyBIContext? context)
    {
        // Weak: the context usually lives as long as the application
        if (old is not null) WeakEventManager<EasyBIContext, EventArgs>.RemoveHandler(old, nameof(EasyBIContext.EditorChanged), OnEditorChanged);
        if (context is not null) WeakEventManager<EasyBIContext, EventArgs>.AddHandler(context, nameof(EasyBIContext.EditorChanged), OnEditorChanged);
        if (context?.CanEditReports == false)
        {
            Freeze();
            _isForbidden = true;
        }
        CoerceValue(IsReadOnlyProperty);
        // A report loaded before the context brought its calculated measures and variables
        if (context is not null && _pendingMeasures is { } measures)
        {
            _pendingMeasures = null;
            context.Measures.Load(measures);
        }
        if (context is not null && _pendingVariables is { } variables)
        {
            _pendingVariables = null;
            context.Variables.Load(variables);
        }
        if (context is not null && _pendingReport is { } report)
        {
            _pendingReport = null;
            context.Columns.Load(report.Columns);
            context.Comparisons.Load(report.ComparisonPeriods, report.ComparisonOutputs);
            context.Hierarchies.Load(report.Hierarchies);
        }
        foreach (var item in Items) item.Context = context;
    }

    // Out of view until the panel placed it, so that a new item does not query before knowing where it is
    private DashboardItem NewItem(VisualDefinition? visual) => new() { Visual = visual, Context = Context, IsInViewport = !LoadsVisibleItemsOnly };

    // --- Loading the visible items ---

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Moved by anything but its framing (the wheel, a scroll bar, a drag near the edge), the page stays there from now on. Shortened, it
        // may only have been brought back to its end.
        var isResized = e.ExtentWidthChange != 0 || e.ExtentHeightChange != 0 || e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0;
        if (!_isFraming && _viewer is { } viewer && e.OriginalSource == viewer
            && (e.HorizontalChange != 0 && (!isResized || viewer.HorizontalOffset < viewer.ScrollableWidth - 1)
                || e.VerticalChange != 0 && (!isResized || viewer.VerticalOffset < viewer.ScrollableHeight - 1)))
            _isFramed = false;
        QueueViewportUpdate();
        PageScrolled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when the page moves in its room.</summary>
    internal event EventHandler? PageScrolled;

    // Once per layout pass: arranging the items may move them again
    private void QueueViewportUpdate()
    {
        if (_viewportQueued) return;
        _viewportQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _viewportQueued = false;
            // The first time, the panel only finds its scroll viewer now
            UpdateScale();
            ScrollToFrame();
            UpdateViewport();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Marks the items in or near the visible part of the dashboard (<see cref="DashboardItem.IsInViewport"/>).</summary>
    public void UpdateViewport()
    {
        // Under a visual, the page is as it was left
        if (EnlargedItem is not null) return;
        var viewport = Viewport();
        foreach (var item in Items)
        {
            var bounds = Panel.GetItemBounds(item);
            item.IsInViewport = !LoadsVisibleItemsOnly || (!bounds.IsEmpty && viewport is { } area && area.IntersectsWith(bounds));
        }
    }

    // The scroll viewer showing the panel, if the template has one: looked up once the panel is in it, and followed
    private ScrollViewer? ScrollViewerOfPanel()
    {
        if (_viewer is not null && Panel.IsDescendantOf(_viewer)) return _viewer;
        if (_viewer is not null) _viewer.ScrollChanged -= OnScrollChanged;
        _viewer = null;
        for (var element = VisualTreeHelper.GetParent(Panel); element is not null && element != this; element = VisualTreeHelper.GetParent(element))
        {
            if (element is not ScrollViewer viewer) continue;
            _viewer = viewer;
            viewer.ScrollChanged += OnScrollChanged;
            break;
        }
        return _viewer;
    }

    // The visible part of the panel, grown by the margin; null before the panel is shown
    private Rect? Viewport()
    {
        if (!Panel.IsVisible) return null;
        var viewer = ScrollViewerOfPanel();
        var visible = viewer is null
            ? new Rect(Panel.RenderSize)
            : DragAndDrop.AutoScroller.ViewportOf(viewer, Panel);
        var margin = ViewportMargin;
        visible.Inflate(visible.Width * margin, visible.Height * margin);
        return visible;
    }

    private void AttachDefaultBehaviors()
    {
        if (_behaviorsAttached || !UseDefaultBehaviors) return;
        _behaviorsAttached = true;
        var behaviors = Interaction.GetBehaviors(this);
        foreach (var behavior in CreateDefaultBehaviors())
            if (behaviors.All(b => b.GetType() != behavior.GetType())) behaviors.Add(behavior);
    }

    // --- Items ---

    /// <summary>
    /// Adds an empty item next to another one (see <see cref="PageLayoutEngine.AddNextTo"/>); on a free page, beside it with its size, or
    /// where there is room.
    /// </summary>
    public DashboardItem AddNextTo(DashboardItem anchor, ItemSide side)
    {
        if (Panel.IsFree) return AddFreeNextTo(anchor, side);
        var item = NewItem(null);
        DashboardLayout.AddNextTo(anchor, item, side);
        return item;
    }

    /// <summary>Adds an empty item in a free space: it takes the room left by its constrained neighbours.</summary>
    public DashboardItem AddIn(DashboardFreeSpace space)
    {
        var item = NewItem(null);
        DashboardLayout.AddNextTo(Panel, space.AnchorId, item, space.Side);
        return item;
    }

    /// <summary>Adds an empty item where a drop target puts it (see <see cref="DashboardDropTarget.Find"/>).</summary>
    public DashboardItem AddAt(DashboardDropTarget target)
    {
        var item = NewItem(null);
        target.Add(Panel, item);
        return item;
    }

    /// <summary>Adds an empty item at the end of a band.</summary>
    public DashboardItem AddItem(int band) => InsertLine(band, int.MaxValue);

    /// <summary>
    /// Inserts a line holding an empty item before line <paramref name="index"/> of a grid band (a position in other bands); on a free page, adds it
    /// where there is room.
    /// </summary>
    public DashboardItem InsertLine(int band, int index)
    {
        if (Panel.IsFree) return AddFree();
        var item = NewItem(null);
        DashboardLayout.InsertAt(Panel, item, band, index);
        return item;
    }

    /// <summary>Removes an item and its visual, unless it is locked or <see cref="ItemRemoving"/> cancels it.</summary>
    public bool Remove(DashboardItem item)
    {
        if (item.IsLocked) return false;
        var args = new ItemRemovingEventArgs(item);
        ItemRemoving?.Invoke(this, args);
        if (args.Cancel) return false;

        using var edit = BeginEdit();
        ClearSelectionOf([item]);
        DashboardLayout.Remove(item);
        EnsureNotEmpty();
        edit.Commit();
        return true;
    }

    /// <summary>Removes the size constraints of an item: it takes the room its neighbours leave again.</summary>
    public void SetAutoSize(DashboardItem item)
    {
        if (!item.IsLocked) DashboardLayout.SetAuto(item);
    }

    /// <summary>
    /// Shows a visual (chart, text or image) in an item; null empties it. A locked visual (<see cref="VisualDefinition.IsLocked"/>) stays as it is
    /// until it is given unlocked (<see cref="SetLocked"/>).
    /// </summary>
    public void SetVisual(DashboardItem item, VisualDefinition? visual)
    {
        if (StaysLocked(item.Visual, visual)) return;
        if (item.Visual is { } previous && previous.Id != visual?.Id) ClearSelectionOf([item]);
        item.Visual = visual;
        Commit();
    }

    private static bool StaysLocked(VisualDefinition? before, VisualDefinition? after) =>
        before?.IsLocked == true && (after is null || after.Id != before.Id || EditorRules.Refusal(null, new VisualChange(before, after)) is not null);

    /// <summary>
    /// Whether the user can lock and unlock the visuals of the page (<see cref="EditorConfiguration.CanChangeLocks"/>).
    /// </summary>
    public bool CanChangeLocks => !IsReadOnly && Context?.Editor.CanChangeLocks != false;

    /// <summary>
    /// Locks the visuals of items or unlocks them, as one change. Locked, a visual is not changed, moved by the user or removed; the others may still
    /// make it move, on a grid. It still filters, is explored and enlarged.
    /// </summary>
    public void SetLocked(IEnumerable<DashboardItem> items, bool isLocked)
    {
        if (IsFrozen) return;
        using var edit = BeginEdit();
        foreach (var item in items.ToArray())
            if (item.Visual is { } visual && visual.IsLocked != isLocked) item.Visual = visual with { IsLocked = isLocked };
        edit.Commit();
    }

    /// <summary>Edits the content of an item according to its kind, unless it is locked.</summary>
    public void EditItem(DashboardItem item)
    {
        if (IsFrozen || item.IsLocked) return;
        switch (item.Kind)
        {
            case DashboardItemKind.Text: RequestTextEdit(item); break;
            case DashboardItemKind.Image: PickImage(item); break;
            case DashboardItemKind.Variable: EditVariable(item); break;
            default: EditVisual(item); break;
        }
    }

    /// <summary>Opens the visual editor: <see cref="EditVisualRequested"/>, or the built-in designer dialog.</summary>
    public void EditVisual(DashboardItem item)
    {
        if (IsFrozen || item.IsLocked) return;
        var (page, edited) = (_page.Id, item.Visual?.Id);
        var args = new EditVisualRequestedEventArgs(item, visual =>
        {
            if (item.Parent == Panel || page == _page.Id) SetVisual(item, visual);
            else SetVisualOf(page, edited, visual);
        });
        EditVisualRequested?.Invoke(this, args);
        if (args.Handled || Context is not { } context) return;

        var editor = new VisualEditorWindow(context, item.Kind == DashboardItemKind.Visual ? item.Visual : null) { Owner = Window.GetWindow(this) };
        // The dialog is not below the dashboard: it takes the slots the dashboard sees, for its designer
        if (GetValue(Slots.ItemsProperty) is SlotCollection slots) Slots.SetItems(editor, slots);
        EasyBITheme.SetReportTheme(editor, EasyBITheme.GetReportTheme(this));
        if (editor.ShowDialog() == true && editor.Visual is { } visual)
            args.Complete(visual);
    }

    // The editor of the application closes while another page shows: the visual goes to its own page
    private void SetVisualOf(string pageId, string? edited, VisualDefinition visual)
    {
        // Opened before the report was only read
        if (IsFrozen) return;
        ReportPage Edited(ReportPage page) => page with
        {
            Visuals = edited is not null && page.Visuals.Any(v => v.Id == edited)
                ? [.. page.Visuals.Select(v => v.Id == edited ? visual : v)]
                : [.. page.Visuals, visual],
        };
        var before = Capture();
        if (StaysLocked(before.Visuals.FirstOrDefault(v => v.Id == edited), visual)) return;
        var after = before with { Pages = [.. before.Pages.Select(p => p.Id == pageId ? Edited(p) : p)] };
        if (ReportSerializer.Serialize(after) == ReportSerializer.Serialize(before)) return;
        _report = after;
        _committed = Capture();
        PushReport();
        Changed?.Invoke(this, new DashboardChangedEventArgs(before, _committed, pageId));
    }

    /// <summary>Turns an item into an empty text and starts editing it.</summary>
    public void AddText(DashboardItem item)
    {
        if (IsFrozen || item.IsLocked) return;
        SetVisual(item, new VisualDefinition { Type = VisualType.Text, Text = new TextContent() });
        RequestTextEdit(item);
    }

    /// <summary>
    /// Turns an item into a variable of the report: a menu offers the variables, and to write a new one in the formula
    /// editor (over the first model of the <see cref="Context"/>).
    /// </summary>
    public void AddVariable(DashboardItem item)
    {
        if (IsFrozen || item.IsLocked) return;
        if (Context is not { } context) return;
        var menu = new ContextMenu { PlacementTarget = item, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        foreach (var variable in context.Variables.Variables)
        {
            var name = variable.Name;
            var entry = new MenuItem { Header = variable.Name };
            entry.Click += (_, _) => SetVisual(item, new VisualDefinition { Type = VisualType.Variable, Variable = name });
            menu.Items.Add(entry);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var create = new MenuItem { Header = Strings.NewVariable, IsEnabled = context.Models.Count > 0 };
        create.Click += (_, _) =>
        {
            if (Designer.CalculatedMeasureWindow.EditVariable(context, context.Models[0], Window.GetWindow(this)) is { } created)
                SetVisual(item, new VisualDefinition { Type = VisualType.Variable, Variable = created.Name });
        };
        menu.Items.Add(create);
        menu.IsOpen = true;
    }

    /// <summary>Edits the variable an item shows in the formula editor; a renamed variable stays shown.</summary>
    public void EditVariable(DashboardItem item)
    {
        if (IsFrozen || item.IsLocked) return;
        if (Context is not { } context || item.Visual is not { Variable: { } name } visual || context.Variables.Find(name) is not { } variable) return;
        if ((context.Models.FirstOrDefault(m => m.Metadata.Name == variable.Model) ?? context.Models.FirstOrDefault()) is not { } model) return;
        if (Designer.CalculatedMeasureWindow.EditVariable(context, model, Window.GetWindow(this), variable) is { } edited && edited.Name != name)
            SetVisual(item, visual with { Variable = edited.Name });
    }

    /// <summary>Raises <see cref="TextEditRequested"/> (handled by <see cref="TextEditBehavior"/>).</summary>
    public void RequestTextEdit(DashboardItem item) => TextEditRequested?.Invoke(this, new TextEditRequestedEventArgs(item));

    /// <summary>Picks an image for an item: <see cref="ImageRequested"/>, or the built-in file dialog.</summary>
    public void PickImage(DashboardItem item)
    {
        if (IsFrozen || item.IsLocked) return;
        var args = new ImageRequestedEventArgs(item, image => SetVisual(item, item.Visual is { } visual && visual.Type == VisualType.Image
            ? visual with { Image = image }
            : new VisualDefinition { Type = VisualType.Image, Image = image }));
        ImageRequested?.Invoke(this, args);
        if (args.Handled) return;

        var dialog = new OpenFileDialog { Filter = Strings.ImageFilter };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var bytes = File.ReadAllBytes(dialog.FileName);
        string? problem = null;
        if (bytes.Length > MaxImageBytes)
            problem = Strings.Format(Strings.ImageTooLarge, MaxImageBytes / (1024 * 1024));
        var image = new ImageContent
        {
            Data = Convert.ToBase64String(bytes),
            MediaType = MediaTypeOf(dialog.FileName),
            Fit = args.Current?.Fit ?? ImageFit.Contain,
        };
        if (problem is null && ImageRenderer.Decode(image) is null)
            problem = Strings.ImageUnreadable;
        if (problem is not null)
        {
            MessageBox.Show(Window.GetWindow(this), problem, Strings.ChangeImage, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        args.Complete(image);
    }

    private static string MediaTypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        _ => "image/png",
    };

    // --- Selection ---

    public void Select(DashboardItem item, DashboardSelectionMode mode = DashboardSelectionMode.Replace) => Select([item], mode);

    /// <summary>Selects items of the dashboard; items that are not in it are ignored.</summary>
    public void Select(IEnumerable<DashboardItem> items, DashboardSelectionMode mode = DashboardSelectionMode.Replace)
    {
        var shown = items.Where(i => i.Parent == Panel).Distinct().ToList();
        SetSelection(mode switch
        {
            DashboardSelectionMode.Add => [.. _selected, .. shown.Except(_selected)],
            DashboardSelectionMode.Toggle => [.. _selected.Except(shown), .. shown.Except(_selected)],
            _ => shown,
        });
    }

    /// <summary>Selects every item, in reading order.</summary>
    public void SelectAll() => SetSelection(Enumerable.Range(0, Panel.BandCount).SelectMany(Panel.ChildrenOf).OfType<DashboardItem>().ToList());

    public void UnselectAll() => SetSelection([]);

    /// <summary>Removes the selected items as one change (each one unless it is locked or <see cref="ItemRemoving"/> cancels it); returns how many were removed.</summary>
    public int RemoveSelected()
    {
        using var edit = BeginEdit();
        var removed = _selected.ToArray().Count(Remove);
        edit.Commit();
        return removed;
    }

    /// <summary>Duplicates the selected items as one change, each to the right of its original (a little further on a free page), and selects the copies, which are not locked.</summary>
    public IReadOnlyList<DashboardItem> DuplicateSelected()
    {
        using var edit = BeginEdit();
        var copies = _selected.ToArray().Select(item =>
        {
            var copy = Panel.IsFree ? DuplicateFree(item) : AddNextTo(item, ItemSide.Right);
            copy.Visual = item.Visual is { } visual ? visual with { Id = Guid.NewGuid().ToString("N"), IsLocked = false } : null;
            return copy;
        }).ToArray();
        edit.Commit();
        Select(copies);
        return copies;
    }

    /// <summary>
    /// Moves the selected item one step (Ctrl+arrows, Ctrl+Shift+Up/Down for a new band; see
    /// <see cref="PageLayoutEngine.Step"/>) as one change; on a free page, the selected ones one pixel (<see cref="MoveSelectedBy"/>). False when several or no items are selected, the item is locked, or nothing moved.
    /// </summary>
    public bool MoveSelected(ItemSide direction, bool toNewBand = false)
    {
        if (Panel.IsFree)
        {
            var (dx, dy) = DashboardCommands.OffsetOf(direction);
            return !toNewBand && MoveSelectedBy(dx, dy);
        }
        if (IsReadOnly || _selected is not [{ IsLocked: false } item]) return false;
        var before = LayoutJson();
        DashboardLayout.Step(item, direction, toNewBand);
        item.BringIntoView();
        return LayoutJson() != before;
    }

    /// <summary>
    /// Extends the selected items over the free room next to them, in width (Alt+Left/Right) or height (Alt+Up/Down),
    /// as one change (see <see cref="PageLayoutEngine.Fill"/>); false when nothing changed.
    /// </summary>
    public bool ExtendSelected(bool width)
    {
        if (IsReadOnly || _selected.Count == 0 || Panel.IsFree) return false;
        var before = LayoutJson();
        using var edit = BeginEdit();
        foreach (var item in Movable) DashboardLayout.Fill(item, width);
        edit.Commit();
        return LayoutJson() != before;
    }

    // Those the user can move, resize and remove
    private IEnumerable<DashboardItem> Movable => _selected.Where(i => !i.IsLocked);

    // The layout as saved: operations always give a new instance, even when nothing changed
    private string LayoutJson() => System.Text.Json.JsonSerializer.Serialize(Panel.Layout, ReportSerializer.Options);

    // --- Copy and paste ---

    /// <summary>Name of the clipboard format holding the layout of copied items (see <see cref="PageLayoutEngine.Extract"/>).</summary>
    public const string LayoutClipboardFormat = "EasyBI.DashboardLayout";

    /// <summary>
    /// The visuals of the selected items with the calculated measures they use, in the
    /// <see cref="VisualTransfer.ClipboardFormat"/> format and as their titles in text; null when no selected item shows
    /// a visual. <see cref="CopySelected"/> puts it on the clipboard.
    /// </summary>
    public DataObject? CreateCopy() => CopyOf(_selected);

    private DataObject? CopyOf(IEnumerable<DashboardItem> items)
    {
        var visuals = items.Select(i => i.Visual).OfType<VisualDefinition>().ToArray();
        if (visuals.Length == 0) return null;
        var data = new DataObject();
        data.SetData(VisualTransfer.ClipboardFormat, VisualTransfer.Copy(visuals, Context?.Measures ?? new MeasureContext(),
            model => Context?.FindModel(model)?.Metadata, Context?.Variables, Context?.Comparisons, Context?.Hierarchies, Context?.Columns));
        data.SetText(string.Join(Environment.NewLine, visuals.Select(v => v.Title).Where(t => !string.IsNullOrEmpty(t))));
        // Their arrangement and sizes, so that they are pasted as they were laid out
        var layout = PageLayoutEngine.Extract(Capture().Pages.First(p => p.Id == _page.Id).Layout ?? new PageLayout(), visuals.Select(v => v.Id).ToHashSet());
        data.SetData(LayoutClipboardFormat, System.Text.Json.JsonSerializer.Serialize(layout, ReportSerializer.Options));
        return data;
    }

    /// <summary>Copies the selected items to the clipboard (<see cref="CreateCopy"/>); returns the copied data, or null when there is nothing to copy.</summary>
    public DataObject? CopySelected() => Copy(_selected);

    private DataObject? Copy(IEnumerable<DashboardItem> items)
    {
        if (CopyOf(items) is not { } data) return null;
        try
        {
            Clipboard.SetDataObject(data, copy: true);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // The clipboard is busy (another application holds it): the copy is still returned
        }
        return data;
    }

    /// <summary>Copies the selected items (<see cref="CopySelected"/>), then removes them (<see cref="RemoveSelected"/>); those that are locked stay, and are not copied.</summary>
    public DataObject? CutSelected()
    {
        var data = Copy(Movable);
        if (data is not null) RemoveSelected();
        return data;
    }

    /// <summary>
    /// Adds the visuals copied in <paramref name="data"/> (the clipboard when null), possibly from another dashboard, as
    /// one change, and selects them. Copied with their layout, they keep their arrangement and sizes and go after the
    /// line of the last selected item, or at the end (see <see cref="PageLayoutEngine.Insert"/>); otherwise each one
    /// goes to the right of the previous one. Visuals of a model the <see cref="Context"/> does not know are left out;
    /// the columns, calculated measures, variables and comparisons they use are added (see <see cref="VisualTransfer.Paste"/>). Returns the new items.
    /// </summary>
    public IReadOnlyList<DashboardItem> Paste(IDataObject? data = null)
    {
        if (IsReadOnly || Copied(data) is not { } json) return [];
        var measures = Context?.Measures ?? new MeasureContext();
        var visuals = VisualTransfer.Paste(json, measures, model => Context?.Models.Any(m => m.Metadata.Name == model) ?? false,
            model => Context?.FindModel(model)?.Metadata, Context?.Variables, Context?.Comparisons, Context?.Hierarchies, Context?.Columns);
        if (visuals.Count == 0) return [];
        if (CopiedLayout(data) is { } copiedLayout) return PasteWithLayout(visuals, copiedLayout);

        using var edit = BeginEdit();
        var anchor = _selected.LastOrDefault();
        var pasted = new List<DashboardItem>();
        foreach (var visual in visuals.Select(p => p.Visual))
        {
            var item = anchor is null ? AddItem(Math.Max(0, Panel.BandCount - 1)) : AddNextTo(anchor, ItemSide.Right);
            item.Visual = visual;
            pasted.Add(item);
            anchor = item;
        }
        edit.Commit();
        Select(pasted);
        return pasted;
    }

    private IReadOnlyList<DashboardItem> PasteWithLayout(IReadOnlyList<PastedVisual> visuals, PageLayout copied)
    {
        var ids = visuals.ToDictionary(p => p.CopiedId, p => p.Visual.Id);
        LayoutNode Remap(LayoutNode node) => node with
        {
            VisualId = node.VisualId is { } id ? ids.GetValueOrDefault(id) : null,
            Children = node.Children.Select(Remap).ToArray(),
        };
        // Visuals left out leave the copied layout
        var layout = PageLayoutEngine.Extract(copied with
        {
            Free = copied.Free is { } free ? free with { Items = [.. free.Items.Select(i => i with { VisualId = i.VisualId is { } id ? ids.GetValueOrDefault(id) : null })] } : null,
            Bands = copied.Bands.Select(b => b with { Items = b.Items.Select(Remap).ToArray() }).ToArray(),
        },
            ids.Values.ToHashSet());

        var report = Capture();
        var page = report.Pages.First(p => p.Id == _page.Id);
        var after = page with
        {
            Visuals = [.. page.Visuals, .. visuals.Select(p => p.Visual)],
            Layout = PageLayoutEngine.Insert(page.Layout ?? new PageLayout(), layout, _selected.LastOrDefault()?.Visual?.Id),
        };
        using var edit = BeginEdit();
        Apply(report with { Pages = [.. report.Pages.Select(p => p.Id == page.Id ? after : p)] }, page.Id);
        edit.Commit();
        var pasted = Items.Where(i => i.Visual?.Id is { } id && ids.ContainsValue(id)).ToArray();
        Select(pasted);
        if (Panel.IsFree) Reveal(pasted);
        return pasted;
    }

    private static PageLayout? CopiedLayout(IDataObject? data)
    {
        try
        {
            data ??= Clipboard.GetDataObject();
            return data?.GetData(LayoutClipboardFormat) is string json
                ? System.Text.Json.JsonSerializer.Deserialize<PageLayout>(json, ReportSerializer.Options)
                : null;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="data"/> (the clipboard when null) holds copied visuals.</summary>
    public static bool CanPaste(IDataObject? data = null) => Copied(data) is not null;

    private static string? Copied(IDataObject? data)
    {
        try
        {
            data ??= Clipboard.GetDataObject();
            return data?.GetDataPresent(VisualTransfer.ClipboardFormat) == true ? data.GetData(VisualTransfer.ClipboardFormat) as string : null;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }

    private void SetSelection(IReadOnlyList<DashboardItem> items)
    {
        if (items.SequenceEqual(_selected)) return;
        foreach (var item in _selected.Except(items)) item.IsSelected = false;
        _selected.Clear();
        foreach (var item in items)
        {
            item.IsSelected = true;
            _selected.Add(item);
        }
        CommandManager.InvalidateRequerySuggested();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    // Removed items leave the selection
    private void PruneSelection()
    {
        if (EnlargedItem is { } enlarged && (enlarged.Parent != Panel || enlarged.Kind != DashboardItemKind.Visual)) Shrink();
        if (_selected.Any(i => i.Parent != Panel)) SetSelection(_selected.Where(i => i.Parent == Panel).ToList());
    }

    // --- Bands ---

    /// <summary>Inserts a band holding one empty item; a free page has none, and the item goes where there is room.</summary>
    public DashboardItem InsertBand(int index, BandMode mode = BandMode.Fit)
    {
        if (Panel.IsFree) return AddFree();
        var item = NewItem(null);
        DashboardLayout.InsertBand(Panel, index, mode, item);
        return item;
    }

    /// <summary>Whether a band can be removed: it is there, and holds no locked visual.</summary>
    public bool CanRemoveBand(int index) =>
        !Panel.IsFree && index >= 0 && index < Panel.BandCount && !Panel.ChildrenOf(index).OfType<DashboardItem>().Any(i => i.IsLocked);

    /// <summary>Removes a band, its items and their visuals, unless one of them is locked.</summary>
    public void RemoveBand(int index)
    {
        if (!CanRemoveBand(index)) return;
        using var edit = BeginEdit();
        ClearSelectionOf(Panel.ChildrenOf(index).OfType<DashboardItem>());
        DashboardLayout.RemoveBand(Panel, index);
        EnsureNotEmpty();
        edit.Commit();
    }

    /// <summary>Changes the mode of a band; items keep their size on screen.</summary>
    public void SetBandMode(int index, BandMode mode) => DashboardLayout.SetBandMode(Panel, index, mode);

    /// <summary>There is always an item to start from in a grid.</summary>
    private void EnsureNotEmpty()
    {
        if (Panel.Children.Count == 0 && !Panel.IsFree) DashboardLayout.Add(Panel, NewItem(null), 0);
    }

    /// <summary>A removed visual can no longer filter the others.</summary>
    private void ClearSelectionOf(IEnumerable<DashboardItem> items)
    {
        if (VisualView.GetFilterContext(this) is not { } filters) return;
        foreach (var id in items.Select(i => i.Visual?.Id).OfType<string>())
            filters.ClearSelection(id);
    }

    // --- Commands ---

    // What a visual covers is not changed blindly
    private bool CanEditPage => !IsReadOnly && EnlargedItem is null;

    private void BindCommands()
    {
        // What the application does not offer (EasyBIContext.Editor) cannot be added
        bool Offers(VisualType type) => Context?.Editor.VisualTypes.Includes(type) != false;
        BindItem(DashboardCommands.AddVisual, EditVisual, item => !item.IsLocked && Context?.Editor.Offered(Context.VisualTypes).Any() != false);
        BindItem(DashboardCommands.AddText, AddText, item => !item.IsLocked && Offers(VisualType.Text));
        BindItem(DashboardCommands.AddImage, PickImage, item => !item.IsLocked && Offers(VisualType.Image));
        BindItem(DashboardCommands.AddVariable, AddVariable, item => !item.IsLocked && Offers(VisualType.Variable));
        BindItem(DashboardCommands.EditItem, EditItem, item => !item.IsLocked);
        BindItem(DashboardCommands.RemoveItem, item => Remove(item), item => !item.IsLocked);
        BindItem(DashboardCommands.ResetSize, SetAutoSize, item => !item.IsLocked);
        BindItem(DashboardCommands.ToggleLock, item => SetLocked([item], !item.IsLocked), item => item.Visual is not null && CanChangeLocks);
        BindItem(DashboardCommands.AddRight, item => AddNextTo(item, ItemSide.Right));
        BindItem(DashboardCommands.AddBelow, item => AddNextTo(item, ItemSide.Below));
        BindBand(DashboardCommands.InsertBand, index => InsertBand(index));
        BindBand(DashboardCommands.RemoveBand, RemoveBand, CanRemoveBand);
        BindSelection(ApplicationCommands.Delete, () => RemoveSelected(), movableOnly: true);
        BindSelection(DashboardCommands.Duplicate, () => DuplicateSelected());
        BindSelection(ApplicationCommands.Copy, () => CopySelected());
        BindSelection(ApplicationCommands.Cut, () => CutSelected(), movableOnly: true);
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste,
            (_, e) => Paste(e.Parameter as IDataObject),
            (_, e) => e.CanExecute = CanEditPage && CanPaste(e.Parameter as IDataObject)));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SelectAll, (_, _) => SelectAll(), (_, e) => e.CanExecute = CanEditPage));
        BindSide(DashboardCommands.MoveItem, single: true, _ => true, side => MoveSelected(side));
        BindFreePageCommands();
        BindEnlarging();
        BindSide(DashboardCommands.MoveItemToNewBand, single: true, side => side is ItemSide.Above or ItemSide.Below, side => MoveSelected(side, toNewBand: true));
        BindSide(DashboardCommands.ExtendItem, single: false, _ => true, side => ExtendSelected(width: side is ItemSide.Left or ItemSide.Right));
    }

    private void BindItem(ICommand command, Action<DashboardItem> execute, Func<DashboardItem, bool>? canExecute = null)
    {
        bool Can(DashboardItem item) => CanEditPage && canExecute?.Invoke(item) != false;
        CommandBindings.Add(new CommandBinding(command,
            (_, e) => { if (Target(e) is { } item && Can(item)) execute(item); },
            (_, e) => e.CanExecute = Target(e) is { } item && Can(item)));
    }

    private void BindSelection(ICommand command, Action execute, bool movableOnly = false) =>
        CommandBindings.Add(new CommandBinding(command,
            (_, _) => { if (CanEditPage) execute(); },
            (_, e) => e.CanExecute = CanEditPage && (movableOnly ? Movable : _selected).Any()));

    // Commands on the selection taking a direction (an ItemSide or its name)
    private void BindSide(ICommand command, bool single, Func<ItemSide, bool> accepts, Action<ItemSide> execute)
    {
        ItemSide? Side(object? parameter) =>
            CanEditPage && (single && !Panel.IsFree ? _selected is [{ IsLocked: false }] : Movable.Any())
            && DashboardCommands.SideOf(parameter) is { } side && accepts(side) ? side : null;
        CommandBindings.Add(new CommandBinding(command,
            (_, e) => { if (Side(e.Parameter) is { } side) execute(side); },
            (_, e) => e.CanExecute = Side(e.Parameter) is not null));
    }

    private void BindBand(ICommand command, Action<int> execute, Func<int, bool>? canExecute = null) =>
        CommandBindings.Add(new CommandBinding(command,
            (_, e) => { if (BandIndex(e.Parameter) is { } index && CanEditPage && canExecute?.Invoke(index) != false) execute(index); },
            (_, e) => e.CanExecute = CanEditPage && BandIndex(e.Parameter) is { } index && canExecute?.Invoke(index) != false));

    private static DashboardItem? Target(RoutedEventArgs e) =>
        (e as ExecutedRoutedEventArgs)?.Parameter as DashboardItem
        ?? (e as CanExecuteRoutedEventArgs)?.Parameter as DashboardItem
        ?? ItemOf(e.OriginalSource as DependencyObject)
        // Content drawn outside the items (the toolbar slot, in the adorner layer) has its item as data context
        ?? (e.OriginalSource as FrameworkElement)?.DataContext as DashboardItem;

    private static int? BandIndex(object? parameter) => parameter switch
    {
        int index => index,
        string text when int.TryParse(text, out var index) => index,
        _ => null,
    };
}

/// <summary>An open group of changes (see <see cref="DashboardView.BeginEdit"/>); disposing it without committing cancels it.</summary>
public sealed class DashboardEdit : IDisposable
{
    private DashboardView? _view;

    internal DashboardEdit(DashboardView view) => _view = view;

    /// <summary>Reports the grouped changes as one change.</summary>
    public void Commit() => End(true);

    /// <summary>Puts the dashboard back as it was when the edit began.</summary>
    public void Cancel() => End(false);

    public void Dispose() => End(false);

    private void End(bool commit)
    {
        var view = _view;
        _view = null;
        view?.EndEdit(commit);
    }
}
