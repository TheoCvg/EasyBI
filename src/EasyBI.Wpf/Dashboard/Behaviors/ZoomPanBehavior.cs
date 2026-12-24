using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using EasyBI.Wpf.Renderers;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Dashboard.Behaviors;

/// <summary>
/// Zooms the page and moves it, with a mouse (Ctrl+wheel; the middle button, or Space and the left one, to drag the page), a touchpad (pinch, two
/// fingers in any direction), a touch screen (pinch, a finger to move; a tap selects, a long press adds to the selection, or draws a box from
/// the background) and the keyboard (Ctrl with +, - and 0). The zoom keeps what is under the pointer
/// in place. Works in read-only dashboards too.
/// </summary>
public sealed class ZoomPanBehavior : DashboardBehavior
{
    /// <summary>
    /// True on an element that uses the fingers, and the small wheel steps of a touchpad, by itself: a chart that scrolls. The page leaves them to it.
    /// </summary>
    public static readonly DependencyProperty KeepsInputProperty = DependencyProperty.RegisterAttached(
        "KeepsInput", typeof(bool), typeof(ZoomPanBehavior), new PropertyMetadata(false));

    public static bool GetKeepsInput(DependencyObject element) => (bool)element.GetValue(KeepsInputProperty);
    public static void SetKeepsInput(DependencyObject element, bool value) => element.SetValue(KeepsInputProperty, value);

    private const int WheelMessage = 0x020A;
    private const int HorizontalWheelMessage = 0x020E;
    private const int ControlHeld = 0x0008;
    private const double Notch = 120;

    private Point? _dragged;
    private MouseButton _button;
    private Cursor? _cursor;
    // Tests cannot hold a key
    internal Func<bool> IsSpaceDown { get; set; } = () => Keyboard.IsKeyDown(Key.Space);
    private bool _listens;

    // The fingers: what they touched first, and whether they moved enough not to be a tap
    private DependencyObject? _touched;
    private Vector _travel;
    private bool _moves;
    private int _touchedAt;
    private bool _isOver;
    private bool _isInert;
    private bool _isMany;
    // The box drawn after a long press, and where it started, in the panel
    private SelectionBehavior? _box;
    private Point _boxStart;
    // What is left to scroll in a list that goes from row to row
    private Vector _rest;

    /// <summary>How much a notch of the wheel zooms.</summary>
    public double WheelFactor { get; set; } = 1.1;

    /// <summary>How far a finger moves before it is not a tap any more, in pixels.</summary>
    public double TapTolerance { get; set; } = 10;

    /// <summary>How long a finger stays still for a long press, in milliseconds.</summary>
    public int LongPress { get; set; } = 500;

    protected override void OnAttach()
    {
        View.PreviewMouseWheel += OnWheel;
        View.PreviewMouseDown += OnMouseDown;
        // Of its own: WPF raises it before the handlers of PreviewMouseDown, and the selection listens to it
        View.PreviewMouseLeftButtonDown += OnLeftButtonDown;
        View.PreviewMouseMove += OnMouseMove;
        View.PreviewMouseUp += OnMouseUp;
        View.LostMouseCapture += OnLostCapture;
        View.PreviewKeyDown += OnKeyDown;
        View.PreviewTouchDown += OnTouchDown;
        View.ManipulationStarting += OnManipulationStarting;
        View.ManipulationInertiaStarting += OnInertia;
        View.ManipulationDelta += OnManipulationDelta;
        View.ManipulationCompleted += OnManipulationCompleted;
        View.IsManipulationEnabled = true;
        View.Loaded += OnLoaded;
        View.Unloaded += OnUnloaded;
        if (View.IsLoaded) Listen(true);
    }

