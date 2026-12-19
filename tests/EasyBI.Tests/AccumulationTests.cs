namespace EasyBI.Tests;

/// <summary>Values since the start of a period are those of all its rows together, whatever the measure.</summary>
[Collection(CultureCollection.Name)]
public class AccumulationTests
{
    private sealed record Sale(DateTime Date, string Region, string? Customer, int Cents, decimal? Amount, double Cost);

    // Months with different numbers of sales: the average of their averages is not the one of the year
    private static readonly Sale[] Sales =
    [
        new(new(2023, 1, 9), "Nord", "Ada", 100, 10m, 5),
        new(new(2023, 2, 9), "Nord", "Bob", 100, 50m, 10),
        new(new(2024, 1, 5), "Nord", "Ada", 100, 100m, 50),
        new(new(2024, 1, 6), "Nord", "Bob", 100, 200m, 50),
        new(new(2024, 1, 7), "Sud", "Cid", 100, 300m, 90),
        new(new(2024, 2, 5), "Nord", "Ada", 100, 40m, 10),
        new(new(2024, 2, 6), "Sud", null, 100, null, 0),
        new(new(2024, 3, 5), "Sud", "Ada", 100, 900m, 300),
    ];

    private static readonly AggregationCatalog Catalog = new AggregationCatalog().Add(new("acme.range", "Range", values => values.Max() - values.Min()));

    private static QueryableSemanticModel<Sale> Model(Sale[]? sales = null)
    {
        var model = SemanticModel.For(sales ?? Sales, "sales")
            .Count("Sales")
            .Ratio(s => s.Cost, s => s.Amount, "Cost rate", "CostRate")
            .Measure(g => g.Where(s => s.Region == "Nord").Select(s => s.Cost).DefaultIfEmpty().Max(), "North cost", "NorthCost")
            .Measure(g => g.Average(s => s.Cost) * g.Count(s => s.Region == "Sud"), "Mixed", "Mixed")
            .Measure("IF(COUNT() > 3; AVERAGE([Amount]; [Region] = \"Nord\"); 0)", "Formula", "Formula");
        model.Aggregations = Catalog;
        return model;
    }

    private static MeasureRef Ytd(string measure, Aggregation? aggregation = null, string? period = null) =>
        new(measure, aggregation) { Time = new() { Accumulation = TimeIds.YearToDate, Period = period } };

    private static readonly FieldRef Month = new("Date", DateGrain.Month);

    private static double? Num(object? value) => value is null ? null : Convert.ToDouble(value);

    public static TheoryData<string, string?, Func<IEnumerable<object>, double?>> Measures() => new()
    {
        { "Amount", null, rows => Of(rows).Sum(s => (double?)s.Amount) },
        { "Amount", "Average", rows => Of(rows).Average(s => (double?)s.Amount) },
        { "Cents", "Average", rows => Of(rows).Average(s => s.Cents) },
        { "Amount", "Min", rows => Of(rows).Min(s => (double?)s.Amount) },
        { "Amount", "Max", rows => Of(rows).Max(s => (double?)s.Amount) },
        { "Amount", "acme.range", rows => Of(rows).Max(s => (double?)s.Amount) - Of(rows).Min(s => (double?)s.Amount) },
        { "Customer", "Count", rows => Of(rows).Count(s => s.Customer is not null) },
        { "Count", null, rows => Of(rows).Count() },
        { "CostRate", null, rows => Of(rows).Sum(s => s.Cost) / Of(rows).Sum(s => (double?)s.Amount) },
        { "Mixed", null, rows => Of(rows).Average(s => s.Cost) * Of(rows).Count(s => s.Region == "Sud") },
        { "Formula", null, rows => Of(rows).Count() > 3 ? Of(rows).Where(s => s.Region == "Nord").Average(s => (double?)s.Amount) : 0 },
    };

    private static Sale[] Of(IEnumerable<object> rows) => [.. rows.Cast<Sale>()];

    [Theory]
    [MemberData(nameof(Measures), DisableDiscoveryEnumeration = true)]
    public async Task The_value_of_a_year_to_date_is_the_one_of_all_its_rows(string measure, string? aggregation, Func<IEnumerable<object>, double?> expected)
    {
        var result = await Model().ExecuteWithTimeAsync(new([Month], [Ytd(measure, aggregation is null ? null : new Aggregation(aggregation))]));

        Assert.Equal(5, result.Rows.Count);
        foreach (var row in result.Rows)
        {
            var month = TimeCalculations.DateOf(row[0])!.Value;
            var rows = Sales.Where(s => s.Date.Year == month.Year && s.Date < month.AddMonths(1));
            Assert.Equal(expected(rows)!.Value, Num(row[1])!.Value, 9);
        }
    }

