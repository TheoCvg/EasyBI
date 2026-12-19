using System.Globalization;

namespace EasyBI.Tests;

/// <summary>Visuals with fields of several models, each running its own query.</summary>
public class RelatedModelTests
{
    private sealed record Country(string Code, string Continent);

    private sealed record Customer(int Id, string Name, string? Country);

    private sealed record Sale(int? Customer, string Product, DateTime Date, decimal Amount);

    private sealed record Budget(string Country, int Year, decimal Amount);

    private static readonly Country[] Countries = [new("FR", "Europe"), new("DE", "Europe"), new("JP", "Asia"), new("US", "America")];
    private static readonly Customer[] Customers = [new(1, "Ada", "FR"), new(2, "Bob", "DE"), new(3, "Cid", "JP"), new(4, "Dan", "FR"), new(5, "Eve", null)];

    private static readonly Sale[] Sales =
    [
        new(1, "Bike", new(2024, 1, 5), 10m), new(4, "Bike", new(2024, 2, 5), 30m), new(1, "Lock", new(2025, 1, 5), 20m),
        new(2, "Bike", new(2025, 1, 6), 40m), new(3, "Lock", new(2025, 2, 7), 80m), new(5, "Bike", new(2025, 2, 8), 5m),
        // Of a customer that is not there, and of none
        new(9, "Bike", new(2025, 3, 1), 160m), new(null, "Lock", new(2025, 3, 2), 320m),
    ];

    private static readonly Budget[] Budgets = [new("FR", 2025, 100m), new("FR", 2024, 50m), new("DE", 2025, 60m), new("US", 2025, 7m)];

    private static readonly QueryableSemanticModel<Sale> SalesModel = SemanticModel.For(Sales, "sales", "Sales")
        .Column(s => s.Customer, aggregation: Aggregation.None).Count("Number of sales", "Count").Measure("[Amount] / [Count]", "Basket", "Basket")
        .Measure(g => g.Select(s => s.Product).Distinct().Count(), "Products", "Products");

    private static readonly ISemanticModel[] Models =
    [
        SalesModel,
        SemanticModel.For(Customers, "customers", "Customers").Column(c => c.Id).Count("Customers", "Count"),
        SemanticModel.For(Countries, "countries", "Countries").Column(c => c.Code),
        SemanticModel.For(Budgets, "budgets", "Budget").Column(b => b.Year, aggregation: Aggregation.None),
    ];

    private static RelationContext Relations()
    {
        var relations = new RelationContext();
        relations.Add(new("sales", "Customer", "customers", "Id"));
        relations.Add(new("customers", "Country", "countries", "Code"));
        relations.Add(new("budgets", "Country", "countries", "Code"));
        return relations;
    }

    private static ISemanticModel? Find(string name) => Models.FirstOrDefault(m => m.Metadata.Name == name);

    private static RelatedSemanticModel Of(string name, RelationContext? relations = null) => new((QuerySemanticModel)Find(name)!, relations ?? Relations(), Find);

    private static FilterSpec In(string field, params string?[] values) => new(field, FilterOperator.In, values);

