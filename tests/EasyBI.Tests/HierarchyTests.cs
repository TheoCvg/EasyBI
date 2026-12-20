namespace EasyBI.Tests;

/// <summary>The hierarchies of a model and how the end user goes down them.</summary>
public class HierarchyTests
{
    private sealed record Sale(DateTime Date, string Region, string City, decimal Amount);

    private static readonly Sale[] Sales =
    [
        new(new(2023, 2, 1), "North", "Lille", 10m),
        new(new(2024, 1, 5), "North", "Lille", 20m),
        new(new(2024, 2, 5), "North", "Amiens", 30m),
        new(new(2024, 5, 5), "South", "Nice", 40m),
        new(new(2024, 5, 9), "South", "Arles", 50m),
    ];

    private static QueryableSemanticModel<Sale> Model() =>
        SemanticModel.For(Sales, "sales").Hierarchy("Geography", "Geo", s => s.Region, s => s.City);

    private static VisualDefinition ByDate(VisualType? type = null) => new()
    {
        Id = "visual", Model = "sales", Type = type ?? VisualType.Bar, Axis = [new("Date", DateGrain.Year) { Hierarchy = "Date" }], Values = [new("Amount")],
    };

    private static VisualDefinition ByPlace() => ByDate() with { Axis = [new("Region") { Hierarchy = "Geo" }] };

    private static DrillState State(VisualDefinition visual, DrillPath? path = null) => Drilling.StateOf(visual, Model().Metadata, path)!;

    // The rows of a visual once the moves are made: "2024/2024 Q1: 50"
    private static async Task<string> Rows(VisualDefinition visual, DrillPath path)
    {
        var shown = Drilling.Apply(visual, State(visual, path));
        var result = await Model().ExecuteAsync(shown.ToQuery());
        return string.Join(", ", result.Rows.Select(r => string.Join("/", r.Take(shown.Axis.Count)) + ": " + Convert.ToDouble(r[^1])));
    }

    private static SelectedElement Element(FieldRef field, object? value) => new([field], [value]);

    private static SelectedElement Year(int year) => Element(new("Date", DateGrain.Year), new DatePeriod(DateGrain.Year, year));

    [Fact]
    public void Dates_have_a_hierarchy_that_a_declared_one_replaces()
    {
        var hierarchies = Drilling.HierarchiesOf(Model().Metadata);

        Assert.Equal(["Geo", "Date"], hierarchies.Select(h => h.Name));
        Assert.Equal(["Region", "City"], hierarchies[0].Levels.Select(l => l.Key));
        Assert.Equal(["Date.Year", "Date.Quarter", "Date.Month", "Date.Day"], hierarchies[1].Levels.Select(l => l.Key));

        var own = Model().Hierarchy("Calendar", "Date", new FieldRef("Date", DateGrain.Year), new FieldRef("Date", DateGrain.Month)).Metadata;
        Assert.Equal(["Date.Year", "Date.Month"], Drilling.Find(own, "Date")!.Levels.Select(l => l.Key));
        Assert.Equal(2, Drilling.HierarchiesOf(own).Count);
    }

    [Fact]
    public void A_hierarchy_is_made_of_the_columns_of_the_model()
    {
        Assert.Throws<ArgumentException>(() => Model().Hierarchy("X", "X", s => s.Region));
        Assert.Throws<ArgumentException>(() => Model().Hierarchy("X", "X", s => s.Region, s => s.Region));
        Assert.Throws<ArgumentException>(() => Model().Hierarchy("X", "X", new FieldRef("Region"), new FieldRef("Unknown")));
        Assert.Throws<ArgumentException>(() => Model().Hierarchy("X", "X", new FieldRef("Region", DateGrain.Year), new FieldRef("City")));
        Assert.Throws<InvalidOperationException>(() => Model().Hierarchy("X", "Geo", s => s.Region, s => s.City));
        // A level cannot leave the model, but may still be named
        Assert.Throws<InvalidOperationException>(() => Model().Hide(s => s.City));
        Assert.Equal("Town", Model().Column(s => s.City, "Town").Metadata.GetField("City").Caption);
    }

