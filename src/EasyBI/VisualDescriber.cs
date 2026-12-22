using System.Globalization;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>Describes a visual from its definition and its data: see <see cref="VisualPipeline.Describe"/>.</summary>
internal static class VisualDescriber
{
    public static VisualDescription Describe(VisualDefinition visual, VisualData data)
    {
        data = FieldCaptions.Apply(visual, data);
        var description = new VisualDescription(visual.Type)
        {
            Id = visual.Id,
            Title = visual.Title,
            TitleFormat = visual.Format?.Title,
            Frame = visual.Format?.Frame,
            Model = visual.Model,
            Fields = visual.Axis,
            LegendField = visual.Legend,
            Options = visual.Extensions,
        };
        if (visual.Type == VisualType.Text) return description with { Text = visual.Text ?? new TextContent() };
        if (visual.Type == VisualType.Image) return description with { Image = visual.Image };
        if (visual.Type.IsContent()) return description;
        if (visual.Type == VisualType.Table) return description with { Table = Table(visual, data.Result) };
        if (visual.Type == VisualType.Matrix) return description with { Matrix = data.Matrix is { } matrix ? Matrix(visual, matrix) : null };

        var chart = Chart(description, visual, data.Result);
        if (visual.Type == VisualType.Kpi) return description with { Values = [.. chart.Series.Select((s, i) => Value(visual, s, i))] };
        if (visual.Type == VisualType.Gauge) return description with { Gauge = Gauge(visual, chart.Series.FirstOrDefault()) };
        return visual.Type.IsBuiltIn ? chart : chart with { Table = Table(visual, data.Result) };
    }

    private static VisualDescription Chart(VisualDescription description, VisualDefinition visual, ResultSet result)
    {
        var (axis, series, tooltip) = Pivot(visual, result);
        var chart = ChartFormatting.Apply(description with
        {
            X = axis,
            Size = visual.Size is null ? null : SizeScale(visual, result, series),
            Series = series,
            Legend = new LegendDescription(visual.LegendPosition),
            Tooltip = tooltip,
        }, visual);
        if (visual.Type == VisualType.Waterfall) chart = Waterfall.Of(chart);
        chart = chart with
        {
            Y = chart.Series.Any(s => s.SecondaryAxis)
                ? [ValueAxis(chart.Series, secondary: false), ValueAxis(chart.Series, secondary: true)]
                : [ValueAxis(chart.Series, secondary: false)],
        };
        return VisualFormatting.Apply(chart, visual);
    }

