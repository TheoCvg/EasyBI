
namespace EasyBI.Tests;

public class VisualTransferTests
{
    private static readonly CalculatedMeasure Rate = new() { Name = "calc_rate", Caption = "Rate", Model = "sales", Formula = "[Margin] / [Amount]", Format = "P1" };

    private static VisualDefinition Chart(string id, string measure = "Amount", string model = "sales") =>
        new() { Id = id, Title = id, Model = model, Axis = [new("Region")], Values = [new(measure)] };

    private static MeasureContext Measures(params CalculatedMeasure[] measures)
    {
        var context = new MeasureContext();
        context.Load(measures);
        return context;
    }

    private static bool Sales(string model) => model == "sales";

    private static string Json(VisualDefinition visual) => System.Text.Json.JsonSerializer.Serialize(visual, ReportSerializer.Options);

    [Fact]
    public void Pasted_visuals_get_new_ids_and_keep_the_rest()
    {
        var json = VisualTransfer.Copy([Chart("a"), Chart("b")], Measures());

        var pasted = VisualTransfer.Paste(json, Measures(), Sales).Select(p => p.Visual).ToArray();

        Assert.Equal(["a", "b"], VisualTransfer.Paste(json, Measures(), Sales).Select(p => p.CopiedId));
        Assert.Equal(["a", "b"], pasted.Select(v => v.Title));
        Assert.DoesNotContain(pasted, v => v.Id is "a" or "b");
        // Records compare their lists by reference: compare them as saved
        Assert.Equal(Json(Chart("a") with { Id = pasted[0].Id }), Json(pasted[0]));
    }

    [Fact]
    public void The_calculated_measures_of_the_visuals_come_with_them()
    {
        var json = VisualTransfer.Copy([Chart("a", "calc_rate")], Measures(Rate));
        var target = Measures();

        VisualTransfer.Paste(json, target, Sales);

        Assert.Equal([Rate], target.Measures);
    }

    [Fact]
    public void A_measure_whose_name_is_taken_by_another_definition_is_renamed_and_its_visuals_follow()
    {
        var json = VisualTransfer.Copy([Chart("a", "calc_rate") with { Sort = new("calc_rate.Sum", Descending: true) }], Measures(Rate));
        var other = Rate with { Formula = "[Amount] * 2" };
        var target = Measures(other);

        var pasted = Assert.Single(VisualTransfer.Paste(json, target, Sales)).Visual;

        var added = Assert.Single(target.Measures, m => m != other);
        Assert.Equal(Rate with { Name = added.Name }, added);
        Assert.Equal(added.Name, pasted.Values.Single().Measure);
        Assert.Equal(new SortSpec(added.Name + ".Sum", Descending: true), pasted.Sort);
    }

    [Fact]
    public void The_colors_of_a_renamed_measure_follow_it()
    {
        var value = new MeasureRef("calc_rate") { ShowAs = ShowAsIds.PercentOfGrandTotal };
        var json = VisualTransfer.Copy([Chart("a") with
        {
            Values = [value],
            Format = new() { Colors = [new(value.Key, "accent"), new("Channel", "#D64550") { Value = "Web", Measure = value.Key }, new("Region", "muted") { Value = "North" }] },
        }], Measures(Rate));

        var pasted = Assert.Single(VisualTransfer.Paste(json, Measures(Rate with { Formula = "[Amount] * 2" }), Sales)).Visual;

        var key = pasted.Values.Single().Key;
        Assert.NotEqual(value.Key, key);
        Assert.Equal([(key, null), ("Channel", key), ("Region", null)], pasted.Format!.Colors!.Select(c => (c.Field, c.Measure)));
    }

    [Fact]
    public void A_sort_on_a_share_of_a_renamed_measure_follows_it()
    {
        var share = new MeasureRef("calc_rate") { ShowAs = ShowAsIds.PercentOfGrandTotal };
        var json = VisualTransfer.Copy([Chart("a", "calc_rate") with { Values = [share], Sort = new(share.Key) }], Measures(Rate));
        var other = Rate with { Formula = "[Amount] * 2" };

        var pasted = Assert.Single(VisualTransfer.Paste(json, Measures(other), Sales)).Visual;

        Assert.Equal(pasted.Values.Single().Key, pasted.Sort!.Key);
        Assert.NotEqual(share.Key, pasted.Sort.Key);
    }