    [Fact]
    public async Task A_visual_goes_into_an_element_level_by_level()
    {
        var visual = ByDate();
        Assert.Equal("2023: 10, 2024: 140", await Rows(visual, DrillPath.Start));

        var into = Drilling.Into(State(visual), Year(2024));
        Assert.Equal("2024 Q1: 50, 2024 Q2: 90", await Rows(visual, into));

        into = Drilling.Into(State(visual, into), Element(new("Date", DateGrain.Quarter), new DatePeriod(DateGrain.Quarter, 20242)));
        Assert.Equal("2024-05: 90", await Rows(visual, into));
        Assert.Equal(2, State(visual, into).Elements.Count);

        Assert.Equal("2024 Q1: 50, 2024 Q2: 90", await Rows(visual, Drilling.Up(State(visual, into))));
    }

    [Fact]
    public async Task A_visual_shows_the_next_level_alone_or_next_to_the_others()
    {
        Assert.Equal("Amiens: 30, Arles: 50, Lille: 30, Nice: 40", await Rows(ByPlace(), Drilling.Next(State(ByPlace()))));

        var expanded = Drilling.Expand(State(ByPlace()));
        Assert.Equal("North/Amiens: 30, North/Lille: 30, South/Arles: 50, South/Nice: 40", await Rows(ByPlace(), expanded));
        var state = State(ByPlace(), expanded);
        Assert.Equal((false, false, true), (state.CanGoDown, state.CanExpand, state.CanGoUp));
        Assert.Same(expanded, Drilling.Next(state));
    }

    [Fact]
    public async Task Going_into_an_element_of_several_levels_keeps_all_of_them()
    {
        var expanded = Drilling.Expand(State(ByDate()));
        var element = new SelectedElement([new("Date", DateGrain.Year), new("Date", DateGrain.Quarter), new("Region")],
            [new DatePeriod(DateGrain.Year, 2024), new DatePeriod(DateGrain.Quarter, 20241), "North"]);

        // The series of the click is not a level: the months of the quarter, for every region
        Assert.Equal("2024-01: 20, 2024-02: 30", await Rows(ByDate(), Drilling.Into(State(ByDate(), expanded), element)));
    }

    [Fact]
    public void An_axis_only_expands_as_far_as_its_type_takes_fields()
    {
        var path = DrillPath.Start;
        for (var i = 0; i < 5; i++) path = Drilling.Expand(State(ByDate(), path));
        Assert.Equal(VisualTypeCatalog.Default.Get(VisualType.Bar).Axis.MaxFields, State(ByDate(), path).Count);

        Assert.False(State(ByDate(VisualType.Pie)).CanExpand);
        Assert.True(State(ByDate(VisualType.Pie)).CanGoDown);
        Assert.Null(Drilling.StateOf(ByDate(VisualType.Kpi), Model().Metadata));

        // A table has no limit of its own
        path = DrillPath.Start;
        for (var i = 0; i < 3; i++) path = Drilling.Expand(State(ByDate(VisualType.Table), path));
        Assert.Equal(4, State(ByDate(VisualType.Table), path).Count);
    }

    [Fact]
    public void A_column_of_the_axis_that_becomes_a_level_shown_is_there_once()
    {
        var visual = ByPlace() with { Axis = [new("City"), new("Region") { Hierarchy = "Geo" }] };

        Assert.Equal(["City", "Region"], Drilling.Apply(visual, State(visual)).Axis.Select(a => a.Key));
        Assert.Equal(["Region", "City"], Drilling.Apply(visual, State(visual, Drilling.Expand(State(visual)))).Axis.Select(a => a.Key));
    }

    [Fact]
    public async Task An_element_picked_in_a_detail_is_the_one_of_what_was_gone_into()
    {
        var path = Drilling.Into(State(ByPlace()), Element(new("Region"), "North"));
        var state = State(ByPlace(), path);
        var shown = await VisualPipeline.DescribeAsync(Model(), Drilling.Apply(ByPlace() with { Id = "places" }, state));
        var filters = new FilterContext();

        filters.Select(shown, new CategorySelection(1), drill: state);

        var selection = Assert.Single(filters.Selections);
        Assert.Equal(["Region", "City"], selection.Filters.Select(f => f.Field));
        Assert.Equal("Region = North, City = Lille", selection.Describe(Model().Metadata));
        // The same element again: no longer picked
        filters.Select(shown, new CategorySelection(1), drill: state);
        Assert.Empty(filters.Selections);
    }

