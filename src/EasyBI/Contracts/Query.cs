using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>Reference to a column a visual groups by, with an optional granularity for dates.</summary>
public sealed record FieldRef(string Field, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] DateGrain Grain = DateGrain.None)
{
    /// <summary>
    /// The key of its column in the result (a <see cref="ResultColumn"/>). A data request carries it, for the server to
    /// name its columns; a report does not.
    /// </summary>
    public string Key => (Grain == DateGrain.None ? Field : $"{Field}.{Grain}") + (Set is null ? "" : $"@{Set}");

    /// <summary>
    /// The name of a set of the report (<see cref="ReportVariable"/>) grouping the values of the field in two: true for
    /// those of the set, false for the others. Null for the values themselves.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Set { get; init; }

    /// <summary>
    /// The values of <see cref="Set"/>, in invariant form, which EasyBI fills before asking a model for data: a source
    /// groups the field on them. Null in a report.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string?>? SetMembers { get; init; }

    /// <summary>
    /// Texts the visual shows instead of some values of the field ("Île-de-France" shown as "IDF"), keyed by the
    /// value's invariant text. Only what is shown changes: filters and selections keep the values themselves.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? Labels { get; init; }

    /// <summary>
    /// The name of the hierarchy of the model (<see cref="HierarchyDescriptor"/>) that the end user explores from this field, the
    /// level the visual opens on. Null for the field alone. Only the axis of a visual is explored; a request carries the levels
    /// shown, without it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hierarchy { get; init; }

    /// <summary>
    /// The name the visual shows for the field (its axis, legend, headers, tooltips) instead of the model's; null for the
    /// model's. Only what is shown changes: the query, filters and selections do not see it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Caption { get; init; }

    // Labels compare by content: two references to the same field with the same texts are the same field. A caption
    // only names it: renamed, it is still the same field
    public bool Equals(FieldRef? other) =>
        other is not null && Field == other.Field && Grain == other.Grain && Set == other.Set && Hierarchy == other.Hierarchy
        && (Labels?.Count ?? 0) == (other.Labels?.Count ?? 0)
        && (Labels ?? new Dictionary<string, string>()).All(l => other.Labels!.TryGetValue(l.Key, out var text) && text == l.Value);

    public override int GetHashCode() => HashCode.Combine(Field, Grain, Set);
}

/// <summary>
/// Reference to a value of a visual: a measure, or a column with its <paramref name="Aggregation"/>. Without one, a column is
/// aggregated as the model says (<see cref="FieldDescriptor.DefaultAggregation"/>), and counted when it says nothing. A visual
/// that also groups by the column must say it, to tell them apart.
/// </summary>
public sealed record MeasureRef(string Measure, Aggregation? Aggregation = null)
{
    /// <summary>The key of its column in the result, as the one of a <see cref="FieldRef"/>.</summary>
    public string Key => (Aggregation is null ? Measure : $"{Measure}.{Aggregation}") + (Time is { } time ? $".{time.Key}" : "")
        + (ShowAs is { } showAs ? $"%{showAs}" : "");

    /// <summary>
    /// How the measure is seen through time (see <see cref="MeasureTime"/>): added up along the dates, compared with
    /// another period, or both; null for its plain value. A comparison runs the query again on the other period's
    /// dates: it needs a date on the axis or a date filter, and is empty otherwise.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MeasureTime? Time { get; init; }

    /// <summary>Which way a change of the measure is good; null for the model's (<see cref="FieldDescriptor.Favorable"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Favorable? Favorable { get; init; }

    /// <summary>
    /// The id of a way of showing the value against a total (<see cref="ShowAsDefinition"/>, in the model's <see cref="ShowAsCatalog"/>):
    /// <see cref="ShowAsIds.PercentOfGrandTotal"/> for its share of the grand total. Null for the value itself.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShowAs { get; init; }

    /// <summary>
    /// The name the visual shows for the value (its series, headers, tooltips) instead of the model's; null for the model's.
    /// Display only: it does not change the query.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Caption { get; init; }

    /// <summary>
    /// Chart type of this measure's series in a cartesian chart (bars, stacked bars, line, area, points); null follows
    /// the visual's <see cref="VisualDefinition.Type"/>. Display only: it does not change the query.
    /// </summary>
    public VisualType? SeriesType { get; init; }

    /// <summary>
    /// Draws this measure's series against a second value axis, on the right. When no value of the visual sets it, the percentages
    /// shown with other values are drawn there. Display only.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // reports only mention it when it is used
    public bool SecondaryAxis { get; init; }

    /// <summary>How its values look in a table, a matrix or a KPI (fixed style and conditional formats). Display only.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ValueFormat? Format { get; init; }
}