    [Theory]
    [InlineData("Amount", false)]
    [InlineData("Amount.Sum", true)]
    public void A_sort_on_a_column_grouped_by_is_not_the_one_of_its_renamed_value(string key, bool follows)
    {
        var ticket = new CalculatedMeasure { Name = "Amount", Caption = "Ticket", Model = "sales", Formula = "MAX([Amount])" };
        var chart = Chart("a") with { Axis = [new("Amount")], Values = [new("Amount", Aggregation.Sum)], Sort = new(key) };
        var metadata = SemanticModel.For(new[] { new { Amount = 1m } }, "sales").Metadata;
        var target = Measures();

        var pasted = Assert.Single(VisualTransfer.Paste(VisualTransfer.Copy([chart], Measures(ticket)), target, Sales, _ => metadata)).Visual;

        var value = Assert.Single(pasted.Values);
        Assert.Equal(Assert.Single(target.Measures).Name, value.Measure);
        Assert.Equal(new FieldRef("Amount"), Assert.Single(pasted.Axis));
        Assert.Equal(follows ? value.Key : "Amount", pasted.Sort!.Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_measure_used_only_by_a_filter_or_a_tooltip_comes_with_the_visual(bool inTooltip)
    {
        var rate = NumericFilters.Compare("calc_rate", FilterOperator.GreaterThan, 0.1);
        var visual = inTooltip ? Chart("a") with { Tooltip = new() { Values = [new("calc_rate")] } } : Chart("a") with { Filters = [rate] };
        var json = VisualTransfer.Copy([visual], Measures(Rate));
        var (empty, taken) = (Measures(), Measures(Rate with { Formula = "[Amount] * 2" }));

        var kept = Assert.Single(VisualTransfer.Paste(json, empty, Sales)).Visual;
        var renamed = Assert.Single(VisualTransfer.Paste(json, taken, Sales)).Visual;

        string Used(VisualDefinition v) => inTooltip ? v.Tooltip!.Values.Single().Measure : v.Filters.Single().Field;
        Assert.Equal([Rate], empty.Measures);
        Assert.Equal("calc_rate", Used(kept));
        Assert.Equal(taken.Measures[1].Name, Used(renamed));
        Assert.Equal(Rate.Formula, taken.Measures[1].Formula);
    }

    [Fact]
    public void A_filter_on_the_rows_still_reads_the_column_whose_measure_is_renamed()
    {
        var largest = new CalculatedMeasure { Name = "Amount", Caption = "Largest", Model = "sales", Formula = "MAX([Amount])" };
        var metadata = SemanticModel.For(new[] { new { Region = "", Amount = 1m } }, "sales").Metadata;
        var chart = Chart("a") with
        {
            Filters = [NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 1), NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 9, Aggregation.Sum)],
        };
        var target = Measures();

        var pasted = Assert.Single(VisualTransfer.Paste(VisualTransfer.Copy([chart], Measures(largest), _ => metadata), target, Sales, _ => metadata)).Visual;

        Assert.Equal(["Amount", Assert.Single(target.Measures).Name], pasted.Filters.Select(f => f.Field));
    }