    protected override void OnDetach()
    {
        EndDrag();
        _box?.OnBoxEnded(commit: false);
        _box = null;
        Listen(false);
        View.PreviewMouseWheel -= OnWheel;
        View.PreviewMouseDown -= OnMouseDown;
        View.PreviewMouseLeftButtonDown -= OnLeftButtonDown;
        View.PreviewMouseMove -= OnMouseMove;
        View.PreviewMouseUp -= OnMouseUp;
        View.LostMouseCapture -= OnLostCapture;
        View.PreviewKeyDown -= OnKeyDown;
        View.PreviewTouchDown -= OnTouchDown;
        View.ManipulationStarting -= OnManipulationStarting;
        View.ManipulationInertiaStarting -= OnInertia;
        View.ManipulationDelta -= OnManipulationDelta;
        View.ManipulationCompleted -= OnManipulationCompleted;
        View.IsManipulationEnabled = false;
        View.Loaded -= OnLoaded;
        View.Unloaded -= OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => Listen(true);

    private void OnUnloaded(object sender, RoutedEventArgs e) => Listen(false);

    // --- Wheel and touchpad ---

    // WPF has no event for a horizontal wheel, and does not see that a touchpad pinches: Windows sends a wheel "with Ctrl" that no key holds
    private void Listen(bool listen)
    {
        if (listen == _listens) return;
        _listens = listen;
        if (listen) ComponentDispatcher.ThreadFilterMessage += OnMessage;
        else ComponentDispatcher.ThreadFilterMessage -= OnMessage;
    }

    private void OnMessage(ref MSG message, ref bool handled)
    {
        if (handled || message.message is not (WheelMessage or HorizontalWheelMessage) || !View.IsMouseOver || View.EnlargedItem is not null) return;
        handled = OnWheelMessage(message.message, message.wParam, Mouse.GetPosition(View), Mouse.DirectlyOver as DependencyObject);
    }

    internal bool OnWheelMessage(int message, IntPtr keysAndDelta, Point position, DependencyObject? over)
    {
        var value = keysAndDelta.ToInt64();
        var delta = (short)(value >> 16);
        if (message == HorizontalWheelMessage) return Pan(over, position, new Vector(delta / Notch * WheelPixels, 0));
        if ((value & ControlHeld) == 0) return false;
        ZoomBy(delta, position);
        return true;
    }

    private static double WheelPixels => Math.Max(1, SystemParameters.WheelScrollLines) * 16;

    private void ZoomBy(double delta, Point position)
    {
        // Not while an item is dragged: the grid would change under it
        if (!Overlay.IsLocked) View.ZoomTo(View.PageScale * Math.Pow(WheelFactor, delta / Notch), position);
    }

    // Nothing moves the page under an enlarged visual
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (View.EnlargedItem is not null) return;
        if (e.Handled) return;
        if (ModifierKeysState.Ctrl)
        {
            ZoomBy(e.Delta, e.GetPosition(View));
            e.Handled = true;
        }
        // A free page has no scroll bar to go sideways
        else if (ModifierKeysState.Shift && Panel.IsFree)
        {
            e.Handled = Pan(e.OriginalSource as DependencyObject, e.GetPosition(View), new Vector(-e.Delta / Notch * WheelPixels, 0));
        }
        // A touchpad sends small steps, each of which WPF would take for a whole notch
        else if (!ModifierKeysState.Shift && e.Delta % (int)Notch != 0 && !IsIn<ChartLegendPager>(e.OriginalSource as DependencyObject) && !KeepsInput(e.OriginalSource as DependencyObject))
        {
            e.Handled = Pan(e.OriginalSource as DependencyObject, e.GetPosition(View), new Vector(0, -e.Delta / Notch * WheelPixels));
        }
    }

