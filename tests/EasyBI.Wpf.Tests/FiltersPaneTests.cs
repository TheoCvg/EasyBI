using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Editor;

namespace EasyBI.Wpf.Tests;

/// <summary>The filters of the pane: added from a menu, on the first values, cleared, searched.</summary>
public class FiltersPaneTests
{
    private sealed record Sale(string Region, DateTime Date, double Amount, double Cost);

    private static readonly Sale[] Sales = [new("North", new(2024, 1, 1), 3, 1), new("South", new(2025, 1, 1), 2, 5), new("East", new(2025, 2, 1), 1, 9)];

    private static DesignerContext Designer(params FilterSpec[] filters)
    {
        var designer = new DesignerContext(EasyBIContext.Create().AddModel(SemanticModel.For(Sales, "sales")
            .Column(s => s.Region, "Region").Column(s => s.Date, "Date").Column(s => s.Amount, "Amount").Column(s => s.Cost, "Cost")));
        designer.Load(new VisualDefinition { Model = "sales", Axis = [new("Region")], Values = [new("Amount")], Filters = filters });
        return designer;
    }

    private static MenuItem[] Items(DesignerContext designer) => [.. designer.FilterMenu().Items.Cast<MenuItem>()];

    [Fact]
    public void The_menu_adds_a_filter_on_a_field_that_has_none() => Sta.Run(() =>
    {
        var designer = Designer();
        Assert.Equal(["Region", "Date", "Amount", "Cost"], Items(designer).Select(i => i.Header));

        Items(designer).Single(i => (string)i.Header == "Region").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        var filter = Assert.Single(designer.Filters);
        Assert.Equal(("Region", true), (filter.Field.Name, filter.IsExpanded));
        Assert.DoesNotContain(Items(designer), i => (string)i.Header == "Region");
    });

    [Fact]
    public void A_column_is_filtered_on_its_first_or_last_values_by_a_measure()
    {
        var designer = Designer();
        designer.Drop(designer.Fields.Single(f => f.Name == "Region"), Shelf.Filters);
        var filter = designer.Filters.Single();
        filter.Kind = filter.Kinds.Single(k => k.Value == FilterOperator.Top);

        // By the value of the visual, first
        Assert.True(filter is { IsRanking: true, IsValueList: false, HasConditions: false });
        Assert.Equal((FilterOperator.Top, "10", new MeasureRef("Amount")), (designer.Visual!.Filters[0].Operator, designer.Visual.Filters[0].Values[0], designer.Visual.Filters[0].By));

        filter.Kind = filter.Kinds.Single(k => k.Value == FilterOperator.Bottom);
        filter.RankCount = 2;
        filter.RankBy = filter.Rankings.Single(r => r.Value.Measure == "Cost");
        Assert.Equal("Last 2 by Cost", filter.Summary);

        // Loaded again, with an aggregation that the list does not offer
        designer.Load(designer.Visual! with { Filters = [TopFilters.Top("Region", 3, new("Cost", Aggregation.Average))] });
        filter = designer.Filters.Single();
        Assert.Equal((3, new MeasureRef("Cost", Aggregation.Average)), (filter.RankCount, filter.RankBy!.Value));

        // Back to its values: every one is kept
        filter.Kind = filter.Kinds[0];
        Assert.True(filter.IsValueList);
        Assert.Empty(designer.Visual!.Filters);
    }

    [Fact]
    public void A_number_and_a_date_can_be_ranked_too()
    {
        foreach (var name in new[] { "Cost", "Date" })
        {
            var designer = Designer();
            designer.Drop(designer.Fields.Single(f => f.Name == name), Shelf.Filters);
            var filter = designer.Filters.Single();
            filter.Kind = filter.Kinds[1];
            Assert.True(filter is { IsPeriod: false, IsOnGroups: false, IsComparison: false, HasAggregationOptions: false });
            Assert.Equal(FilterOperator.Top, designer.Visual!.Filters.Single().Operator);
        }
    }

    [Fact]
    public void The_filters_of_a_page_are_not_ranked()
    {
        var designer = Designer();
        var list = new FilterList(FilterLevel.Page) { Context = designer.Context, FilterContext = new FilterContext() };

        Assert.False(list.Add("sales", "Region")!.Filter.HasKinds);
        // A date has its relative periods there as in a visual
        var date = list.Add("sales", "Date")!.Filter;
        Assert.Equal(new FilterOperator?[] { null, FilterOperator.Between, FilterOperator.Current, FilterOperator.Last, FilterOperator.Previous }, date.PeriodKinds.Select(k => k.Value));
    }

    [Fact]
    public void A_filter_is_cleared_in_one_change_and_stays_in_the_list()
    {
        FilterSpec[] all =
        [
            new("Region", FilterOperator.In, ["North"]),
            PeriodFilters.Relative("Date", FilterOperator.Last, DateGrain.Month, 3),
            NumericFilters.Range("Amount", 1, 2),
        ];
        foreach (var spec in all)
        {
            var designer = Designer(spec);
            var filter = designer.Filters.Single();
            Assert.True(filter.CanClear);

            designer.ClearFilterCommand.Execute(filter);

            Assert.False(filter.CanClear);
            Assert.Empty(designer.Visual!.Filters);
            Assert.Same(filter, Assert.Single(designer.Filters));
            designer.Undo();
            Assert.Equal(spec.Operator, Assert.Single(designer.Visual!.Filters).Operator);
        }
    }