    /// <summary>The result as categories (the axis) and series (the measures, for each value of the legend).</summary>
    private static (AxisDescription Axis, IReadOnlyList<SeriesDescription> Series, TooltipDescription? Tooltip) Pivot(VisualDefinition visual, ResultSet result)
    {
        var axis = visual.Axis.Select(a => result.IndexOf(a.Key)).ToArray();
        var legend = visual.Legend is null ? -1 : result.IndexOf(visual.Legend.Key);
        var measures = visual.Values.Select(v => result.IndexOf(v.Key)).ToArray();
        var x = visual.X is null ? -1 : result.IndexOf(visual.X.Key);
        var size = visual.Size is null ? -1 : result.IndexOf(visual.Size.Key);
        var (tooltip, details) = Tooltip(visual, result);

        // Categories and series are identified by their raw values, not by their label:
        // two distinct values with the same display text do not merge.
        var categories = new List<object?[]>();
        var categoryIndex = new Dictionary<object?[], int>(ValuesComparer.Instance);
        var series = new List<(string Name, ResultColumn Column, object? LegendValue, int Measure, Dictionary<int, PointDescription> Points)>();
        var seriesIndex = new Dictionary<object?[], int>(ValuesComparer.Instance);

        foreach (var row in result.Rows)
        {
            var category = axis.Select(i => row[i]).ToArray();
            if (!categoryIndex.TryGetValue(category, out var c))
            {
                categoryIndex[category] = c = categories.Count;
                categories.Add(category);
            }
            double?[]? extra = details.Length == 0 ? null : [.. details.Select(i => Number(row[i]))];

            for (var m = 0; m < measures.Length; m++)
            {
                var column = result.Columns[measures[m]];
                var legendValue = legend < 0 ? null : row[legend];
                object?[] seriesKey = [legendValue, m];
                if (!seriesIndex.TryGetValue(seriesKey, out var s))
                {
                    var name = legend < 0 ? column.Caption
                        : measures.Length == 1 ? visual.Legend!.Display(legendValue)
                        : $"{visual.Legend!.Display(legendValue)} · {column.Caption}";
                    seriesIndex[seriesKey] = s = series.Count;
                    series.Add((name, column, legendValue, m, []));
                }
                // A point placed by two measures needs both
                var left = x < 0 ? null : Finite(row[x]);
                series[s].Points[c] = new PointDescription(x >= 0 && left is null ? null : Number(row[measures[m]]))
                {
                    X = left,
                    Size = size < 0 ? null : Finite(row[size]),
                    Details = extra,
                };
            }
        }

        // Along a scale, the categories follow it: their points too
        var scale = ContinuousAxis.Of(visual, categories);
        if (scale is not null)
        {
            categories = [.. scale.Order.Select(i => categories[i])];
            foreach (var s in series)
            {
                var points = s.Points.ToArray();
                s.Points.Clear();
                foreach (var point in points) s.Points[Array.IndexOf(scale.Order, point.Key)] = point.Value;
            }
        }

        var secondary = SecondaryAxes(visual, [.. measures.Select(m => result.Columns[m].Format)]);

        // The visual's labels replace the values they name
        var labels = categories.Select(c => (IReadOnlyList<string>)[.. c.Select((value, i) => visual.Axis[i].Display(value))]).ToArray();
        PointDescription Point(Dictionary<int, PointDescription> points, int category)
        {
            var point = points.TryGetValue(category, out var found) ? found : new PointDescription(null);
            return scale is null ? point : point with { X = scale.Positions[category] };
        }
        return (
            new AxisDescription(x >= 0 ? AxisKind.Number : scale?.Kind ?? AxisKind.Category)
            {
                Caption = x >= 0 ? result.Columns[x].Caption : axis.Length == 0 ? null : string.Join(" / ", axis.Select(i => result.Columns[i].Caption)),
                Format = x >= 0 ? result.Columns[x].Format : scale is null ? null : result.Columns[axis[0]].Format,
                Grain = scale?.Grain,
                MeasureKey = x >= 0 ? visual.X!.Key : null,
                Categories = [.. labels.Select(c => c.Count == 0 ? Strings.Total : string.Join(" / ", c))],
                CategoryValues = categories,
                Levels = x >= 0 ? null : CategoryLevels.Of(categories, labels),
            },
            [.. series.Select(s => new SeriesDescription(s.Name, [.. Enumerable.Range(0, categories.Count).Select(i => Point(s.Points, i))])
            {
                Type = visual.SeriesType(visual.Values[s.Measure]),
                Format = s.Column.Format,
                SecondaryAxis = secondary[s.Measure],
                LegendValue = s.LegendValue,
                MeasureKey = visual.Values[s.Measure].Key,
                Change = s.Column.Change,
            })],
            tooltip);
    }

    // Which values are drawn against the right axis: those the visual says or, when it says nothing, the percentages shown with other
    // values. On one axis, millions would read as percentages and the percentages would not show.
    private static bool[] SecondaryAxes(VisualDefinition visual, string?[] formats)
    {
        if (!visual.Type.IsCartesian()) return new bool[formats.Length];
        if (visual.Values.Any(v => v.SecondaryAxis)) return [.. visual.Values.Select(v => v.SecondaryAxis)];
        bool[] percentages = [.. formats.Select(ValueFormatter.IsPercentage)];
        return percentages.Contains(false) ? percentages : new bool[formats.Length];
    }

    // The tooltips, and the columns of the measures they show or, with a template, can name
    private static (TooltipDescription? Tooltip, int[] Columns) Tooltip(VisualDefinition visual, ResultSet result)
    {
        var settings = visual.Tooltip ?? new TooltipSettings();
        if (settings.IsHidden) return (null, []);
        var template = string.IsNullOrWhiteSpace(settings.Template) ? null : settings.Template;
        var drawn = visual.Values.Select(v => v.Key).ToHashSet();
        // Where a point stands and its size have no other text than the tooltip's
        var shown = new[] { visual.X, visual.Size }.OfType<MeasureRef>().Concat(settings.Values).Select(v => v.Key).ToHashSet();
        var fields = result.Columns
            .Select((column, index) => (Column: column, Index: index,
                IsShown: !drawn.Contains(column.Key) && shown.Contains(column.Key)))
            .Where(f => f.Column.Role == ResultRole.Measure && (f.IsShown || template is not null))
            .ToList();
        return (new TooltipDescription
        {
            HideCategory = settings.HideCategory,
            HideSeries = settings.HideSeries,
            ShowPercent = settings.ShowPercent,
            Template = template,
            Fields = [.. fields.Select(f => new TooltipField(f.Column.Caption)
            {
                Name = visual.Measures.Concat(settings.Values).FirstOrDefault(v => v.Key == f.Column.Key)?.Measure,
                Format = f.Column.Format,
                IsShown = f.IsShown,
            })],
        }, [.. fields.Select(f => f.Index)]);
    }

