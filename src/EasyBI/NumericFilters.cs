using System.Globalization;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// Comparisons with numbers (<see cref="FilterOperator.GreaterThan"/>... <see cref="FilterOperator.Range"/>), on a column of
/// numbers or on a value of a visual: how to build them, read their bounds and word them.
/// </summary>
public static class NumericFilters
{
    public static bool IsComparison(this FilterOperator @operator) =>
        @operator is FilterOperator.GreaterThan or FilterOperator.GreaterThanOrEqual
            or FilterOperator.LessThan or FilterOperator.LessThanOrEqual or FilterOperator.Range;

    /// <summary>
    /// A comparison with one number (greater or less than): of the value of each row, or of each group of a visual for a measure
    /// and for a column with an <paramref name="aggregation"/>.
    /// </summary>
    public static FilterSpec Compare(string field, FilterOperator @operator, double value, Aggregation? aggregation = null) =>
        @operator is FilterOperator.Range || !@operator.IsComparison()
            ? throw new ArgumentException($"'{@operator}' does not compare with one number.", nameof(@operator))
            : new(field, @operator, [Format(value)]) { Aggregation = aggregation };

    /// <summary>Between two numbers (included); null leaves that end open. See <see cref="Compare"/> for the aggregation.</summary>
    public static FilterSpec Range(string field, double? minimum, double? maximum, Aggregation? aggregation = null) =>
        new(field, FilterOperator.Range, [minimum is { } min ? Format(min) : null, maximum is { } max ? Format(max) : null]) { Aggregation = aggregation };

    /// <summary>The numbers of a comparison: its value, or the minimum and maximum of a range (null when open or unreadable).</summary>
    public static (double? First, double? Second) Bounds(FilterSpec filter) =>
        (Parse(filter.Values.ElementAtOrDefault(0)), Parse(filter.Values.ElementAtOrDefault(1)));

    /// <summary>
    /// True when a filter compares the value of each group (a measure, a column with the aggregation of the filter) rather than
    /// the one of each row.
    /// </summary>
    public static bool IsOnGroups(FilterSpec filter, ModelMetadata metadata, IEnumerable<CalculatedMeasure>? calculations = null) =>
        filter.Operator.IsComparison()
        && (filter.Aggregation is not null
            || (metadata.Fields.FirstOrDefault(f => f.Name == filter.Field) is { } declared
                ? declared.Kind == FieldKind.Measure
                : calculations?.Any(c => c.Name == filter.Field) == true));

    /// <summary>The condition as the user reads it, "≥ 1,000" or "between 10 and 20", numbers in <paramref name="format"/>.</summary>
    public static string Describe(FilterSpec filter, string? format = null)
    {
        var (first, second) = Bounds(filter);
        string Number(double? value) => value is { } v ? ValueFormatter.Format(v, format) : "";
        return filter.Operator switch
        {
            FilterOperator.GreaterThan => Strings.Format(Strings.CompareGreaterThan, Number(first)),
            FilterOperator.GreaterThanOrEqual => Strings.Format(Strings.CompareGreaterThanOrEqual, Number(first)),
            FilterOperator.LessThan => Strings.Format(Strings.CompareLessThan, Number(first)),
            FilterOperator.LessThanOrEqual => Strings.Format(Strings.CompareLessThanOrEqual, Number(first)),
            FilterOperator.Range => (first, second) switch
            {
                ({ }, { }) => Strings.Format(Strings.CompareRange, Number(first), Number(second)),
                ({ }, null) => Strings.Format(Strings.CompareGreaterThanOrEqual, Number(first)),
                (null, { }) => Strings.Format(Strings.CompareLessThanOrEqual, Number(second)),
                _ => "",
            },
            _ => throw new ArgumentException($"'{filter.Operator}' is not a comparison.", nameof(filter)),
        };
    }

    /// <summary>Whether a value matches a comparison; a missing one never does, unless both ends are open.</summary>
    internal static bool Matches(FilterSpec filter, double? value)
    {
        var (first, second) = Bounds(filter);
        return filter.Operator switch
        {
            FilterOperator.GreaterThan => first is null || value > first,
            FilterOperator.GreaterThanOrEqual => first is null || value >= first,
            FilterOperator.LessThan => first is null || value < first,
            FilterOperator.LessThanOrEqual => first is null || value <= first,
            _ => (first is null || value >= first) && (second is null || value <= second),
        };
    }

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static double? Parse(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
}
