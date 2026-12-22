namespace EasyBI.Tests;

/// <summary>A value shown against a total (<see cref="MeasureRef.ShowAs"/>): of everything the filters on rows keep.</summary>
public class ShowAsTests
{
    private sealed record Sale(string Region, string Channel, decimal Amount);

    // 1000 in all: North 400, South 100, East 500; Web 150, Shop 850
    private static readonly Sale[] Sales =
    [
        new("North", "Web", 100m), new("North", "Shop", 300m),
        new("South", "Web", 50m), new("South", "Shop", 50m),
        new("East", "Shop", 500m),
    ];

    private static QueryableSemanticModel<Sale> Model() =>
        SemanticModel.For(Sales, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Amount");

    private static VisualDefinition Table(params MeasureRef[] values) => new()
    {
        Model = "sales",
        Type = VisualType.Table,
        Axis = [new("Region")],
        Values = values,
        Sort = new("Region"),
    };

    private static MeasureRef Share(string showAs) => new("Amount") { ShowAs = showAs };

    private static async Task<ResultSet> DataAsync(VisualDefinition visual, QuerySemanticModel? model = null) =>
        (await VisualPipeline.DescribeAsync(model ?? Model(), visual)).Table!.Data;

    private static object?[] Column(ResultSet result, string key) => [.. result.Rows.Select(r => r[result.IndexOf(key)])];

    [Fact]
    public async Task A_value_is_shown_as_its_share_of_the_grand_total_next_to_itself()
    {
        var share = Share(ShowAsIds.PercentOfGrandTotal);
        var result = await DataAsync(Table(new("Amount"), share));

        Assert.Equal(["East", "North", "South"], Column(result, "Region"));
        Assert.Equal([500m, 400m, 100m], Column(result, "Amount"));
        Assert.Equal([0.5, 0.4, 0.1], Column(result, share.Key));
        var column = result.Columns[result.IndexOf(share.Key)];
        Assert.Equal(("Amount (% of grand total)", "P1"), (column.Caption, column.Format));
    }

    [Fact]
    public async Task The_total_counts_what_the_top_and_the_filters_on_measures_leave_out()
    {
        var share = Share(ShowAsIds.PercentOfGrandTotal);
        var top = Table(share) with { Sort = new(share.Key, Descending: true), Top = 2 };
        var filtered = Table(share) with { Filters = [new("Amount", FilterOperator.GreaterThan, ["200"]) { Aggregation = Aggregation.Sum }] };

        Assert.Equal([0.5, 0.4], Column(await DataAsync(top), share.Key));
        Assert.Equal([0.5, 0.4], Column(await DataAsync(filtered), share.Key));
    }

    [Fact]
    public async Task A_share_of_its_row_or_column_follows_the_axis_and_the_legend()
    {
        var (row, column) = (Share(ShowAsIds.PercentOfRowTotal), Share(ShowAsIds.PercentOfColumnTotal));
        var result = await DataAsync(Table(row, column) with { Legend = new("Channel"), Sort = null, Filters = [new("Region", FilterOperator.In, ["North"])] });

        var web = result.Rows.Single(r => Equals(r[result.IndexOf("Channel")], "Web"));
        // North sold 400, 100 of them on the web; the web sold 100 in the North (the South is filtered out)
        Assert.Equal((0.25, 1.0), (web[result.IndexOf(row.Key)], web[result.IndexOf(column.Key)]));
    }

    [Fact]
    public async Task The_total_of_an_average_is_the_average_of_all_the_rows()
    {
        var share = new MeasureRef("Amount", Aggregation.Average) { ShowAs = ShowAsIds.PercentOfGrandTotal };

        // The average of North is 200, of all the sales 200
        Assert.Equal([2.5, 1.0, 0.25], Column(await DataAsync(Table(share)), share.Key));
    }

    [Fact]
    public async Task A_matrix_shows_its_cells_and_totals_against_the_totals_of_their_row()
    {
        var share = Share(ShowAsIds.PercentOfRowTotal);
        var matrix = (await VisualPipeline.DescribeAsync(Model(), Table(share) with { Type = VisualType.Matrix, Legend = new("Channel"), Sort = null })).Matrix!.Data;

        var north = matrix.Rows.ToList().FindIndex(r => r.Labels[0] == "North");
        var web = matrix.Columns.ToList().FindIndex(c => c.Labels[0] == "Web");
        Assert.Equal(0.25, matrix.Cells[north][web][0]);
        Assert.Equal(1.0, matrix.RowTotals[north][0]);
        Assert.Equal(0.15, matrix.ColumnTotals[web][0]!.Value, 6);
        Assert.Equal(1.0, matrix.GrandTotals[0]);
    }

    private sealed record DatedSale(string Region, DateTime Date, decimal Amount);

    [Fact]
    public async Task A_value_compared_over_time_is_shown_against_the_total_of_its_period()
    {
        // In 2024: North 300, South 100; a year before: North 100, South 300
        var model = SemanticModel.For(new DatedSale[]
            {
                new("North", new(2024, 3, 1), 300m), new("South", new(2024, 3, 1), 100m),
                new("North", new(2023, 3, 1), 100m), new("South", new(2023, 3, 1), 300m),
            }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Date, "Date")
            .Column(s => s.Amount, "Amount");
        var lastYear = new MeasureRef("Amount") { Time = new() { Period = TimeIds.LastYear }, ShowAs = ShowAsIds.PercentOfGrandTotal };
        var visual = Table(lastYear) with { Filters = [new("Date", FilterOperator.In, ["2024"], DateGrain.Year)] };

        Assert.Equal([0.25, 0.75], Column(await DataAsync(visual, model), lastYear.Key));
    }

    [Fact]
    public async Task An_application_adds_its_own_way_of_showing_a_value()
    {
        var model = Model();
        model.ShowAs = new ShowAsCatalog().Add(new("acme.perThousand", "per thousand", ShowAsTotal.Grand, (value, total) => value / total * 1000) { Format = "N0" });
        var share = Share("acme.perThousand");

        Assert.Equal([500.0, 400.0, 100.0], Column(await DataAsync(Table(share), model), share.Key));
        await Assert.ThrowsAsync<VisualQueryException>(() => DataAsync(Table(Share("acme.unknown")), model));
    }

    [Fact]
    public async Task A_matrix_shows_its_cells_and_totals_against_the_totals_of_their_column()
    {
        var share = Share(ShowAsIds.PercentOfColumnTotal);
        var matrix = (await VisualPipeline.DescribeAsync(Model(), Table(share) with { Type = VisualType.Matrix, Legend = new("Channel"), Sort = null })).Matrix!.Data;

        var north = matrix.Rows.ToList().FindIndex(r => r.Labels[0] == "North");
        var web = matrix.Columns.ToList().FindIndex(c => c.Labels[0] == "Web");
        // The web sold 150, 100 of them in the North; the North sold 400 of the 1000
        Assert.Equal(100 / 150.0, matrix.Cells[north][web][0]!.Value, 6);
        Assert.Equal(0.4, matrix.RowTotals[north][0]!.Value, 6);
        Assert.Equal(1.0, matrix.ColumnTotals[web][0]);
        Assert.Equal(1.0, matrix.GrandTotals[0]);
    }

    [Fact]
    public async Task A_value_against_a_total_of_zero_shows_nothing()
    {
        var model = SemanticModel.For(new Sale[] { new("North", "Web", 0m), new("South", "Web", 0m) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Amount, "Amount");
        var share = Share(ShowAsIds.PercentOfGrandTotal);

        Assert.Equal([null, null], Column(await DataAsync(Table(share), model), share.Key));
    }

    [Fact]
    public async Task A_sort_and_a_top_on_a_share_keep_the_largest_shares_of_their_row()
    {
        var share = Share(ShowAsIds.PercentOfRowTotal);
        var visual = Table(share) with { Legend = new("Channel"), Sort = new(share.Key, Descending: true), Top = 2 };

        var result = await DataAsync(visual);

        // East-Shop 100%, North-Shop 75%
        Assert.Equal([1.0, 0.75], Column(result, share.Key));
        Assert.Equal(["East", "North"], Column(result, "Region"));
    }

    [Fact]
    public async Task A_model_extended_with_report_columns_computes_with_the_entries_of_its_own()
    {
        var model = Model();
        model.ShowAs = new ShowAsCatalog().Add(new("acme.perThousand", "per thousand", ShowAsTotal.Grand, (value, total) => value / total * 1000));
        var share = Share("acme.perThousand");
        var extended = (QuerySemanticModel)ColumnContext.Extend(model, () => [new ReportColumn { Name = "Big", Model = "sales", Formula = "[Amount] > 200" }]);

        Assert.Same(model.ShowAs, extended.ShowAs);
        Assert.Equal([500.0, 400.0, 100.0], Column(await DataAsync(Table(share), extended), share.Key));
    }

    [Fact]
    public void The_ways_of_showing_a_value_travel_to_a_client_without_their_code()
    {
        var catalog = new ShowAsCatalog().Add(new("acme.perThousand", new("Per thousand", ("fr", "Pour mille")), ShowAsTotal.Row, (v, t) => v / t * 1000) { Format = "N1" });

        var read = DataSerializer.DeserializeShowAs(DataSerializer.Serialize(catalog));

        var entry = Assert.Single(read.Definitions, d => d.Id == "acme.perThousand");
        Assert.Equal((ShowAsTotal.Row, "N1", null), (entry.Total, entry.Format, entry.Compute));
        Assert.Equal("Pour mille", entry.Caption.In(new("fr")));
        Assert.Equal("a.b", DataSerializer.DeserializeShowAs("""[{"id":"a.b"}]""").Caption("a.b"));
        Assert.Throws<System.Text.Json.JsonException>(() => DataSerializer.DeserializeShowAs("""[{"caption":"x"}]"""));
    }

    [Fact]
    public void An_application_entry_has_a_prefix_and_code()
    {
        var catalog = new ShowAsCatalog();

        Assert.Throws<ArgumentException>(() => catalog.Add(new("index", "Index", ShowAsTotal.Grand, (v, t) => v / t)));
        Assert.Throws<ArgumentException>(() => catalog.Add(new ShowAsDefinition("acme.index", "Index")));
        Assert.Equal("% of grand total", catalog.Caption(ShowAsIds.PercentOfGrandTotal));
    }

    [Fact]
    public void How_a_value_is_shown_is_saved_with_the_report_and_changes_its_key()
    {
        var share = Share(ShowAsIds.PercentOfGrandTotal);
        var report = new ReportDefinition { Pages = [new() { Visuals = [Table(share)] }] };

        var loaded = ReportSerializer.Deserialize(ReportSerializer.Serialize(report)).Pages[0].Visuals[0].Values[0];

        Assert.Equal(ShowAsIds.PercentOfGrandTotal, loaded.ShowAs);
        Assert.NotEqual(new MeasureRef("Amount").Key, share.Key);
    }
}
