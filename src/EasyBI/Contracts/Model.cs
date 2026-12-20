namespace EasyBI;

/// <summary>
/// What a field is: a column of the rows, which a visual groups by or aggregates, or a measure computed from the rows of each
/// group (a ratio, a number of rows), which is always a value.
/// </summary>
public enum FieldKind { Column, Measure }

public enum DataType { Text, Number, Date, Boolean }

/// <summary>Granularity applied to a column of dates.</summary>
public enum DateGrain { None, Year, Quarter, Month, Day }

/// <summary>
/// Description of a field exposed to the end user. <paramref name="DefaultAggregation"/> is how the values of a column are
/// aggregated unless a visual says otherwise; without it, the column is grouped by unless a visual aggregates it. A calculated
/// measure (a ratio...) is computed from the rows of each group by the model: it has no aggregation to choose. <paramref name="Formula"/> is the formula of a measure the
/// developer declared as one (with field names, as in <see cref="CalculatedMeasure.Formula"/>), which the end user can
/// read and rewrite.
/// </summary>
public sealed record FieldDescriptor(
    string Name,
    string Caption,
    FieldKind Kind,
    DataType DataType,
    Aggregation? DefaultAggregation = null,
    string? Format = null,
    bool IsCalculated = false,
    string? Formula = null)
{
    /// <summary>
    /// The related model the field comes from, its name then starting with it (<c>customers.Country</c>); null for one of the model
    /// itself.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Model { get; init; }

    /// <summary>Which way a change of a measure is good: up (revenue) or down (costs).</summary>
    public Favorable Favorable { get; init; }

    /// <summary>
    /// Whether the field is a value unless a visual groups by it: a measure, or a column with a default aggregation. Alone in a
    /// formula, it is the value of the group.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsAggregated => Kind == FieldKind.Measure || DefaultAggregation is not null;

    /// <summary>The aggregation of a column used as a value without saying which: its own, or the number of its values.</summary>
    internal Aggregation ValueAggregation => DefaultAggregation ?? Aggregation.Count;
}

/// <summary>Metadata of a semantic model: what the user is allowed to analyze.</summary>
public sealed record ModelMetadata(string Name, string Caption, IReadOnlyList<FieldDescriptor> Fields)
{
    /// <summary>The hierarchies the model declares; those of its dates go without saying (<see cref="Drilling.HierarchiesOf"/>).</summary>
    public IReadOnlyList<HierarchyDescriptor> Hierarchies { get; init; } = [];

    /// <summary>The captions of the related models whose fields it has, by name.</summary>
    internal IReadOnlyDictionary<string, string> OtherCaptions { get; init; } = NoCaptions;

    // The same one: two descriptions of a model stay equal
    private static readonly Dictionary<string, string> NoCaptions = [];

    public FieldDescriptor GetField(string name) =>
        Fields.FirstOrDefault(f => f.Name == name)
        ?? throw new KeyNotFoundException($"Unknown field '{name}' in model '{Name}'.");

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<FieldDescriptor> Columns => Fields.Where(f => f.Kind == FieldKind.Column);

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<FieldDescriptor> Measures => Fields.Where(f => f.Kind == FieldKind.Measure);
}

/// <summary>
/// A data source of visuals, supplied by the developer: what can be analyzed (<see cref="Metadata"/>) and, for a
/// visual, its data. Where the data comes from and how it travels is the implementation's business: an
/// <c>IQueryable</c> or EF Core in the application (<c>QueryableSemanticModel</c>), a server answering
/// with the visual's result, an OLAP cube... <c>QuerySemanticModel</c> computes a visual's data from
/// <c>AnalyticQuery</c> results, for sources that only run queries.
/// </summary>
public interface ISemanticModel
{
    ModelMetadata Metadata { get; }

    /// <summary>The data of a visual: its result and, for a matrix, its pivoted cells and totals.</summary>
    Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Distinct values of a column, used by filters: in order, those containing the request's search, at most its
    /// limit, telling when there are more.
    /// </summary>
    Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default);
}

/// <summary>What a filter asks of a column: its distinct values, optionally those containing a text.</summary>
/// <param name="Field">The name of the column.</param>
public sealed record DistinctValuesRequest(string Field)
{
    /// <summary>The values a filter lists by default: a list longer than that is searched.</summary>
    public const int DefaultLimit = 10_000;

