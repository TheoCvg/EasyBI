
namespace EasyBI;

/// <summary>How a chart arranges itself in the room it gets (see <see cref="ChartFitting"/>).</summary>
public sealed record ChartFit
{
    /// <summary>Where the legend goes: a side or <see cref="ChartLegend.Hidden"/>, never <see cref="ChartLegend.Auto"/>.</summary>
    public ChartLegend Legend { get; init; } = ChartLegend.Hidden;

    /// <summary>
    /// The entries of the legend each page shows, when they do not all fit in its room (a column on a side, a row
    /// above or below); a single page otherwise. See <see cref="ChartFitting.LegendEntries"/>.
    /// </summary>
    public IReadOnlyList<LegendPage> LegendPages { get; init; } = [];

    /// <summary>Angle of the category labels, in degrees: 0 (horizontal), -45 or -90 (upright).</summary>
    public double LabelRotation { get; init; }

    /// <summary>Only every n-th category label is shown, so that labels never overlap.</summary>
    public int LabelStep { get; init; } = 1;

    /// <summary>
    /// The characters a category label keeps, ellipsis included, when longer labels are shortened (see
    /// <see cref="ChartFitting.Shorten"/>); 0 when they keep their whole text.
    /// </summary>
    public int LabelLength { get; init; }

    /// <summary>False when there is no room for the axis titles.</summary>
    public bool ShowAxisTitles { get; init; } = true;

    /// <summary>False when there is no room for the titles of the value axes, which take width.</summary>
    public bool ShowValueAxisTitles { get; init; } = true;

    /// <summary>Only the data labels of every n-th category are written, so that they do not cover each other (<see cref="PointDescription.Label"/>).</summary>
    public int DataLabelStep { get; init; } = 1;

    /// <summary>
    /// The width left for the plot of a cartesian chart, about: what the labels of a scale are chosen for
    /// (<see cref="ChartFitting.ScaleTicks"/>). With larger texts, the width they leave to texts of the usual size.
    /// </summary>
    public double PlotWidth { get; init; }

    /// <summary>Inner radius of a donut, in device-independent pixels (0 for a pie).</summary>
    public double InnerRadius { get; init; }
}

/// <summary>
/// The size of a library's legend entries, from which the pages of a legend are measured: the height of an entry in a
/// column (on a side), and the width of an entry in a row (<see cref="EntryWidth"/> plus <see cref="CharWidth"/> per
/// character). The defaults are LiveCharts2's at text size 13.
/// </summary>
public sealed record LegendMetrics(double EntryHeight = 34, double CharWidth = 7.5, double EntryWidth = 56)
{
    public static LegendMetrics Default { get; } = new();

    /// <summary>The width of an entry in a row (marker, text, spacing).</summary>
    public double WidthOf(string entry) => entry.Length * CharWidth + EntryWidth;
}

/// <summary>The entries of a legend page: <see cref="Count"/> entries from <see cref="First"/>.</summary>
public sealed record LegendPage(int First, int Count)
{
    public bool Contains(int entry) => entry >= First && entry < First + Count;
}

/// <summary>
/// Renderer-independent rules that keep a chart readable whatever its size: the legend goes from the right to the
/// bottom, then disappears (a visual can prefer a side, kept while there is room for it); a legend with more entries
/// than its room shows them by pages; category labels rotate (45°, then upright), are shortened, then skip; axis titles
/// are dropped; a donut keeps its proportions. A connector calls them with the actual size of its chart (and again when it changes).
/// </summary>
public static partial class ChartFitting
{
    /// <summary>Approximate width of a character of the chart texts (12-13 px fonts).</summary>
    private const double CharWidth = 7;

    /// <summary>Room a label at 45° needs along the axis: its line of text crosses the axis on a longer stretch.</summary>
    private const double SlantedLabelPitch = 22;

    /// <summary>Room an upright label needs along the axis (one line of text, plus spacing).</summary>
    private const double UprightLabelPitch = 16;

    /// <summary>A shortened label keeps at least this many characters (ellipsis included), or it says too little.</summary>
    private const int MinShortenedLength = 6;

    private const string Ellipsis = "…";

