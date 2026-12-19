namespace EasyBI.Tests;

/// <summary>The filters of a model reach the models related to it, through the values they have in common.</summary>
public class RelationTests
{
    private sealed record Country(string Code, string Continent);

    private sealed record Customer(int Id, string Name, string Country);

    private sealed record Sale(int? Customer, int Month, decimal Amount);

    private static readonly Country[] Countries = [new("FR", "Europe"), new("DE", "Europe"), new("JP", "Asia")];
    private static readonly Customer[] Customers = [new(1, "Ada", "FR"), new(2, "Bob", "DE"), new(3, "Cid", "JP"), new(4, "Dan", "FR")];
    private static readonly Sale[] Sales = [new(1, 1, 10m), new(1, 2, 20m), new(2, 1, 40m), new(3, 2, 80m), new(9, 1, 160m), new(null, 1, 320m)];

    // Counts what a model is asked for
    private sealed class Counted(ISemanticModel inner) : ISemanticModel
    {
        public int Queries { get; private set; }

        public ModelMetadata Metadata => inner.Metadata;

        public Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
        {
            Queries++;
            return inner.GetDataAsync(request, cancellationToken);
        }

        public Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) =>
            inner.GetDistinctValuesAsync(request, cancellationToken);
    }

    private readonly Counted _countries = new(SemanticModel.For(Countries, "countries").Column(c => c.Code));
    private readonly Counted _customers = new(SemanticModel.For(Customers, "customers").Column(c => c.Id).Count("Customers", "Customers"));
    private readonly Counted _sales = new(SemanticModel.For(Sales, "sales").Column(s => s.Customer, aggregation: Aggregation.None).Column(s => s.Month, aggregation: Aggregation.None));
    private readonly RelationContext _relations = new();
    private readonly FilterContext _filters = new();
    private readonly VariableContext _variables = new();

    public RelationTests()
    {
        _relations.Add(new("sales", "Customer", "customers", "Id"));
        _relations.Add(new("customers", "Country", "countries", "Code"));
    }

    private SetSource Source() => new(name => new[] { _countries, _customers, _sales }.FirstOrDefault(m => m.Metadata.Name == name))
    {
        Filters = model => _filters.Filters.Where(f => f.Model == model).Select(f => f.Filter),
        Relations = _relations,
    };

    private static VisualDefinition Of(string model, string value) => new() { Id = model, Model = model, Type = VisualType.Kpi, Values = [new(value)] };

    private async Task<double> Value(VisualDefinition visual)
    {
        var added = await _relations.FiltersAsync(visual.Model, m => _filters.FiltersFor(visual, m), Source(), _variables);
        var model = Source().Model(visual.Model)!;
        var applied = _filters.Apply(visual);
        var data = await model.GetDataAsync((applied with { Filters = [.. applied.Filters, .. added] }).ToDataRequest(model.Metadata));
        return Convert.ToDouble(data.Result.Rows.SingleOrDefault()?[0]);
    }

    private Task<double> Amount() => Value(Of("sales", "Amount"));

    private Task<double> CustomerCount() => Value(Of("customers", "Customers"));

    private static FilterSpec In(string field, params string?[] values) => new(field, FilterOperator.In, values);

    [Fact]
    public async Task A_filter_goes_from_the_one_side_to_the_many_side_only()
    {
        Assert.Equal(630, await Amount());
        Assert.Equal(0, _customers.Queries);

        _filters.SetFilter("customers", In("Country", "FR"));
        Assert.Equal(30, await Amount());

        _filters.Load([new("sales", In("Month", "2"))]);
        Assert.Equal((100d, 4d), (await Amount(), await CustomerCount()));
    }

    [Fact]
    public async Task A_relation_both_ways_keeps_the_rows_that_have_some_in_the_other_model()
    {
        var both = new RelationContext();
        both.Add(new("sales", "Customer", "customers", "Id") { BothWays = true });
        _filters.SetFilter("sales", In("Month", "2"));

        var added = await both.FiltersAsync("customers", m => _filters.FiltersFor(Of("customers", "Customers"), m), Source());

        // Those who bought in February; a sale without a customer designates none
        Assert.Equal(["1", "3"], Assert.Single(added).Values);
        _filters.SetFilter("sales", In("Month", "1"));
        added = await both.FiltersAsync("customers", m => _filters.FiltersFor(Of("customers", "Customers"), m), Source());
        Assert.Equal(["1", "2", "9"], Assert.Single(added).Values);
        Assert.True(both.Reaches("sales", "customers"));
    }

    [Fact]
    public async Task Filters_go_through_several_relations_and_add_up()
    {
        _filters.SetFilter("countries", In("Continent", "Europe"));
        Assert.Equal((70d, 3d), (await Amount(), await CustomerCount()));

        _filters.SetFilter("customers", In("Name", "Bob", "Cid"));
        Assert.Equal((40d, 1d), (await Amount(), await CustomerCount()));
        _filters.SetFilter("sales", In("Month", "2"));
        Assert.Equal(0, await Amount());

        Assert.True(_relations.Reaches("countries", "sales"));
        Assert.False(_relations.Reaches("sales", "countries"));
    }

    [Fact]
    public async Task Relations_in_a_circle_come_to_an_end()
    {
        var circle = new RelationContext();
        circle.Add(new("sales", "Customer", "customers", "Id") { BothWays = true });
        circle.Add(new("customers", "Country", "countries", "Code") { BothWays = true });
        circle.Add(new("countries", "Code", "sales", "Customer") { BothWays = true });

        Assert.Empty(await circle.FiltersAsync("sales", _ => [], Source()));
        Assert.True(circle.Reaches("countries", "sales"));
    }

    [Fact]
    public async Task Values_of_the_column_in_common_need_no_query()
    {
        _filters.SetFilter("customers", In("Id", "1", "2"));
        Assert.Equal(70, await Amount());

        Assert.Equal(0, _customers.Queries);
    }

    [Fact]
    public async Task Rows_that_the_filtered_model_does_not_know_follow_the_filters_that_keep_blank_values()
    {
        // 480: the sales without a customer, or of one that is not there
        async Task<double> With(string model, FilterSpec filter)
        {
            _filters.Load([new(model, filter)]);
            return await Amount();
        }

        Assert.Equal(600, await With("customers", new("Id", FilterOperator.NotIn, ["1"])));
        Assert.Equal(600, await With("customers", new("Country", FilterOperator.NotIn, ["FR"])));
        Assert.Equal(120, await With("customers", new("Country", FilterOperator.NotIn, ["FR", null])));
        Assert.Equal(510, await With("customers", In("Id", "1", null)));
        Assert.Equal(480, await With("customers", In("Country", [null])));
        Assert.Equal(510, await With("customers", FilterSpec.AnyOf([[In("Country", "FR")], [In("Country", [null])]])));
        // Through the customers
        Assert.Equal(150, await With("countries", In("Code", "FR", "DE", "JP")));
        Assert.Equal(560, await With("countries", new("Continent", FilterOperator.NotIn, ["Europe"])));

        // The other way round, a customer without a sale bought nothing, whatever the month
        var both = new RelationContext();
        both.Add(new("sales", "Customer", "customers", "Id") { BothWays = true });
        Assert.Equal(["1", "3"], Assert.Single(await both.FiltersAsync("customers", m => m == "sales" ? [new("Month", FilterOperator.NotIn, ["1"])] : [], Source())).Values);
    }

    private sealed record Day(DateTime Date, int Year, int MonthOfYear);

    private sealed record Visit(DateTime Date);

    // The same as a filter on the dates themselves: a leap year, shorter months, a year under way
    [Theory]
    [InlineData(2025, 0, DateGrain.None)]
    [InlineData(2025, 2, DateGrain.None)]
    [InlineData(2024, 2, DateGrain.None)]
    [InlineData(2026, 0, DateGrain.None)]
    [InlineData(2025, 0, DateGrain.Month)]
    [InlineData(2026, 0, DateGrain.Month)]
    public async Task Comparisons_over_time_follow_a_calendar(int year, int month, DateGrain grain)
    {
        var first = new DateTime(2023, 1, 1);
        var days = Enumerable.Range(0, 1461).Select(i => first.AddDays(i)).ToList();
        var calendar = SemanticModel.For(days.Select(d => new Day(d, d.Year, d.Month)), "calendar")
            .Column(d => d.Year, aggregation: Aggregation.None).Column(d => d.MonthOfYear, aggregation: Aggregation.None);
        // A visit a day, until the 19th of December 2026
        var today = new DateTime(2026, 12, 19);
        var visits = SemanticModel.For(days.Where(d => d <= today).Select(d => new Visit(d)), "visits").Count("Visits", "Visits");
        var relations = new RelationContext();
        relations.Add(new("visits", "Date", "calendar", "Date"));
        FilterSpec[] filters = [In("Year", $"{year}"), .. month == 0 ? (FilterSpec[])[] : [In("MonthOfYear", $"{month}")]];
        var through = await relations.FiltersAsync("visits", _ => filters, new(_ => calendar));
        var direct = month == 0 ? new FilterSpec("Date", FilterOperator.In, [$"{year}"], DateGrain.Year) : new FilterSpec("Date", FilterOperator.In, [$"{year}{month:00}"], DateGrain.Month);

        async Task<string> Compared(IReadOnlyList<FilterSpec> kept)
        {
            var visual = new VisualDefinition
            {
                Model = "visits",
                Type = VisualType.Table,
                Axis = grain == DateGrain.None ? [] : [new("Date", grain)],
                Values =
                [
                    new("Visits"),
                    new("Visits") { Time = MeasureTime.PreviousYear },
                    new("Visits") { Time = new MeasureTime { Period = TimeIds.PreviousPeriod } },
                    new("Visits") { Time = MeasureTime.YearToDate },
                ],
                Filters = kept,
            };
            var data = await visits.GetDataAsync(visual.ToDataRequest(visits.Metadata) with { Today = today });
            return string.Join("\n", data.Result.Rows.Select(r => string.Join(" ", r)));
        }

        Assert.Equal(await Compared([direct]), await Compared(through));
    }

    [Theory]
    // Parts of months, up to the 15th and up to the end of a month
    [InlineData("2025-02-10", "2025-03-15", false, 12, 35)]
    [InlineData("2025-02-10", "2025-03-15", false, 1, 37)]
    [InlineData("2025-02-10", "2025-02-28", false, 12, 20)]
    [InlineData("2025-02-10", "2025-02-28", false, 1, 22)]
    // A few days stay the same number of days
    [InlineData("2025-02-28", "2025-02-28", false, 12, 1)]
    [InlineData("2025-02-27", "2025-02-28", false, 1, 2)]
    // A year under way, with a calendar that only has its Mondays
    [InlineData("2026-01-01", "2026-12-31", true, 12, 37)]
    public async Task Days_in_a_row_move_as_a_period(string from, string to, bool mondays, int months, int expected)
    {
        var (start, end) = (DateTime.Parse(from), DateTime.Parse(to));
        var days = Enumerable.Range(0, (end - start).Days + 1).Select(i => start.AddDays(i)).Where(d => !mondays || d.DayOfWeek == DayOfWeek.Monday);
        var visits = SemanticModel.For(Enumerable.Range(0, 1200).Select(i => new Visit(new DateTime(2023, 6, 1).AddDays(i))), "visits").Count("Visits", "Visits");
        var visual = new VisualDefinition
        {
            Model = "visits",
            Type = VisualType.Table,
            Values = [new("Visits") { Time = new MeasureTime { Period = TimeIds.Offset, Count = months, Unit = TimeUnit.Month } }],
            Filters = [In("Date", [.. days.Select(d => d.ToString("yyyy-MM-dd"))])],
        };

        var data = await visits.GetDataAsync(visual.ToDataRequest(visits.Metadata) with { Today = new(2026, 9, 16) });

        Assert.Equal(expected, Convert.ToInt32(data.Result.Rows.Single()[0]));
    }

    // The day after a period may move to a shorter month: the last day itself still counts
    [Theory]
    [InlineData("2025-03-27", 27)]
    [InlineData("2025-03-28", 28)]
    [InlineData("2025-03-29", 28)]
    [InlineData("2025-03-30", 28)]
    [InlineData("2025-03-31", 28)]
    public async Task A_month_under_way_is_compared_with_as_many_days_of_a_shorter_one(string today, int expected)
    {
        var visits = SemanticModel.For(Enumerable.Range(0, 90).Select(i => new Visit(new DateTime(2025, 1, 1).AddDays(i))), "visits").Count("Visits", "Visits");
        var visual = new VisualDefinition
        {
            Model = "visits",
            Type = VisualType.Table,
            Values = [new("Visits") { Time = new MeasureTime { Period = TimeIds.Offset, Count = 1, Unit = TimeUnit.Month } }],
            Filters = [PeriodFilters.Relative("Date", FilterOperator.Current, DateGrain.Month, 1)],
        };

        var data = await visits.GetDataAsync(visual.ToDataRequest(visits.Metadata) with { Today = DateTime.Parse(today) });

        Assert.Equal(expected, Convert.ToInt32(data.Result.Rows.Single()[0]));
    }

    [Fact]
    public async Task A_filter_may_go_up_to_the_last_date_there_is()
    {
        var visits = SemanticModel.For([new Visit(new(2025, 1, 5)), new Visit(new(2026, 1, 5)), new Visit(new(9999, 12, 31))], "visits").Count("Visits", "Visits");
        FilterSpec[] filters =
        [
            In("Date", "2026-01-05", "9999-12-31"), PeriodFilters.Between("Date", new(2026, 1, 1), DateOnly.MaxValue),
            In("Date", "2026", "9999") with { Grain = DateGrain.Year }, In("Date", "202601", "999912") with { Grain = DateGrain.Month },
        ];
        foreach (var filter in filters)
        {
            foreach (var time in new[] { MeasureTime.PreviousYear, MeasureTime.YearToDate })
            {
                var visual = new VisualDefinition { Model = "visits", Type = VisualType.Table, Axis = [new("Date", DateGrain.Month)], Values = [new("Visits"), new("Visits") { Time = time }], Filters = [filter] };
                var data = await visits.GetDataAsync(visual.ToDataRequest(visits.Metadata) with { Today = new(2026, 9, 16) });
                Assert.Equal(1, Convert.ToInt32(data.Result.Rows[0][2]));
            }
        }
    }

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("9999-12-10")]
    public async Task The_last_date_there_is_can_be_left_out(string last)
    {
        var visits = SemanticModel.For([new Visit(new(2025, 1, 5)), new Visit(new(2026, 1, 5))], "visits").Count("Visits", "Visits");
        var visual = new VisualDefinition
        {
            Model = "visits",
            Type = VisualType.Table,
            Axis = [new("Date", DateGrain.Year)],
            Values = [new("Visits") { Time = MeasureTime.PreviousYear }],
            Filters = [new("Date", FilterOperator.NotIn, [last])],
        };

        var data = await visits.GetDataAsync(visual.ToDataRequest(visits.Metadata));

        Assert.Equal([null, 1d], data.Result.Rows.Select(r => r[1]));
    }

    [Fact]
    public async Task Two_models_of_the_same_name_do_not_share_their_keys()
    {
        SetSource Of(params Customer[] customers) => new(name => name == "customers" ? SemanticModel.For(customers, name).Column(c => c.Id) : null);
        Task<IReadOnlyList<FilterSpec>> Filters(SetSource source) => _relations.FiltersAsync("sales", m => m == "customers" ? [In("Country", "FR")] : [], source);

        Assert.Equal(["1"], Assert.Single(await Filters(Of(new Customer(1, "Ada", "FR")))).Values);
        Assert.Equal(["2"], Assert.Single(await Filters(Of(new Customer(2, "Bob", "FR")))).Values);
    }

    private sealed record Keys(decimal Number, double Real, long Long, DateTime Time, DateOnly Day, string Text);

    private sealed record Rows(int Number, Guid Text, DateOnly Time, DateTime Day, decimal Real, int Long);

    [Theory]
    [InlineData("Number", 2)]
    [InlineData("Real", 2)]
    [InlineData("Long", 1)]
    [InlineData("Time", 1)]
    [InlineData("Day", 2)]
    [InlineData("Text", 1)]
    public async Task Columns_of_different_types_have_values_in_common(string field, int expected)
    {
        var id = Guid.NewGuid();
        // Wider than the column on the other side: 5 billion, a time, a text
        Keys[] keys = [new(1.0m, 1e16, 1, new(2024, 1, 5), new(2024, 1, 5), id.ToString()), new(2.00m, 0.5, 5_000_000_000, new(2024, 1, 6, 8, 0, 0), new(2024, 1, 6), "none")];
        Rows[] rows = [new(1, id, new(2024, 1, 5), new(2024, 1, 5), 1e16m, 1), new(2, Guid.NewGuid(), new(2024, 1, 6), new(2024, 1, 6), 0.5m, 2), new(3, Guid.NewGuid(), new(2024, 1, 7), new(2024, 1, 7), 3m, 3)];
        var one = SemanticModel.For(keys, "keys").Column(k => k.Number, aggregation: Aggregation.None).Column(k => k.Real, aggregation: Aggregation.None).Column(k => k.Long, aggregation: Aggregation.None);
        var many = SemanticModel.For(rows, "rows").Count("Rows", "Rows");
        var relations = new RelationContext();
        relations.Add(new("rows", field, "keys", field));
        // Keeps every key, and no row without one
        var filter = new FilterSpec("Number", FilterOperator.NotIn, ["9", null]);

        var added = await relations.FiltersAsync("rows", model => model == "keys" ? [filter] : [], new(name => name == "keys" ? one : many));
        var result = await many.ExecuteAsync(new([], [new("Rows")], added));

        Assert.Equal(expected, Convert.ToInt32(result.Rows.Single()[0]));
    }

    [Theory]
    [InlineData("2024-01-05")]
    [InlineData("2024-01-05T00:00:00.0000000")]
    [InlineData("2024-01-05T00:00:00.0000000+05:00")]
    [InlineData("2024-01-05T00:00:00.0000000-11:00")]
    public void A_day_reads_a_date_written_with_a_time(string text) =>
        Assert.Equal(new DateOnly(2024, 1, 5), InvariantValue.Parse(text, typeof(DateOnly)));

    [Fact]
    public async Task The_keys_are_asked_for_once_until_the_data_change()
    {
        _filters.SetFilter("customers", In("Country", "FR"));
        await Amount();
        await Amount();
        Assert.Equal(1, _customers.Queries);

        _relations.Refresh();
        await Amount();
        Assert.Equal(2, _customers.Queries);
    }

    [Fact]
    public async Task An_element_picked_in_a_visual_filters_those_of_the_related_models()
    {
        var byCountry = new VisualDefinition { Id = "by country", Model = "customers", Axis = [new("Country")], Values = [new("Customers")] };
        var drawn = await VisualPipeline.DescribeAsync(_customers, byCountry);

        _filters.Select(drawn, new CategorySelection(0));

        // Germany
        Assert.Equal(40, await Amount());
        Assert.Equal(1, await CustomerCount());
        Assert.Empty(_filters.FiltersFor(byCountry, "customers"));
    }

    [Fact]
    public async Task A_filter_on_the_groups_of_the_visuals_stays_in_its_model()
    {
        _filters.SetFilter("customers", NumericFilters.Compare("Customers", FilterOperator.GreaterThan, 1));

        Assert.Equal(630, await Amount());
    }

    [Fact]
    public async Task Variables_filter_the_related_models_and_are_filtered_by_them()
    {
        _variables.Load([
            new() { Name = "Country", Formula = "\"FR\"", Value = "DE" },
            new() { Name = "Best", Model = "sales", Formula = "SELECT TOP 1 [Customer] ORDER BY [Amount] DESC" },
            new() { Name = "Total", Model = "sales", Formula = "SUM([Amount])" },
        ]);
        _filters.SetFilter("customers", In("Country", VariableReferences.Reference("Country")));
        Assert.Equal(40, await Amount());
        // Computed over the sales of the customers kept
        Assert.Equal(["2"], await _variables.MembersAsync("Best", Source()));
        Assert.Equal("40", await _variables.ValueAsync("Total", Source()));

        // A filter that needs the variable does not apply to its own data
        _filters.Load([new("customers", In("Id", VariableReferences.Reference("Best")))]);
        Assert.NotEmpty(await _variables.MembersAsync("Best", Source()));
        Assert.Equal("630", await _variables.ValueAsync("Total", Source()));
    }

    [Fact]
    public void Two_models_are_related_once()
    {
        Assert.Throws<ArgumentException>(() => _relations.Add(new("sales", "Customer", "customers", "Name")));
        Assert.Throws<ArgumentException>(() => _relations.Add(new("customers", "Id", "sales", "Customer")));
        Assert.Throws<ArgumentException>(() => _relations.Add(new("sales", "Customer", "sales", "Month")));
    }

    [Fact]
    public async Task A_model_that_the_application_did_not_register_filters_nothing()
    {
        _filters.SetFilter("customers", In("Country", "FR"));

        Assert.Empty(await _relations.FiltersAsync("sales", m => _filters.FiltersFor(Of("sales", "Amount"), m), new SetSource(_ => null)));
    }
}
