namespace EasyBI;

/// <summary>A label of an axis, and where it stands (<see cref="PointDescription.X"/>).</summary>
public sealed record AxisTick(double Position, string Label);

/// <content>Scales: the labels of an axis of dates, the room of its bars, the size of points.</content>
public static partial class ChartFitting
{
    /// <summary>The diameter of a point without a size of its own, in device-independent pixels.</summary>
    public const double DefaultPointSize = 12;

    /// <summary>The diameter of the largest point of a chart whose points have a size.</summary>
    public const double MaxPointSize = 40;

    /// <summary>The smallest points stay visible, and can be clicked.</summary>
    public const double MinPointSize = 6;

    private enum TickUnit { Minute, Hour, Day, Month, Quarter, Year }

    // From the closest labels to the most distant ones, each with about how long it is
    private static readonly (TickUnit Unit, int Count, TimeSpan Length)[] TickSteps =
    [
        .. new[] { 1, 5, 15, 30 }.Select(n => (TickUnit.Minute, n, TimeSpan.FromMinutes(n))),
        .. new[] { 1, 3, 6, 12 }.Select(n => (TickUnit.Hour, n, TimeSpan.FromHours(n))),
        .. new[] { 1, 2, 7, 14 }.Select(n => (TickUnit.Day, n, TimeSpan.FromDays(n))),
        .. new[] { 1, 3, 6 }.Select(n => (TickUnit.Month, n, TimeSpan.FromDays(n * 30.4))),
        .. new[] { 1, 2 }.Select(n => (TickUnit.Quarter, n, TimeSpan.FromDays(n * 91.3))),
        .. new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000 }.Select(n => (TickUnit.Year, n, TimeSpan.FromDays(n * 365.25))),
    ];

    /// <summary>
    /// The diameter of a point, in device-independent pixels: its area follows its value
    /// (<see cref="PointDescription.Size"/>) on the scale of the chart (<see cref="VisualDescription.Size"/>).
    /// </summary>
    public static double PointSize(AxisDescription? scale, double? value)
    {
        if (scale is null) return DefaultPointSize;
        if (value is not > 0 || scale.Maximum is not > 0) return MinPointSize;
        return Compat.Clamp(Math.Sqrt(value.Value / scale.Maximum.Value) * MaxPointSize, MinPointSize, MaxPointSize);
    }

    /// <summary>
    /// The room of the bars of a category along the horizontal axis: 1 on categories; on a scale of dates or numbers, the
    /// smallest distance between two of them.
    /// </summary>
    public static double CategoryWidth(VisualDescription chart)
    {
        if (chart.X is not { Kind: not AxisKind.Category }) return 1;
        var positions = chart.Series.SelectMany(s => s.Points).Select(p => p.X).OfType<double>().Distinct().OrderBy(x => x).ToList();
        return positions.Zip(positions.Skip(1), (a, b) => b - a).DefaultIfEmpty(1).Min();
    }

    /// <summary>
    /// The labels of an axis of dates showing <paramref name="minimum"/> to <paramref name="maximum"/> over
    /// <paramref name="width"/> pixels: at round dates (the first of a month, of a quarter, of a year...), as close as they
    /// fit without overlapping, and never closer than the periods of the axis (<see cref="AxisDescription.Grain"/>). A
    /// connector asks for them with the actual size of its chart, and again when it is resized or zoomed.
    /// </summary>
    public static IReadOnlyList<AxisTick> DateTicks(AxisDescription axis, double minimum, double maximum, double width)
    {
        if (!(maximum >= minimum)) return [];
        var (first, last) = (DatePosition.ToDate(minimum), DatePosition.ToDate(maximum));
        var finest = axis.Grain switch
        {
            DateGrain.Year => TickUnit.Year,
            DateGrain.Quarter => TickUnit.Quarter,
            DateGrain.Month => TickUnit.Month,
            DateGrain.Day => TickUnit.Day,
            _ => TickUnit.Minute,
        };
        var steps = TickSteps.Where(s => s.Unit >= finest && (s.Unit != TickUnit.Quarter || finest == TickUnit.Quarter)).ToList();
        var step = steps.FindIndex(s => (last - first).Ticks / (double)s.Length.Ticks * LabelWidth(TickLabel(first.Date, s.Unit)) <= width);
        var (unit, count, _) = steps[step < 0 ? steps.Count - 1 : step];

        var ticks = new List<AxisTick>();
        for (DateTime? date = TickBefore(first, unit, count); date is { } tick && tick <= last; date = NextTick(tick, unit, count))
            if (tick >= first) ticks.Add(new(DatePosition.Of(tick), TickLabel(tick, unit)));
        return ticks;
    }

    private static double LabelWidth(string label) => label.Length * CharWidth + 16;

    private static string TickLabel(DateTime date, TickUnit unit) => unit switch
    {
        TickUnit.Minute or TickUnit.Hour when date.TimeOfDay != TimeSpan.Zero => date.ToString("t", EasyBILocalization.FormatCulture),
        TickUnit.Month => ValueFormatter.Display(TimeCalculations.PeriodOf(date, DateGrain.Month)),
        TickUnit.Quarter => ValueFormatter.Display(TimeCalculations.PeriodOf(date, DateGrain.Quarter)),
        TickUnit.Year => ValueFormatter.Display(TimeCalculations.PeriodOf(date, DateGrain.Year)),
        _ => ValueFormatter.Display(date.Date),
    };

    // The same dates whatever the range shown: scrolling does not change which ones have a label
    private static DateTime TickBefore(DateTime date, TickUnit unit, int count)
    {
        switch (unit)
        {
            case TickUnit.Month or TickUnit.Quarter:
                var months = unit == TickUnit.Quarter ? count * 3 : count;
                var month = (date.Year * 12 + date.Month - 1) / months * months;
                return month < 12 ? DateTime.MinValue : new DateTime(month / 12, month % 12 + 1, 1);
            case TickUnit.Year:
                return new DateTime(Math.Max(1, date.Year / count * count), 1, 1);
            default:
                // The first day of the calendar is a Monday: weeks start on Mondays
                var length = unit switch { TickUnit.Minute => TimeSpan.TicksPerMinute, TickUnit.Hour => TimeSpan.TicksPerHour, _ => TimeSpan.TicksPerDay } * count;
                return new DateTime(date.Ticks / length * length);
        }
    }

    // Null after the last date .NET knows
    private static DateTime? NextTick(DateTime date, TickUnit unit, int count)
    {
        try
        {
            return unit switch
            {
                TickUnit.Minute => date.AddMinutes(count),
                TickUnit.Hour => date.AddHours(count),
                TickUnit.Day => date.AddDays(count),
                TickUnit.Month => date.AddMonths(count),
                TickUnit.Quarter => date.AddMonths(3 * count),
                // From the year 1, the next round one
                _ => new DateTime((date.Year / count + 1) * count, 1, 1),
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
