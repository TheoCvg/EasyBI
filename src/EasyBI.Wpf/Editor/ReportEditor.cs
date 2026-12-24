using System.Collections;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Dashboard.Behaviors;
using EasyBI.Wpf.Designer;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The editor of a report: a page of it (<see cref="Dashboard"/>) and, beside it, the panes of its filters, of the visual selected on the page and
/// of the data. Visuals are made and changed in place: what the panes change shows on the page at once, and every change is a step of the
/// history of the page.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;bi:ReportEditor Context="{Binding Context}" Report="{Binding Report}" /&gt;</c>: the <see cref="Report"/> is two-way, and always the report
/// as the user sees it, its filters included. The filters apply through the inherited <see cref="FilterContext"/>; the editor makes one when there
/// is none around it.
/// </para>
/// <para>
/// Lookless: the default template (in <c>Themes/ReportEditor.xaml</c>) shows the <see cref="Dashboard"/> and gives the <see cref="State"/> to a
/// <see cref="FiltersPane"/>, a <see cref="VisualizationsPane"/> and a <see cref="DataPane"/>; it declares the <see cref="ReportEditorSlots"/>.
/// </para>
/// </remarks>
public class ReportEditor : Control, IDesignerRules
{
    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(EasyBIContext), typeof(ReportEditor),
        new PropertyMetadata(null, (d, e) => ((ReportEditor)d).OnContextChanged((EasyBIContext?)e.OldValue, (EasyBIContext?)e.NewValue)));

    /// <summary>The report being edited (two-way). Setting it opens the report, with a new history of changes.</summary>
    public static readonly DependencyProperty ReportProperty = DependencyProperty.Register(
        nameof(Report), typeof(ReportDefinition), typeof(ReportEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>The page shown, by its id (two-way); see <see cref="DashboardView.PageIdProperty"/>.</summary>
    public static readonly DependencyProperty PageIdProperty = DependencyProperty.Register(
        nameof(PageId), typeof(string), typeof(ReportEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>What the pages the user adds are: a grid (default) or free; see <see cref="DashboardView.NewPageLayoutProperty"/>.</summary>
    public static readonly DependencyProperty NewPageLayoutProperty = DependencyProperty.Register(
        nameof(NewPageLayout), typeof(PageLayoutKind), typeof(ReportEditor), new PropertyMetadata(PageLayoutKind.Grid));

    public static readonly DependencyProperty FilterContextProperty = VisualView.FilterContextProperty.AddOwner(
        typeof(ReportEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits,
            (d, e) => ((ReportEditor)d).OnFilterContextChanged((FilterContext?)e.OldValue, (FilterContext?)e.NewValue)));

    private static readonly DependencyPropertyKey StatePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(State), typeof(DesignerContext), typeof(ReportEditor), new PropertyMetadata(null));

    public static readonly DependencyProperty StateProperty = StatePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey PanesPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Panes), typeof(EditorPanes), typeof(ReportEditor), new PropertyMetadata(new EditorPanes()));

    /// <summary>The panes the application gives the editor (<see cref="EditorConfiguration.Panes"/>), for its template: an absent one does not show.</summary>
    public static readonly DependencyProperty PanesProperty = PanesPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey CommandsPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Commands), typeof(IReadOnlyList<CommandButton>), typeof(ReportEditor), new PropertyMetadata(Array.Empty<CommandButton>()));

    /// <summary>The commands of the application in the bar (<see cref="EditorConfiguration.Commands"/>), for its template.</summary>
    public static readonly DependencyProperty CommandsProperty = CommandsPropertyKey.DependencyProperty;

    /// <summary>Whether the pane of the filters is open (two-way; true by default).</summary>
    public static readonly DependencyProperty IsFiltersPaneOpenProperty = RegisterPane(nameof(IsFiltersPaneOpen));

    /// <summary>Whether the pane of the visual is open (two-way; true by default). Editing a visual opens it.</summary>
    public static readonly DependencyProperty IsVisualizationsPaneOpenProperty = RegisterPane(nameof(IsVisualizationsPaneOpen));

    /// <summary>Whether the pane of the data is open (two-way; true by default).</summary>
    public static readonly DependencyProperty IsDataPaneOpenProperty = RegisterPane(nameof(IsDataPaneOpen));

    /// <summary>
    /// Whether the report is read rather than edited (two-way; false by default). A reader goes from page to page, filters and selects without
    /// changing the <see cref="Report"/>; editing again brings back its filters. Always true when the application forbids editing
    /// (<see cref="EasyBIContext.ForbidEditing"/>) or makes the editor read-only (<see cref="EditorConfiguration.IsReadOnly"/>, <see cref="DashboardView.IsReadOnlyProperty"/>).
    /// </summary>
    public static readonly DependencyProperty IsReadingProperty = DependencyProperty.Register(
        nameof(IsReading), typeof(bool), typeof(ReportEditor),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((ReportEditor)d).OnIsReadingChanged(), (d, value) => ((ReportEditor)d).CoerceReading((bool)value)));

    private static DependencyProperty RegisterPane(string name) => DependencyProperty.Register(
        name, typeof(bool), typeof(ReportEditor), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>Adds an empty place for a visual to the page and selects it (<see cref="NewVisual"/>).</summary>
    public static RoutedCommand NewVisualCommand { get; } = new(nameof(NewVisualCommand), typeof(ReportEditor));

    /// <summary>Goes from editing to reading and back (<see cref="IsReading"/>); cannot when the application only lets reports be read.</summary>
    public static RoutedCommand ToggleReadingCommand { get; } = new(nameof(ToggleReadingCommand), typeof(ReportEditor));

    /// <summary>Chooses the theme of the report (<see cref="EditTheme"/>).</summary>
    public static RoutedCommand ThemeCommand { get; } = new(nameof(ThemeCommand), typeof(ReportEditor));

    /// <summary>Puts back the filters and the variables of the report, and clears the selections made in the charts (<see cref="ResetFilters"/>).</summary>
    public static RoutedCommand ResetFiltersCommand { get; } = new(nameof(ResetFiltersCommand), typeof(ReportEditor));

    static ReportEditor() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ReportEditor), new FrameworkPropertyMetadata(typeof(ReportEditor)));

    // The place of the page that the panes fill: the one selected, or the one a new visual was just given
    private DashboardItem? _item;
    // Its visual as the panes know it: what changes it otherwise (an undo, a field dropped on the page) is loaded again
    private string? _known;
    // The filters of the report that were applied last
    private IReadOnlyList<ReportFilter> _filters = [];
    private bool _syncing;

    public ReportEditor()
    {
        Dashboard = new DashboardView();
        // A logical child: it inherits the editor's properties and resources wherever the template shows it
        AddLogicalChild(Dashboard);
        Dashboard.SetBinding(DashboardView.ContextProperty, new Binding(nameof(Context)) { Source = this });
        Dashboard.SetBinding(DashboardView.NewPageLayoutProperty, new Binding(nameof(NewPageLayout)) { Source = this });
        Dashboard.SetBinding(DashboardView.PageIdProperty, new Binding(nameof(PageId)) { Source = this, Mode = BindingMode.TwoWay });
        Dashboard.SetBinding(DashboardView.ReportProperty, new Binding(nameof(Report)) { Source = this, Mode = BindingMode.TwoWay });
        Pages = new PageTabs(Dashboard);
        Pages.RenameStarted += (_, tab) => Dispatcher.InvokeAsync(() => FocusTitle(tab), DispatcherPriority.Loaded);
        // Leaving the box of a title gives it to the page
        AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is TextBox { DataContext: PageTab { IsRenaming: true } tab }) tab.EndRename(true);
        }), true);
        Dashboard.SelectionChanged += (_, _) => Follow();
        Dashboard.Updated += (_, _) =>
        {
            if (Dashboard.Report is { } report && !Same(report.Filters, _filters)) ApplyFilters();
            Follow();
        };
        Dashboard.ReportLoaded += (_, _) => ApplyFilters(isOpened: true);
        Dashboard.EditVisualRequested += (_, e) =>
        {
            e.Handled = true;
            Edit(e.Item);
        };
        Dashboard.ReportThemeChanged += (_, _) => FollowTheme();
        Dashboard.ReadOnlyChanged += (_, _) => CoerceValue(IsReadingProperty);
        Rules.CollectionChanged += (_, _) => ShareRules();
        CommandBindings.Add(new CommandBinding(NewVisualCommand, (_, _) => NewVisual(), (_, e) => e.CanExecute = CanEdit));
        CommandBindings.Add(new CommandBinding(ThemeCommand, (_, _) => EditTheme(), (_, e) => e.CanExecute = CanEdit));
        // Whatever has the keyboard, a pane or the page, there is one history (a text box being edited keeps its own)
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (_, _) => History?.Undo(), (_, e) => e.CanExecute = CanEdit && History?.CanUndo == true));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (_, _) => History?.Redo(), (_, e) => e.CanExecute = CanEdit && History?.CanRedo == true));
        CommandBindings.Add(new CommandBinding(ToggleReadingCommand, (_, _) => { if (!MustRead) SetCurrentValue(IsReadingProperty, !IsReading); }, (_, e) => e.CanExecute = Context is not null && !MustRead));
        CommandBindings.Add(new CommandBinding(ResetFiltersCommand, (_, _) => ResetFilters(), (_, e) => e.CanExecute = CanResetFilters));
        // The captions of the commands follow the language (weak: it lives as long as the application)
        System.ComponentModel.PropertyChangedEventManager.AddHandler(LocalizedStrings.EasyBI, OnLanguageChanged, string.Empty);
        InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        Loaded += (_, _) =>
        {
            if (FilterContext is null) SetCurrentValue(FilterContextProperty, new FilterContext());
        };
    }

    /// <summary>The page being edited: its events, its selection, its behaviors (<c>Interaction.GetBehaviors(editor.Dashboard)</c>)...</summary>
    public DashboardView Dashboard { get; }

    /// <summary>The tabs of the pages of the report, under the page.</summary>
    public PageTabs Pages { get; }

    private void FocusTitle(PageTab tab)
    {
        if (Descendants(this).OfType<TextBox>().FirstOrDefault(t => t.DataContext == tab && t.IsVisible) is not { } box) return;
        box.Focus();
        box.SelectAll();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    protected override IEnumerator LogicalChildren => new[] { Dashboard }.GetEnumerator();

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

    public PageLayoutKind NewPageLayout
    {
        get => (PageLayoutKind)GetValue(NewPageLayoutProperty);
        set => SetValue(NewPageLayoutProperty, value);
    }

    /// <summary>The filters around the visuals (inherited, as by every visual). The editor saves them in the <see cref="Report"/>.</summary>
    public FilterContext? FilterContext
    {
        get => (FilterContext?)GetValue(FilterContextProperty);
        set => SetValue(FilterContextProperty, value);
    }

    public bool IsFiltersPaneOpen
    {
        get => (bool)GetValue(IsFiltersPaneOpenProperty);
        set => SetValue(IsFiltersPaneOpenProperty, value);
    }

    public bool IsVisualizationsPaneOpen
    {
        get => (bool)GetValue(IsVisualizationsPaneOpenProperty);
        set => SetValue(IsVisualizationsPaneOpenProperty, value);
    }

    public bool IsDataPaneOpen
    {
        get => (bool)GetValue(IsDataPaneOpenProperty);
        set => SetValue(IsDataPaneOpenProperty, value);
    }

    public EditorPanes Panes => (EditorPanes)GetValue(PanesProperty);

    public IReadOnlyList<CommandButton> Commands => (IReadOnlyList<CommandButton>)GetValue(CommandsProperty);

    /// <summary>
    /// The rules every change made in the panes must pass, after those of the application's configuration (<see cref="EasyBIContext.Editor"/>; see <see cref="DesignerContext.Rules"/>): each returns null to
    /// accept the change, or the message telling why it is refused. They stay when the <see cref="Context"/> changes.
    /// </summary>
    public ObservableCollection<Func<VisualChange, string?>> Rules { get; } = [];

    /// <summary>
    /// The visual selected on the page as the panes change it, created for the <see cref="Context"/> (read-only); its
    /// <see cref="DesignerContext.HasVisual"/> is false while none is selected.
    /// </summary>
    public DesignerContext? State => (DesignerContext?)GetValue(StateProperty);

    /// <summary>Whether the report is read rather than edited (see <see cref="IsReadingProperty"/>).</summary>
    public bool IsReading
    {
        get => (bool)GetValue(IsReadingProperty);
        set => SetValue(IsReadingProperty, value);
    }

    private bool CanEdit => Context is { CanEditReports: true } && !IsReading && !Dashboard.IsReadOnly;

    // The application says so, not the user
    private bool MustRead => IsForbidden || Context?.Editor.IsReadOnly == true || Dashboard is { AsksReadOnly: true };

    private bool IsForbidden => _isForbidden || Context?.CanEditReports == false;

    // For good, whatever context comes next
    private bool _isForbidden;
    // What the property was set to
    private bool _asksReading;

    private bool CoerceReading(bool asked)
    {
        _asksReading = asked;
        if (IsReading && Dashboard is { IsFrozen: true }) Dashboard.SetReading(true, StaysReadOnly);
        return asked || MustRead;
    }

    // Read-only because of its editor, it stays so; because of the application, it is up to it
    private bool StaysReadOnly => _asksReading || IsForbidden;

    private UndoRedoBehavior? History => Interaction.GetBehaviors(Dashboard).OfType<UndoRedoBehavior>().FirstOrDefault();

    /// <summary>Adds an empty place for a visual at the end of the page (an empty page has one already) and selects it: the panes fill it.</summary>
    public DashboardItem NewVisual()
    {
        var item = NewItem();
        Edit(item);
        return item;
    }

    /// <summary>Selects the visual of an item, or an empty one to fill, and opens the pane that changes it.</summary>
    public void Edit(DashboardItem item)
    {
        // Not under another one
        if (Dashboard.EnlargedItem != item) Dashboard.Shrink();
        Dashboard.Select(item);
        SetCurrentValue(IsVisualizationsPaneOpenProperty, true);
        // Once it has its place
        Dispatcher.InvokeAsync(() => item.BringIntoView(), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Opens the dialog choosing the theme of the report: the page shows each choice, and takes the last one on OK, as one change.
    /// <see cref="DashboardView.SetReportTheme"/> does it from code.
    /// </summary>
    /// <returns>Whether the user confirmed.</returns>
    public bool EditTheme() => CanEdit && Context is { } context && ReportThemeWindow.Edit(Dashboard, context);

    // The Format tab says what the theme gives to the visual
    private void FollowTheme()
    {
        if (State is { } state) state.ReportTheme = EasyBITheme.GetReportTheme(Dashboard);
    }

    private DashboardItem NewItem() =>
        Dashboard.Items.ToArray() is [{ Kind: DashboardItemKind.Empty } only] ? only : Dashboard.InsertBand(Dashboard.Panel.BandCount);

    // --- The configuration of the application ---

    private void OnEditorChanged(object? sender, EventArgs e) => FollowConfiguration();

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowCommands();

    private void FollowConfiguration()
    {
        var panes = Context?.Editor.Panes ?? new();
        PaneStates.Apply(this, Panes, panes, IsFiltersPaneOpenProperty, IsVisualizationsPaneOpenProperty, IsDataPaneOpenProperty);
        SetValue(PanesPropertyKey, panes);
        CoerceValue(IsReadingProperty);
        ShowCommands();
        CommandManager.InvalidateRequerySuggested();
    }

    private void ShowCommands() => SetValue(CommandsPropertyKey, Context is { } context
        ? context.Editor.CommandsFor(CommandPlace.Toolbar, null, IsReading)
            .Select(c => new CommandButton(c, new RelayCommand(
                () => context.Pick(new PickedCommand(c.Id, CommandPlace.Toolbar) { Interaction = SelectedInteraction() }, this),
                () => c.IsFor(SelectedVisual?.Visual)))).ToArray()
        : Array.Empty<CommandButton>());

    private DashboardItem? SelectedVisual => Dashboard.SelectedItems is [{ Visual: not null } only] ? only : null;

    // As its view shows it, with the filters of the page
    private InteractionContext? SelectedInteraction() => SelectedVisual is not { Visual: { } visual } item ? null
        : Descendants(item).OfType<VisualView>().FirstOrDefault()?.InteractionFor(null)
            ?? InteractionContext.Create(visual, null, null, FilterContext, Context?.Variables);

    private void OnContextChanged(EasyBIContext? previous, EasyBIContext? context)
    {
        if (previous is not null) WeakEventManager<EasyBIContext, EventArgs>.RemoveHandler(previous, nameof(EasyBIContext.EditorChanged), OnEditorChanged);
        if (context is not null) WeakEventManager<EasyBIContext, EventArgs>.AddHandler(context, nameof(EasyBIContext.EditorChanged), OnEditorChanged);
        _isForbidden |= context?.CanEditReports == false;
        CoerceValue(IsReadingProperty);
        if (State is { } old)
        {
            old.Edited -= OnEdited;
            old.TypeChosen -= OnTypeChosen;
        }
        // The history is the page's
        var state = context is null ? null : new DesignerContext(context) { KeepsHistory = false, HasVisual = false, ReportTheme = EasyBITheme.GetReportTheme(Dashboard) };
        if (state is not null)
        {
            state.Edited += OnEdited;
            state.TypeChosen += OnTypeChosen;
            state.Host = (this, SelectedInteraction);
        }
        SetValue(StatePropertyKey, state);
        ShareRules();
        FollowConfiguration();
        _item = null;
        _known = null;
        Follow();
    }

    private void ShareRules()
    {
        if (State is not { } state) return;
        state.Rules.Clear();
        foreach (var rule in Rules) state.Rules.Add(rule);
    }

    // --- From the page to the panes ---

    /// <summary>Gives the panes what is selected on the page: a visual, an empty place to fill, or nothing.</summary>
    private void Follow()
    {
        if (_syncing || State is not { } state) return;
        // Removed items leave the selection after the report changed
        var item = Dashboard.SelectedItems is [{ Kind: DashboardItemKind.Visual or DashboardItemKind.Empty } only] && only.Parent == Dashboard.Panel ? only : null;
        var visual = item?.Visual is { } shown && Context?.Models.Any(m => m.Metadata.Name == shown.Model) == true ? shown : null;
        var json = Json(visual);
        if (item == _item && json == _known) return;
        _syncing = true;
        try
        {
            // Known before the visual loads: the panes tell a visual from a new one as it shows
            state.HasVisual = visual is not null;
            if (visual is null) state.Start(state.NewType);
            else if (item == _item) state.Show(visual);
            else state.Load(visual);
            // A visual of a model the application does not have cannot be changed: it is left as it is
            _item = item?.Visual is not null && visual is null ? null : item;
            _known = json;
        }
        finally
        {
            _syncing = false;
        }
    }

    private static string? Json(VisualDefinition? visual) => visual is null ? null : JsonSerializer.Serialize(visual, ReportSerializer.Options);

    // --- From the panes to the page ---

    private void OnEdited(object? sender, EventArgs e)
    {
        // Without a visual to change, the first field starts one; until then, only its settings are known
        if (State is { HasVisual: true } or { HasFields: true }) Put();
    }

    private void OnTypeChosen(object? sender, EventArgs e)
    {
        if (State is { HasVisual: false }) Put();
    }

    /// <summary>Shows the visual of the panes on the page: in the item it comes from, or in a new one.</summary>
    private void Put()
    {
        // An item the page no longer shows (another report or page opened) is not changed any more
        if (_syncing || !CanEdit || State is not { Visual: { } visual } state || _item is { } shown && shown.Parent != Dashboard.Panel) return;
        _syncing = true;
        try
        {
            // One change, whether the visual is new or not
            using var edit = Dashboard.BeginEdit();
            var isNew = _item is null;
            _item ??= NewItem();
            Dashboard.SetVisual(_item, visual);
            edit.Commit();
            _known = Json(visual);
            state.HasVisual = true;
            if (isNew) Edit(_item);
        }
        finally
        {
            _syncing = false;
        }
    }

    // --- Reading ---

    private void OnIsReadingChanged()
    {
        EndSliding();
        if (IsReading)
        {
            // A title being typed is a change of whoever edited
            foreach (var tab in Pages.Tabs.ToArray()) tab.EndRename(true);
            Dashboard.SetReading(true, StaysReadOnly);
            FilterContext?.StartReading();
        }
        else
        {
            // Before the report can change again: what the reader did is not a change of it
            ResetVariables();
            FilterContext?.StopReading();
            Dashboard.SetReading(false, staysReadOnly: false);
        }
        Follow();
        ShowCommands();
        CommandManager.InvalidateRequerySuggested();
    }

    // A slider gives its value a little later: it belongs to the mode it was moved in
    private void EndSliding()
    {
        foreach (var variable in Descendants(this).OfType<VariableView>().ToArray()) variable.CommitPending();
    }

    private bool CanResetFilters => IsReading && (FilterContext?.CanReset == true || ChangedVariables().Any());

    /// <summary>
    /// While reading, puts back the filters of the report and of its pages and the values of its variables, and clears the selections made in the charts.
    /// </summary>
    public void ResetFilters()
    {
        if (!IsReading) return;
        EndSliding();
        ResetVariables();
        FilterContext?.Reset();
        CommandManager.InvalidateRequerySuggested();
    }

    // Those the reader gave another value; a value imposed by the application is not theirs
    private IEnumerable<ReportVariable> ChangedVariables() => Context?.Variables is { } variables && Dashboard.Report is { } report
        ? report.Variables.Where(v => !variables.IsImposed(v.Name) && variables.Find(v.Name) is { } current && current.Value != v.Value)
        : [];

    private void ResetVariables()
    {
        foreach (var variable in ChangedVariables().ToArray()) Context!.Variables.SetValue(variable.Name, variable.Value);
    }

    // --- Filters of the report ---

    private void OnFilterContextChanged(FilterContext? old, FilterContext? filters)
    {
        // Weak: the filters may be shared by the application
        if (old is not null)
        {
            WeakEventManager<FilterContext, EventArgs>.RemoveHandler(old, nameof(FilterContext.Changed), OnFiltersChanged);
            if (IsReading) old.StopReading();
        }
        if (filters is null) return;
        // The report's filters, whatever the context held: the same whether it comes before or after the report
        ApplyFilters();
        if (IsReading) filters.StartReading();
        WeakEventManager<FilterContext, EventArgs>.AddHandler(filters, nameof(FilterContext.Changed), OnFiltersChanged);
    }

    // Opened, or undone: the filters that apply are those of the report
    private void ApplyFilters(bool isOpened = false)
    {
        if (_syncing || FilterContext is not { } filters || Dashboard.Report is not { } report) return;
        _filters = report.Filters;
        // Opened again as it is, the report has not the filters of its reader
        if (Same(_filters, filters.SavedFilters) && !(isOpened && filters.IsReading)) return;
        _syncing = true;
        try
        {
            filters.Load(_filters);
        }
        finally
        {
            _syncing = false;
        }
    }

    // The user filters the whole report: a change of it like another
    private void OnFiltersChanged(object? sender, EventArgs e)
    {
        // Showing a page or selecting an element in a chart changes other filters
        if (_syncing || !CanEdit || FilterContext is not { } filters || Same(_filters, filters.SavedFilters)) return;
        _filters = [.. filters.SavedFilters];
        Dashboard.SetReportFilters(_filters);
    }

    private static bool Same(IReadOnlyList<ReportFilter> a, IReadOnlyList<ReportFilter> b) =>
        a.Count == b.Count && JsonSerializer.Serialize(a, ReportSerializer.Options) == JsonSerializer.Serialize(b, ReportSerializer.Options);
}

/// <summary>Names of the <see cref="Slot"/>s of a <see cref="ReportEditor"/>. Their content takes the <see cref="DesignerContext"/> as data context.</summary>
public static class ReportEditorSlots
{
    /// <summary>The bar above the page while it is edited: new visual, undo, redo.</summary>
    public const string Toolbar = "ReportEditor.Toolbar";

    /// <summary>The commands of the application above the page (<see cref="EditorConfiguration.Commands"/>), while it is edited or read.</summary>
    public const string Commands = "ReportEditor.Commands";

    /// <summary>The button going from editing to reading and back, above the page; hidden when the application only lets reports be read.</summary>
    public const string ReadingMode = "ReportEditor.ReadingMode";

    /// <summary>All the panes, beside the page while it is edited: another one goes before or after them (an <see cref="EditorPane"/>).</summary>
    public const string Panes = "ReportEditor.Panes";

    /// <summary>The pane of the filters, the only one a reader has.</summary>
    public const string FiltersPane = "ReportEditor.FiltersPane";

    /// <summary>The pane of the visual.</summary>
    public const string VisualizationsPane = "ReportEditor.VisualizationsPane";

    /// <summary>The pane of the data.</summary>
    public const string DataPane = "ReportEditor.DataPane";

    /// <summary>The tabs of the pages, under the page. Its content takes the <see cref="PageTabs"/> as data context.</summary>
    public const string PageTabs = "ReportEditor.PageTabs";

    /// <summary>The zoom of the page, beside the tabs: inside <see cref="PageTabs"/>.</summary>
    public const string Zoom = "ReportEditor.Zoom";
}
