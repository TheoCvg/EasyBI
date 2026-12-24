namespace EasyBI.Sample.Reports;

public static partial class DemoReports
{
    // Numbers that the columns do not hold
    private static ReportDefinition Calculations(Texts t) => new()
    {
        Title = t["Report_calculations"],
        Measures =
        [
            new() { Name = "marginPerItem", Caption = t["Calc_MarginPerItem"], Model = "sales", Formula = "[Margin] / [Quantity]", Format = "#,##0.00 €" },
            new() { Name = "bigSales", Caption = t["Calc_BigSales"], Model = "sales", Formula = "COUNT([Amount] > 1000) / COUNT()", Format = "P0" },
        ],
        ComparisonPeriods = [new() { Id = "report.twoYears", Caption = t["Calc_TwoYears"], Count = 2, Unit = TimeUnit.Year }],
        ComparisonOutputs = [new() { Id = "report.index", Caption = t["Calc_Index"], Formula = "[Value] / [Compared] * 100", Format = "N0" }],
        Pages =
        [
            Page(t, "comparisons",
                [
                    Visual("yearAgo", t["Calc_YearAgo"], VisualType.Bar, [Month], new("Amount"), new("Amount") { Time = MeasureTime.PreviousYear, SeriesType = VisualType.Line }) with { Filters = [In2025] },
                    Visual("previous", t["Calc_Previous"], VisualType.Table, [Quarter],
                        new("Amount"),
                        new("Amount") { Time = new() { Period = TimeIds.PreviousPeriod, Show = TimeIds.Change } },
                        new("Amount") { Time = new() { Period = TimeIds.Offset, Count = 2, Unit = TimeUnit.Quarter, Show = TimeIds.PercentChange } }) with { Filters = [In2025] },
                ],
                [
                    Visual("ofReport", t["Calc_OfReport"], VisualType.Table, [new("Region")],
                        new("Amount"), new("Amount") { Time = new() { Period = "report.twoYears" } }, new("Amount") { Time = new() { Period = "report.twoYears", Show = "report.index" } }) with { Filters = [In2025] },
                    Visual("ofApplication", t["Calc_OfApplication"], VisualType.Line, [new("Date", DateGrain.Day)],
                        new("Amount"), new("Amount") { Time = new() { Period = SampleAdditions.SameWeekday } })
                        with { Filters = [PeriodFilters.Between("Date", new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 30))] },
                ]),
            Page(t, "accumulations",
                [
                    Visual("toDate", t["Calc_ToDate"], VisualType.Line, [Month],
                        new("Amount") { Time = MeasureTime.YearToDate }, new("Amount") { Time = new() { Accumulation = TimeIds.YearToDate, Period = TimeIds.LastYear } }) with { Filters = [In2025] },
                    Visual("running", t["Calc_Running"], VisualType.Area, [Month], new MeasureRef("Amount") { Time = new() { Accumulation = TimeIds.Running } }),
                ],
                [Visual("fiscal", t["Calc_Fiscal"], VisualType.Bar, [Month], new MeasureRef("Amount") { Time = new() { Accumulation = SampleAdditions.FiscalYear } })]),
            Page(t, "shares",
                [
                    Visual("shareAll", t["Calc_ShareAll"], VisualType.Table, [new("Region")], new("Amount"), new("Amount") { ShowAs = ShowAsIds.PercentOfGrandTotal }, new("Amount") { ShowAs = SampleAdditions.PerThousand })
                        with { Sort = ByRevenue },
                    Visual("shareRow", t["Calc_ShareRow"], VisualType.StackedBar, [new("Region")], new MeasureRef("Amount") { ShowAs = ShowAsIds.PercentOfRowTotal }) with { Legend = new("Channel") },
                ],
                [Visual("shareColumn", t["Calc_ShareColumn"], VisualType.Matrix, [Product], new MeasureRef("Amount") { ShowAs = ShowAsIds.PercentOfColumnTotal }) with { Legend = Year }]),
            Page(t, "measures",
                [
                    Visual("formulas", t["Calc_Formulas"], VisualType.Table, [Product], new("Amount"), new("marginPerItem"), new("bigSales"), new("WebShare")),
                    Visual("aggregations", t["Calc_Aggregations"], VisualType.Table, [Category],
                        new("Amount", Aggregation.Average), new("Amount", Aggregation.Max), new("Customer", Aggregation.DistinctCount), new("Amount", SampleAdditions.Range)),
                ]),
        ],
    };

    // Several models, and what users add to them
    private static ReportDefinition Model(Texts t) => new()
    {
        Title = t["Report_model"],
        Measures = [new() { Name = "achieved", Caption = t["Model_Achieved"], Model = "sales", Formula = "[Amount] / [budgets.Amount]", Format = "P0" }],
        Columns =
        [
            new() { Name = "language", Caption = t["Model_Language"], Model = "customers", Field = "Country", Groups = new() { Groups = [new(t["Model_French"], ["France", "Belgique", "Suisse"])], Others = t["Model_Others"] } },
            new() { Name = "ages", Caption = t["Model_Ages"], Model = "customers", Field = "Age", Bins = new(10) },
            new() { Name = "size", Caption = t["Model_Size"], Model = "sales", Formula = $"IF([Amount] > 1000; \"{t["Model_Large"]}\"; \"{t["Model_Small"]}\")" },
            // The revenue of each customer, taken from the sales, then cut in bins
            new() { Name = "revenue", Caption = t["Model_Revenue"], Model = "customers", From = new("sales", "Amount", DataType.Number, Aggregation.Sum) },
            new() { Name = "revenueBins", Caption = t["Model_RevenueBins"], Model = "customers", Field = "revenue", Bins = new(2000) },
        ],
        Hierarchies = [new() { Name = "place", Caption = t["Model_Place"], Model = "sales", Levels = [new("Region"), new("Channel"), Product] }],
        Pages =
        [
            Page(t, "relations",
                [
                    Visual("byCountry", t["Model_ByCountry"], VisualType.Bar, [new("customers.Country")], new MeasureRef("Amount")) with { Sort = ByRevenue },
                    new() { Id = "countries", Title = t["Model_Countries"], Model = "customers", Type = VisualType.Donut, Axis = [new("Country")], Values = [new("Count")] },
                ],
                [
                    // Two models side by side, and a measure over both
                    Visual("budget", t["Model_Budget"], VisualType.Bar, [new("regions.Name")], new("Amount"), new("budgets.Amount"), new("achieved") { SeriesType = VisualType.Scatter, SecondaryAxis = true }),
                    Visual("zones", t["Model_Zones"], VisualType.Matrix, [new("regions.Zone"), new("regions.Manager")], new("Amount"), new("Amount") { ShowAs = SampleAdditions.PerThousand }, new("budgets.Amount"), new("achieved")),
                ]),
            Page(t, "columns",
                [
                    new() { Id = "groups", Title = t["Model_Groups"], Model = "customers", Type = VisualType.StackedBar, Axis = [new("ages")], Legend = new("language"), Values = [new("Count")] },
                    Visual("formula", t["Model_Formula"], VisualType.StackedBar, [Category], new MeasureRef("Count")) with { Legend = new("size") },
                ],
                [new() { Id = "related", Title = t["Model_Related"], Model = "customers", Type = VisualType.Bar, Axis = [new("revenueBins")], Values = [new("Count")] }]),
            Page(t, "hierarchies",
                [
                    new() { Id = "territory", Title = t["Model_Territory"], Model = "budgets", Type = VisualType.Bar, Axis = [new("regions.Zone") { Hierarchy = "regions.Territory" }], Values = [new("Amount")] },
                    Visual("placeOfReport", t["Model_PlaceOfReport"], VisualType.Bar, [new("Region") { Hierarchy = "place" }], new MeasureRef("Amount")),
                ]),
        ],
    };

    private static ReportDefinition Filters(Texts t)
    {
        ReportVariable rate = new() { Name = t["Var_Rate"], Model = "sales", Formula = "0.1 BETWEEN 0 AND 0.5 STEP 0.05", Format = "P0" };
        ReportVariable average = new() { Name = t["Var_Average"], Model = "sales", Formula = "AVERAGE([Amount] BY [Customer])", Format = "#,##0 €" };
        ReportVariable best = new() { Name = t["Var_Best"], Model = "sales", Formula = $"SELECT [Customer] WHERE [Amount] > 2 * [@{average.Name}] ORDER BY [Amount] DESC" };
        VisualDefinition Variable(ReportVariable variable) => new() { Id = "var" + variable.Name, Type = VisualType.Variable, Variable = variable.Name };
        return new()
        {
            Title = t["Report_filters"],
            Variables = [rate, average, best],
            Measures = [new() { Name = "raised", Caption = t["Filter_Raised"], Model = "sales", Formula = $"[Amount] * (1 + [@{rate.Name}])", Format = "#,##0 €" }],
            Filters =
            [
                new("sales", PeriodFilters.Between("Date", new DateOnly(2024, 1, 1), new DateOnly(2025, 12, 31))),
                ReportFilter.Empty("sales", "Region"),
                // Readers see the first without changing it, and do not see the second
                new("sales", new("Channel", FilterOperator.NotIn, ["Partenaires"])) { IsLocked = true },
                new("sales", NumericFilters.Range("Quantity", 1, null)) { IsHidden = true },
            ],
            Pages =
            [
                Page(t, "levels",
                    [
                        Visual("levelMonths", t["RevenueByMonth"], VisualType.Line, [Month], new MeasureRef("Amount")),
                        Visual("levelProducts", t["Filter_OfVisual"], VisualType.Bar, [Product], new MeasureRef("Amount")) with { Sort = ByRevenue, Filters = [new("Product.Category", FilterOperator.In, ["Vélos", "Équipement"])] },
                    ],
                    [Visual("levelRegions", t["RevenueByRegionAndChannel"], VisualType.StackedBar, [new("Region")], new MeasureRef("Amount")) with { Legend = new("Channel") }])
                    with { Filters = [ReportFilter.Empty("sales", "Product.Category")] },
                Page(t, "conditions",
                    [
                        Visual("topCustomers", t["Filter_Top"], VisualType.Bar, [new("Customer")], new MeasureRef("Amount")) with { Sort = ByRevenue, Filters = [TopFilters.Top("Customer", 10, new("Amount"))] },
                        Visual("having", t["Filter_Groups"], VisualType.Table, [Product, new("Region")], new("Amount"), new("Count"))
                            with { Filters = [NumericFilters.Compare("Amount", FilterOperator.GreaterThanOrEqual, 500_000, Aggregation.Sum)], Sort = ByRevenue },
                    ],
                    [
                        Visual("numbers", t["Filter_Rows"], VisualType.Bar, [Category], new MeasureRef("Count")) with { Filters = [NumericFilters.Compare("Quantity", FilterOperator.GreaterThanOrEqual, 4)] },
                        Visual("relative", t["Filter_Relative"], VisualType.Bar, [Month], new MeasureRef("Amount")) with { Filters = [PeriodFilters.Relative("Date", FilterOperator.Last, DateGrain.Year, 10)] },
                    ]),
                Page(t, "variables",
                    [Variable(rate), Variable(average), Variable(best)],
                    [
                        Visual("raisedRegions", $"{t["Filter_RaisedChart"]} {{{rate.Name}}}", VisualType.Bar, [new("Region")], new("Amount"), new("raised")),
                        Visual("bestCustomers", t["Filter_Set"], VisualType.Bar, [new("Customer")], new MeasureRef("Amount")) with { Sort = ByRevenue, Filters = [new("Customer", FilterOperator.In, [$"[@{best.Name}]"])], Top = 15 },
                    ]),
            ],
        };
    }
}
