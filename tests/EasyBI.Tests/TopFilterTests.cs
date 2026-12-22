namespace EasyBI.Tests;

/// <summary>Filters keeping the first or the last values of a column by a measure.</summary>
public class TopFilterTests
{
    private sealed record Sale(string? Product, string Region, DateTime Date, decimal Amount);

    private static readonly Sale[] Sales =
    [
        new("Bike", "North", new(2024, 1, 5), 100m), new("Bike", "South", new(2025, 1, 5), 20m),
        new("Lock", "North", new(2024, 2, 5), 10m), new("Lock", "South", new(2025, 2, 5), 70m),
        new("Pump", "North", new(2024, 3, 5), 40m), new("Pump", "South", new(2025, 3, 5), 5m),
        new(null, "North", new(2025, 4, 5), 60m),
    ];

    private static readonly QueryableSemanticModel<Sale> Model = SemanticModel.For(Sales, "sales")
        .Column(s => s.Product, "Product").Column(s => s.Region, "Region").Column(s => s.Date, "Date").Column(s => s.Amount, "Amount");

    private static VisualDefinition ByProduct(params FilterSpec[] filters) =>
        new() { Type = VisualType.Bar, Model = "sales", Axis = [new("Product")], Values = [new("Amount")], Filters = filters };

    private static async Task<string> Rows(VisualDefinition visual, params CalculatedMeasure[] measures) =>
        string.Join("; ", (await Model.GetDataAsync(visual.ToDataRequest(Model.Metadata, measures))).Result.Rows.Select(r => string.Join(" ", r.Select(v => InvariantValue.Format(v) ?? "-"))));

    [Fact]
    public async Task The_first_and_the_last_values_by_a_measure_are_kept()
    {
        // Bike 120, Lock 80, missing 60, Pump 45
        Assert.Equal("Bike 120; Lock 80", await Rows(ByProduct(TopFilters.Top("Product", 2, new("Amount")))));
        Assert.Equal("- 60; Pump 45", await Rows(ByProduct(TopFilters.Bottom("Product", 2, new("Amount")))));
        Assert.Equal("", await Rows(ByProduct(TopFilters.Top("Product", 0, new("Amount")))));
    }

    [Fact]
    public async Task They_are_ranked_among_the_rows_that_the_other_filters_keep()
    {
        var south = new FilterSpec("Region", FilterOperator.In, ["South"]);

        Assert.Equal("Lock 70", await Rows(ByProduct(south, TopFilters.Top("Product", 1, new("Amount")))));
        // A condition on the groups of the visual applies after
        Assert.Equal("", await Rows(ByProduct(TopFilters.Top("Product", 1, new("Amount")), NumericFilters.Compare("Amount", FilterOperator.LessThan, 100, Aggregation.Sum))));
    }

    [Fact]
    public async Task The_column_may_not_be_shown_and_the_measure_may_be_another_one()
    {
        // The regions of the product sold in the most amounts, ranked by a measure of the report
        var cheapest = new CalculatedMeasure { Name = "calc_low", Model = "sales", Formula = "0 - [Amount]" };
        var visual = ByProduct(TopFilters.Top("Product", 1, new("calc_low"))) with { Axis = [new("Region")] };

        Assert.Equal("North 40; South 5", await Rows(visual, cheapest));
        Assert.Equal("North 100; South 20", await Rows(visual with { Filters = [TopFilters.Top("Product", 1, new("Amount", Aggregation.Max))] }));
    }

    [Fact]
    public async Task A_tie_keeps_the_first_values_in_their_order()
    {
        Assert.Equal("Bike 120", await Rows(ByProduct(TopFilters.Bottom("Product", 1, new("Region", Aggregation.DistinctCount)), new("Product", FilterOperator.NotIn, [null]))));
    }

    [Fact]
    public async Task The_periods_of_a_date_are_ranked()
    {
        var visual = ByProduct(TopFilters.Top("Date", 1, new("Amount"), DateGrain.Year)) with { Axis = [new("Date", DateGrain.Year)] };

        Assert.Equal("2025 155", await Rows(visual));
    }

    [Fact]
    public async Task Relative_periods_end_on_the_day_of_the_request()
    {
        var visual = ByProduct(PeriodFilters.Relative("Date", FilterOperator.Last, DateGrain.Month, 1), TopFilters.Top("Product", 1, new("Amount")));
        var request = visual.ToDataRequest(Model.Metadata) with { Today = new(2024, 1, 10) };

        Assert.Equal(["Bike", 100d], Assert.Single((await Model.GetDataAsync(request)).Result.Rows).Select(v => v is decimal d ? (double)d : v));
    }

    [Fact]
    public async Task A_number_is_ranked_by_itself()
    {
        Assert.Equal("Bike 100; Lock 70", await Rows(ByProduct(TopFilters.Top("Amount", 2, new("Amount")))));
    }

    [Fact]
    public async Task A_matrix_and_its_totals_only_have_the_values_kept()
    {
        var visual = ByProduct(TopFilters.Top("Product", 2, new("Amount"))) with { Type = VisualType.Matrix, Legend = new("Region") };

        var data = await Model.GetDataAsync(visual.ToDataRequest(Model.Metadata));

        Assert.Equal(["Bike", "Lock"], data.Result.Rows.Select(r => r[0]).Distinct());
        var total = await Model.GetDataAsync((visual with { Type = VisualType.Kpi, Axis = [], Legend = null }).ToDataRequest(Model.Metadata));
        Assert.Equal(200d, Convert.ToDouble(total.Result.Rows.Single()[0]));
    }

    [Fact]
    public async Task An_incomplete_ranking_is_refused()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Rows(ByProduct(new FilterSpec("Product", FilterOperator.Top, ["2"]))));

        IReadOnlyList<string> Problems(FilterSpec filter) => ReportValidator.Validate(new() { Pages = [new() { Visuals = [ByProduct(filter)] }] }, [Model.Metadata]);
        Assert.Empty(Problems(TopFilters.Top("Product", 2, new("Amount"))));
        Assert.Single(Problems(new("Product", FilterOperator.Top, ["2"])));
        Assert.Single(Problems(TopFilters.Top("Product", 2, new("Missing"))));
        // A page has no groups to rank for
        Assert.Single(ReportValidator.Validate(new() { Pages = [new() { Filters = [new("sales", TopFilters.Top("Product", 2, new("Amount")))] }] }, [Model.Metadata]));
    }

    [Fact]
    public void A_pasted_ranking_follows_a_renamed_measure()
    {
        var rate = new CalculatedMeasure { Name = "calc_rate", Caption = "Rate", Model = "sales", Formula = "[Amount] / 2" };
        MeasureContext Measures(CalculatedMeasure measure)
        {
            var context = new MeasureContext();
            context.Load([measure]);
            return context;
        }
        var json = VisualTransfer.Copy([ByProduct(TopFilters.Top("Product", 2, new("calc_rate")))], Measures(rate));
        var target = Measures(rate with { Formula = "[Amount] * 2" });

        var pasted = Assert.Single(VisualTransfer.Paste(json, target, _ => true)).Visual;

        Assert.Equal(target.Measures.Single(m => m.Formula == rate.Formula).Name, pasted.Filters.Single().By!.Measure);
    }
}
