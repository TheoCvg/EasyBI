using System.Globalization;

namespace EasyBI.Tests;

/// <summary>The columns of a report computed by a formula, row by row.</summary>
[Collection(CultureCollection.Name)]
public class ColumnFormulaTests
{
    private enum Size { Small, Large }

    [Flags]
    private enum Access { None, Read, Write }

    private sealed record Sale(int Id, string? Country, string City, decimal Price, int Quantity, double? Weight, bool Online, Size Size, Size? Former, DateTime Ordered, DateTime? Shipped, DateOnly Day);

    private static readonly Sale[] Sales =
    [
        new(1, "FR", "Lyon", 99.99m, 3, 0.5, true, Size.Small, Size.Large, new(2024, 1, 5), new(2024, 2, 1), new(2024, 1, 5)),
        new(2, "BE", "Gand", 10m, 0, null, false, Size.Large, null, new(2024, 3, 1), null, new(2024, 3, 1)),
        new(3, null, "Bonn", 250m, 2, 2, true, Size.Small, Size.Small, new(2025, 3, 1), new(2025, 3, 1), new(2025, 3, 1)),
    ];

    private static QueryableSemanticModel<Sale> Model() => SemanticModel.For(Sales, "sales", "Sales").Column(s => s.Price, "Unit price").Count("Number", "Count");

    private static ReportColumn Computed(string formula, string name = "computed") => new() { Name = name, Caption = name, Model = "sales", Formula = formula };

    private static QuerySemanticModel With(params ReportColumn[] columns)
    {
        var context = new ColumnContext();
        context.Load(columns);
        return (QuerySemanticModel)context.Apply(Model());
    }

    private static string Text(ResultSet result) =>
        string.Join("; ", result.Rows.Select(r => string.Join(" ", r.Select(v => v is null ? "-" : Convert.ToString(v, CultureInfo.InvariantCulture)))));

    /// <summary>The value of a formula for each sale.</summary>
    private static async Task<string> Values(string formula)
    {
        Assert.Null(ColumnFormula.Validate(formula, Model().Metadata));
        var model = With(Computed(formula));
        var result = await model.ExecuteAsync(new([new("Id"), new("computed")], []));
        // Picked in a chart, each of them filters the rows it shows
        foreach (var group in result.Rows.GroupBy(r => r[1]))
            Assert.Equal(group.Count(), (await model.ExecuteAsync(new([], [new("Count")], [new("computed", FilterOperator.In, [InvariantValue.Format(group.Key)])]))).Rows[0][0]);
        return string.Join("; ", result.Rows.Select(r => r[1] is DateTime d ? d.ToString("yyyy-MM-dd") : InvariantValue.Format(r[1]) ?? "-"));
    }

