using System.Globalization;
using System.Text.Json;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// Measures seen through time (<see cref="MeasureRef.Time"/>), on top of any <see cref="QuerySemanticModel"/>, with the
/// entries of its <see cref="QuerySemanticModel.Time"/> catalog. The query runs as usual, and, for each period the
/// measures are compared with, again with its dates moved back to that period (period filters, filters on periods);
/// each row is matched with the row of its dates moved back. A period under way (this year, the last 12 months, the
/// current month clicked in a chart) is compared with the same days of the other period: up to today's date, since the
/// data of the current period stops today. An accumulation adds the values up along the date axis, starting again with
/// each of its periods; compared, the totals of both periods are.
/// </summary>
public static class TimeCalculations
{
    /// <summary>Runs a query whose measures may be seen through time.</summary>
    public static Task<ResultSet> ExecuteWithTimeAsync(this QuerySemanticModel model, AnalyticQuery query, CancellationToken cancellationToken = default) =>
        model.ExecuteWithTimeAsync(query, DateOnly.FromDateTime(DateTime.Today), cancellationToken);

    /// <summary>
    /// Runs a query whose measures may be seen through time, on <paramref name="today"/>: its periods relative to today
    /// are the days they keep on that date.
    /// </summary>
    public static Task<ResultSet> ExecuteWithTimeAsync(this QuerySemanticModel model, AnalyticQuery query, DateOnly today, CancellationToken cancellationToken) =>
        model.ExecuteWithTimeAsync(query, today, model.Time, cancellationToken);

    /// <summary>
    /// Runs a query whose measures may be seen through time, on <paramref name="today"/>, with the entries of
    /// <paramref name="time"/> rather than the model's catalog: the model's with those of the report
    /// (<see cref="TimeCatalog.With"/>).
    /// </summary>
    public static async Task<ResultSet> ExecuteWithTimeAsync(this QuerySemanticModel model, AnalyticQuery query, DateOnly today, TimeCatalog time,
        CancellationToken cancellationToken)
    {
        query = query with { Filters = PeriodFilters.OnDay(query.Filters, today) };
        if (query.Measures.All(m => m.Time is null))
            return await model.ExecuteAsync(query, cancellationToken).ConfigureAwait(false);

        // The model computes each measure once; a sort on a time column is applied once the columns exist
        var timeKeys = query.Measures.Where(m => m.Time is not null).Select(m => m.Key).ToHashSet();
        var sortsOnTime = query.Sort?.Any(s => timeKeys.Contains(s.Key)) == true;
        var baseQuery = query with
        {
            Measures = query.Measures.Select(m => m with { Time = null }).DistinctBy(m => m.Key).ToArray(),
            Sort = sortsOnTime ? null : query.Sort,
            Top = sortsOnTime ? null : query.Top,
        };
        var current = await model.ExecuteAsync(baseQuery, cancellationToken).ConfigureAwait(false);

        // What is added up along the dates needs the parts of its measures, for every date: a Top or a filter on the groups
        // hides some, which still count in the total
        var accumulated = DateColumn(model.Metadata, query.GroupBy) is null ? []
            : query.Measures.Where(m => m.Time?.Accumulation is { } id && time.Accumulation(id)?.Start is not null)
                .Select(m => m with { Time = null }).DistinctBy(m => m.Key).ToArray();
        // Since the start of the year, whatever the dates kept: in the second quarter, June to date still counts January. Each
        // accumulation starts on its own: a fiscal year does not add months to the calendar one next to it
        var starts = query.Measures.Select(m => m.Time?.Accumulation).OfType<string>().Distinct()
            .Select(id => (Id: id, time.Accumulation(id)?.Start)).Where(a => a.Start is not null).ToArray();
        // Groups kept by a filter on a measure keep their value in the other period, whatever it is
        var rowQuery = baseQuery with
        {
            Filters = query.Filters?.Where(f => !NumericFilters.IsOnGroups(f, model.Metadata, query.Calculations)).ToArray(),
            Sort = null,
            Top = null,
        };
        async Task<Dictionary<string, MeasureParts>> PartsAsync(TimeShift? shift)
        {
            var parts = new Dictionary<string, MeasureParts>();
            if (accumulated.Length == 0) return parts;
            var partsQuery = rowQuery with { Measures = accumulated };
            var ran = new Dictionary<string, MeasureParts>();
            foreach (var (id, start) in starts)
            {
                var kept = await model.FiltersAsync(partsQuery, new(today) { Shift = shift, StartOf = start }, cancellationToken).ConfigureAwait(false);
                var key = JsonSerializer.Serialize(kept.Select(k => k.Filters), ReportSerializer.Options);
                if (!ran.TryGetValue(key, out var run)) ran[key] = run = await model.ExecutePartsAsync(partsQuery, kept, cancellationToken).ConfigureAwait(false);
                parts[id] = run;
            }
            return parts;
        }
        var parts = new Dictionary<ResultSet, Dictionary<string, MeasureParts>> { [current] = await PartsAsync(null).ConfigureAwait(false) };
        for (var i = 0; i < accumulated.Length; i++)
        {
            if (parts[current].Values.First().Measures[i] is null)
                throw new VisualQueryException(Strings.Format(Strings.TimeNotAccumulable, current.Columns[current.IndexOf(accumulated[i].Key)].Caption));
        }

        // One more query for each period the measures are compared with
        var metadata = model.Metadata;
        var catalog = time;
        // The measures of several models do not follow the same dates: a budget of the year says nothing of the days of the sales
        var followed = await model.FiltersAsync(rowQuery, new(today), cancellationToken).ConfigureAwait(false);
        TimeComparisonContext ContextOf(MeasureRef measure) => Context(metadata, query.GroupBy, DatesOf(measure), today) with { Time = measure.Time! };
        // One that reads several models moves with the dates of any of them
        IReadOnlyList<FilterSpec> DatesOf(MeasureRef measure) => model.ModelsOf(measure, query) is var read ? [.. followed.Where(f => read.Contains(f.Model)).SelectMany(f => f.Dates)] : [];
        var shifts = new Dictionary<MeasureRef, TimeShift?>();
        var compared = new Dictionary<TimeShift, ResultSet>();
        foreach (var measure in query.Measures.Where(m => m.Time?.Period is not null))
        {
            // Without a date in the groups or the filters, another period selects the same rows: it is left empty instead
            var hasDates = DatesOf(measure).Count > 0 || query.GroupBy.Any(g => IsDate(metadata, g.Field));
            var shift = hasDates ? catalog.Period(measure.Time!.Period!)?.Shift?.Invoke(ContextOf(measure)) : null;
            shifts[measure] = shift;
            if (shift is not { } s || compared.ContainsKey(s)) continue;
            var moved = await model.FiltersAsync(rowQuery, new(today) { Shift = s }, cancellationToken).ConfigureAwait(false);
            compared[s] = await model.ExecuteAsync(rowQuery, moved, cancellationToken).ConfigureAwait(false);
            parts[compared[s]] = await PartsAsync(s).ConfigureAwait(false);
        }

        var totals = new Func<MeasureRef, ResultSet, Func<DateTime, DateTime>, Func<object?[], object?>>((measure, result, start) =>
            Accumulate(query.GroupBy, parts[result][measure.Time!.Accumulation!], accumulated, measure, DateColumn(metadata, query.GroupBy)!.Value, start));
        var result = Combine(metadata, catalog, query, ContextOf, current, shifts, compared, totals, Tomorrow(today));
        return sortsOnTime ? SortAndLimit(result, query.Sort!, query.Top) : result;
    }

