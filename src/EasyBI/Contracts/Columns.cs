using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// A column the end user makes from others and saves in the report: the values of one gathered in <see cref="Groups"/>, its
/// numbers cut in <see cref="Bins"/>, a <see cref="Formula"/> over the columns of each row, or a value <see cref="From"/> a related model
/// (the revenue of each customer). It is used like a column of its model, by its <see cref="Name"/>: to group by, to filter on, as a level of a hierarchy. See <see cref="ColumnContext"/>.
/// </summary>
public sealed record ReportColumn
{
    public string Name { get; init; } = "";

    public string Caption { get; init; } = "";

    public string Model { get; init; } = "";

    /// <summary>The column whose values are gathered or cut: one of the model, or another one of the report. Empty with a <see cref="Formula"/> or a value <see cref="From"/> another model.</summary>
    public string Field { get; init; } = "";

    /// <summary>The groups its values are gathered in; null for a column made otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ValueGroups? Groups { get; init; }

    /// <summary>The bins its numbers are cut in; null for a column made otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NumberBins? Bins { get; init; }

    /// <summary>
    /// What computes its value on each row, with the names of the columns: <c>[Price] * [Quantity]</c> (see <see cref="ColumnFormula"/>);
    /// null for a column made otherwise.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Formula { get; init; }

    /// <summary>What it takes from a related model, whatever the filters of the page; null for a column made otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RelatedValue? From { get; init; }

    /// <summary>
    /// The values of a column <see cref="From"/> a related model: what a query carries, since its model does not know the others. Null in a
    /// report.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ColumnValues? Values { get; init; }

    /// <summary>.NET format of the numbers of a <see cref="Formula"/> or <see cref="From"/> another model once aggregated ("N0"); null for the one of any number.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Format { get; init; }
}

/// <summary>
/// The value that each row takes from a related model: the sales of each customer added up (<paramref name="Aggregation"/>), or the country of
/// the customer of each sale.
/// </summary>
/// <param name="Model">The related model.</param>
/// <param name="Field">Its column, or its measure when it has several rows for each one here.</param>
/// <param name="Type">What the column holds: numbers when several rows are aggregated, what the field holds otherwise.</param>
/// <param name="Aggregation">How the values of a column are aggregated when there are several; null for the one of the field.</param>
public sealed record RelatedValue(string Model, string Field, DataType Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Aggregation? Aggregation = null);

/// <summary>The values of a column by the key of each row, in invariant form. A row whose key is not there has none.</summary>
/// <param name="Key">The column of the model that holds the keys: the identifier of the customers.</param>
/// <param name="Keys">The keys.</param>
/// <param name="Values">The value of each key.</param>
public sealed record ColumnValues(string Key, IReadOnlyList<string> Keys, IReadOnlyList<string> Values);

/// <summary>Values of a column gathered under a name: France, Belgium and Switzerland as "French-speaking".</summary>
public sealed record ValueGroups
{
    /// <summary>The groups. A value is in the first one that has it.</summary>
    public IReadOnlyList<ValueGroup> Groups { get; init; } = [];

    /// <summary>The name gathering the values of no group, the missing ones included; null keeps each of them as it is.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Others { get; init; }
}

/// <summary>A group of values.</summary>
/// <param name="Name">What the visuals show instead of the values, and what filters on the column list.</param>
/// <param name="Values">The values in invariant form, null for the missing one.</param>
public sealed record ValueGroup(string Name, IReadOnlyList<string?> Values);

/// <summary>Numbers cut in bins of the same width, starting from 0: each one is named by its lower bound (0, 100, 200...).</summary>
/// <param name="Width">The width of a bin, more than 0.</param>
public sealed record NumberBins(decimal Width);
