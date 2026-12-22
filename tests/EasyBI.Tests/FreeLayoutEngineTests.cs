namespace EasyBI.Tests;

/// <summary>Pages where visuals are placed to the pixel.</summary>
public class FreeLayoutEngineTests
{
    private static FreeItem Item(string id, double x, double y, double width = 100, double height = 100) =>
        new() { Id = id, VisualId = id, X = x, Y = y, Width = width, Height = height };

    private static PageLayout Page(params FreeItem[] items) => new() { Free = new() { Width = 1000, Height = 600, Items = items } };

    private static string Show(PageLayout layout) => string.Join("; ", layout.Free!.Items.Select(i => $"{i.Id} {i.X:0.##},{i.Y:0.##} {i.Width:0.##}x{i.Height:0.##}"));

    private static string Tree(LayoutNode node) => (node.IsItem ? node.VisualId : $"{node.Split}({string.Join(" ", node.Children.Select(Tree))})")
        + (node.ColumnSpan is { } c ? $":{c}" : "") + (node.RowSpan is { } r ? $"/{r}" : "");

    private static string Grid(PageLayout layout) => string.Join(" | ", layout.Bands.SelectMany(b => b.Items).Select(Tree));

    [Fact]
    public void A_side_without_a_limit_leaves_the_scale_to_the_other()
    {
        var page = Page().Free!;
        Assert.Equal(0.5, FreeLayoutEngine.Scale(page, 500, double.PositiveInfinity));
        Assert.Equal(0.5, FreeLayoutEngine.Scale(page with { Display = PageDisplay.Width }, double.PositiveInfinity, 300));
        Assert.Equal(1, FreeLayoutEngine.Scale(page, double.PositiveInfinity, double.PositiveInfinity));
    }

    [Fact]
    public void Stacked_items_that_overlap_keep_their_height_in_a_grid() =>
        Assert.Equal("a/2 | b/1", Grid(FreeLayoutEngine.ToGrid(Page(Item("a", 0, 0, 400, 200), Item("b", 0, 150, 400, 200)), scale: 1)));

    [Fact]
    public void An_item_copied_alone_from_a_grid_takes_a_usual_size_where_there_is_room()
    {
        var grid = new PageLayout { Bands = [new() { Items = [LayoutNode.Row(LayoutNode.Item("a"), LayoutNode.Item("b"))] }] };

        var page = PageLayoutEngine.Insert(Page(Item("x", 0, 0, 300, 300)), PageLayoutEngine.Extract(grid, ["a"]), null);

        var pasted = page.Free!.Items[1];
        Assert.Equal(new LayoutRect(310, 10, FreeLayoutEngine.DefaultItemWidth, FreeLayoutEngine.DefaultItemHeight), pasted.Bounds);
    }

    [Fact]
    public void Items_copied_from_a_larger_page_are_pasted_smaller_rather_than_piled_up()
    {
        var page = PageLayoutEngine.Insert(Page(), Page(Item("a", 0, 0, 500, 600), Item("b", 0, 600, 500, 600)) with { Free = new() { Width = 1000, Height = 1200, Items = [Item("a", 0, 0, 500, 600), Item("b", 0, 600, 500, 600)] } }, null);

        Assert.Equal([new(0, 0, 250, 300), new(0, 300, 250, 300)], page.Free!.Items.Select(i => i.Bounds));
    }