    /// <summary>
    /// A filter on the dates of the axis, from the start of the period (<paramref name="startOf"/>) its first day belongs to:
    /// the second quarter becomes the first half of the year. Another filter stays as it is, and all of them do for a running
    /// total, which never starts again: it starts with the first date kept.
    /// </summary>
    internal static FilterSpec SinceStart(FilterSpec filter, string axis, Func<DateTime, DateTime> startOf, DateOnly today)
    {
        if (filter.Operator == FilterOperator.AnyOf)
        {
            var groups = (filter.Alternatives ?? []).Select(group => (IReadOnlyList<FilterSpec>)[.. group.Select(f => SinceStart(f, axis, startOf, today))]).ToList();
            var isSame = groups.Zip(filter.Alternatives ?? [], (a, b) => a.Zip(b, ReferenceEquals).All(same => same)).All(same => same);
            return isSame ? filter : filter with { Alternatives = groups };
        }
        if (Ranges(filter) is not { Count: > 0 } ranges || ranges.All(r => startOf(r.Start) is var start && (start == r.Start || start == DateTime.MinValue))) return filter;
        // One range for each start, up to its last day: a condition for each day of a long list is too much for a database
        var widened = ranges.GroupBy(r => startOf(r.Start)).Select(g => PeriodFilters.Between(axis, DateOnly.FromDateTime(g.Key),
            g.Any(r => r.End is null) ? null : DateOnly.FromDateTime(g.Max(r => r.End!.Value).AddDays(-1)))).ToList();
        // The missing dates are in no period
        if (filter.Operator == FilterOperator.In && filter.Values.Any(v => v is null)) widened.Add(filter with { Values = [null] });
        return widened.Count == 1 ? widened[0] : FilterSpec.AnyOf([.. widened.Select(w => (IReadOnlyList<FilterSpec>)[w])]);

        // The days the filter keeps, or null when it keeps something else than whole days of this date
        List<(DateTime Start, DateTime? End)>? Ranges(FilterSpec spec)
        {
            if (spec.Field != axis || spec.Aggregation is not null) return null;
            if (spec.Operator.IsPeriod()) return PeriodFilters.Range(spec, today) is ({ } start, var end) ? [(start, end)] : null;
            if (spec.Operator != FilterOperator.In || spec.Values.Any(v => VariableReferences.NameOf(v) is not null)) return null;
            var values = spec.Values.OfType<string>().ToList();
            if (spec.Grain is DateGrain.Year or DateGrain.Quarter or DateGrain.Month)
                return [.. values.Select(v => new DatePeriod(spec.Grain, int.Parse(v, CultureInfo.InvariantCulture))).Select(p => (StartOf(p), EndOf(p)))];
            var days = values.Select(DayOf).ToList();
            return days.Any(d => d != d.Date) ? null : [.. days.Select(d => (d, PeriodFilters.DayAfter(d)))];
        }
    }

