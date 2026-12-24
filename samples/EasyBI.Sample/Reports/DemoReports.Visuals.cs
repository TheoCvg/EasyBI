using EasyBI.Wpf.Renderers;

namespace EasyBI.Sample.Reports;

public static partial class DemoReports
{
    // Every visual type
    private static ReportDefinition Types(Texts t) => new()
    {
        Title = t["Report_types"],
        Pages =
        [
            Page(t, "comparison",
                [
                    Visual("bar", t["Type_Bar"], VisualType.Bar, [new("Region")], new MeasureRef("Amount")) with { Sort = ByRevenue },
                    Visual("stacked", t["Type_StackedBar"], VisualType.StackedBar, [new("Region")], new MeasureRef("Amount")) with { Legend = new("Channel") },
                ],
                [
                    Visual("points", t["Type_Scatter"], VisualType.Scatter, [new("Region")], new MeasureRef("AverageBasket")) with { Legend = new("Channel") },
                    // The type of the application: its renderer draws it, whatever the charting library
                    Visual("own", t["Type_Ranking"], RankingRenderer.Ranking, [Product], new MeasureRef("Amount")) with
                    {
                        Extensions = new Dictionary<string, string> { [RankingRenderer.Ranking.Id] = $$"""{"{{RankingRenderer.ShareOption}}":true}""" },
                    },
                ]),
            Page(t, "trend",
                [Visual("line", t["Type_Line"], VisualType.Line, [Month], new MeasureRef("Amount")) with { Legend = new("Channel") }],
                [Visual("area", t["Type_Area"], VisualType.Area, [Month], new MeasureRef("Margin"))]),
            Page(t, "composition",
                [
                    Visual("pie", t["Type_Pie"], VisualType.Pie, [new("Channel")], new MeasureRef("Amount")),
                    Visual("donut", t["Type_Donut"], VisualType.Donut, [Category], new MeasureRef("Amount")),
                ],
                [Visual("waterfall", t["Type_Waterfall"], VisualType.Waterfall, [Product], new MeasureRef("Amount") { Time = MeasureTime.ChangeFromPreviousYear }) with { Filters = [In2025] }]),
            Page(t, "indicators",
                [
                    Visual("kpi", t["Type_Kpi"], VisualType.Kpi, [], new("Amount"), new("Amount") { Time = MeasureTime.PercentChangeFromPreviousYear }, new("Cost") { Time = MeasureTime.PercentChangeFromPreviousYear })
                        with { Filters = [In2025] },
                    Visual("gauge", t["Type_Gauge"], VisualType.Gauge, [], new MeasureRef("MarginRate")) with { Gauge = new() { Minimum = 0, Maximum = 0.5, Target = 0.35 } },
                ],
                [
                    Visual("table", t["Type_Table"], VisualType.Table, [new("Region"), Category], new("Amount"), new("Margin"), new("Quantity")),
                    Visual("matrix", t["Type_Matrix"], VisualType.Matrix, [new("Region"), new("Channel")], new("Amount"), new("Count")) with { Legend = Year },
                ]),
            Page(t, "content",
                [
                    Text("text", t["Type_Text"], 20, isBold: true),
                    new() { Id = "image", Type = VisualType.Image, Image = new() { Data = Picture.Value, Fit = ImageFit.Contain } },
                    new() { Id = "variable", Type = VisualType.Variable, Variable = t["Var_Channel"] },
                ],
                [Visual("channelMonths", "{" + t["Var_Channel"] + "}", VisualType.Area, [Month], new MeasureRef("Amount")) with { Filters = [new("Channel", FilterOperator.In, [$"[@{t["Var_Channel"]}]"])] }]),
        ],
        Variables = [new() { Name = t["Var_Channel"], Model = "sales", Formula = "\"Web\" IN (\"Magasin\"; \"Web\"; \"Partenaires\")" }],
    };

