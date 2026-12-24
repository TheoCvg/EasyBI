using EasyBI.Sample.Backend;

namespace EasyBI.Sample.Reports;

/// <summary>What the application adds to EasyBI's lists, which are never closed: its periods, aggregations, shares, themes and configurations.</summary>
public static class SampleAdditions
{
    public const string SameWeekday = "sample.weekday";
    public const string FiscalYear = "sample.fiscal";
    public const string PerThousand = "sample.perThousand";

    /// <summary>The spread of the values of a group: the highest less the lowest.</summary>
    public static readonly Aggregation Range = new("sample.range");

    public static SampleCatalogs Create() => new(
        new TimeCatalog()
            // 52 weeks back: a Saturday is compared with a Saturday
            .Add(new ComparisonPeriod(SameWeekday, App.Localized("PeriodSameWeekday"), _ => new TimeShift(Months: 0, Days: -364)) { ShortCaption = App.Localized("PeriodSameWeekdayShort") })
            // A fiscal year that starts in April
            .Add(new Accumulation(FiscalYear, App.Localized("AccumulationFiscalYear"), d => new DateTime(d.Month >= 4 ? d.Year : d.Year - 1, 4, 1))),
        // An expression over the numbers of a group: it runs in the query, in a database too
        new AggregationCatalog().Add(new(Range.Id, App.Localized("AggregationRange"), values => values.Max() - values.Min())),
        new ShowAsCatalog().Add(new(PerThousand, App.Localized("ShowAsPerThousand"), ShowAsTotal.Grand, (value, total) => value / total * 1000) { Format = "N1" }),
        [Magazine],
        EditorConfigurations.All);

    /// <summary>A theme of the application, offered for the reports after EasyBI's.</summary>
    public static ReportTheme Magazine { get; } = new()
    {
        Id = "sample.magazine",
        Name = new LocalizedText("Magazine", ("fr", "Magazine")),
        Colors = new() { Palette = ["#8C2F39", "#2F6690", "#C98B2B", "#4F7942", "#6B4E90"], PageBackground = "#F3EDE4", VisualBackground = "#FFFDF9", Text = "#2B2118" },
        Dark = new() { Palette = ["#D1606C", "#5B9BD0", "#C98B2B", "#6FA25F", "#9A7CC4"], PageBackground = "#17130F", VisualBackground = "#241E18", Text = "#F3EDE4" },
        Font = new() { Family = "Georgia", Size = 13 },
        Visuals = new() { Title = new() { Alignment = TextAlign.Center }, Frame = new() { CornerRadius = 0 } },
        Types = new Dictionary<string, VisualFormat> { ["Kpi"] = new() { Frame = new() { BorderColor = ThemeColors.Accent, BorderWidth = 2 } } },
    };
}
