using EasyBI.Wpf.Dashboard;
using EasyBI.Sample.Navigation;

namespace EasyBI.Wpf.Tests;

/// <summary>The sample's navigation from report to report, built on the public API (see the tutorial).</summary>
public class DashboardNavigationTests
{
    private sealed record Sale(string Region, string Channel, decimal Amount, decimal Cost);

    private static QueryableSemanticModel<Sale> Model() =>
        SemanticModel.For(new[] { new Sale("Nord", "Web", 1m, 1m) }, "sales")
            .Column(s => s.Region, "Région")
            .Column(s => s.Channel, "Canal")
            .Column(s => s.Amount, "CA")
            .Column(s => s.Cost, "Coûts");

    private static readonly VisualDefinition ByRegion = new()
    {
        Id = "regions",
        Model = "sales",
        Type = VisualType.Bar,
        Axis = [new("Region")],
        Legend = new("Channel"),
        Values = [new("Amount")],
        Filters = [new("Amount", FilterOperator.GreaterThan, ["0"])],
    };

    private static ReportDefinition Report(string title, params ReportFilter[] filters) => new()
    {
        Title = title,
        Pages = [new() { Visuals = [ByRegion with { Id = title }] }],
        Filters = filters,
        Variables = [new ReportVariable { Name = "N", Model = "sales", Formula = "3" }],
    };

    private static readonly ReportFilter WebOnly = new("sales", new("Channel", FilterOperator.In, ["Web"]));