    [Fact]
    public void What_was_gone_into_reads_without_the_dates_that_the_last_one_tells()
    {
        var path = Drilling.Into(State(ByDate()), Year(2024));
        Assert.Equal("2024", State(ByDate(), path).Description);
        path = Drilling.Into(State(ByDate(), path), Element(new("Date", DateGrain.Quarter), new DatePeriod(DateGrain.Quarter, 20242)));
        var state = State(ByDate(), path);

        Assert.Equal(new FieldRef("Date", DateGrain.Quarter).Display(new DatePeriod(DateGrain.Quarter, 20242)), state.Description);
        // A month says them both; a region says nothing of them
        var month = Element(new("Date", DateGrain.Month), new DatePeriod(DateGrain.Month, 202405));
        Assert.Null(SelectedElement.Scope(state.Elements, [month]));
        Assert.Equal("Date.Quarter", Assert.Single(SelectedElement.Scope(state.Elements, [Element(new("Region"), "North")])!.Fields).Key);
        // Both picked together: the region still needs the quarter
        Assert.Equal("Date.Quarter", Assert.Single(SelectedElement.Scope(state.Elements, [month, Element(new("Region"), "North")])!.Fields).Key);
        Assert.Equal("", State(ByDate()).Description);
    }

    [Fact]
    public void The_query_asks_for_the_level_not_for_the_hierarchy() =>
        Assert.Equal([new FieldRef("Date", DateGrain.Year)], ByDate().ToQuery().GroupBy);

    [Fact]
    public void Moves_that_no_longer_fit_the_visual_are_forgotten()
    {
        var path = Drilling.Next(State(ByDate(), Drilling.Into(State(ByDate()), Year(2024))));

        Assert.Equal(2, State(ByDate(), path).First);
        // Another hierarchy, or none any more
        Assert.Equal((0, 0), (State(ByPlace(), path).First, State(ByPlace(), path).Path.Steps.Count));
        Assert.Null(Drilling.StateOf(ByDate() with { Axis = [new("Date", DateGrain.Year)] }, Model().Metadata, path));
        Assert.Null(Drilling.StateOf(ByDate() with { Axis = [new("Date", DateGrain.Year) { Hierarchy = "Unknown" }] }, Model().Metadata, path));
    }

    [Fact]
    public void An_element_that_designates_no_level_is_not_gone_into()
    {
        var state = State(ByDate());

        Assert.Null(Drilling.ElementOf(state, null));
        Assert.Null(Drilling.ElementOf(state, Element(new("Region"), "North")));
        Assert.Same(state.Path, Drilling.Into(state, Element(new("Region"), "North")));
    }

    [Theory]
    [InlineData("Date", "Date.Quarter")]
    [InlineData("Geo", "Region")]
    public void The_sort_on_a_hierarchy_follows_the_levels_shown(string hierarchy, string expected)
    {
        var first = Drilling.Reference(Drilling.Find(Model().Metadata, hierarchy)!);
        var visual = ByDate() with { Axis = [first], Sort = new(first.Key, Descending: true) };

        var shown = Drilling.Apply(visual, State(visual, Drilling.Expand(State(visual))));

        Assert.Equal(new SortSpec(expected, Descending: true), shown.Sort);
        Assert.Equal("Amount", Drilling.Apply(visual with { Sort = new("Amount") }, State(visual)).Sort!.Key);
    }

    [Fact]
    public void The_hierarchy_starts_at_the_level_of_its_reference_whose_texts_stay_its_own()
    {
        var labels = new Dictionary<string, string> { ["202401"] = "January" };
        var visual = ByDate() with { Axis = [new("Region"), new("Date", DateGrain.Month) { Hierarchy = "Date", Labels = labels }] };

        var state = State(visual);

        Assert.Equal(("Date.Month", true), (Assert.Single(state.Levels).Key, state.CanGoDown));
        Assert.Equal([new("Region"), new("Date", DateGrain.Month) { Labels = labels }], Drilling.Apply(visual, state).Axis);
        Assert.Equal([new("Region"), new("Date", DateGrain.Day)], Drilling.Apply(visual, State(visual, Drilling.Next(state))).Axis);
    }