/// <summary>
/// How a filter compares. <see cref="In"/> and <see cref="NotIn"/> list values. The others filter a column of dates on
/// a period: <see cref="Between"/> two dates (values: from, to, as yyyy-MM-dd, inclusive, null for an open end), or a
/// period relative to today whose unit is the filter's granularity: the <see cref="Current"/> one, the <see cref="Last"/>
/// n ending with the current one (value: n), the n complete periods <see cref="Previous"/> to the current one (value: n).
/// <see cref="AnyOf"/> keeps the rows matching at least one of its <see cref="FilterSpec.Alternatives"/>.
/// The comparisons filter a column of numbers, or a value of a visual (after aggregation, for each group): greater or
/// less than a value (value: the number, invariant), or <see cref="Range"/> between two numbers (values: minimum and
/// maximum, inclusive, null for an open end). <see cref="Top"/> and <see cref="Bottom"/> keep, in a visual, the values of a column
/// with the highest or the lowest <see cref="FilterSpec.By"/> (value: how many).
/// </summary>
public enum FilterOperator { In, NotIn, Between, Current, Last, Previous, AnyOf, GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual, Range, Top, Bottom }

/// <summary>
/// Filter on the rows, by the values of a column, or on the groups of a visual, by comparing a measure or an aggregated column
/// (<see cref="Aggregation"/>). Values are stored in invariant form so they stay serializable
/// (<c>null</c> = missing value). With <see cref="FilterOperator.In"/> or <see cref="FilterOperator.NotIn"/> and a
/// granularity, the date is first reduced to its period (<see cref="DatePeriod.Key"/>: 2024, 20241, 202403...) before
/// the comparison; for a relative period, the granularity is its unit (12 last months: Last, ["12"], Month).
/// </summary>
public sealed record FilterSpec(string Field, FilterOperator Operator, IReadOnlyList<string?> Values,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] DateGrain Grain = DateGrain.None)
{
    /// <summary>
    /// For <see cref="FilterOperator.AnyOf"/>: groups of filters, a row is kept when it matches every filter of one of
    /// them, such as (Region = North and Channel = Web) or (Region = South). <see cref="Field"/> and
    /// <see cref="Values"/> are then unused (empty).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IReadOnlyList<FilterSpec>>? Alternatives { get; init; }

    /// <summary>
    /// For a comparison on a column: how its values are aggregated before they are compared, for each group of the visual (the
    /// customers whose amounts add up to more than 1,000). Null compares the value of each row (the sales of more than 1,000).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Aggregation? Aggregation { get; init; }

    /// <summary>For <see cref="FilterOperator.Top"/> and <see cref="FilterOperator.Bottom"/>: the measure, or the aggregated column, that ranks the values.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MeasureRef? By { get; init; }

    /// <summary>A filter keeping the rows that match every filter of at least one group.</summary>
    public static FilterSpec AnyOf(IReadOnlyList<IReadOnlyList<FilterSpec>> alternatives) =>
        new("", FilterOperator.AnyOf, []) { Alternatives = alternatives };

    /// <summary>
    /// Whether a column of such values can have this filter: a period needs dates, a comparison needs numbers, and a list
    /// needs values that can be read as such. A column of the report changes type with its formula.
    /// </summary>
    public bool Fits(DataType type)
    {
        // The groups of a visual are compared by a number, whatever the column
        if (Operator == FilterOperator.AnyOf || Operator.IsRanking() || Aggregation is not null) return true;
        if (Operator.IsPeriod() || Grain != DateGrain.None) return type == DataType.Date;
        if (Operator.IsComparison()) return type == DataType.Number;
        var read = type switch { DataType.Number => typeof(double), DataType.Date => typeof(DateTime), DataType.Boolean => typeof(bool), _ => typeof(string) };
        // A variable is read later; 12.5 would be read as the 5th of December
        return Values.All(v => v is null || VariableReferences.NameOf(v) is not null || (InvariantValue.TryParse(v, read, out _) && (type != DataType.Date || v.IndexOf('-') == 4)));
    }
}

public sealed record SortSpec(string Key, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Descending = false);

/// <summary>
/// Abstract analytic query: "group by ... and aggregate ...".
/// It knows neither the data source nor the rendering. <paramref name="Calculations"/> defines the end user's
/// calculated measures that <paramref name="Measures"/> references.
/// </summary>
public sealed record AnalyticQuery(
    IReadOnlyList<FieldRef> GroupBy,
    IReadOnlyList<MeasureRef> Measures,
    IReadOnlyList<FilterSpec>? Filters = null,
    IReadOnlyList<SortSpec>? Sort = null,
    int? Top = null,
    IReadOnlyList<CalculatedMeasure>? Calculations = null)
{
    /// <summary>
    /// The columns of the report that the query may use like those of the model (<see cref="ReportColumn"/>); null for none. A source
    /// that runs queries itself computes them.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReportColumn>? Columns { get; init; }
}
