
namespace EasyBI;

/// <summary>
/// A zone of the value axis to shade, from a rule shown on the chart: <see cref="From"/> to <see cref="To"/> (null for
/// an open end), in <see cref="Color"/> (to draw translucent), against the right axis when
/// <see cref="SecondaryAxis"/>, with the rule's condition as <see cref="Label"/>.
/// </summary>
public sealed record ChartBand(double? From, double? To, ColorRef Color, bool SecondaryAxis, string Label);

/// <summary>
/// A frame around a whole stack of bars that a rule or a scale picks out (its segments keep their legend colors): the
/// stack of <see cref="Category"/>, from 0 to <see cref="Top"/> (the sum of its positive segments), in
/// <see cref="Color"/>, against the right axis when <see cref="SecondaryAxis"/>.
/// </summary>
public sealed record StackOutline(int Category, double Top, ColorRef Color, bool SecondaryAxis);

/// <summary>
/// Applies the formats of a chart's measures (<see cref="MeasureRef.Format"/>): the color of each point from the rules
/// and the color scale (a rule's text color, else its background, full strength), and the zones of the rules shown on
/// the chart. A scale compares a point with the points of the same measure. Stacked bars are judged as a whole and
/// keep their legend colors: a rule or a scale compares the total of the stack, and frames the stack in its color.
/// </summary>
internal sealed class ChartFormatting
{
    private readonly IReadOnlyList<SeriesDescription> _series;
    private readonly ValueFormat?[] _formats;
    private readonly (double Min, double Max)[] _ranges;
    // The stack of each stacked series (bars stack separately on each value axis), null for the others
    private readonly int?[] _stacks;
    private readonly Dictionary<int, double?[]> _totals = [];

    private ChartFormatting(VisualDescription chart, VisualDefinition visual)
    {
        _series = chart.Series;
        _formats = [.. _series.Select(s => visual.Values.FirstOrDefault(v => v.Key == s.MeasureKey)?.Format)];
        _stacks = [.. _series.Select(s => s.Type == VisualType.StackedBar ? (s.SecondaryAxis ? 1 : 0) : (int?)null)];
        foreach (var stack in _stacks.OfType<int>().Distinct())
        {
            _totals[stack] = [.. Enumerable.Range(0, chart.X!.Categories.Count).Select(c =>
            {
                var values = _series.Where((_, i) => _stacks[i] == stack).Select(s => s.Points[c].Value).OfType<double>().ToList();
                return values.Count == 0 ? (double?)null : values.Sum();
            })];
        }
        _ranges = [.. _series.Select((s, i) =>
        {
            var values = _stacks[i] is { } stack
                ? _totals[stack].OfType<double>().Where(Compat.IsFinite).ToList()
                : _series.Where(o => o.MeasureKey == s.MeasureKey).SelectMany(o => o.Points).Select(p => p.Value).OfType<double>().Where(Compat.IsFinite).ToList();
            return values.Count == 0 ? (0d, 0d) : (values.Min(), values.Max());
        })];
    }

    /// <summary>The chart with the colors of its points, its zones and its frames.</summary>
    public static VisualDescription Apply(VisualDescription chart, VisualDefinition visual)
    {
        if (visual.Values.All(v => v.Format is null)) return chart;
        var formatting = new ChartFormatting(chart, visual);
        return chart with
        {
            Series = [.. chart.Series.Select((s, i) => s with { Points = [.. s.Points.Select(p => formatting.PointColor(i, p) is { } color ? p with { Color = color } : p)] })],
            Outlines = [.. formatting._totals.SelectMany(stack => stack.Value.Select((total, category) => formatting.Outline(stack.Key, category, total))).OfType<StackOutline>()],
            Bands = [.. visual.Values
                .Where(v => v.Format is not null)
                .SelectMany(v => v.Format!.Rules.Where(r => r.ShowOnChart).Select(r => formatting.Band(visual, v, r)))
                .OfType<ChartBand>()],
        };
    }

    // Null keeps the series' color, and always for a segment of a stack: the stack is framed instead
    private ColorRef? PointColor(int series, PointDescription point) =>
        _stacks[series] is null && _formats[series] is { } format && point.Value is { } value ? ColorOf(format, series, value) : null;

    // The color a format gives a value: its first matching rule's, else its scale's
    private ColorRef? ColorOf(ValueFormat format, int series, double value)
    {
        if (format.Rules.FirstOrDefault(r => HasColor(r) && ValueStyler.Matches(r, value)) is { } rule)
            return rule.Color ?? rule.Background;
        return format.Scale is { } scale ? ValueStyler.ScaleColor(scale, value, _ranges[series].Min, _ranges[series].Max) : null;
    }

    private static bool HasColor(FormatRule rule) => rule.Color is not null || rule.Background is not null;

    // The frame of a stack: the color of the first of its measures' formats that gives one for the stack's total
    private StackOutline? Outline(int stack, int category, double? total)
    {
        if (total is not { } value) return null;
        var color = Enumerable.Range(0, _stacks.Length)
            .Where(i => _stacks[i] == stack)
            .Select(i => _formats[i] is { } format ? ColorOf(format, i, value) : null)
            .FirstOrDefault(c => c is not null);
        if (color is null) return null;
        var top = _series.Where((_, i) => _stacks[i] == stack).Select(s => s.Points[category].Value).OfType<double>().Where(v => v > 0).Sum();
        return new StackOutline(category, top, color, stack == 1);
    }

    private ChartBand? Band(VisualDefinition visual, MeasureRef measure, FormatRule rule)
    {
        var (from, to) = rule.Operator switch
        {
            FilterOperator.GreaterThan or FilterOperator.GreaterThanOrEqual => (rule.Value, null),
            FilterOperator.LessThan or FilterOperator.LessThanOrEqual => (null, rule.Value),
            FilterOperator.Range => (rule.Value, rule.Maximum),
            _ => ((double?)null, (double?)null),
        };
        if (from is null && to is null) return null;
        var series = _series.FirstOrDefault(s => s.MeasureKey == measure.Key);
        var label = NumericFilters.Describe(new FilterSpec("", rule.Operator,
            [Invariant(rule.Value), rule.Operator == FilterOperator.Range ? Invariant(rule.Maximum) : null]), series?.Format);
        return new ChartBand(from, to, rule.Color ?? rule.Background ?? ThemeColors.Accent, series?.SecondaryAxis ?? (visual.Type.IsCartesian() && measure.SecondaryAxis), label);
    }

    private static string? Invariant(double? value) => value is { } v ? InvariantValue.Format(v) : null;
}