    [Fact]
    public void A_report_and_a_model_keep_their_hierarchies_as_JSON()
    {
        var report = ReportSerializer.Deserialize(ReportSerializer.Serialize(new() { Pages = [new() { Visuals = [ByDate()] }] }));
        Assert.Equal(ByDate().Axis, report.Visuals[0].Axis);
        Assert.DoesNotContain("hierarchy", ReportSerializer.Serialize(new() { Pages = [new() { Visuals = [ByDate() with { Axis = [new("Region")] }] }] }));

        var metadata = System.Text.Json.JsonSerializer.Deserialize<ModelMetadata>(System.Text.Json.JsonSerializer.Serialize(Model().Metadata, DataSerializer.Options), DataSerializer.Options)!;
        Assert.Equal(["Region", "City"], Assert.Single(metadata.Hierarchies).Levels.Select(l => l.Field));

        // What the user did travels too, and still applies
        var path = Drilling.Into(State(ByDate()), Year(2024));
        var context = new InteractionContext(ByDate()) { Drill = path };
        var read = System.Text.Json.JsonSerializer.Deserialize<InteractionContext>(System.Text.Json.JsonSerializer.Serialize(context, DataSerializer.Options), DataSerializer.Options)!;
        Assert.Equal(1, State(ByDate(), read.Drill).First);
        Assert.Equal(["2024"], Drilling.Apply(ByDate(), State(ByDate(), read.Drill)).Filters.Single().Values);
    }

    [Theory]
    [InlineData("City", "North: 2, South: 2")]
    [InlineData("Amount", "North: 50, South: 90")]
    public async Task A_value_of_a_column_that_becomes_a_level_shown_stays_a_value(string sort, string first)
    {
        // The number of cities of each region, then next to the cities
        var model = SemanticModel.For(Sales.Where(s => s.Date.Year == 2024), "sales").Hierarchy("Geography", "Geo", s => s.Region, s => s.City);
        var visual = ByPlace() with { Values = [new(sort)], Sort = new(sort), Tooltip = new() { Values = [new("City")] } };
        DrillState At(DrillPath? path) => Drilling.StateOf(visual, model.Metadata, path)!;
        async Task<string> Values(DrillPath? path)
        {
            var shown = Drilling.Apply(visual, At(path));
            var result = await model.ExecuteAsync(shown.ToQuery());
            return string.Join(", ", result.Rows.Select(r => $"{r[shown.Axis.Count - 1]}: {Convert.ToDouble(r[shown.Axis.Count])}"));
        }

        Assert.Equal(first, await Values(null));
        Assert.Equal(4, (await Values(Drilling.Next(At(null)))).Split(',').Length);
        Assert.Equal(4, (await Values(Drilling.Expand(At(null)))).Split(',').Length);
        Assert.Equal(2, (await Values(Drilling.Into(At(null), Element(new("Region"), "North")))).Split(',').Length);
        var next = Drilling.Apply(visual, At(Drilling.Next(At(null))));
        Assert.Equal(next.Values[0].Key, next.Sort!.Key);
        Assert.Equal("City", next.Axis.Single().Key);
    }

    [Fact]
    public async Task Values_since_the_start_of_the_year_count_the_months_before_the_quarter_gone_into()
    {
        var visual = ByDate() with { Values = [new("Amount") { Time = MeasureTime.YearToDate }, new("Amount") { Time = new() { Accumulation = TimeIds.Running } }] };
        var path = Drilling.Into(State(visual), Year(2024));
        path = Drilling.Into(State(visual, path), Element(new("Date", DateGrain.Quarter), new DatePeriod(DateGrain.Quarter, 20242)));

        var result = await Model().ExecuteWithTimeAsync(Drilling.Apply(visual, State(visual, path)).ToQuery());

        // A running total starts with the first date shown
        var may = Assert.Single(result.Rows);
        Assert.Equal((140d, 90d), (Convert.ToDouble(may[1]), Convert.ToDouble(may[2])));
    }

    [Fact]
    public async Task Elements_picked_together_stay_within_what_was_gone_into()
    {
        var visual = ByDate(VisualType.Matrix) with { Legend = new("Region") };
        var state = State(visual, Drilling.Into(State(visual), Year(2024)));
        var shown = await VisualPipeline.DescribeAsync(Model(), Drilling.Apply(visual, state));

        foreach (var selections in new DataSelection[][] { [new MatrixSelection(1, null), new MatrixSelection(null, 0)], [new MatrixSelection(null, 0), new MatrixSelection(1, null)] })
        {
            var filters = new FilterContext();
            foreach (var selection in selections) filters.Select(shown, selection, extend: true, state);

            // The second quarter of 2024, or the North: in 2024 either way
            Assert.Equal("Date.Year", Assert.Single(Assert.Single(filters.Selections).Within!.Fields).Key);
            // Without the region, the quarter says its year
            filters.Select(shown, new MatrixSelection(null, 0), extend: true, state);
            Assert.Null(Assert.Single(filters.Selections).Within);
        }
    }

