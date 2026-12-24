using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyBI.Wpf.DragAndDrop;

namespace EasyBI.Wpf.Dashboard.Behaviors;

/// <summary>
/// Makes visuals from fields, hierarchies and variables dragged onto the dashboard (a <see cref="ModelField"/>, a
/// <see cref="ModelHierarchy"/> or a <see cref="VariableItem"/>, as a <see cref="FieldList"/> drags them). Dropped where an item could go (an item's edge, between two lines, a free space, a scrolling or
/// wrapping band), the field makes a new visual (<see cref="CreateVisual"/>), the other items making room live around a
/// placeholder; dropped on an empty item, it fills it; dropped on a visual, it is added to it (<see cref="AddField"/>).
/// Everything a drop changes is one undo step; leaving the dashboard or Escape cancels it.
/// </summary>
public sealed class FieldDropBehavior : DashboardBehavior
{
    private readonly UIElement _pending = new Border();
    private DashboardEdit? _edit;
    private DashboardLayoutSnapshot? _snapshot;
    private DashboardPanelGeometry? _before;
    private DashboardDropTarget? _target;
    private DashboardItem? _onItem;
    // On a free page, where the new visual goes
    private LayoutRect? _onPage;
    private AutoScroller? _scroller;
    private ScrollViewer? _viewer;

    /// <summary>Distance from an item's edge within which the field goes next to it rather than into it.</summary>
    public double EdgeZone { get; set; } = 40;

    /// <summary>The visual a field dropped on a free place makes; null refuses the drop. <see cref="FieldVisuals.Create(ISemanticModel, FieldDescriptor)"/> by default.</summary>
    public Func<ModelField, VisualDefinition?> CreateVisual { get; set; }

    /// <summary>The visual a variable dropped on a free place makes; null refuses the drop. <see cref="FieldVisuals.Create(ReportVariable)"/> by default.</summary>
    public Func<ReportVariable, VisualDefinition?> CreateVariableVisual { get; set; } = FieldVisuals.Create;

    /// <summary>The visual a hierarchy dropped on a free place makes; null refuses the drop. <see cref="FieldVisuals.Create(ISemanticModel, HierarchyDescriptor)"/> by default.</summary>
    public Func<ModelHierarchy, VisualDefinition?> CreateHierarchyVisual { get; set; }

    public FieldDropBehavior()
    {
        // A field of a related model joins the visual under the name it has there
        AddField = (visual, field) => ModelOf(visual) is { Context: var context, Model: var model }
            ? context.FieldIn(model, field) is { } own ? FieldVisuals.AddField(context.Clean(visual), context.WithRelated(model), own, context.VisualTypes, context.MetadataOf(model)) : null
            : FieldVisuals.AddField(visual, field.Model, field.Field);
        // A column of the report may be a date, which has its levels, or a level
        CreateVisual = field => FieldVisuals.Create(AssociatedObject?.Context?.Columns.Apply(field.Model) ?? field.Model, field.Field);
        CreateHierarchyVisual = item => FieldVisuals.Create(AssociatedObject?.Context?.Columns.Apply(item.Model) ?? item.Model, item.Hierarchy);
        AddHierarchy = (visual, item) => ModelOf(visual) is { Context: var context, Model: var model }
            ? context.HierarchyIn(model, item) is { } own ? FieldVisuals.AddHierarchy(context.Clean(visual), context.WithRelated(model), own, context.VisualTypes, context.MetadataOf(model)) : null
            : FieldVisuals.AddHierarchy(visual, item.Model, item.Hierarchy);
        AddVariable = (visual, variable) => FieldVisuals.AddVariable(visual, variable, AssociatedObject?.Context?.VisualTypes, AssociatedObject?.Context?.FindModel(visual.Model)?.Metadata);
    }

    private (EasyBIContext Context, ISemanticModel Model)? ModelOf(VisualDefinition visual) =>
        AssociatedObject?.Context is { } context && context.Models.FirstOrDefault(m => m.Metadata.Name == visual.Model) is { } model ? (context, model) : null;

    /// <summary>
    /// A visual with a field dropped on it; null refuses the drop. <see cref="FieldVisuals.AddField"/> by default, with
    /// the visual types of the dashboard's context.
    /// </summary>
    public Func<VisualDefinition, ModelField, VisualDefinition?> AddField { get; set; }

    /// <summary>A visual with a hierarchy dropped on it; null refuses the drop. <see cref="FieldVisuals.AddHierarchy"/> by default.</summary>
    public Func<VisualDefinition, ModelHierarchy, VisualDefinition?> AddHierarchy { get; set; }