    /// <summary>
    /// A text the values contain, ignoring case, for a column of texts; null or empty for every value. A filter
    /// asks it when the list of values was truncated, to find the others.
    /// </summary>
    public string? Search { get; init; }

    /// <summary>The number of values at most; the others are left out (<see cref="DistinctValues.IsTruncated"/>).</summary>
    public int Limit { get; init; } = DefaultLimit;

    /// <summary>The column itself when the end user made it in the report, with those it is made from.</summary>
    public IReadOnlyList<ReportColumn> Columns { get; init; } = [];
}

/// <summary>Distinct values of a column, in order.</summary>
/// <param name="Values">The values, null standing for a missing value.</param>
/// <param name="IsTruncated">Whether there are more values than the request's limit.</param>
public sealed record DistinctValues(IReadOnlyList<object?> Values, bool IsTruncated = false);

/// <summary>
/// What a visual asks its <see cref="ISemanticModel"/> for. It only holds data that serializes, so that it can travel
/// to a server: the visual with the filters of its page applied, and what its result depends on beside it.
/// </summary>
/// <param name="Visual">The visual, with the filters of its page and the selections of other visuals applied.</param>
public sealed record VisualDataRequest(VisualDefinition Visual)
{
    /// <summary>The end user's calculated measures the visual uses, with those they use.</summary>
    public IReadOnlyList<CalculatedMeasure> Measures { get; init; } = [];

    /// <summary>The columns the end user made in the report that the visual uses, with those they are made from.</summary>
    public IReadOnlyList<ReportColumn> Columns { get; init; } = [];

    /// <summary>The end user's periods of comparison the visual uses (<see cref="ReportComparisonPeriod"/>).</summary>
    public IReadOnlyList<ReportComparisonPeriod> ComparisonPeriods { get; init; } = [];

    /// <summary>The end user's presentations of comparisons the visual uses (<see cref="ReportComparisonOutput"/>).</summary>
    public IReadOnlyList<ReportComparisonOutput> ComparisonOutputs { get; init; } = [];

    /// <summary>
    /// Whether the visual's type shows tooltips, whose measures are then queried with it. Its type may be one of the
    /// application's, which the source does not know.
    /// </summary>
    public bool HasTooltips { get; init; }

    /// <summary>
    /// The user's date of today, for relative periods (this year, last 12 months) and comparisons with a year earlier:
    /// only its date counts (a <see cref="DateTime"/> keeps this package free of a <c>DateOnly</c> polyfill).
    /// </summary>
    public DateTime Today { get; init; } = DateTime.Today;

    /// <summary>Name of the culture of the captions in the result ("fr-FR"); null for the source's own.</summary>
    public string? UICulture { get; init; }

    /// <summary>Name of the culture of the texts of values in the result (a matrix's members); null for the source's own.</summary>
    public string? FormatCulture { get; init; }
}

/// <summary>The data of a visual: its <see cref="ResultSet"/>, and the pivoted <see cref="MatrixData"/> of a matrix.</summary>
public sealed record VisualData(ResultSet Result)
{
    /// <summary>The pivoted data of a <see cref="VisualType.Matrix"/>; null for the other types.</summary>
    public MatrixData? Matrix { get; init; }
}

/// <summary>
/// Period produced by a date granularity (year, quarter, month). The integer key is sortable
/// and used by filters; <see cref="ToString"/> returns a culture-neutral label ("2024 Q1"),
/// the localized label comes from ValueFormatter.
/// </summary>
public readonly record struct DatePeriod(DateGrain Grain, int Key) : IComparable<DatePeriod>, IComparable
{
    public int CompareTo(DatePeriod other) => Key.CompareTo(other.Key);

    public int CompareTo(object? obj) => obj is DatePeriod other ? CompareTo(other) : 1;

    public override string ToString() => Grain switch
    {
        DateGrain.Quarter => $"{Key / 10} Q{Key % 10}",
        DateGrain.Month => $"{Key / 100}-{Key % 100:00}",
        _ => Key.ToString(),
    };
}
