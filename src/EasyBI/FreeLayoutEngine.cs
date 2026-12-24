namespace EasyBI;

/// <summary>The edges of an item that a resize moves; two of them for a corner.</summary>
[Flags]
public enum ItemEdges { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

/// <summary>What items are aligned on.</summary>
public enum ItemAlignment { Left, Center, Right, Top, Middle, Bottom }

/// <summary>Where an item goes among those it covers or that cover it.</summary>
public enum StackingMove { ToFront, Forward, Backward, ToBack }

/// <summary>A line showing what a moved item is aligned with, in page coordinates: at an x when vertical, at a y otherwise.</summary>
public readonly record struct SnapGuide(bool IsVertical, double Position, double Start, double End);

/// <summary>Bounds aligned with what is around them, and the lines telling with what.</summary>
public sealed record SnapResult(LayoutRect Bounds, IReadOnlyList<SnapGuide> Guides);

/// <summary>
/// Pure operations on a free page (<see cref="PageLayout.Free"/>): each returns a new layout. Items are
/// identified by their <see cref="FreeItem.Id"/>; an operation on a grid leaves it as it is.
/// </summary>
public static class FreeLayoutEngine
{
    /// <summary>Smallest width and height of an item.</summary>
    public const double MinItemSize = 24;

    /// <summary>How far from the origin items go, each way: further than anyone does, and near enough for pixels to be exact.</summary>
    public const double Reach = 50_000;

    /// <summary>Size of an item added without one.</summary>
    public const double DefaultItemWidth = 400;

    public const double DefaultItemHeight = 280;

    /// <summary>How far a copy goes from its original.</summary>
    public const double CopyOffset = 20;

    // What a panel uses by default, for conversions made without one
    private const double Gap = 14;
    private const double BandSpacing = 24;
    private const double MinFlowWidth = 280;

    /// <summary>An empty free page.</summary>
    public static PageLayout Create() => PageLayoutEngine.Normalize(new PageLayout { Free = new() });

    // --- Normalizing and placing ---

    internal static FreeLayout Normalize(FreeLayout free) => free with { Items = [.. free.Items.Select(i => i with { Bounds = Valid(i.Bounds) })] };

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    /// <summary>The bounds with a size that can be grabbed, within <see cref="Reach"/>.</summary>
    public static LayoutRect Valid(LayoutRect bounds)
    {
        static double Size(double size, double fallback) => Compat.Clamp(IsFinite(size) ? size : fallback, MinItemSize, Reach);
        static double Start(double start, double size) => Compat.Clamp(IsFinite(start) ? start : 0, -Reach, Reach - size);
        var (width, height) = (Size(bounds.Width, DefaultItemWidth), Size(bounds.Height, DefaultItemHeight));
        return new(Start(bounds.X, width), Start(bounds.Y, height), width, height);
    }

    /// <summary>The bounds of all the items; empty at the origin without any.</summary>
    public static LayoutRect ContentOf(FreeLayout free) => BoundsOf(free.Items.Select(i => i.Bounds));

    // The items of the visuals there are, and one for each visual without
    internal static FreeLayout Place(FreeLayout free, IEnumerable<string> visualIds)
    {
        var missing = visualIds.Distinct().ToList();
        var items = new List<FreeItem>();
        foreach (var item in free.Items)
            if (item.VisualId is null || missing.Remove(item.VisualId)) items.Add(item);
        free = Normalize(free with { Items = items });
        foreach (var id in missing)
            free = free with { Items = [.. free.Items, new() { VisualId = id, Bounds = FindPlace(free) }] };
        return free;
    }