    /// <summary>Whether a filter bears on dates, alone or among others.</summary>
    internal static bool FiltersDates(ModelMetadata metadata, FilterSpec filter) =>
        filter.Operator == FilterOperator.AnyOf
            ? filter.Alternatives?.Any(group => group.Any(f => FiltersDates(metadata, f))) == true
            // The number of dates of a group says nothing of when they are
            : filter.Aggregation is null && (filter.Operator.IsPeriod() || filter.Grain != DateGrain.None || IsDate(metadata, filter.Field));

    internal static bool IsDate(ModelMetadata metadata, string field) =>
        metadata.Fields.FirstOrDefault(f => f.Name == field)?.DataType == DataType.Date;

    /// <summary>
    /// The granularity of the date on the axis, and the days the first date filter keeps (a range left open ends today,
    /// as its data does).
    /// </summary>
    private static TimeComparisonContext Context(ModelMetadata metadata, IReadOnlyList<FieldRef> groupBy, IReadOnlyList<FilterSpec> dates, DateOnly today)
    {
        var axis = groupBy.FirstOrDefault(g => IsDate(metadata, g.Field));
        var grain = axis is null ? DateGrain.None : axis.Grain == DateGrain.None ? DateGrain.Day : axis.Grain;
        var range = dates.Where(f => f.Operator != FilterOperator.AnyOf)
            .Select(f => Days(f, today)).FirstOrDefault(r => r.Start is not null || r.End is not null);
        return new(grain, range.Start, range.Start is not null ? range.End ?? Tomorrow(today) : range.End, MeasureTime.PreviousYear);
    }

    /// <summary>The days a date filter keeps: a period, periods clicked in a chart (2024, 202405), or days.</summary>
    private static (DateTime? Start, DateTime? End) Days(FilterSpec filter, DateOnly today)
    {
        if (filter.Operator.IsPeriod()) return PeriodFilters.Range(filter, today);
        if (filter.Operator != FilterOperator.In || filter.Values.Count == 0 || filter.Values.Any(v => v is null)) return default;
        if (filter.Grain is DateGrain.Year or DateGrain.Quarter or DateGrain.Month)
        {
            var periods = filter.Values.Select(v => new DatePeriod(filter.Grain, int.Parse(v!, CultureInfo.InvariantCulture))).ToList();
            return (periods.Min(StartOf), periods.Any(p => EndOf(p) is null) ? null : periods.Max(EndOf));
        }
        var days = filter.Values.Select(v => DayOf(v!)).ToList();
        return (days.Min(), PeriodFilters.DayAfter(days.Max()));
    }

    private static DateTime Tomorrow(DateOnly today) => today.AddDays(1).ToDateTime(TimeOnly.MinValue);

