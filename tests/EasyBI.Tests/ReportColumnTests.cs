using System.Globalization;

namespace EasyBI.Tests;

/// <summary>The columns users make in a report from those of a model: groups of values, bins of numbers.</summary>
[Collection(CultureCollection.Name)]
public class ReportColumnTests
{
    private enum Size { Small, Large }

    private sealed record Sale(int Id, string? Country, int Year, decimal Amount, double? Weight, bool Online, Size Size, DateTime Date, int Customer = 0);

    private sealed record Customer(int Id, string City, int Age);

    private static readonly Sale[] Sales =
    [
        new(1, "FR", 2023, 99.99m, 0.29, true, Size.Small, new(2023, 1, 1), 1), new(2, "BE", 2024, 100m, 0.3, false, Size.Large, new(2024, 2, 1), 2),
        new(3, "DE", 2025, 250.5m, null, true, Size.Small, new(2025, 3, 1), 3), new(4, null, 2025, -1m, -0.05, false, Size.Large, new(2025, 4, 1), 9),
        new(5, "FR", 2025, 199m, 1, true, Size.Small, new(2025, 4, 1), 1),
    ];

    private static QueryableSemanticModel<Sale> Model() => SemanticModel.For(Sales, "sales", "Sales").Count("Number", "Count");

    private static ReportColumn Grouped(string field, string? others, params ValueGroup[] groups) =>
        new() { Name = "grouped", Caption = "Grouped", Model = "sales", Field = field, Groups = new() { Groups = groups, Others = others } };

    private static ReportColumn Binned(string field, decimal width) => new() { Name = "binned", Caption = "Binned", Model = "sales", Field = field, Bins = new(width) };

    private static readonly ReportColumn French = Grouped("Country", null, new ValueGroup("French", ["FR", "BE"]));

    private static (QuerySemanticModel Model, ColumnContext Columns) With(params ReportColumn[] columns)
    {
        var context = new ColumnContext();
        context.Load(columns);
        return ((QuerySemanticModel)context.Apply(Model()), context);
    }