    private static InteractionContext NorthWeb(IReadOnlyDictionary<string, string?>? parameters = null) => new(ByRegion)
    {
        Element = new SelectedElement([new("Region"), new("Channel")], ["Nord", "Web"]),
        Filters = [NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 0, Aggregation.Sum), new("Quantity", FilterOperator.GreaterThan, ["0"]), new("Region", FilterOperator.In, ["Nord", "Sud"])],
        Parameters = parameters ?? new Dictionary<string, string?> { ["N"] = "7" },
    };

    [Fact]
    public void A_link_brings_the_columns_of_the_element_and_of_the_page_and_the_parameters()
    {
        var link = new ReportLink("target", "Target") { Fields = new Dictionary<string, string> { ["Channel"] = "Canal" } };

        var arguments = link.ArgumentsFor(NorthWeb());

        // The filter on the visual's totals stays behind, the one on a column the target does not have only when its model is
        // known; the element's region wins
        Assert.Equal(["Quantity", "Region", "Canal"], arguments.Filters.Select(f => f.Filter.Field));
        Assert.Equal(["Nord"], arguments.Filters[1].Filter.Values);
        Assert.Equal("7", arguments.Parameters["N"]);

        var known = link.ArgumentsFor(NorthWeb(), Model().Metadata);
        Assert.Equal(["Region"], known.Filters.Select(f => f.Filter.Field));
    }

    private static FilterSpec Is(string field, string value) => new(field, FilterOperator.In, [value]);

    [Fact]
    public void Selections_over_several_fields_in_two_visuals_both_reach_the_target()
    {
        // Ctrl+click selections in two other visuals: each an AnyOf, on no field, which a filter bar would replace
        var first = FilterSpec.AnyOf([[Is("Region", "Nord"), Is("Channel", "Web")], [Is("Region", "Sud"), Is("Channel", "Store")]]);
        var second = FilterSpec.AnyOf([[Is("Region", "Nord")], [Is("Region", "Est")]]);
        var interaction = NorthWeb() with { Element = null, Filters = [first, second] };

        var filters = new ReportLink("target", "Target").ArgumentsFor(interaction, Model().Metadata).Filters;

        // One AnyOf requiring both: an alternative per pair of alternatives
        var anyOf = Assert.Single(filters).Filter;
        Assert.Equal(FilterOperator.AnyOf, anyOf.Operator);
        Assert.Equal(
            ["Region=Nord Channel=Web Region=Nord", "Region=Nord Channel=Web Region=Est", "Region=Sud Channel=Store Region=Nord", "Region=Sud Channel=Store Region=Est"],
            anyOf.Alternatives!.Select(g => string.Join(" ", g.Select(f => $"{f.Field}={f.Values[0]}"))));
    }

    [Fact]
    public void A_broader_filter_of_the_page_does_not_replace_that_of_the_visual_on_the_same_field()
    {
        // The visual shows Nord only: its own filter and the page's, on the same field, both apply
        var interaction = NorthWeb() with
        {
            Element = null,
            Filters = [new("Region", FilterOperator.NotIn, ["Sud"]), new("Region", FilterOperator.In, ["Nord", "Sud"]), Is("Channel", "Web")],
        };

        var filters = new ReportLink("target", "Target").ArgumentsFor(interaction, Model().Metadata).Filters.Select(f => f.Filter).ToArray();

        Assert.Equal(["Channel", ""], filters.Select(f => f.Field));
        Assert.Equal([FilterOperator.NotIn, FilterOperator.In], Assert.Single(filters[1].Alternatives!).Select(f => f.Operator));
    }

    [Fact]
    public void Parameters_renamed_alike_give_the_last_value_rather_than_an_error()
    {
        var link = new ReportLink("target", "Target") { Parameters = new Dictionary<string, string> { ["A"] = "N", ["B"] = "N" } };

        var arguments = link.ArgumentsFor(NorthWeb(new Dictionary<string, string?> { ["A"] = "1", ["B"] = "2" }));

        Assert.Equal("2", Assert.Single(arguments.Parameters).Value);
    }

    [Fact]
    public void A_link_is_offered_on_the_visuals_of_its_model_and_on_an_element_when_it_requires_one()
    {
        var link = new ReportLink("target", "Target") { Model = "sales", RequiresElement = true };

        bool Offered(ReportLink link, CommandPlace place) =>
            new EditorConfiguration { Commands = [link.Command] }.CommandsFor(place, NorthWeb().Visual, isReading: true).Any();

        Assert.True(Offered(link, CommandPlace.Element));
        Assert.False(Offered(link, CommandPlace.Visual));
        Assert.True(Offered(link with { RequiresElement = false }, CommandPlace.Visual));
        Assert.False(Offered(link with { Model = "other" }, CommandPlace.Element));
    }

    [Fact]
    public void Following_a_link_imposes_the_data_pointed_at_and_going_back_restores_the_report_as_left() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create().AddModel(Model());
        var dashboard = new DashboardView { Context = context };
        var filters = new FilterContext();
        var reports = new Dictionary<string, ReportDefinition> { ["start"] = Report("Start"), ["target"] = Report("Target", WebOnly) };
        var navigation = new DashboardNavigation(dashboard, filters, id => reports.TryGetValue(id, out var report) ? report : null);
        var navigated = 0;
        navigation.Navigated += (_, _) => navigated++;

        Assert.True(navigation.Start("start"));
        filters.SetFilter("sales", new("Region", FilterOperator.In, ["Est"]));
        context.Variables.SetValue("N", "5");

        Assert.False(navigation.Follow(new ReportLink("unknown", "?"), NorthWeb()));
        Assert.True(navigation.Follow(new ReportLink("target", "Target"), NorthWeb()));

        Assert.Equal(["Start", "Target"], navigation.History.Path.Select(e => e.Caption));
        Assert.Equal("Target", dashboard.Capture().Visuals[0].Id);
        Assert.Equal(["Nord"], filters.Filters.Single(f => f.Filter.Field == "Region").Filter.Values);
        Assert.Equal([WebOnly], filters.SavedFilters);
        Assert.Equal("7", context.Variables.Find("N")!.Value);
        Assert.Null(Assert.Single(dashboard.Capture().Variables).Value);

        Assert.True(navigation.GoBack());

        Assert.Equal(["Start"], navigation.History.Path.Select(e => e.Caption));
        Assert.Equal("Start", dashboard.Capture().Visuals[0].Id);
        Assert.Equal(["Est"], Assert.Single(filters.Filters).Filter.Values);
        Assert.Equal("5", context.Variables.Find("N")!.Value);
        Assert.False(navigation.GoBack());
        Assert.Equal(3, navigated);
    });

    [Fact]
    public void Going_back_shows_the_page_the_user_left() => Sta.Run(() =>
    {
        var dashboard = new DashboardView { Context = EasyBIContext.Create().AddModel(Model()) };
        ReportDefinition TwoPages(string id) => new() { Title = id, Pages = [new() { Id = "first" }, new() { Id = "second" }] };
        var navigation = new DashboardNavigation(dashboard, new FilterContext(), TwoPages);
        navigation.Start("a");
        dashboard.PageId = "second";

        navigation.Follow(new ReportLink("b", "B"), NorthWeb());
        Assert.Equal("first", dashboard.PageId);

        navigation.GoBack();
        Assert.Equal("second", dashboard.PageId);
    });

    [Fact]
    public void Going_back_several_steps_restores_that_report_with_what_it_had_received() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create().AddModel(Model());
        var dashboard = new DashboardView { Context = context };
        var filters = new FilterContext();
        var navigation = new DashboardNavigation(dashboard, filters, id => Report(id));
        navigation.Start("a");
        navigation.Follow(new ReportLink("b", "B"), NorthWeb());
        navigation.Follow(new ReportLink("c", "C"), NorthWeb() with { Element = null, Filters = [] });

        Assert.True(navigation.GoBack(1));

        Assert.Equal(["a", "b"], navigation.History.Path.Select(e => e.ReportId));
        Assert.Equal(["Nord"], filters.Filters.Single(f => f.Filter.Field == "Region").Filter.Values);
        Assert.True(filters.IsImposed("sales", "Region"));
    });

    [Fact]
    public void Going_back_keeps_what_the_user_changed_in_the_values_received() => Sta.Run(() =>
    {
        var context = EasyBIContext.Create().AddModel(Model());
        var dashboard = new DashboardView { Context = context };
        var filters = new FilterContext();
        var navigation = new DashboardNavigation(dashboard, filters, id => Report(id));
        navigation.Start("a");
        navigation.Follow(new ReportLink("b", "B"), NorthWeb());
        // In b, the user changes the region received and the parameter received, keeps the channel received
        filters.SetFilter("sales", Is("Region", "Sud"));
        context.Variables.SetValue("N", "9");
        navigation.Follow(new ReportLink("c", "C"), NorthWeb() with { Element = null, Filters = [] });

        Assert.True(navigation.GoBack());

        Assert.Equal(["Sud"], filters.Filters.Single(f => f.Filter.Field == "Region").Filter.Values);
        Assert.False(filters.IsImposed("sales", "Region"));
        Assert.True(filters.IsImposed("sales", "Channel"));
        Assert.Equal("9", context.Variables.Find("N")!.Value);
        Assert.False(context.Variables.IsImposed("N"));
    });

    [Fact]
    public void The_path_shows_the_id_of_a_report_without_a_title_of_its_own() => Sta.Run(() =>
    {
        var navigation = new DashboardNavigation(new DashboardView(), new FilterContext(), _ => new ReportDefinition());

        navigation.Start("home");

        Assert.Equal("home", Assert.Single(navigation.History.Path).Caption);
    });

    [Fact]
    public void The_menu_of_a_visual_offers_the_links_that_apply_and_follows_the_one_picked() => Sta.Run(() =>
    {
        // The context comes after the navigation, as through a binding
        var dashboard = new DashboardView();
        var navigation = new DashboardNavigation(dashboard, new FilterContext(), id => Report(id));
        var context = EasyBIContext.Create().AddModel(Model());
        dashboard.Context = context;
        navigation.Links.Add(new ReportLink("details", "Details") { Model = "sales" });
        navigation.Links.Add(new ReportLink("elsewhere", "Elsewhere") { Model = "other" });
        context.Editor = new() { Commands = [.. navigation.Commands] };
        navigation.Start("start");
        // The dashboard's panel is part of its template: shown away from the screen
        var window = new System.Windows.Window { Content = dashboard, Width = 400, Height = 300, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            var inside = new VisualView { Context = context, Definition = ByRegion };
            dashboard.Panel.Children.Add(inside);
            var menu = context.MenuForTests(inside);

            var goTo = Assert.IsType<System.Windows.Controls.MenuItem>(Assert.Single(menu!.Items));
            Assert.Equal("Details", Assert.IsType<System.Windows.Controls.TextBlock>(goTo.Header).Text);
            goTo.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            Assert.Equal(["start", "details"], navigation.History.Path.Select(p => p.ReportId));

            // Disposed, it no longer listens to the context
            navigation.Dispose();
            goTo.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            Assert.Equal(2, navigation.History.Path.Count);
        }
        finally
        {
            window.Close();
        }
    });
}

internal static class MenuTestExtensions
{
    // The menu a right click on the whole visual would open
    public static System.Windows.Controls.ContextMenu? MenuForTests(this EasyBIContext context, VisualView view) =>
        context.MenuFor(view, view.InteractionFor(null)!);
}
