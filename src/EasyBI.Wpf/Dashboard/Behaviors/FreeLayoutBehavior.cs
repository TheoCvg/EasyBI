using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EasyBI.Wpf.Dashboard.Behaviors;

/// <summary>
/// Moves and resizes the items of a free page (<see cref="PageLayoutKind.Free"/>): the grip at the top-left corner of the hovered item moves
/// it, with the others when it is selected with them, and the item selected alone has eight handles. Edges and centers stick to those of the other
/// items, with a line showing it, unless Alt is held. Escape cancels. The handles and the lines are restyled
/// with <see cref="DashboardOverlay.HandleStyleKey"/> and <see cref="DashboardOverlay.SnapGuideStyleKey"/>.
/// </summary>
public sealed class FreeLayoutBehavior : DashboardBehavior
{
    // Three lines each way at most, when the edges and the center are all aligned
    private const int MaxGuides = 6;

    private static readonly ItemEdges[] Handles =
    [
        ItemEdges.Left, ItemEdges.Top, ItemEdges.Right, ItemEdges.Bottom,
        // Over the edges, which are close on a small item
        ItemEdges.Left | ItemEdges.Top, ItemEdges.Right | ItemEdges.Top, ItemEdges.Left | ItemEdges.Bottom, ItemEdges.Right | ItemEdges.Bottom,
    ];

    private readonly List<DragGesture> _gestures = [];
    private DashboardItem? _pressed;
    private Drag? _drag;
    private IReadOnlyList<SnapGuide> _guides = [];

    private sealed record Drag(DashboardItem Item, HashSet<string> Ids, ItemEdges Edges, PageLayout Before, LayoutRect Bounds, DashboardEdit Edit);

    /// <summary>How close to a line an item sticks to it, in pixels of the screen; 0 never does.</summary>
    public double SnapDistance { get; set; } = 6;

    protected override void OnAttach()
    {
        for (var i = 0; i < MaxGuides; i++)
        {
            var index = i;
            AddToOverlay(Create(DashboardOverlay.SnapGuideStyleKey, null), (_, _) => index < _guides.Count ? BoundsOf(_guides[index]) : null).IsHitTestVisible = false;
        }
        AddHandle(DashboardOverlay.GripStyleKey, ItemEdges.None, null, PlaceGrip, () => Gripped);
        foreach (var edges in Handles)
            AddHandle(DashboardOverlay.HandleStyleKey, edges, CursorOf(edges), (_, size) => PlaceHandle(edges, size), () => Resized);
    }

    protected override void OnDetach()
    {
        foreach (var gesture in _gestures) gesture.Cancel();
        _gestures.Clear();
    }

    private static ContentControl Create(ComponentResourceKey styleKey, Cursor? cursor)
    {
        var element = new ContentControl { Focusable = false };
        element.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        if (cursor is not null) element.Cursor = cursor;
        return element;
    }

    private void AddHandle(ComponentResourceKey styleKey, ItemEdges edges, Cursor? cursor, OverlayPlacement placement, Func<DashboardItem?> itemOf)
    {
        var handle = Create(styleKey, cursor);
        // Hidden with its item, even under the pointer
        DashboardOverlay.SetStaysUnderPointer(handle, false);
        _gestures.Add(new DragGesture(View, handle, () => (_pressed = CanEdit && Panel.IsFree ? itemOf() : null) is not null, _ => Start(edges), OnMoved, End));
        AddToOverlay(handle, placement);
    }

    private static Cursor CursorOf(ItemEdges edges) => edges switch
    {
        ItemEdges.Left or ItemEdges.Right => Cursors.SizeWE,
        ItemEdges.Top or ItemEdges.Bottom => Cursors.SizeNS,
        ItemEdges.Left | ItemEdges.Top or ItemEdges.Right | ItemEdges.Bottom => Cursors.SizeNWSE,
        _ => Cursors.SizeNESW,
    };

    private DashboardItem? Resized => View.SelectedItems is [{ IsLocked: false } only] ? only : null;

    // A finger does not hover: the item it selected has its grip too
    private DashboardItem? Gripped => Overlay.HoveredItem is { } hovered ? hovered.IsLocked ? null : hovered : Resized;

