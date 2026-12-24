using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EasyBI.Wpf.Dashboard;

/// <summary>The zoom of the page, which the user changes to look closer; it is not saved in the report, and ends when another one is loaded.</summary>
public partial class DashboardView
{
    /// <summary>The smallest <see cref="Zoom"/>.</summary>
    public const double MinZoom = 0.1;

    /// <summary>The largest <see cref="Zoom"/>.</summary>
    public const double MaxZoom = 4;

    /// <summary>
    /// How much larger than its size the page shows, 1 being its actual size; null (default) for what the page says: a free page fits its
    /// visuals (<see cref="PageDisplay"/>), a grid is at its size. <see cref="PageScale"/> gives the result.
    /// </summary>
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double?), typeof(DashboardView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) =>
            {
                ((DashboardView)d).OnZoomChanged();
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            },
            (_, value) => value is double zoom ? double.IsNaN(zoom) ? null : Compat.Clamp(zoom, MinZoom, MaxZoom) : null));

    private static readonly DependencyPropertyKey PageScalePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(PageScale), typeof(double), typeof(DashboardView), new PropertyMetadata(1d));

    public static readonly DependencyProperty PageScaleProperty = PageScalePropertyKey.DependencyProperty;

    public double? Zoom
    {
        get => (double?)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    /// <summary>How much larger than its size the page shows: its <see cref="Zoom"/>, or else what fitted its visuals to its room when it was framed (1 for a grid).</summary>
    public double PageScale
    {
        get => (double)GetValue(PageScaleProperty);
        private set => SetValue(PageScalePropertyKey, value);
    }

    /// <summary>Changes the <see cref="Zoom"/> and keeps a point of the page where it is on the screen.</summary>
    /// <param name="zoom">The zoom; null for what the page says.</param>
    /// <param name="center">The point to keep, in the coordinates of the view; its middle by default.</param>
    public void ZoomTo(double? zoom, Point? center = null)
    {
        // Already as the page says, but moved since
        if (zoom is null && Zoom is null && Panel.IsFree) Reframe();
        _zoomCenter = center;
        Zoom = zoom;
        _zoomCenter = null;
    }

    private Point? _zoomCenter;

    // However it is set: the scale alone would move the page out of sight
    private void OnZoomChanged()
    {
        if (ScrollViewerOfPanel() is not { } viewer || _isLoading)
        {
            UpdateScale();
            return;
        }
        if (Zoom is null && Panel.IsFree)
        {
            Reframe();
            return;
        }
        // What was to come first
        ScrollToFrame();
        _isFramed = false;
        var kept = _zoomCenter ?? viewer.TranslatePoint(new Point(viewer.ViewportWidth / 2, viewer.ViewportHeight / 2), this);
        var before = PageScale;
        var onPage = TranslatePoint(kept, Panel);
        UpdateScale();
        if (before == PageScale) return;
        UpdateLayout();
        var moved = Panel.TranslatePoint(onPage, this) - kept;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + moved.X);
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + moved.Y);
        // Done now: the next step may come before the next layout, and starts from there
        UpdateLayout();
    }

    /// <summary>Zooms to the next ten percent.</summary>
    public void ZoomIn() => ZoomTo(Math.Floor(PageScale * 10 + 1.001) / 10);

    /// <summary>Zooms out to the ten percent before.</summary>
    public void ZoomOut() => ZoomTo(Math.Ceiling(PageScale * 10 - 1.001) / 10);

    /// <summary>Moves what shows of the page, in pixels of the screen (positive goes right and down); false at its edges.</summary>
    public bool ScrollPage(Vector offset) => ScrollViewerOfPanel() is { } viewer && MovePage(viewer, offset);

    private bool MovePage(ScrollViewer viewer, Vector offset)
    {
        ScrollToFrame();
        return Scroll(viewer, offset);
    }

    // Offsets are clamped by the viewer: nothing moves at the ends
    internal static bool Scroll(ScrollViewer viewer, Vector offset)
    {
        var x = Compat.Clamp(viewer.HorizontalOffset + offset.X, 0, viewer.ScrollableWidth);
        var y = Compat.Clamp(viewer.VerticalOffset + offset.Y, 0, viewer.ScrollableHeight);
        var (across, down) = (Math.Abs(x - viewer.HorizontalOffset) > 0.01, Math.Abs(y - viewer.VerticalOffset) > 0.01);
        if (across) viewer.ScrollToHorizontalOffset(x);
        if (down) viewer.ScrollToVerticalOffset(y);
        // Done now: the next move may come before the next layout
        if (across || down) viewer.UpdateLayout();
        return across || down;
    }

    internal ScrollViewer? PageViewer => ScrollViewerOfPanel();

    private void BindZoomCommands()
    {
        CommandBindings.Add(new(DashboardCommands.ZoomIn, (_, _) => ZoomIn(), (_, e) => e.CanExecute = PageScale < MaxZoom));
        CommandBindings.Add(new(DashboardCommands.ZoomOut, (_, _) => ZoomOut(), (_, e) => e.CanExecute = PageScale > MinZoom));
        CommandBindings.Add(new(DashboardCommands.ZoomToActualSize, (_, _) => ZoomTo(1)));
        CommandBindings.Add(new(DashboardCommands.ResetZoom, (_, _) => ZoomTo(null), (_, e) => e.CanExecute = Zoom is not null || Panel.IsFree));
    }
}
