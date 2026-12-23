using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Dashboard.Behaviors;
using EasyBI.Wpf.Editor;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Tests;

/// <summary>Pages whose visuals are placed to the pixel, on the screen.</summary>
public class FreePageTests
{
    private static VisualDefinition Text(string id) => new() { Id = id, Type = VisualType.Text, Text = new TextContent { Text = id } };

    private static FreeItem At(string id, double x, double y, double width = 200, double height = 100) => new() { VisualId = id, X = x, Y = y, Width = width, Height = height };

    private static ReportDefinition Report(params FreeItem[] items) => new()
    {
        Pages = [new() { Id = "p", Visuals = [.. items.Select(i => Text(i.VisualId!))], Layout = new() { Free = new() { Items = items } } }],
    };

    private static DashboardItem Item(DashboardView view, string id) => view.Items.Single(i => i.Visual?.Id == id);

    private static string Places(DashboardView view)
    {
        var visuals = view.Report!.Pages[0].Layout!.Free!;
        return string.Join("; ", visuals.Items.Select(i => $"{i.VisualId} {i.X},{i.Y} {i.Width}x{i.Height}"));
    }

    private static void InWindow(FrameworkElement content, Action body, double width = 700, double height = 500)
    {
        // As in an application: what a query gives comes back to this thread
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new Window { Content = content, Width = width, Height = height, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            Settle();
            body();
        }
        finally
        {
            window.Close();
        }
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static FreeLayoutBehavior Mouse(DashboardView view) => Interaction.GetBehaviors(view).OfType<FreeLayoutBehavior>().Single();

    private static void Press(DashboardView view, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        using var held = ModifierKeysState.Simulate(modifiers);
        view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    [Fact]
    public void Items_are_where_the_page_says_and_the_page_fits_the_room() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 50), At("b", 1000, 600)));
        InWindow(view, () =>
        {
            Assert.Equal(new Rect(100, 50, 200, 100), view.Panel.GetItemBounds(Item(view, "a")));
            Assert.InRange(view.PageScale, 0.3, 0.55);
            var viewer = Descendants(view).OfType<ScrollViewer>().First();
            Assert.Equal((0, 0), (viewer.ScrollableWidth, viewer.ScrollableHeight));
            // Scaled as a whole: the item is smaller on the screen
            Assert.Equal(200 * view.PageScale, Item(view, "a").TransformToAncestor(view).TransformBounds(new Rect(0, 0, 200, 100)).Width, 3);

            view.SetPageDisplay(PageDisplay.ActualSize);
            Settle();
            Assert.Equal(1, view.PageScale);
            Assert.True(viewer.ScrollableWidth > 0 && viewer.ScrollableHeight > 0);
            // Far from what shows: not loaded
            view.ViewportMargin = 0;
            Assert.True(Item(view, "a").IsInViewport);
            Assert.False(Item(view, "b").IsInViewport);
        });
    });

    [Fact]
    public void The_page_follows_the_size_of_the_window() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 0, 0)));
        InWindow(view, () =>
        {
            var before = view.PageScale;
            Window.GetWindow(view)!.Width = 400;
            Settle();
            Assert.True(view.PageScale < before);

            // A grid is never scaled
            view.SetLayoutKind(PageLayoutKind.Grid);
            Settle();
            Assert.Equal(1, view.PageScale);
            Assert.True(view.Panel.LayoutTransform.Value.IsIdentity);
        });
    });

    [Fact]
    public void A_grid_made_free_keeps_its_visuals_and_their_places_and_is_undone_at_once() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(new() { Pages = [new() { Visuals = [Text("a"), Text("b"), Text("c")] }] });
        InWindow(view, () =>
        {
            Rect OnScreen(string id) => Item(view, id).TransformToAncestor(view).TransformBounds(new Rect(Item(view, id).RenderSize));
            var (a, before) = (Item(view, "a"), OnScreen("c"));

            view.SetLayoutKind(PageLayoutKind.Free);
            Settle();
            Assert.Equal(PageLayoutKind.Free, view.LayoutKind);
            Assert.Same(a, Item(view, "a")); // not queried again
            var after = OnScreen("c");
            Assert.InRange(after.X - before.X, -6, 6);
            Assert.InRange(after.Y - before.Y, -10, 10);
            Assert.InRange(after.Width / before.Width, 0.96, 1.04);

            ApplicationCommands.Undo.Execute(null, view);
            Assert.Equal(PageLayoutKind.Grid, view.LayoutKind);
            ApplicationCommands.Redo.Execute(null, view);
            view.SetLayoutKind(PageLayoutKind.Grid);
            Assert.Equal(["a", "b", "c"], view.Capture().Pages[0].Visuals.Select(v => v.Id));
        }, 900);
    });

    [Fact]
    public void Dragging_the_grip_moves_the_selected_items_as_one_change() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100), At("b", 400, 300), At("c", 900, 500)));
        InWindow(view, () =>
        {
            var changes = 0;
            view.Changed += (_, _) => changes++;
            view.Select([Item(view, "a"), Item(view, "b")]);
            Mouse(view).SnapDistance = 0;

            Mouse(view).Simulate(Item(view, "a"), ItemEdges.None, [new(10, 10), new(41, 33)], commit: true);

            Assert.Equal("a 141,133 200x100; b 441,333 200x100; c 900,500 200x100", Places(view));
            Assert.Equal(1, changes);

            // Another item than the selected ones moves alone, and Escape puts it back
            Mouse(view).Simulate(Item(view, "c"), ItemEdges.None, [new(50, 50)], commit: false);
            Assert.Equal("a 141,133 200x100; b 441,333 200x100; c 900,500 200x100", Places(view));
            Assert.Equal(1, changes);
            Assert.Same(Item(view, "c"), Assert.Single(view.SelectedItems));
        });
    });

    [Fact]
    public void A_moved_item_sticks_to_the_others_and_shows_a_line_unless_Alt_is_held() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100), At("b", 407, 353)));
        InWindow(view, () =>
        {
            // 6 pixels of the screen, more on the scaled page
            Mouse(view).Simulate(Item(view, "b"), ItemEdges.None, [new(-300, 0)], commit: true, before: () => Assert.Contains(Mouse(view).Guides, g => g is { IsVertical: true, Position: 100 }));
            Assert.StartsWith("a 100,100 200x100; b 100,", Places(view));
            Assert.Empty(Mouse(view).Guides);

            using (ModifierKeysState.Simulate(ModifierKeys.Alt))
                Mouse(view).Simulate(Item(view, "b"), ItemEdges.None, [new(3, 0)], commit: true);
            Assert.StartsWith("a 100,100 200x100; b 103,", Places(view));
        });
    });

    [Fact]
    public void A_handle_resizes_the_item_selected_alone() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100)));
        InWindow(view, () =>
        {
            view.Select(Item(view, "a"));
            Mouse(view).SnapDistance = 0;
            Mouse(view).Simulate(Item(view, "a"), ItemEdges.Left | ItemEdges.Bottom, [new(-20, 55)], commit: true);
            Assert.Equal("a 80,100 220x155", Places(view));
        });
    });

    [Fact]
    public void The_arrows_move_the_selected_items_and_are_undone_together() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100), At("b", 400, 100)));
        InWindow(view, () =>
        {
            view.Select(Item(view, "a"));
            Press(view, Key.Right);
            Press(view, Key.Right);
            Press(view, Key.Down, ModifierKeys.Shift);
            Assert.Equal("a 102,110 200x100; b 400,100 200x100", Places(view));

            ApplicationCommands.Undo.Execute(null, view);
            Assert.Equal("a 100,100 200x100; b 400,100 200x100", Places(view));

            // From one item to another, with Ctrl
            view.Select(Item(view, "a"));
            Press(view, Key.Right, ModifierKeys.Control);
            Assert.Same(Item(view, "b"), Assert.Single(view.SelectedItems));
            Assert.Equal("a 100,100 200x100; b 400,100 200x100", Places(view));
        });
    });

    [Fact]
    public void An_arrow_stopped_by_the_edge_does_not_join_the_next_move_to_another_change() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 300, 100)));
        InWindow(view, () =>
        {
            view.Select(Item(view, "a"));
            view.AlignSelected(ItemAlignment.Left);
            Assert.False(view.MoveSelectedBy(-1, 0));
            Assert.True(view.MoveSelectedBy(1, 0));

            ApplicationCommands.Undo.Execute(null, view);
            Assert.Equal("a 0,100 200x100", Places(view));
        });
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_scale_settles_where_the_page_decides_its_own_height(bool stacked) => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100)));
        var host = new StackPanel();
        if (!stacked) view.VerticalAlignment = VerticalAlignment.Top;
        else host.Children.Add(view);
        InWindow(stacked ? host : view, () =>
        {
            for (var i = 0; i < 5; i++) Settle();
            var (scale, changes) = (view.PageScale, 0);
            view.PageScaleChanged += (_, _) => changes++;
            for (var i = 0; i < 20; i++)
            {
                view.Panel.InvalidateMeasure();
                Settle();
            }
            Assert.Equal((0, scale), (changes, view.PageScale));
            // Almost the width of the window, or its height
            Assert.InRange(scale, stacked ? 0.48 : 0.45, 0.55);

            Window.GetWindow(view)!.Width = 400;
            Settle();
            Assert.True(view.PageScale < scale);
        });
    });

    [Fact]
    public void Dragging_goes_on_with_another_template() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(new() { Pages = [new() { Visuals = [Text("a")] }] });
        InWindow(view, () =>
        {
            Interaction.GetBehaviors(view).OfType<FieldDropBehavior>().Single().Scroll(new(5, 5));
            var template = view.Template;
            view.Template = null;
            Settle();
            view.Template = template;
            Settle();
            Interaction.GetBehaviors(view).OfType<FieldDropBehavior>().Single().Scroll(new(5, 5));
        });
    });

    private static ZoomPanBehavior ZoomPan(DashboardView view) => Interaction.GetBehaviors(view).OfType<ZoomPanBehavior>().Single();

    private static Point OnScreen(DashboardView view, Point onPage) => view.Panel.TranslatePoint(onPage, view);

    private static IntPtr Wheel(int delta, int keys = 0) => new((delta << 16) | keys);

    [Theory]
    [InlineData(PageLayoutKind.Free)]
    [InlineData(PageLayoutKind.Grid)]
    public void The_wheel_with_Ctrl_and_a_pinch_zoom_around_the_pointer(PageLayoutKind kind) => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 0, 0), At("b", 640, 360), At("c", 0, 500)));
        InWindow(view, () =>
        {
            view.SetLayoutKind(kind);
            Settle();
            var fit = view.PageScale;
            view.ZoomTo(1.5);
            var page = new Point(300, 200);
            var pointer = OnScreen(view, page);

            // A notch, then the small steps of a touchpad, which adds the key itself
            Assert.True(ZoomPan(view).OnWheelMessage(0x020A, Wheel(120, 8), pointer, null));
            for (var i = 0; i < 4; i++) ZoomPan(view).OnWheelMessage(0x020A, Wheel(30, 8), pointer, null);
            Settle();

            Assert.Equal(1.5 * 1.1 * 1.1, view.PageScale, 6);
            // A grid makes its items narrower instead of scrolling sideways
            if (kind == PageLayoutKind.Free) Assert.InRange((OnScreen(view, page) - pointer).Length, 0, 1.5);
            view.ZoomTo(100);
            Assert.Equal(DashboardView.MaxZoom, view.PageScale);
            view.ZoomTo(null);
            Settle();
            Assert.Equal(fit, view.PageScale, 6);
        });
    });

    [Fact]
    public void A_touchpad_moves_the_page_both_ways_by_small_steps() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 0, 0)));
        InWindow(view, () =>
        {
            view.ZoomTo(2);
            Settle();
            view.ScrollPage(new(-10000, -10000));
            Settle();
            var before = OnScreen(view, new());

            Assert.True(ZoomPan(view).OnWheelMessage(0x020E, Wheel(30), new(200, 200), view.Panel));
            view.RaiseEvent(new MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -30) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            Settle();

            var step = SystemParameters.WheelScrollLines * 16 / 4d;
            var moved = OnScreen(view, new()) - before;
            Assert.Equal(-step, moved.X, 1);
            Assert.Equal(-step, moved.Y, 1);
            // At the edge, the message is left to others
            view.ScrollPage(new(-10000, 0));
            Settle();
            Assert.False(ZoomPan(view).OnWheelMessage(0x020E, Wheel(-30), new(200, 200), view.Panel));
        });
    });

    [Fact]
    public void The_commands_and_the_keys_zoom_by_ten_percent() => Sta.Run(() =>
    {
        var view = new DashboardView { IsReadOnly = true };
        view.Load(new() { Pages = [new() { Visuals = [Text("a")] }] });
        InWindow(view, () =>
        {
            DashboardCommands.ZoomIn.Execute(null, view);
            Assert.Equal(1.1, view.PageScale, 6);
            view.Zoom = 0.57;
            Press(view, Key.Add, ModifierKeys.Control);
            Assert.Equal(0.6, view.PageScale, 6);
            Press(view, Key.Subtract, ModifierKeys.Control);
            Assert.Equal(0.5, view.PageScale, 6);
            Press(view, Key.NumPad0, ModifierKeys.Control);
            Assert.Equal((null, 1), (view.Zoom, view.PageScale));
            Assert.False(DashboardCommands.ResetZoom.CanExecute(null, view));
        });
    });

    private sealed class Finger(int id, DashboardView view) : TouchDevice(id)
    {
        private Point _at;

        public Finger Down(Point at)
        {
            _at = at;
            SetActiveSource(PresentationSource.FromVisual(view)!);
            Activate();
            ReportDown();
            return this;
        }

        public void Move(Point at)
        {
            _at = at;
            ReportMove();
        }

        public void Up()
        {
            ReportUp();
            Deactivate();
        }

        public override TouchPoint GetTouchPoint(IInputElement? relativeTo)
        {
            var at = relativeTo is UIElement element ? view.TranslatePoint(_at, element) : _at;
            return new(this, at, new Rect(at, new Size(1, 1)), TouchAction.Move);
        }

        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement? relativeTo) => [GetTouchPoint(relativeTo)];
    }

    // The manipulations are computed as time goes by, sooner or later
    private static void WaitUntil(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        do
        {
            Settle();
            if (done()) return;
            Thread.Sleep(5);
        }
        while (DateTime.UtcNow < deadline);
        Assert.True(done());
    }

    private static void Pinch(DashboardView view, Point at)
    {
        var scale = view.PageScale;
        var one = new Finger(1, view).Down(new(at.X + 40, at.Y));
        var two = new Finger(2, view).Down(new(at.X - 40, at.Y));
        Settle();
        two.Move(new(at.X - 80, at.Y));
        WaitUntil(() => view.PageScale > scale * 1.2);
        two.Up();
        one.Up();
        Settle();
    }

    [Fact]
    public void A_finger_moves_the_page_and_two_zoom_it() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 0, 0, 1280, 720)));
        InWindow(view, () =>
        {
            view.ZoomTo(1);
            Settle();
            var before = OnScreen(view, new());
            var one = new Finger(1, view).Down(new(400, 300));
            Settle();
            one.Move(new(360, 280));
            one.Move(new(330, 260));
            WaitUntil(() => (OnScreen(view, new()) - before - new Vector(-70, -40)).Length < 2);
            one.Up();
            Settle();

            Pinch(view, new(300, 200));
            Assert.Empty(view.SelectedItems);
        });
    });

    [Fact]
    public void A_table_leaves_the_fingers_to_the_page_once_scrolled() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create().AddModel(SemanticModel.For(Enumerable.Range(0, 200).Select(i => new Sale($"Region {i}", i)).ToArray(), "sales"));
        var table = new VisualDefinition { Id = "t", Model = "sales", Type = VisualType.Table, Axis = [new("Region")], Values = [new("Amount", Aggregation.Sum)] };
        var view = new DashboardView { Context = context };
        var report = Report(At("t", 0, 0, 1280, 400));
        view.Load(report with { Pages = [report.Pages[0] with { Visuals = [table] }] });
        InWindow(view, () =>
        {
            view.ZoomTo(1);
            WaitUntil(() => Descendants(Item(view, "t")).OfType<DataGrid>().Any());
            Settle();
            var rows = Descendants(Descendants(Item(view, "t")).OfType<DataGrid>().First()).OfType<ScrollViewer>().First();
            Assert.True(rows.ScrollableHeight > 0);
            view.ScrollPage(new(-10000, -10000));
            var finger = new Finger(1, view).Down(new(300, 300));
            Settle();
            finger.Move(new(300, 200));
            WaitUntil(() => rows.VerticalOffset > 0);
            finger.Up();
            Settle();

            Pinch(view, new(300, 200));
        });
    });

    [Fact]
    public void Dragging_the_page_leaves_the_selection_alone() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 0, 0), At("b", 400, 0)));
        InWindow(view, () =>
        {
            view.Select(Item(view, "a"));
            void Click(UIElement on, MouseButton button)
            {
                var press = new MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, button) { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseDownEvent };
                on.RaiseEvent(press);
                Assert.Equal(button == MouseButton.Middle || ZoomPan(view).IsSpaceDown(), press.Handled);
                view.ReleaseMouseCapture();
            }
            Click(Item(view, "b"), MouseButton.Middle);
            ZoomPan(view).IsSpaceDown = () => true;
            Click(Item(view, "b"), MouseButton.Left);
            Click(view.Panel, MouseButton.Left);
            Assert.Same(Item(view, "a"), Assert.Single(view.SelectedItems));

            ZoomPan(view).IsSpaceDown = () => false;
            Click(Item(view, "b"), MouseButton.Left);
            Assert.Same(Item(view, "b"), Assert.Single(view.SelectedItems));
        });
    });

    [Fact]
    public void The_zoom_ends_with_another_display_or_another_report_and_waits_for_a_drag() => Sta.Run(() =>
    {
        var view = new DashboardView { Zoom = 2 };
        view.Load(Report(At("a", 0, 0)));
        Assert.Equal(2, view.PageScale);
        InWindow(view, () =>
        {
            view.SetPageDisplay(PageDisplay.ActualSize);
            Assert.Equal((null, 1), (view.Zoom, view.PageScale));

            DashboardOverlay.For(view).Lock(Item(view, "a"));
            ZoomPan(view).OnWheelMessage(0x020A, Wheel(120, 8), new(100, 100), null);
            Press(view, Key.Add, ModifierKeys.Control);
            Assert.Equal(1, view.PageScale);
            DashboardOverlay.For(view).Unlock();

            view.ZoomTo(3);
            view.Load(Report(At("b", 0, 0)));
            Assert.Null(view.Zoom);
        });
    });

    [Fact]
    public void The_zoom_bar_follows_the_zoom_without_taking_the_focus() => Sta.Run(() =>
    {
        var editor = new ReportEditor { Context = EasyBIContext.Create() };
        editor.Report = Report(At("a", 0, 0));
        InWindow(editor, () =>
        {
            Button Of(ICommand command) => Descendants(editor).OfType<Button>().Single(b => b.Command == command);
            Assert.False(Of(DashboardCommands.ResetZoom).IsEnabled);

            // As a pinch: neither a key nor a click
            editor.Dashboard.ZoomTo(DashboardView.MaxZoom);
            WaitUntil(() => Of(DashboardCommands.ResetZoom).IsEnabled && !Of(DashboardCommands.ZoomIn).IsEnabled);

            Assert.Equal(4d.ToString("P0", EasyBILocalization.FormatCulture), Of(DashboardCommands.ZoomToActualSize).Content);
            Assert.All(new[] { DashboardCommands.ZoomIn, DashboardCommands.ZoomOut, DashboardCommands.ZoomToActualSize, DashboardCommands.ResetZoom }, c => Assert.False(Of(c).Focusable));
        });
    });

    [Fact]
    public void The_menu_of_a_free_page_adds_an_item() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report());

        view.PageMenu().Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        Assert.Equal(DashboardItemKind.Empty, Assert.Single(view.Items).Kind);
        Assert.Single(view.SelectedItems);
    });

    [Fact]
    public void Items_are_copied_pasted_duplicated_and_removed() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100)));
        view.Select(Item(view, "a"));
        var copy = view.CreateCopy();

        view.DuplicateSelected();
        Assert.Matches("^a 100,100 200x100; \\w+ 120,120 200x100$", Places(view));
        view.Paste(copy);
        Assert.Matches("^a 100,100 200x100; \\w+ 120,120 200x100; \\w+ 140,140 200x100$", Places(view));

        // A free page may be empty, and still take what is pasted or added
        view.SelectAll();
        Assert.Equal(3, view.RemoveSelected());
        Assert.Empty(view.Items);
        view.Paste(copy);
        Assert.Matches("^\\w+ 100,100 200x100$", Places(view));
        view.SelectAll();
        view.RemoveSelected();
        Assert.Equal(DashboardItemKind.Empty, view.AddItem(0).Kind);
    });

    [Fact]
    public void The_item_in_front_covers_the_others() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100), At("b", 100, 100)));
        view.Select(Item(view, "a"));
        Assert.True(Panel.GetZIndex(Item(view, "a")) < Panel.GetZIndex(Item(view, "b")));

        DashboardCommands.StackItems.Execute("ToFront", view);

        Assert.True(Panel.GetZIndex(Item(view, "a")) > Panel.GetZIndex(Item(view, "b")));
        Assert.StartsWith("b ", Places(view));
        DashboardCommands.AlignItems.Execute(ItemAlignment.Left, view);
        Assert.Contains("a 0,100", Places(view));
        Assert.False(DashboardCommands.DistributeItems.CanExecute("Row", view));
    });

    [Fact]
    public void What_only_makes_sense_in_a_grid_does_nothing() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100)));
        view.Select(Item(view, "a"));

        view.RemoveBand(0);
        view.SetBandMode(0, BandMode.Wrap);
        view.SetAutoSize(Item(view, "a"));
        Assert.False(view.ExtendSelected(width: true));
        Assert.False(view.MoveSelected(ItemSide.Below, toNewBand: true));

        Assert.Equal("a 100,100 200x100", Places(view));
    });

    [Fact]
    public void The_menu_of_the_page_changes_it() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(new() { Pages = [new() { Visuals = [Text("a")] }] });
        MenuItem Entry(int index) => view.PageMenu().Items.OfType<MenuItem>().ElementAt(index);
        Assert.Equal(2, view.PageMenu().Items.Count);

        Entry(1).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(Entry(1).IsChecked);
        Entry(4).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(PageDisplay.ActualSize, view.Report!.Pages[0].Layout!.Free!.Display);
        Entry(5).Items.OfType<MenuItem>().ElementAt(1).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal((960, 720), (view.Report.Pages[0].Layout!.Free!.Width, view.Report.Pages[0].Layout!.Free!.Height));

        view.IsReadOnly = true;
        Assert.False(DashboardCommands.ShowPageMenu.CanExecute(null, view));
    });

    [Fact]
    public void An_application_may_make_new_pages_free() => Sta.Run(() =>
    {
        var editor = new ReportEditor { Context = EasyBIContext.Create(), NewPageLayout = PageLayoutKind.Free };

        Assert.Equal(PageLayoutKind.Free, editor.Dashboard.LayoutKind);
        editor.Report = new() { Pages = [new() { Visuals = [Text("a")] }] };
        Assert.Equal(PageLayoutKind.Grid, editor.Dashboard.LayoutKind);
        editor.Dashboard.AddPage();
        Assert.Equal(PageLayoutKind.Free, editor.Dashboard.LayoutKind);

        // The new visual of the editor goes on the page
        editor.NewVisual();
        Assert.Single(editor.Dashboard.Report!.Pages[1].Layout!.Free!.Items);
    });

    private sealed record Sale(string Region, decimal Amount);

    [Fact]
    public void A_field_dropped_on_the_page_makes_a_visual_there_or_goes_to_the_one_in_front() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create().AddModel(SemanticModel.For([new Sale("North", 1m)], "sales"));
        ModelField Field(string name) => new(context.Models[0], context.GetField(context.Models[0], name));
        var view = new DashboardView { Context = context };
        view.Load(Report(At("a", 0, 0)));
        var changes = 0;
        view.Changed += (_, _) => changes++;
        InWindow(view, () =>
        {
            var drop = Interaction.GetBehaviors(view).OfType<FieldDropBehavior>().Single();
            Assert.True(drop.Simulate(Field("Amount"), new(500, 200)));
            Settle();
            var made = view.Report!.Pages[0].Layout!.Free!.Items[1];
            Assert.Equal((500, 200, FreeLayoutEngine.DefaultItemWidth, FreeLayoutEngine.DefaultItemHeight), (made.X, made.Y, made.Width, made.Height));
            Assert.Equal(1, changes);

            // Over it, the field is added to it
            Assert.True(drop.Simulate(Field("Region"), new(600, 300)));
            Assert.Equal("Region", Assert.Single(Item(view, made.VisualId!).Visual!.Axis).Field);
            Assert.Equal(2, view.Items.Count());

            // A text takes no field; near an edge, a new visual stays in the page
            Assert.False(drop.Simulate(Field("Amount"), new(50, 50)));
            Assert.True(drop.Simulate(Field("Amount"), new(1270, 710)));
            Assert.Equal(1280, view.Report.Pages[0].Layout!.Free!.Items[2].Bounds.X + FreeLayoutEngine.DefaultItemWidth);
        });
    });

    [Fact]
    public void Visuals_are_pasted_from_a_grid_to_a_free_page_and_back() => Sta.Run(() =>
    {
        var grid = new DashboardView();
        grid.Load(new() { Pages = [new() { Visuals = [Text("a"), Text("b")] }] });
        grid.SelectAll();
        var free = new DashboardView();
        free.Load(Report(At("x", 0, 0)));

        free.Paste(grid.CreateCopy());
        var items = free.Report!.Pages[0].Layout!.Free!.Items;
        Assert.Equal(3, items.Count);
        Assert.Equal(items[1].Y, items[2].Y); // side by side, as copied

        free.SelectAll();
        grid.Paste(free.CreateCopy());
        Assert.Equal(PageLayoutKind.Grid, grid.LayoutKind);
        Assert.Equal(5, grid.Report!.Pages[0].Visuals.Count);
    });

    [Fact]
    public void Buttons_over_the_page_keep_their_size_and_the_box_of_a_text_follows_it() => Sta.Run(() =>
    {
        var view = new DashboardView();
        view.Load(Report(At("a", 100, 100)));
        InWindow(view, () =>
        {
            view.Select(Item(view, "a"));
            view.RequestTextEdit(Item(view, "a"));
            Settle();
            Rect OnScreen(FrameworkElement e) => e.TransformToAncestor(view).TransformBounds(new Rect(e.RenderSize));
            var handle = LogicalTreeHelper.GetChildren(DashboardOverlay.For(view)).OfType<ContentControl>().First(c => c.Cursor == Cursors.SizeNESW);
            Assert.Equal(14, OnScreen(handle).Width, 3);
            var item = OnScreen(Item(view, "a"));
            Assert.InRange(OnScreen(handle).X + 7 - item.Right, -0.5, 0.5);
            Assert.InRange(OnScreen(Interaction.GetBehaviors(view).OfType<TextEditBehavior>().Single().Editor).Width / item.Width, 0.7, 1);
        });
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var below in Descendants(child)) yield return below;
        }
    }
}
