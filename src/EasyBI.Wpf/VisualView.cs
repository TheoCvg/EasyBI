using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using EasyBI.Wpf.Renderers;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf;

/// <summary>
/// Displays a <see cref="VisualDefinition"/>: runs the query, then delegates
/// drawing to the renderer resolved by the context.
/// </summary>
/// <remarks>
/// The last result is cached: changing the renderer, theme, visual type or title redraws
/// without querying the source again. Charts take their colors from the <see cref="EasyBITheme"/> resources
/// (palette, text, grid lines, background), and redraw when the theme changes; a palette set on
/// <see cref="EasyBIContext.Theme"/> takes precedence over the resources'. With a <see cref="FilterContext"/> (inherited property,
/// set once on the dashboard container), the visual applies the global filters and becomes
/// interactive: clicking an element filters the other visuals. References to the report's variables
/// (<see cref="EasyBIContext.Variables"/>) are replaced by their values before querying, and the visual follows their
/// changes; a <see cref="VisualType.Variable"/> visual shows a <see cref="VariableView"/>. A visual whose axis has a hierarchy
/// shows buttons to explore it, and its menu too: <see cref="DrillPath"/> is where the user is.
/// </remarks>
public class VisualView : ContentControl
{
    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(EasyBIContext), typeof(VisualView),
        new PropertyMetadata(null, (d, e) => ((VisualView)d).OnContextChanged((EasyBIContext?)e.OldValue)));

    public static readonly DependencyProperty DefinitionProperty = DependencyProperty.Register(
        nameof(Definition), typeof(VisualDefinition), typeof(VisualView),
        new PropertyMetadata(null, (d, _) => ((VisualView)d).Refresh()));

    /// <summary>
    /// Where the user is in the hierarchy of the visual (two-way; see <see cref="Drilling"/>); null on its first level. The path of
    /// another visual, or from another level, is left as it is and has no effect.
    /// </summary>
    public static readonly DependencyProperty DrillPathProperty = DependencyProperty.Register(
        nameof(DrillPath), typeof(DrillPath), typeof(VisualView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((VisualView)d).Refresh()));

    /// <summary>
    /// False holds the view's queries back (an off-screen visual of a dashboard): changes are only taken into account,
    /// with one query, once it is true again. True by default.
    /// </summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(VisualView),
        new PropertyMetadata(true, (d, e) => { if ((bool)e.NewValue) ((VisualView)d).Refresh(); }));

    public static readonly DependencyProperty ShowTitleProperty = DependencyProperty.Register(
        nameof(ShowTitle), typeof(bool), typeof(VisualView), new PropertyMetadata(true, (d, _) => ((VisualView)d).Draw()));

    /// <summary>False when what holds the view draws the frame of the visual itself, as a dashboard item does with its card.</summary>
    public static readonly DependencyProperty ShowFrameProperty = DependencyProperty.Register(
        nameof(ShowFrame), typeof(bool), typeof(VisualView), new PropertyMetadata(true, (d, _) => ((VisualView)d).Draw()));

    /// <summary>Dashboard filters, inherited by all descendant elements.</summary>
    public static readonly DependencyProperty FilterContextProperty = DependencyProperty.RegisterAttached(
        nameof(FilterContext), typeof(FilterContext), typeof(VisualView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, OnFilterContextChanged));

    /// <summary>
    /// Raised (bubbling) when the user picks an element of the visual (a bar, a slice, a row), just before it changes the
    /// cross-filtering selection: containers use it to leave such a click to the visual (Ctrl+click on a dashboard).
    /// </summary>
    public static readonly RoutedEvent DataSelectedEvent = EventManager.RegisterRoutedEvent(
        "DataSelected", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(VisualView));

    // Follow the theme: these properties take the theme's resources, and redraw the chart when they change
    private static readonly DependencyProperty ForegroundProbeProperty = DependencyProperty.Register(
        "ForegroundProbe", typeof(object), typeof(VisualView), new PropertyMetadata(null, OnResourcesChanged));

    private static readonly DependencyProperty PaletteProbeProperty = DependencyProperty.Register(
        "PaletteProbe", typeof(object), typeof(VisualView), new PropertyMetadata(null, OnResourcesChanged));

    private static readonly DependencyProperty SurfaceProbeProperty = DependencyProperty.Register(
        "SurfaceProbe", typeof(object), typeof(VisualView), new PropertyMetadata(null, OnResourcesChanged));

    // Never the report theme's: tells whether the application is light or dark
    private static readonly DependencyProperty BackgroundProbeProperty = DependencyProperty.Register(
        "BackgroundProbe", typeof(object), typeof(VisualView), new PropertyMetadata(null, OnResourcesChanged));

    // The report theme keeps what the application leaves to it, and completes what it changed
    private static void OnResourcesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((VisualView)d).UpdateReportTheme();
        OnThemeChanged(d, e);
    }

    private readonly ReportThemeResources _themeResources;
    private CancellationTokenSource? _pending;
    private bool _redrawQueued;
    private VisualData? _last;
    private string? _lastQueryKey;
    // The visual as last queried: filters of the dashboard applied, variables replaced by their values
    private VisualDefinition? _resolved;
    // Where the user was in its hierarchy then
    private (DrillPath? Path, DrillState? State) _resolvedDrill;
    // A click on an element goes into it
    private bool _clickDrills;
    // What the renderer drew last: the elements of a menu are found in it
    private VisualDescription? _drawn;
    private VisualDefinition? _drawnVisual;
    private DrillState? _drawnDrill;
    private int _refreshes;
    private VariableView? _variableView;

    public VisualView()
    {
        _themeResources = new ReportThemeResources(this);
        SetResourceReference(BackgroundProbeProperty, EasyBITheme.BackgroundBrushKey);
        SetResourceReference(ForegroundProbeProperty, EasyBITheme.ForegroundBrushKey);
        SetResourceReference(PaletteProbeProperty, EasyBITheme.ChartPaletteKey);
        SetResourceReference(SurfaceProbeProperty, EasyBITheme.SurfaceBrushKey);
        // The menu key, or a right click the renderer left: the menu of the visual as a whole
        ContextMenuOpening += (_, e) =>
        {
            if (ContextMenu is not null) return;
            e.Handled = true;
            OpenMenu(null, fromKeyboard: e.CursorLeft < 0);
        };
        Loaded += (_, _) =>
        {
            Subscribe(Context, FilterContext);
            UpdateReportTheme();
            EasyBILocalization.CultureChanged += OnCultureChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            Unsubscribe(Context, FilterContext);
            EasyBILocalization.CultureChanged -= OnCultureChanged;
            if (_pending is not null) Cancel();
        };
    }

    public EasyBIContext? Context
    {
        get => (EasyBIContext?)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public VisualDefinition? Definition
    {
        get => (VisualDefinition?)GetValue(DefinitionProperty);
        set => SetValue(DefinitionProperty, value);
    }

    /// <inheritdoc cref="DrillPathProperty"/>
    public DrillPath? DrillPath
    {
        get => (DrillPath?)GetValue(DrillPathProperty);
        set => SetValue(DrillPathProperty, value);
    }

    public bool ShowTitle
    {
        get => (bool)GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
    }

    /// <summary>Whether the view draws the background and the border the visual asks for (<see cref="VisualFormat.Frame"/>); true by default.</summary>
    public bool ShowFrame
    {
        get => (bool)GetValue(ShowFrameProperty);
        set => SetValue(ShowFrameProperty, value);
    }

    public FilterContext? FilterContext
    {
        get => (FilterContext?)GetValue(FilterContextProperty);
        set => SetValue(FilterContextProperty, value);
    }

    /// <inheritdoc cref="DataSelectedEvent"/>
    public event RoutedEventHandler DataSelected
    {
        add => AddHandler(DataSelectedEvent, value);
        remove => RemoveHandler(DataSelectedEvent, value);
    }

    public static FilterContext? GetFilterContext(DependencyObject element) =>
        (FilterContext?)element.GetValue(FilterContextProperty);

    public static void SetFilterContext(DependencyObject element, FilterContext? value) =>
        element.SetValue(FilterContextProperty, value);

    /// <summary>Name of the renderer used for the last rendering (useful for debugging).</summary>
    public string? RenderedBy { get; private set; }

    private static void OnThemeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // Both probes change together when a theme is swapped: one redraw
        var view = (VisualView)d;
        if (view._redrawQueued) return;
        view._redrawQueued = true;
        view.Dispatcher.InvokeAsync(() =>
        {
            view._redrawQueued = false;
            view.Draw();
        });
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != EasyBITheme.ReportThemeProperty) return;
        UpdateReportTheme();
        OnThemeChanged(this, e);
    }

    private void UpdateReportTheme()
    {
        // While the base class is being made, or before the view is in the page it is drawn in
        if (IsLoaded) _themeResources.Update(Context?.Theme);
    }

    // The visual with the look the report's theme gives it
    private VisualDefinition Themed(VisualDefinition visual) => EasyBITheme.GetReportTheme(this)?.Apply(visual) ?? visual;

    private BiTheme ChartTheme(EasyBIContext context) => EasyBITheme.ChartTheme(this, context.Theme);

    private static void OnFilterContextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var (old, current) = ((FilterContext?)e.OldValue, (FilterContext?)e.NewValue);
        if (d is VisualView view)
        {
            if (view.IsLoaded)
            {
                if (old is not null) old.Changed -= view.OnFiltersUpdated;
                if (current is not null) current.Changed += view.OnFiltersUpdated;
            }
            view.Refresh();
        }
    }

    /// <summary>Where the user is in the hierarchy of the visual, and where they can go; null without a hierarchy.</summary>
    internal DrillState? Drill =>
        Context is { } context && Definition is { } visual && context.FindModel(visual.Model) is { } model
            ? Drilling.StateOf(visual, context.MetadataOf(model), DrillPath, context.VisualTypes)
            : null;

    private void OnContextChanged(EasyBIContext? old)
    {
        if (IsLoaded)
        {
            Unsubscribe(old, null);
            Subscribe(Context, null);
        }
        // Another context may expose different data under the same model name
        _lastQueryKey = null;
        Refresh();
    }

    private void Subscribe(EasyBIContext? context, FilterContext? filters)
    {
        if (context is not null)
        {
            context.Changed += OnContextUpdated;
            context.DataChanged += OnDataChanged;
            context.Measures.Changed += OnMeasuresUpdated;
            context.Variables.Changed += OnVariablesUpdated;
            context.Comparisons.Changed += OnMeasuresUpdated;
            context.Hierarchies.Changed += OnHierarchiesUpdated;
            context.Columns.Changed += OnMeasuresUpdated;
        }
        if (filters is not null) filters.Changed += OnFiltersUpdated;
    }

    private void Unsubscribe(EasyBIContext? context, FilterContext? filters)
    {
        if (context is not null)
        {
            context.Changed -= OnContextUpdated;
            context.DataChanged -= OnDataChanged;
            context.Measures.Changed -= OnMeasuresUpdated;
            context.Variables.Changed -= OnVariablesUpdated;
            context.Comparisons.Changed -= OnMeasuresUpdated;
            context.Hierarchies.Changed -= OnHierarchiesUpdated;
            context.Columns.Changed -= OnMeasuresUpdated;
        }
        if (filters is not null) filters.Changed -= OnFiltersUpdated;
    }

    // Renderer or theme: the data did not change, so only redraw.
    private void OnContextUpdated(object? sender, EventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        UpdateReportTheme();
        Draw();
    });

    // The data changed behind the same query: forget the last one so that it runs again
    private void OnDataChanged(object? sender, DataChangedEventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        if (e.Model is { } changed && Definition?.Model is { } model && changed != model && (Context is null || !IsFollowed(Context, changed, model))) return;
        _lastQueryKey = null;
        Refresh();
    });

    private void OnFiltersUpdated(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Refresh);

    // A calculated measure, a column or a comparison of the report changed: only the visuals showing it get another query (it is
    // part of the query key)
    private void OnMeasuresUpdated(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Refresh);

    private void OnHierarchiesUpdated(object? sender, EventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        if (Definition?.Axis.Any(a => a.Hierarchy is not null) == true) Refresh();
    });

    // Only the visuals using a variable, directly or through their measures, query again: the others are not even redrawn.
    // A variable visual updates its own view.
    private void OnVariablesUpdated(object? sender, EventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        if (Context is { } context && Definition is { } visual && visual.Type != VisualType.Variable && UsesVariables(context, visual)) Refresh();
    });

    private bool UsesVariables(EasyBIContext context, VisualDefinition visual) =>
        VariableReferences.UsedBy(FilterContext?.Apply(visual) ?? visual).Count > 0
        // Those of the filters that reach it through a relation
        || FilterContext is { } filters && context.Models.Select(m => m.Metadata.Name).Any(m => IsFollowed(context, m, visual.Model)
            && VariableReferences.UsedBy(new VisualDefinition { Filters = filters.FiltersFor(visual, m) }).Count > 0)
        || MeasuresOf(context, visual).Any(m => MeasureFormula.Variables(m.Formula).Count > 0);

    // Those of its tooltips only when its type shows them, as the query does
    private static IReadOnlyList<CalculatedMeasure> MeasuresOf(EasyBIContext context, VisualDefinition visual) =>
        context.Measures.UsedBy(Tooltips.Has(visual.Type, context.VisualTypes) ? visual : visual with { Tooltip = null },
            context.FindModel(visual.Model)?.Metadata);

    // A visual follows the models that filter its own, and those it may have fields of
    private static bool IsFollowed(EasyBIContext context, string model, string visualModel) =>
        context.Relations.Reaches(model, visualModel) || context.FindModel(visualModel)?.Metadata.Fields.Any(f => f.Model == model) == true;

    // Captions and formatted values come with the result: the culture is part of the query key
    private void OnCultureChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Refresh);

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>Re-runs the query if it changed, otherwise redraws the last result; nothing while <see cref="IsActive"/> is false.</summary>
    public async void Refresh()
    {
        if (!IsLoaded || !IsActive || Context is not { } context || Definition is not { } visual)
            return;

        // A slower resolution of the variables started before must not show its visual after this one
        var refresh = ++_refreshes;
        if (VisualValidator.Validate(visual, context.VisualTypes) is { } problem)
        {
            Cancel();
            Show(visual, Message(problem));
            return;
        }

        // The levels shown of its hierarchy
        var drill = (DrillPath, Drill);
        visual = Drilling.Apply(visual, drill.Drill);

        // The values of the variables: right away, unless a set or a computed value has to be queried first
        VisualDefinition effective;
        IReadOnlyList<CalculatedMeasure> measures = context.Measures.Measures;
        try
        {
            var source = context.SetSource(FilterContext);
            effective = await context.Variables.ResolveAsync(visual.Type.IsContent() ? visual : FilterContext?.Apply(visual) ?? visual, source);
            if (!visual.Type.IsContent())
            {
                // The filters of the related models
                if (FilterContext is { } filters)
                {
                    if (context.FindModel(visual.Model) is RelatedSemanticModel several)
                        effective = await several.FilterAsync(effective, m => filters.FiltersFor(visual, m), source, context.Variables);
                    else if (await context.Relations.FiltersAsync(visual.Model, m => filters.FiltersFor(visual, m), source, context.Variables) is { Count: > 0 } related)
                        effective = effective with { Filters = [.. effective.Filters, .. related] };
                }
                // Only the measures the visual uses: a variable failing elsewhere must not break it
                var used = MeasuresOf(context, visual);
                var resolved = (await context.Variables.ResolveAsync(used, source)).ToDictionary(m => (m.Model, m.Name));
                measures = [.. measures.Select(m => resolved.TryGetValue((m.Model, m.Name), out var value) ? value : m)];
            }
        }
        catch (Exception ex)
        {
            if (refresh != _refreshes) return;
            Cancel();
            _last = null;
            _resolved = null;
            ShowFailure(context, visual, ex, VisualFailureStage.Query, null);
            return;
        }
        // A later refresh took over
        if (refresh != _refreshes) return;
        _resolved = effective;
        _resolvedDrill = drill;

        if (visual.Type.IsContent())
        {
            // Text, image and variable: nothing to query
            Cancel();
            _last = new VisualData(new ResultSet([], []));
            Draw();
            return;
        }

        var columns = context.Columns.UsedBy(effective, MeasuresOf(context, visual));
        // Those of other models that they come from: their values change with them
        var behind = context.Columns.Behind(columns, context.Measures, name => context.FindModel(name)?.Metadata);
        var queryKey = JsonSerializer.Serialize(new
        {
            effective.Model,
            // A matrix has the data of its totals too
            IsMatrix = effective.Type == VisualType.Matrix,
            Query = effective.ToQuery(measures, context.FindModel(effective.Model)?.Metadata, context.VisualTypes),
            Columns = columns.Concat(behind.Columns).Distinct(),
            behind.Measures,
            // A tuple serializes without its fields
            Periods = context.Comparisons.UsedBy(effective).Periods,
            context.Comparisons.UsedBy(effective).Outputs,
            Culture = EasyBILocalization.UICulture.Name,
            Format = EasyBILocalization.FormatCulture.Name,
        }, ReportSerializer.Options);
        if (queryKey == _lastQueryKey)
        {
            // Same query (running or done): nothing to re-run
            Draw();
            return;
        }

        Cancel();
        var cts = _pending = new CancellationTokenSource();
        _lastQueryKey = queryKey;
        try
        {
            var model = context.WithRelated(context.GetModel(visual.Model));
            var data = await model.GetDataAsync(effective.ToDataRequest(model.Metadata, measures, context.VisualTypes, context.Comparisons), cts.Token);
            if (cts.IsCancellationRequested) return;
            _last = data;
            _pending = null;
            Draw();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
            {
                _last = null;
                _lastQueryKey = null;
                ShowFailure(context, visual, ex, VisualFailureStage.Query, null);
            }
        }
        finally
        {
            if (_pending == cts) _pending = null;
            cts.Dispose();
        }
    }

    private void Cancel()
    {
        _pending?.Cancel();
        _pending = null;
        _lastQueryKey = null;
    }

    /// <summary>Draws the last result with the current renderer and theme, without querying.</summary>
    private void Draw()
    {
        if (!IsLoaded || _pending is not null || _last is null || Context is not { } context || Definition is not { } visual)
            return;

        var filters = FilterContext;
        var shown = Themed(_resolved ?? filters?.Apply(visual) ?? visual);
        if (visual.Type == VisualType.Variable)
        {
            // The same view while the variable is the same: changing its value must not interrupt the user
            if (_variableView is null || _variableView.Variable != visual.Variable)
                _variableView = new VariableView { Variable = visual.Variable };
            _variableView.Context = context;
            if (!ReferenceEquals(_shownBody, _variableView) || _shownHeader != HeaderOf(shown))
            {
                (_variableView.Parent as Panel)?.Children.Remove(_variableView);
                Show(shown, _variableView);
            }
            return;
        }

        var renderer = context.ResolveRenderer(visual);
        if (renderer is null)
        {
            Show(visual, Message(Strings.Format(Strings.NoRenderer, visual.Type)));
            return;
        }

        try
        {
            RenderedBy = renderer.Name;
            // Only the display may have changed since the query: described again, with the same data
            var description = VisualPipeline.Describe(shown, _last);
            var theme = ChartTheme(context);
            // What the chart is drawn on
            if (ThemeColor.Hex(theme, description.Frame?.Background) is { } background) theme = theme with { Background = background };
            // A long legend shows its entries by pages, turned by a pager over the chart
            var pager = visual.Type.IsCartesian() || visual.Type.IsCircular() ? new LegendPager() : null;
            var (path, drill) = _resolvedDrill;
            // What was picked at another level is no longer shown. Known here rather than when the path changes: a view going from a
            // visual to another may get its path first
            if (_drawn?.Id == visual.Id && _drawnDrill is { } before && (drill is null ? before.CanGoUp : !IsSamePlace(before, drill))) filters?.ClearSelection(visual.Id);
            var host = new VisualHost(description, theme)
            {
                Highlight = filters?.HighlightFor(description),
                // Ctrl+click adds to (or removes from) the selection of this visual
                Selected = filters is null && drill is null ? null : selection =>
                {
                    // A level on its way out: the click was not for the next one
                    if (!ReferenceEquals(path, DrillPath)) return;
                    RaiseEvent(new RoutedEventArgs(DataSelectedEvent, this));
                    if (_clickDrills && drill is not null && Drilling.ElementOf(drill, SelectionFilters.Element(description, selection)) is { } into)
                        GoTo(Drilling.Into(drill, into));
                    else
                        filters?.Select(description, selection, ModifierKeysState.Ctrl, drill, context.FindModel(visual.Model)?.Metadata);
                },
                // A right click on an element opens the menu of the visual for it
                MenuAsked = selection => OpenMenu(selection),
                // Tooltips: EasyBI's content, with the application's changes
                Tooltip = (category, series) => context.TooltipFor(shown, description, theme, category, series),
                LegendPager = pager,
            };
            _drawn = description;
            _drawnVisual = shown;
            _drawnDrill = drill;
            var body = renderer.Render(description, host);
            Show(shown, pager is null ? body : new Grid { Children = { body, new ChartLegendPager { Pager = pager } } });
        }
        catch (Exception ex)
        {
            ShowFailure(context, visual, ex, VisualFailureStage.Render, renderer.Name);
        }
    }

    /// <summary>
    /// The context of an element of the visual as last drawn (<paramref name="selection"/>, as its renderer reports
    /// it; null for the visual as a whole): what restricts its data, the page's filters and the report's parameters
    /// included. Null without a visual.
    /// </summary>
    public InteractionContext? InteractionFor(DataSelection? selection)
    {
        if (Definition is not { } visual) return null;
        // What is on the screen, even while another level loads; before anything is drawn, what will be
        if (_drawn is { } drawn && drawn.Id == visual.Id)
            return InteractionContext.Create(visual, drawn, selection, FilterContext, Context?.Variables, _drawnVisual, _drawnDrill);
        var shown = Drilling.Apply(visual, Drill);
        return InteractionContext.Create(visual, null, selection, FilterContext, Context?.Variables, FilterContext?.Apply(shown) ?? shown, Drill);
    }

    private static bool IsSamePlace(DrillState one, DrillState other) =>
        one.Levels.SequenceEqual(other.Levels) && one.Elements.Count == other.Elements.Count && one.Elements.Zip(other.Elements, (a, b) => a.SameAs(b)).All(same => same);

    private void GoTo(DrillPath path) => SetCurrentValue(DrillPathProperty, path.Steps.Count == 0 ? null : path);

    /// <summary>The moves in the hierarchy of the visual, for its menu: into the element pointed at, then for all of them.</summary>
    internal IEnumerable<MenuItem> DrillMenu(InteractionContext interaction)
    {
        if (Drill is not { } drill) yield break;
        if (Drilling.ElementOf(drill, interaction.Element) is { } element)
            yield return Move(Strings.Format(Strings.DrillInto, string.Join(" / ", element.Fields.Select((f, i) => f.Display(element.Values[i])))), Drilling.Into(drill, element));
        if (drill.CanGoDown) yield return Move(Strings.DrillNext, Drilling.Next(drill));
        if (drill.CanExpand) yield return Move(Strings.DrillExpand, Drilling.Expand(drill));
        if (drill.CanGoUp) yield return Move(Strings.DrillUp, Drilling.Up(drill));

        MenuItem Move(string header, DrillPath path)
        {
            // A text block: the underscore of a value is not an access key
            var item = new MenuItem { Header = new TextBlock { Text = header } };
            item.Click += (_, _) => GoTo(path);
            return item;
        }
    }

    /// <summary>The buttons exploring the hierarchy of the visual, after what the user went into.</summary>
    private FrameworkElement DrillBar(DrillState drill)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 4) };
        if (drill.Description is { Length: > 0 } description)
            bar.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                MaxWidth = 220,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = description,
            }.Themed(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey));
        bar.Children.Add(Move("M8,13 L8,3 M4,7 L8,3 L12,7", Strings.DrillUp, drill.CanGoUp, Drilling.Up(drill)));
        var click = Prepared(new System.Windows.Controls.Primitives.ToggleButton { IsChecked = _clickDrills }, "M8,3 L8,13 M4,9 L8,13 L12,9", Strings.DrillMode, drill.CanGoDown);
        click.Click += (_, _) =>
        {
            _clickDrills = click.IsChecked == true;
            ShowMode();
        };
        ShowMode();
        bar.Children.Add(click);
        bar.Children.Add(Move("M5,3 L5,13 M2,10 L5,13 L8,10 M11,3 L11,13 M8,10 L11,13 L14,10", Strings.DrillNext, drill.CanGoDown, Drilling.Next(drill)));
        bar.Children.Add(Move("M8,3 L8,7 M4,13 L4,7 L12,7 L12,13 M2,11 L4,13 L6,11 M10,11 L12,13 L14,11", Strings.DrillExpand, drill.CanExpand, Drilling.Expand(drill)));
        return bar;

        // Only marked while it is on
        void ShowMode()
        {
            if (_clickDrills) click.SetResourceReference(BackgroundProperty, EasyBITheme.AccentSoftBrushKey);
            else click.Background = Brushes.Transparent;
        }

        Button Move(string icon, string name, bool isEnabled, DrillPath path)
        {
            var button = Prepared(new Button { Background = Brushes.Transparent }, icon, name, isEnabled);
            button.Click += (_, _) => GoTo(path);
            return button;
        }

        static T Prepared<T>(T button, string icon, string name, bool isEnabled) where T : System.Windows.Controls.Primitives.ButtonBase
        {
            button.Content = new System.Windows.Shapes.Path { Data = Geometry.Parse(icon), Width = 16, Height = 16, StrokeThickness = 1.3 }
                .Themed(System.Windows.Shapes.Shape.StrokeProperty, EasyBITheme.MutedForegroundBrushKey);
            button.Padding = new Thickness(2);
            button.BorderThickness = new Thickness(0);
            button.Cursor = System.Windows.Input.Cursors.Hand;
            button.IsEnabled = isEnabled;
            button.Opacity = isEnabled ? 1 : 0.4;
            button.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            return button;
        }
    }

    /// <summary>
    /// Opens the menu of the visual for an element (null: the visual as a whole), with the application's entries
    /// (<see cref="EasyBIContext.VisualMenuOpening"/>) and the moves in its hierarchy; returns it, or null when it has none.
    /// </summary>
    internal ContextMenu? OpenMenu(DataSelection? selection, bool fromKeyboard = false)
    {
        if (Context is not { } context || InteractionFor(selection) is not { } interaction) return null;
        if (context.MenuFor(this, interaction) is not { } menu) return null;
        menu.PlacementTarget = this;
        menu.Placement = fromKeyboard ? System.Windows.Controls.Primitives.PlacementMode.Center : System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
        return menu;
    }

    /// <summary>The failure the visual shows in place of its content; null while it shows its content or a message.</summary>
    internal VisualFailedEventArgs? Failure { get; private set; }

    /// <summary>
    /// A short message instead of the exception, with Retry (the query runs again) and, unless the application hides
    /// them, the details for a bug report.
    /// </summary>
    private void ShowFailure(EasyBIContext context, VisualDefinition visual, Exception exception, VisualFailureStage stage, string? renderer)
    {
        var failure = context.FailureFor(visual, exception, stage, renderer);
        var icon = new System.Windows.Shapes.Path
        {
            // A circle with an exclamation mark, cut out (even-odd)
            Data = Geometry.Parse("F0 M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 Z M11,6.5 L13,6.5 L13,13.5 L11,13.5 Z M11,15.5 L13,15.5 L13,17.5 L11,17.5 Z"),
            Width = 28,
            Height = 28,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8),
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, EasyBITheme.ErrorBrushKey);

        var message = Message(failure.Message);
        message.Margin = new Thickness(0, 0, 0, 10);
        message.VerticalAlignment = VerticalAlignment.Top;

        var retry = new Button { Content = Strings.VisualFailedRetry, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(4) };
        retry.Click += (_, _) =>
        {
            _lastQueryKey = null;
            Refresh();
        };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        actions.Children.Add(retry);
        if (failure.ShowDetails)
        {
            var details = new Button { Content = Strings.VisualFailedDetails, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(4) };
            details.Click += (_, _) => new VisualFailureWindow(failure) { Owner = Window.GetWindow(this) }.ShowDialog();
            actions.Children.Add(details);
        }

        var panel = new StackPanel { MaxWidth = 360, Margin = new Thickness(16) };
        panel.Children.Add(icon);
        panel.Children.Add(message);
        panel.Children.Add(actions);
        // A small dashboard tile shrinks the whole message rather than cutting its buttons
        Show(visual, new Viewbox { Child = panel, StretchDirection = StretchDirection.DownOnly });
        Failure = failure;
    }

    // What the visual shows, and around what
    private UIElement? _shownBody;
    private (string Title, VisualFormat? Format, string? TitleColor, string? Foreground, ReportTheme? Theme, bool ShowTitle, bool ShowFrame)? _shownHeader;

    private void Show(VisualDefinition visual, UIElement body)
    {
        visual = Themed(visual);
        Failure = null;
        _shownBody = body;
        _shownHeader = HeaderOf(visual);
        var root = new DockPanel { LastChildFill = true };
        var header = new DockPanel();
        if (Drill is { } drill)
        {
            var bar = DrillBar(drill);
            DockPanel.SetDock(bar, Dock.Right);
            header.Children.Add(bar);
        }
        if (ShowTitle && Titles(visual) is { } titles) header.Children.Add(titles);
        if (header.Children.Count > 0)
        {
            // Without a title, the buttons stay on their side
            header.LastChildFill = header.Children[header.Children.Count - 1] is StackPanel { Orientation: Orientation.Vertical };
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
        }
        if (FilterContext is { } filters && filters.SelectionOf(visual.Id) is { } selection
            && Context?.FindModel(selection.Model) is { } model)
        {
            var chip = SelectionChip(selection.Describe(model.Metadata), () => filters.ClearSelection(visual.Id));
            DockPanel.SetDock(chip, Dock.Top);
            root.Children.Add(chip);
        }
        root.Children.Add(body);
        // Inherited by the texts that say nothing of theirs
        var theme = EasyBITheme.ChartTheme(this, Context?.Theme);
        if (ThemeFont.Of(theme) is { } font) TextElement.SetFontFamily(root, font);
        if (theme.FontSize is { } size) TextElement.SetFontSize(root, size);
        var hasSurface = EasyBITheme.GetReportTheme(this) is { } report && EasyBITheme.HasSurface(this, report);
        if (hasSurface) TextElement.SetForeground(root, ThemeColor.Brush(theme, theme.Foreground));
        Content = !ShowFrame || visual.Format?.Frame is null && !hasSurface ? root
            : new VisualFrame { Visual = visual, Context = Context, Padding = new Thickness(8), Child = root };
    }

    // The title takes its color once: another theme makes another header
    private (string Title, VisualFormat? Format, string? TitleColor, string? Foreground, ReportTheme? Theme, bool ShowTitle, bool ShowFrame) HeaderOf(VisualDefinition visual) =>
        (visual.Title, visual.Format, ThemeColor.Hex(EasyBITheme.ChartTheme(this, Context?.Theme), visual.Format?.Title?.Color ?? ThemeColors.Muted),
            EasyBITheme.ChartTheme(this, Context?.Theme).Foreground, EasyBITheme.GetReportTheme(this), ShowTitle, ShowFrame);

    // The title and the line under it, one of them or null for none
    private StackPanel? Titles(VisualDefinition visual)
    {
        var format = visual.Format?.Title ?? new TitleFormat();
        var alignment = format.Alignment switch
        {
            TextAlign.Center => TextAlignment.Center,
            TextAlign.Right => TextAlignment.Right,
            _ => TextAlignment.Left,
        };
        var panel = new StackPanel { Margin = new Thickness(4, 0, 4, 6) };
        var theme = EasyBITheme.ChartTheme(this, Context?.Theme);
        if (!string.IsNullOrWhiteSpace(visual.Title))
        {
            var title = new TextBlock
            {
                Text = visual.Title,
                FontSize = format.FontSize is > 0 and var size ? size : theme.Sized(15),
                FontWeight = FontWeights.SemiBold,
                TextAlignment = alignment,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            if (ThemeColor.Brush(theme, format.Color) is { } color) title.Foreground = color;
            panel.Children.Add(title);
        }
        if (!string.IsNullOrWhiteSpace(format.Subtitle))
            panel.Children.Add(new TextBlock
            {
                Text = format.Subtitle,
                FontSize = theme.Sized(12),
                TextAlignment = alignment,
                TextTrimming = TextTrimming.CharacterEllipsis,
            }.Themed(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey));
        return panel.Children.Count == 0 ? null : panel;
    }

    private static FrameworkElement SelectionChip(string description, Action clearSelection)
    {
        var clear = new Button
        {
            Content = "✕",
            FontSize = 10,
            Padding = new Thickness(5, 0, 5, 0),
            Margin = new Thickness(6, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = Strings.ClearSelection,
        };
        clear.Click += (_, _) => clearSelection();
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        TextElement.SetFontSize(panel, 12);
        panel.Children.Add(new TextBlock
        {
            Text = Strings.Format(Strings.Selection, description),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        panel.Children.Add(clear);
        return new Border
        {
            Child = panel,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(4, 0, 4, 6),
            Padding = new Thickness(10, 2, 4, 2),
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
        }.Themed(Border.BackgroundProperty, EasyBITheme.AccentSoftBrushKey).Themed(Border.BorderBrushProperty, EasyBITheme.AccentSoftBorderBrushKey);
    }

    private static TextBlock Message(string text, ComponentResourceKey? brush = null) => new TextBlock
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(16),
    }.Themed(TextBlock.ForegroundProperty, brush ?? EasyBITheme.MutedForegroundBrushKey);
}

internal static class ThemeExtensions
{
    /// <summary>Binds a property to a theme resource (dynamically, so that it follows theme changes).</summary>
    public static T Themed<T>(this T element, DependencyProperty property, ComponentResourceKey key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }
}
