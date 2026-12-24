namespace EasyBI.Tests;

public class ReadingFiltersTests
{
    private static ReportFilter Filter(string field, params string?[] values) => new("Sales", new(field, FilterOperator.In, values));

    private static string Show(IEnumerable<ReportFilter> filters) => string.Join("; ", filters.Select(f => $"{f.Filter.Field}={string.Join(",", f.Filter.Values)}"));

    private static FilterSpec Spec(string field, params string?[] values) => new(field, FilterOperator.In, values);

    private static FilterContext Reading(ReportPage? page, params ReportFilter[] filters)
    {
        var context = new FilterContext();
        context.LoadPage(page);
        context.Load(filters);
        context.StartReading();
        return context;
    }

    [Fact]
    public void What_a_reader_filters_applies_but_is_not_saved()
    {
        var page = new ReportPage { Filters = [Filter("City", "Lille")] };
        var context = Reading(page, Filter("Region", "North"));
        Assert.False(context.CanReset);

        context.SetFilter("Sales", Spec("Region", "South"));
        context.SetPageFilter("Sales", Spec("City", "Nice"));

        Assert.Equal("Region=South", Show(context.Filters));
        Assert.Equal("City=Nice", Show(context.PageFilters));
        Assert.Equal("Region=North", Show(context.SavedFilters));
        Assert.Equal("City=Lille", Show(context.OpenedPageFilters));
        Assert.True(context.CanReset);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_locked_or_hidden_filter_refuses_the_changes_of_a_reader(bool isLocked, bool isHidden)
    {
        var region = Filter("Region", "North") with { IsLocked = isLocked, IsHidden = isHidden };
        var city = Filter("City", "Lille") with { IsLocked = isLocked, IsHidden = isHidden };
        var context = Reading(new ReportPage { Filters = [city] }, region);

        context.SetFilter("Sales", Spec("Region", "South"));
        context.SetFilter(Filter("Region", "South"));
        context.RemoveFilter("Sales", "Region");
        context.SetFilter("Sales", new("Region", FilterOperator.NotIn, []));
        context.SetPageFilter("Sales", Spec("City", "Nice"));
        context.RemovePageFilter("Sales", "City");

        Assert.Equal([region], context.Filters);
        Assert.Equal([city], context.PageFilters);

        // Whoever edits the report changes it, and it stays as readers get it
        context.StopReading();
        context.SetFilter("Sales", Spec("Region", "South"));
        context.SetPageFilter("Sales", Spec("City", "Nice"));
        Assert.Equal("Region=South", Show(context.Filters));
        Assert.Equal((isLocked, isHidden), (context.Filters[0].IsLocked, context.Filters[0].IsHidden));
        Assert.Equal((isLocked, isHidden), (context.PageFilters[0].IsLocked, context.PageFilters[0].IsHidden));
    }

    [Fact]
    public void A_reader_finds_their_filters_back_on_each_page_until_they_reset_them()
    {
        var one = new ReportPage { Id = "1", Filters = [Filter("City", "Lille")] };
        var two = new ReportPage { Id = "2", Filters = [Filter("City", "Paris")] };
        var context = Reading(one, Filter("Region", "North"));

        context.SetPageFilter("Sales", Spec("City", "Nice"));
        context.LoadPage(two);
        Assert.Equal("City=Paris", Show(context.PageFilters));
        context.LoadPage(one);
        Assert.Equal("City=Nice", Show(context.PageFilters));

        context.LoadPage(two);
        context.RemoveFilter("Sales", "Region");
        context.Reset();
        Assert.Equal("Region=North", Show(context.Filters));
        Assert.False(context.CanReset);
        context.LoadPage(one);
        Assert.Equal("City=Lille", Show(context.PageFilters));
    }

    [Fact]
    public void Editing_again_brings_back_the_filters_of_the_report()
    {
        var context = Reading(new ReportPage { Filters = [Filter("City", "Lille")] }, Filter("Region", "North"));
        context.SetFilter("Sales", Spec("Region", "South"));
        context.SetPageFilter("Sales", Spec("City", "Nice"));

        context.StopReading();

        Assert.False(context.IsReading);
        Assert.Equal("Region=North", Show(context.SavedFilters));
        Assert.Equal("City=Lille", Show(context.PageFilters));
    }

    [Fact]
    public void Imposed_filters_stay_when_a_reader_resets()
    {
        var context = Reading(null, Filter("Region", "North"));
        context.Impose([Filter("Region", "East")]);
        Assert.False(context.CanReset);
        context.SetFilter("Sales", Spec("City", "Nice"));

        context.Reset();
        Assert.Equal("Region=East", Show(context.Filters));
        Assert.Equal("Region=North", Show(context.SavedFilters));
        context.StopReading();
        context.ClearImposed();
        Assert.Equal("Region=North", Show(context.Filters));
    }

    [Fact]
    public void A_report_opened_while_reading_replaces_what_the_reader_filtered()
    {
        var page = new ReportPage { Id = "1", Filters = [Filter("City", "Lille")] };
        var context = Reading(page, Filter("Region", "North"));
        context.SetPageFilter("Sales", Spec("City", "Nice"));

        context.LoadPage(page with { Filters = [Filter("City", "Paris")] });
        context.Load([Filter("Region", "West")]);

        Assert.True(context.IsReading);
        Assert.Equal("City=Paris", Show(context.PageFilters));
        Assert.Equal("Region=West", Show(context.SavedFilters));
        Assert.False(context.CanReset);
    }

    [Fact]
    public void Locks_are_saved_with_the_report_only_when_set()
    {
        var report = new ReportDefinition { Filters = [Filter("Region", "North") with { IsLocked = true }, Filter("City", "Lille")] };
        var json = ReportSerializer.Serialize(report);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "isLocked").Cast<object>());
        Assert.DoesNotContain("isHidden", json);
        Assert.True(ReportSerializer.Deserialize(json).Filters[0].IsLocked);
    }

    [Fact]
    public void The_current_period_is_a_filter_though_it_has_no_value()
    {
        var filters = new FilterContext();
        filters.LoadPage(new ReportPage { Id = "one" });
        foreach (var @operator in new[] { FilterOperator.Previous, FilterOperator.Current })
        {
            filters.SetFilter("sales", PeriodFilters.Relative("Day", @operator, DateGrain.Month));
            filters.SetPageFilter("sales", PeriodFilters.Relative("Day", @operator, DateGrain.Month));
            Assert.Equal([@operator, @operator], filters.FiltersOn("sales").Select(f => f.Operator));
        }
    }

    [Fact]
    public void An_empty_filter_has_its_place_in_the_report_and_not_in_the_queries()
    {
        var filters = new FilterContext();
        filters.LoadPage(new ReportPage { Id = "one" });
        filters.SetFilter(ReportFilter.Empty("sales", "Region") with { IsLocked = true });
        filters.SetPageFilter(ReportFilter.Empty("sales", "Channel"));

        Assert.True(Assert.Single(filters.SavedFilters) is { IsEmpty: true, IsLocked: true });
        Assert.True(Assert.Single(filters.PageFilters).IsEmpty);
        Assert.Empty(filters.FiltersOn("sales"));

        filters.SetFilter("sales", new("Region", FilterOperator.NotIn, []));
        Assert.Empty(filters.Filters);
    }
}