    private static readonly Lazy<string> Picture = new(() =>
    {
        using var source = typeof(DemoReports).Assembly.GetManifestResourceStream("EasyBI.Sample.Resources.bicycle.png")!;
        using var bytes = new System.IO.MemoryStream();
        source.CopyTo(bytes);
        return Convert.ToBase64String(bytes.ToArray());
    });

    // What a chart can do beyond its type
    private static ReportDefinition Charts(Texts t) => new()
    {
        Title = t["Report_charts"],
        Pages =
        [
            Page(t, "combined",
                [
                    Visual("mixed", t["Chart_Mixed"], VisualType.Bar, [Quarter],
                        new("Amount"), new("Margin") { SeriesType = VisualType.Line }, new("MarginRate") { SeriesType = VisualType.Scatter, SecondaryAxis = true }),
                ],
                [Visual("levels", t["Chart_Levels"], VisualType.Bar, [Year, new("Region")], new MeasureRef("Amount"))]),
            Page(t, "drill",
                [
                    // The years, then the quarters and the months of the one clicked
                    Visual("dates", t["Chart_DrillDates"], VisualType.Bar, [Year with { Hierarchy = "Date" }], new MeasureRef("Amount")),
                    Visual("goods", t["Chart_DrillProducts"], VisualType.Donut, [Category with { Hierarchy = "Products" }], new MeasureRef("Amount")),
                ],
                [Visual("drillTable", t["Chart_DrillTable"], VisualType.Table, [Year with { Hierarchy = "Date" }], new("Amount"), new("Count"))]),
            Page(t, "scatter",
                [
                    Visual("customers", t["Chart_Scatter"], VisualType.Scatter, [new("Customer")], new MeasureRef("Margin")) with
                    {
                        X = new("Amount"), Size = new("Quantity"), Filters = [TopFilters.Top("Customer", 60, new("Amount"))],
                    },
                ]),
            Page(t, "scale",
                [Visual("calendar", t["Chart_ScaleOn"], VisualType.Bar, [Month], new MeasureRef("Amount")) with { AxisScale = AxisScale.Continuous, Filters = [NotInSummer] }],
                [Visual("side", t["Chart_ScaleOff"], VisualType.Bar, [Month], new MeasureRef("Amount")) with { AxisScale = AxisScale.Categories, Filters = [NotInSummer] }],
                // An option of the charting library, saved with the visual under its name; another library ignores it
                [
                    Visual("scroll", t["Chart_Scroll"], VisualType.Bar, [new("Customer")], new MeasureRef("Amount")) with
                    {
                        Sort = ByRevenue, Top = 100, Extensions = new Dictionary<string, string> { ["LiveCharts2"] = $$"""{"{{LiveCharts2Renderer.ScrollableOption}}":true}""" },
                    },
                ]),
            Page(t, "legends",
                [
                    Visual("legendRight", t["Chart_LegendPages"], VisualType.StackedBar, [Quarter], new MeasureRef("Amount")) with { Legend = Product, LegendPosition = ChartLegend.Right },
                    Visual("legendTop", t["Chart_LegendTop"], VisualType.Line, [Quarter], new MeasureRef("Amount")) with { Legend = new("Region"), LegendPosition = ChartLegend.Top },
                ],
                [
                    Visual("labels", t["Chart_ValueLabels"], VisualType.Pie, [new("Region") { Labels = new Dictionary<string, string> { ["Île-de-France"] = t["Label_Paris"], ["Nord"] = t["Label_North"] } }], new MeasureRef("Amount")),
                    Visual("renamed", t["Chart_Renamed"], VisualType.Bar, [new("Channel") { Caption = t["Label_Where"] }], new MeasureRef("Amount") { Caption = t["Label_Turnover"] }),
                ]),
            Page(t, "tooltips",
                [
                    Visual("tipMeasures", t["Chart_TipMeasures"], VisualType.StackedBar, [new("Region")], new MeasureRef("Amount"))
                        with { Legend = new("Channel"), Tooltip = new() { ShowPercent = true, Values = [new("Quantity"), new("AverageBasket")] } },
                    Visual("tipText", t["Chart_TipText"], VisualType.Bar, [Category], new MeasureRef("Amount")) with { Tooltip = new() { Values = [new("Quantity")], Template = t["Chart_TipTemplate"] } },
                ]),
        ],
    };

