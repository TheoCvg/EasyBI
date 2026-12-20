namespace EasyBI.Tests;

/// <summary>Charts along a scale of dates or numbers (<see cref="AxisScale"/>), and the labels of their axis.</summary>
public class ContinuousAxisTests
{
    private static DatePeriod Month(int year, int month) => new(DateGrain.Month, year * 100 + month);

    private static VisualDefinition ByMonth(VisualType type, AxisScale scale = AxisScale.Auto) =>
        new() { Type = type, AxisScale = scale, Axis = [new("Date", DateGrain.Month)], Values = [new("Amount")] };

    private static VisualDescription Describe(VisualDefinition visual, params object?[] categories) => Charts.Describe(visual,
        [.. categories.Select(c => new[] { c })],
        [.. visual.Values.Select(_ => new Charts.Measure([.. categories.Select((_, i) => (double?)i)]))]);

    private static double Position(int year, int month, int day = 1) => DatePosition.Of(new DateTime(year, month, day));

    [Fact]
    public void Lines_and_areas_over_time_follow_a_scale_of_dates()
    {
        foreach (var type in new[] { VisualType.Line, VisualType.Area })
        {
            var chart = Describe(ByMonth(type), Month(2024, 1), Month(2024, 2), Month(2024, 5));

            Assert.Equal((AxisKind.Date, DateGrain.Month), (chart.X!.Kind, chart.X.Grain));
            Assert.Equal([Position(2024, 1), Position(2024, 2), Position(2024, 5)], chart.Series[0].Points.Select(p => p.X));
            Assert.Equal(["2024-01", "2024-02", "2024-05"], chart.X.Categories); // what a tooltip names, what a click selects
        }
    }

