using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace EasyBI.Tests;

/// <summary>
/// The engine's queries must stay translatable by EF Core: LINQ to objects runs any expression, a database provider
/// fails on what it cannot translate. SQLite in memory stands for the relational providers (it cannot sum decimals,
/// hence the double amounts).
/// </summary>
public sealed class EfCoreTranslationTests : IDisposable
{
    public sealed class Shipment
    {
        public int Id { get; set; }
        public DateTime? Shipped { get; set; }
        public DateOnly? Day { get; set; }
        public double Amount { get; set; }
        public TimeSpan Delay { get; set; }
        public Carrier? Carrier { get; set; }
        public string? Country { get; set; }
        public decimal Price { get; set; }
        public int Parcels { get; set; }
        public Status Status { get; set; }
        public Status? Former { get; set; }
        public bool IsFragile { get; set; }
        public DateTimeOffset? Booked { get; set; }
        public float Weight { get; set; }
    }

    public enum Status { Ready, Sent, Lost }

    public sealed class Carrier
    {
        public int Id { get; set; }
        public int Age { get; set; }
    }

    private sealed class Shipments(SqliteConnection connection) : DbContext
    {
        public DbSet<Shipment> Rows => Set<Shipment>();

        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite(connection);

        // One held as a text, the other one as a number
        protected override void OnModelCreating(ModelBuilder builder) => builder.Entity<Shipment>().Property(s => s.Former).HasConversion<string>();
    }