    /// <summary>A filter with its dates moved; only those of the fields that <paramref name="moves"/> accepts, when given.</summary>
    internal static FilterSpec ShiftFilter(ModelMetadata metadata, FilterSpec filter, TimeShift shift, DateOnly today, Func<string, bool>? moves = null)
    {
        if (filter.Operator == FilterOperator.AnyOf)
            return filter with { Alternatives = filter.Alternatives?.Select(group => (IReadOnlyList<FilterSpec>)[.. group.Select(f => ShiftFilter(metadata, f, shift, today, moves))]).ToArray() };
        if (moves?.Invoke(filter.Field) == false) return filter;
        if (filter.Operator.IsPeriod())
        {
            var (start, end) = PeriodFilters.Range(filter, today);
            return ShiftedRange(filter.Field, start, end, shift, today);
        }
        if (filter.Grain is DateGrain.Year or DateGrain.Quarter or DateGrain.Month)
        {
            var periods = filter.Values.OfType<string>().Select(v => new DatePeriod(filter.Grain, int.Parse(v, CultureInfo.InvariantCulture))).ToList();
            // A missing date is missing in every period
            string?[] missing = filter.Values.Any(v => v is null) ? [null] : [];
            // Periods clicked in a chart become their days moved back: a month before each month of a year is not a year
            if (filter.Operator == FilterOperator.In && periods.Count > 0)
            {
                var ranges = periods.Select(p => ShiftedRange(filter.Field, StartOf(p), EndOf(p), shift, today)).ToList();
                if (missing.Length > 0) ranges.Add(filter with { Values = missing });
                return ranges.Count == 1 ? ranges[0] : FilterSpec.AnyOf([.. ranges.Select(r => (IReadOnlyList<FilterSpec>)[r])]);
            }
            return filter with { Values = [.. periods.Select(p => KeyOf(Shift(p, shift))), .. missing] };
        }
        if (filter.Grain is not (DateGrain.None or DateGrain.Day) || !IsDate(metadata, filter.Field) || filter.Operator is not (FilterOperator.In or FilterOperator.NotIn))
            return filter;
        return filter with { Values = ShiftDays(filter.Values, shift, filter.Operator == FilterOperator.In ? Tomorrow(today) : null) };
    }

    // A list of days in a row longer than that is a period, not days picked one by one
    private const int PickedDays = 7;

    /// <summary>
    /// A filter of a calendar on the date that a model has in common with it, moved to the <paramref name="days"/> that the calendar has
    /// in the other period (in order): the working days of April 2024, not those of April 2025 a year earlier. One that keeps periods of
    /// the calendar (a year, a quarter), all its days from the first one kept to the last, starts with its accumulation as a filter on the
    /// dates does. Another one (the days worked) stays a condition on each day.
    /// </summary>
    internal static FilterSpec MoveDays(FilterSpec filter, string field, IReadOnlyList<DateTime> days, DateMove move, ModelMetadata metadata)
    {
        var moved = move.Apply(filter, metadata, null, null);
        if (filter.Field != field || filter.Operator is not (FilterOperator.In or FilterOperator.NotIn) || days.Any(d => d != d.Date)) return moved;
        var listed = filter.Values.OfType<string>().Select(DayOf).ToHashSet();
        var isIn = filter.Operator == FilterOperator.In;
        bool IsKept(DateTime day) => listed.Contains(day) == isIn;
        var kept = days.Where(IsKept).ToList();
        if (kept.Count == 0) return moved;

        var start = move.StartOf;
        if (start is not null && days.GroupBy(start).Any(p => p.SkipWhile(d => !IsKept(d)).Reverse().SkipWhile(d => !IsKept(d)).Any(d => !IsKept(d)))) start = null;
        // "Is not" moves the days it leaves out, so that those the calendar does not have stay
        if (start is null && (move.Shift is null || !isIn)) return moved;

        var result = new HashSet<DateTime>();
        if (move.Shift is { } shift)
        {
            // Under way, a period stops at today in the other one too
            var tomorrow = Tomorrow(move.Today);
            if (kept.Any(d => d < tomorrow)) kept.RemoveAll(d => d >= tomorrow);
            var places = days.Select((day, index) => (day, index)).ToDictionary(d => d.day, d => d.index);
            // The days in a row in the calendar, whatever it leaves out (the week-ends)
            foreach (var run in kept.Select((day, index) => (day, Run: places[day] - index)).GroupBy(d => d.Run, d => d.day))
            {
                var (first, last) = (run.First(), run.Last());
                if ((last - first).Days >= PickedDays)
                {
                    // March starts on the 1st, even when the calendar leaves out this Saturday
                    var (previous, next) = (places[first] - 1, places[last] + 1);
                    var (monthStart, monthEnd) = (new DateTime(first.Year, first.Month, 1), new DateTime(last.Year, last.Month, DateTime.DaysInMonth(last.Year, last.Month)));
                    first = previous >= 0 && days[previous] >= monthStart ? days[previous].AddDays(1) : monthStart;
                    last = next < days.Count && days[next] <= monthEnd ? days[next].AddDays(-1) : monthEnd;
                }
                var end = shift.Apply(last);
                if ((last - first).Days >= PickedDays && shift.Apply(last.AddDays(1)).AddDays(-1) is var before && before > end) end = before;
                result.UnionWith(Between(shift.Apply(first), end, run));
            }
        }
        else result.UnionWith(kept);

        if (start is not null)
            // A running total starts with the first day kept
            foreach (var period in result.GroupBy(start).Where(g => g.Key != DateTime.MinValue).ToList())
                result.UnionWith(Between(period.Key, period.Max(), kept.GroupBy(start).SelectMany(g => days.Where(d => d >= g.Key && d <= g.Max()))));

        var values = result.OrderBy(d => d).Select(d => (string?)InvariantValue.Format(d)).ToList();
        if (!isIn) return FilterSpec.AnyOf([[moved], [new(field, FilterOperator.In, values)]]);
        if (filter.Values.Contains(null)) values.Add(null);
        return filter with { Values = values };

        // The days of the calendar between two others. Where it does not go (the year before its first one), nothing tells them: all of them
        // when it has most days, otherwise those of the current period (the holidays), moved
        IEnumerable<DateTime> Between(DateTime from, DateTime to, IEnumerable<DateTime> current)
        {
            var inside = days.Where(d => d >= from && d <= to);
            if (move.Shift is not { } by || (from >= days[0] && to <= days[^1])) return inside;
            bool IsOutside(DateTime day) => day < days[0] || day > days[^1];
            var outside = days.Count * 2 > (days[^1] - days[0]).Days
                ? Enumerable.Range(0, (to - from).Days + 1).Select(i => from.AddDays(i))
                : ShiftDays([.. current.Select(d => InvariantValue.Format(d))], by, null).OfType<string>().Select(DayOf).Where(d => d >= from && d <= to);
            return inside.Concat(outside.Where(IsOutside));
        }
    }