    private const double ValueAxisWidth = 70;
    private const double MinPlotWidth = 300;

    /// <summary>The plot keeps at least this height; legend, rotated labels and axis titles only get what is left.</summary>
    private const double MinPlotHeight = 120;

    private const double HorizontalLabelsHeight = 20;
    private const double LegendRowHeight = 34;
    private const double AxisTitleHeight = 28;

    /// <summary>A plot next to a legend the visual asked for keeps at least this width.</summary>
    private const double MinPreferredPlotWidth = 160;

    /// <summary>Room of a legend the library takes for its margins.</summary>
    private const double LegendPadding = 16;

    /// <summary>
    /// Room left for the host's pager when the legend has pages: twice its size, as libraries center their legend
    /// (the pager sits in a corner, past the entries).
    /// </summary>
    private const double PagerHeight = 26, PagerWidth = 80;

    /// <summary>Width of a legend on the right, from its longest entry.</summary>
    public static double LegendWidth(IEnumerable<string> entries) =>
        Compat.Clamp(entries.Select(e => e.Length).DefaultIfEmpty(0).Max() * CharWidth + 36, 90, 220);

    /// <summary>
    /// The pages of a legend on <paramref name="side"/> in a chart of the given size: one page when every entry fits
    /// (a column on the right or left, a row above or below), otherwise as many entries per page as fit next to a pager.
    /// </summary>
    public static IReadOnlyList<LegendPage> LegendPages(IReadOnlyList<string> entries, ChartLegend side, double width, double height,
        LegendMetrics? metrics = null)
    {
        metrics ??= LegendMetrics.Default;
        var entryHeight = metrics.EntryHeight;
        if (side is ChartLegend.Right or ChartLegend.Left)
        {
            var room = height - LegendPadding;
            if (entries.Count * entryHeight <= room) return [new LegendPage(0, entries.Count)];
            var perPage = Math.Max(1, (int)((room - 2 * PagerHeight) / entryHeight));
            return [.. Enumerable.Range(0, (entries.Count + perPage - 1) / perPage)
                .Select(page => new LegendPage(page * perPage, Math.Min(perPage, entries.Count - page * perPage)))];
        }
        if (side is ChartLegend.Top or ChartLegend.Bottom && entries.Sum(metrics.WidthOf) > width - LegendPadding)
        {
            // Entries flow on one row per page, at least one each
            var pages = new List<LegendPage>();
            var limit = width - LegendPadding - 2 * PagerWidth;
            for (int first = 0, i = 0; first < entries.Count; first = i)
            {
                var used = metrics.WidthOf(entries[i++]);
                while (i < entries.Count && used + metrics.WidthOf(entries[i]) <= limit) used += metrics.WidthOf(entries[i++]);
                pages.Add(new LegendPage(first, i - first));
            }
            return pages;
        }
        return [new LegendPage(0, entries.Count)];
    }

    /// <summary>
    /// Which entries of the legend show: those of the pager's page, or all of them without a pager (the host shows
    /// none) or pages. The pager learns the legend's position and pages. A connector calls it with each fit.
    /// </summary>
    public static Func<int, bool> LegendEntries(ChartFit fit, LegendPager? pager)
    {
        IReadOnlyList<LegendPage> pages = fit.Legend == ChartLegend.Hidden ? [] : fit.LegendPages;
        pager?.Update(fit.Legend, pages.Count);
        if (pager is null || pages.Count <= 1) return _ => true;
        return pages[pager.Page].Contains;
    }

