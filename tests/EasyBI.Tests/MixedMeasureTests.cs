using System.Globalization;

namespace EasyBI.Tests;

/// <summary>Measures whose formula reads several models: the sales over their budget.</summary>
public class MixedMeasureTests
{
    private sealed record Country(string Code, string Continent);

    private sealed record Sale(string? Country, string Product, DateTime Date, decimal Amount, int Quantity);

    private sealed record Budget(string Country, DateTime Month, decimal Amount);

    private static readonly Country[] Countries = [new("FR", "Europe"), new("DE", "Europe"), new("JP", "Asia"), new("US", "America")];

    private static readonly Sale[] Sales =
    [
        new("FR", "Bike", new(2024, 1, 5), 10m, 1), new("FR", "Lock", new(2025, 1, 5), 20m, 2), new("DE", "Bike", new(2025, 1, 6), 40m, 4), new("JP", "Lock", new(2025, 2, 7), 80m, 8),
    ];

    private static readonly Budget[] Budgets = [new("FR", new(2025, 1, 1), 100m), new("FR", new(2024, 1, 1), 50m), new("DE", new(2025, 1, 1), 50m), new("US", new(2025, 2, 1), 7m)];

    private static readonly QuerySemanticModel[] Models =
    [
        SemanticModel.For(Sales, "sales", "Sales").Count("Number of sales", "Count").Measure("[Amount] / [Quantity]", "Price", "Price"),
        SemanticModel.For(Countries, "countries", "Countries").Column(c => c.Code),
        SemanticModel.For(Budgets, "budgets", "Budget").Measure(g => g.Select(b => b.Country).Distinct().Count(), "Places", "Places"),
    ];

    private readonly MeasureContext _measures = new();

    private static RelationContext Relations()
    {
        var relations = new RelationContext();
        relations.Add(new("sales", "Country", "countries", "Code"));
        relations.Add(new("budgets", "Country", "countries", "Code"));
        return relations;
    }

    private static RelatedSemanticModel Of(string name)
    {
        return new(Models.Single(m => m.Metadata.Name == name), Relations(), n => Models.FirstOrDefault(m => m.Metadata.Name == n));
    }

    private static CalculatedMeasure Measure(string name, string formula, string model = "sales") => new() { Name = name, Caption = name, Model = model, Formula = formula };

    private async Task<string> Ask(VisualDefinition visual)
    {
        var data = await Of(visual.Model).GetDataAsync(visual.ToDataRequest(Of(visual.Model).Metadata, _measures.Measures));
        return Text(data.Result);
    }