    [Fact]
    public void A_path_belongs_to_its_visual_and_to_the_level_it_starts_from()
    {
        var path = Drilling.Next(State(ByPlace()));

        Assert.Equal(("visual", "Region"), (path.VisualId, path.From!.Key));
        Assert.Equal(1, State(ByPlace() with { Title = "Renamed" }, path).First);
        Assert.Equal(0, State(ByPlace() with { Id = "other" }, path).First);
        // One written by the application goes with any visual
        Assert.Equal(1, State(ByPlace(), new() { Steps = [new(DrillAction.Next)] }).First);
    }

    [Fact]
    public async Task A_day_gone_into_reads_as_a_date_once_back_from_JSON_and_compares_with_the_year_before()
    {
        var model = Model().Hierarchy("Days", "Days", new FieldRef("Date", DateGrain.Month), new FieldRef("Date", DateGrain.Day), new FieldRef("City"));
        var visual = ByDate() with { Axis = [new("Date", DateGrain.Day) { Hierarchy = "Days" }], Values = [new("Amount"), new("Amount") { Time = MeasureTime.PreviousYear }] };
        var description = await VisualPipeline.DescribeAsync(model, visual);
        var day = SelectionFilters.Element(description, new CategorySelection(0))!;
        var path = Drilling.Into(Drilling.StateOf(visual, model.Metadata)!, day);

        var read = System.Text.Json.JsonSerializer.Deserialize<DrillPath>(System.Text.Json.JsonSerializer.Serialize(path, DataSerializer.Options), DataSerializer.Options);

        var (before, after) = (Drilling.StateOf(visual, model.Metadata, path)!, Drilling.StateOf(visual, model.Metadata, read)!);
        Assert.Equal(before.First, after.First);
        Assert.Equal(before.Description, after.Description);
        Assert.DoesNotContain("T00", after.Description);

        // The same day of another year: it moves back like a month does
        var sales = SemanticModel.For([new Sale(new(2023, 5, 5), "South", "Nice", 7m), new Sale(new(2024, 5, 5), "South", "Nice", 40m)], "sales");
        var result = await sales.ExecuteWithTimeAsync(new([new("City")], visual.Values, [new("Date", FilterOperator.In, ["2024-05-05"]) { Grain = DateGrain.Day }]));
        Assert.Equal(7d, Convert.ToDouble(Assert.Single(result.Rows)[2]));
    }

    [Fact]
    public void A_level_is_found_under_the_name_the_column_was_given()
    {
        var model = SemanticModel.For(Sales, "sales").Column(s => s.City, "Town", name: "Town").Hierarchy("G", "G", s => s.Region, s => s.City);

        Assert.Equal(["Region", "Town"], model.Metadata.Hierarchies[0].Levels.Select(l => l.Field));
    }

    [Fact]
    public void A_report_naming_an_unknown_hierarchy_is_reported()
    {
        var visual = ByDate() with { Title = "Sales", Axis = [new("Date", DateGrain.Year) { Hierarchy = "Fiscal" }] };

        var problem = Assert.Single(ReportValidator.Validate(new() { Pages = [new() { Visuals = [visual] }] }, [Model().Metadata]));

        Assert.Contains("unknown hierarchy “Fiscal”", problem);
        // The application changed the levels since: the visual shows the field as it is
        var months = Model().Hierarchy("Calendar", "Date", new FieldRef("Date", DateGrain.Year), new FieldRef("Date", DateGrain.Month)).Metadata;
        var quarters = ByDate() with { Axis = [new("Date", DateGrain.Quarter) { Hierarchy = "Date" }] };
        Assert.Contains("is not a level of the hierarchy “Calendar”", Assert.Single(ReportValidator.Validate(new() { Pages = [new() { Visuals = [quarters] }] }, [months])));
        Assert.Null(Drilling.StateOf(quarters, months));
        Assert.Empty(ReportValidator.Validate(new() { Pages = [new() { Visuals = [ByDate(), ByPlace()] }] }, [Model().Metadata]));
    }
}