    [Theory]
    // Decimals stay exact
    [InlineData("[Price] * [Quantity]", "299.97; 0; 500")]
    [InlineData("[Price] * (1 + 0.2) - 1", "118.988; 11; 299")]
    [InlineData("-0.1 * [Price]", "-9.999; -1; -25")]
    [InlineData("[Price] / [Quantity]", "33.33; -; 125")]
    [InlineData("[Price] * [Weight]", "49.995; -; 500")]
    [InlineData("([Quantity] + 1) / 2", "2; 0.5; 1.5")]
    [InlineData("IF([Quantity] = 0; 0; [Price])", "99.99; 0; 250")]
    [InlineData("[Price] * IF([Online]; 0.9; 1)", "89.991; 10; 225")]
    [InlineData("[Price] * IF([Online]; 0.1)", "9.999; -; 25")]
    [InlineData("[Price] * ([Quantity] / 10)", "29.997; 0; 50")]
    [InlineData("[Price] * (3 / [Quantity])", "99.99; -; 375")]
    // Texts
    [InlineData("IF([Price] * [Quantity] > 100; \"Large\"; \"Small\")", "Large; Small; Large")]
    [InlineData("[City] & \" - \" & [Country]", "Lyon - FR; Gand - BE; Bonn - ")]
    [InlineData("[City] & [Size]", "LyonSmall; GandLarge; BonnSmall")]
    [InlineData("IF([Online]; [Size]; \"Shop\")", "Small; Shop; Small")]
    [InlineData("IF(ISBLANK([Country]); \"Unknown\"; [Country])", "FR; BE; Unknown")]
    [InlineData("IF([Former] = \"Large\"; [City])", "Lyon; -; -")]
    [InlineData("[Former]", "Large; -; Small")]
    // Conditions
    [InlineData("[Former] = [Size]", "False; False; True")]
    [InlineData("[Size] = \"Medium\"", "False; False; False")]
    [InlineData("[Size] = [City]", "False; False; False")]
    [InlineData("[Size] = IF([Online]; \"Small\"; \"Large\")", "True; True; True")]
    [InlineData("[Size] = IF([Online]; \"Small\"; \"Huge\")", "True; False; True")]
    [InlineData("NOT [Online] OR ISBLANK([Country])", "False; True; True")]
    [InlineData("ISBLANK([Price])", "False; False; False")]
    [InlineData("[City] & \"!\" = \"Lyon!\"", "True; False; False")]
    // Dates
    [InlineData("IF(ISBLANK([Shipped]); [Ordered]; [Shipped])", "2024-02-01; 2024-03-01; 2025-03-01")]
    [InlineData("IF([Online]; [Ordered]; \"2020-12-31\")", "2024-01-05; 2020-12-31; 2025-03-01")]
    public async Task A_formula_is_computed_on_each_row(string formula, string expected)
    {
        using var _ = TestCulture.Use("fr-FR");
        Assert.Equal(expected, await Values(formula));
    }

    [Theory]
    [InlineData("[Price] * 2", DataType.Number)]
    [InlineData("[City]", DataType.Text)]
    [InlineData("IF([Online]; [Ordered])", DataType.Date)]
    [InlineData("[Price] > 2", DataType.Boolean)]
    public void A_formula_tells_what_the_column_holds(string formula, DataType expected)
    {
        Assert.Equal(expected, ColumnFormula.TypeOf(formula, Model().Metadata));
        var field = With(Computed(formula) with { Format = "N1" }).Metadata.GetField("computed");
        // Numbers add up like those of the model
        Assert.Equal((FieldKind.Column, expected, expected == DataType.Number ? Aggregation.Sum : (Aggregation?)null, "N1"), (field.Kind, field.DataType, field.DefaultAggregation, field.Format));
    }

    [Theory]
    [InlineData("SUM([Unit price])", "SUM")]
    [InlineData("[Unit price] + COUNT()", "COUNT")]
    [InlineData("[Number] * 2", "[Number]")]
    [InlineData("[Unit price] * [@Rate]", "variables")]
    [InlineData("[Unit price] & \"x\"", "[Unit price]")]
    [InlineData("IF([Online]; [City]; 2)", "“2”")]
    [InlineData("IF([Online]; [Ordered]; \"soon\")", "\"soon\"")]
    [InlineData("IF([City]; 1; 2)", "[City]")]
    [InlineData("[City] * 2", "[City]")]
    [InlineData("1 + 1", "no column")]
    [InlineData("[Gone]", "Gone")]
    [InlineData("[City] &", "position")]
    [InlineData("ISBLANK()", "ISBLANK(value)")]
    [InlineData("", "empty")]
    public void What_a_column_cannot_compute_is_explained(string formula, string expected)
    {
        var problem = ColumnFormula.Check(formula, Model().Metadata, out var stored, out _);

        Assert.Contains(expected, problem!.Message);
        Assert.Null(stored);
        Assert.Null(ColumnFormula.TypeOf(formula, Model().Metadata));
    }

    [Fact]
    public void A_formula_is_typed_with_captions_and_stored_with_names()
    {
        var metadata = Model().Metadata;
        Assert.Null(ColumnFormula.Check(" [unit price] * [Quantity]", metadata, out var stored, out var type));
        Assert.Equal((" [Price] * [Quantity]", DataType.Number), (stored, type));
        Assert.Equal(" [Unit price] * [Quantity]", MeasureFormula.ToDisplay(stored!, metadata));
    }

