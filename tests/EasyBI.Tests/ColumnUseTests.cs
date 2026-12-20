namespace EasyBI.Tests;

/// <summary>A column is grouped by, aggregated or filtered on, whatever the model does of it by default.</summary>
public class ColumnUseTests
{
    private sealed record Sale(string Region, string? Customer, int Year, decimal Amount, DateTime Date);

    private static readonly Sale[] Sales =
    [
        new("Nord", "Ada", 2023, 10m, new(2023, 1, 5)),
        new("Nord", "Bob", 2024, 10m, new(2024, 1, 5)),
        new("Nord", null, 2024, 30m, new(2024, 2, 5)),
        new("Sud", "Ada", 2024, 5m, new(2024, 2, 1)),
    ];

    private static QueryableSemanticModel<Sale> Model() => SemanticModel.For(Sales, "sales")
        .Column(s => s.Amount, "Revenue", format: "C2")
        .Column(s => s.Year, aggregation: Aggregation.None);

    private static Task<ResultSet> Run(AnalyticQuery query) => Model().ExecuteAsync(query);

    [Fact]
    public async Task A_visual_groups_by_a_column_that_is_summed_by_default()
    {
        var result = await Run(new([new("Amount")], [new("Amount", Aggregation.Count), new("Amount", Aggregation.Sum)]));

        Assert.Equal([[5m, 1, 5m], [10m, 2, 20m], [30m, 1, 30m]], result.Rows);
        // The caption tells the sum from the column itself
        Assert.Equal(["Revenue", "Revenue (Count)", "Revenue (Sum)"], result.Columns.Select(c => c.Caption));
        Assert.Equal([ResultRole.Dimension, ResultRole.Measure, ResultRole.Measure], result.Columns.Select(c => c.Role));
    }

    [Fact]
    public async Task A_column_without_an_aggregation_is_counted_unless_a_visual_says_otherwise()
    {
        var result = await Run(new([new("Region")], [new("Customer"), new("Year"), new("Year", Aggregation.Max)]));

        Assert.Equal([["Nord", 2, 3, 2024], ["Sud", 1, 1, 2024]], result.Rows);
        Assert.Equal(["Customer", "Year", "Year.Max"], result.Columns.Skip(1).Select(c => c.Key));
        Assert.Equal(["Customer (Count)", "Year (Count)", "Year (Max)"], result.Columns.Skip(1).Select(c => c.Caption));
    }

    [Fact]
    public async Task The_expected_aggregation_is_not_repeated_in_the_caption()
    {
        var result = await Run(new([new("Region")], [new("Amount"), new("Amount", Aggregation.Sum), new("Amount", Aggregation.Min)]));

        Assert.Equal(["Revenue", "Revenue", "Revenue (Min)"], result.Columns.Skip(1).Select(c => c.Caption));
    }

    [Fact]
    public async Task A_column_grouped_by_and_aggregated_needs_its_aggregation()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(new([new("Amount")], [new("Amount")])));

        Assert.Contains("give the value its aggregation", error.Message);
    }

    [Fact]
    public async Task A_measure_is_not_grouped_by()
    {
        var model = Model().Count("Sales");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ExecuteAsync(new([new("Count")], [])));
        Assert.Contains("is a measure", error.Message);
        var report = new ReportDefinition
        {
            Pages = [new() { Visuals = [new() { Title = "V", Model = "sales", Type = VisualType.Table, Axis = [new("Count"), new("Amount")], Values = [new("Region")] }] }],
        };
        Assert.Contains("'Count' is a measure", Assert.Single(ReportValidator.Validate(report, [model.Metadata])));
    }

    [Fact]
    public async Task The_name_given_by_the_report_follows_a_column_grouped_by()
    {
        var renamed = new CalculatedMeasure { Name = "Amount", Caption = "Ticket", Model = "sales", Formula = "[Amount]" };
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Table, Axis = [new("Amount")] };

        var query = visual.ToQuery([renamed], Model().Metadata);

        Assert.Equal("Ticket", Assert.Single((await Run(query)).Columns).Caption);
    }

    [Fact]
    public async Task A_visual_groups_by_eight_columns()
    {
        FieldRef[] groups =
        [
            new("Region"), new("Customer"), new("Year"), new("Amount"), new("Date"),
            new("Date", DateGrain.Year), new("Date", DateGrain.Quarter), new("Date", DateGrain.Month),
        ];

        var result = await Run(new(groups, [new("Amount", Aggregation.Sum)]));

        Assert.Equal(4, result.Rows.Count);
        Assert.Equal(55m, result.Rows.Sum(r => (decimal)r[8]!));
        await Assert.ThrowsAsync<NotSupportedException>(() => Run(new([.. groups, new("Date", DateGrain.Day)], [])));
    }

    [Fact]
    public void A_formula_reads_a_column_row_by_row_and_aggregates_it_on_its_own()
    {
        var metadata = Model().Metadata;

        Assert.Null(MeasureFormula.Validate("[Amount] / DISTINCTCOUNT([Amount])", metadata));
        Assert.Null(MeasureFormula.Validate("SUM([Year]; [Amount] > 10)", metadata));
        Assert.Contains("has no value of its own", MeasureFormula.Validate("[Year] * 2", metadata));
        // A set and BY take any column
        Assert.Null(VariableFormula.Check("SELECT [Amount] WHERE [Region] = \"Nord\"", metadata, out _));
        Assert.Null(VariableFormula.Check("MAX(COUNT() BY [Amount])", metadata, out _));
    }

    [Fact]
    public void The_validator_finds_what_a_visual_cannot_compute()
    {
        var visual = new VisualDefinition { Title = "V", Model = "sales", Type = VisualType.Table, Axis = [new("Amount")], Values = [new("Amount")] };
        IReadOnlyList<string> Validate(VisualDefinition v) => ReportValidator.Validate(new() { Pages = [new() { Visuals = [v] }] }, [Model().Metadata]);

        Assert.Contains("'Amount' is both grouped by and aggregated", Assert.Single(Validate(visual)));
        Assert.Empty(Validate(visual with { Values = [new("Amount", Aggregation.Sum)] }));
        Assert.Single(Validate(visual with { Values = [new("Amount") { Time = MeasureTime.PreviousYear }] }));
        // A table has no tooltips: it never computes their values
        var tooltip = visual with { Values = [], Tooltip = new() { Values = [new("Amount")] } };
        Assert.Empty(Validate(tooltip));
        Assert.Single(Validate(tooltip with { Type = VisualType.Bar }));
        var listed = new FilterSpec("Amount", FilterOperator.In, ["10"]) { Aggregation = Aggregation.Sum };
        Assert.Contains("can only be compared with numbers", Assert.Single(Validate(visual with { Values = [], Filters = [listed] })));
    }

    [Fact]
    public void The_aggregation_of_a_filter_is_saved_with_the_report()
    {
        var report = new ReportDefinition
        {
            Pages =
            [
                new()
                {
                    Visuals =
                    [
                        new()
                        {
                            Model = "sales",
                            Type = VisualType.Table,
                            Axis = [new("Region")],
                            Filters = [NumericFilters.Range("Amount", 10, null, Aggregation.Sum), NumericFilters.Range("Amount", 5, null)],
                        },
                    ],
                },
            ],
        };

        var json = ReportSerializer.Serialize(report);

        Assert.Equal([Aggregation.Sum, null], ReportSerializer.Deserialize(json).Visuals[0].Filters.Select(f => f.Aggregation));
        Assert.Contains("\"aggregation\": \"Sum\"", json);
    }
}