    private static string Text(ResultSet result) =>
        string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Select(v => v is null ? "-" : Convert.ToString(v, CultureInfo.InvariantCulture)))));

    private static async Task<string> By(ReportColumn column) => Text(await With(column).Model.ExecuteAsync(new([new(column.Name)], [new("Count")])));

    [Fact]
    public async Task Values_are_gathered_in_groups()
    {
        Assert.Equal("- 1; DE 1; French 3", await By(French));
        Assert.Equal("French 3; Others 2", await By(Grouped("Country", "Others", new ValueGroup("French", ["FR", "BE"]))));
        // The first group that has the value, the missing one too
        Assert.Equal("French 4; German 1", await By(Grouped("Country", null, new("French", ["FR", "BE", null]), new("German", ["DE", "FR"]))));
        // A group may have the name of a value that stays
        Assert.Equal("- 1; DE 2; FR 2", await By(Grouped("Country", null, new ValueGroup("DE", ["BE"]))));
    }

    [Fact]
    public async Task Other_values_than_texts_are_gathered_too()
    {
        using var _ = TestCulture.Use("fr-FR");
        Assert.Equal("2025 3; Before 2", await By(Grouped("Year", null, new ValueGroup("Before", ["2023", "2024"]))));
        Assert.Equal("Shop 2; Web 3", await By(Grouped("Online", "Shop", new ValueGroup("Web", ["true"]))));
        Assert.Equal("Big 2; Small 3", await By(Grouped("Size", null, new ValueGroup("Big", ["Large"]))));
        // In invariant form, as filters have them
        Assert.Equal("- 1; -0.05 1; 0.29 1; 0.3 1; One 1", await By(Grouped("Weight", null, new ValueGroup("One", ["1", "what is this"]))));
    }

    [Fact]
    public async Task Numbers_are_cut_in_bins()
    {
        Assert.Equal("-100 1; 0 1; 100 2; 200 1", await By(Binned("Amount", 100)));
        Assert.Equal("2020 2; 2025 3", await By(Binned("Year", 5)));
        // Bounds as the user reads them, not 0.30000000000000004 nor 0.28
        Assert.Equal("- 1; -0.1 1; 0.2 1; 0.3 1; 1 1", await By(Binned("Weight", 0.1m)));
        Assert.Equal("- 1; -0.05 1; 0.29 1; 0.3 1; 1 1", await By(Binned("Weight", 0.010m)));
        Assert.Equal("-2.5 1; 97.5 1; 100 1; 197.5 1; 250 1", await By(Binned("Amount", 2.50m)));
    }

    [Theory]
    [InlineData(0.7f, 0.1, 0.7)]
    [InlineData(0.9f, 0.1, 0.9)]
    [InlineData(100.7f, 0.1, 100.7)]
    [InlineData(-0.7f, 0.1, -0.7)]
    [InlineData(2.39f, 0.1, 2.3)]
    public async Task Numbers_read_as_floats_are_in_the_bin_the_user_reads(float number, double width, double bin)
    {
        var columns = new ColumnContext();
        columns.Set(Binned("Value", (decimal)width));
        var model = (QuerySemanticModel)columns.Apply(SemanticModel.For(new[] { new { Value = number } }, "sales").Count("Number", "Count"));
        Assert.Equal(bin, Assert.Single((await model.ExecuteAsync(new([new("binned")], [new("Count")]))).Rows)[0]);
    }

    [Fact]
    public async Task Of_two_columns_of_the_same_name_the_first_one_that_can_be_computed_is_used()
    {
        var (model, _) = With(new ReportColumn { Name = "grouped", Model = "sales", Field = "Country" }, French, French with { Field = "Size", Groups = new() { Groups = [new("x", ["Small"])] } });
        Assert.Equal("- 1; DE 1; French 3", Text(await model.ExecuteAsync(new([new("grouped")], [new("Count")]))));
    }

    [Fact]
    public async Task A_column_of_the_report_is_used_like_one_of_the_model()
    {
        var (model, _) = With(French, Binned("Amount", 100));
        MeasureRef[] count = [new("Count")];

        Assert.Equal("- -100 1; DE 200 1; French 0 1; French 100 2", Text(await model.ExecuteAsync(new([new("grouped"), new("binned")], count))));
        Assert.Equal("100 2", Text(await model.ExecuteAsync(new([new("binned")], count, [new("grouped", FilterOperator.In, ["French"]), NumericFilters.Compare("binned", FilterOperator.GreaterThan, 50)]))));
        Assert.Equal("2", Text(await model.ExecuteAsync(new([], count, [new("binned", FilterOperator.In, ["100"])]))));
        Assert.Equal("2", Text(await model.ExecuteAsync(new([], [new("grouped", Aggregation.DistinctCount)]))));
        Assert.Equal("3", Text(await model.ExecuteAsync(new([], [new("m")], Calculations: [new() { Name = "m", Model = "sales", Formula = "COUNT([Id]; [grouped] = \"French\")".Replace("COUNT([Id];", "SUM(1;") }]))));
        Assert.Equal([null, "DE", "French"], (await model.GetDistinctValuesAsync(new("grouped"))).Values);
        Assert.Equal(["French"], (await model.GetDistinctValuesAsync(new("grouped") { Search = "fre" })).Values);
    }

    [Fact]
    public async Task A_column_may_be_made_from_another_one_of_the_report()
    {
        var sizes = Grouped("binned", null, new ValueGroup("Small", ["-100", "0"])) with { Name = "sizes" };
        var (model, columns) = With(sizes, Binned("Amount", 100));

        Assert.Equal("100 2; 200 1; Small 2", Text(await model.ExecuteAsync(new([new("sizes")], [new("Count")]))));
        Assert.Equal(["sizes", "binned"], columns.UsedBy(new() { Model = "sales", Axis = [new("sizes")] }).Select(c => c.Name));
        Assert.Equal(["sizes"], columns.MadeFrom("sales", "binned").Select(c => c.Name));

        // Each made from the other: none of them can be computed
        columns.Set(Binned("sizes", 1));
        Assert.DoesNotContain(model.Metadata.Fields, f => f.Name is "sizes" or "binned");
    }

    [Fact]
    public void The_model_follows_the_columns_of_the_report()
    {
        var source = Model();
        var columns = new ColumnContext();
        var changes = 0;
        columns.Changed += (_, _) => changes++;
        var model = columns.Apply(source);
        Assert.Same(model, columns.Apply(source));
        Assert.Same(source.Metadata, model.Metadata);

        columns.Set(French);
        var field = model.Metadata.GetField("grouped");
        Assert.Equal(("Grouped", FieldKind.Column, DataType.Text, null), (field.Caption, field.Kind, field.DataType, field.DefaultAggregation));
        // Next to the column it is made from
        Assert.Equal("Country", model.Metadata.Fields[model.Metadata.Fields.ToList().IndexOf(field) - 1].Name);
        Assert.Same(model.Metadata, model.Metadata);

        columns.Set(French with { Caption = "Language" });
        Assert.Equal("Language", model.Metadata.GetField("grouped").Caption);
        columns.Remove("sales", "grouped");
        columns.Remove("sales", "grouped");
        Assert.DoesNotContain(model.Metadata.Fields, f => f.Name == "grouped");
        Assert.Equal(3, changes);
        Assert.DoesNotContain(source.Metadata.Fields, f => f.Name == "grouped");
    }

    [Fact]
    public void A_column_that_its_model_cannot_compute_is_left_out()
    {
        var metadata = Model().Metadata;

        Assert.True(ColumnContext.IsUsable(French, metadata));
        Assert.True(ColumnContext.IsUsable(Binned("Amount", 0.5m), metadata));
        foreach (var column in new[]
        {
            French with { Field = "Gone" }, French with { Field = "Count" }, French with { Name = "Year" }, French with { Model = "other" }, French with { Field = "grouped" },
            French with { Field = "Date" }, French with { Groups = new() }, French with { Groups = null }, French with { Bins = new(1) },
            Binned("Amount", 0), Binned("Amount", -1), Binned("Country", 1),
        })
        {
            Assert.False(ColumnContext.IsUsable(column, metadata), column.ToString());
            var problem = Assert.Single(ReportValidator.Validate(new() { Columns = [column] }, [metadata]));
            Assert.Contains(column.Caption, problem);
        }
        Assert.Empty(ReportValidator.Validate(new() { Columns = [French], Pages = [new() { Visuals = [new() { Model = "sales", Axis = [new("grouped")], Values = [new("Count")] }] }] }, [metadata]));
        Assert.Single(ReportValidator.Validate(new() { Columns = [French, French with { Caption = "Twice" }] }, [metadata]));
    }

    [Fact]
    public async Task A_visual_is_drawn_with_the_columns_of_the_report()
    {
        var (model, _) = With(French, Binned("Amount", 100));
        var visual = new VisualDefinition { Model = "sales", Type = VisualType.Matrix, Axis = [new("grouped")], Legend = new("binned"), Values = [new("Count")] };

        var matrix = (await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Matrix!;
        Assert.Equal(5d, matrix.GrandTotals[0]);
        Assert.Equal([1d, 1d, 3d], matrix.RowTotals.Select(r => r[0]));

        // Compared with the year before, and since the start of the year
        visual = visual with
        {
            Type = VisualType.Table, Axis = [new("grouped"), new("Date", DateGrain.Year)], Legend = null,
            Values = [new("Amount"), new("Amount") { Time = MeasureTime.PreviousYear }, new("Amount") { Time = MeasureTime.YearToDate }],
        };
        var result = (await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Result;
        Assert.Equal("Grouped", result.Columns[0].Caption);
        Assert.Equal("- 2025 -1 - -1; DE 2025 250.5 - 250.5; French 2023 99.99 - 99.99; French 2024 100 99.99 100; French 2025 199 100 199", Text(result));
    }

    /// <summary>A server: what it answers depends on the request alone.</summary>
    private sealed class Server(ISemanticModel model) : ISemanticModel
    {
        public VisualDataRequest? Last { get; private set; }

        public ModelMetadata Metadata { get; } = DataSerializer.DeserializeMetadata(DataSerializer.Serialize(model.Metadata));

        public async Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
        {
            Last = DataSerializer.DeserializeRequest(DataSerializer.Serialize(request));
            return DataSerializer.DeserializeData(DataSerializer.Serialize(await model.GetDataAsync(Last, cancellationToken)));
        }

        public async Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
        {
            var values = await model.GetDistinctValuesAsync(DataSerializer.DeserializeValuesRequest(DataSerializer.Serialize(request)), cancellationToken);
            return DataSerializer.DeserializeValues(DataSerializer.Serialize(values), ColumnContext.Apply(Metadata, request.Columns).GetField(request.Field).DataType);
        }
    }

    [Fact]
    public async Task A_server_computes_the_columns_of_the_report()
    {
        var server = new Server(Model());
        var columns = new ColumnContext();
        columns.Load([French, Binned("Amount", 100)]);
        var model = columns.Apply(server);
        var visual = new VisualDefinition { Model = "sales", Axis = [new("grouped")], Values = [new("Count")] };

        Assert.Equal("- 1; DE 1; French 3", Text((await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Result));
        // Only what it needs
        Assert.Equal(["grouped"], server.Last!.Columns.Select(c => c.Name));
        Assert.Equal([-100d, 0d, 100d, 200d], (await model.GetDistinctValuesAsync(new("binned"))).Values.Select(Convert.ToDouble));
    }

    private static RelatedSemanticModel Related(ColumnContext? columns = null)
    {
        var relations = new RelationContext();
        relations.Add(new("sales", "Customer", "customers", "Id"));
        ISemanticModel sales = Model(), customers = SemanticModel.For(new Customer[] { new(1, "Lyon", 31), new(2, "Nice", 38), new(3, "Metz", 45) }, "customers", "Customers");
        ISemanticModel Of(ISemanticModel model) => columns?.Apply(model) ?? model;
        return new((QuerySemanticModel)Of(sales), relations, name => name == "sales" ? Of(sales) : name == "customers" ? Of(customers) : null);
    }

    private static readonly ReportColumn Ages = new() { Name = "ages", Caption = "Ages", Model = "customers", Field = "Age", Bins = new(10) };

    [Fact]
    public async Task A_visual_shows_the_columns_of_the_report_of_a_related_model()
    {
        var columns = new ColumnContext();
        columns.Load([Ages, French]);
        var visual = new VisualDefinition { Model = "sales", Axis = [new("customers.ages"), new("grouped")], Values = [new("Count")] };
        const string Expected = "30 French 3; 40 DE 1; - - 1";

        var model = Related(columns);
        Assert.Equal(("customers", "Ages"), (model.Metadata.GetField("customers.ages").Model, model.Metadata.GetField("customers.ages").Caption));
        Assert.Equal(Expected, Text((await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Result));
        // A filter on it goes through the relation
        var filtered = await model.FilterAsync(new() { Model = "sales", Values = [new("Count")] }, m => m == "customers" ? [new("ages", FilterOperator.In, ["30"])] : [], new SetSource(name => columns.Apply(Related().Sources.First(s => s.Metadata.Name == name))));
        Assert.Equal("3", Text((await model.GetDataAsync(filtered.ToDataRequest(model.Metadata))).Result));

        // The same from a server that knows the relations
        var server = new Server(Related());
        var remote = columns.Apply(server);
        Assert.Contains(remote.Metadata.Fields, f => f.Name == "customers.ages");
        Assert.Equal(Expected, Text((await remote.GetDataAsync(visual.ToDataRequest(remote.Metadata))).Result));
        Assert.Equal(2, server.Last!.Columns.Count);
        Assert.Equal([30d, 40d], (await remote.GetDistinctValuesAsync(new("customers.ages"))).Values.Select(Convert.ToDouble));
    }

    [Fact]
    public async Task What_is_remembered_follows_the_definition_of_the_columns()
    {
        var columns = new ColumnContext();
        columns.Load([Ages]);
        var model = Related(columns);
        async Task<string> Filtered()
        {
            var visual = await model.FilterAsync(new() { Model = "sales", Values = [new("Count")] }, m => m == "customers" ? [new("ages", FilterOperator.In, ["30"])] : [],
                new SetSource(name => model.Sources.First(s => s.Metadata.Name == name)));
            return Text((await model.GetDataAsync(visual.ToDataRequest(model.Metadata))).Result);
        }

        Assert.Equal("3", await Filtered());
        columns.Set(Ages with { Bins = new(5) });
        Assert.Equal("2", await Filtered());

        var variables = new VariableContext();
        variables.Load([new() { Name = "Bins", Model = "customers", Formula = "DISTINCTCOUNT([ages])" }]);
        async Task<string?> Count() => await variables.ValueAsync("Bins", new SetSource(name => model.Sources.First(s => s.Metadata.Name == name)));
        Assert.Equal("3", await Count());
        columns.Set(Ages with { Bins = new(100) });
        Assert.Equal("1", await Count());
    }

    [Fact]
    public void Columns_are_saved_in_the_report()
    {
        var report = new ReportDefinition { Columns = [Grouped("Country", "Others", new ValueGroup("French", ["FR", null])), Binned("Amount", 2.5m)] };

        var read = ReportSerializer.Deserialize(ReportSerializer.Serialize(report));

        Assert.Equal((2.5m, null), (read.Columns[1].Bins!.Width, read.Columns[1].Groups));
        Assert.Equal(("French", "Others"), (read.Columns[0].Groups!.Groups[0].Name, read.Columns[0].Groups!.Others));
        Assert.Equal(["FR", null], read.Columns[0].Groups!.Groups[0].Values);
        Assert.Empty(ReportSerializer.Deserialize("""{"schema":"easybi/v2"}""").Columns);
    }

    [Fact]
    public void Columns_are_copied_with_the_visuals_using_them()
    {
        var source = new ColumnContext();
        source.Load([Binned("Amount", 100), French, Grouped("binned", "Others", new ValueGroup("Low", ["0"])) with { Name = "sizes" }, Binned("Year", 5) with { Name = "unused" }]);
        var hierarchies = new HierarchyContext();
        hierarchies.Set(new() { Name = "h", Caption = "H", Model = "sales", Levels = [new("grouped"), new("Country")] });
        var model = source.Apply(Model());
        var json = VisualTransfer.Copy([new() { Model = "sales", Axis = [new("grouped") { Hierarchy = "h" }], Legend = new("sizes"), Values = [new("Count")] }], new(), _ => model.Metadata, hierarchies: hierarchies, columns: source);

        var (columns, pasted) = (new ColumnContext(), new HierarchyContext());
        var target = columns.Apply(Model());
        VisualTransfer.Paste(json, new(), m => m == "sales", _ => target.Metadata, hierarchies: pasted, columns: columns);

        Assert.Equal(["binned", "grouped", "sizes"], columns.Columns.Select(c => c.Name));
        Assert.Single(pasted.Hierarchies);
        // What the target already has stays
        columns.Set(French with { Caption = "Mine" });
        VisualTransfer.Paste(json, new(), m => m == "sales", _ => target.Metadata, columns: columns);
        Assert.Equal((3, "Mine"), (columns.Columns.Count, columns.Find("sales", "grouped")!.Caption));
    }
}
