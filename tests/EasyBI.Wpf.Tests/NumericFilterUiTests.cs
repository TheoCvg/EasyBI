using EasyBI.Tests;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Tests;

/// <summary>Number dimensions are filtered on values or compared, measures are compared, in the designer and the filter bar.</summary>
[Collection(CultureCollection.Name)]
public class NumericFilterUiTests
{
    private sealed record Sale(string Region, int Quantity, decimal Amount);

    // Counts the queries for distinct values: a measure has none
    private sealed class CountingModel(ISemanticModel inner) : ISemanticModel
    {
        public int DistinctQueries { get; private set; }

        public ModelMetadata Metadata => inner.Metadata;

        public Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default) =>
            inner.GetDataAsync(request, cancellationToken);

        public Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
        {
            DistinctQueries++;
            return inner.GetDistinctValuesAsync(request, cancellationToken);
        }
    }

    private static CountingModel Model() => new(
        SemanticModel.For(new[] { new Sale("Nord", 1, 10m), new Sale("Sud", 3, 20m) }, "sales")
            .Column(s => s.Region, "Région")
            .Column(s => s.Quantity, "Quantité", Aggregation.None)
            .Column(s => s.Amount, "CA", format: "N0"));

    private static FilterItem Filter(ISemanticModel model, string field, FilterSpec? loaded = null, Action? changed = null, Aggregation? aggregation = null) =>
        // Created on the thread pool: its values load asynchronously, which xUnit's context could starve
        Task.Run(() => new FilterItem(model.Metadata.GetField(field), model, changed ?? (() => { }),
            loaded?.Values, loaded?.Operator ?? FilterOperator.In,
            aggregation: aggregation, aggregations: AggregationCatalog.Default)).Result;

    private static void AssertSame(FilterSpec expected, FilterSpec? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal((expected.Field, expected.Operator, expected.Aggregation), (actual.Field, actual.Operator, actual.Aggregation));
        Assert.Equal(expected.Values, actual.Values);
    }

    [Fact]
    public void A_column_of_numbers_is_filtered_on_its_values_or_compared()
    {
        var changes = 0;
        var filter = Filter(Model(), "Quantity", changed: () => changes++);
        Assert.True(filter.HasConditions && filter.IsValueList && !filter.IsComparison);

        filter.Condition = filter.Conditions.Single(c => c.Value == FilterOperator.Range);
        Assert.True(filter.IsComparison && filter.ShowSecondNumber && !filter.IsValueList);
        Assert.Null(filter.ToFilterSpec()); // no number yet: no filter
        filter.Number = "1.5";
        filter.SecondNumber = "1,000";

        AssertSame(NumericFilters.Range("Quantity", 1.5, 1000), filter.ToFilterSpec());
        Assert.Equal("between 1.5 and 1,000", filter.Summary);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void An_unreadable_number_leaves_its_side_open()
    {
        var filter = Filter(Model(), "Quantity");
        filter.Condition = filter.Conditions.Single(c => c.Value == FilterOperator.GreaterThan);

        filter.Number = "abc";
        Assert.Null(filter.ToFilterSpec());

        filter.Number = "2";
        AssertSame(NumericFilters.Compare("Quantity", FilterOperator.GreaterThan, 2), filter.ToFilterSpec());
    }

    [Fact]
    public void An_aggregated_column_is_compared_and_loads_no_values()
    {
        var model = Model();
        var filter = Filter(model, "Amount", aggregation: Aggregation.Sum);
        Assert.Equal("CA (Sum)", filter.Caption);

        Assert.True(filter.IsOnGroups && !filter.IsValueList);
        Assert.Null(filter.Condition.Value); // any value
        Assert.Null(filter.ToFilterSpec());
        Assert.Equal(0, model.DistinctQueries);

        filter.Condition = filter.Conditions.Single(c => c.Value == FilterOperator.GreaterThanOrEqual);
        filter.Number = "15";

        Assert.Equal("≥ 15", filter.Summary);
        AssertSame(NumericFilters.Compare("Amount", FilterOperator.GreaterThanOrEqual, 15, Aggregation.Sum), filter.ToFilterSpec());
    }

    [Fact]
    public async Task A_filter_goes_from_the_groups_to_the_rows_with_its_comparison()
    {
        var model = Model();
        var changes = 0;
        var filter = Filter(model, "Amount", NumericFilters.Compare("Amount", FilterOperator.LessThan, 15), () => changes++, Aggregation.Sum);
        Assert.Equal(["Each row", "Sum", "Average", "Min", "Max", "Count", "Distinct count"], filter.AggregationOptions.Select(o => o.Label));

        filter.AggregationOption = filter.AggregationOptions[0];

        AssertSame(NumericFilters.Compare("Amount", FilterOperator.LessThan, 15), filter.ToFilterSpec());
        Assert.Equal((1, 0, "CA", "< 15"), (changes, model.DistinctQueries, filter.Caption, filter.Summary));
        Assert.Equal((FilterOperator?)FilterOperator.In, filter.Conditions[0].Value);

        // Its values are only read to list them
        await Task.Run(() => filter.Condition = filter.Conditions[0]);
        Assert.Equal((1, true), (model.DistinctQueries, filter.IsValueList));

        filter.AggregationOption = filter.AggregationOptions[2];
        Assert.True(filter.IsOnGroups && filter.Condition.Value is null);
        Assert.Null(filter.ToFilterSpec());
    }

    [Fact]
    public void A_column_of_texts_is_compared_once_counted()
    {
        var filter = Filter(Model(), "Region");
        Assert.False(filter.HasConditions);

        filter.AggregationOption = filter.AggregationOptions.Single(o => o.Value == Aggregation.DistinctCount);
        filter.Condition = filter.Conditions.Single(c => c.Value == FilterOperator.GreaterThan);
        filter.Number = "1000";

        AssertSame(NumericFilters.Compare("Region", FilterOperator.GreaterThan, 1000, Aggregation.DistinctCount), filter.ToFilterSpec());
        Assert.Equal(("Région (Distinct count)", "> 1,000"), (filter.Caption, filter.Summary));
    }

    [Fact]
    public void A_saved_comparison_is_shown_in_the_users_language()
    {
        using var french = TestCulture.Use("fr-FR");

        var filter = Filter(Model(), "Quantity", NumericFilters.Range("Quantity", 2.5, null));

        Assert.Equal((FilterOperator?)FilterOperator.Range, filter.Condition.Value);
        Assert.Equal(("2,5", ""), (filter.Number, filter.SecondNumber));
        Assert.Equal("≥ 2,5", filter.Summary);
    }

    [Fact]
    public void The_designer_takes_an_aggregated_column_as_filter_and_keeps_its_comparison()
    {
        var model = Model();
        var designer = new DesignerContext(EasyBIContext.Create().AddModel(model));
        var comparison = NumericFilters.Compare("Amount", FilterOperator.LessThan, 15, Aggregation.Sum);
        designer.Load(new VisualDefinition { Model = "sales", Axis = [new("Region")], Values = [new("Amount")], Filters = [comparison] });

        Assert.Equal("< 15", Assert.Single(designer.Filters).Summary);
        AssertSame(comparison, Assert.Single(designer.Visual!.Filters));
        Assert.False(designer.CanDrop(model.Metadata.GetField("Amount"), Shelf.Filters)); // already there

        designer.RemoveCommand.Execute(designer.Filters.Single());
        designer.Drop(model.Metadata.GetField("Amount"), Shelf.Filters);
        Assert.Equal(Aggregation.Sum, designer.Filters.Single().Aggregation); // as the visual would show it

        // The properties panel names what is compared
        designer.SelectedItem = designer.Filters.Single();
        var section = designer.Properties.First(s => s.Header == "CA (Sum)");
        var headers = 0;
        section.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(section.Header)) headers++; };
        designer.Filters.Single().AggregationOption = designer.Filters.Single().AggregationOptions[0];
        Assert.Equal(("CA", true), (section.Header, headers > 0));
    }
}
