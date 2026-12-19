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
    /// The labels of a horizontal axis of dates or numbers (<see cref="AxisDescription.Kind"/>) showing
    /// <paramref name="minimum"/> to <paramref name="maximum"/> over <paramref name="width"/> pixels: round dates (the first
    /// of a month, of a quarter, of a year...) or numbers, as close as they fit without overlapping, and never closer than
    /// the periods of the axis (<see cref="AxisDescription.Grain"/>) or, when its values are whole numbers, than 1. A
    /// connector asks for them with the actual size of its chart, and again when it is resized or zoomed.
    /// </summary>
    public static IReadOnlyList<AxisTick> ScaleTicks(AxisDescription axis, double minimum, double maximum, double width) =>
        !(maximum >= minimum) || !Compat.IsFinite(minimum) || !Compat.IsFinite(maximum) ? []
        : axis.Kind switch
        {
            AxisKind.Date => DateTicks(axis, DatePosition.ToDate(minimum), DatePosition.ToDate(maximum), width),
            AxisKind.Number => NumberTicks(axis, minimum, maximum, width),
            _ => [],
        };

    private static IReadOnlyList<AxisTick> DateTicks(AxisDescription axis, DateTime first, DateTime last, double width)
    {
        var finest = axis.Grain switch
        {
            DateGrain.Year => TickUnit.Year,
            DateGrain.Quarter => TickUnit.Quarter,
            DateGrain.Month => TickUnit.Month,
            DateGrain.Day => TickUnit.Day,
            _ => TickUnit.Minute,
        };
        var steps = TickSteps.Where(s => s.Unit >= finest && (s.Unit != TickUnit.Quarter || finest == TickUnit.Quarter))
            .Select(s => new TickStep(s.Length.Ticks, LabelWidth(TickLabel(first.Date, s.Unit)), () => Dates(s.Unit, s.Count)))
            .ToList();
        double span = (last - first).Ticks;
        var closest = steps.FindIndex(s => s.Every(span, width) == 1);
        return Ticks(steps.Take(closest < 0 ? steps.Count : closest + 1).Reverse(), span, width);

        IEnumerable<(double, AxisTick)> Dates(TickUnit unit, int count)
        {
            for (DateTime? date = TickBefore(first, unit, count); date is { } tick && tick <= last; date = NextTick(tick, unit, count))
                if (tick >= first) yield return (TickRank(tick, unit, count), new(DatePosition.Of(tick), TickLabel(tick, unit)));
        }
    }

    private static IReadOnlyList<AxisTick> NumberTicks(AxisDescription axis, double minimum, double maximum, double width)
    {
        var span = maximum - minimum;
        if (span <= 0) return [new(minimum, NumberLabel(axis, minimum))];
        if (!Compat.IsFinite(span)) return [];
        // The categories of points placed by a measure are not what the axis shows
        var isWhole = axis.MeasureKey is null && axis.CategoryValues.Count > 0 && axis.CategoryValues.All(c => c.Count == 1 && ContinuousAxis.IsWhole(c[0]));
        // 1, 2 or 5 times a power of ten, from the closest labels that fit to finer ones
        var exponent = (int)Math.Ceiling(Math.Log10(span) + Math.Log10(LabelWidth(NumberLabel(axis, Math.Round(maximum))) / Math.Max(1, width))) + 1;
        var lengths = Enumerable.Range(0, 7).SelectMany(i => new[] { 10d, 5d, 2d }.Select(n => n * Math.Pow(10, exponent - 1 - i)))
            .Where(length => length > 0 && Compat.IsFinite(length) && (!isWhole || length >= 1))
            // Closer than the decimals of the format, neighbours would have the same label
            .Where(length => Numbers(length).Take(12).Select(t => t.Tick.Label).ToArray() is var labels && labels.Distinct().Count() == labels.Length)
            .ToList();
        if (lengths.Count == 0 && span < 1000) lengths.Add(1);
        var steps = lengths.Select(length => new TickStep(length, Longest(length), () => Numbers(length))).ToList();
        var closest = steps.FindLastIndex(s => s.Every(span, width) == 1);
        return Ticks(steps.Skip(Math.Max(0, closest)), span, width);

        // Two labels in a row have the decimals of the step, the last one the most digits
        double Longest(double length) => new[] { Math.Ceiling(minimum / length), Math.Ceiling(minimum / length) + 1, Math.Floor(maximum / length) }
            .Max(n => LabelWidth(NumberLabel(axis, n * length)));

        IEnumerable<(double Rank, AxisTick Tick)> Numbers(double length)
        {
            var (first, count) = (Math.Ceiling(minimum / length), Math.Floor(maximum / length) - Math.Ceiling(minimum / length));
            for (var i = 0; i <= count; i++)
            {
                // No "-0"
                var value = first + i == 0 ? 0 : (first + i) * length;
                yield return (first + i, new(value, NumberLabel(axis, value)));
            }
        }
    }

    /// <summary>
    /// Labels at a regular distance: how far from each other, about how wide each one is, and those in the range with their
    /// rank, the same whatever the range.
    /// </summary>
    private sealed record TickStep(double Length, double LabelWidth, Func<IEnumerable<(double Rank, AxisTick Tick)>> Ticks)
    {
        /// <summary>One label out of how many has the room to show.</summary>
        public double Every(double span, double width) => Math.Max(1, Math.Ceiling(span / Length * LabelWidth / Math.Max(1, width) - 1e-9));
    }

    // A step longer than the range can miss it (no Monday in it): a finer one then gives dates less round, one out of a few.
    // Which one depends on the length of the range only, not on where it starts: scrolling keeps the same labels.
    private static IReadOnlyList<AxisTick> Ticks(IEnumerable<TickStep> coarsestFirst, double span, double width)
    {
        var steps = coarsestFirst.ToList();
        foreach (var step in steps.Where(s => s.Every(span, width) * s.Length <= span && span / s.Length <= 100))
            if (Shown(step) is { Length: > 0 } ticks) return ticks;
        // Not even two labels fit, or the range is shorter than a period: the first date there is
        foreach (var step in steps)
        {
            if (Shown(step) is { Length: > 0 } ticks) return ticks;
            if (step.Ticks().Select(t => t.Tick).FirstOrDefault() is { } first) return [first];
        }
        return [];

        AxisTick[] Shown(TickStep step)
        {
            var every = step.Every(span, width);
            return [.. step.Ticks().Where(t => t.Rank % every == 0).Select(t => t.Tick)];
        }
    }

    // A dimension without a format is written as its categories are (a year has no thousands separator)
    private static string NumberLabel(AxisDescription axis, double value) =>
        axis.MeasureKey is null && string.IsNullOrEmpty(axis.Format)
            ? Math.Floor(value) == value && Math.Abs(value) < 1e15 * 9
                ? ((long)value).ToString(EasyBILocalization.FormatCulture)
                : value.ToString("G15", EasyBILocalization.FormatCulture)
            : ValueFormatter.Format(value, axis.Format);

    /// <summary>
    /// The label at a position of the axis, "" when there is none: libraries ask for it with a position they may have
    /// rounded.
    /// </summary>
    public static string LabelAt(IReadOnlyList<AxisTick> ticks, double position)
    {
        var tolerance = ticks.Count > 1 ? (ticks[1].Position - ticks[0].Position) / 1000 : Math.Abs(position) * 1e-9;
        return ticks.FirstOrDefault(t => Math.Abs(t.Position - position) <= tolerance)?.Label ?? "";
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

    // How many steps since the origin of the calendar
    private static long TickRank(DateTime date, TickUnit unit, int count) => unit switch
    {
        TickUnit.Minute => date.Ticks / (TimeSpan.TicksPerMinute * count),
        TickUnit.Hour => date.Ticks / (TimeSpan.TicksPerHour * count),
        TickUnit.Day => date.Ticks / (TimeSpan.TicksPerDay * count),
        TickUnit.Month => (date.Year * 12 + date.Month - 1) / count,
        TickUnit.Quarter => (date.Year * 12 + date.Month - 1) / (3 * count),
        _ => date.Year / count,
    };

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
