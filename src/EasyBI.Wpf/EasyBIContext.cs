using System.Collections.Concurrent;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Renderers;

namespace EasyBI.Wpf;

/// <summary>
/// Configuration shared by the designer and the visuals: available models,
/// plugged-in renderers and theme. Charts are drawn with LiveCharts2 (<see cref="LiveCharts2Renderer"/>) until the
/// application plugs in renderers of its own (<see cref="UseRenderer"/>), LiveCharts2Renderer among them if it wants it.
/// </summary>
public sealed class EasyBIContext
{
    private static readonly IVisualRenderer[] BuiltInRenderers = [new KpiRenderer(), new GaugeRenderer(), new TableRenderer(), new MatrixRenderer(), new TextRenderer(), new ImageRenderer()];

    // Replaced rather than changed: visuals read it from the threads of their queries
    private IReadOnlyList<ISemanticModel> _models = [];
    private readonly ConcurrentDictionary<ISemanticModel, RelatedSemanticModel> _related = new();
    private readonly List<IVisualRenderer> _renderers = [];
    // Draws the charts until the application plugs in renderers of its own
    private readonly LiveCharts2Renderer _defaultRenderer = new();
    private IVisualRenderer? _activeRenderer;
    private BiTheme _theme = BiTheme.Default;
    private EditorConfiguration _editor = new();

    public EasyBIContext() => Columns.Source = () => SetSource(null);

    public static EasyBIContext Create() => new();

    /// <summary>Whether reports can be edited; false once <see cref="ForbidEditing"/> was called.</summary>
    public bool CanEditReports { get; private set; } = true;

    /// <summary>
    /// Reports are only read, for good: editors stay in reading mode, dashboards are read-only, and both refuse any change of their report. Call it
    /// before the controls get the context.
    /// </summary>
    /// <remarks>
    /// It keeps users from editing with the controls, tools that show or change them at runtime included. It is no protection against who controls
    /// the process: check who saves a report where it is saved, and filter confidential data in the model or on the server.
    /// </remarks>
    public EasyBIContext ForbidEditing()
    {
        CanEditReports = false;
        return this;
    }