    [Fact]
    public void A_renamed_column_that_the_visual_averages_is_still_averaged()
    {
        var ticket = new CalculatedMeasure { Name = "Amount", Caption = "Ticket", Model = "sales", Formula = "[Amount]" };
        var metadata = SemanticModel.For(new[] { new { Region = "", Amount = 1m } }, "sales").Metadata;
        var target = Measures();
        MeasureRef average = new("Amount", Aggregation.Average);

        var pasted = Assert.Single(VisualTransfer.Paste(VisualTransfer.Copy([Chart("a") with { Values = [average] }], Measures(ticket)), target, Sales, _ => metadata)).Visual;

        Assert.Equal(average, Assert.Single(pasted.Values));
        Assert.Empty(target.Measures);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_renamed_column_keeps_its_new_name_where_the_visuals_do_not_choose_its_aggregation(bool hasMetadata)
    {
        var ticket = new CalculatedMeasure { Name = "Amount", Caption = "Ticket", Model = "sales", Formula = "[Amount]", Format = "C2" };
        var metadata = SemanticModel.For(new[] { new { Region = "", Amount = 1m } }, "sales").Metadata;
        // Without metadata, the target's own definition tells that the name is taken
        var target = hasMetadata ? Measures() : Measures(ticket with { Caption = "Other" });
        MeasureRef average = new("Amount", Aggregation.Average);
        var both = Chart("a") with { Values = [average, new("Amount")], Sort = new("Amount.Average") };

        var pasted = VisualTransfer.Paste(VisualTransfer.Copy([both, Chart("b") with { Sort = new("Amount") }], Measures(ticket)), target, Sales, hasMetadata ? _ => metadata : null);

        var name = Assert.Single(target.Measures, m => m.Caption == "Ticket").Name;
        Assert.NotEqual("Amount", name);
        Assert.Equal([average, new(name)], pasted[0].Visual.Values);
        Assert.Equal("Amount.Average", pasted[0].Visual.Sort!.Key);
        Assert.Equal(new MeasureRef(name), Assert.Single(pasted[1].Visual.Values));
        Assert.Equal(name, pasted[1].Visual.Sort!.Key);
    }

    [Theory]
    // Renamed only: the formulas read the column as before
    [InlineData("[Amount]", "IF([Amount] > 1; MAX([Amount]; [Amount] < 100); -[Amount])", "IF([Amount] > 1; MAX([Amount]; [Amount] < 100); -[Amount])")]
    // Computed another way: its value follows the new name, not the rows
    [InlineData("MIN([Amount])", "IF([Amount] > 1; MAX([Amount]; [Amount] < 100); -[Amount])", "IF([calc_new] > 1; MAX([Amount]; [Amount] < 100); -[calc_new])")]
    public async Task A_pasted_formula_still_reads_the_rows_of_a_column_that_the_report_redefines(string redefinition, string formula, string expected)
    {
        var model = SemanticModel.For(new[] { new { Region = "North", Amount = 2m }, new { Region = "North", Amount = 13m } }, "sales");
        var source = Measures(
            new CalculatedMeasure { Name = "Amount", Caption = "Ticket", Model = "sales", Formula = redefinition },
            new CalculatedMeasure { Name = "calc_r", Caption = "R", Model = "sales", Formula = formula });
        var target = Measures();

        var json = VisualTransfer.Copy([Chart("a", "calc_r")], source, _ => model.Metadata);
        var pasted = Assert.Single(VisualTransfer.Paste(json, target, Sales, _ => model.Metadata)).Visual;

        var renamed = target.Measures.FirstOrDefault(m => m.Caption == "Ticket")?.Name ?? "Amount";
        Assert.Equal(expected.Replace("calc_new", renamed), target.Measures.Single(m => m.Caption == "R").Formula);
        var result = await model.ExecuteAsync(pasted.ToQuery(target.Measures, model.Metadata));
        Assert.Equal(13d, Convert.ToDouble(Assert.Single(result.Rows)[1]));
    }

    private static VariableContext Variables(params ReportVariable[] variables)
    {
        var context = new VariableContext();
        context.Load(variables);
        return context;
    }

    [Fact]
    public void The_measures_of_a_variable_come_with_it_and_it_follows_their_new_names()
    {
        // The set reads the rate, whose formula reads a parameter; the computed value reads another measure, and the rows of Amount
        var scaled = Rate with { Formula = "[Margin] / [Amount] * [@Scale]" };
        var cost = new CalculatedMeasure { Name = "calc_cost", Caption = "Cost", Model = "sales", Formula = "[Amount] - [Margin]" };
        var best = new ReportVariable { Name = "Best", Model = "sales", Formula = "SELECT TOP 5 [Region] WHERE [calc_rate] > [@Floor] ORDER BY [calc_rate] DESC" };
        var floor = new ReportVariable { Name = "Floor", Model = "sales", Formula = "[calc_cost] + MAX([Amount])" };
        var scale = new ReportVariable { Name = "Scale", Model = "sales", Formula = "2" };
        var visual = Chart("a") with { Axis = [new("Region") { Set = "Best" }] };
        var json = VisualTransfer.Copy([visual], Measures(scaled, cost), variables: Variables(best, floor, scale));

        var (measures, variables) = (Measures(), Variables());
        VisualTransfer.Paste(json, measures, Sales, variables: variables);

        Assert.Equal([cost, scaled], measures.Measures.OrderBy(m => m.Name));
        Assert.Equal([best, floor, scale], variables.Variables.OrderBy(v => v.Name));

        // The names are taken: the formulas of the variables follow the new ones
        (measures, variables) = (Measures(Rate, cost with { Formula = "[Margin]" }), Variables());
        VisualTransfer.Paste(json, measures, Sales, variables: variables);

        var (newRate, newCost) = (measures.Measures.Single(m => m.Formula == scaled.Formula).Name, measures.Measures.Single(m => m.Formula == cost.Formula).Name);
        Assert.Equal(best.Formula.Replace("calc_rate", newRate), variables.Find("Best")!.Formula);
        Assert.Equal(floor.Formula.Replace("calc_cost", newCost), variables.Find("Floor")!.Formula);
    }

    [Fact]
    public void A_variable_the_target_has_keeps_its_own_measures()
    {
        // What only the copied formula needs stays out: the rate, its parameter, the floor and its measure
        var scaled = Rate with { Formula = "[Margin] / [Amount] * [@Scale]" };
        var cost = new CalculatedMeasure { Name = "calc_cost", Caption = "Cost", Model = "sales", Formula = "[Amount] - [Margin]" };
        var scale = new ReportVariable { Name = "Scale", Model = "sales", Formula = "2" };
        var floor = new ReportVariable { Name = "Floor", Model = "sales", Formula = "[calc_cost] / 100" };
        var best = new ReportVariable { Name = "Best", Model = "sales", Formula = "SELECT TOP 5 [Region] WHERE [calc_rate] > [@Floor] ORDER BY [calc_rate] DESC" };
        var own = best with { Formula = "SELECT TOP 3 [Region] ORDER BY [Amount] DESC" };
        var json = VisualTransfer.Copy([Chart("a") with { Axis = [new("Region") { Set = "Best" }] }], Measures(scaled, cost), variables: Variables(best, floor, scale));
        var (measures, variables) = (Measures(), Variables(own));

        VisualTransfer.Paste(json, measures, Sales, variables: variables);

        Assert.Empty(measures.Measures);
        Assert.Equal([own], variables.Variables);

        // Nor without the variables, or without the visual
        VisualTransfer.Paste(json, measures, Sales);
        var other = VisualTransfer.Copy([Chart("a", model: "stock") with { TopVariable = "Floor" }, Chart("b")], Measures(scaled, cost), variables: Variables(floor));
        VisualTransfer.Paste(other, measures, Sales, variables: variables);

        Assert.Empty(measures.Measures);
        Assert.Equal([own], variables.Variables);
    }

    [Fact]
    public void A_redefined_column_that_a_formula_reads_row_by_row_is_not_copied()
    {
        var smallest = new CalculatedMeasure { Name = "Amount", Caption = "Smallest", Model = "sales", Formula = "MIN([Amount])" };
        var largest = new CalculatedMeasure { Name = "calc_max", Caption = "Largest", Model = "sales", Formula = "MAX([Amount])" };
        var target = Measures();

        VisualTransfer.Paste(VisualTransfer.Copy([Chart("a", "calc_max")], Measures(smallest, largest)), target, Sales);

        Assert.Equal([largest], target.Measures);
    }

    [Fact]
    public void A_filter_on_the_rows_adds_no_measure_and_a_sort_on_a_value_of_the_tooltips_follows_it()
    {
        var ticket = new CalculatedMeasure { Name = "Amount", Caption = "Ticket", Model = "sales", Formula = "[Amount]" };
        var metadata = SemanticModel.For(new[] { new { Region = "", Amount = 1m } }, "sales").Metadata;
        MeasureRef average = new("Amount", Aggregation.Average);
        var filtered = Chart("a") with { Values = [average], Filters = [NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 1)] };
        var sorted = Chart("b") with { Tooltip = new() { Values = [average] }, Sort = new(average.Key) };
        VisualDefinition Paste(VisualDefinition visual, MeasureContext target) =>
            Assert.Single(VisualTransfer.Paste(VisualTransfer.Copy([visual], Measures(ticket), _ => metadata), target, Sales, _ => metadata)).Visual;
        var untouched = Measures();

        Paste(filtered, untouched);

        Assert.Empty(untouched.Measures);
        Assert.Equal(average.Key, Paste(sorted, Measures()).Sort!.Key);
    }

