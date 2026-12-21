namespace EasyBI.Tests;

/// <summary>Pages added, renamed, moved, copied and removed.</summary>
public class ReportPagesTests
{
    private static readonly VisualDefinition Sales = new() { Id = "sales", Model = "sales" };

    private static ReportDefinition Report() => new()
    {
        Pages =
        [
            new() { Id = "a", Title = "Overview", Visuals = [Sales], Layout = new() { Bands = [new() { Items = [LayoutNode.Row(LayoutNode.Item("sales"), LayoutNode.Item())] }] } },
            new() { Id = "b", Title = "Details" },
            new() { Id = "c", Title = "Products" },
        ],
    };

    private static IEnumerable<string> Ids(ReportDefinition report) => report.Pages.Select(p => p.Id);

    [Fact]
    public void A_page_is_inserted_where_asked_or_at_the_end()
    {
        var page = new ReportPage { Id = "new" };

        Assert.Equal(["a", "new", "b", "c"], Ids(ReportPages.Insert(Report(), page, 1)));
        Assert.Equal(["a", "b", "c", "new"], Ids(ReportPages.Insert(Report(), page)));
        Assert.Equal(["a", "b", "c", "new"], Ids(ReportPages.Insert(Report(), page, 9)));
    }

    [Theory]
    [InlineData("a", 2, "b c a")]
    [InlineData("c", 0, "c a b")]
    [InlineData("b", 9, "a c b")]
    [InlineData("b", -1, "b a c")]
    [InlineData("gone", 0, "a b c")]
    public void A_page_moves_among_the_others(string page, int index, string expected) =>
        Assert.Equal(expected.Split(' '), Ids(ReportPages.Move(Report(), page, index)));

    [Fact]
    public void A_page_is_renamed_and_removed_by_its_id()
    {
        Assert.Equal(["Overview", "Sales", "Products"], ReportPages.Rename(Report(), "b", "Sales").Pages.Select(p => p.Title));
        Assert.Equal(["a", "c"], Ids(ReportPages.Remove(Report(), "b")));
    }

    [Fact]
    public void A_copy_has_its_own_ids_and_its_layout_follows_its_visuals()
    {
        var page = Report().Pages[0] with { Filters = [new("sales", new FilterSpec("Region", FilterOperator.In, ["Nord"]))] };

        var copy = ReportPages.Copy(page, "Overview (2)");

        Assert.NotEqual(page.Id, copy.Id);
        Assert.Equal("Overview (2)", copy.Title);
        var visual = Assert.Single(copy.Visuals);
        Assert.NotEqual("sales", visual.Id);
        Assert.Equal(visual with { Id = "sales" }, Sales);
        var row = copy.Layout!.Bands.Single().Items.Single();
        Assert.Equal([visual.Id, null], row.Children.Select(c => c.VisualId));
        Assert.Equal(page.Filters, copy.Filters);
        // The page copied is as it was
        Assert.Equal("sales", page.Layout!.Bands[0].Items[0].Children[0].VisualId);
    }

    [Fact]
    public void A_free_title_is_one_no_page_has()
    {
        var report = Report() with { Pages = [.. Report().Pages, new() { Title = "Page 1" }, new() { Title = "page 2" }] };

        Assert.Equal("Page 3", ReportPages.FreeTitle(report, "Page {0}"));
        Assert.Equal("Overview (2)", ReportPages.FreeTitle(report, "Overview ({0})", 2));
        Assert.Equal("Products {x} 1", ReportPages.FreeTitle(report, "Products {{x}} {0}"));
        // The titles shown, such as "Page n" for pages without one
        Assert.Equal("Page 2", ReportPages.FreeTitle(["page 1", "Page 3"], "Page {0}"));
    }
}