    [Theory]
    [InlineData(FilterOperator.In, "Large", DateGrain.None, "Text")]
    [InlineData(FilterOperator.NotIn, "12.5", DateGrain.None, "Text, Number")]
    [InlineData(FilterOperator.In, "true", DateGrain.None, "Text, Boolean")]
    [InlineData(FilterOperator.In, "2024-02-01", DateGrain.None, "Text, Date")]
    [InlineData(FilterOperator.In, "2024", DateGrain.Year, "Date")]
    [InlineData(FilterOperator.Between, "2024-02-01", DateGrain.None, "Date")]
    [InlineData(FilterOperator.Range, "100", DateGrain.None, "Number")]
    [InlineData(FilterOperator.In, "[@Best]", DateGrain.None, "Text, Number, Date, Boolean")]
    public void A_filter_fits_the_columns_whose_values_it_can_read(FilterOperator @operator, string value, DateGrain grain, string expected)
    {
        var filter = new FilterSpec("f", @operator, [value, null], grain);
        Assert.Equal(expected, string.Join(", ", new[] { DataType.Text, DataType.Number, DataType.Date, DataType.Boolean }.Where(filter.Fits)));
        Assert.True(new FilterSpec("f", FilterOperator.GreaterThan, ["5"]) { Aggregation = Aggregation.DistinctCount }.Fits(DataType.Text));
    }

    [Theory]
    [InlineData("[Price] * [share]")]
    [InlineData("[share] * [Price]")]
    public async Task A_division_read_from_another_column_stays_exact(string formula)
    {
        var rows = new[] { new { Price = 99.99m, Quantity = 6, Parcels = 2 }, new { Price = 99.99m, Quantity = 6, Parcels = 0 } };
        var columns = new ColumnContext();
        columns.Load([Computed("[Quantity] / [Parcels]", "share"), Computed(formula), Computed("[computed] = 299.97", "same")]);
        var model = (QuerySemanticModel)columns.Apply(SemanticModel.For(rows, "sales"));
        Assert.Equal("0 - False; 2 299.97 True", Text(await model.ExecuteAsync(new([new("Parcels"), new("computed"), new("same")], []))));
    }

    [Fact]
    public async Task Exact_numbers_are_compared_with_all_their_digits()
    {
        var rows = new[] { new { A = 12345678901234567.1m, B = 12345678901234567.2m }, new { A = 1.5m, B = 1.50m } };
        var columns = new ColumnContext();
        columns.Load([Computed("[A] = [B]")]);
        var model = (QuerySemanticModel)columns.Apply(SemanticModel.For(rows, "sales").Count("Number", "Count"));
        Assert.Equal("False 1; True 1", Text(await model.ExecuteAsync(new([new("computed")], [new("Count")]))));
    }

    [Fact]
    public async Task Columns_of_the_model_keep_their_own_divisions()
    {
        var rows = new[] { new { Id = 1, Price = 2m, Total = 7, Quantity = 2 }, new { Id = 2, Price = 2m, Total = 7, Quantity = 0 } };
        var columns = new ColumnContext();
        columns.Load([Computed("[Price] * [Whole]", "whole"), Computed("[Price] * [Rate]", "rate"), Computed("[Price] * [Optional]", "optional")]);
        var model = (QuerySemanticModel)columns.Apply(SemanticModel.For(rows, "sales")
            .Column(r => r.Quantity == 0 ? 1 : r.Total / r.Quantity, name: "Whole")
            .Column(r => r.Quantity == 0 ? 0d : (double)r.Total / r.Quantity, name: "Rate")
            .Column(r => r.Quantity == 0 ? null : (double?)r.Total / r.Quantity, name: "Optional"));

        Assert.Equal("1 6 7 7; 2 2 0 -", Text(await model.ExecuteAsync(new([new("Id"), new("whole"), new("rate"), new("optional")], []))));
    }