    [Fact]
    public void Without_metadata_a_comparison_on_a_field_still_filters_the_rows()
    {
        var largest = new CalculatedMeasure { Name = "Amount", Caption = "Largest", Model = "sales", Formula = "MAX([Amount])" };
        var chart = Chart("a") with { Filters = [NumericFilters.Compare("Amount", FilterOperator.LessThan, 15)] };

        var pasted = Assert.Single(VisualTransfer.Paste(VisualTransfer.Copy([chart], Measures(largest)), Measures(largest with { Caption = "Other" }), Sales)).Visual;

        Assert.Equal("Amount", Assert.Single(pasted.Filters).Field);
    }

    [Fact]
    public void Visuals_of_a_model_the_target_does_not_know_are_left_out_but_texts_are_kept()
    {
        var text = new VisualDefinition { Id = "t", Type = VisualType.Text, Text = new TextContent { Text = "Hello" } };
        var json = VisualTransfer.Copy([Chart("a", model: "stock"), text], Measures());

        var pasted = VisualTransfer.Paste(json, Measures(), Sales);

        Assert.Equal([VisualType.Text], pasted.Select(p => p.Visual.Type));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"schema\":\"other/v9\"}")]
    public void Content_that_is_not_copied_visuals_gives_nothing(string json) =>
        Assert.Empty(VisualTransfer.Paste(json, Measures(), Sales));
}