    /// <summary>Where a new item goes: the first room without any item, from the top left, or else below the others.</summary>
    /// <param name="free">The page.</param>
    /// <param name="width">Width of the item.</param>
    /// <param name="height">Height of the item.</param>
    /// <param name="within">
    /// What shows of the page: the item goes there, over the others when there is no room. Null for the whole page.
    /// </param>
    public static LayoutRect FindPlace(FreeLayout free, double width = DefaultItemWidth, double height = DefaultItemHeight, LayoutRect? within = null)
    {
        const double margin = 10;
        const double step = 10;
        var size = Valid(new(0, 0, width, height));
        var content = ContentOf(free);
        var area = within ?? BoundsOf([content, new(content.X, content.Y, PageLayoutEngine.ReferenceWidth, 0)]);
        for (var y = area.Y + margin; y + size.Height + margin <= area.Y + area.Height; y += step)
            for (var x = area.X + margin; x + size.Width + margin <= area.X + area.Width; x += step)
                if (!free.Items.Any(i => x < i.X + i.Width + margin && i.X < x + size.Width + margin && y < i.Y + i.Height + margin && i.Y < y + size.Height + margin))
                    return size with { X = Math.Round(x), Y = Math.Round(y) };
        return within is null && free.Items.Count > 0
            ? Valid(size with { X = content.X + margin, Y = content.Y + content.Height + margin })
            : Unoccupied(free, size with { X = Math.Round(area.X) + margin, Y = Math.Round(area.Y) + margin });
    }

    // Not exactly over another item, which it would hide
    private static LayoutRect Unoccupied(FreeLayout free, LayoutRect bounds)
    {
        while (free.Items.Any(o => Math.Abs(o.X - bounds.X) < 1 && Math.Abs(o.Y - bounds.Y) < 1))
        {
            var next = Valid(bounds with { X = bounds.X + CopyOffset, Y = bounds.Y + CopyOffset });
            if (next == bounds) break;
            bounds = next;
        }
        return bounds;
    }

    // --- Items ---

    /// <summary>Adds an item in front of the others.</summary>
    public static PageLayout Add(PageLayout layout, FreeItem item) => Change(layout, free => free with { Items = [.. free.Items, item] });

    /// <summary>Gives items other bounds.</summary>
    public static PageLayout SetBounds(PageLayout layout, IReadOnlyDictionary<string, LayoutRect> bounds) =>
        Change(layout, free => free with { Items = [.. free.Items.Select(i => bounds.TryGetValue(i.Id, out var to) ? i with { Bounds = to } : i)] });

    /// <summary>Moves items together, keeping their places relative to each other.</summary>
    public static PageLayout Move(PageLayout layout, IReadOnlyCollection<string> ids, double dx, double dy) => Change(layout, free =>
    {
        var moved = free.Items.Where(i => ids.Contains(i.Id)).ToList();
        if (moved.Count == 0) return free;
        var group = BoundsOf(moved.Select(i => i.Bounds));
        var to = Valid(group with { X = group.X + dx, Y = group.Y + dy });
        return free with { Items = [.. free.Items.Select(i => ids.Contains(i.Id) ? i with { X = i.X + to.X - group.X, Y = i.Y + to.Y - group.Y } : i)] };
    });

    /// <summary>The bounds once the pointer moved the given edges by an offset, never smaller than an item can be.</summary>
    public static LayoutRect Resize(LayoutRect bounds, ItemEdges edges, double dx, double dy)
    {
        var (left, top, right, bottom) = (bounds.X, bounds.Y, bounds.X + bounds.Width, bounds.Y + bounds.Height);
        if (edges.HasFlag(ItemEdges.Left)) left = Math.Min(left + dx, right - MinItemSize);
        if (edges.HasFlag(ItemEdges.Right)) right = Math.Max(right + dx, left + MinItemSize);
        if (edges.HasFlag(ItemEdges.Top)) top = Math.Min(top + dy, bottom - MinItemSize);
        if (edges.HasFlag(ItemEdges.Bottom)) bottom = Math.Max(bottom + dy, top + MinItemSize);
        return new(left, top, right - left, bottom - top);
    }

    /// <summary>The smallest bounds around others.</summary>
    public static LayoutRect BoundsOf(IEnumerable<LayoutRect> bounds)
    {
        var all = bounds.ToList();
        if (all.Count == 0) return default;
        var (x, y) = (all.Min(b => b.X), all.Min(b => b.Y));
        return new(x, y, all.Max(b => b.X + b.Width) - x, all.Max(b => b.Y + b.Height) - y);
    }

    // --- Aligning ---