    /// <summary>
    /// A visual with a variable dropped on it; null refuses the drop. <see cref="FieldVisuals.AddVariable"/> by default:
    /// a set filters a visual showing its dimension, or is added to it grouped into its values and the others.
    /// </summary>
    public Func<VisualDefinition, ReportVariable, VisualDefinition?> AddVariable { get; set; }

    // With a type the application offers and within the limits of its rules (EasyBIContext.Editor); a dashboard without a context has none
    private VisualDefinition? Create(object dragged)
    {
        if (NewVisual(dragged) is not { } visual || View.Context is not { Editor: var editor } context) return NewVisual(dragged);
        if (editor.WithOfferedType(visual, context.VisualTypes) is not { } created) return null;
        var empty = new VisualDefinition { Id = created.Id, Model = created.Model, Type = created.Type };
        return editor.Refusal(new VisualChange(empty, created), context.VisualTypes) is null ? created : null;
    }

    private VisualDefinition? NewVisual(object dragged) => dragged switch
    {
        ModelField field => field.IsBroken ? null : CreateVisual(field),
        ModelHierarchy hierarchy => hierarchy.IsBroken ? null : CreateHierarchyVisual(hierarchy),
        VariableItem variable => CreateVariableVisual(variable.Variable),
        _ => null,
    };

    // Unless the visual is locked, or a rule of the application refuses it
    private VisualDefinition? Add(VisualDefinition visual, object dragged) =>
        EditorRules.LockRefusal(visual) is null && WithDropped(visual, dragged) is { } changed
        && View.Context?.Editor.Refusal(new VisualChange(visual, changed), View.Context.VisualTypes) is null ? changed : null;

    private VisualDefinition? WithDropped(VisualDefinition visual, object dragged) => dragged switch
    {
        ModelField field => field.IsBroken ? null : AddField(visual, field),
        ModelHierarchy hierarchy => hierarchy.IsBroken ? null : AddHierarchy(visual, hierarchy),
        VariableItem variable => AddVariable(visual, variable.Variable),
        _ => null,
    };

    private static object? Dragged(DragEventArgs e) => DragSource.ItemOf(e.Data) is { } item and (ModelField or ModelHierarchy or VariableItem) ? item : null;

    protected override void OnAttach()
    {
        var placeholder = new ContentControl { Focusable = false, IsHitTestVisible = false };
        placeholder.SetResourceReference(FrameworkElement.StyleProperty, DashboardOverlay.DropPlaceholderStyleKey);
        AddToOverlay(placeholder, (_, _) => PlaceholderBounds());
        View.AllowDrop = true;
        View.DragEnter += OnDragOver;
        View.DragOver += OnDragOver;
        View.DragLeave += OnDragLeave;
        View.Drop += OnDrop;
        // A drag cancelled with Escape or released elsewhere ends the preview
        DragSource.DragEnded += OnDragEnded;
    }

    protected override void OnDetach()
    {
        End(commit: false);
        DragSource.DragEnded -= OnDragEnded;
        View.DragEnter -= OnDragOver;
        View.DragOver -= OnDragOver;
        View.DragLeave -= OnDragLeave;
        View.Drop -= OnDrop;
    }