    [Fact]
    public async Task Names_with_brackets_and_combined_values_are_read()
    {
        var rows = new[] { new { Price = 2m, Access = Access.Read | Access.Write }, new { Price = 3m, Access = Access.Read } };
        var columns = new ColumnContext();
        columns.Load([Computed("[Cost [€]]] * 2", "double"), Computed("\"!\" & [Access]", "access")]);
        var model = (QuerySemanticModel)columns.Apply(SemanticModel.For(rows, "sales").Column(r => r.Price, name: "Cost [€]"));

        Assert.Equal(["Cost [€]"], MeasureFormula.References("[Cost [€]]] * 2"));
        Assert.Equal("!Read 6; !Read, Write 4", Text(await model.ExecuteAsync(new([new("access")], [new("double")]))));
    }

    [Fact]
    public async Task Dates_of_variables_are_chosen_by_a_condition()
    {
        var variables = new VariableContext();
        variables.Load([new() { Name = "Start", Model = "sales", Formula = "\"2024-02-01\"" }, new() { Name = "Web", Model = "sales", Formula = "\"2025-01-01\"" }]);
        async Task<object?> Measure(string formula)
        {
            Assert.Null(MeasureFormula.Validate(formula, Model().Metadata, variables: variables.Variables));
            var measures = await variables.ResolveAsync([new() { Name = "m", Model = "sales", Formula = formula }], new SetSource(_ => Model()));
            return (await Model().ExecuteAsync(new([], [new("m")], Calculations: measures))).Rows[0][0];
        }

        Assert.Equal(2d, await Measure("COUNT([Ordered] >= IF([Online]; [@Web]; [@Start]))"));
        Assert.Equal(1d, await Measure("COUNT([Ordered] >= IF([Online]; [@Web]))"));
        Assert.Equal(2d, await Measure("COUNT([Day] >= IF([Online]; [@Web]; [@Start]))"));
    }

    [Fact]
    public async Task Dates_with_and_without_a_time_are_not_mixed() =>
        Assert.Contains("time", (await Assert.ThrowsAsync<VisualQueryException>(() => Values("IF([Online]; [Ordered]; [Day])"))).Message);

    [Fact]
    public async Task A_computed_column_is_used_like_one_of_the_model()
    {
        var model = With(
            // In any order, even made from each other
            new() { Name = "bins", Caption = "Bins", Model = "sales", Field = "total", Bins = new(200) },
            Computed("[Price] * [Quantity]", "total"), Computed("IF([bins] >= 200; \"Large\"; \"Small\")", "label"),
            Computed("IF(ISBLANK([Shipped]); [Ordered]; [Shipped])", "sent"));

        Assert.Equal("Large 799.97 2; Small 0 1", Text(await model.ExecuteAsync(new([new("label")], [new("total"), new("Count")]))));
        Assert.Equal("200 1; 400 1", Text(await model.ExecuteAsync(new([new("bins")], [new("Count")], [NumericFilters.Compare("total", FilterOperator.GreaterThan, 100)]))));
        Assert.Equal("2024 2; 2025 1", Text(await model.ExecuteAsync(new([new("sent", DateGrain.Year)], [new("Count")]))).Replace("DatePeriod ", ""));
        Assert.Equal("799.97", Text(await model.ExecuteAsync(new([], [new("m")], Calculations: [new() { Name = "m", Model = "sales", Formula = "SUM([total]; [label] = \"Large\")" }]))));
        Assert.Equal(["Large", "Small"], (await model.GetDistinctValuesAsync(new("label"))).Values);
        // After the columns of the model, before its measures
        var names = model.Metadata.Fields.Select(f => f.Name).ToList();
        Assert.True(names.IndexOf("total") > names.IndexOf("Day"));
        Assert.Equal(names.IndexOf("total") + 1, names.IndexOf("bins"));
    }