    /// <summary>
    /// Aligns bounds being moved, or whose <paramref name="edges"/> are being moved, with the edges and the centers of others, when they
    /// are within <paramref name="tolerance"/>.
    /// </summary>
    /// <param name="bounds">The bounds as the pointer puts them.</param>
    /// <param name="others">What they may be aligned with: the other items.</param>
    /// <param name="tolerance">How far they may be moved, in the pixels of the page.</param>
    /// <param name="edges">The edges being moved; <see cref="ItemEdges.None"/> moves the whole.</param>
    public static SnapResult Snap(LayoutRect bounds, IEnumerable<LayoutRect> others, double tolerance, ItemEdges edges = ItemEdges.None)
    {
        LayoutRect[] targets = [.. others];
        var across = SnapAxis([.. targets.Select(t => (t.X, t.Width))], bounds.X, bounds.Width, tolerance, edges, ItemEdges.Left, ItemEdges.Right);
        var down = SnapAxis([.. targets.Select(t => (t.Y, t.Height))], bounds.Y, bounds.Height, tolerance, edges, ItemEdges.Top, ItemEdges.Bottom);
        var snapped = new LayoutRect(across.Start, down.Start, across.Size, down.Size);

        IEnumerable<SnapGuide> Guides(bool vertical, IEnumerable<double> positions) => positions.Select(position =>
        {
            var aligned = targets.Where(t => Lines(vertical ? t.X : t.Y, vertical ? t.Width : t.Height).Any(l => Math.Abs(l - position) < 0.5)).Append(snapped).ToList();
            var around = BoundsOf(aligned);
            return vertical ? new SnapGuide(true, position, around.Y, around.Y + around.Height) : new SnapGuide(false, position, around.X, around.X + around.Width);
        });
        return new(snapped, [.. Guides(true, across.Guides), .. Guides(false, down.Guides)]);
    }

    private static double[] Lines(double start, double size) => [start, start + size / 2, start + size];

    private static (double Start, double Size, IReadOnlyList<double> Guides) SnapAxis(
        IReadOnlyList<(double Start, double Size)> targets, double start, double size, double tolerance, ItemEdges edges, ItemEdges near, ItemEdges far)
    {
        // The lines that move: all of them, or the edge being dragged
        double[] moving = edges == ItemEdges.None ? Lines(start, size) : edges.HasFlag(near) ? [start] : edges.HasFlag(far) ? [start + size] : [];
        var lines = targets.SelectMany(t => Lines(t.Start, t.Size)).ToArray();
        var best = moving.SelectMany(m => lines.Select(l => l - m)).Where(d => Math.Abs(d) <= tolerance).OrderBy(Math.Abs).Select(d => (double?)d).FirstOrDefault();
        if (best is not { } offset) return (start, size, []);
        if (edges == ItemEdges.None) start += offset;
        else if (edges.HasFlag(near))
        {
            if (size - offset < MinItemSize) return (start, size, []);
            (start, size) = (start + offset, size - offset);
        }
        else
        {
            if (size + offset < MinItemSize) return (start, size, []);
            size += offset;
        }
        return (start, size, [.. moving.Select(m => m + offset).Where(m => lines.Any(l => Math.Abs(l - m) < 0.5)).Distinct()]);
    }

    /// <summary>Aligns items with each other; from two items on.</summary>
    public static PageLayout Align(PageLayout layout, IReadOnlyCollection<string> ids, ItemAlignment alignment) => Change(layout, free =>
    {
        var aligned = free.Items.Where(i => ids.Contains(i.Id)).ToList();
        if (aligned.Count < 2) return free;
        var on = BoundsOf(aligned.Select(i => i.Bounds));
        return free with
        {
            Items = [.. free.Items.Select(i => !ids.Contains(i.Id) ? i : alignment switch
            {
                ItemAlignment.Left => i with { X = on.X },
                ItemAlignment.Center => i with { X = on.X + (on.Width - i.Width) / 2 },
                ItemAlignment.Right => i with { X = on.X + on.Width - i.Width },
                ItemAlignment.Top => i with { Y = on.Y },
                ItemAlignment.Middle => i with { Y = on.Y + (on.Height - i.Height) / 2 },
                _ => i with { Y = on.Y + on.Height - i.Height },
            })],
        };
    });

