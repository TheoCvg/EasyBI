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
    public async Task The_first_values_of_a_related_column_are_ranked_by_a_measure_of_the_visual_s_model()
    {
        var model = new RelatedSemanticModel(SalesModel, Relations(), Find);
        var visual = new VisualDefinition
        {
            Type = VisualType.Bar, Model = "sales", Axis = [new("customers.Name")], Values = [new("Amount")],
            Filters = [new("customers.Name", FilterOperator.NotIn, [null]), TopFilters.Top("customers.Name", 2, new("Amount"))],
        };

        var data = await model.GetDataAsync(visual.ToDataRequest(model.Metadata));

        Assert.Equal([("Bob", 40m), ("Cid", 80m)], data.Result.Rows.Select(r => ((string)r[0]!, Convert.ToDecimal(r[1]))));
    }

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
        // The column in common itself: an unknown customer is none
        Assert.Equal("1 30; 2 40; 3 80; 4 30; 5 5; - 480", await Ask(new([new("customers.Id")], [new("Amount")])));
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
        Assert.Equal("1 2; 2 1; 3 1; 4 1; 5 1; - 2", await Ask(new([new("customers.Id")], [new("Products")])));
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

        Assert.Equal("DE 1 60; FR 2 150; JP 1 -; - 1 7", Text(await model.ExecuteAsync(new([new("Country")], [new("Count"), new("budgets.Amount")]))));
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
            Pages = [new() { Visuals = [new() { Title = "V", Model = "sales", Axis = [new("customers.Country")], Values = [new("budgets.calc_1")], Filters = [new("budgets.calc_1", FilterOperator.GreaterThan, ["1"])] }] }],
        };

        Assert.Empty(ReportValidator.Validate(report, Models.Select(m => Of(m.Metadata.Name).Metadata)));
        Assert.NotEmpty(ReportValidator.Validate(report, Models.Select(m => m.Metadata)));
        // A formula has the fields of the related models too
        report = report with { Measures = [report.Measures[0] with { Formula = "[sales.Amount] / 2" }] };
        Assert.Empty(ReportValidator.Validate(report, Models.Select(m => Of(m.Metadata.Name).Metadata)));
        report = report with { Measures = [report.Measures[0] with { Formula = "[sales.Gone] / 2" }] };
        Assert.Single(ReportValidator.Validate(report, Models.Select(m => Of(m.Metadata.Name).Metadata)));
    }

    // --- Values and filters agree

    private sealed record Day(DateTime Date, int Year);

    private sealed record Signed(int Id, string Country, DateTime Signup);

    private sealed record Plan(string Country, DateOnly Day, decimal Amount);

    private static RelatedSemanticModel Over(RelationContext relations, params ISemanticModel[] models) =>
        new((QuerySemanticModel)models[0], relations, name => models.FirstOrDefault(m => m.Metadata.Name == name));

    private static MeasureRef Before(string measure, MeasureRef? of = null) => (of ?? new(measure)) with { Time = MeasureTime.PreviousYear };

    private static async Task<string> On(RelatedSemanticModel model, AnalyticQuery query) =>
        Text(await model.ExecuteWithTimeAsync(query, new DateOnly(2025, 12, 31), CancellationToken.None));

    [Fact]
    public async Task The_column_in_common_may_also_be_a_value()
    {
        var model = Over(Relations(), [SemanticModel.For(Sales, "sales"), .. Models.Skip(1)]);

        // 1 + 4 + 1, and the unknown customer
        Assert.Equal("DE 2; FR 6; JP 3; - 14", Text(await model.ExecuteAsync(new([new("customers.Country")], [new("Customer")]))));
        Assert.Equal("1 2; 2 2; 3 3; 4 4; 5 5; - 9", Text(await model.ExecuteAsync(new([new("customers.Id")], [new("Customer")]))));
        Assert.Equal("DE 60 1; FR 150 2; US 7 1", await Ask(new([new("countries.Code")], [new("budgets.Amount"), new("budgets.Country")])));
    }

    [Fact]
    public async Task A_comparison_moves_the_dates_of_the_measure_only()
    {
        Signed[] customers = [new(1, "FR", new(2024, 1, 1)), new(2, "DE", new(2024, 6, 1)), new(3, "JP", new(2023, 1, 1)), new(4, "FR", new(2023, 1, 1))];
        var model = Over(Relations(), SalesModel, SemanticModel.For(customers, "customers").Column(c => c.Id), Find("countries")!, Find("budgets")!);
        FilterSpec[] filters = [In("customers.Signup", "2024") with { Grain = DateGrain.Year }, In("Date", "2025") with { Grain = DateGrain.Year }];
        MeasureRef[] measures = [new("Amount"), Before("Amount")];

        // The same customers a year before, not those who signed up then
        Assert.Equal("60 10", await On(model, new([], measures, filters)));
        Assert.Equal("DE 40 -; FR 20 10", await On(model, new([new("customers.Country")], measures, filters)));
        // By the day they signed up, it is the one that moves
        Assert.Equal("2024 70 110", await On(model, new([new("customers.Signup", DateGrain.Year)], measures, [filters[0]])));
    }

    [Fact]
    public async Task A_calendar_filters_the_other_period_by_any_of_its_columns()
    {
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).Select(d => new Day(d, d.Year));
        var relations = Relations();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        var model = Over(relations, [.. Models, SemanticModel.For(days, "calendar").Column(d => d.Year, aggregation: Aggregation.None)]);
        MeasureRef[] measures = [new("Amount"), Before("Amount")];
        FilterSpec[] year = [In("calendar.Year", "2025")];

        Assert.Equal("625 40", await On(model, new([], measures, year)));
        Assert.Equal("DE 40 -; FR 20 40; JP 80 -; - 485 -", await On(model, new([new("customers.Country")], measures, year)));
        Assert.Equal("202501 60 10; 202502 85 30; 202503 480 -", (await On(model, new([new("calendar.Date", DateGrain.Month)], measures, year))).Replace("2025-", "2025"));
        Assert.Equal("202502 145; 202503 625", (await On(model, new([new("calendar.Date", DateGrain.Month)], [new("Amount") { Time = MeasureTime.YearToDate }],
            [PeriodFilters.Between("calendar.Date", new(2025, 2, 1), new(2025, 3, 31))]))).Replace("2025-", "2025"));
    }

    [Fact]
    public async Task A_measure_that_the_dates_do_not_reach_has_no_other_period()
    {
        MeasureRef[] measures = [new("budgets.Amount"), Before("budgets.Amount"), new("Amount"), Before("Amount")];

        Assert.Equal("DE 60 - 40 -; FR 150 - 20 40; JP - - 80 -; US 7 - - -; - - - 485 -",
            await On(Of("sales"), new([new("countries.Code")], measures, [In("Date", "2025") with { Grain = DateGrain.Year }])));
    }

    [Fact]
    public async Task Totals_to_date_follow_dates_of_different_types()
    {
        Plan[] plans = [new("FR", new(2025, 1, 5), 100m), new("DE", new(2025, 1, 6), 60m), new("FR", new(2025, 2, 7), 50m)];
        var relations = Relations();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        relations.Add(new("plans", "Day", "calendar", "Date"));
        var model = Over(relations, [.. Models, SemanticModel.For(Sales.Select(s => new Day(s.Date, s.Date.Year)).Distinct(), "calendar"), SemanticModel.For(plans, "plans")]);
        var toDate = new MeasureRef("plans.Amount") { Time = MeasureTime.YearToDate };

        var result = await model.ExecuteWithTimeAsync(new([new("calendar.Date")], [new("Amount"), new("plans.Amount"), toDate], [PeriodFilters.Between("calendar.Date", new(2025, 1, 1), new(2025, 2, 28))]));

        // The total of the plans stands where only the sales have a day
        Assert.Equal("20 100 100; 40 60 160; 80 50 210; 5 - 210", string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Skip(1).Select(v => v is null ? "-" : Convert.ToString(v, CultureInfo.InvariantCulture))))));
    }

    private sealed record WorkDay(DateTime Date, int Year, int Quarter, DateTime MonthStart, bool IsWorked);

    // A sale of 1 each day of two years
    private static RelatedSemanticModel WithCalendar(params (string Model, string Field, ISemanticModel To, string ToField)[] more)
    {
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).ToArray();
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        foreach (var (from, field, to, toField) in more) relations.Add(new(from, field, to.Metadata.Name, toField));
        return Over(relations,
        [
            SemanticModel.For(days.Select(d => new Sale(1, "Bike", d, 1m)), "sales"),
            SemanticModel.For(days.Select(d => new WorkDay(d, d.Year, (d.Month + 2) / 3, new(d.Year, d.Month, 1), d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))), "calendar")
                .Column(d => d.Year, aggregation: Aggregation.None).Column(d => d.Quarter, aggregation: Aggregation.None),
            .. more.Select(m => m.To),
        ]);
    }

    private static readonly MeasureRef ToDate = new("Amount") { Time = MeasureTime.YearToDate };

    [Theory]
    [InlineData("calendar.Date")]
    [InlineData("Date")]
    public async Task A_total_to_date_keeps_the_days_of_a_calendar_that_make_no_period(string axis)
    {
        var model = WithCalendar();
        foreach (var worked in new[] { In("calendar.IsWorked", "true"), In("calendar.IsWorked", "false") with { Operator = FilterOperator.NotIn } })
        {
            // 23 days worked in January 2025, 20 in February
            Assert.Equal("23 23; 20 43", await Months(model, axis, [worked, PeriodFilters.Between(axis, new(2025, 1, 1), new(2025, 2, 28))]));
            Assert.Equal("20 43", await Months(model, axis, [worked, PeriodFilters.Between(axis, new(2025, 2, 1), new(2025, 2, 28))]));
        }
        // The same from the page, for a visual with fields of the sales only
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Table, Axis = [new("Date", DateGrain.Month)], Values = [new("Amount"), ToDate], Filters = [PeriodFilters.Between("Date", new(2025, 2, 1), new(2025, 2, 28))] };
        visual = await model.FilterAsync(visual, m => m == "calendar" ? [In("IsWorked", "true")] : [], new SetSource(_ => null));
        Assert.Equal("20 43", Values((await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Result));
    }

    [Fact]
    public async Task A_total_to_date_starts_with_its_year_whatever_the_period_of_the_calendar()
    {
        var model = WithCalendar();

        Assert.Equal("30 120; 31 151; 30 181", await Months(model, "calendar.Date", [In("calendar.Year", "2025"), In("calendar.Quarter", "2")]));
        Assert.Equal("30 120", await Months(model, "calendar.Date", [PeriodFilters.Between("calendar.Date", new(2025, 4, 1), new(2025, 4, 30))]));
        Assert.Equal("30 120", await Months(model, "calendar.Date", [PeriodFilters.Between("Date", new(2025, 4, 1), new(2025, 4, 30))]));
        Assert.Equal("30 120", await Months(model, "Date", [PeriodFilters.Between("calendar.Date", new(2025, 4, 1), new(2025, 4, 30))]));
    }

    private static QueryableSemanticModel<WorkDay> Calendar(IEnumerable<DateTime> days, Func<DateTime, bool> isWorked) =>
        SemanticModel.For(days.Select(d => new WorkDay(d, d.Year, (d.Month + 2) / 3, new(d.Year, d.Month, 1), isWorked(d))), "calendar")
            .Column(d => d.Year, aggregation: Aggregation.None).Column(d => d.Quarter, aggregation: Aggregation.None);

    [Fact]
    public async Task The_days_of_the_calendar_tell_its_periods()
    {
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).ToArray();
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        FilterSpec second = In("calendar.Quarter", "2"), year = In("calendar.Year", "2025"), worked = In("calendar.IsWorked", "true");
        RelatedSemanticModel Of(IEnumerable<DateTime> calendar, IEnumerable<DateTime> sales, Func<DateTime, bool>? isWorked = null) =>
            Over(relations, SemanticModel.For(sales.Select(d => new Sale(1, "Bike", d, 1m)), "sales"), Calendar(calendar, isWorked ?? (_ => true)));
        static bool IsWeekday(DateTime day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

        // Without the week-ends, or with the first day of each month only
        var weekdays = days.Where(IsWeekday).ToArray();
        Assert.Equal("22 86; 22 108; 21 129", await Months(Of(weekdays, weekdays), "calendar.Date", [second, year]));
        var firsts = days.Where(d => d.Day == 1).ToArray();
        Assert.Equal("1 4; 1 5; 1 6", await Months(Of(firsts, firsts), "calendar.Date", [second, year]));
        // "Is not" says the same
        Assert.Equal("1 4; 1 5; 1 6", await Months(Of(firsts, firsts), "calendar.Date", [new("calendar.Quarter", FilterOperator.NotIn, ["1", "3", "4"]), year]));
        // Each condition on its own: the days worked since January
        Assert.Equal("22 86; 22 108; 21 129", await Months(Of(days, days, IsWeekday), "calendar.Date", [second, year, worked]));
        // Two weeks in February and in April are no period of the year
        static bool IsHoliday(DateTime day) => day is { Month: 2 or 4, Day: < 15 };
        Assert.Equal("14 14; 14 28", await Months(Of(days, days, IsHoliday), "calendar.Date", [year, worked]));
        // The days that the calendar does not have are in none of its periods
        Assert.Equal("22 86; 22 108; 21 129", await Months(Of(weekdays, days), "Date", [second, year]));
    }

    [Fact]
    public async Task Each_calendar_has_its_own_days()
    {
        // Holidays on the same dates, one of them a Sunday that the calendar does not have
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).ToArray();
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        relations.Add(new("sales", "Date", "holidays", "Date"));
        var holidays = SemanticModel.For(new[] { new DateTime(2025, 1, 1), new(2025, 4, 20), new(2025, 5, 1) }.Select(d => new WorkDay(d, d.Year, 1, d, false)), "holidays");
        var model = Over(relations, SemanticModel.For(days.Select(d => new Sale(1, "Bike", d, 1m)), "sales"),
            Calendar(days.Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)), _ => true), holidays);

        Assert.Equal("22 86; 22 108; 21 129", await Months(model, "Date", [In("calendar.Quarter", "2"), In("calendar.Year", "2025")]));
        Assert.Equal("1 1; 1 2; 1 3", await Months(model, "Date", [In("holidays.IsWorked", "false")]));
    }

    private static readonly MeasureRef ToDateBefore = new("Amount") { Time = MeasureTime.PreviousYear with { Accumulation = MeasureTime.YearToDate.Accumulation } };

    [Fact]
    public async Task A_period_is_compared_on_the_days_that_the_calendar_has_then()
    {
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).ToArray();
        var weekdays = days.Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).ToArray();
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        async Task<string> Compared(IEnumerable<DateTime> calendar, ISemanticModel? other = null, params FilterSpec[] filters)
        {
            var model = Over(relations, SemanticModel.For(days.Select(d => new Sale(1, "Bike", d, 1m)), "sales"), other ?? Calendar(calendar, _ => true));
            return Values(await model.ExecuteWithTimeAsync(new([new("Date", DateGrain.Month)], [new("Amount"), Before("Amount"), ToDateBefore], filters), new DateOnly(2025, 12, 31), CancellationToken.None));
        }
        FilterSpec second = In("calendar.Quarter", "2"), year = In("calendar.Year", "2025");

        // 22, 23 and 20 working days in 2024, after the 65 of the first quarter
        Assert.Equal("22 22 87; 22 23 110; 21 20 130", await Compared(weekdays, null, second, year));
        // March 2025 starts and November ends on a week-end
        Assert.Equal("21 21 65", await Compared(weekdays, null, year, In("calendar.MonthStart", "202503") with { Grain = DateGrain.Month }));
        Assert.Equal("20 21 240", await Compared(weekdays, null, year, In("calendar.MonthStart", "202511") with { Grain = DateGrain.Month }));
        // An empty one
        Assert.Equal("", await Compared([], null, second, year));
        // A calendar that does not go back to 2024
        Assert.Equal("30 30 121; 31 31 152; 30 30 182", await Compared(days.Skip(366), null, second));
        // The holidays of 2025: the same dates in 2024
        var holidays = new[] { new DateTime(2025, 1, 1), new(2025, 5, 1), new(2025, 5, 8) };
        Assert.Equal("1 1 1; 2 2 3", await Compared(holidays, null, year));
        // A calendar on a server, which only answers whole visuals
        Assert.Equal("30 30 121; 31 31 152; 30 30 182", await Compared([], new Remote(Calendar(days, _ => true)), second, year));
    }

    private sealed record DayPlan(DateTime Day, string Country, string Type, decimal Amount);

    [Fact]
    public async Task A_model_with_several_rows_for_a_day_is_no_calendar()
    {
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).ToArray();
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "plans", "Day") { BothWays = true });
        var plans = SemanticModel.For(days.SelectMany(d => new[] { new DayPlan(d, "FR", "A", 1m), new(d, "DE", "B", 10m) }), "plans");
        var sales = SemanticModel.For(days.Select(d => new Sale(1, d.Day == 1 ? "Car" : "Bike", d, 1m)), "sales");
        AnalyticQuery Of(string measure, string axis, params FilterSpec[] filters) =>
            new([new(axis, DateGrain.Month)], [new(measure), Before(measure), ToDate with { Measure = measure }], [.. filters, In(axis, "202502") with { Grain = DateGrain.Month }]);

        var ofPlans = Over(relations, plans, sales);
        Assert.Equal("1 1 2", Values(await ofPlans.ExecuteWithTimeAsync(Of("Amount", "Day", In("Country", "FR"), In("sales.Product", "Car")), new DateOnly(2025, 12, 31), CancellationToken.None)));
        // No plan has both
        var ofSales = Over(relations, sales, plans);
        Assert.Empty((await ofSales.ExecuteWithTimeAsync(Of("Amount", "Date", In("plans.Country", "FR"), In("plans.Type", "B")), new DateOnly(2025, 12, 31), CancellationToken.None)).Rows);
    }

    [Theory]
    [InlineData("calendar.Date")]
    [InlineData("calendar.MonthStart")]
    [InlineData("Date")]
    public async Task Every_value_follows_the_periods_of_the_calendar(string axis)
    {
        var model = WithCalendar();
        var count = new MeasureRef("calendar.Date", Aggregation.DistinctCount);
        async Task<string> Of(MeasureRef[] values, params FilterSpec[] filters) =>
            Values(await model.ExecuteWithTimeAsync(new([new(axis, DateGrain.Month)], values, filters), new DateOnly(2025, 12, 31), CancellationToken.None));

        FilterSpec second = In("calendar.Quarter", "2"), year = In("calendar.Year", "2025");
        Assert.Equal("30 120; 31 151; 30 181", await Of([new("Amount"), ToDate], second, year));
        // 29 days in February 2024
        Assert.Equal("30 121; 31 152; 30 182", await Of([Before("Amount"), ToDate with { Time = MeasureTime.PreviousYear with { Accumulation = MeasureTime.YearToDate.Accumulation } }], second, year));
        // The calendar is not grouped by the dates of the sales
        if (axis != "Date") Assert.StartsWith("31 31; 28 29;", await Of([count, Before("", count)], year));
    }

    [Theory]
    [InlineData("calendar.Date")]
    [InlineData("calendar.MonthStart")]
    public async Task Conditions_on_several_columns_of_a_calendar_move_together(string axis)
    {
        var model = WithCalendar();
        MeasureRef[] values = [new("Amount"), Before("Amount"), ToDate];
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Matrix, Axis = [new("calendar.Year"), new(axis, DateGrain.Month)], Values = values, Filters = [In("calendar.Year", "2025"), In(axis, "202502", "202503") with { Grain = DateGrain.Month }] };

        var all = (await model.GetDataAsync(visual.ToDataRequest(model.Metadata) with { Today = new(2025, 12, 31) })).Matrix!;
        var top = (await model.GetDataAsync((visual with { Top = 100 }).ToDataRequest(model.Metadata) with { Today = new(2025, 12, 31) })).Matrix!;

        Assert.Equal([59d, 60d], all.GrandTotals.Take(2));
        Assert.Equal(all.GrandTotals, top.GrandTotals);
        Assert.Equal(all.RowTotals.Select(r => string.Join(" ", r)), top.RowTotals.Select(r => string.Join(" ", r)));
        // Two months picked in a table
        FilterSpec Picked(string year, string month) => FilterSpec.AnyOf([[In("calendar.Year", year), In(axis, month) with { Grain = DateGrain.Month }], [In("calendar.Year", "2025"), In(axis, "202503") with { Grain = DateGrain.Month }]]);
        Assert.Equal("59 60", Text(await model.ExecuteWithTimeAsync(new([], [new("Amount"), Before("Amount")], [Picked("2025", "202502")]), new DateOnly(2025, 12, 31), CancellationToken.None)));
        Assert.Equal("28 59; 31 90", await Months(model, axis, [Picked("2025", "202502")]));
    }

    [Fact]
    public async Task A_period_under_way_is_not_compared_after_today()
    {
        // Sales planned until December, of 1 each day
        var model = WithCalendar();
        MeasureRef before = ToDate with { Time = MeasureTime.PreviousYear with { Accumulation = MeasureTime.YearToDate.Accumulation } };
        foreach (var (from, axis) in new[] { (model, "calendar.Date"), (model, "Date") })
        {
            var result = await from.ExecuteWithTimeAsync(new([new(axis, DateGrain.Quarter)], [ToDate, before], [In(axis, "2025") with { Grain = DateGrain.Year }]), new DateOnly(2025, 6, 20), CancellationToken.None);

            Assert.Equal("90 91; 181 172; 273 -; 365 -", Values(result));
        }
    }

    [Fact]
    public async Task A_comparison_knows_the_days_that_every_filter_keeps()
    {
        var model = WithCalendar();
        (DateTime? From, DateTime? To) kept = default;
        var time = new TimeCatalog();
        time.Add(new ComparisonPeriod("test.kept", "Kept", c =>
        {
            kept = (c.From, c.To);
            return TimeShift.Of(-1, TimeUnit.Month);
        }));
        var before = new MeasureRef("Amount") { Time = new() { Period = "test.kept" } };
        FilterSpec[] filters = [In("calendar.IsWorked", "true", "false"), In("Date", "2025") with { Grain = DateGrain.Year }, In("calendar.Quarter", "2")];

        Assert.Equal("30 31; 31 30; 30 31", Values(await model.ExecuteWithTimeAsync(new([new("calendar.Date", DateGrain.Month)], [new("Amount"), before], filters), new DateOnly(2025, 12, 31), time, CancellationToken.None)));
        Assert.Equal((new DateTime(2025, 4, 1), new DateTime(2025, 7, 1)), kept);
    }

    private static async Task<string> Months(RelatedSemanticModel model, string axis, FilterSpec[] filters) =>
        Values(await model.ExecuteWithTimeAsync(new([new(axis, DateGrain.Month)], [new("Amount"), ToDate], filters), new DateOnly(2025, 12, 31), CancellationToken.None));

    private static string Values(ResultSet result) =>
        string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Skip(1).Select(v => v is null ? "-" : Convert.ToString(v, CultureInfo.InvariantCulture)))));

    [Fact]
    public async Task A_total_to_date_is_compared_where_the_other_period_has_no_row()
    {
        Plan[] plans = [new("FR", new(2024, 1, 5), 100m), new("FR", new(2025, 1, 6), 60m), new("FR", new(2025, 2, 7), 50m)];
        var toDate = new MeasureRef("Amount") { Time = MeasureTime.YearToDate };
        var before = new MeasureRef("Amount") { Time = MeasureTime.PreviousYear with { Accumulation = MeasureTime.YearToDate.Accumulation } };

        var result = await SemanticModel.For(plans, "plans").ExecuteWithTimeAsync(
            new([new("Day", DateGrain.Month)], [toDate, before], [In("Day", "2025") with { Grain = DateGrain.Year }]), new DateOnly(2025, 12, 31), CancellationToken.None);

        Assert.Equal("60 100; 110 100", Values(result));
    }

    [Fact]
    public async Task A_calendar_grouped_by_its_months_is_compared_with_the_other_year()
    {
        var model = WithCalendar();
        MeasureRef[] measures = [new("Amount"), Before("Amount")];
        FilterSpec[][] filters =
        [
            [In("calendar.MonthStart", "2025") with { Grain = DateGrain.Year }, In("calendar.Year", "2025")],
            [In("calendar.MonthStart", "2025") with { Grain = DateGrain.Year }, In("Date", "2025") with { Grain = DateGrain.Year }],
            [In("calendar.Year", "2025")],
        ];

        foreach (var kept in filters)
        {
            Assert.Equal("365 366", Values(await model.ExecuteWithTimeAsync(new([new("calendar.MonthStart", DateGrain.Year)], measures, kept), new DateOnly(2025, 12, 31), CancellationToken.None)));
            Assert.StartsWith("31 31; 28 29; 31 31", Values(await model.ExecuteWithTimeAsync(new([new("calendar.MonthStart")], measures, kept), new DateOnly(2025, 12, 31), CancellationToken.None)));
        }
    }

    [Fact]
    public async Task Two_models_related_on_the_same_column_have_unknown_values_of_their_own()
    {
        var holidays = SemanticModel.For(new Day[] { new(new(2024, 1, 1), 1), new(new(2026, 1, 1), 1) }, "holidays");
        var model = WithCalendar(("sales", "Date", holidays, "Date"));
        FilterSpec[] days = [PeriodFilters.Between("Date", new(2024, 1, 1), new(2024, 1, 3))];

        // One of the three days is a holiday. The calendar has them all, then none
        Assert.Equal("2024-01-01 2024-01-01 1; 2024-01-02 - 1; 2024-01-03 - 1", Dates(await model.ExecuteAsync(new([new("calendar.Date"), new("holidays.Date")], [new("Amount")], days))));

        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "calendar", "Date"));
        relations.Add(new("sales", "Date", "holidays", "Date"));
        var late = Over(relations, model.Model, SemanticModel.For(new Day[] { new(new(2024, 1, 2), 1) }, "calendar"), holidays);
        Assert.Equal("- 2024-01-01 1; 2024-01-02 - 1; - - 1", Dates(await late.ExecuteAsync(new([new("calendar.Date"), new("holidays.Date")], [new("Amount")], days, [new("holidays.Date"), new("calendar.Date")]))));

        static string Dates(ResultSet result) => string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Select(v => v switch { null => "-", DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), _ => Convert.ToString(v, CultureInfo.InvariantCulture) }))));
    }

    [Fact]
    public async Task A_period_of_the_sales_keeps_the_days_with_sales()
    {
        var days = Enumerable.Range(0, 731).Select(i => new DateTime(2024, 1, 1).AddDays(i)).Select(d => new Day(d, d.Year));
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "calendar", "Date") { BothWays = true });
        var model = Over(relations, SemanticModel.For(days, "calendar").Count("Days", "Days"), SalesModel);

        foreach (var filter in new[] { In("sales.Date", "2025") with { Grain = DateGrain.Year }, PeriodFilters.Between("sales.Date", new(2025, 1, 1), new(2025, 12, 31)) })
            Assert.Equal("6", Text(await model.ExecuteAsync(new([], [new("Days")], [filter]))));
    }

    private sealed record Moment(DateTimeOffset Date, string Product, int Amount);

    [Fact]
    public async Task The_same_day_at_two_places_loses_no_row()
    {
        Moment[] moments = [new(new(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(1)), "Bike", 1), new(new(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)), "Bike", 2)];
        var relations = new RelationContext();
        relations.Add(new("moments", "Date", "calendar", "Date"));
        var model = Over(relations, SemanticModel.For(moments, "moments"), SemanticModel.For(new Day[] { new(new(2025, 1, 1), 2025) }, "calendar"));

        Assert.Equal(3m, (await model.ExecuteAsync(new([new("calendar.Date")], [new("Amount")]))).Rows.Sum(r => Convert.ToDecimal(r[1])));
        var error = await Assert.ThrowsAsync<VisualQueryException>(() => model.ExecuteAsync(new([new("calendar.Date")], [new("Product", Aggregation.DistinctCount)])));
        Assert.Contains("cannot be shown by the columns of another model", error.Message);
        var visual = new VisualDefinition { Model = "moments", Type = VisualType.Matrix, Axis = [new("Date")], Legend = new("Product"), Values = [new("Amount")] };
        var matrix = (await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Matrix!;
        Assert.Equal((3d, 2), (matrix.GrandTotals[0], matrix.RowTotals.Count));
        Assert.Equal(3d, matrix.RowTotals.Sum(r => r[0]));
    }

    private sealed record Period(DateTime Day, int Year);

    [Fact]
    public async Task Two_fields_that_read_the_same_are_not_mistaken_for_each_other()
    {
        var relations = new RelationContext();
        relations.Add(new("sales", "Date", "Date", "Day"));
        var model = Over(relations, SalesModel, SemanticModel.For(new Period[] { new(new(2025, 1, 5), 25) }, "Date").Column(d => d.Year, aggregation: Aggregation.None));
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Table, Axis = [new("Date", DateGrain.Year), new("Date.Year")], Values = [new("Amount")] };

        var error = await Assert.ThrowsAsync<VisualQueryException>(() => model.GetDataAsync(visual.ToDataRequest(model.Metadata)));

        Assert.Contains("Date.Year", error.Message);
    }

    [Fact]
    public async Task The_catalogs_are_those_of_the_model()
    {
        var sales = SemanticModel.For(Sales, "sales");
        sales.Time = new TimeCatalog();
        var model = Over(Relations(), [sales, .. Models.Skip(1)]);

        Assert.Same(sales.Time, model.Time);
        Assert.Same(sales.Aggregations, model.Aggregations);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_matrix_that_hides_nothing_has_the_totals_of_the_one_that_shows_all()
    {
        var both = new RelationContext();
        both.Add(new("sales", "Product", "stock", "Country") { BothWays = true });
        // The products of the budget, some of them unknown to the sales, some missing on both sides
        var sales = SemanticModel.For(Sales.Append(new(1, null!, new(2025, 1, 1), 7m)), "sales").Column(s => s.Customer, aggregation: Aggregation.None);
        var stock = SemanticModel.For(new Budget[] { new("Bike", 2025, 1m), new("Bike", 2024, 2m), new("Van", 2025, 4m), new(null!, 2025, 8m) }, "stock");
        foreach (var (model, visual) in new[]
        {
            (Over(both, sales, stock), new VisualDefinition { Axis = [new("Product")], Values = [new("Amount"), new("stock.Amount")] }),
            (Over(both, stock, sales), new VisualDefinition { Axis = [new("sales.Product")], Values = [new("Amount"), new("sales.Amount")] }),
            (Over(both, stock, sales), new VisualDefinition { Axis = [new("Country")], Values = [new("Amount"), new("sales.Amount")] }),
            (Of("sales"), new VisualDefinition { Axis = [new("customers.Id")], Values = [new("Amount")] }),
            (Of("sales"), new VisualDefinition { Axis = [new("customers.Name"), new("Product")], Values = [new("Amount")] }),
        })
        {
            var matrix = visual with { Model = model.Metadata.Name, Type = VisualType.Matrix };
            var all = (await model.GetDataAsync(matrix.ToDataRequest(model.Metadata))).Matrix!;
            var top = (await model.GetDataAsync((matrix with { Top = 1000 }).ToDataRequest(model.Metadata))).Matrix!;

            Assert.Equal(all.GrandTotals, top.GrandTotals);
            for (var i = 0; i < all.GrandTotals.Count; i++) Assert.Equal(all.GrandTotals[i], all.RowTotals.Sum(r => r[i] ?? 0));
        }
    }

    [Fact]
    public async Task Elements_picked_among_the_blank_ones_keep_their_rows()
    {
        var filters = new FilterContext();
        filters.Load([new("customers", In("Id", [null]))]);

        Assert.Equal("480", await Filtered(filters, new() { Model = "sales", Values = [new("Amount")] }));
    }

    [Fact]
    public async Task Two_ways_to_the_same_model_are_refused()
    {
        var relations = Relations();
        relations.Add(new("sales", "Product", "stores", "Country"));
        relations.Add(new("stores", "Amount", "countries", "Code"));
        var model = Over(relations, [.. Models, SemanticModel.For(Budgets, "stores")]);

        var error = await Assert.ThrowsAsync<VisualQueryException>(() => model.ExecuteAsync(new([new("countries.Code")], [new("Amount")])));

        Assert.Equal("The values of “Sales” cannot be shown by “Code”: several paths of relations lead from one model to the other, each with values of its own.", error.Message);
        // The customers have one country
        Assert.Equal("DE 40; FR 60; JP 80; - 485", Text(await model.ExecuteAsync(new([new("customers.Country")], [new("Amount")]))));
    }

    [Fact]
    public async Task Conditions_on_the_rows_of_the_other_side_hold_for_the_same_row()
    {
        var both = new RelationContext();
        both.Add(new("sales", "Customer", "customers", "Id") { BothWays = true });
        var model = Over(both, Models);
        // Ada bought a bike in 2024, a lock in 2025
        FilterSpec[] filters = [FilterSpec.AnyOf([[In("Product", "Bike"), In("customers.Country", "FR")], [In("Product", "Lock"), In("customers.Country", "JP")]]), In("Date", "2025") with { Grain = DateGrain.Year }];

        Assert.Equal("3 80 1", Text(await model.ExecuteAsync(new([new("customers.Id")], [new("Amount"), new("customers.Count")], filters))));
    }

    [Fact]
    public async Task The_rows_of_a_matrix_are_not_asked_for_one_by_one()
    {
        var customers = Enumerable.Range(0, 200).Select(i => new Customer(i, $"N{i % 150}", "FR")).ToArray();
        var sales = Enumerable.Range(0, 400).Select(i => new Sale(i % 210, $"P{i % 2}", new(2025, 1, 1), i)).ToArray();
        var counted = new Counted(SemanticModel.For(customers, "customers").Column(c => c.Id));
        var model = Over(Relations(), SemanticModel.For(sales, "sales").Column(s => s.Customer, aggregation: Aggregation.None), counted);
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Matrix, Axis = [new("customers.Name"), new("Product")], Values = [new("Amount")], Sort = new("Amount", Descending: true), Top = 100 };

        var matrix = (await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Matrix!;

        Assert.Equal(matrix.RowTotals.Sum(r => r[0]), matrix.GrandTotals[0]);
        Assert.InRange(counted.Queries, 1, 8);
    }

    [Fact]
    public async Task The_last_date_is_shown_by_the_column_in_common()
    {
        var model = Of("sales");

        var result = await model.ExecuteAsync(new([new("customers.Id")], [new("Date", Aggregation.Max)], [In("customers.Id", "1", "2")]));

        Assert.Equal([new DateTime(2025, 1, 5), new DateTime(2025, 1, 6)], result.Rows.Select(r => r[1]).Cast<DateTime>());
    }

    [Fact]
    public async Task A_renamed_column_of_a_related_model_says_its_aggregation()
    {
        CalculatedMeasure[] measures = [new() { Name = "Amount", Caption = "Planned", Model = "budgets", Formula = "[Amount]" }];
        var visual = new VisualDefinition { Model = "sales", Axis = [new("countries.Code")], Values = [new("budgets.Amount"), new("budgets.Amount", Aggregation.Average)] };
        var model = Of("sales");

        var result = (await model.GetDataAsync(visual.ToDataRequest(model.Metadata, measures))).Result;

        Assert.Equal(["Code", "Planned", "Planned (Average)"], result.Columns.Select(c => c.Caption));
    }

    private sealed class Counted(QuerySemanticModel model) : QuerySemanticModel
    {
        private int _queries;

        public int Queries => _queries;

        public override ModelMetadata Metadata => model.Metadata;

        public override Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _queries);
            return model.ExecuteAsync(query, cancellationToken);
        }

        public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) => model.GetDistinctValuesAsync(request, cancellationToken);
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

    // What a group shows is what the visuals show once it is picked, and the rows of a matrix add up to its total
    [Fact]
    public async Task Random_groups_show_what_they_filter()
    {
        var random = new Random(11);
        for (var round = 0; round < 25; round++)
        {
            var bothWays = random.Next(2) == 0;
            var countries = Enumerable.Range(0, 4).Select(i => new Country($"C{i}", $"Z{random.Next(2)}")).ToArray();
            // Some countries and customers are unknown, some missing
            var customers = Enumerable.Range(0, 12).Select(i => new Customer(i, $"N{random.Next(9)}", random.Next(6) is var c && c == 5 ? null : $"C{c}")).ToArray();
            var sales = Enumerable.Range(0, 60).Select(_ => new Sale(random.Next(15) is var c && c == 14 ? null : c, $"P{random.Next(3)}", new(2024, random.Next(1, 4), 1), random.Next(100))).ToArray();
            var budgets = Enumerable.Range(0, 10).Select(_ => new Budget($"C{random.Next(6)}", 2024, random.Next(100))).ToArray();
            var relations = new RelationContext();
            relations.Add(new("sales", "Customer", "customers", "Id") { BothWays = bothWays });
            relations.Add(new("customers", "Country", "countries", "Code"));
            relations.Add(new("budgets", "Country", "countries", "Code"));
            var model = Over(relations, SemanticModel.For(sales, "sales").Column(s => s.Customer, aggregation: Aggregation.None), SemanticModel.For(customers, "customers").Column(c => c.Id),
                SemanticModel.For(countries, "countries"), SemanticModel.For(budgets, "budgets"));
            string[][] axes = [["countries.Code"], ["countries.Continent"], ["customers.Id"], ["customers.Name", "Product"], ["customers.Country", "countries.Continent"], ["customers.Id", "Product"]];
            var axis = axes[random.Next(axes.Length)];
            MeasureRef[] measures = axis[0].StartsWith("countries", StringComparison.Ordinal) ? [new("Amount"), new("budgets.Amount")] : [new("Amount"), new("Product", Aggregation.Count)];
            FilterSpec[] page = random.Next(2) == 0 ? [] : [In("Product", "P0", "P1")];

            var groups = await model.ExecuteAsync(new([.. axis.Select(a => new FieldRef(a))], measures, page));
            foreach (var row in groups.Rows)
            {
                var picked = axis.Select((a, i) => In(a, InvariantValue.Format(row[i])));
                Assert.Equal(Text(new(groups.Columns, [[.. row.Skip(axis.Length)]])), Text(await model.ExecuteAsync(new([], measures, [.. page, .. picked]))));
            }

            var matrix = new VisualDefinition { Model = "sales", Type = VisualType.Matrix, Axis = [.. axis.Select(a => new FieldRef(a))], Values = [new("Amount")], Filters = page, Sort = new("Amount", Descending: true), Top = random.Next(1, 30) };
            var shown = (await model.GetDataAsync(matrix.ToDataRequest(model.Metadata))).Matrix!;
            Assert.Equal(shown.RowTotals.Sum(r => r[0] ?? 0), shown.GrandTotals[0] ?? 0);
        }
    }
}