    // The size of the points is compared with the largest one's, from zero
    private static AxisDescription SizeScale(VisualDefinition visual, ResultSet result, IReadOnlyList<SeriesDescription> series)
    {
        var column = result.Columns[result.IndexOf(visual.Size!.Key)];
        var sizes = series.SelectMany(s => s.Points).Where(p => p.Value is not null).Select(p => p.Size).OfType<double>().ToList();
        return new AxisDescription(AxisKind.Number) { Caption = column.Caption, Format = column.Format, Minimum = 0, Maximum = Math.Max(0, sizes.DefaultIfEmpty(0).Max()) };
    }

    /// <summary>
    /// A value axis, formatted like the first series drawn against it. Bars are compared by their length from zero: an axis
    /// drawing bars, alone or with lines, starts at zero when its values are positive and ends at zero when they are
    /// negative. Other bounds are left to the library: an axis without bars, or with both signs (zero is inside then).
    /// </summary>
    private static AxisDescription ValueAxis(IReadOnlyList<SeriesDescription> all, bool secondary)
    {
        var series = all.Where(s => s.SecondaryAxis == secondary).ToList();
        // Grid lines come from the left axis only, so that the two scales do not draw two grids
        var axis = new AxisDescription(AxisKind.Number) { Format = series.FirstOrDefault()?.Format, HasGridLines = !secondary };
        if (!series.Any(s => s.Type == VisualType.Bar || s.Type == VisualType.StackedBar)) return axis;
        var values = series.SelectMany(s => s.Points).Select(p => p.Value).OfType<double>().ToList();
        return values.All(v => v >= 0) ? axis with { Minimum = 0 }
            : values.All(v => v <= 0) ? axis with { Maximum = 0 }
            : axis;
    }

    // By its place: the same measure may show twice, with another format
    private static ValueDescription Value(VisualDefinition visual, SeriesDescription? series, int index)
    {
        var value = series?.Points.FirstOrDefault()?.Value;
        return new ValueDescription(series?.Name ?? "", value)
        {
            Format = series?.Format,
            Change = series?.Change,
            // Scales and bars compare values: they need several ones
            Style = ValueStyler.For(visual.Values.ElementAtOrDefault(index), [value])?.Style(value),
        };
    }

    private static GaugeDescription Gauge(VisualDefinition visual, SeriesDescription? series)
    {
        var value = Value(visual, series, 0);
        var (minimum, maximum) = GaugeScale.Of(visual.Gauge, value.Value);
        return new GaugeDescription(value, minimum, maximum) { Target = visual.Gauge?.Target };
    }

    private static TableDescription Table(VisualDefinition visual, ResultSet result)
    {
        var fields = result.Columns.Select(c => visual.Axis.Append(visual.Legend).FirstOrDefault(f => f?.Key == c.Key)).ToArray();
        var stylers = result.Columns.Select((c, i) => c.Role == ResultRole.Measure
            ? ValueStyler.For(visual.Values.FirstOrDefault(v => v.Key == c.Key), result.Rows.Select(r => Number(r[i])))
            : null).ToArray();
        return new TableDescription(result)
        {
            Texts = [.. result.Rows.Select(row => (IReadOnlyList<string?>)[.. row.Select((value, i) =>
                result.Columns[i].Role == ResultRole.Measure ? null : fields[i]?.Display(value) ?? ValueFormatter.Display(value))])],
            Styles = stylers.All(s => s is null)
                ? null
                : [.. result.Rows.Select(row => (IReadOnlyList<ValueStyle?>)[.. row.Select((value, i) => stylers[i]?.Style(Number(value)))])],
        };
    }

    private static MatrixDescription Matrix(VisualDefinition visual, MatrixData matrix)
    {
        // A measure's format compares its cells with each other, not with the totals
        var stylers = matrix.Measures
            .Select((m, i) => ValueStyler.For(visual.Values.FirstOrDefault(v => v.Key == m.Key), matrix.Cells.SelectMany(row => row.Select(cell => cell[i]))))
            .ToArray();
        if (stylers.All(s => s is null)) return new MatrixDescription(matrix);
        return new MatrixDescription(matrix)
        {
            Styles = [.. matrix.Cells.Select(row => (IReadOnlyList<IReadOnlyList<ValueStyle?>>)
                [.. row.Select(cell => (IReadOnlyList<ValueStyle?>)[.. cell.Select((value, m) => stylers[m]?.Style(value))])])],
        };
    }

    private static double? Number(object? value) => value is null ? null : Convert.ToDouble(value, CultureInfo.InvariantCulture);

    private static double? Finite(object? value) => Number(value) is { } number && Compat.IsFinite(number) ? number : null;

    private sealed class ValuesComparer : IEqualityComparer<object?[]>
    {
        public static ValuesComparer Instance { get; } = new();

        public bool Equals(object?[]? x, object?[]? y) =>
            ReferenceEquals(x, y) || (x is not null && y is not null && x.SequenceEqual(y));

        public int GetHashCode(object?[] values)
        {
            var hash = new HashCode();
            foreach (var value in values) hash.Add(value);
            return hash.ToHashCode();
        }
    }
}
