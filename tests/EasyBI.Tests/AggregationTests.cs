using System.Text.Json;

namespace EasyBI.Tests;

/// <summary>How the values of a column are combined: EasyBI's aggregations, and those an application adds.</summary>
[Collection(CultureCollection.Name)]
public class AggregationTests
{
    private sealed record Sale(string Region, string? Customer, decimal? Amount, DateTime? Paid);

    private static readonly Sale[] Sales =
    [
        new("Nord", "Ada", 10m, new(2024, 1, 5)),
        new("Nord", "Ada", 30m, null),
        new("Nord", "Bob", null, null),
        new("Sud", null, 5m, new(2024, 2, 1)),
    ];

    private static AggregationDefinition Range() =>
        new("acme.range", new LocalizedText("Range", ("fr", "Étendue")), values => values.Max() - values.Min());

    private static QueryableSemanticModel<Sale> Model(AggregationCatalog? aggregations = null)
    {
        var model = SemanticModel.For(Sales, "sales").Column(s => s.Amount, "Revenue", format: "C2").Count("Sales");
        if (aggregations is not null) model.Aggregations = aggregations;
        return model;
    }

    private static Task<ResultSet> ByRegion(QueryableSemanticModel<Sale> model, params MeasureRef[] measures) =>
        model.ExecuteAsync(new([new("Region")], measures));

    [Fact]
    public async Task Counts_ignore_missing_values()
    {
        var result = await ByRegion(Model(), new("Count"), new("Amount", Aggregation.Count), new("Amount", Aggregation.DistinctCount));

        Assert.Equal([["Nord", 3, 2, 2], ["Sud", 1, 1, 1]], result.Rows);
        Assert.Equal(["Count", "Amount.Count", "Amount.DistinctCount"], result.Columns.Skip(1).Select(c => c.Key));
        // A number of sales is not an amount
        Assert.Equal(["N0", "N0", "N0"], result.Columns.Skip(1).Select(c => c.Format));
        Assert.Equal("Revenue (Distinct count)", result.Columns[3].Caption);
    }

    [Fact]
    public async Task A_text_column_is_counted()
    {
        var model = SemanticModel.For(Sales, "sales").Column(s => s.Customer, "Customers", Aggregation.DistinctCount);

        Assert.Equal([["Nord", 2], ["Sud", 0]], (await ByRegion(model, new MeasureRef("Customer"))).Rows);
    }

    [Fact]
    public async Task An_application_adds_an_aggregation_computed_in_the_query()
    {
        var model = Model(new AggregationCatalog().Add(Range()));

        var result = await model.ExecuteAsync(new([new("Region")], [new("Amount", new("acme.range"))], Sort: [new("Amount.acme.range", true)], Top: 1));

        Assert.Equal([["Nord", 20d]], result.Rows);
        Assert.Equal(("Revenue (Range)", "C2"), (result.Columns[1].Caption, result.Columns[1].Format));
    }

    [Fact]
    public async Task An_aggregation_the_model_cannot_compute_says_so()
    {
        Assert.Contains("acme.range", (await Assert.ThrowsAsync<NotSupportedException>(() => ByRegion(Model(), new MeasureRef("Amount", new("acme.range"))))).Message);
        Assert.Contains("None", (await Assert.ThrowsAsync<NotSupportedException>(() => ByRegion(Model(), new MeasureRef("Amount", Aggregation.None)))).Message);
    }

    [Fact]
    public async Task Removing_an_aggregation_stops_offering_it_without_breaking_reports()
    {
        var catalog = new AggregationCatalog();

        Assert.True(catalog.Remove(Aggregation.Average));

        Assert.DoesNotContain(catalog.For(DataType.Number), d => d.Id == "Average");
        Assert.True(catalog.Remove(Aggregation.Count));
        var result = await ByRegion(Model(catalog), new("Amount", Aggregation.Average), new("Amount", Aggregation.Count));
        Assert.Equal(20d, Convert.ToDouble(result.Rows[0][1]));
        Assert.Equal(("Revenue (Average)", "C2"), (result.Columns[1].Caption, result.Columns[1].Format));
        Assert.Equal(("Revenue (Count)", "N0"), (result.Columns[2].Caption, result.Columns[2].Format));
    }

    private sealed record Person(string Name, int Age);

    private sealed record Visit(string Place, Person? Visitor);

    [Fact]
    public async Task A_row_without_the_object_of_a_path_has_no_value()
    {
        Visit[] visits = [new("Nord", new("Ada", 40)), new("Nord", null), new("Sud", null)];
        var model = SemanticModel.For(visits, "visits")
            .Column(v => v.Visitor!.Name, "Name", Aggregation.Count).Column(v => v.Visitor!.Age, "Age", Aggregation.DistinctCount)
            .Column(v => v.Visitor!.Age, "Age", Aggregation.None, name: "Years");

        Assert.Equal([["Nord", 1, 1], ["Sud", 0, 0]], (await model.ExecuteAsync(new([new("Place")], [new("Visitor.Name"), new("Visitor.Age")]))).Rows);
        Assert.Equal([[null, 0], [40, 1]], (await model.ExecuteAsync(new([new("Years")], [new("Visitor.Name")]))).Rows);
    }

