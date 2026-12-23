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

    /// <summary>The sizes that the menu of a free page offers, in pixels; any other is set with <see cref="SetPageSize"/>.</summary>
    public static IReadOnlyList<Size> PageSizes { get; } = [new(1280, 720), new(960, 720), new(1920, 1080), new(1280, 1440)];

    private ScrollViewer? _scaledIn;
    // The room the view was given last, and the one the page is scaled for
    private Size _room;
    private Size _scaledFor;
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

    // --- Scale ---

    private void FollowLayoutKind()
    {
        SetValue(LayoutKindPropertyKey, Panel.Layout.Kind);
        UpdateScale();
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

    /// <summary>Scales the page as the user zoomed it, or else a free page to the room it has. The panel keeps the coordinates of the page: only its picture is scaled.</summary>
    private void UpdateScale()
    {
        var scale = 1d;
        if (Panel.Layout.Free is { } free)
        {
            if (ScrollViewerOfPanel() is { } viewer)
            {
                if (viewer != _scaledIn)
                {
                    if (_scaledIn is not null) _scaledIn.SizeChanged -= OnRoomChanged;
                    _scaledIn = viewer;
                    viewer.SizeChanged += OnRoomChanged;
                }
                var margins = MarginsUpTo(viewer);
                // What the view was offered rather than its size, which may follow the one of the page (in a StackPanel): scaling to it would
                // never settle. A pixel less: rounding must not show a scroll bar.
                _scaledFor = _room;
                scale = FreeLayoutEngine.Scale(free,
                    _room.Width - (ActualWidth - viewer.ActualWidth) - margins.Width - 1,
                    _room.Height - (ActualHeight - viewer.ActualHeight) - margins.Height - 1, SystemParameters.VerticalScrollBarWidth);
            }
            else scale = PageScale;
        }
        if (Zoom is { } zoom) scale = zoom;
        if (Math.Abs(scale - PageScale) < 0.0001) return;
        PageScale = scale;
        // A pinch is neither a key nor a click, after which WPF asks again what the zoom buttons can do
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        if (scale == 1) Panel.ClearValue(LayoutTransformProperty);
        else Panel.LayoutTransform = new ScaleTransform(scale, scale);
        PageScaleChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnRoomChanged(object sender, SizeChangedEventArgs e) => UpdateScale();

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
        if (Zoom is not null)
        {
            Zoom = null;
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

    /// <summary>Changes the size of a free page, in pixels before scaling, as one change; its items stay in it.</summary>
    public void SetPageSize(double width, double height) => ChangeFree(layout => FreeLayoutEngine.SetPageSize(layout, width, height));

    /// <summary>Changes how a free page shows in the room it has, as one change: it is saved with the page. The <see cref="Zoom"/> ends, to show it.</summary>
    public void SetPageDisplay(PageDisplay display)
    {
        if (LayoutKind != PageLayoutKind.Free) return;
        Zoom = null;
        ChangeFree(layout => FreeLayoutEngine.SetDisplay(layout, display));
    }

    /// <summary>The menu of the page: a grid or free, and for a free page, how it shows, its size, and an item to add.</summary>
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
        var sizes = new MenuItem { Header = Strings.PageSize };
        // Its own too, when it is another
        foreach (var size in PageSizes.Append(new Size(free.Width, free.Height)).Distinct())
            Add(sizes.Items, $"{size.Width:0} × {size.Height:0}", size == new Size(free.Width, free.Height), () => SetPageSize(size.Width, size.Height));
        items.Add(sizes);
        items.Add(new Separator());
        var add = new MenuItem { Header = Strings.AddHere, IsEnabled = !IsReadOnly };
        add.Click += (_, _) => Select(AddFree());
        items.Add(add);
    }

    // --- The items ---

    /// <summary>Adds an empty item in front of the others of a free page; without bounds, where there is room (see <see cref="FreeLayoutEngine.FindPlace"/>).</summary>
    public DashboardItem AddFree(LayoutRect? bounds = null)
    {
        if (Panel.Layout.Free is not { } free) throw new InvalidOperationException("The page is a grid: its items have no bounds of their own.");
        var item = NewItem(null);
        DashboardLayout.Update(Panel, (layout, idOf) => FreeLayoutEngine.Add(layout, new() { Id = idOf(item), Bounds = bounds ?? FreeLayoutEngine.FindPlace(free) }), item);
        return item;
    }

    // Beside another one when there is room in the page, with its size
    private DashboardItem AddFreeNextTo(DashboardItem anchor, ItemSide side)
    {
        const double room = 10;
        var free = Panel.Layout.Free!;
        var bounds = free.Items.First(i => i.Id == DashboardPanel.GetItemId(anchor)).Bounds;
        var beside = side switch
        {
            ItemSide.Left => bounds with { X = bounds.X - bounds.Width - room },
            ItemSide.Above => bounds with { Y = bounds.Y - bounds.Height - room },
            ItemSide.Below => bounds with { Y = bounds.Y + bounds.Height + room },
            _ => bounds with { X = bounds.X + bounds.Width + room },
        };
        return AddFree(FreeLayoutEngine.Inside(free, beside) == beside ? beside : FreeLayoutEngine.FindPlace(free, bounds.Width, bounds.Height));
    }

    private DashboardItem DuplicateFree(DashboardItem item)
    {
        var bounds = Panel.Layout.Free!.Items.First(i => i.Id == DashboardPanel.GetItemId(item)).Bounds;
        return AddFree(bounds with { X = bounds.X + FreeLayoutEngine.CopyOffset, Y = bounds.Y + FreeLayoutEngine.CopyOffset });
    }

    private HashSet<string> SelectedIds() => [.. _selected.Select(DashboardPanel.GetItemId).OfType<string>()];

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
        // Stopped by the edge, there is no change to go on with: the last one may be anything else
        if (ReferenceEquals(before, _committed)) return false;
        _lastNudge = (items, _committed, Environment.TickCount);
        return true;
    }

    /// <summary>Aligns the selected items of a free page with each other, or with the page when there is only one, as one change.</summary>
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
            var item = new MenuItem { Header = header, IsEnabled = !IsReadOnly && _selected.Count >= atLeast };
            item.Click += (_, _) => choose();
            menu.Items.Add(item);
        }
        Add(Strings.StackToFront, () => StackSelected(StackingMove.ToFront));
        Add(Strings.StackForward, () => StackSelected(StackingMove.Forward));
        Add(Strings.StackBackward, () => StackSelected(StackingMove.Backward));
        Add(Strings.StackToBack, () => StackSelected(StackingMove.ToBack));
        menu.Items.Add(new Separator());
        Add(Strings.AlignItemsLeft, () => AlignSelected(ItemAlignment.Left));
        Add(Strings.AlignItemsCenter, () => AlignSelected(ItemAlignment.Center));
        Add(Strings.AlignItemsRight, () => AlignSelected(ItemAlignment.Right));
        menu.Items.Add(new Separator());
        Add(Strings.AlignItemsTop, () => AlignSelected(ItemAlignment.Top));
        Add(Strings.AlignItemsMiddle, () => AlignSelected(ItemAlignment.Middle));
        Add(Strings.AlignItemsBottom, () => AlignSelected(ItemAlignment.Bottom));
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
        BindArranging<ItemAlignment>(DashboardCommands.AlignItems, 1, AlignSelected);
        BindArranging<SplitDirection>(DashboardCommands.DistributeItems, 3, DistributeSelected);
        BindArranging<StackingMove>(DashboardCommands.StackItems, 1, StackSelected);
        BindMenu(DashboardCommands.ShowPageMenu, () => true, PageMenu);
        BindMenu(DashboardCommands.ShowArrangeMenu, () => LayoutKind == PageLayoutKind.Free && _selected.Count > 0, ArrangeMenu);
    }

    // The parameter is a value of the enumeration, or its name
    private void BindArranging<T>(System.Windows.Input.ICommand command, int atLeast, Action<T> execute) where T : struct, Enum
    {
        T? Value(object? parameter) => IsReadOnly || LayoutKind != PageLayoutKind.Free || _selected.Count < atLeast ? null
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
                if (IsReadOnly || !canShow()) return;
                var menu = create();
                menu.PlacementTarget = e.Parameter as UIElement ?? this;
                if (e.Parameter is UIElement) menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            },
            (_, e) => e.CanExecute = !IsReadOnly && canShow()));
}