    // An in-memory SQLite database lives as long as its connection
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public EfCoreTranslationTests()
    {
        _connection.Open();
        using var context = new Shipments(_connection);
        context.Database.EnsureCreated();
        context.Rows.AddRange(
            new Shipment { Shipped = new(2024, 2, 10), Day = new(2024, 2, 10), Amount = 1, Delay = TimeSpan.FromHours(30), Carrier = new() { Age = 12 }, Country = "FR", Price = 12.5m, Parcels = 12, Status = Status.Sent, Former = Status.Ready, IsFragile = true, Weight = 0.7f },
            new Shipment { Shipped = new(2025, 5, 3), Day = new(2025, 5, 3), Amount = 4, Country = "DE", Price = 30m, Parcels = -3, Status = Status.Lost, Former = Status.Sent, Weight = 2.3f },
            new Shipment { Amount = 2 });
        context.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    private QueryableSemanticModel<Shipment> Model() =>
        SemanticModel.For(() => new Shipments(_connection), c => c.Rows, "m")
            .Column(s => s.Shipped, "Expédition")
            .Column(s => s.Day, "Jour")
            .Column(s => s.Amount, "CA");

    [Theory]
    [InlineData("Shipped", DateGrain.Year)]
    [InlineData("Shipped", DateGrain.Quarter)]
    [InlineData("Shipped", DateGrain.Month)]
    [InlineData("Shipped", DateGrain.Day)]
    [InlineData("Day", DateGrain.Month)]
    [InlineData("Day", DateGrain.Day)]
    public async Task Nullable_dates_are_grouped_and_filtered_by_period_in_the_database(string field, DateGrain grain)
    {
        var model = Model();

        var grouped = await model.ExecuteAsync(new([new(field, grain)], [new("Amount")]));
        Assert.Null(grouped.Rows[0][0]);
        Assert.Equal([2d, 1d, 4d], grouped.Rows.Select(r => r[1]));

        var missing = await model.ExecuteAsync(new([], [new("Amount")],
            Filters: [new(field, FilterOperator.In, [InvariantValue.Format(null)], grain)]));
        Assert.Equal(2d, Assert.Single(missing.Rows)[0]);
    }

    [Fact]
    public async Task The_columns_of_a_report_are_computed_in_the_database()
    {
        var model = Model().Column(s => s.Carrier!.Age);
        async Task<string> By(string field, ValueGroups? groups, decimal width = 0)
        {
            var columns = new ColumnContext();
            columns.Set(new() { Name = "made", Model = "m", Field = field, Groups = groups, Bins = groups is null ? new(width) : null });
            var extended = (QuerySemanticModel)columns.Apply(model);
            var result = await extended.ExecuteAsync(new([new("made")], [new("Amount")]));
            // Picked in a chart, each of them filters the rows it shows
            foreach (var row in result.Rows)
                Assert.Equal(row[1], (await extended.ExecuteAsync(new([], [new("Amount")], [new("made", FilterOperator.In, [InvariantValue.Format(row[0])])]))).Rows[0][0]);
            Assert.Equal(result.Rows.Select(r => r[0]), (await extended.GetDistinctValuesAsync(new("made"))).Values);
            return string.Join("; ", result.Rows.Select(r => $"{InvariantValue.Format(r[0]) ?? "-"} {r[1]}"));
        }
        static ValueGroups Groups(string? others, string name, params string?[] values) => new() { Groups = [new(name, values)], Others = others };

        Assert.Equal("- 2; DE 4; France 1", await By("Country", Groups(null, "France", "FR")));
        Assert.Equal("DE 4; France 3", await By("Country", Groups(null, "France", "FR", null)));
        Assert.Equal("France 1; Others 6", await By("Country", Groups("Others", "France", "FR")));
        Assert.Equal("-3 4; 0 2; Many 1", await By("Parcels", Groups(null, "Many", "12")));
        Assert.Equal("- 6; Young 1", await By("Carrier.Age", Groups(null, "Young", "12")));
        Assert.Equal("Ready 2; Sent or lost 5", await By("Status", Groups(null, "Sent or lost", "Sent", "Lost")));
        Assert.Equal("- 2; Not sent 1; Sent 4", await By("Former", Groups(null, "Not sent", "Ready")));
        Assert.Equal("False 6; Fragile 1", await By("IsFragile", Groups(null, "Fragile", "true")));
        Assert.Equal("Many 4; Others 3", await By("Amount", Groups("Others", "Many", "4")));
        // Some databases would write them with a few digits
        await Assert.ThrowsAsync<VisualQueryException>(() => By("Amount", Groups(null, "Many", "4")));
        Assert.Equal("0 2; 0.7 1; 2.3 4", await By("Weight", null, 0.1m));
        Assert.Equal("-10 4; 0 2; 10 1", await By("Parcels", null, 10));
        Assert.Equal("- 6; 10 1", await By("Carrier.Age", null, 10));
        Assert.Equal("0 2; 12.5 1; 30 4", await By("Price", null, 2.5m));
        Assert.Equal("0.9 1; 1.8 2; 3.9 4", await By("Amount", null, 0.3m));
    }

    [Theory]
    [InlineData("[Amount] * [Parcels] / 2", "-6 4; 0 2; 6 1")]
    [InlineData("[Amount] / [Parcels]", "- 2; -1.3333333333333333 4; 0.08333333333333333 1")]
    // Decimals, which SQLite does not sort, divided by zero on two rows
    [InlineData("ISBLANK([Price] / [Parcels])", "False 5; True 2")]
    [InlineData("[Price] * (3 / [Parcels]) < 0", "False 3; True 4")]
    [InlineData("NOT [Price] / [Parcels] >= 0", "False 1; True 6")]
    [InlineData("[Price] * 2 = 60", "False 3; True 4")]
    [InlineData("[Price] / 10 + [Parcels] <> 0", "False 6; True 1")]
    [InlineData("IF([Price] * 2 >= 25; \"Large\"; \"Small\")", "Large 5; Small 2")]
    [InlineData("IF(ISBLANK([Country]); \"Unknown\"; [Country] & \" \" & [Status])", "DE Lost 4; FR Sent 1; Unknown 2")]
    [InlineData("IF([IsFragile]; [Former]; \"Solid\")", "Ready 1; Solid 6")]
    [InlineData("[Country] & \"!\"", "! 2; DE! 4; FR! 1")]
    [InlineData("[Former] = \"Sent\" OR [IsFragile]", "False 2; True 5")]
    [InlineData("[Weight] > 1", "False 3; True 4")]
    public async Task The_formulas_of_columns_are_computed_in_the_database(string formula, string expected)
    {
        var columns = new ColumnContext();
        columns.Set(new() { Name = "made", Model = "m", Formula = formula });
        var model = (QuerySemanticModel)columns.Apply(Model());
        var result = await model.ExecuteAsync(new([new("made")], [new("Amount")]));

        Assert.Equal(expected, string.Join("; ", result.Rows.Select(r => $"{InvariantValue.Format(r[0]) ?? "-"} {r[1]}")));
        foreach (var row in result.Rows)
            Assert.Equal(row[1], (await model.ExecuteAsync(new([], [new("Amount")], [new("made", FilterOperator.In, [InvariantValue.Format(row[0])])]))).Rows[0][0]);
        Assert.Equal(result.Rows.Select(r => r[0]), (await model.GetDistinctValuesAsync(new("made"))).Values);
    }

    [Fact]
    public async Task The_first_values_by_a_measure_are_found_in_the_database()
    {
        var model = Model();
        var visual = new VisualDefinition { Type = VisualType.Bar, Model = "m", Axis = [new("Country")], Values = [new("Amount")], Filters = [TopFilters.Top("Country", 1, new("Amount"))] };

        var row = Assert.Single((await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Result.Rows);

        Assert.Equal(["DE", 4d], row);
    }

    [Fact]
    public async Task A_date_chosen_by_a_formula_is_grouped_by_year_in_the_database()
    {
        var columns = new ColumnContext();
        columns.Set(new() { Name = "made", Model = "m", Formula = "IF(ISBLANK([Shipped]); \"2020-12-31\"; [Shipped])" });
        var result = await ((QuerySemanticModel)columns.Apply(Model())).ExecuteAsync(new([new("made", DateGrain.Year)], [new("Amount")]));
        Assert.Equal([2d, 1d, 4d], result.Rows.Select(r => r[1]));
    }

    private sealed record Event(int Parcels, double Cost, string Kind);

    // The cost of the events of each shipment, by its number of parcels
    private QuerySemanticModel WithCosts(IEnumerable<Event> events, params ReportColumn[] columns)
    {
        var relations = new RelationContext();
        relations.Add(new("events", "Parcels", "m", "Parcels"));
        var models = new QuerySemanticModel[] { Model(), SemanticModel.For(events, "events") }.ToDictionary(m => m.Metadata.Name);
        var context = new ColumnContext { Source = () => new SetSource(name => models[name]) { Relations = relations } };
        context.Load([new() { Name = "cost", Caption = "Cost", Model = "m", From = new("events", "Cost", DataType.Number) }, .. columns]);
        return (QuerySemanticModel)context.Apply(models["m"]);
    }

    [Theory]
    [InlineData("cost", "- 4; 15 1; 250 2")]
    [InlineData("bins", "- 4; 0 1; 200 2")]
    [InlineData("sizes", "High 2; Low 5")]
    [InlineData("formula", "Dear 2; None 4; Small 1")]
    [InlineData("mixed", "- 4; 30 2; 180 1")]
    public async Task The_columns_of_a_related_model_are_used_in_the_database(string field, string expected)
    {
        var model = WithCosts([new(12, 10, "a"), new(12, 5, "b"), new(0, 250, "a"), new(99, 1, "a")],
            new ReportColumn { Name = "bins", Caption = "Bins", Model = "m", Field = "cost", Bins = new(100) },
            new() { Name = "sizes", Caption = "Sizes", Model = "m", Field = "bins", Groups = new() { Groups = [new("High", ["200"])], Others = "Low" } },
            new() { Name = "formula", Caption = "Formula", Model = "m", Formula = "IF(ISBLANK([cost]); \"None\"; IF([cost] > 100; \"Dear\"; \"Small\"))" },
            // With a column of the database too: 15 * 12, (250 * 0) + 30
            new() { Name = "mixed", Caption = "Mixed", Model = "m", Formula = "[cost] * [Parcels] + IF([Parcels] = 0; 30; 0)" });

        var result = await model.ExecuteAsync(new([new(field)], [new("Amount")]));
        Assert.Equal(expected, string.Join("; ", result.Rows.Select(r => $"{InvariantValue.Format(r[0]) ?? "-"} {r[1]}")));
        foreach (var row in result.Rows)
        {
            Assert.Equal(row[1], (await model.ExecuteAsync(new([], [new("Amount")], [new(field, FilterOperator.In, [InvariantValue.Format(row[0])])]))).Rows[0][0]);
            Assert.Equal(7d - (double)row[1]!, (await model.ExecuteAsync(new([], [new("Amount")], [new(field, FilterOperator.NotIn, [InvariantValue.Format(row[0])])]))).Rows[0][0]);
        }
    }

    [Fact]
    public async Task A_related_column_with_many_values_is_cut_or_filtered_in_the_database()
    {
        // As a request brings them
        string[] keys = [.. Enumerable.Range(0, 5000).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        ReportColumn[] columns =
        [
            new() { Name = "cost", Caption = "Cost", Model = "m", From = new("events", "Cost", DataType.Number), Values = new("Parcels", keys, [.. keys.Select(k => k + "0")]) },
            new() { Name = "bins", Caption = "Bins", Model = "m", Field = "cost", Bins = new(1000) },
        ];
        Task<ResultSet> Ask(FieldRef[] groups, params FilterSpec[] filters) => Model().ExecuteAsync(new(groups, [new("Amount")], filters) { Columns = columns });

        Assert.Equal("- 4; 0 3", string.Join("; ", (await Ask([new("bins")])).Rows.Select(r => $"{r[0] ?? "-"} {r[1]}")));
        Assert.Equal(1d, (await Ask([], new FilterSpec("cost", FilterOperator.GreaterThan, ["20"]))).Rows[0][0]);
        Assert.Equal(3d, (await Ask([], new FilterSpec("cost", FilterOperator.NotIn, [null]))).Rows[0][0]);
        var refused = await Assert.ThrowsAsync<VisualQueryException>(() => Ask([new("cost")]));
        Assert.Contains("too many different values", refused.Message);
    }

    [Fact]
    public async Task The_values_of_a_related_column_are_listed_however_many_they_are()
    {
        string[] keys = [.. Enumerable.Range(0, 5000).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        ReportColumn[] columns = [new() { Name = "label", Caption = "Label", Model = "m", From = new("events", "Label", DataType.Text), Values = new("Parcels", keys, [.. keys.Select(k => "Cost " + k)]) }];
        Task<DistinctValues> List(string? search = null, int limit = 100) => Model().GetDistinctValuesAsync(new("label") { Search = search, Limit = limit, Columns = columns });

        // Those that the rows have
        var all = await List();
        Assert.Equal([null, "Cost 0", "Cost 12"], all.Values);
        Assert.False(all.IsTruncated);
        Assert.Equal(["Cost 12"], (await List("COST 1")).Values);
        var first = await List(limit: 1);
        Assert.True(first.IsTruncated);
        Assert.Single(first.Values);

        // By a key that the database cannot sort
        columns = [columns[0] with { Values = new("Price", ["12.5", "30"], ["Cheap", "Dear"]) }];
        Assert.Equal([null, "Cheap", "Dear"], (await List()).Values);
    }

    [Fact]
    public async Task Dates_with_a_time_zone_do_not_relate_a_column_in_the_database()
    {
        ReportColumn[] columns = [new() { Name = "season", Caption = "Season", Model = "m", From = new("calendar", "Season", DataType.Text), Values = new("Booked", ["2024-01-01"], ["Winter"]) }];
        var refused = await Assert.ThrowsAsync<VisualQueryException>(() => Model().ExecuteAsync(new([new("season")], []) { Columns = columns }));
        Assert.Contains("time zone", refused.Message);
        await Assert.ThrowsAsync<VisualQueryException>(() => Model().GetDistinctValuesAsync(new("season") { Columns = columns }));
    }

    [Fact]
    public async Task Bins_are_gathered_in_groups_in_the_database()
    {
        var columns = new ColumnContext();
        columns.Set(new() { Name = "bins", Model = "m", Field = "Price", Bins = new(10) });
        columns.Set(new() { Name = "sizes", Model = "m", Field = "bins", Groups = new() { Groups = [new("Small", ["0", "10"])] } });
        // One that the database cannot compute only matters to what uses it
        columns.Set(new() { Name = "refused", Model = "m", Field = "Amount", Groups = new() { Groups = [new("x", ["1"])] } });
        var model = (QuerySemanticModel)columns.Apply(Model());

        var result = await model.ExecuteAsync(new([new("sizes")], [new("Amount")], [new("bins", FilterOperator.In, ["0", "10", "30"])]));
        Assert.Equal("30 4; Small 3", string.Join("; ", result.Rows.Select(r => $"{r[0]} {r[1]}")));
        await Assert.ThrowsAsync<VisualQueryException>(() => model.ExecuteAsync(new([new("refused")], [new("Amount")])));
    }

    [Fact]
    public async Task A_filter_on_thousands_of_values_runs_in_the_database()
    {
        string?[] ages = [null, .. Enumerable.Range(10, 40_000).Select(i => i.ToString())];
        async Task<string> Amounts(FilterOperator @operator)
        {
            var result = await Model().Column(s => s.Carrier!.Age).ExecuteAsync(new([], [new("Amount")], [new("Carrier.Age", @operator, ages)]));
            return string.Join(", ", result.Rows.Select(r => Convert.ToDouble(r[0])));
        }

        // The shipments without a carrier have no age
        Assert.Equal("7", await Amounts(FilterOperator.In));
        Assert.Equal("", await Amounts(FilterOperator.NotIn));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(600)]
    public async Task A_filter_on_durations_finds_them_however_long_it_is(int count)
    {
        var delays = Enumerable.Range(25, count).Select(h => InvariantValue.Format(TimeSpan.FromHours(h))).ToArray();

        var result = await Model().ExecuteAsync(new([], [new("Amount")], [new("Delay", FilterOperator.In, delays)]));

        Assert.Equal(1d, Assert.Single(result.Rows)[0]);
    }

    [Fact]
    public async Task A_year_to_date_over_a_long_list_of_days_runs_in_the_database()
    {
        // A condition for each day would be too deep for the provider
        string?[] days = [null, .. Enumerable.Range(0, 1000).Select(i => new DateOnly(2023, 1, 1).AddDays(i).ToString("yyyy-MM-dd"))];
        var query = new AnalyticQuery([new("Shipped", DateGrain.Year)], [new("Amount") { Time = MeasureTime.YearToDate }],
            [new("Shipped", FilterOperator.In, days) { Grain = DateGrain.Day }]);

        var result = await Model().ExecuteWithTimeAsync(query);

        Assert.Equal([2d, 1d, 4d], result.Rows.Select(r => Convert.ToDouble(r[1])));
    }

    [Fact]
    public async Task Time_calculations_on_a_nullable_date_run_in_the_database()
    {
        var result = await Model().ExecuteWithTimeAsync(new([new("Shipped", DateGrain.Month)],
            [new("Amount"), new("Amount") { Time = MeasureTime.PreviousYear }]));

        Assert.Equal(3, result.Rows.Count);
    }

    [Fact]
    public async Task Counts_and_the_aggregations_of_an_application_run_in_the_database()
    {
        var model = Model();
        model.Aggregations = new AggregationCatalog()
            .Add(new("acme.range", "Range", values => values.Max() - values.Min()))
            .Add(new("acme.variance", "Variance", values => values.Average(v => v * v) - values.Average() * values.Average()));

        var result = await model.ExecuteAsync(new([], [
            new("Amount", Aggregation.Count), new("Amount", Aggregation.DistinctCount),
            new("Amount", new("acme.range")), new("Amount", new("acme.variance"))]));

        Assert.Equal([3, 3, 3d], result.Rows[0].Take(3));
        Assert.Equal(14d / 9, (double)result.Rows[0][3]!, 10);

        var sorted = await model.ExecuteAsync(new([new("Shipped", DateGrain.Year)], [new("Amount", Aggregation.DistinctCount), new("Amount", new("acme.range"))],
            [NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 1)], [new("Amount.DistinctCount", true), new("Amount.acme.range")], Top: 5));
        Assert.Equal([1, 1], sorted.Rows.Select(r => r[1]));
        var dates = SemanticModel.For(() => new Shipments(_connection), c => c.Rows, "m")
            .Column(s => s.Shipped, aggregation: Aggregation.Count).Column(s => s.Day, aggregation: Aggregation.DistinctCount);
        Assert.Equal([2, 2], (await dates.ExecuteAsync(new([], [new("Shipped"), new("Day")]))).Rows[0]);
    }

    [Fact]
    public async Task Rows_without_the_related_row_are_not_counted_in_the_database()
    {
        var model = SemanticModel.For(() => new Shipments(_connection), c => c.Rows, "m")
            .Column(s => s.Carrier!.Age, "Carriers", Aggregation.Count)
            .Column(s => s.Carrier!.Age, "Age", Aggregation.None, name: "Age")
            .Measure("DISTINCTCOUNT([Age])", "Ages", "Ages");

        var result = await model.ExecuteAsync(new([], [new("Carrier.Age"), new("Carrier.Age", Aggregation.DistinctCount), new("Ages")]));

        Assert.Equal([1, 1, 1d], result.Rows[0]);
        Assert.Equal([null, 12], (await model.ExecuteAsync(new([new("Age")], [new("Amount")]))).Rows.Select(r => r[0]));
        Assert.Equal(1d, (await model.ExecuteAsync(new([], [new("Amount")], [new("Age", FilterOperator.In, ["12"])]))).Rows[0][0]);
    }

    [Fact]
    public async Task A_column_is_grouped_by_aggregated_and_filtered_both_ways_in_the_database()
    {
        FieldRef[] groups =
        [
            new("Amount"), new("Shipped"), new("Shipped", DateGrain.Year), new("Shipped", DateGrain.Quarter), new("Shipped", DateGrain.Month),
            new("Day"), new("Day", DateGrain.Year), new("Id"),
        ];
        var eight = await Model().ExecuteAsync(new(groups, [new("Amount", Aggregation.Sum), new("Shipped", Aggregation.Count)], [NumericFilters.Compare("Amount", FilterOperator.LessThan, 3)]));
        Assert.Equal([1d, 2d], eight.Rows.Select(r => r[0]));
        Assert.Equal([1, 0], eight.Rows.Select(r => r[9])); // the dates counted

        // The rows first, then the groups
        var filtered = await Model().ExecuteAsync(new([new("Shipped", DateGrain.Year)], [new("Amount")],
            [NumericFilters.Compare("Amount", FilterOperator.LessThan, 3), NumericFilters.Compare("Shipped", FilterOperator.GreaterThan, 0, Aggregation.DistinctCount)]));
        Assert.Equal(1d, Assert.Single(filtered.Rows)[1]);
    }

    [Fact]
    public async Task Accumulated_averages_and_formulas_run_in_the_database()
    {
        var model = Model()
            .Ratio(s => s.Amount, s => s.Amount + 1, "Ratio", "Ratio")
            .Measure(g => g.Any(s => s.Amount > 3) ? g.Where(s => s.Amount > 3).Max(s => s.Amount) : 0, "Guarded", "Guarded")
            .Measure("IF(COUNT() > 1; AVERAGE([Amount]; [Amount] > 1); MAX([Amount]))", "Formule", "Formula");
        MeasureRef Running(string measure, Aggregation? aggregation = null) => new(measure, aggregation) { Time = new() { Accumulation = TimeIds.Running } };

        var result = await model.ExecuteWithTimeAsync(new([new("Shipped", DateGrain.Year)],
            [Running("Amount", Aggregation.Average), Running("Amount", Aggregation.Max), Running("Ratio"), Running("Formula"), Running("Day", Aggregation.Count), Running("Guarded")],
            [NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 0)]));

        // 2024: 1; 2025: 4 (the row without a date is on its own)
        Assert.Equal([2.5, 4d, 5d / 7, 4d, 2d, 4d], result.Rows[^1].Skip(1).Select(Convert.ToDouble));
    }

    [Fact]
    public async Task An_accumulated_value_is_missing_until_a_row_gives_it_one()
    {
        // Nothing above 3 before 2025: the database gives null where memory has no maximum
        var model = Model()
            .Measure(g => g.Where(s => s.Amount > 3).Max(s => s.Amount), "Max", "Max")
            .Measure(g => g.Where(s => s.Amount > 3).Average(s => s.Amount) * 2, "Average", "Average")
            .Measure(g => 8 / g.Where(s => s.Amount > 3).Max(s => s.Shipped!.Value.Month), "Whole", "Whole")
            .Measure(g => g.Where(s => s.Amount > 3).Max(s => (double?)s.Amount)!.Value, "Unwrapped", "Unwrapped")
            .Measure(g => (double)g.Where(s => s.Amount > 3).Max(s => (double?)s.Amount)! * 2, "Cast", "Cast")
            .Measure(g => (double?)g.Where(s => s.Amount > 3).Max(s => s.Amount) ?? 0, "OrZero", "OrZero")
            .Measure(g => (int?)g.Where(s => s.Amount > 3).Max(s => s.Shipped!.Value.Month) ?? 0, "MonthOrZero", "MonthOrZero");
        MeasureRef Running(string measure) => new(measure) { Time = new() { Accumulation = TimeIds.Running } };

        var result = await model.ExecuteWithTimeAsync(new([new("Shipped", DateGrain.Year)], [.. new[] { "Max", "Average", "Whole", "Unwrapped", "Cast", "OrZero", "MonthOrZero" }.Select(Running)],
            [PeriodFilters.Between("Shipped", new(2024, 1, 1), null)]));

        Assert.Equal([null, null, null, null, null, 0d, 0d], result.Rows[0].Skip(1));
        Assert.Equal([4d, 8d, 1d, 4d, 8d, 4d, 5d], result.Rows[1].Skip(1));
    }

    [Fact]
    public async Task A_set_chosen_by_conditions_and_an_order_runs_in_the_database()
    {
        var model = Model();
        var variables = new VariableContext();
        variables.Load([new ReportVariable
        {
            Name = "s",
            Model = "m",
            Formula = "SELECT TOP 1 [Day] WHERE [Day] >= \"2024-01-01\" AND NOT [Day] = \"2024-03-01\" AND [Amount] > 0 ORDER BY [Amount] / 2 DESC",
        }]);

        var members = await variables.MembersAsync("s", new SetSource(_ => model));

        Assert.Equal(["2025-05-03"], members);
    }

    [Fact]
    public async Task A_field_grouped_by_a_set_runs_in_the_database()
    {
        var result = await Model().ExecuteAsync(new([new("Day") { Set = "s", SetMembers = ["2024-02-10"] }], [new("Amount")]));

        Assert.Equal([true, false], result.Rows.Select(r => r[0]));
        Assert.Equal([1d, 6d], result.Rows.Select(r => r[1]));
    }

    [Fact]
    public async Task The_results_of_several_models_are_put_together_whatever_their_source()
    {
        var model = Model().Column(s => s.Carrier!.Id, "Carrier", name: "Carrier", aggregation: Aggregation.None);
        // One in the database, the other in memory
        ISemanticModel[] models = [model, SemanticModel.For([new Company(1, "Road"), new Company(2, "Air")], "companies").Column(c => c.Number)];
        var relations = new RelationContext();
        relations.Add(new("m", "Carrier", "companies", "Number"));
        var several = new RelatedSemanticModel(model, relations, name => models.FirstOrDefault(m => m.Metadata.Name == name));

        var byKind = await several.ExecuteAsync(new([new("companies.Kind")], [new("Amount"), new("Amount", Aggregation.Average)]));
        var road = await several.ExecuteAsync(new([new("Shipped", DateGrain.Year)], [new("Amount")], Filters: [new("companies.Kind", FilterOperator.In, ["Road"])]));

        Assert.Equal(["Road", 1d, 1d, null, 6d, 3d], byKind.Rows.SelectMany(r => r));
        Assert.Equal(1d, Assert.Single(road.Rows)[1]);

        // An unknown company is with the missing ones, also in what is not put together here
        models[1] = SemanticModel.For([new Company(2, "Air")], "companies").Column(c => c.Number);
        var known = new RelatedSemanticModel(model, relations, name => models.FirstOrDefault(m => m.Metadata.Name == name));
        var byNumber = await known.ExecuteAsync(new([new("companies.Number")], [new("Amount"), new("Carrier", Aggregation.DistinctCount)]));
        Assert.Equal([null, 7d, 1d], Assert.Single(byNumber.Rows));
    }

    private sealed record Area(string Code, string Zone);

    [Fact]
    public async Task A_measure_over_several_models_is_computed_in_the_database()
    {
        var areas = new[] { new Area("FR", "West"), new Area("DE", "East") };
        var models = new QuerySemanticModel[]
        {
            Model(), SemanticModel.For(() => new Shipments(_connection), c => c.Rows, "plans").Column(s => s.Amount).Column(s => s.Parcels), SemanticModel.For(areas, "areas"),
        };
        var relations = new RelationContext();
        relations.Add(new("m", "Country", "areas", "Code"));
        relations.Add(new("plans", "Country", "areas", "Code"));
        var model = new RelatedSemanticModel(models[0], relations, name => models.FirstOrDefault(m => m.Metadata.Name == name));
        CalculatedMeasure[] measures = [new() { Name = "rate", Caption = "Rate", Model = "m", Formula = "SUM([Amount] * [Parcels]) / SUM([plans.Amount]; [plans.Parcels] <> 0) + [plans.Amount]" }];
        async Task<string> Ask(VisualDefinition visual)
        {
            var filtered = await model.FilterAsync(visual, m => m == "areas" ? [new("Zone", FilterOperator.In, ["West", "East"])] : [], new SetSource(_ => null) { Measures = measures });
            var rows = (await model.GetDataAsync(filtered.ToDataRequest(model.Metadata, measures))).Result.Rows;
            return string.Join("; ", rows.Select(r => string.Join(" ", r.Select(InvariantValue.Format))));
        }

        // 1 * 12 / 1 + 1, 4 * -3 / 4 + 4
        Assert.Equal("DE 1; FR 13", await Ask(new() { Model = "m", Type = VisualType.Bar, Axis = [new("areas.Code")], Values = [new("rate")] }));
        // (12 - 12) / 5 + 5, without the shipment of no country
        Assert.Equal("5", await Ask(new() { Model = "m", Type = VisualType.Kpi, Values = [new("rate")] }));
    }

    private sealed record Company(int Number, string Kind);
}