    private static string Text(ResultSet result) => string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture) is { Length: > 0 } text ? text : "-"))));

    private static async Task<string> Ask(AnalyticQuery query, string model = "sales") => Text(await Of(model).ExecuteAsync(query));

    [Fact]
    public void A_model_shows_the_fields_of_those_related_to_it()
    {
        var model = Of("sales");
        var country = model.Metadata.GetField("customers.Country");

        Assert.Equal(("customers", "Country (Customers)", DataType.Text), (country.Model, country.Caption, country.DataType));
        Assert.Equal("Continent", model.Metadata.GetField("countries.Continent").Caption);
        Assert.Equal(("Amount", (string?)null), (model.Metadata.GetField("Amount").Caption, model.Metadata.GetField("Amount").Model));
        Assert.Equal("Amount (Budget)", model.Metadata.GetField("budgets.Amount").Caption);
        Assert.Same(model.Metadata, model.Metadata);
        // Nothing is related to it
        Assert.Same(SalesModel.Metadata, Of("sales", new()).Metadata);
    }

    [Fact]
    public async Task Values_are_shown_by_the_columns_of_a_related_model()
    {
        // The sales without a known customer, or of one without a country, have none
        Assert.Equal("DE 40; FR 60; JP 80; - 485", await Ask(new([new("customers.Country")], [new("Amount")])));
        Assert.Equal("Asia 80; Europe 100; - 485", await Ask(new([new("countries.Continent")], [new("Amount")])));
        Assert.Equal("DE 2025 40; FR 2024 40; FR 2025 20; JP 2025 80; - 2025 485",
            await Ask(new([new("customers.Country"), new("Date", DateGrain.Year)], [new("Amount")])));
        // The column in common itself
        Assert.Equal("1 30; 2 40; 3 80; 4 30; 5 5; 9 160; - 320", await Ask(new([new("customers.Id")], [new("Amount")])));
    }

    [Fact]
    public async Task What_is_computed_from_several_rows_is_computed_again()
    {
        MeasureRef[] measures = [new("Amount", Aggregation.Average), new("Amount", Aggregation.Max), new("Count"), new("Basket")];

        Assert.Equal("DE 40 40 1 40; FR 20 30 3 20; JP 80 80 1 80; - 161.666666666667 320 3 161.666666666667".Replace("161.666666666667", $"{485d / 3}".Replace(',', '.')),
            await Ask(new([new("customers.Country")], measures)));
    }

    [Fact]
    public async Task A_value_that_cannot_be_put_together_is_refused()
    {
        var error = await Assert.ThrowsAsync<VisualQueryException>(() => Ask(new([new("customers.Country")], [new("Product", Aggregation.DistinctCount)])));
        Assert.StartsWith("“Product (Distinct count)” cannot be shown by the columns of another model", error.Message);
        await Assert.ThrowsAsync<VisualQueryException>(() => Ask(new([new("customers.Country")], [new("Amount"), new("Products")])));

        // Nothing to put together
        Assert.Equal("1 2; 2 1; 3 1; 4 1; 5 1; 9 1; - 1", await Ask(new([new("customers.Id")], [new("Products")])));
        Assert.Equal("Bike 5; Lock 3", await Ask(new([new("Product")], [new("Count")], [])));
    }

    [Fact]
    public async Task Values_of_several_models_stand_side_by_side()
    {
        MeasureRef[] measures = [new("Amount"), new("budgets.Amount"), new("customers.Count")];

        Assert.Equal("DE 40 60 1; FR 60 150 2; JP 80 - 1; US - 7 -; - 485 - 1", await Ask(new([new("countries.Code")], measures)));
        Assert.Equal("America - 7 -; Asia 80 - 1; Europe 100 210 3; - 485 - 1", await Ask(new([new("countries.Continent")], measures)));
        Assert.Equal("665 217 5", await Ask(new([], measures)));
        // The order of the measures is the one asked for
        Assert.Equal("DE 60 40 40; FR 150 60 20; JP - 80 80; US 7 - -; - - 485 " + (485d / 3).ToString(CultureInfo.InvariantCulture),
            await Ask(new([new("countries.Code")], [new("budgets.Amount"), new("Amount"), new("Amount", Aggregation.Average)])));
    }

    [Fact]
    public async Task A_visual_without_values_lists_the_rows()
    {
        Assert.Equal("DE; FR; JP; -", await Ask(new([new("customers.Country")], [])));
        // The sales cannot say the years of the budgets
        Assert.Equal("2024; 2025", await Ask(new([new("budgets.Year")], [])));
    }

    [Fact]
    public async Task A_column_that_does_not_split_a_value_is_refused()
    {
        var error = await Assert.ThrowsAsync<VisualQueryException>(() => Ask(new([new("Product")], [new("Amount"), new("budgets.Amount")])));
        Assert.Equal("The values of “Budget” cannot be shown by “Product”: no relation gives one for each of its rows.", error.Message);
        await Assert.ThrowsAsync<VisualQueryException>(() => Ask(new([new("budgets.Year")], [new("Amount")])));
    }

    [Fact]
    public async Task Two_models_with_many_rows_meet_on_the_column_in_common_only()
    {
        var relations = new RelationContext();
        relations.Add(new("budgets", "Country", "customers", "Country") { BothWays = true });
        var model = Of("customers", relations);

        Assert.Equal("DE 1 60; FR 2 150; JP 1 -; US - 7; - 1 -", Text(await model.ExecuteAsync(new([new("Country")], [new("Count"), new("budgets.Amount")]))));
        // Which of the French customers would the French budget be of?
        var error = await Assert.ThrowsAsync<VisualQueryException>(() => model.ExecuteAsync(new([new("Name")], [new("budgets.Amount")])));
        Assert.Equal("“Customers” has several rows with different values for Country = FR: what is related to it cannot be shown by its columns.", error.Message);
    }

    [Fact]
    public async Task Filters_reach_each_model_through_its_own_relations()
    {
        FieldRef[] byCode = [new("countries.Code")];
        MeasureRef[] measures = [new("Amount"), new("budgets.Amount")];

        // Both, then the sales alone, then the budgets alone
        Assert.Equal("DE 40 60; FR 60 150", await Ask(new(byCode, measures, [In("countries.Continent", "Europe")])));
        Assert.Equal("DE 40 60; FR - 150; US - 7", await Ask(new(byCode, measures, [In("customers.Name", "Bob")])));
        Assert.Equal("DE - 60; FR 40 150; US - 7", await Ask(new(byCode, measures, [In("Date", "2024") with { Grain = DateGrain.Year }])));
        Assert.Equal("DE 40 -; FR 60 50; JP 80 -; - 485 -", await Ask(new(byCode, measures, [In("budgets.Year", "2024")])));
        // The blank ones, and a choice over two models
        Assert.Equal("- 485", await Ask(new([new("customers.Country")], [new("Amount")], [In("customers.Country", [null])])));
        Assert.Equal("DE 40; FR 40; - 165", await Ask(new([new("customers.Country")], [new("Amount")], [FilterSpec.AnyOf([[In("customers.Country", "DE")], [In("Product", "Bike")]])])));
        // Only filtered: the groups are its own
        Assert.Equal("Bike 40; Lock 20", await Ask(new([new("Product")], [new("Amount")], [In("customers.Country", "FR")])));
        Assert.Equal("Bike 40", await Ask(new([new("Product")], [new("Amount")], [In("customers.Country", "FR")], [new("Amount", Descending: true)], Top: 1)));
    }

    [Fact]
    public async Task Groups_are_filtered_sorted_and_limited_once_put_together()
    {
        FieldRef[] byCountry = [new("customers.Country")];

        Assert.Equal("- 485; JP 80", await Ask(new(byCountry, [new("Amount")], Sort: [new("Amount", Descending: true)], Top: 2)));
        Assert.Equal("FR 60; JP 80", await Ask(new(byCountry, [new("Amount")], [NumericFilters.Range("Amount", 50, 100, Aggregation.Sum)])));
        // On a value that is not shown, of another model
        Assert.Equal("DE 40", await Ask(new([new("countries.Code")], [new("Amount")], [NumericFilters.Range("budgets.Amount", 50, 100, Aggregation.Sum)])));
    }

    [Fact]
    public async Task A_set_groups_the_values_of_a_related_column()
    {
        FieldRef Set(params string?[] members) => new("customers.Country") { Set = "Best", SetMembers = members };

        Assert.Equal("True 100; False 565", await Ask(new([Set("FR", "DE")], [new("Amount")])));
        Assert.Equal("True 545; False 120", await Ask(new([Set("FR", null)], [new("Amount")])));
    }

    [Fact]
    public async Task Comparisons_totals_over_time_and_matrices_work_over_several_models()
    {
        var model = Of("sales");
        async Task<VisualData> Data(VisualDefinition visual) => await model.GetDataAsync(visual.ToDataRequest(model.Metadata) with { Today = new(2025, 12, 31) });

        var compared = await Data(new()
        {
            Model = "sales",
            Type = VisualType.Table,
            Axis = [new("countries.Code")],
            Values = [new("Amount"), new("Amount") { Time = MeasureTime.PreviousYear }, new("budgets.Amount")],
            Filters = [In("Date", "2025") with { Grain = DateGrain.Year }],
        });
        Assert.Equal("DE 40 - 60; FR 20 40 150; JP 80 - -; US - - 7; - 485 - -", Text(compared.Result));

        var toDate = await Data(new()
        {
            Model = "sales",
            Type = VisualType.Table,
            Axis = [new("countries.Continent"), new("Date", DateGrain.Month)],
            Values = [new("Amount") { Time = MeasureTime.YearToDate }],
            Filters = [In("countries.Continent", "Europe", "Asia")],
        });
        Assert.Equal("Asia 2025-02 80; Europe 2024-01 10; Europe 2024-02 40; Europe 2025-01 60", Text(toDate.Result));

        var matrix = (await Data(new()
        {
            Model = "sales",
            Type = VisualType.Matrix,
            Axis = [new("customers.Country")],
            Legend = new("Date", DateGrain.Year),
            Values = [new("Amount")],
            Sort = new("Amount", Descending: true),
            Top = 2,
        })).Matrix!;
        // The blank country and Japan, in every total
        Assert.Equal(565d, Convert.ToDouble(matrix.GrandTotals[0]));
    }

    [Fact]
    public async Task Measures_of_the_report_follow_their_model()
    {
        CalculatedMeasure[] measures =
        [
            new() { Name = "calc_1", Caption = "Twice", Model = "sales", Formula = "2 * [Amount]" },
            new() { Name = "calc_1", Caption = "Half", Model = "budgets", Formula = "[Amount] / 2", Format = "N1" },
            new() { Name = "Amount", Caption = "Planned", Model = "budgets", Formula = "[Amount]" },
        ];
        var visual = new VisualDefinition { Model = "sales", Axis = [new("countries.Code")], Values = [new("calc_1"), new("budgets.calc_1"), new("budgets.Amount"), new("Amount")] };
        var model = Of("sales");

        var result = (await model.GetDataAsync(visual.ToDataRequest(model.Metadata, measures))).Result;

        Assert.Equal(["Code", "Twice", "Half", "Planned", "Amount"], result.Columns.Select(c => c.Caption));
        Assert.Equal("N1", result.Columns[2].Format);
        Assert.Equal("DE 80 30 60 40; FR 120 75 150 60; JP 160 - - 80; US - 3.5 7 -; - 970 - - 485", Text(result));
    }

    [Fact]
    public async Task The_values_of_a_related_column_come_from_its_model()
    {
        Assert.Equal(new object?[] { "America", "Asia", "Europe" }, (await Of("sales").GetDistinctValuesAsync(new("countries.Continent"))).Values);
    }

    [Fact]
    public async Task A_model_that_runs_no_query_is_refused_with_others()
    {
        var model = new RelatedSemanticModel(SalesModel, Relations(), name => name == "customers" ? new Remote(Find(name)!) : Find(name));

        var error = await Assert.ThrowsAsync<VisualQueryException>(() => model.ExecuteAsync(new([new("customers.Country")], [new("Amount")])));

        Assert.StartsWith("“Customers” cannot be shown with another model", error.Message);
        // Its filters still apply
        Assert.Equal("60", Text(await model.ExecuteAsync(new([], [new("Amount")], [In("customers.Country", "FR")]))));
    }

    // A page with a visual of the sales by product and country of the customer, where the user picked elements
    private static async Task<FilterContext> Picked(params (string Product, string? Country)[] elements)
    {
        var model = Of("sales");
        var visual = new VisualDefinition { Id = "source", Model = "sales", Type = VisualType.Table, Axis = [new("Product"), new("customers.Country")], Values = [new("Amount")] };
        var description = VisualPipeline.Describe(visual, await model.GetDataAsync(visual.ToDataRequest(model.Metadata)));
        var filters = new FilterContext();
        foreach (var (product, country) in elements)
        {
            var row = description.Table!.Data.Rows.ToList().FindIndex(r => Equals(r[0], product) && Equals(r[1], country));
            filters.Select(description, new RowSelection(row), extend: true, metadata: model.Metadata);
        }
        return filters;
    }

    private static async Task<string> Filtered(FilterContext filters, VisualDefinition visual)
    {
        var model = Of(visual.Model);
        // As in the application: the related models with the fields of the others too
        var source = new SetSource(name => Of(name));
        var filtered = await model.FilterAsync(filters.Apply(visual), m => filters.FiltersFor(visual, m), source, new VariableContext());
        return Text((await model.GetDataAsync(filtered.ToDataRequest(model.Metadata))).Result);
    }

    [Fact]
    public async Task An_element_of_several_models_filters_the_visuals_of_each()
    {
        var filters = await Picked(("Bike", "FR"));

        Assert.Equal("40", await Filtered(filters, new() { Model = "sales", Values = [new("Amount")] }));
        Assert.Equal("1; 4", await Filtered(filters, new() { Model = "customers", Type = VisualType.Table, Axis = [new("Id")] }));
        // The budget has no customer: they do not filter it
        Assert.Equal("217", await Filtered(filters, new() { Model = "budgets", Values = [new("Amount")] }));
        Assert.Equal("DE - 60; FR 40 150; US - 7", await Filtered(filters, new() { Model = "sales", Type = VisualType.Table, Axis = [new("countries.Code")], Values = [new("Amount"), new("budgets.Amount")] }));
        Assert.Equal("Product = Bike, Country (Customers) = FR", filters.DescribeSelections(name => Of(name).Metadata));
    }

    [Fact]
    public async Task Elements_of_several_models_are_kept_together()
    {
        var filters = await Picked(("Bike", "FR"), ("Lock", "JP"));

        // Not the locks of France
        Assert.Equal("Bike 40; Lock 80", await Filtered(filters, new() { Model = "sales", Type = VisualType.Table, Axis = [new("Product")], Values = [new("Amount")] }));
        Assert.Equal("1; 3; 4", await Filtered(filters, new() { Model = "customers", Type = VisualType.Table, Axis = [new("Id")] }));
        Assert.Equal("Asia 80; Europe 40", await Filtered(filters, new() { Model = "sales", Type = VisualType.Table, Axis = [new("countries.Continent")], Values = [new("Amount")] }));
    }

    [Fact]
    public async Task The_filters_of_the_page_reach_each_model_of_a_visual()
    {
        var filters = new FilterContext();
        filters.Load([new("budgets", new("Year", FilterOperator.In, ["2025"])), new("countries", In("Continent", "Europe")), new("sales", In("Product", "Bike"))]);
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Table, Axis = [new("countries.Code")], Values = [new("Amount"), new("budgets.Amount")] };

        Assert.Equal("DE 40 60; FR 40 100", await Filtered(filters, visual));
        // Without its fields, the budget has no say
        Assert.Equal("80", await Filtered(filters, new() { Model = "sales", Values = [new("Amount")] }));
    }

    [Fact]
    public void The_fields_of_the_report_come_with_their_model()
    {
        var measures = new MeasureContext();
        measures.Load(
        [
            new() { Name = "calc_1", Caption = "Half", Model = "budgets", Formula = "[Amount] / 2" },
            new() { Name = "Amount", Caption = "Planned", Model = "budgets", Formula = "[Amount]" },
            new() { Name = "Amount", Caption = "Net", Model = "sales", Formula = "[Amount] * 0.8" },
        ]);
        var metadata = Of("sales").Metadata;

        Assert.Equal(("Half", "budgets", true), (measures.GetField(metadata, "budgets.calc_1").Caption, measures.GetField(metadata, "budgets.calc_1").Model, measures.GetField(metadata, "budgets.calc_1").IsCalculated));
        // Only renamed: its aggregation is still to choose
        Assert.Equal(("Planned", "budgets", false), (measures.GetField(metadata, "budgets.Amount").Caption, measures.GetField(metadata, "budgets.Amount").Model, measures.GetField(metadata, "budgets.Amount").IsCalculated));
        Assert.Single(measures.FieldsOf(metadata), f => f.Name == "budgets.calc_1");
        // "Basket" uses the amount of the sales that the report redefines, not the one of the budget
        Assert.Equal(["Net"], measures.UsedBy(new() { Model = "sales", Values = [new("Basket")] }, metadata).Select(m => m.Caption));
        Assert.Equal(["Net"], measures.UsedBy(new() { Model = "budgets", Values = [new("sales.Basket")] }, Of("budgets").Metadata).Select(m => m.Caption));
        Assert.Equal(["Planned"], measures.UsedBy(new() { Model = "sales", Values = [new("budgets.Amount")] }, metadata).Select(m => m.Caption));
    }

    [Fact]
    public void A_visual_explores_the_hierarchies_of_a_related_model()
    {
        var hierarchies = new HierarchyContext();
        hierarchies.Set(new() { Name = "geo", Caption = "Geography", Model = "customers", Levels = [new("Country"), new("Name")] });
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Bar, Axis = [new("customers.Country") { Hierarchy = "customers.geo" }], Values = [new("Amount")] };
        var metadata = hierarchies.Apply(Of("sales").Metadata);

        Assert.Equal(["customers.Country", "customers.Name"], Drilling.StateOf(visual, metadata)!.Hierarchy.Levels.Select(l => l.Field));
        Assert.Equal("Geography", Assert.Single(hierarchies.UsedBy(visual)).Caption);
        Assert.Same(visual, hierarchies.Clean(visual, Of("sales").Metadata));

        hierarchies.Remove("customers", "geo");
        Assert.Null(hierarchies.Clean(visual, Of("sales").Metadata).Axis[0].Hierarchy);
    }

    [Fact]
    public void A_copied_visual_brings_the_measures_and_hierarchies_of_the_related_models()
    {
        ModelMetadata Metadata(string name) => Of(name).Metadata;
        var (measures, hierarchies) = (new MeasureContext(), new HierarchyContext());
        measures.Set(new() { Name = "calc_1", Caption = "Half", Model = "budgets", Formula = "[Amount] / 2" });
        hierarchies.Set(new() { Name = "geo", Caption = "Geography", Model = "customers", Levels = [new("Country"), new("Name")] });
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Bar, Axis = [new("customers.Country") { Hierarchy = "customers.geo" }], Values = [new("budgets.calc_1")], Sort = new("budgets.calc_1") };
        var json = VisualTransfer.Copy([visual], measures, Metadata, hierarchies: hierarchies);
        var (target, added) = (new MeasureContext(), new HierarchyContext());
        target.Set(new() { Name = "calc_1", Caption = "Other", Model = "budgets", Formula = "[Amount] * 3" });

        var pasted = Assert.Single(VisualTransfer.Paste(json, target, _ => true, Metadata, hierarchies: added)).Visual;

        // The name was taken by another definition
        var name = "budgets." + Assert.Single(target.Measures, m => m.Caption == "Half").Name;
        Assert.NotEqual("budgets.calc_1", name);
        Assert.Equal((name, name, "customers.geo"), (pasted.Values[0].Measure, pasted.Sort!.Key, pasted.Axis[0].Hierarchy));
        Assert.Single(added.Hierarchies);
    }

    [Fact]
    public void A_report_is_checked_with_the_fields_of_the_related_models()
    {
        var report = new ReportDefinition
        {
            Measures = [new() { Name = "calc_1", Caption = "Half", Model = "budgets", Formula = "[Amount] / 2" }],
            Visuals = [new() { Title = "V", Model = "sales", Axis = [new("customers.Country")], Values = [new("budgets.calc_1")], Filters = [new("budgets.calc_1", FilterOperator.GreaterThan, ["1"])] }],
        };

        Assert.Empty(ReportValidator.Validate(report, Models.Select(m => Of(m.Metadata.Name).Metadata)));
        Assert.NotEmpty(ReportValidator.Validate(report, Models.Select(m => m.Metadata)));
        // A formula has the fields of its own model
        report = report with { Measures = [report.Measures[0] with { Formula = "[sales.Amount] / 2" }] };
        Assert.Single(ReportValidator.Validate(report, Models.Select(m => Of(m.Metadata.Name).Metadata)));
    }

    private sealed class Remote(ISemanticModel model) : ISemanticModel
    {
        public ModelMetadata Metadata => model.Metadata;

        public Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default) => model.GetDataAsync(request, cancellationToken);

        public Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) => model.GetDistinctValuesAsync(request, cancellationToken);
    }

    // Against the rows joined by hand: random data, columns, aggregations and filters
    [Fact]
    public async Task Random_visuals_give_the_values_of_the_joined_rows()
    {
        var random = new Random(7);
        for (var round = 0; round < 150; round++)
        {
            var countries = Enumerable.Range(0, 4).Select(i => new Country($"C{i}", $"Z{random.Next(2)}")).ToArray();
            var customers = Enumerable.Range(0, 8).Select(i => new Customer(i, $"N{random.Next(5)}", random.Next(6) is var c && c == 5 ? null : $"C{c}")).ToArray();
            var sales = Enumerable.Range(0, 40).Select(_ => new Sale(random.Next(11) is var c && c == 10 ? null : c, $"P{random.Next(3)}", new(2024, random.Next(1, 4), 1), random.Next(100))).ToArray();
            ISemanticModel[] models = [SemanticModel.For(sales, "sales").Column(s => s.Customer, aggregation: Aggregation.None), SemanticModel.For(customers, "customers").Column(c => c.Id), SemanticModel.For(countries, "countries")];
            var model = new RelatedSemanticModel((QuerySemanticModel)models[0], Relations(), name => models.FirstOrDefault(m => m.Metadata.Name == name));
            var joined = sales.Select(s => customers.FirstOrDefault(c => c.Id == s.Customer) is var customer && countries.FirstOrDefault(c => c.Code == customer?.Country) is var country
                ? new Dictionary<string, string?> { ["Product"] = s.Product, ["customers.Name"] = customer?.Name, ["customers.Country"] = customer?.Country, ["countries.Continent"] = country?.Continent, ["amount"] = $"{s.Amount}" }
                : throw new InvalidOperationException()).ToArray();
            string[] fields = ["Product", "customers.Name", "customers.Country", "countries.Continent"];
            var groups = fields.Where(_ => random.Next(2) == 0).ToArray();
            var filters = fields.Where(_ => random.Next(3) == 0)
                .Select(f => new FilterSpec(f, random.Next(2) == 0 ? FilterOperator.In : FilterOperator.NotIn, [.. joined.Select(j => j[f]).Distinct().Where(_ => random.Next(2) == 0)])).ToArray();
            var aggregation = new[] { Aggregation.Sum, Aggregation.Average, Aggregation.Min, Aggregation.Max, Aggregation.Count }[random.Next(5)];

            var result = await model.ExecuteAsync(new([.. groups.Select(g => new FieldRef(g))], [new("Amount", aggregation)], filters));

            var expected = joined.Where(j => filters.All(f => f.Values.Contains(j[f.Field]) == (f.Operator == FilterOperator.In)))
                .GroupBy(j => string.Join("|", groups.Select(g => j[g] ?? "-"))).Select(g =>
                {
                    var amounts = g.Select(j => double.Parse(j["amount"]!, CultureInfo.InvariantCulture)).ToArray();
                    return (g.Key, Value: aggregation == Aggregation.Sum ? amounts.Sum() : aggregation == Aggregation.Average ? amounts.Average() : aggregation == Aggregation.Min ? amounts.Min() : aggregation == Aggregation.Max ? amounts.Max() : amounts.Length);
                }).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={Math.Round(g.Value, 6)}");
            var actual = result.Rows.Select(r => (Key: string.Join("|", r.Take(groups.Length).Select(v => v ?? "-")), Value: Convert.ToDouble(r[groups.Length])))
                .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={Math.Round(g.Value, 6)}");
            Assert.Equal(expected, actual);
        }
    }
}