    /// <summary>The fit of a cartesian chart of the given size: its legend, where the visual wants it if it can, and its labels.</summary>
    /// <param name="chart">The chart.</param>
    /// <param name="width">Its width, in device-independent pixels.</param>
    /// <param name="height">Its height.</param>
    /// <param name="metrics">The legend entries of the library, with texts of the usual size.</param>
    /// <param name="fontScale">How much larger than usual the texts are (<see cref="BiTheme.FontScale"/>).</param>
    public static ChartFit Cartesian(VisualDescription chart, double width, double height, LegendMetrics? metrics = null, double fontScale = 1)
    {
        // Larger texts leave the room of a smaller chart
        (width, height) = (width / fontScale, height / fontScale);
        var preferred = chart.Legend?.Position ?? ChartLegend.Auto;
        // The labels under the axis: those of the innermost field when it has several
        // (on a scale too, for a connector that draws its categories side by side)
        var categories = chart.X?.Levels?.Labels ?? chart.X?.Categories ?? [];
        var entries = chart.Series.Select(s => s.Name).ToArray();
        // Without a choice, a single series needs no legend; a legend on a side only when the plot keeps a comfortable
        // width (a chosen side: a smaller one)
        var shown = preferred != ChartLegend.Hidden && entries.Length > 0 && (preferred != ChartLegend.Auto || entries.Length > 1);
        var legendWidth = LegendWidth(entries);
        var side = !shown ? ChartLegend.Hidden
            : preferred is ChartLegend.Right or ChartLegend.Left && width >= legendWidth + MinPreferredPlotWidth ? preferred
            : preferred == ChartLegend.Auto && width >= legendWidth + MinPlotWidth ? ChartLegend.Right
            : ChartLegend.Hidden;

        var isRightAxisUsed = chart.Series.Any(s => s.SecondaryAxis);
        var axes = (chart.Y.ElementAtOrDefault(0) is { IsHidden: true } ? 0 : 1)
            + (!isRightAxisUsed || chart.Y.ElementAtOrDefault(1) is { IsHidden: true } ? 0 : 1);
        var plotWidth = Math.Max(40, width - axes * ValueAxisWidth - (side != ChartLegend.Hidden ? legendWidth : 0));
        var perLabel = plotWidth / Math.Max(1, categories.Count);
        var (rotation, step, length, labelsHeight) = Labels(categories, perLabel, height - MinPlotHeight);
        // The labels of a scale (ScaleTicks) take a row
        if (chart.X is { Kind: not AxisKind.Category }) labelsHeight = HorizontalLabelsHeight;
        if (chart.X is { IsHidden: true }) labelsHeight = 0;

        // Above or below the plot, the legend (one row, by pages) and the axis title only take height the plot can spare
        var spare = height - labelsHeight - MinPlotHeight;
        var legend = side != ChartLegend.Hidden || !shown ? side
            : spare >= LegendRowHeight ? preferred == ChartLegend.Top ? ChartLegend.Top : ChartLegend.Bottom
            : ChartLegend.Hidden;
        if (legend is ChartLegend.Top or ChartLegend.Bottom) spare -= LegendRowHeight;

        return new ChartFit
        {
            Legend = legend,
            LegendPages = LegendPages(entries, legend, width, height, metrics),
            PlotWidth = plotWidth,
            LabelRotation = rotation,
            LabelStep = step,
            LabelLength = length,
            ShowAxisTitles = spare >= AxisTitleHeight && width >= 260,
            ShowValueAxisTitles = width >= 260 && height >= MinPlotHeight,
            DataLabelStep = DataLabelStep(chart, perLabel),
        };
    }

    // Labels are written flat: those of bars side by side share the room of their category
    private static int DataLabelStep(VisualDescription chart, double perCategory)
    {
        // Points placed by a measure follow no order
        if (chart.X is { MeasureKey: not null }) return 1;
        var labelled = chart.Series.Where(s => s.LabelPosition is not null).ToList();
        var longest = labelled.SelectMany(s => s.Points).Select(p => p.Label?.Length ?? 0).DefaultIfEmpty(0).Max();
        if (longest == 0) return 1;
        var bars = labelled.Count(s => s.Type == VisualType.Bar) + labelled.Where(s => s.Type == VisualType.StackedBar).Select(s => s.SecondaryAxis).Distinct().Count();
        // The room between two categories stays empty: a label may go over it
        var room = bars <= 1 ? perCategory : perCategory * 0.8 / bars;
        return Math.Max(1, (int)Math.Ceiling((longest * CharWidth + 4) / room));
    }

