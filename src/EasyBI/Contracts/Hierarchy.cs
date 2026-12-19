using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// Columns of a model from the widest to the finest (region, city, shop), which a visual explores level by level when its axis
/// references the hierarchy (<see cref="FieldRef.Hierarchy"/>). Every column of dates has one under its own name, by year,
/// quarter, month and day, unless the model declares another under that name.
/// </summary>
/// <param name="Name">What references it.</param>
/// <param name="Caption">What the end user reads.</param>
/// <param name="Levels">The columns, with a granularity for dates.</param>
public sealed record HierarchyDescriptor(string Name, string Caption, IReadOnlyList<FieldRef> Levels);

/// <summary>
/// A hierarchy the end user builds from the columns of a model and saves in the report: the axes of its visuals reference it by
/// <see cref="Name"/>, like one of the model.
/// </summary>
public sealed record ReportHierarchy
{
    public string Name { get; init; } = "";

    public string Caption { get; init; } = "";

    public string Model { get; init; } = "";

    /// <summary>The columns from the widest to the finest, at least two.</summary>
    public IReadOnlyList<FieldRef> Levels { get; init; } = [];
}

/// <summary>How the end user goes down a hierarchy.</summary>
public enum DrillAction
{
    /// <summary>Into one element: the level below, for this element only (the quarters of 2024).</summary>
    Into,

    /// <summary>To the level below for every element (the quarters of every year, without the years).</summary>
    Next,

    /// <summary>One level more next to the ones shown (the years, each with its quarters).</summary>
    Expand,
}

/// <summary>One move down a hierarchy.</summary>
public sealed record DrillStep(DrillAction Action)
{
    /// <summary>The element gone into, by the levels that were shown; null for the other actions.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SelectedElement? Element { get; init; }
}

/// <summary>
/// Where the end user is in the hierarchy of a visual: the moves made from its first level. It belongs to what the user
/// does, not to the report, which opens on the first level. Going up undoes the last move. See <see cref="Drilling"/>.
/// </summary>
public sealed record DrillPath
{
    public static DrillPath Start { get; } = new();

    /// <summary>The visual the moves were made in: they mean nothing to another one. Null for any.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VisualId { get; init; }

    /// <summary>The field of the axis the moves start from: they mean nothing from another level or in another hierarchy. Null for any.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FieldRef? From { get; init; }

    public IReadOnlyList<DrillStep> Steps { get; init; } = [];
}
