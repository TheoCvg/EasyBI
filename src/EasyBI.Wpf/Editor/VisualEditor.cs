using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The editor of one visual: the panes of the <see cref="ReportEditor"/> (its filters, its type, wells and format, the data) around a preview of
/// it. For a visual edited on its own, in a dialog or in a page of the application.
/// </summary>
/// <remarks>
/// <para>
/// It takes the <see cref="Context"/> and the <see cref="Visual"/> being edited (two-way), in XAML or in code:
/// <c>&lt;bi:VisualEditor Context="{Binding Context}" Visual="{Binding EditedVisual}" /&gt;</c>. The <see cref="Rules"/> its changes must pass are
/// added in code or declared as behaviors (<see cref="DesignerRuleBehavior"/>).
/// </para>
/// <para>
/// Lookless: the default template (in <c>Themes/ReportEditor.xaml</c>) takes the <see cref="State"/> as data context, and so do its
/// <see cref="VisualEditorSlots"/>.
/// </para>
/// </remarks>
public class VisualEditor : Control, IDesignerRules
{
    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(EasyBIContext), typeof(VisualEditor),
        new PropertyMetadata(null, (d, e) => ((VisualEditor)d).OnContextChanged((EasyBIContext?)e.OldValue, (EasyBIContext?)e.NewValue)));

    /// <summary>
    /// The visual being edited (two-way). Setting it loads the visual (a new history of changes; null starts a new one); every change of the end
    /// user comes back into it.
    /// </summary>
    public static readonly DependencyProperty VisualProperty = DependencyProperty.Register(
        nameof(Visual), typeof(VisualDefinition), typeof(VisualEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((VisualEditor)d).OnVisualChanged((VisualDefinition?)e.NewValue)));

    private static readonly DependencyPropertyKey StatePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(State), typeof(DesignerContext), typeof(VisualEditor), new PropertyMetadata(null));

    public static readonly DependencyProperty StateProperty = StatePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey PanesPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Panes), typeof(EditorPanes), typeof(VisualEditor), new PropertyMetadata(new EditorPanes()));

    /// <summary>The panes the application gives the editor (<see cref="EditorConfiguration.Panes"/>), for its template: an absent one does not show.</summary>
    public static readonly DependencyProperty PanesProperty = PanesPropertyKey.DependencyProperty;

    /// <summary>Whether the pane of the filters is open (two-way; true by default).</summary>
    public static readonly DependencyProperty IsFiltersPaneOpenProperty = RegisterPane(nameof(IsFiltersPaneOpen));

    /// <summary>Whether the pane of the visual is open (two-way; true by default). Selecting a field opens it.</summary>
    public static readonly DependencyProperty IsVisualizationsPaneOpenProperty = RegisterPane(nameof(IsVisualizationsPaneOpen));

    /// <summary>Whether the pane of the data is open (two-way; true by default).</summary>
    public static readonly DependencyProperty IsDataPaneOpenProperty = RegisterPane(nameof(IsDataPaneOpen));

    private static DependencyProperty RegisterPane(string name) => DependencyProperty.Register(
        name, typeof(bool), typeof(VisualEditor), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    static VisualEditor() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(VisualEditor), new FrameworkPropertyMetadata(typeof(VisualEditor)));

    private bool _syncing;

    public VisualEditor()
    {
        Rules.CollectionChanged += OnRulesChanged;
        // Undo and redo the changes of the visual, wherever the keyboard is (a text box being edited keeps its own)
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (_, _) => State?.Undo(), (_, e) => e.CanExecute = State?.CanUndo == true));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (_, _) => State?.Redo(), (_, e) => e.CanExecute = State?.CanRedo == true));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        // The keys of the chips, wherever the keyboard is but in a text: there is no page to take them
        ChipKeyboard.Attach(this, () => State);
    }

    public EasyBIContext? Context
    {
        get => (EasyBIContext?)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public VisualDefinition? Visual
    {
        get => (VisualDefinition?)GetValue(VisualProperty);
        set => SetValue(VisualProperty, value);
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

    /// <summary>
    /// The rules every change of the visual must pass, after those of the application's configuration (<see cref="EasyBIContext.Editor"/>; see <see cref="DesignerContext.Rules"/>): each returns null to accept the change, or the
    /// message telling why it is refused. They stay when the <see cref="Context"/> changes.
    /// </summary>
    public ObservableCollection<Func<VisualChange, string?>> Rules { get; } = [];

    /// <summary>
    /// The visual as the panes change it, created for the <see cref="Context"/> (read-only): the data context of the template, for what the control
    /// does not expose itself (undo, selection, properties...).
    /// </summary>
    public DesignerContext? State => (DesignerContext?)GetValue(StateProperty);

    private void OnEditorChanged(object? sender, EventArgs e) => FollowConfiguration();

    private void FollowConfiguration()
    {
        var panes = Context?.Editor.Panes ?? new();
        PaneStates.Apply(this, Panes, panes, IsFiltersPaneOpenProperty, IsVisualizationsPaneOpenProperty, IsDataPaneOpenProperty);
        SetValue(PanesPropertyKey, panes);
    }

    private void OnContextChanged(EasyBIContext? previous, EasyBIContext? context)
    {
        if (previous is not null) WeakEventManager<EasyBIContext, EventArgs>.RemoveHandler(previous, nameof(EasyBIContext.EditorChanged), OnEditorChanged);
        if (context is not null) WeakEventManager<EasyBIContext, EventArgs>.AddHandler(context, nameof(EasyBIContext.EditorChanged), OnEditorChanged);
        FollowConfiguration();
        if (State is { } old) old.PropertyChanged -= OnStatePropertyChanged;
        var state = context is null ? null : new DesignerContext(context) { ReportTheme = EasyBITheme.GetReportTheme(this) };
        if (state is not null) state.Host = (this, () => null);
        SetValue(StatePropertyKey, state);
        if (state is null) return;
        foreach (var rule in Rules) state.Rules.Add(rule);
        Load(state, Visual);
        state.PropertyChanged += OnStatePropertyChanged;
    }

    // The visual is shown as in its report (EasyBITheme.ReportTheme, set around the editor)
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == EasyBITheme.ReportThemeProperty && State is { } state) state.ReportTheme = (ReportTheme?)e.NewValue;
    }

    private void OnVisualChanged(VisualDefinition? visual)
    {
        if (!_syncing && State is { } state) Load(state, visual);
    }

    // The visual given is the one edited: the state's rebuilt copy of it is not pushed back
    private void Load(DesignerContext state, VisualDefinition? visual)
    {
        _syncing = true;
        try
        {
            // A new visual starts with a type offered, whatever the one before
            if (visual is null) state.Start(state.Context.Editor.VisualTypes.Includes(state.SelectedType) ? state.SelectedType : state.NewType);
            else state.Load(visual);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnRulesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (State is not { } state) return;
        state.Rules.Clear();
        foreach (var rule in Rules) state.Rules.Add(rule);
    }

    private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DesignerContext.Visual) && !_syncing)
        {
            _syncing = true;
            try
            {
                SetCurrentValue(VisualProperty, State?.Visual);
            }
            finally
            {
                _syncing = false;
            }
        }
        // Selecting a field shows its settings: the pane opens if it was folded
        else if (e.PropertyName == nameof(DesignerContext.SelectedItem) && State?.SelectedItem is not null)
            SetCurrentValue(IsVisualizationsPaneOpenProperty, true);
    }
}

/// <summary>Names of the <see cref="Slot"/>s of a <see cref="VisualEditor"/>. Their content takes the <see cref="DesignerContext"/> as data context.</summary>
public static class VisualEditorSlots
{
    /// <summary>The bar above the preview: undo, redo.</summary>
    public const string Toolbar = "VisualEditor.Toolbar";

    /// <summary>The preview of the visual.</summary>
    public const string Preview = "VisualEditor.Preview";

    /// <summary>All the panes, beside the preview: another one goes before or after them (an <see cref="EditorPane"/>).</summary>
    public const string Panes = "VisualEditor.Panes";

    /// <summary>The pane of the filters.</summary>
    public const string FiltersPane = "VisualEditor.FiltersPane";

    /// <summary>The pane of the visual.</summary>
    public const string VisualizationsPane = "VisualEditor.VisualizationsPane";

    /// <summary>The pane of the data.</summary>
    public const string DataPane = "VisualEditor.DataPane";
}
