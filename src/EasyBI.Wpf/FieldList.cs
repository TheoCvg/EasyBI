using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf;

/// <summary>
/// The fields of a semantic model, ready to be dragged (as <see cref="ModelField"/>, its hierarchies as <see cref="ModelHierarchy"/>): onto the wells of a
/// <see cref="Editor.ReportEditor"/>, or onto a dashboard to make or complete a visual. A model picker lists the
/// models of the <see cref="Context"/>; double-clicking a field runs <see cref="ActivateCommand"/>.
/// </summary>
/// <remarks>
/// Lookless: the default template (in <c>Themes/FieldList.xaml</c>) shows <see cref="ModelOptions"/>,
/// <see cref="Columns"/>, <see cref="Hierarchies"/>, <see cref="Measures"/> and the report's <see cref="Variables"/>, declares the
/// <see cref="FieldListSlots"/> and acts through <see cref="AddMeasureCommand"/>, <see cref="EditMeasureCommand"/>,
/// <see cref="DeleteMeasureCommand"/>, <see cref="ResetMeasureCommand"/>, <see cref="AddVariableCommand"/>,
/// <see cref="EditVariableCommand"/>, <see cref="DeleteVariableCommand"/>, <see cref="AddHierarchyCommand"/>,
/// <see cref="EditHierarchyCommand"/>, <see cref="DeleteHierarchyCommand"/>, <see cref="AddColumnCommand"/>,
/// <see cref="AddCalculatedColumnCommand"/>, <see cref="AddRelatedColumnCommand"/>, <see cref="EditColumnCommand"/> and <see cref="DeleteColumnCommand"/>.
/// </remarks>
public class FieldList : Control
{
    private readonly Dictionary<ISemanticModel, FieldGroup> _groups = [];
    private EasyBIContext? _followed;

    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(EasyBIContext), typeof(FieldList),
        new PropertyMetadata(null, (d, _) => ((FieldList)d).OnContextChanged()));

    /// <summary>The model whose fields are listed (two-way); the first model of the context by default.</summary>
    public static readonly DependencyProperty SelectedModelProperty = DependencyProperty.Register(
        nameof(SelectedModel), typeof(ISemanticModel), typeof(FieldList),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((FieldList)d).OnSelectedModelChanged()));

    /// <summary>
    /// Whether the fields of the models related to the <see cref="SelectedModel"/> are listed after its own, with the name of their
    /// model: what a visual of the model can show. Not by default: the user selects their model.
    /// </summary>
    public static readonly DependencyProperty ShowRelatedProperty = DependencyProperty.Register(
        nameof(ShowRelated), typeof(bool), typeof(FieldList), new PropertyMetadata(false, (d, _) => ((FieldList)d).Refresh()));

    /// <summary>Text searched in the field captions (two-way; see <see cref="TextMatch"/>): only the matching fields are listed.</summary>
    public static readonly DependencyProperty SearchProperty = DependencyProperty.Register(
        nameof(Search), typeof(string), typeof(FieldList),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((FieldList)d).Refresh()));

    /// <summary>Run with the <see cref="ModelField"/> or the <see cref="ModelHierarchy"/> double-clicked.</summary>
    public static readonly DependencyProperty ActivateCommandProperty = DependencyProperty.Register(
        nameof(ActivateCommand), typeof(ICommand), typeof(FieldList), new PropertyMetadata(null));

    /// <summary>
    /// Whether the fields are shown as a tree, all the models one under the other (<see cref="Groups"/>), instead of those of the
    /// <see cref="SelectedModel"/> in sections: what a <see cref="Editor.DataPane"/> shows.
    /// </summary>
    public static readonly DependencyProperty IsTreeProperty = DependencyProperty.Register(
        nameof(IsTree), typeof(bool), typeof(FieldList), new PropertyMetadata(false, (d, _) => ((FieldList)d).Refresh()));

    /// <summary>
    /// The visual being changed: each field then has a box, checked when the visual shows it, which adds it or removes it
    /// (<see cref="DesignerContext.Toggle"/>). No boxes when null, the default.
    /// </summary>
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(DesignerContext), typeof(FieldList), new PropertyMetadata(null));

    private static readonly DependencyPropertyKey GroupsPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Groups), typeof(IReadOnlyList<FieldGroup>), typeof(FieldList), new PropertyMetadata(Array.Empty<FieldGroup>()));

    public static readonly DependencyProperty GroupsProperty = GroupsPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey ModelOptionsPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ModelOptions), typeof(IReadOnlyList<Option<ISemanticModel>>), typeof(FieldList),
        new PropertyMetadata(Array.Empty<Option<ISemanticModel>>()));

    public static readonly DependencyProperty ModelOptionsProperty = ModelOptionsPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey ColumnsPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Columns), typeof(IReadOnlyList<ModelField>), typeof(FieldList), new PropertyMetadata(Array.Empty<ModelField>()));

    public static readonly DependencyProperty ColumnsProperty = ColumnsPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HierarchiesPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Hierarchies), typeof(IReadOnlyList<ModelHierarchy>), typeof(FieldList), new PropertyMetadata(Array.Empty<ModelHierarchy>()));

    public static readonly DependencyProperty HierarchiesProperty = HierarchiesPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey MeasuresPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Measures), typeof(IReadOnlyList<ModelField>), typeof(FieldList), new PropertyMetadata(Array.Empty<ModelField>()));

    public static readonly DependencyProperty MeasuresProperty = MeasuresPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey CanAddMeasurePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(CanAddMeasure), typeof(bool), typeof(FieldList), new PropertyMetadata(false));

    public static readonly DependencyProperty CanAddMeasureProperty = CanAddMeasurePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey VariablesPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Variables), typeof(IReadOnlyList<VariableItem>), typeof(FieldList), new PropertyMetadata(Array.Empty<VariableItem>()));

    public static readonly DependencyProperty VariablesProperty = VariablesPropertyKey.DependencyProperty;

    /// <summary>Opens the formula editor of a new variable of the report, over the <see cref="SelectedModel"/> (or of the model given as parameter).</summary>
    public static RoutedCommand AddVariableCommand { get; } = new(nameof(AddVariableCommand), typeof(FieldList));

    /// <summary>Edits a variable; the parameter (or the data context of the source) is its <see cref="VariableItem"/>.</summary>
    public static RoutedCommand EditVariableCommand { get; } = new(nameof(EditVariableCommand), typeof(FieldList));

    /// <summary>Deletes a variable after a confirmation; same parameter as <see cref="EditVariableCommand"/>.</summary>
    public static RoutedCommand DeleteVariableCommand { get; } = new(nameof(DeleteVariableCommand), typeof(FieldList));

    /// <summary>Opens the editor of a new hierarchy of the report, over the <see cref="SelectedModel"/> (or of the model given as parameter).</summary>
    public static RoutedCommand AddHierarchyCommand { get; } = new(nameof(AddHierarchyCommand), typeof(FieldList));

    /// <summary>Edits a hierarchy of the report; the parameter (or the data context of the source) is its <see cref="ModelHierarchy"/>.</summary>
    public static RoutedCommand EditHierarchyCommand { get; } = new(nameof(EditHierarchyCommand), typeof(FieldList));

    /// <summary>Deletes a hierarchy of the report after a confirmation; same parameter as <see cref="EditHierarchyCommand"/>.</summary>
    public static RoutedCommand DeleteHierarchyCommand { get; } = new(nameof(DeleteHierarchyCommand), typeof(FieldList));

    /// <summary>
    /// Opens the editor of a new column of the report, made from another one (groups of values, bins); the parameter (or the data context of
    /// the source) is its <see cref="ModelField"/>.
    /// </summary>
    public static RoutedCommand AddColumnCommand { get; } = new(nameof(AddColumnCommand), typeof(FieldList));

    /// <summary>Opens the editor of a new column of the <see cref="SelectedModel"/>, computed by a formula on each row (or of the model given as parameter).</summary>
    public static RoutedCommand AddCalculatedColumnCommand { get; } = new(nameof(AddCalculatedColumnCommand), typeof(FieldList));

    /// <summary>Opens the editor of a new column of the <see cref="SelectedModel"/>, taken from a related model: the revenue of each customer (or of the model given as parameter).</summary>
    public static RoutedCommand AddRelatedColumnCommand { get; } = new(nameof(AddRelatedColumnCommand), typeof(FieldList));

    /// <summary>Edits a column of the report; same parameter as <see cref="AddColumnCommand"/>.</summary>
    public static RoutedCommand EditColumnCommand { get; } = new(nameof(EditColumnCommand), typeof(FieldList));

    /// <summary>Deletes a column of the report after a confirmation; same parameter as <see cref="AddColumnCommand"/>.</summary>
    public static RoutedCommand DeleteColumnCommand { get; } = new(nameof(DeleteColumnCommand), typeof(FieldList));

    /// <summary>Opens the editor of a new calculated measure of the <see cref="SelectedModel"/> (or of the model given as parameter).</summary>
    public static RoutedCommand AddMeasureCommand { get; } = new(nameof(AddMeasureCommand), typeof(FieldList));

    /// <summary>
    /// Edits a measure: a calculated measure of the report, or a measure of the model, which the report then redefines.
    /// The parameter (or the data context of the source) is its <see cref="ModelField"/>.
    /// </summary>
    public static RoutedCommand EditMeasureCommand { get; } = new(nameof(EditMeasureCommand), typeof(FieldList));

    /// <summary>Deletes a calculated measure after a confirmation; same parameter as <see cref="EditMeasureCommand"/>.</summary>
    public static RoutedCommand DeleteMeasureCommand { get; } = new(nameof(DeleteMeasureCommand), typeof(FieldList));

    /// <summary>
    /// Restores a measure of the model that the report redefines, after a confirmation; same parameter as
    /// <see cref="EditMeasureCommand"/>.
    /// </summary>
    public static RoutedCommand ResetMeasureCommand { get; } = new(nameof(ResetMeasureCommand), typeof(FieldList));

    static FieldList() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FieldList), new FrameworkPropertyMetadata(typeof(FieldList)));

    public FieldList()
    {
        CommandBindings.Add(new CommandBinding(AddMeasureCommand,
            (_, e) => { if (Context is { } context && ModelOf(e) is { } model) EditMeasure(new CalculatedMeasureEditor(context, model)); },
            (_, e) => e.CanExecute = Context is not null && ModelOf(e) is not null));
        CommandBindings.Add(new CommandBinding(EditMeasureCommand,
            (_, e) => { if (Context is { } context && FieldOf(e) is { IsEditable: true } field) EditMeasure(new CalculatedMeasureEditor(context, field.Model, field.Definition)); },
            (_, e) => e.CanExecute = Context is not null && FieldOf(e) is { IsEditable: true }));
        CommandBindings.Add(new CommandBinding(DeleteMeasureCommand,
            (_, e) => { if (FieldOf(e) is { IsReportMeasure: true, Measure: { } measure }) DeleteMeasure(measure); },
            (_, e) => e.CanExecute = Context is not null && FieldOf(e) is { IsReportMeasure: true }));
        CommandBindings.Add(new CommandBinding(AddVariableCommand,
            (_, e) => { if (Context is { } context && ModelOf(e) is { } model) CalculatedMeasureWindow.EditVariable(context, model, Window.GetWindow(this)); },
            (_, e) => e.CanExecute = Context is not null && ModelOf(e) is not null));
        CommandBindings.Add(new CommandBinding(EditVariableCommand,
            (_, e) =>
            {
                if (Context is { } context && VariableOf(e) is { } item && (context.Models.FirstOrDefault(m => m.Metadata.Name == item.Variable.Model) ?? SelectedModel) is { } model)
                    CalculatedMeasureWindow.EditVariable(context, model, Window.GetWindow(this), item.Variable);
            },
            (_, e) => e.CanExecute = Context is not null && VariableOf(e) is not null));
        CommandBindings.Add(new CommandBinding(DeleteVariableCommand,
            (_, e) => { if (VariableOf(e) is { } item) DeleteVariable(item.Variable); },
            (_, e) => e.CanExecute = Context is not null && VariableOf(e) is not null));
        CommandBindings.Add(new CommandBinding(AddHierarchyCommand,
            (_, e) => { if (Context is { } context && ModelOf(e) is { } model) HierarchyWindow.Edit(context, model, Window.GetWindow(this)); },
            (_, e) => e.CanExecute = Context is not null && ModelOf(e) is not null));
        CommandBindings.Add(new CommandBinding(EditHierarchyCommand,
            (_, e) => { if (Context is { } context && HierarchyOf(e) is { Definition: { } hierarchy } item) HierarchyWindow.Edit(context, item.Model, Window.GetWindow(this), hierarchy); },
            (_, e) => e.CanExecute = Context is not null && HierarchyOf(e) is { IsReportHierarchy: true }));
        CommandBindings.Add(new CommandBinding(DeleteHierarchyCommand,
            (_, e) => { if (HierarchyOf(e) is { Definition: { } hierarchy }) DeleteHierarchy(hierarchy); },
            (_, e) => e.CanExecute = Context is not null && HierarchyOf(e) is { IsReportHierarchy: true }));
        CommandBindings.Add(new CommandBinding(AddColumnCommand,
            (_, e) => { if (Context is { } context && FieldOf(e) is { CanGroup: true } field) ColumnWindow.Create(context, field.Model, field.Field, Window.GetWindow(this)); },
            (_, e) => e.CanExecute = Context is not null && FieldOf(e) is { CanGroup: true }));
        CommandBindings.Add(new CommandBinding(AddCalculatedColumnCommand,
            (_, e) => { if (Context is { } context && ModelOf(e) is { } model) CalculatedMeasureWindow.EditColumn(context, model, Window.GetWindow(this)); },
            (_, e) => e.CanExecute = Context is not null && ModelOf(e) is not null));
        CommandBindings.Add(new CommandBinding(AddRelatedColumnCommand,
            (_, e) => { if (Context is { } context && ModelOf(e) is { } model) RelatedColumnWindow.Edit(context, model, Window.GetWindow(this)); },
            (_, e) => e.CanExecute = Context is { } context && ModelOf(e) is { } model && RelatedColumnEditor.HasSources(context, model)));
        CommandBindings.Add(new CommandBinding(EditColumnCommand,
            (_, e) =>
            {
                if (Context is not { } context || FieldOf(e) is not { Column: { } column } field) return;
                if (column.From is not null) RelatedColumnWindow.Edit(context, field.Model, Window.GetWindow(this), column);
                else if (column.Formula is null) ColumnWindow.Edit(context, field.Model, column, Window.GetWindow(this));
                else CalculatedMeasureWindow.EditColumn(context, field.Model, Window.GetWindow(this), column);
            },
            (_, e) => e.CanExecute = Context is not null && FieldOf(e) is { IsReportColumn: true }));
        CommandBindings.Add(new CommandBinding(DeleteColumnCommand,
            (_, e) => { if (FieldOf(e) is { Column: { } column }) DeleteColumn(column); },
            (_, e) => e.CanExecute = Context is not null && FieldOf(e) is { IsReportColumn: true }));
        CommandBindings.Add(new CommandBinding(ResetMeasureCommand,
            (_, e) => { if (FieldOf(e) is { IsRedefined: true } field) ResetMeasure(field); },
            (_, e) => e.CanExecute = Context is not null && FieldOf(e) is { IsRedefined: true }));
        // Captions follow the language (weak subscription: the list may be shorter-lived than the shared texts)
        PropertyChangedEventManager.AddHandler(LocalizedStrings.EasyBI, (_, _) => OnContextChanged(), string.Empty);
    }

    public EasyBIContext? Context
    {
        get => (EasyBIContext?)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public ISemanticModel? SelectedModel
    {
        get => (ISemanticModel?)GetValue(SelectedModelProperty);
        set => SetValue(SelectedModelProperty, value);
    }

    public string Search
    {
        get => (string)GetValue(SearchProperty);
        set => SetValue(SearchProperty, value);
    }

    public ICommand? ActivateCommand
    {
        get => (ICommand?)GetValue(ActivateCommandProperty);
        set => SetValue(ActivateCommandProperty, value);
    }

    /// <inheritdoc cref="ShowRelatedProperty"/>
    public bool ShowRelated
    {
        get => (bool)GetValue(ShowRelatedProperty);
        set => SetValue(ShowRelatedProperty, value);
    }

    /// <inheritdoc cref="IsTreeProperty"/>
    public bool IsTree
    {
        get => (bool)GetValue(IsTreeProperty);
        set => SetValue(IsTreeProperty, value);
    }

    /// <inheritdoc cref="StateProperty"/>
    public DesignerContext? State
    {
        get => (DesignerContext?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    /// <summary>The models with their fields, when <see cref="IsTree"/> is set: all of them, or those with a field matching the <see cref="Search"/>.</summary>
    public IReadOnlyList<FieldGroup> Groups => (IReadOnlyList<FieldGroup>)GetValue(GroupsProperty);

    /// <summary>The models of the <see cref="Context"/>, to pick the <see cref="SelectedModel"/> from.</summary>
    public IReadOnlyList<Option<ISemanticModel>> ModelOptions => (IReadOnlyList<Option<ISemanticModel>>)GetValue(ModelOptionsProperty);

    /// <summary>The columns of the <see cref="SelectedModel"/> matching the <see cref="Search"/>.</summary>
    public IReadOnlyList<ModelField> Columns => (IReadOnlyList<ModelField>)GetValue(ColumnsProperty);

    /// <summary>
    /// The hierarchies the <see cref="SelectedModel"/> declares, followed by the report's, matching the <see cref="Search"/>. Those of its dates are not
    /// listed: the column itself brings its own.
    /// </summary>
    public IReadOnlyList<ModelHierarchy> Hierarchies => (IReadOnlyList<ModelHierarchy>)GetValue(HierarchiesProperty);

    /// <summary>The measures of the <see cref="SelectedModel"/>, followed by the report's calculated measures, matching the <see cref="Search"/>.</summary>
    public IReadOnlyList<ModelField> Measures => (IReadOnlyList<ModelField>)GetValue(MeasuresProperty);

    /// <summary>Whether a calculated measure can be added: there is a context and a model.</summary>
    public bool CanAddMeasure => (bool)GetValue(CanAddMeasureProperty);

    /// <summary>
    /// The report's parameters, and its computed values and sets of values over the <see cref="SelectedModel"/>, matching
    /// the <see cref="Search"/>; those of all the models in a tree (<see cref="IsTree"/>). A set is dragged like a dimension.
    /// </summary>
    public IReadOnlyList<VariableItem> Variables => (IReadOnlyList<VariableItem>)GetValue(VariablesProperty);

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        // A list box's scroll viewer takes the wheel even when it has nothing to scroll: the sections scroll as one
        if (e.Handled || GetTemplateChild("PART_Scroller") is not ScrollViewer scroller
            || e.OriginalSource is not Visual source || !scroller.IsAncestorOf(source)) return;
        scroller.ScrollToVerticalOffset(scroller.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        // The event's source is the control itself: find the field under the pointer
        for (var element = InputHitTest(e.GetPosition(this)) as DependencyObject; element is not null && element != this; element = VisualTreeHelper.GetParent(element))
        {
            // Its box or one of its buttons was clicked twice
            if (element is ButtonBase) return;
            if (element is not ListBoxItem { DataContext: ModelField or ModelHierarchy } item) continue;
            if (ActivateCommand is { } command && command.CanExecute(item.DataContext)) command.Execute(item.DataContext);
            return;
        }
    }

    private void OnContextChanged()
    {
        // The report's calculated measures are listed with the model's (weak: the list may be shorter-lived than the context)
        if (_followed != Context)
        {
            if (_followed is not null)
            {
                WeakEventManager<MeasureContext, EventArgs>.RemoveHandler(_followed.Measures, nameof(MeasureContext.Changed), OnMeasuresChanged);
                WeakEventManager<VariableContext, EventArgs>.RemoveHandler(_followed.Variables, nameof(VariableContext.Changed), OnMeasuresChanged);
                WeakEventManager<HierarchyContext, EventArgs>.RemoveHandler(_followed.Hierarchies, nameof(HierarchyContext.Changed), OnMeasuresChanged);
                WeakEventManager<ColumnContext, EventArgs>.RemoveHandler(_followed.Columns, nameof(ColumnContext.Changed), OnMeasuresChanged);
            }
            _followed = Context;
            if (_followed is not null)
            {
                WeakEventManager<MeasureContext, EventArgs>.AddHandler(_followed.Measures, nameof(MeasureContext.Changed), OnMeasuresChanged);
                WeakEventManager<VariableContext, EventArgs>.AddHandler(_followed.Variables, nameof(VariableContext.Changed), OnMeasuresChanged);
                WeakEventManager<HierarchyContext, EventArgs>.AddHandler(_followed.Hierarchies, nameof(HierarchyContext.Changed), OnMeasuresChanged);
                WeakEventManager<ColumnContext, EventArgs>.AddHandler(_followed.Columns, nameof(ColumnContext.Changed), OnMeasuresChanged);
            }
        }
        var models = Context?.Models ?? [];
        SetValue(ModelOptionsPropertyKey, models.Select(m => new Option<ISemanticModel>(m, () => m.Metadata.Caption)).ToArray());
        if (SelectedModel is null || !models.Contains(SelectedModel)) SetCurrentValue(SelectedModelProperty, models.FirstOrDefault());
        Refresh();
    }

    private void OnSelectedModelChanged()
    {
        Refresh();
        // The fields of the visual being changed are at hand
        if (Groups.FirstOrDefault(g => g.Model == SelectedModel) is { } group) group.IsExpanded = true;
    }

    // The nodes of the tree stay the same, so that those the user unfolded stay so
    private void RefreshGroups(Func<ISemanticModel, IReadOnlyList<object>> itemsOf)
    {
        if (!IsTree)
        {
            SetValue(GroupsPropertyKey, Array.Empty<FieldGroup>());
            return;
        }
        var models = Context?.Models ?? [];
        foreach (var gone in _groups.Keys.Except(models).ToArray()) _groups.Remove(gone);
        var isSearching = !string.IsNullOrWhiteSpace(Search);
        var shown = new List<FieldGroup>();
        foreach (var model in models)
        {
            if (!_groups.TryGetValue(model, out var group)) _groups[model] = group = new FieldGroup(model) { IsExpanded = model == SelectedModel };
            group.Update(itemsOf(model), isSearching);
            if (!isSearching || group.Items.Count > 0) shown.Add(group);
        }
        if (!Groups.SequenceEqual(shown)) SetValue(GroupsPropertyKey, shown.ToArray());
    }

    private void Refresh()
    {
        var model = SelectedModel;
        var search = Search;
        var measures = Context?.Measures ?? new MeasureContext();
        ISemanticModel[] models = model is null ? [] : [model, .. ShowRelated && Context is { } shared ? shared.RelatedTo(model) : []];
        string? OriginOf(ISemanticModel owner) => owner == model ? null : owner.Metadata.Caption;
        var made = Context?.Columns ?? new ColumnContext();
        ReportColumn? ColumnOf(ISemanticModel owner, string name) => owner.Metadata.Fields.Any(f => f.Name == name) ? null : made.Find(owner.Metadata.Name, name);
        IEnumerable<ModelField> FieldsOf(ISemanticModel m) => measures.FieldsOf(made.Apply(m.Metadata))
                .Select(f => new ModelField(m, f, f.IsAggregated ? measures.Find(m.Metadata.Name, f.Name) : null) { Origin = OriginOf(m), Column = ColumnOf(m, f.Name) })
                .Select(f => f.Column is { From: not null } column && made.ProblemOf(column) is { } problem ? f with { IsBroken = true, Problem = problem } : f)
                // Those of the report that the model cannot compute: the user can repair them
                .Concat(made.Columns.Where(c => c.Model == m.Metadata.Name && !ColumnContext.IsUsable(c, m.Metadata, made.Columns))
                    .Select(c => new ModelField(m, new(c.Name, c.Caption.Length > 0 ? c.Caption : c.Name, FieldKind.Column, DataType.Text)) { Origin = OriginOf(m), Column = c, IsBroken = true }))
                .Where(f => TextMatch.Matches(f.Caption, search));
        ModelField[] fields = [.. models.SelectMany(FieldsOf)];
        SetValue(ColumnsPropertyKey, fields.Where(f => !f.IsMeasure).ToArray());
        // Not what a column of dates already brings
        IEnumerable<ModelHierarchy> HierarchiesOf(ISemanticModel m) => m.Metadata.Hierarchies.Where(h => Drilling.OfDate(m.Metadata, h.Name) is null).Select(h => new ModelHierarchy(m, h) { Origin = OriginOf(m) })
                // Those of the report, even when they no longer fit the model: the user can repair them
                .Concat((Context?.Hierarchies.Hierarchies ?? []).Where(h => h.Model == m.Metadata.Name)
                    .Select(h => new ModelHierarchy(m, new(h.Name, h.Caption, h.Levels), h) { IsBroken = !HierarchyContext.IsUsable(h, made.Apply(m.Metadata)), Origin = OriginOf(m), Metadata = made.Apply(m.Metadata) }))
                .Where(h => TextMatch.Matches(h.Caption, search));
        SetValue(HierarchiesPropertyKey, models.SelectMany(HierarchiesOf).ToArray());
        SetValue(MeasuresPropertyKey, fields.Where(f => f.IsMeasure).ToArray());
        SetValue(CanAddMeasurePropertyKey, model is not null && Context is not null);
        SetValue(VariablesPropertyKey, Context is not { } context ? Array.Empty<VariableItem>() : context.Variables.Variables
            .Where(v => IsTree || v.Model == model?.Metadata.Name || VariableFormula.Definition(v).Kind == VariableKind.Parameter)
            .Select(v => new VariableItem(v, Summary(context, v)))
            .Where(v => TextMatch.Matches(v.Caption, search))
            .ToArray());
        RefreshGroups(m =>
        {
            // Each under its own model: nothing to tell about where it comes from
            var own = FieldsOf(m).Select(f => f with { Origin = null }).ToArray();
            return [.. own.Where(f => !f.IsMeasure), .. HierarchiesOf(m).Select(h => h with { Origin = null }), .. own.Where(f => f.IsMeasure)];
        });
        // The buttons of the template ask their commands again
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnMeasuresChanged(object? sender, EventArgs e) => Refresh();

    // The model a command adds to: its parameter (a node of the tree), or the one selected
    private ISemanticModel? ModelOf(RoutedEventArgs e) =>
        (e as ExecutedRoutedEventArgs)?.Parameter as ISemanticModel ?? (e as CanExecuteRoutedEventArgs)?.Parameter as ISemanticModel ?? SelectedModel;

    // The command parameter, or the data context of the command source (a button of its item)
    private static ModelField? FieldOf(RoutedEventArgs e) =>
        (e as ExecutedRoutedEventArgs)?.Parameter as ModelField
        ?? (e as CanExecuteRoutedEventArgs)?.Parameter as ModelField
        ?? (e.OriginalSource as FrameworkElement)?.DataContext as ModelField;

    private static VariableItem? VariableOf(RoutedEventArgs e) =>
        (e as ExecutedRoutedEventArgs)?.Parameter as VariableItem
        ?? (e as CanExecuteRoutedEventArgs)?.Parameter as VariableItem
        ?? (e.OriginalSource as FrameworkElement)?.DataContext as VariableItem;

    private static ModelHierarchy? HierarchyOf(RoutedEventArgs e) =>
        (e as ExecutedRoutedEventArgs)?.Parameter as ModelHierarchy
        ?? (e as CanExecuteRoutedEventArgs)?.Parameter as ModelHierarchy
        ?? (e.OriginalSource as FrameworkElement)?.DataContext as ModelHierarchy;

    /// <summary>What a variable holds, in short: a parameter's value, otherwise its formula as the user reads it.</summary>
    internal static string Summary(EasyBIContext context, ReportVariable variable)
    {
        if (VariableFormula.Definition(variable).Kind == VariableKind.Parameter) return VariableContext.Display(variable);
        var model = context.Models.FirstOrDefault(m => m.Metadata.Name == variable.Model);
        return model is null ? variable.Formula : MeasureFormula.ToDisplay(variable.Formula, context.Columns.Apply(model.Metadata), context.Measures.For(variable.Model));
    }

    private void DeleteVariable(ReportVariable variable)
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!, Strings.Format(Strings.DeleteVariableConfirm, variable.Name),
            Strings.DeleteVariable, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) Context?.Variables.Remove(variable.Name);
    }

    private void DeleteHierarchy(ReportHierarchy hierarchy)
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!, Strings.Format(Strings.DeleteHierarchyConfirm, hierarchy.Caption),
            Strings.DeleteHierarchy, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) Context?.Hierarchies.Remove(hierarchy.Model, hierarchy.Name);
    }

    private void DeleteColumn(ReportColumn column)
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!, DeleteConfirmation(Context?.Columns ?? new ColumnContext(), column),
            Strings.DeleteColumn, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) Context?.Columns.Remove(column.Model, column.Name);
    }

    /// <summary>The question asked before deleting a column, naming the columns made from it.</summary>
    internal static string DeleteConfirmation(ColumnContext columns, ReportColumn column) =>
        columns.MadeFrom(column.Model, column.Name) is { Count: > 0 } users
            ? Strings.Format(Strings.DeleteUsedColumnConfirm, column.Caption, string.Join(", ", users.Select(u => Strings.Format(Strings.QuotedCaption, u.Caption))))
            : Strings.Format(Strings.DeleteColumnConfirm, column.Caption);

    private void DeleteMeasure(CalculatedMeasure measure)
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!, DeleteConfirmation(Context?.Measures ?? new MeasureContext(), measure),
            Strings.DeleteMeasure, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) Context?.Measures.Remove(measure.Model, measure.Name);
    }

    /// <summary>The question asked before deleting a measure, naming the measures whose formula uses it.</summary>
    internal static string DeleteConfirmation(MeasureContext measures, CalculatedMeasure measure) =>
        measures.Using(measure.Model, measure.Name) is { Count: > 0 } users
            ? Strings.Format(Strings.DeleteUsedMeasureConfirm, measure.Caption, string.Join(", ", users.Select(u => Strings.Format(Strings.QuotedCaption, u.Caption))))
            : Strings.Format(Strings.DeleteMeasureConfirm, measure.Caption);

    private void ResetMeasure(ModelField field)
    {
        var declared = field.Model.Metadata.GetField(field.Field.Name);
        var answer = MessageBox.Show(Window.GetWindow(this)!, Strings.Format(Strings.ResetMeasureConfirm, field.Caption, declared.Caption),
            Strings.ResetMeasure, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) Context?.Measures.Remove(field.Model.Metadata.Name, declared.Name);
    }

    private void EditMeasure(CalculatedMeasureEditor editor) =>
        new CalculatedMeasureWindow(editor) { Owner = Window.GetWindow(this) }.ShowDialog();
}