    private Rect? PlaceGrip(DashboardOverlay overlay, Size size)
    {
        // Hidden during another gesture; kept during its own, which needs the mouse capture
        if (!CanEdit || !Panel.IsFree || Gripped is not { } item || (overlay.IsLocked && _drag is not { Edges: ItemEdges.None })) return null;
        var bounds = Panel.GetItemBounds(item);
        if (bounds.IsEmpty) return null;
        return new Rect(bounds.Left + 4, bounds.Top + 2, size.Width, size.Height);
    }

    private Rect? PlaceHandle(ItemEdges edges, Size size)
    {
        if (!CanEdit || !Panel.IsFree || Resized is not { } item || (Overlay.IsLocked && _drag is not { Edges: not ItemEdges.None })) return null;
        var bounds = Panel.GetItemBounds(item);
        if (bounds.IsEmpty) return null;
        var x = edges.HasFlag(ItemEdges.Left) ? bounds.Left : edges.HasFlag(ItemEdges.Right) ? bounds.Right : bounds.Left + bounds.Width / 2;
        var y = edges.HasFlag(ItemEdges.Top) ? bounds.Top : edges.HasFlag(ItemEdges.Bottom) ? bounds.Bottom : bounds.Top + bounds.Height / 2;
        return Centered(new Point(x, y), size);
    }

    // A pixel of the screen, whatever the scale of the page
    private Rect BoundsOf(SnapGuide guide)
    {
        var line = 1 / View.PageScale;
        var origin = Panel.PageOrigin;
        return guide.IsVertical
            ? new Rect(guide.Position - origin.X - line / 2, guide.Start - origin.Y, line, Math.Max(0, guide.End - guide.Start))
            : new Rect(guide.Start - origin.X, guide.Position - origin.Y - line / 2, Math.Max(0, guide.End - guide.Start), line);
    }

    private void Start(ItemEdges edges)
    {
        if (_pressed is not { IsLocked: false } item || item.Parent != Panel || Panel.Layout.Free is not { } free) return;
        // Those selected with it follow, but the locked ones; another one becomes the selection
        if (!item.IsSelected) View.Select(item);
        HashSet<string> ids = [.. View.SelectedItems.Where(i => !i.IsLocked).Select(DashboardPanel.GetItemId).OfType<string>()];
        Overlay.Lock(item);
        _drag = new(item, ids, edges, Panel.Layout, FreeLayoutEngine.BoundsOf(free.Items.Where(i => ids.Contains(i.Id)).Select(i => i.Bounds)), View.BeginEdit());
    }

    private void OnMoved(Point position, Vector delta) => MoveBy(delta);

    // From where the items were when the gesture started, so that what is rounded or stopped does not add up
    private void MoveBy(Vector delta)
    {
        if (_drag is not { Before: { Free: { } free } before } drag) return;
        var origin = drag.Bounds;
        var to = drag.Edges == ItemEdges.None
            ? FreeLayoutEngine.Valid(origin with { X = Math.Round(origin.X + delta.X), Y = Math.Round(origin.Y + delta.Y) })
            : FreeLayoutEngine.Resize(origin, drag.Edges, Math.Round(delta.X), Math.Round(delta.Y));
        _guides = [];
        if (SnapDistance > 0 && (ModifierKeysState.Current & ModifierKeys.Alt) == 0)
        {
            var others = free.Items.Where(i => !drag.Ids.Contains(i.Id)).Select(i => i.Bounds);
            (to, _guides) = FreeLayoutEngine.Snap(to, others, SnapDistance / View.PageScale, drag.Edges);
        }
        DashboardLayout.Update(Panel, (_, _) => drag.Edges == ItemEdges.None
            ? FreeLayoutEngine.Move(before, drag.Ids, to.X - origin.X, to.Y - origin.Y)
            : FreeLayoutEngine.SetBounds(before, drag.Ids.ToDictionary(id => id, _ => to)));
        Overlay.Refresh();
    }

    private void End(bool commit)
    {
        if (_drag is not { } drag) return;
        _drag = null;
        _guides = [];
        if (commit) drag.Edit.Commit();
        else drag.Edit.Cancel();
        Overlay.Unlock();
    }

    // For tests: a gesture without a mouse
    internal void Simulate(DashboardItem item, ItemEdges edges, IEnumerable<Vector> deltas, bool commit, Action? before = null)
    {
        _pressed = item;
        Start(edges);
        foreach (var delta in deltas) MoveBy(delta);
        before?.Invoke();
        End(commit);
    }

    internal IReadOnlyList<SnapGuide> Guides => _guides;
}