    /// <summary>
    /// The text a category label shows in a fit: shortened with an ellipsis when it is longer than
    /// <see cref="ChartFit.LabelLength"/> (tooltips keep the whole category).
    /// </summary>
    public static string Shorten(string label, ChartFit fit) =>
        fit.LabelLength <= 0 || label.Length <= fit.LabelLength ? label : label.Substring(0, fit.LabelLength - 1).TrimEnd() + Ellipsis;

    /// <summary>
    /// How the category labels show along <paramref name="perLabel"/> pixels each, with <paramref name="room"/> pixels of
    /// height the plot can spare: horizontal, at 45° or upright, whole or shortened, each one or every n-th one. Showing
    /// every label comes first, then whole labels, then the longest text, then the flattest angle: a label shortened to
    /// fit beats one shown out of two, the tooltip keeping its whole text.
    /// </summary>
    private static (double Rotation, int Step, int Length, double Height) Labels(IReadOnlyList<string> categories, double perLabel, double room)
    {
        var longest = categories.Select(c => c.Length).DefaultIfEmpty(1).Max();
        double Width(int characters) => characters * CharWidth + 8;
        // The characters fitting in a stretch of text, at most the longest label's
        int Fitting(double stretch) => Math.Min(longest, (int)Math.Floor((stretch - 8) / CharWidth));
        int Step(double pitch) => Math.Max(1, (int)Math.Ceiling(pitch / perLabel));

        // Horizontal labels take one row: shortened to their slot, or whole every n-th one
        var horizontal = Fitting(perLabel - 4);
        var candidates = new List<(double Rotation, int Step, int Length, double Height)>
        {
            (0, Step(Width(longest)), longest, HorizontalLabelsHeight),
            (0, 1, horizontal, HorizontalLabelsHeight),
            // At 45°, a label takes about 0.71 of its length in height; upright, all of it
            (-45, Step(SlantedLabelPitch), Fitting((room - 10) / 0.71), 0),
            (-90, Step(UprightLabelPitch), Fitting(room - 6), 0),
        };
        var best = candidates
            .Where(c => c.Length >= Math.Min(longest, MinShortenedLength))
            .Select(c => c with { Height = c.Rotation == 0 ? c.Height : Width(c.Length) * (c.Rotation == -45 ? 0.71 : 1) + (c.Rotation == -45 ? 10 : 6) })
            .OrderBy(c => c.Step)
            .ThenBy(c => c.Length < longest)
            .ThenByDescending(c => c.Length)
            .ThenBy(c => -c.Rotation)
            .First();
        return best with { Length = best.Length < longest ? best.Length : 0 };
    }

    /// <summary>The fit of a pie, or of a <see cref="VisualType.Donut"/>, whose hole keeps half of the radius.</summary>
    /// <inheritdoc cref="Cartesian" path="/param"/>
    public static ChartFit Pie(VisualDescription chart, double width, double height, LegendMetrics? metrics = null, double fontScale = 1)
    {
        (width, height) = (width / fontScale, height / fontScale);
        var preferred = chart.Legend?.Position ?? ChartLegend.Auto;
        var slices = chart.X?.Categories ?? [];
        var legendWidth = LegendWidth(slices);
        var legend = preferred switch
        {
            ChartLegend.Hidden => ChartLegend.Hidden,
            ChartLegend.Right or ChartLegend.Left when width >= legendWidth + MinPreferredPlotWidth => preferred,
            ChartLegend.Top or ChartLegend.Bottom when height >= MinPlotHeight + 80 => preferred,
            _ when width >= legendWidth + 160 && width >= height => ChartLegend.Right,
            _ when height >= 280 => ChartLegend.Bottom,
            _ => ChartLegend.Hidden,
        };

        // The donut hole keeps half of the radius at any size
        var pieWidth = width - (legend is ChartLegend.Right or ChartLegend.Left ? legendWidth : 0);
        var pieHeight = height - (legend is ChartLegend.Top or ChartLegend.Bottom ? 60 : 0);
        return new ChartFit
        {
            Legend = legend,
            LegendPages = LegendPages(slices, legend, width, height, metrics),
            InnerRadius = chart.Type == VisualType.Donut ? Math.Max(0, Math.Min(pieWidth, pieHeight) / 2 * 0.5) * fontScale : 0,
        };
    }
}