    private static string Text(ResultSet result) =>
        string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Select(v => Convert.ToString(v is double d ? Math.Round(d, 3) : v, CultureInfo.InvariantCulture) is { Length: > 0 } text ? text : "-"))));

    private static VisualDefinition By(string field, params string[] values) => new() { Model = "sales", Type = VisualType.Bar, Axis = [new(field)], Values = [.. values.Select(v => new MeasureRef(v))] };

    [Fact]
    public async Task The_sales_are_compared_with_their_budget()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount]")]);

        // FR 30 / 150, DE 40 / 50; Japan has no budget, and the United States no sale
        Assert.Equal("DE 0.8; FR 0.2; JP -; US -", await Ask(By("countries.Code", "done")));
        // Of the totals, not the sum of the ratios: 70 / 200
        Assert.Equal("America -; Asia -; Europe 0.35", await Ask(By("countries.Continent", "done")));
        // 150 / 207, next to the values it comes from
        Assert.Equal("150 207 0.725", await Ask(new() { Model = "sales", Type = VisualType.Kpi, Values = [new("Amount"), new("budgets.Amount"), new("done")] }));
        // In a visual of another model
        Assert.Equal("DE 0.8; FR 0.2; JP -; US -", await Ask(new() { Model = "countries", Type = VisualType.Bar, Axis = [new("Code")], Values = [new("sales.done")] }));
        var refused = await Assert.ThrowsAsync<VisualQueryException>(() => Ask(By("Product", "done")));
        Assert.Contains("Budget", refused.Message);
    }

    [Theory]
    [InlineData("SUM([Amount]; [Product] = \"Bike\") - SUM([budgets.Amount])", "DE -10; FR -140; JP -; US -")]
    [InlineData("IF([Amount] > [budgets.Amount] * 0.5; 1; 0)", "DE 1; FR 0; JP 0; US 0")]
    [InlineData("IF(ISBLANK([budgets.Amount]); 0; [budgets.Amount]) + 1", "DE 51; FR 151; US 8")]
    [InlineData("[Price] * [budgets.Places]", "DE 10; FR 10; JP -; US -")]
    [InlineData("COUNT() / COUNT([budgets.Amount] > 60)", "DE -; FR 2; JP -; US -")]
    [InlineData("MAX([Amount]) + MAX([budgets.Amount])", "DE 90; FR 120; JP -; US -")]
    [InlineData("-[budgets.Amount] + 2 * -(3 - [budgets.Amount])", "DE 44; FR 144; US 1")]
    [InlineData("[budgets.Amount]", "DE 50; FR 150; US 7")]
    public async Task A_formula_reads_the_values_of_each_model(string formula, string expected)
    {
        Assert.Null(MeasureFormula.Validate(formula, Of("sales").Metadata));
        _measures.Load([Measure("mixed", formula)]);
        Assert.Equal(expected, await Ask(By("countries.Code", "mixed")));
    }

    [Fact]
    public async Task A_mixed_measure_uses_other_measures_and_is_used_by_others()
    {
        _measures.Load(
        [
            Measure("gap", "[net] - [budgets.halved]"), Measure("net", "SUM([Amount]) - 1"), Measure("halved", "[Amount] / [two]", "budgets"), Measure("two", "2 * [sales.one]", "budgets"),
            Measure("one", "1 + 0 * COUNT()"), Measure("rate", "[gap] / [Amount]"),
        ]);
        Assert.Equal(["gap", "net", "halved", "two", "one", "rate"], _measures.UsedBy(By("countries.Code", "rate"), Of("sales").Metadata).Select(m => m.Name));
        Assert.Equal(["halved"], _measures.Using("budgets", "two").Select(m => m.Name));
        Assert.Equal(["two"], _measures.Using("sales", "one").Select(m => m.Name));

        // DE: 39 - 25, over 40; FR: 29 - 75, over 30
        Assert.Equal("DE 14 0.35; FR -46 -1.533; JP - -; US - -", await Ask(By("countries.Code", "gap", "rate")));
    }

    [Fact]
    public async Task A_measure_of_the_model_redefined_over_several_ones_still_reads_its_own()
    {
        _measures.Load([Measure("Price", "[Price] + [budgets.Amount]"), Measure("twice", "[Price] * 2")]);
        Assert.Equal("DE 60 120; FR 160 320; JP - -; US - -", await Ask(By("countries.Code", "Price", "twice")));
    }

    [Fact]
    public async Task Visuals_sort_filter_and_total_mixed_measures()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount]")]);
        Assert.Equal("DE 0.8", await Ask(By("countries.Code", "done") with { Sort = new("done", true), Top = 1 }));
        Assert.Equal("DE 40", await Ask(By("countries.Code", "Amount") with { Filters = [new("done", FilterOperator.GreaterThan, ["0.5"])] }));
        // Each model gets the filters on the countries, and on its own columns
        Assert.Equal("DE 0.8; FR 0.067; US -", await Ask(By("countries.Code", "done") with { Filters = [new("Product", FilterOperator.In, ["Bike"])] }));
        Assert.Equal("Europe 0.35", await Ask(By("countries.Continent", "done") with { Filters = [new("countries.Continent", FilterOperator.In, ["Europe"])] }));

        var matrix = (await Of("sales").GetDataAsync(new VisualDefinition { Model = "sales", Type = VisualType.Matrix, Axis = [new("countries.Continent")], Legend = new("countries.Code"), Values = [new("done")] }
            .ToDataRequest(Of("sales").Metadata, _measures.Measures))).Matrix!;
        // Computed again for each total: the one of Europe is 70 / 200, not a sum of ratios
        Assert.Equal([null, null, 0.35], matrix.RowTotals.Select(r => r[0]));
        Assert.Equal(150d / 207, matrix.GrandTotals[0]!.Value, 9);
    }

    // As a visual of a dashboard is asked, with the filters of the page on each model
    private async Task<string> AskFiltered(RelatedSemanticModel model, VisualDefinition visual, params (string Model, FilterSpec Filter)[] page)
    {
        var filtered = await model.FilterAsync(visual, m => page.Where(p => p.Model == m).Select(p => p.Filter), new SetSource(n => Models.FirstOrDefault(m => m.Metadata.Name == n)) { Measures = _measures.Measures }, new VariableContext());
        return Text((await model.GetDataAsync(filtered.ToDataRequest(model.Metadata, _measures.Measures))).Result);
    }

    [Fact]
    public async Task The_filters_of_the_page_reach_every_model_a_measure_reads()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount]"), Measure("twice", "[done] * 2"), Measure("plain", "[Amount] * 2")]);
        VisualDefinition Kpi(params string[] values) => new() { Model = "sales", Type = VisualType.Kpi, Values = [.. values.Select(v => new MeasureRef(v))] };
        var europe = ("countries", new FilterSpec("Continent", FilterOperator.In, ["Europe"]));
        var year = ("budgets", new FilterSpec("Month", FilterOperator.In, ["2025"], DateGrain.Year));

        Assert.Equal("0.35", await AskFiltered(Of("sales"), Kpi("done"), europe));
        Assert.Equal("0.7", await AskFiltered(Of("sales"), Kpi("twice"), europe));
        Assert.Equal("140", await AskFiltered(Of("sales"), Kpi("plain"), europe));
        // Those of the budget alone: 150 / 157, the sales as they are
        Assert.Equal("0.955", await AskFiltered(Of("sales"), Kpi("done"), year));
        Assert.Equal("DE 0.8; FR 0.3; JP -; US -", await AskFiltered(Of("sales"), By("countries.Code", "done"), year));
        // Only in a condition on the groups: France has done 30 / 100 of 2025, and 30 / 150 of both years
        var most = By("countries.Code", "Amount") with { Filters = [new("done", FilterOperator.GreaterThan, ["0.25"])] };
        Assert.Equal("DE 40", await AskFiltered(Of("sales"), most));
        Assert.Equal("DE 40; FR 30", await AskFiltered(Of("sales"), most, year));
        // Only in the tooltip
        var tip = By("countries.Code", "Amount") with { Tooltip = new() { Values = [new("done")] } };
        Assert.Contains("FR 30 0.3", await AskFiltered(Of("sales"), tip, year));
    }

    [Fact]
    public async Task A_year_of_the_calendar_filters_the_sales_and_their_budget()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount]")]);
        var kpi = new VisualDefinition { Model = "sales", Type = VisualType.Kpi, Values = [new("done")] };
        // 140 / 157
        Assert.Equal("0.892", await AskFiltered(OverCalendar(Dated(Sales, Budgets)), kpi, ("calendar", new("Year", FilterOperator.In, ["2025"]))));
    }

    [Fact]
    public async Task Variables_follow_the_filters_of_the_page_in_every_model()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount]")]);
        async Task<double> Ratio(string model, FilterSpec filter)
        {
            var variables = new VariableContext();
            variables.Load([new() { Name = "Ratio", Model = "sales", Formula = "[done] + 1" }]);
            var source = new SetSource(n => Models.Any(m => m.Metadata.Name == n) ? Of(n) : null) { Measures = _measures.Measures, Relations = Relations(), Filters = m => m == model ? [filter] : [] };
            return Math.Round(double.Parse((await variables.ValueAsync("Ratio", source))!, CultureInfo.InvariantCulture), 3);
        }

        Assert.Equal(1.35, await Ratio("countries", new("Continent", FilterOperator.In, ["Europe"])));
        Assert.Equal(1.955, await Ratio("budgets", new("Month", FilterOperator.In, ["2025"], DateGrain.Year)));
        // Of the sales: 40 / 207
        Assert.Equal(1.242, await Ratio("sales", new("Product", FilterOperator.In, ["Bike"])));
    }

    [Fact]
    public async Task Redefined_measures_that_read_each_other_end_with_those_of_the_models()
    {
        _measures.Load([Measure("Amount", "[Amount] + [budgets.Amount]"), Measure("Amount", "[Amount] + [sales.Amount]", "budgets")]);
        var kpi = new VisualDefinition { Model = "sales", Type = VisualType.Kpi, Values = [new("Amount")] };
        Assert.Empty(ReportValidator.Validate(new() { Measures = _measures.Measures }, [Of("sales").Metadata, Of("budgets").Metadata]));
        // 150 + (207 + 150)
        Assert.Equal("507", await Ask(kpi));

        // The price of the model reads an amount that reads it: (150 / 15) * 207 / 15
        foreach (var formula in new[] { "[Price] * [budgets.Amount]", "[budgets.Amount] * [Price]" })
        {
            _measures.Load([Measure("Amount", formula)]);
            Assert.Equal("138", await Ask(kpi with { Values = [new("Price")] }));
        }
    }

    [Fact]
    public void A_column_of_a_mixed_measure_needs_a_relation_with_every_model()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount]")]);
        var column = new ReportColumn { Name = "done", Caption = "Done", Model = "countries", From = new("sales", "done", DataType.Number) };
        string? Problem(Func<string, ISemanticModel?> model, RelationContext relations)
        {
            var columns = new ColumnContext { Source = () => new SetSource(model) { Measures = _measures.Measures, Relations = relations } };
            return columns.ProblemOf(column);
        }

        Assert.Null(Problem(Of, Relations()));
        var without = new RelationContext();
        without.Add(new("sales", "Country", "countries", "Code"));
        Assert.Contains("Budget", Problem(Of, without));
    }

    private sealed record Product(string Name, double Stock);

    [Fact]
    public void A_column_of_a_mixed_measure_needs_one_key_for_each_row_of_every_model()
    {
        _measures.Load([Measure("cover", "[Amount] / [products.Stock]")]);
        var products = SemanticModel.For([new Product("Bike", 3), new Product("Lock", 5)], "products", "Products");
        var relations = Relations();
        // The filters of the countries reach the products, which have no country
        relations.Add(new("sales", "Product", "products", "Name") { BothWays = true });
        QuerySemanticModel? Find(string name) => Models.Append(products).FirstOrDefault(m => m.Metadata.Name == name);
        var columns = new ColumnContext { Source = () => new SetSource(n => Find(n) is { } model ? new RelatedSemanticModel(model, relations, Find) : null) { Measures = _measures.Measures, Relations = relations } };
        Assert.True(relations.Reaches("countries", "products"));
        Assert.Contains("Products", columns.ProblemOf(new() { Name = "cover", Caption = "Cover", Model = "countries", From = new("sales", "cover", DataType.Number) }));
    }

    [Fact]
    public async Task A_variable_that_no_longer_exists_is_named()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount] * [@Gone]")]);
        var refused = await Assert.ThrowsAsync<VisualQueryException>(() => Ask(By("countries.Code", "done")));
        Assert.Contains("\"Gone\"", refused.Message);
    }

    private sealed record Ticket(int Id, string Country);

    [Fact]
    public async Task A_column_can_read_another_one_whose_measure_is_of_a_model_it_does_not_reach()
    {
        _measures.Load([Measure("calc", "SUM([Amount]) / COUNT()")]);
        var tickets = SemanticModel.For([new Ticket(1, "FR"), new Ticket(2, "JP"), new Ticket(3, "FR")], "tickets", "Tickets");
        var relations = Relations();
        relations.Add(new("tickets", "Country", "countries", "Code"));
        var columns = new ColumnContext();
        columns.Source = () => new SetSource(n => Models.Append(tickets).FirstOrDefault(m => m.Metadata.Name == n) is { } model ? columns.Apply(model) : null) { Measures = _measures.Measures, Relations = relations };
        var basket = new ReportColumn { Name = "basket", Caption = "Basket", Model = "countries", From = new("sales", "calc", DataType.Number) };
        columns.Load([basket, basket with { Model = "tickets", From = new("countries", "basket", DataType.Number) }]);

        Assert.All(columns.Columns, c => Assert.Null(columns.ProblemOf(c)));
        // Two tickets of France, where a sale is of 15
        Assert.Equal("15 2; 80 1", Text(await ((QuerySemanticModel)columns.Apply(tickets)).ExecuteAsync(new([new("basket")], [new("Id", Aggregation.Count)]))));
    }

    [Fact]
    public void Captions_taken_twice_still_tell_the_fields_apart()
    {
        _measures.Load([Measure("planned", "[Amount] * 2", "budgets") with { Caption = "Amount" }]);
        var metadata = Of("sales").Metadata;
        foreach (var formula in new[] { "[budgets.Amount] / 2", "[budgets.planned] / 2" })
        {
            var shown = MeasureFormula.ToDisplay(formula, metadata, _measures.Measures, "done");
            Assert.Equal(formula, MeasureFormula.FromDisplay(shown, metadata, out var error, _measures.Measures, "done"));
            Assert.Null(error);
        }
        Assert.Equal(new ModelMetadata("m", "M", metadata.Fields), new ModelMetadata("m", "M", metadata.Fields) { Hierarchies = new ModelMetadata("m", "M", metadata.Fields).Hierarchies });
    }

    [Fact]
    public void A_renamed_column_of_another_model_stays_a_column()
    {
        _measures.Load([Measure("Amount", "[Amount]", "budgets") with { Caption = "Planned" }, Measure("margin", "[Amount] / 2", "budgets") with { Caption = "Amount" }]);
        var fields = MeasureFormula.FieldsOf(Of("sales").Metadata, _measures.Measures, "done");
        Assert.Equal((FieldKind.Column, "Planned"), fields.Where(f => f.Name == "budgets.Amount").Select(f => (f.Kind, f.Caption)).Single());
        // With the caption of its model, not its technical name
        Assert.Equal("Amount (Budget)", fields.Single(f => f.Name == "budgets.margin").Caption);
    }

    private sealed record Day(DateTime Date, int Year, DateTime Month);

    private static QuerySemanticModel[] Dated(IEnumerable<Sale> sales, IEnumerable<Budget> budgets)
    {
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).Select(d => new Day(d, d.Year, new(d.Year, d.Month, 1)));
        return [SemanticModel.For(sales, "sales", "Sales"), SemanticModel.For(budgets, "budgets", "Budget"), SemanticModel.For(days, "calendar", "Calendar").Column(d => d.Year, aggregation: Aggregation.None)];
    }

    private static RelatedSemanticModel OverCalendar(QuerySemanticModel[] models)
    {
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        relations.Add(new("budgets", "Month", "calendar", "Date"));
        return new(models[0], relations, n => models.FirstOrDefault(m => m.Metadata.Name == n));
    }

    [Fact]
    public async Task Mixed_measures_are_compared_and_accumulated_over_time()
    {
        // Chance with a seed: the same data each time
        var random = new Random(7);
        Sale[] sales = [.. Enumerable.Range(0, 300).Select(_ => new Sale("FR", "Bike", new DateTime(2024, 1, 1).AddDays(random.Next(731)), random.Next(1, 100), random.Next(1, 5)))];
        Budget[] budgets = [.. Enumerable.Range(0, 24).Where(i => i != 5).Select(i => new Budget("FR", new DateTime(2024, 1, 1).AddMonths(i), random.Next(500, 900)))];
        var model = OverCalendar(Dated(sales, budgets));
        _measures.Load([Measure("done", "SUM([Amount]) / [budgets.Amount]")]);

        async Task<IReadOnlyList<object?[]>> Rows(VisualDefinition visual) =>
            (await model.GetDataAsync(visual.ToDataRequest(model.Metadata, _measures.Measures) with { Today = new(2025, 12, 31) })).Result.Rows;
        double? Done(DateTime from, DateTime to)
        {
            var planned = budgets.Where(b => b.Month >= from && b.Month < to).ToArray();
            var sold = sales.Where(s => s.Date >= from && s.Date < to).ToArray();
            return planned.Length == 0 || sold.Length == 0 ? null : (double)(sold.Sum(s => s.Amount) / planned.Sum(b => b.Amount));
        }
        void Same(double? expected, object? actual) => Assert.True(expected is null ? actual is null : actual is double value && Math.Abs(value - expected.Value) < 1e-9, $"{expected} / {actual}");

        VisualDefinition visual = new()
        {
            Model = "sales", Type = VisualType.Table, Axis = [new("calendar.Month", DateGrain.Month)], Filters = [new("calendar.Year", FilterOperator.In, ["2025"])],
            Values = [new("done"), new("done") { Time = MeasureTime.PreviousYear }, new("done") { Time = MeasureTime.YearToDate }],
        };
        var rows = await Rows(visual);
        Assert.Equal(12, rows.Count);
        for (var i = 0; i < 12; i++)
        {
            var month = new DateTime(2025, 1, 1).AddMonths(i);
            Same(Done(month, month.AddMonths(1)), rows[i][1]);
            Same(Done(month.AddYears(-1), month.AddYears(-1).AddMonths(1)), rows[i][2]);
            Same(Done(new(2025, 1, 1), month.AddMonths(1)), rows[i][3]);
        }

        // Without a value of its own model
        _measures.Load([Measure("double", "[budgets.Amount] * 2")]);
        var total = Assert.Single(await Rows(new() { Model = "sales", Type = VisualType.Kpi, Filters = visual.Filters, Values = [new("double"), new("double") { Time = MeasureTime.PreviousYear }] }));
        Assert.Equal([budgets.Where(b => b.Month.Year == 2025).Sum(b => (double)b.Amount) * 2, budgets.Where(b => b.Month.Year == 2024).Sum(b => (double)b.Amount) * 2], total);
    }

    [Fact]
    public async Task Variables_and_related_columns_read_mixed_measures()
    {
        _measures.Load([Measure("done", "[Amount] / [budgets.Amount] * [@Rate]"), Measure("plain", "[Amount] / [budgets.Amount]")]);
        var source = new SetSource(n => Models.Any(m => m.Metadata.Name == n) ? Of(n) : null) { Measures = _measures.Measures };
        var variables = new VariableContext();
        variables.Load(
        [
            new() { Name = "Rate", Model = "sales", Formula = "100" },
            new() { Name = "Ratio", Model = "sales", Formula = "[done] + 1" },
        ]);
        Assert.Equal(150d / 207 * 100 + 1, double.Parse((await variables.ValueAsync("Ratio", source))!, CultureInfo.InvariantCulture), 9);

        // The countries cut by how much of their budget is done
        var columns = new ColumnContext { Source = () => source with { Relations = Relations() } };
        columns.Load([new() { Name = "done", Caption = "Done", Model = "countries", From = new("sales", "plain", DataType.Number) }]);
        var countries = (QuerySemanticModel)columns.Apply(Models[1]);
        Assert.Equal("DE 0.8; FR 0.2; JP 0; US 0", Text(await countries.ExecuteAsync(new([new("Code")], [new("done")]))));
    }

    [Fact]
    public void The_problems_of_a_mixed_formula_are_explained()
    {
        var metadata = Of("sales").Metadata;
        CalculatedMeasure[] measures = [Measure("back", "[sales.done] + 1", "budgets"), Measure("Amount of it", "SUM([Amount])", "budgets")];
        string? Problem(string formula) => MeasureFormula.Validate(formula, metadata, measures, "done");

        Assert.Contains("several models", Problem("SUM([Amount] * [budgets.Amount])"));
        Assert.Contains("itself", Problem("[budgets.back] * 2"));
        Assert.Contains("gone", Problem("[budgets.gone] * 2"));
        Assert.Contains("Month", Problem("[budgets.Month]"));
        // Alone, a model does not know the others
        Assert.NotNull(MeasureFormula.Validate("[budgets.Amount]", Models[0].Metadata));

        // Written with captions
        Assert.Equal("[Amount] / [Amount (Budget)]", MeasureFormula.ToDisplay("[Amount] / [budgets.Amount]", metadata, measures, "done"));
        Assert.Equal("[Amount] / [budgets.Amount of it]", MeasureFormula.FromDisplay("[Amount] / [Amount of it]", metadata, out var error, measures, "done"));
        Assert.Null(error);

        IReadOnlyList<string> Check(params CalculatedMeasure[] checkedOnes) => ReportValidator.Validate(new() { Measures = checkedOnes }, [metadata, Of("budgets").Metadata, Of("countries").Metadata]);
        Assert.Empty(Check(Measure("done", "[Amount] / [budgets.Amount]")));
        Assert.Contains("gone", Assert.Single(Check(Measure("done", "[Amount] / [budgets.gone]"))));
    }

    [Fact]
    public void Copied_visuals_bring_the_measures_of_every_model()
    {
        ModelMetadata? Metadata(string model) => Of(model).Metadata;
        _measures.Load([Measure("calc_gap", "[Amount] - [budgets.calc_half]"), Measure("calc_half", "[Amount] / 2", "budgets"), Measure("unused", "[Amount]")]);
        var copied = VisualTransfer.Copy([By("countries.Code", "calc_gap")], _measures, Metadata);

        var target = new MeasureContext();
        target.Load([Measure("calc_half", "[Amount] / 3", "budgets")]);
        Assert.Single(VisualTransfer.Paste(copied, target, _ => true, Metadata));
        Assert.Equal(3, target.Measures.Count);
        var half = target.Measures.Single(m => m.Formula == "[Amount] / 2");
        Assert.Equal($"[Amount] - [budgets.{half.Name}]", target.Find("sales", "calc_gap")!.Formula);
    }
}