    [Fact]
    public async Task Series_and_compared_periods_are_accumulated_on_their_own()
    {
        var result = await Model().ExecuteWithTimeAsync(new([Month, new("Region")], [Ytd("Amount", Aggregation.Average), Ytd("Amount", Aggregation.Average, TimeIds.LastYear)]));

        var february = result.Rows.Single(r => r[0] is DatePeriod { Key: 202402 } && (string)r[1]! == "Nord");
        Assert.Equal(340d / 3, Num(february[2])!.Value, 9);
        Assert.Equal(30d, Num(february[3]));
        // No amount in February in the South: the average is still January's
        Assert.Equal(300d, Num(result.Rows.Single(r => r[0] is DatePeriod { Key: 202402 } && (string)r[1]! == "Sud")[2]));
    }

    [Fact]
    public async Task A_distinct_count_is_refused_in_words_rather_than_added_up()
    {
        var error = await Assert.ThrowsAsync<VisualQueryException>(() => Model().ExecuteWithTimeAsync(new([Month], [Ytd("Customer", Aggregation.DistinctCount)])));
        Assert.StartsWith("“Customer (Distinct count)” cannot be added up over time", error.Message);
        // Neither can a measure in C# that reads its rows as a whole
        await Assert.ThrowsAsync<VisualQueryException>(() => Model().ExecuteWithTimeAsync(new([Month], [Ytd("NorthCost")])));

        // Without dates, there is nothing to add up: it is the value itself
        var total = await Model().ExecuteWithTimeAsync(new([], [Ytd("Customer", Aggregation.DistinctCount)]));
        Assert.Equal(3, Assert.Single(total.Rows)[0]);
    }

    [Fact]
    public async Task The_periods_that_a_top_or_a_filter_on_groups_hides_still_count()
    {
        var best = await Model().ExecuteWithTimeAsync(new([Month], [new("Amount"), Ytd("Amount")], Sort: [new("Amount", Descending: true)], Top: 1));
        Assert.Equal(1540d, Num(Assert.Single(best.Rows)[2]));

        var large = await Model().ExecuteWithTimeAsync(new([Month], [Ytd("Amount")], [NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 800, Aggregation.Sum)]));
        Assert.Equal(1540d, Num(Assert.Single(large.Rows)[1]));
    }

    [Fact]
    public async Task Years_and_months_on_the_same_axis_accumulate_month_after_month()
    {
        var result = await Model().ExecuteWithTimeAsync(new([new("Date", DateGrain.Year), Month], [Ytd("Amount")]));

        Assert.Equal([10d, 60d, 600d, 640d, 1540d], result.Rows.Select(r => Num(r[2])));
    }

    [Fact]
    public async Task A_running_total_of_whole_numbers_goes_beyond_the_one_of_a_period()
    {
        Sale Large(int month) => new(new(2024, month, 1), "Nord", "Ada", 2_000_000_000, 0m, 0);

        var result = await Model([Large(1), Large(2)]).ExecuteWithTimeAsync(new([Month], [new("Cents") { Time = new() { Accumulation = TimeIds.Running } }]));

        Assert.Equal([2e9, 4e9], result.Rows.Select(r => Num(r[1])));
    }

    private sealed class OwnQueries(QuerySemanticModel inner) : QuerySemanticModel
    {
        public override ModelMetadata Metadata => inner.Metadata;

        public override Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default) => inner.ExecuteAsync(query, cancellationToken);

        public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) =>
            inner.GetDistinctValuesAsync(request, cancellationToken);
    }

    [Fact]
    public async Task A_model_running_its_own_queries_accumulates_its_columns()
    {
        var model = new OwnQueries(Model());

        var result = await model.ExecuteWithTimeAsync(new([Month], [Ytd("Amount"), Ytd("Amount", Aggregation.Average), Ytd("Amount", Aggregation.Max), Ytd("Count")]));

        Assert.Equal([1540d, 308d, 900d, 6d], result.Rows[^1].Skip(1).Select(v => Num(v)));
        // How it computes its measures is not known
        await Assert.ThrowsAsync<VisualQueryException>(() => model.ExecuteWithTimeAsync(new([Month], [Ytd("CostRate")])));
    }
}