    // Months without data: their place shows on a scale of time
    private static readonly FilterSpec NotInSummer = FilterSpec.AnyOf(
    [
        [PeriodFilters.Between("Date", new DateOnly(2024, 1, 1), new DateOnly(2024, 5, 31))],
        [PeriodFilters.Between("Date", new DateOnly(2024, 9, 1), new DateOnly(2025, 3, 31))],
    ]);

    private static ReportDefinition Look(Texts t) => new()
    {
        Title = t["Report_look"],
        Theme = SampleAdditions.Magazine,
        Pages =
        [
            Page(t, "format",
                [
                    Visual("axes", t["Look_Axes"], VisualType.Bar, [new("Region")], new MeasureRef("Amount")) with
                    {
                        Sort = ByRevenue,
                        Format = new()
                        {
                            Title = new() { Subtitle = t["Look_Subtitle"], FontSize = 18, Color = ThemeColors.Accent },
                            Frame = new() { BorderColor = ThemeColors.Series(2), BorderWidth = 2, CornerRadius = 12 },
                            XAxis = new() { HideTitle = true },
                            YAxis = new() { Title = t["Look_YTitle"], Minimum = 0, NumberFormat = "#,##0,,.0", ShowGridLines = true },
                            DataLabels = new() { IsShown = true, Position = DataLabelPosition.InsideEnd, NumberFormat = "#,##0,,.0" },
                        },
                    },
                    // A color goes with its value, whatever the sort and the filters
                    Visual("colors", t["Look_Colors"], VisualType.Donut, [new("Channel")], new MeasureRef("Amount")) with
                    {
                        Format = new() { Colors = [new("Channel", "#2F6690") { Value = "Web" }, new("Channel", ThemeColors.Warning) { Value = "Magasin" }, new("Channel", ThemeColors.Muted) { Value = "Partenaires" }] },
                    },
                ]),
            Page(t, "conditional",
                [
                    Visual("styles", t["Look_Table"], VisualType.Table, [new("Region"), Category],
                        new("Amount") { Format = new() { Bar = new() } },
                        new("Margin") { Format = new() { Scale = new() } },
                        new("MarginRate") { Format = new() { Icons = new() { Kind = IconKind.Triangles } } },
                        new("Count") { Format = new() { Rules = [new() { Operator = FilterOperator.LessThan, Value = 1000, Color = ThemeColors.Error, IsBold = true }] } }),
                ],
                [
                    Visual("zones", t["Look_Zones"], VisualType.Bar, [Quarter], new MeasureRef("Amount")
                    {
                        Format = new()
                        {
                            Rules =
                            [
                                new() { Operator = FilterOperator.LessThan, Value = 1_500_000, Color = ThemeColors.Error, ShowOnChart = true },
                                new() { Operator = FilterOperator.GreaterThan, Value = 2_000_000, Color = ThemeColors.Success },
                            ],
                        },
                    }),
                    Visual("heat", t["Look_Heat"], VisualType.Matrix, [Product], new MeasureRef("Amount") { Format = new() { Scale = new() { Minimum = "#FFFFFF", Maximum = ThemeColors.Accent } } })
                        with { Legend = new("Region") },
                ]),
            Page(t, "theme",
                [
                    Visual("themeKpi", t["KeyIndicators"], VisualType.Kpi, [], new("Amount"), new("Margin")),
                    Visual("themeLine", t["RevenueByMonth"], VisualType.Line, [Month], new MeasureRef("Amount")) with { Legend = new("Channel") },
                ],
                [
                    Visual("themeBars", t["RevenueByRegionAndChannel"], VisualType.StackedBar, [new("Region")], new MeasureRef("Amount")) with { Legend = new("Channel") },
                    Visual("themePie", t["RevenueByCategory"], VisualType.Pie, [Category], new MeasureRef("Amount")),
                ]),
        ],
    };

