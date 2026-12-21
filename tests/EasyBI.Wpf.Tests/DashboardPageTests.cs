using System.Windows;
using System.Windows.Controls;
using EasyBI.Tests;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Dashboard.Behaviors;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Tests;

/// <summary>A dashboard shows one page of its report, and keeps the others as they are.</summary>
public class DashboardPageTests
{
    private static readonly ReportFilter NorthOnly = new("sales", new("Region", FilterOperator.In, ["North"]));

    private static VisualDefinition Text(string id) => new() { Id = id, Type = VisualType.Text, Text = new TextContent { Text = id } };

    private static ReportDefinition Report() => new()
    {
        Pages =
        [
            new() { Id = "overview", Title = "Overview", Visuals = [Text("a"), Text("b")] },
            new()
            {
                Id = "details", Title = "Details", Visuals = [Text("c")], Filters = [NorthOnly],
                Layout = new() { Bands = [new() { Mode = BandMode.Wrap, Items = [new() { VisualId = "c", Width = 420 }] }] },
            },
        ],
    };

    private static string?[] Shown(DashboardView view) => [.. view.Items.Select(i => i.Visual?.Id)];

    private static DashboardItem Item(DashboardView view, string id) => view.Items.Single(i => i.Visual?.Id == id);

    [Fact]
    public void The_first_page_shows_until_another_one_is_asked_for() => Sta.Run(() =>
    {
        var view = new DashboardView { Report = Report() };
        Assert.Equal(("overview", "a b"), (view.PageId, string.Join(" ", Shown(view))));

        var changes = 0;
        view.Changed += (_, _) => changes++;
        view.PageId = "details";

        Assert.Equal(["c"], Shown(view));
        Assert.Equal(BandMode.Wrap, view.Panel.Layout.Bands[0].Mode);
        Assert.Equal(0, changes);

        view.PageId = "unknown";
        Assert.Equal(("overview", "a b"), (view.PageId, string.Join(" ", Shown(view))));
    });

    [Fact]
    public void A_page_asked_for_before_the_report_shows_with_it() => Sta.Run(() =>
    {
        var view = new DashboardView { PageId = "details" };
        Assert.Equal("details", view.PageId);

        view.Report = Report();

        Assert.Equal(("details", "c"), (view.PageId, string.Join(" ", Shown(view))));
    });

    [Fact]
    public void Changing_a_page_leaves_the_others_as_they_are() => Sta.Run(() =>
    {
        var view = new DashboardView { Report = Report() };
        view.SetVisual(Item(view, "b"), Text("b") with { Title = "changed" });
        view.PageId = "details";
        view.Remove(Item(view, "c"));
        view.PageId = "overview";

        var pages = view.Capture().Pages;
        Assert.Equal(["Overview", "Details"], pages.Select(p => p.Title));
        Assert.Equal([null, "changed"], pages[0].Visuals.Select(v => v.Title is { Length: > 0 } title ? title : null));
        Assert.Empty(pages[1].Visuals);
        Assert.Equal(NorthOnly, Assert.Single(pages[1].Filters));
        Assert.Equal(["a", "b"], Shown(view));
    });

