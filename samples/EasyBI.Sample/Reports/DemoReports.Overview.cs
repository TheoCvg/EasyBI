using System.Globalization;

namespace EasyBI.Sample.Reports;

public static partial class DemoReports
{
    private static ReportDefinition Overview(Texts texts)
    {
        var title = Text("title", texts["DashboardTitle"], 24, isBold: true);
        var kpis = Visual("kpis", texts["KeyIndicators"], VisualType.Kpi, [], new("Amount"), new("Margin"), new("MarginRate"), new("Count"));
        // A combined chart: revenue in bars, margin as a line, number of sales as points on the right axis
        var quarters = Visual("quarters", texts["RevenueByQuarter"], VisualType.Bar, [Quarter],
            new("Amount"), new("Margin") { SeriesType = VisualType.Line }, new("Count") { SeriesType = VisualType.Scatter, SecondaryAxis = true });
        var regions = Visual("regions", texts["RevenueByRegionAndChannel"], VisualType.Bar, [new("Region")], new MeasureRef("Amount")) with { Legend = new("Channel"), Sort = new("Region") };
        var categories = Visual("categories", texts["RevenueByCategory"], VisualType.Pie, [Category], new MeasureRef("Amount"));
        // Categories by year, with the total of each row and each column
        var matrix = Visual("matrix", texts["RevenueByCategoryAndYear"], VisualType.Matrix, [Category], new MeasureRef("Amount")) with { Legend = Year };
        // A visual type of the application (RankingRenderer)
        var topProducts = Visual("ranking", texts["TopProducts"], RankingRenderer.Ranking, [Product], new MeasureRef("Amount")) with { Top = 8, Sort = ByRevenue };
        var note = Text("note", texts["DashboardNote"]);
        // The last full year, and how it changed since the year before
        var lastYear = Visual("lastYear", texts["LastYearComparison"], VisualType.Kpi, [], new("Amount"), new("Amount") { Time = MeasureTime.PercentChangeFromPreviousYear })
            with { Filters = [In2025] };

        // Variables, written as formulas: a number of customers, a slider on the page, and the set of the best customers it gives
        ReportVariable count = new() { Name = texts["CustomerCount"], Model = "sales", Formula = "10 BETWEEN 3 AND 25", Format = "N0" };
        ReportVariable top = new() { Name = texts["TopCustomersSet"], Model = "sales", Formula = $"SELECT TOP [@{count.Name}] [Customer] ORDER BY [Amount] DESC" };
        var shown = "{" + count.Name + "}";
        var slider = new VisualDefinition { Id = "slider", Type = VisualType.Variable, Variable = count.Name };
        var customers = Visual("customers", string.Format(CultureInfo.InvariantCulture, texts["TopCustomersChart"], shown), VisualType.Bar, [new("Customer")], new MeasureRef("Amount"))
            with { Sort = ByRevenue, TopVariable = count.Name };
        // The customers of the set on one side, all the others on the other
        var share = Visual("customerShare", string.Format(CultureInfo.InvariantCulture, texts["TopCustomersShare"], shown), VisualType.Donut,
            [new("Customer") { Set = top.Name }], new MeasureRef("Amount"));
        var list = new VisualDefinition { Id = "customerList", Type = VisualType.Variable, Variable = top.Name };

        return new()
        {
            Title = texts["ReportTitle"],
            Variables = [count, top],
            Pages =
            [
                new()
                {
                    Id = "overview",
                    Title = texts["Report_overview"],
                    Visuals = [title, kpis, quarters, regions, categories, topProducts, lastYear, matrix, note, slider, customers, share, list],
                    Layout = new PageLayout
                    {
                        Bands =
                        [
                            new BandLayout
                            {
                                Items =
                                [
                                    new LayoutNode { VisualId = title.Id, RowSpan = 1 },
                                    new LayoutNode { VisualId = kpis.Id, RowSpan = 2 },
                                    LayoutNode.Row(LayoutNode.Item(quarters.Id), LayoutNode.Item(regions.Id)),
                                    new LayoutNode { VisualId = matrix.Id, RowSpan = 2 },
                                ],
                            },
                            new BandLayout
                            {
                                Mode = BandMode.Scroll,
                                Items = [LayoutNode.Item(categories.Id), LayoutNode.Item(topProducts.Id), LayoutNode.Item(lastYear.Id), new LayoutNode { VisualId = note.Id, Width = 360 }],
                            },
                            new BandLayout
                            {
                                Items =
                                [
                                    LayoutNode.Row(
                                        LayoutNode.Column(new LayoutNode { VisualId = slider.Id, RowSpan = 1 }, LayoutNode.Item(list.Id)) with { ColumnSpan = 3 },
                                        new LayoutNode { VisualId = customers.Id, RowSpan = 4 },
                                        LayoutNode.Item(share.Id)),
                                ],
                            },
                        ],
                    },
                },
            ],
        };
    }

    // Opened from the menu of a visual, on the data the user points at
    private static ReportDefinition Details(Texts texts) => Titled(texts, "details", "DetailsTitle",
        [Visual("kpis", texts["KeyIndicators"], VisualType.Kpi, [], new("Amount"), new("Margin"), new("MarginRate"), new("Count"))],
        [
            Visual("months", texts["RevenueByMonth"], VisualType.Line, [Month], new MeasureRef("Amount")),
            Visual("sales", texts["SalesByCustomerAndProduct"], VisualType.Table, [new("Customer"), Product], new("Amount"), new("Quantity")) with { Sort = ByRevenue, Top = 50 },
        ]);

    private static ReportDefinition Products(Texts texts) => Titled(texts, "products", "ProductsTitle",
        [
            Visual("products", texts["RevenueByProduct"], VisualType.Bar, [Product], new MeasureRef("Amount")) with { Sort = ByRevenue },
            Visual("channels", texts["RevenueByChannel"], VisualType.Pie, [new("Channel")], new MeasureRef("Amount")),
        ],
        [Visual("regions", texts["ProductsByRegion"], VisualType.Matrix, [Category], new MeasureRef("Amount")) with { Legend = new("Region") }]);

    private static ReportDefinition Titled(Texts texts, string id, string title, params VisualDefinition[][] lines) =>
        new() { Title = texts[title], Pages = [Page(id, texts[title], Text("title", texts[title], 24, isBold: true), lines)] };
}