    /// <summary>The days that every list of days on a field keeps, with its periods; null when there is no list.</summary>
    internal static FilterSpec? DaysKept(IReadOnlyList<FilterSpec> filters, string field, DateOnly today)
    {
        var own = filters.Where(f => f.Field == field).ToArray();
        if (own.FirstOrDefault(f => f.Operator == FilterOperator.In && f.Grain == DateGrain.None) is not { } first) return null;
        var days = first.Values.OfType<string>().Select(DayOf);
        foreach (var filter in own)
        {
            if (filter.Operator is FilterOperator.In or FilterOperator.NotIn && filter.Grain is (DateGrain.Year or DateGrain.Quarter or DateGrain.Month))
                days = days.Where(d => filter.Values.Contains(KeyOf(PeriodOf(d, filter.Grain))) == (filter.Operator == FilterOperator.In)).ToList();
            else if (filter.Operator is FilterOperator.In or FilterOperator.NotIn)
            {
                var listed = filter.Values.OfType<string>().Select(DayOf).ToHashSet();
                days = days.Where(d => listed.Contains(d) == (filter.Operator == FilterOperator.In)).ToList();
            }
            else if (filter.Operator.IsPeriod())
            {
                var (start, end) = PeriodFilters.Range(filter, today);
                days = days.Where(d => (start is null || d >= start) && (end is null || d < end)).ToList();
            }
        }
        return new(field, FilterOperator.In, [.. days.Select(d => InvariantValue.Format(d))]);
    }

    /// <summary>
    /// The days of a list moved by <paramref name="shift"/>. Days in a row move as a period does: the 29th of February is between the
    /// 28th and the 1st of March, whatever the year they come from, and the month before February ends on the 31st. A list under way
    /// stops at today (before <paramref name="tomorrow"/>), as in <see cref="ShiftedRange"/>. A filter on a calendar reaches the models
    /// related to it as such a list.
    /// </summary>
    private static string?[] ShiftDays(IReadOnlyList<string?> values, TimeShift shift, DateTime? tomorrow)
    {
        var days = values.OfType<string>().Select(v => (Text: v, Date: DayOf(v))).OrderBy(d => d.Date).ToList();
        if (days.Any(d => d.Date < tomorrow)) days.RemoveAll(d => d.Date >= tomorrow);
        var moved = days.Select(d => ShiftDay(d.Text, shift)).ToList();
        // A time is not a day of a period
        var midnights = days.Where(d => d.Date == d.Date.Date).GroupBy(d => d.Date).Select(g => g.First()).ToList();
        var inRow = 0;
        for (var i = 0; i < midnights.Count; i++)
        {
            var (text, day) = midnights[i];
            var isFollowed = i + 1 < midnights.Count && (midnights[i + 1].Date - day).Days == 1;
            inRow++;
            // Up to the day after, moved as well
            var endsMonth = day < DateTime.MaxValue.Date && day.AddDays(1).Day == 1;
            if (isFollowed || (endsMonth && inRow > PickedDays))
            {
                for (var (filled, end) = (shift.Apply(day).AddDays(1), shift.Apply(day.AddDays(1))); filled < end; filled = filled.AddDays(1))
                    moved.Add(text.Length == 10 ? filled.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : InvariantValue.Format(filled));
            }
            if (!isFollowed) inRow = 0;
        }
        if (values.Contains(null)) moved.Add(null);
        return [.. moved.Distinct()];
    }