    [Fact]
    public void Columns_whose_formula_loops_or_reads_a_column_that_is_gone_are_left_out()
    {
        var metadata = Model().Metadata;
        ReportColumn[] columns = [Computed("[b] + 1", "a"), Computed("[a] + 1", "b"), Computed("[c]", "c"), Computed("[Gone] + 1", "d"), Computed("[Price]", "fine")];

        Assert.Equal(["fine"], ColumnContext.Apply(metadata, columns).Fields.Where(f => metadata.Fields.All(m => m.Name != f.Name)).Select(f => f.Name));
        var problems = ReportValidator.Validate(new() { Columns = columns }, [metadata]);
        Assert.Equal(4, problems.Count);
        Assert.Contains("“Gone”", problems[3]);

        // Made in one way only
        foreach (var column in new[] { Computed("[Price]") with { Bins = new(1) }, Computed("[Price]") with { Field = "Price" } })
        {
            Assert.False(ColumnContext.IsUsable(column, metadata));
            Assert.Single(ReportValidator.Validate(new() { Columns = [column] }, [metadata]));
        }
    }

    [Fact]
    public void A_query_carries_the_columns_that_a_formula_reads()
    {
        var columns = new ColumnContext();
        columns.Load([Computed("[total] > 100", "isLarge"), Computed("[Price] * [Quantity]", "total"), Computed("[City]", "unused")]);

        Assert.Equal(["isLarge", "total"], columns.UsedBy(new() { Model = "sales", Axis = [new("isLarge")] }).Select(c => c.Name));
        Assert.Equal(["isLarge"], columns.MadeFrom("sales", "total").Select(c => c.Name));
        Assert.Equal(["Price", "Quantity"], ColumnContext.SourcesOf(columns.Columns[1]));
    }

    [Fact]
    public void A_formula_is_saved_in_the_report()
    {
        var json = ReportSerializer.Serialize(new() { Columns = [Computed("[Price] * 2") with { Format = "N0" }] });

        Assert.DoesNotContain("\"field\"", json);
        Assert.Equal(("[Price] * 2", "N0", ""), ReportSerializer.Deserialize(json).Columns[0] is var read ? (read.Formula, read.Format, read.Field) : default);
    }

    [Fact]
    public async Task Measures_read_texts_and_missing_values_row_by_row_too()
    {
        async Task<object?> Measure(string formula)
        {
            Assert.Null(MeasureFormula.Validate(formula, Model().Metadata));
            return (await Model().ExecuteAsync(new([], [new("m")], Calculations: [new() { Name = "m", Model = "sales", Formula = formula }]))).Rows[0][0];
        }

        Assert.Equal(1d, await Measure("COUNT(ISBLANK([Country]))"));
        Assert.Equal(2d, await Measure("DISTINCTCOUNT(IF([Online]; \"Web\"; [City]))"));
        Assert.Equal(1d, await Measure("COUNT([City] & [Country] = \"LyonFR\")"));
        Assert.Equal(7d, await Measure("IF(ISBLANK(MIN([Weight]; [City] = \"Nice\")); 7; 0)"));
        Assert.Contains("\"a\"", MeasureFormula.Validate("IF([Price] > 1; \"a\"; \"b\")", Model().Metadata));
        Assert.Contains("“2”", MeasureFormula.Validate("COUNT([City] & 2 = \"x\")", Model().Metadata));
    }

    [Theory]
    [InlineData("", FormulaSlot.RowValue)]
    [InlineData("IF(", FormulaSlot.Condition)]
    [InlineData("IF([City] = \"x\"; ", FormulaSlot.RowValue)]
    [InlineData("ISBLANK(", FormulaSlot.DistinctField)]
    [InlineData("[City] ", FormulaSlot.AfterOperand)]
    [InlineData("[City] & ", FormulaSlot.RowValue)]
    public void What_can_be_written_in_the_formula_of_a_column_is_read_row_by_row(string text, FormulaSlot expected) =>
        Assert.Equal(expected, FormulaEditing.ContextAt(text, text.Length, ofColumn: true).Slot);
}