    [Fact]
    public async Task An_aggregation_of_numbers_refuses_another_column()
    {
        var model = SemanticModel.For(Sales, "sales").Column(s => s.Customer, "Customers", Aggregation.DistinctCount);
        model.Aggregations = new AggregationCatalog().Add(Range() with { DataTypes = [DataType.Text] });

        foreach (var aggregation in new[] { Aggregation.Sum, Aggregation.Average, new("acme.range") })
            Assert.Contains("only applies to numbers",
                (await Assert.ThrowsAsync<NotSupportedException>(() => ByRegion(model, new MeasureRef("Customer", aggregation)))).Message);
    }

    [Fact]
    public async Task The_format_of_the_default_aggregation_is_the_one_of_the_column_without_its_own()
    {
        var catalog = new AggregationCatalog().Add(new("acme.share", "Share", values => values.Min() / values.Max()) { Format = "P1" });
        var plain = SemanticModel.For(Sales, "sales").Column(s => s.Amount, "Share", new("acme.share"));
        var formatted = SemanticModel.For(Sales, "sales").Column(s => s.Amount, "Share", new("acme.share"), "P0");
        (plain.Aggregations, formatted.Aggregations) = (catalog, catalog);

        Assert.Equal("P1", (await ByRegion(plain, new MeasureRef("Amount"))).Columns[1].Format);
        Assert.Equal("P0", (await ByRegion(formatted, new MeasureRef("Amount"))).Columns[1].Format);
    }

    [Fact]
    public async Task The_totals_of_a_matrix_count_the_distinct_values_again()
    {
        var model = SemanticModel.For(Sales, "sales").Column(s => s.Customer, "Customers", Aggregation.DistinctCount);
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Matrix, Axis = [new("Region")], Legend = new("Paid", DateGrain.Year), Values = [new("Customer")] };

        var matrix = (await model.GetDataAsync(visual.ToDataRequest())).Matrix!;

        // Ada paid once and did not once: one customer of the North, not two
        Assert.Contains(matrix.Cells, row => row.Any(cell => cell[0] is 2d));
        Assert.DoesNotContain(matrix.Cells, row => row.Any(cell => cell[0] > 2d));
    }

    [Fact]
    public void The_aggregations_offered_depend_on_the_type_of_the_column()
    {
        var catalog = new AggregationCatalog().Add(Range());

        Assert.Equal(["Sum", "Average", "Min", "Max", "Count", "DistinctCount", "acme.range"], catalog.For(DataType.Number).Select(d => d.Id));
        Assert.Equal(["Count", "DistinctCount"], catalog.For(DataType.Text).Select(d => d.Id));
    }

    [Fact]
    public void An_application_s_aggregation_has_a_prefix_and_code_and_is_declared_once()
    {
        var catalog = new AggregationCatalog();

        Assert.Throws<ArgumentException>(() => catalog.Add(new("range", "Range", v => v.Max())));
        Assert.Throws<ArgumentException>(() => catalog.Add(new("acme.range", "Range")));
        Assert.Throws<InvalidOperationException>(() => catalog.Add(Range()).Add(Range()));
        Assert.Throws<InvalidOperationException>(() => catalog.Replace(new("acme.other", "Other")));
        catalog.Replace(catalog.Find(Aggregation.Sum)! with { Caption = "Total" });
        Assert.Equal("Total", catalog.Caption(Aggregation.Sum));
        Assert.Equal("Sum", catalog.Definitions[0].Id);
    }

    [Fact]
    public void A_catalog_travels_to_a_client_without_its_code()
    {
        var read = DataSerializer.DeserializeAggregations(DataSerializer.Serialize(new AggregationCatalog().Add(Range())));

        Assert.Equal(7, read.Definitions.Count);
        Assert.Equal([DataType.Text, DataType.Number, DataType.Date, DataType.Boolean], read.Find(Aggregation.Count)!.DataTypes);
        Assert.Null(read.Find(new("acme.range"))!.Compute);
        using (TestCulture.Use("fr-FR")) Assert.Equal("Étendue", read.Caption(new("acme.range")));
        Assert.Equal("a.b", DataSerializer.DeserializeAggregations("""[{"id":"a.b"}]""").Caption(new("a.b")));
        var direct = JsonSerializer.Deserialize<AggregationCatalog>("""[{"id":"a.b","dataTypes":null}]""", DataSerializer.Options)!;
        Assert.Equal("a.b", Assert.Single(direct.For(DataType.Number)).Id);
        Assert.Throws<JsonException>(() => DataSerializer.DeserializeAggregations("""[{"caption":"Range"}]"""));
        Assert.Throws<JsonException>(() => DataSerializer.DeserializeAggregations("""[{"id":"a.b"},{"id":"a.b"}]"""));
    }

    [Fact]
    public void A_report_keeps_the_aggregation_of_an_application()
    {
        var report = new ReportDefinition { Pages = [new() { Visuals = [new() { Model = "sales", Values = [new("Amount", new("acme.range")), new("Amount", Aggregation.Sum)] }] }] };

        var values = ReportSerializer.Deserialize(ReportSerializer.Serialize(report)).Visuals[0].Values;

        Assert.Equal(["acme.range", "Sum"], values.Select(v => v.Aggregation!.Id));
        Assert.Equal(Aggregation.Sum, Aggregation.Parse("sum"));
    }
}