    private Rect? PlaceholderBounds() =>
        _onItem is { } item ? Panel.GetItemBounds(item)
        : _onPage is { } place ? new Rect(place.X - Panel.PageOrigin.X, place.Y - Panel.PageOrigin.Y, place.Width, place.Height)
        : _target is not null ? Panel.GetItemBounds(_pending)
        : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || !CanEdit || Dragged(e) is not { } field) return;
        e.Handled = true;
        Begin();
        var position = e.GetPosition(Panel);
        e.Effects = Aim(field, position) ? DragDropEffects.Copy : DragDropEffects.None;
        Scroll(position);
        Overlay.Refresh();
    }

    private void Begin()
    {
        if (_edit is not null) return;
        _edit = View.BeginEdit();
        _snapshot = DashboardLayout.Capture(Panel);
        _before = Panel.CaptureGeometry();
    }

    /// <summary>Finds and previews where the field goes; false when it cannot be dropped here.</summary>
    private bool Aim(object field, Point position)
    {
        if (Panel.IsFree) return AimOnPage(field, position);

        // The place made for the new visual holds while the pointer is over it, since the items around it moved
        if (_target is { Kind: not DashboardDropKind.Flow } && Widened(Panel.GetItemBounds(_pending)).Contains(position)) return true;

        if (DashboardDropTarget.Find(_before!, Panel, position, EdgeZone) is { } target)
        {
            if (Create(field) is null) return Clear();
            if (target != _target)
            {
                Restore();
                target.Add(Panel, _pending);
                _target = target;
                _onItem = null;
            }
            return true;
        }

        // In the middle of an item: an empty one is filled, a visual gets the field
        var item = _before!.ChildrenOf(_before.BandAt(position.Y)).FirstOrDefault(c => c.Bounds.Contains(position)).Element as DashboardItem;
        if (!Accepts(item, field)) return Clear();
        if (item != _onItem)
        {
            Restore();
            _target = null;
            _onItem = item;
        }
        return true;
    }

    private bool Accepts(DashboardItem? item, object field) => item switch
    {
        { Kind: DashboardItemKind.Empty } => Create(field) is not null,
        { Visual: { } visual } => Add(visual, field) is not null,
        _ => false,
    };

    // On a free page: into the item in front under the pointer, or a new one from there
    private bool AimOnPage(object field, Point position)
    {
        _onPage = null;
        _onItem = Panel.Children.OfType<DashboardItem>().OrderByDescending(System.Windows.Controls.Panel.GetZIndex)
            .FirstOrDefault(i => Panel.GetItemBounds(i) is { IsEmpty: false } bounds && bounds.Contains(position));
        if (_onItem is not null)
        {
            if (!Accepts(_onItem, field)) _onItem = null;
            return _onItem is not null;
        }
        if (Create(field) is null) return false;
        position += Panel.PageOrigin;
        _onPage = FreeLayoutEngine.Valid(new(Math.Round(position.X), Math.Round(position.Y), FreeLayoutEngine.DefaultItemWidth, FreeLayoutEngine.DefaultItemHeight));
        return true;
    }

    private bool Clear()
    {
        if (_target is not null) Restore();
        _target = null;
        _onItem = null;
        return false;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // Leaving a child of the view (the preview changes what is under the pointer) also raises DragLeave
        var position = e.GetPosition(View);
        if (!new Rect(View.RenderSize).Contains(position)) End(commit: false);
    }

    private void OnDragEnded(object? sender, EventArgs e) => End(commit: false);

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Handled || _edit is null || Dragged(e) is not { } field) return;
        e.Handled = true;
        if (Drop(field)) e.Effects = DragDropEffects.Copy;
    }

    // For tests: a field dropped without a mouse
    internal bool Simulate(object field, Point position)
    {
        Begin();
        Aim(field, position);
        return Drop(field);
    }

    private bool Drop(object field)
    {
        var dropped = true;
        var target = _target;
        var item = _onItem;
        var place = _onPage;
        Restore();
        if (place is not null && Create(field) is { } placed)
        {
            View.SetVisual(View.AddFree(place), placed);
        }
        else if (target is not null && Create(field) is { } visual)
        {
            View.SetVisual(View.AddAt(target), visual);
        }
        else if (item is not null && (item.Kind == DashboardItemKind.Empty ? Create(field) : Add(item.Visual!, field)) is { } changed)
        {
            View.SetVisual(item, changed);
        }
        else dropped = false;
        End(commit: true);
        return dropped;
    }

    /// <summary>Puts the layout from before the drag back, without the pending item.</summary>
    private void Restore()
    {
        _snapshot?.Restore();
        Panel.Children.Remove(_pending);
    }

    private void End(bool commit)
    {
        _scroller?.Stop();
        if (_edit is null) return;
        var edit = _edit;
        _edit = null;
        // A drop already put the layout back before adding the visual
        if (!commit) Restore();
        _snapshot = null;
        _before = null;
        _target = null;
        _onItem = null;
        _onPage = null;
        if (commit) edit.Commit();
        else edit.Cancel();
        Overlay.Refresh();
    }

    internal void Scroll(Point position)
    {
        // Another one once the template of the view changes
        if (_viewer is null || !Panel.IsDescendantOf(_viewer))
        {
            _scroller?.Stop();
            _scroller = null;
            _viewer = Ancestor<ScrollViewer>(Panel);
        }
        if (_viewer is not { } viewer) return;
        _scroller ??= AutoScroller.For(viewer);
        var viewport = AutoScroller.ViewportOf(viewer, Panel);
        _scroller.Update(viewport, position, horizontal: Panel.IsFree);
    }

    private Rect Widened(Rect bounds)
    {
        if (!bounds.IsEmpty) bounds.Inflate(Panel.Gap / 2, Panel.Gap / 2);
        return bounds;
    }

    private static T? Ancestor<T>(DependencyObject element) where T : DependencyObject
    {
        for (var e = VisualTreeHelper.GetParent(element); e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is T found) return found;
        return null;
    }
}
