namespace EasyBI;

/// <summary>What a column of a result holds: the values a visual groups by, or a value aggregated for each group.</summary>
public enum ResultRole { Dimension, Measure }

/// <summary>A column of a <see cref="ResultSet"/>.</summary>
/// <param name="Key">
/// The <c>key</c> of the field or the measure it holds, as the request gives it: what reads the result finds the column by it.
/// </param>
/// <param name="Caption">Its name in a table, a legend or a tooltip.</param>
/// <param name="Role">Whether it holds a dimension or a measure.</param>
/// <param name="DataType">The type of its values.</param>
/// <param name="Format">.NET format of its numbers ("N0"); null for the default one.</param>
public sealed record ResultColumn(string Key, string Caption, ResultRole Role, DataType DataType, string? Format = null)
{
    /// <summary>For the changes of a measure (compared with another period), which way is good; null for other values.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Favorable? Change { get; init; }
}

/// <summary>Tabular pivot format between the query engine and the renderers.</summary>
public sealed class ResultSet
{
    public ResultSet(IReadOnlyList<ResultColumn> columns, IReadOnlyList<object?[]> rows)
    {
        Columns = columns;
        Rows = rows;
    }

    public IReadOnlyList<ResultColumn> Columns { get; }

    public IReadOnlyList<object?[]> Rows { get; }

    public int IndexOf(string key)
    {
        for (var i = 0; i < Columns.Count; i++)
            if (Columns[i].Key == key) return i;
        throw new KeyNotFoundException($"Column '{key}' is not in the result.");
    }
}