    [Fact]
    public void Other_charts_keep_their_categories_unless_the_visual_asks_for_a_scale()
    {
        object[] months = [Month(2024, 1), Month(2024, 2)];
        foreach (var type in new[] { VisualType.Bar, VisualType.StackedBar, VisualType.Scatter })
        {
            Assert.Equal(AxisKind.Category, Describe(ByMonth(type), months).X!.Kind);
            Assert.Equal(AxisKind.Date, Describe(ByMonth(type, AxisScale.Continuous), months).X!.Kind);
        }
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Line, AxisScale.Categories), months).X!.Kind);
        Assert.Null(Describe(ByMonth(VisualType.Line, AxisScale.Categories), months).Series[0].Points[0].X);

        var withBars = ByMonth(VisualType.Line) with { Values = [new("Amount"), new("Count") { SeriesType = VisualType.Bar }] };
        Assert.Equal(AxisKind.Category, Describe(withBars, months).X!.Kind);
    }

    [Fact]
    public void A_line_sorted_otherwise_than_by_date_keeps_the_order_the_user_chose()
    {
        object[] months = [Month(2024, 2), Month(2024, 1)];
        var key = new FieldRef("Date", DateGrain.Month).Key;

        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Line) with { Sort = new("Amount", Descending: true) }, months).X!.Kind);
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Line) with { Sort = new(key, Descending: true) }, months).X!.Kind);
        Assert.Equal(AxisKind.Date, Describe(ByMonth(VisualType.Line) with { Sort = new(key) }, months).X!.Kind);
    }

    [Fact]
    public void Along_a_scale_the_categories_and_their_points_are_in_its_order()
    {
        var chart = Describe(ByMonth(VisualType.Bar, AxisScale.Continuous) with { Sort = new("Amount") }, Month(2024, 5), Month(2023, 12), Month(2024, 2));

        Assert.Equal(["2023-12", "2024-02", "2024-05"], chart.X!.Categories);
        Assert.Equal([Month(2023, 12), Month(2024, 2), Month(2024, 5)], chart.X.CategoryValues.Select(v => v[0]));
        Assert.Equal([1d, 2d, 0d], chart.Series[0].Points.Select(p => p.Value));
    }

    [Fact]
    public void A_series_without_a_value_at_a_date_still_has_a_place_there()
    {
        var chart = Charts.Describe(ByMonth(VisualType.Line) with { Legend = new("Channel") },
            [[Month(2024, 1), "Web"], [Month(2024, 3), "Web"], [Month(2024, 2), "Shop"]], new Charts.Measure([1, 3, 2]));

        Assert.Equal(["2024-01", "2024-02", "2024-03"], chart.X!.Categories);
        var shop = chart.Series.Single(s => s.Name == "Shop");
        Assert.Equal([null, 2d, null], shop.Points.Select(p => p.Value));
        Assert.Equal([Position(2024, 1), Position(2024, 2), Position(2024, 3)], shop.Points.Select(p => p.X));
    }

    [Fact]
    public void What_makes_no_scale_keeps_its_categories()
    {
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Line, AxisScale.Continuous), "North", "South").X!.Kind);
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Line, AxisScale.Continuous), Month(2024, 1), null).X!.Kind); // no place for a missing date
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Line, AxisScale.Continuous), Month(2024, 1)).X!.Kind);
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Pie, AxisScale.Continuous), Month(2024, 1), Month(2024, 2)).X!.Kind);
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Waterfall, AxisScale.Continuous), Month(2024, 1), Month(2024, 2)).X!.Kind);
        var twoFields = ByMonth(VisualType.Line) with { Axis = [new("Date", DateGrain.Month), new("Region")] };
        Assert.Equal(AxisKind.Category, Charts.Describe(twoFields, [[Month(2024, 1), "A"], [Month(2024, 2), "A"]], new Charts.Measure([1, 2])).X!.Kind);
    }

    [Fact]
    public void Numbers_follow_a_scale_when_the_visual_asks_for_it()
    {
        Assert.Equal(AxisKind.Category, Describe(ByMonth(VisualType.Line), 20, 40, 25).X!.Kind);

        var chart = Describe(ByMonth(VisualType.Line, AxisScale.Continuous), 20, 40, 25);

        Assert.Equal((AxisKind.Number, null), (chart.X!.Kind, chart.X.Grain));
        Assert.Equal([20d, 25d, 40d], chart.Series[0].Points.Select(p => p.X));
    }

    [Fact]
    public void Plain_dates_are_days_unless_they_have_a_time()
    {
        Assert.Equal(DateGrain.Day, Describe(ByMonth(VisualType.Line), new DateTime(2024, 1, 1), new DateTime(2024, 1, 9)).X!.Grain);
        Assert.Equal(DateGrain.Day, Describe(ByMonth(VisualType.Line), new DateOnly(2024, 1, 1), new DateOnly(2024, 1, 9)).X!.Grain);
        Assert.Null(Describe(ByMonth(VisualType.Line), new DateTime(2024, 1, 1, 8, 30, 0), new DateTime(2024, 1, 9)).X!.Grain);
    }

    [Fact]
    public void A_position_gives_its_date_back()
    {
        var date = new DateTime(2024, 2, 29, 13, 45, 0);
        Assert.Equal(date, DatePosition.ToDate(DatePosition.Of(date)));
        Assert.Equal(0, DatePosition.Of(new DateTime(1970, 1, 1)));
        Assert.Equal(DateTime.MinValue, DatePosition.ToDate(double.NegativeInfinity));
        Assert.Equal(DateTime.MaxValue, DatePosition.ToDate(double.PositiveInfinity));
    }

    private static string[] Labels(DateGrain? grain, DateTime from, DateTime to, double width) =>
        [.. ChartFitting.ScaleTicks(new AxisDescription(AxisKind.Date) { Grain = grain }, DatePosition.Of(from), DatePosition.Of(to), width).Select(t => t.Label)];

    [Fact]
    public void The_labels_of_dates_are_round_ones_as_close_as_they_fit()
    {
        var (from, to) = (new DateTime(2023, 1, 1), new DateTime(2024, 12, 1));

        Assert.Equal(24, Labels(DateGrain.Month, from, to, 2000).Length);
        Assert.Equal(["2023-01", "2023-07", "2024-01", "2024-07"], Labels(DateGrain.Month, from, to, 400));
        Assert.Equal(["2023", "2024"], Labels(DateGrain.Month, from, to, 150));
        Assert.Equal(["2023 Q1", "2023 Q3", "2024 Q1", "2024 Q3"], Labels(DateGrain.Quarter, from, to, 400));
    }

    [Fact]
    public void Labels_are_never_closer_than_the_periods_of_the_axis()
    {
        Assert.Equal(["2022", "2023", "2024"], Labels(DateGrain.Year, new(2022, 1, 1), new(2024, 1, 1), 5000));
        Assert.Equal(["2024-01", "2024-02"], Labels(DateGrain.Month, new(2024, 1, 1), new(2024, 2, 1), 5000));
        Assert.Equal(["01/01/2024", "01/02/2024"], Labels(DateGrain.Day, new(2024, 1, 1), new(2024, 1, 2), 5000));
    }

    [Fact]
    public void A_short_range_in_a_narrow_chart_has_labels_even_without_a_round_date()
    {
        // From a Monday at noon to the next Sunday at noon: labels of a week would all be out of it
        Assert.NotEmpty(Labels(DateGrain.Day, new(2024, 1, 1, 12, 0, 0), new(2024, 1, 7, 12, 0, 0), 190));
        for (var width = 40; width < 1200; width += 20)
            for (var days = 1; days < 120; days += 3)
            {
                var (from, to) = (new DateTime(2024, 1, 1, 12, 0, 0), new DateTime(2024, 1, 1, 12, 0, 0).AddDays(days));
                var ticks = ChartFitting.ScaleTicks(new AxisDescription(AxisKind.Date) { Grain = DateGrain.Day }, DatePosition.Of(from), DatePosition.Of(to), width);
                Assert.NotEmpty(ticks);
                // They never overlap
                var room = ticks.Zip(ticks.Skip(1), (a, b) => (b.Position - a.Position) / (DatePosition.Of(to) - DatePosition.Of(from)) * width);
                Assert.All(room, r => Assert.True(r >= ticks[0].Label.Length * 5.5, $"{r} px for {ticks[0].Label} ({days} days, {width} px)"));
            }
    }

    private static string[] NumberLabels(double from, double to, double width, string? format, params object?[] values) =>
        [.. ChartFitting.ScaleTicks(new AxisDescription(AxisKind.Number) { Format = format, CategoryValues = [.. values.Select(v => new[] { v })] }, from, to, width).Select(t => t.Label)];

    [Fact]
    public void The_labels_of_numbers_are_round_ones_written_like_the_categories()
    {
        Assert.Equal(["2021", "2022", "2023", "2024"], NumberLabels(2020.5, 2024.5, 2000, null, 2021, 2022, 2023, 2024));
        Assert.Equal(["0", "5", "10"], NumberLabels(-0.2, 10, 100, null, 1.5, 9));
        Assert.Equal(["0.1", "0.2", "0.3"], NumberLabels(0.05, 0.35, 150, null, 0.1, 0.3));
        Assert.Equal(["2,000", "4,000"], NumberLabels(1000, 5000, 150, "N0", 1000, 5000));
        Assert.NotEmpty(NumberLabels(1.2, 1.9, 40, null, 1.2, 1.9));
        Assert.Equal(["7"], NumberLabels(7, 7, 300, null, 7));
        // Not twice the same one for the decimals the format hides, nor for large whole numbers
        Assert.Equal(["2", "3"], NumberLabels(1.2, 3.8, 300, "N0", 1.2, 3.8));
        Assert.Equal(["1000000000000000", "1000000000000001"], NumberLabels(1e15, 1e15 + 1, 2000, null, 1e15, 1e15 + 1));
    }

    [Fact]
    public void The_labels_of_a_measure_do_not_depend_on_the_detail_of_the_points()
    {
        var axis = new AxisDescription(AxisKind.Number) { Format = "P0", MeasureKey = "Rate", CategoryValues = [[1], [2], [3]] };

        Assert.True(ChartFitting.ScaleTicks(axis, 0.1, 0.9, 300).Count > 1);
    }

    [Fact]
    public void Extreme_numbers_give_labels_or_none_without_looping()
    {
        foreach (var (from, to) in new[] { (-8e307, 1.7e308), (0, double.MaxValue), (0, double.Epsilon), (1e300, 1.0000001e300), (-1e-300, 1e-300) })
            foreach (var value in new object[] { 1, 1.5 })
                Assert.True(ChartFitting.ScaleTicks(new AxisDescription(AxisKind.Number) { CategoryValues = [[value]] }, from, to, 300).Count < 100);
    }

    [Fact]
    public void A_label_is_found_at_a_position_the_library_rounded()
    {
        AxisTick[] ticks = [new(0.00002, "a"), new(0.00003, "b")];

        Assert.Equal("a", ChartFitting.LabelAt(ticks, 2.0000000000020002E-05));
        Assert.Equal("", ChartFitting.LabelAt(ticks, 0.000025));
        Assert.Equal("", ChartFitting.LabelAt([], 1));
    }

    [Fact]
    public void Times_of_a_day_have_labels_too()
    {
        Assert.Equal(["03/01/2024", "06:00", "12:00", "18:00"], Labels(null, new(2024, 3, 1), new(2024, 3, 1, 20, 0, 0), 400));
    }

    [Fact]
    public void Scrolling_does_not_change_which_dates_have_a_label()
    {
        var before = Labels(DateGrain.Month, new(2023, 1, 1), new(2024, 12, 1), 400);
        var after = Labels(DateGrain.Month, new(2023, 3, 1), new(2025, 2, 1), 400);

        Assert.Equal(before.Skip(1), after.Take(3));

        // A narrow chart too: only those entering and leaving change
        var start = new DateTime(2024, 1, 9);
        for (var day = 0; day < 40; day++)
        {
            string[] Shown(int from) => Labels(DateGrain.Day, start.AddDays(from), start.AddDays(from + 20), 220);
            var (current, next) = (Shown(day), Shown(day + 1));
            Assert.True(next.Except(current).Count() <= 1 && current.Except(next).Count() <= 1, $"{string.Join(" ", current)} then {string.Join(" ", next)}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(300)]
    public void Labels_exist_at_the_ends_of_the_calendar(double width)
    {
        Assert.NotEmpty(Labels(DateGrain.Year, DateTime.MinValue, DateTime.MaxValue, width));
        Assert.Empty(ChartFitting.ScaleTicks(new AxisDescription(AxisKind.Date), double.NaN, double.NaN, width));
    }

    [Fact]
    public void The_room_of_bars_is_the_smallest_distance_between_two_categories()
    {
        var chart = Describe(ByMonth(VisualType.Bar, AxisScale.Continuous), Month(2024, 1), Month(2024, 2), Month(2024, 3));

        Assert.Equal(TimeSpan.FromDays(29).TotalMilliseconds, ChartFitting.CategoryWidth(chart)); // February
        Assert.Equal(1, ChartFitting.CategoryWidth(Describe(ByMonth(VisualType.Bar), Month(2024, 1), Month(2024, 2))));
    }

    [Fact]
    public void The_fit_of_a_scale_also_suits_connectors_drawing_its_categories_side_by_side()
    {
        object[] days = [.. Enumerable.Range(0, 400).Select(i => (object)new DateTime(2024, 1, 1).AddDays(i))];

        var fit = ChartFitting.Cartesian(Describe(ByMonth(VisualType.Line), days), 500, 300);

        // Not 400 labels on top of each other, for a connector that does not read the kind of the axis
        Assert.True(fit.LabelStep > 1);
        // The labels of the scale take a single row, which leaves the title its room
        Assert.True(fit.ShowAxisTitles);
        Assert.Equal(430, fit.PlotWidth);
    }

    [Fact]
    public void The_scale_of_the_axis_is_saved_only_when_it_is_chosen()
    {
        Assert.DoesNotContain("axisScale", ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Visuals = [ByMonth(VisualType.Line)] }] }));

        var json = ReportSerializer.Serialize(new ReportDefinition { Pages = [new() { Visuals = [ByMonth(VisualType.Line, AxisScale.Categories)] }] });

        Assert.Contains("\"axisScale\": \"Categories\"", json);
        Assert.Equal(AxisScale.Categories, ReportSerializer.Deserialize(json).Visuals[0].AxisScale);
    }

    [Fact]
    public void Changing_the_scale_does_not_query_again()
    {
        var (auto, categories) = (ByMonth(VisualType.Line).ToQuery(), ByMonth(VisualType.Line, AxisScale.Categories).ToQuery());

        Assert.Equal(auto.GroupBy, categories.GroupBy);
        Assert.Equal(auto.Measures, categories.Measures);
    }
}