    /// <summary>Leaves the same room between items, side by side or stacked, without moving the first and the last; from three items on.</summary>
    public static PageLayout Distribute(PageLayout layout, IReadOnlyCollection<string> ids, SplitDirection direction) => Change(layout, free =>
    {
        var across = direction == SplitDirection.Row;
        double Start(FreeItem i) => across ? i.X : i.Y;
        double Size(FreeItem i) => across ? i.Width : i.Height;
        var items = free.Items.Where(i => ids.Contains(i.Id)).OrderBy(i => Start(i) + Size(i) / 2).ToList();
        if (items.Count < 3) return free;
        var (first, last) = (Start(items[0]), Start(items[^1]) + Size(items[^1]));
        var room = (last - first - items.Sum(Size)) / (items.Count - 1);
        var starts = new Dictionary<string, double>();
        var at = first;
        foreach (var item in items)
        {
            starts[item.Id] = at;
            at += Size(item) + room;
        }
        return free with { Items = [.. free.Items.Select(i => !starts.TryGetValue(i.Id, out var start) ? i : across ? i with { X = start } : i with { Y = start })] };
    });

    /// <summary>Moves items in front of the others or behind them; moved together, they keep their order.</summary>
    public static PageLayout Stack(PageLayout layout, IReadOnlyCollection<string> ids, StackingMove move) => Change(layout, free =>
    {
        var items = free.Items.ToList();
        bool IsMoved(FreeItem i) => ids.Contains(i.Id);
        switch (move)
        {
            case StackingMove.ToFront: return free with { Items = [.. items.Where(i => !IsMoved(i)), .. items.Where(IsMoved)] };
            case StackingMove.ToBack: return free with { Items = [.. items.Where(IsMoved), .. items.Where(i => !IsMoved(i))] };
            case StackingMove.Forward:
                for (var i = items.Count - 2; i >= 0; i--)
                    if (IsMoved(items[i]) && !IsMoved(items[i + 1])) (items[i], items[i + 1]) = (items[i + 1], items[i]);
                break;
            default:
                for (var i = 1; i < items.Count; i++)
                    if (IsMoved(items[i]) && !IsMoved(items[i - 1])) (items[i], items[i - 1]) = (items[i - 1], items[i]);
                break;
        }
        return free with { Items = items };
    });

    /// <summary>The items as they are read: from the top, then from the left.</summary>
    public static IEnumerable<FreeItem> InReadingOrder(FreeLayout free) => free.Items.OrderBy(i => i.Y).ThenBy(i => i.X);

    // --- The page ---

    public static PageLayout SetDisplay(PageLayout layout, PageDisplay display) => Change(layout, free => free with { Display = display });

    /// <summary>
    /// How much smaller than its size a page shows for its items to fit a room, less a vertical scroll bar when it needs one; 1 at most. A side
    /// without a limit (infinite) leaves it to the other one.
    /// </summary>
    public static double Scale(FreeLayout free, double width, double height, double scrollBar = 0)
    {
        var content = ContentOf(free);
        if (free.Display == PageDisplay.ActualSize || content.Width <= 0 || content.Height <= 0 || !(width > 0) || !(height > 0)) return 1;
        // An infinite side gives an infinite scale: the other one is smaller
        var (across, down) = (width / content.Width, height / content.Height);
        if (across > down && free.Display == PageDisplay.Width && !double.IsInfinity(width))
            // Taller than the room: it scrolls, unless it is the scroll bar that makes it need one
            down = Math.Max(Math.Max(1, width - scrollBar) / content.Width, down);
        return Math.Min(1, Math.Min(across, down));
    }

    // --- From a grid and back ---

    /// <summary>
    /// The free page showing the visuals where a grid shows them: the bands follow each other, and one that scrolls
    /// is wrapped. Empty items are left out.
    /// </summary>
    /// <param name="layout">The grid; a free page is returned as it is.</param>
    /// <param name="settings">How the grid shows; null for a panel of <see cref="PageLayoutEngine.ReferenceWidth"/>.</param>
    /// <param name="bandSpacing">Room between two bands.</param>
    public static PageLayout FromGrid(PageLayout layout, ArrangeSettings? settings = null, double bandSpacing = BandSpacing)
    {
        layout = PageLayoutEngine.Normalize(layout);
        if (layout.Free is not null) return layout;
        settings ??= new(PageLayoutEngine.ReferenceWidth, layout.Columns, layout.RowHeight, Gap, MinFlowWidth);
        var items = new List<FreeItem>();
        var top = 0d;
        foreach (var band in layout.Bands.Where(b => b.Items.Count > 0))
        {
            if (top > 0) top += bandSpacing;
            var arrangement = BandArrangement.Arrange(band.Mode == BandMode.Scroll ? band with { Mode = BandMode.Wrap } : band, settings with { HorizontalOffset = 0 });
            foreach (var item in band.Items.SelectMany(i => i.Items()).Where(i => i.VisualId is not null))
            {
                var at = arrangement.Items[item.Id];
                // Each edge is rounded, for the items to stay aligned
                var (left, up) = (Math.Round(at.X), Math.Round(at.Y + top));
                items.Add(new()
                {
                    Id = item.Id, VisualId = item.VisualId,
                    Bounds = new(left, up, Math.Round(at.X + at.Width) - left, Math.Round(at.Y + top + at.Height) - up),
                });
            }
            top += arrangement.Height;
        }
        return PageLayoutEngine.Normalize(layout with
        {
            Bands = [],
            Free = new() { Display = PageDisplay.Width, Items = items },
        });
    }