    [Fact]
    public void A_free_page_is_saved_with_its_report()
    {
        var report = new ReportDefinition { Pages = [new() { Visuals = [new() { Id = "a" }], Layout = Page(Item("a", 10, 20.5)) with { RowHeight = 100 } }, new() { Layout = new() }] };

        var json = ReportSerializer.Serialize(report);
        var read = ReportSerializer.Deserialize(json);

        Assert.Equal((PageLayoutKind.Free, PageLayoutKind.Grid), (read.Pages[0].Layout!.Kind, read.Pages[1].Layout!.Kind));
        Assert.Equal(new LayoutRect(10, 20.5, 100, 100), read.Pages[0].Layout!.Free!.Items.Single().Bounds);
        // A grid is saved as before
        Assert.Equal(1, json.Split(["\"free\""], StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void Items_stay_in_the_page_with_a_size_that_can_be_grabbed()
    {
        var layout = PageLayoutEngine.Normalize(Page(Item("out", 950, -20), Item("huge", 0, 0, 5000, 5000), Item("tiny", 5, 5, 1, double.NaN)));

        Assert.Equal("out 900,0 100x100; huge 0,0 1000x600; tiny 5,5 24x280", Show(layout));
        Assert.Equal((1280, 100), (PageLayoutEngine.Normalize(new() { Free = new() { Width = -1, Height = 3 } }).Free!.Width, PageLayoutEngine.Normalize(new() { Free = new() { Height = 3 } }).Free!.Height));
    }

    [Fact]
    public void Placing_visuals_keeps_theirs_drops_unknown_ones_and_finds_room_for_the_others()
    {
        var placed = PageLayoutEngine.Place(Page(Item("a", 0, 0, 500, 600), Item("gone", 500, 0)), ["a", "b"]).Free!;

        Assert.Equal(["a", "b"], placed.Items.Select(i => i.VisualId));
        Assert.True(placed.Items[1].X >= 500);
        Assert.Empty(PageLayoutEngine.Place(FreeLayoutEngine.Create(), []).Free!.Items);
    }

    [Fact]
    public void On_a_full_page_new_items_do_not_hide_each_other()
    {
        var free = Page(Item("a", 0, 0, 1000, 600)).Free!;
        var places = new List<LayoutRect>();
        for (var i = 0; i < 3; i++)
        {
            places.Add(FreeLayoutEngine.FindPlace(free));
            free = free with { Items = [.. free.Items, new() { Bounds = places[^1] }] };
        }

        Assert.Equal(3, places.Distinct().Count());
    }

    [Fact]
    public void Items_move_together_and_stop_at_the_edge_of_the_page()
    {
        var layout = Page(Item("a", 10, 10), Item("b", 200, 50), Item("c", 500, 500));

        Assert.Equal("a 0,40 100x100; b 190,80 100x100; c 500,500 100x100", Show(FreeLayoutEngine.Move(layout, ["a", "b"], -50, 30)));
    }

    [Fact]
    public void An_edge_or_a_corner_resizes_within_the_page()
    {
        var free = Page().Free!;
        var bounds = new LayoutRect(100, 100, 200, 200);

        Assert.Equal(new(50, 100, 250, 230), FreeLayoutEngine.Resize(free, bounds, ItemEdges.Left | ItemEdges.Bottom, -50, 30));
        Assert.Equal(new(0, 100, 300, 200), FreeLayoutEngine.Resize(free, bounds, ItemEdges.Left, -500, 0));
        // Not turned over
        Assert.Equal(new(100, 276, 200, 24), FreeLayoutEngine.Resize(free, bounds, ItemEdges.Top, 0, 900));
    }

    [Fact]
    public void A_moved_item_snaps_to_edges_and_centers_and_says_to_which()
    {
        var free = Page().Free!;
        var other = new LayoutRect(300, 100, 100, 100);

        var snapped = FreeLayoutEngine.Snap(free, new(297, 252, 60, 40), [other], tolerance: 5);
        Assert.Equal(new(300, 252, 60, 40), snapped.Bounds);
        Assert.Equal(new SnapGuide(true, 300, 100, 292), Assert.Single(snapped.Guides));

        // The middle of the page, and nothing beyond the tolerance
        Assert.Equal(470, FreeLayoutEngine.Snap(free, new(472, 210, 60, 40), [], 5).Bounds.X);
        Assert.Empty(FreeLayoutEngine.Snap(free, new(480, 210, 60, 40), [other], 5).Guides);
        // Against the far edges
        Assert.Equal(new(900.3 - 0.3, 500, 100, 100), FreeLayoutEngine.Snap(free, new(897.7, 496.1, 100, 100), [], 5).Bounds);
    }

    [Fact]
    public void A_resized_edge_snaps_alone()
    {
        var snapped = FreeLayoutEngine.Snap(Page().Free!, new(100, 100, 197, 50), [new(300, 300, 50, 50)], 5, ItemEdges.Right);

        Assert.Equal(new(100, 100, 200, 50), snapped.Bounds);
    }

    [Fact]
    public void Items_are_aligned_with_each_other_and_one_with_the_page()
    {
        var layout = Page(Item("a", 100, 10), Item("b", 300, 200, 50, 50));

        Assert.Equal("a 250,10 100x100; b 300,200 50x50", Show(FreeLayoutEngine.Align(layout, ["a", "b"], ItemAlignment.Right)));
        Assert.Equal("a 100,80 100x100; b 300,105 50x50", Show(FreeLayoutEngine.Align(FreeLayoutEngine.Align(layout, ["a", "b"], ItemAlignment.Middle), [], ItemAlignment.Top)));
        Assert.Equal("a 450,10 100x100; b 300,200 50x50", Show(FreeLayoutEngine.Align(layout, ["a"], ItemAlignment.Center)));
    }

    [Fact]
    public void Three_items_are_spread_evenly()
    {
        var layout = Page(Item("a", 0, 0), Item("b", 110, 0, 200), Item("c", 700, 0));

        Assert.Equal("a 0,0 100x100; b 300,0 200x100; c 700,0 100x100", Show(FreeLayoutEngine.Distribute(layout, ["a", "b", "c"], SplitDirection.Row)));
        Assert.Equal(Show(layout), Show(FreeLayoutEngine.Distribute(layout, ["a", "b"], SplitDirection.Row)));
    }

    [Theory]
    [InlineData(StackingMove.ToFront, "b d a c")]
    [InlineData(StackingMove.Forward, "b a d c")]
    [InlineData(StackingMove.ToBack, "a c b d")]
    [InlineData(StackingMove.Backward, "a c b d")]
    public void Items_go_in_front_or_behind_keeping_their_order(StackingMove move, string order)
    {
        var layout = Page(Item("a", 0, 0), Item("b", 0, 0), Item("c", 0, 0), Item("d", 0, 0));

        Assert.Equal(order, string.Join(" ", FreeLayoutEngine.Stack(layout, ["a", "c"], move).Free!.Items.Select(i => i.Id)));
    }

    [Theory]
    [InlineData(PageDisplay.Page, 500, 600, 0.5)]
    [InlineData(PageDisplay.Page, 2000, 600, 1)]
    [InlineData(PageDisplay.Width, 2000, 600, 1.98)]
    [InlineData(PageDisplay.Width, 500, 600, 0.5)]
    [InlineData(PageDisplay.ActualSize, 500, 600, 1)]
    public void A_page_is_scaled_to_the_room_it_has(PageDisplay display, double width, double height, double scale)
    {
        Assert.Equal(scale, FreeLayoutEngine.Scale(Page().Free! with { Display = display }, width, height, scrollBar: 20), 6);
    }

    [Fact]
    public void A_grid_made_free_keeps_the_visuals_in_place()
    {
        var grid = new PageLayout
        {
            Bands =
            [
                new() { Items = [LayoutNode.Row(LayoutNode.Item("a"), LayoutNode.Item("b")), LayoutNode.Item()] },
                new() { Mode = BandMode.Scroll, Items = [.. Enumerable.Range(1, 6).Select(i => LayoutNode.Item("s" + i))] },
            ],
        };

        var free = FreeLayoutEngine.FromGrid(grid, new(1280, 12, 110, 14, 280)).Free!;

        Assert.Equal(new(0, 0, 633, 358), free.Items[0].Bounds);
        Assert.Equal(new(647, 0, 633, 358), free.Items[1].Bounds);
        // The band that scrolled wraps, and the empty item is gone
        Assert.Equal(8, free.Items.Count);
        Assert.All(free.Items, i => Assert.True(i.X + i.Width <= 1280 && i.Y + i.Height <= free.Height));
        Assert.Equal(PageDisplay.Width, free.Display);
    }

    [Fact]
    public void A_grid_made_free_and_back_is_the_same_grid()
    {
        var grid = PageLayoutEngine.Normalize(new PageLayout
        {
            Bands =
            [
                new()
                {
                    Items =
                    [
                        LayoutNode.Item("title") with { RowSpan = 1 },
                        LayoutNode.Row(LayoutNode.Item("a"), LayoutNode.Item("b")),
                        LayoutNode.Row(LayoutNode.Item("map") with { ColumnSpan = 8, RowSpan = 6 }, LayoutNode.Column(LayoutNode.Item("c") with { RowSpan = 2 }, LayoutNode.Item("d") with { RowSpan = 4 })),
                    ],
                },
            ],
        });

        Assert.Equal("title/1 | Row(a b) | Row(map:8/6 Column(c/2 d/4))", Grid(FreeLayoutEngine.ToGrid(FreeLayoutEngine.FromGrid(grid))));
    }

    [Fact]
    public void A_free_page_made_a_grid_loses_its_gaps_and_overlaps_but_no_visual()
    {
        // Side by side with room between, one across the end of another, and some all over each other
        var layout = Page(Item("a", 0, 0, 200, 200), Item("b", 700, 20, 200, 200), Item("c", 0, 190, 900, 150), Item("x", 0, 400), Item("y", 0, 400), Item("z", 0, 400));

        var grid = FreeLayoutEngine.ToGrid(layout);

        Assert.Equal(["a", "b", "c", "x", "y", "z"], grid.Bands.SelectMany(b => b.Items).SelectMany(i => i.Items()).Select(i => i.VisualId));
        var shown = BandArrangement.Arrange(grid.Bands[0], new(1200, 12, 110, 14, 280));
        Assert.Empty(shown.FreeSpaces);
        Assert.Equal(6, shown.Items.Count);
        Assert.All(shown.Items.Values, i => Assert.True(i.Width > 50 && i.Height > 50));
    }

    [Fact]
    public void Any_free_page_makes_a_full_grid()
    {
        var random = new Random(7);
        for (var n = 0; n < 500; n++)
        {
            var items = Enumerable.Range(0, random.Next(1, 25)).Select(i => Item("v" + i, random.Next(900), random.Next(500), random.Next(24, 600), random.Next(24, 400))).ToArray();
            var grid = FreeLayoutEngine.ToGrid(Page(items));

            Assert.Equal(items.Select(i => i.VisualId).OrderBy(i => i), grid.Bands.SelectMany(b => b.Items).SelectMany(i => i.Items()).Select(i => i.VisualId).OrderBy(i => i));
            var shown = BandArrangement.Arrange(grid.Bands[0], new(1200, 12, 110, 14, 280));
            Assert.Empty(shown.FreeSpaces);
            Assert.True(shown.Items.Values.All(i => i.Width > 10 && i.Height > 10), Grid(grid));
        }
    }

    [Fact]
    public void Copied_items_are_pasted_beside_the_originals_and_between_kinds_of_pages()
    {
        var page = Page(Item("a", 10, 10), Item("b", 150, 10));
        var copied = PageLayoutEngine.Extract(page, ["a", "b"]);
        copied = copied with { Free = copied.Free! with { Items = [.. copied.Free.Items.Select(i => i with { Id = i.Id + "2", VisualId = i.VisualId + "2" })] } };

        Assert.Equal("a 10,10 100x100; b 150,10 100x100; a2 30,30 100x100; b2 170,30 100x100", Show(PageLayoutEngine.Insert(page, copied, "a")));
        // On another page, at the same place
        Assert.Equal("a2 10,10 100x100; b2 150,10 100x100", Show(PageLayoutEngine.Insert(Page(), copied, null)));

        var grid = PageLayoutEngine.Place(null, ["g"]);
        Assert.Equal("g | Row(a2 b2)/1", Grid(PageLayoutEngine.Insert(grid, copied, "g")).Replace("a2/1 b2/1)", "a2 b2)/1"));
        Assert.Equal(["a", "b", "g"], PageLayoutEngine.Insert(page, grid, null).Free!.Items.Select(i => i.VisualId));
    }

    [Fact]
    public void The_copy_of_a_free_page_places_its_own_visuals()
    {
        var page = new ReportPage { Visuals = [new() { Id = "a" }], Layout = Page(Item("a", 10, 20)) };

        var copy = ReportPages.Copy(page, "Copy");

        var item = Assert.Single(copy.Layout!.Free!.Items);
        Assert.Equal(copy.Visuals[0].Id, item.VisualId);
        Assert.NotEqual("a", item.VisualId);
        Assert.Equal((10, 20), (item.X, item.Y));
    }
}