    /// <summary>
    /// The days from <paramref name="start"/> (included) to <paramref name="end"/> (excluded, null for open) moved by
    /// <paramref name="shift"/>. A range under way stops at today's date moved back: its data stops today, comparing it
    /// with the whole other period would make it look like a drop.
    /// </summary>
    private static FilterSpec ShiftedRange(string field, DateTime? start, DateTime? end, TimeShift shift, DateOnly today)
    {
        var tomorrow = Tomorrow(today);
        if ((end is null || end > tomorrow) && (start is null || start < tomorrow)) end = tomorrow;
        return PeriodFilters.Between(field,
            start is { } s ? DateOnly.FromDateTime(shift.Apply(s)) : null,
            end is { } e ? DateOnly.FromDateTime(LastDay(e)) : null);

        // Up to the day after, moved as well: a month ends on its last day. Moved to a shorter month (the 31st), it would leave out
        // the last day itself: the 30th of March goes to the end of February
        DateTime LastDay(DateTime after)
        {
            var (before, last) = (shift.Apply(after).AddDays(-1), shift.Apply(after.AddDays(-1)));
            return before > last ? before : last;
        }
    }

    // A day of a filter (yyyy-MM-dd, or an invariant date and time) moved by the shift
    private static string? ShiftDay(string value, TimeShift shift) =>
        value.Length == 10
            ? DateOnly.FromDateTime(shift.Apply(DayOf(value))).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : InvariantValue.Format(shift.Apply((DateTime)InvariantValue.Parse(value, typeof(DateTime))!));

    private static DateTime DayOf(string value) =>
        value.Length == 10 ? DateOnly.Parse(value, CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue) : (DateTime)InvariantValue.Parse(value, typeof(DateTime))!;

    private static ResultSet Combine(ModelMetadata metadata, TimeCatalog catalog, AnalyticQuery query, Func<MeasureRef, TimeComparisonContext> context,
        ResultSet current, IReadOnlyDictionary<MeasureRef, TimeShift?> shifts, IReadOnlyDictionary<TimeShift, ResultSet> compared,
        Func<MeasureRef, ResultSet, Func<DateTime, DateTime>, Func<object?[], object?>> totals, DateTime tomorrow)
    {
        var groups = query.GroupBy.Count;
        var dateColumn = DateColumn(metadata, query.GroupBy);
        // The rows of each other period by their groups, and their totals by accumulation
        var lookups = compared.ToDictionary(c => c.Key, c => c.Value.Rows.Select((row, index) => (row, index))
            .GroupBy(r => KeyOf(r.row, groups, null)).ToDictionary(g => g.Key, g => g.First().index));

        var columns = current.Columns.Take(groups).ToList();
        var cells = new List<Func<object?[], int, object?>>();
        foreach (var measure in query.Measures)
        {
            var source = current.IndexOf((measure with { Time = null }).Key);
            var baseColumn = current.Columns[source];
            var time = measure.Time;
            var accumulation = time?.Accumulation is { } accumulationId ? catalog.Accumulation(accumulationId) : null;
            var caption = accumulation is null ? baseColumn.Caption
                : Strings.Format(accumulation.ColumnCaption?.ToString() ?? "{0}, " + accumulation.Caption, baseColumn.Caption);
            Func<object?[], object?>? TotalIn(ResultSet result) => accumulation?.Start is { } start && dateColumn is not null ? totals(measure, result, start) : null;
            var total = TotalIn(current);
            object?[] values = [.. current.Rows.Select(r => total is null ? r[source] : total(r))];

            // An entry the catalog does not have, or has without its code: empty rather than the plain value under the calculation's name
            var known = time?.Accumulation is null || accumulation?.Start is not null;
            if (time is null || time.Period is null)
            {
                columns.Add(baseColumn with { Key = measure.Key, Caption = caption });
                cells.Add((_, index) => known ? values[index] : null);
                continue;
            }

            var period = catalog.Period(time.Period);
            var output = catalog.Output(time.Show);
            var shift = shifts.GetValueOrDefault(measure);
            var shortCaption = period is null ? time.Period : TimeCatalog.ShortCaption(period, context(measure));
            columns.Add(baseColumn with
            {
                Key = measure.Key,
                Caption = Strings.Format(output?.ColumnCaption?.ToString() ?? "{0} {1}", caption, shortCaption),
                Format = output?.Format ?? baseColumn.Format,
                Change = output?.IsChange == true ? measure.Favorable ?? metadata.Fields.FirstOrDefault(f => f.Name == measure.Measure)?.Favorable ?? Favorable.Higher : null,
            });
            if (!known || output?.Compute is not { } compute || shift is not { } s || !compared.TryGetValue(s, out var other))
            {
                cells.Add((_, _) => null);
                continue;
            }
            var otherTotal = TotalIn(other);
            var lookup = lookups[s];
            cells.Add((row, index) =>
            {
                // A missing date has no other period: its group is not the missing dates of another period
                if (dateColumn is { } date && row[date] is null) return compute(Number(values[index]), null);
                var isThere = lookup.TryGetValue(KeyOf(row, groups, s), out var match);
                if (otherTotal is null) return compute(Number(values[index]), isThere ? Number(other.Rows[match][source]) : null);
                // A total stands on a date without rows too, but not after today, where the other period stops
                var isCovered = isThere || dateColumn is { } column && DateOf(row[column]) < tomorrow;
                return compute(Number(values[index]), isCovered ? Number(otherTotal([.. row.Take(groups).Select(v => Shifted(v, s))])) : null);
            });
        }
        var rows = current.Rows.Select((row, index) => row.Take(groups).Concat(cells.Select(cell => cell(row, index))).ToArray()).ToList();
        return new ResultSet(columns, rows);
    }

