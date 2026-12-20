using System.Globalization;

namespace EasyBI.Tests;

/// <summary>Columns computed from a related model: the revenue of each customer, the country of the customer of each sale.</summary>
public class RelatedColumnTests
{
    private sealed record Country(string Code, string Continent, DateTime Since);

    private sealed record Customer(int Id, string Name, string? Country, int Age);

    private sealed record Sale(int? Customer, string Product, DateTime Date, decimal Amount);

    private static readonly Country[] Countries = [new("FR", "Europe", new(1958, 1, 1)), new("DE", "Europe", new(1990, 1, 1)), new("JP", "Asia", new(1947, 1, 1))];

    // Eve has no country, and Dan no sale
    private static readonly Customer[] Customers = [new(1, "Ada", "FR", 30), new(2, "Bob", "DE", 40), new(3, "Cid", "JP", 50), new(4, "Dan", "FR", 60), new(5, "Eve", null, 70)];

    private static readonly Sale[] Sales =
    [
        new(1, "Bike", new(2024, 1, 5), 10m), new(1, "Lock", new(2025, 1, 5), 20m), new(2, "Bike", new(2025, 1, 6), 40m), new(3, "Lock", new(2025, 2, 7), 80m),
        new(5, "Bike", new(2025, 2, 8), 5m), new(9, "Bike", new(2025, 3, 1), 160m), new(null, "Lock", new(2025, 3, 2), 320m),
    ];

    private static readonly ReportColumn Revenue = new() { Name = "revenue", Caption = "Revenue", Model = "customers", From = new("sales", "Amount", DataType.Number) };
    private static readonly ReportColumn Continent = new() { Name = "continent", Caption = "Continent", Model = "sales", From = new("countries", "Continent", DataType.Text) };

    /// <summary>What an application holds: its models with the columns of the report, and their relations.</summary>
    private sealed class Report
    {
        private readonly Dictionary<string, QuerySemanticModel> _models;
        private readonly RelationContext _relations = new();

        public Report(params ReportColumn[] columns)
        {
            _models = new QuerySemanticModel[]
            {
                SemanticModel.For(Read().AsQueryable(), "sales", "Sales").Count("Number", "Count").Measure(g => g.Select(s => s.Product).Distinct().Count(), "Products", "Products")
                    .Measure(g => g.Max(s => s.Date), "Last", "Last"),
                SemanticModel.For(Customers, "customers", "Customers").Column(c => c.Id).Count("Number", "Count"),
                SemanticModel.For(Countries, "countries", "Countries").Column(c => c.Code),
            }.ToDictionary(m => m.Metadata.Name);
            _relations.Add(new("sales", "Customer", "customers", "Id"));
            _relations.Add(new("customers", "Country", "countries", "Code"));
            Columns.Source = () => new SetSource(Model) { Measures = Measures.Measures, Relations = _relations };
            Columns.Load(columns);
        }

        private IEnumerable<Sale> Read()
        {
            Asked++;
            foreach (var sale in Sales) yield return sale;
        }

        /// <summary>How many times the sales were read.</summary>
        public int Asked { get; private set; }

        public ColumnContext Columns { get; } = new();

        public MeasureContext Measures { get; } = new();

        public RelationContext Relations => _relations;

        public RelatedSemanticModel? Model(string name) =>
            _models.TryGetValue(name, out var model) ? new((QuerySemanticModel)Columns.Apply(model), _relations, n => _models.TryGetValue(n, out var other) ? Columns.Apply(other) : null) : null;

        public async Task<string> Ask(string model, AnalyticQuery query) => Text(await Model(model)!.ExecuteAsync(query));
    }