    /// <summary>
    /// What the editor of reports shows and lets its users do: panes, visual types, rules, commands (see <see cref="EditorConfiguration"/>). It
    /// can change while an editor shows.
    /// </summary>
    /// <remarks>It adds to the rules, behaviors and slots of the controls: what one of them refuses is refused.</remarks>
    public EditorConfiguration Editor
    {
        get => _editor;
        set
        {
            _editor = value ?? throw new ArgumentNullException(nameof(value));
            EditorChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised when <see cref="Editor"/> is replaced.</summary>
    public event EventHandler? EditorChanged;

    /// <summary>
    /// Raised when the user picks a command of the application (<see cref="EditorConfiguration.Commands"/>), with what it is about: a visual, one of its
    /// elements, a field...
    /// </summary>
    public event EventHandler<CommandPickedEventArgs>? CommandPicked;

    internal void Pick(PickedCommand command, System.Windows.FrameworkElement? source) => CommandPicked?.Invoke(this, new CommandPickedEventArgs(command, source));

    /// <summary>Raised when the active renderer or the theme changes: visuals redraw.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised by <see cref="RefreshData"/>: the visuals of the model query again.</summary>
    public event EventHandler<DataChangedEventArgs>? DataChanged;

    /// <summary>
    /// Raised before the tooltip of a chart opens, with EasyBI's content (following the visual's settings): change
    /// <see cref="TooltipOpeningEventArgs.Content"/> to show something else, or set it to null to show nothing.
    /// </summary>
    public event EventHandler<TooltipOpeningEventArgs>? TooltipOpening;

    /// <summary>
    /// Raised when a visual cannot be shown because its query or its renderer threw, before it shows the failure: log
    /// it, change the message, or hide the details from the end user (see <see cref="VisualFailedEventArgs"/>).
    /// </summary>
    public event EventHandler<VisualFailedEventArgs>? VisualFailed;

    /// <summary>
    /// The menu of a visual is opening, for the whole visual or one of its elements: the application adds its entries,
    /// which act on what the user points at (see <see cref="VisualMenuOpeningEventArgs.Interaction"/>). Without entries,
    /// no menu opens. Entries that every client has are described instead (<see cref="EditorConfiguration.Commands"/>).
    /// </summary>
    public event EventHandler<VisualMenuOpeningEventArgs>? VisualMenuOpening;

    /// <summary>The menu of a visual with the moves in its hierarchy, the commands of <see cref="Editor"/> and the application's entries (<see cref="VisualMenuOpening"/>); null when it has none.</summary>
    internal System.Windows.Controls.ContextMenu? MenuFor(VisualView view, InteractionContext interaction)
    {
        var args = new VisualMenuOpeningEventArgs(view, interaction, new System.Windows.Controls.ContextMenu());
        // The moves in the hierarchy of the visual first: the application sees them, and may remove them
        foreach (var move in view.DrillMenu(interaction)) args.Menu.Items.Add(move);
        var place = interaction.Element is null ? CommandPlace.Visual : CommandPlace.Element;
        var commands = Editor.CommandsFor(place, interaction.Visual, isReading: DashboardView.GetIsReadOnly(view) || Editor.IsReadOnly || !CanEditReports).ToArray();
        if (commands.Length > 0 && args.Menu.Items.Count > 0) args.Menu.Items.Add(new System.Windows.Controls.Separator());
        foreach (var command in commands)
        {
            // A text block: an underscore is not an access key
            var item = new System.Windows.Controls.MenuItem { Header = new System.Windows.Controls.TextBlock { Text = command.Caption.ToString() }, ToolTip = command.Description?.ToString() };
            item.Click += (_, _) => Pick(new PickedCommand(command.Id, command.Place) { Interaction = interaction }, view);
            args.Menu.Items.Add(item);
        }
        VisualMenuOpening?.Invoke(this, args);
        return args.Cancel || args.Menu.Items.Count == 0 ? null : args.Menu;
    }

    public IReadOnlyList<ISemanticModel> Models => _models;

    /// <summary>How a failed visual shows its failure: EasyBI's message, then the application's changes (<see cref="VisualFailed"/>).</summary>
    internal VisualFailedEventArgs FailureFor(VisualDefinition visual, Exception exception, VisualFailureStage stage, string? renderer)
    {
        var args = new VisualFailedEventArgs(visual, exception, stage, renderer);
        VisualFailed?.Invoke(this, args);
        return args;
    }

    /// <summary>The content of a chart's tooltip: EasyBI's, then the application's changes (<see cref="TooltipOpening"/>).</summary>
    internal TooltipContent? TooltipFor(VisualDefinition visual, VisualDescription description, BiTheme theme, int category, IReadOnlyList<int> series)
    {
        var args = new TooltipOpeningEventArgs(visual, description, category, series, Tooltips.Build(description, theme, category, series));
        TooltipOpening?.Invoke(this, args);
        return args.Content;
    }

    /// <summary>
    /// The calculated measures the end user defined in the open report: field lists offer them with the model's
    /// measures, and visuals compute them. A <see cref="Dashboard.DashboardView"/> loads and saves them with its document.
    /// </summary>
    public MeasureContext Measures { get; } = new();

    /// <summary>
    /// The variables of the open report (parameters and sets of values): visuals replace the references to them before
    /// querying, <see cref="VisualType.Variable"/> visuals let the end user change them. A
    /// <see cref="Dashboard.DashboardView"/> loads and saves them with its document.
    /// </summary>
    public VariableContext Variables { get; } = new();

    /// <summary>
    /// Where the sets chosen by a rule find their values: the models of the context, the report's filters of
    /// <paramref name="filters"/>, the calculated measures.
    /// </summary>
    public SetSource SetSource(FilterContext? filters) => new(FindModel)
    {
        Filters = model => filters?.FiltersOn(model) ?? [],
        Measures = Measures.Measures,
        Relations = Relations,
    };

    /// <summary>
    /// The visual types the designer offers and the visuals follow: EasyBI's, and those the application adds
    /// (<see cref="AddVisualType"/>) or the renderers bring. Change it, or give the one of a server
    /// (<see cref="VisualTypeCatalog.From"/>), before plugging in renderers and showing the designer.
    /// </summary>
    public VisualTypeCatalog VisualTypes { get; set; } = new();

    /// <summary>
    /// The periods, presentations and accumulations the designer offers for the measures (see <see cref="TimeCatalog"/>):
    /// <see cref="TimeCatalog.Default"/>, the one models compute with, unless the application gives another one.
    /// </summary>
    public TimeCatalog Time { get; set; } = TimeCatalog.Default;

    /// <summary>
    /// The aggregations the designer offers for the columns (see <see cref="AggregationCatalog"/>):
    /// <see cref="AggregationCatalog.Default"/>, the one models compute with, unless the application gives another one. A chip
    /// offers what the catalog holds when it is selected.
    /// </summary>
    public AggregationCatalog Aggregations { get; set; } = AggregationCatalog.Default;

    /// <summary>
    /// The ways the designer offers to show a value against a total (see <see cref="ShowAsCatalog"/>): <see cref="ShowAsCatalog.Default"/>,
    /// the one models compute with, unless the application gives another one.
    /// </summary>
    public ShowAsCatalog ShowAs { get; set; } = ShowAsCatalog.Default;

    /// <summary>
    /// The themes the editor offers for the reports (see <see cref="ReportThemeCatalog"/>): <see cref="ReportThemeCatalog.Default"/>, unless the
    /// application gives another one.
    /// </summary>
    public ReportThemeCatalog ReportThemes { get; set; } = ReportThemeCatalog.Default;

    /// <summary>
    /// The periods of comparison and the presentations the end user added to the open report: the designer offers them
    /// after those of <see cref="Time"/>, and visuals send those they use to their model. A
    /// <see cref="Dashboard.DashboardView"/> loads and saves them with its document.
    /// </summary>
    public ComparisonContext Comparisons { get; } = new();

    /// <summary>
    /// The hierarchies the end user built in the open report: field lists and the designer offer them after those of the
    /// models, and visuals explore them. A <see cref="Dashboard.DashboardView"/> loads and saves them with its document.
    /// </summary>
    public HierarchyContext Hierarchies { get; } = new();

    /// <summary>
    /// The columns the end user made in the open report, from those of the models (<see cref="ReportColumn"/>: groups, bins, formulas, values of a related model): field lists,
    /// filters and the designer offer them like those of the models, and visuals compute them. A <see cref="Dashboard.DashboardView"/> loads
    /// and saves them with its document.
    /// </summary>
    public ColumnContext Columns { get; } = new();

    /// <summary>The relations between the models (<see cref="Relate"/>), through which the filters of one reach the visuals of another.</summary>
    public RelationContext Relations { get; } = new();

    /// <summary>The metadata of a model with the hierarchies of the report (<see cref="Hierarchies"/>) after its own.</summary>
    public ModelMetadata MetadataOf(ISemanticModel model) => Hierarchies.Apply(WithRelated(model).Metadata);

    /// <summary>The visual without the hierarchies that the user deleted from the report (see <see cref="HierarchyContext.Clean"/>).</summary>
    internal VisualDefinition Clean(VisualDefinition visual) => Hierarchies.Clean(visual, FindModel(visual.Model)?.Metadata);

    /// <summary>The catalog the designer offers: <see cref="Time"/> with the entries of the report (<see cref="Comparisons"/>).</summary>
    public TimeCatalog ReportTime => Comparisons.Apply(Time);

    /// <summary>The renderers plugged in by <see cref="UseRenderer"/>; none plugged in, the default LiveCharts2 one.</summary>
    public IReadOnlyList<IVisualRenderer> Renderers => _renderers.Count > 0 ? _renderers : [_defaultRenderer];

    /// <summary>The renderer charts are drawn with first: the first one plugged in, else the default LiveCharts2 one.</summary>
    public IVisualRenderer? ActiveRenderer
    {
        get => _activeRenderer ?? Renderers[0];
        set
        {
            var previous = ActiveRenderer;
            // The default is never chosen explicitly, so that a renderer plugged in later still replaces it
            _activeRenderer = value == _defaultRenderer ? null : value;
            if (ActiveRenderer == previous) return;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public BiTheme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public EasyBIContext AddModel(ISemanticModel model)
    {
        _models = [.. _models, model];
        return this;
    }

    /// <summary>
    /// Relates two models of the context on a column they have in common: <c>Relate("sales", "CustomerId", "customers", "Id")</c>.
    /// What filters the customers (a filter of the page, a click in one of their visuals) then filters the sales.
    /// </summary>
    /// <param name="model">The model that is filtered, with several rows for one of the other's: the sales.</param>
    /// <param name="field">Its column in common.</param>
    /// <param name="to">The model whose filters apply: the customers.</param>
    /// <param name="toField">Its column in common.</param>
    /// <param name="bothWays">Whether what filters the sales filters the customers as well.</param>
    /// <exception cref="KeyNotFoundException">A model is not in the context yet, or has no such field.</exception>
    /// <exception cref="ArgumentException">A field is a measure, the columns do not hold the same type of values, or the models are already related.</exception>
    public EasyBIContext Relate(string model, string field, string to, string toField, bool bothWays = false)
    {
        var (column, other) = (GetModel(model).Metadata.GetField(field), GetModel(to).Metadata.GetField(toField));
        foreach (var side in new[] { column, other })
            if (side.Kind != FieldKind.Column) throw new ArgumentException($"'{side.Name}' is a measure: models are related on columns.");
        if (column.DataType != other.DataType)
            throw new ArgumentException($"'{model}.{field}' ({column.DataType}) and '{to}.{toField}' ({other.DataType}) do not hold the same type of values.");
        Relations.Add(new ModelRelation(model, field, to, toField) { BothWays = bothWays });
        return this;
    }

    /// <summary>
    /// Declares a visual type of the application (see <see cref="VisualTypeCatalog.Add"/>); a renderer listing it in
    /// its <see cref="RendererCapabilities.Types"/> draws it.
    /// </summary>
    public EasyBIContext AddVisualType(VisualTypeDefinition definition)
    {
        VisualTypes.Add(definition);
        return this;
    }

    /// <summary>
    /// Plugs in a renderer; the first one becomes the <see cref="ActiveRenderer"/>. The visual types it brings
    /// (<see cref="RendererCapabilities.VisualTypes"/>) are declared, unless they already are.
    /// </summary>
    public EasyBIContext UseRenderer(IVisualRenderer renderer)
    {
        foreach (var definition in renderer.Capabilities.VisualTypes.Where(d => !VisualTypes.Contains(d.Type)))
            VisualTypes.Add(definition);
        _renderers.Add(renderer);
        return this;
    }

    /// <summary>
    /// Tells the visuals that the data behind a model changed (rows added, source replaced): they query again, although
    /// their query is the same, and the sets of values chosen by a rule are computed again. Without a model name, every
    /// visual queries again. Can be called from any thread.
    /// </summary>
    public void RefreshData(string? model = null)
    {
        Variables.Refresh();
        Relations.Refresh();
        DataChanged?.Invoke(this, new DataChangedEventArgs(model));
    }

    /// <summary>
    /// The fields a user can pick in a model: the model's own, as the report redefines them, with the columns made from them
    /// (<see cref="Columns"/>), then the calculated measures of the report.
    /// </summary>
    public IEnumerable<FieldDescriptor> FieldsOf(ISemanticModel model) => Measures.FieldsOf(Columns.Apply(model.Metadata));

    /// <summary>A field of a model, as the report redefines it, or one of the report's calculated measures on it.</summary>
    public FieldDescriptor GetField(ISemanticModel model, string name) => Measures.GetField(Columns.Apply(model.Metadata), name);

    /// <summary>
    /// The model with the columns of the report (<see cref="Columns"/>) and the fields of the models related to it (<see cref="Relate"/>): what
    /// a visual of the model can show. A model that does not run queries (<see cref="QuerySemanticModel"/>) has no related one.
    /// </summary>
    public ISemanticModel WithRelated(ISemanticModel model) =>
        IsRelated(model)
            ? _related.GetOrAdd(model, m => new RelatedSemanticModel((QuerySemanticModel)Columns.Apply(m), Relations,
                name => _models.FirstOrDefault(o => o.Metadata.Name == name) is { } other ? Columns.Apply(other) : null))
            : model is RelatedSemanticModel ? model : Columns.Apply(model);

    private bool IsRelated(ISemanticModel model) =>
        model is QuerySemanticModel and not RelatedSemanticModel && Relations.Relations.Any(r => r.Model == model.Metadata.Name || r.To == model.Metadata.Name);

    /// <summary>The models whose fields a visual of <paramref name="model"/> can show besides its own, the closest first.</summary>
    internal IEnumerable<ISemanticModel> RelatedTo(ISemanticModel model) =>
        WithRelated(model).Metadata.Fields.Select(f => f.Model).OfType<string>().Distinct().Select(GetModel);

    /// <summary>The model of a visual, with the fields of the related ones; null when it is not registered.</summary>
    internal ISemanticModel? FindModel(string name) => _models.FirstOrDefault(m => m.Metadata.Name == name) is { } model ? WithRelated(model) : null;

    /// <summary>A field of any model as a visual of <paramref name="model"/> has it; null when the models are not related.</summary>
    internal FieldDescriptor? FieldIn(ISemanticModel model, ModelField field)
    {
        if (field.IsBroken) return null;
        if (field.Model == model) return field.Field;
        var name = RelatedSemanticModel.NameOf(field.Model.Metadata.Name, field.Field.Name);
        return FieldsOf(WithRelated(model)).FirstOrDefault(f => f.Name == name && f.Model is not null);
    }

    /// <summary>A hierarchy of any model as a visual of <paramref name="model"/> has it; null when the models are not related.</summary>
    internal HierarchyDescriptor? HierarchyIn(ISemanticModel model, ModelHierarchy hierarchy) =>
        hierarchy.Model == model ? hierarchy.Hierarchy
        : Drilling.Find(MetadataOf(model), RelatedSemanticModel.NameOf(hierarchy.Model.Metadata.Name, hierarchy.Hierarchy.Name));

    public ISemanticModel GetModel(string name) =>
        _models.FirstOrDefault(m => m.Metadata.Name == name)
        ?? throw new KeyNotFoundException($"Model '{name}' is not registered.");

    /// <summary>Checks that a loaded report only references registered models and fields.</summary>
    public IReadOnlyList<string> Validate(ReportDefinition report) =>
        // The columns are those of the report to check, not of the open one
        ReportValidator.Validate(report, _models.Select(m => IsRelated(m)
            ? new RelatedSemanticModel((QuerySemanticModel)m, Relations, name => _models.FirstOrDefault(o => o.Metadata.Name == name)).Metadata
            : m.Metadata));

    /// <summary>
    /// Capability negotiation: the active renderer if it can draw the type, otherwise another
    /// renderer of <see cref="Renderers"/>, otherwise a built-in one (KPI, table, text, image).
    /// </summary>
    public IVisualRenderer? ResolveRenderer(VisualType type) => Resolve(new HashSet<VisualType> { type });

    /// <summary>
    /// Same negotiation for a whole visual: the renderer must support every type it uses, including the chart types
    /// of its measures (a chart mixing bars and a line needs both).
    /// </summary>
    public IVisualRenderer? ResolveRenderer(VisualDefinition visual) => Resolve(VisualPipeline.TypesOf(visual));

    private IVisualRenderer? Resolve(IReadOnlyCollection<VisualType> types)
    {
        bool Draws(IVisualRenderer renderer) => types.All(renderer.Capabilities.Types.Contains);
        if (ActiveRenderer is { } active && Draws(active)) return active;
        return Renderers.Concat(BuiltInRenderers).FirstOrDefault(Draws);
    }
}

/// <summary>Which model's data changed; null for every model.</summary>
public sealed class DataChangedEventArgs(string? model) : EventArgs
{
    public string? Model { get; } = model;
}

/// <summary>A command of the application the user picked (see <see cref="EasyBIContext.CommandPicked"/>).</summary>
public sealed class CommandPickedEventArgs(PickedCommand command, System.Windows.FrameworkElement? source) : EventArgs
{
    /// <summary>The command, and what it is about, as data.</summary>
    public PickedCommand Command { get; } = command;

    /// <summary>
    /// The control it was picked in: the view of the visual (<see cref="VisualView"/>) for its menu, the editor for a field or the bar. It tells one
    /// dashboard of the application from another. Null when a designer is used without an editor.
    /// </summary>
    public System.Windows.FrameworkElement? Source { get; } = source;
}

/// <summary>The tooltip about to open over a chart (see <see cref="EasyBIContext.TooltipOpening"/>).</summary>
public sealed class TooltipOpeningEventArgs(VisualDefinition visual, VisualDescription description, int category, IReadOnlyList<int> series,
    TooltipContent? content) : EventArgs
{
    public VisualDefinition Visual { get; } = visual;

    /// <summary>What the chart draws: its axes, series and values.</summary>
    public VisualDescription Description { get; } = description;

    /// <summary>The hovered category, an index in <see cref="AxisDescription.Categories"/> (the last one is the total of a waterfall).</summary>
    public int Category { get; } = category;

    /// <summary>The hovered series, indexes in <see cref="VisualDescription.Series"/>.</summary>
    public IReadOnlyList<int> Series { get; } = series;

    /// <summary>What the tooltip shows; null shows no tooltip.</summary>
    public TooltipContent? Content { get; set; } = content;
}