    // --- Dragging the page ---

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (View.EnlargedItem is not null) return;
        if (e.ChangedButton == MouseButton.Middle) StartDrag(e);
    }

    private void OnLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (View.EnlargedItem is not null) return;
        if (IsSpaceDown() && Keyboard.FocusedElement is not TextBoxBase) StartDrag(e);
    }

    private void StartDrag(MouseButtonEventArgs e)
    {
        if (_dragged is not null || Overlay.IsLocked) return;
        e.Handled = true;
        if (!View.CaptureMouse()) return;
        _button = e.ChangedButton;
        _dragged = e.GetPosition(View);
        _cursor = View.Cursor;
        View.Cursor = Cursors.ScrollAll;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragged is not { } from) return;
        var to = e.GetPosition(View);
        _dragged = to;
        View.ScrollPage(from - to);
        e.Handled = true;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragged is null || e.ChangedButton != _button) return;
        EndDrag();
        e.Handled = true;
    }

    private void OnLostCapture(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == View) EndDrag();
    }

    private void EndDrag()
    {
        if (_dragged is null) return;
        _dragged = null;
        View.Cursor = _cursor;
        View.ReleaseMouseCapture();
    }

    // --- Keyboard ---

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (View.EnlargedItem is not null) return;
        if (e.Handled || ModifierKeysState.Current is not (ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))) return;
        if (Overlay.IsLocked) return;
        if (e.Key is Key.Add || e.Key == KeyOf('+')) View.ZoomIn();
        else if (e.Key is Key.Subtract || e.Key == KeyOf('-')) View.ZoomOut();
        else if (e.Key is Key.NumPad0 || e.Key == KeyOf('0')) View.ZoomTo(null);
        else return;
        e.Handled = true;
    }

    // They are not in the same place on every keyboard: "-" is the 6 of a French one
    private static Key KeyOf(char character) => VkKeyScan(character) is var code and not -1 ? KeyInterop.KeyFromVirtualKey(code & 0xFF) : Key.None;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "VkKeyScanW")]
    private static extern short VkKeyScan(char character);

    // --- Fingers ---

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        if (View.EnlargedItem is not null)
        {
            View.IsManipulationEnabled = false;
            return;
        }
        // The page still going by itself is stopped by another gesture
        if (Manipulation.IsManipulationActive(View) && !_isInert)
        {
            _isMany = true;
            // Another finger ends the box rather than moving its corner between them
            if (_box is not null) Finish();
            return;
        }
        _isMany = false;
        _touched = e.OriginalSource as DependencyObject;
        _touchedAt = Environment.TickCount;
        // The grips and the handles, and what is dragged by itself, take the finger as a mouse
        View.IsManipulationEnabled = !Overlay.IsLocked && !IsIn<DashboardOverlay>(_touched) && !IsIn<Thumb>(_touched) && !IsIn<TextBoxBase>(_touched) && !IsIn<Slider>(_touched) && !KeepsInput(_touched);
        if (!View.IsManipulationEnabled) return;
        // A list or a table would keep the fingers for itself, even with nothing to scroll: Pan scrolls it, then the page
        for (var element = _touched; element is not null && element != View; element = Parent(element))
            if (element is ScrollViewer { PanningMode: not PanningMode.None } viewer) viewer.SetCurrentValue(ScrollViewer.PanningModeProperty, PanningMode.None);
    }

    private void OnManipulationStarting(object? sender, ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = View;
        e.Mode = ManipulationModes.Translate | ManipulationModes.Scale;
        e.Handled = true;
        (_travel, _rest, _moves, _isOver, _isInert) = (default, default, false, false, false);
    }

    private void OnManipulationDelta(object? sender, ManipulationDeltaEventArgs e)
    {
        e.Handled = true;
        if (_isOver) return;
        var move = e.DeltaManipulation.Translation;
        var scale = e.DeltaManipulation.Scale.X;
        if (!_moves)
        {
            _travel += move;
            if (_travel.Length < TapTolerance && Math.Abs(e.CumulativeManipulation.Scale.X - 1) < 0.02) return;
            _moves = true;
            if (IsLongPress && !_isMany && Math.Abs(e.CumulativeManipulation.Scale.X - 1) < 0.02 && Selection is { } selection && selection.CanDrawBoxFrom(_touched))
            {
                _box = selection;
                _boxStart = View.TranslatePoint(e.ManipulationOrigin - _travel, Panel);
                _box.OnBoxStarted(_boxStart);
            }
            move = _travel;
            scale = e.CumulativeManipulation.Scale.X;
        }
        if (_box is not null)
        {
            var to = View.TranslatePoint(e.ManipulationOrigin, Panel);
            _box.OnBoxMoved(to, to - _boxStart);
            return;
        }
        if (Math.Abs(scale - 1) > 0.0001) View.ZoomTo(View.PageScale * scale, e.ManipulationOrigin);
        // The page follows the fingers. Thrown, it stops at its edge.
        if (move != default && !Pan(_touched, e.ManipulationOrigin, -move) && e.IsInertial) e.Complete();
    }

    private void OnInertia(object? sender, ManipulationInertiaStartingEventArgs e)
    {
        if (!_moves || _box is not null)
        {
            // Not thrown. Once inert, WPF would not make a click of a tap any more.
            if (Finish()) e.Cancel();
            e.Handled = true;
            return;
        }
        _isInert = true;
        // 10 inches per second, each second
        e.TranslationBehavior.DesiredDeceleration = 10 * 96 / 1_000_000d;
        e.Handled = true;
    }

    private void OnManipulationCompleted(object? sender, ManipulationCompletedEventArgs e)
    {
        e.Handled = true;
        if (Finish()) e.Cancel();
    }

    // Ends what the fingers did; true for a tap, which WPF then gives again as a click, for what is under it: a bar, a button
    private bool Finish()
    {
        if (_isOver) return false;
        _isOver = true;
        if (_box is not null)
        {
            _box.OnBoxEnded(commit: true);
            _box = null;
            return false;
        }
        if (_moves || _isMany || _touched is not { } touched) return false;
        var isLong = IsLongPress;
        // Selects by itself: the click may not come. With Ctrl, it is left to it: it adds the item, and would remove one just added.
        if (CanEdit && (isLong || !ModifierKeysState.Ctrl) && Selection is { } selection)
        {
            if (DashboardView.ItemOf(touched) is { } item && item.Parent == Panel) View.Select(item, isLong ? DashboardSelectionMode.Toggle : DashboardSelectionMode.Replace);
            else if (!isLong && selection.CanDrawBoxFrom(touched)) View.UnselectAll();
        }
        return !isLong;
    }

    private bool IsLongPress => unchecked(Environment.TickCount - _touchedAt) >= LongPress;

    private SelectionBehavior? Selection => Interaction.GetBehaviors(View).OfType<SelectionBehavior>().FirstOrDefault();

    // --- Moving ---

    // What is under the fingers or the pointer moves first (a table, a band that scrolls), then the page
    private bool Pan(DependencyObject? over, Point position, Vector offset)
    {
        var page = View.PageViewer;
        for (var element = over; element is not null && element != View && element != page; element = Parent(element))
            if (element is ScrollViewer inner && PanIn(inner, offset / View.PageScale)) return true;
        if (offset.X != 0 && !Panel.IsFree && Panel.BandAt(View.TranslatePoint(position, Panel).Y) is var index && index < Panel.Bands.Count && Panel.Bands[index] is { CanScroll: true } band)
        {
            var to = Compat.Clamp(band.HorizontalOffset + offset.X / View.PageScale, 0, Math.Max(0, band.ExtentWidth - band.ViewportWidth));
            if (Math.Abs(to - band.HorizontalOffset) > 0.01)
            {
                band.HorizontalOffset = to;
                if (offset.Y != 0) View.ScrollPage(new Vector(0, offset.Y));
                return true;
            }
        }
        return View.ScrollPage(offset);
    }

    private bool PanIn(ScrollViewer viewer, Vector offset)
    {
        // Going the way it can only
        var canMove = offset.Y > 0 && viewer.VerticalOffset < viewer.ScrollableHeight || offset.Y < 0 && viewer.VerticalOffset > 0
            || offset.X > 0 && viewer.HorizontalOffset < viewer.ScrollableWidth || offset.X < 0 && viewer.HorizontalOffset > 0;
        if (!canMove) return false;
        // A list counts in rows
        if (viewer.CanContentScroll && viewer.ActualHeight > 0 && viewer.ViewportHeight < viewer.ActualHeight / 4)
        {
            _rest.Y += offset.Y * viewer.ViewportHeight / viewer.ActualHeight;
            offset.Y = Math.Truncate(_rest.Y);
            _rest.Y -= offset.Y;
        }
        DashboardView.Scroll(viewer, offset);
        return true;
    }

    private static bool KeepsInput(DependencyObject? element)
    {
        for (; element is not null; element = Parent(element))
            if (GetKeepsInput(element)) return true;
        return false;
    }

    private static bool IsIn<T>(DependencyObject? element)
    {
        for (; element is not null; element = Parent(element))
            if (element is T) return true;
        return false;
    }

    private static DependencyObject? Parent(DependencyObject element) => element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
}