    private static ReportDefinition Layout(Texts t)
    {
        VisualDefinition Kpi(string id, string measure) => Visual(id, "", VisualType.Kpi, [], new MeasureRef(measure));
        VisualDefinition[] fit = [Visual("fitBig", t["RevenueByRegionAndChannel"], VisualType.StackedBar, [new("Region")], new MeasureRef("Amount")) with { Legend = new("Channel") }, Kpi("fitA", "Amount"), Kpi("fitB", "Margin")];
        VisualDefinition[] scroll = [.. new[] { "Region", "Channel", "Product.Category", "Product.Name" }.Select(f => Visual("scroll" + f, "", VisualType.Bar, [new(f)], new MeasureRef("Amount")))];
        VisualDefinition[] wrap = [Kpi("wrapA", "Count"), Kpi("wrapB", "MarginRate"), Kpi("wrapC", "AverageBasket"), Kpi("wrapD", "WebShare"), Kpi("wrapE", "Cost")];
        VisualDefinition[] headings = [Text("fitText", t["Layout_Fit"]), Text("scrollText", t["Layout_Scroll"]), Text("wrapText", t["Layout_Wrap"])];
        LayoutNode Line(VisualDefinition visual) => new() { VisualId = visual.Id, RowSpan = 1 };

        VisualDefinition background = Text("freeTitle", t["Layout_FreeTitle"], 26, isBold: true);
        VisualDefinition[] free =
        [
            background,
            Visual("freeLine", t["RevenueByMonth"], VisualType.Area, [Month], new MeasureRef("Amount")),
            Visual("freeKpi", t["Layout_Over"], VisualType.Kpi, [], new MeasureRef("Amount")),
            Visual("freeLocked", t["Layout_Locked"], VisualType.Donut, [new("Channel")], new MeasureRef("Amount")) with { IsLocked = true },
        ];
        return new()
        {
            Title = t["Report_layout"],
            Pages =
            [
                new()
                {
                    Id = "bands",
                    Title = t["Page_bands"],
                    Visuals = [.. headings, .. fit, .. scroll, .. wrap],
                    Layout = new()
                    {
                        Bands =
                        [
                            new() { Items = [Line(headings[0]), LayoutNode.Row(new LayoutNode { VisualId = "fitBig", ColumnSpan = 8, RowSpan = 4 }, LayoutNode.Column(LayoutNode.Item("fitA"), LayoutNode.Item("fitB")))] },
                            new() { Items = [Line(headings[1])] },
                            new() { Mode = BandMode.Scroll, Items = [.. scroll.Select(v => new LayoutNode { VisualId = v.Id, Width = 460 })] },
                            new() { Items = [Line(headings[2])] },
                            new() { Mode = BandMode.Wrap, Items = [.. wrap.Select(v => LayoutNode.Item(v.Id))] },
                        ],
                    },
                },
                new()
                {
                    Id = "free",
                    Title = t["Page_free"],
                    Visuals = free,
                    Layout = new()
                    {
                        Free = new()
                        {
                            Items =
                            [
                                new() { VisualId = "freeTitle", X = 0, Y = 0, Width = 1100, Height = 90 },
                                new() { VisualId = "freeLine", X = 0, Y = 110, Width = 740, Height = 400 },
                                // Over the chart
                                new() { VisualId = "freeKpi", X = 480, Y = 150, Width = 230, Height = 130 },
                                new() { VisualId = "freeLocked", X = 760, Y = 110, Width = 340, Height = 400 },
                            ],
                        },
                    },
                },
            ],
        };
    }
}
