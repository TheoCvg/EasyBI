using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// A column the end user makes from another one and saves in the report: its values gathered in <see cref="Groups"/>, or its
/// numbers cut in <see cref="Bins"/>. It is used like a column of its model, by its <see cref="Name"/>: to group by, to filter on,
/// as a level of a hierarchy. See <see cref="ColumnContext"/>.
/// </summary>
public sealed record ReportColumn
{
    public string Name { get; init; } = "";

    public string Caption { get; init; } = "";

    public string Model { get; init; } = "";

    /// <summary>The column it is made from: one of the model, or another one of the report.</summary>
    public string Field { get; init; } = "";

    /// <summary>The groups its values are gathered in; null for a column made otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ValueGroups? Groups { get; init; }

    /// <summary>The bins its numbers are cut in; null for a column made otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NumberBins? Bins { get; init; }
}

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
