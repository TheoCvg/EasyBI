using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// How the values of a column are combined: one of EasyBI's aggregations, or one an application declares
/// (<see cref="AggregationDefinition"/>), identified by its <see cref="Id"/>. <c>Count</c> and
/// <c>DistinctCount</c> ignore missing values. <c>None</c>: the values are not combined, the column is grouped by
/// even when it holds numbers (a year, an age).
/// </summary>
[JsonConverter(typeof(AggregationJsonConverter))]
public sealed record Aggregation
{
    /// <param name="id">The id of an aggregation as it is declared; <see cref="Parse"/> reads EasyBI's whatever the case.</param>
    public Aggregation(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("An aggregation needs an identifier.", nameof(id));
        Id = id;
    }

    /// <summary>What identifies the aggregation, in code and in the report's JSON.</summary>
    public string Id { get; }

    public static Aggregation Sum { get; } = new("Sum");
    public static Aggregation Average { get; } = new("Average");
    public static Aggregation Min { get; } = new("Min");
    public static Aggregation Max { get; } = new("Max");
    public static Aggregation Count { get; } = new("Count");
    public static Aggregation DistinctCount { get; } = new("DistinctCount");
    public static Aggregation None { get; } = new("None");

    /// <summary>EasyBI's own aggregations.</summary>
    public static IReadOnlyList<Aggregation> BuiltIn { get; } = [Sum, Average, Min, Max, Count, DistinctCount, None];

    /// <summary>The aggregation with this id: EasyBI's own whatever the case, otherwise a declared one.</summary>
    public static Aggregation Parse(string id) =>
        BuiltIn.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)) ?? new Aggregation(id);

    public override string ToString() => Id;
}

/// <summary>Writes an <see cref="Aggregation"/> as its id.</summary>
public sealed class AggregationJsonConverter : JsonConverter<Aggregation>
{
    public override Aggregation Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && reader.GetString() is { } id && !string.IsNullOrWhiteSpace(id)
            ? Aggregation.Parse(id)
            : throw new JsonException("An aggregation is written as a non-empty string.");

    public override void Write(Utf8JsonWriter writer, Aggregation value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Id);
}

/// <summary>
/// An aggregation users can pick. What describes it travels as JSON (<see cref="DataSerializer"/>); its code
/// (<see cref="Compute"/>) stays in the application that computes.
/// </summary>
/// <param name="Id">Stored in the report: keep it stable. An application's has a prefix (<c>"acme.range"</c>).</param>
/// <param name="Caption">Shown in the designer and in the captions of columns: "Amount (Range)".</param>
[method: JsonConstructor]
public sealed record AggregationDefinition(string Id, LocalizedText Caption)
{
    /// <param name="id"><see cref="Id"/></param>
    /// <param name="caption"><see cref="Caption"/></param>
    /// <param name="compute"><see cref="Compute"/></param>
    public AggregationDefinition(string id, LocalizedText caption, Expression<Func<IEnumerable<double?>, double?>> compute)
        : this(id, caption) => Compute = compute;

    /// <summary>
    /// The result for the numbers of a group, null for the missing ones: <c>values => values.Max() - values.Min()</c>. It runs
    /// inside the query: with EF Core, write what the database can translate. Null for EasyBI's own, which the query engine
    /// knows, and for one received from a server, which computes it.
    /// </summary>
    [JsonIgnore]
    public Expression<Func<IEnumerable<double?>, double?>>? Compute { get; init; }

    /// <summary>
    /// The types of the columns it is offered for: numbers only, unless it counts. <see cref="Compute"/> only receives numbers.
    /// </summary>
    public IReadOnlyList<DataType> DataTypes { get; init; } = [DataType.Number];

    /// <summary>.NET format of its results ("N0" for a count); null keeps the column's.</summary>
    public string? Format { get; init; }

    /// <summary>What stands for it on a chip of the designer ("avg"); the caption when null.</summary>
    public LocalizedText? Badge { get; init; }
}