    /// <summary>
    /// The grid closest to a free page: visuals side by side share a line, those below each other are stacked, with their proportions. A grid
    /// has no gaps and nothing covers anything in it: the empty room is shared, and visuals that overlap go next to each other.
    /// </summary>
    /// <param name="layout">The free page; a grid is returned as it is.</param>
    /// <param name="scale">How much larger than its size the page shows (<see cref="Scale"/>): the visuals keep their height.</param>
    /// <param name="gap">Room between the items of the grid.</param>
    public static PageLayout ToGrid(PageLayout layout, double scale = 1, double gap = Gap)
    {
        if (PageLayoutEngine.Normalize(layout) is not { Free: { } free } page) return PageLayoutEngine.Normalize(layout);
        var lines = Split([.. free.Items], SplitDirection.Column) is { Direction: SplitDirection.Column } stacked
            ? stacked.Groups
            : free.Items.Count > 0 ? [[.. free.Items]] : new List<List<FreeItem>>();
        var pitch = page.RowHeight + gap;
        return PageLayoutEngine.Normalize(page with
        {
            Free = null,
            Bands = [new() { Items = [.. lines.SelectMany(l => Line(l, page.Columns, height => Math.Max(1, (int)Math.Round((height * scale + gap) / pitch))))] }],
        });
    }

    // A group of items as nodes: an item, or groups side by side or stacked
    private sealed record Group(SplitDirection? Direction, IReadOnlyList<Group> Children, FreeItem? Item, LayoutRect Bounds)
    {
        public int MinColumns => Item is not null ? 1 : Direction == SplitDirection.Row ? Children.Sum(c => c.MinColumns) : Children.Max(c => c.MinColumns);

        public int MinRows => Item is not null ? 1 : Direction == SplitDirection.Column ? Children.Sum(c => c.MinRows) : Children.Max(c => c.MinRows);
    }

    private static IEnumerable<LayoutNode> Line(IReadOnlyList<FreeItem> items, int columns, Func<double, int> rowsOf)
    {
        var group = GroupOf(items);
        if (group.MinColumns > columns)
        {
            // More visuals across than columns: they wrap
            foreach (var part in items.OrderBy(i => i.X).Chunk(Math.Min(4, columns)))
                yield return part.Length == 1 ? LayoutNode.Item(part[0].VisualId) with { Id = part[0].Id }
                    : LayoutNode.Row([.. part.Select(i => LayoutNode.Item(i.VisualId) with { Id = i.Id })]);
            yield break;
        }
        var rows = Math.Max(group.MinRows, rowsOf(group.Bounds.Height));
        // The height an item takes by itself does not have to be said; stacked ones take one each
        var isPlain = rows == LayoutNode.DefaultRowSpan && (group.Item is not null || group.Direction == SplitDirection.Row && group.Children.All(c => c.Item is not null));
        yield return Node(group, columns, isPlain ? null : rows);
    }

    private static Group GroupOf(IReadOnlyList<FreeItem> items)
    {
        if (items.Count == 1) return new(null, [], items[0], items[0].Bounds);
        var (direction, groups) = Split(items, null);
        // Groups separated further the same way share the room with the others, as in a grid
        return new(direction, [.. groups.Select(GroupOf).SelectMany(g => g.Direction == direction ? g.Children : [g])], null, BoundsOf(items.Select(i => i.Bounds)));
    }

