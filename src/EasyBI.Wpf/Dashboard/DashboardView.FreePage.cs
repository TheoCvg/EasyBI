using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Dashboard;

/// <summary>The free pages (<see cref="PageLayout.Free"/>): their scale, and what the user does with their items.</summary>
public partial class DashboardView
{
    private static readonly DependencyPropertyKey LayoutKindPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(LayoutKind), typeof(PageLayoutKind), typeof(DashboardView), new PropertyMetadata(PageLayoutKind.Grid));

    /// <summary>Whether the page shown is a grid or free (for template triggers); <see cref="SetLayoutKind"/> changes it.</summary>
    public static readonly DependencyProperty LayoutKindProperty = LayoutKindPropertyKey.DependencyProperty;

    /// <summary>What the pages added by the user are, and the one of a report without any: a grid (default), or free.</summary>
    public static readonly DependencyProperty NewPageLayoutProperty = DependencyProperty.Register(
        nameof(NewPageLayout), typeof(PageLayoutKind), typeof(DashboardView),
        new PropertyMetadata(PageLayoutKind.Grid, (d, _) => ((DashboardView)d).OnNewPageLayoutChanged()));

    private ScrollViewer? _scaledIn;
    // The room the view was given last, and the one the page is scaled for
    private Size _room;
    private Size _scaledFor;
    // What the page was framed for: framed again when it changes. Null to frame it at the next occasion.
    private FrameKey? _framedFor;
    // The user did not move it since: it stays framed when the window changes
    private bool _isFramed;
    private bool _mustScroll;
    private bool _isFraming;
    private double _fit = 1;

    private sealed record FrameKey(string PageId, bool GoesOnAcross, bool GoesOnDown, bool IsReadOnly, PageDisplay Display);

    // The last move with the keyboard: those that follow it at once are the same step of the history
    private (HashSet<string> Items, ReportDefinition After, int At)? _lastNudge;
    private bool _continuesPrevious;

    public PageLayoutKind LayoutKind => (PageLayoutKind)GetValue(LayoutKindProperty);

    public PageLayoutKind NewPageLayout
    {
        get => (PageLayoutKind)GetValue(NewPageLayoutProperty);
        set => SetValue(NewPageLayoutProperty, value);
    }

    /// <summary>Raised when <see cref="PageScale"/> changes.</summary>
    internal event EventHandler? PageScaleChanged;

    private ReportPage NewPage() => new() { Layout = NewPageLayout == PageLayoutKind.Free ? FreeLayoutEngine.Create() : null };

    private void OnNewPageLayoutChanged()
    {
        // The page of a report without any is not one the user made
        if (_isBlank) Show(_report with { Pages = [] });
    }

    // --- What shows ---

    private void FollowLayoutKind()
    {
        SetValue(LayoutKindPropertyKey, Panel.Layout.Kind);
        UpdateScale();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        // The panel keeps its size from one template to the next: nothing else tells that it is in another scroll viewer
        QueueViewportUpdate();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        _room = constraint;
        return base.MeasureOverride(constraint);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        // Not while the layout is computed: it would change what is being measured
        if (_room != _scaledFor && Panel.IsFree) QueueViewportUpdate();
        return base.ArrangeOverride(arrangeBounds);
    }

    /// <summary>
    /// Scales the page as the user zoomed it. A free page is framed on its visuals when it opens and when its room changes, but not when they
    /// change: what the user works on would jump. The panel keeps its coordinates: only its picture is scaled.
    /// </summary>
    private void UpdateScale()
    {
        if (Panel.Layout.Free is not { } free)
        {
            // The place on a page without edges means nothing on a grid
            if (_framedFor is not null) (_mustScroll, _framedFor) = (true, null);
            Panel.Canvas = null;
            ApplyScale(Zoom ?? 1);
            return;
        }
        if (ScrollViewerOfPanel() is { } viewer)
        {
            // That of another template starts at its corner
            var isOther = viewer != _scaledIn;
            if (isOther)
            {
                if (_scaledIn is not null) _scaledIn.SizeChanged -= OnRoomChanged;
                _scaledIn = viewer;
                viewer.SizeChanged += OnRoomChanged;
            }
            // It goes on to where there is a room to scroll in. Without one (in a StackPanel) or to read, it ends with its visuals.
            var key = new FrameKey(_page.Id, !IsReadOnly && !double.IsInfinity(_room.Width), !IsReadOnly && !double.IsInfinity(_room.Height), IsReadOnly, free.Display);
            isOther |= key != _framedFor;
            var content = FreeLayoutEngine.ContentOf(free);
            // Its corner is kept during a drag, whose positions are those of the panel: it only grows
            if (!isOther && _editDepth > 0 && Panel.Canvas is { } canvas)
            {
                if (free.Items.Count > 0) canvas.Union(new Point(Math.Max(canvas.X, content.X + content.Width), Math.Max(canvas.Y, content.Y + content.Height)));
                Panel.Canvas = canvas;
            }
            else
            {
                const double reach = FreeLayoutEngine.Reach;
                Panel.Canvas = new Rect(
                    key.GoesOnAcross ? -reach : content.X, key.GoesOnDown ? -reach : content.Y,
                    key.GoesOnAcross ? 2 * reach : content.Width, key.GoesOnDown ? 2 * reach : content.Height);
            }
            if (isOther || _isFramed && _room != _scaledFor)
            {
                var margins = MarginsUpTo(viewer);
                // What the view was offered rather than its size, which may follow the one of the page (in a StackPanel): scaling to it would
                // never settle. A pixel less: rounding must not show a scroll bar.
                _fit = FreeLayoutEngine.Scale(free,
                    _room.Width - (ActualWidth - viewer.ActualWidth) - margins.Width - 1,
                    _room.Height - (ActualHeight - viewer.ActualHeight) - margins.Height - 1, IsReadOnly ? SystemParameters.VerticalScrollBarWidth : 0);
                (_framedFor, _isFramed, _mustScroll) = (key, true, true);
                QueueViewportUpdate();
            }
            _scaledFor = _room;
        }
        ApplyScale(Zoom ?? _fit);
    }

    private void ApplyScale(double scale)
    {
        if (Math.Abs(scale - PageScale) < 0.0001) return;
        PageScale = scale;
        // A pinch is neither a key nor a click, after which WPF asks again what the zoom buttons can do
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        if (scale == 1) Panel.ClearValue(LayoutTransformProperty);
        else Panel.LayoutTransform = new ScaleTransform(scale, scale);
        PageScaleChanged?.Invoke(this, EventArgs.Empty);
    }

    // Brings the visuals of a page just framed to the middle of the room, or to its top left when they are larger. Once laid out.
    private void ScrollToFrame()
    {
        if (!_mustScroll || _editDepth > 0 || ScrollViewerOfPanel() is not { } viewer) return;
        _mustScroll = false;
        if (Panel.Layout.Free is not { } free)
        {
            _isFraming = true;
            viewer.ScrollToHome();
            viewer.UpdateLayout();
            _isFraming = false;
            return;
        }
        UpdateLayout();
        var content = FreeLayoutEngine.ContentOf(free);
        var margin = PageMargin(viewer);
        var room = viewer.ViewportWidth - margin.Left - margin.Right;
        var left = margin.Left + (free.Items.Count == 0 ? 0 : Math.Max(0, (room - content.Width * PageScale) / 2));
        var at = Panel.TranslatePoint(new Point(content.X, content.Y) - Panel.PageOrigin, viewer);
        _isFraming = true;
        Scroll(viewer, new Vector(at.X - left, at.Y - margin.Top));
        _isFraming = false;
    }

    // Frames the page again: the user asks for it
    private void Reframe()
    {
        _framedFor = null;
        UpdateScale();
        ScrollToFrame();
    }

    /// <summary>What shows of a free page, in its coordinates; null when it is not shown, or not in a room of its own.</summary>
    private LayoutRect? VisiblePart()
    {
        if (!Panel.IsVisible || _framedFor is not { GoesOnAcross: true, GoesOnDown: true } || ScrollViewerOfPanel() is not { } viewer) return null;
        ScrollToFrame();
        var visible = DragAndDrop.AutoScroller.ViewportOf(viewer, Panel);
        visible.Offset(Panel.PageOrigin);
        return new(visible.X, visible.Y, visible.Width, visible.Height);
    }

    // Items added where the user does not look
    private void Reveal(IReadOnlyList<DashboardItem> items)
    {
        if (items.Count == 0 || VisiblePart() is null || PageViewer is not { } viewer) return;
        UpdateLayout();
        var visible = DragAndDrop.AutoScroller.ViewportOf(viewer, Panel);
        var bounds = items.Select(Panel.GetItemBounds).Aggregate(Rect.Union);
        if (bounds.IsEmpty || bounds.IntersectsWith(visible)) return;
        ScrollPage(new Vector(bounds.X + bounds.Width / 2 - visible.X - visible.Width / 2, bounds.Y + bounds.Height / 2 - visible.Y - visible.Height / 2) * PageScale);
    }

    private void OnRoomChanged(object sender, SizeChangedEventArgs e) => QueueViewportUpdate();

    private Thickness PageMargin(ScrollViewer viewer)
    {
        var margin = new Thickness();
        for (DependencyObject? element = Panel; element is not null && element != viewer; element = VisualTreeHelper.GetParent(element))
            if (element is FrameworkElement { Margin: var m }) margin = new(margin.Left + m.Left, margin.Top + m.Top, margin.Right + m.Right, margin.Bottom + m.Bottom);
        return margin;
    }

    // What the template puts between the scroll viewer and the page
    private Size MarginsUpTo(ScrollViewer viewer)
    {
        var (width, height) = (0d, 0d);
        void Add(Thickness t) => (width, height) = (width + t.Left + t.Right, height + t.Top + t.Bottom);
        for (DependencyObject? element = Panel; element is not null && element != viewer; element = VisualTreeHelper.GetParent(element))
        {
            if (element is FrameworkElement { Margin: var margin }) Add(margin);
            if (element is Border border)
            {
                Add(border.BorderThickness);
                Add(border.Padding);
            }
        }
        Add(viewer.BorderThickness);
        Add(viewer.Padding);
        return new(width, height);
    }

    // --- The page ---

    /// <summary>
    /// Makes the page shown a grid or a free page, as one change. Made free, the visuals stay where they are on the screen; made a grid,
    /// it is the closest one: it has no gaps and nothing covers anything (<see cref="FreeLayoutEngine.ToGrid"/>).
    /// </summary>
    public void SetLayoutKind(PageLayoutKind kind)
    {
        if (kind == Panel.Layout.Kind) return;
        EndTyping();
        // From what shows without zoom, as the other one will
        if (Zoom is not null || Panel.IsFree)
        {
            ZoomTo(null);
            UpdateLayout();
        }
        var shown = DashboardLayout.GetLayout(Panel, e => (e as DashboardItem)?.Visual?.Id);
        var layout = kind == PageLayoutKind.Free
            ? FreeLayoutEngine.FromGrid(shown, Panel.ShownSettings, Panel.BandSpacing)
            : FreeLayoutEngine.ToGrid(shown, PageScale, Panel.Gap);
        using var edit = BeginEdit();
        DashboardLayout.SetLayout(Panel, PageLayoutEngine.Place(layout, Items.Select(i => i.Visual?.Id).OfType<string>()),
            node => Panel.ElementOf(node.Id) ?? NewItem(null));
        edit.Commit();
    }

    /// <summary>Changes how a free page shows in the room it has, as one change: it is saved with the page. The <see cref="Zoom"/> ends, to show it.</summary>
    public void SetPageDisplay(PageDisplay display)
    {
        if (LayoutKind != PageLayoutKind.Free) return;
        Zoom = null;
        ChangeFree(layout => FreeLayoutEngine.SetDisplay(layout, display));
        Reframe();
    }

    /// <summary>The menu of the page: a grid or free, and for a free page, how it shows, and an item to add.</summary>
    public ContextMenu PageMenu()
    {
        var menu = new ContextMenu();
        AddPageItems(menu.Items);
        return menu;
    }

    internal void AddPageItems(ItemCollection items)
    {
        void Add(ItemCollection to, string header, bool isChecked, Action choose)
        {
            var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked, IsEnabled = !IsReadOnly };
            item.Click += (_, _) => choose();
            to.Add(item);
        }
        Add(items, Strings.PageGrid, LayoutKind == PageLayoutKind.Grid, () => SetLayoutKind(PageLayoutKind.Grid));
        Add(items, Strings.PageFree, LayoutKind == PageLayoutKind.Free, () => SetLayoutKind(PageLayoutKind.Free));
        if (Panel.Layout.Free is not { } free) return;
        items.Add(new Separator());
        Add(items, Strings.PageDisplayPage, free.Display == PageDisplay.Page, () => SetPageDisplay(PageDisplay.Page));
        Add(items, Strings.PageDisplayWidth, free.Display == PageDisplay.Width, () => SetPageDisplay(PageDisplay.Width));
        Add(items, Strings.PageDisplayActual, free.Display == PageDisplay.ActualSize, () => SetPageDisplay(PageDisplay.ActualSize));
        items.Add(new Separator());
        var add = new MenuItem { Header = Strings.AddHere, IsEnabled = !IsReadOnly };
        add.Click += (_, _) => Select(AddFree());
        items.Add(add);
    }

    // --- The items ---

    /// <summary>Adds an empty item in front of the others of a free page; without bounds, in what shows of it (see <see cref="FreeLayoutEngine.FindPlace"/>).</summary>
    public DashboardItem AddFree(LayoutRect? bounds = null)
    {
        if (Panel.Layout.Free is not { } free) throw new InvalidOperationException("The page is a grid: its items have no bounds of their own.");
        var place = bounds ?? FreeLayoutEngine.FindPlace(free, within: VisiblePart());
        var item = NewItem(null);
        DashboardLayout.Update(Panel, (layout, idOf) => FreeLayoutEngine.Add(layout, new() { Id = idOf(item), Bounds = place }), item);
        return item;
    }

    // Beside another one, with its size
    private DashboardItem AddFreeNextTo(DashboardItem anchor, ItemSide side)
    {
        const double room = 10;
        var free = Panel.Layout.Free!;
        var bounds = free.Items.First(i => i.Id == DashboardPanel.GetItemId(anchor)).Bounds;
        return AddFree(side switch
        {
            ItemSide.Left => bounds with { X = bounds.X - bounds.Width - room },
            ItemSide.Above => bounds with { Y = bounds.Y - bounds.Height - room },
            ItemSide.Below => bounds with { Y = bounds.Y + bounds.Height + room },
            _ => bounds with { X = bounds.X + bounds.Width + room },
        });
    }

    private DashboardItem DuplicateFree(DashboardItem item)
    {
        var bounds = Panel.Layout.Free!.Items.First(i => i.Id == DashboardPanel.GetItemId(item)).Bounds;
        return AddFree(bounds with { X = bounds.X + FreeLayoutEngine.CopyOffset, Y = bounds.Y + FreeLayoutEngine.CopyOffset });
    }

    // Without the locked ones, which stay where they are
    private HashSet<string> SelectedIds() => [.. Movable.Select(DashboardPanel.GetItemId).OfType<string>()];

    /// <summary>
    /// Moves the selected items of a free page together by an offset, in its pixels (the arrow keys). Moves that follow each other at once
    /// are undone together. False when nothing moved.
    /// </summary>
    public bool MoveSelectedBy(double dx, double dy)
    {
        var items = SelectedIds();
        if (IsReadOnly || LayoutKind != PageLayoutKind.Free || items.Count == 0) return false;
        var before = _committed;
        _continuesPrevious = _lastNudge is { } last && ReferenceEquals(last.After, _committed) && last.Items.SetEquals(items) && unchecked(Environment.TickCount - last.At) < 1000;
        try
        {
            ChangeFree(layout => FreeLayoutEngine.Move(layout, items, dx, dy));
        }
        finally
        {
            _continuesPrevious = false;
        }
        // As far as items go, there is no change to go on with: the last one may be anything else
        if (ReferenceEquals(before, _committed)) return false;
        _lastNudge = (items, _committed, Environment.TickCount);
        return true;
    }

    /// <summary>Aligns the selected items of a free page with each other (two or more), as one change.</summary>
    public void AlignSelected(ItemAlignment alignment) => ChangeFree(layout => FreeLayoutEngine.Align(layout, SelectedIds(), alignment));

    /// <summary>Leaves the same room between the selected items of a free page (three or more), as one change.</summary>
    public void DistributeSelected(SplitDirection direction) => ChangeFree(layout => FreeLayoutEngine.Distribute(layout, SelectedIds(), direction));

    /// <summary>Moves the selected items of a free page in front of the others or behind them, as one change.</summary>
    public void StackSelected(StackingMove move) => ChangeFree(layout => FreeLayoutEngine.Stack(layout, SelectedIds(), move));

    /// <summary>The menu arranging the selected items of a free page: in front or behind, aligned, spread.</summary>
    public ContextMenu ArrangeMenu()
    {
        var menu = new ContextMenu();
        void Add(string header, Action choose, int atLeast = 1)
        {
            var item = new MenuItem { Header = header, IsEnabled = !IsReadOnly && Movable.Count() >= atLeast };
            item.Click += (_, _) => choose();
            menu.Items.Add(item);
        }
        Add(Strings.StackToFront, () => StackSelected(StackingMove.ToFront));
        Add(Strings.StackForward, () => StackSelected(StackingMove.Forward));
        Add(Strings.StackBackward, () => StackSelected(StackingMove.Backward));
        Add(Strings.StackToBack, () => StackSelected(StackingMove.ToBack));
        menu.Items.Add(new Separator());
        Add(Strings.AlignItemsLeft, () => AlignSelected(ItemAlignment.Left), atLeast: 2);
        Add(Strings.AlignItemsCenter, () => AlignSelected(ItemAlignment.Center), atLeast: 2);
        Add(Strings.AlignItemsRight, () => AlignSelected(ItemAlignment.Right), atLeast: 2);
        menu.Items.Add(new Separator());
        Add(Strings.AlignItemsTop, () => AlignSelected(ItemAlignment.Top), atLeast: 2);
        Add(Strings.AlignItemsMiddle, () => AlignSelected(ItemAlignment.Middle), atLeast: 2);
        Add(Strings.AlignItemsBottom, () => AlignSelected(ItemAlignment.Bottom), atLeast: 2);
        menu.Items.Add(new Separator());
        Add(Strings.DistributeAcross, () => DistributeSelected(SplitDirection.Row), atLeast: 3);
        Add(Strings.DistributeDown, () => DistributeSelected(SplitDirection.Column), atLeast: 3);
        return menu;
    }

    private void ChangeFree(Func<PageLayout, PageLayout> change)
    {
        if (LayoutKind == PageLayoutKind.Free) DashboardLayout.Update(Panel, (layout, _) => change(layout));
    }

    // --- Commands ---

    private void BindFreePageCommands()
    {
        BindZoomCommands();
        BindArranging<ItemAlignment>(DashboardCommands.AlignItems, 2, AlignSelected);
        BindArranging<SplitDirection>(DashboardCommands.DistributeItems, 3, DistributeSelected);
        BindArranging<StackingMove>(DashboardCommands.StackItems, 1, StackSelected);
        BindMenu(DashboardCommands.ShowPageMenu, () => true, PageMenu);
        BindMenu(DashboardCommands.ShowArrangeMenu, () => LayoutKind == PageLayoutKind.Free && Movable.Any(), ArrangeMenu);
    }

    // The parameter is a value of the enumeration, or its name
    private void BindArranging<T>(System.Windows.Input.ICommand command, int atLeast, Action<T> execute) where T : struct, Enum
    {
        T? Value(object? parameter) => !CanEditPage || LayoutKind != PageLayoutKind.Free || Movable.Count() < atLeast ? null
            : parameter is T value ? value
            : parameter is string name && Enum.TryParse<T>(name, ignoreCase: true, out var parsed) ? parsed : null;
        CommandBindings.Add(new(command,
            (_, e) => { if (Value(e.Parameter) is { } value) execute(value); },
            (_, e) => e.CanExecute = Value(e.Parameter) is not null));
    }

    private void BindMenu(System.Windows.Input.ICommand command, Func<bool> canShow, Func<ContextMenu> create) =>
        CommandBindings.Add(new(command,
            (_, e) =>
            {
                if (!CanEditPage || !canShow()) return;
                var menu = create();
                menu.PlacementTarget = e.Parameter as UIElement ?? this;
                if (e.Parameter is UIElement) menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            },
            (_, e) => e.CanExecute = CanEditPage && canShow()));
}