    private static string Text(ResultSet result) =>
        string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture) is { Length: > 0 } text ? text : "-"))));

    [Fact]
    public async Task Each_customer_has_the_revenue_of_its_sales()
    {
        var report = new Report(Revenue);

        Assert.Equal("Ada 30; Bob 40; Cid 80; Dan -; Eve 5", await report.Ask("customers", new([new("Name"), new("revenue")], [])));
        // Grouped by, aggregated and filtered like any column
        Assert.Equal("- 1; 5 1; 30 1; 40 1; 80 1", await report.Ask("customers", new([new("revenue")], [new("Count")])));
        Assert.Equal("- 5; DE 40; FR 30; JP 80", await report.Ask("customers", new([new("Country")], [new("revenue")])));
        Assert.Equal("Bob; Cid", await report.Ask("customers", new([new("Name")], [], [new("revenue", FilterOperator.GreaterThan, ["30"])])));
        Assert.Equal("Dan", await report.Ask("customers", new([new("Name")], [], [new("revenue", FilterOperator.In, [null])])));
        Assert.Equal([null, 5d, 30d, 40d, 80d], (await report.Model("customers")!.GetDistinctValuesAsync(new("revenue"))).Values);
    }

    [Fact]
    public async Task Each_sale_has_the_column_of_the_model_its_customer_leads_to()
    {
        var report = new Report(Continent, new() { Name = "since", Caption = "Since", Model = "sales", From = new("countries", "Since", DataType.Date) });

        Assert.Equal("- 485; Asia 80; Europe 70", await report.Ask("sales", new([new("continent")], [new("Amount")])));
        Assert.Equal("- 485; 1947 80; 1958 30; 1990 40", await report.Ask("sales", new([new("since", DateGrain.Year)], [new("Amount")])));
    }

    [Fact]
    public async Task Columns_are_made_from_those_of_a_related_model()
    {
        var report = new Report(Revenue, Continent,
            new() { Name = "bins", Caption = "Bins", Model = "customers", Field = "revenue", Bins = new(50) },
            new() { Name = "size", Caption = "Size", Model = "customers", Formula = "IF(ISBLANK([revenue]); \"None\"; IF([revenue] >= 40; \"Large\"; \"Small\"))" },
            new() { Name = "perYear", Caption = "Per year", Model = "customers", Formula = "[revenue] / [Age]" },
            new() { Name = "zone", Caption = "Zone", Model = "sales", Field = "continent", Groups = new() { Groups = [new("Old world", ["Europe", "Asia"])], Others = "Elsewhere" } });

        Assert.Equal("- 1; 0 3; 50 1", await report.Ask("customers", new([new("bins")], [new("Count")])));
        Assert.Equal("Large 2; None 1; Small 2", await report.Ask("customers", new([new("size")], [new("Count")])));
        Assert.Equal("Ada 1; Bob 1", await report.Ask("customers", new([new("Name")], [new("perYear")], [new("perYear", FilterOperator.Range, ["1", "1"])])));
        Assert.Equal("Elsewhere 485; Old world 150", await report.Ask("sales", new([new("zone")], [new("Amount")])));
        // The sales by the size of their customer: a column of the customers like the others
        Assert.Equal("Large 120; Small 35; - 480", await report.Ask("sales", new([new("customers.size")], [new("Amount")])));
        Assert.Equal("Bike 40; Lock 80", await report.Ask("sales", new([new("Product")], [new("Amount")], [new("customers.size", FilterOperator.In, ["Large"])])));
    }

    [Fact]
    public async Task The_filters_of_the_page_do_not_change_the_column()
    {
        var report = new Report(Revenue);
        // The customers of 2024: Ada, with her revenue of every year
        var shown = await report.Ask("sales", new([new("customers.revenue")], [new("Amount")], [new("Date", FilterOperator.In, ["2024"], DateGrain.Year)]));
        Assert.Equal("30 10", shown);
    }

    [Fact]
    public async Task Measures_give_one_value_for_each_row()
    {
        var report = new Report(
            new ReportColumn() { Name = "products", Caption = "Products", Model = "customers", From = new("sales", "Products", DataType.Number) },
            new ReportColumn() { Name = "different", Caption = "Different", Model = "countries", From = new("sales", "Product", DataType.Number, Aggregation.DistinctCount) },
            new ReportColumn() { Name = "basket", Caption = "Basket", Model = "customers", From = new("sales", "calc", DataType.Number) });
        report.Measures.Load([new() { Name = "calc", Caption = "Basket", Model = "sales", Formula = "[total] / [Count]" }, new() { Name = "total", Caption = "Total", Model = "sales", Formula = "SUM([Amount]) * 2" }]);

        Assert.Equal("Ada 2 30; Bob 1 80; Cid 1 160; Dan 0 0; Eve 1 10", await report.Ask("customers", new([new("Name")], [new("products"), new("basket")])));
        // A measure in C# cannot be added up by country
        var refused = await Assert.ThrowsAsync<VisualQueryException>(() => report.Ask("countries", new([new("Code")], [new("different")])));
        Assert.Contains("Product", refused.Message);
        // Another definition, another answer
        report.Measures.Set(new() { Name = "total", Caption = "Total", Model = "sales", Formula = "SUM([Amount])" });
        Assert.Equal("Ada 15", await report.Ask("customers", new([new("Name")], [new("basket")], Top: 1)));
    }

    [Fact]
    public async Task The_related_model_is_asked_once_until_the_data_change()
    {
        var report = new Report(Revenue);
        await report.Ask("customers", new([new("revenue")], []));
        await report.Ask("customers", new([new("Name")], [new("revenue")]));
        var asked = report.Asked;
        await report.Ask("customers", new([new("Country")], [new("revenue")]));
        Assert.Equal(asked, report.Asked);

        report.Relations.Refresh();
        await report.Ask("customers", new([new("revenue")], []));
        Assert.True(report.Asked > asked);
    }

    [Fact]
    public async Task The_filters_on_a_column_follow_the_measure_it_comes_from()
    {
        var report = new Report(
            new ReportColumn() { Name = "basket", Caption = "Basket", Model = "customers", From = new("sales", "calc", DataType.Number) },
            new ReportColumn() { Name = "size", Caption = "Size", Model = "customers", Formula = "IF([basket] >= 40; \"Large\"; \"Small\")" },
            new ReportColumn() { Name = "half", Caption = "Half", Model = "sales", Formula = "[Amount] / 2" });
        CalculatedMeasure Calc(string formula) => new() { Name = "calc", Caption = "Basket", Model = "sales", Formula = formula };
        FilterSpec large = new("size", FilterOperator.In, ["Large"]);
        async Task<string> Kept()
        {
            // The filters of the page, as a visual of the sales alone gets them
            var filters = await report.Relations.FiltersAsync("sales", m => m == "customers" ? [large] : [], report.Columns.Source!());
            var alone = await report.Ask("sales", new([], [new("Amount")], filters));
            // And a visual that has both models
            Assert.Equal(alone, await report.Ask("sales", new([], [new("Amount")], [large with { Field = "customers.size" }])));
            return alone;
        }

        report.Measures.Set(Calc("SUM([half]) * 2"));
        Assert.Equal("120", await Kept());
        report.Measures.Set(Calc("SUM([half]) * 4"));
        Assert.Equal("150", await Kept());
        // A column of the sales that the measure reads
        report.Columns.Set(new() { Name = "half", Caption = "Half", Model = "sales", Formula = "[Amount] / 8" });
        Assert.Equal("80", await Kept());
    }

    [Fact]
    public async Task Several_paths_to_the_related_model_are_refused_even_once_it_was_asked()
    {
        ReportColumn amount = new() { Name = "amount", Caption = "Amount", Model = "countries", From = new("sales", "Amount", DataType.Number) };
        var report = new Report(amount, Continent);
        Assert.Null(report.Columns.ProblemOf(amount));
        Assert.Equal("DE 40; FR 30; JP 80", await report.Ask("countries", new([new("Code")], [new("amount")])));
        await report.Ask("sales", new([new("continent")], []));

        // The country of the customer, or the one where the product is made
        report.Relations.Add(new("sales", "Product", "countries", "Code"));
        foreach (var column in new[] { amount, Continent })
        {
            Assert.Contains("several paths", report.Columns.ProblemOf(column));
            await Assert.ThrowsAsync<VisualQueryException>(() => report.Ask(column.Model, new([new(column.Name)], [])));
        }
    }

    [Fact]
    public void A_server_on_the_way_gives_no_column()
    {
        var report = new Report();
        var server = new Remote(SemanticModel.For(Customers, "customers", "Customers"), r => r);
        var columns = new ColumnContext { Source = () => new SetSource(m => m == "customers" ? server : report.Model(m)) { Relations = report.Relations } };
        Assert.Contains("Customers", columns.ProblemOf(Continent));
        Assert.Contains("Customers", columns.ProblemOf(new() { Name = "c", Model = "countries", From = new("sales", "Amount", DataType.Number) }));
        // It has its keys in the sales
        Assert.Null(columns.ProblemOf(Revenue));
    }

    private sealed record Visit(DateTimeOffset Day, double Count);

    private sealed record CalendarDay(DateTime Day, string Season);

    [Fact]
    public async Task Days_are_the_same_ones_in_every_time_zone()
    {
        Visit[] visits = [new(new(2024, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)), 3), new(new(2024, 1, 1, 0, 0, 0, TimeSpan.FromHours(-9)), 4), new(new(2024, 7, 1, 0, 0, 0, TimeSpan.Zero), 5)];
        CalendarDay[] days = [new(new(2024, 1, 1), "Winter"), new(new(2024, 7, 1), "Summer"), new(new(2024, 7, 2), "Summer")];
        var relations = new RelationContext();
        relations.Add(new("visits", "Day", "calendar", "Day"));
        var columns = new ColumnContext();
        columns.Load([
            new() { Name = "visits", Caption = "Visits", Model = "calendar", From = new("visits", "Count", DataType.Number) },
            new() { Name = "season", Caption = "Season", Model = "visits", From = new("calendar", "Season", DataType.Text) }]);
        var models = new QuerySemanticModel[] { SemanticModel.For(visits, "visits"), SemanticModel.For(days, "calendar") }.ToDictionary(m => m.Metadata.Name, m => (QuerySemanticModel)columns.Apply(m));
        columns.Source = () => new SetSource(name => models[name]) { Relations = relations };

        Assert.Equal("Summer 5; Winter 7", Text(await models["calendar"].ExecuteAsync(new([new("Season")], [new("visits")]))));
        Assert.Equal("Summer 5; Winter 7", Text(await models["visits"].ExecuteAsync(new([new("season")], [new("Count")]))));
    }

    [Fact]
    public async Task What_cannot_be_computed_is_explained()
    {
        static ReportColumn Column(string model, RelatedValue from) => new() { Name = "c", Caption = "Mine", Model = model, From = from };
        var report = new Report(
            new ReportColumn() { Name = "loop", Caption = "Loop", Model = "sales", Formula = "[back] + 1" },
            new ReportColumn() { Name = "back", Caption = "Back", Model = "sales", From = new("customers", "c", DataType.Number) });
        report.Measures.Load([new() { Name = "calc", Caption = "Calc", Model = "sales", Formula = "SUM([Amount]) * [@Rate]" }]);

        async Task Refused(ReportColumn column, string text)
        {
            Assert.Contains(text, report.Columns.ProblemOf(column));
            report.Columns.Set(column);
            var thrown = await Assert.ThrowsAsync<VisualQueryException>(() => report.Ask(column.Model, new([new("c")], [])));
            Assert.Contains(text, thrown.Message);
            report.Columns.Remove(column.Model, column.Name);
        }

        await Refused(Column("customers", new("stock", "Amount", DataType.Number)), "no relation");
        await Refused(Column("customers", new("sales", "Gone", DataType.Number)), "no longer has");
        await Refused(Column("sales", new("customers", "Name", DataType.Number)), "holds something else");
        await Refused(Column("sales", new("customers", "Count", DataType.Number)), "a single one");
        await Refused(Column("sales", new("customers", "Age", DataType.Number, Aggregation.Sum)), "a single one");
        await Refused(Column("customers", new("sales", "calc", DataType.Number)), "variables");
        await Refused(Column("customers", new("sales", "loop", DataType.Number)), "computed from itself");
        // A measure in C# says it gives a number: known once it is asked
        report.Columns.Set(Column("customers", new("sales", "Last", DataType.Number)));
        Assert.Contains("Last", (await Assert.ThrowsAsync<VisualQueryException>(() => report.Ask("customers", new([new("c")], [])))).Message);
        report.Columns.Remove("customers", "c");
        Assert.Null(report.Columns.ProblemOf(Column("customers", new("sales", "Amount", DataType.Number))));
        Assert.Equal((RelationSide.One, RelationSide.Many, (RelationSide?)null), (report.Relations.SideOf("sales", "countries"), report.Relations.SideOf("countries", "sales"), report.Relations.SideOf("sales", "stock")));
    }

    [Fact]
    public async Task A_server_gets_the_values_with_the_definition()
    {
        VisualDataRequest? sent = null;
        var server = new Remote(SemanticModel.For(Customers, "customers"), request => sent = DataSerializer.DeserializeRequest(DataSerializer.Serialize(request)));
        var report = new Report();
        var relations = report.Relations;
        // A model that runs queries answers here, what another one would on a server
        var columns = new ColumnContext { Source = () => new SetSource(report.Model) { Relations = relations } };
        columns.Load([Revenue]);
        var visual = new VisualDefinition { Model = "customers", Type = VisualType.Bar, Axis = [new("Name")], Values = [new("revenue")] };

        var data = await columns.Apply((ISemanticModel)server).GetDataAsync(new VisualDataRequest(visual));
        Assert.Equal("Ada 30; Bob 40; Cid 80; Dan 0; Eve 5", Text(data.Result));
        var values = Assert.Single(sent!.Columns).Values!;
        Assert.Equal(("Id", "1 2 3 5", "30 40 80 5"), (values.Key, string.Join(" ", values.Keys), string.Join(" ", values.Values)));
    }

    private sealed class Remote(QuerySemanticModel model, Func<VisualDataRequest, VisualDataRequest> send) : ISemanticModel
    {
        public ModelMetadata Metadata => model.Metadata;

        public Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default) => model.GetDataAsync(send(request), cancellationToken);

        public Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) => model.GetDistinctValuesAsync(request, cancellationToken);
    }

    [Fact]
    public async Task Copied_visuals_bring_what_their_columns_come_from()
    {
        var basket = new ReportColumn { Name = "basket", Caption = "Basket", Model = "customers", From = new("sales", "calc", DataType.Number) };
        var bins = new ReportColumn { Name = "bins", Caption = "Bins", Model = "customers", Field = "basket", Bins = new(10) };
        var half = new ReportColumn { Name = "half", Caption = "Half", Model = "sales", Formula = "[Amount] / 2" };
        var report = new Report(half, Revenue, basket, bins);
        CalculatedMeasure Calc(string formula) => new() { Name = "calc", Caption = "Basket", Model = "sales", Formula = formula };
        report.Measures.Load([Calc("SUM([half]) / [Count]"), new() { Name = "other", Caption = "Other", Model = "sales", Formula = "SUM([Amount])" }]);
        ModelMetadata? Metadata(Report of, string name) => of.Model(name)?.Metadata;
        var copied = VisualTransfer.Copy([new() { Model = "customers", Axis = [new("bins")], Values = [new("Count")] }], report.Measures, m => Metadata(report, m), columns: report.Columns);

        // Where its name is another measure
        var target = new Report();
        target.Measures.Load([Calc("SUM([Amount])")]);
        var pasted = Assert.Single(VisualTransfer.Paste(copied, target.Measures, m => target.Model(m) is not null, m => Metadata(target, m), columns: target.Columns));
        Assert.Equal(["half", "basket", "bins"], target.Columns.Columns.Select(c => c.Name));
        Assert.Equal(2, target.Measures.Measures.Count);
        Assert.Equal("- 1; 0 2; 20 1; 40 1", await target.Ask("customers", new([pasted.Visual.Axis[0]], [new("Count")])));
        Assert.Equal("SUM([Amount])", target.Measures.Find("sales", "calc")!.Formula);
    }

    [Fact]
    public void Pasted_visuals_leave_the_measures_that_no_added_column_needs()
    {
        var report = new Report(new ReportColumn { Name = "basket", Caption = "Basket", Model = "customers", From = new("sales", "calc", DataType.Number) });
        CalculatedMeasure Calc(string formula) => new() { Name = "calc", Caption = "Basket", Model = "sales", Formula = formula };
        report.Measures.Load([Calc("SUM([Amount]) / [Count]")]);
        VisualDefinition customers = new() { Model = "customers", Axis = [new("Name")], Values = [new("basket")] };
        VisualDefinition sales = new() { Model = "sales", Axis = [new("Product")], Values = [new("Amount")] };
        var copied = VisualTransfer.Copy([customers, sales], report.Measures, m => report.Model(m)?.Metadata, columns: report.Columns);
        Assert.Contains("SUM([Amount]) / [Count]", copied);

        // Without the customers, the measure of the sales has no use
        var target = new Report();
        Func<string, ModelMetadata?> metadata = m => target.Model(m)?.Metadata;
        Assert.Single(VisualTransfer.Paste(copied, target.Measures, m => m == "sales", metadata, columns: target.Columns));
        Assert.Equal((0, 0), (target.Columns.Columns.Count, target.Measures.Measures.Count));

        // Pasted again where another measure has its name: the column is there, with its measure
        target.Measures.Load([Calc("SUM([Amount])")]);
        for (var i = 0; i < 2; i++) VisualTransfer.Paste(copied, target.Measures, _ => true, metadata, columns: target.Columns);
        Assert.Equal((1, 2), (target.Columns.Columns.Count, target.Measures.Measures.Count));
    }

    [Fact]
    public void A_report_is_checked_with_the_models_its_columns_come_from()
    {
        var report = new Report();
        IReadOnlyList<string> Check(params ReportColumn[] columns) => ReportValidator.Validate(new() { Columns = columns }, new[] { "sales", "customers", "countries" }.Select(m => report.Model(m)!.Metadata));

        Assert.Empty(Check(Revenue, Continent));
        Assert.Contains("stock", Assert.Single(Check(Revenue with { From = new("stock", "Amount", DataType.Number) })));
        Assert.Contains("Gone", Assert.Single(Check(Revenue with { From = new("sales", "Gone", DataType.Number) })));
    }

    [Fact]
    public void A_report_keeps_the_definition_without_the_values()
    {
        var json = ReportSerializer.Serialize(new() { Columns = [Revenue, Continent] });
        Assert.DoesNotContain("\"values\"", json);
        Assert.Equal([Revenue, Continent], ReportSerializer.Deserialize(json).Columns);
    }
}