    [Fact]
    public void Undoing_a_change_finds_its_page_among_pages_without_a_layout() => Sta.Run(() =>
    {
        var view = new DashboardView { UseDefaultBehaviors = false };
        var undo = new UndoRedoBehavior();
        Interaction.GetBehaviors(view).Add(undo);
        view.Report = new() { Pages = [.. new[] { "1", "2", "3" }.Select(id => new ReportPage { Id = id, Visuals = [Text("a" + id), Text("b" + id)] })] };
        view.PageId = "3";
        view.Remove(Item(view, "a3"));
        // Showing a page writes its layout, which is no change of it
        view.PageId = "2";
        view.PageId = "1";

        undo.Undo();
        Assert.Equal(("3", "a3 b3"), (view.PageId, string.Join(" ", Shown(view))));

        view.PageId = "2";
        undo.Redo();
        Assert.Equal(("3", "b3"), (view.PageId, string.Join(" ", Shown(view))));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_page_asked_for_during_an_edit_shows_once_it_ends(bool commit) => Sta.Run(() =>
    {
        var view = new DashboardView { Report = Report() };
        var changes = new List<DashboardChangedEventArgs>();
        view.Changed += (_, e) => changes.Add(e);

        var edit = view.BeginEdit();
        view.Remove(Item(view, "a"));
        view.PageId = "details";
        Assert.Equal(["b"], Shown(view));
        if (commit) edit.Commit();
        else edit.Cancel();

        Assert.Equal(("details", "c"), (view.PageId, string.Join(" ", Shown(view))));
        Assert.Equal(commit ? ["overview"] : [], changes.Select(c => c.PageId));
        Assert.Equal(commit ? ["b"] : ["a", "b"], view.Capture().Pages[0].Visuals.Select(v => v.Id));
    });

    [Fact]
    public void A_text_being_typed_is_kept_when_another_page_shows() => Sta.Run(() =>
    {
        var view = new DashboardView { UseDefaultBehaviors = false };
        var typing = new TextEditBehavior();
        Interaction.GetBehaviors(view).Add(typing);
        view.Report = Report();
        typing.Begin(Item(view, "a"));
        typing.Editor.Text = "typed";

        view.PageId = "details";

        Assert.Equal(("details", "c"), (view.PageId, string.Join(" ", Shown(view))));
        Assert.Equal("typed", view.Capture().Pages[0].Visuals[0].Text!.Text);
    });

    [Fact]
    public void Pages_with_the_same_id_are_all_kept() => Sta.Run(() =>
    {
        var page = new ReportPage { Id = "p", Visuals = [Text("a")] };
        var view = new DashboardView { Report = new() { Pages = [page, page with { Visuals = [Text("b")] }] } };

        Assert.Equal(["a", "b"], view.Capture().Visuals.Select(v => v.Id));
        view.PageId = view.Report!.Pages[1].Id;
        Assert.Equal(["b"], Shown(view));
    });

    [Fact]
    public void Undoing_a_change_shows_the_page_it_was_made_on() => Sta.Run(() =>
    {
        var view = new DashboardView { UseDefaultBehaviors = false };
        var undo = new UndoRedoBehavior();
        Interaction.GetBehaviors(view).Add(undo);
        view.Report = Report();
        view.Remove(Item(view, "a"));
        view.PageId = "details";

        undo.Undo();
        Assert.Equal(("overview", "a b"), (view.PageId, string.Join(" ", Shown(view))));

        view.PageId = "details";
        undo.Redo();
        Assert.Equal(("overview", "b"), (view.PageId, string.Join(" ", Shown(view))));
    });

    [Fact]
    public void The_filters_of_a_page_apply_while_it_shows_and_the_selections_stay_behind() => Sta.Run(() =>
    {
        var filters = new FilterContext();
        filters.SetFilter("sales", new("Channel", FilterOperator.In, ["Web"]));
        var view = new DashboardView { Report = Report() with { Filters = filters.Filters }, PageId = "details" };
        // The filters come after the report, inherited
        _ = new Border { Child = view };
        VisualView.SetFilterContext(view.Parent, filters);
        string Fields() => string.Join(" ", filters.FiltersFor(new VisualDefinition { Model = "sales" }).Select(f => f.Field));
        Assert.Equal("Channel Region", Fields());

        filters.Select(Charts.Of(VisualType.Bar, ["Bike"], ("Amount", [1])) with { Id = "c", Model = "sales" }, new CategorySelection(0));
        Assert.Single(filters.Selections);

        view.PageId = "overview";
        Assert.Empty(filters.Selections);
        Assert.Equal("Channel", Fields());
        // Those of the report are not those of the page
        Assert.Equal("Channel", Assert.Single(filters.SavedFilters).Filter.Field);

        // Filters the dashboard has left no longer hold those of its page
        view.PageId = "details";
        Assert.Equal("Channel Region", Fields());
        ((Border)view.Parent).Child = null;
        Assert.Equal("Channel", Fields());
    });

    [Fact]
    public void A_visual_edited_while_another_page_showed_goes_to_its_own_page() => Sta.Run(() =>
    {
        var view = new DashboardView { Report = Report() };
        var changes = new List<string>();
        view.Changed += (_, e) => changes.Add(e.PageId);
        EditVisualRequestedEventArgs? request = null;
        view.EditVisualRequested += (_, e) => (request, e.Handled) = (e, true);
        view.EditVisual(Item(view, "b"));

        view.PageId = "details";
        request!.Complete(Text("b") with { Title = "edited" });

        Assert.Equal(["c"], Shown(view));
        Assert.Equal(["overview"], changes);
        Assert.Equal("edited", view.Capture().Pages[0].Visuals.Single(v => v.Id == "b").Title);
        Assert.Equal(["a", "b"], view.Capture().Pages[0].Visuals.Select(v => v.Id));
    });

    [Fact]
    public void Undoing_while_a_text_is_typed_undoes_the_text_on_its_page() => Sta.Run(() =>
    {
        var view = new DashboardView { UseDefaultBehaviors = false };
        var (typing, history) = (new TextEditBehavior(), new UndoRedoBehavior());
        Interaction.GetBehaviors(view).Add(typing);
        Interaction.GetBehaviors(view).Add(history);
        view.Report = Report();
        view.PageId = "details";
        view.Remove(Item(view, "c"));
        view.PageId = "overview";
        typing.Begin(Item(view, "a"));
        typing.Editor.Text = "typed";

        history.Undo();

        Assert.Equal(("overview", "a"), (view.PageId, Item(view, "a").Visual!.Text!.Text));
        history.Redo();
        Assert.Equal("typed", Item(view, "a").Visual!.Text!.Text);
        history.Undo();
        history.Undo();
        Assert.Equal(("details", "c"), (view.PageId, string.Join(" ", Shown(view))));
    });

    private static string Titles(DashboardView view) => string.Join(", ", view.Report!.Pages.Select(p => p.Title));

    [Fact]
    public void A_new_page_comes_after_the_one_shown_and_shows_and_undoing_it_comes_back() => Sta.Run(() =>
    {
        var view = new DashboardView { UseDefaultBehaviors = false };
        var history = new UndoRedoBehavior();
        Interaction.GetBehaviors(view).Add(history);
        view.Report = Report();
        var changes = new List<string>();
        view.Changed += (_, e) => changes.Add(e.PageId);

        var page = view.AddPage();

        Assert.Equal(("Overview, Page 2, Details", page.Id), (Titles(view), view.PageId));
        Assert.Empty(view.Items.Where(i => i.Visual is not null));
        Assert.Equal(["overview"], changes);
        history.Undo();
        Assert.Equal(("Overview, Details", "overview"), (Titles(view), view.PageId));
        history.Redo();
        Assert.Equal(("Overview, Page 2, Details", page.Id), (Titles(view), view.PageId));
    });

    [Fact]
    public void A_new_page_takes_a_title_no_tab_shows() => Sta.Run(() =>
    {
        // Pages without a title show "Page n", n their position
        var view = new DashboardView { Report = new() { Pages = [new() { Id = "one" }, new() { Id = "two" }] } };

        // Page 1, Page 2 (new), Page 3 (moved)
        Assert.Equal("Page 2", view.AddPage().Title);
        view.PageId = "one";
        // Page 1, Page 3 (copy), Page 2, Page 4 (moved)
        Assert.Equal("Page 3", view.DuplicatePage("one")!.Title);
    });

    [Fact]
    public void A_text_being_typed_stays_on_its_page_when_pages_change() => Sta.Run(() =>
    {
        var view = new DashboardView { UseDefaultBehaviors = false };
        var (typing, history) = (new TextEditBehavior(), new UndoRedoBehavior());
        Interaction.GetBehaviors(view).Add(typing);
        Interaction.GetBehaviors(view).Add(history);
        view.Report = Report();
        typing.Begin(Item(view, "a"));
        typing.Editor.Text = "typed";

        view.DuplicatePage("overview");

        Assert.Equal(["typed", "typed"], view.Report!.Pages.Take(2).Select(p => p.Visuals[0].Text!.Text));
        history.Undo();
        Assert.Equal(("overview", "typed"), (view.PageId, Item(view, "a").Visual!.Text!.Text));
        typing.Begin(Item(view, "b"));
        typing.Editor.Text = "also typed";
        view.AddPage();
        Assert.Equal("also typed", view.Report.Pages[0].Visuals[1].Text!.Text);
    });

    [Fact]
    public void Undoing_and_redoing_a_change_of_the_pages_shows_the_page_it_left() => Sta.Run(() =>
    {
        var view = new DashboardView { UseDefaultBehaviors = false };
        var history = new UndoRedoBehavior();
        Interaction.GetBehaviors(view).Add(history);
        view.Report = Report();
        view.AddPage("Third");
        view.PageId = "details";

        // Removed while it showed: the next page shows, undone it shows again, redone the next one shows again
        view.RemovePage("details");
        Assert.Equal("Third", view.Report!.Pages.Single(p => p.Id == view.PageId).Title);
        history.Undo();
        Assert.Equal("details", view.PageId);
        history.Redo();
        Assert.Equal("Third", view.Report.Pages.Single(p => p.Id == view.PageId).Title);

        // A tab renamed or moved without showing its page: undoing stays on the page shown
        var third = view.PageId;
        view.RenamePage("overview", "Summary");
        view.MovePage("overview", 1);
        history.Undo();
        history.Undo();
        Assert.Equal(("Overview, Third", third), (Titles(view), view.PageId));
    });

    [Fact]
    public void A_copied_page_shows_its_own_visuals_after_the_page() => Sta.Run(() =>
    {
        var view = new DashboardView { Report = Report() };
        DashboardLayout.Resize(Item(view, "a"), 4, null);

        var copy = view.DuplicatePage("overview")!;

        Assert.Equal(("Overview, Overview (2), Details", copy.Id), (Titles(view), view.PageId));
        Assert.Equal(["a", "b"], view.Items.Select(i => i.Visual!.Text!.Text));
        Assert.DoesNotContain("a", Shown(view));
        Assert.Equal(4, view.Report!.Pages[1].Layout!.Bands[0].Items[0].Children[0].ColumnSpan);
        Assert.Equal("Overview (3)", view.DuplicatePage("overview")!.Title);
    });

    [Fact]
    public void A_page_is_renamed_moved_and_removed_as_one_change_each() => Sta.Run(() =>
    {
        var view = new DashboardView { Report = Report(), PageId = "details" };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        view.RenamePage("overview", "Summary");
        view.MovePage("details", 0);
        Assert.Equal(("Details, Summary", "details"), (Titles(view), view.PageId));

        view.RemovePage("details");
        Assert.Equal(("Summary", "overview"), (Titles(view), view.PageId));
        // The last page stays
        view.RemovePage("overview");
        Assert.Equal((3, "Summary"), (changes, Titles(view)));
    });

    [Fact]
    public void Removing_a_page_that_does_not_show_keeps_the_page_shown() => Sta.Run(() =>
    {
        var view = new DashboardView { Report = Report() };
        view.AddPage("Third");
        view.PageId = "overview";

        view.RemovePage("details");

        Assert.Equal(("Overview, Third", "overview"), (Titles(view), view.PageId));
    });
}