    /// <summary>The field of the dates to follow (<see cref="DateColumn"/>).</summary>
    internal static string? DateField(ModelMetadata metadata, IReadOnlyList<FieldRef> groupBy) => DateColumn(metadata, groupBy) is { } index ? groupBy[index].Field : null;

    /// <summary>The column of the dates to follow: of a date grouped by at several granularities, the finest one. Null without a date.</summary>
    private static int? DateColumn(ModelMetadata metadata, IReadOnlyList<FieldRef> groupBy)
    {
        if (groupBy.FirstOrDefault(g => g.Set is null && IsDate(metadata, g.Field)) is not { } first) return null;
        return Enumerable.Range(0, groupBy.Count)
            .Where(i => groupBy[i].Field == first.Field && groupBy[i].Set is null)
            .OrderByDescending(i => groupBy[i].Grain == DateGrain.None ? int.MaxValue : (int)groupBy[i].Grain)
            .First();
    }

    /// <summary>
    /// The value of a measure since the start of its period (<paramref name="start"/>), along the date column, for the groups of a row:
    /// over all the rows of these dates together, whatever the measure (the average of a year to date is not the sum of the
    /// averages of its months). On a date without rows, it is the one of the last date before that has some: nothing was added since.
    /// </summary>
    private static Func<object?[], object?> Accumulate(IReadOnlyList<FieldRef> groupBy, MeasureParts parts, MeasureRef[] measures, MeasureRef measure,
        int date, Func<DateTime, DateTime> start)
    {
        var index = Array.FindIndex(measures, m => m.Key == (measure with { Time = null }).Key);
        var value = parts.Measures[index]!;
        var offset = groupBy.Count + parts.Measures.Take(index).Sum(m => m?.PartCount ?? 0);
        // The same date at a wider granularity is not another series: January is in the year to date of February
        var series = Enumerable.Range(0, groupBy.Count).Where(g => groupBy[g].Field != groupBy[date].Field || groupBy[g].Set is not null).ToArray();
        string PeriodOf(object?[] row) => string.Join("\u001f", series.Select(g => KeyPart(row[g])))
            + "\u001f" + (DateOf(row[date]) is { } d ? start(d).Ticks.ToString(CultureInfo.InvariantCulture) : "");
        var totals = new Dictionary<string, (List<DateTime> Dates, List<double?> Values)>();
        foreach (var period in parts.Rows.GroupBy(PeriodOf))
        {
            object?[]? total = null;
            var (dates, values) = totals[period.Key] = ([], []);
            foreach (var row in period.OrderBy(row => DateOf(row[date]) ?? default))
            {
                total = value.Add(total, row.Skip(offset).Take(value.PartCount));
                dates.Add(DateOf(row[date]) ?? default);
                values.Add(value.Read(total));
            }
        }
        return row =>
        {
            if (!totals.TryGetValue(PeriodOf(row), out var found)) return null;
            var last = UpTo(found.Dates, DateOf(row[date]) ?? default);
            return last < 0 ? null : found.Values[last];
        };

        // The place of the last date up to this one, -1 before all of them
        static int UpTo(List<DateTime> dates, DateTime day)
        {
            var (low, high) = (0, dates.Count);
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (dates[middle] <= day) low = middle + 1;
                else high = middle;
            }
            return low - 1;
        }
    }

    internal static ResultSet SortAndLimit(ResultSet result, IReadOnlyList<SortSpec> sort, int? top)
    {
        IEnumerable<object?[]> rows = result.Rows;
        IOrderedEnumerable<object?[]>? ordered = null;
        foreach (var spec in sort)
        {
            var index = result.IndexOf(spec.Key);
            var comparer = new EmptyLast(spec.Descending);
            ordered = ordered is null ? rows.OrderBy(r => r[index], comparer) : ordered.ThenBy(r => r[index], comparer);
        }
        var sorted = (ordered ?? rows).ToList();
        return new ResultSet(result.Columns, top is { } n ? sorted.Take(n).ToList() : sorted);
    }

    /// <summary>Orders values one way or the other, empty values last either way.</summary>
    private sealed class EmptyLast(bool descending) : IComparer<object?>
    {
        public int Compare(object? x, object? y) => (x, y) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            _ => (descending ? -1 : 1) * Comparer<object>.Default.Compare(Comparable(x), Comparable(y)),
        };

        // Numbers of different types compare as numbers; a text or a date is none
        private static object Comparable(object value) => TypeMapping.ToDataType(value.GetType()) == DataType.Number ? Number(value) ?? value : value;
    }

    // --- Values

    internal static double? Number(object? value) => value is null or DatePeriod ? null : Convert.ToDouble(value, CultureInfo.InvariantCulture);

    private static int Months(DateGrain grain) => grain switch { DateGrain.Quarter => 3, DateGrain.Month => 1, _ => 12 };

    internal static DateTime StartOf(DatePeriod period) => period.Grain switch
    {
        DateGrain.Quarter => new DateTime(period.Key / 10, (period.Key % 10 - 1) * 3 + 1, 1),
        DateGrain.Month => new DateTime(period.Key / 100, period.Key % 100, 1),
        _ => new DateTime(period.Key, 1, 1),
    };

    // The day after its last one; null, for open, when there is none (see PeriodFilters.DayAfter)
    private static DateTime? EndOf(DatePeriod period) => PeriodFilters.DayAfter(StartOf(period).AddMonths(Months(period.Grain) - 1) is var last
        ? new DateTime(last.Year, last.Month, DateTime.DaysInMonth(last.Year, last.Month)) : default);

    internal static DatePeriod PeriodOf(DateTime date, DateGrain grain) => new(grain, grain switch
    {
        DateGrain.Quarter => date.Year * 10 + (date.Month + 2) / 3,
        DateGrain.Month => date.Year * 100 + date.Month,
        _ => date.Year,
    });

    // The period holding the first day of a period moved by the shift: a month before 2024-05 is 2024-04
    private static DatePeriod Shift(DatePeriod period, TimeShift shift) => PeriodOf(shift.Apply(StartOf(period)), period.Grain);

    private static string KeyOf(DatePeriod period) => period.Key.ToString(CultureInfo.InvariantCulture);

    internal static DateTime? DateOf(object? value) => value switch
    {
        DatePeriod p => StartOf(p),
        DateTime d => d,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        DateTimeOffset d => d.DateTime,
        _ => null,
    };

    // The groups of a row, its dates moved by the shift (null: as they are)
    private static string KeyOf(object?[] row, int groups, TimeShift? shift) =>
        string.Join("\u001f", row.Take(groups).Select(v => KeyPart(shift is { } s ? Shifted(v, s) : v)));

    private static object? Shifted(object? value, TimeShift shift) => value switch
    {
        DatePeriod p => Shift(p, shift),
        DateTime d => shift.Apply(d),
        DateOnly d => DateOnly.FromDateTime(shift.Apply(d.ToDateTime(TimeOnly.MinValue))),
        DateTimeOffset d => d.AddMonths(shift.Months).AddDays(shift.Days),
        _ => value,
    };

    private static string KeyPart(object? value) => value switch
    {
        DatePeriod p => $"{p.Grain}:{p.Key}",
        _ => InvariantValue.GroupKeyOf(value),
    };
}

/// <summary>How the dates of the filters move: to another period, then back to the start of the one they are in.</summary>
internal sealed record DateMove(DateOnly Today)
{
    public TimeShift? Shift { get; init; }

    public Func<DateTime, DateTime>? StartOf { get; init; }

    /// <param name="filter">A filter on the rows of a model.</param>
    /// <param name="metadata">The fields it may have.</param>
    /// <param name="moves">The fields whose dates go to the other period; null for all of them.</param>
    /// <param name="axis">The dates that are followed from the start of their period; null for none.</param>
    public FilterSpec Apply(FilterSpec filter, ModelMetadata metadata, Func<string, bool>? moves, string? axis)
    {
        if (Shift is { } shift) filter = TimeCalculations.ShiftFilter(metadata, filter, shift, Today, moves);
        return StartOf is { } start && axis is not null ? TimeCalculations.SinceStart(filter, axis, start, Today) : filter;
    }
}
