namespace EasyBI;

/// <summary>
/// The scale of dates or numbers a chart's dimension is placed along: the categories in its order
/// (<see cref="Order"/>: their current indexes) and where each of them then stands.
/// </summary>
internal sealed record ContinuousAxis(AxisKind Kind, DateGrain? Grain, int[] Order, double[] Positions)
{
    /// <summary>The scale of the visual's axis (<see cref="VisualDefinition.AxisScale"/>); null when its categories stand side by side.</summary>
    public static ContinuousAxis? Of(VisualDefinition visual, IReadOnlyList<object?[]> categories)
    {
        if (visual.X is not null || visual.Axis.Count != 1 || visual.AxisScale == AxisScale.Categories) return null;
        if (visual.Type == VisualType.Waterfall || visual.Type.IsCircular()) return null;
        var isAuto = visual.AxisScale == AxisScale.Auto;
        if (isAuto && !ShowsTime(visual)) return null;

        var values = categories.Select(c => c[0]).ToArray();
        var dates = values.Select(TimeCalculations.DateOf).ToArray();
        var kind = dates.All(d => d is not null) ? AxisKind.Date : AxisKind.Number;
        if (kind == AxisKind.Number && (isAuto || !values.All(IsNumber))) return null;

        var positions = kind == AxisKind.Date
            ? dates.Select(d => DatePosition.Of(d!.Value)).ToArray()
            : values.Select(v => Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        // A single place makes no scale
        if (!positions.All(Compat.IsFinite) || positions.Distinct().Count() < 2) return null;

        int[] order = [.. Enumerable.Range(0, positions.Length).OrderBy(i => positions[i])];
        var grain = kind == AxisKind.Number ? (DateGrain?)null
            : values[0] is DatePeriod period ? period.Grain
            : dates.All(d => d!.Value.TimeOfDay == TimeSpan.Zero) ? DateGrain.Day
            : null;
        return new(kind, grain, order, [.. order.Select(i => positions[i])]);
    }

    // Lines and areas in the order of their axis: another sort is the order the user wants to read
    private static bool ShowsTime(VisualDefinition visual) =>
        visual.Values.Count > 0
        && visual.Values.Select(visual.SeriesType).All(t => t == VisualType.Line || t == VisualType.Area)
        && (visual.Sort is null || visual.Sort.Key == visual.Axis[0].Key && !visual.Sort.Descending);

    private static bool IsNumber(object? value) => value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;

    /// <summary>True for a number without decimals, whatever its type.</summary>
    internal static bool IsWhole(object? value) =>
        IsNumber(value) && Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) is var number && Math.Floor(number) == number;
}

/// <summary>Where a date stands on an axis (<see cref="PointDescription.X"/>): milliseconds since 1970-01-01, without time zone.</summary>
public static class DatePosition
{
    private static readonly DateTime Origin = new(1970, 1, 1);

    public static double Of(DateTime date) => (date.Ticks - Origin.Ticks) / (double)TimeSpan.TicksPerMillisecond;

    /// <summary>The date at a position, within the dates .NET knows.</summary>
    public static DateTime ToDate(double position)
    {
        var ticks = position * TimeSpan.TicksPerMillisecond + Origin.Ticks;
        return ticks <= 0 || double.IsNaN(ticks) ? DateTime.MinValue : ticks >= DateTime.MaxValue.Ticks ? DateTime.MaxValue : new DateTime((long)ticks);
    }
}