    [Fact]
    public void A_search_shows_the_matching_filters_of_every_level() => Sta.Run(() =>
    {
        var designer = Designer(new("Region", FilterOperator.In, ["North"]), PeriodFilters.Relative("Date", FilterOperator.Last, DateGrain.Month, 3));
        var filters = new FilterContext();
        filters.SetPageFilter("sales", new("Region", FilterOperator.In, ["South"]));
        var pane = new FiltersPane { State = designer, FilterContext = filters };
        var onPage = pane.PageFilters.Slicers.Single().Filter;

        pane.Search = "region";
        Assert.Equal([true, false], designer.Filters.Select(f => f.IsFound));
        Assert.True(onPage.IsFound);

        // Also by what they keep
        pane.Search = "south";
        Assert.Equal([false, false], designer.Filters.Select(f => f.IsFound));
        Assert.True(onPage.IsFound);

        // One just added has to be filled in
        designer.Drop(designer.Fields.Single(f => f.Name == "Cost"), Shelf.Filters);
        Assert.True(designer.Filters.Last().IsFound);

        pane.Search = "";
        Assert.All(designer.Filters, f => Assert.True(f.IsFound));
    });

    [Fact]
    public void A_ranking_goes_with_the_measure_that_ranks()
    {
        var designer = Designer();
        designer.Context.Measures.Set(new() { Name = "calc_x", Caption = "X", Model = "sales", Formula = "[Amount] * 2" });
        var ranked = designer.Visual! with { Filters = [TopFilters.Top("Region", 1, new("calc_x"))] };
        designer.Load(ranked);

        designer.Context.Measures.Remove("calc_x");

        Assert.Empty(designer.Visual!.Filters);
        // Loaded afterwards too
        designer.Load(ranked);
        Assert.Empty(designer.Visual!.Filters);
    }

    [Fact]
    public void The_measures_that_rank_follow_the_visual_and_the_report()
    {
        var designer = Designer(new FilterSpec("Region", FilterOperator.In, ["North"]));
        var filter = designer.Filters.Single();

        designer.Drop(designer.Fields.Single(f => f.Name == "Date"), Shelf.Values);
        Assert.Contains(designer.Filters.Single().Rankings, r => r.Value.Measure == "Date");

        designer.Context.Measures.Set(new() { Name = "calc_x", Caption = "X", Model = "sales", Formula = "[Amount] * 2" });
        filter = designer.Filters.Single();
        filter.Kind = filter.Kinds[1];
        filter.RankBy = filter.Rankings.Single(r => r.Value.Measure == "calc_x");
        designer.Context.Measures.Set(new() { Name = "calc_x", Caption = "Double", Model = "sales", Formula = "[Amount] * 2" });
        Assert.Equal("First 10 by Double", designer.Filters.Single().Summary);
    }

    [Fact]
    public async Task Missing_and_empty_values_are_told_apart()
    {
        var model = SemanticModel.For(new[] { new { Region = (string?)null }, new { Region = (string?)"" }, new { Region = (string?)"North" } }, "m").Column(r => r.Region, "Region");
        var filter = new FilterItem(model.Metadata.GetField("Region"), model, () => { }, ["North"]);
        for (var i = 0; filter.IsLoading && i < 500; i++) await Task.Delay(10);

        Assert.Equal(3, filter.Values.Count);
        Assert.Equal("North", filter.Summary);
    }

    [Fact]
    public void A_search_follows_what_the_filters_keep_but_for_the_one_being_edited() => Sta.Run(() =>
    {
        var designer = Designer(TopFilters.Top("Region", 2, new("Amount")));
        var filter = designer.Filters.Single();
        var pane = new FiltersPane { State = designer, Search = "cost" };
        Assert.False(filter.IsFound);

        filter.RankBy = filter.Rankings.Single(r => r.Value.Measure == "Cost");
        Assert.True(filter.IsFound);

        filter.IsExpanded = true;
        filter.RankBy = filter.Rankings.Single(r => r.Value.Measure == "Amount");
        Assert.True(filter.IsFound);
        GC.KeepAlive(pane);
    });

    [Fact]
    public void The_pane_shows_the_editor_of_a_ranking() => Sta.Run(() =>
    {
        var designer = Designer(TopFilters.Top("Region", 2, new("Amount")));
        designer.Filters.Single().IsExpanded = true;
        var window = new Window { Content = new FiltersPane { State = designer }, Width = 300, Height = 600, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            var editor = Descendants(window).OfType<FilterEditor>().Single();
            bool IsVisible(string slot) => Descendants(editor).OfType<SlotHost>().Single(h => h.Slot == slot).IsVisible;
            Assert.True(IsVisible(FilterEditorSlots.Ranking));
            Assert.False(IsVisible(FilterEditorSlots.Values));
        }
        finally
        {
            window.Close();
        }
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
