namespace EasyBI;

/// <summary>
/// The values of a filter when they are many (the customers kept by a filter on another model): looked up rather than read one
/// by one, and given to a database as one parameter rather than written one by one in its query.
/// </summary>
internal sealed class LongList<T>(IEnumerable<T> values) : List<T>(values), ICollection<T>
{
    /// <summary>The number of values from which it is worth it.</summary>
    public const int Threshold = 500;

    private HashSet<T>? _set;

    // What Enumerable.Contains calls
    bool ICollection<T>.Contains(T item) => (_set ??= [.. this]).Contains(item);
}

/// <summary>Holds a value that a query reads as a variable of the code around it, which providers make a parameter.</summary>
internal sealed class Captured<T>(T value)
{
    public readonly T Value = value;
}