    // Separates items by a line none of them crosses, or less and less far when they overlap
    private static (SplitDirection Direction, List<List<FreeItem>> Groups) Split(IReadOnlyList<FreeItem> items, SplitDirection? only)
    {
        foreach (var overlap in new[] { 0.02, 0.1, 0.2, 0.3, 0.4, 0.5 })
            foreach (var direction in new[] { SplitDirection.Column, SplitDirection.Row })
            {
                if (only is not null && direction != only) continue;
                var groups = new List<List<FreeItem>>();
                var end = double.NegativeInfinity;
                foreach (var (item, from, to) in items.Select(i => direction == SplitDirection.Row
                    ? (i, i.X + i.Width * overlap, i.X + i.Width * (1 - overlap))
                    : (i, i.Y + i.Height * overlap, i.Y + i.Height * (1 - overlap))).OrderBy(i => i.Item2))
                {
                    if (from >= end + 0.01) groups.Add([]);
                    groups[^1].Add(item);
                    end = Math.Max(end, to);
                }
                if (groups.Count > 1) return (direction, groups);
                // The lines of the page: only what is clearly below something is another line
                if (only is not null && overlap >= 0.1) return (SplitDirection.Row, [[.. items]]);
            }
        // All over each other
        return (SplitDirection.Row, [.. items.Select(i => new List<FreeItem> { i })]);
    }

    private static LayoutNode Node(Group group, int columns, int? rows)
    {
        if (group.Item is { } item) return LayoutNode.Item(item.VisualId) with { Id = item.Id, RowSpan = rows };
        if (group.Direction == SplitDirection.Column)
        {
            var heights = Share(rows ?? group.MinRows, [.. group.Children.Select(c => c.Bounds.Height)], [.. group.Children.Select(c => c.MinRows)]);
            return LayoutNode.Column([.. group.Children.Select((c, i) => Node(c, columns, heights[i]) with { RowSpan = heights[i] })]);
        }
        var widths = Share(columns, [.. group.Children.Select(c => c.Bounds.Width)], [.. group.Children.Select(c => c.MinColumns)]);
        var isEven = widths.Distinct().Count() == 1;
        // The last one takes what is left, as every one does when they are the same
        return LayoutNode.Row([.. group.Children.Select((c, i) => Node(c, widths[i], rows) with { ColumnSpan = isEven || i == widths.Length - 1 ? null : widths[i] })]);
    }

    // Whole parts of a total, in proportion to sizes and at least the minimum of each
    private static int[] Share(int total, double[] sizes, int[] minimums)
    {
        var all = sizes.Sum();
        var ideal = sizes.Select(s => s / all * total).ToArray();
        var parts = ideal.Select((s, i) => Math.Max(minimums[i], (int)Math.Floor(s + 1e-9))).ToArray();
        while (parts.Sum() < total)
            parts[Enumerable.Range(0, parts.Length).OrderByDescending(i => ideal[i] - parts[i]).First()]++;
        while (parts.Sum() > total && Enumerable.Range(0, parts.Length).Where(i => parts[i] > minimums[i]).OrderBy(i => ideal[i] - parts[i]).Select(i => (int?)i).FirstOrDefault() is { } most)
            parts[most]--;
        return parts;
    }

    // --- Copying ---

    // Pasted where they were copied from, or beside when something is there
    internal static FreeLayout Insert(FreeLayout free, FreeLayout copied)
    {
        if (copied.Items.Count == 0) return free;
        var group = BoundsOf(copied.Items.Select(i => i.Bounds));
        var to = group;
        for (var n = 0; n <= free.Items.Count; n++)
        {
            var (dx, dy) = (to.X - group.X, to.Y - group.Y);
            if (!copied.Items.Any(c => free.Items.Any(i => Math.Abs(i.X - c.X - dx) < 1 && Math.Abs(i.Y - c.Y - dy) < 1))) break;
            to = to with { X = to.X + CopyOffset, Y = to.Y + CopyOffset };
        }
        return Normalize(free with { Items = [.. free.Items, .. copied.Items.Select(i => i with { X = i.X + to.X - group.X, Y = i.Y + to.Y - group.Y })] });
    }

    private static PageLayout Change(PageLayout layout, Func<FreeLayout, FreeLayout> change) =>
        layout.Free is { } free ? PageLayoutEngine.Normalize(layout with { Free = change(free) }) : layout;
}
